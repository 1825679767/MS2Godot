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
}
