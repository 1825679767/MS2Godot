using System;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// The field's hooks of <see cref="FishingModels"/> for a PC body, the own one or another: resolves the fishing rod row
/// (<see cref="FishingRods.FindForGem"/>) and its held item/slot (<see cref="HeldTool.Rod"/>), reads the PC's worn
/// fishing gem (slot 8, <see cref="World.NpcEmoticons.WornGemId"/>), spawns the row's chair nif in the world effect
/// layer (<see cref="World.RegionSkills.SpawnWorldModel"/>) at the PC's feet and yaw, plays its chair effect on the PC
/// with the PC's object kind, and triggers body redress on held-rod changes
/// (StateFishing::EquipRod @0x140ddb740 / vfunc_5 @0x140dda770, statefishingdata.cpp:464-539).
/// </summary>
static class FieldFishingModels
{
    static readonly PackCache<FishingRods> rodTables = new();

    static FishingRods Rods(PackSet packs) => rodTables.GetValue(packs, FishingRods.Load);

    /// <summary>Resolves <paramref name="rodId"/> (a rod item id or fishing gem data id) to its held item, slot, chair nif
    /// and chair effect; null when <c>table/fishingrod.xml</c> has no matching row.</summary>
    public static FishingModelRow? Row(PackSet packs, int rodId)
    {
        if (packs == null || rodId <= 0) return null;
        var rod = Rods(packs).FindForGem(rodId);
        if (rod == null) return null;
        var (held, slot) = HeldTool.Rod(HeldTool.Tables(packs), rod);
        return new FishingModelRow(held, slot, rod.Chair, rod.ChairEffect);
    }

    /// <summary>Wires <paramref name="m"/> for a field PC: <paramref name="objectId"/> its field object id,
    /// <paramref name="visual"/> its body visual (for the chair effect and culling flag), <paramref name="effects"/>
    /// the field's effect layer (world root for the chair nif), <paramref name="pose"/> its Godot feet position and
    /// MS2 z-yaw in degrees, <paramref name="casterKind"/> its WorldService::GetObjectKind (1 own, 3 other), and
    /// <paramref name="heldChanged"/> its redress.</summary>
    public static void Wire(FishingModels m, Func<int> objectId, Func<Node3D> visual, Func<World.RegionSkills> effects,
        Func<(Vector3 Pos, float YawDeg)> pose, int casterKind, Action heldChanged)
    {
        m.Lookup = rodId => Row(PackSet.Shared(Settings.DataDir), rodId);
        m.FishingGemId = () => World.NpcEmoticons.Live?.WornGemId(objectId(), FishingRods.GemType) ?? 0;
        m.HeldChanged = heldChanged;
        m.Layer = () => effects();
        m.OwnerHidden = () => visual() is { } v && GodotObject.IsInstanceValid(v) && !v.Visible;
        m.SpawnChair = chairPath =>
        {
            if (effects() is not { } fx || FishingRods.ModelPath(chairPath) is not { } chair) return 0;
            var (pos, yaw) = pose();
            return fx.SpawnWorldModel(chair.Archive, chair.Entry, pos, yaw, visual());
        };
        m.RotateChair = (h, yawDeg) => effects()?.SetKeptYaw(h, yawDeg);
        m.SetChairVisible = (h, visible) => effects()?.SetVisible(h, visible);
        m.FreeChair = h => effects()?.FadeOut(h, 0);
        m.SpawnChairEffect = effect =>
        {
            var v = visual();
            return v != null && GodotObject.IsInstanceValid(v) && effects() is { } fx ? fx.SpawnOn(effect, v, casterKind) : 0;
        };
        m.StopChairEffect = h => effects()?.FadeOut(h, 0);
    }
}
