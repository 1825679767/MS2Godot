using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The construction guides' models, the own one and other players' alike (CConstructionGuideObject, cubecraft_1.cpp): FUN_1410a1ee0
/// gives every guide the model <see cref="CubeCraftState.ConstructionGuide.ModelKfm"/> (:546-548) whatever its owner, vfunc_11
/// plays <see cref="CubeCraftState.ConstructionGuide.IdleSequence"/> once it is in and hangs the "Lift Node" 100 under its
/// scene root (:806-821), and each update FUN_1410a2440 puts the craft item's model on the lift node at half scale (:599-615)
/// and FUN_1410a3190 turns the lift node (<see cref="CubeCraftState.GuideLiftYaw"/>, :717-760). The actor stands at the
/// guide's point and rotation z, which the own steering or the sync records move.
/// The lift effect (CommonResource <see cref="CubeCraftState.ConstructionGuide.LiftEffectKey"/>) plays where the model comes in
/// (vfunc_11 inserts it on the guide, :801-805) and on the owner when its guide goes while the owner stays (vfunc_128,
/// :774-783). An entry whose actor went with its field is made again in the next one; a guide whose model did not load
/// is not tried again (<see cref="CubeCraftState.ConstructionGuide.LoadModel{T}"/>). A frame where nothing moved sets nothing.
/// A preset item's model is its preset entity's mesh, or its actor for an actor preset (CKfmCubeGuide, FUN_1410a2a60 :680-692).
/// The local guide's centerMark (<see cref="CubeCraftState.ConstructionGuide.CenterMarkKey"/>, loaded by the ctor, :507-508)
/// hangs on its lift node once the guide is in (:618-623) and each frame drops to the ground a down ray finds from 200 below
/// the guide (:625-635); another player's guide has none.
/// A designed item's UGC look (FUN_1410a2a60 :697-705) is asked for when its file is missing (DownloadCubeLook with entity 0)
/// and, while CNifCubeGuide's pendingTexture holds (vfunc_15, the update at cubecraft_3.cpp:142), looked for each frame until
/// FUN_1410b0680 (:247-266) puts it on the cubeTextureName mesh (<see cref="CubeLookDraw"/>).
/// STILL-OPEN: the guide doll is the client's one shared type-1 fitting doll pc (GetOrCreateDoll object id 0xf,
/// fittingdollslot_1.cpp:160-196); here each guide builds its own. The guide's god mode info.
/// </summary>
public sealed class ConstructionGuideActors
{
    sealed class Entry
    {
        public CubeCraftState.ConstructionGuide Guide;
        public int OwnerObjectId;
        public FieldNpcs.TriggerActor Actor;
        public Node3D Lift, Item, Mark;
        public float MarkZ = float.NaN;
        public int ItemId;
        // the item's UGC look (CubeLooks.KeyOf), its file name and the install model's look mesh while pendingTexture holds
        public string LookKey, LookName;
        public MeshInstance3D LookMesh;
        public float LiftYaw = float.NaN;
        public System.Numerics.Vector3 At = new(float.NaN);
        public float Yaw = float.NaN;
        public bool Seen;
    }

    static readonly NodePath BodyPath = "Body";
    /// <summary>RayCastFixedDirection's default groups 0x389, reused each frame.</summary>
    readonly RayQuery markRay = RayQuery.CastRay(Movement.MoveConfig.DownRayGroups);
    readonly List<Entry> entries = new();
    FieldContents contents;

    /// <summary>The guide's actor root (FUN_141b6efc0 of the guide doll pc, the camera target of mypc.cpp:3812), null while
    /// its model is not in.</summary>
    public Node3D RootOf(CubeCraftState.ConstructionGuide g)
    {
        for (int i = 0; i < entries.Count; i++)
            if (ReferenceEquals(entries[i].Guide, g)) return GodotObject.IsInstanceValid(entries[i].Actor.Root) ? entries[i].Actor.Root : null;
        return null;
    }

