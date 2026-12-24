using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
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
    IReadOnlyList<string> CharacterFiles)
{
    /// <summary>The string key of <see cref="Error"/> when the player's language has a text for it, else null.</summary>
    public string ErrorKey { get; init; }
}

/// <summary>Inputs for exporting settings, keybinds, options and optional per-character layout files.</summary>
public sealed record SettingsExportOptions(
    string SettingsCfgPath,
    string GameOptionXmlPath,
    string ConfigRootPath,
    ulong? AccountId = null,
    ulong? CharacterId = null,
    IReadOnlyList<KeyBindEntry> Keybinds = null)
{
    /// <summary>What a settings profile leaves out (<see cref="SettingsProfiles"/>); null for a backup, which holds everything.</summary>
    public ProfileParts Profile { get; init; }
}

/// <summary>Outcome of <see cref="SettingsArchive.Export"/>.</summary>
public sealed record SettingsExportResult(
    string DestinationPath,
    bool IsZip,
    int FileCount,
    int KeybindCount,
    int AccountFileCount,
    int CharacterFileCount)
{
    /// <summary>Names of the install's files that do not read and stayed out: an archive with one of them could not be imported.</summary>
    public IReadOnlyList<string> Skipped { get; init; } = Array.Empty<string>();
}

/// <summary>Inputs for importing a settings archive (zip or folder) after backing up the current set.</summary>
public sealed record SettingsImportOptions(
    string SettingsCfgPath,
    string GameOptionXmlPath,
    string ConfigRootPath,
    string BackupDirectoryPath,
    ulong? TargetAccountId = null,
    ulong? TargetCharacterId = null,
    IReadOnlyList<KeyBindEntry> CurrentKeybinds = null)
{
    /// <summary>The character <see cref="CurrentKeybinds"/> belong to: the backup of another character's files holds that
    /// character's stored keys instead. Null when nobody is in the game.</summary>
    public (ulong AccountId, ulong CharacterId)? KeybindsOwner { get; init; }
    /// <summary>The archive is a settings profile: what it leaves out stays as the player has it now. Null for a backup.</summary>
    public ProfileParts Profile { get; init; }
}

/// <summary>Outcome of <see cref="SettingsArchive.Import"/>.</summary>
public sealed record SettingsImportResult(
    string BackupPath,
    bool RestoredSettingsCfg,
    bool RestoredGameOptionXml,
    IReadOnlyList<KeyBindEntry> ImportedKeybinds,
    IReadOnlyList<string> RestoredAccountFiles,
    IReadOnlyList<string> RestoredCharacterFiles,
    ulong? TargetAccountId,
    ulong? TargetCharacterId)
{
    /// <summary>What the imported settings still wait for; set by the game after it put the others in force.</summary>
    public SettingsWait Waits { get; init; }
    /// <summary>The display until the import, when the imported one is another: the player is asked to keep it, else it goes
    /// back to this. Null when the display stayed as it was.</summary>
    public GraphicOptionPage.DisplayState? DisplayBefore { get; init; }
}

