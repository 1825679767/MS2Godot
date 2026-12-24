using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// StateObserver (state 0x3f, client/ms2/stateobserver.cpp:135-568): enter/leave HUD &amp; body hide/restore,
/// WrapIndex, ObserveNext/ObservePrevious cycling and 0x3f exclusion, ObserveOther nearest pick, 300 ms switch
/// throttle and SpectateMushtopia mode 2 send, FollowTarget snap vs smooth step, NotifyKillPlayer follow, and
/// zero-allocation warm ticks.
/// </summary>
public class StateObserverTests
{
    static StateObserverController Make(List<ObservableProxy> proxies, List<IOutPacket> sent, List<string> events,
        Func<uint> clock, ref Vector3 ownerPos, Func<long, Vector3?> livePos = null)
    {
        var posBox = new[] { ownerPos };
        return new StateObserverController
        {
            NowMs = clock,
            FillProxies = dst => { for (int i = 0; i < proxies.Count; i++) dst.Add(proxies[i]); },
            FindLivePcPosition = livePos,
            GetOwnerPosition = () => posBox[0],
            SetOwnerPosition = p => posBox[0] = p,
            HideBody = h => events.Add(h ? "body:hide" : "body:show"),
            SetShadow = on => events.Add(on ? "shadow:on" : "shadow:off"),
            HideNameplate = () => events.Add("nameplate:hide"),
            CloseAllDialogs = () => events.Add("dialogs:close"),
            SetActionKeyEnabled = on => events.Add(on ? "action:on" : "action:off"),
            SetDamageEffectShown = on => events.Add(on ? "dmgfx:show" : "dmgfx:hide"),
            SetMainPlayerInfoShown = on => events.Add(on ? "info:show" : "info:hide"),
            SetQuestGuideVisible = on => events.Add(on ? "quest:show" : "quest:hide"),
            SetGameMenuVisible = on => events.Add(on ? "menu:show" : "menu:hide"),
            FlushSync = () => events.Add("sync:flush"),
            Send = p => sent.Add(p),
        };
    }

    [Test]
    public void WrapIndexMatchesClient()
    {
        Assert.That(StateObserverController.WrapIndex(0, 0), Is.EqualTo(-1));
        Assert.That(StateObserverController.WrapIndex(3, 0), Is.EqualTo(0));
        Assert.That(StateObserverController.WrapIndex(3, 3), Is.EqualTo(0));
        Assert.That(StateObserverController.WrapIndex(3, -1), Is.EqualTo(2));
        Assert.That(StateObserverController.WrapIndex(3, -4), Is.EqualTo(2));
    }

    [Test]
    public void EnterLeaveRestoresEverythingAndStaysActiveOnReenter0x3f()
    {
        var events = new List<string>();
        var pos = Vector3.Zero;
        uint t = 1000;
        var c = Make(new(), new(), events, () => t, ref pos);

        c.Enter(101);
        Assert.That(c.Active, Is.True);
        Assert.That(c.TargetId, Is.EqualTo(101));
        Assert.That(events, Is.EqualTo(new[]
        {
            "nameplate:hide", "body:hide", "shadow:off",
            "dialogs:close", "action:off", "dmgfx:hide", "info:hide", "quest:hide", "menu:hide"
        }));

        // Leave(0x3f) does nothing (stateobserver.cpp:296)
        events.Clear();
        c.Leave(StateObserverController.StateId);
        Assert.That(c.Active, Is.True);
        Assert.That(events, Is.Empty);

        // Re-entering 0x3f updates target without closing dialogs again
        c.Enter(202);
        Assert.That(c.TargetId, Is.EqualTo(202));
        Assert.That(events, Is.EqualTo(new[] { "nameplate:hide", "body:hide", "shadow:off" }));

        // Leave(1) restores every hidden flag cleanly
        events.Clear();
        c.Leave(1);
        Assert.That(c.Active, Is.False);
        Assert.That(c.TargetId, Is.EqualTo(0));
        Assert.That(events, Is.EqualTo(new[]
        {
            "body:show", "shadow:on", "action:on", "dmgfx:show", "info:show", "quest:show", "menu:show"
        }));
    }

