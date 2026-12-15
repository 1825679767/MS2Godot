using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/vibrate_field_shot.tscn, args after `--`: --dir SHOTDIR [--field XBLOCK]) of a field's breakable
/// vibrate objects with the field's own draws and colliders (FieldBuilder, <see cref="FieldVibrateDraws"/>), the session's model
/// and the field gravity, shot from a camera over them:
/// - the cluster: the breakable objects nearest to each other, a pc capsule on one side and an npc capsule on the other, each
///   object broken away from the cluster's middle toward the capsule on its side (shots vibrate_0_rest, _1_flying, _2_flying,
///   _3_settled). Every debris body is released, no capsule moves, and no debris ends inside a capsule;
/// - the field load: every breakable object within 1500 of the cluster broken in one frame; the model's Update median ms and
///   bytes per frame (the debris pose reads included) and the physics frame's median ms while they fly are printed;
/// - the fade: a breakable Transparency object the camera fades at rest (vibrate_4_fade_rest), broken by a cast (not faded,
///   vibrate_5_fade_broken), and back after its brokenTick and resetTimer (faded again, vibrate_6_fade_back).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class VibrateFieldShot : Node3D
{
    string dir = "", xblock = "02000029_bf";
    Camera3D cam;
    Vector3? feet;
    readonly List<string> fails = new();

    static Vector3 G(Vec3 p) => new((float)p.X, (float)p.Z, -(float)p.Y);

    static Vibrate Cast(string id, int serial, Vec3 from) =>
        new(0, id, 1, 70000065, 1, 0, 0, new Vector3S((short)from.X, (short)from.Y, (short)from.Z), serial, "", "", 0);

    /// <summary>The mean of the entity's drawn standard-material draws' box centres (as the fade check aims).</summary>
    static Vector3? DrawCentre(FieldBuilder fb, FieldEntity e)
    {
        Vector3 sum = Vector3.Zero; int n = 0;
        foreach (var d in fb.FadeDraws[e])
        {
            var xf = InstanceRows.Transform(d.Mm, d.Index);
            if (TriggerFade.Hidden(d.Mm, d.Index) || xf.Basis.Determinant() == 0 || !ModelData.IsStandardMaterial(d.Mesh.ActiveMaterial)) continue;
            sum += (d.Parent.GlobalTransform * xf * d.Mm.Mesh.GetAabb()).GetCenter(); n++;
        }
        return n == 0 ? null : sum / n;
    }

    void Shot(string name)
    {
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name));
        GD.Print($"vibrate field shot: {name}");
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--dir") dir = args[i + 1];
            if (args[i] == "--field") xblock = args[i + 1];
        }
        DirAccess.MakeDirRecursiveAbsolute(dir);
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"vibrate field shot: {(fails.Count == 0 ? "OK" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        cam = new Camera3D { Far = 100000f, Near = 5f };
        AddChild(cam);
        cam.MakeCurrent();
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 30, 0), LightEnergy = 1.2f });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.55f, 0.55f, 0.6f), BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.4f, 0.5f, 0.65f) } });

        var map = FieldMap.Load(packs, new FlatLibrary(packs), xblock);
        var props = new FieldProps(builder) { Clock = () => 0 };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var fade = new FieldFade(fb.FadeDraws, () => feet, () => cam);
        AddChild(fade);
        fade.UseProps(props, fb.DrawnElsewhere, fb.ReactableElsewhere);
        fade.Warm();
        fade.SetUserFlags(1);   // the camera fade option on
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());
        fade.WarmProps();

        double clock = 1000;
        uint Now() => (uint)clock;
        var model = new FieldVibrates { Random01 = () => 0f, RandomBit = () => 1 };
        model.AttachField(map.Entities, 0);
        var draws = new FieldVibrateDraws(model, fb.VibrateMeshDraws, fb.VibrateFadeDraws, fb.VibrateColliders)
        {
            Gravity = map.OfModel("MS2PhysXScene").Any() ? Movement.MoveConfig.FieldGravity(map) : null,
        };
        AddChild(draws.Fader);
        fade.LiveTransparency = model.TransparencyOf;
        bool driving = true;
        async System.Threading.Tasks.Task Drive(int frames)
        {
            for (int i = 0; i < frames && driving; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                clock += 1000.0 / 60;
                model.Update(Now());
            }
        }

        var breakable = model.Sorted.Where(x => x.Entity.Number("brokenTick") > 0 && fb.VibrateColliders.ContainsKey(x.Entity)
            && fb.VibrateMeshDraws.ContainsKey(x.Entity)).ToList();
        static float Apart(FieldVibrates.Entry a, FieldVibrates.Entry b) => G(a.Position).DistanceTo(G(b.Position));
        // objects that stand on the ground (not its ground or floor blocks) when the field has a cluster of them, else any: the one
        // with the most others within 260, and those others
        var solid = breakable.Where(x => !x.Entity.Bool("Transparency")).ToList();
        var standing = solid.Where(x => x.Entity.ModelName is { } m && !m.Contains("ground", StringComparison.OrdinalIgnoreCase)
            && !m.Contains("floor", StringComparison.OrdinalIgnoreCase)).ToList();
        FieldVibrates.Entry Hub(List<FieldVibrates.Entry> l) => l.OrderByDescending(x => l.Count(y => y != x && Apart(x, y) < 260)).FirstOrDefault();
        var pool = Hub(standing) is { } sh && standing.Count(y => Apart(sh, y) < 260) >= 3 ? standing : solid;
        var hub = Hub(pool);
        if (hub == null) { fails.Add($"{xblock}: no breakable object"); return; }
        var cluster = pool.Where(y => Apart(hub, y) < 260).ToList();
        if (cluster.Count < 3) { fails.Add($"{xblock}: no cluster of three or more breakable objects (best {cluster.Count})"); return; }
        var mid = G(hub.Position);
        float east = cluster.Max(x => G(x.Position).X + (float)x.Size.X / 2), westEdge = cluster.Min(x => G(x.Position).X - (float)x.Size.X / 2);
        float r = Movement.MoveConfig.Radius, h = Movement.MoveConfig.Height;
        T Stand<T>(T body, Vector3 at) where T : PhysicsBody3D
        {
            body.Position = at;
            body.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = r, Height = h }, Position = new Vector3(0, h / 2, 0) });
            var look = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = r, Height = h }, Position = new Vector3(0, h / 2, 0) };
            body.AddChild(look);
            AddChild(body);
            return body;
        }
        var pcAt = new Vector3(east + r + 120, mid.Y, mid.Z);
        var npcAt = new Vector3(westEdge - r - 120, mid.Y, mid.Z);
        var pc = Stand(new CharacterBody3D { CollisionLayer = Movement.MoveConfig.PcLayer, CollisionMask = Movement.MoveConfig.PcGroups }, pcAt);
        var npc = Stand(new StaticBody3D { CollisionLayer = Movement.MoveConfig.NpcLayer, CollisionMask = 0 }, npcAt);

        var read = model.DebrisRead;
        var last = new Dictionary<FieldEntity, Vector3>();
        model.DebrisRead = x =>
        {
            var p = read(x);
            if (p is { } q) last[x.Entity] = new Vector3(q.Centre.X, q.Centre.Z, -q.Centre.Y);
            return p;
        };

        cam.LookAtFromPosition(mid + new Vector3(0, 1500, 900), mid + new Vector3(0, 50, 0), Vector3.Up);
        await Frames(20);
        Shot("vibrate_0_rest.png");
        int serial = 1;
        foreach (var x in cluster)
        {
            var p = x.Position;
            bool toPc = G(p).X >= mid.X;
            var from = new Vec3(p.X + (toPc ? -100 : 100), p.Y, p.Z);
            var outcome = model.Apply(Cast(x.Name, serial++, from), 1_000_000, Now());
            if (outcome != FieldVibrates.Outcome.Broke) fails.Add($"cluster: {x.Name}: the cast gave {outcome}");
        }
        int flying = draws.Flying;
        await Drive(8); Shot("vibrate_1_flying.png");
        await Drive(20); Shot("vibrate_2_flying.png");
        await Drive(300); Shot("vibrate_3_settled.png");
        if (draws.Flying != 0) fails.Add($"cluster: {draws.Flying} debris bodies were not released");
        if (pc.Position != pcAt || npc.Position != npcAt) fails.Add("cluster: a capsule was pushed");
        int inside = 0;
        var ends = new List<string>();
        foreach (var x in cluster)
        {
            if (!last.TryGetValue(x.Entity, out var e)) continue;
            foreach (var c in new[] { pcAt, npcAt })
                if (new Vector2(e.X - c.X, e.Z - c.Z).Length() < r && e.Y > c.Y && e.Y < c.Y + h) inside++;
            ends.Add($"{e.X - mid.X:0},{e.Z - mid.Z:0}");
        }
        if (inside > 0) fails.Add($"cluster: {inside} debris ended inside a capsule");
        GD.Print($"vibrate field shot: cluster on {xblock}: {cluster.Count} objects ({string.Join(",", cluster.Select(x => x.Entity.ModelName).Distinct())}), "
            + $"{cluster.Count(x => x.Entity.Bool("GeneratePhysX"))} GeneratePhysX, {flying} flew; pc capsule at x {pcAt.X - mid.X:0}, npc at x {npcAt.X - mid.X:0}; "
            + $"ends from the middle (x,z): {string.Join(" ", ends)}");
        model.DebrisRead = read;

        // the field load: everything breakable within 1500 of the cluster in one frame
        clock += 60_000;
        model.Update(Now());
        var load = breakable.Where(x => Apart(hub, x) < 1500 && !x.Entity.Bool("Transparency")).ToList();
        foreach (var x in load)
        {
            var p = x.Position;
            model.Apply(Cast(x.Name, serial++, new Vec3(p.X - 100, p.Y + 37, p.Z)), 1_000_000, Now());
        }
        int loadFlying = draws.Flying;
        var ms = new List<double>();
        var physics = new List<double>();
        long bytes = 0;
        int n = 0;
        for (; n < 300 && draws.Flying > 0; n++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            clock += 1000.0 / 60;
            physics.Add(Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            ulong t0 = Time.GetTicksUsec();
            model.Update(Now());
            ms.Add((Time.GetTicksUsec() - t0) / 1000.0);
            bytes += GC.GetAllocatedBytesForCurrentThread() - a0;
        }
        static double Median(List<double> l) { if (l.Count == 0) return 0; var s = l.OrderBy(v => v).ToList(); return s[s.Count / 2]; }
        if (draws.Flying != 0) fails.Add($"load: {draws.Flying} debris bodies were not released after {n} frames");
        long per = n > 0 ? bytes / n : 0;
        GD.Print($"vibrate field shot: load on {xblock}: {load.Count} broken in one frame, {loadFlying} flew, released after {n} frames; "
            + $"Update median {Median(ms):0.###} ms {per} B/frame ({(loadFlying > 0 ? per / loadFlying : 0)} B a body), physics frame median {Median(physics):0.###} ms");

        // the fade: a breakable Transparency object, aimed at as the fade check aims
        clock += 60_000;
        model.Update(Now());
        // a test from scratch: every fade back first (as the fade check does), then one test of the camera
        bool Fresh(FieldEntity e)
        {
            fade.SetUserFlags(0);
            fade.StepFrame(400);
            fade.StepFrame(400);
            fade.SetUserFlags(1);
            fade.TestNow();
            return fade.Holds(e);
        }
        FieldVibrates.Entry target = null;
        // a fade target draws through the fade's draws, not the vibrate mesh draws
        var fadeable = model.Sorted.Where(x => x.Entity.Number("brokenTick") > 0 && x.Entity.Bool("Transparency") && x.Entity.Number("resetTimer") > 0
            && fb.FadeDraws.ContainsKey(x.Entity)).ToList();
        foreach (var x in fadeable)
        {
            if (fade.TargetBound(x.Entity) is not { Radius: >= 0 } bound) continue;
            var up = new Vector3(0, 1, 1).Normalized();
            var c = DrawCentre(fb, x.Entity) ?? bound.Centre;
            feet = c - up * (bound.Radius + 50) - Vector3.Up * FieldFade.RayLow;
            cam.LookAtFromPosition(c + up * (bound.Radius + 900), c, Vector3.Up);
            if (Fresh(x.Entity)) { target = x; break; }
        }
        if (target == null) { fails.Add($"fade: none of the {fadeable.Count} breakable Transparency objects on {xblock} is faded by the camera"); return; }
        await Frames(40);
        Shot("vibrate_4_fade_rest.png");
        var tp = target.Position;
        var fadeOutcome = model.Apply(Cast(target.Name, serial++, new Vec3(tp.X - 100, tp.Y, tp.Z)), 1_000_000, Now());
        await Drive(90);
        Shot("vibrate_5_fade_broken.png");
        bool broken = Fresh(target.Entity);
        await Drive(150);
        clock += target.Entity.Number("brokenTick") + target.Entity.Number("resetTimer") + 2000;
        model.Update(Now());
        await Drive(40);
        Shot("vibrate_6_fade_back.png");
        bool back = Fresh(target.Entity);
        driving = false;
        GD.Print($"vibrate field shot: fade on {xblock}: {target.Name} ({target.Entity.ModelName}): {fadeOutcome}, faded at rest True, broken {broken}, back {back}");
        if (fadeOutcome != FieldVibrates.Outcome.Broke || broken || !back)
            fails.Add($"fade: {target.Name}: cast {fadeOutcome}, faded while broken {broken} (want False), after the return {back} (want True)");
        draws.Detach();
    }
}
