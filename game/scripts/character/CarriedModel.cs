using System;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;

namespace Ms2Godot.Look;

/// <summary>
/// The cube craft's second guide, the object a pc carries in cube mode 2: Unk_PCCubeCraft::FUN_1410a9630 (@0x1410a9630,
/// cubecraft_2.cpp:467-520) from RebuildGuides (:523-531). The craft item's install model (CNifCubeGuide::LoadAsset of
/// install.asset, :492-496) at scale 0.5 (vfunc_9, :504) hangs on the owner's "Extra_Point01" node (:505-506); a
/// rebuild releases the old one first (ReleaseGuides, :469, :525). It is a node under the body's skeleton, so it goes with
/// the body. The model is chosen as the construction guide's (<see cref="CubeCraftState.ConstructionGuide.ModelOf"/>): a
/// fitting doll item (FUN_1410ad6a0, :763-776) gets CFittingDollCubeGuide::CreateDoll (:484-489), a preset item its
/// CKfmCubeGuide (:497-501), else the install asset.
/// A designed item's UGC look (:509-519) is asked for when its file is missing and put on the install model's look mesh once
/// it is in (<see cref="CarriedLookWait"/>).
/// The call that follows the attach, m_spGuide2->vfunc_12() (:513), does nothing a Godot node tree needs: CCubeGuideWrapper::vfunc_12
/// (@0x1410b24a0, cubeguide.h) is an empty body, CFittingDollCubeGuide and CKfmCubeGuide do not override it, and CNifCubeGuide's
/// (@0x1410b0530, cubecraft_3.cpp:235) is NiNode::UpdateProperties + UpdateEffects + Update(0, true), a scene-graph refresh of the
/// model just hung (it sets no alpha or draw flag; the alpha is vfunc_8, which this path does not call). Godot nodes carry their
/// state live, so there is nothing to port for it.
/// STILL-OPEN: the carried doll's object id is the owner's (CreateDoll(1, m_pOwner-&gt;GetObjectId(), item)) and its model the asset
/// kfm, here the body nif (<see cref="Ms2Godot.Net.FittingDollLayer.BuildGuideDoll"/>), as for the field's dolls: that
/// is the fitting doll's own gap (the kfm of InitFromItem), shared with the field dolls, not this call.
/// </summary>
public static class CarriedModel
{
    /// <summary>The body node the model hangs on (GetObjectByName("Extra_Point01"), :505).</summary>
    public const string Point = "Extra_Point01";
    /// <summary>The model's scale (m_spGuide2-&gt;vfunc_9(0.5f), :504).</summary>
    public const float Scale = 0.5f;
    const string AttachName = "CubeGuide2_attach";
    static readonly NodePath SkeletonPath = "Model/" + ModelBuilder.SkeletonName;

    /// <summary>The model's transform under <see cref="Point"/>: the body skeleton is in file space (Z-up), so the godot-space
    /// model's Z-up to Y-up turn is undone, then the half scale.</summary>
    public static Transform3D OnPoint => new(new Basis(Vector3.Right, -Mathf.Pi / 2).Inverse().Scaled(new Vector3(Scale, Scale, Scale)), Vector3.Zero);

    /// <summary>The model makers beside the install asset: the object data of an objCode (the doll test), the fitting doll
    /// of an item and a preset item's model, each unparented at the origin in godot space; a missing one builds nothing.</summary>
    public sealed class GuideModels
    {
        public Func<int, Ms2.Formats.World.ObjectData> ObjectData;
        public Func<int, Node3D> FittingDoll;
        public Func<int, Node3D> Preset;
    }

    /// <summary>
    /// Rebuilds the carried model of <paramref name="craft"/> on the body <paramref name="visual"/> (RebuildGuides'
    /// ReleaseGuides, then FUN_1410a9630 when <see cref="CubeCraftState.Craft.CarriesItemModel"/>). True when a model hangs
    /// on the body afterwards.
    /// </summary>
    public static bool Sync(Node3D visual, CubeCraftState.Craft craft, ModelBuilder builder, PackSet packs, Func<int, ItemData> itemData,
        GuideModels models = null)
    {
        if (visual == null || !GodotObject.IsInstanceValid(visual)) return false;
        var skel = visual.GetNodeOrNull<Skeleton3D>(SkeletonPath);
        if (skel == null) return false;
        Release(skel);
        if (craft is not { CarriesItemModel: true } || builder == null || packs == null) return false;
        var data = itemData?.Invoke(craft.Item.ItemId);
        if (data == null) return false;                                  // :478-479
        int bone = skel.FindBone(Point);
        if (bone < 0)
        {
            GD.Print($"carried model: the body has no {Point}");
            return false;
        }
        int itemId = craft.Item.ItemId;
        ModelData md = null;
        var kind = CubeCraftState.ConstructionGuide.ModelOf(craft.Mode, itemId, data, models?.ObjectData);
        var root = kind switch
        {
            CubeCraftState.ConstructionGuide.ModelKind.FittingDoll => models?.FittingDoll?.Invoke(itemId),   // :484-489
            CubeCraftState.ConstructionGuide.ModelKind.Preset when models?.Preset != null => models.Preset(itemId),   // :497-501
            _ => BuildInstall(data, itemId, builder, packs, "CubeGuide2", "carried model", out md),   // :492-496
        };
        if (root == null) return false;
        root.Name = "CubeGuide2";
        var att = new BoneAttachment3D { Name = AttachName, BoneName = Point };
        skel.AddChild(att);
        root.Transform = OnPoint;
        att.AddChild(root);
        WaitForLook(root, craft.Item, data, md);
        return true;
    }

