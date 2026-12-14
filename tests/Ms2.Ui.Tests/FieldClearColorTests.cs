using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The colour a field's frame is cleared to is black whatever the block's fog says (CSceneStateGame::OnEnter
/// scenestategame.cpp:1297, MS2::SetBackgroundColor(efd::ColorA::BLACK); the client's D3D9 captures show the frame's Clear
/// with Color 0xFF000000 on fogged fields too). A field with no fog block drew a sky blue and one with a fog block its fog
/// colour before, behind or instead of the backdrop picture.
/// </summary>
[DataFixture]
public sealed class FieldClearColorTests
{
    [Test, GameData]
    public void EveryMapxblockClearsToOpaqueBlack()
    {
        using var packs = new PackSet(DataSets.Dir());
        var blocks = packs.List(MapXBlock.Archive).Where(n => n.StartsWith("mapxblock/", StringComparison.OrdinalIgnoreCase)).ToList();
        int fogged = 0, unfogged = 0, backdrop = 0, noBackdrop = 0;
        var wrong = new List<string>();
        foreach (var entry in blocks)
        {
            var doc = MapXBlock.Parse(packs.Read(MapXBlock.Archive, entry));
            var fog = FieldFog.Parse(doc);
            if (fog.Fog) fogged++; else unfogged++;
            if (MapXBlock.BgDay(doc, _ => 0) != null) backdrop++; else noBackdrop++;
            if (FieldFog.Clear(fog) != 0xff000000u) wrong.Add(entry);
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {blocks.Count} mapxblocks, fog {fogged} / none {unfogged}, bgDay {backdrop} / none {noBackdrop}, not black {wrong.Count}");
        Assert.That(blocks, Is.Not.Empty);
        Assert.That(wrong, Is.Empty, "fields whose clear colour is not opaque black");
    }

    [Test]
    public void ClearIgnoresTheFogColour()
    {
        var withFog = new FieldFog { Fog = true, FogColor = 0xffc7edffu };
        Assert.That(FieldFog.Clear(withFog), Is.EqualTo(0xff000000u));
        Assert.That(FieldFog.Clear(new FieldFog()), Is.EqualTo(0xff000000u));
    }
}
