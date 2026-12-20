using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/fence_climb.tscn) of a cube climb that reaches an invisible collision box. The boss arena of
/// Pyratalos (02000311) is fenced by the trigger meshes 3011-3018 once its bridge falls (trig bridge.xml): boxes 1800 high from
/// z 3900, GeneratePhysX only, with no NIF to draw. Mesh 3011 stands on the top of the cube column at x -750, so a climb up the
/// column's -X face (the player at -851, -1633.5, 3901 facing +X, riyukuro/MS2Godot#230) went on up the fence's face to its top
/// at z 5700: StateClimb::MoveUp moves while IsWallInFront hits anything of groups 0 and 9 within 50 of the hands
/// (state.cpp:1216, 1495; FUN_1417bc010), and the client's generated box is such a collider (cubemapinformationservice_3.cpp:
/// 4306-4350), so the retail client climbs it too. Here a collider with nothing drawn (ShapeTag.Unseen) is no wall for that
/// test; the top-of-wall rays (group 0) still meet it, so the climb neither goes over the column's top into the fence.
/// The climb is the probe's: the feet go up 5 at a time while <see cref="ClimbProbe.WallInFront"/> holds (PlayerClimb.ClimbUp).
/// It must stop with the hands (feet + 90) at most one step past the column's top, and the top rays must still see the fence.
/// With the fence hidden (the Trigger packet's hide) the climb stops at the same height and the top is clear.
/// <para>A drawn cube column that an unseen box wraps flush is a wall all the way up: on 80000006 a PhysXWhitebox's face lies on
/// the +X face of the column at 2550, -1050 (cube z 750), so the ray that passes the box would start again inside the cube and
/// not meet it. The climb from its lowest cube must reach the column's top (hands within one step of it).</para>
/// <para>A cube with nothing drawn stays no wall even where the ray meets its box: on 02000421 the invisible MS2CubeProp at
/// -150, 1800, 3450 (GeneratePhysX, no NifAsset) is only an unseen box, so the hands' ray at its +X face meets the box and a
/// cube there, but <see cref="ClimbProbe.WallInFront"/> must not hold (the cube is one of CubeGrid's undrawn cells).</para>
/// <para>MS2_CHECK_PROBE=&lt;rows&gt; with MS2_CHECK_FIELD=&lt;field id&gt;: per row (kind, cube x,y,z, face dx,dy, hands z) the hands'
/// ray 28 out from the face, plain and as <see cref="ClimbProbe.WallInFront"/>; prints per kind the faces whose plain ray meets
/// a cube and those of them WallInFront loses.</para>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
///   godot-mono --headless --path . res://tests/fence_climb.tscn
/// </summary>
public partial class FenceClimbCheck : Node
{
    const int FieldId = 2000311;
    const int FirstId = 3011, LastId = 3018;
    const float Step = 5f;
    static readonly Vec3 Start = new(-851, -1633.5, 3901);
    static readonly Vec3 Facing = new(1, 0, 0);

    const int FlushFieldId = 80000006;
    static readonly Vec3 FlushCube = new(2550, -1050, 750);
    static readonly Vec3 FlushFace = new(1, 0, 0);

    const int UndrawnFieldId = 2000421;
    static readonly Vec3 UndrawnCube = new(-150, 1800, 3450);
    static readonly Vec3 UndrawnFace = new(1, 0, 0);

    FieldTriggers triggers;
    CubeGrid cubes;
    Transform3D world;
    Node3D fieldWorld;
    readonly List<int> fence = new();
    readonly List<string> fails = new();
    int frame, flushFrame = -1, undrawnFrame = -1;
    string probeRows;