    [Test]
    public void LeaveToDeadDoesNotRestoreBodyOrShadow()
    {
        var events = new List<string>();
        var pos = Vector3.Zero;
        uint t = 1000;
        var c = Make(new(), new(), events, () => t, ref pos);

        c.Enter(101);
        events.Clear();
        c.Leave(0xc); // StateDead (Mushtopia spectate exit while still dead)
        Assert.That(c.Active, Is.False);
        Assert.That(events, Does.Not.Contain("body:show"), "dead owner body must stay hidden on StateObserver exit");
        Assert.That(events, Does.Not.Contain("shadow:on"), "dead owner shadow must stay disabled on StateObserver exit");
        Assert.That(events, Is.EqualTo(new[] { "action:on", "dmgfx:show", "info:show", "quest:show", "menu:show" }));
    }

    [Test]
    public void ComputeExitVisibilityAndOwnerGuardsRespectDeadHiddenGhostAndRiding()
    {
        Assert.That(StateObserverController.ComputeExitVisibility(1, false, false),
            Is.EqualTo(new StateObserverController.ExitVisibility(true, true, true)), "alive normal");
        Assert.That(StateObserverController.ComputeExitVisibility(0xc, true, false),
            Is.EqualTo(new StateObserverController.ExitVisibility(false, false, true)), "normal dead");
        Assert.That(StateObserverController.ComputeExitVisibility(0xc, true, false, deadReviveInPlace: true),
            Is.EqualTo(new StateObserverController.ExitVisibility(true, false, true)), "revive-in-place dead");
        Assert.That(StateObserverController.ComputeExitVisibility(1, false, true),
            Is.EqualTo(new StateObserverController.ExitVisibility(false, true, false)), "field/ride hide reason");
        Assert.That(StateObserverController.ComputeExitVisibility(1, false, true, ghostHidden: true),
            Is.EqualTo(new StateObserverController.ExitVisibility(false, false, false)), "buff alpha-0 ghost");
        Assert.That(StateObserverController.ComputeExitVisibility(1, false, false, riding: true),
            Is.EqualTo(new StateObserverController.ExitVisibility(true, true, false)), "mounted rider");
        Assert.That(StateObserverController.ComputeExitVisibility(0x18, deadFlag: true, isHidden: false),
            Is.EqualTo(new StateObserverController.ExitVisibility(true, true, true)), "revival with DeadFlag still true before PlayerStat");
        Assert.That(StateObserverController.ComputeExitVisibility(0x18, deadFlag: false, isHidden: false),
            Is.EqualTo(new StateObserverController.ExitVisibility(true, true, true)), "revival after PlayerStat cleared DeadFlag");
        Assert.That(StateObserverController.ComputeExitVisibility(0x18, deadFlag: true, isHidden: true),
            Is.EqualTo(new StateObserverController.ExitVisibility(false, true, false)), "revival preserves PCBase hide reason");
        Assert.That(StateObserverController.ComputeExitVisibility(0x18, deadFlag: true, isHidden: true, ghostHidden: true),
            Is.EqualTo(new StateObserverController.ExitVisibility(false, false, false)), "revival preserves buff alpha-0 ghost");

        var events = new List<string>();
        var pos = Vector3.Zero;
        var c = Make(new(), new(), events, () => 1000, ref pos);
        bool dead = false, hidden = true, ghost = true;
        c.IsOwnerDead = () => dead;
        c.IsOwnerHidden = () => hidden;
        c.IsOwnerGhostHidden = () => ghost;

        c.Enter(101);
        events.Clear();
        c.Leave(1);
        Assert.That(events, Does.Not.Contain("body:show"));
        Assert.That(events, Does.Not.Contain("shadow:on"));

        // Field hide reason alone (not ghost): body stays hidden, shadow enabled restores (caller keeps simple shadow invisible)
        ghost = false;
        c.Enter(101);
        events.Clear();
        c.Leave(1);
        Assert.That(events, Does.Not.Contain("body:show"));
        Assert.That(events, Does.Contain("shadow:on"));

        // Direct 0x3f -> 0x18 (StateRevival) while DeadFlag is still true (Inbound.Revival before PlayerStat):
        // StateObserver::vfunc_5 restores body and shadow (stateobserver.cpp:293-301, scenestategame.cpp:7397-7401),
        // and LeavingToState exposes 0x18 to exit callbacks instead of a stale pre-transition 0x3f state.
        dead = true;
        hidden = false;
        int seenLeavingState = 0;
        var prevShadow = c.SetShadow;
        c.SetShadow = on => { if (on) seenLeavingState = c.LeavingToState; prevShadow(on); };
        c.Enter(101);
        events.Clear();
        c.Leave(StateObserverController.RevivalStateId);
        c.SetShadow = prevShadow;
        Assert.That(c.Active, Is.False);
        Assert.That(seenLeavingState, Is.EqualTo(StateObserverController.RevivalStateId));
        Assert.That(c.LeavingToState, Is.EqualTo(0));
        Assert.That(events, Does.Contain("body:show"), "0x3f -> 0x18 revival with DeadFlag true must restore body");
        Assert.That(events, Does.Contain("shadow:on"), "0x3f -> 0x18 revival with DeadFlag true must restore shadow");

        // Direct 0x3f -> 0x18 (StateRevival) when PlayerStat already cleared DeadFlag before Revival:
        dead = false;
        c.Enter(101);
        events.Clear();
        c.Leave(StateObserverController.RevivalStateId);
        Assert.That(c.Active, Is.False);
        Assert.That(events, Does.Contain("body:show"), "0x3f -> 0x18 revival with DeadFlag false must restore body");
        Assert.That(events, Does.Contain("shadow:on"), "0x3f -> 0x18 revival with DeadFlag false must restore shadow");
    }

