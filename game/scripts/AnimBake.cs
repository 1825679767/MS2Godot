using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// A model's clips baked once into a pose texture, drawn by the BAKED_SKIN shader form (ms2_bake_skin.gdshaderinc) with no
/// AnimationPlayer, Skeleton3D pose or skin update per frame: per instance the CPU sets three instance uniforms when a clip
/// starts, fades or changes speed (<see cref="BakedPlayer"/>), and the vertex shader reads the two frames of the playing clip
/// (and of the one it fades from) at the shared clock (<see cref="AnimClock"/>).
///
/// The bake samples each clip at <see cref="ModelBuilder.FrameCount"/> frames with <see cref="ModelBuilder.SampleChannel"/>,
/// the values <see cref="ModelBuilder.BuildAnimation"/> keys. A bone part a clip has no track for is left by the mixer where
/// the last clip put it; the bake gives it the idle clip's first frame (the pose a mob comes back to), so a pose after another
/// clip may differ (<see cref="Untracked"/> counts those parts).
/// Per frame it holds each palette entry's skinning transform (bone global * bind, a rotation, a uniform scale and a
/// translation) in the texture. A bone no mesh is bound to gets an entry of its own past the palette (its bind the identity,
/// no vertex on it), so every bone's skeleton-space transform comes from the texture's values (<see cref="BoneAt"/>, kept as a
/// CPU copy) for the points the game reads (attachments, effect dummies, hit points, the name tag).
///
/// The bake runs in two parts: <see cref="Compute"/> (no engine call: a worker thread, or the cache's body,
/// <see cref="Serialize"/> / <see cref="Deserialize"/>, then <see cref="Prepare"/>: the texture's image and the meshes'
/// arrays) and <see cref="Finish"/> (the texture and the meshes handed to the renderer, on the main thread).
///
/// The palette (<see cref="Entries"/>): per skinned mesh one entry per skin bind (<see cref="ModelBuilder.SkinBindBone"/>,
/// <see cref="ModelBuilder.BindOf"/>), the same bone and bind shared; a rigid mesh hung on a bone has one entry, that bone
/// with the mesh's local transform as its bind, every vertex on it. A mesh on no bone or a shimmer mesh is left as it is.
/// A model whose transforms are not a rotation and a uniform scale, or with a billboard mesh on a bone, is refused
/// (<see cref="Refused"/>) and keeps the skeleton route.
/// </summary>
public sealed partial class AnimBake
{
    /// <summary>A baked clip: its first row, frame count, duration and loop mode (0 loop, 1 hold the last frame, 2 ping-pong).</summary>
    public sealed class Clip
    {
        public int SeqId, Row, Frames, Loop;
        public float Duration;
        /// <summary>The pick's bound of each entry over this clip (<see cref="PickBounds"/>), made on the first pick.</summary>
        internal float[] PickBound;
        /// <summary>The clip in the engine (<see cref="Live"/>), 0 for a baked one.</summary>
        internal nint Native;
        /// <summary>Frames per second of clip time: (Frames - 1) / Duration.</summary>
        public float Fps => Duration > 0 ? (Frames - 1) / Duration : 0f;
    }

    // bake-form: begin
    public const int LoopRepeat = 0, LoopHold = 1, LoopPingPong = 2;
    /// <summary>Rows per block of texture columns: a texture is at most this tall, longer bakes go on in the next columns.</summary>
    public const int BlockRows = 16384;
    const int MaxWidth = 16384;
    /// <summary>The largest relative error of a skinning transform taken as a rotation and a uniform scale.</summary>
    const float MaxSimilarityError = 0.01f;
    /// <summary>How much further than the mixer's a vertex may sit from the keys' pose halfway between two frames before the
    /// clip gets twice the frames: this part of the model's size (its vertices' box), at least one unit.</summary>
    public static float MidTolerance = 0.005f;
    /// <summary>The most frames a clip gets: this many times the mixer's (30 a second).</summary>
    const int MaxRate = 4;
    /// <summary>The clip id of the nif's own controllers (<see cref="KfAnimation.FreeControllers"/>), which run beside whatever
    /// sequence plays; no kfm sequence has it.</summary>
    public const int FreeSeq = int.MaxValue;
    // bake-form: end

    /// <summary>
    /// The bake's form: a change in what <see cref="Serialize"/> writes or in the sampling starts new cache files. The npc
    /// bake cache (<see cref="NpcBakes"/>) is keyed by this and the Npc archive's stamps only, not by the game build: a game
    /// update does not rebake the 2200+ models (about 160 s), so a change to the bake's output MUST bump this. The code the
    /// output comes from is the text between the "bake-form: begin/end" marks in this file and in ModelBuilder.cs (the
    /// sampling helpers: ToGodot, SkinBindCount/SkinBindBone, JointMap, BindOf, FrameCount, SampleChannel), BoneTrackCodec.cs
    /// and the Formats nif, kfm and model readers it loads with (tests/Ms2.Formats.Tests/NpcBakeFormTests.cs lists them and
    /// holds their hash): that test fails on an edit there until the Version is bumped (the output changed) or the new hash
    /// is recorded (it did not). Code it calls outside those marks (a new helper) goes inside them. The nif.xml the readers
    /// follow is in the key itself (<see cref="NpcBakes"/>).
    /// </summary>
    public const int Version = 6;
    public readonly ModelData Data;
    public readonly Dictionary<int, Clip> Clips = new();
    public readonly List<(int Bone, Transform3D Bind)> Entries = new();
    /// <summary>Per model mesh: its skin binds' palette entries (a rigid mesh: one), null for a mesh left as it is.</summary>
    public int[][] MeshEntries;
    /// <summary>The entries the meshes use; the ones past it are the other bones' (<see cref="BoneEntry"/>).</summary>
    public int PaletteCount;
    /// <summary>Per bone: the entry its skeleton-space transform is read from (entry * inverse bind).</summary>
    public int[] BoneEntry;
    /// <summary>Per bone: whether the nif's own controllers move it (it or a node above it is in the <see cref="FreeSeq"/> clip),
    /// so it is posed by that clip at all times; null for a model with none.</summary>
    public bool[] FreeBone;
    /// <summary>Per bone of <see cref="FreeBone"/>: the bone the sequences move that it hangs from, -1 for none. The free clip's
    /// rows hold that bone still, so what is under it is drawn moved from there to where the playing sequence has it
    /// (<see cref="BakedPlayer.Follow"/>).</summary>
    public int[] FreeUnder;
    /// <summary>Per model mesh: the baked mesh (palette joints, baked material), null for a mesh left as it is.</summary>
    public ArrayMesh[] Meshes;
    public ImageTexture Texture;
    public Vector4 Lo, Span;
    public int Rows, Width, TexWidth, TexHeight;
    public Aabb Bounds;
    public string Refused;
    public float MaxError;
    /// <summary>Clips that got more frames than the mixer's for a fast swing; the mid-frame error left in the clips at
    /// <see cref="MaxRate"/>.</summary>
    public int RateRaised;
    /// <summary>The rows at the mixer's 30 frames a second (<see cref="Rows"/> with no clip raised).</summary>
    public int BaseRows;
    public readonly List<string> RateLog = new();
    public float MidErrorMax;
    /// <summary>Per bone, the value a part takes in a clip that has no track for it (see <see cref="Sample"/>).</summary>
    public Vector3[] FillPos;
    public Quaternion[] FillRot;
    public float[] FillScale;
    /// <summary>The (clip, bone, part) a clip leaves to the reset pose while another clip of the model keys it.</summary>
    public int Untracked;
    public double SampleMs, PackMs, EncodeMs, BoundsMs, PrepareMs, MeshMs;
    public long TextureBytes => (long)TexWidth * TexHeight * 8;
    /// <summary>Per palette entry: the box of its vertices (bind space), and whether any vertex is on it.</summary>
    public Vector3[] EntryMin, EntryMax;
    public bool[] EntryUsed;
    /// <summary>Keep the values before the texture's quantization (<see cref="EntryAt"/>, for the checks).</summary>
    public static bool KeepPoses;

    // per row per entry: rotation xyzw, translation xyz, scale (the skinning transform) as the cache reads it back, before
    // the texture's quantization; srcPoses: as sampled (KeepPoses only)
    float[] poses, srcPoses;
    // per row per bone: the bone's transform in its parent as sampled (rotation xyzw, translation xyz, scale)
    float[] locals;
    // the cache's frames (BoneTrackCodec's body)
    byte[] track;
    // each entry's bind as a rotation, a uniform scale and a translation
    Quaternion[] bindQ; float[] bindS; Vector3[] bindT;
    // the texture's values (RGBA16, TexWidth x TexHeight): the CPU reads of the bones
    ushort[] texels;
    /// <summary>The texture's texels (the checks compare a read bake with a computed one).</summary>
    internal ushort[] Texels => texels;
    Transform3D[] inverseBind;
    readonly Dictionary<Material, ShaderMaterial> bakedCopies = new();

    AnimBake(ModelData md) { Data = md; }

    // bake-form: begin
    /// <summary>A sequence's baked loop mode: its kf's cycle type, as every clip runs (<see cref="ClipCache.LoopMode"/>):
    /// 0 a loop, 1 back and forth, any other held on its last frame.</summary>
    public static int LoopOf(int kfCycle) => KfCycle.Of(kfCycle) switch
    {
        KfCycle.Run.Loop => LoopRepeat,
        KfCycle.Run.BackAndForth => LoopPingPong,
        _ => LoopHold,
    };

    /// <summary>Bakes <paramref name="clips"/> on <paramref name="md"/>; the meshes' arrays are <see cref="ModelBuilder.MeshArrays"/>'
    /// and their materials <paramref name="mb"/>'s <see cref="ModelBuilder.CharacterMaterial"/>. A refused bake (<see cref="Refused"/>) has no texture.</summary>
    /// <param name="idleSeq">the clip a mob rests in: a part another clip has no track for takes this clip's first frame</param>
    public static AnimBake Bake(ModelData md, ModelBuilder mb, IReadOnlyList<(int SeqId, KfAnimation Kf, int Loop)> clips, int idleSeq = -1)
    {
        var b = Compute(md, clips, idleSeq);
        if (b.Refused == null) b.Finish(mb);
        return b;
    }

    /// <summary>The bake's values with no engine call (a worker thread may run it); <see cref="Finish"/> makes its texture
    /// and meshes.</summary>
    /// <param name="restBinds">a bone no mesh is bound to gets its rest bind (the bone's World^-1, as
    /// <see cref="ModelBuilder.BindOf"/> gives a skin with no bind of its own) rather than identity, so a mesh made for this
    /// skeleton elsewhere (another player's worn item) maps onto the entries with one correction (RemoteBakes)</param>
    /// <param name="stop">checked between clips and between the steps: once cancelled the work ends with null (the bake's
    /// owner left, as at a field's exit); a caller with no token never gets null</param>
    public static AnimBake Compute(ModelData md, IReadOnlyList<(int SeqId, KfAnimation Kf, int Loop)> clips, int idleSeq = -1, bool restBinds = false,
        System.Threading.CancellationToken stop = default)
    {
        var b = new AnimBake(md) { restBinds = restBinds };
        var sw = Stopwatch.StartNew();
        b.Palette();
        // a model whose rest or keys hold a value that is not a number (Basis.Scale throws on one) stays on the skeleton
        try { if (b.Refused == null) { b.BoneEntries(); b.EntryBoxes(); b.Sample(clips, idleSeq, stop); } }
        catch (ArithmeticException e) { b.Refused = "a value that is not a number: " + e.Message; }
        b.SampleMs = sw.Elapsed.TotalMilliseconds;
        if (stop.IsCancellationRequested) return null;
        if (b.Refused != null) return b;
        sw.Restart();
        b.Pack(clips);
        b.PackMs = sw.Elapsed.TotalMilliseconds;
        if (stop.IsCancellationRequested) return null;
        sw.Restart();
        b.Encode();
        b.EncodeMs = sw.Elapsed.TotalMilliseconds;
        if (b.Refused != null) return b;
        sw.Restart();
        b.ComputeBounds();
        b.BoundsMs = sw.Elapsed.TotalMilliseconds;
        if (!KeepPoses) b.poses = null;
        b.InverseBinds();
        return b;
    }

