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
/// the fishing line (effect A, FISHING_LINE_EFFECT's ribbon, <see cref="RibbonEffect"/>) along the control points from the equipped
/// fishing rod's "End_Point01" bone to the float's (CFishingGuideObject::FUN_1410a5690 @0x1410a5690, cubecraft_1.cpp:1206-1233),
/// and the local player's
/// fishing tile preview square (Unk_FishLine, fishingmanager.cpp:277-448, FISHING_CURSOR_ENABLED /
/// FISHING_CURSOR_DISABLED). All nodes, materials, meshes, cursor NIFs, bone lookups and per-guide records are cached
/// and reused in-place with zero per-frame heap allocations.
/// </summary>
public sealed class LiveFishingVisuals
{
    static readonly StringName EndPointDummy = "End_Point01";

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
        /// <summary>The line's effect A on the guide (FISHING_LINE_EFFECT) and the control points it reads each update
        /// (CFishingGuideObject::m_line); the layer that holds the effect, the next try and the tries so far.</summary>
        public int LineHandle;
        public RibbonPoints Line = new();
        public RemoteLayer LineRemote;
        public int LineTries;
        public long LineRetryAt;
        public Node3D CachedOwnerVisual;
        public Skeleton3D CachedRodSkeleton;
        public int CachedEndBone = -1;
    }

    readonly Dictionary<long, Visual> visuals = new();
    readonly List<long> scratchDrop = new();
    Node3D parent;
    PackSet floatPacks;

    /// <summary>PC::GetMasteryGrade(1) of a guide's owner (CFishingGuideObject::vfunc_124, cubecraft_1.cpp:972), read once when
    /// the guide's visual is made; 0 names no float model. Set by the session.</summary>
    public Func<long, int> FishingGradeOf;
    /// <summary>A CommonResource value by its commonResource.xml key (the float model names, FISHING_FLOAT_ASSET_*); set by the live session.</summary>
    public Func<string, string> CommonResource;

    /// <summary>The effect file of the line, FISHING_LINE_EFFECT (the common resource's m_strFishEffectA, requested once per guide
    /// object in CFishingGuideObject::vfunc_11 @0x1410a4a20, cubecraft_1.cpp:1034-1056); null makes no line. Set by the session.</summary>
    public string LineEffect;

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

        foreach (var g in guideValues)
        {
            if (!visuals.TryGetValue(g.GuideId, out var vis))
                vis = CreateVisual(g);
            EnsureFloat(vis, builder, nowMs);

            var floatWorld = FieldBuilder.ToGodotPoint(new Vec3(g.Position.X, g.Position.Y, g.Position.Z));
            vis.FloatRoot.GlobalPosition = floatWorld;
            if (vis.FloatModel != null && (g.Direction.X != 0f || g.Direction.Y != 0f))
                vis.FloatRoot.Rotation = new Vector3(0f, Mathf.Atan2(g.Direction.X, -g.Direction.Y), 0f);

            bool isOwn = g.OwnerUid == ownCharacterId;
            int pcSub;
            Vector3 rodTip;
            bool hasOwner = false, ownerHidden = false;
            if (isOwn && ownPlayer != null && GodotObject.IsInstanceValid(ownPlayer))
            {
                pcSub = ownPlayer.FishingSub;
                rodTip = RodTipOf(vis, ownPlayer.Visual, ownPlayer.GlobalPosition);
                hasOwner = true;
            }
            else if (!isOwn && remote != null && remote.TryFishingPc(g.OwnerUid, out var remoteRoot, out var remoteVisual, out int rSub, out ownerHidden))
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

            bool showFloat = FishingFloatModel.Shown(g.Visible, hasOwner, pcSub, ownerHidden);
            vis.FloatRoot.Visible = showFloat;
            if (vis.FloatModel != null && vis.FloatSub != g.SubState)
            {
                vis.FloatSub = g.SubState;
                // the client plays a sequence for 0x7a..0x7c only (StateFishingFloat::vfunc_9); another sub leaves the float as it is
                if (FishingFloatModel.SequenceOf(g.SubState) is { } sequence) vis.FloatModel.PlaySequence(sequence);
            }

            // CFishingGuideObject::FUN_1410a5690 (cubecraft_1.cpp:1206-1233) fills m_line; the effect's ribbon reads it each update
            EnsureLine(vis, g, remote, nowMs);
            if (hasOwner && showFloat)
            {
                var rodMs2 = new System.Numerics.Vector3(rodTip.X, -rodTip.Z, rodTip.Y);
                var floatMs2 = FloatTipOf(vis, g.Position);
                if (FishingState.BuildLineControlPoints(pcSub, rodMs2, floatMs2, out var p0, out var p1, out var p2, out var p3))
                    vis.Line.Set(p0, p1, p2, p3);
                else
                    vis.Line.Count = 0;
            }
            else
            {
                vis.Line.Count = 0;
            }
        }
    }

    /// <summary>Requests effect A once per guide (vfunc_11, cubecraft_1.cpp:1034-1056): FISHING_LINE_EFFECT on the guide with the
    /// guide's line as its point list, no caster kind set (kind 0) and no cull flag. The same for the own PC and another
    /// PC's guide (only the own PC gets effect B and the bait). A request that made nothing (the effect or its nif missing) is
    /// asked again every <see cref="RetryMs"/>, at most <see cref="MaxTries"/> times in a row (a request that made an effect starts the count again); a new layer (a new field) asks again.</summary>
    void EnsureLine(Visual vis, FishingState.GuideEntry g, RemoteLayer remote, long nowMs)
    {
        // a kept effect that ended by itself (its life ran out, or the effect layer freed it) is let go and asked for again
        if (vis.LineHandle != 0 && vis.LineRemote == remote && remote.IsKeptEffectLive(vis.LineHandle)) return;
        if (vis.LineHandle != 0) StopLine(vis);
        if (string.IsNullOrEmpty(LineEffect) || remote == null || vis.LineTries >= MaxTries || nowMs < vis.LineRetryAt) return;
        vis.LineTries++;
        vis.LineRetryAt = nowMs + RetryMs;
        vis.LineHandle = remote.SpawnKeptEffect(LineEffect, vis.FloatRoot, Ms2.Audio.SoundMusicEffectState.CasterSystem, ribbon: vis.Line);
        vis.LineRemote = vis.LineHandle != 0 ? remote : null;
        if (vis.LineHandle != 0) vis.LineTries = 0; // only requests that made nothing count against the cap
    }

    /// <summary>Stops effect A (vfunc_128, cubecraft_1.cpp:1017-1020).</summary>
    static void StopLine(Visual vis)
    {
        if (vis.LineHandle != 0 && vis.LineRemote != null && GodotObject.IsInstanceValid(vis.LineRemote))
            vis.LineRemote.StopKeptEffect(vis.LineHandle);
        vis.LineHandle = 0;
        vis.LineRemote = null;
        vis.Line.Count = 0;
    }

    /// <summary>The control points of a guide's line, for the checks (null: no such guide).</summary>
    internal RibbonPoints LinePointsOf(long guideId) => visuals.TryGetValue(guideId, out var v) ? v.Line : null;

    /// <summary>The line effect's handle of a guide, for the checks (0: none made).</summary>
    internal int LineHandleOf(long guideId) => visuals.TryGetValue(guideId, out var v) ? v.LineHandle : 0;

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
            var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, CubeGuide.Archive, entry), started: false);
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

    Visual CreateVisual(FishingState.GuideEntry g)
    {
        var floatRoot = new Node3D { Name = $"FishingGuide_{g.GuideId}" };
        parent.AddChild(floatRoot);
        var vis = new Visual { GuideId = g.GuideId, OwnerUid = g.OwnerUid, FloatRoot = floatRoot };
        visuals[g.GuideId] = vis;
        return vis;
    }

    /// <summary>The client makes the float's model when the guide object is made, from the owner's grade then. A remote owner's
    /// mastery block can arrive after its guide, so a guide with no model reads the grade again every <see cref="RetryMs"/>, at
    /// most <see cref="MaxTries"/> times, then keeps none.</summary>
    void EnsureFloat(Visual vis, ModelBuilder builder, long nowMs)
    {
        if (vis.FloatModel != null || vis.FloatTries >= MaxTries || nowMs < vis.FloatRetryAt) return;
        vis.FloatTries++;
        vis.FloatRetryAt = nowMs + RetryMs;
        var model = LoadFloat(vis.OwnerUid, builder);
        if (model == null) return;
        vis.FloatModel = model;
        vis.FloatSub = FishingState.FloatIdle;
        vis.FloatRoot.AddChild(model.Visual);
    }

    internal const int MaxTries = 20, RetryMs = 500;

    /// <summary>CFishingGuideObject::vfunc_124 (@0x1410a4480, cubecraft_1.cpp:966-993): the float's kfm by the owner's fishing
    /// grade, the model named by that grade's band in the CommonResource table (<see cref="FishingFloatModel.NameOf"/>); null when it names none or the model does not load.</summary>
    Mount LoadFloat(long ownerUid, ModelBuilder builder)
    {
        string name = FishingFloatModel.NameOf(FishingGradeOf?.Invoke(ownerUid) ?? 0, CommonResource);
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

    /// <summary>The line effect stopped and the float's node queued free.</summary>
    static void FreeVisual(Visual vis)
    {
        StopLine(vis);
        if (vis.FloatRoot != null && GodotObject.IsInstanceValid(vis.FloatRoot)) vis.FloatRoot.QueueFree();
        vis.FloatModel = null;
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
