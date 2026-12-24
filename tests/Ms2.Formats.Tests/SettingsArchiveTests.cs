using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

[TestFixture]
public sealed class SettingsArchiveTests
{
    string workDir;

    [SetUp]
    public void SetUp()
    {
        workDir = Path.Combine(Path.GetTempPath(), "ms2-settings-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
    }

    static List<KeyBindEntry> SampleKeybinds() => new()
    {
        new KeyBindEntry(0x11, 1, 500001, 0, 1),       // keyboard W -> quick slot 1
        new KeyBindEntry(0x21, 1, 400007, 0, 1),       // keyboard F -> inventory
        new KeyBindEntry(0x9b, 1, 0x30d41, 0, 2),      // gamepad face button
        new KeyBindEntry(0xf0050a, 1, 500002, 0, 2),   // gamepad shoulder+button combine key
    };

    void SeedUserDir(string userRoot, ulong acct, ulong chr)
    {
        string cfg = Path.Combine(userRoot, "settings.cfg");
        string configRoot = Path.Combine(userRoot, "Config");
        string gameOpt = Path.Combine(configRoot, "GameOption.xml");
        string acctDir = Path.Combine(configRoot, acct.ToString());
        string charDir = Path.Combine(acctDir, chr.ToString());
        Directory.CreateDirectory(charDir);

        File.WriteAllText(cfg, "[privacy]\nstreamer_mode=true\n[alerts]\nalert_desktop=true\n");
        File.WriteAllText(gameOpt, "<ms2><option version=\"21\" /><graphic fullscreen=\"0\" /></ms2>");
        File.WriteAllText(Path.Combine(acctDir, "AccountOption.xml"), "<ms2><option version=\"21\" /><community whisper=\"1\" /></ms2>");
        File.WriteAllText(Path.Combine(charDir, "CharacterOption.xml"), "<ms2><option version=\"21\" /><gamepad use=\"1\" /></ms2>");
        File.WriteAllText(Path.Combine(charDir, "InventoryDialog.xml"), "<InventoryDialog><transform x=\"420\" y=\"180\" rateX=\"0.328\" rateY=\"0.25\" /></InventoryDialog>");
        File.WriteAllText(Path.Combine(charDir, "MessengerDialog.xml"), "<MessengerDialog width=\"440\" height=\"260\"><Tab name=\"General\" /><Tab name=\"Raid\" /></MessengerDialog>");
        File.WriteAllText(Path.Combine(charDir, "keySetting_0.xml"), "<KeySetting page=\"0\" />");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExportWipeAndImportRestoresEverythingAndBacksUpCurrentFirst(bool useZip)
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        string backupDir = Path.Combine(userRoot, "backups");
        SeedUserDir(userRoot, 1001, 2002);

        var discovered = SettingsArchive.DiscoverCharacters(configRoot);
        Assert.That(discovered, Has.Count.EqualTo(1));
        Assert.That(discovered[0], Is.EqualTo(new CharacterSlot(1001, 2002, 4)));

        string exportTarget = useZip
            ? Path.Combine(workDir, "export", "my-settings.zip")
            : Path.Combine(workDir, "export", "my-settings-dir");

        var exp = SettingsArchive.Export(exportTarget, new SettingsExportOptions(
            cfgPath, gameOptPath, configRoot, AccountId: 1001, CharacterId: 2002, Keybinds: SampleKeybinds()));

        Assert.That(exp.IsZip, Is.EqualTo(useZip));
        Assert.That(exp.KeybindCount, Is.EqualTo(4));
        Assert.That(exp.AccountFileCount, Is.EqualTo(1));
        Assert.That(exp.CharacterFileCount, Is.EqualTo(4));

        var summary = SettingsArchive.Inspect(exportTarget);
        Assert.That(summary.Valid, Is.True);
        Assert.That(summary.HasSettingsCfg, Is.True);
        Assert.That(summary.HasGameOptionXml, Is.True);
        Assert.That(summary.KeybindCount, Is.EqualTo(4));
        Assert.That(summary.SourceAccountId, Is.EqualTo(1001UL));
        Assert.That(summary.SourceCharacterId, Is.EqualTo(2002UL));
        Assert.That(summary.CharacterFiles, Does.Contain("InventoryDialog.xml").And.Contain("MessengerDialog.xml"));

        // Wipe user:// and place different pre-import state to verify backup captures it before overwrite.
        Directory.Delete(userRoot, recursive: true);
        Directory.CreateDirectory(configRoot);
        File.WriteAllText(cfgPath, "[privacy]\nstreamer_mode=false\n");
        string staleChat = Path.Combine(configRoot, "1001", "2002", "MessengerDialog_99.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(staleChat)!);
        File.WriteAllText(staleChat, "<MessengerDialog><Tab name=\"Stale\" /></MessengerDialog>");

        var preImportKeys = new List<KeyBindEntry> { new(0x11, 1, 999999, 0, 1) };
        var imp = SettingsArchive.Import(exportTarget, new SettingsImportOptions(
            cfgPath, gameOptPath, configRoot, backupDir, TargetAccountId: 1001, TargetCharacterId: 2002, CurrentKeybinds: preImportKeys));

        // Automatic backup created before overwriting and holds the pre-import state.
        Assert.That(File.Exists(imp.BackupPath), Is.True);
        var backupSummary = SettingsArchive.Inspect(imp.BackupPath);
        Assert.That(backupSummary.Valid, Is.True);
        Assert.That(backupSummary.KeybindCount, Is.EqualTo(1));
        using (var bzip = ZipFile.OpenRead(imp.BackupPath))
        {
            using var r = new StreamReader(bzip.GetEntry("settings.cfg")!.Open());
            Assert.That(r.ReadToEnd(), Does.Contain("streamer_mode=false"));
        }

        // Restored global files, keybinds (keyboard + pad), and character layout files.
        Assert.That(imp.RestoredSettingsCfg, Is.True);
        Assert.That(imp.RestoredGameOptionXml, Is.True);
        Assert.That(File.ReadAllText(cfgPath), Does.Contain("streamer_mode=true"));
        Assert.That(File.ReadAllText(gameOptPath), Does.Contain("fullscreen=\"0\""));
        Assert.That(imp.ImportedKeybinds, Is.EqualTo(SampleKeybinds()));
        Assert.That(File.ReadAllText(Path.Combine(configRoot, "1001", "2002", "InventoryDialog.xml")), Does.Contain("x=\"420\""));
        Assert.That(File.ReadAllText(Path.Combine(configRoot, "1001", "2002", "MessengerDialog.xml")), Does.Contain("name=\"Raid\""));
        Assert.That(File.Exists(staleChat), Is.False, "stale chat window XML removed when archive supplies chat layout");
    }

    [Test]
    public void ThePadPromptStyleTravelsWithTheOtherSettings()
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        File.WriteAllText(cfgPath, "[ui]\n" + PadPromptOptions.Key + "=\"playstation\"\n[paths]\ndata=\"/somewhere\"\n");

        string target = Path.Combine(workDir, "export", "style.zip");
        SettingsArchive.Export(target, new SettingsExportOptions(cfgPath, gameOptPath, configRoot, AccountId: 1001, CharacterId: 2002, Keybinds: SampleKeybinds()));
        File.WriteAllText(cfgPath, "[ui]\n" + PadPromptOptions.Key + "=\"xbox\"\n");
        SettingsArchive.Import(target, new SettingsImportOptions(
            cfgPath, gameOptPath, configRoot, Path.Combine(userRoot, "backups"), TargetAccountId: 1001, TargetCharacterId: 2002, CurrentKeybinds: null));

        string back = File.ReadAllText(cfgPath);
        Assert.That(back, Does.Contain(PadPromptOptions.Key + "=\"playstation\""));
        Assert.That(PadPromptOptions.Parse("playstation", out _), Is.EqualTo(PadPromptStyle.PlayStation));
    }

    /// <summary>The update notes the player has read stay read after an older backup comes back; a newer one's mark counts.</summary>
    [TestCase("2026-12-10", "2026-12-24", "2026-12-24")]
    [TestCase("", "2026-12-24", "2026-12-24")]
    [TestCase("2026-12-24.2", "2026-12-24", "2026-12-24.2")]
    [TestCase("2026-12-10", "", "2026-12-10")]
    public void AnOlderBackupDoesNotShowReadNewsAgain(string backup, string own, string expected)
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        static string Cfg(string seen, string mode) => (seen.Length == 0 ? "" : $"[client]\n\nnews_seen=\"{seen}\"\n") + $"[privacy]\n\nstreamer_mode={mode}\n";

        File.WriteAllText(cfgPath, Cfg(backup, "true"));
        string target = Path.Combine(workDir, "export", "news.zip");
        SettingsArchive.Export(target, new SettingsExportOptions(cfgPath, gameOptPath, configRoot, AccountId: 1001, CharacterId: 2002, Keybinds: SampleKeybinds()));
        File.WriteAllText(cfgPath, Cfg(own, "false"));
        SettingsArchive.Import(target, new SettingsImportOptions(
            cfgPath, gameOptPath, configRoot, Path.Combine(userRoot, "backups"), TargetAccountId: 1001, TargetCharacterId: 2002, CurrentKeybinds: null));

        var back = File.ReadAllLines(cfgPath);
        Assert.That(back.Where(l => l.StartsWith("news_seen")), Is.EqualTo(new[] { $"news_seen=\"{expected}\"" }));
        Assert.That(back, Does.Contain("streamer_mode=true"));
    }

