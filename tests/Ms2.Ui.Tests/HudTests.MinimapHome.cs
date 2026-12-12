using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The minimap's own home mark (m_return): BuildReturn (@0x141a3dda0, uiminimapentity.cpp:2730-2745), UpdateReturn
/// (@0x141a3a9a0, :2009-2036) on a plot bought or given up, and MyPC::GetHomePosition (@0x141528020).</summary>
public partial class HudTests
{
    [Test]
    [GameData]
    public void MinimapHomeMarkIsBuiltWithTheFieldWhenTheHomeIsOnIt()
    {
        Vec3? at = new Vec3(300, -200, 0);
        var (c, h) = NpcMinimap(c => { c.HomePosition = () => at; c.HomeAddress = () => "Plot 12"; });
        Assert.That(h.RT.Errors, Is.Empty);
        var m = c.HomeMark;
        Assert.That(m, Is.Not.Null, "BuildEntities' BuildReturn");
        Assert.That((m.Entity.Icon, m.Entity.Layer, m.GroupType), Is.EqualTo(("my_home", "myhome", 4)));
        Assert.That(m.Clip, Is.Not.Null);
        Assert.That(ClipShown(h, m.Clip), Is.True);
        Assert.That(c.Marks, Does.Not.Contain(m), "m_return is its own member, not a proxy");

        var tip = m.UserFunction(new object[] { "tooltip" }) as AsObject;
        string want = Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common("s_worldmap_tooltip_myhome") ?? "", "Plot 12");
        Assert.That(want, Does.Contain("Plot 12"));
        Assert.That(h.Get(tip, "text"), Is.EqualTo(want), "GetText type 4: FormatStringId(0x70f, GetHomeAddress)");
    }

    [Test]
    [GameData]
    public void MinimapHomeMarkFollowsAPlotBoughtMovedAndGivenUp()
    {
        Vec3? at = null;
        var (c, h) = NpcMinimap(c => c.HomePosition = () => at);
        Assert.That(c.HomeMark, Is.Null, "no home on this field: no mark");

        c.UpdateReturn(true);
        Assert.That(c.HomeMark, Is.Null, "a forfeit without a mark makes none");
        c.UpdateReturn(false);
        Assert.That(c.HomeMark, Is.Null, "still no point");

        at = new Vec3(300, -200, 0);
        c.UpdateReturn(false);
        var m = c.HomeMark;
        Assert.That(m?.Clip, Is.Not.Null, "a plot bought (vfunc_ugc_5): BuildReturn");
        var clip = m.Clip;
        double x0 = Convert.ToDouble(h.Get(clip, "x")), y0 = Convert.ToDouble(h.Get(clip, "y"));

        at = new Vec3(-400, 500, 0);
        c.UpdateReturn(false);
        Assert.That(c.HomeMark, Is.SameAs(m), "a kept mark is moved, not made again");
        Assert.That(m.Clip, Is.SameAs(clip));
        Assert.That((Convert.ToDouble(h.Get(clip, "x")), Convert.ToDouble(h.Get(clip, "y"))), Is.Not.EqualTo((x0, y0)), "ProjectClip to the new point");

        c.UpdateReturn(true);
        Assert.That(c.HomeMark, Is.Null, "a plot given up (vfunc_ugc_6): removeEntity, m_return cleared");
        Assert.That(m.Clip, Is.Null);

        c.UpdateReturn(false);
        Assert.That(c.HomeMark, Is.Not.Null);
        at = null;
        c.UpdateReturn(false);
        Assert.That(c.HomeMark, Is.Null, "no point any more: the mark goes");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void MinimapHomeMarkIsMadeAgainByEachFieldBuild()
    {
        Vec3? at = new Vec3(300, -200, 0);
        var (c, h) = NpcMinimap(c => c.HomePosition = () => at);
        var first = c.HomeMark;
        Assert.That(first, Is.Not.Null);
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        Assert.That(c.HomeMark, Is.Not.Null.And.Not.SameAs(first), "RemoveAllEntities drops it, BuildReturn makes it again");
        Assert.That(first.Clip, Is.Not.SameAs(c.HomeMark.Clip));
        at = null;
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        Assert.That(c.HomeMark, Is.Null, "a field without the home has no mark");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    static FieldEntity SalePost(int group, Vec3 at)
    {
        var raw = new XEntity { ModelName = "MS2SalePost" };
        raw.Props["CubeSalableGroup"] = group.ToString(System.Globalization.CultureInfo.InvariantCulture);
        raw.Props["Position"] = $"{at.X}, {at.Y}, {at.Z}";
        var flat = new FlatModel { Name = "MS2SalePost" };
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    static FieldEntity Prop(Vec3 at)
    {
        var raw = new XEntity { ModelName = "MS2MapProperties" };
        raw.Props["CubeSalableGroup"] = "3";
        raw.Props["Position"] = $"{at.X}, {at.Y}, {at.Z}";
        return new FieldEntity { Raw = raw, Flat = new FlatModel { Name = "MS2MapProperties" } };
    }

    static OwnHome Home(int map, int group, long homeId = 77)
    {
        var home = new OwnHome();
        home.Apply(new ResponseCubeHomeInfo(5, 9, map, group, "", homeId, 0, 0, 0), 5, out _);
        return home;
    }

    [Test]
    public void HomePositionIsTheOwnGroupsSalePostOnTheHomesField()
    {
        var a = new Vec3(100, 200, 300);
        var b = new Vec3(-50, 60, 70);
        var c = new Vec3(1, 2, 3);
        var entities = new List<FieldEntity> { Prop(c), SalePost(2, a), SalePost(3, b), SalePost(3, c) };
        Assert.That(entities[1].Position, Is.EqualTo(a), "the test entity's position reads back");

        Assert.That(MinimapController.HomePositionOf(Home(2000062, 2), 2000062, entities), Is.EqualTo(a));
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 3), 2000062, entities), Is.EqualTo(c), "a later post of the group replaces an earlier one (f238[group])");
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 4), 2000062, entities), Is.Null, "no post of the group");
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 2), 2000063, entities), Is.Null, "another field (+0x20)");
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 2), null, entities), Is.Null, "no field");
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 2, homeId: 0), 2000062, entities), Is.Null, "HasNoHome");
        Assert.That(MinimapController.HomePositionOf(new OwnHome(), 2000062, entities), Is.Null, "no info");
        Assert.That(MinimapController.HomePositionOf(null, 2000062, entities), Is.Null);
        Assert.That(MinimapController.HomePositionOf(Home(2000062, 2), 2000062, null), Is.Null);
    }
}
