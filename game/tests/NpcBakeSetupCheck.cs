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
/// Headless check (res://tests/anim_bake_setup.tscn) of where the npc bakes come from (<see cref="NpcBakes"/>), on a cache
/// folder of its own that starts empty.
/// <list type="bullet">
/// <item>A model with no cache file: an npc of it added with the setting on is built on the skeleton route and its spawn
/// does not wait for the bake (made on a worker thread, once). When the bake is there the npc moves to the baked route, not
/// before its player has been quiet for the skeleton route's cross-fade: a one-shot played as the bake lands moves over
/// mid-clip, and from the frame it moves its bones are an npc's of the same model left on the skeleton route (outside the
/// cross-fades): no jump. Its clips then move no bone.</item>
/// <item>A third npc of the model, whose colour boost ran before the move (its body's materials gathered then): a boost after
/// the move writes the materials the baked body draws, not the ones the move replaced.</item>
/// <item>The setup bake: it bakes the models with no current file and leaves the one made at first use; a second pass finds
/// every file current and bakes nothing.</item>
/// <item>A model's first use reads its file on a worker thread: the first call returns nothing, a later one the bake, read
/// from the cache and not baked again.</item>
/// <item>The stamp: a pass after a whole one opens no bake file (a file removed then is not seen, nor baked); a model whose
/// file is missing or torn at its use is baked again and drops the stamp, so the next pass checks every file and stamps
/// again; the setup's full check (CacheStore.CheckBodies) does not take the stamp.</item>
/// <item>The key has no build in it (<see cref="NpcBakes.BuildPart"/>: no assembly's module version id, which changed with
/// every game build and rebaked every model after each update): a file of another form or data (its config part) is not
/// current and is baked again, and a file of the former key shape (a module version id as the build) is replaced.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcBakeSetupCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    // Black Bean, Blue Rook, Celine, Stumpy, Kandura, Balrog
    static readonly int[] Bench = { 23000101, 23000400, 21420102, 24000409, 23000082, 23090005 };
    const float PoseShare = 0.01f, PoseRot = 15f;
    const int Old = 1, Late = 2, Boosted = 3;

    readonly List<string> fails = new();
    string dir;
    PackSet packs;
    ModelBuilder mb;
    NpcTable table;
    NpcLayer npcs;
    NpcBakes bakes;
    string kfm, attack;
    readonly List<string> benchKfms = new();
    int phase, frame, compared, over, bakedBefore, swappedBefore;
    float playAt = -1, swapAt = -1, changedAt;
    string lastOld, lastLate;
    double worstPos, worstRot;
    float posePos;
    // the boosted npc: 0 waiting for its move, 1 hit again after it (checked the next frame), 2 checked
    int boostStep;
    IReadOnlyList<ShaderMaterial> boostedBefore;
    MeshInstance3D faceMesh;   // the boosted npc's mesh the face layer is shown on

    public override void _Ready()
    {
        try
        {
            dir = Path.Combine(OS.GetUserDataDir(), "checks", $"npc-bake-{System.Environment.ProcessId}");
            Directory.CreateDirectory(dir);
            NpcBakes.StoreDir = dir;
            NpcBakes.Blocking = false;
            Settings.BakedNpcAnimation = false;
            packs = PackSet.Shared(Settings.DataDir);
            mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            table = new NpcTable(packs);
            Start();
        }
        catch (Exception e) { fails.Add(e.ToString()); npcs = null; }
        if (npcs == null) Finish();
    }

    void Start()
    {
        var kfms = new Dictionary<string, string>();
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e).ToLowerInvariant()] = e;
        foreach (int id in Bench)
            if (table.Find(id)?.Kfm is { } k && kfms.TryGetValue(k.ToLowerInvariant(), out var entry) && !benchKfms.Contains(entry)) benchKfms.Add(entry);
        if (benchKfms.Count < 2) { fails.Add($"{benchKfms.Count} bench models in this data, 2 needed"); return; }

        var cam = new Camera3D { Fov = 60, Far = 20000, Position = new Vector3(0, 1500, 0), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0) };
        AddChild(cam);
        cam.MakeCurrent();
        var gate = new OffscreenAnimation();
        AddChild(gate);
        var layer = new NpcLayer(packs, mb, table, this) { GateOf = () => gate };
        bakedBefore = NpcBakes.Baked;
        swappedBefore = NpcLayer.SwappedBodies;
        int bodiesBefore = NpcLayer.BakedBodies;
        foreach (int id in Bench)
        {
            if (table.Find(id) == null) continue;
            Settings.BakedNpcAnimation = false;
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Old, NpcId = id }));
            string found = null;
            layer.SequenceId(Old, n => { if (found == null && n.StartsWith("Attack_", StringComparison.OrdinalIgnoreCase)) found = n; return found != null; });
            if (found == null || layer.SequenceId(Old, "Idle_A") < 0 || Skeleton(layer, Old) == null) { layer.Remove(Old, false); continue; }
            Settings.BakedNpcAnimation = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Late, NpcId = id }));
            double spawnMs = sw.Elapsed.TotalMilliseconds;
            var boosted = new FieldAddNpc { ObjectId = Boosted, NpcId = id };
            boosted.Stats[0].Health = boosted.Stats[2].Health = 1_000_000;   // the own hits leave it alive
            layer.Add(new NpcAddedEvent(0, boosted));
            attack = found;
            kfm = layer.ModelOf(Old)?.Kfm is { } name && kfms.TryGetValue(name.ToLowerInvariant(), out var ke) ? ke : null;
            GD.Print($"npc bake setup check: npc {id} ({kfm}), one-shot {attack}, the second npc built in {spawnMs:F1} ms");
            break;
        }
        Settings.BakedNpcAnimation = false;
        if (attack == null) { fails.Add("no bench model with an idle and an attack"); return; }
        if (kfm == null) { fails.Add("the model's kfm entry is not found"); return; }
        if (NpcLayer.BakedBodies != bodiesBefore) fails.Add("an npc took the baked route before its model's bake was made");
        if (BakedPlayer.Of(Skeleton(layer, Late)) != null) fails.Add("the npc added with no bake is baked at once");
        GetNode<Node3D>($"Npc{Late}").Position = new Vector3(300, 0, 0);
        GetNode<Node3D>($"Npc{Boosted}").Position = new Vector3(-300, 0, 0);
        bakes = NpcBakes.Of(packs, mb);
        npcs = layer;
        AddChild(new Step { Run = Session, ProcessPriority = -1 });
        AddChild(new Step { Run = Check, ProcessPriority = int.MaxValue });
    }

    /// <summary>The session's part of each frame, before the players.</summary>
    void Session(double delta)
    {
        if (npcs == null) return;
        if (phase == 0 && bakes.Done(kfm))
        {
            // the bake has landed (the layer takes it this frame): a one-shot on both now, so the move waits for its fade
            string a = npcs.PlaySequence(Old, attack), b = npcs.PlaySequence(Late, attack);
            if (a == null || a != b) fails.Add($"the one-shot {attack} did not play ({a}, {b})");
            playAt = npcs.Now;
            phase = 1;
        }
        npcs.Process((float)delta);
    }

    void Check(double delta)
    {
        if (npcs == null) return;
        frame++;
        float t = npcs.Now;
        if (frame > 40000 || t > 60f) { fails.Add($"timed out in phase {phase}"); Finish(); return; }
        var bp = BakedPlayer.Of(Skeleton(npcs, Late));
        if (bp != null && swapAt < 0)
        {
            swapAt = t;
            if (playAt < 0) fails.Add("the npc moved to the baked route before the bake was done");
            else if (swapAt < playAt + 0.15f - 1e-4f) fails.Add($"the npc moved to the baked route {swapAt - playAt:0.000} s after a play, inside the cross-fade");
            Body();
            GD.Print($"npc bake setup check: moved {swapAt - playAt:0.000} s after the play, at {Player(npcs, Old).CurrentAnimation} {Player(npcs, Old).CurrentAnimationPosition:0.000} s");
            if (Player(npcs, Old).CurrentAnimation != $"s{npcs.SequenceId(Old, attack)}") fails.Add("the one-shot was over before the move: the check does not see a move mid-clip");
        }
        if (bp != null) Same(bp);
        BoostAfterMove();
        // a slow machine draws under 30 frames in that time: it gets longer, not a failure
        if (phase == 1 && swapAt >= 0 && t >= swapAt + (compared >= 30 ? 1.5f : 6f))
        {
            if (NpcBakes.Baked - bakedBefore != 1) fails.Add($"{NpcBakes.Baked - bakedBefore} models baked at first use, 1 should");
            if (NpcLayer.SwappedBodies - swappedBefore != 2) fails.Add($"{NpcLayer.SwappedBodies - swappedBefore} bodies moved, 2 should");
            if (boostStep != 2) fails.Add("the boosted npc did not move to the baked route");
            GD.Print($"npc bake setup check: {compared} frames compared from the move, {over} over {posePos:G3} / {PoseRot} deg, worst {worstPos:G3} / {worstRot:G3} deg");
            if (compared < 30) fails.Add($"only {compared} frames compared");
            Setup();
            Read();
            Stamp();
            Keys();
            Finish();
        }
        else if (phase == 1 && playAt >= 0 && swapAt < 0 && t > playAt + 5f) { fails.Add("the npc did not move to the baked route"); Finish(); }
    }

    /// <summary>The boosted npc: once it has moved to the bake, an own hit's boost goes to the materials its body draws.</summary>
    void BoostAfterMove()
    {
        // the own cast's hit before the bake: the layer's next frame gathers the body's materials for the boost (the boost
        // lasts 0.1 s, so not from _Ready: the first frame's step can be longer than that and end it before any gather)
        if (boostStep == 0 && frame > 2 && npcs.BoostMaterialsOf(Boosted) == null && BakedPlayer.Of(Skeleton(npcs, Boosted)) == null)
        {
            // a face emotion layer on the body when it moves (the layer is put back after the move: the boost tracks it)
            faceMesh ??= ShownCharacterMesh(npcs.RootOf(Boosted));
            if (faceMesh == null) fails.Add("the boosted npc has no character mesh to show a face layer on: the check cannot tell");
            else if (!npcs.FaceTextureOf(Boosted).Show(faceMesh.Name, "", "")) fails.Add("the face layer did not show on the body before the move");
            npcs.Hit(Boosted, NpcHitKind.Cast, -1, true, Ms2.Ui.Skills.HitOwner.Pc, null);
        }
        if (boostStep == 0 && BakedPlayer.Of(Skeleton(npcs, Boosted)) != null)
        {
            boostedBefore = npcs.BoostMaterialsOf(Boosted);
            if (boostedBefore == null || boostedBefore.Count == 0) fails.Add("the boost before the move found no character material on the body: the check cannot tell");
            npcs.Hit(Boosted, NpcHitKind.Cast, -1, true, Ms2.Ui.Skills.HitOwner.Pc, null);
            boostStep = 1;
        }
        else if (boostStep == 1)
        {
            boostStep = 2;
            var drawn = new HashSet<ShaderMaterial>();
            DrawnMaterials(npcs.RootOf(Boosted), drawn);
            var mats = npcs.BoostMaterialsOf(Boosted);
            float want = npcs.ColorBoostOf(Boosted) ?? 1f;
            int stale = mats?.Count(m => !drawn.Contains(m)) ?? 0;
            int boostedDrawn = drawn.Count(m => ModelBuilder.IsCharacterShader(m.Shader) && m.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() == want);
            GD.Print($"npc bake setup check: boost after the move: {mats?.Count ?? 0} materials, {stale} not drawn, {boostedDrawn} drawn at {want}");
            if (mats == null || mats.Count == 0) fails.Add("the boost after the move found no material");
            else if (stale > 0) fails.Add($"the boost after the move writes {stale} of {mats.Count} materials the baked body no longer draws");
            if (want > 1f && boostedDrawn == 0) fails.Add($"no material the baked body draws carries the boost {want}");
            // the face layer put back after the move is a material the body draws, and the boost writes it
            if (faceMesh != null)
            {
                var face = faceMesh.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
                bool tracked = face != null && mats != null && mats.Contains(face);
                GD.Print($"npc bake setup check: face layer after the move: on the mesh {(face != null)}, tracked by the boost {tracked}, ColorBoost {face?.GetShaderParameter(ShaderParam.ColorBoost).AsSingle()}");
                if (face == null) fails.Add("the face layer is not on its mesh after the move: the check cannot tell");
                else if (!tracked) fails.Add("the face layer on the moved body is not among the materials the boost writes");
                else if (want > 1f && face.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() != want) fails.Add($"the face layer on the moved body is at {face.GetShaderParameter(ShaderParam.ColorBoost).AsSingle()}, the boost is {want}");
            }
        }
    }

    /// <summary>The first shown mesh under <paramref name="n"/> whose first surface is drawn with a character shader.</summary>
    static MeshInstance3D ShownCharacterMesh(Node n)
    {
        if (n is MeshInstance3D mi && mi.Visible && mi.GetActiveMaterial(0) is ShaderMaterial sm && ModelBuilder.IsCharacterShader(sm.Shader)) return mi;
        for (int c = 0; c < n.GetChildCount(); c++)
            if (ShownCharacterMesh(n.GetChild(c)) is { } found) return found;
        return null;
    }

    /// <summary>Every shader material (and its passes) the geometry under <paramref name="n"/> draws.</summary>
    static void DrawnMaterials(Node n, HashSet<ShaderMaterial> into)
    {
        if (n is GeometryInstance3D g)
        {
            Add(g.MaterialOverride);
            if (g is MeshInstance3D mi && mi.Mesh != null)
                for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++) Add(mi.GetSurfaceOverrideMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s));
        }
        for (int c = 0; c < n.GetChildCount(); c++) DrawnMaterials(n.GetChild(c), into);

        void Add(Material m)
        {
            for (var p = m as ShaderMaterial; p != null; p = p.NextPass as ShaderMaterial) into.Add(p);
        }
    }

    /// <summary>The moved body's clips move no bone.</summary>
    void Body()
    {
        var bp = BakedPlayer.Of(Skeleton(npcs, Late));
        var ext = bp.Bake.Bounds.Size;
        posePos = PoseShare * Math.Max(ext.X, Math.Max(ext.Y, ext.Z));
        var p = Player(npcs, Late);
        foreach (var name in p.GetAnimationList())
        {
            var a = p.GetAnimation(name);
            for (int k = 0; k < a.GetTrackCount(); k++)
                if (a.TrackGetType(k) is Godot.Animation.TrackType.Position3D or Godot.Animation.TrackType.Rotation3D or Godot.Animation.TrackType.Scale3D)
                { fails.Add($"the moved body's clip {name} moves bone track {a.TrackGetPath(k)}"); break; }
        }
    }

    /// <summary>The moved npc's bones (the bake at the clock) against the skeleton-route npc's, outside the cross-fades.</summary>
    void Same(BakedPlayer bp)
    {
        var p = Player(npcs, Old);
        string curOld = p.CurrentAnimation, curLate = bp.Current == null ? null : $"s{bp.Current.SeqId}";
        if (curOld != lastOld || curLate != lastLate) { changedAt = npcs.Now; lastOld = curOld; lastLate = curLate; }
        // the move itself is no change: the first frame on the bake is compared
        if (curOld != curLate || (npcs.Now < changedAt + 0.15f && npcs.Now != swapAt) || bp.Fading(AnimClock.Now)) return;
        var sk = Skeleton(npcs, Old);
        double wp = 0, wr = 0;
        string at = null;
        for (int b = 0; b < sk.GetBoneCount(); b++)
        {
            var g = sk.GetBoneGlobalPose(b);
            var x = bp.BoneGlobal(b, AnimClock.Now);
            double dp = (g.Origin - x.Origin).Length(), dr = RotDeg(g.Basis, x.Basis);
            if (dp > wp) { wp = dp; at = sk.GetBoneName(b); }
            wr = Math.Max(wr, dr);
        }
        compared++;
        worstPos = Math.Max(worstPos, wp);
        worstRot = Math.Max(worstRot, wr);
        if (wp > posePos || wr > PoseRot)
        {
            over++;
            fails.Add($"{(npcs.Now == swapAt ? "the move's frame" : "after the move")}, {curOld} at {p.CurrentAnimationPosition:0.000} s: bone {at} is {wp:G3} / {wr:G3} deg from the skeleton route's");
        }
    }

    static double RotDeg(Basis a, Basis b)
    {
        if (a.Scale.X < 1e-5f || b.Scale.X < 1e-5f) return 0;
        double dot = Math.Min(1, Math.Abs(a.GetRotationQuaternion().Dot(b.GetRotationQuaternion())));
        return Mathf.RadToDeg(2 * Math.Acos(dot));
    }

    /// <summary>The setup bake over the bench models: the one made at first use is current, the rest are baked; a second
    /// pass bakes nothing.</summary>
    void Setup()
    {
        var only = new HashSet<string>(benchKfms, StringComparer.OrdinalIgnoreCase);
        var first = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        var second = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        GD.Print($"npc bake setup check: setup bake {first}, then {second}");
        int n = benchKfms.Count;
        if (first.Current != 1 || first.Baked != n - 1 || first.Failed != 0) fails.Add($"the setup bake found {first.Current} current and baked {first.Baked} ({first.Failed} failed); 1 current and {n - 1} baked should");
        if (second.Current != n || second.Baked != 0) fails.Add($"a second setup bake found {second.Current} current and baked {second.Baked}; {n} current and none baked should");
        if (first.Bytes <= 0) fails.Add("the setup bake wrote nothing");
    }

    /// <summary>A model's first use reads its file on a worker thread; the bake comes from the cache, not baked again.</summary>
    void Read()
    {
        string entry = benchKfms.First(e => !string.Equals(e, kfm, StringComparison.OrdinalIgnoreCase));
        string folder = entry[..entry.LastIndexOf('/')];
        var k = KfmFile.Load(packs.Read(NpcArchive, entry));
        var md = mb.LoadModel(NpcArchive, $"{folder}/{k.Nif.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant()}");
        var fresh = NpcBakes.Fresh(packs, mb);
        int fromCache = NpcBakes.FromCache, baked = NpcBakes.Baked;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var first = fresh.Get(entry, md, k, folder, mb);
        double firstMs = sw.Elapsed.TotalMilliseconds;
        if (first != null) fails.Add("the first use of a cached model waited for its read");
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!fresh.Done(entry) && DateTime.UtcNow < until) System.Threading.Thread.Sleep(5);
        // the game settles a read bake over the next frames (one model a frame, about 1 ms each); this check is
        // within one frame, so it settles the read bake at once
        NpcBakes.Blocking = true;
        var b = fresh.Get(entry, md, k, folder, mb);
        NpcBakes.Blocking = false;
        GD.Print($"npc bake setup check: first use of {entry}: {firstMs:F1} ms on this thread, read in {sw.Elapsed.TotalMilliseconds:F0} ms");
        if (b == null) fails.Add($"{entry}: no bake after its read");
        if (NpcBakes.FromCache - fromCache != 1) fails.Add($"{NpcBakes.FromCache - fromCache} bakes read from the cache, 1 should");
        if (NpcBakes.Baked != baked) fails.Add("a model with a current file was baked again");
        // the next field (its own builder) gets bakes of its own: the last field's are let go, not kept for the session
        // with the last field's builder
        if (b == null) return;
        var next = new ModelBuilder(mb.Spec, packs) { TextureArchives = mb.TextureArchives };
        NpcBakes.Blocking = true;
        var b2 = fresh.Get(entry, md, k, folder, next);
        NpcBakes.Blocking = false;
        if (b2 == null || ReferenceEquals(b2, b)) fails.Add("the next field's builder got the last field's bake");
        if (b.Texture != null || b.Meshes != null) fails.Add("the last field's bake kept its texture and meshes");
        if (b2 != null && b2.Texture == null) fails.Add("the next field's bake has no texture");
        fresh.Drop(next);
        if (fresh.Settled(entry) || (b2 != null && b2.Texture != null)) fails.Add("a left field's bakes were kept");
    }

    /// <summary>The setup bake's stamp (<see cref="NpcBakes.StampFile"/>) after <see cref="Setup"/>'s whole pass.</summary>
    void Stamp()
    {
        var only = new HashSet<string>(benchKfms, StringComparer.OrdinalIgnoreCase);
        string stamp = Path.Combine(dir, NpcBakes.StampFile);
        if (!File.Exists(stamp)) { fails.Add("stamp: a whole setup pass wrote no stamp"); return; }
        string[] Files() => Directory.GetFiles(dir, "animbake-*.bin");
        int n = benchKfms.Count;
        // a pass after a whole one opens no bake file: one removed now is not seen (the old pass baked it again)
        var all = Files();
        if (all.Length != n) { fails.Add($"stamp: {all.Length} bake files, {n} should"); return; }
        string other = benchKfms.Last(e => !string.Equals(e, kfm, StringComparison.OrdinalIgnoreCase));
        string gone = all.First(f => f.Contains(PieceName(other), StringComparison.Ordinal));
        File.Delete(gone);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var stamped = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        double stampedMs = sw.Elapsed.TotalMilliseconds;
        GD.Print($"npc bake setup check: stamped pass {stamped} in {stampedMs:F2} ms");
        // the stamp holds the count of the models the whole pass found current, which the log line reports
        if (stamped.Current != n) fails.Add($"stamp: the stamped pass reports {stamped.Current} current models; the whole pass found {n}");
        if (!stamped.Stamped || stamped.Baked != 0 || File.Exists(gone))
            fails.Add($"stamp: the pass after a whole one checked the files (stamped {stamped.Stamped}, baked {stamped.Baked}, the removed file {(File.Exists(gone) ? "baked again" : "not seen")})");
        // the setup's full check reads every body: no stamp, and the removed file is baked again
        Ms2.Formats.Cache.CacheStore.CheckBodies = true;
        NpcBakes.Report full;
        try { full = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains); }
        finally { Ms2.Formats.Cache.CacheStore.CheckBodies = false; }
        if (full.Stamped || full.Baked != 1 || full.Current != n - 1 || !File.Exists(gone))
            fails.Add($"stamp: the full check took the stamp or did not bake the removed file again ({full})");
        // a torn file at a model's use: baked again, and the stamp is dropped
        string entry = benchKfms.First(e => !string.Equals(e, kfm, StringComparison.OrdinalIgnoreCase));
        Tear(entry);
        Use(entry, "torn");
        if (File.Exists(stamp)) fails.Add("stamp: a torn file at a model's use kept the stamp");
        var again = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        if (again.Stamped || again.Current != n || again.Baked != 0 || !File.Exists(stamp))
            fails.Add($"stamp: the pass after a torn file did not check every file and stamp again ({again})");
        // a missing file at a model's use: the same
        File.Delete(Files().First(f => f.Contains(PieceName(entry), StringComparison.Ordinal)));
        Use(entry, "missing");
        if (File.Exists(stamp)) fails.Add("stamp: a missing file at a model's use kept the stamp");
        var last = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        if (last.Stamped || last.Current != n || !File.Exists(stamp)) fails.Add($"stamp: the pass after a missing file did not check and stamp again ({last})");
        var after = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains);
        if (!after.Stamped || after.Current != n) fails.Add($"stamp: the pass after a whole one is not stamped ({after})");
    }

    /// <summary>The files' keys name no assembly build, and a file whose key is another form or data (config) or build is
    /// replaced by the setup bake, the stale one removed.</summary>
    void Keys()
    {
        var only = new HashSet<string>(benchKfms, StringComparer.OrdinalIgnoreCase);
        int n = benchKfms.Count;
        string mvid = typeof(AnimBake).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];
        string fmvid = typeof(Ms2.Formats.Cache.CacheStore).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];
        var files = Directory.GetFiles(dir, "animbake-*.bin");
        if (files.Length != n) { fails.Add($"keys: {files.Length} bake files, {n} should"); return; }
        foreach (var f in files)
        {
            string key = Ms2.Formats.Cache.CacheFile.KeyOf(f) ?? "";
            if (key.Contains(mvid) || key.Contains(fmvid) || key.Split('|') is not { Length: >= 3 } p || p[1] != NpcBakes.BuildPart)
                fails.Add($"keys: {Path.GetFileName(f)}'s key holds a build: {key[..Math.Min(80, key.Length)]}");
        }
        // other data (the archive's stamps), another bake form, and the former shape (the assemblies' ids as the build): each
        // file is not current by its header, so the full check bakes it again and leaves one file of the piece
        string[] stale = { "data", "form", "former" };
        for (int i = 0; i < stale.Length; i++)
        {
            var f = files[i % files.Length];
            string key = Ms2.Formats.Cache.CacheFile.KeyOf(f), piece = key.Split('|')[0];
            var parts = key.Split('|', 3);
            string other = stale[i] switch
            {
                "data" => $"{parts[0]}|{parts[1]}|0123456789abcdef,{parts[2]}",
                "form" => $"{parts[0]}|{parts[1]}|{parts[2].Replace($"bake{AnimBake.Version},", $"bake{AnimBake.Version + 1},")}",
                _ => $"{parts[0]}|{mvid},{fmvid}|{parts[2]}",
            };
            // the stale key's file where the current one is (the name is the current key's hash; the header holds the other key)
            Ms2.Formats.Cache.CacheFile.Write(f, other, new byte[] { 1, 2, 3, 4 });
            var stamp = Path.Combine(dir, NpcBakes.StampFile);
            File.Delete(stamp);
            Ms2.Formats.Cache.CacheStore.CheckBodies = true;
            NpcBakes.Report r;
            try { r = NpcBakes.BuildAll(packs, mb.Spec, 4, null, only.Contains); }
            finally { Ms2.Formats.Cache.CacheStore.CheckBodies = false; }
            if (r.Baked != 1 || r.Current != n - 1 || Ms2.Formats.Cache.CacheFile.KeyOf(f) != key)
                fails.Add($"keys: a {stale[i]}-stale file was not replaced by one bake ({r}, key {Ms2.Formats.Cache.CacheFile.KeyOf(f) == key})");
            if (Directory.GetFiles(dir, "animbake-*.bin").Length != n) fails.Add($"keys: {Directory.GetFiles(dir, "animbake-*.bin").Length} bake files after a {stale[i]}-stale one, {n} should");
        }
        GD.Print($"npc bake setup check: keys: no build in {n} files, data, form and former-shape stale files rebaked");
    }

    static string PieceName(string kfmEntry) => "animbake-" + kfmEntry.Replace('\\', '/').Replace('/', '_').ToLowerInvariant() + "-";

    /// <summary>Flips a byte of the model's bake body: its header still reads current, its checksum does not.</summary>
    void Tear(string kfmEntry)
    {
        var f = Directory.GetFiles(dir, "animbake-*.bin").First(p => p.Contains(PieceName(kfmEntry), StringComparison.Ordinal));
        using var fs = new FileStream(f, FileMode.Open, System.IO.FileAccess.ReadWrite);
        fs.Position = fs.Length - 1;
        int b = fs.ReadByte();
        fs.Position = fs.Length - 1;
        fs.WriteByte((byte)(b ^ 0x5a));
    }

    /// <summary>The model's use on a set of its own: its bake comes back (baked again, as its file is not whole).</summary>
    void Use(string entry, string what)
    {
        string folder = entry[..entry.LastIndexOf('/')];
        var k = KfmFile.Load(packs.Read(NpcArchive, entry));
        var md = mb.LoadModel(NpcArchive, $"{folder}/{k.Nif.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant()}");
        var fresh = NpcBakes.Fresh(packs, mb);
        int baked = NpcBakes.Baked;
        NpcBakes.Blocking = true;
        var b = fresh.Get(entry, md, k, folder, mb);
        NpcBakes.Blocking = false;
        if (b == null) fails.Add($"stamp: no bake for {entry} after its {what} file");
        if (NpcBakes.Baked - baked != 1) fails.Add($"stamp: {entry} with a {what} file was baked {NpcBakes.Baked - baked} times, once should");
        fresh.Drop(mb);
    }

    static AnimationPlayer Player(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();

    static Skeleton3D Skeleton(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();

    void Finish()
    {
        npcs = null;
        NpcBakes.StoreDir = null;
        try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (IOException e) { GD.Print("npc bake setup check: the check's cache folder stays: " + e.Message); }
        GD.Print($"npc bake setup check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    sealed partial class Step : Node
    {
        public Action<double> Run;
        public override void _Process(double delta) => Run?.Invoke(delta);
    }
}
