using System;
using System.IO;
using System.Numerics;
using Ms2.Formats;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field's sight band (WorldService::UpdateNpcVisibility, worldservice_1.cpp:7839-7945, the hide reason 7) and the bush
/// volumes (WorldService::UpdateZoneFading, :8064-8143, the hide reason 6). Before these an object outside the band or in
/// another bush was never hidden, so a target lock picked it.
/// </summary>
[TestFixture, DataFixture]
public class FieldSightBandTests
{
    // the Maple2 server's trigger range (3 blocks of 150) with the client's default up, down and edge (fieldproperty.cpp:150)
    const float Range = 450, Up = 30000, Down = 30000, Edge = 115;

    static int State(Vector3 viewer, Vector3 obj, float up = Up, float down = Down) =>
        FieldSightBand.State(viewer, obj, Range, up, down, Edge, out _);

    [Test]
    public void InsideTheRangeIsShownAndPastTheEdgeHidden()
    {
        var me = new Vector3(1000, 2000, 300);
        Assert.That(State(me, me + new Vector3(450, 0, 0)), Is.EqualTo(FieldSightBand.Shown));
        Assert.That(State(me, me + new Vector3(0, 449, 0)), Is.EqualTo(FieldSightBand.Shown));
        Assert.That(State(me, me + new Vector3(565, 0, 0)), Is.EqualTo(FieldSightBand.Hidden));   // 115 past: dist >= limit
        Assert.That(State(me, me + new Vector3(3000, 3000, 0)), Is.EqualTo(FieldSightBand.Hidden));
    }

    [Test]
    public void TheEdgeBandFadesByDistancePastTheRange()
    {
        var me = Vector3.Zero;
        int s = FieldSightBand.State(me, new Vector3(450 + 57.5f, 0, 0), Range, Up, Down, Edge, out float fade);
        Assert.That(s, Is.EqualTo(FieldSightBand.Fading));
        Assert.That(fade, Is.EqualTo(0.5f).Within(1e-4f));
    }

    static (bool Set, float Alpha) Alpha(int state, int last, bool hadReason = false, bool special = false, float fade = 1f, float buff = 1f)
    {
        bool set = FieldSightBand.Alpha(state, last, hadReason, special, fade, buff, out float a);
        return (set, a);
    }

    [Test]
    public void TheEdgeBandSetsTheBodyAlphaToTheSmallerOfBuffAndFadeEveryFrame()
    {
        // UpdateNpcVisibility case 2 (worldservice_1.cpp:7913-7916): min(ComputeAlphaBlending, fade), no change test
        Assert.That(Alpha(FieldSightBand.Fading, FieldSightBand.Fading, fade: 0.25f), Is.EqualTo((true, 0.25f)));
        Assert.That(Alpha(FieldSightBand.Fading, FieldSightBand.Shown, fade: 0.75f, buff: 0.5f), Is.EqualTo((true, 0.5f)));
        Assert.That(Alpha(FieldSightBand.Fading, FieldSightBand.Hidden, true, fade: 0.9f), Is.EqualTo((true, 0.9f)));
    }

    [Test]
    public void InsideTheBandTheAlphaIsSetOnceOnTheWayIn()
    {
        // case 1 sets min(buff, 1) when the reason 7 was set or the last state was not 1 (:7898-7908), else nothing
        Assert.That(Alpha(FieldSightBand.Shown, FieldSightBand.Shown), Is.EqualTo((false, 1f)));
        Assert.That(Alpha(FieldSightBand.Shown, FieldSightBand.Fading, buff: 0.5f), Is.EqualTo((true, 0.5f)), "back from the edge band");
        Assert.That(Alpha(FieldSightBand.Shown, FieldSightBand.Hidden, true, buff: 2f), Is.EqualTo((true, 1f)), "back from hidden");
        Assert.That(Alpha(FieldSightBand.Shown, FieldSightBand.Shown, true, buff: 0.4f), Is.EqualTo((true, 0.4f)), "the reason alone");
    }

