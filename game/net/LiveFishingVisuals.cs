using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// Visuals for active fishing guides (local and remote PCs, CFishingGuideObject, cubecraft_1.cpp:922-1233): the float,
/// the Catmull-Rom fishing line connecting the equipped fishing rod's "End_Point01" bone
/// (CFishingGuideObject::FUN_1410a5690 @0x1410a5690, cubecraft_1.cpp:1206-1233) to the float, and the local player's
/// fishing tile preview square (Unk_FishLine, fishingmanager.cpp:277-448, FISHING_CURSOR_ENABLED /
/// FISHING_CURSOR_DISABLED). All nodes, materials, meshes, cursor NIFs, bone lookups and per-guide records are cached
/// and reused in-place with zero per-frame heap allocations.
/// </summary>
public sealed class LiveFishingVisuals
{
    static readonly StringName EndPointDummy = "End_Point01";
    const int LineSegments = 12;

    sealed class Visual
    {
        public long GuideId;
        public long OwnerUid;
        public Node3D FloatRoot;
        /// <summary>The float's kfm model (CFishingGuideObject::vfunc_124); null when the owner's grade names none.</summary>
        public Mount FloatModel;
        public int FloatSub;
        /// <summary>How many times the owner's grade was read for the model, and when the next read is due (nowMs).</summary>
        public int FloatTries;
        public long FloatRetryAt;
        public MeshInstance3D LineMesh;
        public ImmediateMesh Immediate;
        public Node3D CachedOwnerVisual;
        public Skeleton3D CachedRodSkeleton;
        public int CachedEndBone = -1;
    }

    readonly Dictionary<long, Visual> visuals = new();
    readonly List<long> scratchDrop = new();
    Node3D parent;
    StandardMaterial3D lineMaterial;
    PackSet floatPacks;

    /// <summary>PC::GetMasteryGrade(1) of a guide's owner (CFishingGuideObject::vfunc_124, cubecraft_1.cpp:972), read once when
    /// the guide's visual is made; 0 names no float model. Set by the session.</summary>
    public Func<long, int> FishingGradeOf;

    // Local player's fishing tile preview square (Unk_FishLine, CNifCubeGuide): loaded once per field, reused in-place.
    Node3D cursorRoot;
    Node3D cursorEnabled;
    Node3D cursorDisabled;
    bool cursorTriedEnabled;
    bool cursorTriedDisabled;
    FishingCursorPose cursorPose;
    int boundEffectHandle;
    RemoteLayer boundEffectRemote;

    public int ActiveVisualCount => visuals.Count;
    public bool CursorActive => cursorPose.Active;
    public bool CursorVisible => cursorRoot != null && GodotObject.IsInstanceValid(cursorRoot) && cursorRoot.Visible;
    public bool CursorEnabled => cursorPose.Enabled;

