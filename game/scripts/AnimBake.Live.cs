using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;

namespace Ms2Godot;

/// <summary>
/// The live form of a model's baked route: the same palette, meshes and shader, with the engine evaluating the client's own
/// keys each frame (<see cref="NativePoses"/>) in place of a texture of frames sampled ahead. It is there as soon as the model
/// is read; a clip is added from its kf's bytes when it is read.
/// </summary>
public sealed partial class AnimBake
{
    /// <summary>The model in the engine; null for a bake.</summary>
    internal NativePoses.Model Live;
    /// <summary>A part stays on the skeleton (a billboard or shimmer mesh on a bone): its bones are posed each frame.</summary>
    public bool PosesSkeleton;
    /// <summary>Counts the changes of <see cref="Bounds"/>: a clip read later can reach further.</summary>
    internal int BoundsStamp;
    float[] entryBoxes;
    readonly object liveGate = new();

    /// <summary>How many even times of a clip its bound is taken at (at most; one a frame of a short clip).</summary>
    const int BoundSamples = 24;

    /// <summary>The live form of <paramref name="md"/>, whose sequences move what lies under <paramref name="root"/> (the kfm's model
    /// root); <see cref="Refused"/> when the model has no such form. No engine object is made: a worker may run it.</summary>
    public static AnimBake MakeLive(ModelData md, string root)
    {
        var b = new AnimBake(md);
        try
        {
            b.LivePalette();
            if (b.Entries.Count == 0) { b.Refused = "no skinned or bone-hung mesh"; return b; }
            b.BoneEntries();
            b.EntryBoxes();
            if (!b.BindForms()) return b;
            b.InverseBinds();
        }
        catch (ArithmeticException e) { b.Refused = "a value that is not a number: " + e.Message; return b; }
        b.Lo = Vector4.Zero;
        b.Span = Vector4.One;
        b.Width = NativePoses.RowWidth(b.Entries.Count);
        b.entryBoxes = new float[b.PaletteCount * 6];
        for (int e = 0; e < b.PaletteCount; e++)
        {
            Vector3 lo = b.EntryUsed[e] ? b.EntryMin[e] : Vector3.One, hi = b.EntryUsed[e] ? b.EntryMax[e] : -Vector3.One;
            for (int k = 0; k < 3; k++) { b.entryBoxes[e * 6 + k] = lo[k]; b.entryBoxes[e * 6 + 3 + k] = hi[k]; }
        }
        b.Live = b.EngineModel(root);
        b.MeshesOff();
        return b;
    }

    /// <summary>The model's meshes for <see cref="ModelBuilder.Build(ModelData, string, Dictionary{ModelMesh, ArrayMesh})"/> to hang up before
    /// <see cref="Apply(Node3D, bool)"/> gives each its own of <see cref="Meshes"/>: one face of no size with the mesh's material and the
    /// surface's kinds of arrays, so nothing of the skeleton's form is made; a mesh that stays on the skeleton joins with its own. Set by <see cref="FinishLive"/>.</summary>
    internal Dictionary<ModelMesh, ArrayMesh> StandIns;

    Material StandIn(ModelBuilder mb, ModelMesh m)
    {
        var made = mb.StandInMesh(m);
        (StandIns ??= new())[m] = made;
        return made.SurfaceGetMaterial(0);
    }

    /// <summary>The meshes whose arrays the engine holds (<see cref="NativeMeshes"/>), made here on the thread that read the model.</summary>
    void MeshesOff()
    {
        Meshes = new ArrayMesh[Data.Meshes.Count];
        if (!NativeMeshes.On) return;
        for (int i = 0; i < Meshes.Length; i++)
        {
            if (JointEntries(i) is not { } map || Data.Meshes[i].Geometry == null) continue;
            if (!EngineCalls.Enter()) return;
            try { Meshes[i] = NativeMeshes.Make(Data.Meshes[i], map, ModelBuilder.DetailOnUv2(Data.Meshes[i])); }
            finally { EngineCalls.Leave(); }
        }
    }

    /// <summary>Mesh <paramref name="i"/>'s palette entry by bone of the model (a rigid mesh: its one entry), null for one not covered.</summary>
    int[] JointEntries(int i) => MeshEntries[i] is not { } map ? null : Data.Meshes[i].Skinned ? NativeMeshes.JointMapOf(Data.Meshes[i], map) : map;