    [Test]
    public void ObserveNextPreviousAndThrottleSkipObserversAndSendMode2()
    {
        var proxies = new List<ObservableProxy>
        {
            new(10, 1, "Alice", 1, new Vector3(0, 0, 0)),
            new(20, 2, "Obs", StateObserverController.StateId, new Vector3(10, 0, 0)),
            new(30, 3, "Bob", 2, new Vector3(20, 0, 0)),
            new(40, 4, "Cara", 1, new Vector3(30, 0, 0)),
        };
        var sent = new List<IOutPacket>();
        var events = new List<string>();
        var pos = Vector3.Zero;
        uint now = 500;
        var c = Make(proxies, sent, events, () => now, ref pos);
        c.Enter(10);

        // Next skips observer 20 -> goes to 30
        c.ObserveNext();
        Assert.That(c.TargetId, Is.EqualTo(30));
        Assert.That(sent.Count, Is.EqualTo(1));
        Assert.That(((SpectateMushtopiaRequest)sent[0]).TargetId, Is.EqualTo(30));

        // Throttled within 300 ms
        now = 799;
        c.ObserveNext();
        Assert.That(c.TargetId, Is.EqualTo(30));
        Assert.That(sent.Count, Is.EqualTo(1));

        // After 300 ms -> advances to 40, then wraps to 10
        now = 800;
        c.ObserveNext();
        Assert.That(c.TargetId, Is.EqualTo(40));
        now = 1200;
        c.ObserveNext();
        Assert.That(c.TargetId, Is.EqualTo(10));

        // Previous wraps back to 40
        now = 1600;
        c.ObservePrevious();
        Assert.That(c.TargetId, Is.EqualTo(40));
        Assert.That(c.GetTargetName(), Is.EqualTo("Cara"));
    }