    // bake-form: end
    /// <summary>The texture's image and the baked meshes' arrays, with no engine call on the scene or the renderer (a worker
    /// thread runs it after <see cref="Compute"/> or <see cref="Deserialize"/>), so <see cref="Finish"/> only hands them to the
    /// renderer.</summary>
    public void Prepare()
    {
        if (Refused != null || image != null) return;
        var sw = Stopwatch.StartNew();
        PrepareMeshes();
        // the texels' own bytes (RGBA16 is little-endian) straight into the engine's image, not a byte[] copy of them first
        if (BitConverter.IsLittleEndian) image = PackedBytes.NewImage(TexWidth, TexHeight, Image.Format.Rgba16, MemoryMarshal.AsBytes(texels.AsSpan()));
        else
        {
            var bytes = new byte[texels.Length * 2];
            for (long k = 0; k < texels.LongLength; k++) (bytes[k * 2], bytes[k * 2 + 1]) = ((byte)texels[k], (byte)(texels[k] >> 8));
            image = Image.CreateFromData(TexWidth, TexHeight, false, Image.Format.Rgba16, bytes);
        }
        PrepareMs = sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>The baked meshes' arrays: the model's with palette joints.</summary>
    void PrepareMeshes()
    {
        var arrays = new Godot.Collections.Array[Data.Meshes.Count];
        for (int i = 0; i < Data.Meshes.Count; i++)
        {
            var map = MeshEntries[i];
            if (map == null || Live != null && Meshes[i] != null) continue;
            var m = Data.Meshes[i];
            var a = ModelBuilder.MeshArrays(m, out _, uv2: ModelBuilder.DetailOnUv2(m));
            int nv = m.Positions.Length / 3;
            var bones = new int[nv * 4];
            var weights = new float[nv * 4];
            if (m.Skinned)
            {
                var compact = ModelBuilder.JointMap(m)?.Compact ?? m.Joints;
                for (int k = 0; k < bones.Length; k++) { bones[k] = map[compact[k]]; weights[k] = m.Weights[k]; }
            }
            else
                for (int v = 0; v < nv; v++) { bones[v * 4] = map[0]; weights[v * 4] = 1f; }
            a[(int)Mesh.ArrayType.Bones] = bones;
            a[(int)Mesh.ArrayType.Weights] = weights;
            arrays[i] = a;
        }
        meshArrays = arrays;
    }

    Image image;
    /// <summary>Whether <see cref="Prepare"/>'s image is held (made, neither finished into the texture nor released).</summary>
    internal bool HoldsImage => image != null;
    Godot.Collections.Array[] meshArrays;

    /// <summary>The texture and the baked meshes (main thread; <see cref="Prepare"/> first when it was not run). False when
    /// refused.</summary>
    public bool Finish(ModelBuilder mb)
    {
        while (!FinishStep(mb, double.PositiveInfinity)) { }
        return Refused == null;
    }

    /// <summary><see cref="Finish"/> a part at a time: the texture, then meshes until <paramref name="budgetMs"/> of main
    /// thread time is spent (at least one part a call). True once all is made, or refused.</summary>
    public bool FinishStep(ModelBuilder mb, double budgetMs)
    {
        if (Refused != null || finished) return true;
        long start = Stopwatch.GetTimestamp();
        if (Texture == null)
        {
            Prepare();
            Texture = ImageTexture.CreateFromImage(image);
            // the texture holds its own copy: the image's (the texture's size) is freed now, not when the collector gets to it
            image.Dispose();
            image = null;
            Meshes = new ArrayMesh[Data.Meshes.Count];
        }
        else if (!BuildMesh(mb, meshAt++)) return true;
        while (meshAt < Meshes.Length)
        {
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > budgetMs) { MeshMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds; return false; }
            if (!BuildMesh(mb, meshAt++)) return true;
        }
        meshArrays = null;
        finished = true;
        MeshMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return true;
    }

    bool finished;
    int meshAt;

    // bake-form: begin
    bool restBinds;

    /// <summary>An entry (identity bind, or the rest bind: Compute's restBinds) for each bone no mesh is bound to, after the palette.</summary>
    void BoneEntries()
    {
        PaletteCount = Entries.Count;
        BoneEntry = new int[Data.Bones.Count];
        Array.Fill(BoneEntry, -1);
        for (int e = 0; e < Entries.Count; e++) if (BoneEntry[Entries[e].Bone] < 0) BoneEntry[Entries[e].Bone] = e;
        for (int b = 0; b < BoneEntry.Length; b++)
            if (BoneEntry[b] < 0)
            {
                BoneEntry[b] = Entries.Count;
                var w = Data.Bones[b].World;
                Entries.Add((b, !restBinds || w.S == 0 ? Transform3D.Identity : ModelBuilder.ToGodot(w).AffineInverse()));
            }
        Width = Entries.Count * 2;
    }

    void InverseBinds()
    {
        inverseBind = new Transform3D[Entries.Count];
        for (int e = 0; e < Entries.Count; e++) inverseBind[e] = Entries[e].Bind.AffineInverse();
    }

