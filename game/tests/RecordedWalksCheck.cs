using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Measures (res://tests/recorded_walks.tscn): the own pc on the fields themselves with the keys of recorded walks, beside the way
/// the original took. A window starts at the recorded place and has at most 1.2 s; the keys, the camera and the times are the
/// record's (a record holds the keys the next frame moves by). Env: MS2_WALKS, the windows ("map id", "run file ms x y z rate",
/// "at ms x y z state sub keyx keyy camera", x right, y forward of a camera turned by that many degrees) on the game's axes and MS2_WALKS_OUT, one line per window: map, file, ms, start, the
/// largest distance to the recorded place, the first time it was over 5 units, both places then, the states of both.
/// MS2_WALKS_TRACE names windows (their ms, commas between) whose whole way is printed.
/// Prints how many windows stay within 5 units. No recording, no windows: quits with 0. Needs MS2_DATA and MS2_NIFXML.
/// </summary>
public partial class RecordedWalksCheck : Node3D
{
    const double Frame = 1.0 / 60;
    const float Off = 5f;
    const double Lag = 0.1;
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<(int Map, List<Run> Runs)> maps = new();
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    FlatLibrary flats;
    Player pc;
    Action<double> step;
    StreamWriter output;
    Node3D world;
    FieldMap map;
    Ms2.Ui.BreakableObjects markers;
    World.FieldBreakables boxes;
    int at, wait, windows, within;

    sealed record Run(string File, string Ms, Vector3 Start, float Rate) { public readonly List<Rec> Recs = new(); }
    readonly record struct Rec(double T, Vector3 Pos, int State, Vector2 Keys, float Camera);

    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static Vector3 Up(string x, string y, string z) => new(F(x), F(z), -F(y));
    static string Env(string name) => System.Environment.GetEnvironmentVariable(name);

    public override void _Ready()
    {
        if (Env("MS2_WALKS") is not { Length: > 0 } path) { GD.Print("recorded walks: no recording (MS2_WALKS)"); GetTree().Quit(); SetProcess(false); return; }
        foreach (var line in File.ReadLines(path))
        {
            var t = line.Split(' ');
            if (t[0] == "map") maps.Add((int.Parse(t[1]), new()));
            else if (t[0] == "run") maps[^1].Runs.Add(new Run(t[1], t[2], Up(t[3], t[4], t[5]), F(t[6])));
            else if (t[0] == "at") maps[^1].Runs[^1].Recs.Add(new Rec(F(t[1]) / 1000, Up(t[2], t[3], t[4]), int.Parse(t[5]), new Vector2(F(t[7]), F(t[8])), F(t[9])));
        }
        output = new StreamWriter(Env("MS2_WALKS_OUT") ?? "recorded_walks.tsv") { AutoFlush = true };
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var visual = new Node3D();
        var anim = new AnimationPlayer();
        visual.AddChild(anim);
        pc = Player.Create(visual, anim, faceGrids);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.CheckClimb = false;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Action<double>>(pc);
        Settings.GroundSnap = Settings.CeilingBump = Settings.ResponsiveRope = false;
        Settings.CrispDiagonalRelease = true;      // the recorded keys come after the original's own hold of a diagonal
    }

    public override void _Process(double delta)
    {
        try
        {
            if (world == null)
            {
                if (at == maps.Count)
                {
                    SetProcess(false);
                    output.Dispose();
                    GD.Print($"recorded walks: {windows} windows, {within} within {Off} units{(fails.Count == 0 ? "" : ", FAIL\n  " + string.Join("\n  ", fails))}");
                    GetTree().Quit(fails.Count == 0 ? 0 : 1);
                    return;
                }
                map = FieldMap.Load(packs, flats ??= new FlatLibrary(packs), FieldData.XBlockOf(packs, maps[at].Map) ?? throw new InvalidOperationException("no field"));
                var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                foreach (var _ in fb.BuildSteps(map)) { }
                world = fb.World;
                AddChild(world);
                markers = new Ms2.Ui.BreakableObjects { Pick = _ => 0 };
                markers.AttachField(map.Entities);
                boxes = new World.FieldBreakables(markers, fb.BreakableMeshDraws, fb.BreakableFadeDraws, fb.Colliders);
                AddChild(boxes.Fader);
                pc.Platforms = markers;
                wait = 3;
                return;
            }
            if (--wait > 0) return;
            foreach (var r in maps[at].Runs) Walk(maps[at].Map, r);
        }
        catch (Exception e) { fails.Add($"{maps[Math.Min(at, maps.Count - 1)].Map}: {(e.InnerException ?? e).Message}"); }
        if (boxes != null) { boxes.Detach(); RemoveChild(boxes.Fader); boxes.Fader.QueueFree(); boxes = null; }
        pc.Platforms = markers = null;
        if (world != null) { RemoveChild(world); world.QueueFree(); world = null; }
        at++;
    }

    readonly List<(double T, Vector3 Pos, Player.MoveState State)> way = new();

    void Walk(int field, Run r)
    {
        var speed = new Ms2.Net.Replay.OwnMoveSpeed();
        speed.GetType().GetField("pcRate", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(speed, r.Rate);
        pc.MoveSpeed = speed;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.CameraYaw = 0;
        pc.EnterIdleOrFall(true);
        // a record cuts the fractions off (towards 0): the middle of what the place may have been, and the feet on the floor, not in it
        pc.GlobalPosition = r.Start + new Vector3(0.5f * Mathf.Sign(r.Start.X), 0.9f, 0.5f * Mathf.Sign(r.Start.Z));
        pc.ResetMotion();
        way.Clear();
        way.Add((0, r.Start, pc.State));
        double now = 0;
        for (int k = 0; k + 1 < r.Recs.Count; k++)
        {
            var rec = r.Recs[k];
            double dt = r.Recs[k + 1].T - rec.T;
            int n = Math.Max(1, (int)Math.Round(dt / Frame));
            bool jump = rec.State == 6 && (k == 0 || r.Recs[k - 1].State != 6);
            pc.CameraYaw = Mathf.DegToRad(rec.Camera);
            for (int i = 0; i < n; i++)
            {
                pc.Input2 = rec.Keys;
                pc.JumpHeld = jump && i < 3 && (i == 0 || pc.State != Player.MoveState.Jump);
                step(dt / n);
                now += dt / n;
                way.Add((now, pc.GlobalPosition, pc.State));
            }
        }
        if (Env("MS2_WALKS_TRACE") is { } trace && trace.Split(',').Contains(r.Ms))
            foreach (var w in way) GD.Print(string.Format(CultureInfo.InvariantCulture, "trace {0} {1:0} {2:0.00},{3:0.00},{4:0.00} {5}", r.Ms, w.T * 1000, w.Pos.X, -w.Pos.Z, w.Pos.Y, w.State));
        windows++;
        float worst = 0;
        string first = "-";
        foreach (var rec in r.Recs)
        {
            // where the way leaves the recorded one, not when: the nearest place within the time of a few frames
            float off = float.MaxValue;
            var near = way[0];
            for (int i = 0; i < way.Count; i++)
            {
                if (Math.Abs(way[i].T - rec.T) > Lag) continue;
                float d = way[i].Pos.DistanceTo(rec.Pos);
                if (i + 1 < way.Count && way[i + 1].T - rec.T <= Lag)
                    d = Math.Min(d, Geometry3D.GetClosestPointToSegment(rec.Pos, way[i].Pos, way[i + 1].Pos).DistanceTo(rec.Pos));
                if (d < off) { off = d; near = way[i]; }
            }
            if (off == float.MaxValue) continue;
            if (off > Off && first == "-")
                first = string.Format(CultureInfo.InvariantCulture, "{0:0} ms {1:0},{2:0},{3:0} {4} : {5:0.#},{6:0.#},{7:0.#} {8}", rec.T * 1000,
                    rec.Pos.X, -rec.Pos.Z, rec.Pos.Y, rec.State, near.Pos.X, -near.Pos.Z, near.Pos.Y, near.State);
            worst = Math.Max(worst, off);
        }
        if (worst <= Off) within++;
        output.Write(string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3:0},{4:0},{5:0}\t{6:0.0}\t{7}\t{8}\t{9}\n", field, r.File, r.Ms, r.Start.X, -r.Start.Z, r.Start.Y, worst,
            first, string.Join(',', r.Recs.Select(x => x.State).Distinct()), string.Join(',', way.Select(x => x.State).Distinct())));
    }
}