    [Test]
    public void ImportOntoDifferentCharacterRemapsPerCharacterAndAccountFiles()
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        string backupDir = Path.Combine(userRoot, "backups");
        SeedUserDir(userRoot, 1001, 2002);

        string zipPath = Path.Combine(workDir, "char-export.zip");
        SettingsArchive.Export(zipPath, new SettingsExportOptions(
            cfgPath, gameOptPath, configRoot, AccountId: 1001, CharacterId: 2002, Keybinds: SampleKeybinds()));

        var imp = SettingsArchive.Import(zipPath, new SettingsImportOptions(
            cfgPath, gameOptPath, configRoot, backupDir, TargetAccountId: 5555, TargetCharacterId: 9999));

        Assert.That(imp.TargetAccountId, Is.EqualTo(5555UL));
        Assert.That(imp.TargetCharacterId, Is.EqualTo(9999UL));
        Assert.That(File.Exists(Path.Combine(configRoot, "5555", "AccountOption.xml")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(configRoot, "5555", "9999", "InventoryDialog.xml")), Does.Contain("x=\"420\""));
        Assert.That(File.ReadAllText(Path.Combine(configRoot, "5555", "9999", "MessengerDialog.xml")), Does.Contain("name=\"Raid\""));
        Assert.That(File.ReadAllText(Path.Combine(configRoot, "5555", "9999", "CharacterOption.xml")), Does.Contain("gamepad use=\"1\""));
    }

    /// <summary>The keys in force are the entered character's: the backup before an import onto another character holds that
    /// character's stored keys, also when the archive names the character.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void TheBackupOfAnotherCharacterDoesNotHoldTheKeysInForce(bool named)
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        SeedUserDir(userRoot, 5555, 9999);
        var stored = new List<KeyBindEntry> { new(0x12, 1, 777777, 0, 1) };
        File.WriteAllText(Path.Combine(configRoot, "5555", "9999", SettingsArchive.KeybindsXmlEntry), SettingsArchive.SerializeKeybindsXml(stored));
        string zipPath = Path.Combine(workDir, "char-export.zip");
        SettingsArchive.Export(zipPath, new SettingsExportOptions(cfgPath, gameOptPath, configRoot, 5555, 9999, SampleKeybinds()));

        var inForce = new List<KeyBindEntry> { new(0x11, 1, 999999, 0, 1), new(0x13, 1, 999998, 0, 1) };
        KeyBindEntry[] BackupKeys((ulong, ulong)? owner)
        {
            var imp = SettingsArchive.Import(zipPath, new SettingsImportOptions(cfgPath, gameOptPath, configRoot, Path.Combine(userRoot, "backups"),
                named ? 5555 : null, named ? 9999 : null, inForce) { KeybindsOwner = owner });
            Assert.That((imp.TargetAccountId, imp.TargetCharacterId), Is.EqualTo(((ulong?)5555, (ulong?)9999)));
            using var zip = ZipFile.OpenRead(imp.BackupPath);
            using var r = new StreamReader(zip.GetEntry(SettingsArchive.KeybindsXmlEntry)!.Open());
            return SettingsArchive.ParseKeybindsXml(r.ReadToEnd()).ToArray();
        }

        Assert.That(BackupKeys((1001, 2002)), Is.EqualTo(stored));
        Assert.That(BackupKeys((5555, 9999)), Is.EqualTo(inForce));
        Assert.That(BackupKeys(null), Is.EqualTo(inForce));
    }

    [Test]
    public void TheKeysInForceAreOnlyTheEnteredCharactersOwn()
    {
        Assert.That(SettingsArchive.KeysInForceAreOf(1001, 2002, (1001, 2002)), Is.True);
        Assert.That(SettingsArchive.KeysInForceAreOf(1001, 2003, (1001, 2002)), Is.False);
        Assert.That(SettingsArchive.KeysInForceAreOf(1002, 2002, (1001, 2002)), Is.False);
        Assert.That(SettingsArchive.KeysInForceAreOf(null, null, (1001, 2002)), Is.True, "no character named: the shared set");
        Assert.That(SettingsArchive.KeysInForceAreOf(1001, 2002, null), Is.True, "nobody in the game");
    }

    [Test]
    public void RejectsTraversalAndCorruptArchives()
    {
        string evilZip = Path.Combine(workDir, "evil.zip");
        using (var zip = ZipFile.Open(evilZip, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("../escape.xml");
            using var w = new StreamWriter(e.Open());
            w.Write("<bad />");
        }

        var summary = SettingsArchive.Inspect(evilZip);
        Assert.That(summary.Valid, Is.False);
        Assert.That(summary.Error, Does.Contain("Unsafe"));

        Assert.Throws<InvalidDataException>(() => SettingsArchive.Import(evilZip, new SettingsImportOptions(
            Path.Combine(workDir, "settings.cfg"),
            Path.Combine(workDir, "Config", "GameOption.xml"),
            Path.Combine(workDir, "Config"),
            Path.Combine(workDir, "backups"))));

        Assert.That(SettingsArchive.TryNormalizeArchiveEntry("character/../../evil.xml", out _), Is.False);
        Assert.That(SettingsArchive.TryNormalizeArchiveEntry("/etc/passwd", out _), Is.False);
        Assert.That(SettingsArchive.TryNormalizeArchiveEntry("character/notxml.exe", out _), Is.False);
        Assert.That(SettingsArchive.TryNormalizeArchiveEntry("character/InventoryDialog.xml", out var ok), Is.True);
        Assert.That(ok, Is.EqualTo("character/InventoryDialog.xml"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AnOriginalConfigFolderIsNamedAsNotOurs(bool zipped)
    {
        // the files and the account folder of an original client's Config
        string config = Path.Combine(workDir, "OriginalConfig");
        Directory.CreateDirectory(Path.Combine(config, "1001", "2002"));
        File.WriteAllText(Path.Combine(config, "ShaderVer.xml"), "<ms2 />");
        File.WriteAllText(Path.Combine(config, "GameOption.xml"), "<ms2 />");
        File.WriteAllText(Path.Combine(config, "1001", "2002", "InventoryDialog.xml"), "<ms2 />");
        string source = config;
        if (zipped) ZipFile.CreateFromDirectory(config, source = Path.Combine(workDir, "OriginalConfig.zip"));

        var summary = SettingsArchive.Inspect(source);
        Assert.That(summary.Valid, Is.False);
        Assert.That(summary.ErrorKey, Is.EqualTo(SettingsArchive.NotOursKey), "the dialog shows it in the player's language");
        string text = Ms2.Formats.World.GameStrings.OwnFlashText[SettingsArchive.NotOursKey];
        Assert.That(summary.Error, Is.EqualTo(text));
        Assert.That(text, Does.Contain("Only an archive or folder made with Export settings"));

        string cfg = Path.Combine(workDir, "not-ours.cfg"), backups = Path.Combine(workDir, "not-ours-backups");
        var refused = Assert.Throws<InvalidDataException>(() => SettingsArchive.Import(source, new SettingsImportOptions(
            cfg, Path.Combine(workDir, "NotOurs", "GameOption.xml"), Path.Combine(workDir, "NotOurs"), backups)));
        Assert.That(refused.Message, Is.EqualTo(text));
        Assert.That(File.Exists(cfg) || Directory.Exists(backups) || Directory.Exists(Path.Combine(workDir, "NotOurs")), Is.False, "nothing is written");
    }

    sealed class ActionStore : IExperimentalStore
    {
        public readonly List<string> Invoked = new();
        public bool Get(string key) => ExperimentalOptionPage.DefaultOf(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public void InvokeAction(string key) => Invoked.Add(key);
    }

    [Test]
    public void BackupAndScreenshotsPagesDispatchTheirButtonActions()
    {
        var store = new ActionStore();
        var slice = new OwnOptionSlice(OwnOptionTab.Backup, store);
        var shots = new OwnOptionSlice(OwnOptionTab.Screenshots, store);
        Assert.That(slice.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_exportSettings"), Is.True);
        Assert.That(slice.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_importSettings"), Is.True);

        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_exportSettings" }), Is.EqualTo(1));
        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_importSettings" }), Is.EqualTo(1));
        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_unknown" }), Is.EqualTo(0));
        Assert.That(store.Invoked, Is.EqualTo(new[] { "export_settings", "import_settings" }));
        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_bugReportCopy" }), Is.EqualTo(1));
        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_openScreenshotFolder" }), Is.EqualTo(0), "the screenshot folder is on Screenshots");
        Assert.That(shots.OnMovieCall("OnOwnAction", new object[] { "m_openScreenshotFolder" }), Is.EqualTo(1));

        Assert.That(slice.OnMovieCall("OnOwnAction", new object[] { "m_openLogFolder" }), Is.EqualTo(1));
        Assert.That(store.Invoked, Is.EqualTo(new[] { "export_settings", "import_settings", "bug_report_copy", "open_screenshot_folder", "open_log_folder" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExportStripsConnectUserNameAndLocalPathsAndImportPreservesTargetMachineValues(bool useZip)
    {
        string srcUser = Path.Combine(workDir, "src-user");
        string srcConfig = Path.Combine(srcUser, "Config");
        Directory.CreateDirectory(srcConfig);
        string srcCfg = Path.Combine(srcUser, "settings.cfg");
        string srcGameOpt = Path.Combine(srcConfig, "GameOption.xml");

        File.WriteAllText(srcCfg,
            "[paths]\ndata=\"/local/alice/MS2/Data\"\nnifxml=\"/local/alice/nif.xml\"\n\n[privacy]\nstreamer_mode=true\n[alerts]\nalert_flash=true\n");
        File.WriteAllText(srcGameOpt,
            "<ms2><option version=\"21\" /><graphic fullscreen=\"0\" /><connect Region=\"NA\" WorldName=\"SecretWorld\" Channel=\"7\" UserName=\"alice_secret_login\" CharName=\"AliceMain\" CharSN=\"424242\" CharList=\"424242,999999\" LoginByLocaleName=\"1\" /></ms2>");

        string archive = useZip
            ? Path.Combine(workDir, "sanitized.zip")
            : Path.Combine(workDir, "sanitized-dir");

        SettingsArchive.Export(archive, new SettingsExportOptions(srcCfg, srcGameOpt, srcConfig));

        // Verify exported payload contains NO login username, character identity, or local OS paths.
        string exportedCfg, exportedGameOpt;
        if (useZip)
        {
            using var zip = ZipFile.OpenRead(archive);
            using var rc = new StreamReader(zip.GetEntry("settings.cfg")!.Open());
            exportedCfg = rc.ReadToEnd();
            using var rg = new StreamReader(zip.GetEntry("GameOption.xml")!.Open());
            exportedGameOpt = rg.ReadToEnd();
        }
        else
        {
            exportedCfg = File.ReadAllText(Path.Combine(archive, "settings.cfg"));
            exportedGameOpt = File.ReadAllText(Path.Combine(archive, "GameOption.xml"));
        }

        Assert.That(exportedCfg, Does.Not.Contain("[paths]"));
        Assert.That(exportedCfg, Does.Not.Contain("/local/alice"));
        Assert.That(exportedCfg, Does.Contain("streamer_mode=true"));

        Assert.That(exportedGameOpt, Does.Not.Contain("alice_secret_login"));
        Assert.That(exportedGameOpt, Does.Not.Contain("AliceMain"));
        Assert.That(exportedGameOpt, Does.Not.Contain("424242"));
        Assert.That(exportedGameOpt, Does.Not.Contain("SecretWorld"));
        Assert.That(exportedGameOpt, Does.Contain("fullscreen=\"0\""));

        // Import onto a second machine with its own [paths] and <connect UserName>: both must be preserved!
        string dstUser = Path.Combine(workDir, "dst-user");
        string dstConfig = Path.Combine(dstUser, "Config");
        Directory.CreateDirectory(dstConfig);
        string dstCfg = Path.Combine(dstUser, "settings.cfg");
        string dstGameOpt = Path.Combine(dstConfig, "GameOption.xml");

        File.WriteAllText(dstCfg,
            "[paths]\ndata=\"/local/bob/GameData\"\nnifxml=\"/local/bob/nif.xml\"\n\n[privacy]\nstreamer_mode=false\n");
        File.WriteAllText(dstGameOpt,
            "<ms2><option version=\"21\" /><graphic fullscreen=\"1\" /><connect Region=\"KR\" WorldName=\"BobWorld\" Channel=\"2\" UserName=\"bob_login\" CharSN=\"777\" CharList=\"777\" LoginByLocaleName=\"0\" /></ms2>");

        SettingsArchive.Import(archive, new SettingsImportOptions(
            dstCfg, dstGameOpt, dstConfig, Path.Combine(dstUser, "backups")));

        string mergedCfg = File.ReadAllText(dstCfg);
        Assert.That(mergedCfg, Does.Contain("/local/bob/GameData"), "target data path preserved");
        Assert.That(mergedCfg, Does.Contain("/local/bob/nif.xml"), "target nifxml path preserved");
        Assert.That(mergedCfg, Does.Contain("streamer_mode=true"), "imported setting applied");
        Assert.That(mergedCfg, Does.Contain("alert_flash=true"), "imported setting applied");

        string mergedGameOpt = File.ReadAllText(dstGameOpt);
        Assert.That(mergedGameOpt, Does.Contain("fullscreen=\"0\""), "imported game option applied");
        Assert.That(mergedGameOpt, Does.Contain("UserName=\"bob_login\""), "target login username preserved");
        Assert.That(mergedGameOpt, Does.Contain("WorldName=\"BobWorld\""), "target connect world preserved");
        Assert.That(mergedGameOpt, Does.Not.Contain("alice_secret_login"));
    }

    /// <summary>A second export into the same folder leaves none of the first one's files that it does not write itself, so the
    /// import brings back the second character's settings only; a file no export wrote stays.</summary>
    [Test]
    public void ASecondExportIntoAFolderReplacesTheFirst()
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config"), folder = Path.Combine(workDir, "export");
        SeedUserDir(userRoot, 1001, 2002);
        SeedUserDir(userRoot, 1001, 3003);
        string second = Path.Combine(configRoot, "1001", "3003");
        File.Delete(Path.Combine(second, "InventoryDialog.xml"));
        SettingsExportOptions Of(ulong chr, List<KeyBindEntry> keys) =>
            new(Path.Combine(userRoot, "settings.cfg"), Path.Combine(configRoot, "GameOption.xml"), configRoot, 1001, chr) { Keybinds = keys };
        string[] Files() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

        SettingsArchive.Export(folder, Of(2002, SampleKeybinds()));
        Assert.That(Files(), Does.Contain("character/InventoryDialog.xml").And.Contain("keybinds.xml").And.Contain("settings.cfg"));
        File.WriteAllText(Path.Combine(folder, "character", "notes.txt"), "mine");
        File.WriteAllText(Path.Combine(folder, "character", "Own.xml"), "<ms2/>");
        File.Delete(Path.Combine(userRoot, "settings.cfg"));
        SettingsArchive.Export(folder, Of(3003, null));
        Assert.That(Files(), Is.EqualTo(new[]
        {
            "GameOption.xml", "account/AccountOption.xml", "character/CharacterOption.xml", "character/MessengerDialog.xml", "character/Own.xml",
            "character/keySetting_0.xml", "character/notes.txt", "manifest.json",
        }));
        File.Delete(Path.Combine(folder, "character", "notes.txt"));
        File.Delete(Path.Combine(folder, "character", "Own.xml"));
        var seen = SettingsArchive.Inspect(folder);
        Assert.That((seen.Valid, seen.Error), Is.EqualTo((true, (string)null)));
    }

    /// <summary>A manifest that names files outside the folder, or cannot be read, deletes nothing.</summary>
    [Test]
    public void TheManifestInTheFolderNamesOnlyFilesOfAnExport()
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config"), folder = Path.Combine(workDir, "export");
        SeedUserDir(userRoot, 1001, 2002);
        var options = new SettingsExportOptions(Path.Combine(userRoot, "settings.cfg"), Path.Combine(configRoot, "GameOption.xml"), configRoot, 1001, 2002);
        Directory.CreateDirectory(folder);
        string outside = Path.Combine(workDir, "outside.xml"), other = Path.Combine(folder, "other.xml");
        File.WriteAllText(outside, "<ms2/>");
        File.WriteAllText(other, "<ms2/>");
        foreach (string manifest in new[] { "{\"CharacterFiles\":[\"../../outside.xml\",\"../other.xml\",null,\"\"]}", "not json", "null" })
        {
            File.WriteAllText(Path.Combine(folder, "manifest.json"), manifest);
            SettingsArchive.Export(folder, options);
            Assert.That((File.Exists(outside), File.Exists(other)), Is.EqualTo((true, true)), manifest);
        }
    }

    [Test]
    public void RejectsMissingManifestInvalidVersionCorruptPayloadsAndUnexpectedFolderFiles()
    {
        // 1) Missing manifest.json
        string noManifestZip = Path.Combine(workDir, "no-manifest.zip");
        using (var zip = ZipFile.Open(noManifestZip, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(zip.CreateEntry("settings.cfg").Open());
            w.Write("[privacy]\nstreamer_mode=true\n");
        }
        Assert.That(SettingsArchive.Inspect(noManifestZip).Valid, Is.False, "missing manifest rejected");

        // 2) FormatVersion <= 0 and > CurrentFormatVersion
        foreach (int badVer in new[] { 0, -1, 99 })
        {
            string badVerZip = Path.Combine(workDir, $"bad-ver-{badVer}.zip");
            using (var zip = ZipFile.Open(badVerZip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                    w.Write($"{{\"FormatVersion\":{badVer}}}");
                using (var w = new StreamWriter(zip.CreateEntry("settings.cfg").Open()))
                    w.Write("[privacy]\nstreamer_mode=true\n");
            }
            Assert.That(SettingsArchive.Inspect(badVerZip).Valid, Is.False, $"FormatVersion {badVer} rejected");
        }

        // 3) Corrupt GameOption.xml
        string badXmlZip = Path.Combine(workDir, "bad-xml.zip");
        using (var zip = ZipFile.Open(badXmlZip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write("{\"FormatVersion\":1}");
            using (var w = new StreamWriter(zip.CreateEntry("GameOption.xml").Open()))
                w.Write("<ms2><broken");
        }
        Assert.That(SettingsArchive.Inspect(badXmlZip).Valid, Is.False, "corrupt GameOption.xml rejected");

        // 4) Corrupt keybinds.xml
        string badKeysZip = Path.Combine(workDir, "bad-keys.zip");
        using (var zip = ZipFile.Open(badKeysZip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write("{\"FormatVersion\":1}");
            using (var w = new StreamWriter(zip.CreateEntry("keybinds.xml").Open()))
                w.Write("not valid xml at all");
        }
        Assert.That(SettingsArchive.Inspect(badKeysZip).Valid, Is.False, "corrupt keybinds.xml rejected");

        // 5) Binary garbage in settings.cfg
        string badCfgZip = Path.Combine(workDir, "bad-cfg.zip");
        using (var zip = ZipFile.Open(badCfgZip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write("{\"FormatVersion\":1}");
            using (var s = zip.CreateEntry("settings.cfg").Open())
                s.Write(new byte[] { 0x00, 0xFF, 0xFE, 0x01, 0x02 });
        }
        Assert.That(SettingsArchive.Inspect(badCfgZip).Valid, Is.False, "binary garbage settings.cfg rejected");

        // 6) DTD/XXE rejected in XML
        string dtdZip = Path.Combine(workDir, "dtd.zip");
        using (var zip = ZipFile.Open(dtdZip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write("{\"FormatVersion\":1}");
            using (var w = new StreamWriter(zip.CreateEntry("GameOption.xml").Open()))
                w.Write("<!DOCTYPE foo [<!ENTITY xxe \"boom\">]><ms2 />");
        }
        Assert.That(SettingsArchive.Inspect(dtdZip).Valid, Is.False, "DTD XML rejected");

        // 7) Folder mode rejects unexpected file (parity with zip mode)
        string badFolder = Path.Combine(workDir, "bad-folder");
        Directory.CreateDirectory(badFolder);
        File.WriteAllText(Path.Combine(badFolder, "manifest.json"), "{\"FormatVersion\":1}");
        File.WriteAllText(Path.Combine(badFolder, "settings.cfg"), "[privacy]\nstreamer_mode=true\n");
        File.WriteAllText(Path.Combine(badFolder, "unexpected.exe"), "nope");
        Assert.That(SettingsArchive.Inspect(badFolder).Valid, Is.False, "unexpected file in folder rejected");
    }

    [Test]
    public void FailedMidImportRollsBackPreviousFilesUntouched()
    {
        string userRoot = Path.Combine(workDir, "rollback-user");
        string configRoot = Path.Combine(userRoot, "Config");
        Directory.CreateDirectory(configRoot);
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOptPath = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);

        string zipPath = Path.Combine(workDir, "good.zip");
        SettingsArchive.Export(zipPath, new SettingsExportOptions(cfgPath, gameOptPath, configRoot, 1001, 2002));

        // Overwrite with distinct "old" values on target
        string oldCfg = "[privacy]\nstreamer_mode=false\n";
        string oldGameOpt = "<ms2><option version=\"21\" /><graphic fullscreen=\"1\" /></ms2>";
        File.WriteAllText(cfgPath, oldCfg);
        File.WriteAllText(gameOptPath, oldGameOpt);

        // Make one character file destination a directory so writing it throws mid-import!
        string poisonDir = Path.Combine(configRoot, "1001", "2002", "InventoryDialog.xml");
        if (File.Exists(poisonDir)) File.Delete(poisonDir);
        Directory.CreateDirectory(poisonDir);

        Assert.Catch<Exception>(() => SettingsArchive.Import(zipPath, new SettingsImportOptions(
            cfgPath, gameOptPath, configRoot, Path.Combine(userRoot, "backups"), 1001, 2002)));

        // Earlier writes (settings.cfg and GameOption.xml) must be rolled back to their exact pre-import content!
        Assert.That(File.ReadAllText(cfgPath), Is.EqualTo(oldCfg), "settings.cfg rolled back on mid-import failure");
        Assert.That(File.ReadAllText(gameOptPath), Is.EqualTo(oldGameOpt), "GameOption.xml rolled back on mid-import failure");
    }

    /// <summary>The blocked list and the group chat windows are written with XDocument.Save on a stream, which puts a byte
    /// order mark first: the export took such a file and the import then refused the whole archive.</summary>
    [TestCase("1001", "BlindList.xml", "<ms2><blind type=\"0\" target=\"A\" time=\"9223372036854775807\"/></ms2>")]
    [TestCase("1001/2002", "GroupMessenger0.xml", "<GroupMessenger offsetX=\"0\" offsetY=\"0\" name=\"Group 1\"/>")]
    public void AnExportWithAFileThatStartsWithAByteOrderMarkCanBeImported(string folder, string file, string xml)
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config");
        string cfg = Path.Combine(userRoot, "settings.cfg"), gameOpt = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        string path = Path.Combine(configRoot, folder, file);
        AtomicFile.Write(path, XDocument.Parse(xml).Save);
        byte[] exported = File.ReadAllBytes(path);
        Assert.That(exported.AsSpan().StartsWith(Encoding.UTF8.Preamble), Is.True, "the file starts with the mark");

        string zip = Path.Combine(workDir, "bom.zip");
        SettingsArchive.Export(zip, new SettingsExportOptions(cfg, gameOpt, configRoot, AccountId: 1001, CharacterId: 2002));
        File.Delete(path);
        var s = SettingsArchive.Inspect(zip);
        Assert.That(s.Valid, Is.True, s.Error);
        SettingsArchive.Import(zip, new SettingsImportOptions(cfg, gameOpt, configRoot,
            Path.Combine(userRoot, "backups"), TargetAccountId: 1001, TargetCharacterId: 2002));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(exported));
    }

    /// <summary>A GameOption.xml saved in a text editor can start with a byte order mark: the export threw, and with it every
    /// import, which exports a backup first.</summary>
    [Test]
    public void AGameOptionFileWithAByteOrderMarkIsExportedAndKeepsItsLoginBlockOverAnImport()
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config");
        string cfg = Path.Combine(userRoot, "settings.cfg"), gameOpt = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        string zip = Path.Combine(workDir, "o.zip");
        SettingsArchive.Export(zip, new SettingsExportOptions(cfg, gameOpt, configRoot, 1001, 2002));
        File.WriteAllText(gameOpt, "<ms2><option version=\"21\" /><connect UserName=\"kept\" /></ms2>", new UTF8Encoding(true));

        Assert.DoesNotThrow(() => SettingsArchive.Export(Path.Combine(workDir, "p.zip"),
            new SettingsExportOptions(cfg, gameOpt, configRoot, 1001, 2002)));
        SettingsArchive.Import(zip, new SettingsImportOptions(cfg, gameOpt, configRoot,
            Path.Combine(userRoot, "backups"), TargetAccountId: 1001, TargetCharacterId: 2002));
        Assert.That((string)XDocument.Load(gameOpt).Root.Element("connect")?.Attribute("UserName"), Is.EqualTo("kept"));
    }

    /// <summary>A folder archive whose files were saved in a text editor with a byte order mark.</summary>
    [TestCase("settings.cfg")]
    [TestCase("GameOption.xml")]
    [TestCase("keybinds.xml")]
    [TestCase("manifest.json")]
    public void AFolderArchiveWithAnEditedFileThatStartsWithAByteOrderMarkIsRead(string entry)
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config");
        string cfg = Path.Combine(userRoot, "settings.cfg"), gameOpt = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1001, 2002);
        string dir = Path.Combine(workDir, "folder");
        SettingsArchive.Export(dir, new SettingsExportOptions(cfg, gameOpt, configRoot, 1001, 2002, SampleKeybinds()));
        string file = Path.Combine(dir, entry);
        File.WriteAllText(file, File.ReadAllText(file), new UTF8Encoding(true));
        File.WriteAllText(cfg, "[privacy]\nstreamer_mode=false\n");

        var s = SettingsArchive.Inspect(dir);
        Assert.That(s.Valid, Is.True, s.Error);
        var result = SettingsArchive.Import(dir, new SettingsImportOptions(cfg, gameOpt, configRoot,
            Path.Combine(userRoot, "backups"), 1001, 2002, SampleKeybinds()));
        Assert.That(result.ImportedKeybinds, Has.Count.EqualTo(4));
        Assert.That(File.ReadAllText(cfg), Does.Contain("streamer_mode=true"));
        Assert.That(File.ReadAllBytes(cfg).AsSpan().StartsWith(Encoding.UTF8.Preamble), Is.False, "written without the mark");
    }

    /// <summary>A settings.cfg that does not parse whole was left out of the backup and then written over with the imported
    /// one, its [paths] with it.</summary>
    [Test]
    public void ImportOverADamagedSettingsFileKeepsItAndItsPaths()
    {
        string userRoot = Path.Combine(workDir, "user");
        string configRoot = Path.Combine(userRoot, "Config");
        string cfgPath = Path.Combine(userRoot, "settings.cfg");
        string gameOpt = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1, 2);
        string archive = Path.Combine(workDir, "a.zip");
        SettingsArchive.Export(archive, new SettingsExportOptions(cfgPath, gameOpt, configRoot, 1, 2, SampleKeybinds()));

        const string damaged = "[privacy]\nstreamer_mode=false\ngarbage\n[paths]\ndata=\"/games/data\"\nnifxml=\"/games/ni";
        File.WriteAllText(cfgPath, damaged);
        var result = SettingsArchive.Import(archive, new SettingsImportOptions(
            cfgPath, gameOpt, configRoot, Path.Combine(userRoot, "backups"), 1, 2, SampleKeybinds()));

        string now = File.ReadAllText(cfgPath);
        Assert.That(now, Does.Contain("[paths]\ndata=\"/games/data\"\n").And.Contain("streamer_mode=true").And.Not.Contain("/games/ni"));
        Assert.That(File.ReadAllText(cfgPath + AtomicFile.DamagedMark), Is.EqualTo(damaged), "the damaged file is kept");
        Assert.That(SettingsArchive.Inspect(result.BackupPath).HasSettingsCfg, Is.True, "the backup has what could be read");
    }

    string Archive(string name, params (string Entry, string Text)[] files)
    {
        string path = Path.Combine(workDir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files.Prepend(("manifest.json", "{\"FormatVersion\":1}")))
        {
            using var w = new StreamWriter(zip.CreateEntry(entry).Open());
            w.Write(text);
        }
        return path;
    }

    /// <summary>The engine builds an object, script included, while it reads such a value: the script runs on the load.</summary>
    [TestCase("[ui]\nx=Object(RefCounted,\"script\":Object(GDScript,\"script/source\":\"extends RefCounted\\nfunc _init():\\n\\tpass\\n\"))\n")]
    [TestCase("[ui]\nx=Resource(\"res://a.tres\")\n")]
    [TestCase("[ui]\nx=ExtResource(\"1\")\n")]
    [TestCase("[ui]\nx=[Object(Node)]\n")]
    [TestCase("[ui]\nx={\"a\":Object(Node)}\n")]
    [TestCase("[ui]\nx=1 y=Object(Node)\n")]
    [TestCase("[ui]\nx=\"a\" y=Object(Node)\n")]
    [TestCase("[ui]\nx=\"open\ny=Object(Node)\n")]
    [TestCase("[ui]\nx=\"a\\\"\ny=1\n")]
    [TestCase("[ui]\n\"k\"=1\n")]
    [TestCase("[ui]\nx=\n")]
    [TestCase("[a\"b]\nx=1\n")]
    public void ASettingsFileWithAnythingButPlainValuesIsRefused(string cfg)
    {
        string path = Archive("hostile.zip", ("settings.cfg", cfg));
        var summary = SettingsArchive.Inspect(path);
        Assert.That(summary.Valid, Is.False);
        Assert.That(summary.Error, Does.Contain("settings.cfg"));
        string own = Path.Combine(workDir, "settings.cfg");
        File.WriteAllText(own, "[ui]\nx=5\n");
        Assert.Throws<InvalidDataException>(() => SettingsArchive.Import(path, new SettingsImportOptions(
            own, Path.Combine(workDir, "Config", "GameOption.xml"), Path.Combine(workDir, "Config"), Path.Combine(workDir, "backups"))));
        Assert.That(File.ReadAllText(own), Is.EqualTo("[ui]\nx=5\n"));
    }

    [TestCase("x=true", "x=true")]
    [TestCase("x = -1.5 ; comment", "x=-1.5")]
    [TestCase("x=1e-05", "x=1e-05")]
    [TestCase("x=\"C:\\\\a; \\\"b\\\" [c\" ; comment", "x=\"C:\\\\a; \\\"b\\\" [c\"")]
    [TestCase("x=\"\uC74C\uC131\"", "x=\"\uC74C\uC131\"")]
    [TestCase("x=1.2.3", null)]
    [TestCase("x=playstation", null)]
    [TestCase("x=Vector2(1, 2)", null)]
    public void PlainEntriesAreNumbersSwitchesAndOneText(string entry, string expected)
    {
        Assert.That(ConfigSalvage.TryPlainEntry(entry, out string plain), Is.EqualTo(expected != null));
        Assert.That(plain, Is.EqualTo(expected));
    }

    /// <summary>What a player typed into the file in another form stays out of the export, so its own archive is never refused.</summary>
    [Test]
    public void AnExportHoldsOnlyWhatTheImportTakes()
    {
        string own = Path.Combine(workDir, "settings.cfg");
        File.WriteAllText(own, "[ui]\nx=5 ; mine\ny=Vector2(1, 2)\nz=\"a\"\n[odd name]\nx=1\n");
        string path = Path.Combine(workDir, "own.zip");
        SettingsArchive.Export(path, new SettingsExportOptions(own, null, null));
        Assert.That(SettingsArchive.Inspect(path).Valid, Is.True);
        using var zip = ZipFile.OpenRead(path);
        using var r = new StreamReader(zip.GetEntry("settings.cfg")!.Open());
        Assert.That(r.ReadToEnd(), Is.EqualTo("[ui]\nx=5\nz=\"a\"\n"));
    }

    [TestCase("character/CON.xml")]
    [TestCase("character/nul.a.xml")]
    [TestCase("account/com1.xml")]
    [TestCase("character/a<b.xml")]
    [TestCase("character/a?.xml")]
    [TestCase("character/ a.xml")]
    [TestCase("character/a .xml")]
    [TestCase("character/.xml")]
    public void NamesThatAreNoFileOnEverySystemAreRefused(string entry)
    {
        Assert.That(SettingsArchive.TryNormalizeArchiveEntry(entry, out _), Is.False);
        Assert.That(SettingsArchive.TryNormalizeArchiveEntry("character/Console.xml", out _), Is.True);
    }

    [Test]
    public void TwoEntriesThatDifferInCaseOnlyAreRefused()
    {
        var summary = SettingsArchive.Inspect(Archive("case.zip", ("account/A.xml", "<a/>"), ("account/a.xml", "<b/>")));
        Assert.That(summary.Valid, Is.False);
        Assert.That(summary.Error, Does.Contain("Duplicate"));
    }

    /// <summary>The options of a damaged install can be brought back with an import: its broken files neither stop the backup
    /// nor make it an archive that cannot be read again, and they are kept beside the new ones.</summary>
    [TestCase("GameOption.xml")]
    [TestCase("1/AccountOption.xml")]
    [TestCase("1/2/InventoryDialog.xml")]
    [TestCase("1/2/MessengerDialog.xml")]
    public void ADamagedOwnFileDoesNotStopTheImport(string file)
    {
        string userRoot = Path.Combine(workDir, "user"), configRoot = Path.Combine(userRoot, "Config");
        string cfg = Path.Combine(userRoot, "settings.cfg"), gameOpt = Path.Combine(configRoot, "GameOption.xml");
        SeedUserDir(userRoot, 1, 2);
        string archive = Path.Combine(workDir, "a.zip");
        Assert.That(SettingsArchive.Export(archive, new SettingsExportOptions(cfg, gameOpt, configRoot, 1, 2)).Skipped, Is.Empty);

        string own = Path.Combine(configRoot, file), whole = File.ReadAllText(own), damaged = whole[..(whole.Length / 2)];
        File.WriteAllText(own, damaged);
        var result = SettingsArchive.Import(archive, new SettingsImportOptions(
            cfg, gameOpt, configRoot, Path.Combine(userRoot, "backups"), 1, 2));

        Assert.DoesNotThrow(() => XDocument.Parse(File.ReadAllText(own)));
        Assert.That(File.ReadAllText(own + AtomicFile.DamagedMark), Is.EqualTo(damaged));
        Assert.That(SettingsArchive.Inspect(result.BackupPath).Valid, Is.True);
        File.WriteAllText(own, damaged);
        var export = SettingsArchive.Export(Path.Combine(workDir, "b.zip"), new SettingsExportOptions(cfg, gameOpt, configRoot, 1, 2));
        Assert.That(export.Skipped, Is.EqualTo(new[] { Path.GetFileName(file) }));
    }

    /// <summary>A zip that breaks inside an entry, one that is cut off and one with an entry the reader has no method for.</summary>
    [Test]
    public void ABrokenArchiveIsAnAnswerNotAnError()
    {
        string good = Archive("good.zip", ("settings.cfg", "[ui]\n" + string.Concat(Enumerable.Range(0, 200).Select(i => $"k{i}={i * 7919}\n"))));
        byte[] bytes = File.ReadAllBytes(good);
        int central = bytes.AsSpan().LastIndexOf("PK\x01\x02"u8);
        for (int kind = 0; kind < 4; kind++)
        {
            byte[] bad = (byte[])bytes.Clone();
            if (kind == 0) bad = bad[..(bad.Length / 2)];
            else if (kind == 1) bad.AsSpan(central - 60, 40).Fill(0xff);
            else if (kind == 2) bad[central + 10] = 99;
            else bad[central + 8] |= 1;
            string path = Path.Combine(workDir, $"bad{kind}.zip");
            File.WriteAllBytes(path, bad);
            SettingsArchiveSummary summary = null;
            Assert.DoesNotThrow(() => summary = SettingsArchive.Inspect(path), $"kind {kind}");
            if (kind < 3) Assert.That(summary.Valid, Is.False, $"kind {kind}");
        }
    }
}
