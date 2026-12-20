using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world map tile's event tag (WorldMapManager::SetEventScript @0x141b9a390, guess/worldmapmanager.cpp:1203-1215, called by
/// UIWorldMapDialog::CreateMapTile, uiworldmapdialog.cpp:1597-1625; the movie's IconTile.createEventTag). The Maple2 server's 12
/// world map icon rows name five fields: rows 500001-500008 carry plain text where the client wants a common string key (the
/// client finds no string and draws only the tile's selected frame), rows 500009-500012 tag field 2000423 with the mushking frame
/// and the key s_world_WorldmapIcon_mushking_appear, but that field has no world map tile in either data set. The tag test places
/// the mushking icon and key on 2000264, a tile the plain-text rows use. The old code did not port SetEventScript: no tile ever
/// had an event tag or the event's selected frame.
/// </summary>
public partial class WorldMapTests
{
    const uint EventField = 2000264;
    const string MushKingKey = "s_world_WorldmapIcon_mushking_appear";

    static object Tag(UiHost h, AsContainer tile) => h.Get(tile, "m_eventTag");

    [Test]
    [GameData]
    public void AWorldmapIconEventTagsItsTileWithTheCommonStringAtItsOffsetAndScale()
    {
        var icon = new WorldmapEventIcon(EventField, "mushking", MushKingKey, -20, -40, 1.3f);
        var (h, c, _) = Load(fieldId: EventField, setup: c => c.EventIcon = f => f == EventField ? icon : null);
        string text = c.Model.Tables.Common(MushKingKey);
        Assert.That(text, Is.Not.Null.And.Not.Empty, "the key is in the common string table");
        var (tile, _) = TileAndCell(h, EventField);
        Assert.That(tile, Is.Not.Null, "the field has a tile");
        var tag = Tag(h, tile);
        Assert.That(tag, Is.Not.Null.And.Not.EqualTo(Undefined.Value), "createEventTag added the tag");
        var field = h.Get(h.Get(tag, "instance"), "textField");
        Assert.That(Rt.ToString(h.Get(field, "text")), Is.EqualTo(text));
        Assert.That(Rt.ToNumber(h.Get(tag, "scaleX")), Is.EqualTo(1.3).Within(1e-6), "eventTagScale (float 1.3)");
        Assert.That(Rt.ToNumber(h.Get(tag, "scaleY")), Is.EqualTo(1.3).Within(1e-6));
        Assert.That(Rt.ToString(h.Get(h.Get(tile, "m_select"), "currentLabel")), Is.EqualTo("selected"));

        var (other, _) = TileAndCell(h, 2000417);
        Assert.That(other, Is.Not.Null);
        Assert.That(Tag(h, other), Is.Null.Or.EqualTo(Undefined.Value), "a field without an event has no tag");
        Assert.That(Rt.ToString(h.Get(h.Get(other, "m_select"), "currentLabel")), Is.Not.EqualTo("selected"));

        // the four frames the rows name are tag classes of the movie
        foreach (var frame in new[] { "event", "bonnygirl", "mushroom", "mushking" })
            Assert.That(h.Invoke(h.Entity, "getFieldNameTagClass", new object[] { "UIWorldMapDialog_eventtag_" + frame }), Is.Not.Null.And.Not.EqualTo(Undefined.Value), frame);
    }

    /// <summary>The whole list: the fields the 12 rows name and which of them the world map draws, in both data sets.</summary>
    [Test]
    [GameData]
    public void TheServerRowsFieldsThatHaveATile()
    {
        Packs();
        var fields = new uint[] { 2010041, 2000264, 2000417, 3000043, 2000423 };
        Assert.That(fields.Where(f => table.FindTile(f) != null), Is.EqualTo(new uint[] { 2000264, 2000417, 3000043 }));
    }

    [Test]
    [GameData]
    public void PlainEventTextFindsNoStringSoTheTileOnlyLightsItsSelectedFrame()
    {
        var icon = new WorldmapEventIcon(EventField, "bonnygirl", "Level 51-60 field", 70, -10, 1.3f);
        var (h, c, _) = Load(fieldId: EventField, setup: c => c.EventIcon = f => f == EventField ? icon : null);
        Assert.That(c.TileObject(table.FindTile(EventField))["eventStr"], Is.EqualTo(""));
        var (tile, _) = TileAndCell(h, EventField);
        Assert.That(tile, Is.Not.Null);
        Assert.That(Tag(h, tile), Is.Null.Or.EqualTo(Undefined.Value), "eventStr \"\": createEventTag returns before the tag");
        Assert.That(Rt.ToString(h.Get(h.Get(tile, "m_select"), "currentLabel")), Is.EqualTo("selected"));
    }
}