    /// <summary>Synchronises float, line and local fishing tile preview cursor visuals with zero per-frame allocations.</summary>
    public void Sync(Node3D root, FishingState fishing, long ownCharacterId, Player ownPlayer, RemoteLayer remote,
        ModelBuilder builder, long nowMs, out bool playCursorSound, out bool landed, out System.Numerics.Vector3 landedPos)
    {
        playCursorSound = false;
        landed = false;
        landedPos = default;
        if (root == null || !GodotObject.IsInstanceValid(root)) { Clear(); return; }
        if (parent != root) { Clear(); parent = root; }

        SyncCursor(fishing, builder, nowMs, out playCursorSound, out landed, out landedPos);

        var guides = fishing.Guides;
        var guideValues = fishing.GuideValues;
        if (visuals.Count > 0)
        {
            scratchDrop.Clear();
            foreach (var id in visuals.Keys)
                if (!guides.ContainsKey(id)) scratchDrop.Add(id);
            for (int i = 0; i < scratchDrop.Count; i++)
                RemoveVisual(scratchDrop[i]);
            scratchDrop.Clear();
        }
        if (guides.Count == 0) return;

        EnsureSharedResources();
        foreach (var g in guideValues)
        {
            if (!visuals.TryGetValue(g.GuideId, out var vis))
                vis = CreateVisual(g);
            EnsureFloat(vis, builder, nowMs);

            var floatWorld = FieldBuilder.ToGodotPoint(new Vec3(g.Position.X, g.Position.Y, g.Position.Z));
            if (vis.FloatModel == null) EnsureFloat(vis, builder, nowMs);
            vis.FloatRoot.GlobalPosition = floatWorld;
            if (vis.FloatModel != null && (g.Direction.X != 0f || g.Direction.Y != 0f))
                vis.FloatRoot.Rotation = new Vector3(0f, Mathf.Atan2(g.Direction.X, -g.Direction.Y), 0f);

            bool isOwn = g.OwnerUid == ownCharacterId;
            int pcSub;
            Vector3 rodTip;
            bool hasOwner = false;
            if (isOwn && ownPlayer != null && GodotObject.IsInstanceValid(ownPlayer))
            {
                pcSub = ownPlayer.FishingSub;
                rodTip = RodTipOf(vis, ownPlayer.Visual, ownPlayer.GlobalPosition);
                hasOwner = true;
            }
            else if (!isOwn && remote != null && remote.TryFishingPc(g.OwnerUid, out var remoteRoot, out var remoteVisual, out int rSub))
            {
                pcSub = rSub;
                rodTip = RodTipOf(vis, remoteVisual, remoteRoot.GlobalPosition);
                hasOwner = true;
            }
            else
            {
                pcSub = FishingState.SubIdle;
                rodTip = floatWorld;
            }

            bool showFloat = FishingFloatModel.Shown(g.Visible, hasOwner, pcSub);
            vis.FloatRoot.Visible = showFloat;
            if (vis.FloatModel != null && vis.FloatSub != g.SubState)
            {
                vis.FloatSub = g.SubState;
                vis.FloatModel.PlaySequence(FishingFloatModel.SequenceOf(g.SubState));
            }

            var im = vis.Immediate;
            im.ClearSurfaces();
            if (hasOwner && showFloat)
            {
                var rodMs2 = new System.Numerics.Vector3(rodTip.X, -rodTip.Z, rodTip.Y);
                var floatMs2 = FloatTipOf(vis, g.Position);
                if (FishingState.BuildLineControlPoints(pcSub, rodMs2, floatMs2, out var p0, out var p1, out var p2, out var p3))
                {
                    im.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
                    for (int s = 0; s <= LineSegments; s++)
                    {
                        float t = s / (float)LineSegments;
                        var pt = FishingState.EvaluateLinePoint(p0, p1, p2, p3, t);
                        im.SurfaceAddVertex(new Vector3(pt.X, pt.Z, -pt.Y));
                    }
                    im.SurfaceEnd();
                    vis.LineMesh.Visible = true;
                }
                else
                {
                    vis.LineMesh.Visible = false;
                }
            }
            else
            {
                vis.LineMesh.Visible = false;
            }
        }
    }

    void SyncCursor(FishingState fishing, ModelBuilder builder, long nowMs,
        out bool playCursorSound, out bool landed, out System.Numerics.Vector3 landedPos)
    {
        var change = cursorPose.Step(fishing.FloatPosition, fishing, nowMs, out playCursorSound, out landed, out landedPos);
        if (change == FishingCursorPose.Change.None) return;

        if (!cursorPose.Active)
        {
            if (cursorRoot != null && GodotObject.IsInstanceValid(cursorRoot)) cursorRoot.Visible = false;
            StopBoundEffect();
            return;
        }

        if (cursorRoot == null || !GodotObject.IsInstanceValid(cursorRoot))
        {
            cursorRoot = new Node3D { Name = "FishingCursorGuide", Visible = false };
            parent.AddChild(cursorRoot);
            cursorEnabled = null;
            cursorDisabled = null;
            cursorTriedEnabled = false;
            cursorTriedDisabled = false;
        }

        if ((change & FishingCursorPose.Change.Model) != 0)
        {
            var want = EnsureCursorModel(builder, cursorPose.Enabled);
            if (cursorEnabled != null && GodotObject.IsInstanceValid(cursorEnabled)) cursorEnabled.Visible = cursorPose.Enabled;
            if (cursorDisabled != null && GodotObject.IsInstanceValid(cursorDisabled)) cursorDisabled.Visible = !cursorPose.Enabled;
            if (want != null && GodotObject.IsInstanceValid(want)) want.Visible = true;
        }

        if ((change & FishingCursorPose.Change.Move) != 0)
            cursorRoot.Position = FieldBuilder.ToGodotPoint(new Vec3(cursorPose.At.X, cursorPose.At.Y, cursorPose.At.Z));

        if ((change & FishingCursorPose.Change.Shown) != 0)
            cursorRoot.Visible = true;
    }

