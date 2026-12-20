using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/anim_bake.tscn) of the baked npc animation (<see cref="AnimBake"/>, <see cref="BakedPlayer"/>,
/// <see cref="Settings.BakedNpcAnimation"/>).
/// <list type="bullet">
/// <item>The bake against the mixer: for each heavy boss model the data has, its bake is written to the cache's form and read
/// back (the same bytes again, the same texels, the body under a third of the texels' bytes), and every bone of every clip, at each of the bake's rows and halfway between them, is
/// where Skeleton3D.GetBoneGlobalPose puts it under the AnimationPlayer playing that clip built at the row rate.</item>
/// <item>The wiring: two npcs of one model in view, the first on the skeleton route, the second added with the setting on;
/// a third baked one out of view. The second's player holds clips with no bone track, its meshes draw the baked form at
/// the bake's box, and through the idle, a one-shot and the idle it queues, and death, its bones (the bake at the clock) are
/// the first's outside the cross-fades. The third stops out of view on its idle. An effect's bone read
/// (EffectAttach.FrameOf), a sequence read (NpcLayer.CurrentAnimation) and a node hung on a bone follow the bake. A
/// model-built effect hung on a body's bone keeps its own meshes when the body moves to the bake.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class AnimBakeCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    // Black Bean, Blue Rook, Celine, Stumpy, Kandura, Balrog, the Black Bean parade car (an eye node named with a colon)
    static readonly int[] Bench = { 23000101, 23000400, 21420102, 24000409, 23000082, 23090005, 23000097 };
    // the bake against the mixer, both at the clip's row rate: at the rows (units, degrees; the texels' 16-bit rounding)
    // and halfway between them, where the mixer blends each bone's own track and the bake the bone's skeleton-space
    // transform, the chord against the arc of a fast turn (positions as a share of the model's longest side)
    const double KeyPos = 0.15, KeyRot = 0.5, MidShare = 0.02, MidRot = 15.0;
    // the wiring: the second npc's bones against the first's, each frame outside the cross-fades; the first's mixer plays
    // its clips at 30 frames a second, the bake at its rows (up to 120 on a fast swing): between the 30 a second frames they
    // part by the same blend difference (a share of the model's longest side)
    const float PoseShare = 0.01f, PoseRot = 15f;
    float posePos;
    const int Old = 1, Baked = 2, Away = 3;

    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder mb;
    NpcLayer npcs;
    OffscreenAnimation gate;
    string attack, idle;
    int wired;
    NpcTable tableKept;
    int phase, frame, compared, over, hungBone = -1, reads;
    float phaseAt, changedAt;
    string lastOld, lastBaked;
    double worstPos, worstRot;
    string worstAt;
    BoneAttachment3D hungOld, hungBaked;

    public override void _Ready()
    {
        try
        {
            packs = PackSet.Shared(Settings.DataDir);
            mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            var table = tableKept = new NpcTable(packs);
            RoundTrips(table);
            Wiring(table);
            if (attack != null) Fresh(table);
        }
        catch (Exception e) { fails.Add(e.ToString()); npcs = null; }
        if (npcs == null) Finish();
    }

    // ---- the bake against the mixer --------------------------------------------------------------------------------

    void RoundTrips(NpcTable table)
    {
        var kfms = new Dictionary<string, string>();
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e).ToLowerInvariant()] = e;
        int models = 0;
        foreach (int id in Bench)
        {
            var row = table.Find(id);
            if (row?.Kfm == null || !kfms.TryGetValue(row.Kfm.ToLowerInvariant(), out var entry)) { GD.Print($"anim bake check: npc {id} not in this data, skipped"); continue; }
            RoundTrip(id, entry);
            models++;
        }
        if (models == 0) fails.Add("none of the bench models is in this data");
    }

    void RoundTrip(int npcId, string kfmEntry)
    {
        string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
        var kfm = KfmFile.Load(packs.Read(NpcArchive, kfmEntry));
        var md = mb.LoadModel(NpcArchive, $"{folder}/{kfm.Nif.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant()}");
        var clips = new List<(int, KfAnimation, int)>();
        foreach (var seq in kfm.Sequences)
        {
            string e = $"{folder}/{Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
            if (!packs.Exists(NpcArchive, e)) continue;
            KfAnimation kf;
            try { kf = KfAnimation.Load(NifFile.Load(mb.Spec, packs.Read(NpcArchive, e)), seq.Name); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { continue; }
            int loop = AnimBake.LoopOf(kf.Cycle);
            clips.Add((seq.Id, kf, loop));
        }
        int idleSeq = kfm.ByName("Idle_A")?.Id ?? -1;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var baked = AnimBake.Compute(md, clips, idleSeq);
        double bakeMs = sw.Elapsed.TotalMilliseconds;
        if (baked.Refused != null) { fails.Add($"npc {npcId}: bake refused ({baked.Refused})"); return; }
        var body = baked.Serialize();
        var b = AnimBake.Deserialize(md, body);
        if (b == null) { fails.Add($"npc {npcId}: the cache's body does not read back"); return; }
        if (!b.Serialize().AsSpan().SequenceEqual(body)) fails.Add($"npc {npcId}: the body read back writes other bytes");
        if (!b.Texels.AsSpan().SequenceEqual(baked.Texels)) fails.Add($"npc {npcId}: the texels read back are not the baked ones");
        // the cache holds the bones' tracks, not the texture: a share of the texels' bytes
        long raw = baked.Texels.LongLength * 2;
        if (body.Length * 3L > raw) fails.Add($"npc {npcId}: the cache's body is {body.Length} bytes, over a third of the texels' {raw}");
        GD.Print($"anim bake check: npc {npcId}: cache body {body.Length / 1024} KB, texels {raw / 1024} KB");
        // a field load reads its models from the cache again: past the texels and the track the bake keeps, a read and its
        // image make no model-sized array (the decoded bones, the entry poses and the image's bytes were each one, on the
        // large object heap, for every model on every field load)
        b.Prepare();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var again = AnimBake.Deserialize(md, body);
        long readBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        again?.Prepare();
        long prepBytes = GC.GetAllocatedBytesForCurrentThread() - a0 - readBytes;
        long kept = raw + body.Length;
        GD.Print($"anim bake check: npc {npcId}: a second read allocated {readBytes / 1024} KB (keeps {kept / 1024} KB), its image {prepBytes / 1024} KB");
        if (readBytes > kept + (256 << 10)) fails.Add($"npc {npcId}: a second read allocated {readBytes / 1024} KB, over the {kept / 1024} KB it keeps");
        if (prepBytes > raw / 2) fails.Add($"npc {npcId}: the read's image allocated {prepBytes / 1024} KB, over half the texels' {raw / 1024} KB");
        again?.Release();
        b.Release();
        // the reference: each clip built by the skeleton route's builder at the rate of its rows in the bake
        var lib = new AnimationLibrary();
        foreach (var (seq, kf, loop) in clips)
        {
            if (!b.Clips.TryGetValue(seq, out var c)) continue;
            var a = ModelBuilder.BuildAnimation(kf, md, c.Duration > 0 ? c.Fps : 30.0);   // by its kf's cycle, as the bake's loop
            lib.AddAnimation($"s{seq}", a);
        }

        var v = mb.Build(md, "Check");
        AddChild(v);
        var skel = v.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        var p = v.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        p.RemoveAnimationLibrary("");
        p.AddAnimationLibrary("", lib);
        p.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
        int nb = md.Bones.Count;
        double keyPos = 0, keyRot = 0, midPos = 0, midRot = 0;
        string keyAt = "", midAt = "";
        long bones = 0;
        foreach (var (seq, clip) in b.Clips)
        {
            var anim = lib.GetAnimation($"s{seq}");
            int mf = clip.Frames;
            for (int f = 0; f < mf; f++)
                for (int half = 0; half < 2; half++)
                {
                    if (half == 1 && f == mf - 1) continue;
                    // a looping clip's last key is its first again: the mixer wraps a seek to the length to 0
                    if (half == 0 && f == mf - 1 && clip.Loop == AnimBake.LoopRepeat && f > 0) continue;
                    double t = clip.Duration * (f + 0.5 * half) / Math.Max(mf - 1, 1);
                    skel.ResetBonePoses();
                    p.Stop();
                    p.Play($"s{seq}");
                    p.Seek(t, true);
                    // a part the clip has no track for: the mixer leaves it where an earlier clip put it, the bake gives it
                    // its fill (the idle's first frame, kept by the bake, not the cache); the mixer is given the fill there
                    for (int i = 0; i < nb; i++)
                    {
                        var path = new NodePath($"{ModelBuilder.SkeletonName}:{md.Bones[i].SkeletonName}");
                        if (anim.FindTrack(path, Godot.Animation.TrackType.Position3D) < 0) skel.SetBonePosePosition(i, baked.FillPos[i]);
                        if (anim.FindTrack(path, Godot.Animation.TrackType.Rotation3D) < 0) skel.SetBonePoseRotation(i, baked.FillRot[i]);
                        if (anim.FindTrack(path, Godot.Animation.TrackType.Scale3D) < 0) skel.SetBonePoseScale(i, Vector3.One * baked.FillScale[i]);
                    }
                    var (ra, rb, frac) = BakedPlayer.Frames(clip, clip.Loop, t * clip.Fps);
                    for (int bone = 0; bone < nb; bone++)
                    {
                        var g = skel.GetBoneGlobalPose(bone);
                        var x = b.BoneAt(bone, ra, rb, frac);
                        double dp = (g.Origin - x.Origin).Length(), dr = RotDeg(g.Basis, x.Basis);
                        bones++;
                        if (half == 0) { if (dp > keyPos) { keyPos = dp; keyAt = $"s{seq} f{f} {md.Bones[bone].Name}"; } keyRot = Math.Max(keyRot, dr); }
                        else { if (dp > midPos) { midPos = dp; midAt = $"s{seq} f{f}.5 {md.Bones[bone].Name}"; } midRot = Math.Max(midRot, dr); }
                    }
                }
        }
        RemoveChild(v);
        v.QueueFree();
        GD.Print($"anim bake check: npc {npcId} {Path.GetFileName(kfmEntry)}: {b.Clips.Count} clips, {nb} bones, {bones} bone frames, bake {bakeMs:F0} ms, body {body.Length} B;" +
                 $" keys pos {keyPos:G3} rot {keyRot:G3} deg ({keyAt}), between pos {midPos:G3} rot {midRot:G3} deg ({midAt})");
        if (keyPos > KeyPos || keyRot > KeyRot) fails.Add($"npc {npcId}: at the mixer's frames a bone is {keyPos:G3} / {keyRot:G3} deg from the mixer's ({keyAt})");
        var ext = b.Bounds.Size;
        double midTol = MidShare * Math.Max(ext.X, Math.Max(ext.Y, ext.Z));
        if (midPos > midTol || midRot > MidRot) fails.Add($"npc {npcId}: between the mixer's frames a bone is {midPos:G3} / {midRot:G3} deg from the mixer's ({midAt})");
    }

    static double RotDeg(Basis a, Basis b)
    {
        if (a.Scale.X < 1e-5f || b.Scale.X < 1e-5f) return 0;
        double dot = Math.Min(1, Math.Abs(a.GetRotationQuaternion().Dot(b.GetRotationQuaternion())));
        return Mathf.RadToDeg(2 * Math.Acos(dot));
    }

    // ---- the wiring --------------------------------------------------------------------------------------------------

    void Wiring(NpcTable table)
    {
        var cam = new Camera3D { Fov = 60, Far = 20000, Position = new Vector3(0, 1500, 0), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0) };
        AddChild(cam);
        cam.MakeCurrent();
        gate = new OffscreenAnimation();
        var layer = new NpcLayer(packs, mb, table, this) { GateOf = () => gate };
        AddChild(gate);
        NpcBakes.Blocking = true;
        int before = NpcLayer.BakedBodies;
        foreach (int id in Bench)
        {
            if (table.Find(id) == null) continue;
            Settings.BakedNpcAnimation = false;
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Old, NpcId = id }));
            string found = null;
            layer.SequenceId(Old, n => { if (found == null && n.StartsWith("Attack_", StringComparison.OrdinalIgnoreCase)) found = n; return found != null; });
            if (found == null || layer.SequenceId(Old, "Idle_A") < 0 || Skeleton(layer, Old) == null) continue;
            Settings.BakedNpcAnimation = true;
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Baked, NpcId = id }));
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Away, NpcId = id }));
            attack = found;
            wired = id;
            idle = $"s{layer.SequenceId(Old, "Idle_A")}";
            GD.Print($"anim bake check: wiring on npc {id} ({layer.ModelOf(Old)?.Kfm}), one-shot {attack}");
            break;
        }
        Settings.BakedNpcAnimation = false;
        if (attack == null) { fails.Add("no bench model with an idle and an attack"); return; }
        if (NpcLayer.BakedBodies - before != 2) fails.Add($"{NpcLayer.BakedBodies - before} bodies took the baked route, 2 should");
        if (BakedPlayer.Of(Skeleton(layer, Old)) != null) fails.Add("the npc added with the setting off is baked");
        if (BakedPlayer.Of(Skeleton(layer, Baked)) == null) { fails.Add("the npc added with the setting on is not baked"); return; }
        GetNode<Node3D>($"Npc{Baked}").Position = new Vector3(300, 0, 0);
        GetNode<Node3D>($"Npc{Away}").Position = new Vector3(6000, 0, 0);
        Body(layer);
        HungModel(BakedPlayer.Of(Skeleton(layer, Baked)).Bake);
        FadeCast(BakedPlayer.Of(Skeleton(layer, Baked)).Bake);
        FadeGlow(BakedPlayer.Of(Skeleton(layer, Baked)).Bake);
        FadeSort(BakedPlayer.Of(Skeleton(layer, Baked)).Bake);
        RigidFadeSort(table);
        npcs = layer;
        AddChild(new Step { Run = Session, ProcessPriority = -1 });
        AddChild(new Step { Run = Check, ProcessPriority = int.MaxValue });
    }

    /// <summary>A baked body of a model no body has played yet (a new layer, its bake there at the spawn): its idle, one-shot and
    /// death clips are built with no bone track and no bone is sampled for them (NpcLayer.Anim), and each is the clip a
    /// skeleton body of the model then builds less its bone tracks: the same length, loop mode and other tracks (the death
    /// sequences are compared when both bodies drew the same dead action).</summary>
    void Fresh(NpcTable table)
    {
        const int B = 11, S = 12;
        var layer = new NpcLayer(packs, mb, table, this);
        int id = wired;
        Settings.BakedNpcAnimation = true;
        layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = B, NpcId = id }));
        Settings.BakedNpcAnimation = false;
        if (BakedPlayer.Of(Skeleton(layer, B)) == null) { fails.Add("fresh: the npc is not baked at its spawn"); return; }
        int built = NpcLayer.BoneClipsBuilt;
        if (layer.PlaySequence(B, attack) == null) fails.Add($"fresh: the one-shot {attack} did not play");
        layer.Die(B, true);
        if (NpcLayer.BoneClipsBuilt != built) fails.Add($"fresh: the baked body built {NpcLayer.BoneClipsBuilt - built} clips with bone tracks, none should");
        layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = S, NpcId = id }));
        layer.PlaySequence(S, attack);
        layer.Die(S, true);
        var pb = Player(layer, B);
        var ps = Player(layer, S);
        int same = 0;
        foreach (var name in pb.GetAnimationList())
        {
            var a = pb.GetAnimation(name);
            if (!ps.HasAnimation(name)) continue;   // a death sequence of another random dead action
            var f = ps.GetAnimation(name);
            var kept = Enumerable.Range(0, f.GetTrackCount()).Where(t => f.TrackGetType(t) is not (Godot.Animation.TrackType.Position3D
                or Godot.Animation.TrackType.Rotation3D or Godot.Animation.TrackType.Scale3D)).ToList();
            string at = $"fresh: clip {name}";
            if (a == f) { fails.Add($"{at} is the skeleton body's own"); continue; }
            if (a.Length != f.Length || a.LoopMode != f.LoopMode) fails.Add($"{at}: length {a.Length} loop {a.LoopMode}, full {f.Length} {f.LoopMode}");
            if (a.GetTrackCount() != kept.Count) { fails.Add($"{at}: {a.GetTrackCount()} tracks, the full clip less its bones {kept.Count}"); continue; }
            for (int t = 0; t < kept.Count; t++)
            {
                int k = kept[t];
                if (a.TrackGetType(t) != f.TrackGetType(k) || a.TrackGetPath(t) != f.TrackGetPath(k) || a.TrackGetKeyCount(t) != f.TrackGetKeyCount(k))
                { fails.Add($"{at}: track {t} {a.TrackGetPath(t)}, full {f.TrackGetPath(k)}"); break; }
                for (int key = 0; key < a.TrackGetKeyCount(t); key++)
                    if (a.TrackGetKeyTime(t, key) != f.TrackGetKeyTime(k, key) || !a.TrackGetKeyValue(t, key).Equals(f.TrackGetKeyValue(k, key)))
                    { fails.Add($"{at}: track {a.TrackGetPath(t)} key {key} differs"); break; }
            }
            same++;
        }
        if (same < 2) fails.Add($"fresh: {same} clips compared, at least the idle and the one-shot should be");
        GD.Print($"anim bake check: fresh baked body of npc {id}, {same} clips with no bone track, {NpcLayer.BoneClipsBuilt - built} full builds for its skeleton twin");
        layer.RootOf(B)?.QueueFree();
        layer.RootOf(S)?.QueueFree();
    }

    /// <summary>The baked body: its meshes draw the baked form at the bake's box with the instance's rows set, its player's
    /// clips move no bone.</summary>
    void Body(NpcLayer layer)
    {
        var root = layer.RootOf(Baked);
        var bp = BakedPlayer.Of(Skeleton(layer, Baked));
        var ext = bp.Bake.Bounds.Size;
        posePos = PoseShare * Math.Max(ext.X, Math.Max(ext.Y, ext.Z));
        int meshes = 0;
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (!mi.HasMeta(ModelBuilder.MeshIndexMeta)) continue;
            meshes++;
            if (mi.Skin != null || !mi.Skeleton.IsEmpty) fails.Add($"baked mesh {mi.Name} keeps its skin");
            if (mi.CustomAabb != bp.Bake.Bounds) fails.Add($"baked mesh {mi.Name}: box {mi.CustomAabb}, the bake's {bp.Bake.Bounds}");
            if (mi.GetInstanceShaderParameter("bake_a").VariantType == Variant.Type.Nil) fails.Add($"baked mesh {mi.Name}: no bake_a");
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                if ((mi.GetSurfaceOverrideMaterial(s) ?? mi.MaterialOverride ?? mi.Mesh.SurfaceGetMaterial(s)) is ShaderMaterial sm && !ModelBuilder.IsBakedForm(sm.Shader))
                    fails.Add($"baked mesh {mi.Name} surface {s}: shader not the baked form");
        }
        if (meshes == 0) fails.Add("the baked body has no model mesh");
        var p = Player(layer, Baked);
        foreach (var name in p.GetAnimationList())
        {
            var a = p.GetAnimation(name);
            for (int t = 0; t < a.GetTrackCount(); t++)
                if (a.TrackGetType(t) is Godot.Animation.TrackType.Position3D or Godot.Animation.TrackType.Rotation3D or Godot.Animation.TrackType.Scale3D)
                { fails.Add($"the baked body's clip {name} moves bone track {a.TrackGetPath(t)}"); break; }
        }
    }

    /// <summary>A body that moves to the bake after its build (NpcLayer.MoveToBake) may hold a model-built effect on a bone
    /// (CombatLayer's mesh effect, built by ModelBuilder with its own skeleton and mesh indices): the move takes the body's
    /// own meshes and leaves the effect's as they were. The effect here is the same model, so its indices name the bake's
    /// meshes.</summary>
    void HungModel(AnimBake bake)
    {
        var body = mb.Build(bake.Data, "MoveBody");
        AddChild(body);
        var sk = body.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        var hang = new BoneAttachment3D { Name = "fx_hang", BoneName = sk.GetBoneName(0) };
        sk.AddChild(hang);
        var fx = mb.Build(bake.Data, "Effect");
        hang.AddChild(fx);
        var fxMeshes = fx.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(mi => mi.HasMeta(ModelBuilder.MeshIndexMeta)).Select(mi => (mi, mi.Mesh, mi.Skin)).ToList();
        var own = body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(mi => mi.HasMeta(ModelBuilder.MeshIndexMeta) && !fx.IsAncestorOf(mi)).Select(mi => (mi, mi.Mesh)).ToList();
        bake.Apply(body);
        if (fxMeshes.Count == 0) fails.Add("the hung model has no mesh: the check cannot tell");
        foreach (var (mi, mesh, skin) in fxMeshes)
            if (mi.Mesh != mesh || mi.Skin != skin) { fails.Add($"the move to the bake took the hung effect's mesh {mi.Name}"); break; }
        if (!own.Any(o => o.mi.Mesh != o.Mesh)) fails.Add("the move to the bake took none of the body's own meshes");
        body.QueueFree();
    }

    /// <summary>A fade on a baked body (a death fade-out): the faded tree casts no shadow while the factor is below 1
    /// (SetNodeAlpha's blended root, which ShadowCullingProcess::Process skips with everything under it; NodeFade.Apply), so
    /// an opaque baked mesh casts nothing and gets no child, and the restore gives its cast back.</summary>
    void FadeCast(AnimBake bake)
    {
        var body = mb.Build(bake.Data, "FadeBody");
        AddChild(body);
        var bp = bake.Apply(body);
        var clips = bake.Clips.Keys.OrderBy(k => k).ToList();
        bp.Play(clips[0], AnimClock.Now, fade: 0);
        var mi = body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .FirstOrDefault(m => m.HasMeta(NodeFade.Swap) && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off);
        if (mi == null) { fails.Add("the baked body has no opaque shadow-casting mesh: the fade cast check cannot tell"); body.QueueFree(); return; }
        var cast = mi.CastShadow;
        int children = mi.GetChildCount();
        NodeFade.Set(body, 0.5f, false);
        if (mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) fails.Add($"the faded baked mesh casts ({mi.CastShadow})");
        if (mi.GetChildCount() != children) fails.Add($"the fade gave the baked mesh {mi.GetChildCount() - children} child(ren)");
        NodeFade.Set(body, 1f, true);
        if (mi.CastShadow != cast) fails.Add($"the restore gave the baked mesh {mi.CastShadow}, not its cast {cast}");
        body.QueueFree();
    }

    /// <summary>A fade on a baked body with a glow pass twin (a glow-mapped item, a death fade or a remote PC's blink): the
    /// twin draws the bake's BAKED_SKIN copy, and the fade's blended copy of it keeps that form (NodeFade's fade form of the
    /// shader the twin draws), so the glow stays on the animated body for the fade; the restore puts the bake's copy back.
    /// A model without a glow map gets one on its first skinned mesh for the build (its base map), taken off after.</summary>
    void FadeGlow(AnimBake bake)
    {
        var host = bake.Data.Meshes.FirstOrDefault(x => x.Skinned && x.Textures.ContainsKey("glow"));
        string added = null;
        if (host == null && (host = bake.Data.Meshes.FirstOrDefault(x => x.Skinned && x.Textures.ContainsKey("base"))) != null)
            host.Textures["glow"] = added = host.Textures["base"];
        bool wanted = GlowPass.Wanted;
        GlowPass.Wanted = true;
        Node3D body;
        try { body = mb.Build(bake.Data, "GlowBody"); }
        finally { GlowPass.Wanted = wanted; if (added != null) host.Textures.Remove("glow"); }
        AddChild(body);
        AnimBake.WantForms(body);
        var bp = bake.Apply(body);
        ModelBuilder.WarmInstanceForms();
        bp.Play(bake.Clips.Keys.OrderBy(k => k).First(), AnimClock.Now, fade: 0);
        var twins = body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(m => m.HasMeta(NodeFade.Glow) && m.MaterialOverride is ShaderMaterial).ToList();
        GD.Print($"anim bake check: fade glow: {twins.Count} glow twin(s) on the baked body{(added != null ? " (glow map added for the check)" : "")}");
        if (twins.Count == 0) { fails.Add("the baked body has no glow twin: the baked glow fade check cannot tell"); body.QueueFree(); return; }
        var own = twins.ToDictionary(g => g, g => (ShaderMaterial)g.MaterialOverride);
        foreach (var (g, o) in own)
            if (!ModelBuilder.IsBakedForm(o.Shader)) fails.Add($"baked glow twin {g.Name} does not draw a BAKED_SKIN form before the fade");
        int cold = ModelBuilder.ColdInstanceForms;
        NodeFade.Set(body, 0.5f, false);
        foreach (var (g, o) in own)
        {
            var copy = g.MaterialOverride as ShaderMaterial;
            if (copy == null || copy == o) { fails.Add($"the fade gave baked glow twin {g.Name} no blended copy"); continue; }
            if (!ModelBuilder.IsBakedForm(copy.Shader) || !ModelBuilder.HasInstanceParams(copy.Shader))
                fails.Add($"the fade's copy of baked glow twin {g.Name} is not a BAKED_SKIN instance form (baked {ModelBuilder.IsBakedForm(copy.Shader)}, instance {ModelBuilder.HasInstanceParams(copy.Shader)})");
            using var a = g.GetInstanceShaderParameter(ShaderParam.NodeAlpha);
            float want = g.HasMeta(NodeFade.Inherit) ? 0f : 0.5f;
            if (a.VariantType == Variant.Type.Nil || a.AsSingle() != want) fails.Add($"baked glow twin {g.Name} has node_alpha {a} at the factor 0.5, not {want}");
        }
        if (ModelBuilder.ColdInstanceForms != cold) fails.Add($"the baked glow fade compiled {ModelBuilder.ColdInstanceForms - cold} form(s) the load did not warm");
        NodeFade.Set(body, 1f, true);
        foreach (var (g, o) in own)
            if (g.MaterialOverride != o) fails.Add($"the restore did not put baked glow twin {g.Name}'s bake copy back");
        body.QueueFree();
    }

    /// <summary>A fade on a baked body (GitHub issue #226: the faded parts of a baked npc shared the bake's box and offset 0, so
    /// Godot drew them in any order and, with depth written, they hid one another by turns): an opaque mesh the fade swaps
    /// into its blended form is an alpha object with its own key while faded (SetNodeAlpha turns its blending on, alphaanimation.cpp
    /// :478-545; MS2RenderListProcessor ComputeDepth on its own bound), so CharacterAlphaSort lists it with the offset its
    /// inputs give against the bake's box (FreshOffset), the parts' offsets differ, and the restore takes it out with offset 0.</summary>
    void FadeSort(AnimBake bake)
    {
        var body = mb.Build(bake.Data, "SortBody");
        AddChild(body);
        var bp = bake.Apply(body);
        bp.Bind(body.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}"));   // as NpcLayer binds a baked body
        bp.Play(bake.Clips.Keys.OrderBy(k => k).First(), AnimClock.Now, fade: 0);
        var swapped = body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(m => m.HasMeta(NodeFade.Swap)).ToHashSet();
        NodeFade.Set(body, 0.6f, true);
        CharacterAlphaSort.Update();
        var offsets = new HashSet<float>();
        int listed = 0;
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
        {
            var (node, _, _) = CharacterAlphaSort.At(i);
            if (!body.IsAncestorOf(node)) continue;
            // the update reads a baked bone from the bake at the clock (BakedPlayer.BoneGlobal), FreshOffset from the skeleton
            // posed by it: the two part by float rounding (up to about 0.01 on the npcs carrying a partial alpha), a box
            // not the bake's by tens of units
            float want = CharacterAlphaSort.FreshOffset(i), got = node.SortingOffset;
            if (Math.Abs(got - want) > 0.05f) fails.Add($"faded baked mesh {node.Name}: offset {got}, its inputs give {want}");
            if (swapped.Contains(node)) { listed++; offsets.Add(got); }
        }
        GD.Print($"anim bake check: fade sort: {listed} of {swapped.Count} swapped meshes sorted, {offsets.Count} distinct offsets");
        if (listed < 2) fails.Add($"{listed} of the {swapped.Count} swapped meshes of the faded baked body are sorted");
        if (offsets.Count < listed) fails.Add($"the faded baked body's {listed} swapped meshes share offsets ({offsets.Count} distinct)");
        NodeFade.Set(body, 1f, true);
        CharacterAlphaSort.Update();
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
            if (CharacterAlphaSort.At(i).node is { } n && swapped.Contains(n)) fails.Add($"restored baked mesh {n.Name} is still sorted");
        foreach (var m in swapped)
            if (m.SortingOffset != 0f) fails.Add($"restored baked mesh {m.Name} keeps offset {m.SortingOffset}");
        body.QueueFree();
    }

    // npcs drawn by rigid meshes on bones (no skin): two of them hang parts on one pivot, mirror pairs
    static readonly int[] RigidBench = { 30000020, 11004823 };

    /// <summary>
    /// A faded baked body of rigid meshes on bones: AnimBake.Apply takes each off its bone attachment (the bake moves its
    /// vertices), so its sort bound follows its bone, at the bone's pose at the clock times its transform under the bone, as the
    /// client's NiBound::Update of a node under the bone gives. Each swapped rigid part's key (its offset read back against
    /// the box Godot sorts by) is checked against that bound at two poses of one clip: a key keeps to its bone's place and
    /// moves with it, and parts whose bounds differ get differing keys.
    /// </summary>
    void RigidFadeSort(NpcTable table)
    {
        var kfms = new Dictionary<string, string>();
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e).ToLowerInvariant()] = e;
        int tested = 0;
        foreach (int id in RigidBench)
        {
            var row = table.Find(id);
            if (row?.Kfm == null || !kfms.TryGetValue(row.Kfm.ToLowerInvariant(), out var entry)) { GD.Print($"anim bake check: rigid npc {id} not in this data, skipped"); continue; }
            string folder = entry[..entry.LastIndexOf('/')];
            var kfm = KfmFile.Load(packs.Read(NpcArchive, entry));
            var md = mb.LoadModel(NpcArchive, $"{folder}/{kfm.Nif.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant()}");
            var bake = NpcBakes.Of(packs, mb).Get(entry, md, kfm, folder, mb);
            if (bake == null) { fails.Add($"rigid npc {id}: no bake"); continue; }
            if (RigidFadeSort(id, bake)) tested++;
        }
        if (tested == 0) fails.Add("none of the rigid bench npcs was checked");
    }

    bool RigidFadeSort(int id, AnimBake bake)
    {
        var body = mb.Build(bake.Data, $"RigidSort{id}");
        AddChild(body);
        body.Position = new Vector3(-300, 0, 200);
        var skel = body.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        var bp = bake.Apply(body);
        bp.Bind(skel);   // as NpcLayer binds a baked body
        var clip = bake.Clips.Values.OrderByDescending(c => c.Duration).ThenBy(c => c.SeqId).First();
        var parts = body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(m => m.HasMeta(NodeFade.Swap) && m.HasMeta(ModelBuilder.MeshIndexMeta)).ToList();
        var rigid = parts.Where(m => bake.Data.Meshes[m.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32()] is { Skinned: false, ParentBone: >= 0, Bound: not null }).ToList();
        if (rigid.Count < 2) { fails.Add($"rigid npc {id}: {rigid.Count} swapped rigid meshes, the check wants 2"); body.Free(); return false; }
        NodeFade.Set(body, 0.6f, true);
        var camXf = GetViewport().GetCamera3D().GlobalTransform;
        var cam = camXf.Origin;
        var fwd = -camXf.Basis.Z.Normalized();
        var keys = new float[2][];
        var truths = new Vector3[2][];
        for (int pose = 0; pose < 2; pose++)
        {
            // the second pose a third of the clip on
            bp.Play(clip.SeqId, AnimClock.Now - pose * clip.Duration / 3.0, fade: 0, restart: true);
            CharacterAlphaSort.Update();
            keys[pose] = new float[rigid.Count];
            truths[pose] = new Vector3[rigid.Count];
            var at = new Dictionary<MeshInstance3D, int>();
            for (int i = 0; i < CharacterAlphaSort.Count; i++) at[CharacterAlphaSort.At(i).node] = i;
            for (int k = 0; k < rigid.Count; k++)
            {
                var node = rigid[k];
                var m = bake.Data.Meshes[node.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32()];
                if (!at.TryGetValue(node, out int i)) { fails.Add($"rigid npc {id}: faded mesh {node.Name} is not sorted"); continue; }
                var x = skel.GlobalTransform * bp.BoneGlobal(m.ParentBone, AnimClock.Now) * ModelBuilder.ToGodot(m.Local);
                var c = x * new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]);
                float want = (c - cam).Dot(fwd) - x.Basis.Scale.X * m.Bound[3];
                var godotCenter = (node.GlobalTransform * node.CustomAabb).GetCenter();
                float got = cam.DistanceTo(godotCenter) - node.SortingOffset;
                truths[pose][k] = c;
                keys[pose][k] = got;
                if (Math.Abs(got - want) > 0.05f) fails.Add($"rigid npc {id} pose {pose}: mesh {node.Name} keyed {got}, its bone gives {want}");
                float fresh = CharacterAlphaSort.FreshOffset(i);
                if (Math.Abs(node.SortingOffset - fresh) > 0.05f) fails.Add($"rigid npc {id} pose {pose}: mesh {node.Name} offset {node.SortingOffset}, its inputs give {fresh}");
            }
            for (int a = 0; a < rigid.Count; a++)
                for (int b = a + 1; b < rigid.Count; b++)
                    if (truths[pose][a].DistanceTo(truths[pose][b]) > 1f && keys[pose][a] == keys[pose][b])
                        fails.Add($"rigid npc {id} pose {pose}: meshes {rigid[a].Name} and {rigid[b].Name} share key {keys[pose][a]}, their bounds lie {truths[pose][a].DistanceTo(truths[pose][b]):F1} apart");
        }
        int moved = 0, followed = 0;
        for (int k = 0; k < rigid.Count; k++)
        {
            if (truths[0][k].DistanceTo(truths[1][k]) <= 1f) continue;
            moved++;
            if (keys[0][k] != keys[1][k]) followed++;
        }
        GD.Print($"anim bake check: rigid npc {id}: {rigid.Count} faded rigid meshes, {moved} moved between the poses, {followed} keys followed; keys {string.Join(" ", keys[0].Select(v => v.ToString("F1")))}");
        if (moved == 0) fails.Add($"rigid npc {id}: no rigid mesh moved between the two poses of clip {clip.SeqId}");
        if (followed < moved) fails.Add($"rigid npc {id}: {moved - followed} of {moved} moved rigid meshes kept their key");
        NodeFade.Set(body, 1f, true);
        CharacterAlphaSort.Update();
        body.Free();
        return true;
    }

    static AnimationPlayer Player(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();

    static Skeleton3D Skeleton(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();

    /// <summary>The session's part of each frame, before the players (packets, then NpcLayer's frame).</summary>
    void Session(double delta)
    {
        if (npcs == null) return;
        float t = npcs.Now;
        switch (phase)
        {
            case 0 when reads == 3:
                // a node hung on a moving bone of each
                var sk = Skeleton(npcs, Old);
                hungBone = Math.Min(sk.GetBoneCount() - 1, Math.Max(0, sk.FindBone("Bip01 R Hand")));
                hungOld = new BoneAttachment3D { BoneName = sk.GetBoneName(hungBone) };
                hungBaked = new BoneAttachment3D { BoneName = sk.GetBoneName(hungBone) };
                sk.AddChild(hungOld);
                Skeleton(npcs, Baked).AddChild(hungBaked);
                phase = 1; phaseAt = t;
                break;
            case 2:
                string a = npcs.PlaySequence(Old, attack), b = npcs.PlaySequence(Baked, attack);
                if (a == null || a != b) fails.Add($"the one-shot {attack} did not play ({a}, {b})");
                phase = 3; phaseAt = t;
                break;
            case 4:
                npcs.Die(Old, true);
                npcs.Die(Baked, true);
                phase = 5; phaseAt = t;
                break;
        }
        npcs.Process((float)delta);
    }

    /// <summary>The frame's checks, after the players and the gate.</summary>
    void Check(double delta)
    {
        if (npcs == null) return;
        frame++;
        float t = npcs.Now;
        if (frame > 20000 || t > 30f) { fails.Add($"timed out in phase {phase}"); Finish(); return; }
        Same();
        switch (phase)
        {
            // nothing hung yet, so nothing poses the baked npc's skeleton each frame: a read does, through the layer, then
            // through the skeleton alone (a frame apart, the idle moving between)
            case 0 when reads == 0 && t >= 0.3f:
                Posed("a read through the layer", () => npcs.CurrentAnimation(Baked));
                reads = 1;
                break;
            case 0 when reads == 1 && t >= 0.8f:
                Posed("a read of the skeleton", () => OffscreenAnimation.SettleSkeleton(Skeleton(npcs, Baked)));
                reads = 2;
                break;
            case 0 when reads == 2 && t >= 1.3f:
                // a bone's shared attachment made for an effect (EffectAttach.BoneNode, here through a sound's parent node)
                // is placed at the pose drawn now, not at the skeleton's last read
                var bsk = Skeleton(npcs, Baked);
                string bone = bsk.GetBoneName(Math.Min(bsk.GetBoneCount() - 1, Math.Max(0, bsk.FindBone("Bip01 L Hand"))));
                Posed("a bone's attachment made", () => EffectAttach.SoundParent(npcs.RootOf(Baked), bone));
                reads = 3;
                break;
            case 1 when t >= phaseAt + 1.0f:
                if (!gate.IsPaused(Player(npcs, Away))) fails.Add("the baked npc out of view runs on its looping idle");
                if (gate.IsPaused(Player(npcs, Old))) fails.Add("the npc in view on the skeleton route is stopped");
                Hung("on the idle");
                phase = 2;
                break;
            case 3 when t >= phaseAt + 0.2f && Player(npcs, Old).CurrentAnimation == idle && t >= changedAt + 0.5f:
                // back on the queued idle: an effect's read and a sequence read follow the bake
                BoneFrames();
                string cur = npcs.CurrentAnimation(Baked);
                if (cur != Player(npcs, Old).CurrentAnimation) fails.Add($"the baked npc's sequence read gives {cur}, the other plays {Player(npcs, Old).CurrentAnimation}");
                Hung("after the one-shot");
                phase = 4;
                break;
            case 5 when t >= phaseAt + 1.5f:
                GD.Print($"anim bake check: {compared} frames compared, {over} over {posePos:G3} / {PoseRot} deg, worst bone {worstPos:G3} / {worstRot:G3} deg ({worstAt}), {BakedPlayer.Poses} skeleton poses");
                if (compared < 60) fails.Add($"only {compared} frames compared");
                if (StartCovered()) phase = 6; else Finish();
                break;
            case 6:
                StepCovered();
                break;
        }
    }

    // ---- under the loading screen ------------------------------------------------------------------------------------

    const int CoveredBodies = 3;
    NpcLayer covered;
    int coveredFrames, coveredProcessed;

    /// <summary>Npcs spawned under the loading screen while their model's bake is still being read (a new bake set) wait on
    /// the skeleton route (<see cref="NpcLayer.PendingBakes"/>; the field's settle holds the fade for them,
    /// FieldContents.SettleHeld). Once the read is done every one of them moves to the bake before the layer's clock reaches
    /// the quiet time a body in play waits for (its pose is not seen there) and with the covered share of a frame.</summary>
    bool StartCovered()
    {
        if (wired == 0) return false;
        covered = new NpcLayer(packs, mb, tableKept, this) { BakeSet = NpcBakes.Fresh(packs, mb) };
        NpcBakes.Blocking = false;
        coverWas = NpcBakes.Covered;
        NpcBakes.Covered = () => true;
        Settings.BakedNpcAnimation = true;
        for (int k = 0; k < CoveredBodies; k++) covered.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 21 + k, NpcId = wired }));
        Settings.BakedNpcAnimation = false;
        // the loading screen's settle holds while a body waits, and lets go when none does or after its longest wait
        if (!World.FieldContents.SettleHeld(covered.PendingBakes, 0) || World.FieldContents.SettleHeld(0, 0)
            || World.FieldContents.SettleHeld(covered.PendingBakes, 2000))
            fails.Add("covered: the loading screen's hold for the waiting bodies is not held while they wait, or not let go");
        if (covered.PendingBakes == CoveredBodies) return true;
        fails.Add($"covered: {covered.PendingBakes} bodies wait for the bake, {CoveredBodies} should");
        EndCovered();
        return false;
    }

    void StepCovered()
    {
        coveredFrames++;
        if (coveredFrames > 3000) { fails.Add("covered: the bake's read did not finish"); EndCovered(); Finish(); return; }
        if (coveredProcessed == 0 && !covered.BakeReadDone(21)) return;   // the read on its worker: the layer's clock waits
        coveredProcessed++;
        covered.Process(1f / 60f);
        if (covered.PendingBakes > 0 && covered.Now < 0.15f) return;
        int moved = CoveredBodies - covered.PendingBakes;
        GD.Print($"anim bake check: under the loading screen {moved} of {CoveredBodies} waiting bodies moved to the bake in {coveredProcessed} frames ({covered.Now:0.000} s of the layer's clock)");
        if (covered.PendingBakes > 0) fails.Add($"covered: {covered.PendingBakes} of {CoveredBodies} bodies still on the skeleton route after {covered.Now:0.000} s under the loading screen");
        EndCovered();
        Finish();
    }

    System.Func<bool> coverWas;

    void EndCovered()
    {
        if (coverWas != null) NpcBakes.Covered = coverWas;
        coverWas = null;
        for (int k = 0; k < CoveredBodies; k++) covered?.RootOf(21 + k)?.QueueFree();
        covered = null;
    }

    /// <summary>The baked npc's bones (the bake at the clock) against the other's skeleton, in the model's space, outside the
    /// cross-fades (the mixer blends local poses, the bake skeleton-space transforms).</summary>
    void Same()
    {
        var p = Player(npcs, Old);
        var bp = BakedPlayer.Of(Skeleton(npcs, Baked));
        string curOld = p.CurrentAnimation, curBaked = bp.Current == null ? null : $"s{bp.Current.SeqId}";
        if (curOld != lastOld || curBaked != lastBaked) { changedAt = npcs.Now; lastOld = curOld; lastBaked = curBaked; }
        if (curOld != curBaked || npcs.Now < changedAt + 0.15f || bp.Fading(AnimClock.Now)) return;
        var sk = Skeleton(npcs, Old);
        double wp = 0, wr = 0;
        int at = -1;
        for (int b = 0; b < sk.GetBoneCount(); b++)
        {
            var g = sk.GetBoneGlobalPose(b);
            var x = bp.BoneGlobal(b, AnimClock.Now);
            double dp = (g.Origin - x.Origin).Length(), dr = RotDeg(g.Basis, x.Basis);
            if (dp > wp) { wp = dp; at = b; }
            wr = Math.Max(wr, dr);
        }
        compared++;
        if (wp > worstPos) { worstPos = wp; worstAt = $"{curOld} at {p.CurrentAnimationPosition:0.000} s, {sk.GetBoneName(at)}"; }
        worstRot = Math.Max(worstRot, wr);
        if (wp > posePos || wr > PoseRot)
        {
            over++;
            if (over == 1)
                GD.Print($"anim bake check: first miss {curOld} at {p.CurrentAnimationPosition:0.000} s: baked frames {bp.FramesAt(AnimClock.Now)} at {bp.Current.Fps:F0}/s," +
                         $" speed {bp.Speed} against {p.SpeedScale}, playing {p.IsPlaying()}, the baked npc's player at {Player(npcs, Baked).CurrentAnimationPosition:0.000} s");
            fails.Add($"phase {phase}, {curOld} at {p.CurrentAnimationPosition:0.000} s: bone {sk.GetBoneName(at)} is {wp:G3} / {wr:G3} deg from the skeleton route's");
        }
    }

    /// <summary>
    /// The baked npc's skeleton, left unposed since the last read while its idle moved, is off the bake's pose at the clock;
    /// after <paramref name="read"/> it holds that pose.
    /// </summary>
    void Posed(string name, System.Action read)
    {
        var sk = Skeleton(npcs, Baked);
        var bp = BakedPlayer.Of(sk);
        (double stale, _) = Off(sk, bp);
        if (stale <= posePos) fails.Add($"before {name} the baked npc's skeleton is only {stale:G3} off the bake's pose: the check cannot tell a read that poses it");
        read();
        (double worst, string at) = Off(sk, bp);
        if (worst > posePos) fails.Add($"after {name} the baked npc's bone {at} is {worst:G3} from the bake's pose (was {stale:G3})");
        GD.Print($"anim bake check: {name}: skeleton {stale:G3} off before, {worst:G3} after");
    }

    static (double, string) Off(Skeleton3D sk, BakedPlayer bp)
    {
        double worst = 0;
        string at = null;
        for (int b = 0; b < sk.GetBoneCount(); b++)
        {
            double d = (sk.GetBoneGlobalPose(b).Origin - bp.BoneGlobal(b, AnimClock.Now).Origin).Length();
            if (d > worst) { worst = d; at = sk.GetBoneName(b); }
        }
        return (worst, at);
    }

    /// <summary>Each bone's frame as an effect reads it (EffectAttach.FrameOf), each in its own root's space.</summary>
    void BoneFrames()
    {
        var a = npcs.RootOf(Baked); var b = npcs.RootOf(Old);
        var sk = Skeleton(npcs, Old);
        float worst = 0;
        string at = null;
        for (int i = 0; i < sk.GetBoneCount(); i++)
        {
            string bone = sk.GetBoneName(i);
            if (EffectAttach.FrameOf(a, bone) is not { } x || EffectAttach.FrameOf(b, bone) is not { } y) { fails.Add($"no frame for {bone}"); return; }
            float d = ((a.GlobalTransform.AffineInverse() * x).Origin - (b.GlobalTransform.AffineInverse() * y).Origin).Length();
            if (d > worst) { worst = d; at = bone; }
        }
        if (worst > posePos) fails.Add($"an effect's read of the baked npc: bone {at} is {worst} from the other's at {npcs.Now:0.000} s");
    }

    /// <summary>The node hung on the baked npc's bone is where the other's is, in its root's space.</summary>
    void Hung(string when)
    {
        var a = npcs.RootOf(Baked); var b = npcs.RootOf(Old);
        float d = ((a.GlobalTransform.AffineInverse() * hungBaked.GlobalTransform).Origin - (b.GlobalTransform.AffineInverse() * hungOld.GlobalTransform).Origin).Length();
        if (d > posePos) fails.Add($"{when}: the node hung on {hungBaked.BoneName} is {d} from the other's");
    }

    void Finish()
    {
        NpcBakes.Blocking = System.Environment.GetEnvironmentVariable("MS2_ANIM_BAKE_WAIT") == "1";
        GD.Print($"anim bake check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        npcs = null;
    }

    sealed partial class Step : Node
    {
        public Action<double> Run;
        public override void _Process(double delta) => Run?.Invoke(delta);
    }
}
