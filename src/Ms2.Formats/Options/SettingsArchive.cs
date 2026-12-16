using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Ms2.Formats.Options;

/// <summary>One exported key binding (keyboard, mouse, gamepad, or gamepad combine key) from CKeyTable.</summary>
public readonly record struct KeyBindEntry(int Key, int Type, long Code, int Slot, int Priority);

/// <summary>A discovered character folder under Config/&lt;accountId&gt;/&lt;characterId&gt;.</summary>
public readonly record struct CharacterSlot(ulong AccountId, ulong CharacterId, int FileCount);

/// <summary>Inspection summary of a settings archive (zip or folder) before confirmation and import.</summary>
public sealed record SettingsArchiveSummary(
    bool Valid,
    string Error,
    int FormatVersion,
    string ExportedUtc,
    ulong? SourceAccountId,
    ulong? SourceCharacterId,
    bool HasSettingsCfg,
    bool HasGameOptionXml,
    int KeybindCount,
    IReadOnlyList<string> AccountFiles,
    IReadOnlyList<string> CharacterFiles);

/// <summary>Inputs for exporting settings, keybinds, options and optional per-character layout files.</summary>
public sealed record SettingsExportOptions(
    string SettingsCfgPath,
    string GameOptionXmlPath,
    string ConfigRootPath,
    ulong? AccountId = null,
    ulong? CharacterId = null,
    IReadOnlyList<KeyBindEntry> Keybinds = null);

/// <summary>Outcome of <see cref="SettingsArchive.Export"/>.</summary>
public sealed record SettingsExportResult(
    string DestinationPath,
    bool IsZip,
    int FileCount,
    int KeybindCount,
    int AccountFileCount,
    int CharacterFileCount);

/// <summary>Inputs for importing a settings archive (zip or folder) after backing up the current set.</summary>
public sealed record SettingsImportOptions(
    string SettingsCfgPath,
    string GameOptionXmlPath,
    string ConfigRootPath,
    string BackupDirectoryPath,
    ulong? TargetAccountId = null,
    ulong? TargetCharacterId = null,
    IReadOnlyList<KeyBindEntry> CurrentKeybinds = null);

/// <summary>Outcome of <see cref="SettingsArchive.Import"/>.</summary>
public sealed record SettingsImportResult(
    string BackupPath,
    bool RestoredSettingsCfg,
    bool RestoredGameOptionXml,
    IReadOnlyList<KeyBindEntry> ImportedKeybinds,
    IReadOnlyList<string> RestoredAccountFiles,
    IReadOnlyList<string> RestoredCharacterFiles,
    ulong? TargetAccountId,
    ulong? TargetCharacterId);

/// <summary>
/// Pure-C# settings export and import (no Godot dependency): bundles <c>settings.cfg</c>, <c>GameOption.xml</c>,
/// keyboard + gamepad keybinds (<c>keybinds.xml</c>), and optional per-character UI layout / chat tabs / options
/// (<c>character/*.xml</c>, <c>account/*.xml</c>) into either a single <c>.zip</c> archive or a directory, and restores
/// them onto the same or another character after automatically backing up the current set first.
/// </summary>
public static class SettingsArchive
{
    public const int CurrentFormatVersion = 1;
    public const string ManifestFileName = "manifest.json";
    public const string SettingsCfgEntry = "settings.cfg";
    public const string GameOptionXmlEntry = "GameOption.xml";
    public const string KeybindsXmlEntry = "keybinds.xml";
    public const string PendingKeybindsFileName = "pending_keybinds.xml";
    const string AccountPrefix = "account/";
    const string CharacterPrefix = "character/";

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    sealed class ManifestDto
    {
        public int FormatVersion { get; set; }
        public string ExportedUtc { get; set; }
        public string SourceAccountId { get; set; }
        public string SourceCharacterId { get; set; }
        public bool HasSettingsCfg { get; set; }
        public bool HasGameOptionXml { get; set; }
        public int KeybindCount { get; set; }
        public List<string> AccountFiles { get; set; }
        public List<string> CharacterFiles { get; set; }
    }