    public override void _Ready()
    {
        if (System.Environment.GetEnvironmentVariable("MS2_CHECK_CENSUS") is { Length: > 0 } census)
        {
            int code = 1;
            try { code = Census(census); }
            catch (Exception e) { GD.Print(e.ToString()); }
            GetTree().Quit(code);
            return;
        }
        if (System.Environment.GetEnvironmentVariable("MS2_CHECK_PROBE") is { Length: > 0 } rows)
        {
            probeRows = rows;
            try { Load(int.Parse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD") ?? "0")); }
            catch (Exception e) { GD.Print(e.ToString()); GetTree().Quit(1); }
            return;
        }
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    /// <summary>Builds a field's colliders (the world before goes) and its cube map.</summary>
    (FieldMap Map, FieldBuilder Fb) Load(int fieldId)
    {
        if (fieldWorld != null) { RemoveChild(fieldWorld); fieldWorld.QueueFree(); }
        ColliderGroups.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, fieldId) ?? throw new InvalidOperationException($"no field {fieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        fieldWorld = fb.World;
        cubes = CubeGrid.From(map);
        world = fb.World.GlobalTransform;
        return (map, fb);
    }

    void Build()
    {
        var (map, fb) = Load(FieldId);
        var ctor = typeof(FieldTriggers).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = new object[ctor.GetParameters().Length];
        args[0] = map.Entities;
        args[1] = fb.TriggerMeshDraws;
        if (args.Length > 2) args[2] = typeof(FieldBuilder).GetField("TriggerColliders")?.GetValue(fb);
        triggers = (FieldTriggers)ctor.Invoke(args);
        foreach (var e in map.Entities)
            if (TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Mesh && (int)e.Number("TriggerObjectID") is var id and >= FirstId and <= LastId)
                fence.Add(id);
        if (fence.Count != LastId - FirstId + 1) fails.Add($"{fence.Count} fence meshes of {LastId - FirstId + 1} on field {FieldId}");
    }

    // the field root turns MS2 axes into Godot's (FieldBuilder.ToGodotPoint)
    static Vector3 Raw(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    static byte[] Packet(IEnumerable<int> ids, bool show)
    {
        // TriggerObjects.Read: type 2 (the field entry's states), count, then per mesh object id, show, flag, fade, model
        // name (empty), skin scale
        var list = ids.ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Load);
        w.Write(list.Count);
        foreach (int id in list)
        {
            w.Write(id);
            w.Write(show);
            w.Write((byte)0);
            w.Write(0);
            w.Write((short)0);
            w.Write(1f);
        }
        return ms.ToArray();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (probeRows != null)
        {
            if (++frame < 3) return;
            int code = 1;
            try { code = Probe(probeRows); }
            catch (Exception e) { GD.Print(e.ToString()); }
            probeRows = null;
            GetTree().Quit(code);
            return;
        }
        if (flushFrame >= 0)
        {
            if (++flushFrame < 3) return;
            try { CheckFlush(); }
            catch (Exception e) { fails.Add(e.ToString()); }
            flushFrame = -1;
            try { Load(UndrawnFieldId); undrawnFrame = 0; }
            catch (Exception e) { fails.Add(e.ToString()); Done(); }
            return;
        }
        if (undrawnFrame >= 0)
        {
            if (++undrawnFrame < 3) return;
            try { CheckUndrawn(); }
            catch (Exception e) { fails.Add(e.ToString()); }
            undrawnFrame = -1;
            Done();
            return;
        }
        if (triggers == null) { Done(); return; }
        if (++frame < 3) return;                     // the bodies are in the space
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        triggers = null;
        try { Load(FlushFieldId); flushFrame = 0; }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    /// <summary>The feet 28 out from a cube's face with the hands (feet + 90) at <paramref name="handsZ"/>, facing the face.</summary>
    (Vector3 Feet, Vector3 Forward) AtFace(Vec3 cube, Vec3 face, double handsZ)
    {
        float off = MoveConfig.CubeSize / 2 + MoveConfig.ClimbSnapGap;
        var feet = new Vec3(cube.X + face.X * off, cube.Y + face.Y * off, handsZ - MoveConfig.ClimbHigh);
        return (world * Raw(feet), (world.Basis * Raw(new Vec3(-face.X, -face.Y, 0))).Normalized());
    }

    void CheckFlush()
    {
        var probe = new ClimbProbe(RayQuery.CastRay(), GetViewport().World3D.DirectSpaceState, default, cubes);
        var (feet, forward) = AtFace(FlushCube, FlushFace, FlushCube.Z + 10);
        if (cubes.CubeAt(world * Raw(new Vec3(FlushCube.X, FlushCube.Y, FlushCube.Z + 75))) is not { } wall)
        {
            fails.Add($"flush: no cube at {FlushCube} on field {FlushFieldId}");
            return;
        }
        while (cubes.Neighbour(wall, 0, 0, 1) is { } up) wall = up;
        float top = cubes.Position(wall).Z + MoveConfig.CubeSize;
        var f = feet;
        int steps = 0;
        while (steps < 1000 && probe.WallInFront(f, forward)) { f.Y += Step; steps++; }
        float hands = CubeGrid.Ms2(f).Z + MoveConfig.ClimbHigh;
        GD.Print($"fence climb check: flush whitebox on field {FlushFieldId}: column top {top:F0}, the climb from hands {FlushCube.Z + 10:F0} stopped with the hands at {hands:F0} after {steps} steps");
        if (hands < top) fails.Add($"flush whitebox: the climb stopped {top - hands:F0} under the column's top ({top:F0}), at hands {hands:F0}");
        if (hands > top + Step) fails.Add($"flush whitebox: the climb went {hands - top:F0} past the column's top ({top:F0})");
    }

    /// <summary>The hands at the invisible cube's face: the ray meets its box and a cube there, and the climb takes no hold.</summary>
    void CheckUndrawn()
    {
        var probe = new ClimbProbe(RayQuery.CastRay(), GetViewport().World3D.DirectSpaceState, default, cubes);
        var (feet, forward) = AtFace(UndrawnCube, UndrawnFace, UndrawnCube.Z + 75);
        var cell = CubeGrid.Key(Raw(UndrawnCube));
        bool met = probe.Ray(feet + new Vector3(0, MoveConfig.ClimbHigh, 0), forward, MoveConfig.ClimbRay, ClimbProbe.ClimbGroups) is var (p, n)
            && cubes.CubeAt(p - n) == cell;
        bool hold = probe.WallInFront(feet, forward);
        GD.Print($"fence climb check: undrawn cube on field {UndrawnFieldId} at {UndrawnCube}: the ray meets its box {met}, the climb takes a hold {hold}");
        if (!met) fails.Add($"undrawn cube: the hands' ray does not meet the cube's box at {UndrawnCube} on field {UndrawnFieldId}");
        if (hold) fails.Add($"undrawn cube: the climb takes a hold on a cube with nothing drawn at {UndrawnCube} on field {UndrawnFieldId}");
    }

    /// <summary>MS2_CHECK_PROBE: the rows' faces, per kind: faces, plain ray meets a cube, WallInFront, lost.</summary>
    int Probe(string rows)
    {
        var probe = new ClimbProbe(RayQuery.CastRay(), GetViewport().World3D.DirectSpaceState, default, cubes);
        var counts = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        string field = System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD");
        foreach (var line in File.ReadLines(rows))
        {
            var c = line.Split('\t');
            if (c.Length < 4) continue;
            var cp = c[1].Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var fp = c[2].Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var cube = new Vec3(cp[0], cp[1], cp[2]);
            var face = new Vec3(fp[0], fp[1], 0);
            var (feet, forward) = AtFace(cube, face, double.Parse(c[3], System.Globalization.CultureInfo.InvariantCulture));
            if (!counts.TryGetValue(c[0], out var n)) counts[c[0]] = n = new int[4];
            n[0]++;
            bool met = probe.Ray(feet + new Vector3(0, MoveConfig.ClimbHigh, 0), forward, MoveConfig.ClimbRay, ClimbProbe.ClimbGroups) is var (p, nn)
                && cubes.CubeAt(p - nn) != null;
            if (!met) continue;
            n[1]++;
            if (probe.WallInFront(feet, forward)) { n[2]++; continue; }
            n[3]++;
            GD.Print($"fence climb probe {field} {c[0]} lost: cube {c[1]} face {c[2]} hands {c[3]}");
        }
        foreach (var (kind, n) in counts)
            GD.Print($"fence climb probe {field} {kind}: faces {n[0]}, plain ray meets a cube {n[1]}, wall-in-front {n[2]}, lost {n[3]}");
        return 0;
    }

    void Check()
    {
        var probe = new ClimbProbe(RayQuery.CastRay(), GetViewport().World3D.DirectSpaceState, default, cubes);
        var feet = world * Raw(Start);
        var forward = (world.Basis * Raw(Facing)).Normalized();

        // the column ahead: the cube the hands' low ray (feet + 54) meets, and the cubes stacked on it
        if (probe.Ray(feet + new Vector3(0, MoveConfig.ClimbLow, 0), forward, MoveConfig.ClimbRay, ClimbProbe.ClimbGroups) is not var (p, n)
            || cubes.CubeAt(p - n) is not { } wall)
        {
            fails.Add($"no cube within {MoveConfig.ClimbRay} ahead of {Start} at +{MoveConfig.ClimbLow}");
            return;
        }
        while (cubes.Neighbour(wall, 0, 0, 1) is { } up) wall = up;
        float top = cubes.Position(wall).Z + MoveConfig.CubeSize;

        foreach (bool show in new[] { true, false })
        {
            triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(fence, show)));
            var f = feet;
            int steps = 0;
            while (steps < 1000 && probe.WallInFront(f, forward)) { f.Y += Step; steps++; }
            float hands = CubeGrid.Ms2(f).Z + MoveConfig.ClimbHigh;
            bool clear = probe.TopClear(f, forward);
            string what = show ? "fence shown" : "fence hidden";
            GD.Print($"fence climb check: {what}: column top {top:F0}, the climb stopped with the hands at {hands:F0} after {steps} steps; top rays {(clear ? "clear" : "blocked")}");
            if (hands > top + Step) fails.Add($"{what}: the climb went {hands - top:F0} past the column's top ({top:F0}), up to hands {hands:F0}");
            if (hands < top) fails.Add($"{what}: the climb stopped {top - hands:F0} under the column's top");
            if (show && clear) fails.Add($"{what}: the top rays at the stop are clear, the climb would go over into the fence");
            if (!show && !clear) fails.Add($"{what}: the top rays at the stop are blocked");
        }
    }

    /// <summary>
    /// MS2_CHECK_CENSUS=&lt;file&gt;: every field's cube faces a climb up would go on from into a box with nothing drawn, as a
    /// tsv: a cube with no cube on it and none beside that face, and an unseen box (a PhysXWhitebox of groups 0 or 9, or the
    /// GeneratePhysX box of an entity with no NifAsset, group 9) holding the point 20 inside the face's plane and 10 over the
    /// cube's top, which the hands' ray (50 from 28 out) meets. Data only, no field build.
    /// </summary>
    static int Census(string file)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var flats = new FlatLibrary(packs);
        var xblocks = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
            if (FieldData.FromEntry(packs, fd) is { XBlock: { } xb } d && !xblocks.ContainsKey(xb)) xblocks[xb] = (int?)fd.Attribute("id") ?? 0;
        using var w = new StreamWriter(file);
        w.WriteLine("xblock\tfield\tkind\tgroup\tentity\tmodel\ttrigger\tcube\tface\tbox_top");
        int fields = 0, hits = 0, withHits = 0, boxesAll = 0;
        var dirs = new (int X, int Y)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        foreach (var (xb, id) in xblocks)
        {
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xb); }
            catch (Exception) { continue; }
            fields++;
            var boxes = new List<(FieldEntity E, string Kind, int Group, System.Numerics.Vector3 C, System.Numerics.Vector3 H, float Rot)>();
            foreach (var e in map.Entities)
            {
                if (e.ModelName is "PhysXWhitebox" or "MS2PhysXWhitebox")
                {
                    var sz = e.Vector("ShapeDimensions");
                    int g = (int)e.Number("PropCollisionGroup");
                    if (sz.X > 0 && sz.Y > 0 && sz.Z > 0 && (g == 0 || g == 9))
                        boxes.Add((e, "whitebox", g, V(e.Position), V(sz) / 2, (float)e.RotationDeg.Z));
                }
                else if (Ms2.Ui.FieldCollision.GeneratesBox(e) && Ms2.Ui.FieldCollision.NifLlid(e) == null)
                {
                    var (c, sz, rot) = Ms2.Ui.FieldCollision.GeneratedBox(e);
                    boxes.Add((e, "generated", 9, V(c), V(sz) / 2, (float)rot));
                }
            }
            boxesAll += boxes.Count;
            if (boxes.Count == 0) continue;
            var grid = CubeGrid.From(map);
            int before = hits;
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                var p = V(e.Position);
                if (grid.Cells.CubeAt(p + new System.Numerics.Vector3(0, 0, 225)) != null) continue;
                foreach (var (dx, dy) in dirs)
                {
                    var d = new System.Numerics.Vector3(dx, dy, 0);
                    if (grid.Cells.CubeAt(p + d * 150 + new System.Numerics.Vector3(0, 0, 75)) != null) continue;
                    var q = p + d * (75 - 20) + new System.Numerics.Vector3(0, 0, 160);
                    foreach (var b in boxes)
                    {
                        if (!Inside(q, b.C, b.H, b.Rot)) continue;
                        hits++;
                        w.WriteLine($"{xb}\t{id}\t{b.Kind}\t{b.Group}\t{b.E.Name}\t{b.E.ModelName}\t{b.E.Get("TriggerObjectID")}\t{p.X},{p.Y},{p.Z}\t{dx},{dy}\t{b.C.Z + b.H.Z}");
                        break;
                    }
                }
            }
            if (hits > before) withHits++;
        }
        GD.Print($"fence climb census: {fields} fields, {boxesAll} unseen boxes of groups 0/9, {hits} cube faces in {withHits} fields climb on into one");
        return 0;

        static System.Numerics.Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
        static bool Inside(System.Numerics.Vector3 q, System.Numerics.Vector3 c, System.Numerics.Vector3 h, float rotDeg)
        {
            var r = q - c;
            float a = -rotDeg * MathF.PI / 180f, cs = MathF.Cos(a), sn = MathF.Sin(a);
            float x = r.X * cs - r.Y * sn, y = r.X * sn + r.Y * cs;
            return MathF.Abs(x) <= h.X && MathF.Abs(y) <= h.Y && MathF.Abs(r.Z) <= h.Z;
        }
    }

    void Done()
    {
        GD.Print($"fence climb check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
