using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/house_layout.tscn) of the house layout file (our feature: <see cref="HouseLayoutFiles"/>,
/// <see cref="HouseLayout"/>, FieldCubes.Plan) on the house map (62000000_UGC) built as Field builds a house: a layout of
/// presets, NIF items, a function cube and a shimmer item placed in an area-10 house is exported to a file; the house is
/// cleared and the file imported: every planned cube is drawn as its item's model at the planned place (the placed cube's
/// own mesh copies) at half alpha with no shadow, or as a blue box when it has no model; a place at the planned rotation
/// removes that copy and rebuilds only that item, a place at another rotation and another item on a planned cell give the
/// yellow and red boxes; another owner's house draws nothing; a file with an equipment entry keeps the rest and one of a
/// later version is refused; a clear removes the draws. Idle frames with a plan shown allocate nothing.
/// MS2_PLAN_OFF: no plan layer (the failing-before shape: an imported plan draws nothing).
/// MS2_PLAN_PERF=N: a plan of N cubes, its full build timed (ms, bytes). MS2_SHOT_DIR: a shot of the plan (window size).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class HouseLayoutCheck : Node3D
{
    const string MapName = "62000000_UGC";
    const int Preset = 50100101, Preset2 = 50100151, NifItem = 50200701, Nest = 50400341, ShimmerItem = 50200346;
    const int Sword = 13000001;   // an equipment item: never in a layout
    const long Own = 77, Other = 88;

    readonly List<string> fails = new();
    readonly List<(string Name, Action Act, Action Verify)> steps = new();
    FieldBuilder fb;
    CubeCellMap cells;
    FieldCubes cubes;
    HomeAreaBounds box;
    int step = -1, wait;
    bool off;
    int perf;
    string dir, file;
    // the placed layout: cell (relative to the box corner), item, rotation
    readonly List<(int X, int Y, int Z, int Item, int Rot)> layout = new();
    // per item: the origins of every placed mesh copy (godot space under the cube layer's parent)
    readonly Dictionary<int, List<Vector3>> placedOrigins = new();
    int drawnItems;   // cubes of the layout the layer drew with a colour copy (not only a shimmer form, not an actor)
    int idleFrames;
    long idleBytes0;
    string idleWhat;

    int Key(int x, int y, int z) => CubeCell.Key(box.MinX + x, box.MinY + y, box.MinZ + z);
    static CubeItemInfo Item(int id) => new() { ItemId = id };
    static bool Exists(int id) => true;

    public override void _Ready()
    {
        off = System.Environment.GetEnvironmentVariable("MS2_PLAN_OFF") != null;
        int.TryParse(System.Environment.GetEnvironmentVariable("MS2_PLAN_PERF"), out perf);
        dir = System.Environment.GetEnvironmentVariable("MS2_CHECK_DIR") ?? OS.GetUserDataDir();
        Directory.CreateDirectory(dir);
        file = Path.Combine(dir, "check-house.ms2house");
        HouseLayout.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf) { OwnAccount = () => off ? -1 : Own };
        AddChild(cubes);
        cells.SetHome(owner: Own, area: 10, height: 5, hasInfo: true);
        box = cells.Bounds ?? default;
        GD.Print($"house layout: {MapName} box ({box.MinX},{box.MinY},{box.MinZ})-({box.MaxX},{box.MaxY},{box.MaxZ}){(off ? ", plan layer OFF" : "")}");
        shots = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR") is { Length: > 0 } d ? d : null;
        if (shots != null && perf == 0) SetUpShots();
        if (perf > 0) PerfSteps(); else Steps();
    }

    void Steps()
    {
        for (int x = 0; x < 4; x++) layout.Add((x, 0, 1, Preset, 0));
        for (int y = 1; y < 4; y++) layout.Add((0, y, 1, Preset, 90));
        layout.Add((2, 2, 1, NifItem, 90));
        layout.Add((4, 2, 1, NifItem, 0));
        layout.Add((5, 5, 1, Preset2, 0));
        layout.Add((5, 5, 2, Preset2, 180));
        layout.Add((7, 1, 1, Nest, 0));
        layout.Add((3, 6, 1, ShimmerItem, 180));

        steps.Add(("place the layout", () =>
        {
            foreach (var c in layout) cells.Place(Key(c.X, c.Y, c.Z), Item(c.Item), Exists, c.Rot);
        }, () =>
        {
            foreach (var c in layout)
            {
                var node = cubes.NodeAt(Key(c.X, c.Y, c.Z));
                if (node == null) continue;
                if (!placedOrigins.TryGetValue(c.Item, out var list)) placedOrigins[c.Item] = list = new List<Vector3>();
                bool colour = false;
                foreach (var child in node.GetChildren())
                    if (child is MultiMeshInstance3D mmi && mmi.Multimesh is { InstanceCount: > 0 } mm)
                    {
                        list.Add((node.Transform * mm.GetInstanceTransform(0)).Origin);
                        colour |= mmi.Layers != Field.ShimmerLayer && mmi.Layers != GlowPass.Bit;
                    }
                if (colour) drawnItems++;
            }
            GD.Print($"house layout: {drawnItems} of {layout.Count} placed cubes drawn with a colour copy");
            Expect(drawnItems >= layout.Count - 2, $"the layer draws the placed layout ({drawnItems} of {layout.Count})");
        }));
        steps.Add(("export", () => { }, () =>
        {
            Expect(HouseLayoutFiles.ExportTo(file, cells, "Check <house>"), "export writes the file");
            var read = HouseBlueprint.Read(File.ReadAllBytes(file), id => HouseBlueprint.IsHousingItem(Net.LiveSession.ItemDataOf(id)));
            Expect(read.Blueprint is { } b && b.Cubes.Count == layout.Count && read.Rejected.Count == 0,
                $"the file reads back {read.Blueprint?.Cubes.Count} cubes ({read.Error}), rejected {read.Rejected.Count}");
            Expect(read.Blueprint?.Name == "Check <house>", $"the name {read.Blueprint?.Name}");
            Expect(HouseLayoutFiles.ExportTo(file + ".x", new CubeCellMap(), "none") == false, "a map with no house refuses to export");
        }));
        steps.Add(("clear the house", () =>
        {
            foreach (var c in layout) cells.RemoveCube(Key(c.X, c.Y, c.Z), keep: false);
        }, () => Expect(cells.PlacedKeys.Count == 0, $"no placed cube left ({cells.PlacedKeys.Count})")));
        int groups0 = 0, copies0 = 0, marks0 = 0;
        steps.Add(("import", () =>
        {
            MessageBoxQueue.Clear(0);   // the export's boxes (shots only draw them)
            Expect(HouseLayoutFiles.ImportFrom(file), "import takes the file");
        }, () =>
        {
            var plan = HouseLayout.Plan;
            Expect(plan != null && plan.Count == layout.Count, $"the plan holds {plan?.Count} cubes");
            Expect(ReferenceEquals(plan?.Cells, cells), "the plan is laid over the field's house");
            if (off) { Expect(cubes.PlanRoot == null, "layer off: nothing drawn"); return; }
            Expect(cubes.PlanModelCopies == drawnItems, $"model copies {cubes.PlanModelCopies} = the cubes the layer drew placed ({drawnItems})");
            Expect(cubes.PlanModelCopies + cubes.PlanMarks == layout.Count, $"copies {cubes.PlanModelCopies} + marks {cubes.PlanMarks} = {layout.Count}");
            VerifyCopies();
            groups0 = cubes.PlanGroupsBuilt; copies0 = cubes.PlanModelCopies; marks0 = cubes.PlanMarks;
        }));
        if (shots != null)
            steps.Add(("load box shot", () => Shoot("house-load"), () =>
            {
                string msg = MessageBoxQueue.Current()?.Msg ?? "";
                Expect(msg.StartsWith("House layout loaded"), $"the load box is up ('{msg}')");
                MessageBoxQueue.Clear(0);
            }));
        steps.Add(("build one", () => cells.Place(Key(1, 0, 1), Item(Preset), Exists, 0), () =>
        {
            Expect(HouseLayout.Plan?.StateAt(IndexOf(1, 0, 1)) == BlueprintCellState.Built, $"the cell is built ({HouseLayout.Plan?.StateAt(IndexOf(1, 0, 1))})");
            Expect(cubes.PlanModelCopies == copies0 - 1, $"one copy less ({cubes.PlanModelCopies}, was {copies0})");
            Expect(cubes.PlanGroupsBuilt == groups0 + 1, $"only that item rebuilt ({cubes.PlanGroupsBuilt - groups0} groups)");
            VerifyCopies();
        }));
        steps.Add(("wrong turn and another item", () =>
        {
            cells.Place(Key(2, 2, 1), Item(NifItem), Exists, 0);    // planned at 90
            cells.Place(Key(2, 0, 1), Item(Preset2), Exists, 0);    // planned Preset
        }, () =>
        {
            Expect(HouseLayout.Plan?.StateAt(IndexOf(2, 2, 1)) == BlueprintCellState.WrongRotation, $"turned cell {HouseLayout.Plan?.StateAt(IndexOf(2, 2, 1))}");
            Expect(HouseLayout.Plan?.StateAt(IndexOf(2, 0, 1)) == BlueprintCellState.Occupied, $"taken cell {HouseLayout.Plan?.StateAt(IndexOf(2, 0, 1))}");
            Expect(cubes.PlanMarks == marks0 + 2, $"two more boxes ({cubes.PlanMarks}, was {marks0})");
            Expect(cubes.PlanModelCopies == copies0 - 3, $"three copies less ({cubes.PlanModelCopies})");
        }));
        steps.Add(("idle", () => StartIdle("plan shown"), () => { }));
        if (shots != null)
            steps.Add(("plan shot", () => Shoot("house-plan"), () => { }));
        steps.Add(("another owner", () => cells.SetHome(owner: Other, area: 10, height: 5, hasInfo: true), () =>
            Expect(cubes.PlanModelCopies == 0 && cubes.PlanMarks == 0, $"another's house draws nothing ({cubes.PlanModelCopies} copies, {cubes.PlanMarks} marks)")));
        steps.Add(("back", () => cells.SetHome(owner: Own, area: 10, height: 5, hasInfo: true), () =>
            Expect(off || cubes.PlanModelCopies == copies0 - 3, $"own house draws again ({cubes.PlanModelCopies})")));
        steps.Add(("untrusted files", () => { }, () =>
        {
            string mixed = Path.Combine(dir, "mixed.ms2house");
            File.WriteAllText(mixed, "{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 10, \"height\": 5, \"cubes\": ["
                + $"{{ \"item\": {Preset}, \"x\": 0, \"y\": 0, \"z\": 1, \"rot\": 0 }}, {{ \"item\": {Sword}, \"x\": 1, \"y\": 0, \"z\": 1, \"rot\": 0 }} ] }}");
            Expect(HouseLayoutFiles.ImportFrom(mixed) && HouseLayout.Plan?.Count == 1, $"a file with an equipment entry keeps the rest ({HouseLayout.Plan?.Count})");
            var before = HouseLayout.Plan;
            string later = Path.Combine(dir, "later.ms2house");
            File.WriteAllText(later, "{ \"format\": \"ms2godot-house-blueprint\", \"version\": 99, \"area\": 10, \"height\": 5, \"cubes\": [] }");
            Expect(!HouseLayoutFiles.ImportFrom(later) && ReferenceEquals(HouseLayout.Plan, before), "a later version is refused and keeps the plan");
            Expect(!HouseLayoutFiles.ImportFrom(Path.Combine(dir, "missing.ms2house")), "a missing file is refused");
        }));
        steps.Add(("clear", HouseLayoutFiles.Clear, () =>
        {
            Expect(HouseLayout.Plan == null, "no plan");
            Expect(cubes.PlanModelCopies == 0 && cubes.PlanMarks == 0, $"nothing drawn ({cubes.PlanModelCopies}, {cubes.PlanMarks})");
        }));
        steps.Add(("idle without a plan", () => StartIdle("no plan"), () => { }));
    }

    // the plan's index of the file cube at (x, y, z)
    static int IndexOf(int x, int y, int z)
    {
        var plan = HouseLayout.Plan;
        for (int i = 0; i < (plan?.Count ?? 0); i++)
            if (plan.CubeAt(i) is { } c && c.X == x && c.Y == y && c.Z == z) return i;
        return 0;
    }

    // every copy of the plan stands where the layer drew that item placed
    void VerifyCopies()
    {
        if (cubes.PlanRoot == null) { Expect(false, "no plan root"); return; }
        int checkedCopies = 0;
        foreach (var n in cubes.PlanRoot.GetChildren())
        {
            if (n is not Node3D g || !g.Name.ToString().StartsWith("Plan", StringComparison.Ordinal) || g.IsQueuedForDeletion()) continue;
            int item = int.Parse(g.Name.ToString().AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
            placedOrigins.TryGetValue(item, out var origins);
            foreach (var c in g.GetChildren())
            {
                if (c is not MultiMeshInstance3D mmi) continue;
                Expect(Mathf.IsEqualApprox(mmi.Transparency, 0.5f) && mmi.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off,
                    $"Plan{item}: half alpha, no shadow ({mmi.Transparency}, {mmi.CastShadow})");
                for (int i = 0; i < mmi.Multimesh.InstanceCount; i++)
                {
                    var at = mmi.Multimesh.GetInstanceTransform(i).Origin;
                    bool hit = false;
                    if (origins != null) foreach (var o in origins) if (o.DistanceTo(at) < 0.5f) { hit = true; break; }
                    Expect(hit, $"Plan{item} copy {i} at {at} stands where a placed one stood");
                    checkedCopies++;
                }
            }
        }
        GD.Print($"house layout: {checkedCopies} mesh copies checked");
    }

    void PerfSteps()
    {
        steps.Add(("perf", () =>
        {
            var list = new List<BlueprintCube>(perf);
            for (int z = 1; z <= 6 && list.Count < perf; z++)
                for (int x = 0; x <= box.MaxX - box.MinX && list.Count < perf; x++)
                    for (int y = 0; y <= box.MaxY - box.MinY && list.Count < perf; y++)
                        list.Add(new BlueprintCube((x + y) % 3 == 0 ? NifItem : (x + y) % 3 == 1 ? Preset : Preset2, x, y, z, 90 * ((x - y) & 3)));
            var plan = new HouseBlueprintPlan(new HouseBlueprint("perf", 10, 6, list));
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            HouseLayout.Set(plan);
            cubes.FlushPlan();
            double ms = sw.Elapsed.TotalMilliseconds;
            long kb = (GC.GetAllocatedBytesForCurrentThread() - b0) / 1024;
            GD.Print($"house layout perf: plan of {plan.Count} cubes built in {ms:F1} ms, {kb} KB, copies {cubes.PlanModelCopies}, marks {cubes.PlanMarks}, groups {cubes.PlanGroupsBuilt}");
            // one cube placed: the rebuild of one item
            int g0 = cubes.PlanGroupsBuilt;
            b0 = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            cells.Place(Key(list[0].X, list[0].Y, list[0].Z), Item(list[0].ItemId), Exists, list[0].Rotation);
            cubes.FlushPlan();
            GD.Print($"house layout perf: one place rebuilt {cubes.PlanGroupsBuilt - g0} group in {sw.Elapsed.TotalMilliseconds:F2} ms, "
                + $"{(GC.GetAllocatedBytesForCurrentThread() - b0) / 1024} KB, copies {cubes.PlanModelCopies}");
        }, () => { }));
        steps.Add(("idle", () => StartIdle("perf plan shown"), () => { }));
    }

    void StartIdle(string what)
    {
        idleWhat = what;
        idleFrames = 1;
    }

    /// <summary>The shots' view: window pixels for the message box layer (as the HUD), the box layer, a camera over the
    /// house, a light and a plain sky. Set before the import, so the load box comes up as in the game.</summary>
    void SetUpShots()
    {
        Directory.CreateDirectory(shots);
        ScreenMode.UseWindowPixels(GetWindow());
        MessageBoxLayer.Ensure(this);
        var cam = new Camera3D { Far = 40000, Fov = 50 };
        AddChild(cam);
        float cx = (box.MinX + 4) * CubeCell.Size, cy = (box.MinY + 3) * CubeCell.Size;
        // godot space: x = ms2 x, y = ms2 z, z = -ms2 y
        cam.LookAtFromPosition(new Vector3(cx + 1300, 1500, -cy + 1500), new Vector3(cx, 150, -cy));
        cam.Current = true;
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), LightEnergy = 1.2f });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.7f, 0.85f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.8f, 0.8f, 0.8f), AmbientLightEnergy = 0.7f,
            },
        });
    }

    void Shoot(string name)
    {
        shotName = name;
        shotWait = 30;
    }
    string shots, shotName;
    int shotWait;

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add($"{(step >= 0 && step < steps.Count ? steps[step].Name : "?")}: {what}");
    }

    public override void _Process(double delta)
    {
        if (idleFrames > 0)
        {
            // 20 frames to settle, then 120 frames of the layer standing still: what the frames allocate on this thread
            if (idleFrames == 20) idleBytes0 = GC.GetAllocatedBytesForCurrentThread();
            if (idleFrames++ < 140) return;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - idleBytes0;
            GD.Print($"house layout perf: idle ({idleWhat}) {bytes} B over 120 frames ({bytes / 120.0:F1} B/frame)");
            // shot runs add the message box layer (the load box), which has its own idle cost; the plan's is measured without it
            if (perf == 0 && shots == null) Expect(bytes == 0, $"idle frames allocate nothing ({bytes} B)");
            idleFrames = 0;
        }
        if (shotWait > 0)
        {
            if (--shotWait > 0) return;
            using var image = GetViewport().GetTexture().GetImage();
            string path = Path.Combine(shots, $"{shotName}-{image.GetWidth()}x{image.GetHeight()}.png");
            image.SavePng(path);
            GD.Print($"house layout: shot {path}");
        }
        if (wait > 0) { wait--; return; }
        if (step >= 0 && step < steps.Count)
        {
            try { steps[step].Verify(); }
            catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        }
        step++;
        if (step >= steps.Count) { Finish(); return; }
        GD.Print($"house layout: step {steps[step].Name}");
        try { steps[step].Act(); }
        catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        wait = 3;
    }

    void Finish()
    {
        SetProcess(false);
        cubes.QueueFree();
        foreach (var f in fails) GD.PrintErr("house layout FAIL: " + f);
        GD.Print(fails.Count == 0 ? "house layout: PASS" : $"house layout: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
