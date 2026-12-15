using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Look;

namespace Ms2Godot.Net;

/// <summary>
/// 3D mannequin renderer for <see cref="FittingDollStore"/> (FittingDollPC, client/ms2/fittingdollslot_1.cpp:258-364):
/// builds a dressed PC body at each doll's position (+10 Z hover, vfunc_19 @0x14121c1c0) and re-dresses it on Equip / Unequip.
/// </summary>
public sealed partial class FittingDollLayer : Node3D
{
    readonly ModelBuilder builder;
    readonly PackSet packs;
    readonly EquipApplier equip;
    readonly FittingDollStore store;
    readonly Dictionary<int, ModelData> bodyModels = new();
    readonly Dictionary<long, (Node3D Root, Node3D Visual)> spawned = new();

    public FittingDollLayer(Node parent, ModelBuilder builder, FittingDollStore store)
    {
        Name = "FittingDolls";
        this.builder = builder;
        this.store = store;
        packs = PackSet.Shared(Settings.DataDir);
        equip = new EquipApplier(packs, builder) { Palettes = ColorPalettes.Of(packs) };
        parent.AddChild(this);
        store.Spawned += OnSpawned;
        store.Removed += OnRemoved;
        store.EquipmentChanged += OnEquipmentChanged;
        foreach (var d in store.All) OnSpawned(d);
    }

    public override void _ExitTree()
    {
        store.Spawned -= OnSpawned;
        store.Removed -= OnRemoved;
        store.EquipmentChanged -= OnEquipmentChanged;
        foreach (var kv in spawned.Values)
            if (GodotObject.IsInstanceValid(kv.Root)) kv.Root.QueueFree();
        spawned.Clear();
    }

    void OnSpawned(FittingDollEntity doll)
    {
        if (doll == null || !IsInsideTree()) return;
        OnRemoved(doll.ObjectId, doll.InstanceId);
        try
        {
            var visual = BuildBody(builder, packs, equip, bodyModels, doll);
            var root = new Node3D { Name = $"FittingDoll_{doll.ObjectId}" };
            root.AddChild(visual);
            // FittingDollPC::vfunc_19 (@0x14121c1c0): +10 Z hover in MS2 axes -> Godot (X, Z + 10, -Y)
            root.Position = new Vector3(doll.Position.X, doll.Position.Z + FittingDollEntity.HoverZ, -doll.Position.Y);
            root.Rotation = new Vector3(0f, Mathf.DegToRad(doll.Rotation.Z), 0f);
            AddChild(root);
            spawned[doll.InstanceId] = (root, visual);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"fitting doll {doll.ObjectId}: {ex.Message}");
        }
    }

    /// <summary>The doll's worn tests: PC::CanUseItem and the item tags of CEquipment::FUN_1411e46b0 (equipment.cpp:1283-1325) for a
    /// FittingDollPC (<see cref="PcItemUse.FittingDoll"/>: PC bang grade 1, VIP, no wedding; no bind check with feature 0xd4 on,
    /// pc.cpp:4696). The applier keeps it for the put-on and put-off of the doll's items.</summary>
    public static PcItemUse.WornRule Rule(EquipApplier equip)
    {
        var pc = PcItemUse.FittingDoll(GameOptions.FeatureEnabled(0xd4), () => equip.ServerNow());
        return PcItemUse.WornRule.Of(LiveSession.ItemDataOf, () => pc);
    }

    /// <summary>The dressed body of a doll (InitFromItem's gender, default items and skin colours, fittingdollslot_1.cpp:258-288):
    /// the gender's body nif, the visual equips, the face item's rest face (FUN_14166f380). <paramref name="bodyModels"/> keeps
    /// each gender's body model.</summary>
    public static Node3D BuildBody(ModelBuilder builder, PackSet packs, EquipApplier equip, Dictionary<int, ModelData> bodyModels,
        FittingDollEntity doll)
    {
        int gender = doll.Gender == 0 ? 0 : 1;
        string dir = gender == 0 ? "male" : "female";
        if (!bodyModels.TryGetValue(gender, out var md))
            bodyModels[gender] = md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
        var visual = builder.Build(md, gender == 0 ? "Male" : "Female");
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var slots = new BeautyItemSlots(tables.Items.Get, tables.ItemModels.Get);
        var items = doll.VisualEquips(slots.SlotOfId);
        Rgba? primary = doll.SkinColor.Primary.R != 0 || doll.SkinColor.Primary.G != 0 || doll.SkinColor.Primary.B != 0
            ? doll.SkinColor.Primary : null;
        Rgba? secondary = doll.SkinColor.Secondary.R != 0 || doll.SkinColor.Secondary.G != 0 || doll.SkinColor.Secondary.B != 0
            ? doll.SkinColor.Secondary : null;
        equip.Apply(visual, md, gender, items, primary, secondary, rule: Rule(equip));
        Look.FaceRest.Attach(visual, builder, packs, gender, equip.FaceItem(visual));   // the face item's rest face (FUN_14166f380)
        return visual;
    }

    /// <summary>
    /// A construction guide's doll (CFittingDollCubeGuide::CreateDoll(1, guide id, item), cubecraft_3.cpp:274-277, through
    /// GetOrCreateDoll and InitFromItem, fittingdollslot_1.cpp:160-196, :258-288): the item's doll with its default items and
    /// nothing worn, at the origin (the guide never sets its position: vfunc_2 and the +10 Z hover of vfunc_19 are not called,
    /// cubecraft_1.cpp:611-616). Null for an item without doll data or when the body cannot be built.
    /// STILL-OPEN: the client's doll model is the doll asset's kfm (InitFromItem's "urn:gamebryo-animation:" + m_strAsset);
    /// here, as for the field's dolls, the gender's body nif.
    /// </summary>
    public static Node3D BuildGuideDoll(ModelBuilder builder, int itemId)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        if (builder == null || FittingDollStore.ResolveFromTables(tables, itemId) is not { } meta) return null;
        var doll = new FittingDollEntity { ItemId = itemId, Gender = meta.Gender, Skin = meta.Skin, DefaultItems = meta.DefaultItems, SkinColor = meta.SkinColor };
        try
        {
            var visual = BuildBody(builder, packs, new EquipApplier(packs, builder) { Palettes = ColorPalettes.Of(packs) }, new Dictionary<int, ModelData>(), doll);
            var root = new Node3D { Name = "GuideDoll" };
            root.AddChild(visual);
            return root;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"construction guide doll {itemId}: {ex.Message}");
            return null;
        }
    }

    void OnEquipmentChanged(FittingDollEntity doll)
    {
        if (doll == null || !spawned.TryGetValue(doll.InstanceId, out var entry) || !GodotObject.IsInstanceValid(entry.Visual)) return;
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var slots = new BeautyItemSlots(tables.Items.Get, tables.ItemModels.Get);
        equip.Reapply(entry.Visual, doll.VisualEquips(slots.SlotOfId));
        entry.Visual.GetNodeOrNull<Look.FaceRest>(Look.FaceRest.NodeName)?.Dress(equip.FaceItem(entry.Visual));
    }

    void OnRemoved(int objectId, long uid)
    {
        if (spawned.Remove(uid, out var entry) && GodotObject.IsInstanceValid(entry.Root))
            entry.Root.QueueFree();
    }
}
