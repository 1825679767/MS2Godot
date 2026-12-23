using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/vibrate_debris.tscn) of what a broken vibrate object's debris body meets (MakePhysxActor,
/// entityvibrator.cpp:337-418): the PhysX scene's default filter lets every group pair collide, so the debris (group 10,
/// <see cref="FieldVibrates.DebrisMask"/>) meets the controllers' capsules, the other debris and the broken objects' group 5
/// actors, on a floor in group 0 under the field gravity, with the session's model and the field's debris bodies
/// (<see cref="FieldVibrateDraws"/>):
/// - a box broken toward a pc's capsule, and one toward an npc's: the debris stops at the capsule (its centre short of the
///   capsule's), and the capsule stays where it stood (kinematic against dynamic);
/// - two boxes broken toward each other: they bump and end apart, each on its own side;
/// - a GeneratePhysX box (RemovePhysXActor, :348-350): its own generated box leaves the scene for the flight (layer 0), so the
///   debris, which starts inside it, flies free; the return makes it again in group 9 (FUN_1410c5570) and then gives it
///   group 0: its layers go 9, none, 9, 0;
/// - a NIF prop box (no GeneratePhysX): its own collider goes to group 5 and stays in the scene; where its debris ends is printed;
/// - a box broken in the open: it slides to rest on the floor and its body is released by the PhysX sleep test (the client's
///   isSleeping, entityvibrator.cpp:241), before the 3 s cut-off; when each site's body went is printed;
/// - a pile: 40 GeneratePhysX boxes broken in one frame, in rows that fly into each other and into a row of pc capsules: the
///   model's Update median ms and bytes per frame (the debris pose read included) and the physics frame's median ms while
///   they fly, and how many went by sleep before the cut-off, are printed; a flying frame allocates nothing (median 0 B), every
///   body is released, and no capsule moves.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class VibrateDebrisCheck : Node3D
{
    const int Size = 150;
    const float Half = (Size - 1) * 0.5f;
    const int Rows = 5, Columns = 8, Spacing = 200;

    static FieldEntity Entity(string id, int x, int y, bool generate, int brokenTick = 4000, int resetTimer = 10000)
    {
        var flat = new FlatModel { Name = "debris_check_box" };
        flat.Mixins.Add(FieldVibrates.Model);
        flat.Props["Enabled"] = "True";
        flat.Props["ShapeDimensions"] = $"{Size}, {Size}, {Size}";
        var raw = new XEntity { Id = id, ModelName = flat.Name, Name = id };
        raw.Props["Position"] = $"{x}, {y}, 0";
        raw.Props["brokenDefence"] = "50";
        raw.Props["brokenTick"] = brokenTick.ToString();
        raw.Props["resetTimer"] = resetTimer.ToString();
        raw.Props["frequency"] = "2";
        raw.Props["amp"] = "10";
        raw.Props["duration"] = "1";
        raw.Props["dampingstarttime"] = "0.5";
        if (generate) raw.Props["GeneratePhysX"] = "True";
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    /// <summary>The Godot point of a field point (x, y) on the floor: (x, 0, -y).</summary>
    static Vector3 At(int x, int y) => new(x, 0, -y);

    static Vibrate Cast(string id, int serial, int x, int y) =>
        new(0, id, 1, 70000065, 1, 0, 0, new Vector3S((short)x, (short)y, 0), serial, "", "", 0);

    public override async void _Ready()
    {
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }

        // the floor: a static box in the ground's group 0, its top at y 0
        var floor = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0 };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40000, 100, 40000) }, Position = new Vector3(0, -50, 0) });
        AddChild(floor);
        var bodies = new FieldBodies();
        AddChild(bodies);
        var colliders = new Dictionary<FieldEntity, FieldBuilder.TriggerCollider>();
        var all = new List<FieldEntity>();
        FieldEntity Box(string id, int x, int y, bool generate, int brokenTick = 4000, int resetTimer = 10000)
        {
            var e = Entity(id, x, y, generate, brokenTick, resetTimer);
            int group = generate ? FieldBuilder.GeneratedBoxGroup : 0;   // FieldBuilder: the generated box in 9, a NIF prop in its group
            var tc = new FieldBuilder.TriggerCollider { Group = group };
            tc.Body = bodies.Create(1u << group, 0, group);
            bodies.Add(tc.Body, new BoxShape3D { Size = new Vector3(Size, Size, Size) }, new Transform3D(Basis.Identity, At(x, y) + new Vector3(0, Size / 2f, 0)), new ShapeTag(""));
            colliders[e] = tc;
            all.Add(e);
            return e;
        }
        T Stand<T>(T body, Vector3 at) where T : PhysicsBody3D
        {
            body.Position = at;
            float r = Movement.MoveConfig.Radius, h = Movement.MoveConfig.Height;
            body.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = r, Height = h }, Position = new Vector3(0, h / 2, 0) });
            AddChild(body);
            return body;
        }
        CharacterBody3D Pc(Vector3 at) => Stand(new CharacterBody3D { CollisionLayer = Movement.MoveConfig.PcLayer, CollisionMask = Movement.MoveConfig.PcGroups }, at);

        // the sites, along the field's -y (Godot +z); each box is hit from 100 behind it, so it flies along the hit
        float capsuleGap = Half + Movement.MoveConfig.Radius + 200;
        var pcBox = Box("pcsite", 0, 0, true);
        var pc = Pc(At(0, 0) + new Vector3(capsuleGap, 0, 0));
        var npcBox = Box("npcsite", 0, -1500, true);
        var npc = Stand(new StaticBody3D { CollisionLayer = Movement.MoveConfig.NpcLayer, CollisionMask = 0 }, At(0, -1500) + new Vector3(capsuleGap, 0, 0));
        var west = Box("west", 0, -3000, true);
        var east = Box("east", 400, -3000, true);
        var gen = Box("generated", 0, -4500, true, 3000, 1000);
        var prop = Box("prop", 0, -6000, false);
        var rest = Box("rest", 0, -7500, true);
        var pile = new List<FieldEntity>();
        var wall = new List<CharacterBody3D>();
        for (int r = 0; r < Rows; r++)
        {
            int y = -9000 - r * Spacing;
            for (int c = 0; c < Columns; c++) pile.Add(Box($"pile{r}_{c}", c * Spacing, y, true));
            wall.Add(Pc(At(Columns * Spacing + 100, y)));
        }

        var model = new FieldVibrates { Random01 = () => 0f, RandomBit = () => 1 };
        model.AttachField(all, 0);
        var draws = new FieldVibrateDraws(model, new Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>>(),
            new Dictionary<FieldEntity, List<FieldBuilder.FadeDraw>>(), colliders);
        AddChild(draws.Fader);

        // the poses the model reads (Godot frame), and the generated box's layers as they change
        var read = model.DebrisRead;
        var last = new Dictionary<FieldEntity, Vector3>();
        var peak = new Dictionary<FieldEntity, float>();
        model.DebrisRead = x =>
        {
            var p = read(x);
            if (p is { } q)
            {
                var g = new Vector3(q.Centre.X, q.Centre.Z, -q.Centre.Y);
                last[x.Entity] = g;
                peak[x.Entity] = Mathf.Max(peak.GetValueOrDefault(x.Entity, float.MinValue), g.Y);
            }
            return p;
        };
        var genLayers = new List<uint> { colliders[gen].Body.CollisionLayer };
        void Layer() { uint l = colliders[gen].Body.CollisionLayer; if (genLayers[^1] != l) genLayers.Add(l); }
        var made = model.ActorMade;
        model.ActorMade = x => { made?.Invoke(x); if (x.Entity == gen) Layer(); };

        double clock = 1000;
        uint Now() => (uint)clock;
        // when each body went, from its break (ms): by 3000 it went by sleep, after it by the cut-off
        var broke = new Dictionary<FieldEntity, uint>();
        var went = new Dictionary<FieldEntity, uint>();
        var release = model.DebrisReleased;
        model.DebrisReleased = x => { release(x); went[x.Entity] = Now() - broke.GetValueOrDefault(x.Entity); };
        async System.Threading.Tasks.Task Frame()
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            clock += 1000.0 / 60;
            model.Update(Now());
        }
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        int serial = 1;
        void Break(FieldEntity e, int fromX, int fromY)
        {
            string id = e.Raw.Id;
            broke[e] = Now();
            var outcome = model.Apply(Cast(id, serial++, fromX, fromY), 99, Now());
            Check(outcome == FieldVibrates.Outcome.Broke, $"{id}: the cast gave {outcome}, not a break");
        }
        Break(pcBox, -100, 0);
        Break(npcBox, -100, -1500);
        Break(west, -100, -3000);
        Break(east, 500, -3000);
        Break(gen, -100, -4500);
        Break(prop, -100, -6000);
        Break(rest, -100, -7500);
        Layer();
        Check(draws.Flying == 7, $"the seven breaks made {draws.Flying} debris bodies");
        uint propFlying = 0, genFlying = 0;
        for (int f = 0; f < 360; f++)
        {
            await Frame();
            Layer();
            if (f == 30) { genFlying = colliders[gen].Body.CollisionLayer; propFlying = colliders[prop].Body.CollisionLayer; }
        }
        Check(draws.Flying == 0, $"{draws.Flying} debris bodies were not released after 6 s");

        Vector3 End(FieldEntity e) => last.TryGetValue(e, out var v) ? v : Vector3.Inf;
        var pcEnd = End(pcBox);
        var npcEnd = End(npcBox);
        Check(pcEnd.X < pc.Position.X - Movement.MoveConfig.Radius, $"the debris broken toward a pc capsule at x {pc.Position.X:0.#} ended at x {pcEnd.X:0.#}, through it");
        Check(npcEnd.X < npc.Position.X - Movement.MoveConfig.Radius, $"the debris broken toward an npc capsule at x {npc.Position.X:0.#} ended at x {npcEnd.X:0.#}, through it");
        Check(pc.Position == At(0, 0) + new Vector3(capsuleGap, 0, 0) && npc.Position == At(0, -1500) + new Vector3(capsuleGap, 0, 0), "a capsule was pushed");
        var westEnd = End(west);
        var eastEnd = End(east);
        Check(eastEnd.X - westEnd.X >= 0.9f * 2 * Half, $"two debris broken toward each other ended at x {westEnd.X:0.#} and {eastEnd.X:0.#}, through each other");
        var genEnd = End(gen);
        Check(genFlying == 0, $"the GeneratePhysX box's own collider stayed in layer {genFlying} while its debris flew");
        Check(genEnd.X > 500, $"the GeneratePhysX debris ended at x {genEnd.X:0.#}, held by its own box");
        string layers = string.Join(" ", genLayers.Select(l => l == 0 ? "none" : Mathf.RoundToInt(Mathf.Log(l) / Mathf.Log(2)).ToString()));
        Check(layers == $"{FieldBuilder.GeneratedBoxGroup} none {FieldBuilder.GeneratedBoxGroup} 0", $"the GeneratePhysX box's groups went {layers}");
        Check(propFlying == 1u << 5, $"the NIF prop's own collider was in layer {propFlying} while its debris flew, not group 5");
        var propEnd = End(prop);
        uint Went(FieldEntity e) => went.GetValueOrDefault(e, uint.MaxValue);
        Check(Went(rest) <= 3000, $"the box broken in the open went {Went(rest)} ms after its break, not asleep before the 3000 ms cut-off");
        string wentText = string.Join(" ", new[] { pcBox, npcBox, west, east, gen, prop, rest }.Select(e => $"{e.Raw.Id} {Went(e)}"));
        string sites = $"pc capsule at x {pc.Position.X:0.#}: debris ended at x {pcEnd.X:0.#}; npc capsule at x {npc.Position.X:0.#}: debris ended at x {npcEnd.X:0.#}; "
            + $"pair from x 0 and 400: ended at {westEnd.X:0.#} and {eastEnd.X:0.#}; GeneratePhysX: ended at x {genEnd.X:0.#}, groups {layers}; "
            + $"NIF prop (own collider in group 5): ended at ({propEnd.X:0.#}, {propEnd.Y:0.#}), peak y {peak.GetValueOrDefault(prop):0.#}; "
            + $"open box ended at x {End(rest).X:0.#}; bodies went after (ms) {wentText}";

        // the pile: every row hit from behind its first box, so the boxes fly into the one ahead and the last into the wall
        model.DebrisRead = read;
        var wallAt = wall.Select(w => w.Position).ToArray();
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
                Break(pile[r * Columns + c], c * Spacing - 100, -9000 - r * Spacing);
        Check(draws.Flying == Rows * Columns, $"the pile's {Rows * Columns} breaks made {draws.Flying} debris bodies");
        var ms = new List<double>(300);
        var physics = new List<double>(300);
        var frameBytes = new List<double>(300);
        long bytes = 0;
        int frames = 0;
        for (; frames < 300 && draws.Flying > 0; frames++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            clock += 1000.0 / 60;
            physics.Add(Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000);
            long a0 = System.GC.GetAllocatedBytesForCurrentThread();
            ulong t0 = Time.GetTicksUsec();
            model.Update(Now());
            ulong t1 = Time.GetTicksUsec();
            long frameAlloc = System.GC.GetAllocatedBytesForCurrentThread() - a0;
            ms.Add((t1 - t0) / 1000.0);
            frameBytes.Add(frameAlloc);
            bytes += frameAlloc;
        }
        Check(draws.Flying == 0, $"{draws.Flying} pile bodies were not released after {frames} frames");
        Check(wall.Select(w => w.Position).SequenceEqual(wallAt), "a capsule of the wall was pushed");
        static double Median(List<double> l) { if (l.Count == 0) return 0; var s = l.OrderBy(v => v).ToList(); return s[s.Count / 2]; }
        long perFrame = frames > 0 ? bytes / frames : 0;
        // a frame of the flight reads every body's pose without allocating; the bytes left are one-offs at the releases
        Check(Median(frameBytes) == 0, $"a flying frame of the pile allocates {Median(frameBytes)} B (median)");
        int asleep = pile.Count(e => Went(e) <= 3000);
        string pileText = $"pile of {Rows * Columns}: released after {frames} frames, {asleep} asleep before the cut-off, Update median {Median(ms):0.###} ms, "
            + $"median {Median(frameBytes)} B/frame (mean {perFrame} B/frame, the releases' one-offs), "
            + $"physics frame median {Median(physics):0.###} ms, mask 0x{FieldVibrates.DebrisMask:x}";

        // the field stays for another channel: a box that came back in group 0 and one still broken are in the load's group again
        void Reset(string box, uint before)
        {
            uint l = colliders[gen].Body.CollisionLayer;
            Check(l == before, $"the {box} GeneratePhysX box is in layer {l} before the reset to the load, not {before}");
            draws.ResetToLoad();
            l = colliders[gen].Body.CollisionLayer;
            Check(l == 1u << FieldBuilder.GeneratedBoxGroup, $"the {box} GeneratePhysX box is in layer {l} after the reset to the load");
        }
        Reset("restored", 1u << 0);
        Break(gen, -100, -4500);
        Reset("broken", 0);
        Check(draws.Shown(gen) != false && draws.Shown(prop) != false, "a broken box is not drawn after the reset to the load");

        draws.Detach();
        GD.Print($"vibrate debris: {sites}; {pileText} {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
