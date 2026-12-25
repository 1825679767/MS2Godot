using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Navigation;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_floor.tscn) of the offline return's position test: <see cref="FieldFloor.Near"/>, which
/// asks the field's collision, against the server's test on the navmesh (FieldNavigation.ValidPosition). Per field, over the
/// 150 grid of the return points (PlayerFallReturn.Align + 150):
/// - the points a return can go to, 150 above a floor the player stands on (every floor of every fourth column): both say
///   yes for at least MS2_FLOOR_AGREE percent (default 97) of those the navmesh takes;
/// - points in the void beside the field: no;
/// - the ms per question.
/// Fields: MS2_FLOOR_FIELDS (comma separated xblocks or field ids), else Tria and a dungeon room. Needs MS2_DATA and
/// MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class FieldFloorCheck : Node3D
{
    static readonly string[] DefaultFields = { "02000001_tw_tria", "02000419_bf" };
    const uint DownGroups = 0x389;
    readonly List<string> fails = new();
    readonly RayQuery down = RayQuery.CastRay(DownGroups);
    PackSet packs;
    ModelBuilder builder;
    string[] fields;
    double agree = 97;
    int index, wait;
    Node3D world;
    FieldMap map;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var env = System.Environment.GetEnvironmentVariable("MS2_FLOOR_FIELDS");
        fields = string.IsNullOrEmpty(env) ? DefaultFields : env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < fields.Length; i++)
            if (int.TryParse(fields[i], out int id)) fields[i] = FieldData.FindById(packs, id)?.XBlock ?? fields[i];
        if (double.TryParse(System.Environment.GetEnvironmentVariable("MS2_FLOOR_AGREE"), System.Globalization.CultureInfo.InvariantCulture, out double a)) agree = a;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (world == null)
        {
            if (index == fields.Length)
            {
                GD.Print(fails.Count == 0 ? "field floor: PASS" : "field floor: FAIL\n  " + string.Join("\n  ", fails));
                GetTree().Quit(fails.Count == 0 ? 0 : 1);
                SetPhysicsProcess(false);
                return;
            }
            try
            {
                map = FieldMap.Load(packs, new FlatLibrary(packs), fields[index]);
                var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                foreach (var _ in fb.BuildSteps(map)) { }
                AddChild(world = fb.World);
                wait = 3;
            }
            catch (Exception e) { fails.Add($"{fields[index]}: {e}"); index++; }
            return;
        }
        if (--wait > 0) return;
        try { Compare(fields[index]); }
        catch (Exception e) { fails.Add($"{fields[index]}: {e}"); }
        world.Free();
        world = null;
        index++;
    }

    void Compare(string name)
    {
        var nav = FieldNavigation.Build(packs, AssetIndex.For(packs), ModelBuilder.SharedSpec(Settings.NifXml), new FlatLibrary(packs), name);
        if (nav == null) { GD.Print($"field floor: {name}: no navigation geometry"); return; }
        var space = GetWorld3D().DirectSpaceState;
        Vector3 min = Vector3.Inf, max = -Vector3.Inf;
        foreach (var e in map.Entities)
        {
            if (!string.Equals(e.Get("doesMakeTOK"), "true", StringComparison.OrdinalIgnoreCase)) continue;
            var p = FieldBuilder.ToGodotPoint(e.Position);
            min = min.Min(p); max = max.Max(p);
        }
        bool Server(Vector3 g) => nav.ValidPosition(g.X, -g.Z, g.Y);
        var points = new List<Vector3>();
        for (float x = MathF.Round(min.X / 150) * 150; x <= max.X; x += 300)
            for (float z = MathF.Round(min.Z / 150) * 150; z <= max.Z; z += 300)
            {
                var from = new Vector3(x, max.Y + 1500, z);
                for (int i = 0; i < 64 && down.Nearest(space, from, new Vector3(x, min.Y - 1500, z), default, DownGroups) is { } hit; i++)
                {
                    from = hit.Position + Vector3.Down;
                    if (hit.Normal.Y > 0.7f) points.Add(new Vector3(x, MathF.Floor(MathF.Round(hit.Position.Y) / 150) * 150 + 150, z));
                }
            }
        int both = 0, navOnly = 0, floorOnly = 0, neither = 0, shown = 0;
        long ticks = 0;
        double most = 0;
        foreach (var p in points)
        {
            long t0 = Stopwatch.GetTimestamp();
            bool floor = FieldFloor.Near(space, p);
            double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            ticks += Stopwatch.GetTimestamp() - t0;
            most = Math.Max(most, ms);
            bool server = Server(p);
            if (floor && server) both++;
            else if (server) { navOnly++; if (shown++ < 5) GD.Print($"field floor: {name}: only the navmesh at {p}"); }
            else if (floor) floorOnly++;
            else neither++;
        }
        int beside = 0;
        for (int i = 0; i < 64; i++)
            if (FieldFloor.Near(space, new Vector3(min.X - 3000 - i * 150, (min.Y + max.Y) / 2, min.Z - 3000))) beside++;
        double share = both + navOnly == 0 ? 100 : 100.0 * both / (both + navOnly);
        GD.Print($"field floor: {name}: {points.Count} points, both {both}, only navmesh {navOnly}, only collision {floorOnly}, neither {neither}: " +
                 $"{share:F1}% of the navmesh's; {ticks * 1000.0 / Stopwatch.Frequency / Math.Max(1, points.Count):F3} ms each, most {most:F2} ms");
        if (points.Count == 0) fails.Add($"{name}: no point to ask");
        if (share < agree) fails.Add($"{name}: {share:F1}% of the navmesh's points have a floor, {agree}% wanted");
        if (beside > 0) fails.Add($"{name}: {beside} of 64 points in the void have a floor");
    }
}