    /// <summary>Discovers existing character folders under <c>&lt;configRoot&gt;/&lt;accountId&gt;/&lt;characterId&gt;</c>.</summary>
    public static List<CharacterSlot> DiscoverCharacters(string configRootPath)
    {
        var list = new List<CharacterSlot>();
        if (string.IsNullOrWhiteSpace(configRootPath) || !Directory.Exists(configRootPath)) return list;
        foreach (var acctDir in Directory.EnumerateDirectories(configRootPath))
        {
            string acctName = Path.GetFileName(acctDir);
            if (!ulong.TryParse(acctName, NumberStyles.None, CultureInfo.InvariantCulture, out ulong acctId)) continue;
            foreach (var charDir in Directory.EnumerateDirectories(acctDir))
            {
                string charName = Path.GetFileName(charDir);
                if (!ulong.TryParse(charName, NumberStyles.None, CultureInfo.InvariantCulture, out ulong charId)) continue;
                int files = 0;
                foreach (var f in Directory.EnumerateFiles(charDir, "*.xml", SearchOption.TopDirectoryOnly))
                {
                    if (!IsInternalHelperFile(Path.GetFileName(f))) files++;
                }
                list.Add(new CharacterSlot(acctId, charId, files));
            }
        }
        list.Sort(static (a, b) =>
        {
            int c = a.AccountId.CompareTo(b.AccountId);
            return c != 0 ? c : a.CharacterId.CompareTo(b.CharacterId);
        });
        return list;
    }

