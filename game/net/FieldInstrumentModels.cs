using System;
using System.Globalization;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// The field's hooks of <see cref="PlayInstrumentModels"/> for a PC body, the own one or another: the row from the item and
/// instrument tables, the hung model in the field's effect layer (<see cref="World.RegionSkills.HangModel"/>) on the PC's
/// visual, and the kfm entity as a field actor (<see cref="World.FieldNpcs.PlaceSpawned"/> under the field's actor parent)
/// at the PC's place and turn when the state starts (StatePlayInstrument::vfunc_4, stateplayinstrumentdata.cpp:250-279).
/// The held item is the owner's: its redress reads <see cref="PlayInstrumentModels.Held"/>.
/// </summary>
static class FieldInstrumentModels
{
    /// <summary>The models' fields of an item: the item it holds and the slot of that item model's first group, its
    /// instrument row's asset and ready animation; null without an instrument row (vfunc_4 returns before any model, :240-242).
    /// The held item is the item itself when it names an ItemPreset (vfunc_4, :300-316). Data whose instrument items name no
    /// preset (itemPreset="empty", the GMS2 item files) holds the row's equipItemId (instrumentinfo.xml): the KMS table parses
    /// it (unit_14072bdc0_instrumenttable.cpp:55, +0x30) but has it 0 on every row and vfunc_4 never reads it, so it is the
    /// only way that data names a hand model. A held item with no item model fills no hand (EquipApplier's WithHeld; the
    /// client loads an ItemPreset's model only from the model table, itemdata.cpp:377-384).</summary>
    public static InstrumentModelRow? Row(PackSet packs, int itemId)
    {
        var t = GameTables.Shared(packs, GameOptions.StringLanguage);
        if (t.Items.Get(itemId) is not { InstrumentId: > 0 } item || t.Instruments.FindInstrument(item.InstrumentId) is not { } row) return null;
        int held = item.ItemPreset != 0 ? itemId : row.EquipItemId;
        return new InstrumentModelRow(held, HeldSlot(t, held), row.Asset, row.AnimationReady);
    }

    /// <summary>The slot of the first group of an item's model (CEquipment::FUN_1411ec190 stores the item in every group's
    /// slot and shows it in the first, equipment.cpp:2174-2196): an LH-only instrument leaves the worn right hand item.
    /// RH when the item has no model.</summary>
    static EquipSlot HeldSlot(GameTables t, int itemId)
    {
        if (itemId == 0 || t.Items.Get(itemId) is not { } d) return EquipSlot.RH;
        var assets = t.ItemModels.GetAssets(d.ItemPreset != 0 ? d.ItemPreset : itemId);
        return assets.Count > 0 && Enum.TryParse<EquipSlot>(assets[0].SlotName, true, out var s) ? s : EquipSlot.RH;
    }

    /// <summary>The hooks for a PC: <paramref name="visual"/> its body's visual (the hung model's parent),
    /// <paramref name="effects"/> the field's effect layer, <paramref name="pose"/> its MS2 feet and z turn (degrees) now,
    /// <paramref name="actors"/> the field's actor spawner and their parent and <paramref name="heldChanged"/> its redress.</summary>
    public static void Wire(PlayInstrumentModels m, Func<Node3D> visual, Func<World.RegionSkills> effects,
        Func<(Vec3 At, float RotZ)> pose, Func<(World.FieldNpcs Spawner, Node3D Parent)> actors, Action heldChanged, string who)
    {
        m.Lookup = itemId => Row(PackSet.Shared(Settings.DataDir), itemId);
        m.HeldChanged = heldChanged;
        m.Layer = () => effects();
        m.Hang = asset =>
        {
            var v = visual();
            int h = v != null && GodotObject.IsInstanceValid(v) && effects() is { } fx ? fx.HangModel(asset, v) : 0;
            if (LiveSession.LiveCheck) GD.Print($"live: instrument model {who} {asset} -> {h}");
            return h;
        };
        m.Unhang = h => effects()?.FadeOut(h, 0);
        m.Spawn = (kfm, ready) =>
        {
            var (spawner, parent) = actors();
            if (spawner == null || parent == null || !GodotObject.IsInstanceValid(parent)) return null;
            var (at, rotZ) = pose();
            var raw = new XEntity { Id = "InstrumentActor", ModelName = "MS2Actor", Name = "InstrumentActor" };
            raw.Props["KfmAsset"] = "urn:gamebryo-animation:" + kfm;
            raw.Props["InitialSequence"] = ready ?? "";   // AnimationReady, property 0x3ff293c8 (:260-261)
            raw.Props["Position"] = string.Create(CultureInfo.InvariantCulture, $"{at.X:R}, {at.Y:R}, {at.Z:R}");
            raw.Props["Rotation"] = string.Create(CultureInfo.InvariantCulture, $"0, 0, {rotZ:R}");
            var actor = spawner.PlaceSpawned(parent, new FieldEntity { Raw = raw }, kfm);
            if (LiveSession.LiveCheck) GD.Print($"live: instrument actor {who} {kfm} -> {(actor != null ? "placed" : "missing")}");
            return actor;
        };
        m.Play = (actor, name, speed) =>
        {
            if (actor is not World.FieldNpcs.TriggerActor t || !GodotObject.IsInstanceValid(t.Root)) return;
            t.Speed = speed;
            t.PlayAnimation(name);
        };
        m.Destroy = actor =>
        {
            if (actor is World.FieldNpcs.TriggerActor t && GodotObject.IsInstanceValid(t.Root)) t.Root.QueueFree();
        };
    }

    /// <summary>The field's actor spawner and their parent now (its contents'), nulls without a field.</summary>
    public static (World.FieldNpcs, Node3D) Actors(SceneTree tree) =>
        tree?.GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents c && GodotObject.IsInstanceValid(c) ? (c.Actors, c.ActorParent) : (null, null);
}
