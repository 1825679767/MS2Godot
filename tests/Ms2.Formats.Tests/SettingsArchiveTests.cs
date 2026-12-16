using System.IO.Compression;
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

    sealed class ActionStore : IExperimentalStore
    {
        public readonly List<string> Invoked = new();
        public bool Get(string key) => ExperimentalOptionPage.DefaultOf(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public void InvokeAction(string key) => Invoked.Add(key);
    }

    [Test]
    public void ExperimentalOptionPageDispatchesBackupButtonActions()
    {
        var store = new ActionStore();
        var page = new ExperimentalOptionPage(store);
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_exportSettings"), Is.True);
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == "m_importSettings"), Is.True);

        Assert.That(page.OnMovieCall("OnOwnAction", new object[] { "m_exportSettings" }), Is.EqualTo(1));
        Assert.That(page.OnMovieCall("OnOwnAction", new object[] { "m_importSettings" }), Is.EqualTo(1));
        Assert.That(page.OnMovieCall("OnOwnAction", new object[] { "m_unknown" }), Is.EqualTo(0));
        Assert.That(store.Invoked, Is.EqualTo(new[] { "export_settings", "import_settings" }));
    }
}
