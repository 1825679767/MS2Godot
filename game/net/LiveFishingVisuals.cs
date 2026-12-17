using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// Visuals for active fishing guides (local and remote PCs, CFishingGuideObject, cubecraft_1.cpp:922-1233): the float,
/// and the Catmull-Rom fishing line connecting the equipped fishing rod's "End_Point01" bone
/// (CFishingGuideObject::FUN_1410a5690 @0x1410a5690, cubecraft_1.cpp:1206-1233) to the float.
/// All nodes, materials, meshes, bone lookups and per-guide records are cached and reused in-place with zero per-frame
/// heap allocations.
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
        public MeshInstance3D FloatMesh;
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
    StandardMaterial3D floatMaterial;
    SphereMesh sharedFloatSphere;

    public int ActiveVisualCount => visuals.Count;

    /// <summary>Synchronises float and line visuals for every active guide (local and remote) with zero per-frame allocations.</summary>
    public void Sync(Node3D root, FishingState fishing, long ownCharacterId, Player ownPlayer, RemoteLayer remote)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) { Clear(); return; }
        if (parent != root) { Clear(); parent = root; }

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

            var floatWorld = FieldBuilder.ToGodotPoint(new Vec3(g.Position.X, g.Position.Y, g.Position.Z));
            vis.FloatRoot.GlobalPosition = floatWorld;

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

            bool showFloat = g.Visible || (hasOwner && pcSub != FishingState.SubStart);
            vis.FloatRoot.Visible = showFloat;

            var im = vis.Immediate;
            im.ClearSurfaces();
            if (hasOwner && showFloat)
            {
                var rodMs2 = new System.Numerics.Vector3(rodTip.X, -rodTip.Z, rodTip.Y);
                var floatMs2 = g.Position;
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
        floatMaterial ??= new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.25f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        sharedFloatSphere ??= new SphereMesh { Radius = 12f, Height = 24f, RadialSegments = 8, Rings = 4 };
    }

    Visual CreateVisual(FishingState.GuideEntry g)
    {
        var floatRoot = new Node3D { Name = $"FishingGuide_{g.GuideId}" };
        var floatMesh = new MeshInstance3D { Name = "Float", Mesh = sharedFloatSphere, MaterialOverride = floatMaterial };
        floatRoot.AddChild(floatMesh);
        var im = new ImmediateMesh();
        var lineMesh = new MeshInstance3D { Name = $"FishingLine_{g.GuideId}", Mesh = im, MaterialOverride = lineMaterial };
        parent.AddChild(floatRoot);
        parent.AddChild(lineMesh);
        var vis = new Visual { GuideId = g.GuideId, OwnerUid = g.OwnerUid, FloatRoot = floatRoot, FloatMesh = floatMesh, LineMesh = lineMesh, Immediate = im };
        visuals[g.GuideId] = vis;
        return vis;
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
        if (vis.LineMesh != null && GodotObject.IsInstanceValid(vis.LineMesh)) { vis.LineMesh.Mesh = null; vis.LineMesh.QueueFree(); }
        vis.Immediate?.Dispose();
        vis.Immediate = null;
        vis.CachedOwnerVisual = null;
        vis.CachedRodSkeleton = null;
        vis.CachedEndBone = -1;
    }

    /// <summary>Removes all float guides and lines (field change, relogin, disconnect).</summary>
    public void Clear()
    {
        foreach (var vis in visuals.Values) FreeVisual(vis);
        visuals.Clear();
        parent = null;
    }
}