    /// <summary>Serializes all keyboard and gamepad key bindings into a self-contained XML document.</summary>
    public static string SerializeKeybindsXml(IReadOnlyList<KeyBindEntry> bindings)
    {
        var root = new XElement("KeyBinds", new XAttribute("version", "1"));
        if (bindings != null)
        {
            foreach (var b in bindings)
            {
                root.Add(new XElement("key",
                    new XAttribute("keyCode", b.Key.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("type", b.Type.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("code", b.Code.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("slot", b.Slot.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("priority", b.Priority.ToString(CultureInfo.InvariantCulture))));
            }
        }
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root).ToString();
    }

    /// <summary>Parses a <c>keybinds.xml</c> document produced by <see cref="SerializeKeybindsXml"/>.</summary>
    public static List<KeyBindEntry> ParseKeybindsXml(string xml)
    {
        var list = new List<KeyBindEntry>();
        if (string.IsNullOrWhiteSpace(xml)) return list;
        try
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root;
            if (root == null || !string.Equals(root.Name.LocalName, "KeyBinds", StringComparison.OrdinalIgnoreCase))
                return list;
            foreach (var el in root.Elements("key"))
            {
                if (!int.TryParse((string)el.Attribute("keyCode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                    continue;
                int.TryParse((string)el.Attribute("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type);
                long.TryParse((string)el.Attribute("code"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long code);
                int.TryParse((string)el.Attribute("slot"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot);
                int.TryParse((string)el.Attribute("priority"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int priority);
                list.Add(new KeyBindEntry(key, type, code, slot, priority));
            }
        }
        catch (System.Xml.XmlException)
        {
            return list;
        }
        return list;
    }

    /// <summary>
    /// Exports settings, keybinds, GameOption.xml and optional per-character/account files into either a <c>.zip</c>
    /// file (when <paramref name="destinationPath"/> ends with <c>.zip</c>) or a directory.
    /// </summary>
    public static SettingsExportResult Export(string destinationPath, SettingsExportOptions options)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("Destination path is required.", nameof(destinationPath));
        ArgumentNullException.ThrowIfNull(options);

        var entries = new List<(string EntryPath, byte[] Bytes)>();
        bool hasSettingsCfg = false;
        bool hasGameOptionXml = false;
        int keybindCount = 0;
        var accountFiles = new List<string>();
        var characterFiles = new List<string>();

        if (!string.IsNullOrWhiteSpace(options.SettingsCfgPath) && File.Exists(options.SettingsCfgPath))
        {
            entries.Add((SettingsCfgEntry, File.ReadAllBytes(options.SettingsCfgPath)));
            hasSettingsCfg = true;
        }

        if (!string.IsNullOrWhiteSpace(options.GameOptionXmlPath) && File.Exists(options.GameOptionXmlPath))
        {
            entries.Add((GameOptionXmlEntry, File.ReadAllBytes(options.GameOptionXmlPath)));
            hasGameOptionXml = true;
        }

        // Keybinds: prefer live KeyTable snapshot; otherwise fall back to any stored keybinds.xml for this character or config root.
        if (options.Keybinds != null && options.Keybinds.Count > 0)
        {
            string xml = SerializeKeybindsXml(options.Keybinds);
            entries.Add((KeybindsXmlEntry, System.Text.Encoding.UTF8.GetBytes(xml)));
            keybindCount = options.Keybinds.Count;
        }
        else if (FindFallbackKeybindsFile(options) is { } fallbackPath && File.Exists(fallbackPath))
        {
            string xml = File.ReadAllText(fallbackPath);
            var parsed = ParseKeybindsXml(xml);
            if (parsed.Count > 0)
            {
                entries.Add((KeybindsXmlEntry, System.Text.Encoding.UTF8.GetBytes(xml)));
                keybindCount = parsed.Count;
            }
        }

        if (options.AccountId.HasValue && options.CharacterId.HasValue && !string.IsNullOrWhiteSpace(options.ConfigRootPath))
        {
            string acctDir = Path.Combine(options.ConfigRootPath, options.AccountId.Value.ToString(CultureInfo.InvariantCulture));
            if (Directory.Exists(acctDir))
            {
                var files = Directory.GetFiles(acctDir, "*.xml", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    string name = Path.GetFileName(f);
                    if (!IsSafeLeafXmlName(name) || IsInternalHelperFile(name)) continue;
                    entries.Add((AccountPrefix + name, File.ReadAllBytes(f)));
                    accountFiles.Add(name);
                }
            }

            string charDir = Path.Combine(acctDir, options.CharacterId.Value.ToString(CultureInfo.InvariantCulture));
            if (Directory.Exists(charDir))
            {
                var files = Directory.GetFiles(charDir, "*.xml", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    string name = Path.GetFileName(f);
                    if (!IsSafeLeafXmlName(name) || IsInternalHelperFile(name)) continue;
                    entries.Add((CharacterPrefix + name, File.ReadAllBytes(f)));
                    characterFiles.Add(name);
                }
            }
        }

        var manifest = new ManifestDto
        {
            FormatVersion = CurrentFormatVersion,
            ExportedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            SourceAccountId = options.AccountId?.ToString(CultureInfo.InvariantCulture),
            SourceCharacterId = options.CharacterId?.ToString(CultureInfo.InvariantCulture),
            HasSettingsCfg = hasSettingsCfg,
            HasGameOptionXml = hasGameOptionXml,
            KeybindCount = keybindCount,
            AccountFiles = accountFiles,
            CharacterFiles = characterFiles,
        };
        entries.Add((ManifestFileName, JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions)));

        bool isZip = destinationPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (isZip)
        {
            string full = Path.GetFullPath(destinationPath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = full + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
                {
                    foreach (var (entryPath, bytes) in entries)
                    {
                        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
                        using var es = entry.Open();
                        es.Write(bytes, 0, bytes.Length);
                    }
                }
                File.Move(tmp, full, overwrite: true);
            }
            catch
            {
                if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
                throw;
            }
        }
        else
        {
            string full = Path.GetFullPath(destinationPath);
            Directory.CreateDirectory(full);
            foreach (var (entryPath, bytes) in entries)
            {
                string outPath = Path.Combine(full, entryPath.Replace('/', Path.DirectorySeparatorChar));
                string outDir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                File.WriteAllBytes(outPath, bytes);
            }
        }

        return new SettingsExportResult(destinationPath, isZip, entries.Count, keybindCount, accountFiles.Count, characterFiles.Count);
    }

    /// <summary>Inspects a zip archive or folder without modifying any local settings.</summary>
    public static SettingsArchiveSummary Inspect(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return Invalid("No source path provided.");
        try
        {
            var payload = ReadSource(sourcePath, out string error);
            if (error != null) return Invalid(error);
            return Summarize(payload);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return Invalid(ex.Message);
        }
    }

    /// <summary>
    /// Automatically backs up the current settings set to <see cref="SettingsImportOptions.BackupDirectoryPath"/> and
    /// then restores the archive contents from <paramref name="sourcePath"/> (zip or folder), optionally remapping
    /// per-character files onto a different target character.
    /// </summary>
    public static SettingsImportResult Import(string sourcePath, SettingsImportOptions options)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source path is required.", nameof(sourcePath));
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.BackupDirectoryPath))
            throw new ArgumentException("Backup directory path is required.", nameof(options));

        var payload = ReadSource(sourcePath, out string error);
        if (error != null) throw new InvalidDataException(error);
        var summary = Summarize(payload);
        if (!summary.Valid) throw new InvalidDataException(summary.Error);

        // Determine target character: explicit target wins, else archive's source character (if any).
        ulong? targetAcct = options.TargetAccountId ?? summary.SourceAccountId;
        ulong? targetChar = options.TargetCharacterId ?? summary.SourceCharacterId;
        if (!targetAcct.HasValue || !targetChar.HasValue)
        {
            targetAcct = null;
            targetChar = null;
        }

        // Step 1: Always back up the current set first before overwriting anything.
        Directory.CreateDirectory(options.BackupDirectoryPath);
        string backupPath = BuildUniqueBackupPath(options.BackupDirectoryPath);
        Export(backupPath, new SettingsExportOptions(
            options.SettingsCfgPath,
            options.GameOptionXmlPath,
            options.ConfigRootPath,
            targetAcct,
            targetChar,
            options.CurrentKeybinds));

        // Step 2: Restore global files.
        bool restoredCfg = false;
        if (payload.TryGetValue(SettingsCfgEntry, out var cfgBytes) && !string.IsNullOrWhiteSpace(options.SettingsCfgPath))
        {
            WriteAtomic(options.SettingsCfgPath, cfgBytes);
            restoredCfg = true;
        }

        bool restoredGameOpt = false;
        if (payload.TryGetValue(GameOptionXmlEntry, out var gameOptBytes) && !string.IsNullOrWhiteSpace(options.GameOptionXmlPath))
        {
            WriteAtomic(options.GameOptionXmlPath, gameOptBytes);
            restoredGameOpt = true;
        }

        // Step 3: Parse keybinds (keyboard + gamepad).
        var importedKeybinds = new List<KeyBindEntry>();
        if (payload.TryGetValue(KeybindsXmlEntry, out var keybindBytes))
        {
            string xml = System.Text.Encoding.UTF8.GetString(keybindBytes);
            importedKeybinds = ParseKeybindsXml(xml);
        }

        // Step 4: Restore account and per-character files (remapped onto target character if chosen).
        var restoredAccount = new List<string>();
        var restoredCharacter = new List<string>();
        if (targetAcct.HasValue && targetChar.HasValue && !string.IsNullOrWhiteSpace(options.ConfigRootPath))
        {
            string acctDir = Path.Combine(options.ConfigRootPath, targetAcct.Value.ToString(CultureInfo.InvariantCulture));
            string charDir = Path.Combine(acctDir, targetChar.Value.ToString(CultureInfo.InvariantCulture));

            foreach (var name in summary.AccountFiles)
            {
                if (!payload.TryGetValue(AccountPrefix + name, out var bytes)) continue;
                WriteAtomic(Path.Combine(acctDir, name), bytes);
                restoredAccount.Add(name);
            }

            if (summary.CharacterFiles.Count > 0)
            {
                // If the archive carries chat layout files, clear stale MessengerDialog*.xml files in the target folder
                // so removed/extra chat windows do not linger alongside the imported layout.
                bool hasChatFiles = false;
                foreach (var name in summary.CharacterFiles)
                    if (name.StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase)) { hasChatFiles = true; break; }
                if (hasChatFiles && Directory.Exists(charDir))
                {
                    foreach (var existing in Directory.EnumerateFiles(charDir, "*.xml", SearchOption.TopDirectoryOnly))
                    {
                        string existingName = Path.GetFileName(existing);
                        if (existingName.StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase))
                            File.Delete(existing);
                    }
                }

                foreach (var name in summary.CharacterFiles)
                {
                    if (!payload.TryGetValue(CharacterPrefix + name, out var bytes)) continue;
                    WriteAtomic(Path.Combine(charDir, name), bytes);
                    restoredCharacter.Add(name);
                }
            }
        }

        return new SettingsImportResult(
            backupPath,
            restoredCfg,
            restoredGameOpt,
            importedKeybinds,
            restoredAccount,
            restoredCharacter,
            targetAcct,
            targetChar);
    }

    static string FindFallbackKeybindsFile(SettingsExportOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigRootPath)) return null;
        if (options.AccountId.HasValue && options.CharacterId.HasValue)
        {
            string charFile = Path.Combine(
                options.ConfigRootPath,
                options.AccountId.Value.ToString(CultureInfo.InvariantCulture),
                options.CharacterId.Value.ToString(CultureInfo.InvariantCulture),
                KeybindsXmlEntry);
            if (File.Exists(charFile)) return charFile;
        }
        string rootFile = Path.Combine(options.ConfigRootPath, KeybindsXmlEntry);
        return File.Exists(rootFile) ? rootFile : null;
    }

    static string BuildUniqueBackupPath(string backupDir)
    {
        string stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        string candidate = Path.Combine(backupDir, $"settings-backup-{stamp}.zip");
        int n = 1;
        while (File.Exists(candidate))
            candidate = Path.Combine(backupDir, $"settings-backup-{stamp}-{n++}.zip");
        return candidate;
    }

    static void WriteAtomic(string destinationPath, byte[] bytes)
    {
        string full = Path.GetFullPath(destinationPath);
        string dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = full + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, full, overwrite: true);
    }