/// <summary>
/// Pure-C# settings export and import (no Godot dependency): bundles sanitized <c>settings.cfg</c> (without
/// <c>[paths]</c>), sanitized <c>GameOption.xml</c> (without login username/character identity in <c>&lt;connect&gt;</c>),
/// keyboard + gamepad keybinds (<c>keybinds.xml</c>), and optional per-character UI layout / chat tabs / options
/// (<c>character/*.xml</c>, <c>account/*.xml</c>) into either a single <c>.zip</c> archive or a directory.
/// Import validates the manifest and every payload before writing anything, preserves the target install's local
/// <c>[paths]</c> and <c>&lt;connect&gt;</c> identity, backs up the current set first, writes via temp+rename, and
/// rolls back all touched files if any write fails.
/// </summary>
public static class SettingsArchive
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Whether the keys in force are the ones to export, back up or replace: those of the character who is in the
    /// game, so not when the files are another character's.</summary>
    public static bool KeysInForceAreOf(ulong? accountId, ulong? characterId, (ulong AccountId, ulong CharacterId)? active) =>
        accountId is not { } account || characterId is not { } character || active is not { } a || a == (account, character);
    /// <summary>Every window that was ever moved has a file, so an own archive can hold some hundred.</summary>
    public const int MaxEntries = 1024;
    public const int MaxSingleFileBytes = 2 * 1024 * 1024;
    public const int MaxTotalBytes = 16 * 1024 * 1024;

    public const string ManifestFileName = "manifest.json";
    public const string SettingsCfgEntry = "settings.cfg";
    public const string GameOptionXmlEntry = "GameOption.xml";
    public const string KeybindsXmlEntry = "keybinds.xml";
    public const string PendingKeybindsFileName = "pending_keybinds.xml";
    const string AccountPrefix = "account/";
    const string CharacterPrefix = "character/";

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    static readonly HashSet<string> ConnectIdentityAttrs = new(StringComparer.OrdinalIgnoreCase)
    {
        "UserName", "CharName", "CharSN", "CharList", "WorldName", "Channel",
    };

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

    /// <summary>The files the manifest in an export folder lists, by their entry names: what an earlier export wrote there. A
    /// folder without a readable manifest has none, and a name an export never writes is left out.</summary>
    static List<string> ListedFiles(string folder)
    {
        var names = new List<string>();
        ManifestDto m;
        try
        {
            string path = Path.Combine(folder, ManifestFileName);
            if (!File.Exists(path)) return names;
            m = JsonSerializer.Deserialize<ManifestDto>(File.ReadAllBytes(path), JsonOptions);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return names; }
        if (m == null) return names;
        if (m.HasSettingsCfg) names.Add(SettingsCfgEntry);
        if (m.HasGameOptionXml) names.Add(GameOptionXmlEntry);
        if (m.KeybindCount > 0) names.Add(KeybindsXmlEntry);
        foreach (var (prefix, files) in new[] { (AccountPrefix, m.AccountFiles), (CharacterPrefix, m.CharacterFiles) })
            foreach (string f in files ?? new List<string>())
                if (TryNormalizeArchiveEntry(prefix + f, out string name)) names.Add(name);
        return names;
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
    public static List<KeyBindEntry> ParseKeybindsXml(string xml) =>
        TryParseKeybindsXmlStrict(xml, out var list, out _) ? list : new List<KeyBindEntry>();

    static bool TryParseKeybindsXmlStrict(string xml, out List<KeyBindEntry> list, out string error)
    {
        list = new List<KeyBindEntry>();
        error = null;
        if (string.IsNullOrWhiteSpace(xml))
        {
            error = "keybinds.xml is empty.";
            return false;
        }
        if (!TryParseSecureXml(xml, out var doc, out error))
        {
            error = "Invalid keybinds.xml: " + error;
            return false;
        }
        var root = doc.Root;
        if (root == null || !string.Equals(root.Name.LocalName, "KeyBinds", StringComparison.OrdinalIgnoreCase))
        {
            error = "keybinds.xml root element must be <KeyBinds>.";
            return false;
        }
        foreach (var el in root.Elements())
        {
            if (!string.Equals(el.Name.LocalName, "key", StringComparison.OrdinalIgnoreCase))
            {
                error = $"Unexpected element <{el.Name.LocalName}> in keybinds.xml.";
                return false;
            }
            if (!int.TryParse((string)el.Attribute("keyCode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
            {
                error = "keybinds.xml entry is missing a valid integer keyCode.";
                return false;
            }
            int.TryParse((string)el.Attribute("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type);
            long.TryParse((string)el.Attribute("code"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long code);
            int.TryParse((string)el.Attribute("slot"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot);
            int.TryParse((string)el.Attribute("priority"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int priority);
            list.Add(new KeyBindEntry(key, type, code, slot, priority));
        }
        return true;
    }

    /// <summary>
    /// Exports sanitized settings, keybinds, GameOption.xml and optional per-character/account files into either a
    /// <c>.zip</c> file (when <paramref name="destinationPath"/> ends with <c>.zip</c>) or a directory.
    /// Never exports <c>[paths]</c> from <c>settings.cfg</c> or login/character identity attributes from
    /// <c>GameOption.xml</c>'s <c>&lt;connect&gt;</c> element.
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
        var skipped = new List<string>();

        // a profile of an install without a file of its own yet holds that nothing is set
        bool cfgThere = !string.IsNullOrWhiteSpace(options.SettingsCfgPath) && File.Exists(options.SettingsCfgPath);
        if (cfgThere || options.Profile != null)
        {
            string rawCfg = cfgThere ? File.ReadAllText(options.SettingsCfgPath, Encoding.UTF8) : "";
            string sanitizedCfg = StripPathsSection(rawCfg, options.Profile);
            if (options.Profile != null || !string.IsNullOrWhiteSpace(sanitizedCfg))
            {
                entries.Add((SettingsCfgEntry, StrictUtf8.GetBytes(sanitizedCfg)));
                hasSettingsCfg = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(options.GameOptionXmlPath) && File.Exists(options.GameOptionXmlPath))
        {
            byte[] rawXml = File.ReadAllBytes(options.GameOptionXmlPath);
            if (IsImportableXml(rawXml, "ms2"))
            {
                entries.Add((GameOptionXmlEntry, SanitizeGameOptionXml(rawXml)));
                hasGameOptionXml = true;
            }
            else skipped.Add(GameOptionXmlEntry);
        }

        // Keybinds: prefer live KeyTable snapshot; otherwise fall back to any stored keybinds.xml for this character or config root.
        if (options.Profile is { Keys: false }) { }
        else if (options.Keybinds != null && options.Keybinds.Count > 0)
        {
            string xml = SerializeKeybindsXml(options.Keybinds);
            entries.Add((KeybindsXmlEntry, StrictUtf8.GetBytes(xml)));
            keybindCount = options.Keybinds.Count;
        }
        else if (FindFallbackKeybindsFile(options) is { } fallbackPath && File.Exists(fallbackPath))
        {
            string xml = File.ReadAllText(fallbackPath);
            if (TryParseKeybindsXmlStrict(xml, out var parsed, out _) && parsed.Count > 0)
            {
                entries.Add((KeybindsXmlEntry, StrictUtf8.GetBytes(xml)));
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
                    byte[] bytes = File.ReadAllBytes(f);
                    if (!IsImportableXml(bytes))
                    {
                        skipped.Add(name);
                        continue;
                    }
                    entries.Add((AccountPrefix + name, bytes));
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
                    byte[] bytes = File.ReadAllBytes(f);
                    if (!IsImportableXml(bytes))
                    {
                        skipped.Add(name);
                        continue;
                    }
                    entries.Add((CharacterPrefix + name, bytes));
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
            AtomicFile.Write(destinationPath, fs =>
            {
                using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true);
                foreach (var (entryPath, bytes) in entries)
                {
                    var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
                    using var es = entry.Open();
                    es.Write(bytes, 0, bytes.Length);
                }
            });
        }
        else
        {
            string full = Path.GetFullPath(destinationPath);
            Directory.CreateDirectory(full);
            var old = ListedFiles(full);
            foreach (var (entryPath, bytes) in entries)
            {
                // the manifest is the last: the files of the export before go while its own still lists them
                if (entryPath == ManifestFileName)
                    foreach (string stale in old.Where(o => !entries.Any(e => string.Equals(e.EntryPath, o, StringComparison.OrdinalIgnoreCase))))
                        File.Delete(OutPath(stale));
                AtomicFile.Write(OutPath(entryPath), bytes);
            }
            string OutPath(string entryPath) => Path.Combine(full, entryPath.Replace('/', Path.DirectorySeparatorChar));
        }

        return new SettingsExportResult(destinationPath, isZip, entries.Count, keybindCount, accountFiles.Count, characterFiles.Count)
        {
            Skipped = skipped,
        };
    }

    /// <summary>True for a file the import takes: within the size limit, UTF-8, XML without a DTD, with the root it must have.</summary>
    static bool IsImportableXml(byte[] bytes, string root = null)
    {
        if (bytes.Length > MaxSingleFileBytes) return false;
        try
        {
            return TryParseSecureXml(DecodeText(bytes), out var doc, out _)
                && (root == null || string.Equals(doc.Root.Name.LocalName, root, StringComparison.OrdinalIgnoreCase));
        }
        catch (DecoderFallbackException) { return false; }
    }

    /// <summary>Inspects and strictly validates a zip archive or folder without modifying any local settings.</summary>
    public static SettingsArchiveSummary Inspect(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return Invalid("No source path provided.");
        try
        {
            if (IsForeign(sourcePath)) return Invalid(NotOursText) with { ErrorKey = NotOursKey };
            var payload = ReadSource(sourcePath, out string error);
            if (error != null) return Invalid(error);
            return ValidateAndSummarize(payload, out _);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return Invalid(ex.Message);
        }
    }

    /// <summary>
    /// Validates the entire archive before touching disk, backs up the current set to
    /// <see cref="SettingsImportOptions.BackupDirectoryPath"/>, merges imported settings while preserving the target
    /// install's local <c>[paths]</c> and <c>&lt;connect&gt;</c> identity, writes atomically via temp+rename, and rolls
    /// back all touched files if any write fails.
    /// </summary>
    public static SettingsImportResult Import(string sourcePath, SettingsImportOptions options)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source path is required.", nameof(sourcePath));
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.BackupDirectoryPath))
            throw new ArgumentException("Backup directory path is required.", nameof(options));

        // Phase 1: Read and strictly validate the entire archive BEFORE touching any file on disk.
        if (IsForeign(sourcePath)) throw new InvalidDataException(NotOursText);
        var payload = ReadSource(sourcePath, out string error);
        if (error != null) throw new InvalidDataException(error);
        var summary = ValidateAndSummarize(payload, out var importedKeybinds);
        if (!summary.Valid) throw new InvalidDataException(summary.Error);

        // Determine target character: explicit target wins, else archive's source character (if any).
        ulong? targetAcct = options.TargetAccountId ?? summary.SourceAccountId;
        ulong? targetChar = options.TargetCharacterId ?? summary.SourceCharacterId;
        if (!targetAcct.HasValue || !targetChar.HasValue)
        {
            targetAcct = null;
            targetChar = null;
        }

        // Phase 2: Prepare all final merged file bytes and planned deletions in memory.
        var plannedWrites = new List<(string Path, byte[] Bytes)>();
        var plannedDeletes = new List<string>();
        bool restoredCfg = false;
        bool restoredGameOpt = false;
        string gameOptionPath = null;
        var restoredAccount = new List<string>();
        var restoredCharacter = new List<string>();

        if (payload.TryGetValue(SettingsCfgEntry, out var cfgBytes) && !string.IsNullOrWhiteSpace(options.SettingsCfgPath))
        {
            string existingCfg = File.Exists(options.SettingsCfgPath) ? File.ReadAllText(options.SettingsCfgPath, Encoding.UTF8) : "";
            string importedCfg = DecodeText(cfgBytes);
            string mergedCfg = MergeSettingsCfgPreservingPaths(existingCfg, importedCfg, options.Profile);
            plannedWrites.Add((Path.GetFullPath(options.SettingsCfgPath), StrictUtf8.GetBytes(mergedCfg)));
            restoredCfg = true;
        }

        if (payload.TryGetValue(GameOptionXmlEntry, out var gameOptBytes) && !string.IsNullOrWhiteSpace(options.GameOptionXmlPath))
        {
            byte[] existingGameOpt = File.Exists(options.GameOptionXmlPath) ? File.ReadAllBytes(options.GameOptionXmlPath) : null;
            byte[] mergedGameOpt = MergeGameOptionXmlPreservingConnect(existingGameOpt, gameOptBytes);
            gameOptionPath = Path.GetFullPath(options.GameOptionXmlPath);
            plannedWrites.Add((gameOptionPath, mergedGameOpt));
            restoredGameOpt = true;
        }

        if (targetAcct.HasValue && targetChar.HasValue && !string.IsNullOrWhiteSpace(options.ConfigRootPath))
        {
            string acctDir = Path.Combine(options.ConfigRootPath, targetAcct.Value.ToString(CultureInfo.InvariantCulture));
            string charDir = Path.Combine(acctDir, targetChar.Value.ToString(CultureInfo.InvariantCulture));

            foreach (var name in summary.AccountFiles)
            {
                if (!payload.TryGetValue(AccountPrefix + name, out var bytes)) continue;
                plannedWrites.Add((Path.GetFullPath(Path.Combine(acctDir, name)), bytes));
                restoredAccount.Add(name);
            }

            if (summary.CharacterFiles.Count > 0)
            {
                bool hasChatFiles = false;
                foreach (var name in summary.CharacterFiles)
                    if (name.StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase)) { hasChatFiles = true; break; }
                if (hasChatFiles && Directory.Exists(charDir))
                {
                    foreach (var existing in Directory.EnumerateFiles(charDir, "*.xml", SearchOption.TopDirectoryOnly))
                    {
                        string existingName = Path.GetFileName(existing);
                        if (existingName.StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase))
                            plannedDeletes.Add(Path.GetFullPath(existing));
                    }
                }

                foreach (var name in summary.CharacterFiles)
                {
                    if (!payload.TryGetValue(CharacterPrefix + name, out var bytes)) continue;
                    plannedWrites.Add((Path.GetFullPath(Path.Combine(charDir, name)), bytes));
                    restoredCharacter.Add(name);
                }
            }
        }

        // Phase 3: Always back up the current set first before overwriting anything.
        Directory.CreateDirectory(options.BackupDirectoryPath);
        string backupPath = BuildUniqueBackupPath(options.BackupDirectoryPath);
        Export(backupPath, new SettingsExportOptions(
            options.SettingsCfgPath,
            options.GameOptionXmlPath,
            options.ConfigRootPath,
            targetAcct,
            targetChar,
            KeysInForceAreOf(targetAcct, targetChar, options.KeybindsOwner) ? options.CurrentKeybinds : null));

        // A settings.cfg that does not parse whole is in the backup only as far as it could be read: keep the file itself too.
        if (restoredCfg && File.Exists(options.SettingsCfgPath))
        {
            ReadableSections(File.ReadAllText(options.SettingsCfgPath, Encoding.UTF8), out bool damaged);
            if (damaged) AtomicFile.KeepDamaged(options.SettingsCfgPath);
        }

        // The backup leaves out an xml file that does not read: keep the ones that are written over or deleted beside them.
        foreach (var path in plannedDeletes.Concat(plannedWrites.Select(static w => w.Path)))
            if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
                && !IsImportableXml(File.ReadAllBytes(path), path == gameOptionPath ? "ms2" : null))
                AtomicFile.KeepDamaged(path);

        // Phase 4: Snapshot exact pre-import bytes of every touched path for atomic rollback on failure.
        var rollback = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var path in plannedDeletes)
            if (!rollback.ContainsKey(path) && File.Exists(path)) rollback[path] = File.ReadAllBytes(path);
        foreach (var (path, _) in plannedWrites)
            if (!rollback.ContainsKey(path)) rollback[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;

        try
        {
            foreach (var delPath in plannedDeletes)
                if (File.Exists(delPath)) File.Delete(delPath);

            foreach (var (writePath, bytes) in plannedWrites)
                AtomicFile.Write(writePath, bytes);
        }
        catch
        {
            foreach (var (path, oldBytes) in rollback)
            {
                try
                {
                    if (oldBytes != null) AtomicFile.Write(path, oldBytes);
                    else if (File.Exists(path)) File.Delete(path);
                }
                catch { }
            }
            throw;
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

    // ---- settings.cfg sanitization, validation, and [paths] preservation -------------------------------------------

    static bool TryValidateSettingsCfg(byte[] bytes, out string text, out string error)
    {
        text = null;
        error = null;
        try
        {
            text = DecodeText(bytes);
        }
        catch (DecoderFallbackException)
        {
            error = "settings.cfg is not valid UTF-8 text.";
            return false;
        }
        if (text.IndexOf('\0') >= 0)
        {
            error = "settings.cfg contains NUL bytes.";
            return false;
        }
        if (!TryParseIniSections(text, out var sections, out error))
        {
            error = "settings.cfg has invalid syntax: " + error;
            return false;
        }
        foreach (var (section, lines) in sections)
        {
            if (!ConfigSalvage.IsPlainSection(section))
            {
                error = $"settings.cfg has an unsupported section name: [{Shorten(section)}].";
                return false;
            }
            foreach (var line in lines)
            {
                if (ConfigSalvage.TryPlainEntry(line, out _)) continue;
                error = $"settings.cfg has an unsupported value in [{section}]: {Shorten(line)}";
                return false;
            }
        }
        return true;
    }

    static string Shorten(string text) => text.Length <= 60 ? text : text[..60] + "...";

    /// <summary>The entries of an own settings.cfg that go into an archive: those the import takes. No setting is saved as anything
    /// else, so what stays out was typed into the file by hand.</summary>
    static List<(string Section, List<string> Lines)> PlainSections(List<(string Section, List<string> Lines)> sections)
    {
        var plain = new List<(string Section, List<string> Lines)>();
        foreach (var (section, lines) in sections)
        {
            if (!ConfigSalvage.IsPlainSection(section)) continue;
            var kept = new List<string>();
            foreach (var line in lines)
                if (ConfigSalvage.TryPlainEntry(line, out string entry)) kept.Add(entry);
            plain.Add((section, kept));
        }
        return plain;
    }

    static bool TryParseIniSections(string text, out List<(string Section, List<string> Lines)> sections, out string error)
    {
        sections = new List<(string, List<string>)>();
        error = null;
        string currentSection = "";
        List<string> currentLines = null;
        int lineNo = 0;

        using var sr = new StringReader(text ?? "");
        string line;
        while ((line = sr.ReadLine()) != null)
        {
            lineNo++;
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
                continue;
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length >= 3)
            {
                currentSection = trimmed[1..^1].Trim();
                if (currentSection.Length == 0 || currentSection.IndexOfAny(new[] { '[', ']' }) >= 0)
                {
                    error = $"invalid section header at line {lineNo}.";
                    return false;
                }
                currentLines = FindOrCreateSection(sections, currentSection);
                continue;
            }
            int eq = trimmed.IndexOf('=');
            if (eq <= 0 || currentLines == null)
            {
                error = $"expected key=value inside a section at line {lineNo}.";
                return false;
            }
            currentLines.Add(trimmed);
        }
        return true;
    }

    static List<string> FindOrCreateSection(List<(string Section, List<string> Lines)> sections, string name)
    {
        for (int i = 0; i < sections.Count; i++)
            if (string.Equals(sections[i].Section, name, StringComparison.OrdinalIgnoreCase))
                return sections[i].Lines;
        var list = new List<string>();
        sections.Add((name, list));
        return list;
    }

    static string StripPathsSection(string rawCfg, ProfileParts profile)
    {
        var sections = PlainSections(ReadableSections(rawCfg, out _));
        if (profile != null)
            foreach (var (section, lines) in sections) lines.RemoveAll(line => profile.LeavesOut(section, KeyOf(line)));
        return FormatIniSections(sections, includePaths: false);
    }

    static string KeyOf(string line) => line[..line.IndexOf('=')].TrimEnd();

    /// <summary>The sections of the install's own settings.cfg: all of them, or (<paramref name="damaged"/>) the entries that
    /// can still be read when the file does not parse whole.</summary>
    static List<(string Section, List<string> Lines)> ReadableSections(string rawCfg, out bool damaged)
    {
        damaged = rawCfg.IndexOf('\0') >= 0 || !TryParseIniSections(rawCfg, out _, out _);
        if (!damaged)
        {
            TryParseIniSections(rawCfg, out var whole, out _);
            return whole;
        }
        var kept = new List<(string Section, List<string> Lines)>();
        ConfigSalvage.Read(rawCfg, (section, entry) =>
        {
            if (section.Length == 0 || section.AsSpan().IndexOfAny('[', ']') >= 0 || !ConfigSalvage.IsWholeLine(entry)) return false;
            FindOrCreateSection(kept, section).Add(entry);
            return true;
        });
        return kept;
    }

    static string MergeSettingsCfgPreservingPaths(string existingTargetCfg, string importedCfg, ProfileParts profile)
    {
        var merged = new List<(string Section, List<string> Lines)>();
        foreach (var (sec, lines) in ReadableSections(existingTargetCfg, out _))
            if (string.Equals(sec, "paths", StringComparison.OrdinalIgnoreCase) && lines.Count > 0)
                merged.Add((sec, new List<string>(lines)));
        if (TryParseIniSections(importedCfg, out var importedSections, out _))
        {
            foreach (var (sec, lines) in PlainSections(importedSections))
                if (!string.Equals(sec, "paths", StringComparison.OrdinalIgnoreCase) && lines.Count > 0)
                    merged.Add((sec, new List<string>(lines)));
        }
        if (profile != null)
        {
            foreach (var (sec, lines) in merged) lines.RemoveAll(line => profile.LeavesOut(sec, KeyOf(line)));
            foreach (var (sec, lines) in PlainSections(ReadableSections(existingTargetCfg, out _)))
                foreach (var line in lines)
                    if (profile.LeavesOut(sec, KeyOf(line))) FindOrCreateSection(merged, sec).Add(line);
        }
        KeepNewsSeen(merged, existingTargetCfg);
        return FormatIniSections(merged, includePaths: true);
    }

    /// <summary>An older backup does not show the update notes again that this install's player has read.</summary>
    static void KeepNewsSeen(List<(string Section, List<string> Lines)> merged, string existingTargetCfg)
    {
        static bool IsNews(string line) => KeyOf(line) == ProfileParts.NewsSeenKey;
        static string ValueOf(string line) => line[(line.IndexOf('=') + 1)..].Trim();
        string own = null;
        foreach (var (sec, lines) in PlainSections(ReadableSections(existingTargetCfg, out _)))
            if (sec == ProfileParts.StateSection) own = lines.Find(IsNews) ?? own;
        if (own == null) return;
        var into = FindOrCreateSection(merged, ProfileParts.StateSection);
        string other = into.Find(IsNews);
        if (other != null && string.CompareOrdinal(ValueOf(other), ValueOf(own)) >= 0) return;
        into.RemoveAll(IsNews);
        into.Add(own);
    }

    static string FormatIniSections(List<(string Section, List<string> Lines)> sections, bool includePaths)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (var (sec, lines) in sections)
        {
            if (!includePaths && string.Equals(sec, "paths", StringComparison.OrdinalIgnoreCase)) continue;
            if (lines.Count == 0) continue;
            if (!first) sb.Append('\n');
            first = false;
            sb.Append('[').Append(sec).Append("]\n");
            foreach (var l in lines) sb.Append(l).Append('\n');
        }
        return sb.ToString();
    }

    // ---- GameOption.xml sanitization and <connect> preservation ----------------------------------------------------

    static byte[] SanitizeGameOptionXml(byte[] rawBytes)
    {
        string text = DecodeText(rawBytes);
        if (!TryParseSecureXml(text, out var doc, out string err))
            throw new InvalidDataException("Invalid GameOption.xml: " + err);
        StripConnectIdentity(doc);
        return SerializeXml(doc);
    }

    static byte[] MergeGameOptionXmlPreservingConnect(byte[] existingTargetBytes, byte[] importedBytes)
    {
        string importedText = DecodeText(importedBytes);
        if (!TryParseSecureXml(importedText, out var importedDoc, out string err))
            throw new InvalidDataException("Invalid imported GameOption.xml: " + err);

        StripConnectIdentity(importedDoc);

        if (existingTargetBytes != null && existingTargetBytes.Length > 0)
        {
            try
            {
                string existingText = DecodeText(existingTargetBytes);
                if (TryParseSecureXml(existingText, out var existingDoc, out _)
                    && existingDoc.Root?.Element("connect") is { } existingConnect
                    && importedDoc.Root != null)
                {
                    importedDoc.Root.Elements("connect").Remove();
                    importedDoc.Root.Add(new XElement(existingConnect));
                }
            }
            catch { }
        }

        return SerializeXml(importedDoc);
    }

    static void StripConnectIdentity(XDocument doc)
    {
        if (doc?.Root == null) return;
        foreach (var connect in doc.Root.Elements("connect").ToList())
        {
            foreach (var attr in connect.Attributes().ToList())
            {
                if (ConnectIdentityAttrs.Contains(attr.Name.LocalName))
                    attr.Remove();
            }
            if (!connect.HasAttributes && !connect.HasElements)
                connect.Remove();
        }
    }

    /// <summary>A file's bytes as strict UTF-8 text without a leading byte order mark. The files written with XDocument.Save on
    /// a stream (the blocked list, the group chat windows) and those saved in a text editor start with one, and neither the XML
    /// reader on a string nor the settings.cfg section parser skips it.</summary>
    static string DecodeText(ReadOnlySpan<byte> bytes) =>
        StrictUtf8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);

    static byte[] SerializeXml(XDocument doc) =>
        StrictUtf8.GetBytes((doc.Declaration != null ? doc.Declaration + "\n" : "") + doc.Root);

    static bool TryParseSecureXml(string xml, out XDocument doc, out string error)
    {
        doc = null;
        error = null;
        if (string.IsNullOrWhiteSpace(xml))
        {
            error = "XML is empty.";
            return false;
        }
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024,
            };
            using var sr = new StringReader(xml);
            using var reader = XmlReader.Create(sr, settings);
            doc = XDocument.Load(reader, LoadOptions.None);
            if (doc.Root == null)
            {
                error = "XML has no root element.";
                return false;
            }
            return true;
        }
        catch (XmlException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---- File & zip I/O with strict caps and parity ----------------------------------------------------------------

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

    /// <summary>The text for a zip or folder that is not a settings archive of ours, like an original client's Config folder.</summary>
    public const string NotOursKey = "$s_ms2godot_settings_not_ours";

    static string NotOursText => Ms2.Formats.World.GameStrings.OwnFlashText[NotOursKey];

    // A zip or folder without our manifest was not exported here: its files are not looked at one by one, so the player reads
    // that and not the name of the first file we do not know. A zip whose entries leave the folder stays with ReadSource, which
    // names the unsafe entry; one that is missing or does not open does too.
    static bool IsForeign(string sourcePath)
    {
        if (Directory.Exists(sourcePath))
            return !Directory.EnumerateFiles(sourcePath).Any(f => IsManifest(Path.GetFileName(f)));
        if (!File.Exists(sourcePath)) return false;
        using var zip = ZipFile.OpenRead(sourcePath);
        return !zip.Entries.Any(e => IsManifest(e.FullName) || LeavesFolder(e.FullName.Replace('\\', '/')));
    }

    static bool IsManifest(string name) => string.Equals(name, ManifestFileName, StringComparison.OrdinalIgnoreCase);

    static bool LeavesFolder(string p) =>
        p.StartsWith('/') || p.Contains("..", StringComparison.Ordinal) || p.Contains(':', StringComparison.Ordinal);

    static Dictionary<string, byte[]> ReadSource(string sourcePath, out string error)
    {
        error = null;
        // the names of two entries that differ in case only are one file on Windows
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;

        if (Directory.Exists(sourcePath))
        {
            string rootFull = Path.GetFullPath(sourcePath);
            // Reject any unexpected subdirectory under root (only account/ and character/ permitted).
            foreach (var sub in Directory.EnumerateDirectories(rootFull, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(sub);
                if (!string.Equals(name, "account", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(name, "character", StringComparison.OrdinalIgnoreCase))
                {
                    error = $"Unsupported archive subfolder: {name}";
                    return null;
                }
                if (IsSymlink(sub)) { error = $"Archive contains a symlinked folder: {name}"; return null; }
                if (Directory.EnumerateDirectories(sub).Any())
                {
                    error = $"Archive subfolder '{name}' must not contain nested directories.";
                    return null;
                }
            }

            ReadDirectoryFlat(rootFull, "", map, ref totalBytes, ref error);
            if (error != null) return null;

            string acctDir = Path.Combine(rootFull, "account");
            if (Directory.Exists(acctDir))
            {
                ReadDirectoryFlat(acctDir, AccountPrefix, map, ref totalBytes, ref error);
                if (error != null) return null;
            }
            string charDir = Path.Combine(rootFull, "character");
            if (Directory.Exists(charDir))
            {
                ReadDirectoryFlat(charDir, CharacterPrefix, map, ref totalBytes, ref error);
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
        int entryCount = 0;
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
            if (++entryCount > MaxEntries)
            {
                error = $"Archive exceeds maximum entry count ({MaxEntries}).";
                return null;
            }
            if (!TryNormalizeArchiveEntry(entry.FullName, out string normalized))
            {
                error = $"Unsafe or unsupported archive entry: {entry.FullName}";
                return null;
            }
            if (map.ContainsKey(normalized))
            {
                error = $"Duplicate archive entry: {normalized}";
                return null;
            }
            using var es = entry.Open();
            var bytes = ReadBoundedBytes(es, MaxSingleFileBytes, ref totalBytes, out error);
            if (error != null) return null;
            map[normalized] = bytes;
        }
        return map;
    }

    static void ReadDirectoryFlat(string dir, string prefix, Dictionary<string, byte[]> map, ref long totalBytes, ref string error)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
        {
            if (map.Count >= MaxEntries)
            {
                error = $"Archive exceeds maximum entry count ({MaxEntries}).";
                return;
            }
            if (IsSymlink(file)) { error = $"Archive contains a symlinked file: {Path.GetFileName(file)}"; return; }
            string candidate = prefix + Path.GetFileName(file);
            if (!TryNormalizeArchiveEntry(candidate, out string normalized))
            {
                error = $"Unsafe or unsupported archive entry: {candidate}";
                return;
            }
            if (map.ContainsKey(normalized))
            {
                error = $"Duplicate archive entry: {normalized}";
                return;
            }
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = ReadBoundedBytes(fs, MaxSingleFileBytes, ref totalBytes, out error);
            if (error != null) return;
            map[normalized] = bytes;
        }
    }

    static byte[] ReadBoundedBytes(Stream stream, int maxFileBytes, ref long totalBytes, out string error)
    {
        error = null;
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int fileBytes = 0;
        while (true)
        {
            int read = stream.Read(buf, 0, buf.Length);
            if (read == 0) break;
            fileBytes += read;
            totalBytes += read;
            if (fileBytes > maxFileBytes)
            {
                error = $"Archive entry exceeds maximum size ({maxFileBytes} bytes).";
                return null;
            }
            if (totalBytes > MaxTotalBytes)
            {
                error = $"Archive exceeds maximum total uncompressed size ({MaxTotalBytes} bytes).";
                return null;
            }
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    static bool IsSymlink(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    static SettingsArchiveSummary ValidateAndSummarize(Dictionary<string, byte[]> payload, out List<KeyBindEntry> parsedKeybinds)
    {
        parsedKeybinds = new List<KeyBindEntry>();
        if (payload == null || payload.Count == 0)
            return Invalid("Archive is empty.");

        // 1) Require manifest.json with 1 <= FormatVersion <= CurrentFormatVersion.
        if (!payload.TryGetValue(ManifestFileName, out var manifestBytes))
            return Invalid("Archive is missing manifest.json.");

        ManifestDto m;
        try
        {
            m = JsonSerializer.Deserialize<ManifestDto>(DecodeText(manifestBytes));
        }
        catch (DecoderFallbackException)
        {
            return Invalid("manifest.json is not valid UTF-8.");
        }
        catch (JsonException ex)
        {
            return Invalid("Invalid manifest.json: " + ex.Message);
        }
        if (m == null || m.FormatVersion < 1 || m.FormatVersion > CurrentFormatVersion)
            return Invalid($"Unsupported archive version {m?.FormatVersion ?? 0}.");

        string exportedUtc = m.ExportedUtc ?? "";
        ulong? srcAcct = ulong.TryParse(m.SourceAccountId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong a) ? a : null;
        ulong? srcChar = ulong.TryParse(m.SourceCharacterId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong c) ? c : null;

        // 2) Validate settings.cfg payload (strict UTF-8 + INI syntax).
        bool hasCfg = payload.TryGetValue(SettingsCfgEntry, out var cfgBytes);
        if (hasCfg && !TryValidateSettingsCfg(cfgBytes, out _, out string cfgErr))
            return Invalid(cfgErr);

        // 3) Validate GameOption.xml payload (secure XML parse + <ms2> root).
        bool hasGameOpt = payload.TryGetValue(GameOptionXmlEntry, out var gameOptBytes);
        if (hasGameOpt)
        {
            string xmlText;
            try { xmlText = DecodeText(gameOptBytes); }
            catch (DecoderFallbackException) { return Invalid("GameOption.xml is not valid UTF-8."); }
            if (!TryParseSecureXml(xmlText, out var doc, out string xmlErr))
                return Invalid("Invalid GameOption.xml: " + xmlErr);
            if (!string.Equals(doc.Root?.Name.LocalName, "ms2", StringComparison.OrdinalIgnoreCase))
                return Invalid("GameOption.xml root element must be <ms2>.");
        }

        // 4) Validate keybinds.xml payload strictly.
        if (payload.TryGetValue(KeybindsXmlEntry, out var kbBytes))
        {
            string kbText;
            try { kbText = DecodeText(kbBytes); }
            catch (DecoderFallbackException) { return Invalid("keybinds.xml is not valid UTF-8."); }
            if (!TryParseKeybindsXmlStrict(kbText, out parsedKeybinds, out string kbErr))
                return Invalid(kbErr);
        }

        // 5) Validate every account/*.xml and character/*.xml payload strictly.
        var accountFiles = new List<string>();
        var characterFiles = new List<string>();
        foreach (var (k, bytes) in payload)
        {
            if (k.StartsWith(AccountPrefix, StringComparison.Ordinal))
            {
                string xmlText;
                try { xmlText = DecodeText(bytes); }
                catch (DecoderFallbackException) { return Invalid($"{k} is not valid UTF-8."); }
                if (!TryParseSecureXml(xmlText, out _, out string xmlErr))
                    return Invalid($"Invalid XML in {k}: {xmlErr}");
                accountFiles.Add(k.Substring(AccountPrefix.Length));
            }
            else if (k.StartsWith(CharacterPrefix, StringComparison.Ordinal))
            {
                string xmlText;
                try { xmlText = DecodeText(bytes); }
                catch (DecoderFallbackException) { return Invalid($"{k} is not valid UTF-8."); }
                if (!TryParseSecureXml(xmlText, out _, out string xmlErr))
                    return Invalid($"Invalid XML in {k}: {xmlErr}");
                characterFiles.Add(k.Substring(CharacterPrefix.Length));
            }
        }
        accountFiles.Sort(StringComparer.OrdinalIgnoreCase);
        characterFiles.Sort(StringComparer.OrdinalIgnoreCase);

        if (!hasCfg && !hasGameOpt && parsedKeybinds.Count == 0 && accountFiles.Count == 0 && characterFiles.Count == 0)
            return Invalid("Archive contains no MS2Godot settings files.");

        return new SettingsArchiveSummary(
            Valid: true,
            Error: null,
            FormatVersion: m.FormatVersion,
            ExportedUtc: exportedUtc,
            SourceAccountId: srcAcct,
            SourceCharacterId: srcChar,
            HasSettingsCfg: hasCfg,
            HasGameOptionXml: hasGameOpt,
            KeybindCount: parsedKeybinds.Count,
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
        if (LeavesFolder(p)) return false;

        if (IsManifest(p)) { normalized = ManifestFileName; return true; }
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
            if (char.IsControl(name[i]) || "<>:\"|?*".Contains(name[i])) return false;
        // Windows drops spaces and dots at a name's end, and takes a device's name with any extension as the device
        string stem = name[..^4];
        if (stem.Length == 0 || stem[0] is ' ' or '.' || stem[^1] is ' ' or '.') return false;
        int dot = stem.IndexOf('.');
        return !IsDeviceName((dot < 0 ? stem : stem[..dot]).TrimEnd());
    }

    static bool IsDeviceName(string stem) =>
        stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
        || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && stem[3] is (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3';
}
