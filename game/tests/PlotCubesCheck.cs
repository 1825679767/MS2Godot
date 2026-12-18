using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/plot_cubes.tscn) of a town's plots under their owners' cubes: Lith Harbor (2000062, a field with a UGC
/// map) built as Field builds it (<see cref="Field.MapCubeIndex"/>: its plots' map cubes indexed), then a LoadCubes as on entry with a floor cube at each
/// cell of the plots' own ground cubes (the map's MS2CubeProp entities with a CubeSalableGroup). OnLoadCubes mode 0 removes the
/// cube at each loaded key (FUN_1410c1910 with 0, scenestategame.cpp:10857-10897), so every ground cube must be indexed with its
/// draws, its draws folded and a down ray must hit the placed cube's body; a ground cube left drawn sits in the placed cube's
/// place and the two z-fight. Then the cubes leave again as the client takes them: one loaded cube removed without keep
/// (ResponseCube remove, FUN_1410c4b50 to FUN_1410c2610) and the last plot cleared (a plot release, FUN_1410c2a90): each
/// ground cube comes back (FUN_1410be0c0), drawn again, and a down ray at its cell hits its rebuilt 150 box. Then <c>--frames N</c> frames at each plot (or <c>--group G</c>) must render the same pixels at
/// its ground cells (9x9 patches at their projected centres) in a row (not headless), the first saved as <c>plot-G.png</c> under <c>--dir</c>. Freed, no field body is left.
/// Needs MS2_DATA (either data set: both have Lith's plots) and MS2_NIFXML (or local.cfg). Quits with 0 when every check
/// holds, else 1.
/// </summary>
public partial class PlotCubesCheck : Node3D
{
    const int Lith = 2000062;
    // a preset cube with generatePhysX (a 150 cube box), in both data sets (FieldCubesCheck)
    const int Floor = 50100101;
    const uint GroundGroups = 0x389;
    const float Top = 150f;   // a cube's top above its entity
    const int SettleFrames = 30;
    // frames between the restore and its check (the rebuilt bodies are in the space by then)
    const int RestoreFrames = 5;

    readonly List<string> fails = new();
    readonly RayQuery ray = RayQuery.CastRay();
    // the plots' ground cube keys by group, and each plot's centre (MS2 units, the ground cubes' top)
    readonly SortedDictionary<int, List<int>> groundByGroup = new();
    readonly SortedDictionary<int, Vector3> centreOf = new();
    readonly List<int> groups = new();
    FieldBuilder fb;
    Node3D world;
    CubeCellMap cells;
    FieldCubes cubes;
    Camera3D camera;
    string dir;
    int frames = 8, onlyGroup, frame, shotGroup = -1, shotFrame;
    // the 9x9 pixel patches at the ground cells' projected centres (the cells the z-fight shows on; the water and props
    // around a plot animate) and their pixels in the plot's first frame
    readonly List<Vector2I> patches = new();
    Color[] first;
    const int Half = 4;
    int same, differ;
    // the ground cells whose loaded cube left again (one removed, one plot cleared)
    readonly List<int> restored = new();
    int clearedGroup = -1;
    bool headless;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--dir") dir = args[i + 1];
            else if (args[i] == "--frames") int.TryParse(args[i + 1], out frames);
            else if (args[i] == "--group") int.TryParse(args[i + 1], out onlyGroup);
        }
        headless = DisplayServer.GetName() == "headless";
        var packs = PackSet.Shared(Settings.DataDir);
        var fd = FieldData.FindById(packs, Lith);
        string xb = FieldData.XBlockOf(packs, Lith);
        if (fd == null || string.IsNullOrEmpty(xb)) { GD.Print($"plot cubes: field {Lith} not in {Settings.DataDir}; FAIL"); GetTree().Quit(1); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, xb);
        var (house, plots) = Field.MapCubeIndex(packs, fd);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = house, IndexPlotCubes = plots };
        foreach (var _ in fb.BuildSteps(map)) { }
        world = fb.World;
        AddChild(world);
        var grid = Movement.CubeGrid.From(map);
        cells = grid.Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        AddChild(cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf));

        var sums = new SortedDictionary<int, (System.Numerics.Vector3 Sum, int N)>();
        var seen = new HashSet<int>();
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("MS2CubeProp")) continue;
            var at = new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
            var c = CubeCell.Of(at);
            int key = CubeCell.Key(c.X, c.Y, c.Z);
            // the cell's map cube is its first MS2CubeProp (CubeGrid.From, FUN_1410c1330); a plot's ground cube has a group
            if (!seen.Add(key)) continue;
            var t = CubeCellMap.MapTraits(e.Get);
            if (t.Group == 0 || !cells.IsMapCubeAt(key)) continue;
            if (!groundByGroup.TryGetValue(t.Group, out var keys)) groundByGroup[t.Group] = keys = new List<int>();
            keys.Add(key);
            sums[t.Group] = sums.TryGetValue(t.Group, out var s) ? (s.Sum + at, s.N + 1) : (at, 1);
        }
        int ground = 0;
        foreach (var (g, keys) in groundByGroup)
        {
            ground += keys.Count;
            var (sum, n) = sums[g];
            var m = sum / n;
            centreOf[g] = new Vector3(m.X, m.Y, m.Z + Top);
            if (onlyGroup == 0 || onlyGroup == g) groups.Add(g);
        }
        GD.Print($"plot cubes: {xb} index house {house} plots {plots}, map cubes indexed {fb.MapCubes.Count}, {groundByGroup.Count} plots, {ground} ground cubes");
        Expect(groundByGroup.Count > 0, "Lith has plot ground cubes");

        // the owners' floor at every ground cell, as the entry's LoadCubes (mode 0) brings it
        var load = new List<ResponseCubePlace>();
        // each with its plot's group, as the server sends a plot cube (the plot release clears by it)
        foreach (var (g, keys) in groundByGroup)
            foreach (int k in keys)
                load.Add(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, k, Item: new CubeItemInfo { ItemId = Floor, Count = 1 }, Group: g));
        int added = cells.Load(new LoadCubes(0, load.ToArray()), _ => true);
        Expect(added == load.Count, $"LoadCubes added {added} of {load.Count}");

        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), ShadowEnabled = false });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.6f) } });
        AddChild(camera = new Camera3D { Current = true, Far = 20000f, Fov = 40f, Compositor = Ms2Bloom.GammaOut() });   // the game's gamma conversion for views without bloom
    }

    public override void _Process(double delta)
    {
        if (fb == null) return;
        frame++;
        if (frame == SettleFrames) { Verify(); Restore(); }
        if (frame == SettleFrames + RestoreFrames) VerifyRestored();
        if (frame <= SettleFrames + RestoreFrames) return;
        if (headless || groups.Count == 0) { Finish(); return; }
        Shots();
    }

    // every ground cube is indexed, folded, and a down ray at its cell meets the placed cube's body
    void Verify()
    {
        int notIndexed = 0, drawn = 0, noNode = 0, rayOther = 0;
        foreach (var keys in groundByGroup.Values)
            foreach (int k in keys)
            {
                if (!fb.MapCubes.ContainsKey(k)) notIndexed++;
                if (cubes.MapDrawn(k) && fb.MapCubes.ContainsKey(k)) drawn++;
                if (cubes.NodeAt(k) == null) noNode++;
                var (x, y, z) = CubeCell.Unpack(k);
                var at = FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + Top));
                var h = ray.Nearest(GetWorld3D().DirectSpaceState, at + Vector3.Up * 100, at + Vector3.Down * 100, default, GroundGroups);
                if (h is not { } hit || GodotObject.InstanceFromId(hit.ColliderId) != cubes.BodyAt(k)) rayOther++;
            }
        // only the plots' cubes (and object weapon cubes, as in any field) are indexed, not the field's other map cubes
        var plotKeys = new HashSet<int>();
        foreach (var keys in groundByGroup.Values) plotKeys.UnionWith(keys);
        int others = 0;
        foreach (var (k, c) in fb.MapCubes) if (!plotKeys.Contains(k) && !c.Entity.Bool("IsObjectWeapon")) others++;
        Expect(others == 0, $"other map cubes indexed: {others}");
        Expect(notIndexed == 0, $"ground cubes not indexed with their draws: {notIndexed}");
        Expect(drawn == 0, $"ground cubes still drawn under a placed cube: {drawn}");
        Expect(noNode == 0, $"placed floor cubes without a node: {noNode}");
        Expect(rayOther == 0, $"ground cells whose down ray misses the placed cube's body: {rayOther}");
    }

    // one loaded cube removed without keep, then the last plot cleared: their ground cubes come back
    void Restore()
    {
        if (groups.Count == 0) return;
        int one = groundByGroup[groups[0]][0];
        Expect(cells.RemoveCube(one, keep: false), "a loaded cube removed");
        restored.Add(one);
        clearedGroup = groups[^1];
        var keys = groundByGroup[clearedGroup];
        // with one plot (--group G) the removed cube is in the cleared plot: the clear takes the cubes still loaded
        int expect = keys.Count - (groups.Count == 1 ? 1 : 0);
        int cleared = cells.ClearPlotCubes(clearedGroup, _ => true);
        Expect(cleared == expect, $"plot {clearedGroup} cleared: {cleared} of {expect} loaded cubes");
        foreach (int k in keys) if (k != one) restored.Add(k);
    }

    // a restored ground cube is drawn, its placed cube gone, and a down ray at its cell hits its rebuilt box
    void VerifyRestored()
    {
        int notDrawn = 0, stillPlaced = 0, noBox = 0, rayOther = 0;
        foreach (int k in restored)
        {
            if (!fb.MapCubes.ContainsKey(k) || !cubes.MapDrawn(k)) notDrawn++;
            if (cubes.NodeAt(k) != null || cubes.BodyAt(k) != null) stillPlaced++;
            var box = cubes.RebuiltAt(k);
            if (box == null) noBox++;
            var (x, y, z) = CubeCell.Unpack(k);
            var at = FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + Top));
            var h = ray.Nearest(GetWorld3D().DirectSpaceState, at + Vector3.Up * 100, at + Vector3.Down * 100, default, GroundGroups);
            if (box == null || h is not { } hit || GodotObject.InstanceFromId(hit.ColliderId) != box) rayOther++;
        }
        GD.Print($"plot cubes: {restored.Count} ground cubes back (1 removed, plot {clearedGroup} cleared)");
        Expect(notDrawn == 0, $"restored ground cubes not drawn: {notDrawn}");
        Expect(stillPlaced == 0, $"restored cells still holding the placed cube: {stillPlaced}");
        Expect(noBox == 0, $"restored ground cubes without a rebuilt box: {noBox}");
        Expect(rayOther == 0, $"restored cells whose down ray misses the rebuilt box: {rayOther}");
    }

    // per plot: the camera over it, a few frames to settle, then N frames compared to the first
    void Shots()
    {
        if (shotGroup < 0 || shotFrame > frames + 3)
        {
            if (shotGroup >= 0) Report();
            int next = shotGroup < 0 ? 0 : groups.IndexOf(shotGroup) + 1;
            if (next >= groups.Count) { Finish(); return; }
            shotGroup = groups[next];
            shotFrame = 0;
            first = null;
            same = differ = 0;
            var c = FieldBuilder.ToGodotPoint(new Vec3(centreOf[shotGroup].X, centreOf[shotGroup].Y, centreOf[shotGroup].Z));
            camera.LookAtFromPosition(c + new Vector3(-700f, 900f, 700f), c, Vector3.Up);
            patches.Clear();
            var size = GetViewport().GetVisibleRect().Size;
            foreach (int k in groundByGroup[shotGroup])
            {
                var (x, y, z) = CubeCell.Unpack(k);
                var p = camera.UnprojectPosition(FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + Top)));
                var at = new Vector2I((int)p.X, (int)p.Y);
                if (at.X >= Half && at.Y >= Half && at.X < size.X - Half && at.Y < size.Y - Half) patches.Add(at);
            }
            return;
        }
        shotFrame++;
        if (shotFrame <= 3) return;   // the camera's move settles
        using var img = GetViewport().GetTexture().GetImage();
        var data = new Color[patches.Count * (2 * Half + 1) * (2 * Half + 1)];
        int n = 0;
        foreach (var at in patches)
            for (int dy = -Half; dy <= Half; dy++)
                for (int dx = -Half; dx <= Half; dx++)
                    data[n++] = img.GetPixel(at.X + dx, at.Y + dy);
        if (first == null)
        {
            first = data;
            if (!string.IsNullOrEmpty(dir)) img.SavePng(System.IO.Path.Combine(dir, $"plot-{shotGroup}.png"));
        }
        else if (data.AsSpan().SequenceEqual(first)) same++;
        else differ++;
    }

    void Report()
    {
        string state = shotGroup == clearedGroup ? " (cleared)" : shotGroup == groups[0] ? " (one cube removed)" : "";
        GD.Print($"plot cubes:   plot {shotGroup}{state}: {same + 1} of {same + differ + 1} frames identical at its {patches.Count} ground cells");
        Expect(patches.Count > 0, $"plot {shotGroup}: ground cells on screen");
        Expect(differ == 0, $"plot {shotGroup}: {differ} of {same + differ + 1} frames differ from the first");
    }

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add(what);
        else GD.Print($"plot cubes:   ok {what}");
    }

    void Finish()
    {
        SetProcess(false);
        RemoveChild(cubes);
        cubes.Free();
        RemoveChild(world);
        world.Free();
        world = null;
        ColliderGroups.Clear();
        if (FieldBodies.Live != 0) fails.Add($"{FieldBodies.Live} field bodies left after the field was freed");
        GD.Print($"plot cubes: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
