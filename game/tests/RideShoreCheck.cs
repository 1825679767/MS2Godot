using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ride_shore.tscn) of a mount that does not swim at a shore: PCBase::FUN_141677f40
/// (pcbase.cpp:4037-4056) takes the rider off on water and MyPC::FUN_14152dbc0 (mypc.cpp:4576-4608) brings the mount back on
/// land, with a server that answers after 0, 200 and 500 ms (LiveSession's rules, <see cref="RideReturn"/>, on the real body):
/// - standing anywhere across the edge, water level with the land or lower, one ride off at most: no off and on again;
/// - walking along the edge and over a bridge of one cube the same;
/// - walking in and out sends one ride off and one ride on for each time;
/// - a fall into water from high up sends one ride off and no ride on;
/// - a request without an answer is sent again after <see cref="RideReturn.AnswerWaitMs"/>, not left with the mount on the water,
///   and out of the water nothing more is sent;
/// - a refused one (a battle mount) is asked once while the mount stands on the water, not on every frame.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RideShoreCheck : Node3D
{
    const float Dt = 1f / 60, Cube = 150f;
    const int StandSteps = 180;
    const float High = 120f;   // falls for longer than an idle pc takes to notice (MoveConfig.IdleFallDelay), so it lands: StateIdle anew
    static readonly RideOffAction Water = new(0, 1);
    static readonly RideOnAction Item = new(1, 1, 77, false, 50600001, 9001, 0, 0);
    static readonly float[] Levels = { 0f, -20f, -Cube };   // the water's top under the land's, one shore each

    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    PackSet packs;
    ModelBuilder builder;
    int mountId, frames;

    // the session: what LiveSession.Ride does with the requests and the answers
    RideReturn back = new();
    readonly Queue<(long At, bool On)> answers = new();
    long now;
    int answerMs, offs, ons, lost, refusals;
    bool refuse;

    static Vector3 Shore(int level) => new(level * 5000, 0, 0);
    static readonly Vector3 Bridge = new(-5000, 0, 0);

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        // land at z above 0, water below, as rows of cubes
        for (int i = 0; i < Levels.Length; i++)
            for (int x = -4; x < 4; x++)
                for (int z = -4; z < 4; z++)
                    Block(Shore(i) + new Vector3((x + 0.5f) * Cube, z < 0 ? Levels[i] : 0, (z + 0.5f) * Cube), z < 0);
        for (int x = -4; x <= 4; x++)
            for (int z = -4; z < 4; z++)
                Block(Bridge + new Vector3(x * Cube, x == 0 ? 0 : -20, (z + 0.5f) * Cube), x != 0);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-20000, -20000, -20000);
        pc.BoundsMax = new Vector3(20000, 20000, 20000);
        pc.RequestRideOffWater = () =>
        {
            if (refuse) { refusals++; return false; }
            if (!back.MaySend(now)) return true;
            back.Sent(Water, now);
            offs++;
            if (lost > 0) lost--;
            else answers.Enqueue((now + answerMs, false));
            return true;
        };
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    // a cube with its top centre at the point
    void Block(Vector3 top, bool water)
    {
        var sb = new StaticBody3D { Position = top + Vector3.Down * (Cube / 2) };
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(Cube, Cube, Cube) } };
        FieldBuilder.TagGround(cs, water ? "water" : "grass");
        if (water) cs.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        sb.AddChild(cs);
        AddChild(sb);
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        SetProcess(false);
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"ride shore: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Want(bool ok, string what) { if (!ok) fails.Add(what); }

    bool FindMount()
    {
        foreach (int id in packs.List("Xml").Where(e => e.StartsWith("riding/") && e.Count(c => c == '/') == 1 && e.EndsWith(".xml"))
            .Select(e => int.TryParse(e[7..^4], out int id) ? id : -1).Where(id => id > 0).OrderBy(id => id))
        {
            try
            {
                var d = RideData.Load(packs, id);
                if (d == null || d.Type != 0 || d.EnableSwim || d.HideRider || string.IsNullOrEmpty(d.Kfm)) continue;
                Mount.Load(packs, builder, id).Visual.Free();
                mountId = id;
                return true;
            }
            catch (Exception) { }
        }
        return false;
    }

    void Place(Vector3 at, int answer, bool mounted)
    {
        if (pc.Mount != null) pc.RideOff();
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = at;
        pc.ResetMotion();
        back.Clear(); answers.Clear();
        answerMs = answer; offs = ons = lost = 0;
        if (mounted) pc.RideOn(Mount.Load(packs, builder, mountId));
    }

    void Step()
    {
        now += 17;
        step.Invoke(pc, new object[] { (double)Dt });
        while (answers.Count > 0 && answers.Peek().At <= now)
        {
            if (answers.Dequeue().On) { back.RodeOn(); pc.RideOn(Mount.Load(packs, builder, mountId)); }
            else if (pc.Mount != null) { back.Answered(Water); pc.RideOff(); back.Keep(Water, Item); }
        }
        if (back.Pending && pc.Mount == null && RideReturn.StateAllows(pc.MoveStateId, pc.MoveSubStateId))
        {
            back.Take();
            ons++;
            answers.Enqueue((now + answerMs, true));
        }
    }

    void Steps(int n) { for (int i = 0; i < n; i++) Step(); }

    // the input that walks along world direction d
    Vector2 Toward(Vector3 d)
    {
        foreach (var i in new[] { new Vector2(0, 1), new Vector2(0, -1), new Vector2(1, 0), new Vector2(-1, 0) })
            if (pc.WorldDir(i).Dot(d) > 0.9f) return i;
        throw new InvalidOperationException($"no input walks {d}");
    }

    bool WalkTo(float z)
    {
        pc.Input2 = Toward(new Vector3(0, 0, Math.Sign(z - pc.GlobalPosition.Z)));
        int way = Math.Sign(z - pc.GlobalPosition.Z);
        for (int i = 0; i < 600 && (z - pc.GlobalPosition.Z) * way > 0; i++) Step();
        pc.Input2 = Vector2.Zero;
        return (z - pc.GlobalPosition.Z) * way <= 0;
    }

    void Run()
    {
        Want(FindMount(), "no riding row of a mount that neither swims nor runs on water");
        if (mountId == 0) return;
        Stand();
        Along();
        InAndOut();
        Fall();
        NoAnswer();
        Refused();
    }

    void Stand()
    {
        int onWater = 0, onLand = 0;
        for (int level = 0; level < Levels.Length; level++)
            foreach (int answer in new[] { 0, 200, 500 })
                for (float z = -40; z <= 40; z += 4)
                {
                    Place(Shore(level) + new Vector3(10, High, z), answer, true);
                    Steps(StandSteps);
                    string at = $"standing {z} from the edge, water {Levels[level]}, answers after {answer} ms";
                    Want(offs <= 1 && ons <= 1, $"{at}: {offs} ride offs, {ons} ride ons");
                    Want(pc.OnWater ? pc.Mount == null && offs == 1 : pc.Mount != null, $"{at}: ends mounted {pc.Mount != null} on water {pc.OnWater}, state {pc.State}, {offs} ride offs");
                    if (pc.OnWater) onWater++; else onLand++;
                }
        GD.Print($"ride shore: stood at {onWater + onLand} places, {onWater} in the water and {onLand} on land, one ride off at most each");
        Want(onWater > 10 && onLand > 10, $"{onWater} places in the water, {onLand} on land");
    }

    void Along()
    {
        for (int level = 0; level < Levels.Length; level++)
            foreach (float z in new[] { -2f, 0f, 2f })
            {
                Place(Shore(level) + new Vector3(-500, 10, z), 200, true);
                Steps(20);
                pc.Input2 = Toward(Vector3.Right);
                for (int i = 0; i < 300 && pc.GlobalPosition.X < Shore(level).X + 500; i++) Step();
                pc.Input2 = Vector2.Zero;
                Steps(60);
                GD.Print($"ride shore: along the edge {z}, water {Levels[level]}: {offs} ride offs, {ons} ride ons, at {pc.GlobalPosition - Shore(level)}");
                Want(offs <= 1 && ons <= 1, $"along the edge {z}, water {Levels[level]}: {offs} ride offs, {ons} ride ons");
            }
        Place(Bridge + new Vector3(0, 10, 500), 200, true);
        Steps(20);
        bool over = WalkTo(-500);
        Want(over && offs == 0 && pc.Mount != null, $"over the bridge: there {over}, {offs} ride offs, mounted {pc.Mount != null}");
    }

    void InAndOut()
    {
        foreach (int answer in new[] { 0, 200, 500 })
        {
            Place(Shore(1) + new Vector3(10, 10, 300), answer, true);
            Steps(20);
            for (int turn = 1; turn <= 4; turn++)
            {
                bool there = WalkTo(-200);
                Steps(60);
                Want(there && offs == turn && ons == turn - 1 && pc.Mount == null, $"answers after {answer} ms, time {turn} in: there {there}, {offs} ride offs, {ons} ride ons, mounted {pc.Mount != null}");
                there = WalkTo(300);
                Steps(60);
                Want(there && offs == turn && ons == turn && pc.Mount != null, $"answers after {answer} ms, time {turn} out: there {there}, {offs} ride offs, {ons} ride ons, mounted {pc.Mount != null}");
            }
        }
    }

    void Fall()
    {
        Place(Shore(1) + new Vector3(10, 1500, -300), 200, true);
        for (int i = 0; i < 600 && !pc.OnWater; i++) Step();
        Steps(120);
        Want(pc.OnWater && pc.Mount == null && offs == 1 && ons == 0, $"a fall from 1500 into water: on water {pc.OnWater}, mounted {pc.Mount != null}, {offs} ride offs, {ons} ride ons");
    }

    void Refused()
    {
        Place(Shore(1) + new Vector3(10, High, -300), 200, true);
        refuse = true;
        Steps(120);
        Want(pc.OnWater && pc.Mount != null && refusals == 1, $"refused on water for 2 s: on water {pc.OnWater}, mounted {pc.Mount != null}, asked {refusals} times, want 1");
        refuse = false;
    }

    void NoAnswer()
    {
        Place(Shore(1) + new Vector3(10, High, -300), 200, true);
        lost = 1;
        Steps(90);
        Want(pc.Mount != null && offs == 1, $"no answer, after 1.5 s: mounted {pc.Mount != null}, {offs} ride offs");
        Steps(240);
        Want(pc.Mount == null && offs == 2, $"no answer, after 5.5 s: mounted {pc.Mount != null}, {offs} ride offs, want the second one answered");

        Place(Shore(1) + new Vector3(10, High, -60), 200, true);
        lost = 1;
        for (int i = 0; i < 120 && offs == 0; i++) Step();
        bool wet = pc.OnWater && offs == 1;
        pc.GlobalPosition = Shore(1) + new Vector3(10, High, 300);   // a mount without a swim speed stays where it is: moved by the server
        pc.ResetMotion();
        Steps(240);
        Want(wet && !pc.OnWater && offs == 1 && pc.Mount != null, $"out of the water before the second one: asked {wet}, on water {pc.OnWater}, {offs} ride offs, mounted {pc.Mount != null}");
    }
}
