using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Replay;
using Ms2Godot.World;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/move_effects.tscn) of the own pc's move effects on its built body and the data's
/// groundeffect rows, wired as the field wires them (Field.cs: the player's StepKey and Landed to FootstepSounds, its
/// effect files to GroundEffects):
/// - the steps come from the body's text keys (PCBase::TextKeyEvent, pcbase.cpp:997-1008): Run_A's run0/run1 and Walk_A's
///   walk on a grass floor and on a stone floor (an entity with no MapAttribute, "default"), SwimRun_A's run0..run5 and
///   SwimIdle_A's walk on water; each step plays one file per &lt;effects&gt; block of that ground's row
///   (CGroundEffectDataManager::GetEffectFiles, groundeffectdata.cpp:249-270), and the nif parts start effect instances;
/// - the kept swim effects: StateIdle on water starts PC::GetSwimEffectName(0x30) (stateidle.cpp:177-183), StateSwim
///   0x31 (stateswim.cpp:93), each leave stops its own (stateidle.cpp:202, stateswim.cpp:137);
/// - a step allocates nothing once its ground is read;
/// - a finished step effect is taken back and played again in place of a new one, and draws as a new one does
///   (GroundEffects' finished effects, EffectInstance.Restart), for a grass run and a swim wave (mesh particles).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class MoveEffectsCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<(string Ground, string Action, string File)> played = new();
    readonly List<(string Ground, string Action)> stepped = new();
    readonly List<string> tubes = new();
    Player pc;
    FootstepSounds steps;
    GroundEffectTable table;
    GroundEffects fx;
    PackSet packs; ModelBuilder builder;
    List<string> runFiles = new(), swimFiles = new();
    MethodInfo step;
    int frames, nextTube;
    const float Dt = 1f / 60;
    static readonly Vector3 Grass = new(0, 0, 0), Stone = new(0, 0, 3000), Water = new(3000, 0, 0);

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        Floor(Grass, "grass", false);
        Floor(Stone, "", false);
        Floor(Water, "water", true);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-10000, -10000, -10000);
        pc.BoundsMax = new Vector3(10000, 10000, 10000);
        pc.GlobalPosition = Grass + new Vector3(0, 150, 0);

        // Field.cs's wiring, with the data's table and the effect scene runtime
        table = new GroundEffectTable(p => packs.Exists("Xml", p) ? System.Text.Encoding.UTF8.GetString(packs.Read("Xml", p)) : null);
        steps = new FootstepSounds(null, table, pc);
        AddChild(steps);
        fx = new GroundEffects(packs, builder);
        AddChild(fx);
        steps.EffectFile = f => { played.Add((steps.LastGround, steps.LastAction, f)); fx.Play(f, pc.GlobalPosition, 0); };
        steps.Ground = () => pc.GroundMaterial;
        steps.Allows = (action, g) => Ms2.Net.Replay.GroundEffectGate.Allows(true, 0, pc.InBattle, action, g, false, true, true);
        pc.StepKey += k => stepped.Add((pc.GroundMaterial, k));
        pc.StepKey += steps.Step;
        pc.Landed += steps.Land;
        pc.SwimTubes.Start = a => { tubes.Add($"start {a:x}"); return ++nextTube; };
        pc.SwimTubes.Stop = id => tubes.Add($"stop {id}");
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    // a floor the player stands on: 2400 x 2400, its top at y 150 (MS2 cubes stand on their entity's Z)
    void Floor(Vector3 at, string material, bool water)
    {
        var sb = new StaticBody3D { Position = at + new Vector3(0, 75, 0) };
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2400, 150, 2400) } };
        FieldBuilder.TagGround(cs, material);
        if (water) cs.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        sb.AddChild(cs);
        AddChild(sb);
    }

    // a physics step, then the idle frame's animation advance (the body's keys are read on the next step)
    void Steps(float seconds)
    {
        for (float t = 0; t < seconds - 1e-4f; t += Dt)
        {
            step.Invoke(pc, new object[] { (double)Dt });
            pc.Anim?.Advance(Dt);
        }
    }

    void Where(string what) => GD.Print($"move effects: {what}: at {pc.GlobalPosition}, {pc.State}, anim {pc.CurrentAnim}, ground '{pc.GroundMaterial}', water {pc.OnWater}");

    // onto another floor: dropped from above with a moment of input (an idle pc does not start a fall), so the landing's ray
    // reads the new floor; then a rest
    void Drop(Vector3 floor)
    {
        pc.GlobalPosition = floor + new Vector3(0, 400, 0);
        pc.Input2 = new Vector2(0, 1);
        Steps(0.1f);
        pc.Input2 = Vector2.Zero;
        Steps(1.5f);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Clear() { played.Clear(); stepped.Clear(); tubes.Clear(); }

    // the phase's steps: each on the expected ground, its actions in the allowed set, and each file from its row's blocks
    void Phase(string what, string ground, string[] actions, bool everyAction)
    {
        Where(what);
        var seen = stepped.Select(s => s.Action).Distinct().OrderBy(a => a, StringComparer.Ordinal).ToList();
        GD.Print($"move effects: {what}: {stepped.Count} steps ({string.Join(" ", seen)}) on '{string.Join(",", stepped.Select(s => s.Ground).Distinct())}', " +
                 $"{played.Count} files ({string.Join(", ", played.Select(p => p.File).Distinct())})");
        Expect(stepped.Count >= 3, $"{what}: {stepped.Count} steps");
        Expect(stepped.All(s => s.Ground == ground), $"{what}: a step off '{ground}'");
        Expect(seen.All(actions.Contains), $"{what}: actions {string.Join(" ", seen)}");
        if (everyAction) Expect(actions.All(seen.Contains), $"{what}: not every key of {string.Join(" ", actions)} stepped");
        var rows = table.Actions(ground).ToDictionary(a => a.Action, a => a.Blocks);
        foreach (var (g, action, file) in played)
            Expect(rows.TryGetValue(action, out var blocks) && blocks.Any(b => b.Contains(file)), $"{what}: {file} is not in {g}/{action}");
        Expect(played.Count > 0, $"{what}: no effect file played");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames != 3) return;
        SetPhysicsProcess(false);
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"move effects: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        Expect(pc.Anims?.Kf != null, "no kf keys");
        Steps(0.5f);                       // land and rest: the material refreshed
        Clear();

        pc.Input2 = new Vector2(0, 1);
        Steps(2f);
        Phase("run on grass", "grass", new[] { "run0", "run1" }, true);
        runFiles = played.Select(p => p.File).Distinct().ToList();
        int fxBefore = fx.Played;

        Clear();
        pc.WalkMode = true;
        Steps(2f);
        Phase("walk on grass", "grass", new[] { "walk" }, true);
        pc.WalkMode = false;
        pc.Input2 = Vector2.Zero;

        Drop(Stone);
        Clear();
        pc.Input2 = new Vector2(0, 1);
        Steps(2f);
        Phase("run on stone", "default", new[] { "run0", "run1" }, true);
        pc.Input2 = Vector2.Zero;
        Expect(fx.Played > 0 || fxBefore > 0, "no nif part of a ground step made an effect instance");

        Drop(Water);
        Expect(pc.OnWater && pc.ClientStateId == SwimEffects.StateIdle, $"on the water: OnWater {pc.OnWater}, state {pc.ClientStateId:x}");
        Expect(pc.SwimTubes.IdleEffect != 0 && tubes.Count > 0 && tubes[0] == "start 30", $"water idle effect: {string.Join(", ", tubes)}");
        Clear();
        Steps(3f);
        Phase("idle on water", "water", new[] { "walk" }, true);
        int swimBefore = fx.Played;

        Clear();
        int idle = pc.SwimTubes.IdleEffect;
        pc.Input2 = new Vector2(0, 1);
        Steps(3f);
        Expect(pc.ClientStateId == SwimEffects.StateSwim, $"swim: state {pc.ClientStateId:x}");
        Expect(tubes.Count >= 2 && tubes[0] == $"stop {idle}" && tubes[1] == "start 31", $"swim effects: {string.Join(", ", tubes)}");
        Expect(pc.SwimTubes.RunEffect != 0 && pc.SwimTubes.IdleEffect == 0, "the run effect is not kept while swimming");
        Phase("swim", "water", new[] { "run0", "run1", "run2", "run3", "run4", "run5" }, true);
        swimFiles = played.Where(p => p.Action != "run0").Select(p => p.File).Distinct().ToList();
        Expect(fx.Played > swimBefore, "no swim wave effect instance");

        tubes.Clear();
        int run = pc.SwimTubes.RunEffect;
        pc.Input2 = Vector2.Zero;
        Steps(0.5f);
        Expect(tubes.Count >= 2 && tubes[0] == $"stop {run}" && tubes[1] == "start 30", $"swim to water idle: {string.Join(", ", tubes)}");

        // on a mount the rider is in StateRide and the ridee's StateIdle and StateSwim start nothing (state.cpp:789-792):
        // the ride on stops the water idle effect, the mount's idle and runs on water start none, the ride off starts it again
        tubes.Clear();
        int waterIdle = pc.SwimTubes.IdleEffect;
        pc.RideOn(new Mount { Data = new Movement.RideData { Id = 1, RunSpeed = 5, EnableSwim = true }, Visual = new Node3D() });
        Steps(1f);
        pc.Input2 = new Vector2(0, 1);
        Steps(1f);
        pc.Input2 = Vector2.Zero;
        Steps(1f);
        Expect(tubes.Count == 1 && tubes[0] == $"stop {waterIdle}" && pc.SwimTubes.IdleEffect == 0 && pc.SwimTubes.RunEffect == 0,
            $"mounted on water: {string.Join(", ", tubes)}");
        tubes.Clear();
        pc.RideOff();
        Steps(0.5f);
        Expect(pc.OnWater && tubes.Count >= 1 && tubes[0] == "start 30", $"ride off on water: {string.Join(", ", tubes)}");

        // a mount that neither swims nor runs on water sends its rider off by itself (pcbase.cpp:4037-4056)
        pc.RideOn(new Mount { Data = new Movement.RideData { Id = 2, RunSpeed = 5 }, Visual = new Node3D() });
        Steps(0.5f);
        Expect(pc.OnWater && pc.Mount == null, "a mount that cannot swim keeps its rider on water");

        // a step allocates nothing once its ground is read (no sound bank: the table and the effect file hand-off)
        steps.EffectFile = null;
        foreach (var a in new[] { "walk", "run0", "run1", "run5", "rundash1", "land" }) steps.Step(a);
        long least = long.MaxValue;
        for (int r = 0; r < 5; r++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) { steps.Step("run1"); steps.Step("walk"); steps.Step("rundash1"); steps.Step("land"); }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        GD.Print($"move effects: 800 steps on water allocate {least} B; {fx.Played} effect instances in all");
        Expect(least == 0, $"800 steps allocate {least} B");

        Reuse("grass run", runFiles);
        Reuse("swim wave", swimFiles);
    }

    static void Tick(GroundEffects g, List<EffectInstance> into)
    {
        into.Clear();
        for (int i = 0; i < g.GetChildCount(); i++) into.Add((EffectInstance)g.GetChild(i));
        foreach (var e in into) e._Process(Dt);           // a finished one leaves g here (Release)
    }

    static int VisibleMeshes(Node n)
    {
        int c = n is MeshInstance3D m && m.IsVisibleInTree() ? 1 : 0;
        for (int i = 0; i < n.GetChildCount(); i++) c += VisibleMeshes(n.GetChild(i));
        return c;
    }

    /// <summary>The file's effects played to their end, then played again at another place: the same instances come back
    /// (none built), and on every frame to their end they emit and show what a new GroundEffects' new instances do. The
    /// first of the files that makes an effect (a sound-only file makes none).</summary>
    void Reuse(string what, List<string> files)
    {
        var g = new GroundEffects(packs, builder); AddChild(g);
        var h = new GroundEffects(packs, builder); AddChild(h);
        var tmp = new List<EffectInstance>();
        string file = null;
        foreach (var f in files) { g.Play(f, Grass, 0); if (g.GetChildCount() > 0) { file = f; break; } }
        if (file == null) { fails.Add($"{what}: none of {string.Join(", ", files)} makes an effect"); return; }
        int n = g.GetChildCount();
        int built0 = g.Built, played0 = g.Played;
        var first = new List<EffectInstance>();
        for (int i = 0; i < n; i++) first.Add((EffectInstance)g.GetChild(i));
        for (int f = 0; f < 1200 && g.GetChildCount() > 0; f++) Tick(g, tmp);
        Expect(n > 0 && g.GetChildCount() == 0 && g.Released == n, $"{what}: {n} effects, {g.GetChildCount()} left, {g.Released} taken back");
        var at = new Vector3(100, 20, -300);
        g.Play(file, at, 0.1f);
        h.Play(file, at, 0.1f);
        bool same = g.GetChildCount() == n && h.GetChildCount() == n;
        for (int i = 0; same && i < n; i++) same = first.Contains((EffectInstance)g.GetChild(i));
        Expect(same && g.Built == built0 && g.Played == played0 + n, $"{what}: played again {g.GetChildCount()} of {n}, built {g.Built}, same instances {same}");
        string diff = null;
        int frames = 0, emitted = 0, shown = 0;
        for (int f = 0; f < 1200 && diff == null && (g.GetChildCount() > 0 || h.GetChildCount() > 0); f++, frames++)
        {
            Tick(g, tmp); Tick(h, tmp);
            if (g.GetChildCount() != h.GetChildCount()) { diff = $"frame {f}: {g.GetChildCount()} vs {h.GetChildCount()} alive"; break; }
            for (int i = 0; i < g.GetChildCount() && diff == null; i++)
            {
                var a = (EffectInstance)g.GetChild(i); var b = (EffectInstance)h.GetChild(i);
                int va = VisibleMeshes(a), vb = VisibleMeshes(b);
                if (a.ParticlesEmitted != b.ParticlesEmitted || va != vb || !a.GlobalTransform.IsEqualApprox(b.GlobalTransform) || a.Finished != b.Finished)
                    diff = $"frame {f} effect {i}: emitted {a.ParticlesEmitted}/{b.ParticlesEmitted}, meshes shown {va}/{vb}, at {a.GlobalPosition}/{b.GlobalPosition}";
                emitted = Math.Max(emitted, a.ParticlesEmitted); shown = Math.Max(shown, va);
            }
        }
        GD.Print($"move effects: {what} ({file}): {n} effects taken back and played again, {frames} frames to their end as new ones: up to {emitted} particles, {shown} meshes shown{(diff != null ? ", " + diff : "")}");
        Expect(diff == null, $"{what}: played again differs from new: {diff}");
        Expect(emitted > 0 || shown > 0, $"{what}: nothing drawn");
        g.QueueFree(); h.QueueFree();
    }
}