    /// <summary>The entries' boxes over the meshes whose arrays the engine holds; which those are, null for none.</summary>
    bool[] EngineBoxes(Vector3[] lo, Vector3[] hi, bool[] any)
    {
        if (!NativeMeshes.On) return null;
        var boxes = new float[lo.Length * 6];
        var some = new byte[lo.Length];
        var read = new bool[Data.Meshes.Count];
        for (int i = 0; i < read.Length; i++) read[i] = JointEntries(i) is { } map && NativeMeshes.Boxes(Data.Meshes[i], map, boxes, some);
        for (int e = 0; e < lo.Length; e++)
        {
            if (!(any[e] = some[e] != 0)) continue;
            lo[e] = new Vector3(boxes[e * 6], boxes[e * 6 + 1], boxes[e * 6 + 2]);
            hi[e] = new Vector3(boxes[e * 6 + 3], boxes[e * 6 + 4], boxes[e * 6 + 5]);
        }
        return read;
    }

    /// <summary>The palette of <see cref="Palette"/>, a mesh with no baked form left on the skeleton instead of refusing the model.</summary>
    void LivePalette()
    {
        MeshEntries = new int[Data.Meshes.Count][];
        var index = new Dictionary<(int, Transform3D), int>();
        int EntryOf(int bone, Transform3D bind)
        {
            if (index.TryGetValue((bone, bind), out int e)) return e;
            Entries.Add((bone, bind));
            return index[(bone, bind)] = Entries.Count - 1;
        }
        for (int i = 0; i < Data.Meshes.Count; i++)
        {
            var m = Data.Meshes[i];
            if (!m.Skinned && m.ParentBone < 0) continue;
            if (m.Shimmer || m.Billboard >= 0) { PosesSkeleton = true; continue; }
            if (!m.Skinned) { MeshEntries[i] = new[] { EntryOf(m.ParentBone, ModelBuilder.ToGodot(m.Local)) }; continue; }
            var map = MeshEntries[i] = new int[ModelBuilder.SkinBindCount(Data, m)];
            for (int k = 0; k < map.Length; k++)
            {
                int bone = ModelBuilder.SkinBindBone(Data, m, k);
                map[k] = EntryOf(bone, ModelBuilder.BindOf(Data, m, bone));
            }
        }
    }

    unsafe NativePoses.Model EngineModel(string root)
    {
        int nb = Data.Bones.Count, ne = Entries.Count;
        var pos = new Vector3[nb]; var rot = new Quaternion[nb]; var scale = new float[nb];
        ResetPose(Data, pos, rot, scale);
        var bones = new NativePoses.BoneDesc[nb];
        var names = new MemoryStream();
        bool limits = Data.SequenceRootLimits(root);
        int top = limits ? Data.SequenceRootBone(root) : -1;
        for (int i = 0; i < nb; i++)
        {
            ref var b = ref bones[i];
            string name = Data.Bones[i].Name;
            b.Parent = Data.Bones[i].Parent;
            b.Driven = limits && Data.OutsideSequenceRoot(name, top) ? 0 : 1;
            for (int k = 0; k < 3; k++) b.P[k] = b.RestP[k] = pos[i][k];
            for (int k = 0; k < 4; k++) b.Q[k] = b.RestQ[k] = rot[i][k];
            b.S = scale[i];
            names.Write(Encoding.Latin1.GetBytes(name ?? ""));
            names.WriteByte(0);
        }
        var entries = new NativePoses.EntryDesc[ne];
        for (int e = 0; e < ne; e++)
        {
            ref var d = ref entries[e];
            d.Bone = Entries[e].Bone;
            for (int k = 0; k < 4; k++) d.Q[k] = bindQ[e][k];
            for (int k = 0; k < 3; k++) d.P[k] = bindT[e][k];
            d.S = bindS[e];
        }
        return new NativePoses.Model(bones, names.ToArray(), entries);
    }

