using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>
/// The setup step builds the start field's navmesh so the first session loads it from the cache. The cache files carry the
/// xblock name's casing; a live load names the xblock from the field table ("02000001_TW_Tria"), the start-field constant is
/// lower case, so on a case-sensitive file system the setup's file was never found and the first login built the field again
/// (about 10 s of CPU and 1.2 GB of allocations). An offline start (the start-field constant, or a lower-case --field) asked
/// for the lower-case name and built a second copy beside the setup's. The setup build and every load take the table's
/// casing through one helper.
/// </summary>
[DataFixture]
public class StartFieldCacheNameTests
{
    [Test]
    public void SetupBuildUsesTheTablesCasing()
    {
        var text = NavDebugText();
        var helper = Body(text, "public static string CacheName(");
        Assert.That(helper, Does.Contain("FieldData.FindByXBlock(packs, xblock)?.XBlock"),
            "the cache name is the field table's casing of the xblock");
        var setup = Body(text, "public static double BuildStart(");
        Assert.That(setup, Does.Contain("CacheName(packs, Field.StartFieldOf(packs))"),
            "the setup build names the start field as the field table does");
        Assert.That(setup, Does.Not.Contain("Current(Field.StartField").And.Not.Contain("Field.StartField, dir"),
            "the cache is checked and written under the table's name, not the lower-case constant");
    }

    [Test]
    public void EveryLoadAsksForTheTablesCasing()
    {
        var start = Body(NavDebugText(), "public static NavDebug Start(");
        Assert.That(start, Does.Contain("FieldNavigation.Load(packs, assets, spec, flats, CacheName(packs, xblock), dir"),
            "a load whose field name is lower case (the start-field constant, a --field argument) looks for the setup's file");
    }

    [Test]
    [GameData]
    public void TheTableNamesTheStartFieldAsALiveLoadDoes()
    {
        var data = DataSets.Dir();
        if (string.IsNullOrEmpty(data)) Assert.Ignore("MS2_DATA is not set");
        var packs = new PackSet(data);
        var live = FieldData.XBlockOf(packs, 2000001);
        Assert.That(live, Is.Not.Null);
        // Field.StartFieldOf: the constant where the table has it, else the map id's own xblock (the Chinese files)
        bool named = FieldData.EntryByXBlock(packs, "02000001_tw_tria") != null;
        Assert.That(named, Is.EqualTo(DataSets.Name != "cms2"), "only the Chinese files have a Tria map under another name");
        if (named) Assert.That(FieldData.FindByXBlock(packs, "02000001_tw_tria").XBlock, Is.EqualTo(live));
        else Assert.That(FieldData.FindByXBlock(packs, live)?.Id, Is.EqualTo(2000001), "the map id's xblock is found by its name");
        TestContext.Out.WriteLine($"field 2000001 xblock {live}");
    }

    static string NavDebugText() => File.ReadAllText(Path.Combine(GameDir(), "scripts", "NavDebug.cs"));

    static string Body(string text, string signature)
    {
        int body = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(body, Is.GreaterThanOrEqualTo(0), "NavDebug.cs: no " + signature);
        int end = text.IndexOf("\n    }", body, StringComparison.Ordinal);
        return text[body..end];
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Navigation")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null;
    }
}
