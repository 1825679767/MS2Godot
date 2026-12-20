using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_fishing_model.tscn) of StateFishing::EquipRod (@0x140ddb740,
/// statefishingdata.cpp:464-539) on a field PC for every fishing rod in table/fishingrod.xml:
/// verifies that the real kfm rod item is equipped on layer 5 (RH) with its "End_Point01" bone present and held out in
/// front of the player during Fishing_Idle_A (not vertical inside the body), and that exiting StateFishing restores the
/// worn weapon with nothing left behind. Needs MS2_DATA and MS2_NIFXML.
/// </summary>
public partial class FieldFishingModelCheck : Node3D
{
    static readonly StringName HandBone = "Weapon_Hand_R_Point";
    static readonly StringName EndPoint = "End_Point01";
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"field fishing model: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var rods = FishingRods.Load(packs);
        if (rods.Count == 0) { fails.Add("no fishing rods in table/fishingrod.xml"); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (ownVisual, ownAnim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        var own = Player.Create(ownVisual, ownAnim, faceGrids);
        own.Anims = ActionAnims.Load(packs, builder, md, ownAnim, bodyDir);
        AddChild(own);
        own.SetProcess(false); own.SetPhysicsProcess(false);
        var fx = new World.RegionSkills(packs, builder);
        AddChild(fx);
        var ownWorn = Look.PlayerLook.OfflineWorn.ToList();
        if (!Look.PlayerLook.Redress(own, ownWorn)) { fails.Add("own: Redress refused the body PlayerLook built"); return; }
        FieldFishingModels.Wire(own.FishingModels, () => 0, () => own.Visual, () => fx,
            () => (own.GlobalPosition, own.FacingRotZ), Ms2.Audio.SoundMusicEffectState.CasterMyPc,
            () => Look.PlayerLook.Redress(own, ownWorn, null, own.FishingModels.Held));
        own.FishingModels.Lookup = rodId => FieldFishingModels.Row(packs, rodId);
        await Frames(2);
        int wornRh = Look.PlayerLook.BuiltItem(own, EquipSlot.RH);

        var bodySkel = ownVisual.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        int handIdx = bodySkel.FindBone(HandBone);
        if (handIdx < 0) { fails.Add($"body skeleton missing {HandBone}"); return; }

        // Put player in Fishing_Idle_A facing forward (rotZ = 0 -> Godot +Z)
        string idleSeq = own.Anims.Sequence("Fishing_Idle_A");
        if (idleSeq == null) { fails.Add("body missing Fishing_Idle_A sequence"); return; }
        own.PlaySequence(idleSeq, 1f, restart: true);
        await Frames(2);

        // Player forward direction in Godot when rotZ = 0 (MS2 forward (0, -1, 0) -> Godot (0, 0, +1))
        var playerForward = ownVisual.GlobalBasis.Z.Normalized();
        int checkedRods = 0, forwardOk = 0, endPointsFound = 0, chairsOk = 0, chairEffectsWithRow = 0, chairEffectsSpawned = 0;

        foreach (var rod in rods.All.OrderBy(r => r.Code))
        {
            checkedRods++;
            var row = FieldFishingModels.Row(packs, rod.Code);
            if (row == null || row.Value.HeldItemId == 0) { fails.Add($"rod {rod.Code}: no held item"); continue; }
            if (!own.FishingModels.Enter(rod.Code)) { fails.Add($"rod {rod.Code}: Enter returned false"); continue; }
            own.PlaySequence(idleSeq, 1f, restart: true);
            await Frames(2);

            int builtRh = Look.PlayerLook.BuiltItem(own, EquipSlot.RH);
            if (builtRh != row.Value.HeldItemId)
                fails.Add($"rod {rod.Code}: built RH {builtRh}, expected {row.Value.HeldItemId}");

            if (!string.IsNullOrEmpty(row.Value.Chair))
            {
                if (own.FishingModels.Chair == 0 || !fx.IsKept(own.FishingModels.Chair))
                    fails.Add($"rod {rod.Code}: chair '{row.Value.Chair}' did not spawn in RegionSkills");
                else
                    chairsOk++;
            }
            if (!string.IsNullOrEmpty(row.Value.ChairEffect))
            {
                chairEffectsWithRow++;
                if (own.FishingModels.ChairEffect != 0 && fx.IsKept(own.FishingModels.ChairEffect))
                    chairEffectsSpawned++;
                else
                    fails.Add($"rod {rod.Code}: chairEffect '{row.Value.ChairEffect}' did not spawn in RegionSkills");
            }

            if (!EquipApplier.KfmWeaponBone(ownVisual, EquipSlot.RH, EndPoint, out var rodSkel, out int endIdx))
            {
                fails.Add($"rod {rod.Code}: KfmWeaponBone missed {EndPoint}");
                continue;
            }
            endPointsFound++;
            var handWorld = bodySkel.GlobalTransform * bodySkel.GetBoneGlobalPose(handIdx).Origin;
            var tipWorld = rodSkel.GlobalTransform * rodSkel.GetBoneGlobalPose(endIdx).Origin;
            var delta = tipWorld - handWorld;
            float len = delta.Length();
            float fwdDot = delta.Dot(playerForward);
            float upDot = delta.Y;
            if (checkedRods <= 3)
                GD.Print($"  rod {rod.Code}: hand={handWorld} tip={tipWorld} delta={delta} len={len:F1} fwd={fwdDot:F1} up={upDot:F1} chair={own.FishingModels.Chair}");
            // Retail rod extends ~180 units forward-and-up out over the water (not straight up inside body)
            if (len < 80f) fails.Add($"rod {rod.Code}: tip too close to hand (len={len:F1})");
            else if (fwdDot > 40f) forwardOk++;
            else fails.Add($"rod {rod.Code}: not held out in front (delta={delta}, fwd={fwdDot:F1}, up={upDot:F1})");
        }

        // Verify chair rotation and hide/show on the last active chair before exit
        int lastChair = own.FishingModels.Chair;
        int lastChairFx = own.FishingModels.ChairEffect;
        own.FishingModels.SetYaw(90f);
        var chairNode = fx.GetChildren().OfType<EffectInstance>().LastOrDefault(n => n.Name.ToString().StartsWith("WorldModel_", StringComparison.Ordinal));
        if (chairNode == null) fails.Add("chair node not found under RegionSkills");
        else if (Mathf.Abs(Mathf.Wrap(chairNode.RotationDegrees.Y - 90f, -180f, 180f)) > 0.5f)
            fails.Add($"chair rotation after SetYaw(90): {chairNode.RotationDegrees.Y:F1}");
        own.FishingModels.SyncHidden(true);
        if (chairNode != null && chairNode.Visible) fails.Add("chair stayed visible after SyncHidden(true)");
        own.FishingModels.SyncHidden(false);
        if (chairNode != null && !chairNode.Visible) fails.Add("chair stayed hidden after SyncHidden(false)");

        own.FishingModels.Exit();
        await Frames(2);
        int afterRh = Look.PlayerLook.BuiltItem(own, EquipSlot.RH);
        if (afterRh != wornRh) fails.Add($"after exit: RH is {afterRh}, expected worn {wornRh}");
        if (EquipApplier.KfmWeaponBone(ownVisual, EquipSlot.RH, EndPoint, out _, out _))
            fails.Add("after exit: rod End_Point01 still present");
        if (lastChair != 0 && fx.IsKept(lastChair))
            fails.Add("after exit: chair still kept in RegionSkills");
        if (lastChairFx != 0 && fx.IsKept(lastChairFx))
            fails.Add("after exit: chairEffect still kept in RegionSkills");

        // Verify remote PC fishing lifecycle: CasterOtherPc chairEffect, gem swap via RemotePc.Tick -> SyncRod,
        // and Drop() cleanup on despawn (StateFishing::vfunc_3 :268-273 / ~StateFishing)
        var plainRod = rods.All.OrderBy(r => r.Code).FirstOrDefault(r => string.IsNullOrEmpty(r.ChairEffect));
        var fxRod = rods.All.OrderBy(r => r.Code).FirstOrDefault(r => !string.IsNullOrEmpty(r.ChairEffect));
        if (plainRod != null && fxRod != null)
        {
            var equip = new EquipApplier(packs, builder);
            var (remoteWorn, _) = Look.StarterLook.Build(packs, 1, 10, new Dictionary<string, int>(), 0);
            if (ownWorn.FirstOrDefault(i => i.Slot == EquipSlot.RH) is { } w)
            {
                remoteWorn.RemoveAll(i => i.Slot == EquipSlot.RH);
                remoteWorn.Add(w.Clone());
            }
            for (int i = 0; i < remoteWorn.Count; i++) remoteWorn[i].Uid = 4001 + i;
            var remoteVisual = builder.Build(md, "Female");
            equip.Apply(remoteVisual, md, 1, remoteWorn);
            var remoteAnim = remoteVisual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var remote = RemotePc.Create("RemoteFisher", remoteVisual, remoteAnim, ActionAnims.Load(packs, builder, md, remoteAnim, bodyDir),
                MoveConfig.SceneGravity, new Vector3(150, 25, 0), 0, faceGrids);
            AddChild(remote.Body);
            int remoteGem = 0;
            FieldFishingModels.Wire(remote.FishingModels, () => 0, () => remoteVisual, () => fx,
                () => (remote.Body.GlobalPosition, remote.RotationZ), Ms2.Audio.SoundMusicEffectState.CasterOtherPc,
                () => equip.Reapply(remoteVisual, remoteWorn, null, remote.FishingModels.Held));
            remote.FishingModels.Lookup = rodId => FieldFishingModels.Row(packs, rodId);
            remote.FishingModels.FishingGemId = () => remoteGem;
            remote.States.FishingEntered = rodId => remote.FishingModels.Enter(rodId);
            remote.States.FishingLeft = () => remote.FishingModels.Exit();
            remote.Spawn();
            await Frames(2);

            remote.States.EnterFishingFromPacket(RemotePcStates.StateFishing, RemotePcStates.SubFishingIdle, plainRod.Code);
            remote.Tick(1f / 60f);
            await Frames(2);
            int chair1 = remote.FishingModels.Chair;
            if (!remote.FishingModels.Active || chair1 == 0 || !fx.IsKept(chair1))
                fails.Add($"remote: rod {plainRod.Code} did not enter fishing with chair");
            if (!EquipApplier.KfmWeaponBone(remoteVisual, EquipSlot.RH, EndPoint, out _, out _))
                fails.Add($"remote: rod {plainRod.Code} missing {EndPoint}");

            // Equip fishing gem with chairEffect -> RemotePc.Tick runs FishingModels.SyncRod(States.FishingRodId)
            remoteGem = fxRod.Code;
            remote.Tick(1f / 60f);
            await Frames(2);
            int chair2 = remote.FishingModels.Chair;
            int chairFx2 = remote.FishingModels.ChairEffect;
            var fxRow = FieldFishingModels.Row(packs, fxRod.Code);
            if (remote.FishingModels.ActiveRodId != fxRod.Code || remote.FishingModels.Held?.Id != fxRow?.HeldItemId)
                fails.Add($"remote: SyncRod did not switch to gem rod {fxRod.Code} (active {remote.FishingModels.ActiveRodId})");
            if (fx.IsKept(chair1))
                fails.Add("remote: old chair stayed kept after gem swap SyncRod");
            if (chair2 == 0 || !fx.IsKept(chair2))
                fails.Add($"remote: gem rod {fxRod.Code} chair did not spawn after SyncRod");
            if (chairFx2 == 0 || !fx.IsKept(chairFx2))
                fails.Add($"remote: gem rod {fxRod.Code} chairEffect did not spawn (CasterOtherPc)");

            // Despawn while fishing -> RemotePc.Free calls FishingModels.Drop()
            remote.Free();
            remote.Body.QueueFree();
            await Frames(2);
            if (remote.FishingModels.Active || remote.FishingModels.Chair != 0 || remote.FishingModels.ChairEffect != 0 || remote.FishingModels.Held != null)
                fails.Add("remote: FishingModels state not cleared on Free/Drop");
            if (fx.IsKept(chair2) || fx.IsKept(chairFx2))
                fails.Add("remote: chair or chairEffect leaked in RegionSkills after Free/Drop");
        }

        // Verify fishing tile preview square (FISHING_CURSOR_ENABLED / FISHING_CURSOR_DISABLED) loads and tracks guide
        var fishingState = new FishingState();
        int fishCell = CubeCell.Key(2, 0, 0);
        fishingState.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(fishCell, 20000001, 10, 10, 3) }));
        fishingState.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 1, 99,
            new System.Numerics.Vector3(310f, 10f, 155f), System.Numerics.Vector3.Zero, 0, null), 99, out _);
        var visuals = new LiveFishingVisuals { FishingGradeOf = uid => uid == 99 ? 5 : 0, CommonResource = Ms2.Ui.GameTables.Shared(packs, "en").CommonResource };
        // a second guide whose owner's grade names no model (cubecraft_1.cpp:975-990): it gets no body
        fishingState.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 2, 98,
            new System.Numerics.Vector3(310f, 10f, 155f), System.Numerics.Vector3.Zero, 0, null), 99, out _);
        visuals.Sync(this, fishingState, 99, own, null, builder, 1000, out _, out _, out _);
        await Frames(2);
        CheckFloatModel(fails);
        await CheckLine(fails, packs, fx, own, visuals);
        var cursorRoot = GetNodeOrNull<Node3D>("FishingCursorGuide");
        var enabledNode = cursorRoot?.GetNodeOrNull<EffectInstance>("FishingCursorEnabled");
        if (cursorRoot == null || !cursorRoot.Visible || enabledNode == null || !enabledNode.Visible)
            fails.Add("fishing cursor enabled NIF did not spawn/show");
        // Move to empty cell -> slides and loads disabled NIF
        fishingState.MoveOwnFloat(99, new System.Numerics.Vector3(10f, 10f, 155f));
        visuals.Sync(this, fishingState, 99, own, null, builder, 1016, out bool snd, out _, out _);
        if (!snd) fails.Add("fishing cursor did not trigger cursor sound on cell move");
        visuals.Sync(this, fishingState, 99, own, null, builder, 1250, out _, out bool landed, out _);
        await Frames(2);
        var disabledNode = cursorRoot?.GetNodeOrNull<EffectInstance>("FishingCursorDisabled");
        if (!landed || disabledNode == null || !disabledNode.Visible || enabledNode?.Visible == true)
            fails.Add("fishing cursor did not swap to disabled NIF on landing");
        // Remove guide -> hides cursor
        fishingState.ApplyGuide(new GuideObjectMessage.Remove(1, 99), 99, out _);
        visuals.Sync(this, fishingState, 99, own, null, builder, 1300, out _, out _, out _);
        if (visuals.CursorVisible) fails.Add("fishing cursor stayed visible after guide removal");
        // a guide that already has its model keeps it: a later Sync (past the retry gap) must not load another copy
        fishingState.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 3, 99,
            new System.Numerics.Vector3(310f, 10f, 155f), System.Numerics.Vector3.Zero, 0, null), 99, out _);
        for (long t = 2000; t <= 4000; t += 600)
        {
            visuals.Sync(this, fishingState, 99, own, null, builder, t, out _, out _, out _);
            await Frames(1);
        }
        var kept = GetNodeOrNull<Node3D>("FishingGuide_3");
        int models = kept?.FindChildren("*", "AnimationPlayer", true, false).Count ?? 0;
        if (models != 1) fails.Add($"float: a guide holds {models} float models after repeated syncs, not 1");
        visuals.Clear();
        await CheckLineSync(packs, builder, own, rods.All.OrderBy(r => r.Code).First().Code);

        GD.Print($"field fishing model: rods={checkedRods}, endPoints={endPointsFound}, forwardOk={forwardOk}, chairs={chairsOk}/{checkedRods}, chairFx={chairEffectsSpawned}/{chairEffectsWithRow}, cursor=ok, wornRh={wornRh}->{afterRh}");
    }

    /// <summary>The line through <see cref="LiveFishingVisuals.Sync"/> with a real effect layer: made with the guide and laid along its four
    /// control points, empty while the owner is in 0x75, made again once the kept effect ended by itself, freed with the guide, and freed
    /// by Clear; a guide whose owner is missing or whose grade names no model gets neither a float nor a line; and in steady state a live
    /// line costs no managed allocation per frame (Sync plus the ribbon's own update).</summary>
    async System.Threading.Tasks.Task CheckLineSync(PackSet packs, ModelBuilder builder, Player own, int rodId)
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, "en");
        string path = tables.CommonResource("FISHING_LINE_EFFECT");
        var field = new FieldStub(packs);
        AddChild(field);
        var layerFx = new World.RegionSkills(packs, builder) { Name = "RegionSkills" };
        field.AddChild(layerFx);
        var layer = new RemoteLayer(field, builder, 1);
        field.AddChild(layer);
        var cam = new Camera3D { Current = true };
        AddChild(cam);
        var lv = new LiveFishingVisuals { FishingGradeOf = uid => uid == 99 ? 7 : 0, CommonResource = tables.CommonResource, LineEffect = path };
        var state = new FishingState();
        var at = new System.Numerics.Vector3(310f, 10f, 155f);
        if (!own.EnterFishing(rodId)) { fails.Add($"line sync: the own player did not enter fishing with rod {rodId}"); return; }
        own.SetFishingSub(FishingState.SubIdle);
        state.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 10, 99, at, System.Numerics.Vector3.Zero, 0, null), 99, out _);
        long now = 10000;
        void Sync() { lv.Sync(this, state, 99, own, layer, builder, now, out _, out _, out _); }
        Sync();
        await Frames(2);
        Sync();
        int h1 = lv.LineHandleOf(10);
        var pts = lv.LinePointsOf(10);
        if (h1 == 0 || !layer.IsKeptEffectLive(h1)) fails.Add("line sync: a guide added through Sync made no live line effect");
        if (pts == null || pts.Count != 4) fails.Add($"line sync: the line has {pts?.Count} control points, not 4");
        RibbonEffect rb = FindRibbon(GetNodeOrNull<Node3D>("FishingGuide_10"));
        if (rb == null) { fails.Add("line sync: the guide has no RibbonEffect"); }
        else
        {
            // 0x75: the client's line is empty (FUN_1410a5690), the strip keeps its last lay
            own.SetFishingSub(FishingState.SubStart);
            now += 16; Sync();
            if (pts.Count != 0) fails.Add($"line sync: the owner in 0x75 left {pts.Count} control points");
            own.SetFishingSub(FishingState.SubIdle);
            now += 16; Sync();
            if (pts.Count != 4) fails.Add("line sync: the control points did not come back after 0x75");

            // steady state: no managed allocation per frame for a live line (Sync and the ribbon's update)
            for (int i = 0; i < 30; i++) { now += 16; Sync(); rb._Process(1.0 / 60.0); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) { now += 16; Sync(); rb._Process(1.0 / 60.0); }
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            GD.Print($"line sync: 120 frames of Sync + ribbon update allocate {delta} B (pairs {rb.Pairs})");
            if (delta != 0) fails.Add($"line sync: a live line allocates {delta} B over 120 frames");

            // the kept effect ended by itself: the handle stays in the table, the line is asked for again
            rb.QueueFree();
            await Frames(2);
            if (layer.IsKeptEffectLive(h1)) fails.Add("line sync: an ended ribbon still counts as a live kept effect");
            now += 600; Sync();
            int h2 = lv.LineHandleOf(10);
            if (h2 == 0 || h2 == h1 || !layer.IsKeptEffectLive(h2)) fails.Add("line sync: an ended line effect was not made again");
            if (layer.IsKeptEffect(h1)) fails.Add("line sync: the ended effect's handle stayed in the table");
            await Frames(2);
            if (FindRibbon(GetNodeOrNull<Node3D>("FishingGuide_10")) == null) fails.Add("line sync: the made-again line has no ribbon");
            h1 = h2;

            // a line freed again and again (effect-layer clears) is still made again: only requests that made nothing count against the cap
            for (int i = 0; i < LiveFishingVisuals.MaxTries + 3; i++)
            {
                var r = FindRibbon(GetNodeOrNull<Node3D>("FishingGuide_10"));
                if (r == null) { fails.Add($"line sync: no ribbon to free on round {i}"); break; }
                r.QueueFree();
                await Frames(2);
                now += LiveFishingVisuals.RetryMs + 100; Sync();
                await Frames(2);
                int hh = lv.LineHandleOf(10);
                if (hh == 0 || !layer.IsKeptEffectLive(hh)) { fails.Add($"line sync: the line was not made again after {i + 1} frees"); break; }
                h1 = hh;
            }
        }

        // a guide whose owner is not in the field (no mastery either): no float model, no control points, no exception
        state.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 11, 77, at, System.Numerics.Vector3.Zero, 0, null), 99, out _);
        // a guide whose owner's grade names no model
        state.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 12, 98, at, System.Numerics.Vector3.Zero, 0, null), 99, out _);
        now += 600; Sync();
        await Frames(2);
        now += 600; Sync();
        foreach (long id in new long[] { 11, 12 })
        {
            var g = GetNodeOrNull<Node3D>("FishingGuide_" + id);
            if (g == null) { fails.Add($"line sync: no node for guide {id}"); continue; }
            if (g.FindChildren("*", "AnimationPlayer", true, false).Count != 0) fails.Add($"line sync: guide {id} (no owner / grade 0) got a float model");
            if (lv.LinePointsOf(id)?.Count != 0) fails.Add($"line sync: guide {id} (no owner / grade 0) has control points");
        }

        await CheckRemoteOwnerHide(layer, lv, state, at, () => { now += 16; Sync(); });

        // the guide removed: its line effect, its ribbon and its node go
        state.ApplyGuide(new GuideObjectMessage.Remove(10, 99), 99, out _);
        now += 16; Sync();
        await Frames(2);
        if (lv.LineHandleOf(10) != 0 || layer.IsKeptEffect(h1)) fails.Add("line sync: the removed guide's line effect stayed");
        if (GetNodeOrNull<Node3D>("FishingGuide_10") != null) fails.Add("line sync: the removed guide's node stayed");

        // Clear (field leave): every guide and line freed
        int handle11 = lv.LineHandleOf(11), handle12 = lv.LineHandleOf(12);
        lv.Clear();
        await Frames(2);
        if (lv.ActiveVisualCount != 0) fails.Add($"line sync: Clear left {lv.ActiveVisualCount} visuals");
        if (handle11 != 0 && layer.IsKeptEffect(handle11) || handle12 != 0 && layer.IsKeptEffect(handle12)) fails.Add("line sync: Clear left a line effect kept");
        if (GetNodeOrNull<Node3D>("FishingGuide_11") != null || GetNodeOrNull<Node3D>("FishingGuide_12") != null) fails.Add("line sync: Clear left a guide node");
        own.LeaveFishing();
        cam.QueueFree();
        field.QueueFree();
    }

    /// <summary>Another pc's float with its owner hidden by the optimizer (CFishingGuideObject::vfunc_24, cubecraft_1.cpp:1124-1160:
    /// the owner's vfunc_25 copied only while COptimizer::FUN_140ddcc90() == 0): the optimizer's hide in mode 0 (PC::vfunc_24's
    /// model part, <see cref="RemotePc.ApplyOptimal"/>) hides the float and empties its line through RemoteLayer.TryFishingPc and
    /// <see cref="LiveFishingVisuals.Sync"/>; the mode that keeps the model leaves both, and the show brings both back.</summary>
    async System.Threading.Tasks.Task CheckRemoteOwnerHide(RemoteLayer layer, LiveFishingVisuals lv, FishingState state,
        System.Numerics.Vector3 at, Action sync)
    {
        int failsBefore = fails.Count;
        const int ObjectId = 31;
        const long CharacterId = 131, Guide = 13;
        var add = new FieldAddUser { ObjectId = ObjectId, User = new UserBlock { Name = "f", CharacterId = CharacterId, Gender = 1 } };
        add.Stats[0].Health = 100; add.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new Ms2.Net.Replay.UserAddedEvent(0, add, false));
        layer._Process(0);
        await Frames(2);
        if (!layer.TryFishingPc(CharacterId, out _, out _, out _, out _)) { fails.Add("owner hide: the remote owner is not in the field"); return; }
        state.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, (int)Guide, CharacterId, at, System.Numerics.Vector3.Zero, 0, null), 99, out _);
        var world = (Ms2.Ui.Hud.PlayerOptimizer.IWorld)layer;
        void Expect(string step, bool shown)
        {
            sync();
            var node = GetNodeOrNull<Node3D>("FishingGuide_" + Guide);
            int points = lv.LinePointsOf(Guide)?.Count ?? -1;
            layer.TryFishingPc(CharacterId, out _, out _, out _, out bool hidden);
            if (node == null) { fails.Add($"owner hide {step}: no node for the guide"); return; }
            if (node.Visible != shown || points != (shown ? 4 : 0) || hidden == shown)
                fails.Add($"owner hide {step}: float shown {node.Visible}, line points {points}, owner hidden {hidden} (want shown {shown})");
        }
        Expect("before", true);
        world.Applied(ObjectId, true, true);      // mode 0: the hide reaches the model
        Expect("hidden in mode 0", false);
        world.Applied(ObjectId, true, false);     // the mode that keeps the model (COptimizer::FUN_140ddcc90() != 0)
        Expect("hidden, model kept", true);
        world.Applied(ObjectId, true, true);
        Expect("hidden again", false);
        world.Applied(ObjectId, false, true);     // the show
        Expect("shown again", true);
        if (fails.Count == failsBefore) GD.Print("owner hide: ok, the remote float follows its owner through 5 optimizer steps");
        state.ApplyGuide(new GuideObjectMessage.Remove((int)Guide, CharacterId), 99, out _);
        sync();
    }

    static RibbonEffect FindRibbon(Node3D guide)
    {
        if (guide == null) return null;
        foreach (var n in guide.FindChildren("*", "MeshInstance3D", true, false)) if (n is RibbonEffect r) return r;
        return null;
    }

    /// <summary>The float of a guide is the owner's grade's kfm model (grade 5: Eff_fishing_float_B01) with its "End_Point01" dummy,
    /// playing float_Idle_A, and no placeholder mesh stands in for it; a grade with no model leaves the guide bodiless.</summary>
    void CheckFloatModel(List<string> fails)
    {
        var withModel = GetNodeOrNull<Node3D>("FishingGuide_1");
        if (withModel == null) { fails.Add("float: no guide node"); return; }
        var anim = withModel.GetNodeOrNull<AnimationPlayer>("Mount/Model/AnimationPlayer");
        var skeleton = withModel.GetNodeOrNull<Skeleton3D>("Mount/Model/" + ModelBuilder.SkeletonName);
        if (anim == null || skeleton == null) fails.Add("float: the guide has no kfm model (animation player or skeleton)");
        else
        {
            if (ModelBuilder.FindBone(skeleton, "End_Point01") < 0) fails.Add("float: the model has no End_Point01");
            if (anim.CurrentAnimation != "float_idle_a") fails.Add($"float: playing '{anim.CurrentAnimation}', not float_idle_a");
        }
        foreach (var n in withModel.FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D { Mesh: SphereMesh }) fails.Add("float: a sphere stands in for the model");
        var bodiless = GetNodeOrNull<Node3D>("FishingGuide_2");
        if (bodiless == null || bodiless.GetChildCount() != 0) fails.Add("float: a grade with no model still got a body");
    }

    /// <summary>The line is the FISHING_LINE_EFFECT ribbon on the guide (CFishingGuideObject::vfunc_11 @0x1410a4a20, cubecraft_1.cpp:1034-1056),
    /// laid along the guide's four control points (FUN_1410a5690) and emptied by none, with no immediate-mesh stand-in; the effect
    /// asks the caster kind 0 (system).</summary>
    async System.Threading.Tasks.Task CheckLine(List<string> fails, PackSet packs, World.RegionSkills fx, Node3D owner, LiveFishingVisuals visuals)
    {
        string path = Ms2.Ui.GameTables.Shared(packs, "en").CommonResource("FISHING_LINE_EFFECT");
        if (string.IsNullOrEmpty(path)) { fails.Add("line: FISHING_LINE_EFFECT names no effect"); return; }
        var guide = GetNodeOrNull<Node3D>("FishingGuide_1");
        if (guide == null) { fails.Add("line: no guide node"); return; }
        foreach (var n in guide.FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D { Mesh: ImmediateMesh }) fails.Add("line: an immediate mesh stands in for the ribbon");
        // the strip's side is direction x camera direction, so a camera is needed for a width (the headless scene has none)
        var cam = new Camera3D { Current = true };
        AddChild(cam);
        var pts = new RibbonPoints();
        int h = fx.SpawnOn(path, guide, Ms2.Audio.SoundMusicEffectState.CasterSystem, ribbon: pts);
        if (h == 0 || !fx.IsKept(h)) { fails.Add("line: the ribbon effect was not made on the guide"); return; }
        RibbonEffect rb = null;
        foreach (var n in guide.FindChildren("*", "MeshInstance3D", true, false)) if (n is RibbonEffect r) rb = r;
        if (rb == null) { fails.Add("line: the guide has no RibbonEffect"); return; }
        await Frames(2);
        if (!rb.IsEmpty) fails.Add("line: a ribbon with no control points drew");
        pts.Set(new System.Numerics.Vector3(0, 0, 0), new System.Numerics.Vector3(0, 0, 100), new System.Numerics.Vector3(50, 0, 100), new System.Numerics.Vector3(100, 0, 0));
        await Frames(2);
        if (rb.IsEmpty || rb.Pairs < 2) fails.Add("line: a ribbon with four control points laid nothing");
        else if (rb.LaidVertex(0).DistanceTo(rb.LaidVertex(1)) < 0.01f) fails.Add("line: the ribbon has no width");
        var keptAt = rb.LaidVertex(0);
        pts.Count = 0;
        await Frames(2);
        if (rb.IsEmpty || rb.LaidVertex(0).DistanceTo(keptAt) > 0.0001f) fails.Add("line: the ribbon did not keep its last strip when its points emptied (UpdateMesh returns early)");
        CheckLineColour(fails, packs, rb);
        fx.Release(h);
        cam.QueueFree();
    }

    /// <summary>The ribbon's material tint is the walked mesh's emissive and its detail alpha counts (the shader's emissive_tint and detail_alpha);
    /// a swoosh form of the same mesh keeps the default tint.</summary>
    void CheckLineColour(List<string> fails, PackSet packs, RibbonEffect rb)
    {
        var multi = rb.MultiForm;
        if (multi == null) { fails.Add("line colour: the ribbon has no multi-map form"); return; }
        var e = multi.Mesh.Emissive;
        if (e == null) { fails.Add("line colour: the mesh has no emissive"); return; }
        if (multi.Tint.DistanceTo(new Vector3(e[0], e[1], e[2])) > 1e-5f) fails.Add($"line colour: the ribbon tint is {multi.Tint}, not the emissive");
        if (!(multi.Tint.Z > multi.Tint.X && multi.Tint.Z > multi.Tint.Y)) fails.Add("line colour: the ribbon is not blue");
        if (multi.Mat.GetShaderParameter("detail_alpha").AsBool() != true) fails.Add("line colour: the detail alpha is not applied");
        var swoosh = SwooshEffect.MultiMap.Of(multi.Mesh, multi.Builder, null, EffectStripParam.AlphaStandard, 1f, false, EffectOpacityGroup.Full);
        // a swoosh form of the same mesh takes the emissive too (SwooshEffect.EmissiveOf) but not the ribbon's detail alpha
        if (swoosh != null && swoosh.Tint.DistanceTo(multi.Tint) > 1e-5f) fails.Add($"line colour: a swoosh form of the mesh has tint {swoosh.Tint}, not the emissive");
        if (swoosh != null && (swoosh == multi || swoosh.Mat.GetShaderParameter("detail_alpha").AsBool())) fails.Add("line colour: a swoosh form of the mesh took the ribbon's detail alpha");
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
