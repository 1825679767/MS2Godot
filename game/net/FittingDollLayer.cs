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
    static readonly StringName DollKfmMeta = "doll_kfm";
    static readonly NodePath AnimPlayerPath = "Model/AnimationPlayer";

    readonly ModelBuilder builder;
    readonly PackSet packs;
    readonly EquipApplier equip;
    readonly FittingDollStore store;
    readonly Dictionary<string, (ModelData Model, KfmFile Kfm, string KfmEntry)> bodyModels = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<long, (Node3D Root, Node3D Visual)> spawned = new();

    public FittingDollLayer(Node parent, ModelBuilder builder, FittingDollStore store)
    {
        Name = "FittingDolls";
        this.builder = builder;
        this.store = store;
        packs = PackSet.Shared(Settings.DataDir);
        equip = DollEquip(packs, builder);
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
        bodyModels.Clear();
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

    /// <summary>Resolves a fitting doll asset name (FittingDollPC::InitFromItem "urn:gamebryo-animation:" + m_strAsset,
    /// fittingdollslot_1.cpp:274-276) to its kfm entry in <see cref="ModelBuilder.ModelArchive"/>, or null when absent.</summary>
    public static string ResolveKfmEntry(PackSet packs, string asset)
    {
        if (packs == null || string.IsNullOrWhiteSpace(asset)) return null;
        string norm = asset.Trim();
        if (norm.StartsWith("urn:gamebryo-animation:", StringComparison.OrdinalIgnoreCase))
            norm = norm["urn:gamebryo-animation:".Length..];
        else if (norm.StartsWith("urn:", StringComparison.OrdinalIgnoreCase))
            norm = norm["urn:".Length..];
        norm = norm.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
        if (norm.Length == 0) return null;
        if (!norm.EndsWith(".kfm", StringComparison.Ordinal)) norm += ".kfm";
        if (packs.Exists(ModelBuilder.ModelArchive, norm)) return norm;
        if (!norm.Contains('/') && packs.Exists(ModelBuilder.ModelArchive, "fittingdoll/" + norm))
            return "fittingdoll/" + norm;
        string suffix = "/" + norm;
        foreach (string e in packs.List(ModelBuilder.ModelArchive))
            if (e.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    /// <summary>A doll's equip applier: a doll dresses through AddItemAndPreloadModels (FittingDollPC::InitFromItem,
    /// fittingdollslot_1.cpp:258-286), the equip path that hangs an enchanted weapon's glow while the option is on
    /// (CEquipItem::FUN_1411dd280, equipitem.cpp:499-518).</summary>
    public static EquipApplier DollEquip(PackSet packs, ModelBuilder builder) =>
        new(packs, builder) { Palettes = ColorPalettes.Of(packs), EnchantGlow = true };

    /// <summary>The dressed body of a doll (InitFromItem's gender, asset kfm, default items and skin colours,
    /// fittingdollslot_1.cpp:258-288): loads the doll asset's kfm (falling back to the gender's body nif when no asset is given),
    /// attaches its idle sequence when the kfm carries animations, dresses the visual equips, and attaches the face item's rest
    /// face (FUN_14166f380).</summary>
    public static Node3D BuildBody(ModelBuilder builder, PackSet packs, EquipApplier equip, Dictionary<int, ModelData> bodyModels,
        FittingDollEntity doll)
    {
        var keyed = new Dictionary<string, (ModelData Model, KfmFile Kfm, string KfmEntry)>(StringComparer.OrdinalIgnoreCase);
        int gender = doll.Gender == 0 ? 0 : 1;
        if (string.IsNullOrWhiteSpace(doll.Asset) && bodyModels != null && bodyModels.TryGetValue(gender, out var cached))
            keyed[gender == 0 ? "male/m_body.nif" : "female/f_body.nif"] = (cached, null, null);
        var visual = BuildBody(builder, packs, equip, keyed, doll);
        if (string.IsNullOrWhiteSpace(doll.Asset) && bodyModels != null && !bodyModels.ContainsKey(gender)
            && keyed.TryGetValue(gender == 0 ? "male/m_body.nif" : "female/f_body.nif", out var built))
            bodyModels[gender] = built.Model;
        return visual;
    }

    /// <summary>The dressed body of a doll (InitFromItem's gender, asset kfm, default items and skin colours,
    /// fittingdollslot_1.cpp:258-288). <paramref name="bodyModels"/> caches loaded doll models by kfm or fallback nif entry.</summary>
    public static Node3D BuildBody(ModelBuilder builder, PackSet packs, EquipApplier equip,
        Dictionary<string, (ModelData Model, KfmFile Kfm, string KfmEntry)> bodyModels, FittingDollEntity doll)
    {
        int gender = doll.Gender == 0 ? 0 : 1;
        string dir = gender == 0 ? "male" : "female";
        string fallbackNif = $"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}";
        string kfmEntry = ResolveKfmEntry(packs, doll.Asset);
        string key = kfmEntry ?? fallbackNif;
        if (!bodyModels.TryGetValue(key, out var loaded))
        {
            if (kfmEntry != null)
            {
                var kfm = KfmFile.Load(packs, ModelBuilder.ModelArchive, kfmEntry);
                string nifEntry = KfmFile.Resolve(kfmEntry, kfm.Nif);
                loaded = !string.IsNullOrEmpty(nifEntry) && packs.Exists(ModelBuilder.ModelArchive, nifEntry)
                    ? (builder.LoadModel(nifEntry), kfm, kfmEntry)
                    : (builder.LoadModel(fallbackNif), null, null);
            }
            else
            {
                loaded = (builder.LoadModel(fallbackNif), null, null);
            }
            bodyModels[key] = loaded;
        }
        var md = loaded.Model;
        var visual = builder.Build(md, gender == 0 ? "Male" : "Female");
        if (loaded.KfmEntry != null)
        {
            visual.SetMeta(DollKfmMeta, loaded.KfmEntry);
            AttachDollIdle(visual, builder, md, loaded.Kfm, loaded.KfmEntry);
            FreeControllers.PlayOn(visual, packs, builder.Spec, ModelBuilder.ModelArchive, loaded.KfmEntry[..loaded.KfmEntry.LastIndexOf('/')],
                KfmFile.Resolve(loaded.KfmEntry, loaded.Kfm.Nif), loaded.Kfm, md);   // the default02 dolls' turntable
        }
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

    static void AttachDollIdle(Node3D visual, ModelBuilder builder, ModelData md, KfmFile kfm, string kfmEntry)
    {
        if (kfm == null || kfm.Sequences.Count == 0) return;
        var seq = kfm.ByName("Idle_A") ?? kfm.Sequences[0];
        if (seq == null || string.IsNullOrEmpty(seq.KfPath)) return;
        string kfEntry = KfmFile.Resolve(kfmEntry, seq.KfPath);
        if (string.IsNullOrEmpty(kfEntry) || !builder.HasKf(kfEntry)) return;
        var anim = visual.GetNodeOrNull<AnimationPlayer>(AnimPlayerPath);
        var lib = anim?.GetAnimationLibrary("");
        if (lib == null) return;
        string clipName = string.IsNullOrEmpty(seq.Name) ? "idle" : seq.Name;
        var clip = ModelBuilder.BuildAnimation(builder.LoadKf(kfEntry, seq.Name).On(md, kfm.Root), md);
        if (!lib.HasAnimation(clipName)) lib.AddAnimation(clipName, clip);
        anim.Autoplay = clipName;
        anim.AssignedAnimation = clipName;
    }

    /// <summary>
    /// A construction guide's doll (CFittingDollCubeGuide::CreateDoll(1, guide id, item), cubecraft_3.cpp:274-277, through
    /// GetOrCreateDoll and InitFromItem, fittingdollslot_1.cpp:160-196, :258-288): the item's doll asset kfm with its default
    /// items and nothing worn, at the origin (the guide never sets its position: vfunc_2 and the +10 Z hover of vfunc_19 are not
    /// called, cubecraft_1.cpp:611-616). Null for an item without doll data or when the body cannot be built.
    /// </summary>
    public static Node3D BuildGuideDoll(ModelBuilder builder, int itemId)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        if (builder == null || FittingDollStore.ResolveFromTables(tables, itemId) is not { } meta) return null;
        var doll = new FittingDollEntity { ItemId = itemId, Gender = meta.Gender, Skin = meta.Skin, Asset = meta.Asset, DefaultItems = meta.DefaultItems, SkinColor = meta.SkinColor };
        try
        {
            var visual = BuildBody(builder, packs, DollEquip(packs, builder),
                new Dictionary<string, (ModelData Model, KfmFile Kfm, string KfmEntry)>(StringComparer.OrdinalIgnoreCase), doll);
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
