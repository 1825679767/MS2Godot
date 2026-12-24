using System.IO.Compression;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Named settings profiles: how a name is kept, what a profile holds, and what loading one leaves as it is.</summary>
[TestFixture]
public sealed class SettingsProfilesTests
{
    const string OwnCfg = "[render]\nframe_limit=\"144\"\nfsr=\"ultra\"\n[client]\nquick_setup=\"done\"\n[paths]\ndata=\"/mine\"\n"
        + "[photo_mode]\nradius=700\nkey_primary=44\nkey_secondary=0\n";
    const string LaterCfg = "[render]\nframe_limit=\"30\"\n[client]\nquick_setup=\"pending\"\n[paths]\ndata=\"/other\"\n"
        + "[photo_mode]\nradius=900\nkey_primary=55\nkey_secondary=66\n";

    string dir, cfg, options, config;
    SettingsProfiles profiles;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "ms2-settings-profiles-" + Guid.NewGuid().ToString("N"));
        config = Path.Combine(dir, "Config");
        cfg = Path.Combine(dir, "settings.cfg");
        options = Path.Combine(config, "GameOption.xml");
        Directory.CreateDirectory(config);
        File.WriteAllText(cfg, OwnCfg);
        File.WriteAllText(options, "<ms2><option version=\"21\" /><graphic fullscreen=\"0\" /></ms2>");
        profiles = new SettingsProfiles(Path.Combine(dir, "profiles"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    static List<KeyBindEntry> Keys() => new() { new(0x11, 1, 500001, 0, 1), new(0x9b, 1, 0x30d41, 0, 2) };

    SettingsProfile Save(string name, IReadOnlyList<KeyBindEntry> keys = null) => profiles.Save(name, cfg, options, config, keys);

    SettingsImportResult Load(SettingsProfile p) => SettingsArchive.Import(p.Path,
        new SettingsImportOptions(cfg, options, config, Path.Combine(dir, "backups"), CurrentKeybinds: Keys()) { Profile = new ProfileParts(p.Keys) });

    static string Entry(string zip, string name)
    {
        using var z = ZipFile.OpenRead(zip);
        var e = z.GetEntry(name);
        if (e == null) return null;
        using var r = new StreamReader(e.Open());
        return r.ReadToEnd();
    }

    [TestCase("  Raid \t", "Raid")]
    [TestCase("Ra\u0007id\n", "Raid")]
    [TestCase("1234567890123456789", "1234567890123456")]
    [TestCase("123456789012345\U0001F600", "123456789012345")]   // a cut inside a pair of code units drops the whole character
    [TestCase("ab\ud83d", "ab")]                                 // half a pair
    [TestCase(" \n", "")]
    [TestCase(null, "")]
    public void ANameIsKeptClean(string typed, string kept) => Assert.That(SettingsProfiles.CleanName(typed), Is.EqualTo(kept));

    [TestCase("a/b\\c:*?\"<>|.")]
    [TestCase("..")]
    [TestCase("100% %41")]
    [TestCase("\uC804\uD22C")]   // "battle" in Korean
    public void AnyNameIsAFileInTheFolderAndComesBackAsTyped(string name)
    {
        var p = Save(name);
        Assert.That(Path.GetDirectoryName(p.Path), Is.EqualTo(Path.Combine(dir, "profiles")));
        Assert.That(Path.GetFileName(p.Path).IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }), Is.EqualTo(-1));
        Assert.That(profiles.List().ConvertAll(x => x.Name), Is.EqualTo(new[] { name }));
    }

    [Test]
    public void ASavedNameIsReplacedInAnyCaseAndRemoved()
    {
        Save("Raid");
        File.WriteAllText(cfg, LaterCfg);
        Save("raid", Keys());
        var all = profiles.List();
        Assert.That(all, Has.Count.EqualTo(1));
        Assert.That(all[0].Keys, Is.True);
        Assert.That(Entry(all[0].Path, SettingsArchive.SettingsCfgEntry), Does.Contain("30"));
        Assert.That(profiles.Remove("RAID"), Is.True);
        Assert.That(profiles.Remove("RAID"), Is.False);
        Assert.That(profiles.List(), Is.Empty);
    }

    [Test]
    public void TheListIsFullAtItsRowsAndOnlyAnOldNameIsSavedThen()
    {
        for (int i = 0; i < SettingsProfiles.MaxProfiles; i++) Save("p" + i);
        Assert.That(profiles.Refusal("new"), Is.EqualTo(SettingsProfiles.Full));
        Assert.That(() => Save("new"), Throws.InvalidOperationException);
        Assert.That(profiles.Refusal("P3"), Is.Null);
        Assert.That(profiles.Refusal("  "), Is.EqualTo(SettingsProfiles.NoName));
    }

    [Test]
    public void AnInstallWithoutSettingsYetHasAProfileThatSetsNothing()
    {
        File.Delete(cfg);
        File.Delete(options);
        var none = Save("Fresh");
        Assert.That(profiles.List().Select(p => p.Name), Is.EqualTo(new[] { "Fresh" }));
        File.WriteAllText(cfg, OwnCfg);
        Load(none);
        string now = File.ReadAllText(cfg);
        Assert.That(now, Does.Not.Contain("frame_limit"), "a value set later is out again");
        Assert.That(now, Does.Contain("quick_setup").And.Contain("/mine"), "the client's own state stays");
    }

    [Test]
    public void AFileThatIsNoProfileIsNotListed()
    {
        Save("good");
        File.WriteAllText(Path.Combine(dir, "profiles", SettingsProfiles.FileNameOf("bad")), "no zip");
        Assert.That(profiles.List().ConvertAll(x => x.Name), Is.EqualTo(new[] { "good" }));
    }

    [Test]
    public void KeysAreInItOnlyWhenTicked()
    {
        // a keys file left by an earlier import is not taken either
        File.WriteAllText(Path.Combine(config, SettingsArchive.KeybindsXmlEntry), SettingsArchive.SerializeKeybindsXml(Keys()));
        var without = Save("without");
        Assert.That(without.Keys, Is.False);
        Assert.That(Entry(without.Path, SettingsArchive.KeybindsXmlEntry), Is.Null);
        Assert.That(Entry(without.Path, SettingsArchive.SettingsCfgEntry), Does.Contain("radius").And.Not.Contain("key_primary"));

        var with = Save("with", Keys());
        Assert.That(profiles.Find("with").Keys, Is.True);
        Assert.That(Entry(with.Path, SettingsArchive.SettingsCfgEntry), Does.Contain("key_primary"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LoadingBringsTheSettingsBackAndLeavesTheRest(bool keys)
    {
        var p = Save("mine", keys ? Keys() : null);
        File.WriteAllText(cfg, LaterCfg);
        var done = Load(p);
        string now = File.ReadAllText(cfg);
        Assert.That(now, Does.Contain("144").And.Contain("ultra").And.Contain("700"), "the profile's settings");
        Assert.That(now, Does.Contain("pending").And.Not.Contain("done"), "the client's own state stays");
        Assert.That(now, Does.Contain("/other").And.Not.Contain("/mine"), "the folders stay");
        Assert.That(now, keys ? Does.Contain("44").And.Not.Contain("55") : Does.Contain("55").And.Contain("66"), "the photo mode keys");
        Assert.That(done.ImportedKeybinds, keys ? Is.EqualTo(Keys()) : Is.Empty);
        Assert.That(File.Exists(done.BackupPath), Is.True, "the settings until now are backed up");
    }
}