    void Palette()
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
            // a shimmer mesh moved by a bone keeps the skeleton route: its field_lit SHIMMER form has no baked form
            if (m.Shimmer && (m.Skinned || m.ParentBone >= 0)) { Refused = $"shimmer mesh {m.Name} on a bone"; return; }
            if (m.Shimmer || !m.Skinned && m.ParentBone < 0) continue;
            if (m.Billboard >= 0) { Refused = $"billboard mesh {m.Name} on a bone"; return; }
            if (m.Skinned)
            {
                int n = ModelBuilder.SkinBindCount(Data, m);
                var map = new int[n];
                for (int k = 0; k < n; k++)
                {
                    int bone = ModelBuilder.SkinBindBone(Data, m, k);
                    map[k] = EntryOf(bone, ModelBuilder.BindOf(Data, m, bone));
                }
                MeshEntries[i] = map;
            }
            else if (m.ParentBone >= 0)
            {
                MeshEntries[i] = new[] { EntryOf(m.ParentBone, ModelBuilder.ToGodot(m.Local)) };
            }
        }
        Width = Entries.Count * 2;
        if (Entries.Count == 0) Refused = "no skinned or bone-hung mesh";
    }

    /// <summary>The skeleton's reset pose of each bone (<see cref="ModelBuilder.SetRests"/> then ResetBonePoses).</summary>
    static void ResetPose(ModelData md, Vector3[] pos, Quaternion[] rot, float[] scale)
    {
        for (int i = 0; i < md.Bones.Count; i++)
        {
            var rest = md.Bones[i].Rest;
            var x = ModelBuilder.ToGodot(rest.S == 0 ? rest with { S = 1 } : rest);
            pos[i] = x.Origin;
            rot[i] = x.Basis.GetRotationQuaternion();
            scale[i] = rest.S == 0 ? 0f : x.Basis.Scale.X;
        }
    }

    /// <summary>Bones in an order with every parent before its children.</summary>
    static int[] ParentFirst(ModelData md)
    {
        var order = new List<int>(md.Bones.Count);
        var done = new bool[md.Bones.Count];
        void Visit(int b)
        {
            if (done[b]) return;
            done[b] = true;
            int p = md.Bones[b].Parent;
            if (p >= 0) Visit(p);
            order.Add(b);
        }
        for (int b = 0; b < md.Bones.Count; b++) Visit(b);
        return order.ToArray();
    }

    void Sample(IReadOnlyList<(int SeqId, KfAnimation Kf, int Loop)> clips, int idleSeq, System.Threading.CancellationToken stop)
    {
        int nb = Data.Bones.Count, ne = Entries.Count;
        var order = ParentFirst(Data);
        // a part a clip has no track for: the mixer leaves it where the last clip put it; a mob comes back to its idle
        // between clips, so the part takes the idle clip's first frame, else the first clip's that keys it, else the reset pose
        var fillPos = FillPos = new Vector3[nb]; var fillRot = FillRot = new Quaternion[nb]; var fillScale = FillScale = new float[nb];
        ResetPose(Data, fillPos, fillRot, fillScale);
        var filled = new bool[nb * 3];
        var bad2 = new bool[2];
        foreach (var (seq, kf, _) in clips.OrderBy(c => c.SeqId == idleSeq ? 0 : 1))
            foreach (var (node, ch) in kf.Channels)
            {
                int bone = Data.BoneIndex(node);
                if (bone < 0) continue;
                var t = ModelBuilder.SampleChannel(kf, Data, ch, bone, 2, bad2);
                if (t.Position != null && !filled[bone * 3]) { filled[bone * 3] = true; fillPos[bone] = t.Position[0]; }
                if (t.Rotation != null && !filled[bone * 3 + 1]) { filled[bone * 3 + 1] = true; fillRot[bone] = t.Rotation[0]; }
                if (t.Scale != null && !filled[bone * 3 + 2]) { filled[bone * 3 + 2] = true; fillScale[bone] = t.Scale[0].X; }
            }
        if (!BindForms()) return;
        var bq = bindQ; var bs = bindS; var bt = bindT;
        var keyedAny = new bool[nb * 3];
        var keyedBy = new List<bool[]>();
        Vector3 lo = default, hi = default;
        bool first = true;
        for (int e = 0; e < ne; e++)
            if (EntryUsed[e])
            {
                if (first) { lo = EntryMin[e]; hi = EntryMax[e]; first = false; }
                else { lo = lo.Min(EntryMin[e]); hi = hi.Max(EntryMax[e]); }
            }
        var ext = hi - lo;
        float tolerance = Math.Max(1f, MidTolerance * Math.Max(ext.X, Math.Max(ext.Y, ext.Z)));
        var parts = new List<float[]>();
        foreach (var (seq, kf, loop) in clips)
        {
            if (stop.IsCancellationRequested) return;
            if (Clips.ContainsKey(seq)) continue;
            int nfr = ModelBuilder.FrameCount(kf), rate = 1;
            var keyed = new bool[nb * 3];
            var cur = SampleClip(kf, nfr, order, fillPos, fillRot, fillScale, bq, bs, bt, keyed);
            if (cur == null) { Refused = $"seq {seq}: not finite"; return; }
            var prev = cur;
            // a clip whose blend of two frames puts a vertex further from the keys' pose halfway between them than the
            // mixer's blend of the bones' own transforms does, by more than MidTolerance, gets twice the frames (a fast
            // swing: the blend of two skeleton-space poses cuts the arc the bones turn on); a
            // gap that does not shrink with more frames is a jump in the keys (more frames only move it), so the clip keeps
            // the frames it had
            float last = float.MaxValue;
            while (true)
            {
                int n2 = (nfr - 1) * 2 + 1;
                var fine = SampleClip(kf, n2, order, fillPos, fillRot, fillScale, bq, bs, bt, null);
                var mixer = SampleClip(kf, n2, order, fillPos, fillRot, fillScale, bq, bs, bt, null, true);
                if (fine == null || mixer == null) { Refused = $"seq {seq}: not finite"; return; }
                float err = MidError(fine, mixer, n2, out int worstEntry, out int worstFrame);
                RateLog.Add($"s{seq} rate {rate} excess {err:G3} tol {tolerance:G3} at f{worstFrame}/{n2} {Data.Bones[Entries[Math.Max(worstEntry, 0)].Bone].Name}");
                if (err <= tolerance) break;
                if (rate >= MaxRate || err > last * 0.6f)
                {
                    MidErrorMax = Math.Max(MidErrorMax, err);
                    if (err > last * 0.6f) { nfr = (nfr - 1) / 2 + 1; rate /= 2; cur = prev; }
                    break;
                }
                prev = cur; last = err;
                nfr = n2; cur = fine; rate *= 2;
            }
            if (rate > 1) RateRaised++;
            BaseRows += ModelBuilder.FrameCount(kf);
            Clips[seq] = new Clip { SeqId = seq, Row = Rows, Frames = nfr, Duration = (float)kf.Duration, Loop = loop };
            Rows += nfr;
            parts.Add(cur);
            if (seq == FreeSeq) continue;   // it plays beside the others: neither leaves the other's bones untracked
            for (int k = 0; k < keyed.Length; k++) keyedAny[k] |= keyed[k];
            keyedBy.Add(keyed);
        }
        poses = new float[(long)Rows * ne * 8];
        long pAt = 0;
        foreach (var pz in parts) { Array.Copy(pz, 0, poses, pAt, pz.Length); pAt += pz.Length; }
        foreach (var keyed in keyedBy)
            for (int k = 0; k < keyed.Length; k++)
                if (!keyed[k] && keyedAny[k]) Untracked++;
        FreeBones(clips, order);
    }

    /// <summary>
    /// Marks the bones the free clip poses (<see cref="FreeBone"/>) and the sequence bone each hangs from
    /// (<see cref="FreeUnder"/>: a glass orb turning on a wizard's wand). A sequence's bone under one of them, or a mesh on bones
    /// of both kinds or on two such hangings, has no one clip that draws it: that model is refused and keeps the skeleton,
    /// where both players write their own bones.
    /// </summary>
    void FreeBones(IReadOnlyList<(int SeqId, KfAnimation Kf, int Loop)> clips, int[] order)
    {
        int nb = Data.Bones.Count;
        bool[] free = null;
        var moved = new bool[nb];
        foreach (var (seq, kf, _) in clips)
            foreach (var node in kf.Channels.Keys)
                if (Data.BoneIndex(node) is >= 0 and var b)
                    if (seq == FreeSeq) (free ??= new bool[nb])[b] = true;
                    else moved[b] = true;
        if (free == null) return;
        var under = new int[nb];
        Array.Fill(under, -1);
        foreach (int b in order)
        {
            int p = Data.Bones[b].Parent;
            if (p >= 0 && free[p])
            {
                if (moved[b]) { Refused = $"bone {Data.Bones[b].Name}: moved by the sequences under a node of the nif's own controllers"; return; }
                free[b] = true; under[b] = under[p];
                continue;
            }
            if (p >= 0) moved[b] |= moved[p] && !free[b];
            if (!free[b] || p < 0 || !moved[p]) continue;
            // its place on the moving bone is read against the free clip's rows, which hold that bone at its fill pose
            if (Math.Abs(poses[((long)Clips[FreeSeq].Row * Entries.Count + BoneEntry[p]) * 8 + 7]) < 1e-4f)
            { Refused = $"bone {Data.Bones[b].Name}: hangs from a bone of no size"; return; }
            under[b] = p;
        }
        for (int i = 0; i < MeshEntries.Length; i++)
        {
            if (MeshEntries[i] == null) continue;
            bool any = false, other = false;
            int hung = -2;
            foreach (int e in MeshEntries[i])
            {
                int b = Entries[e].Bone;
                any |= free[b]; other |= moved[b];
                int h = free[b] ? under[b] : -1;
                if (hung == -2) hung = h;
                else if (hung != h) other = true;
            }
            if (any && other) { Refused = $"mesh {Data.Meshes[i].Name}: on bones of the sequences and of the nif's own controllers"; return; }
        }
        FreeBone = free;
        FreeUnder = under;
    }

    /// <summary>Whether mesh <paramref name="i"/> is drawn by the free clip (<see cref="FreeBone"/>).</summary>
    bool FreeMesh(int i)
    {
        if (FreeBone == null || MeshEntries[i] == null) return false;
        foreach (int e in MeshEntries[i]) if (FreeBone[Entries[e].Bone]) return true;
        return false;
    }

    /// <summary>The bone mesh <paramref name="i"/>, one of <see cref="FreeMesh"/>, follows (<see cref="FreeUnder"/>), -1 for none.</summary>
    int MeshUnder(int i) => FreeUnder[Entries[MeshEntries[i][0]].Bone];

    /// <summary>Each entry's bind as a rotation, a uniform scale and a translation; false (refused) when one is not.</summary>
    bool BindForms()
    {
        int ne = Entries.Count;
        var bq = bindQ = new Quaternion[ne]; var bs = bindS = new float[ne]; var bt = bindT = new Vector3[ne];
        for (int e = 0; e < ne; e++)
        {
            var bind = Entries[e].Bind;
            float err = Similarity(bind, out bq[e], out bs[e]);
            if (err < 0) { Refused = $"entry {e} (bone {Data.Bones[Entries[e].Bone].Name}): bind not finite or zero"; return false; }
            MaxError = Math.Max(MaxError, err);
            bt[e] = bind.Origin;
        }
        if (MaxError > MaxSimilarityError) { Refused = $"bind not a rotation and uniform scale (error {MaxError:G3})"; return false; }
        return true;
    }

    /// <summary>One clip's bones in their parents at <paramref name="nfr"/> frames (8 floats per bone per frame): the values
    /// <see cref="SampleClip"/> composes.</summary>
    float[] SampleLocals(KfAnimation kf, int nfr)
    {
        int nb = Data.Bones.Count;
        var bad = new bool[nfr];
        var tracks = new ModelBuilder.ChannelKeys[nb];
        foreach (var (node, ch) in kf.Channels)
        {
            int bone = Data.BoneIndex(node);
            if (bone < 0) continue;
            tracks[bone] = ModelBuilder.SampleChannel(kf, Data, ch, bone, nfr, bad);
        }
        var l = new float[(long)nfr * nb * 8];
        for (int f = 0; f < nfr; f++)
            for (int b = 0; b < nb; b++)
            {
                var t = tracks[b];
                PutPose(l, ((long)f * nb + b) * 8, (t.Rotation?[f] ?? FillRot[b]).Normalized(), t.Position?[f] ?? FillPos[b], t.Scale?[f].X ?? FillScale[b]);
            }
        return l;
    }

    /// <summary>Every entry's skinning transform per row from the bones' skeleton-space ones (as <see cref="SampleClip"/>);
    /// rented from <paramref name="pool"/> when one is given (then it can be longer than the transforms).</summary>
    float[] EntryPoses(float[] g, ArrayPool<float> pool = null)
    {
        int nb = Data.Bones.Count, ne = Entries.Count;
        long len = (long)Rows * ne * 8;
        var pz = pool != null ? pool.Rent(checked((int)len)) : new float[len];
        for (int row = 0; row < Rows; row++)
            for (int e = 0; e < ne; e++)
            {
                int bone = Entries[e].Bone;
                long i = ((long)row * nb + bone) * 8;
                var gq = new Quaternion(g[i], g[i + 1], g[i + 2], g[i + 3]);
                var gt = new Vector3(g[i + 4], g[i + 5], g[i + 6]);
                float gs = g[i + 7];
                PutPose(pz, ((long)row * ne + e) * 8, (gq * bindQ[e]).Normalized(), gt + gq * (bindT[e] * gs), gs * bindS[e]);
            }
        return pz;
    }

    (int Row, int Frames)[] ClipRows() => Clips.Values.OrderBy(c => c.Row).Select(c => (c.Row, c.Frames)).ToArray();

    int[] Parents()
    {
        var p = new int[Data.Bones.Count];
        for (int b = 0; b < p.Length; b++) p[b] = Data.Bones[b].Parent;
        return p;
    }

    /// <summary>The cache's frames (<see cref="BoneTrackCodec"/>): each bone's grid from the farthest vertex it moves; the
    /// bake's poses then become the ones the cache reads back, so a bake made here and one read from the cache are the same.</summary>
    void Pack(IReadOnlyList<(int SeqId, KfAnimation Kf, int Loop)> clips)
    {
        int nb = Data.Bones.Count, ne = Entries.Count;
        locals = new float[(long)Rows * nb * 8];
        var seen = new HashSet<int>();
        foreach (var (seq, kf, _) in clips)
            if (seen.Add(seq) && Clips.TryGetValue(seq, out var c) && c.Row >= 0)
            {
                var l = SampleLocals(kf, c.Frames);
                Array.Copy(l, 0, locals, (long)c.Row * nb * 8, l.Length);
            }
        var parent = Parents();
        var order = ParentFirst(Data);
        var truth = BoneTrackCodec.Globals(parent, order, locals);
        // per bone: the farthest a vertex on it gets from its joint (open loop: on it or below it, with the chain's length)
        var reach = new float[nb]; var pscale = new float[nb]; var chain = new int[nb];
        var depth = new int[nb];
        foreach (int b in order) depth[b] = parent[b] >= 0 ? depth[parent[b]] + 1 : 1;
        for (int b = 0; b < nb; b++) chain[b] = BoneTrackCodec.ClosedLoop ? 1 : depth[b];
        var corner = new Vector3[8];
        for (int row = 0; row < Rows; row++)
        {
            long at = (long)row * nb * 8;
            for (int b = 0; b < nb; b++) pscale[b] = Math.Max(pscale[b], parent[b] >= 0 ? Math.Abs(truth[at + parent[b] * 8 + 7]) : 1f);
            for (int e = 0; e < PaletteCount; e++)
            {
                if (!EntryUsed[e]) continue;
                var x = PoseOf(poses, ((long)row * ne + e) * 8);
                for (int k = 0; k < 8; k++)
                    corner[k] = x * new Vector3((k & 1) != 0 ? EntryMax[e].X : EntryMin[e].X, (k & 2) != 0 ? EntryMax[e].Y : EntryMin[e].Y, (k & 4) != 0 ? EntryMax[e].Z : EntryMin[e].Z);
                for (int a = Entries[e].Bone; a >= 0; a = BoneTrackCodec.ClosedLoop ? -1 : parent[a])
                {
                    var joint = new Vector3(truth[at + a * 8 + 4], truth[at + a * 8 + 5], truth[at + a * 8 + 6]);
                    for (int k = 0; k < 8; k++) reach[a] = Math.Max(reach[a], (corner[k] - joint).Length());
                    if (!BoneTrackCodec.ClosedLoop) chain[a] = Math.Max(chain[a], depth[Entries[e].Bone]);
                }
            }
        }
        var steps = BoneTrackCodec.Steps(reach, pscale, chain);
        // the sampled poses go before the encode and the bones' local values right after it, so a model's bake does not hold
        // them beside the read-back and its entry poses (the setup bakes several models side by side; the biggest bosses'
        // peak drops by 20-90 MB of ~200-260 MB, the files are the same)
        if (KeepPoses) srcPoses = poses;
        poses = null;
        var read = new float[locals.Length];
        track = BoneTrackCodec.Encode(parent, order, locals, truth, ClipRows(), steps, read);
        locals = null;
        poses = EntryPoses(read);
    }

    /// <summary>One clip at <paramref name="nfr"/> frames: every entry's skinning transform per frame (8 floats each); null
    /// when a value is not finite.</summary>
    /// <param name="mixerMid">the odd frames as the mixer shows them from the even ones: each bone's own transform blended</param>
    float[] SampleClip(KfAnimation kf, int nfr, int[] order, Vector3[] fillPos, Quaternion[] fillRot, float[] fillScale,
        Quaternion[] bq, float[] bs, Vector3[] bt, bool[] keyed, bool mixerMid = false)
    {
        int nb = Data.Bones.Count, ne = Entries.Count;
        var bad = new bool[nfr];
        var tracks = new ModelBuilder.ChannelKeys[nb];
        foreach (var (node, ch) in kf.Channels)
        {
            int bone = Data.BoneIndex(node);
            if (bone < 0) continue;
            tracks[bone] = ModelBuilder.SampleChannel(kf, Data, ch, bone, nfr, bad);
            if (keyed == null) continue;
            keyed[bone * 3] = tracks[bone].Position != null;
            keyed[bone * 3 + 1] = tracks[bone].Rotation != null;
            keyed[bone * 3 + 2] = tracks[bone].Scale != null;
        }
        var pz = new float[(long)nfr * ne * 8];
        // the skeleton-space pose composed as rotation, uniform scale and translation (a uniform scale commutes with a
        // rotation): a zero or negative scale keeps a defined rotation, so frames on either side of it interpolate as the
        // mixer's local rotations do
        var gq = new Quaternion[nb]; var gs = new float[nb]; var gt = new Vector3[nb];
        for (int f = 0; f < nfr; f++)
        {
            foreach (int b in order)
            {
                var t = tracks[b];
                Vector3 pos; Quaternion rot; float scl;
                if (mixerMid && (f & 1) == 1 && f + 1 < nfr)
                {
                    pos = t.Position != null ? t.Position[f - 1].Lerp(t.Position[f + 1], 0.5f) : fillPos[b];
                    rot = t.Rotation != null ? t.Rotation[f - 1].Normalized().Slerp(t.Rotation[f + 1].Normalized(), 0.5f) : fillRot[b].Normalized();
                    scl = t.Scale != null ? (t.Scale[f - 1].X + t.Scale[f + 1].X) * 0.5f : fillScale[b];
                }
                else
                {
                    pos = t.Position?[f] ?? fillPos[b];
                    rot = (t.Rotation?[f] ?? fillRot[b]).Normalized();
                    scl = t.Scale?[f].X ?? fillScale[b];
                }
                int p = Data.Bones[b].Parent;
                if (p >= 0) { gq[b] = (gq[p] * rot).Normalized(); gs[b] = gs[p] * scl; gt[b] = gt[p] + gq[p] * (pos * gs[p]); }
                else { gq[b] = rot; gs[b] = scl; gt[b] = pos; }
            }
            for (int e = 0; e < ne; e++)
            {
                int bone = Entries[e].Bone;
                var q = (gq[bone] * bq[e]).Normalized();
                if (!PutPose(pz, ((long)f * ne + e) * 8, q, gt[bone] + gq[bone] * (bt[e] * gs[bone]), gs[bone] * bs[e])) return null;
            }
        }
        return pz;
    }

    /// <summary>At the odd frames of <paramref name="pz"/>: how much further a used entry's box corner is from the keys'
    /// pose where the blend of the two even frames around it puts it (as the shader blends: normalized quaternion, linear
    /// translation and scale) than where the mixer puts it (<paramref name="mixer"/>); the most over every corner.</summary>
    float MidError(float[] pz, float[] mixer, int nfr, out int worstEntry, out int worstFrame)
    {
        int ne = Entries.Count;
        float worst = 0;
        worstEntry = -1; worstFrame = -1;
        for (int f = 1; f < nfr - 1; f += 2)
            for (int e = 0; e < ne; e++)
            {
                if (!EntryUsed[e]) continue;
                long a = ((long)(f - 1) * ne + e) * 8, m = ((long)f * ne + e) * 8, c = ((long)(f + 1) * ne + e) * 8;
                var (q, t, sc) = Blend(new Quaternion(pz[a], pz[a + 1], pz[a + 2], pz[a + 3]), new Vector3(pz[a + 4], pz[a + 5], pz[a + 6]), pz[a + 7],
                    new Quaternion(pz[c], pz[c + 1], pz[c + 2], pz[c + 3]), new Vector3(pz[c + 4], pz[c + 5], pz[c + 6]), pz[c + 7], 0.5f);
                var want = PoseOf(pz, m);
                var mix = PoseOf(mixer, m);
                var got = new Transform3D(new Basis(q).Scaled(new Vector3(sc, sc, sc)), t);
                for (int k = 0; k < 8; k++)
                {
                    var v = new Vector3((k & 1) != 0 ? EntryMax[e].X : EntryMin[e].X, (k & 2) != 0 ? EntryMax[e].Y : EntryMin[e].Y, (k & 4) != 0 ? EntryMax[e].Z : EntryMin[e].Z);
                    var at = want * v;
                    float d = (at - got * v).Length() - (at - mix * v).Length();
                    if (float.IsFinite(d) && d > worst) { worst = d; worstEntry = e; worstFrame = f; }
                }
            }
        return worst;
    }

    static bool PutPose(float[] to, long at, Quaternion q, Vector3 t, float s)
    {
        to[at] = q.X; to[at + 1] = q.Y; to[at + 2] = q.Z; to[at + 3] = q.W;
        to[at + 4] = t.X; to[at + 5] = t.Y; to[at + 6] = t.Z; to[at + 7] = s;
        return float.IsFinite(q.X + q.Y + q.Z + q.W + t.X + t.Y + t.Z + s);
    }

    /// <summary><paramref name="x"/>'s basis as a rotation and a uniform scale (negative when mirrored); returns the relative
    /// error of that form, or -1 when it is not finite or zero.</summary>
    static float Similarity(Transform3D x, out Quaternion q, out float s)
    {
        var bx = x.Basis;
        s = (bx.X.Length() + bx.Y.Length() + bx.Z.Length()) / 3f;
        q = Quaternion.Identity;
        if (!float.IsFinite(s) || s <= 1e-6f) return -1;
        if (bx.Determinant() < 0) s = -s;
        q = new Basis(bx.X / s, bx.Y / s, bx.Z / s).GetRotationQuaternion().Normalized();
        var back = new Basis(q);
        return Math.Max((back.X * s - bx.X).Length(), Math.Max((back.Y * s - bx.Y).Length(), (back.Z * s - bx.Z).Length())) / Math.Abs(s);
    }

    void Encode()
    {
        int ne = Entries.Count;
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = -lo;
        float smax = 0;
        for (long i = 0; i < (long)Rows * ne; i++)
        {
            var t = new Vector3(poses[i * 8 + 4], poses[i * 8 + 5], poses[i * 8 + 6]);
            lo = lo.Min(t); hi = hi.Max(t);
            smax = Math.Max(smax, Math.Abs(poses[i * 8 + 7]));
        }
        var span = hi - lo;
        Lo = new Vector4(lo.X, lo.Y, lo.Z, 0);
        Span = new Vector4(Math.Max(span.X, 1e-6f), Math.Max(span.Y, 1e-6f), Math.Max(span.Z, 1e-6f), Math.Max(smax, 1e-6f));
        TexHeight = Math.Min(Rows, BlockRows);
        int blocks = (Rows + BlockRows - 1) / BlockRows;
        TexWidth = blocks * Width;
        if (TexWidth > MaxWidth) { Refused = $"pose texture {TexWidth} texels wide"; return; }
        var data = texels = new ushort[(long)TexWidth * TexHeight * 4];
        static ushort U(float v) => (ushort)Math.Clamp((int)Math.Round(v * 65535f), 0, 65535);
        for (int row = 0; row < Rows; row++)
        {
            int block = row / BlockRows, y = row - block * BlockRows;
            for (int e = 0; e < ne; e++)
            {
                long src = ((long)row * ne + e) * 8;
                long dst = ((long)y * TexWidth + block * Width + e * 2) * 4;
                for (int c = 0; c < 4; c++) data[dst + c] = U(poses[src + c] * 0.5f + 0.5f);
                data[dst + 4] = U((poses[src + 4] - Lo.X) / Span.X);
                data[dst + 5] = U((poses[src + 5] - Lo.Y) / Span.Y);
                data[dst + 6] = U((poses[src + 6] - Lo.Z) / Span.Z);
                data[dst + 7] = U(poses[src + 7] / Span.W * 0.5f + 0.5f);
            }
        }
    }

    /// <summary>Each entry's box: the bind-space bound of the vertices it moves.</summary>
    void EntryBoxes()
    {
        int ne = Entries.Count;
        var bmin = EntryMin = new Vector3[ne]; var bmax = EntryMax = new Vector3[ne]; var any = EntryUsed = new bool[ne];
        var read = EngineBoxes(bmin, bmax, any);
        for (int i = 0; i < Data.Meshes.Count; i++)
        {
            var map = MeshEntries[i];
            if (map == null || read != null && read[i]) continue;
            var m = Data.Meshes[i];
            var compact = m.Skinned ? ModelBuilder.JointMap(m)?.Compact ?? m.Joints : null;
            int nv = m.Positions.Length / 3;
            for (int v = 0; v < nv; v++)
            {
                var p = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
                for (int j = 0; j < (m.Skinned ? 4 : 1); j++)
                {
                    if (m.Skinned && m.Weights[v * 4 + j] <= 0) continue;
                    int e = map[m.Skinned ? compact[v * 4 + j] : 0];
                    if (!any[e]) { bmin[e] = bmax[e] = p; any[e] = true; }
                    else { bmin[e] = bmin[e].Min(p); bmax[e] = bmax[e].Max(p); }
                }
            }
        }
    }

    /// <summary>The bound of every frame: each entry's vertex box corners moved by each frame's transform, with a margin.</summary>
    void ComputeBounds()
    {
        int ne = Entries.Count;
        var bmin = EntryMin; var bmax = EntryMax; var any = EntryUsed;
        bool first = true;
        Vector3 lo = default, hi = default;
        var corner = new Vector3[8];
        for (int row = 0; row < Rows; row++)
            for (int e = 0; e < ne; e++)
            {
                if (!any[e]) continue;
                var x = PoseOf(poses, ((long)row * ne + e) * 8);
                for (int c = 0; c < 8; c++)
                {
                    var p = x * new Vector3((c & 1) != 0 ? bmax[e].X : bmin[e].X, (c & 2) != 0 ? bmax[e].Y : bmin[e].Y, (c & 4) != 0 ? bmax[e].Z : bmin[e].Z);
                    if (first) { lo = hi = p; first = false; }
                    else { lo = lo.Min(p); hi = hi.Max(p); }
                }
            }
        var pad = (hi - lo) * 0.02f + Vector3.One;
        Bounds = new Aabb(lo - pad, hi - lo + pad * 2);
    }

    static Transform3D PoseOf(float[] a, long at)
    {
        var q = new Quaternion(a[at], a[at + 1], a[at + 2], a[at + 3]);
        float s = a[at + 7];
        return new Transform3D(new Basis(q).Scaled(new Vector3(s, s, s)), new Vector3(a[at + 4], a[at + 5], a[at + 6]));
    }

    // bake-form: end
    /// <summary>Drops this bake's references to its texture, meshes and baked materials (a node still using them keeps
    /// them); the pose data stays for the bodies still posed from it. A finish after it starts again.</summary>
    public void Release()
    {
        foreach (var c in bakedCopies.Values) c.Dispose();
        bakedCopies.Clear();
        if (Meshes != null) foreach (var m in Meshes) m?.Dispose();
        Meshes = null;
        if (StandIns != null) foreach (var m in StandIns.Values) m.Dispose();
        StandIns = null;
        if (Live == null) textureVar.Dispose();   // the live one is shared
        textureVar = default;
        Texture?.Dispose();
        Texture = null;
        image?.Dispose();
        image = null;
        if (meshArrays != null) foreach (var a in meshArrays) a?.Dispose();
        meshArrays = null;
        meshAt = 0;
        finished = false;
    }

    /// <summary>Mesh <paramref name="i"/> of the bake (none when the bake does not cover it). False when it refuses the bake.</summary>
    bool BuildMesh(ModelBuilder mb, int i)
    {
        if (i >= Meshes.Length || Meshes[i] == null && meshArrays[i] == null) return true;
        var m = Data.Meshes[i];
        var mesh = Meshes[i];   // a worker made it already (MeshesOff)
        if (mesh == null)
        {
            // the custom formats BuildMesh gives a character mesh: none
            mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, meshArrays[i]);
            meshArrays[i].Dispose();   // the mesh holds its own copy of the arrays
            meshArrays[i] = null;
        }
        var baked = BakedCopy(Live != null ? StandIn(mb, m) : mb.CharacterMaterial(m));
        if (baked == null)
        {
            // refused part-way: the texture, the meshes already made and the arrays not yet used are let go now (they
            // were dropped unreleased, kept by their wrappers until the collector ran)
            Refused = $"mesh {m.Name}: no character material";
            mesh.Dispose();
            Release();
            return false;
        }
        mesh.SurfaceSetMaterial(0, baked);
        mesh.CustomAabb = Bounds;
        Meshes[i] = mesh;
        ActorPick.Register(mesh, m);   // the hit pick reads the model mesh a baked mesh draws
        return true;
    }

    /// <summary>A copy of <paramref name="m"/> in the BAKED_SKIN form with this bake's texture (one per source material);
    /// null when it is not a character or glow material.</summary>
    public ShaderMaterial BakedCopy(Material m)
    {
        if (m is not ShaderMaterial sm) return null;
        if (bakedCopies.TryGetValue(sm, out var c)) return c;
        if (ModelBuilder.IsBakedForm(sm.Shader)) return sm;
        c = NewBakedCopy(sm);
        return c == null ? null : bakedCopies[sm] = c;
    }

    /// <summary><see cref="BakedCopy"/> not kept by the bake: a copy of one instance's own material (a dyed or tinted one),
    /// which the caller disposes when the instance leaves the bake; <paramref name="m"/> itself when it is in a baked form
    /// already, null when it is not a character or glow material.</summary>
    public ShaderMaterial BakedCopyOwn(Material m)
    {
        if (m is not ShaderMaterial sm) return null;
        return ModelBuilder.IsBakedForm(sm.Shader) ? sm : NewBakedCopy(sm);
    }

    ShaderMaterial NewBakedCopy(ShaderMaterial sm)
    {
        var form = ModelBuilder.BakedForm(sm.Shader);
        if (form == null) return null;
        var c = MaterialCopy.Of(sm);
        c.Shader = form;
        ModelBuilder.InstanceMaterialMade(form, true);
        // one Variant of the texture for every copy (one made a call is a tracked wrapper the finalizer frees)
        if (textureVar.VariantType == Variant.Type.Nil && Texture != null) textureVar = Texture;
        else if (Live != null) textureVar = NativePoses.Texture;
        c.SetShaderParameter(BakeTex, textureVar);
        c.SetShaderParameter(BakeLo, Lo);
        c.SetShaderParameter(BakeSpan, Span);
        c.SetShaderParameter(BakeWidth, Width);
        c.SetShaderParameter(BakeBlockRows, BlockRows);
        return c;
    }

    Variant textureVar;

    static readonly StringName BakeTex = "bake_tex", BakeLo = "bake_lo", BakeSpan = "bake_span", BakeWidth = "bake_width", BakeBlockRows = "bake_block_rows";
    static readonly NodePath NoSkeleton = new(""), PlayerPath = "Model/AnimationPlayer";

    /// <summary>
    /// Puts a visual <see cref="ModelBuilder.Build"/> made of this model on the baked route: each mesh this bake covers and its
    /// glow and shadow twins draw the baked mesh with the baked materials, with no skin, under the skeleton node with no
    /// offset, and the bake's bound. A rigid mesh's bone attachment becomes a plain node of the same name (a sequence's
    /// alpha track keeps its path), so it no longer follows the skeleton; the bake moves its vertices by its bone, and its
    /// alpha sort bound follows that bone (<see cref="CharacterAlphaSort.Rebox(MeshInstance3D, Skeleton3D, int, Transform3D)"/>).
    /// <paramref name="stopPlayer"/>: the AnimationPlayer
    /// is left inactive (else it stays the clock of the instance, <see cref="BakedPlayer.Mirror"/>). Returns the player of the
    /// instance.
    /// </summary>
    public BakedPlayer Apply(Node3D root, bool stopPlayer = false) => Apply(root, stopPlayer, null);

    /// <param name="live">the body's place in the engine's poses, for a live model (<see cref="Live"/>)</param>
    internal BakedPlayer Apply(Node3D root, bool stopPlayer, NativePoses.Slot live)
    {
        var skel = root.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        var all = new List<MeshInstance3D>();
        Collect(skel, all);
        var index = new Dictionary<Mesh, int>();
        foreach (var mi in all)
            if (mi.HasMeta(ModelBuilder.MeshIndexMeta) && mi.Mesh != null) index[mi.Mesh] = mi.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32();
        var rids = new List<Rid>();
        List<Rid> free = null;
        List<(MeshInstance3D, int)> hung = null;
        var drawn = new List<MeshInstance3D>();
        foreach (var g in all)
        {
            if (g.Mesh == null || !index.TryGetValue(g.Mesh, out int i) || (uint)i >= (uint)Meshes.Length || Meshes[i] == null) continue;
            g.Mesh = Meshes[i];
            ActorPick.MeshesSet++;
            g.Skin = null;
            g.Skeleton = NoSkeleton;
            if (g.MaterialOverride != null) g.MaterialOverride = BakedCopy(g.MaterialOverride) ?? g.MaterialOverride;
            for (int s = 0; s < g.GetSurfaceOverrideMaterialCount(); s++)
                if (g.GetSurfaceOverrideMaterial(s) is { } o) g.SetSurfaceOverrideMaterial(s, BakedCopy(o) ?? o);
            if (g.HasMeta(NodeFade.Meta) && ModelBuilder.BakedForm(g.GetMeta(NodeFade.Meta).As<Shader>()) is { } fade) g.SetMeta(NodeFade.Meta, fade);
            if (g.GetParent() is BoneAttachment3D att && att.GetParent() == skel) Unhook(skel, att);
            g.Transform = Transform3D.Identity;
            g.CustomAabb = Bounds;
            // a rigid mesh is drawn at its bone times its transform under the bone (its entry, Palette); the skeleton's
            // bones are the model's in order (ModelBuilder.AddBones)
            var m = Data.Meshes[i];
            if (!m.Skinned && m.ParentBone >= 0) CharacterAlphaSort.Rebox(g, skel, m.ParentBone, ModelBuilder.ToGodot(m.Local));
            else CharacterAlphaSort.Rebox(g);
            bool own = FreeMesh(i);
            (own ? free ??= new List<Rid>() : rids).Add(g.GetInstance());
            if (own && MeshUnder(i) is >= 0 and var on) (hung ??= new List<(MeshInstance3D, int)>()).Add((g, on));
            drawn.Add(g);
        }
        if (stopPlayer && root.GetNodeOrNull<AnimationPlayer>(PlayerPath) is { } player) player.Active = false;
        var made = live != null ? new BakedPlayer(this, rids.ToArray(), live, drawn) : new BakedPlayer(this, rids.ToArray(), free?.ToArray(), hung?.ToArray());
        foreach (var g in drawn) BakedPlayer.Owners.AddOrUpdate(g, made);
        return made;
    }

    /// <summary>Marks the BAKED_SKIN forms <see cref="Apply"/> would give <paramref name="root"/>'s meshes (their materials,
    /// overrides and fade forms) to be warmed with the load (<see cref="ModelBuilder.WantBakedForm"/>).</summary>
    public static void WantForms(Node3D root)
    {
        if (root.GetNodeOrNull<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}") is not { } skel) return;
        var all = new List<MeshInstance3D>();
        Collect(skel, all);
        foreach (var g in all)
        {
            if (g.Mesh is { } mesh && mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is ShaderMaterial own) ModelBuilder.WantBakedForm(own.Shader);
            if (g.MaterialOverride is ShaderMaterial o) ModelBuilder.WantBakedForm(o.Shader);
            for (int s = 0; s < g.GetSurfaceOverrideMaterialCount(); s++)
                if (g.GetSurfaceOverrideMaterial(s) is ShaderMaterial so) ModelBuilder.WantBakedForm(so.Shader);
            if (g.HasMeta(NodeFade.Meta)) ModelBuilder.WantBakedForm(g.GetMeta(NodeFade.Meta).As<Shader>());
            // a glow twin's fade on the bake draws the fade form of its baked copy (NodeFade.LinkGlow)
            if (g.HasMeta(NodeFade.Glow) && g.MaterialOverride is ShaderMaterial go)
                ModelBuilder.WantGlowFadeForm(ModelBuilder.GlowFadeForm(ModelBuilder.BakedForm(go.Shader), g.GetMeta(NodeFade.Glow).AsBool()));
        }
    }

    /// <summary>Puts a plain node of <paramref name="att"/>'s name, at the skeleton's origin, in its place with its children.</summary>
    static void Unhook(Skeleton3D skel, BoneAttachment3D att)
    {
        var plain = new Node3D { Name = att.Name };
        int at = att.GetIndex();
        skel.RemoveChild(att);
        while (att.GetChildCount() > 0)
        {
            var c = att.GetChild(0);
            att.RemoveChild(c);
            plain.AddChild(c);
        }
        skel.AddChild(plain);
        skel.MoveChild(plain, at);
        att.Free();
    }

    /// <summary>The model's own meshes under its skeleton. A node with a skeleton of its own hung there (a model-built effect
    /// on a bone or a dummy, there when a body moves to the bake after its build) is not the model's: its meshes carry their
    /// own model's mesh indices and stay as they are.</summary>
    internal static void Collect(Node n, List<MeshInstance3D> to)
    {
        for (int i = 0; i < n.GetChildCount(); i++)
        {
            var c = n.GetChild(i);
            if (c is Skeleton3D) continue;
            if (c is MeshInstance3D mi) to.Add(mi);
            Collect(c, to);
        }
    }

    /// <summary>Bone <paramref name="bone"/>'s skeleton-space transform at a fractional row (the frame pair
    /// <see cref="BakedPlayer.Frames"/> gives), from the texture's values as the shader reads them: its entry's transform
    /// times the entry's inverse bind.</summary>
    public Transform3D BoneAt(int bone, int rowA, int rowB, float frac)
    {
        int e = BoneEntry[bone];
        return Compose(EntryPose(e, rowA, rowB, frac)) * inverseBind[e];
    }

    /// <summary>Entry <paramref name="entry"/> at a fractional row as the shader reads it (rotation, translation, scale).</summary>
    public (Quaternion Q, Vector3 T, float S) EntryPose(int entry, int rowA, int rowB, float frac)
    {
        var a = Decoded(rowA, entry);
        if (frac <= 0 || rowB == rowA) return a;
        var b = Decoded(rowB, entry);
        return Blend(a.Q, a.T, a.S, b.Q, b.T, b.S, frac);
    }

    /// <summary>The inverse of entry <paramref name="entry"/>'s bind (entry * it = the bone's skeleton-space transform).</summary>
    public Transform3D InverseBindOf(int entry) => inverseBind[entry];

    /// <summary>The entries' (<see cref="PickBoundStride"/> floats each) and their bound's place.</summary>
    public const int PickBoundStride = 7;

    /// <summary>
    /// Per entry, where clip <paramref name="c"/> can put it, made on the first ask and kept with the clip: the box of the
    /// entry's translation over the clip's rows (lo xyz, hi xyz) and its largest scale. Between two rows the translation runs
    /// on the screw arc the blend draws, which leaves the chord by at most half its length while the turn stays under half a
    /// circle: the box is grown by half the longest step. A point at <c>u</c> under the entry (entry * u) is thus within
    /// the box grown by the scale times |u| at any time of the clip. An entry of the nif's own controllers takes the free clip's
    /// rows, whatever clip plays.
    /// </summary>
    public float[] PickBounds(Clip c)
    {
        if (c.PickBound != null) return c.PickBound;
        int ne = Entries.Count;
        var r = new float[ne * PickBoundStride];
        for (int e = 0; e < ne; e++)
        {
            var of = FreeBone != null && FreeBone[Entries[e].Bone] ? Clips[FreeSeq] : c;
            int last = Math.Max(of.Frames - 1, 0);
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = -lo;
            float smax = 0, step = 0;
            Vector3 was = default;
            for (int f = 0; f <= last; f++)
            {
                var p = Decoded(of.Row + f, e);
                lo = lo.Min(p.T); hi = hi.Max(p.T);
                smax = Math.Max(smax, Math.Abs(p.S));
                if (f > 0) step = Math.Max(step, was.DistanceTo(p.T));
                was = p.T;
            }
            float pad = step * 0.5f + 1e-3f;
            int at = e * PickBoundStride;
            r[at] = lo.X - pad; r[at + 1] = lo.Y - pad; r[at + 2] = lo.Z - pad;
            r[at + 3] = hi.X + pad; r[at + 4] = hi.Y + pad; r[at + 5] = hi.Z + pad;
            r[at + 6] = smax;
        }
        return c.PickBound = r;
    }

    public static Transform3D Compose((Quaternion Q, Vector3 T, float S) p) => new(new Basis(p.Q).Scaled(new Vector3(p.S, p.S, p.S)), p.T);

    /// <summary>Entry <paramref name="entry"/> at a row as the shader decodes it: rotation, translation, scale.</summary>
    (Quaternion Q, Vector3 T, float S) Decoded(int row, int entry)
    {
        int block = row / BlockRows, y = row - block * BlockRows;
        long at = ((long)y * TexWidth + block * Width + entry * 2) * 4;
        var d = texels;
        const float k = 1f / 65535f;
        var q = new Quaternion(d[at] * k * 2 - 1, d[at + 1] * k * 2 - 1, d[at + 2] * k * 2 - 1, d[at + 3] * k * 2 - 1).Normalized();
        var t = new Vector3(Lo.X + d[at + 4] * k * Span.X, Lo.Y + d[at + 5] * k * Span.Y, Lo.Z + d[at + 6] * k * Span.Z);
        return (q, t, (d[at + 7] * k * 2 - 1) * Span.W);
    }

    /// <summary>Two poses (rotation, translation, uniform scale) blended as the shader blends them: the rotation and the
    /// translation as a dual quaternion (a screw motion: a bone turning about a joint stays on the arc where a blend of the
    /// translations cuts across it), the scale linearly.</summary>
    public static (Quaternion Q, Vector3 T, float S) Blend(Quaternion qa, Vector3 ta, float sa, Quaternion qb, Vector3 tb, float sb, float w)
    {
        if (qa.Dot(qb) < 0) qb = -qb;
        // the dual part, twice over (t q): the half cancels in t = 2 d q*
        var da = new Quaternion(ta.X, ta.Y, ta.Z, 0) * qa;
        var db = new Quaternion(tb.X, tb.Y, tb.Z, 0) * qb;
        var q = qa * (1 - w) + qb * w;
        var d = da * (1 - w) + db * w;
        float inv = 1f / q.Length();
        q *= inv; d *= inv;
        var t = d * new Quaternion(-q.X, -q.Y, -q.Z, q.W);
        return (q, new Vector3(t.X, t.Y, t.Z), sa + (sb - sa) * w);
    }

    /// <summary>Entry <paramref name="entry"/>'s skinning transform at a row as the shader decodes it from the texture
    /// (the quantized values), for the checks.</summary>
    public Transform3D EntryFromTexture(int row, int entry)
    {
        var (q, t, s) = Decoded(row, entry);
        return new Transform3D(new Basis(q).Scaled(new Vector3(s, s, s)), t);
    }

    /// <summary>Entry <paramref name="entry"/>'s skinning transform at a row before quantization (<see cref="KeepPoses"/>).</summary>
    public Transform3D EntryAt(int row, int entry) => PoseOf(srcPoses ?? poses, ((long)row * Entries.Count + entry) * 8);

    /// <summary>Entry <paramref name="entry"/>'s skinning transform at a row as the cache reads it back, before the texture's
    /// quantization (<see cref="KeepPoses"/>).</summary>
    public Transform3D EntryRead(int row, int entry) => PoseOf(poses, ((long)row * Entries.Count + entry) * 8);

    /// <summary>Drops the pre-quantization table (kept for the checks only).</summary>
    public void DropPoses() { poses = srcPoses = null; }

    // bake-form: begin
    // ---- the cache's body ------------------------------------------------------------------------------------------

    /// <summary>The bake's values as the cache's body (what <see cref="Deserialize"/> reads back; no texture or mesh): the
    /// palette and the clips as they are, the frames as <see cref="BoneTrackCodec"/>'s body.</summary>
    public byte[] Serialize()
    {
        var ms = new System.IO.MemoryStream();
        using (var w = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Version);
            w.Write(Refused ?? "");
            if (Refused == null)
            {
                w.Write(Data.Bones.Count); w.Write(Data.Meshes.Count);
                w.Write(PaletteCount);
                foreach (var v in new[] { Bounds.Position, Bounds.Size }) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
                w.Write(Clips.Count);
                foreach (var c in Clips.Values.OrderBy(c => c.Row)) { w.Write(c.SeqId); w.Write(c.Row); w.Write(c.Frames); w.Write(c.Loop); w.Write(c.Duration); }
                w.Write(Entries.Count);
                foreach (var (bone, bind) in Entries)
                {
                    w.Write(bone);
                    for (int r = 0; r < 3; r++) { var col = bind.Basis[r]; w.Write(col.X); w.Write(col.Y); w.Write(col.Z); }
                    w.Write(bind.Origin.X); w.Write(bind.Origin.Y); w.Write(bind.Origin.Z);
                }
                foreach (int b in BoneEntry) w.Write(b);
                w.Write(FreeBone != null);
                if (FreeBone != null) for (int b = 0; b < FreeBone.Length; b++) { w.Write(FreeBone[b]); w.Write(FreeUnder[b]); }
                foreach (var map in MeshEntries)
                {
                    w.Write(map?.Length ?? -1);
                    if (map != null) foreach (int e in map) w.Write(e);
                }
                w.Write(track.Length);
                w.Write(track);
            }
        }
        return ms.ToArray();
    }

    /// <summary>The cache reads' scratch arrays (<see cref="Deserialize"/>): at most two of a size kept, a bigger one than
    /// 32 MB not kept.</summary>
    static readonly ArrayPool<float> ReadBuffers = ArrayPool<float>.Create(8 << 20, 2);

    /// <summary>A bake read back from <see cref="Serialize"/>'s body for <paramref name="md"/>; null when the body is not one
    /// of this <see cref="Version"/> or does not fit the model. <see cref="Finish"/> makes its texture and meshes.</summary>
    public static AnimBake Deserialize(ModelData md, byte[] body)
    {
        try
        {
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(body));
            if (r.ReadInt32() != Version) return null;
            var b = new AnimBake(md);
            string refused = r.ReadString();
            if (refused.Length > 0) { b.Refused = refused; return b; }
            if (r.ReadInt32() != md.Bones.Count || r.ReadInt32() != md.Meshes.Count) return null;
            b.PaletteCount = r.ReadInt32();
            Vector3 V3() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            b.Bounds = new Aabb(V3(), V3());
            int nc = r.ReadInt32();
            for (int k = 0; k < nc; k++)
            {
                var c = new Clip { SeqId = r.ReadInt32(), Row = r.ReadInt32(), Frames = r.ReadInt32(), Loop = r.ReadInt32(), Duration = r.ReadSingle() };
                if (c.Row != b.Rows || c.Frames < 1) return null;
                b.Clips[c.SeqId] = c;
                b.Rows += c.Frames;
            }
            int ne = r.ReadInt32();
            for (int k = 0; k < ne; k++)
            {
                int bone = r.ReadInt32();
                var basis = new Basis(V3(), V3(), V3());
                b.Entries.Add((bone, new Transform3D(basis, V3())));
            }
            b.BoneEntry = new int[md.Bones.Count];
            for (int k = 0; k < b.BoneEntry.Length; k++) b.BoneEntry[k] = r.ReadInt32();
            if (r.ReadBoolean())
            {
                b.FreeBone = new bool[md.Bones.Count];
                b.FreeUnder = new int[md.Bones.Count];
                for (int k = 0; k < b.FreeBone.Length; k++)
                {
                    b.FreeBone[k] = r.ReadBoolean();
                    b.FreeUnder[k] = r.ReadInt32();
                    if (b.FreeUnder[k] < -1 || b.FreeUnder[k] >= md.Bones.Count) return null;
                }
                if (!b.Clips.ContainsKey(FreeSeq)) return null;
            }
            b.MeshEntries = new int[md.Meshes.Count][];
            for (int k = 0; k < md.Meshes.Count; k++)
            {
                int n = r.ReadInt32();
                if (n < 0) continue;
                var map = b.MeshEntries[k] = new int[n];
                for (int j = 0; j < n; j++) map[j] = r.ReadInt32();
            }
            int nt = r.ReadInt32();
            var track = r.ReadBytes(nt);
            if (track.Length != nt || r.BaseStream.Position != body.Length) return null;
            b.Width = ne * 2;
            if (!b.BindForms()) return null;
            // the decoded bones and the entry poses are read once, into the texels: reused buffers (a big model's are
            // megabytes each, read on every field load), unless the checks keep the poses
            var g = BoneTrackCodec.Decode(track, b.Parents(), ParentFirst(md), b.Rows, b.ClipRows(), ReadBuffers);
            if (g == null) return null;
            b.track = track;
            try { b.poses = b.EntryPoses(g, KeepPoses ? null : ReadBuffers); }
            finally { ReadBuffers.Return(g); }
            try { b.Encode(); }
            finally
            {
                if (!KeepPoses) { ReadBuffers.Return(b.poses); b.poses = null; }
            }
            if (b.Refused != null) return null;
            b.InverseBinds();
            return b;
        }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }
    // bake-form: end
}