    static Dictionary<string, byte[]> ReadSource(string sourcePath, out string error)
    {
        error = null;
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (Directory.Exists(sourcePath))
        {
            string rootFull = Path.GetFullPath(sourcePath);
            ReadDirectoryFlat(rootFull, "", map, ref error);
            if (error != null) return null;
            string acctDir = Path.Combine(rootFull, "account");
            if (Directory.Exists(acctDir))
            {
                if (IsSymlink(acctDir)) { error = "Archive contains a symlinked account folder."; return null; }
                ReadDirectoryFlat(acctDir, AccountPrefix, map, ref error);
                if (error != null) return null;
            }
            string charDir = Path.Combine(rootFull, "character");
            if (Directory.Exists(charDir))
            {
                if (IsSymlink(charDir)) { error = "Archive contains a symlinked character folder."; return null; }
                ReadDirectoryFlat(charDir, CharacterPrefix, map, ref error);
                if (error != null) return null;
            }
            return map;
        }

        if (!File.Exists(sourcePath))
        {
            error = "Selected archive or folder does not exist.";
            return null;
        }

        using var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
            if (!TryNormalizeArchiveEntry(entry.FullName, out string normalized))
            {
                error = $"Unsafe or unsupported archive entry: {entry.FullName}";
                return null;
            }
            using var ms = new MemoryStream();
            using var es = entry.Open();
            es.CopyTo(ms);
            map[normalized] = ms.ToArray();
        }
        return map;
    }

    static void ReadDirectoryFlat(string dir, string prefix, Dictionary<string, byte[]> map, ref string error)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
        {
            if (IsSymlink(file)) { error = $"Archive contains a symlinked file: {Path.GetFileName(file)}"; return; }
            string candidate = prefix + Path.GetFileName(file);
            if (!TryNormalizeArchiveEntry(candidate, out string normalized)) continue;
            map[normalized] = File.ReadAllBytes(file);
        }
    }

    static bool IsSymlink(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    static SettingsArchiveSummary Summarize(Dictionary<string, byte[]> payload)
    {
        if (payload == null || payload.Count == 0)
            return Invalid("Archive is empty.");

        int version = CurrentFormatVersion;
        string exportedUtc = "";
        ulong? srcAcct = null;
        ulong? srcChar = null;

        if (payload.TryGetValue(ManifestFileName, out var manifestBytes))
        {
            var m = JsonSerializer.Deserialize<ManifestDto>(manifestBytes);
            if (m != null)
            {
                if (m.FormatVersion > CurrentFormatVersion)
                    return Invalid($"Unsupported archive version {m.FormatVersion}.");
                version = m.FormatVersion > 0 ? m.FormatVersion : CurrentFormatVersion;
                exportedUtc = m.ExportedUtc ?? "";
                if (ulong.TryParse(m.SourceAccountId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong a)) srcAcct = a;
                if (ulong.TryParse(m.SourceCharacterId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong c)) srcChar = c;
            }
        }

        bool hasCfg = payload.ContainsKey(SettingsCfgEntry);
        bool hasGameOpt = payload.ContainsKey(GameOptionXmlEntry);
        int keybinds = payload.TryGetValue(KeybindsXmlEntry, out var kbBytes)
            ? ParseKeybindsXml(System.Text.Encoding.UTF8.GetString(kbBytes)).Count
            : 0;

        var accountFiles = new List<string>();
        var characterFiles = new List<string>();
        foreach (var k in payload.Keys)
        {
            if (k.StartsWith(AccountPrefix, StringComparison.Ordinal))
                accountFiles.Add(k.Substring(AccountPrefix.Length));
            else if (k.StartsWith(CharacterPrefix, StringComparison.Ordinal))
                characterFiles.Add(k.Substring(CharacterPrefix.Length));
        }
        accountFiles.Sort(StringComparer.OrdinalIgnoreCase);
        characterFiles.Sort(StringComparer.OrdinalIgnoreCase);

        if (!hasCfg && !hasGameOpt && keybinds == 0 && accountFiles.Count == 0 && characterFiles.Count == 0)
            return Invalid("Archive contains no MS2Godot settings files.");

        return new SettingsArchiveSummary(
            Valid: true,
            Error: null,
            FormatVersion: version,
            ExportedUtc: exportedUtc,
            SourceAccountId: srcAcct,
            SourceCharacterId: srcChar,
            HasSettingsCfg: hasCfg,
            HasGameOptionXml: hasGameOpt,
            KeybindCount: keybinds,
            AccountFiles: accountFiles,
            CharacterFiles: characterFiles);
    }

    static SettingsArchiveSummary Invalid(string reason) => new(
        Valid: false,
        Error: reason,
        FormatVersion: 0,
        ExportedUtc: "",
        SourceAccountId: null,
        SourceCharacterId: null,
        HasSettingsCfg: false,
        HasGameOptionXml: false,
        KeybindCount: 0,
        AccountFiles: Array.Empty<string>(),
        CharacterFiles: Array.Empty<string>());

    /// <summary>Validates and normalizes a zip/folder entry path; rejects traversal, absolute paths, and unexpected files.</summary>
    public static bool TryNormalizeArchiveEntry(string rawPath, out string normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(rawPath)) return false;
        string p = rawPath.Replace('\\', '/');
        if (p.StartsWith('/') || p.Contains("..", StringComparison.Ordinal) || p.Contains(':', StringComparison.Ordinal))
            return false;

        if (string.Equals(p, ManifestFileName, StringComparison.OrdinalIgnoreCase)) { normalized = ManifestFileName; return true; }
        if (string.Equals(p, SettingsCfgEntry, StringComparison.OrdinalIgnoreCase)) { normalized = SettingsCfgEntry; return true; }
        if (string.Equals(p, GameOptionXmlEntry, StringComparison.OrdinalIgnoreCase)) { normalized = GameOptionXmlEntry; return true; }
        if (string.Equals(p, KeybindsXmlEntry, StringComparison.OrdinalIgnoreCase)) { normalized = KeybindsXmlEntry; return true; }

        if (p.StartsWith(AccountPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string leaf = p.Substring(AccountPrefix.Length);
            if (IsSafeLeafXmlName(leaf) && !IsInternalHelperFile(leaf))
            {
                normalized = AccountPrefix + leaf;
                return true;
            }
            return false;
        }
        if (p.StartsWith(CharacterPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string leaf = p.Substring(CharacterPrefix.Length);
            if (IsSafeLeafXmlName(leaf) && !IsInternalHelperFile(leaf))
            {
                normalized = CharacterPrefix + leaf;
                return true;
            }
            return false;
        }
        return false;
    }

    static bool IsInternalHelperFile(string fileName) =>
        string.Equals(fileName, PendingKeybindsFileName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(fileName, KeybindsXmlEntry, StringComparison.OrdinalIgnoreCase);

    static bool IsSafeLeafXmlName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128) return false;
        if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.Contains("..", StringComparison.Ordinal)) return false;
        if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return false;
        for (int i = 0; i < name.Length; i++)
            if (char.IsControl(name[i])) return false;
        return true;
    }
}
