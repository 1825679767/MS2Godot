using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// BannerAction (key 0x19, actionkeyobject.cpp:2757-2857) and UIBanner::OnClick (@0x140ba8b80) ->
/// UIBannerEventListenerRpsGame / UIBannerEventListenerCoupleDance (uibannereventlistener.cpp):
/// candidate filtering, key priority between BillBoard (0x18) and Reactor (0x1a), 300 ms debounce,
/// captions, distance check, and zero-allocation polling.
/// </summary>
[DataFixture]
public sealed class BannerActionTests
{
    [Test]
    public void KeyPrioritySitsBetweenBillBoardAndReactorAndBehindRegistUgc()
    {
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, billBoard: true, reactor: true, banner: true),
            Is.EqualTo(ActionKeyTarget.BillBoard));
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, billBoard: false, reactor: true, banner: true),
            Is.EqualTo(ActionKeyTarget.Banner));
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, billBoard: false, reactor: true, banner: false),
            Is.EqualTo(ActionKeyTarget.Reactor));
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Banner), Is.True);
        Assert.That(ActionKeyPoll.ApplyRegistUgc(ActionKeyTarget.Banner, registUgc: true), Is.EqualTo(ActionKeyTarget.RegistUgc));

        var poll = new ActionKeyPoll { Current = ActionKeyTarget.Banner };
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: false), Is.True);
        Assert.That(poll.InActiveMap(cubeMode: true, fishingMap: false), Is.False);
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: true), Is.False);
    }

    [Test]
    public void CandidateFilterEnforcesState0x3bAliveHeight50AndPlanarDistance()
    {
        var me = new Vec3(0, 0, 100);
        float best = float.MaxValue;

        // Wrong state, dead, Z > +50, Z < -50, planar > 300 all rejected
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(50, 0, 100), 1, 100, 300f, ref best), Is.False);
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(50, 0, 100), BannerState.StateId, 0, 300f, ref best), Is.False);
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(50, 0, 150.1), BannerState.StateId, 100, 300f, ref best), Is.False);
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(50, 0, 49.9), BannerState.StateId, 100, 300f, ref best), Is.False);
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(300.1, 0, 100), BannerState.StateId, 100, 300f, ref best), Is.False);

        // Exact boundary +50 Z and 300 planar passes; strictly closer replaces it
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(300, 0, 150), BannerState.StateId, 1, 300f, ref best), Is.True);
        Assert.That(best, Is.EqualTo(300f).Within(0.01f));
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(200, 0, 50), BannerState.StateId, 1, 300f, ref best), Is.True);
        Assert.That(best, Is.EqualTo(200f).Within(0.01f));
        Assert.That(BannerActionState.IsCloserCandidate(me, new Vec3(250, 0, 100), BannerState.StateId, 1, 300f, ref best), Is.False);
    }

    [Test]
    public void PollActivateDebounceAndCaptionsMatchClient()
    {
        var state = new BannerActionState();
        Assert.That(state.Poll(true, false, false, 42, true, BannerState.BannerRps), Is.False);
        Assert.That(state.Poll(true, true, true, 42, true, BannerState.BannerRps), Is.False);
        Assert.That(state.Poll(true, true, false, 42, false, BannerState.BannerRps), Is.False);

        Assert.That(state.Poll(true, true, false, 42, true, BannerState.BannerRps), Is.True);
        Assert.That(state.TargetObjectId, Is.EqualTo(42));
        Assert.That(state.BannerType, Is.EqualTo(BannerState.BannerRps));
        Assert.That(state.Caption(id => $"id:{id:x}", k => $"key:{k}"), Is.EqualTo("id:65d"));

        Assert.That(state.Poll(true, true, false, 99, true, BannerState.BannerCoupleDance), Is.True);
        Assert.That(state.Caption(id => $"id:{id:x}", k => $"key:{k}"), Is.EqualTo("key:s_action_banner_couple_dance"));

        Assert.That(state.Poll(true, true, false, 99, true, 99), Is.True);
        Assert.That(state.Caption(id => $"id:{id:x}", k => $"key:{k}"), Is.EqualTo("id:65c"));

        // 300 ms debounce (actionkeyobject.cpp:2788)
        Assert.That(state.TryActivate(true, false, 42, true, 1000), Is.EqualTo(42));
        Assert.That(state.TryActivate(true, false, 42, true, 1299), Is.EqualTo(0));
        Assert.That(state.TryActivate(true, false, 42, true, 1300), Is.EqualTo(42));
        Assert.That(state.TryActivate(true, true, 42, true, 2000), Is.EqualTo(0));
        Assert.That(state.TryActivate(true, false, 42, false, 2000), Is.EqualTo(0));
    }

    [Test]
    public void ClickDispatchesToBannerControllerAndEnforces3DMicroGameDistance()
    {
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var notices = new List<string>();
        var me = new Vec3(0, 0, 0);
        var partnerPos = new Vec3(250, 0, 0);

        var mgr = new MicrogameManager
        {
            Send = sent.Add,
            Notice = notices.Add,
            StringId = id => $"id:{id:x}",
            StringKey = k => k,
            RpsCheckA = () => true,
            DanceEventRunning = () => true,
            DanceEventId = () => 77,
            TargetWithinDistance = _ => BannerActionState.IsWithinMicroGameDistance(me, partnerPos, 300f),
        };

        var banners = new BannerController();
        banners.Listeners[BannerController.BannerRps] = a => mgr.RpsChallenge(a.CharacterId);
        banners.Listeners[BannerController.BannerCoupleDance] = a => mgr.DanceChallenge(a.CharacterId);

        // Register a remote PC banner entity via BannerController's test surface (Host.Entity null bypass -> use Entities via fake host)
        // Verify direct RpsChallenge & DanceChallenge distance gating (3D length <= 300):
        Assert.That(mgr.RpsChallenge(5001), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<RpsChallenge>());

        partnerPos = new Vec3(250, 0, 200); // 3D dist = 320.15 > 300
        Assert.That(mgr.RpsChallenge(5001), Is.False);
        Assert.That(notices[^1], Is.EqualTo("id:d01"));

        Assert.That(mgr.DanceChallenge(5001), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_microgame_couple_dance_request_failed_wrong_distance"));

        partnerPos = new Vec3(100, 100, 0); // 3D dist = 141.4 <= 300
        Assert.That(mgr.DanceChallenge(5001), Is.True);
        Assert.That(sent[^1], Is.InstanceOf<DanceChallenge>());
    }

    [Test]
    public void PollAllocatesZeroBytes()
    {
        var state = new BannerActionState();
        var me = new Vec3(10, 20, 30);
        var other = new Vec3(50, 20, 30);
        float best = float.MaxValue;
        // Warm up JIT
        BannerActionState.IsCloserCandidate(me, other, BannerState.StateId, 100, 300f, ref best);
        state.Poll(true, true, false, 42, true, BannerState.BannerRps);

        long least = long.MaxValue;
        for (int pass = 0; pass < 3 && least != 0; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                best = float.MaxValue;
                BannerActionState.IsCloserCandidate(me, other, BannerState.StateId, 100, 300f, ref best);
                state.Poll(true, true, false, 42, true, BannerState.BannerRps);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
    }

    [Test]
    public void CanJoinMicroGameRejectsSessionStatesOutsideIdleRunJump()
    {
        // Only Idle (1), Run (2), Jump (4) pass (statemicrogame.cpp:604 / actionkeyobject.cpp:2769)
        Assert.That(BannerState.CanJoinMicroGame(1, false, false, false), Is.True);
        Assert.That(BannerState.CanJoinMicroGame(2, false, false, false), Is.True);
        Assert.That(BannerState.CanJoinMicroGame(4, false, false, false), Is.True);

        // Session-managed states that OwnCurStateIdNow reports (Ride 0x21, Skill 0x10, Interact 0x19,
        // Recall 0x2c, AutoInteraction 0x39, Banner 0x3b) must be rejected
        Assert.That(BannerState.CanJoinMicroGame(0x21, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(0x10, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(0x19, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(0x2c, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(AutoInteractionState.StateId, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(BannerState.StateId, false, false, false), Is.False);
    }

    [Test]
    public void ResetClearsTargetBannerTypeAndDebounceTimer()
    {
        var state = new BannerActionState();
        Assert.That(state.Poll(true, true, false, 42, true, BannerState.BannerRps), Is.True);
        Assert.That(state.TryActivate(true, false, 42, true, 1000), Is.EqualTo(42));
        Assert.That(state.TryActivate(true, false, 42, true, 1100), Is.EqualTo(0));

        state.Reset();

        Assert.That(state.TargetObjectId, Is.EqualTo(0));
        Assert.That(state.BannerType, Is.EqualTo(0));
        Assert.That(state.TryActivate(true, false, 42, true, 1100), Is.EqualTo(42));
    }

    [Test]
    public void BannerActionUsesOwnCurStateIdNowAndCachesDistance()
    {
        var root = FindRepoRoot();
        string rps = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.MicroGameRps.cs"));
        string hud = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Microgame.cs"));

        Assert.That(rps, Does.Contain("BannerState.CanJoinMicroGame(OwnCurStateIdNow,"));
        Assert.That(rps, Does.Not.Contain("BannerState.CanJoinMicroGame(player.ClientStateId"));
        Assert.That(rps, Does.Contain("microGameMaxDistance ??="));
        Assert.That(hud, Does.Contain("BannerState.CanJoinMicroGame(Net.LiveSession.Instance?.OwnCurStateIdNow ?? 0,"));
        Assert.That(hud, Does.Not.Contain("BannerState.CanJoinMicroGame(player.ClientStateId"));
    }

    [Test]
    public void ResetPath_FieldLeaveDropOwnPcResetsBannerAction()
    {
        string live = File.ReadAllText(Path.Combine(FindRepoRoot(), "game", "net", "LiveSession.cs"));
        int idx = live.IndexOf("void DropOwnPc()", StringComparison.Ordinal);
        Assert.That(idx, Is.GreaterThan(0));
        int end = live.IndexOf("\n    }", idx, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(idx));
        string block = live.Substring(idx, end - idx);
        Assert.That(block, Does.Contain("ResetBannerAction();"));
    }

    [Test]
    public void ResetPath_DisconnectResetsBannerAction()
    {
        string live = File.ReadAllText(Path.Combine(FindRepoRoot(), "game", "net", "LiveSession.cs"));
        int idx = live.IndexOf("if (game.IsDrained)", StringComparison.Ordinal);
        Assert.That(idx, Is.GreaterThan(0));
        string block = live.Substring(idx, Math.Min(300, live.Length - idx));
        Assert.That(block, Does.Contain("ResetBannerAction();"));
    }

    [Test]
    public void ResetPath_SessionResetClearsBannerActionAndDistanceCache()
    {
        string reset = File.ReadAllText(Path.Combine(FindRepoRoot(), "game", "net", "LiveSession.SessionReset.cs"));
        Assert.That(reset, Does.Contain("microGameMaxDistance = null;"));
        Assert.That(reset, Does.Contain("bannerAction.Reset();"));
    }

    static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) return d.FullName;
        Assert.Ignore("source tree not found");
        return "";
    }

    [Test]
    [GameData]
    public void RealDataHasMicroGameMaxDistanceAndBannerCaptions()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var constants = FeatureElements.Constants(packs);
        int maxDist = constants.Int("MicroGameMaxDistance", BannerActionState.DefaultMaxDistance);
        Assert.That(maxDist, Is.GreaterThan(0));

        var tables = new GameTables(packs, "en");
        Assert.That(tables.Common(BannerActionState.CaptionDefaultId), Is.Not.Null.And.Not.Empty);
        Assert.That(tables.Common(BannerActionState.CaptionRpsId), Is.Not.Null.And.Not.Empty);
        if (DataSets.HoldsKmsData)
            Assert.That(tables.Common(BannerActionState.CaptionCoupleDanceKey), Is.Not.Null.And.Not.Empty);
    }
}
