using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;
using N = System.Numerics;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/furniture_seat.tscn) of where StateUseFurniture puts a seated own pc
/// (StateUseFurniture::vfunc_3, stateusefurnituredata.cpp:230-276): with <c>firstUsePCMove</c> and the cube's
/// <c>firstPCBone</c> found, the pc's position is the bone's (plus the data's offset along the bone's axes) and its rotation
/// is the bone's whole rotation, pitch and roll included (vfunc_21(kDir): GameObject::vfunc_21 stores all three angles,
/// gameobject.cpp:416-427; PCBase::vfunc_21 only fixes Z, pcbase.cpp:929-937). On the house map (62000000_UGC) as Field builds
/// it, with the field's actor spawner bound, on a male and a female body:
/// <list type="bullet">
/// <item>the swing (object 50400109, an actor whose Ride_A bone tilts by about -22 to +31 degrees as it swings), over one
/// whole swing cycle (the cube's sequence time wraps twice), every frame: the pc's root on the pose the state read, its
/// body rotated as the pose (within 0.1 degree), and its pelvis on the seat's up axis (within 2 units), so the pelvis
/// follows the tilted seat instead of standing upright off it;</item>
/// <item>every object whose FunctionCube names a first animation (the list FurnitureAnimCheck plays): each placed, used and
/// left; its bone found or not and how the pc is placed (on the bone, on the scene root, staying where it stood) printed
/// per object; a pc put on a bone holds the pose as above; one that stays keeps its floor position and stands
/// upright;</item>
/// <item>the leave (vfunc_5, :318-358): back on the floor position saved on entry, upright with the yaw it had, and still
/// upright a frame later.</item>
/// </list>
/// Runs on the data set of MS2_DATA (and MS2_NIFXML or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class FurnitureSeatCheck : Node3D
{
    const string MapName = "62000000_UGC";
    const int SwingObject = 50400109;
    const float RootTol = 0.05f, RotTolDeg = 0.1f, PelvisTol = 2f, FloorTol = 0.5f, UprightDot = 0.9999f;
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<string> rows = new();
    readonly int at = CubeCell.Key(-5, -5, 1);
    FieldBuilder fb;
    CubeGrid grid;
    CubeCellMap cells;
    FieldCubes cubes;
    PackSet packs;
    ModelBuilder builder;
    List<ObjectData> objects;

    // the steps run one per frame (before the pc's own, which runs in _Process too); each returns how many frames to wait before the next
    IEnumerator<int> run;
    int wait;

    // the pose the pc's state read on its last frame (the lookup wrapped)
    UseFurnitureState.BoneFind lastFind;
    N.Vector3 lastPos;
    N.Matrix4x4 lastRot;
    int lookups;

    public override void _Ready()
    {
        Engine.MaxFps = 60;   // a game frame per step, as the pc's own frame (Player runs in _Process)
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        grid = CubeGrid.From(map);
        cells = grid.Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        AddChild(cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf));
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        cubes.BindSpawner(new FieldNpcs(packs, assets, builder), people);
        objects = FurnitureObjects();
        run = Run().GetEnumerator();
    }

    public override void _Process(double delta)
    {
        if (run == null || wait-- > 0) return;
        bool more;
        try { more = run.MoveNext(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); more = false; }
        if (more) { wait = run.Current; return; }
        run = null;
        foreach (var r in rows) GD.Print($"seat: {r}");
        GD.Print($"furniture seat: {objects.Count} objects x 2 bodies, {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>Every object/%08d.xml whose FunctionCube names a first animation, in id order (as FurnitureAnimCheck).</summary>
    List<ObjectData> FurnitureObjects()
    {
        var list = new List<ObjectData>();
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("object/", StringComparison.OrdinalIgnoreCase)
                     && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            var stem = e.Substring("object/".Length, e.Length - "object/".Length - ".xml".Length);
            if (!uint.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out uint id)) continue;
            var obj = ObjectData.Load(packs, id);
            if (obj != null && obj.Cube.Enabled && !string.IsNullOrEmpty(obj.Cube.FirstAnimation?.Animation)) list.Add(obj);
        }
        return list;
    }

    Player BuildPc(byte gender)
    {
        var look = new CharacterLook(0, "", gender, 10, Array.Empty<EquipItem>(), default);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs, other: look);
        var pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = gender;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.Cubes = grid;
        pc.FurnitureBone = (string key, string bone, out N.Vector3 p, out N.Matrix4x4 r) =>
        {
            lastFind = cubes.FurnitureBone(key, bone, out p, out r);
            lastPos = p;
            lastRot = r;
            lookups++;
            return lastFind;
        };
        pc.FurnitureCubeTime = cubes.FurnitureSequenceTime;
        return pc;
    }

    IEnumerable<int> Run()
    {
        if (objects.Count == 0) { fails.Add("no object with a firstAnimation"); yield break; }
        if (!objects.Any(o => o.Id == SwingObject)) fails.Add($"object {SwingObject} is not in the furniture list");
        foreach (byte gender in new byte[] { 0, 1 })
        {
            string body = gender == 0 ? "male" : "female";
            var pc = BuildPc(gender);
            yield return 2;
            foreach (var step in Swing(pc, body)) yield return step;
            foreach (var obj in objects)
                foreach (var step in UseOne(pc, body, obj)) yield return step;
            RemoveChild(pc);
            pc.QueueFree();
            yield return 1;
        }
    }

    /// <summary>Places the object's item on the test cell (the item of a furniture object is the object's own id: its
    /// install.objCode names it), the pc standing two cells beside it on the floor facing 30 degrees.</summary>
    FunctionCubes.Cube Place(Player pc, ObjectData obj, string what)
    {
        var d = Net.LiveSession.ItemDataOf((int)obj.Id);
        if (d == null || d.InstallObjCode != (int)obj.Id) return null;
        if (!cells.Place(at, new CubeItemInfo { ItemId = (int)obj.Id }, _ => true, 0)) { fails.Add($"{what}: not placed"); return null; }
        FunctionCubes.Cube cube = null;
        foreach (var c in cells.Functions.All) if (c.CellKey == at) cube = c;
        if (cube == null) { fails.Add($"{what}: no function cube"); return null; }
        var p = cube.Position;
        pc.GlobalPosition = new Vector3(p.X - 300, p.Z, -p.Y);
        pc.Visual.Rotation = new Vector3(0, Mathf.DegToRad(30f), 0);
        return cube;
    }

    /// <summary>The pc's state against the pose it read on its last frame: the root on it, the body rotated as it, the pelvis
    /// on the seat's up axis. Returns the pelvis's distance from that axis.</summary>
    float CheckSeated(Player pc, string what, bool pelvisOnAxis)
    {
        var st = pc.Furniture;
        var pose = UseFurnitureState.ComputeBonePose(lastPos, lastRot, st.Translation, st.RotationDeg);
        var g = pc.GlobalPosition;
        var root = new N.Vector3(g.X, -g.Z, g.Y);
        float dRoot = N.Vector3.Distance(root, pose.Position);
        if (dRoot > RootTol) fails.Add($"{what}: root {dRoot:0.00} off the pose");
        var want = Player.Ms2Rotation(pose.Rotation).GetRotationQuaternion();
        var have = pc.Visual.Quaternion;
        float deg = Mathf.RadToDeg(2f * Mathf.Acos(Mathf.Min(1f, Mathf.Abs(want.Dot(have)))));
        if (deg > RotTolDeg) fails.Add($"{what}: body {deg:0.00} degrees off the pose (pose euler {pose.EulerDeg.X:0.0} {pose.EulerDeg.Y:0.0} {pose.EulerDeg.Z:0.0})");
        float yawErr = Mathf.Abs(Mathf.Wrap(pc.FacingRotZ - pose.EulerDeg.Z, -180f, 180f));
        if (yawErr > RotTolDeg) fails.Add($"{what}: FacingRotZ {pc.FacingRotZ:0.00} vs pose yaw {pose.EulerDeg.Z:0.00} (err {yawErr:0.00}, pose euler {pose.EulerDeg.X:0.0} {pose.EulerDeg.Y:0.0} {pose.EulerDeg.Z:0.0})");
        // the pelvis on the seat's up axis (row 2 of the row-vector rotation: the image of Z)
        var up = N.Vector3.Normalize(UseFurnitureState.Row(pose.Rotation, 2));
        var pel = Pelvis(pc);
        var dv = pel - pose.Position;
        float off = (dv - N.Vector3.Dot(dv, up) * up).Length();
        if (pelvisOnAxis && off > PelvisTol) fails.Add($"{what}: pelvis {off:0.0} off the seat's up axis (pose euler {pose.EulerDeg.X:0.0} {pose.EulerDeg.Y:0.0})");
        return off;
    }

    static N.Vector3 Pelvis(Player pc)
    {
        var sk = pc.Visual.GetNodeOrNull<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}") ?? FindSkeleton(pc.Visual);
        int b = sk == null ? -1 : ModelBuilder.FindBone(sk, "Bip01 Pelvis");
        if (b < 0) return new N.Vector3(float.NaN);
        var w = (sk.GlobalTransform * sk.GetBoneGlobalPose(b)).Origin;
        return new N.Vector3(w.X, -w.Z, w.Y);
    }

    static Skeleton3D FindSkeleton(Node n)
    {
        if (n is Skeleton3D s) return s;
        foreach (var c in n.GetChildren()) if (FindSkeleton(c) is { } r) return r;
        return null;
    }

    /// <summary>The leave: the floor position saved on entry, upright with the yaw it had, still so a frame later.</summary>
    IEnumerable<int> Leave(Player pc, string what, Vector3 floor)
    {
        pc.LeaveUseFurniture();
        if (pc.State == Player.MoveState.UseFurniture) { fails.Add($"{what}: did not leave"); yield break; }
        for (int i = 0; i < 2; i++)
        {
            if (pc.GlobalPosition.DistanceTo(floor) > FloorTol) fails.Add($"{what}: left at {pc.GlobalPosition.DistanceTo(floor):0.0} from the floor spot{(i > 0 ? " a frame later" : "")}");
            float upDot = pc.Visual.GlobalTransform.Basis.Y.Normalized().Dot(Vector3.Up);
            if (upDot < UprightDot) fails.Add($"{what}: not upright after the leave{(i > 0 ? " a frame later" : "")} (up {upDot:0.0000})");
            if (i == 0) yield return 0;
        }
    }

    IEnumerable<int> Swing(Player pc, string body)
    {
        var obj = objects.FirstOrDefault(o => o.Id == SwingObject);
        if (obj == null) yield break;
        string what = $"{body} swing {SwingObject}";
        var cube = Place(pc, obj, what);
        if (cube == null) yield break;
        yield return 2;
        var floor = pc.GlobalPosition;
        cells.Functions.Apply(new FunctionCubeState(cube.Id, 1, false));   // the swing's state: tr_functobj_swing_A01_on
        if (!pc.EnterUseFurniture(cube.Id, cells.Functions)) { fails.Add($"{what}: did not enter"); cells.RemoveCube(at, keep: false); yield break; }
        yield return 1;
        int frames = 0, wraps = 0, seen = lookups, idle = 0, blendFrames = 0;
        double lastT = -1;
        float maxOff = 0, minPitch = float.MaxValue, maxPitch = float.MinValue;
        while (wraps < 2 && frames < 1200)
        {
            frames++;
            if (lookups == seen)
            {
                // the pc's state did not run since the last check (its first frame may come after this node's)
                if (++idle > 1) fails.Add($"{what} frame {frames}: the state did not pose the pc");
                yield return 0;
                continue;
            }
            seen = lookups;
            if (lastFind != UseFurnitureState.BoneFind.Found) { fails.Add($"{what}: bone {lastFind}"); break; }
            // the pelvis once the sit sequence's blend from the standing one is over (AnimActivated, :361-375)
            float off = CheckSeated(pc, $"{what} frame {frames}", pelvisOnAxis: !pc.Furniture.ActivationPending);
            if (pc.Furniture.ActivationPending) blendFrames++;
            if (!pc.Furniture.ActivationPending) maxOff = Math.Max(maxOff, off);
            var e = UseFurnitureState.ComputeBonePose(lastPos, lastRot, N.Vector3.Zero, N.Vector3.Zero).EulerDeg;
            minPitch = Math.Min(minPitch, e.X);
            maxPitch = Math.Max(maxPitch, e.X);
            if (fails.Count > 20) break;
            if (cubes.FurnitureSequenceTime(cube.Id, out double t))
            {
                if (lastT >= 0 && t < lastT) wraps++;
                lastT = t;
            }
            yield return 0;
        }
        if (wraps < 2) fails.Add($"{what}: the swing's sequence did not run a whole cycle in {frames} frames");
        if (maxPitch - minPitch < 20f) fails.Add($"{what}: the seat tilted only {minPitch:0.0} to {maxPitch:0.0} degrees");
        if (blendFrames > 30) fails.Add($"{what}: the sit sequence blended for {blendFrames} frames");
        rows.Add($"{what}: {frames} frames ({blendFrames} blending in), seat tilt {minPitch:0.0} to {maxPitch:0.0} degrees, pelvis at most {maxOff:0.00} off the seat's up axis after it");
        foreach (var step in Leave(pc, what, floor)) yield return step;
        cells.RemoveCube(at, keep: false);
        yield return 1;
    }

    IEnumerable<int> UseOne(Player pc, string body, ObjectData obj)
    {
        var fa = obj.Cube.FirstAnimation;
        string what = $"{body} object {obj.Id}";
        var d = Net.LiveSession.ItemDataOf((int)obj.Id);
        if (d == null || d.InstallObjCode != (int)obj.Id)
        {
            // CreateCube takes a function cube's data from the item's install.objCode (cubemapinformationservice_3.cpp:
            // 2614-2620): an object no item names is never placed as one
            if (body == "male") rows.Add($"object {obj.Id} {fa.Animation}: no item installs it ({(d == null ? "no item" : d.InstallObjCode == 0 ? "the item has no objCode" : $"the item installs {d.InstallObjCode}")}), not placeable");
            yield break;
        }
        var cube = Place(pc, obj, what);
        if (cube == null) yield break;
        yield return 2;
        var floor = pc.GlobalPosition;
        int before = lookups;
        if (!pc.EnterUseFurniture(cube.Id, cells.Functions)) { fails.Add($"{what}: did not enter"); cells.RemoveCube(at, keep: false); yield break; }
        yield return 2;
        string kind;
        if (fa.UsePcMove == 0)
        {
            kind = "stays (no firstUsePCMove)";
            if (lookups != before) fails.Add($"{what}: looked the bone up without firstUsePCMove");
            Stays(pc, what, floor);
        }
        else if (lookups == before)
        {
            kind = "?";
            fails.Add($"{what}: the state did not look its bone up (state {pc.State}, cube {pc.Furniture.HasCube}, move {pc.Furniture.UsePcMove}, bone '{fa.Bone}')");
        }
        else if (lastFind == UseFurnitureState.BoneFind.Found)
        {
            bool animated = cubes.AnimatedAtScripted(at);
            kind = $"on {(string.IsNullOrEmpty(fa.Bone) ? "(no name)" : fa.Bone)}{(animated ? ", actor" : ", model")}";
            CheckSeated(pc, what, pelvisOnAxis: false);
        }
        else
        {
            kind = $"stays ({lastFind}: '{fa.Bone}')";
            if (lastFind == UseFurnitureState.BoneFind.NoNode) fails.Add($"{what}: the cube has no drawn node");
            Stays(pc, what, floor);
        }
        if (body == "male") rows.Add($"object {obj.Id} {fa.Animation}: {kind}");
        foreach (var step in Leave(pc, what, floor)) yield return step;
        cells.RemoveCube(at, keep: false);
        yield return 1;
    }

    void Stays(Player pc, string what, Vector3 floor)
    {
        if (pc.GlobalPosition.DistanceTo(floor) > FloorTol) fails.Add($"{what}: moved {pc.GlobalPosition.DistanceTo(floor):0.0} without a bone");
        float upDot = pc.Visual.GlobalTransform.Basis.Y.Normalized().Dot(Vector3.Up);
        if (upDot < UprightDot) fails.Add($"{what}: not upright without a bone (up {upDot:0.0000})");
    }
}