/// <summary>The clock the baked route plays on: ms2_anim_clock, set once per frame, wrapped at <see cref="Wrap"/> seconds.</summary>
public static class AnimClock
{
    public const double Wrap = 4096.0;
    static readonly StringName Name = "ms2_anim_clock";
    /// <summary>Seconds since the start, not wrapped.</summary>
    public static double Now { get; private set; }

    public static void Advance(double dt) => Set(Now + dt);

    static ulong ticked = ulong.MaxValue;
    /// <summary>The frame's step, once per process frame however many layers call it (the players' delta).</summary>
    public static void Tick(double dt)
    {
        ulong f = Engine.GetProcessFrames();
        if (f == ticked) return;
        ticked = f;
        Advance(dt);
    }

    public static void Set(double now)
    {
        Now = now;
        RenderingServer.GlobalShaderParameterSet(Name, (float)(now % Wrap));
        NativePoses.Clock(now);
    }
}

/// <summary>
/// One instance's clip state on the baked route: what AnimationPlayer.Play (with a cross-fade), SpeedScale, Seek and a queued
/// idle do on the skeleton route, as the three instance uniforms of ms2_bake_skin. The fading-out clip goes on playing at the
/// same speed through the fade, as the player's does; a speed change scales the fade's length as the player's does.
/// </summary>
public sealed partial class BakedPlayer
{
    readonly AnimBake bake;
    readonly Rid[] rids;
    // the meshes the nif's own controllers move, drawn by that clip from freeAt on whatever plays (null for none)
    readonly Rid[] freeRids;
    readonly AnimBake.Clip freeClip;
    double freeAt;
    // those of them on a bone the sequences move: each mesh, that bone and the inverse of its pose in the free clip's rows
    readonly (MeshInstance3D Mesh, int Bone, Transform3D Back)[] hung;
    AnimBake.Clip cur, prev;
    // a clip's frame position: phase + rate * (now - t0), rate in frames per second
    double phaseA, t0A, phaseB, t0B, fadeStart, fadeLen;
    float speed = 1f;
    // the fading-out clip's own speed: the shown clip's, except after a held destination's Mirror, where it plays on at the
    // speed it had (prevPlaysOn)
    float prevSpeed = 1f;
    bool prevPlaysOn;
    // the loop each clip plays with (the player's loop mode, which may differ from the clip's own)
    int curLoop, prevLoop;
    AnimBake.Clip queued;
    static readonly StringName A = "bake_a", B = "bake_b", T = "bake_t";
    // the copies drawn over these meshes (the interact outline, FieldInteractDraws), allocated by the first one, and the values last pushed
    List<MeshInstance3D> twins, freeTwins;
    Vector4 lastA, lastB, lastT;
    bool pushed;

