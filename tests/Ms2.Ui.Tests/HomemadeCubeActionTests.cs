using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// HomemadeCubeAction (action key 2, actionkeyobject.cpp:523, :2600-2683), CHomemadeCubeObject::vfunc_8 / vfunc_15 /
/// FUN_141229000 (functioncubeobject.cpp:1234-1413, :2976-2992), StateHomemade (PC state 0x37, statehomemade.cpp:151-399),
/// FunctionCube modes 9/10 (functioncubeobject.cpp:2492-2553), and CubeCellMap owner forwarding (cubemapinformationservice_3.cpp:3349).
/// GitHub issue #193.
/// </summary>
public sealed class HomemadeCubeActionTests
{
    static ObjectData MakeCubeObject(int controlType, int stateChangeAction = 1, int defaultState = 1,
        int recipeId = 60000011, int stateChangePermission = 0, int forbidExceptOwner = 0, int uiFunction = 0)
    {
        var d = new ObjectData();
        d.Cube.Enabled = true;
        d.Cube.ControlType = controlType;
        d.Cube.StateChangeAction = stateChangeAction;
        d.Cube.DefaultState = defaultState;
        d.Cube.RecipeId = recipeId;
        d.Cube.StateChangePermission = stateChangePermission;
        d.Cube.ForbidExceptOwner = forbidExceptOwner;
        d.Cube.UiFunction = uiFunction;
        return d;
    }