    /// <summary>The field's actor spawner, looked up only while a guide is out.</summary>
    public Func<FieldContents> Contents;
    public Func<ModelBuilder> Builder;
    public Func<PackSet> Packs;
    public Func<int, ItemData> ItemData;
    /// <summary>A preset item's guide model (CKfmCubeGuide, <see cref="FieldCubes.PresetGuideModel"/>); null when the field has none.</summary>
    public Func<int, Node3D> PresetModel;
    /// <summary>The object data of an install objCode (the fitting doll check, FUN_1407072e0).</summary>
    public Func<int, ObjectData> ObjectData;
    /// <summary>A fitting doll item's guide doll (CFittingDollCubeGuide, <see cref="FittingDollLayer.BuildGuideDoll"/>); null
    /// when it cannot be built.</summary>
    public Func<int, Node3D> FittingDollModel;
    /// <summary>The field's cube map for an attachable item's lift turn; null leaves the snap.</summary>
    public Func<CubeCellMap> Cubes;
    /// <summary>The CommonResource centerMark path (the local guide's ground mark), "" without one.</summary>
    public Func<string> CenterMarkPath;
    /// <summary>The lift effect at a guide whose model came in (godot point, yaw radians).</summary>
    public Action<Vector3, float> LiftEffectAt;
    /// <summary>The lift effect on the owner of a guide that went (the owner's object id).</summary>
    public Action<int> LiftEffectOn;

    /// <summary>How many guides have an actor (tests, the live log).</summary>
    public int Count => entries.Count;

    /// <summary>The first guide owned by another object than <paramref name="self"/> (the live check): its map point, its
    /// item, whether that item's model hangs on the lift node and the model's sequence.</summary>
    public bool Other(int self, out System.Numerics.Vector3 at, out int itemId, out bool itemModel, out string sequence)
    {
        foreach (var e in entries)
        {
            if (e.OwnerObjectId == self || !GodotObject.IsInstanceValid(e.Actor.Root)) continue;
            at = e.Guide.Position;
            itemId = e.ItemId;
            itemModel = e.Item != null && GodotObject.IsInstanceValid(e.Item) && e.Item.GetParent() == e.Lift;
            sequence = e.Actor.Sequence;
            return true;
        }
        at = default;
        itemId = 0;
        itemModel = false;
        sequence = null;
        return false;
    }

    /// <summary>The start of a frame: every guide is unseen until <see cref="Show"/> takes it.</summary>
    public void Begin()
    {
        for (int i = 0; i < entries.Count; i++) entries[i].Seen = false;
    }

    /// <summary>A craft state's guide this frame (owned by <paramref name="ownerObjectId"/>); its item copy is already up to date
    /// (<see cref="CubeCraftState.UpdateGuideItem"/>).</summary>
    public void Show(CubeCraftState cube, int ownerObjectId)
    {
        var g = cube?.Guide;
        if (g == null) return;
        Entry e = null;
        for (int i = 0; i < entries.Count; i++)
            if (ReferenceEquals(entries[i].Guide, g)) { e = entries[i]; break; }
        if (e != null && !GodotObject.IsInstanceValid(e.Actor.Root)) { entries.Remove(e); e = null; }   // the field went with it
        if (e == null)
        {
            if (g.ModelLoadFailed) return;   // its kfm is not in the packs: not tried again each frame
            e = Spawn(g, ownerObjectId);
            if (e == null) return;
            entries.Add(e);
        }
        e.Seen = true;
        e.OwnerObjectId = ownerObjectId;
        if (g.Position != e.At || g.Direction.Z != e.Yaw)
        {
            e.At = g.Position;
            e.Yaw = g.Direction.Z;
            e.Actor.Pose(new Vec3(g.Position.X, g.Position.Y, g.Position.Z), g.Direction.Z);
        }
        int item = g.ShowsItemModel ? g.Item.ItemId : 0;
        var data = item != 0 || g.Item.ItemId != 0 ? ItemData?.Invoke(g.Item.ItemId) : null;
        string look = item != 0 ? CubeLooks.KeyOf(g.Item) : null;
        if (item != e.ItemId || look != e.LookKey) SetItem(e, item, look, data, cube.Current?.Mode ?? -1);
        if (e.LookMesh != null) PollLook(e);
        float lift = cube.GuideLiftYaw(data, Cubes?.Invoke());
        if (lift != e.LiftYaw)
        {
            e.LiftYaw = lift;
            e.Lift.Basis = new Basis(Vector3.Up, Mathf.DegToRad(lift));
        }
        if (cube.Owner?.IsLocal == true) DropCenterMark(e);
    }