    Node3D EnsureCursorModel(ModelBuilder builder, bool enabled)
    {
        if (enabled)
        {
            if (cursorTriedEnabled) return cursorEnabled;
            cursorTriedEnabled = true;
            cursorEnabled = LoadCursorNif(builder, FishingCursorPose.EnabledKey, "FishingCursorEnabled");
            return cursorEnabled;
        }
        if (cursorTriedDisabled) return cursorDisabled;
        cursorTriedDisabled = true;
        cursorDisabled = LoadCursorNif(builder, FishingCursorPose.DisabledKey, "FishingCursorDisabled");
        return cursorDisabled;
    }

    Node3D LoadCursorNif(ModelBuilder builder, string resourceKey, string nodeName)
    {
        if (builder == null || cursorRoot == null || !GodotObject.IsInstanceValid(cursorRoot)) return null;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            string path = GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource(resourceKey);
            string entry = CubeGuide.EffectEntry(path);
            if (entry == null) { GD.PushWarning($"fishing cursor: {resourceKey} path '{path}'"); return null; }
            if (Array.IndexOf(builder.TextureArchives, CubeGuide.Archive) < 0)
                builder.TextureArchives = [.. builder.TextureArchives, CubeGuide.Archive];
            var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, CubeGuide.Archive, entry));
            // Unk_FishLine::CreateGuide (fishingmanager.cpp:277-293) attaches CNifCubeGuide without vfunc_8(0.5f) alpha
            var fx = new EffectInstance(scene, builder, 1e7f, 1) { FileSpace = Transform3D.Identity, Name = nodeName, Visible = false };
            cursorRoot.AddChild(fx);
            return fx;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"fishing cursor {resourceKey}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Replaces the active size-class bound effect handle (Unk_FishLine::FUN_140cd8740, fishingmanager.cpp:394-398).</summary>
    public void SetBoundEffect(RemoteLayer remote, int handle)
    {
        StopBoundEffect();
        boundEffectRemote = handle != 0 ? remote : null;
        boundEffectHandle = handle;
    }

    /// <summary>Stops any active bound effect (Unk_FishLine::Destroy @0x140cd8080, fishingmanager.cpp:299-303).</summary>
    public void StopBoundEffect()
    {
        if (boundEffectHandle != 0 && boundEffectRemote != null && GodotObject.IsInstanceValid(boundEffectRemote))
            boundEffectRemote.StopKeptEffect(boundEffectHandle);
        boundEffectHandle = 0;
        boundEffectRemote = null;
    }

    /// <summary>Reads the world position of "End_Point01" on the PC's equipped kfm fishing rod (CFishingGuideObject::FUN_1410a5690,
    /// cubecraft_1.cpp:1220), caching the skeleton and bone index for zero per-frame allocations.</summary>
    static Vector3 RodTipOf(Visual vis, Node3D ownerVisual, Vector3 ownerFallbackPos)
    {
        if (vis.CachedOwnerVisual != ownerVisual
            || vis.CachedRodSkeleton == null
            || !GodotObject.IsInstanceValid(vis.CachedRodSkeleton)
            || !vis.CachedRodSkeleton.IsInsideTree()
            || vis.CachedEndBone < 0)
        {
            vis.CachedOwnerVisual = ownerVisual;
            vis.CachedRodSkeleton = null;
            vis.CachedEndBone = -1;
            if (ownerVisual != null && EquipApplier.KfmWeaponBone(ownerVisual, EquipSlot.RH, EndPointDummy, out var skel, out int bone))
            {
                vis.CachedRodSkeleton = skel;
                vis.CachedEndBone = bone;
            }
        }
        if (vis.CachedRodSkeleton != null && vis.CachedEndBone >= 0)
            return vis.CachedRodSkeleton.GlobalTransform * vis.CachedRodSkeleton.GetBoneGlobalPose(vis.CachedEndBone).Origin;
        return ownerFallbackPos + new Vector3(0f, 120f, 0f);
    }

    void EnsureSharedResources()
    {
        lineMaterial ??= new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.96f, 1f, 0.9f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    }

    Visual CreateVisual(FishingState.GuideEntry g)
    {
        var floatRoot = new Node3D { Name = $"FishingGuide_{g.GuideId}" };
        var im = new ImmediateMesh();
        var lineMesh = new MeshInstance3D { Name = $"FishingLine_{g.GuideId}", Mesh = im, MaterialOverride = lineMaterial };
        parent.AddChild(floatRoot);
        parent.AddChild(lineMesh);
        var vis = new Visual { GuideId = g.GuideId, OwnerUid = g.OwnerUid, FloatRoot = floatRoot, LineMesh = lineMesh, Immediate = im };
        visuals[g.GuideId] = vis;
        return vis;
    }

    /// <summary>The client makes the float's model when the guide object is made, from the owner's grade then. A remote owner's
    /// mastery block can arrive after its guide, so a guide with no model reads the grade again every <see cref="RetryMs"/>, at
    /// most <see cref="MaxTries"/> times, then keeps none.</summary>
    void EnsureFloat(Visual vis, ModelBuilder builder, long nowMs)
    {
        if (vis.FloatTries >= MaxTries || nowMs < vis.FloatRetryAt) return;
        vis.FloatTries++;
        vis.FloatRetryAt = nowMs + RetryMs;
        var model = LoadFloat(vis.OwnerUid, builder);
        if (model == null) return;
        vis.FloatModel = model;
        vis.FloatSub = FishingState.FloatIdle;
        vis.FloatRoot.AddChild(model.Visual);
    }

    const int MaxTries = 20, RetryMs = 500;

    /// <summary>CFishingGuideObject::vfunc_124 (@0x1410a4480, cubecraft_1.cpp:966-993): the float's kfm by the owner's fishing
    /// grade (<see cref="FishingFloatModel.NameOf"/>); null when it names none or the model does not load.</summary>
    Mount LoadFloat(long ownerUid, ModelBuilder builder)
    {
        string name = FishingFloatModel.NameOf(FishingGradeOf?.Invoke(ownerUid) ?? 0);
        if (name == null || builder == null) return null;
        try
        {
            floatPacks ??= PackSet.Shared(Settings.DataDir);
            // the model's archive is already in the builder's texture archives: LoadKfm then leaves the list alone
            if (Array.IndexOf(builder.TextureArchives, FloatArchive) < 0)
                builder.TextureArchives = [.. builder.TextureArchives, FloatArchive];
            var m = Mount.LoadKfm(floatPacks, builder, name, 1f);
            m.PlaySequence(FishingFloatModel.SequenceOf(FishingState.FloatIdle));
            return m;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"fishing float {name}: {ex.Message}");
            return null;
        }
    }

    const string FloatArchive = "Resource/Model/Effect";

    /// <summary>The float's "End_Point01" in the client's space (FUN_1410a5690, cubecraft_1.cpp:1218); the guide's position when
    /// the model has no such dummy or none loaded.</summary>
    static System.Numerics.Vector3 FloatTipOf(Visual vis, System.Numerics.Vector3 fallback)
    {
        if (vis.FloatModel is not { Skeleton: { } sk } m || !GodotObject.IsInstanceValid(sk) || !sk.IsInsideTree()) return fallback;
        int bone = m.Bone(FishingFloatModel.EndPoint);
        if (bone < 0) return fallback;
        var w = sk.GlobalTransform * sk.GetBoneGlobalPose(bone).Origin;
        return new System.Numerics.Vector3(w.X, -w.Z, w.Y);
    }

    void RemoveVisual(long guideId)
    {
        if (!visuals.Remove(guideId, out var vis)) return;
        FreeVisual(vis);
    }

    /// <summary>The nodes queued free; the line's ImmediateMesh detached and disposed now, not left to the finalizer.</summary>
    static void FreeVisual(Visual vis)
    {
        if (vis.FloatRoot != null && GodotObject.IsInstanceValid(vis.FloatRoot)) vis.FloatRoot.QueueFree();
        vis.FloatModel = null;
        if (vis.LineMesh != null && GodotObject.IsInstanceValid(vis.LineMesh)) { vis.LineMesh.Mesh = null; vis.LineMesh.QueueFree(); }
        vis.Immediate?.Dispose();
        vis.Immediate = null;
        vis.CachedOwnerVisual = null;
        vis.CachedRodSkeleton = null;
        vis.CachedEndBone = -1;
    }

    /// <summary>Removes all float guides, lines, preview cursor and bound effect (field change, relogin, disconnect).</summary>
    public void Clear()
    {
        StopBoundEffect();
        if (cursorRoot != null && GodotObject.IsInstanceValid(cursorRoot)) cursorRoot.QueueFree();
        cursorRoot = null;
        cursorEnabled = null;
        cursorDisabled = null;
        cursorTriedEnabled = false;
        cursorTriedDisabled = false;
        cursorPose = default;
        foreach (var vis in visuals.Values) FreeVisual(vis);
        visuals.Clear();
        parent = null;
    }
}