    [Test]
    public void ActionKeyPickPlacesHomemadeCubeBetweenFunctionCubeAndNurturing()
    {
        // Unk_ActionKeyManager::m_actions CRBMap: key 1 FunctionCube < key 2 HomemadeCube < key 3 Nurturing < key 4 Gathering
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: true, talk: true, lift: true, billBoard: true,
            functionCube: true, nurturing: true, homemadeCube: true), Is.EqualTo(ActionKeyTarget.FunctionCube));
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: true, talk: true, lift: true, billBoard: true,
            functionCube: false, nurturing: true, homemadeCube: true), Is.EqualTo(ActionKeyTarget.HomemadeCube));
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: true, talk: true, lift: true, billBoard: true,
            functionCube: false, nurturing: true, homemadeCube: false), Is.EqualTo(ActionKeyTarget.Nurturing));

        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.HomemadeCube), Is.False, "key 2 precedes key 0x10");
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Nurturing), Is.False, "key 3 precedes key 0x10");

        var poll = new ActionKeyPoll { Current = ActionKeyTarget.HomemadeCube };
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: false), Is.True);
        Assert.That(poll.InActiveMap(cubeMode: true, fishingMap: false), Is.False, "not in cube mode map");
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: true), Is.False, "not in fishing map");
    }

    [Test]
    public void PollFiltersRangeLayerStateMasteryOwnerDesignModeAndTogglesHighlights()
    {
        var cubes = new FunctionCubes();
        // Rice paddy (kind 8) in state 2 (available) at dist 80
        var rice = cubes.Place(10, 5, MakeCubeObject(8, recipeId: 60000011), itemId: 50400191, owner: 100L, new Vector3(80, 0, 0));
        cubes.Apply(new FunctionCubeState(rice.Id, 2, true));
        // Chicken pen (kind 7) in state 2 at dist 140
        var chicken = cubes.Place(11, 5, MakeCubeObject(7, recipeId: 50000001), itemId: 50400159, owner: 100L, new Vector3(140, 0, 0));
        cubes.Apply(new FunctionCubeState(chicken.Id, 2, true));
        // Cooldown (state 1) at dist 20: must be skipped
        var cooling = cubes.Place(12, 5, MakeCubeObject(8, recipeId: 60000011), itemId: 50400191, owner: 100L, new Vector3(20, 0, 0));
        // Wrong Z layer (160 cm up) at dist 160: must be skipped
        var upper = cubes.Place(13, 5, MakeCubeObject(8, recipeId: 60000011), itemId: 50400191, owner: 100L, new Vector3(0, 0, 160));
        cubes.Apply(new FunctionCubeState(upper.Id, 2, true));
        // Out of range (350 > 300): must be skipped
        var far = cubes.Place(14, 5, MakeCubeObject(8, recipeId: 60000011), itemId: 50400191, owner: 100L, new Vector3(350, 0, 0));
        cubes.Apply(new FunctionCubeState(far.Id, 2, true));
        // StateChangePermission = 1 (m_n84, FUN_140e5cc00) owned by another account (200 != 100): must be skipped
        var foreign = cubes.Place(15, 5, MakeCubeObject(8, recipeId: 60000011, stateChangePermission: 1), itemId: 50400191, owner: 200L, new Vector3(30, 0, 0));
        cubes.Apply(new FunctionCubeState(foreign.Id, 2, true));
        // ForbidExceptOwner = 1 alone (m_nF8, NOT m_n84) with StateChangePermission = 0 must NOT block a visitor
        var visitorOk = cubes.Place(17, 5, MakeCubeObject(8, recipeId: 60000011, stateChangePermission: 0, forbidExceptOwner: 1), itemId: 50400191, owner: 200L, new Vector3(200, 0, 0));
        cubes.Apply(new FunctionCubeState(visitorOk.Id, 2, true));
        // High mastery recipe (requires 500, player has 100): must be skipped
        var locked = cubes.Place(16, 5, MakeCubeObject(8, recipeId: 60000015), itemId: 50400195, owner: 100L, new Vector3(40, 0, 0));
        cubes.Apply(new FunctionCubeState(locked.Id, 2, true));

        var highlights = new List<(int Key, bool On)>();
        var action = new HomemadeCubeActionState();
        uint MasteryOf(int type) => 100u;
        uint ReqOf(int rec) => rec == 60000015 ? 500u : 0u;

        // Design/planner mode (PlotMode == 1) refuses everything
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, 100L, designMode: true, MasteryOf, ReqOf, (k, on) => highlights.Add((k, on))), Is.False);
        Assert.That(highlights, Is.Empty);

        // Normal poll: picks rice (nearest at 80) and collects rice, chicken, and visitorOk; highlights all three
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, 100L, designMode: false, MasteryOf, ReqOf, (k, on) => highlights.Add((k, on))), Is.True);
        Assert.That(action.CurrentId, Is.EqualTo(rice.Id));
        Assert.That(action.UsableCubes.Select(c => c.Id), Is.EquivalentTo(new[] { rice.Id, chicken.Id, visitorOk.Id }));
        Assert.That(highlights, Is.EquivalentTo(new[] { (10, true), (11, true), (17, true) }));
        Assert.That(cooling.State, Is.EqualTo(1));

        // Caption groups and sorts in CAtlMap order (actionkeyobject.cpp:2640-2661)
        string cap = action.Caption(id => id == 0x634 ? "Action - {0}" : "", id => id == 50400191 ? "Rice Paddy" : "Chicken Pen");
        Assert.That(cap, Is.EqualTo("Action - Chicken Pen x1, Rice Paddy x2"));

        // Clear (e.g. preempted by Build Mode / key 1 / fishing / death) must turn off all active highlights
        highlights.Clear();
        action.Clear((k, on) => highlights.Add((k, on)));
        Assert.That(highlights, Is.EquivalentTo(new[] { (10, false), (11, false), (17, false) }));
        Assert.That((rice.Highlighted, chicken.Highlighted, visitorOk.Highlighted), Is.EqualTo((false, false, false)));

        // Re-poll and walk out of range: highlights switch off (FUN_1412277d0(false))
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, 100L, designMode: false, MasteryOf, ReqOf, (k, on) => highlights.Add((k, on))), Is.True);
        highlights.Clear();
        Assert.That(action.Poll(cubes, new Vector3(1000, 0, 0), 300f, 100L, designMode: false, MasteryOf, ReqOf, (k, on) => highlights.Add((k, on))), Is.False);
        Assert.That(highlights, Is.EquivalentTo(new[] { (10, false), (11, false), (17, false) }));

        // Removing homemade cubes drops them from CollectHomemade (L1)
        cubes.Remove(visitorOk.Id);
        var collected = new List<FunctionCubes.Cube>();
        cubes.CollectHomemade(collected, 100L);
        Assert.That(collected.Select(c => c.Id), Does.Not.Contain(visitorOk.Id));
    }

    /// <summary>A crop placed again in its cell is a new cube, and the outline is kept by the cell: out of reach, or the last cube
    /// taken away, by the next poll, it goes off all the same.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void ACropPlacedAgainOrTakenAwayLeavesNoOutline(bool again)
    {
        var cubes = new FunctionCubes();
        FunctionCubes.Cube Place()
        {
            var c = cubes.Place(10, 5, MakeCubeObject(8, recipeId: 60000011), itemId: 50400191, owner: 100L, new Vector3(80, 0, 0));
            cubes.Apply(new FunctionCubeState(c.Id, 2, true));
            return c;
        }
        var first = Place();
        var log = new List<(int Key, bool On)>();
        var action = new HomemadeCubeActionState();
        bool Poll(Vector3 at) => action.Poll(cubes, at, 300f, 100L, designMode: false, _ => 100u, _ => 0u, (k, on) => log.Add((k, on)));
        Assert.That(Poll(Vector3.Zero), Is.True);
        Assert.That(log, Is.EqualTo(new[] { (10, true) }));

        if (again) Place();
        else Assert.That(cubes.Remove(first.Id), Is.True);
        log.Clear();
        Assert.That(Poll(new Vector3(5000, 0, 0)), Is.False);
        Assert.That(log, Is.EqualTo(new[] { (10, false) }));
        log.Clear();
        action.Clear((k, on) => log.Add((k, on)));
        Assert.That(log, Is.Empty);
    }

    [Test]
    public void NearerHomemadeCubeHandsOffFromFunctionCubeActionKey1ToKey2()
    {
        // CHomemadeCubeObject::vfunc_15 (@0x141228680) returns 1, so FunctionCubeService::FUN_141230f60 picks a nearer
        // homemade cube over a farther kind-3 switch, and FunctionCubeAction::vfunc_1 (:2047-2048) returns 0 for kind 7/8,
        // handing the action key to HomemadeCubeAction (key 2).
        var cubes = new FunctionCubes();
        var paddy = cubes.Place(1, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(40, 0, 0));
        cubes.Apply(new FunctionCubeState(paddy.Id, 2, false));
        cubes.Place(2, 5, MakeCubeObject(3, defaultState: 0, recipeId: 0), 50400001, 100L, new Vector3(100, 0, 0));

        var fcAction = default(FunctionCubeActionState);
        Assert.That(fcAction.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false, accountId: 100L), Is.False,
            "nearer kind-8 cube causes FunctionCubeAction (key 1) to yield");

        var hmAction = new HomemadeCubeActionState();
        Assert.That(hmAction.Poll(cubes, Vector3.Zero, 300f, 100L, false, _ => 0u, _ => 0u), Is.True);
        Assert.That(hmAction.CurrentId, Is.EqualTo(paddy.Id));
    }

    [Test]
    public void DecideUseHandlesHarvestFeedRideOffLackMesoAndAlreadyInState()
    {
        var cubes = new FunctionCubes();
        var ready = cubes.Place(1, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, Vector3.Zero);
        cubes.Apply(new FunctionCubeState(ready.Id, 2, false));
        var empty = cubes.Place(2, 5, MakeCubeObject(7, defaultState: 0, recipeId: 50000001), 50400159, 100L, Vector3.Zero);

        var action = new HomemadeCubeActionState();

        // State 2, on foot -> StateHomemade sub 0x8f
        var d1 = action.DecideUse(cubes, ready.Id, false, 0, 0, true, 0, 0, riding: false, curStateId: 1);
        Assert.That((d1.Outcome, d1.SubState), Is.EqualTo((HomemadeCubeActionState.UseOutcome.EnterState, HomemadeState.SubHarvest)));

        // State 2, already in StateHomemade (0x37) -> refused (functioncubeobject.cpp:1309)
        var d2 = action.DecideUse(cubes, ready.Id, false, 0, 0, true, 0, 0, riding: false, curStateId: HomemadeState.StateId);
        Assert.That(d2.Outcome, Is.EqualTo(HomemadeCubeActionState.UseOutcome.None));

        // State 2, riding -> RideOffHomemade(0, id, recipeId, 6, 0x8f)
        var d3 = action.DecideUse(cubes, ready.Id, false, 0, 0, true, 0, 0, riding: true, curStateId: 0x21);
        Assert.That(d3.Outcome, Is.EqualTo(HomemadeCubeActionState.UseOutcome.RideOff));
        Assert.That((d3.RideOff.Text28, d3.RideOff.Value30, d3.RideOff.Value34, d3.RideOff.Value38),
            Is.EqualTo((ready.Id, 60000011, (ushort)6, HomemadeState.SubHarvest)));

        // State 0, insufficient meso -> LackMeso (:1278-1280)
        var d4 = action.DecideUse(cubes, empty.Id, false, 0, 0, true, recipeMeso: 500, playerMeso: 100, riding: false, curStateId: 1);
        Assert.That(d4.Outcome, Is.EqualTo(HomemadeCubeActionState.UseOutcome.LackMeso));

        // State 0, enough meso -> sub 0x8e
        var d5 = action.DecideUse(cubes, empty.Id, false, 0, 0, true, recipeMeso: 500, playerMeso: 500, riding: false, curStateId: 1);
        Assert.That((d5.Outcome, d5.SubState), Is.EqualTo((HomemadeCubeActionState.UseOutcome.EnterState, HomemadeState.SubFeed)));
    }

    /// <summary>The global client's vfunc_2 (0x1404fe1f0): with content 0x3b shut down the cubes of somebody else's home are refused, the
    /// own ones work.</summary>
    [TestCase(false, false, HomemadeCubeActionState.UseOutcome.EnterState)]
    [TestCase(true, true, HomemadeCubeActionState.UseOutcome.EnterState)]
    [TestCase(true, false, HomemadeCubeActionState.UseOutcome.Shutdown)]
    public void AShutDownHomemadeCubeIsRefusedInSomebodyElsesHome(bool shutdown, bool ownHome, HomemadeCubeActionState.UseOutcome expected)
    {
        var cubes = new FunctionCubes();
        var ready = cubes.Place(1, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, Vector3.Zero);
        cubes.Apply(new FunctionCubeState(ready.Id, 2, false));
        var d = new HomemadeCubeActionState().DecideUse(cubes, ready.Id, false, 0, 0, true, 0, 0, riding: false, curStateId: 1, shutdown, ownHome);
        Assert.That(d.Outcome, Is.EqualTo(expected));
    }

    [Test]
    public void StateHomemadeAnimationsPacketsAndLifeSkillRepliesMatchClientOnKmsAndGms2()
    {
        // statehomemade.cpp:296-305
        Assert.That(HomemadeState.ActionAnimation(HomemadeState.SubHarvest), Is.EqualTo("Object_React_C"));
        Assert.That(HomemadeState.ActionAnimation(HomemadeState.SubSuccess), Is.EqualTo("Breed_End_A"));
        Assert.That(HomemadeState.ActionAnimation(HomemadeState.SubFail), Is.EqualTo("Breed_End_B"));
        Assert.That(HomemadeState.ActionAnimation(HomemadeState.SubFeed), Is.EqualTo("Breed_Idle_A"));

        var cubes = new FunctionCubes();
        var c1 = cubes.Place(10, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(100, 0, 0));
        var c2 = cubes.Place(11, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(200, 0, 0));
        cubes.Apply(new FunctionCubeState(c1.Id, 2, false));
        cubes.Apply(new FunctionCubeState(c2.Id, 2, false));

        var st = new HomemadeState();
        st.Enter(HomemadeState.SubHarvest, new Vector3(100, 0, 0), 300f, 100L, cubes, _ => true, out var mode4);
        Assert.That(mode4, Is.EquivalentTo(new[] { c1.Id, c2.Id }));

        // KMS wire format: batched mode 4
        var kmsSent = new List<IOutPacket>();
        FunctionCubeHomemadeRequest.SendBegin(mode4, ProtocolProfile.Kms2525, kmsSent.Add);
        Assert.That(kmsSent, Has.Count.EqualTo(1));
        Assert.That(kmsSent[0], Is.InstanceOf<FunctionCubeHomemadeRequest>());
        var w = new ByteWriter();
        kmsSent[0].Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(FunctionCubeHomemadeRequest.Begin));
        Assert.That(r.ReadInt(), Is.EqualTo(2));

        // GMS2 StateHomemade::vfunc_4 (0x1406b89e0-0x1406b8cc3): sends ZERO packets on cast start
        var gmsSent = new List<IOutPacket>();
        FunctionCubeHomemadeRequest.SendBegin(mode4, ProtocolProfile.Gms2, gmsSent.Add);
        Assert.That(gmsSent, Is.Empty, "GMS2 sends no packet on StateHomemade enter (vfunc_4)");

        Assert.That(st.TryComplete(_ => true, out _), Is.False, "not complete before OnCastingFinished");
        st.OnCastingFinished();
        Assert.That(st.TryComplete(c => c == c1, out var mode5), Is.True);
        Assert.That(mode5, Is.EqualTo(new[] { c1.Id }));

        kmsSent.Clear();
        FunctionCubeHomemadeRequest.SendEnd(mode5, ProtocolProfile.Kms2525, kmsSent.Add);
        Assert.That(kmsSent, Has.Count.EqualTo(1));
        w = new ByteWriter();
        kmsSent[0].Write(w);
        r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(FunctionCubeHomemadeRequest.End));
        Assert.That(r.ReadInt(), Is.EqualTo(1));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(c1.Id));
        Assert.That(r.ReadByte(), Is.EqualTo(1));

        // GMS2 StateHomemade::vfunc_3 (0x1406b8e00-0x1406b915e): collects at cast completion with watchCooldown: true
        // (skipping state 1) and sends one single-cube mode 4 packet per cube (0x1406b9061-0x1406b90ab)
        cubes.Apply(new FunctionCubeState(c2.Id, 1, false));
        Assert.That(st.TryCompleteGms2(new Vector3(100, 0, 0), 300f, 100L, cubes,
            c => FunctionCubes.CanUseHomemade(c, watchCooldown: true, false, 0, 0), out var gms2EndIds), Is.True);
        Assert.That(gms2EndIds, Is.EqualTo(new[] { c1.Id }), "GMS2 completion re-collects with watchCooldown=true (excludes state 1)");
        gmsSent.Clear();
        FunctionCubeHomemadeRequest.SendEnd(gms2EndIds, ProtocolProfile.Gms2, gmsSent.Add);
        Assert.That(gmsSent, Has.Count.EqualTo(1), "GMS2 sends one mode-4 packet per cube on cast completion");
        var gw = new ByteWriter();
        ((IProfileOutPacket)gmsSent[0]).Write(gw, ProtocolProfile.Gms2);
        var gr = new ByteReader(gw.ToArray());
        Assert.That(gr.ReadByte(), Is.EqualTo(4));
        Assert.That(gr.ReadUnicodeString(), Is.EqualTo(c1.Id));
        Assert.That(gr.ReadByte(), Is.EqualTo(1));
        Assert.That(gr.Available, Is.Zero);

        // OnCastingCancelled marks CastCancelled so PlayerHomemade leaves StateHomemade without getting stuck (M3)
        st.Enter(HomemadeState.SubHarvest, new Vector3(100, 0, 0), 300f, 100L, cubes, _ => true, out _);
        Assert.That(st.CastCancelled, Is.False);
        st.OnCastingCancelled();
        Assert.That(st.CastCancelled, Is.True);
        st.Exit();
        Assert.That(st.CastCancelled, Is.False);

        // FunctionCubeReply LifeSkillSuccess (KMS 9 / GMS2 8) & LifeSkillFail (KMS 10 / GMS2 9)
        var okReply = new FunctionCubeReply(FunctionCubeKind.LifeSkillSuccess, 9, Array.Empty<FunctionCubeState>(),
            Owner: 777L, CubeId: c1.Id, Flag: false, Time: 1700000123L, Count: 2, Error: 0);
        var resOk = cubes.Apply(okReply, ownCharacterId: 777L, hasOwnPc: true);
        Assert.That((resOk.Action, resOk.Cube, resOk.Count, c1.HarvestTime),
            Is.EqualTo((FunctionCubes.UseAction.HomemadeSuccess, c1, 2, 1700000123L)));
        Assert.That(cubes.Apply(okReply, ownCharacterId: 888L, hasOwnPc: true).Action, Is.EqualTo(FunctionCubes.UseAction.None),
            "other character's result ignored");

        var failReply = new FunctionCubeReply(FunctionCubeKind.LifeSkillFail, 10, Array.Empty<FunctionCubeState>(),
            Owner: 777L, CubeId: c1.Id, Flag: false, Time: 1700000456L, Count: 0, Error: 0);
        var resFail = cubes.Apply(failReply, ownCharacterId: 777L, hasOwnPc: true);
        Assert.That((resFail.Action, resFail.Cube, c1.HarvestTime),
            Is.EqualTo((FunctionCubes.UseAction.HomemadeFail, c1, 1700000456L)));

        st.Exit();
        Assert.That((st.Active, st.Sub, st.CastFinished, st.CastCancelled, st.ActiveCubes.Count), Is.EqualTo((false, 0, false, false, 0)));
    }

    [Test]
    public void CubeCellMapForwardsPlotOwnerToFunctionCube()
    {
        // CubeMapInformationService::FUN_1410d0000 (@0x1410d0000, cubemapinformationservice_3.cpp:3349): GetOwnerId(field50, field54)
        var map = new CubeCellMap();
        map.Plots.SetOwner(plot: 1, block: 0, name: "Home", ownerId: 424242L);
        var obj = MakeCubeObject(8, recipeId: 60000011, stateChangePermission: 1);
        map.InstallObjectOf = id => id == 50400191 ? (5, obj) : null;

        int key = CubeCell.Key(2, 3, 1);
        Assert.That(map.Place(key, new CubeItemInfo { ItemId = 50400191 }, _ => true, rotation: 0f, group: 1, floor: 0), Is.True);
        var fc = map.Functions.Find(FunctionCubes.Key(4, key));
        Assert.That(fc, Is.Not.Null);
        Assert.That(fc.Owner, Is.EqualTo(424242L), "function cube owner must come from OwnerIdOf(group, floor)");

        // With StateChangePermission = 1 (m_n84), owner 424242 sees it while visitor 999999 does not
        map.Functions.Apply(new FunctionCubeState(fc.Id, 2, false));
        var action = new HomemadeCubeActionState();
        Assert.That(action.Poll(map.Functions, fc.Position, 300f, 424242L, false, _ => 0u, _ => 0u), Is.True);
        Assert.That(action.Poll(map.Functions, fc.Position, 300f, 999999L, false, _ => 0u, _ => 0u), Is.False);
    }

    [Test]
    public void HomemadePollAndCompleteAllocateZeroBytes()
    {
        var cubes = new FunctionCubes();
        for (int i = 0; i < 6; i++)
        {
            var c = cubes.Place(i + 1, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(i * 40f, 0, 0));
            cubes.Apply(new FunctionCubeState(c.Id, 2, false));
        }

        var action = new HomemadeCubeActionState();
        var state = new HomemadeState();
        var pos = new Vector3(40, 0, 0);
        Func<int, uint> mast = _ => 100u;
        Func<int, uint> req = _ => 0u;
        Func<int, string> common = id => id == 0x634 ? "Action - {0}" : "";
        Func<int, string> itemName = _ => "Rice Paddy";
        Func<FunctionCubes.Cube, bool> canUse = _ => true;

        // Warm up JIT + caption cache (both delegate and GameTables overloads, M1)
        action.Poll(cubes, pos, 300f, 100L, false, mast, req);
        _ = action.Caption(common, itemName);
        _ = action.Caption((GameTables)null);
        state.Enter(HomemadeState.SubHarvest, pos, 300f, 100L, cubes, canUse, out _);
        state.OnCastingFinished();
        state.TryComplete(canUse, out _);
        state.TryCompleteGms2(pos, 300f, 100L, cubes, canUse, out _);

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                bool hit = action.Poll(cubes, pos, 300f, 100L, false, mast, req);
                var target = ActionKeyPoll.Pick(false, false, false, false, false, homemadeCube: hit);
                string cap = action.Caption((GameTables)null);
                bool doneKms = state.TryComplete(canUse, out _);
                bool doneGms = state.TryCompleteGms2(pos, 300f, 100L, cubes, canUse, out _);
                if (target != ActionKeyTarget.HomemadeCube || cap == null || !doneKms || !doneGms) Assert.Fail();
            }
        });
        Assert.That(bytes, Is.Zero, "per-poll homemade cube poll, GameTables cached caption, pick, and KMS/GMS2 completion check must allocate 0 bytes");
    }

    static GemEquip MakeGemEquip(bool usable = true)
    {
        var c = new ChatBalloonController { TickMs = () => 0, Duration = 5000 };
        return new GemEquip(c, new ChatBalloonController.Actor { ObjectId = 1, IsPc = true }) { CanUse = _ => usable };
    }

    [Test]
    public void AutoGatherBadgeHomemadeLoopRestartsOnReadyCubeAndStopsOnEveryCondition()
    {
        // StateHomemade::HasCubeInReach (@0x140ca4fd0, statehomemade.cpp:318-346; GMS2 @0x1406b9570),
        // EndOfSequence (@0x140ca4d50, :268-280), and vfunc_8 (@0x140ca4ad0, :251-255).
        var cubes = new FunctionCubes();
        var rice = cubes.Place(10, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(100, 0, 0));
        cubes.Apply(new FunctionCubeState(rice.Id, 2, false));

        var gems = MakeGemEquip();
        var mastery = new MasteryData();
        var recipeXml = XDocument.Parse(
            "<ms2>" +
            "<receipe id='60000011' masteryType='6' requireMastery='0' highPropLimitCount='2' normalPropLimitCount='3'/>" +
            "<receipe id='50000001' masteryType='5' requireMastery='100' highPropLimitCount='2' normalPropLimitCount='3'/>" +
            "</ms2>");
        var table = new MasteryRecipeTable(recipeXml);
        var pos = new Vector3(100, 0, 0);
        bool designMode = false;
        uint masteryExp = 200u;
        Func<FunctionCubes.Cube, bool> canUseWatch = c => FunctionCubes.CanUseHomemade(c, watchCooldown: true, designMode,
            masteryExp, table.Find(c.RecipeId)?.RequireMastery ?? 0u);
        Func<int, int> limitState = id => table.LimitState(id, mastery.Gathering);

        var st = new HomemadeState();

        // 1. Without Auto-Gathering Badge (slot 9): EndOfSequence exits to Idle; never enters SubWait (0x92).
        Assert.That(gems.Worn(GemEquip.AutoMasteryType), Is.False);
        st.Enter(HomemadeState.SubSuccess, pos, 300f, 100L, cubes, _ => true, out _);
        Assert.That(st.OnSequenceEnded(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.ExitToIdle));
        Assert.That(st.Sub, Is.EqualTo(HomemadeState.SubSuccess));

        // 2. Equip Auto-Gathering Badge (GEM_AUTOMASTERY = 9): EndOfSequence on 0x90/0x91 enters SubWait (0x92),
        // even when the cube is in cooldown (State == 1) because HasCubeInReach(0) skips FUN_141229000(1).
        gems.Equip(GemEquip.AutoMasteryType, new GemEquip.Gem(70100002, 70100002));
        Assert.That(gems.Worn(GemEquip.AutoMasteryType), Is.True);
        cubes.Apply(new FunctionCubeState(rice.Id, 1, false));
        Assert.That(st.HasCubeInReach(watchReady: false, true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.True,
            "HasCubeInReach(0) ignores State == 1 cooldown");
        Assert.That(st.HasCubeInReach(watchReady: true, true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False,
            "HasCubeInReach(1) requires FUN_141229000(1) (State != 1)");

        Assert.That(st.OnSequenceEnded(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.Wait));
        Assert.That(st.Sub, Is.EqualTo(HomemadeState.SubWait));
        Assert.That(st.ShouldRestartHarvest(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, canUseWatch, limitState),
            Is.False, "waits in 0x92 while only cube is cooling down");

        // 3. Another cube in reach is ready (or the cube regenerates to State 2): ShouldRestartHarvest -> true -> re-enter 0x8f!
        var pen = cubes.Place(11, 5, MakeCubeObject(7, recipeId: 50000001), 50400159, 100L, new Vector3(150, 0, 0));
        cubes.Apply(new FunctionCubeState(pen.Id, 2, false));
        Assert.That(st.ShouldRestartHarvest(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, canUseWatch, limitState),
            Is.True, "restarts harvest as soon as a ready cube is in reach");

        // Re-entering 0x8f sends the exact same harvest packets as a manual harvest (no extra packets)
        st.Enter(HomemadeState.SubHarvest, pos, 300f, 100L, cubes, c => FunctionCubes.CanUseHomemade(c, false, false, masteryExp,
            table.Find(c.RecipeId)?.RequireMastery ?? 0u), out var beginIds);
        Assert.That(beginIds, Is.EquivalentTo(new[] { rice.Id, pen.Id }));
        Assert.That(st.OnSequenceEnded(true, pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.Stay), "EndOfSequence does nothing during 0x8f harvest");

        // Fail sub (0x91) also loops into SubWait (0x92) when badge worn and cube in reach
        st.Enter(HomemadeState.SubFail, pos, 300f, 100L, cubes, _ => true, out _);
        Assert.That(st.OnSequenceEnded(true, pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.Wait));
        Assert.That(st.Sub, Is.EqualTo(HomemadeState.SubWait));

        // 4. Exact reach & layer & ownership & design mode & mastery checks (no extra slack)
        Assert.That(st.HasCubeInReach(false, true, new Vector3(400f, 0, 0), 300f, 100L, cubes, canUseWatch, limitState), Is.True,
            "exact 300.0 distance passes (fDist > dist skips)");
        Assert.That(st.HasCubeInReach(false, true, new Vector3(450.1f, 0, 0), 300f, 100L, cubes, canUseWatch, limitState), Is.False,
            "beyond 300.0 distance from both cubes fails");
        Assert.That(st.HasCubeInReach(false, true, new Vector3(100, 0, 160), 300f, 100L, cubes, canUseWatch, limitState), Is.False,
            "different 150-unit Z layer fails SameCubeLayer");

        // Owner permission: StateChangePermission == 1 excludes non-owner, == 0 includes visitor
        var foreignLocked = new FunctionCubes();
        var fl = foreignLocked.Place(20, 5, MakeCubeObject(8, recipeId: 60000011, stateChangePermission: 1), 50400191, 999L, pos);
        foreignLocked.Apply(new FunctionCubeState(fl.Id, 2, false));
        Assert.That(st.HasCubeInReach(true, true, pos, 300f, 100L, foreignLocked, canUseWatch, limitState), Is.False);
        Assert.That(st.HasCubeInReach(true, true, pos, 300f, 999L, foreignLocked, canUseWatch, limitState), Is.True);

        // Design mode and insufficient mastery refuse watchReady = true
        designMode = true;
        Assert.That(st.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False, "design mode stops restart");
        designMode = false;
        masteryExp = 50u; // pen requires 100, rice is in cooldown state 1
        Assert.That(st.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False, "insufficient mastery stops restart");
        masteryExp = 200u;

        // 5. Stop path: badge removed
        gems.Remove(GemEquip.AutoMasteryType);
        Assert.That(gems.Worn(GemEquip.AutoMasteryType), Is.False);
        Assert.That(st.ShouldRestartHarvest(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False);
        Assert.That(st.OnSequenceEnded(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.ExitToIdle));

        // 6. Stop path: badge worn but unusable (PC::CanUseItem returns false)
        var unusableGems = MakeGemEquip(usable: false);
        unusableGems.Equip(GemEquip.AutoMasteryType, new GemEquip.Gem(70100002, 70100002));
        Assert.That(unusableGems.Worn(GemEquip.AutoMasteryType), Is.False);

        // 7. Stop path: daily gather limit reached (LimitState == 3)
        gems.Equip(GemEquip.AutoMasteryType, new GemEquip.Gem(70100002, 70100002));
        int maxRice = table.MaxGatherCount(60000011);
        int maxPen = table.MaxGatherCount(50000001);
        mastery.AddGathering(60000011, maxRice);
        mastery.AddGathering(50000001, maxPen);
        Assert.That(table.LimitState(60000011, mastery.Gathering), Is.EqualTo(3));
        Assert.That(table.LimitState(50000001, mastery.Gathering), Is.EqualTo(3));
        Assert.That(st.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False, "limit reached stops restart");
        Assert.That(st.OnSequenceEnded(true, pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.ExitToIdle), "limit reached exits to Idle");

        // 8. Stop path: out of nodes (cubes removed)
        mastery.Clear();
        cubes.Remove(rice.Id);
        cubes.Remove(pen.Id);
        Assert.That(st.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False);
        Assert.That(st.OnSequenceEnded(true, pos, 300f, 100L, cubes, limitState),
            Is.EqualTo(HomemadeState.SequenceEndAction.ExitToIdle));

        // 9. Reset paths (move / skill / hit / death / field change / relog): Exit() clears Active, Sub, HasHarvestData
        var fresh = cubes.Place(12, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, pos);
        cubes.Apply(new FunctionCubeState(fresh.Id, 2, false));
        st.Enter(HomemadeState.SubSuccess, pos, 300f, 100L, cubes, _ => true, out _);
        Assert.That(st.OnSequenceEnded(true, pos, 300f, 100L, cubes, limitState), Is.EqualTo(HomemadeState.SequenceEndAction.Wait));
        Assert.That((st.Active, st.Sub, st.HasHarvestData), Is.EqualTo((true, HomemadeState.SubWait, true)));
        st.Exit();
        Assert.That((st.Active, st.Sub, st.HasHarvestData), Is.EqualTo((false, 0, false)));
        Assert.That(st.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUseWatch, limitState), Is.False);
    }

    [Test]
    public void AutoGatherBadgeHomemadeLoopAllocatesZeroBytes()
    {
        var cubes = new FunctionCubes();
        for (int i = 0; i < 6; i++)
        {
            var c = cubes.Place(i + 1, 5, MakeCubeObject(8, recipeId: 60000011), 50400191, 100L, new Vector3(i * 40f, 0, 0));
            cubes.Apply(new FunctionCubeState(c.Id, 2, false));
        }
        var gems = MakeGemEquip();
        gems.Equip(GemEquip.AutoMasteryType, new GemEquip.Gem(70100002, 70100002));
        var table = new MasteryRecipeTable(XDocument.Parse(
            "<ms2><receipe id='60000011' masteryType='6' requireMastery='0' highPropLimitCount='5' normalPropLimitCount='10'/></ms2>"));
        var gathered = new Dictionary<int, int>();
        var state = new HomemadeState();
        var pos = new Vector3(40, 0, 0);
        Func<FunctionCubes.Cube, bool> canUse = c => FunctionCubes.CanUseHomemade(c, true, false, 100u, 0u);
        Func<int, int> limitOf = id => table.LimitState(id, gathered);

        state.Enter(HomemadeState.SubSuccess, pos, 300f, 100L, cubes, canUse, out _);
        state.OnSequenceEnded(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, limitOf);
        _ = state.ShouldRestartHarvest(gems.Worn(GemEquip.AutoMasteryType), pos, 300f, 100L, cubes, canUse, limitOf);

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                bool worn = gems.Worn(GemEquip.AutoMasteryType);
                var endAct = state.OnSequenceEnded(worn, pos, 300f, 100L, cubes, limitOf);
                bool restart = state.ShouldRestartHarvest(worn, pos, 300f, 100L, cubes, canUse, limitOf);
                if (endAct != HomemadeState.SequenceEndAction.Wait || !restart) Assert.Fail();
            }
        });
        Assert.That(bytes, Is.Zero, "per-frame StateHomemade badge wait & EndOfSequence checks must allocate 0 bytes");
    }

    [Test]
    public void GameWiringCoversAllHomemadeAndInteractBadgeResetPaths()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string player = File.ReadAllText(Path.Combine(root, "game", "scripts", "Player.cs"));
        string playerHomemade = File.ReadAllText(Path.Combine(root, "game", "scripts", "movement", "PlayerHomemade.cs"));
        string playerSkill = File.ReadAllText(Path.Combine(root, "game", "scripts", "movement", "PlayerSkill.cs"));
        string liveHomemade = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.Homemade.cs"));
        string liveInteract = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.Interact.cs"));
        string liveCashCall = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.CashCall.cs"));
        string liveSession = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.cs"));
        string liveRide = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.Ride.cs"));
        string liveReset = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.SessionReset.cs"));
        string hudCast = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Cast.cs"));
        string hudScene = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(playerHomemade, Does.Contain("HomemadeShouldRestart"), "vfunc_8 SubWait -> SubHarvest");
            Assert.That(playerHomemade, Does.Contain("HomemadeSequenceEnded"), "EndOfSequence -> SubWait / Idle");
            Assert.That(playerHomemade, Does.Not.Contain("STILL-OPEN"), "badge loop STILL-OPEN resolved");
            Assert.That(playerSkill, Does.Contain("State != MoveState.Homemade"), "StateHomemade does not poll sequence skills");
            Assert.That(playerSkill, Does.Contain("State == MoveState.Homemade) Enter(MoveState.Idle)"), "skill cast exits StateHomemade");
            Assert.That(player, Does.Contain("InInteractionState"), "Player Idle suppresses SwingJump/Ladder/Rope/Jump/Crawl while in StateInteraction");
            Assert.That(player, Does.Contain("if (!inInteract && CrawlHeld"), "StateInteraction does not poll Crawl");
            Assert.That(player, Does.Contain("if (!loop) InteractAnimEnded?.Invoke();"), "missing interact anim sequence ends non-loop sub state without stalling");
            Assert.That(liveHomemade, Does.Contain("HasOwnGem(GemEquip.AutoMasteryType)"), "slot 9 badge check");
            Assert.That(liveHomemade, Does.Contain("Mastery.AddGathering"), "shared daily gather counts");
            Assert.That(liveHomemade, Does.Contain("LeaveHomemadeForServerState"), "server-set states leave StateHomemade");
            Assert.That(liveInteract, Does.Contain("sharedGatherCounts: Mastery.Gathering"), "unified daily gather counts");
            Assert.That(liveInteract, Does.Contain("HasAutoGatherBadge"), "StateInteraction slot 9 badge check");
            Assert.That(liveInteract, Does.Contain("InInteractionStateNow"), "cached zero-alloc InInteractionState delegate");
            Assert.That(liveCashCall, Does.Contain("io.CancelCast()"), "non-Idle transitions (walk, fall, server-forced) cancel StateInteraction instead of calling EndOwnResult");
            Assert.That(hudCast, Does.Contain("CancelInteractForCast()"), "skill cast exits StateInteraction");
            Assert.That(hudScene, Does.Contain("Mastery.Gathering"), "SmartPushNotices shares Mastery.Gathering daily counts");
            Assert.That(liveSession, Does.Contain("InteractObjects?.CancelCast()"), "disconnect and UserMoveByPortal cancel StateInteraction");
            Assert.That(liveSession, Does.Contain("player?.LeaveHomemade()"), "UserMoveByPortal cancels StateHomemade");
            Assert.That(liveSession, Does.Contain("Me.StateEntered += LeaveHomemadeForServerState"), "server-set states (stun/freeze/dead) exit StateHomemade");
            Assert.That(liveSession, Does.Contain("player.InInteractionState = inInteractionStateFn"), "BindPlayer wires InInteractionState");
            Assert.That(liveRide, Does.Contain("InteractKey.LeaveForRide(InteractObjects, "), "OwnRideOn cancels StateInteraction and the other casts");
            Assert.That(liveRide, Does.Contain("player.LeaveHomemade()"), "OwnRideOn cancels StateHomemade");
            Assert.That(liveReset, Does.Contain("homemadeLimitStateFn = null"), "SessionReset clears cached homemade delegates");
            Assert.That(liveReset, Does.Contain("inInteractionStateFn = null"), "SessionReset clears cached interaction state delegate");
        });
    }
}