    /// <summary>
    /// FUN_1410a2440's m_bLocal part (cubecraft_1.cpp:618-635): the centerMark on the lift node, then RayCastFixedDirection
    /// from vfunc_18 - 200 z straight down (length 0, unlimited; groups 0x389); a hit sets its translate to
    /// (0, 0, -(dist + 100)), no hit keeps the last one.
    /// </summary>
    void DropCenterMark(Entry e)
    {
        if (e.Mark == null)
        {
            e.Mark = BuildCenterMark();
            if (e.Mark == null) return;
            e.Lift.AddChild(e.Mark);
            if (LiveSession.LiveCheck) GD.Print($"live: construction guide {e.Guide.Id} centerMark on the lift node");
        }
        if (!GodotObject.IsInstanceValid(e.Mark) || e.Actor.Root.GetWorld3D() is not { } world) return;
        var from = e.Actor.Root.GlobalPosition + Vector3.Down * CubeCraftState.ConstructionGuide.CenterMarkRayDrop;
        if (markRay.Nearest(world.DirectSpaceState, from, from + Vector3.Down * Movement.MoveConfig.UnlimitedRay, default,
                Movement.MoveConfig.DownRayGroups) is not { } hit) return;
        float z = CubeCraftState.ConstructionGuide.CenterMarkZ(from.Y - hit.Position.Y);
        if (z == e.MarkZ) return;
        e.MarkZ = z;
        e.Mark.Position = FieldBuilder.ToGodotPoint(new Vec3(0, 0, z));
    }

    /// <summary>The ctor's CNifLoadingService::Load(m_strGuideModel, 0, 5): the centerMark nif, null when it is not in the packs.</summary>
    Node3D BuildCenterMark()
    {
        string path = CenterMarkPath?.Invoke();
        if (string.IsNullOrEmpty(path) || Ms2.Ui.Items.ItemData.ModelPackEntry(path) is not var (pack, file)) return null;
        var builder = Builder?.Invoke();
        var packs = Packs?.Invoke();
        string entry = file.ToLowerInvariant();
        if (builder == null || packs == null || !packs.Exists(pack, entry)) return null;
        if (Array.IndexOf(builder.TextureArchives, pack) < 0) builder.TextureArchives = [pack, .. builder.TextureArchives];
        try { return builder.Build(builder.LoadModel(pack, entry), "CenterMark"); }
        catch (Exception ex) { GD.PushWarning($"construction guide centerMark {path}: {ex.Message}"); return null; }
    }