    [Test]
    public void AHiddenOrSpecialObjectKeepsItsAlpha()
    {
        Assert.That(Alpha(FieldSightBand.Hidden, FieldSightBand.Shown).Set, Is.False);
        Assert.That(Alpha(FieldSightBand.Fading, FieldSightBand.Fading, special: true, fade: 0.3f).Set, Is.False, "dead or observer");
        Assert.That(Alpha(FieldSightBand.Shown, FieldSightBand.Hidden, true, special: true).Set, Is.False);
    }

    [Test]
    public void TheFadeRampRunsFromOneAtTheRangeToZeroAtTheEdge()
    {
        // the whole band along one axis: the alpha falls with the distance past the range, then the object is hidden
        var me = Vector3.Zero;
        float last = 2f;
        for (int past = 0; past < (int)Edge; past += 5)
        {
            int s = FieldSightBand.State(me, new Vector3(Range + past, 0, 0), Range, Up, Down, Edge, out float fade);
            Assert.That(s, Is.EqualTo(past == 0 ? FieldSightBand.Shown : FieldSightBand.Fading));
            Assert.That(FieldSightBand.Alpha(s, FieldSightBand.Fading, false, false, fade, 1f, out float a) || s == FieldSightBand.Shown);
            if (s == FieldSightBand.Fading)
            {
                Assert.That(a, Is.LessThan(last));
                last = a;
            }
        }
        Assert.That(State(me, new Vector3(Range + Edge, 0, 0)), Is.EqualTo(FieldSightBand.Hidden));
    }

    [Test]
    public void TheRangeIsOnTheGroundPlaneOnly()
    {
        // 400 away and 1000 up: inside on the plane, the height has its own limits
        Assert.That(State(Vector3.Zero, new Vector3(400, 0, 1000)), Is.EqualTo(FieldSightBand.Shown));
    }

    [Test]
    public void TheUpAndDownLimitsHideByHeight()
    {
        var me = new Vector3(0, 0, 600);
        Assert.That(State(me, me + new Vector3(0, 0, 300), up: 300, down: 200), Is.EqualTo(FieldSightBand.Shown));
        Assert.That(State(me, me + new Vector3(0, 0, 500), up: 300, down: 200), Is.EqualTo(FieldSightBand.Hidden));
        Assert.That(State(me, me + new Vector3(0, 0, 350), up: 300, down: 200), Is.EqualTo(FieldSightBand.Fading));
        Assert.That(State(me, me - new Vector3(0, 0, 200), up: 300, down: 200), Is.EqualTo(FieldSightBand.Shown));
        Assert.That(State(me, me - new Vector3(0, 0, 400), up: 300, down: 200), Is.EqualTo(FieldSightBand.Hidden));
        Assert.That(State(me, me - new Vector3(0, 0, 250), up: 300, down: 200), Is.EqualTo(FieldSightBand.Fading));
    }