    /// <param name="free">the instances the nif's own controllers move (<see cref="AnimBake.FreeBone"/>), not in
    /// <paramref name="rids"/>; null for none</param>
    /// <param name="hung">those of <paramref name="free"/> on a bone the sequences move, with it (<see cref="AnimBake.FreeUnder"/>)</param>
    public BakedPlayer(AnimBake bake, Rid[] rids, Rid[] free = null, (MeshInstance3D Mesh, int Bone)[] hung = null)
    {
        this.bake = bake; this.rids = rids;
        if (bake?.FreeBone == null || !bake.Clips.TryGetValue(AnimBake.FreeSeq, out freeClip)) return;
        freeRids = free;
        if (hung != null) this.hung = Array.ConvertAll(hung, h => (h.Mesh, h.Bone, Back(h.Bone)));
        freeAt = AnimClock.Now - FreeControllers.At(freeClip.Duration, freeClip.Loop, AnimClock.Now);
        PushFree();
    }

    /// <summary>A body of a live model at its place <paramref name="slot"/> in the engine's poses.</summary>
    internal BakedPlayer(AnimBake bake, Rid[] rids, NativePoses.Slot slot, List<MeshInstance3D> meshes)
    {
        this.bake = bake; this.rids = rids; this.slot = slot;
        StartLive(meshes);
    }

