using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The name over the map on a field with a house: BuildUIData's "fieldname" (uiminimapentity.cpp:3464-3476) takes the
/// house's name before the map's, and the name's tooltip keeps the map's.</summary>
public partial class HudTests
{
    [Test, GameData]
    public void TheMinimapShowsTheHouseNameAndStreamerModeTheMapName([Values] bool native)
    {
        bool streamer = false;
        var r = new MapRig(native, (_, m) => { m.Field.HouseName = "Sunny Hill"; m.StreamerMode = () => streamer; });
        Assert.That(FieldNameShown(r), Is.EqualTo("Sunny Hill"));

        streamer = true;
        r.C.OnStreamerModeChanged();
        r.Run(5);
        Assert.That(FieldNameShown(r), Is.EqualTo("Tria"), "a player gave the house its name");

        streamer = false;
        r.C.OnStreamerModeChanged();
        r.Run(5);
        Assert.That(FieldNameShown(r), Is.EqualTo("Sunny Hill"));
        var tip = r.C.GetTooltip(new object[] { "m_fieldname" });
        Assert.That(Rt.ToString(tip["text"]), Does.Contain("Tria").And.Not.Contain("Sunny Hill"), "the tooltip names the map (string table 3)");
    }

    /// <summary>The house comes after the window: the field's data is answered while the minimap is up.</summary>
    [Test, GameData]
    public void AHouseThatComesLateNamesTheMinimap([Values] bool native)
    {
        var r = new MapRig(native);
        Assert.That(FieldNameShown(r), Is.EqualTo("Tria"));
        r.C.SetHouse("Sunny Hill", true);
        r.Run(5);
        Assert.That(FieldNameShown(r), Is.EqualTo("Sunny Hill"));
        r.C.SetHouse("", false);
        r.Run(5);
        Assert.That(FieldNameShown(r), Is.EqualTo("Tria"), "without a house the map's");
    }

    static string FieldNameShown(MapRig r)
    {
        if (r.C.Native is { } n) return n.MapName;
        static string First(AsDisplayObject o) => o is AsTextField { Text.Length: > 0 } t ? t.Text
            : o is AsContainer c ? c.Children.Select(First).FirstOrDefault(s => s != null) : null;
        return First(r.H.Child("m_fieldname") as AsDisplayObject);
    }
}