    /// <summary>Adds the clip of sequence <paramref name="seqId"/> from its kf file (any thread; once per sequence).
    /// <paramref name="fill"/>: it also gives the parts no clip has keyed so far their pose (<see cref="FillFrom"/>).</summary>
    public void AddClip(int seqId, byte[] kf, string name, bool fill)
    {
        if (Live == null) return;
        lock (liveGate)
        {
            if (Clips.ContainsKey(seqId)) return;
            nint at = Live.Read(kf, name, out var info, out string why);
            if (at == 0) { EngineCalls.Warn($"native poses: sequence {name}: {why}"); return; }
            var c = new Clip
            {
                SeqId = seqId, Native = at, Duration = (float)info.Duration, Loop = info.Loop,
                Frames = Math.Max(2, (int)Math.Round(info.Duration * 30.0) + 1),
            };
            Clips[seqId] = c;
            LiveBytes += info.Bytes;
            if (fill) Live.Fill(at);
            var box = Live.Bounds(at, entryBoxes, Math.Min(c.Frames, BoundSamples));
            // what a pose between two of those times can add, and never flat
            box = box.Grow(box.Size.Length() * 0.05f + 1f);
            Bounds = BoundsStamp == 0 ? box : Bounds.Merge(box);
            BoundsStamp++;
        }
    }

    /// <summary><see cref="Bounds"/> and their stamp together: a worker may be adding a clip.</summary>
    internal Aabb LiveBounds(out int stamp) { lock (liveGate) { stamp = BoundsStamp; return Bounds; } }

    /// <summary>The clips' bytes in the engine.</summary>
    public long LiveBytes { get; private set; }

    /// <summary>The parts a playing clip has no keys for take the first frame of the idle clip <paramref name="idleSeq"/>, then of the
    /// others in <paramref name="order"/> (as the bake's sampling does).</summary>
    public void FillFrom(int idleSeq, IEnumerable<int> order)
    {
        if (Live == null) return;
        lock (liveGate)
        {
            if (Clips.TryGetValue(idleSeq, out var idle)) Live.Fill(idle.Native);
            foreach (int s in order) if (s != idleSeq && Clips.TryGetValue(s, out var c)) Live.Fill(c.Native);
        }
    }

    /// <summary>The nif's own controllers (<see cref="KfAnimation.FreeControllers"/>), which play beside every sequence.</summary>
    public void SetFree(KfAnimation kf)
    {
        if (Live == null || kf == null) return;
        int nb = Data.Bones.Count, nfr = ModelBuilder.FrameCount(kf);
        var poses = new NativePoses.Pose[nfr * nb];
        var mask = new byte[nb];
        var bad = new bool[nfr];
        foreach (var (node, ch) in kf.Channels)
        {
            int bone = Data.BoneIndex(node);
            if (bone < 0) continue;
            var t = ModelBuilder.SampleChannel(kf, Data, ch, bone, nfr, bad);
            mask[bone] = (byte)((t.Position != null ? 1 : 0) | (t.Rotation != null ? 2 : 0) | (t.Scale != null ? 4 : 0));
            for (int f = 0; f < nfr; f++)
                poses[f * nb + bone] = new NativePoses.Pose { Q = (t.Rotation?[f] ?? Quaternion.Identity).Normalized(), T = t.Position?[f] ?? default, S = t.Scale?[f].X ?? 1f };
        }
        Live.Free(poses, mask, nfr, kf.Duration, LoopOf(kf.Cycle));
    }

    /// <summary>The clip of a sequence; a live model's clips may be added by a worker meanwhile.</summary>
    internal bool TryClip(int seqId, out Clip c)
    {
        if (Live == null) return Clips.TryGetValue(seqId, out c);
        lock (liveGate) return Clips.TryGetValue(seqId, out c);
    }

    /// <summary>The live model's meshes and materials (main thread, once).</summary>
    public bool FinishLive(ModelBuilder mb)
    {
        if (Live == null || Refused != null) return false;
        if (finished) return true;
        if (Meshes == null) MeshesOff();
        PrepareMeshes();
        while (meshAt < Meshes.Length) if (!BuildMesh(mb, meshAt++)) return false;
        meshArrays = null;
        return finished = true;
    }
}

public sealed unsafe partial class BakedPlayer
{
    readonly NativePoses.Slot slot;
    /// <summary>The body's row in the pose texture (for the checks).</summary>
    internal NativePoses.Slot Row => slot;
    List<MeshInstance3D> liveMeshes;
    int boundsStamp;
    NativePoses.Pose[] bonesNow;
    double readAt = double.NaN, bonesAt = double.NaN;

