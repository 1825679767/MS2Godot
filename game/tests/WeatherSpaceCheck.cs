using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/weather_space.tscn) of the field weather while the player walks: the sky object rides 1500
/// units ahead of the camera (FUN_1411aab90, effectservice.cpp:2443), and its flakes, drops and leaves stay where they are in
/// the world, as their systems have "World Space" on (NiPSParticleSystem::UpdateWorldData, NiPSParticleSystem.cpp:509-520).
/// One system of the data has it off, the splashes of the heavy rain (eff_cam_rain_heavy, Blizzard02): they move along, in the
/// client too. Every fall type the fields' map effects name is run for four seconds, then the camera jumps 300 units
/// sideways and the live particles are compared with where they were.
/// Quits with 0 when all hold, else 1. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// </summary>
public partial class WeatherSpaceCheck : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly Vector3 Walk = new(300, 0, 0);

    public override void _Ready()
    {
        var fails = new List<string>();
        try { Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("weather space: " + f);
        GD.Print(fails.Count == 0 ? "weather space: PASS" : $"weather space: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new EffectTable(packs);
        var byFall = new SortedDictionary<int, string>();
        foreach (var fx in FieldData.Document(packs).Descendants("ui").Select(u => (string)u.Attribute("mapEffectId")).Where(s => !string.IsNullOrEmpty(s)).Distinct())
            if (table.Get(fx)?.LastOrDefault(p => p.Type == "weather") is { } part && part.FallType > 0) byFall.TryAdd(part.FallType, fx);
        if (byFall.Count == 0) { fails.Add("no field names a weather"); return; }
        var cam = new Camera3D { Current = true };
        AddChild(cam);
        foreach (var (fall, id) in byFall)
        {
            if (FieldWeather.Create(packs, builder, id) is not { } sky) { fails.Add($"fall type {fall} ({id}): no sky object"); continue; }
            AddChild(sky);
            cam.Position = Vector3.Zero;
            var fx = sky.GetNode<EffectInstance>("Sky");
            for (int i = 0; i < 240; i++) { sky._Process(1 / 60.0); fx._Process(1 / 60.0); }
            var before = Particles(fx);
            cam.Position = Walk;
            sky._Process(1e-6); fx._Process(1e-6);
            var after = Particles(fx);
            foreach (var (system, world, points) in before)
            {
                var now = after.First(a => a.System == system).Points;
                int n = Math.Min(points.Count, now.Count);
                if (n == 0) continue;
                float worst = 0;
                for (int i = 0; i < n; i++) worst = Math.Max(worst, now[i].DistanceTo(world ? points[i] : points[i] + Walk));
                GD.Print($"weather space: fall type {fall} {system}: {n} particles, world space {world}, at most {worst:F3} off after a camera step of {Walk.X}");
                if (worst > 0.5f) fails.Add($"fall type {fall} {system}: a particle is {worst:F1} off after the camera moved");
                if (!world && !(fall == 4 && system == "Blizzard02")) fails.Add($"fall type {fall} {system}: not a world space system");
            }
            if (before.Sum(b => b.Points.Count) == 0) fails.Add($"fall type {fall} ({id}): no particles after four seconds");
            sky.Free();
        }
    }

    /// <summary>The live particles' world places, by system.</summary>
    static List<(string System, bool World, List<Vector3> Points)> Particles(EffectInstance fx)
    {
        var list = new List<(string, bool, List<Vector3>)>();
        var z = (Node3D)typeof(EffectInstance).GetField("z", Private)!.GetValue(fx);
        foreach (var ps in (IEnumerable)typeof(EffectInstance).GetField("systems", Private)!.GetValue(fx)!)
        {
            var def = (ParticleSystemDef)ps.GetType().GetField("Def")!.GetValue(ps);
            var pos = (Vector3[])ps.GetType().GetField("Pos")!.GetValue(ps);
            int n = (int)ps.GetType().GetField("Count")!.GetValue(ps);
            var points = new List<Vector3>(n);
            for (int i = 0; i < n; i++) points.Add(z.GlobalTransform * pos[i]);
            list.Add((def.Name, def.WorldSpace, points));
        }
        return list;
    }
}