    /// <summary>The end of a frame: the guides not shown go (vfunc_14's FUN_1410a29c0 and the object's removal); one whose
    /// field is still here plays the lift effect on its owner.</summary>
    public void End()
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Seen) continue;
            entries.RemoveAt(i);
            if (!GodotObject.IsInstanceValid(e.Actor.Root)) continue;
            e.Actor.Root.QueueFree();
            LiftEffectOn?.Invoke(e.OwnerObjectId);
            if (LiveSession.LiveCheck) GD.Print($"live: construction guide {e.Guide.Id} of {e.OwnerObjectId} gone");
        }
    }

    /// <summary>Every actor goes with no effect (a new game scene, LiveSession.TakeEntry).</summary>
    public void Clear()
    {
        foreach (var e in entries)
            if (GodotObject.IsInstanceValid(e.Actor.Root)) e.Actor.Root.QueueFree();
        entries.Clear();
    }

    /// <summary>FUN_1410a1ee0's model and vfunc_11: the kfm actor at the guide, its idle, its lift node and the lift effect.</summary>
    Entry Spawn(CubeCraftState.ConstructionGuide g, int ownerObjectId)
    {
        if (contents == null || !GodotObject.IsInstanceValid(contents)) contents = Contents?.Invoke();
        if (contents?.Actors is not { } spawner || contents.ActorParent is not { } parent || !GodotObject.IsInstanceValid(parent)) return null;
        string name = "ConstructionGuide_" + g.Id.ToString(CultureInfo.InvariantCulture);
        var raw = new XEntity { Id = name, ModelName = "MS2InteractActor", Name = name };
        raw.Props["KfmAsset"] = "urn:gamebryo-animation:" + CubeCraftState.ConstructionGuide.ModelKfm;
        raw.Props["InitialSequence"] = CubeCraftState.ConstructionGuide.IdleSequence;
        raw.Props["Position"] = string.Create(CultureInfo.InvariantCulture, $"{g.Position.X:R}, {g.Position.Y:R}, {g.Position.Z:R}");
        raw.Props["Rotation"] = string.Create(CultureInfo.InvariantCulture, $"0, 0, {g.Direction.Z:R}");
        var actor = g.LoadModel(() => spawner.PlaceSpawned(parent, new FieldEntity { Raw = raw }, CubeCraftState.ConstructionGuide.ModelKfm));
        if (actor == null)
        {
            GD.PushWarning($"construction guide: no {CubeCraftState.ConstructionGuide.ModelKfm}.kfm");
            return null;
        }
        // "Lift Node" under the model's scene root at (0, 0, -100): under the body, which carries the guide's turn and scale
        var body = actor.Root.GetNodeOrNull<Node3D>(BodyPath) ?? actor.Root;
        var lift = new Node3D { Name = CubeCraftState.ConstructionGuide.LiftNodeName, Position = FieldBuilder.ToGodotPoint(new Vec3(0, 0, CubeCraftState.ConstructionGuide.LiftNodeZ)) };
        body.AddChild(lift);
        var e = new Entry { Guide = g, OwnerObjectId = ownerObjectId, Actor = actor, Lift = lift, Yaw = g.Direction.Z, At = g.Position };
        LiftEffectAt?.Invoke(actor.Root.GlobalPosition, Mathf.DegToRad(g.Direction.Z));
        if (LiveSession.LiveCheck) GD.Print($"live: construction guide {g.Id} of {ownerObjectId} model {CubeCraftState.ConstructionGuide.ModelKfm} at {g.Position} plays {actor.Sequence}");
        return e;
    }

    /// <summary>FUN_1410a29c0 then FUN_1410a2a60 with vfunc_9(0.5f) and vfunc_10(lift node): the old item model goes, the new
    /// one (none for 0) hangs on the lift node at half scale (<see cref="CubeCraftState.ConstructionGuide.ModelOf"/>): a fitting
    /// doll item's doll while the owner's craft is in mode 0 or 2 (CFittingDollCubeGuide), the preset's (CKfmCubeGuide) for an
    /// item with one, else the install asset's (CNifCubeGuide).</summary>
    void SetItem(Entry e, int itemId, string look, ItemData data, int craftMode)
    {
        if (e.Item != null && GodotObject.IsInstanceValid(e.Item)) e.Item.QueueFree();
        e.Item = null;
        e.ItemId = itemId;
        e.LookKey = look;
        e.LookName = look != null ? CubeLooks.FileName(look) : null;
        e.LookMesh = null;
        if (itemId == 0) return;
        // :697-705: the look's file is asked for before the model takes the item (DownloadCubeLook, entity 0)
        if (look != null && ProfileImageService.LookTexture(e.LookName) == null) ProfileImageService.Looks.Download(look, 0);
        ModelData md = null;
        var kind = CubeCraftState.ConstructionGuide.ModelOf(craftMode, itemId, data, ObjectData);
        var model = kind switch
        {
            CubeCraftState.ConstructionGuide.ModelKind.FittingDoll => FittingDollModel?.Invoke(itemId),
            CubeCraftState.ConstructionGuide.ModelKind.Preset => PresetModel?.Invoke(itemId),
            _ => Look.CarriedModel.BuildInstall(data, itemId, Builder?.Invoke(), Packs?.Invoke(), "GuideItem", "construction guide", out md),
        };
        // CNifCubeGuide::vfunc_15: pendingTexture until FUN_1410b0680 finds the look mesh's texture
        if (look != null && md != null && model != null) e.LookMesh = CubeLookDraw.TargetIn(model, md, data.UccMesh);
        if (model != null)
        {
            float s = CubeCraftState.ConstructionGuide.ItemScale;
            model.Scale = new Vector3(s, s, s);
            e.Lift.AddChild(model);
            e.Item = model;
        }
        if (LiveSession.LiveCheck) GD.Print($"live: construction guide {e.Guide.Id} item {itemId} model {(model != null ? "on the lift node" : "not built")} ({kind})"
            + (look != null ? $" look {(e.LookMesh != null ? "pending" : "has no look mesh")}" : ""));
        if (e.LookMesh != null) PollLook(e);
    }

    /// <summary>CNifCubeGuide's update while pendingTexture (cubecraft_3.cpp:142) calls FUN_1410b0680 (:247-266): the look's
    /// texture on the mesh once it is in (a cache lookup, nothing made until then), which ends the wait.</summary>
    static void PollLook(Entry e)
    {
        if (!GodotObject.IsInstanceValid(e.LookMesh)) { e.LookMesh = null; return; }
        var tex = ProfileImageService.LookTexture(e.LookName);
        if (tex == null) return;
        CubeLookDraw.Apply(e.LookMesh, tex);
        e.LookMesh = null;
        if (LiveSession.LiveCheck) GD.Print($"live: construction guide {e.Guide.Id} look on");
    }
}