    [Test]
    public void DeadOrObserverPlayersStayHiddenButNpcsShow()
    {
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Hidden, 0, true), Is.True);
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Shown, 0, false), Is.False);
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Fading, 0, false), Is.False);
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Shown, FieldSightBand.StateDead, false), Is.True);
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Shown, FieldSightBand.StateObserver, false), Is.True);
        Assert.That(FieldSightBand.HidesObject(FieldSightBand.Shown, FieldSightBand.StateDead, true), Is.False);
    }

    [Test]
    public void TheViewerPointFollowsTheOwnState()
    {
        var own = new Vector3(10, 20, 500);
        var ground = new Vector3(10, 20, 400);
        Assert.That(FieldSightBand.Viewer(own, ground, 0, out bool close), Is.EqualTo(own));
        Assert.That(close, Is.True);
        Assert.That(FieldSightBand.Viewer(own, ground, 0x1b, out _), Is.EqualTo(own + new Vector3(0, 0, 75)));
        Assert.That(FieldSightBand.Viewer(own, ground, 6, out _), Is.EqualTo(ground));            // 100 above: under 225
        Assert.That(FieldSightBand.Viewer(own + new Vector3(0, 0, 200), ground, 6, out _), Is.EqualTo(own + new Vector3(0, 0, 200)));
        FieldSightBand.Viewer(own + new Vector3(0, 0, 1500), ground, 0, out close);
        Assert.That(close, Is.False);
        Assert.That(FieldSightBand.Sight(Range, false), Is.EqualTo(FieldSightBand.FarSight));
        Assert.That(FieldSightBand.Sight(Range, true), Is.EqualTo(Range));
    }

    [Test]
    public void TheBandTestDoesNotAllocate()
    {
        var me = new Vector3(1, 2, 3);
        State(me, me);
        int sum = 0;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 10000; i++)
            {
                var v = FieldSightBand.Viewer(me, me, i & 7, out bool close);
                sum += State(v, new Vector3(i, -i, i & 255));
                sum += FieldSightBand.HidesObject(sum & 3, i & 0x3f, (i & 1) != 0) ? 1 : 0;
            }
        });
        Assert.That(bytes, Is.EqualTo(0), $"sum {sum}");
    }

    // ---- bushes ----

    [Test]
    public void APcCellRoundsXyAwayFromZeroAndCutsZDown()
    {
        // x 6750 / 150 = 45, y 10200 / 150 = 68, z 900 / 150 = 6 for the entity (truncation)
        Assert.That(AutoHideZones.EntityCell(new Vector3(6750, 10200, 900)), Is.EqualTo(AutoHideZones.CellKey(45, 68, 6)));
        // a pc 74 off rounds to the same cell, 76 off to the next
        Assert.That(AutoHideZones.PcCell(new Vector3(6750 + 74, 10200 - 74, 950)), Is.EqualTo(AutoHideZones.CellKey(45, 68, 6)));
        Assert.That(AutoHideZones.PcCell(new Vector3(6750 + 76, 10200, 950)), Is.EqualTo(AutoHideZones.CellKey(46, 68, 6)));
        Assert.That(AutoHideZones.PcCell(new Vector3(-150, -300, -10)), Is.EqualTo(AutoHideZones.CellKey(-1, -2, -1)));
    }

    [Test]
    public void ZonesFindTheGroupAtAPc()
    {
        var z = new AutoHideZones();
        z.Add(new Vector3(6750, 10200, 900), 251);
        z.Add(new Vector3(0, 0, 0), 0);
        Assert.That(z.Count, Is.EqualTo(1));
        Assert.That(z.ZoneAt(new Vector3(6760, 10190, 920)), Is.EqualTo(251));
        Assert.That(z.ZoneAt(new Vector3(6900, 10200, 920)), Is.EqualTo(0));
    }

    [Test]
    public void AnotherBushHidesTheOther()
    {
        Assert.That(AutoHideZones.HidesOther(0, 251, false, 0, false), Is.True, "own outside, other in a bush");
        Assert.That(AutoHideZones.HidesOther(252, 251, false, 0, false), Is.True, "different bushes");
        Assert.That(AutoHideZones.HidesOther(251, 251, false, 0, false), Is.False, "the same bush");
        Assert.That(AutoHideZones.HidesOther(251, 0, false, 0, false), Is.False, "other outside");
        Assert.That(AutoHideZones.HidesOther(0, 251, true, 0, false), Is.False, "its mount disables it");
        Assert.That(AutoHideZones.HidesOther(0, 251, false, AutoHideZones.StateNoFade, false), Is.False, "state 0x10");
        Assert.That(AutoHideZones.HidesOther(0, 251, false, 0, true), Is.False, "hit within the visible tick");
        Assert.That(AutoHideZones.HidesOther(0, 251, false, 0, false, squadMate: true), Is.False, "a squad mate");
    }

    [Test]
    public void BushFadeFollowsThePcsOwnZoneAndFlips()
    {
        // UpdateZoneFading (worldservice_1.cpp:8077-8134): the pc's own zone decides, whatever the viewer's bush
        Assert.That(AutoHideZones.Fades(251, 0, false), Is.True, "in a bush");
        Assert.That(AutoHideZones.Fades(0, 0, false), Is.False, "out of every bush");
        Assert.That(AutoHideZones.Fades(251, AutoHideZones.StateNoFade, false), Is.False, "the state 0x10");
        Assert.That(AutoHideZones.Fades(251, 0, true), Is.False, "hit within AutoHideGroupHitVisibleTick");
        Assert.That(AutoHideZones.FadeAlpha(true, 1f, AutoHideZones.GroupAlphaDefault), Is.EqualTo(0.6f), "into the fade: the cap");
        Assert.That(AutoHideZones.FadeAlpha(true, 0.3f, 0.6f), Is.EqualTo(0.3f), "into the fade: a lower buff alpha stays");
        Assert.That(AutoHideZones.FadeAlpha(false, 0.8f, 0.6f), Is.EqualTo(0.8f), "out of it: the buff alpha");
    }

    [Test]
    public void ZoneLookupsDoNotAllocate()
    {
        var z = new AutoHideZones();
        z.Add(new Vector3(6750, 10200, 900), 251);
        z.ZoneAt(Vector3.Zero);
        int sum = 0;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 10000; i++)
                sum += AutoHideZones.HidesOther(z.ZoneAt(new Vector3(6750 + i % 200, 10200, 900)), z.ZoneAt(new Vector3(i, i, i)), false, 0, false) ? 1 : 0;
        });
        Assert.That(bytes, Is.EqualTo(0), $"sum {sum}");
    }

    // The npc layer keeps its buff lists by OBJECT id; the npc's template id is a different number (the old lookup used it).
    const int ObjectId = 4711, TemplateId = 11000010;
    static float BuffByObject(int id) => id == ObjectId ? 0.3f : 1f;

    [Test]
    public void TheBuffAlphaIsReadByTheObjectIdNotTheTemplateId()
    {
        var m = new SightMemo();
        // edge band: min(buff, fade) of THIS object's buff list
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Fading, false, false, 0.7f, out float a), Is.True);
        Assert.That(a, Is.EqualTo(0.3f));
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Fading, false, false, 0.1f, out a), Is.True);
        Assert.That(a, Is.EqualTo(0.1f));
        // the same npc looked up by its template id would read no buff list at all
        var other = new SightMemo();
        Assert.That(SightFade.Step(BuffByObject, TemplateId, other, FieldSightBand.Fading, false, false, 0.7f, out a), Is.True);
        Assert.That(a, Is.EqualTo(0.7f), "the control: a wrong key reads the default 1");
    }

    [Test]
    public void AnObjectWithABuffAlphaKeepsItInsideTheBandAndAfterIt()
    {
        var m = new SightMemo();
        // on the way in (hide reason 7 was set): min(buff, 1) = the buff alpha
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Shown, true, false, 1f, out float a), Is.True);
        Assert.That(a, Is.EqualTo(0.3f));
        // steady inside: nothing to write again
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Shown, false, false, 1f, out _), Is.False);
        // out to the edge and the band goes away: the fade ends at the buff alpha, not at 1
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Fading, false, false, 0.5f, out _), Is.False, "min(0.3, 0.5) is the 0.3 already on the body");
        Assert.That(SightFade.Step(BuffByObject, ObjectId, m, FieldSightBand.Fading, false, false, 0.2f, out a), Is.True);
        Assert.That(a, Is.EqualTo(0.2f));
        Assert.That(SightFade.End(BuffByObject, ObjectId, m, out a), Is.True);
        Assert.That(a, Is.EqualTo(0.3f));
        Assert.That(SightFade.End(BuffByObject, ObjectId, m, out _), Is.False, "ended once");
        Assert.That(m.State, Is.EqualTo(0));
    }

    [Test]
    public void AChangedBuffAlphaIsWrittenAgainInTheEdgeBand()
    {
        var m = new SightMemo();
        float buff = 1f;
        Assert.That(SightFade.Step(buff, m, FieldSightBand.Fading, false, false, 0.6f, out float a), Is.True);
        Assert.That(a, Is.EqualTo(0.6f));
        Assert.That(SightFade.Step(buff, m, FieldSightBand.Fading, false, false, 0.6f, out _), Is.False, "same value");
        buff = 0.4f;
        Assert.That(SightFade.Step(buff, m, FieldSightBand.Fading, false, false, 0.6f, out a), Is.True);
        Assert.That(a, Is.EqualTo(0.4f));
    }

    [Test, GameData]
    public void TheSurvivalFieldHasItsBushes()
    {
        var packs = TestData.Packs(DataSets.Dir());
        FieldMap map;
        try { map = FieldMap.Load(packs, new FlatLibrary(packs), "99999913"); }
        catch (Exception e) when (e is FileNotFoundException or InvalidOperationException or ArgumentException) { Assert.Ignore("no 99999913 in this data"); return; }
        var z = new AutoHideZones();
        z.Fill(map.Entities);
        TestContext.Out.WriteLine($"99999913: {map.Entities.Count} entities, {z.Count} bush cells");
        Assert.That(z.Count, Is.GreaterThan(0));
        Assert.That(z.ZoneAt(new Vector3(6750, 10200, 900)), Is.EqualTo(251));
    }

    /// <summary>The whole list the bush fade applies to: every field's bush cells (each MS2MapProperties entity with an
    /// AutoHideGroupID, worldservice_1.cpp:10310-10320) and the two constants UpdateZoneFading reads (ClientConstants +0xe2b8,
    /// +0xe310, unit_1402ab440_constantsblocks.cpp:1548-1549); a bush entity with no cell group would never fade.</summary>
    [Test, GameData]
    public void EveryBushFieldFillsItsCellsAndTheFadeConstantsRead()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var constants = FeatureElements.Constants(packs);
        float alpha = constants.Float("AutoHideGroupAlpha", AutoHideZones.GroupAlphaDefault);
        int tick = constants.Int("AutoHideGroupHitVisibleTick", 3000);
        Assert.That(alpha, Is.GreaterThan(0f).And.LessThanOrEqualTo(1f), "AutoHideGroupAlpha");
        Assert.That(tick, Is.GreaterThan(0), "AutoHideGroupHitVisibleTick");
        var flats = new FlatLibrary(packs);
        int fields = 0, bushFields = 0, entities = 0, cells = 0, groupless = 0;
        var z = new AutoHideZones();
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            var map = FieldMap.Load(packs, flats, Path.GetFileNameWithoutExtension(x));
            fields++;
            z.Fill(map.Entities);
            if (z.Count == 0) continue;
            bushFields++;
            cells += z.Count;
            bool named = false;
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2MapProperties") || (int)e.Number("AutoHideGroupID") == 0) continue;
                entities++;
                var p = e.Position;
                if (!named) TestContext.Out.WriteLine($"  {Path.GetFileNameWithoutExtension(x)}: {z.Count} cells, a bush at {p.X:0} {p.Y:0} {p.Z:0}");
                named = true;
                int cell = AutoHideZones.EntityCell(new Vector3((float)p.X, (float)p.Y, (float)p.Z));
                if (z.ZoneAtCell(cell) == 0) groupless++;
            }
        }
        TestContext.Out.WriteLine($"{fields} fields, {bushFields} with bushes, {entities} bush entities in {cells} cells; alpha {alpha}, hit tick {tick}");
        Assert.That(bushFields, Is.GreaterThan(0));
        Assert.That(groupless, Is.Zero, "a bush entity whose cell has no group");
    }
}