    /// <summary>The free clip's values on its meshes and their copies: it plays at its own speed from <see cref="freeAt"/>.</summary>
    void PushFree()
    {
        if (freeRids != null) foreach (var r in freeRids) WriteFree(r);
        if (freeTwins == null) return;
        for (int i = freeTwins.Count - 1; i >= 0; i--)
            if (GodotObject.IsInstanceValid(freeTwins[i])) WriteFree(freeTwins[i].GetInstance());
            else freeTwins.RemoveAt(i);
    }

    void WriteFree(Rid r) => Write(r, new Vector4(freeClip.Row * 4 + freeClip.Loop, freeClip.Frames, 0f, freeClip.Fps), new Vector4(0, 1, 0, 0),
        new Vector4(Wrapped(freeAt), 0, 0, 0));

    /// <summary>From the pose the free clip's rows hold bone <paramref name="bone"/> at back to the skeleton's origin.</summary>
    Transform3D Back(int bone) => bake.BoneAt(bone, freeClip.Row, freeClip.Row, 0f).AffineInverse();

    /// <summary>Puts the meshes of the nif's own controllers that hang from a bone the sequences move where that bone is at
    /// <paramref name="now"/>. Their vertices are the free clip's, whose rows hold the bone still.</summary>
    void Follow(double now)
    {
        if (hung == null || cur == null) return;
        foreach (var (mesh, bone, back) in hung)
            if (GodotObject.IsInstanceValid(mesh)) mesh.Transform = BoneGlobal(bone, now) * back;
    }

