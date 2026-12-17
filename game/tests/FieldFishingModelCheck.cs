using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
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
        var ownWorn = Look.PlayerLook.OfflineWorn.ToList();
        if (!Look.PlayerLook.Redress(own, ownWorn)) { fails.Add("own: Redress refused the body PlayerLook built"); return; }
        own.FishingModels.Lookup = rodId => FieldFishingModels.Row(packs, rodId);
        own.FishingModels.HeldChanged = () => Look.PlayerLook.Redress(own, ownWorn, null, own.FishingModels.Held);
        await Frames(2);
        int wornRh = Look.PlayerLook.BuiltItem(own, EquipSlot.RH);

        var bodySkel = ownVisual.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        int handIdx = bodySkel.FindBone(HandBone);
        if (handIdx < 0) { fails.Add($"body skeleton missing {HandBone}"); return; }

        // Put player in Fishing_Idle_A facing forward (rotZ = 0 -> Godot +Z? Check forward from FacingRotZ = 0)
        string idleSeq = own.Anims.Sequence("Fishing_Idle_A");
        if (idleSeq == null) { fails.Add("body missing Fishing_Idle_A sequence"); return; }
        own.PlaySequence(idleSeq, 1f, restart: true);
        await Frames(2);

        // Player forward direction in Godot when rotZ = 0 (MS2 forward (0, -1, 0) -> Godot (0, 0, +1))
        var playerForward = ownVisual.GlobalBasis.Z.Normalized();
        int checkedRods = 0, forwardOk = 0, endPointsFound = 0;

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
                GD.Print($"  rod {rod.Code}: hand={handWorld} tip={tipWorld} delta={delta} len={len:F1} fwd={fwdDot:F1} up={upDot:F1} playerFwd={playerForward}");
            // Retail rod extends ~180 units forward-and-up out over the water (not straight up inside body)
            if (len < 80f) fails.Add($"rod {rod.Code}: tip too close to hand (len={len:F1})");
            else if (fwdDot > 40f) forwardOk++;
            else fails.Add($"rod {rod.Code}: not held out in front (delta={delta}, fwd={fwdDot:F1}, up={upDot:F1})");
        }

        own.FishingModels.Exit();
        await Frames(2);
        int afterRh = Look.PlayerLook.BuiltItem(own, EquipSlot.RH);
        if (afterRh != wornRh) fails.Add($"after exit: RH is {afterRh}, expected worn {wornRh}");
        if (EquipApplier.KfmWeaponBone(ownVisual, EquipSlot.RH, EndPoint, out _, out _))
            fails.Add("after exit: rod End_Point01 still present");

        GD.Print($"field fishing model: rods={checkedRods}, endPoints={endPointsFound}, forwardOk={forwardOk}, wornRh={wornRh}->{afterRh}");
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