    /// <summary>The body plays its keys in the engine (<see cref="AnimBake.Live"/>).</summary>
    public bool Live => slot != null;

    void StartLive(List<MeshInstance3D> meshes)
    {
        liveMeshes = meshes;
        boundsStamp = -1;   // the meshes take the bound with the first clip
        // the engine writes the body's pose of the frame into its row: one frame of a clip that does not run, set once
        lastA = new Vector4(slot.Code, 1, 0, 0); lastB = new Vector4(0, 1, 0, 0); lastT = Vector4.Zero;
        pushed = true;
        foreach (var r in rids) Write(r, lastA, lastB, lastT);
        slot.At->Active = 1;   // at rest until its first clip, and for good when the engine reads none of its clips
    }

    static NativePoses.Playing At(AnimBake.Clip c, double phase, double start, double rate, int loop) =>
        c == null ? default : new() { Clip = c.Native, Phase = c.Fps > 0 ? phase / c.Fps : 0, Start = start, Rate = rate, Loop = loop };

    void PushLive()
    {
        var s = slot.At;
        s->Cur = At(cur, phaseA, t0A, speed, curLoop);
        s->Prev = At(prev, phaseB, t0B, prevSpeed, prevLoop);
        s->FadeStart = fadeStart;
        s->FadeLength = prev == null ? 0 : fadeLen;
        s->Active = 1;
        readAt = bonesAt = double.NaN;
        if (boundsStamp == bake.BoundsStamp) return;
        var box = Reach();
        foreach (var m in liveMeshes) if (GodotObject.IsInstanceValid(m)) { m.CustomAabb = box; CharacterAlphaSort.Rebox(m); }
        if (twins != null) foreach (var m in twins) if (GodotObject.IsInstanceValid(m)) m.CustomAabb = box;
    }

    /// <summary>Where the body stands, for the view test.</summary>
    public void Place(Vector3 at, float scale)
    {
        var s = slot.At;
        s->Centre[0] = at.X; s->Centre[1] = at.Y; s->Centre[2] = at.Z;
        s->Radius = Mathf.Abs(scale) * reach;
    }

    // how far from its origin the body's clips read so far put it, unscaled
    float reach;

    Aabb Reach()
    {
        var b = bake.LiveBounds(out boundsStamp);
        reach = b.Position.Abs().Max(b.End.Abs()).Length();
        return b;
    }

    /// <summary>The body is gone from the field: it is posed no more (its place goes back with the last reference to it).</summary>
    public void Rest() { if (slot != null) slot.At->Active = 0; }

    /// <summary>One bone now. The second read at one time poses them all once: readers of one bone rarely stay alone.</summary>
    Transform3D LiveBone(int bone, double now)
    {
        if (bonesAt == now) return bonesNow[bone].Transform;
        if (readAt != now) { readAt = now; return NativePoses.Bone(slot.At, now, bone).Transform; }
        return LiveBones(now)[bone].Transform;
    }

    /// <summary>
    /// The engine's bones into the skeleton, as turn, offset and scale of each bone below its parent. A clip can key a bone's
    /// scale to 0 (a hidden part): such a bone has no matrix to turn back into a rotation and none to invert for its children,
    /// so nothing here goes through a matrix; a child of one sits at the bone and has no size either way.
    /// </summary>
    static void PoseLive(Skeleton3D sk, int n, NativePoses.Pose[] g)
    {
        for (int b = 0; b < n; b++)
        {
            int parent = sk.GetBoneParent(b);
            var x = g[b];
            if (parent >= 0 && parent < n)
            {
                var p = g[parent];
                var back = p.Q.Inverse();
                float down = p.S == 0 ? 0 : 1 / p.S;
                x.T = back * (x.T - p.T) * down;
                x.Q = back * x.Q;
                x.S = p.S == 0 ? 1 : x.S * down;
            }
            sk.SetBonePosePosition(b, x.T);
            sk.SetBonePoseRotation(b, x.Q);
            sk.SetBonePoseScale(b, new Vector3(x.S, x.S, x.S));
        }
    }

    NativePoses.Pose[] LiveBones(double now)
    {
        bonesNow ??= new NativePoses.Pose[bake.Data.Bones.Count];
        if (bonesAt == now) return bonesNow;
        NativePoses.Bones(slot.At, now, bonesNow);
        bonesAt = now;
        return bonesNow;
    }
}
