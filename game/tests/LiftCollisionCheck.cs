using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/lift_collision.tscn) of the field lifts on Golden Tower 6F (02000242), whose MS2Liftable
/// tires the epic quest has the player carry. CLiftableObject::SetState (liftableobject.cpp:292-310) moves the lift
/// entity's colliders with CPhysXHelper::SetEntityCollisionGroup: group 9 for states 0 and 2, group 5 for state 1 (picked
/// up). A PC's moves meet groups 0x399 (pc.cpp:804-805): 9 and not 5. A bare controller is dropped onto each lift that has
/// a collider under its origin, with the lift picked up (state 1: it must fall past) and back (state 0: it must stand on
/// it). The lifts' colliders were in the field's merged chunk bodies, so a picked-up tire kept blocking the way.
/// Then the action key's highlight: LiftCubeAction's poll on a lift (SetHighlight -> SetEntityHighlight, :348-353) must
/// outline its drawn instances, and the key's use must take the outline off.
/// The new members are read by name so the check also builds against a tree without them (the failing-before run).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
///   godot-mono --headless --path . res://tests/lift_collision.tscn
/// MS2_CHECK_FIELD picks another field.
/// </summary>
public partial class LiftCollisionCheck : Node
{
    static readonly int FieldId = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int f) ? f : 2000242;
    const float Above = 40f;        // the drop starts this far over the lift's top
    const float Step = -5f;         // per move
    const int Moves = 40;           // 200 down

    readonly LiftableObjects lifts = new();
    FieldLiftables liftables;
    FieldInteractDraws interacts;
    readonly List<(string Name, Vector3 At, Vec3 Ms2At)> probes = new();
    // each lift's own body by name, when the tree has one (FieldBuilder.LiftableColliders): a ray's top counts only on it
    readonly Dictionary<string, ulong> bodies = new();
    readonly Dictionary<string, Rid> rids = new();
    bool ownBodies;   // the tree gives a lift its own body: a lift with none has no collision in its model
    readonly List<string> fails = new();
    int frame;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId) ?? throw new InvalidOperationException($"no field {FieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);

        int attached = lifts.AttachField(map.Entities);
        // the server's field entry list: every lift enabled, kind 1, state 0 (LiftablePacket.Update's batch)
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeList,
            lifts.All.Select(l => new LiftableEntry(l.Name, true, 1, 0)).ToList()));

        // the field's construction (Field.LoadField): the colliders argument by name
        var ctor = typeof(FieldLiftables).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = new object[ctor.GetParameters().Length];
        args[0] = lifts;
        args[1] = fb.LiftableMeshDraws;
        args[2] = fb.LiftableFadeDraws;
        var colliders = typeof(FieldBuilder).GetField("LiftableColliders")?.GetValue(fb) as Dictionary<FieldEntity, FieldBuilder.TriggerCollider>;
        if (args.Length > 3) args[3] = colliders;
        ownBodies = colliders != null;
        if (colliders != null)
            foreach (var (e, tc) in colliders)
                if (e.Raw?.Id is { Length: > 0 } cid && tc.Body != null)
                {
                    bodies[cid.ToLowerInvariant()] = tc.Body.GetInstanceId();
                    rids[cid.ToLowerInvariant()] = tc.Body.Rid;
                }
        liftables = (FieldLiftables)ctor.Invoke(args);
        AddChild(liftables.Fader);

        var cam = new Camera3D();
        AddChild(cam);
        interacts = new FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders)
        {
            OutlineParent = fb.Visuals,
            Outline = OutlinePass.Attach(this, cam),
        };
        // Field's wiring: the lift draws and the highlight hook
        var drawsOf = typeof(FieldLiftables).GetMethod("DrawsOf");
        var liftDraws = typeof(FieldInteractDraws).GetProperty("LiftDraws");
        if (drawsOf != null && liftDraws != null)
            liftDraws.SetValue(interacts, Delegate.CreateDelegate(liftDraws.PropertyType, liftables, drawsOf));
        var highlightSet = typeof(LiftableObjects).GetField("HighlightSet");
        var highlightLift = typeof(FieldInteractDraws).GetMethod("HighlightLift");
        if (highlightSet != null && highlightLift != null)
            highlightSet.SetValue(lifts, Delegate.CreateDelegate(highlightSet.FieldType, interacts, highlightLift));

        var world = fb.World.GlobalTransform;
        foreach (var e in map.Entities)
            if (FieldBuilder.IsLiftable(e) && e.Raw?.Id is { Length: > 0 } id)
                probes.Add((id.ToLowerInvariant(), world * ModelBuilder.ToGodot(e.Transform).Origin, e.Position));
        GD.Print($"lift collision check: {fd.XBlock}, {attached} lifts attached, {liftables.Count} drawn, {probes.Count} probes");
        if (probes.Count == 0) fails.Add($"no lift on {fd.XBlock}");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (interacts == null || fails.Count > 0 && frame == 0) { Done(); return; }
        if (++frame < 3) return;                     // the bodies are in the space
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        Done();
    }

    static LiftableUpdate State(string name, byte state) =>
        new(LiftableUpdate.ModeUpdate, new[] { new LiftableEntry(name, true, 1, state) });

    void Check()
    {
        var space = GetViewport().World3D.DirectSpaceState;
        var ray = new PhysicsRayQueryParameters3D { CollisionMask = MoveConfig.PcGroups };
        var tops = new List<(string Name, Vector3 Top, Vec3 Ms2At)>();
        int bare = 0;
        foreach (var (name, origin, ms2) in probes)
        {
            if (ownBodies)
            {
                // the lift's own body: its top over the middle of its shapes (a collision off the origin is found too);
                // no body: its model has no collision shape, nothing it could block
                if (!rids.TryGetValue(name, out var rid)) { bare++; continue; }
                var t = OwnTop(space, ray, rid, bodies[name], out string why);
                if (t == null) fails.Add($"lift {name}: its own body has no top a ray down meets ({why})");
                else tops.Add((name, t.Value, ms2));
                continue;
            }
            ray.From = origin + new Vector3(0, 300, 0);
            ray.To = origin - new Vector3(0, 300, 0);
            var hit = space.IntersectRay(ray);
            if (hit.Count == 0) continue;
            var top = (Vector3)hit["position"];
            // a top over the origin: the lift's (not the floor it sinks into)
            if (top.Y < ray.From.Y - 1f && top.Y > origin.Y + 5f) tops.Add((name, top, ms2));
        }
        GD.Print($"lift collision check: {probes.Count} lifts, {probes.Count - bare} with their own body, {bare} with no collision in their model");
        if (!ownBodies && tops.Count == 0) { fails.Add("no lift has a collider over its origin"); return; }

        int stood = 0, fell = 0, flush = 0;
        var lines = new List<string>();
        foreach (var (name, top, _) in tops)
        {
            lifts.Apply(State(name, 1));             // picked up: SetState(1)
            // a lift flush with the floor under it: picked up, a ray from the drop's start meets another body at its top
            ray.From = top + new Vector3(0, Above, 0);
            ray.To = top - new Vector3(0, 300, 0);
            var under = space.IntersectRay(ray);
            bool floorAtTop = bodies.TryGetValue(name, out var lid) && under.Count > 0 && (ulong)under["collider_id"] != lid
                              && Mathf.Abs(((Vector3)under["position"]).Y - top.Y) < 3f;
            float lifted = Drop(top);
            lifts.Apply(State(name, 0));             // back: SetState(0)
            float back = Drop(top);
            // back: the feet stay on the top (or on a stacked neighbour over it); picked up: they fall past it
            bool okBack = back > top.Y - 3f, okLifted = lifted < top.Y - 5f || floorAtTop && Mathf.Abs(lifted - top.Y) < 3f;
            if (floorAtTop) flush++;
            if (okBack) stood++;
            if (okLifted) fell++;
            if (!okBack || !okLifted)
                lines.Add($"lift {name}: top {top.Y:F1}, lifted feet {lifted:F1}, back feet {back:F1}, under it when picked up: " +
                          (under.Count == 0 ? "nothing" : $"{((Vector3)under["position"]).Y:F1} on {Owner((ulong)under["collider_id"])}"));
        }
        GD.Print($"lift collision check: {tops.Count} lifts of {probes.Count} with a top found; " +
                 $"picked up: {fell} fell past ({flush} flush with another body under them); back: {stood} stood on top");
        fails.AddRange(lines);
        if (fell != tops.Count) fails.Add($"picked up: {tops.Count - fell} of {tops.Count} still block the controller");
        if (stood != tops.Count) fails.Add($"back: {tops.Count - stood} of {tops.Count} did not stand on the lift");

        // the action key's poll at the first lift outlines it; the use takes the outline off
        var (first, at) = tops.Count > 0 ? (tops[0].Name, tops[0].Ms2At) : (probes[0].Name, probes[0].Ms2At);
        var l = lifts.Find(first);
        int before = interacts.OutlineCopies;
        bool found = lifts.Poll(at);
        int on = interacts.OutlineCopies;
        lifts.Use(null);
        int off = interacts.OutlineCopies;
        GD.Print($"lift collision check: poll at {first} ({at.X:F0} {at.Y:F0} {at.Z:F0}) found={found}, highlighted={l.Highlighted}, outline copies {before} -> {on} -> {off} after the use");
        if (!found || on <= before) fails.Add($"the polled lift {first} has no outline ({before} -> {on} copies)");
        if (off != before) fails.Add($"the used lift {first} keeps its outline ({off} copies)");

        // the field stays for another channel: a lift someone carried there is back at its place; one that was destroyed is
        // gone for good, and the field says so
        if (tops.Count == 0) return;
        lifts.Apply(State(first, 1));
        liftables.ResetToLoad();
        float reset = Drop(tops[0].Top);
        if (reset <= tops[0].Top.Y - 3f) fails.Add($"lift {first}: top {tops[0].Top.Y:F1}, feet {reset:F1} after the reset to the load");
        if (liftables.RemovedAny) fails.Add("a lift counts as destroyed before any was");
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeRemove, Array.Empty<LiftableEntry>(), first));
        if (!liftables.RemovedAny) fails.Add($"the destroyed lift {first} does not mark the field");
    }

    /// <summary>
    /// The top of the body <paramref name="rid"/>: a ray down over the middle of its shapes' bounds, then over each
    /// shape's middle, whose first hit (the other lifts left out: a stacked one may lie on it) is on the body itself, or
    /// on another body whose top is the lift's (flush); null when none is.
    /// </summary>
    Vector3? OwnTop(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray, Rid rid, ulong id, out string why)
    {
        var others = new Godot.Collections.Array<Rid>();
        foreach (var r in rids.Values) if (r != rid) others.Add(r);
        ray.Exclude = others;
        try { return OwnTopOf(space, ray, rid, id, out why); }
        finally { ray.Exclude = new Godot.Collections.Array<Rid>(); }
    }

    Vector3? OwnTopOf(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray, Rid rid, ulong id, out string why)
    {
        why = "no shape bounds";
        var at = (Transform3D)PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Transform);
        var boxes = new List<Aabb>();
        for (int i = 0, n = PhysicsServer3D.BodyGetShapeCount(rid); i < n; i++)
            if (ShapeBounds(PhysicsServer3D.BodyGetShape(rid, i), at * PhysicsServer3D.BodyGetShapeTransform(rid, i)) is { } b) boxes.Add(b);
        if (boxes.Count == 0) return null;
        var all = boxes[0];
        foreach (var b in boxes) all = all.Merge(b);
        boxes.Insert(0, all);
        why = $"bounds {all.Position.X:F0} {all.Position.Y:F0} {all.Position.Z:F0} to {all.End.X:F0} {all.End.Y:F0} {all.End.Z:F0}, {boxes.Count - 1} shapes, layer {PhysicsServer3D.BodyGetCollisionLayer(rid)}";
        // the middles first, then a grid over the bounds (a ring, a tire, has a hole in its middle)
        var spots = boxes.Select(b => (b.GetCenter().X, b.GetCenter().Z)).ToList();
        for (int i = 0; i < 5; i++)
            for (int k = 0; k < 5; k++)
                spots.Add((all.Position.X + all.Size.X * (0.1f + 0.2f * i), all.Position.Z + all.Size.Z * (0.1f + 0.2f * k)));
        for (int j = 0; j < spots.Count; j++)
        {
            var (x, z) = spots[j];
            ray.From = new Vector3(x, all.End.Y + 50f, z);
            ray.To = new Vector3(x, all.Position.Y - 1f, z);
            var hit = ray.From.Y > ray.To.Y ? space.IntersectRay(ray) : null;
            if (hit is { Count: > 0 } && (ulong)hit["collider_id"] == id) return (Vector3)hit["position"];
            // flush: another body's top at the lift's own top over it (a lift set into a block); the drop shows it holds
            if (hit is { Count: > 0 } && Mathf.Abs(((Vector3)hit["position"]).Y - all.End.Y) < 1f) return (Vector3)hit["position"];
            if (j == 0) why += hit is { Count: > 0 } ? $", first hit {((Vector3)hit["position"]).Y:F0} on {Owner((ulong)hit["collider_id"])}" : ", no hit";
        }
        return null;
    }

    /// <summary>The world bounds of shape <paramref name="shape"/> at <paramref name="xf"/>, from its server data.</summary>
    static Aabb? ShapeBounds(Rid shape, Transform3D xf)
    {
        var data = PhysicsServer3D.ShapeGetData(shape);
        Vector3[] pts;
        bool corners2 = true;   // pts are a box's two corners, which stand for its eight
        switch (PhysicsServer3D.ShapeGetType(shape))
        {
            case PhysicsServer3D.ShapeType.Box:
                var h = data.AsVector3();
                pts = new[] { -h, h };
                break;
            case PhysicsServer3D.ShapeType.ConvexPolygon:
                pts = data.AsVector3Array();
                corners2 = false;
                break;
            case PhysicsServer3D.ShapeType.ConcavePolygon:
                pts = data.AsGodotDictionary()["faces"].AsVector3Array();
                corners2 = false;
                break;
            case PhysicsServer3D.ShapeType.Sphere:
                float r = data.AsSingle();
                pts = new[] { new Vector3(-r, -r, -r), new Vector3(r, r, r) };
                break;
            case PhysicsServer3D.ShapeType.Capsule:
            case PhysicsServer3D.ShapeType.Cylinder:
                var d = data.AsGodotDictionary();
                float cr = d["radius"].AsSingle(), ch = d["height"].AsSingle() / 2;
                pts = new[] { new Vector3(-cr, -ch, -cr), new Vector3(cr, ch, cr) };
                break;
            default:
                return null;
        }
        if (pts.Length == 0) return null;
        var corners = corners2
            ? Enumerable.Range(0, 8).Select(k => new Vector3((k & 1) != 0 ? pts[1].X : pts[0].X, (k & 2) != 0 ? pts[1].Y : pts[0].Y, (k & 4) != 0 ? pts[1].Z : pts[0].Z))
            : pts;
        var box = new Aabb(xf * corners.First(), Vector3.Zero);
        foreach (var p in corners) box = box.Expand(xf * p);
        return box;
    }

    /// <summary>The lift whose own body is <paramref name="id"/>, else "another body".</summary>
    string Owner(ulong id)
    {
        foreach (var (n, b) in bodies) if (b == id) return $"lift {n}";
        return "another body";
    }

    /// <summary>A PC body's controller dropped from over <paramref name="top"/>; its feet height after the moves.</summary>
    float Drop(Vector3 top)
    {
        var body = new CharacterBody3D { CollisionLayer = MoveConfig.PcLayer, CollisionMask = MoveConfig.PcGroups };
        var cs = new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height },
            Position = new Vector3(0, MoveConfig.Height / 2, 0),
        };
        body.AddChild(cs);
        AddChild(body);
        body.GlobalPosition = top + new Vector3(0, Above, 0);
        var nx = new NxController(body, cs);
        for (int i = 0; i < Moves; i++) nx.Move(new Vector3(0, Step, 0));
        float feet = body.GlobalPosition.Y;
        RemoveChild(body);
        body.Free();
        return feet;
    }

    void Done()
    {
        GD.Print($"lift collision check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
