using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/placed_alpha_sort.tscn, needs a real renderer) of the placed cubes' see-through meshes in the field's alpha
/// sort: the client's render list sorts every alpha object by ComputeDepth (WorldBound.Center . dir - WorldBound.Radius,
/// MS2RenderListProcessor), a placed cube's as the map's own. Each see-through mesh of the cubes in a house is drawn at that key,
/// and no pair of them in the other order: after they are placed with the camera at rest, after the camera moves, after a cube
/// turns, and none is left in the sort once the cubes are gone. A cube placed with the camera at rest keys its own draws alone.
/// MS2_SORT_OLD: the layer without the sort (the failing-before shape). MS2_SORT_SCAN: lists the see-through furnishings.
/// MS2_SORT_FULL=N: N cubes, the sort's time and bytes a frame with the camera moving and at rest. MS2_SORT_SHOT=file: a picture
/// of the first two. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PlacedAlphaSortCheck : Node3D
{
    const string MapName = "62000000_UGC";
    static int Key(int x, int y, int z) => CubeCell.Key(x, y, z);

    int fails;
    FieldBuilder fb;
    CubeCellMap cells;
    FieldCubes cubes;
    AlphaSort sort;
    readonly LiftableObjects lifts = new();
    Camera3D cam;
    FlatLibrary flats;

    void Expect(bool ok, string what)
    {
        if (!ok) fails++;
        GD.Print($"placed alpha sort: {(ok ? "OK" : "FAIL")} {what}");
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static string Env(string name) => System.Environment.GetEnvironmentVariable(name);

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails++; GD.PrintErr("placed alpha sort: " + ex); }
        GD.Print(fails == 0 ? "placed alpha sort: PASS" : $"placed alpha sort: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    async Task Run()
    {
        bool old = Env("MS2_SORT_OLD") != null;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        AddChild(sort = new AlphaSort(fb.AlphaEntries, fb.World));
        AddChild(cam = new Camera3D { Compositor = Ms2Bloom.GammaOut(), Far = 20000 });
        cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        cells.ItemDataOf = Net.LiveSession.ItemDataOf;
        AddChild(cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf) { Sort = old ? null : sort, Lifts = lifts });
        if (Env("MS2_SORT_SCAN") != null) { Scan(); return; }
        if (int.TryParse(Env("MS2_SORT_FULL"), out int n)) { await Full(n); return; }

        var ids = SeeThrough(8);
        Expect(ids.Count == 8, $"{ids.Count} see-through furnishings");
        Look(new Vector3(-750, 330, 2100), new Vector3(-750, 200, 0));
        await Frames(3);
        int before = sort.Writes;
        var keys = new List<int>();
        for (int i = 0; i < 16; i++)
        {
            int key = Key(-4 - i % 4 * 2, -3 - i / 4 * 2, 1);
            if (cells.Place(key, new CubeItemInfo { ItemId = ids[i % ids.Count] }, _ => true, 0)) keys.Add(key);
        }
        await Frames(3);
        Compare(keys, "placed, the camera at rest");
        Expect(sort.Writes - before == sort.Placed, $"{sort.Writes - before} keys written for {sort.Placed} new draws (the field has {sort.Entries.Count})");
        if (Env("MS2_SORT_SHOT") is { Length: > 0 } shot)
        {
            await Frames(20);
            GetViewport().GetTexture().GetImage().SavePng(shot);
        }
        Look(new Vector3(-2600, 700, -900), new Vector3(-750, 150, 700));
        await Frames(3);
        Compare(keys, "seen from the other side");
        // away from the cubes: none is keyed; back again, and with a wider view alone: each one in view is
        Look(new Vector3(-2600, 700, -900), new Vector3(-6000, 900, -4000));
        await Frames(3);
        before = sort.Writes;
        cam.Position += new Vector3(5, 0, 0);
        await Frames(2);
        Expect(old || sort.Writes == before + sort.Entries.Count(e => e.Composite), $"{sort.Writes - before} keys written with the cubes behind the camera");
        cam.Position = new Vector3(-2300, 700, -900);
        cam.LookAt(new Vector3(-750, 150, 700), Vector3.Up);
        await Frames(3);
        Compare(keys, "looked back at");
        cam.Fov = 12;
        await Frames(3);
        cam.Position += new Vector3(60, 20, 0);
        await Frames(3);
        int narrow = InSight(keys);
        cam.Fov = 75;
        await Frames(3);
        Expect(narrow < InSight(keys), $"{narrow} of {InSight(keys)} draws in the narrow view");
        Compare(keys, "zoomed out at rest");
        cells.Rotate(keys[0], 90);
        cells.Rotate(keys[5], 270);
        await Frames(2);
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        await Frames(2);
        Compare(keys, "two turned");
        before = sort.Writes;
        await Frames(10);
        Expect(sort.Writes == before, "nothing written while the camera and the cubes rest");
        // a lift turned while it is lifted (hidden: its draws have no box) and shown again with the camera at rest
        int lift = Key(-3, -5, 1);
        string name = FunctionCubes.Key(FunctionCubes.ObjCodeOf(Net.LiveSession.ItemDataOf(ids[0]).Subtype), lift);
        LiftableUpdate State(byte mode, int state) => new(mode, new[] { new LiftableEntry(name, mode == LiftableUpdate.ModeUpdate, 1, (byte)state, "", "", "", "", true) });
        lifts.Apply(State(LiftableUpdate.ModeAdd, 0));
        cells.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 7, lift, Item: new CubeItemInfo { ItemId = ids[0], Count = 1 }, Liftable: true), _ => true);
        lifts.Apply(State(LiftableUpdate.ModeUpdate, 1));
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        cells.Rotate(lift, 90);
        await ToSignal(GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);   // the turn done too
        await Frames(3);
        Expect(cubes.LiftShown(lift) == false, "the lift is lifted");
        lifts.Apply(State(LiftableUpdate.ModeUpdate, 0));
        await Frames(3);
        Expect(cubes.LiftShown(lift) == true, "and put back");
        keys.Add(lift);
        Compare(keys, "a lift turned while away and shown again");
        cells.RemoveCube(keys[2]);
        keys.RemoveAt(2);
        await Frames(2);
        Compare(keys, "one removed");
        foreach (int key in keys) cells.RemoveCube(key);
        await Frames(2);
        Expect(sort.Placed == 0, $"{sort.Placed} draws left in the sort after the cubes");
    }

    void Look(Vector3 from, Vector3 at) { cam.Position = from; cam.LookAt(at, Vector3.Up); }

    /// <summary>The see-through draws of the cubes with a corner of their box in the view.</summary>
    int InSight(List<int> keys)
    {
        int n = 0;
        foreach (int key in keys)
            foreach (var child in cubes.NodeAt(key).GetChildren())
                if (child is MultiMeshInstance3D m && m.Layers != GlowPass.Bit && Seen(m)) n++;
        return n;
    }

    bool Seen(MultiMeshInstance3D m)
    {
        var box = m.GlobalTransform * m.GetAabb();
        if (cam.IsPositionInFrustum(box.GetCenter())) return true;
        for (int i = 0; i < 8; i++) if (cam.IsPositionInFrustum(box.GetEndpoint(i))) return true;
        return false;
    }

    /// <summary>The drawn see-through meshes of the cubes: their depth in Godot's sort against the client's key.</summary>
    void Compare(List<int> keys, string what)
    {
        var fwd = -cam.GlobalBasis.Z.Normalized();
        var at = cam.GlobalPosition;
        var rows = new List<(float Drawn, float Client)>();
        float worst = 0;
        foreach (int key in keys)
        {
            var e = cubes.EntityAt(key);
            var me = fb.PlacedModel(e, Net.LiveSession.ItemDataOf(ItemAt(key)).InstallAsset);
            var node = cubes.NodeAt(key);
            int part = 0;
            foreach (var child in node.GetChildren())
            {
                if (child is not MultiMeshInstance3D m || m.Layers == GlowPass.Bit) continue;   // the glow follows its colour draw
                var (mesh, local) = me.Meshes[part++];
                if (!mesh.AlphaBlendOn || mesh.Shimmer || mesh.Bound is not { } b) continue;
                if (!Seen(m)) continue;   // not drawn: it keeps the key it had
                var world = node.GlobalTransform * local;
                float client = (world * new Vector3(b[0], b[1], b[2]) - at).Dot(fwd) - world.Basis.Scale.X * b[3];
                float drawn = at.DistanceTo((m.GlobalTransform * m.GetAabb()).GetCenter()) - m.SortingOffset;
                rows.Add((drawn, client));
                worst = Math.Max(worst, Math.Abs(drawn - client));
            }
        }
        int wrong = 0;
        for (int i = 0; i < rows.Count; i++)
            for (int j = 0; j < i; j++)
                if (Math.Abs(rows[i].Client - rows[j].Client) > 0.1f && (rows[i].Client > rows[j].Client) != (rows[i].Drawn > rows[j].Drawn)) wrong++;
        Expect(rows.Count > 8 && wrong == 0 && worst < 0.1f, $"{what}: {rows.Count} see-through draws, {wrong} pairs in the other order, farthest from the key {worst:0.00}");
    }

    int ItemAt(int key) => cells.TryCubeItemAtKey(key, out var item) ? item.ItemId : 0;

    /// <summary>The first see-through furnishings by id, no two of one model, that are no function cubes.</summary>
    List<int> SeeThrough(int count)
    {
        var ids = new List<int>();
        var models = new HashSet<object>();
        foreach (int id in Furnishings())
        {
            if (Model(id) is not { } me || !HasSeeThrough(me) || !models.Add(me)) continue;
            ids.Add(id);
            if (ids.Count == count) break;
        }
        return ids;
    }

    IEnumerable<int> Furnishings()
    {
        for (int id = 50200001; id < 50202000; id++)
            if (Net.LiveSession.ItemDataOf(id) is { InstallObjCode: 0 }) yield return id;
    }

    FieldBuilder.ModelEntry Model(int id) =>
        cubes.EntityOf(Key(0, 0, 5), id, 0, out var d, count: false) is { } e ? fb.PlacedModel(e, d.InstallAsset) : null;

    static bool HasSeeThrough(FieldBuilder.ModelEntry me)
    {
        foreach (var (mesh, _) in me.Meshes) if (mesh.AlphaBlendOn && !mesh.Shimmer && mesh.Bound != null) return true;
        return false;
    }

    void Scan()
    {
        int all = 0, through = 0, shells = 0;
        foreach (int id in Furnishings())
        {
            if (Model(id) is not { } me) continue;
            all++;
            if (!HasSeeThrough(me)) continue;
            through++;
            bool shell = FieldBuilder.IsShell(cubes.EntityOf(Key(0, 0, 5), id, 0, out var d, count: false));
            if (shell) shells++;
            GD.Print($"placed alpha sort: see-through {id} {d.InstallPreset ?? d.InstallAsset}{(shell ? " shell" : "")}{(me.Elsewhere ? " prop" : "")}");
        }
        GD.Print($"placed alpha sort: {through} of {all} furnishings are see-through, {shells} shells");
    }

    async Task Full(int count)
    {
        var ids = SeeThrough(20);
        var load = new List<ResponseCubePlace>();
        for (int i = 0; i < count; i++)
            load.Add(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, Key(-1 - i % 25, -1 - i / 25 % 25, 1 + i / 625),
                Item: new CubeItemInfo { ItemId = ids[i % ids.Count], Count = 1 }));
        var t = Stopwatch.StartNew();
        int added = cells.Load(new LoadCubes(0, load.ToArray()), _ => true);
        double loadMs = t.Elapsed.TotalMilliseconds;
        Look(new Vector3(-1800, 2500, 4500), new Vector3(-1800, 0, 1800));
        await Frames(10);
        int keyed = sort.Writes;
        double moving = double.MaxValue, still = double.MaxValue;
        long movingBytes = long.MaxValue, stillBytes = long.MaxValue;
        // MS2_SORT_NEAR: the play camera's distance instead of the whole home in view
        if (Env("MS2_SORT_NEAR") != null) { Look(new Vector3(-1800, 1500, 2600), new Vector3(-1800, 300, 1600)); await Frames(3); keyed = sort.Writes; }
        for (int i = 0; i < 200; i++)
        {
            cam.Position += new Vector3(1, 0, 0);
            long b = GC.GetAllocatedBytesForCurrentThread();
            t.Restart();
            sort.Update();
            moving = Math.Min(moving, t.Elapsed.TotalMilliseconds);
            movingBytes = Math.Min(movingBytes, GC.GetAllocatedBytesForCurrentThread() - b);
            b = GC.GetAllocatedBytesForCurrentThread();
            t.Restart();
            sort.Update();
            still = Math.Min(still, t.Elapsed.TotalMilliseconds);
            stillBytes = Math.Min(stillBytes, GC.GetAllocatedBytesForCurrentThread() - b);
        }
        GD.Print($"placed alpha sort: full home, {added} cubes loaded in {loadMs:0} ms, {sort.Placed} see-through draws beside the field's {sort.Entries.Count}, {(sort.Writes - keyed) / 200} keyed a frame: "
            + $"the sort takes {moving:0.000} ms and {movingBytes} B with the camera moving, {still:0.0000} ms and {stillBytes} B at rest");
    }
}