    /// <summary>@gms 0x14059d8a0: a new target that is one of the round's winners gets the final scene's camera, once it is on the field;
    /// another target does not, and a session without winners (the Korean client) has none.</summary>
    [Test]
    public void TheCameraGoesToAWatchedWinner()
    {
        uint now = 1000;
        var triggered = new List<(int, int)>();
        long[] winners = [20];
        var c = new StateObserverController
        {
            NowMs = () => now, IsWinner = id => winners.Contains(id),
            FillProxies = dst => { foreach (int id in new[] { 10, 20 }) dst.Add(new ObservableProxy(id, id, "p" + id, 0, Vector3.Zero)); },
            FindLivePcObjectId = id => 900 + (int)id,
            GetOwnerPosition = () => Vector3.Zero, SetOwnerPosition = _ => { },
            TriggerCamera = (camera, target) => triggered.Add((camera, target)),
        };
        c.Enter(20);
        Assert.That(c.SwitchTo(10), Is.True);
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Is.Empty, "no winner");
        Assert.That(c.SwitchTo(20), Is.False, "within 300 ms");
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Is.Empty, "a refused switch");
        now += 300;
        Assert.That(c.SwitchTo(20), Is.True);
        c.Tick(ownerBodyVisible: false);
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Is.EqualTo(new[] { (StateObserverController.PendingCameraId, 920) }), "once");

        c.IsWinner = null;
        now += 300;
        c.SwitchTo(10);
        now += 300;
        c.SwitchTo(20);
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Has.Count.EqualTo(1), "the Korean client");
    }

    [Test]
    public void FollowTargetSnapsBeyond1000AndStepsSmoothlyWithin1000()
    {
        var proxies = new List<ObservableProxy>
        {
            new(10, 1, "Alice", 1, new Vector3(600, 0, 0)),
        };
        Vector3 owner = Vector3.Zero;
        var c = new StateObserverController
        {
            NowMs = () => 1000,
            FillProxies = dst => { for (int i = 0; i < proxies.Count; i++) dst.Add(proxies[i]); },
            GetOwnerPosition = () => owner,
            SetOwnerPosition = p => owner = p,
        };
        c.Enter(10);

        // Smooth step: (600 / 60) * 10 = 100 along +X
        c.Tick(ownerBodyVisible: false);
        Assert.That(owner.X, Is.EqualTo(100f).Within(1e-3f));

        // Distance > 1000: snaps directly to target
        proxies[0] = new(10, 1, "Alice", 1, new Vector3(2500, 50, 0));
        c.Tick(ownerBodyVisible: false);
        Assert.That(owner, Is.EqualTo(new Vector3(2500, 50, 0)));
    }

    [Test]
    public void FlushPendingCameraPassesLiveObjectIdAndClearsOnExit()
    {
        var proxies = new List<ObservableProxy>
        {
            new(55, 912, "Target", 1, new Vector3(10, 0, 0)),
        };
        int liveObjId = 0;
        var triggered = new List<(int CamId, int ObjId)>();
        var cleared = new List<int>();
        var c = new StateObserverController
        {
            NowMs = () => 1000,
            FillProxies = dst => { for (int i = 0; i < proxies.Count; i++) dst.Add(proxies[i]); },
            FindLivePcObjectId = id => id == 55 ? liveObjId : 0,
            GetOwnerPosition = () => Vector3.Zero,
            SetOwnerPosition = _ => { },
            TriggerCamera = (camId, objId) => triggered.Add((camId, objId)),
            ClearCamera = camId => cleared.Add(camId),
        };
        c.Enter(55);
        c.PendingCameraTargetId = 55;

        // Target not spawned yet: stays pending and triggers nothing
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Is.Empty);
        Assert.That(c.PendingCameraTargetId, Is.EqualTo(55));

        // Target spawned: triggers camera 100 with live object id and clears PendingCameraTargetId
        liveObjId = 912;
        c.Tick(ownerBodyVisible: false);
        Assert.That(triggered, Is.EqualTo(new[] { (StateObserverController.PendingCameraId, 912) }));
        Assert.That(c.PendingCameraTargetId, Is.EqualTo(0));

        // Leave(0x3f) does not clear camera; Leave(1) clears it once
        c.Leave(StateObserverController.StateId);
        Assert.That(cleared, Is.Empty);
        c.Leave(1);
        Assert.That(cleared, Is.EqualTo(new[] { StateObserverController.PendingCameraId }));
        c.ForceLeave();
        Assert.That(cleared.Count, Is.EqualTo(1));
    }

    [Test]
    public void OnKillPlayerSwitchesToKillerOrNearestOnSuicide()
    {
        var proxies = new List<ObservableProxy>
        {
            new(10, 1, "Victim", 1, new Vector3(0, 0, 0)),
            new(20, 2, "Killer", 1, new Vector3(500, 0, 0)),
            new(30, 3, "Near", 1, new Vector3(50, 0, 0)),
        };
        var sent = new List<IOutPacket>();
        var events = new List<string>();
        var pos = Vector3.Zero;
        uint now = 1000;
        var c = Make(proxies, sent, events, () => now, ref pos);
        c.Enter(10);

        // Unrelated kill does nothing
        c.OnKillPlayer("Killer", "Near");
        Assert.That(c.TargetId, Is.EqualTo(10));

        // Observed victim killed by Killer -> switches to Killer (20)
        c.OnKillPlayer("Killer", "Victim");
        Assert.That(c.TargetId, Is.EqualTo(20));

        // Suicide of observed target -> ObserveOther picks nearest non-20 (Victim at 0,0,0)
        now = 2000;
        proxies.RemoveAt(0); // Victim gone, leaving Killer(20) and Near(30)
        c.OnKillPlayer("Killer", "Killer");
        Assert.That(c.TargetId, Is.EqualTo(30));
    }

    [Test]
    public void OnASquadFieldOnlySquadMatesAreFoundAndTheKillerIsNotWatched()
    {
        var proxies = new List<ObservableProxy>
        {
            new(10, 1, "Victim", 1, new Vector3(0, 0, 0), PartyMember: true),
            new(20, 2, "Killer", 1, new Vector3(20, 0, 0)),
            new(30, 3, "Mate", 1, new Vector3(500, 0, 0), PartyMember: true),
        };
        var pos = Vector3.Zero;
        uint now = 1000;
        long After(bool squad, string killer)
        {
            var c = Make(proxies, new List<IOutPacket>(), new List<string>(), () => now += 1000, ref pos);
            c.SquadField = () => squad;
            c.Enter(10);
            c.OnKillPlayer(killer, "Victim");
            return c.TargetId;
        }
        Assert.That(After(squad: false, "Killer"), Is.EqualTo(20), "another field: the killer");
        Assert.That(After(squad: true, "Killer"), Is.EqualTo(30), "a squad field: the other squad mate, not the nearer enemy");
        Assert.That(After(squad: false, "Victim"), Is.EqualTo(20), "another field: the nearest one");
        Assert.That(After(squad: true, "Victim"), Is.EqualTo(30));
    }

    [Test]
    public void WarmTickAllocatesZeroBytes()
    {
        var proxies = new List<ObservableProxy>
        {
            new(10, 1, "Alice", 1, new Vector3(120, 0, 0)),
            new(20, 2, "Bob", 1, new Vector3(240, 0, 0)),
        };
        Vector3 owner = Vector3.Zero;
        var c = new StateObserverController
        {
            NowMs = () => 1000,
            FillProxies = dst => { for (int i = 0; i < proxies.Count; i++) dst.Add(proxies[i]); },
            FindLivePcPosition = _ => null,
            GetOwnerPosition = () => owner,
            SetOwnerPosition = p => owner = p,
        };
        c.Enter(10);
        for (int i = 0; i < 8; i++) c.Tick(false);

        long allocated = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 60; i++) c.Tick(false);
        });
        Assert.That(allocated, Is.EqualTo(0), "StateObserverController.Tick must not allocate per frame");
    }
}