/// <summary>
/// Whole-list sweep of every installable FunctionCube item across KMS and GMS2 data: verifies Rice Paddy (50400191),
/// every Farming (kind 8) and Breeding (kind 7) cube, and every other ControlType's exact action-key prompt path.
/// </summary>
[DataFixture]
public sealed class HomemadeCubeDataSweepTests
{
    const int RicePaddyItemId = 50400191;
    const int RicePaddyRecipeId = 60000011;
    const int ChickenPenItemId = 50400159;

    static List<int> AllItemIds(PackSet packs, ItemDataTable table)
    {
        var ids = new List<int>();
        var names = packs.List("Xml");
        var files = new List<int>();
        foreach (var name in names)
        {
            string n = name.Replace('\\', '/');
            if (!n.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string num = n["itemdata/".Length..^".xml".Length];
            if (num.Length > 0 && int.TryParse(num, NumberStyles.None, CultureInfo.InvariantCulture, out int f)) files.Add(f);
        }
        if (files.Count > 0)
        {
            files.Sort();
            foreach (int file in files)
            {
                using var r = XmlRows.Open(packs.Read("Xml", $"itemdata/{file:000}.xml"));
                r.MoveToContent();
                if (r.IsEmptyElement) continue;
                r.Read();
                while (r.NodeType != System.Xml.XmlNodeType.EndElement && !r.EOF)
                {
                    if (r.NodeType != System.Xml.XmlNodeType.Element) { r.Read(); continue; }
                    if (r.LocalName != "item" || r.NamespaceURI.Length != 0) { r.Skip(); continue; }
                    var e = (XElement)XNode.ReadFrom(r);
                    if (int.TryParse((string)e.Attribute("id"), out int id) && table.Get(id) != null) ids.Add(id);
                }
            }
        }
        else
        {
            foreach (int id in PerItemFiles.Index(names).Keys)
                if (table.Get(id) != null) ids.Add(id);
        }
        ids.Sort();
        return ids;
    }

    [Test]
    [GameData]
    public void EveryPlacedFunctionCubeMatchesItsExpectedPromptPath()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var allIds = AllItemIds(packs, tables.Items);

        int totalFc = 0, key1 = 0, key2Breeding = 0, key2Farming = 0, key3Nurturing = 0, keyFittingDoll = 0, nonActionKey = 0;
        var failures = new List<string>();
        bool sawRicePaddy = false, sawChickenPen = false;

        var hmAction = new HomemadeCubeActionState();
        var fcAction = default(FunctionCubeActionState);

        foreach (int id in allIds)
        {
            var item = tables.Items.Get(id);
            if (item == null || item.InstallObjCode == 0) continue;
            var obj = tables.ObjectDataOf(item.InstallObjCode);
            if (obj == null || !obj.Cube.Enabled) continue;
            totalFc++;
            var fc = obj.Cube;

            int cellKey = CubeCell.Key(1, 1, 1);
            var pos = new Vector3(150, 150, 150);
            var cubes = new FunctionCubes();
            var placed = cubes.Place(cellKey, item.Subtype, obj, id, owner: 100L, pos);
            if (placed == null) { failures.Add($"item {id}: Place returned null"); continue; }
            if (FunctionCubes.ObjCodeOf(item.Subtype) != 4)
                failures.Add($"item {id}: unexpected ObjCode {FunctionCubes.ObjCodeOf(item.Subtype)} for subtype {item.Subtype}");

            if (fc.ControlType is 7 or 8)
            {
                if (fc.ControlType == 7) key2Breeding++; else key2Farming++;
                if (id == RicePaddyItemId)
                {
                    sawRicePaddy = true;
                    Assert.That((fc.ControlType, fc.StateChangeAction, fc.DefaultState, fc.RecipeId),
                        Is.EqualTo((8, 1, 1, RicePaddyRecipeId)), "Rice Paddy metadata");
                }
                if (id == ChickenPenItemId) sawChickenPen = true;

                var recipe = tables.MasteryRecipes.Find(fc.RecipeId);
                if (recipe == null) { failures.Add($"item {id}: missing recipe {fc.RecipeId}"); continue; }

                // DefaultState 1 (growing/cooldown): must NOT show prompt yet
                if (fc.DefaultState == 1 && hmAction.Poll(cubes, pos, 300f, 100L, false, _ => recipe.RequireMastery, _ => recipe.RequireMastery))
                    failures.Add($"item {id}: polled while in DefaultState 1");

                // Transition to state 2 (Available), as the server sends after AutoStateChangeTime
                cubes.Apply(new FunctionCubeState(placed.Id, 2, true));

                // FunctionCubeAction (key 1) must yield for kind 7/8
                if (fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 100L))
                    failures.Add($"item {id}: erroneously claimed by FunctionCubeAction (key 1)");

                // Insufficient mastery must refuse prompt
                if (recipe.RequireMastery > 0 && hmAction.Poll(cubes, pos, 300f, 100L, false, _ => recipe.RequireMastery - 1, _ => recipe.RequireMastery))
                    failures.Add($"item {id}: polled despite insufficient mastery");

                // Sufficient mastery: must poll on key 2, build caption (including GameTables overload), and decide StateHomemade sub 0x8f
                if (!hmAction.Poll(cubes, pos, 300f, 100L, false, _ => recipe.RequireMastery, _ => recipe.RequireMastery))
                    failures.Add($"item {id}: failed HomemadeCubeAction poll in state 2");
                string cap = hmAction.Caption(tables);
                if (string.IsNullOrEmpty(cap))
                    failures.Add($"item {id}: empty HomemadeCubeAction caption");
                // Visitor check (H2): homemade cubes with StateChangePermission == 0 allow visitors
                bool visitorAllowed = hmAction.Poll(cubes, pos, 300f, 999L, false, _ => recipe.RequireMastery, _ => recipe.RequireMastery);
                if (fc.StateChangePermission == 0 && !visitorAllowed)
                    failures.Add($"item {id}: visitor erroneously refused when StateChangePermission == 0");
                if (fc.StateChangePermission == 1 && visitorAllowed)
                    failures.Add($"item {id}: visitor erroneously allowed when StateChangePermission == 1");
                var dec = hmAction.DecideUse(cubes, placed.Id, false, recipe.RequireMastery, recipe.RequireMastery,
                    true, recipe.RequireMeso, recipe.RequireMeso, riding: false, curStateId: 1);
                if (dec.Outcome != HomemadeCubeActionState.UseOutcome.EnterState || dec.SubState != HomemadeState.SubHarvest)
                    failures.Add($"item {id}: DecideUse returned {dec.Outcome}/{dec.SubState}");
            }
            else if (fc.ControlType is 3 or 9 && fc.StateChangeAction == 1 && fc.UiFunction is not (2 or 3))
            {
                key1++;
                if (!fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 100L))
                    failures.Add($"item {id} (kind {fc.ControlType}, ui {fc.UiFunction}): failed FunctionCubeAction key 1 poll");
                // Visitor check (H2): StateChangePermission == 1 refuses visitors (999 != 100), == 0 allows visitors
                bool visitorKey1 = fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 999L);
                if (fc.StateChangePermission == 1 && visitorKey1)
                    failures.Add($"item {id} (kind {fc.ControlType}): visitor erroneously allowed on StateChangePermission == 1 cube");
                if (fc.StateChangePermission == 0 && !visitorKey1)
                    failures.Add($"item {id} (kind {fc.ControlType}): visitor erroneously refused on StateChangePermission == 0 cube");
                if (hmAction.Poll(cubes, pos, 300f, 100L, false, _ => uint.MaxValue, _ => 0u))
                    failures.Add($"item {id}: erroneously claimed by HomemadeCubeAction key 2");
            }
            else if (fc.ControlType == 3 && fc.UiFunction == 2)
            {
                keyFittingDoll++;
                if (fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 100L))
                    failures.Add($"item {id}: FittingDoll claimed by key 1");
            }
            else if (fc.ControlType == 0xd)
            {
                key3Nurturing++;
                if (fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 100L))
                    failures.Add($"item {id}: Nurturing claimed by key 1");
            }
            else
            {
                nonActionKey++;
                if (fcAction.Poll(cubes, pos, FunctionCubes.DefaultActionRange, false, 100L))
                    failures.Add($"item {id} (kind {fc.ControlType}): non-action-key cube claimed by key 1");
                if (hmAction.Poll(cubes, pos, 300f, 100L, false, _ => uint.MaxValue, _ => 0u))
                    failures.Add($"item {id} (kind {fc.ControlType}): non-action-key cube claimed by key 2");
            }
        }

        TestContext.Out.WriteLine($"FunctionCube sweep: total={totalFc}, key1={key1}, key2_breeding={key2Breeding}, key2_farming={key2Farming}, key3_nurturing={key3Nurturing}, key0e_fittingDoll={keyFittingDoll}, nonActionKey={nonActionKey}");
        Assert.Multiple(() =>
        {
            Assert.That(sawRicePaddy, Is.True, "Rice Paddy (50400191) present in data");
            Assert.That(sawChickenPen, Is.True, "Chicken Pen (50400159) present in data");
            Assert.That(key2Breeding, Is.EqualTo(15), "all 15 breeding cubes");
            Assert.That(key2Farming, Is.EqualTo(16), "all 16 farming cubes");
            Assert.That(failures, Is.Empty, string.Join("\n", failures.Take(20)));
        });

        // M1: verify real GameTables caption cache allocates 0 bytes per poll
        var rpItem = tables.Items.Get(RicePaddyItemId);
        var rpObj = tables.ObjectDataOf(rpItem.InstallObjCode);
        var allocCubes = new FunctionCubes();
        var rp = allocCubes.Place(CubeCell.Key(1, 1, 1), rpItem.Subtype, rpObj, RicePaddyItemId, 100L, new Vector3(150, 150, 150));
        allocCubes.Apply(new FunctionCubeState(rp.Id, 2, false));
        hmAction.Poll(allocCubes, rp.Position, 300f, 100L, false, _ => 0u, _ => 0u);
        string firstCap = hmAction.Caption(tables);
        Assert.That(firstCap, Is.Not.Empty);
        long capBytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                if (!ReferenceEquals(hmAction.Caption(tables), firstCap)) Assert.Fail();
            }
        });
        Assert.That(capBytes, Is.Zero, "GameTables HomemadeCubeActionState.Caption cache hit must allocate 0 bytes");
    }

    [Test]
    [GameData]
    public void EveryGatheringRecipeCubeAndBadgeItemMatchesAutoGatherLoop()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var allIds = AllItemIds(packs, tables.Items);
        var recipes = tables.MasteryRecipes;

        // 1. Sweep every gathering recipe across all four production types (3=mining, 4=foraging, 5=breeding, 6=farming)
        int[] gatherTypes = { 3, 4, 5, 6 };
        int totalRecipes = 0;
        var countsByType = new int[7];
        var failures = new List<string>();
        var gathered = new Dictionary<int, int>();
        foreach (int type in gatherTypes)
        {
            var list = recipes.Recipes(type);
            countsByType[type] = list.Count;
            totalRecipes += list.Count;
            foreach (var r in list)
            {
                gathered.Clear();
                int lim0 = recipes.LimitState(r.Id, gathered);
                int max = recipes.MaxGatherCount(r.Id);
                if (r.HighPropLimit > 0 && lim0 != 0)
                    failures.Add($"recipe {r.Id} (type {type}): expected LimitState 0 at count 0, got {lim0}");
                if (max > 0)
                {
                    gathered[r.Id] = max;
                    int limMax = recipes.LimitState(r.Id, gathered);
                    if (limMax != 3)
                        failures.Add($"recipe {r.Id} (type {type}): expected LimitState 3 at max {max}, got {limMax}");
                }
            }
        }

        // 2. Sweep every homemade breeding (kind 7) and farming (kind 8) cube through HasCubeInReach(0/1) & LimitState
        int cubesTested = 0;
        var hmState = new HomemadeState();
        var pos = new Vector3(150, 150, 150);
        foreach (int id in allIds)
        {
            var item = tables.Items.Get(id);
            if (item == null || item.InstallObjCode == 0) continue;
            var obj = tables.ObjectDataOf(item.InstallObjCode);
            if (obj == null || !obj.Cube.Enabled || obj.Cube.ControlType is not (7 or 8)) continue;
            var rec = recipes.Find(obj.Cube.RecipeId);
            if (rec == null) { failures.Add($"cube {id}: missing recipe {obj.Cube.RecipeId}"); continue; }
            cubesTested++;

            var cubes = new FunctionCubes();
            var placed = cubes.Place(CubeCell.Key(1, 1, 1), item.Subtype, obj, id, owner: 100L, pos);
            cubes.Apply(new FunctionCubeState(placed.Id, 1, false)); // cooldown

            gathered.Clear();
            Func<int, int> lim = rid => recipes.LimitState(rid, gathered);
            Func<FunctionCubes.Cube, bool> canUse = c => FunctionCubes.CanUseHomemade(c, true, false, rec.RequireMastery, rec.RequireMastery);

            hmState.Enter(HomemadeState.SubSuccess, pos, 300f, 100L, cubes, _ => true, out _);
            if (hmState.OnSequenceEnded(hasAutoGatherBadge: false, pos, 300f, 100L, cubes, lim) != HomemadeState.SequenceEndAction.ExitToIdle)
                failures.Add($"cube {id}: did not exit without badge");
            if (hmState.OnSequenceEnded(hasAutoGatherBadge: true, pos, 300f, 100L, cubes, lim) != HomemadeState.SequenceEndAction.Wait)
                failures.Add($"cube {id}: did not enter SubWait with badge in state 1");
            if (hmState.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUse, lim))
                failures.Add($"cube {id}: restarted while cooling down (state 1)");

            cubes.Apply(new FunctionCubeState(placed.Id, 2, false)); // ready
            if (!hmState.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUse, lim))
                failures.Add($"cube {id}: failed to restart in state 2");

            int max = recipes.MaxGatherCount(rec.Id);
            if (max > 0)
            {
                gathered[rec.Id] = max;
                if (hmState.ShouldRestartHarvest(true, pos, 300f, 100L, cubes, canUse, lim))
                    failures.Add($"cube {id}: restarted despite LimitState == 3");
                if (hmState.OnSequenceEnded(true, pos, 300f, 100L, cubes, lim) != HomemadeState.SequenceEndAction.ExitToIdle)
                    failures.Add($"cube {id}: did not exit on LimitState == 3");
            }
        }

        // 3. Sweep every Auto-Gathering Badge item (GemSubtype == 9) in the dataset
        var badgeIds = new List<int>();
        var balloons = new ChatBalloonController { TickMs = () => 0, Duration = 5000 };
        var gemEquip = new GemEquip(balloons, new ChatBalloonController.Actor { ObjectId = 1, IsPc = true });
        foreach (int id in allIds)
        {
            var item = tables.Items.Get(id);
            if (item == null || !item.IsGemItem || item.GemSubtype != GemEquip.AutoMasteryType) continue;
            badgeIds.Add(id);
            gemEquip.Equip(GemEquip.AutoMasteryType, new GemEquip.Gem(id, id));
            if (!gemEquip.Worn(GemEquip.AutoMasteryType))
                failures.Add($"badge {id}: GemEquip.Worn(9) returned false after equip");
            gemEquip.Remove(GemEquip.AutoMasteryType);
            if (gemEquip.Worn(GemEquip.AutoMasteryType))
                failures.Add($"badge {id}: GemEquip.Worn(9) remained true after remove");
        }

        TestContext.Out.WriteLine($"{DataSets.Var}: gathering recipes total={totalRecipes} (mining={countsByType[3]}, foraging={countsByType[4]}, breeding={countsByType[5]}, farming={countsByType[6]}), homemade cubes={cubesTested}, slot-9 badge items={badgeIds.Count} [{string.Join(",", badgeIds.Take(10))}]");
        Assert.Multiple(() =>
        {
            Assert.That(countsByType[3], Is.GreaterThan(0), "mining recipes present");
            Assert.That(countsByType[4], Is.GreaterThan(0), "foraging recipes present");
            Assert.That(countsByType[5], Is.GreaterThan(0), "breeding recipes present");
            Assert.That(countsByType[6], Is.GreaterThan(0), "farming recipes present");
            Assert.That(cubesTested, Is.EqualTo(31), "all 15 breeding + 16 farming cubes swept");
            Assert.That(failures, Is.Empty, string.Join("\n", failures.Take(20)));
        });
    }
}
