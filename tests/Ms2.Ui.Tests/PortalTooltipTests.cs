using System.Numerics;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Behaviour and 0-byte per-frame allocation tests for timed portal countdown tooltips
/// (CPortal::CreateTooltip @0x14169b890, CPortal::UpdateTooltip @0x14169bd40, CPortal::FUN_14169c280 @0x14169c280,
/// portal.cpp:178-319; UIDebugTooltip UI 0x4e71, CubeUGCHead, uidebugtooltip.cpp:29-222). GitHub issue #182.
/// </summary>
[DataFixture]
public class PortalTooltipTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static LivePortals MakePortals()
    {
        var portals = new LivePortals(2000023, null, null, null);
        portals.Attach(Array.Empty<Ms2.Formats.World.FieldEntity>());
        return portals;
    }

    static FieldPortalMessage Spawned(int id, byte type, int endTick, int startTick = 0, string ownerName = "", int targetMap = 2000128) => new()
    {
        Mode = 0, Id = id, Type = type, TargetMap = targetMap, Visible = true, Enabled = true,
        Position = new Vector3(-867, -4352, 4799), Rotation = new Vector3(0, 0, -45), Dimension = new Vector3(200, 50, 350),
        Model = "Eff_Com_Portal_E_Quest", EndTick = endTick, StartTick = startTick, OwnerName = ownerName,
    };

    [Test]
    public void CreatesTooltipsOnlyForTimedSupportedTypesAndRemovesOnPortalRemove()
    {
        var portals = MakePortals();
        using var tips = new PortalTooltips(portals);

        // Supported types with EndTick > 0: 3 (Event), 6 (Quest), 10, 0x10 (UgcOx)
        portals.Apply(Spawned(1, 3, endTick: 500_000));
        portals.Apply(Spawned(2, 6, endTick: 500_000));
        portals.Apply(Spawned(3, 10, endTick: 500_000));
        portals.Apply(Spawned(4, 0x10, endTick: 500_000));
        // Unsupported spawned types or EndTick == 0 get no tooltip
        portals.Apply(Spawned(5, 4, endTick: 500_000));
        portals.Apply(Spawned(6, 5, endTick: 500_000));
        portals.Apply(Spawned(7, 7, endTick: 500_000));
        portals.Apply(Spawned(8, 0xb, endTick: 500_000));
        portals.Apply(Spawned(9, 6, endTick: 0));

        Assert.That(tips.Count, Is.EqualTo(4));
        Assert.That(tips.Find(1), Is.Not.Null);
        Assert.That(tips.Find(2), Is.Not.Null);
        Assert.That(tips.Find(3), Is.Not.Null);
        Assert.That(tips.Find(4), Is.Not.Null);
        Assert.That(tips.Find(5), Is.Null);
        Assert.That(tips.Find(9), Is.Null);

        // Removal cleans up the tooltip (CPortal::~CPortal, portal.cpp:150-155)
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 2 });
        Assert.That(tips.Count, Is.EqualTo(3));
        Assert.That(tips.Find(2), Is.Null);
    }

    [Test]
    public void QuestPortalCountdownFormatsRemainingTimeGatesOnStartTickAndAllocatesZeroBytes()
    {
        var portals = MakePortals();
        using var tips = new PortalTooltips(portals);

        // Retail shape: StartTick = reqTick + 600, EndTick = reqTick + 300_000 (5 min)
        portals.Apply(Spawned(100208689, 6, endTick: 400_000, startTick: 100_600));
        var tip = tips.Find(100208689);
        Assert.That(tip, Is.Not.Null);

        CubeUgcHeadProject project = (Vector3 w, out float sx, out float sy) => { sx = 400f; sy = 250f; return true; };

        // Before StartTick passes: hidden by m_nEventTime (portal.cpp:291-296)
        tips.TickAll(100_000, project, 1f);
        Assert.That(tip!.EventHidden, Is.True);
        Assert.That(tip.Visible, Is.False);
        Assert.That(tip.Text, Is.EqualTo("05:00"));

        // After StartTick passes: visible and counting down (portal.cpp:256-271, 284-290)
        portals.Tick(100_601);
        tips.TickAll(100_601, project, 1f);
        Assert.That(tip.EventHidden, Is.False);
        Assert.That(tip.Visible, Is.True);
        Assert.That(tip.Text, Is.EqualTo("04:59"));
        Assert.That(tip.Flashing, Is.False);

        // 500 ms remaining: still not flashing (< 500 triggers fade, portal.cpp:258)
        tips.TickAll(399_500, project, 1f);
        Assert.That(tip.Text, Is.EqualTo("00:00"));
        Assert.That(tip.Flashing, Is.False);

        // 499 ms remaining: flashing flag set
        tips.TickAll(399_501, project, 1f);
        Assert.That(tip.Flashing, Is.True);

        // At expiry: 00:00 and EndTime cleared to 0 (portal.cpp:249-253)
        tips.TickAll(400_000, project, 1f);
        Assert.That(tip.Text, Is.EqualTo("00:00"));
        Assert.That(tip.EndTime, Is.EqualTo(0u));

        // Allocation guard on active countdown: 1000 frames allocate 0 bytes
        portals.Apply(Spawned(100208690, 6, endTick: 600_000, startTick: 0));
        long bytes = Alloc.Least(() =>
        {
            for (uint i = 0; i < 1000; i++)
                tips.TickAll(300_000 + i * 16, project, 1f);
        });
        Assert.That(bytes, Is.EqualTo(0), "PortalTooltips.TickAll must allocate 0 bytes per frame");
    }

    [Test]
    public void MassivePortalAppendsOwnerAndMapSuffix()
    {
        var portals = MakePortals();
        using var tips = new PortalTooltips(portals, () => "\n{1}\nHost: {0}", id => id == 2000128 ? "Great Ellin Tree" : "");
        portals.Apply(Spawned(42, 3, endTick: 220_000, startTick: 0, ownerName: "HostPlayer", targetMap: 2000128));
        var tip = tips.Find(42);
        Assert.That(tip, Is.Not.Null);
        tip!.Tick(100_000);
        Assert.That(tip.Text, Is.EqualTo("02:00\nGreat Ellin Tree\nHost: HostPlayer"));
    }

    [Test]
    [GameData]
    public void MovieControllerSyncFramePlacesCountdownWithZeroAllocation()
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var portals = MakePortals();
        portals.Apply(Spawned(100208689, 6, endTick: 400_000, startTick: 0));
        var tip = new PortalTooltip(portals.ById(100208689));
        var ctrl = new PortalTooltipController(tip);
        var (rt, p) = src.Open(ctrl.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, ctrl.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 20; i++) p.Tick();

        float offset = 0f;
        CubeUgcHeadProject project = (Vector3 _, out float sx, out float sy) => { sx = 320f + offset; sy = 180f + offset; return true; };

        // First frame computes countdown, flushes setData/setFontSize/setFontColor, and places
        ctrl.SyncFrame(100_000, project, 1f);
        Assert.That(tip.Dirty, Is.False);
        Assert.That(tip.Text, Is.EqualTo("05:00"));
        Assert.That(tip.Visible, Is.True);
        var disp = host.Entity as AsDisplayObject;
        Assert.That(disp, Is.Not.Null);
        Assert.That(disp!.visible, Is.True);
        Assert.That(disp.x, Is.EqualTo(320.0).Within(0.5));
        Assert.That(disp.y, Is.EqualTo(180.0).Within(0.5));

        // Steady-state per-frame placement within the same second must allocate 0 bytes
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                offset = i * 0.25f;
                ctrl.SyncFrame(100_000, project, 1f);
            }
        });
        Assert.That(bytes, Is.EqualTo(0), "PortalTooltipController.SyncFrame must allocate 0 bytes per frame");
    }

    [Test]
    public void ApplyDataInvokesSetDataBeforeFormattingInClientOrder()
    {
        var portals = MakePortals();
        portals.Apply(Spawned(55, 6, endTick: 400_000, startTick: 0));
        var tip = new PortalTooltip(portals.ById(55));
        var ctrl = new PortalTooltipController(tip);

        var rt = new Runtime();
        var player = new Player(rt, new JsonObject { ["movie"] = "uicubeugchead" });
        var host = new UiHost(player, ctrl, new UiModel(GameTables.Empty) { HasLocalPlayer = true });
        var calls = new List<string>();
        var entity = new AsObject(rt.ObjectClass);
        rt.SetProperty(entity, Name.Public("setData"),
            new AsPlainFunction(rt, new NativeMethod("setData", (_, a) => { calls.Add($"setData:{Rt.ToString(a[0])}"); return null; })));
        rt.SetProperty(entity, Name.Public("setAdditional"),
            new AsPlainFunction(rt, new NativeMethod("setAdditional", (_, a) => { calls.Add($"setAdditional:{Rt.ToString(a[0])}:{Rt.ToInt32(a[1])}"); return null; })));
        rt.SetProperty(entity, Name.Public("setFontSize"),
            new AsPlainFunction(rt, new NativeMethod("setFontSize", (_, a) => { calls.Add($"setFontSize:{Rt.ToInt32(a[0])}"); return null; })));
        rt.SetProperty(entity, Name.Public("setFontColor"),
            new AsPlainFunction(rt, new NativeMethod("setFontColor", (_, a) => { calls.Add($"setFontColor:{Rt.ToInt32(a[0])}"); return null; })));
        host.Entity = entity;

        CubeUgcHeadProject project = (Vector3 _, out float sx, out float sy) => { sx = 100f; sy = 200f; return true; };

        // First flush matches UIDebugTooltip::vfunc_52 (uidebugtooltip.cpp:159-163): alpha, setData, setAdditional, setFontSize, setFontColor
        ctrl.SyncFrame(100_000, project, 1f);
        Assert.That(Rt.ToNumber(rt.GetProperty(entity, Name.Public("alpha"))), Is.EqualTo(PortalTooltip.Alpha));
        Assert.That(calls, Is.EqualTo(new[]
        {
            "setData:05:00",
            "setAdditional::0",
            "setFontSize:18",
            $"setFontColor:{PortalTooltip.FontColor}",
        }));

        // Subsequent second transitions only invoke setData
        calls.Clear();
        ctrl.SyncFrame(101_000, project, 1f);
        Assert.That(calls, Is.EqualTo(new[] { "setData:04:59" }));
    }

    [Test]
    public void PortalFadeEventFiresOnceBelow500MsAndFadeAlphaCurveMatchesClient()
    {
        var portals = MakePortals();
        using var tips = new PortalTooltips(portals);
        var faded = new List<LivePortal>();
        portals.FadeStarted += p => faded.Add(p);

        portals.Apply(Spawned(77, 6, endTick: 400_000, startTick: 0));
        var portal = portals.ById(77);
        CubeUgcHeadProject project = (Vector3 _, out float sx, out float sy) => { sx = 200f; sy = 100f; return true; };

        // At exactly 500 ms remaining: not yet fading (portal.cpp:258: remain < 500)
        tips.TickAll(399_500, project, 1f);
        Assert.That(faded, Is.Empty);

        // At 499 ms remaining: FadeStarted fires once for the portal
        tips.TickAll(399_501, project, 1f);
        Assert.That(faded, Is.EqualTo(new[] { portal }));

        // Later ticks and expiry do not re-fire FadeStarted (m_bFlash == 0 guard)
        tips.TickAll(399_800, project, 1f);
        tips.TickAll(400_000, project, 1f);
        Assert.That(faded.Count, Is.EqualTo(1));

        // Linear 500 ms alpha ramp (FUN_140ae1e80 / StartAlphaAnimation, breakableobject.cpp:99-107)
        Assert.That(PortalTooltip.FadeAlpha(0f), Is.EqualTo(1f));
        Assert.That(PortalTooltip.FadeAlpha(0.25f), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(PortalTooltip.FadeAlpha(0.5f), Is.EqualTo(0f));
        Assert.That(PortalTooltip.FadeAlpha(1.0f), Is.EqualTo(0f));

        // Removed portal does not raise FadeStarted if notified late
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 77 });
        portals.NotifyFade(portal);
        Assert.That(faded.Count, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies the client's action-key priority between InteractAction (0x12) and PortalAction (0x13)
    /// (Unk_ActionKeyManager, actionkeyobject.cpp:508, 513, 561-571): an overlapping interact object wins while the player is
    /// within its interactionDistance, and the quest portal (ActionType 0 = Interact, never Touch) wins as soon as the player
    /// stands inside the portal box outside that sphere.
    /// </summary>
    [Test]
    public void ActionKeyMatchesClientPriorityBetweenInteractObjectAndQuestPortal()
    {
        var portals = MakePortals();
        // Dismantling machine at (-750, -4800, 4800) with interactionDistance = 200;
        // Quest portal at (-750, -4650, 4799), rotZ = 90, dim = (200, 50, 350): box spans Y in [-4750, -4550]
        portals.Apply(new FieldPortalMessage
        {
            Mode = 0, Id = 99, Type = 6, TargetMap = 2000128, Visible = true, Enabled = true, ActionKind = 1,
            Position = new Vector3(-750, -4650, 4799), Rotation = new Vector3(0, 0, 90), Dimension = new Vector3(200, 50, 350),
            EndTick = 400_000,
        });
        var p = portals.ById(99);
        Assert.That(p.Kind, Is.Null, "quest portal (type 6) keeps MS2RoomEnterPortal ActionType 0 (Interact), never Touch");

        var dismantler = new Vec3(-750, -4800, 4800);
        const double interactDist = 200.0;

        // Point inside BOTH the dismantler sphere (d = 150 <= 200) and the portal box: Interact (0x12) wins over Portal (0x13)
        var insideBoth = new Vec3(-750, -4650, 4801);
        Assert.That(p.Contains(insideBoth), Is.True);
        Assert.That(Dist(insideBoth, dismantler) <= interactDist, Is.True);
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: true, talk: false, lift: false, billBoard: false),
            Is.EqualTo(ActionKeyTarget.Interact));

        // Point inside the portal box outside the dismantler sphere (d = 240 > 200): Portal (0x13) wins
        var clearPortal = new Vec3(-750, -4560, 4801);
        Assert.That(p.Contains(clearPortal), Is.True);
        Assert.That(Dist(clearPortal, dismantler) > interactDist, Is.True);
        Assert.That(ActionKeyPoll.Pick(interact: false, portal: true, talk: false, lift: false, billBoard: false),
            Is.EqualTo(ActionKeyTarget.Portal));
    }

    static double Dist(Vec3 a, Vec3 b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