    /// <summary>FUN_1410a9630's last step (:509-519): an item with an uploaded look (FUN_1408b3860) asks for the file when it is
    /// missing (DownloadCubeLook, entity 0) and the guide's vfunc_15 holds the model's look mesh until it is in
    /// (<see cref="CarriedLookWait"/>). Only the install model (CNifCubeGuide) has one: a preset or a doll takes no look.</summary>
    internal static void WaitForLook(Node3D root, Ms2.Net.Packets.CubeItemInfo item, ItemData data, ModelData md,
        Func<string, Texture2D> textures = null)
    {
        if (CubeLooks.KeyOf(item) is not { } look) return;
        string file = CubeLooks.FileName(look);
        if (textures == null && Ms2Godot.Net.ProfileImageService.LookTexture(file) == null) Ms2Godot.Net.ProfileImageService.Looks.Download(look, 0);
        if (md == null || Ms2Godot.World.CubeLookDraw.TargetIn(root, md, data.UccMesh) is not { } mesh) return;
        var wait = new CarriedLookWait { Name = "LookWait" };
        root.AddChild(wait);
        wait.Begin(mesh, file, textures);
    }

    /// <summary>
    /// The cube guide model of an item, as FUN_1410a9630 (:490-501) and the construction guide's FUN_1410a2a60
    /// (cubecraft_1.cpp:665-706) make it: a CNifCubeGuide of the item's install.asset (LoadAsset, cubecraft_3.cpp:146-152),
    /// built in godot space at scale 1; null when the asset is missing or does not load (no guide). A preset item
    /// (CKfmCubeGuide) is the field's preset model (<see cref="GuideModels.Preset"/>); with no maker for it nothing is built, as
    /// before the field is in; <paramref name="what"/> names the caller in the log.
    /// </summary>
    public static Node3D BuildInstall(ItemData data, int itemId, ModelBuilder builder, PackSet packs, string name, string what) =>
        BuildInstall(data, itemId, builder, packs, name, what, out _);

    /// <summary><see cref="BuildInstall(ItemData, int, ModelBuilder, PackSet, string, string)"/> with the model data it was
    /// built of (null when none was built): the guide's UGC look finds its mesh in it.</summary>
    public static Node3D BuildInstall(ItemData data, int itemId, ModelBuilder builder, PackSet packs, string name, string what,
        out ModelData model)
    {
        model = null;
        if (data == null || builder == null || packs == null) return null;
        if (!string.IsNullOrEmpty(data.InstallPreset))
        {
            GD.Print($"{what}: item {itemId} has the preset {data.InstallPreset}, not built");
            return null;
        }
        if (ItemData.ModelPackEntry(data.InstallAsset) is not var (pack, file)) return null;
        string entry = packs.Exists(pack, file.ToLowerInvariant()) ? file.ToLowerInvariant() : packs.FindByFileName(pack, System.IO.Path.GetFileName(file));
        if (entry == null) return null;                                  // LoadAsset fails: no guide
        if (Array.IndexOf(builder.TextureArchives, pack) < 0) builder.TextureArchives = [pack, .. builder.TextureArchives];
        try
        {
            var md = builder.LoadModel(pack, entry);
            var node = builder.Build(md, name);
            model = md;
            return node;
        }
        catch (Exception e) { GD.PushWarning($"{what} {data.InstallAsset}: {e.Message}"); return null; }
    }

    /// <summary>ReleaseGuides' part for m_spGuide2: the carried model leaves the body.</summary>
    static void Release(Skeleton3D skel)
    {
        if (skel.GetNodeOrNull(AttachName) is { } old)
        {
            skel.RemoveChild(old);
            old.QueueFree();
        }
    }

    /// <summary>Whether a carried model hangs on the body.</summary>
    public static bool Carries(Node3D visual) =>
        visual != null && GodotObject.IsInstanceValid(visual) && visual.GetNodeOrNull<Skeleton3D>(SkeletonPath)?.GetNodeOrNull(AttachName) != null;
}
