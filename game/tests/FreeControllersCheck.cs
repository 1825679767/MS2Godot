using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/free_controllers.tscn) of the nif's own controllers that play beside an npc's sequences, on both routes.
/// <list type="bullet">
/// <item>Every npc of the table whose model has such controllers is one the engine poses.</item>
/// <item>The glass orb of a frog wizard's wand turns by its own controller on a bone the sequences move: through the idle, an
/// attack and the idle after it, the orb the engine poses stands on that bone as the skeleton body's orb does on its own, from
/// the values the pose texture gets. How far that bone itself is between the two bodies
/// is printed beside it (a swing's rows and its key frames are a few milliseconds apart), and not judged here. The two bodies'
/// own controllers run on the one app time, and a read of the bone out of view is not behind it.</item>
/// <item>The two planes of the tail 11820091 are billboard nodes under clamped controllers: each stands at its last key.</item>
/// </list>
/// `--crowd N` instead: the frame's process time with N wizards and with N ghost stumps, on each route, in one run.
/// Needs MS2_DATA and MS2_NIFXML. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FreeControllersCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    static readonly string[] Wizards = ["02020174_m_frogwizardwandred", "02020177_m_frogwizardwandblue", "02020180_m_frogwizardwandgreen"];
    const string Stump = "02030013_n_ghostump", Tail = "11820091_c_mthalloween06", ItemArchive = "Resource/Model/Item";
    // the orb's place on its bone against the skeleton route's, in units
    const float Near = 2.5f;

    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder mb;
    NpcTable table;
    NpcLayer npcs;
    Camera3D cam;
    Node3D host;
    int crowd;
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--crowd") crowd = int.Parse(args[i + 1]);
        _ = Run();
    }

    public override void _Process(double delta) => npcs?.Process((float)delta);

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run()
    {
        try
        {
            packs = PackSet.Shared(Settings.DataDir);
            mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            table = new NpcTable(packs);
            cam = new Camera3D { Fov = 60, Far = 20000, Position = new Vector3(0, 900, 2200) };
            AddChild(cam);
            cam.LookAt(new Vector3(0, 100, 0));
            cam.MakeCurrent();
            await Frames(2);
            if (crowd > 0) { await Crowd(IdOf(Wizards), "wizards"); await Crowd(IdOf(Stump), "stumps"); }
            else if (!NativePoses.On) GD.Print("SKIPPED: this engine build has no MS2PoseServer, the skeletons play the controllers");
            else { Baked(); await Orb(); Plane(); }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        npcs = null;
        GD.Print(fails.Count == 0 ? "free controllers: ok" : "free controllers: FAIL " + string.Join("; ", fails));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void NewLayer()
    {
        AddChild(host = new Node3D());
        var gate = new World.OffscreenAnimation();
        host.AddChild(gate);
        npcs = new NpcLayer(packs, mb, table, host) { GateOf = () => gate };
    }

    void Drop() { npcs = null; host.QueueFree(); }

    int IdOf(params string[] kfms) => table.Rows.Where(r => r.Kfm != null && kfms.Contains(r.Kfm.ToLowerInvariant())).Select(r => r.Id).DefaultIfEmpty(0).Min();

    // ---- every npc model with controllers of its own ----------------------------------------------------------------

    void Baked()
    {
        var used = table.Rows.Where(r => r.Kfm != null).Select(r => r.Kfm.ToLowerInvariant()).ToHashSet();
        int own = 0, free = 0;
        foreach (var entry in packs.List(NpcArchive).Where(e => e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase) && used.Contains(Path.GetFileNameWithoutExtension(e).ToLowerInvariant())).Order(StringComparer.Ordinal))
        {
            string folder = entry[..entry.LastIndexOf('/')];
            var kfm = KfmFile.Load(packs, NpcArchive, entry);
            string nif = KfmFile.Resolve(entry, kfm.Nif);
            if (!packs.Exists(NpcArchive, nif)) continue;
            var md = mb.LoadModel(NpcArchive, nif);
            if (md.Controlled.Count == 0) continue;
            own++;
            if (FreeControllers.Of(packs, mb.Spec, NpcArchive, folder, nif, kfm, md) == null) continue;
            free++;
            var b = AnimBake.MakeLive(md, kfm.Root);
            GD.Print($"free controllers: {Path.GetFileNameWithoutExtension(entry)}: {b.Refused ?? "posed by the engine"}");
            Check(b.Refused == null, $"{entry} is not posed by the engine");
        }
        GD.Print($"free controllers: {own} npc models with a controller, {free} that play it beside their sequences");
        Check(free >= 5, $"only {free} models play one");
    }

    // ---- the orb on the wand ----------------------------------------------------------------------------------------

    async System.Threading.Tasks.Task Orb()
    {
        foreach (var kfm in Wizards)
        {
            int id = IdOf(kfm);
            if (id == 0) { GD.Print($"free controllers: no npc draws {kfm} in this data"); continue; }
            NewLayer();
            // the engine's first: the layer reads the model once, and for it only while the setting is on
            Settings.NativeNpcPoses = true;
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 2, NpcId = id }));
            Settings.NativeNpcPoses = false;
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 1, NpcId = id }));
            Settings.NativeNpcPoses = true;
            var old = Skeleton(1); var baked = Skeleton(2);
            if (old == null || baked == null || BakedPlayer.Of(old) != null || BakedPlayer.Of(baked) is not { } p) { fails.Add($"{kfm}: the two bodies are not on the two routes"); Drop(); continue; }
            // the bone of the sequences a bone moved by the model's own controllers hangs under, -1 for one they do not move
            var kfmEntry = packs.List(NpcArchive).First(e => e.EndsWith("/" + kfm + ".kfm", StringComparison.OrdinalIgnoreCase));
            var kfmFile = KfmFile.Load(packs, NpcArchive, kfmEntry);
            var data = p.Bake.Data;
            var free = FreeControllers.Of(packs, mb.Spec, NpcArchive, kfmEntry[..kfmEntry.LastIndexOf('/')], KfmFile.Resolve(kfmEntry, kfmFile.Nif), kfmFile, data);
            var turns = free.Channels.Keys.Select(n => data.BoneIndex(n)).ToHashSet();
            int Under(int bone)
            {
                int top = -1;
                for (int b = bone; b >= 0; b = data.Bones[b].Parent) if (turns.Contains(b)) top = data.Bones[b].Parent;
                return top;
            }
            var pairs = Rigid(old).Join(Rigid(baked), a => a.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32(), b => b.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32(), (a, b) => (Old: a, New: b)).ToList();
            var orb = pairs.Where(x => Under(p.Bake.Data.Meshes[Index(x.New)].ParentBone) >= 0).ToList();
            Check(orb.Count > 0, $"{kfm}: no mesh of its own on a moving bone");
            // the skeleton body's own controllers wait for its clips' worker read
            for (int f = 0; f < 600 && FreeControllers.Of(old.GetParent()) == null; f++) await Frames(1);
            string attack = null;
            npcs.SequenceId(1, n => { if (attack == null && n.StartsWith("Attack_", StringComparison.OrdinalIgnoreCase) && !n.Contains("Idle", StringComparison.OrdinalIgnoreCase)) attack = n; return attack != null; });
            float worst = 0, worstBone = 0; string at = "";
            var lo = new Vector3(1e9f, 1e9f, 1e9f); var hi = -lo;
            int seen = 0, turned = 0;
            Basis? was = null;
            foreach (var seq in new[] { "Idle_A", attack, "Idle_A" })
            {
                if (seq == null) continue;
                npcs.PlaySequence(1, seq); npcs.PlaySequence(2, seq);
                for (int f = 0; f < 90; f++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (p.Fading(AnimClock.Now)) continue;
                    World.OffscreenAnimation.SettleSkeleton(old);
                    var inv = old.GlobalTransform.AffineInverse(); var binv = baked.GlobalTransform.AffineInverse();
                    foreach (var (_, b) in orb)
                    {
                        var m = p.Bake.Data.Meshes[Index(b)];
                        int on = Under(m.ParentBone);
                        var wantBone = old.GetBoneGlobalPose(on); var gotBone = p.BoneGlobal(on, AnimClock.Now);
                        var got = binv * Drawn(p, b);
                        var want = wantBone.AffineInverse() * (inv * Attached(old, m));
                        var had = gotBone.AffineInverse() * got;
                        float d = want.Origin.DistanceTo(had.Origin);
                        seen++;
                        worstBone = Math.Max(worstBone, wantBone.Origin.DistanceTo(gotBone.Origin));
                        if (d > worst) { worst = d; at = $"{m.Name} {seq} frame {f}"; }
                        lo = lo.Min(got.Origin); hi = hi.Max(got.Origin);
                        if (was is { } w && !w.IsEqualApprox(had.Basis)) turned++;
                        was = had.Basis;
                        double deg = RotDeg(want.Basis, had.Basis);
                        if (deg > 8) fails.Add($"{kfm} {m.Name} {seq} frame {f}: turned {deg:0.#} degrees off");
                        // what reads the bone gets the pose drawn
                        var read = p.BoneGlobal(m.ParentBone, AnimClock.Now) * ModelBuilder.ToGodot(m.Local);
                        if (read.Origin.DistanceTo(got.Origin) > 0.1f) fails.Add($"{kfm} {m.Name} {seq} frame {f}: its bone reads {read.Origin.DistanceTo(got.Origin):0.##} from where it is drawn");
                    }
                }
            }
            GD.Print($"free controllers: npc {id} {kfm}: {orb.Count} mesh on the wand by its own controller, {seen} places, attack {attack}: worst {worst:0.###} on its bone ({at}), that bone {worstBone:0.#} between the bodies; the orb went {(hi - lo).Length():0} units and turned in {turned} frames");
            Check(seen > 100 && (hi - lo).Length() > 5 && turned > 50, $"{kfm}: the orb hardly moved");
            // out of view the gate stops the skeleton body's players: a read of its bones pays the time both owe
            cam.RotateY(Mathf.Pi);
            await Frames(40);
            {
                var b = orb[0].New; var m = p.Bake.Data.Meshes[Index(b)];
                int on = Under(m.ParentBone);
                var stale = old.GetBonePose(m.ParentBone);
                World.OffscreenAnimation.SettleSkeleton(old);
                var want = old.GetBoneGlobalPose(on).AffineInverse() * old.GetBoneGlobalPose(m.ParentBone);
                var had = p.BoneGlobal(on, AnimClock.Now).AffineInverse() * p.BoneGlobal(m.ParentBone, AnimClock.Now);
                double deg = RotDeg(want.Basis, had.Basis), owed = RotDeg(stale.Basis, old.GetBonePose(m.ParentBone).Basis);
                float d = want.Origin.DistanceTo(had.Origin);
                GD.Print($"free controllers: npc {id} out of view: the read turned its orb by {owed:0.#} degrees, {deg:0.#} degrees and {d:0.##} units from the engine's");
                Check(d < Near && deg < 8, $"{kfm}: read out of view, the orb's bone is {deg:0.#} degrees and {d:0.##} units behind");
            }
            cam.RotateY(Mathf.Pi);
            Check(worst < Near, $"{kfm}: {at} stands {worst:0.##} from its place on the skeleton route's bone");
            if (fails.Count > 8) fails.RemoveRange(8, fails.Count - 8);
            Drop();
            await Frames(2);
        }
    }

    static int Index(MeshInstance3D m) => m.GetMeta(ModelBuilder.MeshIndexMeta).AsInt32();

    /// <summary>Where the skeleton route draws a rigid mesh: its bone's pose times its place under it.</summary>
    static Transform3D Attached(Skeleton3D sk, ModelMesh m) => sk.GlobalTransform * sk.GetBoneGlobalPose(m.ParentBone) * ModelBuilder.ToGodot(m.Local);

    /// <summary>Where a rigid mesh the engine poses is drawn now: its node times its entry of the body's row in the pose texture.</summary>
    static unsafe Transform3D Drawn(BakedPlayer p, MeshInstance3D mi)
    {
        var row = new float[p.Bake.Entries.Count * 8];
        NativePoses.PaletteOf(p.Row.At, AnimClock.Now, row);
        int o = p.Bake.MeshEntries[Index(mi)][0] * 8;
        float Of(int k) => row[o + k] * 2 - 1;
        float s = Of(7);
        return mi.GlobalTransform * new Transform3D(new Basis(new Quaternion(Of(0), Of(1), Of(2), Of(3)).Normalized()).Scaled(new Vector3(s, s, s)), new Vector3(row[o + 4], row[o + 5], row[o + 6]));
    }

    static double RotDeg(Basis a, Basis b)
    {
        double dot = Math.Min(1, Math.Abs(a.GetRotationQuaternion().Dot(b.GetRotationQuaternion())));
        return Mathf.RadToDeg(2 * Math.Acos(dot));
    }

    static List<MeshInstance3D> Rigid(Skeleton3D sk) => sk.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
        .Where(m => m.HasMeta(ModelBuilder.MeshIndexMeta) && m.GetParent() is not MeshInstance3D).GroupBy(Index).Select(g => g.First())
        .Where(m => Source(sk, m) is { Skinned: false, ParentBone: >= 0 }).ToList();
    static ModelMesh Source(Skeleton3D sk, MeshInstance3D m) => source?.Meshes[Index(m)];
    static ModelData source;

    Skeleton3D Skeleton(int obj)
    {
        var sk = npcs.RootOf(obj)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (sk != null && BakedPlayer.Of(sk) is { } p) source = p.Bake.Data;
        return sk;
    }

    // ---- a billboard node under a controller ------------------------------------------------------------------------

    void Plane()
    {
        string entry = packs.List(ItemArchive).FirstOrDefault(e => e.EndsWith("/" + Tail + ".kfm", StringComparison.OrdinalIgnoreCase));
        if (entry == null) { GD.Print($"free controllers: no {Tail} in this data"); return; }
        string folder = entry[..entry.LastIndexOf('/')];
        var kfm = KfmFile.Load(packs, ItemArchive, entry);
        string nif = KfmFile.Resolve(entry, kfm.Nif);
        var md = mb.LoadModel(ItemArchive, nif);
        var free = FreeControllers.Of(packs, mb.Spec, ItemArchive, folder, nif, kfm, md);
        Check(free is { Channels.Count: 2 }, $"{Tail}: {free?.Channels.Count ?? 0} controllers beside its sequences, not 2");
        var visual = mb.Build(md, Tail);
        AddChild(visual);
        var player = FreeControllers.PlayOn(visual, packs, mb.Spec, ItemArchive, folder, nif, kfm, md);
        Check(player != null, $"{Tail}: no player of its own controllers");
        var sk = visual.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        foreach (var (name, ch) in free?.Channels ?? new())
        {
            int b = md.BoneIndex(name);
            var at = sk.GetBonePose(b);
            float scale = ch.S != null ? (float)ch.S(free.Duration) : (float)md.Bones[b].Rest.S;
            int meshes = md.Meshes.Count(m => m.ParentBone == b);
            GD.Print($"free controllers: {Tail} {name}: scale {at.Basis.Scale.X:0.###}, last key {scale:0.###}, {md.Bones[b].Rest.S:0.###} in the nif, {meshes} meshes on it");
            Check(Math.Abs(at.Basis.Scale.X - scale) < 0.01f, $"{Tail} {name}: scale {at.Basis.Scale.X:0.###}, its last key is {scale:0.###}");
            if (ch.T != null)
            {
                var last = ModelBuilder.ToGodot(new Xform(ch.T(free.Duration), Xform.Identity.R, 1)).Origin;
                Check(at.Origin.DistanceTo(last) < 0.1f, $"{Tail} {name}: at {at.Origin}, its last key is {last}");
            }
            Check(meshes > 0, $"{Tail} {name}: draws nothing");
        }
        visual.QueueFree();
    }

    // ---- many of them -----------------------------------------------------------------------------------------------

    async System.Threading.Tasks.Task Crowd(int id, string what)
    {
        if (id == 0) { fails.Add($"no npc for the {what}"); return; }
        var ms = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
        int baked = 0;
        for (int round = 0; round < 3; round++)
            foreach (bool bake in new[] { false, true })
            {
                Settings.NativeNpcPoses = bake;
                NewLayer();
                for (int k = 0; k < crowd; k++)
                    npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 100 + k, NpcId = id, Position = new System.Numerics.Vector3((k % 10 - 5) * 160, (k / 10 - 2) * 160, 0) }));
                await Frames(30);
                if (bake) baked = Enumerable.Range(0, crowd).Count(k => BakedPlayer.Of(Skeleton(100 + k)) != null);
                for (int f = 0; f < 150; f++) { await Frames(1); ms[bake].Add(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000); }
                Drop();
                await Frames(5);
            }
        double At(bool bake, double q) { var l = ms[bake].Order().ToList(); return l[(int)(l.Count * q)]; }
        GD.Print($"free controllers: {crowd} {what} (npc {id}): process per frame, skeletons {At(false, .5):0.00} ms (tenth {At(false, .1):0.00}), the engine's poses {At(true, .5):0.00} ms (tenth {At(true, .1):0.00}), {baked} of them baked");
    }
}