    /// <summary>The free clip goes on from <paramref name="position"/> seconds of it (a body that played it on its skeleton
    /// until now).</summary>
    public void FreeFrom(double position)
    {
        if (freeClip == null) return;
        freeAt = AnimClock.Now - position;
        PushFree();
    }

    double FreePhase(double now) => freeClip.Fps * (now - freeAt);

    public AnimBake Bake => bake;
    public AnimBake.Clip Current => cur;
    public float Speed => speed;
    /// <summary>The instance uniform writes made (for the bench).</summary>
    public static long Writes;

    double RateOf(AnimBake.Clip c) => c == null ? 0 : speed * c.Fps;
    double PrevRate => prev == null ? 0 : prevSpeed * prev.Fps;

    /// <summary>Plays clip <paramref name="seqId"/> from its start at <paramref name="now"/> (unless it is the one playing and
    /// <paramref name="restart"/> is off), fading over <paramref name="fade"/> seconds of clip time from the one playing;
    /// <paramref name="then"/>: the clip that follows a clip that holds (the queued idle). False without that clip.</summary>
    public bool Play(int seqId, double now, float fade = 0.12f, float speedScale = 1f, bool restart = false, int then = -1)
    {
        if (!bake.TryClip(seqId, out var clip)) return false;
        queued = then >= 0 && bake.TryClip(then, out var q) && q != clip ? q : null;
        if (clip == cur && !restart) { SetSpeed(speedScale, now); return true; }
        if (cur != null && fade > 0)
        {
            prev = cur; prevLoop = curLoop; phaseB = PhaseA(now); t0B = now;
            fadeStart = now; fadeLen = fade / Math.Max(speedScale, 1e-3f);
        }
        else { prev = null; fadeLen = 0; }
        speed = speedScale; prevSpeed = speedScale; prevPlaysOn = false;
        cur = clip; curLoop = clip.Loop; phaseA = 0; t0A = now;
        Push();
        return true;
    }

    public void SetSpeed(float s, double now)
    {
        if (s == speed) return;
        phaseA = PhaseA(now); t0A = now;
        if (prev != null) { phaseB = PhaseB(now); t0B = now; }
        if (fadeLen > 0)
        {
            double w = Math.Clamp((now - fadeStart) / fadeLen, 0, 1);
            double len = fadeLen * speed / Math.Max(s, 1e-3f);
            fadeStart = now - w * len; fadeLen = len;
        }
        speed = s; prevSpeed = s; prevPlaysOn = false;
        Push();
    }

    double PhaseA(double now) => phaseA + RateOf(cur) * (now - t0A);
    double PhaseB(double now) => phaseB + PrevRate * (now - t0B);

    /// <summary>Per frame: a held clip at its end goes on to the queued clip with no fade (AnimationPlayer.Queue), and a long
    /// run is re-based before the clock's wrap. True when a clip ended.</summary>
    public bool Update(double now)
    {
        // whole passes of the free clip are taken off before the clock's wrap: the pose does not change
        if (freeClip != null && now - freeAt > 1000.0 && freeClip.Duration > 0)
        {
            double pass = freeClip.Duration * (freeClip.Loop == AnimBake.LoopPingPong ? 2 : 1);
            freeAt = freeClip.Loop == AnimBake.LoopHold ? now - pass : freeAt + Math.Floor((now - freeAt) / pass) * pass;
            PushFree();
        }
        if (cur == null) return false;
        bool ended = Step(now);
        Follow(now);
        return ended;
    }

    bool Step(double now)
    {
        if (queued != null && curLoop == AnimBake.LoopHold && speed > 0)
        {
            double end = t0A + (cur.Frames - 1 - phaseA) / RateOf(cur);
            if (now >= end)
            {
                var next = queued; queued = null;
                prev = null; fadeLen = 0;
                cur = next; curLoop = next.Loop; phaseA = 0; t0A = end;
                Push();
                return true;
            }
        }
        if (now - t0A > 1000.0)
        {
            double last = Math.Max(cur.Frames - 1, 1);
            double p = PhaseA(now);
            phaseA = curLoop == AnimBake.LoopHold ? Math.Min(p, last) : p % (2 * last);
            t0A = now;
            if (fadeLen > 0 && now - fadeStart >= fadeLen) { prev = null; fadeLen = 0; }
            Push();
        }
        return false;
    }

    static float Wrapped(double t) => (float)(((t % AnimClock.Wrap) + AnimClock.Wrap) % AnimClock.Wrap);

