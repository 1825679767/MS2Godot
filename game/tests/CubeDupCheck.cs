using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Drawn check (res://tests/cube_dup.tscn, needs a display) of a field's doubled map cubes: two MS2CubeProp entities at one
/// position (Summer Leaf Hill, 63000056, has three such cells; one is the ground under the player at 1042, 719, 1651) draw
/// their tops in one plane and z-fight. The field is built as Field builds it, the camera put at the given view of the given
/// point (MS2 units: <c>--at x,y,z --yaw DEG --pitch DEG --dist D</c>, the camera's yaw, angle from the up axis and zoom
/// distance; Summer Leaf Hill's spot by default), and <c>--frames N</c> frames are taken while the camera turns
/// <c>--drift DEG</c> a frame round the point (a following camera never holds still). Each frame's 9x9 patches at the
/// doubled cells' projected top centres are compared with the frame before, and so are the patches at the single map cubes
/// of the same height round them: the turn moves both the same way, a z-fight flips the doubled ones' pixels on top of it.
/// The mean change of the doubled patches must stay within twice the single ones' mean (plus 2 levels of 255).
/// <c>--dir D</c> saves each frame's crop round the point as
/// <c>D/frame-NN.png</c> and the per-frame means as <c>D/frames.tsv</c>. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// Quits with 0 when it holds, else 1; 2 when the field or its doubled cells are missing.
/// </summary>
public partial class CubeDupCheck : Node3D
{
    const float Top = 150f;   // a cube's top above its entity
    const int Settle = 20, Half = 4, Crop = 160;

    int fieldId = 63000056, frames = 40, frame;
    System.Numerics.Vector3 at = new(1042.2f, 719.7f, 1651f);
    float yawDeg = 225f, pitchDeg = 48.4f, dist = 885f, driftDeg = 0.05f;
    string dir;
    Camera3D camera;
    Node3D world;
    readonly List<Vector3> dupTops = new(), singleTops = new();
    readonly List<Vector2I> dupAt = new(), singleAt = new();
    Color[] last;
    Vector2I spot;
    double dupSum, singleSum;
    int compared, flipFrames;
    readonly System.Text.StringBuilder tsv = new("frame\tdoubled\tsingle\n");

    public override void _Ready()
    {
        if (DisplayServer.GetName() == "headless") { GD.Print("cube dup: FAIL needs a display"); GetTree().Quit(2); return; }
        var c = CultureInfo.InvariantCulture;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            switch (args[i])
            {
                case "--field": fieldId = int.Parse(args[i + 1], c); break;
                case "--frames": frames = int.Parse(args[i + 1], c); break;
                case "--yaw": yawDeg = float.Parse(args[i + 1], c); break;
                case "--pitch": pitchDeg = float.Parse(args[i + 1], c); break;
                case "--dist": dist = float.Parse(args[i + 1], c); break;
                case "--drift": driftDeg = float.Parse(args[i + 1], c); break;
                case "--dir": dir = args[i + 1]; break;
                case "--at":
                    var p = args[i + 1].Split(',');
                    at = new System.Numerics.Vector3(float.Parse(p[0], c), float.Parse(p[1], c), float.Parse(p[2], c));
                    break;
            }
        if (!string.IsNullOrEmpty(dir)) DirAccess.MakeDirRecursiveAbsolute(dir);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        var packs = PackSet.Shared(Settings.DataDir);
        var fd = FieldData.FindById(packs, fieldId);
        string xb = FieldData.XBlockOf(packs, fieldId);
        if (fd == null || string.IsNullOrEmpty(xb)) { GD.Print($"cube dup: field {fieldId} not in {Settings.DataDir}; FAIL"); GetTree().Quit(2); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), xb);
        var (house, plots) = Field.MapCubeIndex(packs, fd);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = house, IndexPlotCubes = plots };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(world = fb.World);

        // the map's cube props by cell: a cell with two at one position is doubled, a cell with one is single
        var byCell = new Dictionary<int, List<FieldEntity>>();
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("MS2CubeProp")) continue;
            var c3 = CubeCell.Of(new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z));
            int key = CubeCell.Key(c3.X, c3.Y, c3.Z);
            if (!byCell.TryGetValue(key, out var l)) byCell[key] = l = new List<FieldEntity>();
            l.Add(e);
        }
        var dupZ = new HashSet<double>();
        foreach (var l in byCell.Values)
            if (l.Count > 1 && l.TrueForAll(e => e.Position.Equals(l[0].Position)))
            {
                dupTops.Add(TopOf(l[0]));
                dupZ.Add(l[0].Position.Z);
            }
        foreach (var l in byCell.Values)
            if (l.Count == 1 && dupZ.Contains(l[0].Position.Z)) singleTops.Add(TopOf(l[0]));
        GD.Print($"cube dup: {xb} {byCell.Count} cube cells, {dupTops.Count} doubled at one position, {singleTops.Count} single at their heights");
        if (dupTops.Count == 0) { GD.Print("cube dup: FAIL no doubled cell"); GetTree().Quit(2); return; }

        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), ShadowEnabled = false });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.6f) } });
        AddChild(camera = new Camera3D { Current = true, Far = 20000f, Near = 10f, Fov = 40f, Compositor = Ms2Bloom.GammaOut() });   // the game's gamma conversion for views without bloom
        Place(0);
    }

    static Vector3 TopOf(FieldEntity e) => FieldBuilder.ToGodotPoint(new Vec3(e.Position.X, e.Position.Y, e.Position.Z + Top));

    // TargetCameraZoom.Place's eye: MS2 (d sin yaw, d cos yaw, d cos pitch) from the look point
    void Place(int n)
    {
        float yaw = Mathf.DegToRad(yawDeg + driftDeg * n), pitch = Mathf.DegToRad(pitchDeg);
        var look = FieldBuilder.ToGodotPoint(new Vec3(at.X, at.Y, at.Z)) + new Vector3(0, 60f, 0);
        var eye = look + new Vector3(dist * MathF.Sin(yaw), dist * MathF.Cos(pitch), -dist * MathF.Cos(yaw));
        camera.LookAtFromPosition(eye, look, Vector3.Up);
    }

    static void Project(Camera3D cam, List<Vector3> tops, List<Vector2I> into, Vector2 size)
    {
        into.Clear();
        foreach (var t in tops)
        {
            if (cam.IsPositionBehind(t)) continue;
            var p = cam.UnprojectPosition(t);
            var q = new Vector2I((int)p.X, (int)p.Y);
            if (q.X >= Half && q.Y >= Half && q.X < size.X - Half && q.Y < size.Y - Half) into.Add(q);
        }
    }

    public override void _Process(double delta)
    {
        if (camera == null) return;
        frame++;
        if (frame < Settle) return;
        int n = frame - Settle;
        var size = GetViewport().GetVisibleRect().Size;
        using var img = GetViewport().GetTexture().GetImage();
        // the patches are where this frame's camera put them (the camera moved after the frame before)
        Project(camera, dupTops, dupAt, size);
        Project(camera, singleTops, singleAt, size);
        var sp = camera.UnprojectPosition(FieldBuilder.ToGodotPoint(new Vec3(at.X, at.Y, at.Z)));
        spot = new Vector2I((int)sp.X, (int)sp.Y);
        var now = new Color[(dupAt.Count + singleAt.Count) * (2 * Half + 1) * (2 * Half + 1)];
        int k = 0;
        foreach (var q in dupAt) k = Patch(img, q, now, k);
        int dupEnd = k;
        foreach (var q in singleAt) k = Patch(img, q, now, k);
        if (last != null && last.Length == now.Length && dupEnd > 0 && k > dupEnd)
        {
            double d = 0, s = 0;
            for (int i = 0; i < dupEnd; i++) d += Diff(now[i], last[i]);
            for (int i = dupEnd; i < k; i++) s += Diff(now[i], last[i]);
            d /= dupEnd;
            s /= k - dupEnd;
            dupSum += d;
            singleSum += s;
            compared++;
            if (d > 2 * s + 2) flipFrames++;
            tsv.Append(CultureInfo.InvariantCulture, $"{n}\t{d:F2}\t{s:F2}\n");
        }
        last = now;
        if (!string.IsNullOrEmpty(dir))
        {
            var r = new Rect2I(Math.Clamp(spot.X - Crop, 0, (int)size.X - 2 * Crop), Math.Clamp(spot.Y - Crop, 0, (int)size.Y - 2 * Crop), 2 * Crop, 2 * Crop);
            using var crop = img.GetRegion(r);
            crop.SavePng(System.IO.Path.Combine(dir, $"frame-{n:D2}.png"));
        }
        if (n >= frames) { Finish(); return; }
        Place(n + 1);
    }

    static int Patch(Image img, Vector2I q, Color[] into, int k)
    {
        for (int dy = -Half; dy <= Half; dy++)
            for (int dx = -Half; dx <= Half; dx++)
                into[k++] = img.GetPixel(q.X + dx, q.Y + dy);
        return k;
    }

    // the summed channel change in levels of 255
    static double Diff(Color a, Color b) => 255.0 * (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B));

    void Finish()
    {
        SetProcess(false);
        if (!string.IsNullOrEmpty(dir)) System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "frames.tsv"), tsv.ToString());
        double d = compared > 0 ? dupSum / compared : 0, s = compared > 0 ? singleSum / compared : 0;
        GD.Print($"cube dup: {compared} frame pairs, {dupAt.Count} doubled and {singleAt.Count} single patches on screen: mean change doubled {d:F2} single {s:F2}, {flipFrames} frames with the doubled ones over 2x the single + 2");
        bool ok = compared > 0 && d <= 2 * s + 2;
        RemoveChild(world);
        world.Free();
        ColliderGroups.Clear();
        GD.Print($"cube dup: {(ok ? "ok" : "FAIL the doubled cells change more than the single ones round them (a z-fight)")}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