    void Push()
    {
        posedAt = double.NaN;
        if (slot != null) { PushLive(); return; }
        var a = new Vector4(cur.Row * 4 + curLoop, cur.Frames, (float)phaseA, (float)RateOf(cur));
        var b = prev == null ? new Vector4(0, 1, 0, 0) : new Vector4(prev.Row * 4 + prevLoop, prev.Frames, (float)phaseB, (float)PrevRate);
        var t = new Vector4(Wrapped(t0A), Wrapped(t0B), Wrapped(fadeStart), prev == null ? 0f : (float)fadeLen);
        lastA = a; lastB = b; lastT = t; pushed = true;
        Follow(AnimClock.Now);
        foreach (var r in rids) Write(r, a, b, t);
        if (twins == null) return;
        // a copy freed with its model (an outline whose end never came) is dropped here
        for (int i = twins.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(twins[i])) { twins.RemoveAt(i); continue; }
            Write(twins[i].GetInstance(), a, b, t);
        }
    }

    static void Write(Rid r, Vector4 a, Vector4 b, Vector4 t)
    {
        RenderingServer.InstanceGeometrySetShaderParameter(r, A, a);
        RenderingServer.InstanceGeometrySetShaderParameter(r, B, b);
        RenderingServer.InstanceGeometrySetShaderParameter(r, T, t);
        Writes += 3;
    }

    /// <summary>The instance each baked mesh belongs to (weak: it goes with the mesh).</summary>
    public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshInstance3D, BakedPlayer> Owners = new();

    /// <summary>The copy <paramref name="twin"/> the interact outline (FieldInteractDraws) made for <paramref name="mesh"/>, one of this
    /// instance's meshes: it draws the baked material, whose pose is in the instance's own values, so it takes the pose last
    /// pushed at once and each push after. Nothing for a mesh of another instance.</summary>
    public void TwinAdded(Rid mesh, MeshInstance3D twin)
    {
        if (freeRids != null && System.Array.IndexOf(freeRids, mesh) >= 0)
        {
            freeTwins ??= new List<MeshInstance3D>(2);
            if (!freeTwins.Contains(twin)) freeTwins.Add(twin);
            WriteFree(twin.GetInstance());
            return;
        }
        if (System.Array.IndexOf(rids, mesh) < 0) return;
        twins ??= new List<MeshInstance3D>(2);
        if (!twins.Contains(twin)) twins.Add(twin);
        if (pushed) Write(twin.GetInstance(), lastA, lastB, lastT);
    }

    /// <summary>The outline's end drops <paramref name="twin"/> (FieldInteractDraws).</summary>
    public void TwinRemoved(MeshInstance3D twin) { twins?.Remove(twin); freeTwins?.Remove(twin); }

    /// <summary>The copies held (for the checks).</summary>
    public int TwinCount => (twins?.Count ?? 0) + (freeTwins?.Count ?? 0);

    /// <summary>The row pair and the fraction between them of clip <paramref name="c"/> at phase <paramref name="p"/> (frames
    /// of the clip's rate), wrapped, held or mirrored by <paramref name="loop"/> (as the shader's bake_frames).</summary>
    public static (int A, int B, float F) Frames(AnimBake.Clip c, int loop, double p)
    {
        double last = Math.Max(c.Frames - 1, 0);
        if (last <= 0) p = 0;
        else if (loop == AnimBake.LoopRepeat) p = ((p % last) + last) % last;
        else if (loop == AnimBake.LoopHold) p = Math.Clamp(p, 0, last);
        else { double q = ((p % (2 * last)) + 2 * last) % (2 * last); p = last - Math.Abs(q - last); }
        int f0 = (int)Math.Floor(p);
        return (c.Row + f0, c.Row + (int)Math.Min(f0 + 1, last), (float)(p - f0));
    }

    /// <summary>The clip changed from is still fading out at <paramref name="now"/>.</summary>
    public bool Fading(double now) => prev != null && fadeLen > 0 && now - fadeStart < fadeLen;

    /// <summary>The fade at <paramref name="now"/> (for the checks): the clip fading out, its position in seconds and the
    /// playing clip's weight; no clip outside a fade.</summary>
    public (AnimBake.Clip Prev, double PrevSec, double W) FadeAt(double now)
    {
        if (!Fading(now)) return (null, 0, 1);
        var (b0, _, bf) = Frames(prev, prevLoop, PhaseB(now));
        return (prev, (b0 - prev.Row + bf) / Math.Max(prev.Fps, 1e-3f), Math.Clamp((now - fadeStart) / fadeLen, 0, 1));
    }

    /// <summary>The frame pair of the playing clip at <paramref name="now"/>.</summary>
    public (int A, int B, float F) FramesAt(double now) => Frames(cur, curLoop, PhaseA(now));

    /// <summary>True when a clip is playing and <paramref name="bone"/> is in the bake's bone table (guards <see cref="BoneGlobal"/> before the first Play/Mirror).</summary>
    public bool CanPoseBone(int bone) => cur != null && bake != null && (uint)bone < (uint)bake.BoneEntry.Length;

    /// <summary>Whether <paramref name="bone"/> is posed by the free clip (<see cref="AnimBake.FreeBone"/>).</summary>
    public bool Free(int bone) => freeClip != null && bake.FreeBone[bone];

    /// <summary>Bone <paramref name="bone"/>'s skeleton-space transform at <paramref name="now"/>, the fade included (as the
    /// shader blends: the two clips' transforms, not their local poses; <see cref="AnimBake.Blend"/>).</summary>
    public Transform3D BoneGlobal(int bone, double now)
    {
        if (!CanPoseBone(bone)) return Transform3D.Identity;
        if (slot != null) return LiveBone(bone, now);
        int e = bake.BoneEntry[bone];
        if (Free(bone))
        {
            var (f0, f1, ff) = Frames(freeClip, freeClip.Loop, FreePhase(now));
            var own = AnimBake.Compose(bake.EntryPose(e, f0, f1, ff)) * bake.InverseBindOf(e);
            return bake.FreeUnder[bone] is >= 0 and var on ? BoneGlobal(on, now) * Back(on) * own : own;
        }
        var (a0, a1, af) = Frames(cur, curLoop, PhaseA(now));
        var x = bake.EntryPose(e, a0, a1, af);
        if (prev != null && fadeLen > 0)
        {
            double w = Math.Clamp((now - fadeStart) / fadeLen, 0, 1);
            if (w < 1)
            {
                var (b0, b1, bf) = Frames(prev, prevLoop, PhaseB(now));
                var y = bake.EntryPose(e, b0, b1, bf);
                x = AnimBake.Blend(y.Q, y.T, y.S, x.Q, x.T, x.S, (float)w);
            }
        }
        return AnimBake.Compose(x) * bake.InverseBindOf(e);
    }

    /// <summary>
    /// Mirrors an AnimationPlayer that stays the clock of the instance (its clips with no bone track): clip
    /// <paramref name="seqId"/> at <paramref name="posSec"/> seconds now, playing at <paramref name="speedScale"/> (or held
    /// when <paramref name="playing"/> is off). A clip other than the one shown fades in over <paramref name="fade"/> seconds
    /// of clip time; the same clip only takes the position and speed. <paramref name="held"/>: the clip is held at its position
    /// while the player's clock runs at <paramref name="speedScale"/> (a BLEND's TRANSDEST destination, RemotePc.PlayBlended):
    /// the clip fading out plays on at the speed it had, as the source eases out while playing at its own sequence frequency
    /// (m_fFrequency is per sequence, NiControllerSequence.cpp:738-745; the ease-out at :339-406), until the fade ends, a
    /// pause or another clip.
    /// False without that clip.
    /// </summary>
    public bool Mirror(int seqId, double posSec, float speedScale, bool playing, double now, float fade, int loop = -1, bool held = false)
    {
        if (!bake.TryClip(seqId, out var clip)) return false;
        queued = null;
        if (loop < 0) loop = clip.Loop;
        float s = playing ? speedScale : 0f;
        if (clip != cur)
        {
            if (cur != null && fade > 0)
            {
                prev = cur; prevLoop = curLoop; phaseB = PhaseA(now); t0B = now;
                fadeStart = now; fadeLen = fade / Math.Max(Math.Abs(speedScale), 1e-3f);
                prevSpeed = held ? speed : s; prevPlaysOn = held;
            }
            else { prev = null; fadeLen = 0; }
            cur = clip;
        }
        else
        {
            if (prev != null)
            {
                phaseB = PhaseB(now); t0B = now;
                if (!prevPlaysOn) prevSpeed = s;
                else if (!held && !playing) { prevSpeed = 0; prevPlaysOn = false; }   // a pause stops both
                else if (speed != 0 && s != 0) prevSpeed *= s / speed;                // a clock change scales both
            }
            if (fadeLen > 0 && speed != s && s != 0 && speed != 0)
            {
                double w = Math.Clamp((now - fadeStart) / fadeLen, 0, 1);
                double len = fadeLen * speed / s;
                fadeStart = now - w * len; fadeLen = len;
            }
            if (fadeLen > 0 && now - fadeStart >= fadeLen) { prev = null; fadeLen = 0; }
        }
        speed = s;
        curLoop = loop;
        phaseA = posSec * clip.Fps; t0A = now;
        Push();
        return true;
    }

    /// <summary>The skeleton <see cref="Pose"/> poses for this instance (the bones the CPU reads).</summary>
    public void Bind(Skeleton3D sk) => posed.AddOrUpdate(sk, this);

    /// <summary>The skeleton is no longer posed from a bake (its instance went back to the skeleton route).</summary>
    public static void Unbind(Skeleton3D sk) => posed.Remove(sk);

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Skeleton3D, BakedPlayer> posed = new();
    // the clock the skeleton was last posed at; NaN after a change of the clip state (Push)
    double posedAt = double.NaN;
    /// <summary>The skeleton poses made (for the checks).</summary>
    public static long Poses;

    /// <summary>The baked instance <paramref name="sk"/> is the skeleton of, else null.</summary>
    public static BakedPlayer Of(Skeleton3D sk) => sk != null && posed.TryGetValue(sk, out var p) ? p : null;

    /// <summary>
    /// Poses <paramref name="sk"/>'s bones from the bake at the clock when it is the skeleton of a baked instance (once per
    /// clock value and clip state, so a read before the frame's tick and one after it both get the pose drawn then): what
    /// reads a bone (an attachment, an effect dummy, a hit point) gets the pose the mesh is drawn at.
    /// False when the skeleton is not baked.
    /// </summary>
    public static bool Pose(Skeleton3D sk)
    {
        if (sk == null || !posed.TryGetValue(sk, out var p)) return false;
        double now = AnimClock.Now;
        if (p.posedAt == now || p.cur == null) return true;
        p.posedAt = now;
        p.PoseAll(sk, now);
        return true;
    }

    Transform3D[] globalsScratch;

    void PoseAll(Skeleton3D sk, double now)
    {
        int n = Math.Min(sk.GetBoneCount(), bake.BoneEntry.Length);
        var g = globalsScratch ??= new Transform3D[n];
        if (slot != null) { var l = LiveBones(now); for (int b = 0; b < n; b++) g[b] = l[b].Transform; }
        else for (int b = 0; b < n; b++) g[b] = BoneGlobal(b, now);
        for (int b = 0; b < n; b++)
        {
            int parent = sk.GetBoneParent(b);
            sk.SetBonePose(b, parent >= 0 && parent < n ? g[parent].AffineInverse() * g[b] : g[b]);
        }
        Poses++;
    }
}
