using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_death_push.tscn) of the npc death push in NpcLayer (CNpc::MakeDeadPhysXActor, called by the
/// killing cast vfunc_33 and splash vfunc_35, unit_14108e1e0_npcactorandvibrate.cpp:1695-1789), on a floor box in the ground's
/// group under the field gravity (MoveConfig.SceneGravity):
/// - a field mob (not a boss) whose row pushes and whose model has an up dead action, killed by a cast of the first skill
///   whose level pushes up and back: the body flies along the hit's direction (within the attack direction 3's turns of
///   up to 60 degrees) until it meets the floor, slides on within a few degrees of that, rises at least the push height,
///   lands on the floor at least most of the push distance away, plays
///   an up dead action, and its push box is released once it rests (within 3 s); the npc then stays where it landed;
/// - a dot's kill and a kill by a record of a skill without a push throw nothing (the spawn's dead action stays);
/// - the pairs (NpcDeathPush.BoxMask, SweepStops): two corpses thrown at each other bump and land apart; a corpse thrown at a
///   live npc or at a pc stops at it; the pc's own move passes through a flying box (one way);
/// - a field pull: 80 mobs killed at once make at most NpcDeathPush.MaxBodies boxes, every one released after the landing;
///   the frame time and the bytes per frame of NpcLayer.Process while they fly, against 80 more killed by a skill without a
///   push (the same deaths without the boxes), are printed; the boxes add no bytes;
/// - the heavy bosses Black Bean and Blue Rook, each killed by the push skill and again without it: thrown when their row
///   pushes, released after the landing, Process's ms and bytes per frame printed; the box adds no bytes.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcDeathPushCheck : Node3D
{
    const int Pull = 80;

    /// <summary>The frames after a spawn before its fade-in has ended (AlphaFade.Seconds at 60 Hz, and 10 more).</summary>
    const int FadeIn = (int)(AlphaFade.Seconds * 60) + 10;

    public override async void _Ready()
    {
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this) { SceneGravity = () => Movement.MoveConfig.SceneGravity };

        // the floor: a static box in the ground's collision group (bit 0 of the down rays' groups), its top at y 0
        var floor = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0 };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40000, 100, 40000) }, Position = new Vector3(0, -50, 0) });
        AddChild(floor);

        var skills = Ms2.Ui.GameTables.Shared(packs, "en").Skills.Skills;
        SkillLevelData pushLevel = null;
        foreach (var s in skills.Rows.OrderBy(s => s.Id))
        {
            pushLevel = s.Levels.FirstOrDefault(l => l.Push.Up > 0 && l.Push.Back > 0);
            if (pushLevel != null) break;
        }
        Check(pushLevel != null, "no skill level pushes up and back");
        var none = skills.Rows.OrderBy(s => s.Id).SelectMany(s => s.Levels).FirstOrDefault(l => l.Push == default);
        Check(none != null, "no skill level without a push");

        FieldAddNpc Dying(int obj, int npcId, Vector3 at)
        {
            var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = new System.Numerics.Vector3(at.X, -at.Z, at.Y) };
            n.Stats[0].Health = 100;
            n.Stats[2].Health = 0;   // the hit's record finds the hp at 0 (vfunc_33 :1890)
            return n;
        }
        var hit = new System.Numerics.Vector3(1, 0, 0);   // the hit's direction: client +x, Godot +x
        NpcHitPush Push(SkillLevelData lv) => new(lv.Push, 3, hit);

        // the field mob: the first non-boss row that pushes up and back with a box and an up action its model has
        Ms2.Formats.World.NpcRow mob = null;
        int obj = 100;
        foreach (var r in table.Rows.Where(r => !r.IsBoss && r.PushUp > 0 && r.PushBack > 0 && r.DeadUpActions.Length > 0
                     && r.CollisionWidth > 0 && r.CollisionDepth > 0 && r.CollisionHeight > 0).OrderBy(r => r.Id).Take(40))
        {
            // probed away from the throws: a removed npc keeps its capsule until its release (~PCBase), and the boxes meet it
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, r.Id, new Vector3(-15000, 0, -15000))));
            bool has = r.DeadUpActions.All(a => npcs.HasSequence(obj, a));
            npcs.Remove(obj, false);
            if (has) { mob = r; break; }
        }
        Check(mob != null, "no field mob row with a push and a model holding its up actions");
        string flight = "none", pairs = "none";
        if (mob != null && pushLevel != null)
        {
            var start = new Vector3(0, 0, 0);
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, start)));
            int id = obj;
            var capsule = npcs.RootOf(id).GetNodeOrNull<Node3D>("Capsule");
            var died = capsule?.GlobalPosition ?? Vector3.Inf;
            int deaths0 = npcs.PushDeaths;
            npcs.Hit(id, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(pushLevel));
            Check(npcs.IsDead(id), "the killing cast did not kill the npc");
            Check(npcs.PushDeaths == deaths0 + 1 && npcs.PushBodies == 1, $"the killing cast threw {npcs.PushDeaths - deaths0} bodies, {npcs.PushBodies} boxes");
            string anim = npcs.DeadStateOf(id)?.Anim;
            Check(mob.DeadUpActions.Contains(anim), $"dead action {anim}, not one of the up actions {string.Join(",", mob.DeadUpActions)}");
            float upMin = (0.2f + pushLevel.Push.Up * 0.01f * mob.PushUp * 0.9f) * 100f;
            float backMin = pushLevel.Push.Back * 0.01f * mob.PushBack * 0.9f * 100f;
            float peak = 0f;
            Vector3 at = start, air = start;
            bool touched = false;
            int frames = 0;
            for (; frames < 600 && npcs.PushBodies > 0; frames++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                npcs.Process(1 / 60f);
                at = npcs.RootOf(id).Position;
                peak = Mathf.Max(peak, at.Y);
                // the flight before the floor: the box's bottom above the floor's contact skin, up to its first touch
                if (at.Y > Ms2.Ui.PhysXScene.SkinWidth + 0.5f && !touched) air = at;
                else touched = true;
            }
            static float Cos(Vector3 from, Vector3 to)
            {
                float d = new Vector2(to.X - from.X, to.Z - from.Z).Length();
                return d > 0 ? (to.X - from.X) / d : -1f;
            }
            float flat = new Vector2(at.X - start.X, at.Z - start.Z).Length();
            float cos = Cos(start, at), airCos = Cos(start, air);
            flight = $"mob {mob.Id} skill {pushLevel.Skill?.Id} level {pushLevel.Level} push {pushLevel.Push} x npc ({mob.PushUp}, {mob.PushBack}): "
                + $"peak {peak:0.#} (min {upMin:0.#}), landed {flat:0.#} away (min {0.8f * backMin:0.#}) at y {at.Y:0.#}, "
                + $"{Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(airCos, -1f, 1f))):0.#} degrees off the hit before the floor, "
                + $"{Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(cos, -1f, 1f))):0.#} at the landing, {frames} frames, {anim}";
            Check(npcs.PushBodies == 0, $"the push box was not released after {frames} frames");
            Check(frames <= 3 * 60 + 2, $"the push box went after {frames} frames, over 3 s");
            Check(peak >= upMin * 0.9f, $"the body rose to {peak}, under the push height {upMin}");
            Check(flat >= 0.8f * backMin, $"the body landed {flat} from its point, under the push distance {backMin}");
            // the flight is free, so its direction is the throw's: within the 60 degree turn
            Check(airCos >= Mathf.Cos(Mathf.DegToRad(60.5f)), $"the body flew off the hit's direction (cos {airCos} before the floor)");
            // the slide on the floor turns it a little: GodotPhysics3D's friction impulses over 4 solver iterations (PhysX's
            // default count, PhysXScene.SolverIterations) turn a slide by up to 2.3 degrees (measured)
            Check(cos >= Mathf.Cos(Mathf.DegToRad(64)), $"the body slid off the hit's direction (cos {cos} at the landing, {airCos} before the floor)");
            Check(Mathf.Abs(at.Y) < 15f, $"the body rests at y {at.Y}, not on the floor");
            // the corpse box and the drawn body stay at the landing (the server's own point is not moved)
            var pose = npcs.PoseOf(id);
            Check(pose is { } p && (p.Pos - new System.Numerics.Vector3(at.X, -at.Z, at.Y)).Length() < 1e-3f, "the pose is not the landing");
            for (int f = 0; f < 30; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
            Check(npcs.RootOf(id).Position == at, $"the npc moved after its box went ({npcs.RootOf(id).Position} from {at})");
            // its capsule (the controller) stays where it died, not with the flown body: FUN_141097a30 places the npc without the
            // controller sync, so the later boxes meet it there
            Check(capsule != null && capsule.GlobalPosition.DistanceTo(died) < 0.5f,
                $"the dead npc's capsule is at {capsule?.GlobalPosition}, not where it died {died}");

            // a dot's kill and a kill by a skill without a push throw nothing
            int pushes = npcs.PushDeaths;
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, new Vector3(500, 0, 0))));
            npcs.Hit(obj, NpcHitKind.Dot, -10, true, HitOwner.Pc, null, Push(pushLevel));
            if (none != null)
            {
                npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, new Vector3(-500, 0, 0))));
                npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(none));
            }
            Check(npcs.PushDeaths == pushes && npcs.PushBodies == 0, $"a dot's or a pushless skill's kill threw {npcs.PushDeaths - pushes}");

            // the hp stat at 0 before the killing record (both servers send the stat first): the npc is still standing for
            // the record, however late, which kills and throws it (OnStat runs no death)
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, new Vector3(-900, 0, 900))));
            npcs.SetHp(obj, 0, 100);
            npcs.Process(2f);
            Check(!npcs.IsDead(obj), "the hp stat at 0 killed the npc before its record");
            npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(pushLevel));
            Check(npcs.IsDead(obj) && npcs.PushDeaths == pushes + 1, $"the record after the stat threw {npcs.PushDeaths - pushes} bodies");
            for (int f = 0; f < 600 && npcs.PushBodies > 0; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
            pushes = npcs.PushDeaths;

            // two killing records in the same frame: the second finds the npc dead (IsDead, :1890) and throws nothing more;
            // the npc removed mid-throw takes its box with it
            int twice = npcs.PushDeaths;
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, new Vector3(900, 0, 900))));
            npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(pushLevel));
            npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(pushLevel));
            Check(npcs.PushDeaths == twice + 1 && npcs.PushBodies == 1, $"two killing records threw {npcs.PushDeaths - twice} bodies, {npcs.PushBodies} boxes");
            npcs.Remove(obj, false);
            Check(npcs.PushBodies == 0, "the npc removed mid-throw kept its box");

            // the pairs (NpcDeathPush.BoxMask: the PhysX scene's default filter lets every pair collide; SweepStops), thrown
            // straight (attack direction 0, no turn): two corpses thrown at each other bump and land apart, each on its own
            // side; a corpse thrown at a live npc or a pc standing just in front stops at it and lands behind it; the pc's own
            // move (its sweep's groups, PcGroups) passes through a flying box: one way
            float size = Mathf.Min(mob.CollisionWidth, mob.CollisionDepth);
            float gap = Mathf.Max(flat, backMin);
            NpcHitPush Toward(float x) => new(pushLevel.Push, 0, new System.Numerics.Vector3(x, 0, 0));
            async System.Threading.Tasks.Task Rest()
            {
                for (int f = 0; f < 600 && npcs.PushBodies > 0; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
            }
            var site = new Vector3(-6000, 0, 3000);
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, site)));
            int west = obj;
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, site + new Vector3(gap, 0, 0))));
            int east = obj;
            npcs.Hit(west, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Toward(1));
            npcs.Hit(east, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Toward(-1));
            Check(npcs.PushBodies == 2, $"the two corpses made {npcs.PushBodies} boxes");
            await Rest();
            float wx = npcs.RootOf(west).Position.X - site.X, ex = npcs.RootOf(east).Position.X - site.X;
            Check(ex - wx >= 0.9f * size, $"two corpses thrown at each other {gap:0.#} apart passed through (landed at {wx:0.#} and {ex:0.#}, box {size:0.#})");

            site = new Vector3(-6000, 0, 6000);
            float front = mob.CollisionWidth * 0.5f + Mathf.Max(1, mob.CapsuleRadius) + 5f;
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, site + new Vector3(front, 0, 0))));
            int live = obj;
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, site)));
            int atNpc = obj;
            npcs.Hit(atNpc, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Toward(1));
            await Rest();
            float nx = npcs.RootOf(atNpc).Position.X - site.X;
            Check(!npcs.IsDead(live) && nx < front, $"a corpse thrown at a live npc {front:0.#} in front landed {nx:0.#} away, through it");

            site = new Vector3(-6000, 0, 9000);
            float pcFront = mob.CollisionWidth * 0.5f + Movement.MoveConfig.Radius + 5f;
            var pc = new CharacterBody3D { CollisionLayer = Movement.MoveConfig.PcLayer, CollisionMask = Movement.MoveConfig.PcGroups, Position = site + new Vector3(pcFront, 0, 0) };
            pc.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = Movement.MoveConfig.Radius, Height = Movement.MoveConfig.Height }, Position = new Vector3(0, Movement.MoveConfig.Height / 2, 0) });
            AddChild(pc);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, site)));
            int atPc = obj;
            npcs.Hit(atPc, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Toward(1));
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            npcs.Process(1 / 60f);
            var box = npcs.RootOf(atPc).Position;   // the box's bottom
            var from = new Transform3D(Basis.Identity, new Vector3(box.X - 300, box.Y + 1, box.Z + 300));
            var across = new Vector3(600, 0, -600);
            bool walks = !pc.TestMove(from, across);
            pc.CollisionMask = Movement.MoveConfig.PcGroups | 1u << NpcDeathPush.BoxGroup;
            bool there = pc.TestMove(from, across);
            pc.CollisionMask = Movement.MoveConfig.PcGroups;
            Check(walks && there, $"the pc's move through a flying box: passes {walks} (wanted true), the same move with group 6 stops {there} (wanted true)");
            await Rest();
            float px = npcs.RootOf(atPc).Position.X - site.X;
            Check(px < pcFront, $"a corpse thrown at a pc {pcFront:0.#} in front landed {px:0.#} away, through it");
            pc.QueueFree();
            pairs = $"corpses thrown at each other {gap:0.#} apart land at {wx:0.#} and {ex:0.#} (box {size:0.#}); thrown at a live npc {front:0.#} "
                + $"in front lands at {nx:0.#}, at a pc {pcFront:0.#} in front at {px:0.#}; the pc's move through a flying box passes {walks}";
        }

        // the field pull: Pull mobs die at once by the push skill, then (once those rest) Pull more by a skill without a push:
        // the same deaths without the boxes, the measure's baseline
        string pull = "none";
        if (mob != null && pushLevel != null && none != null)
        {
            // the kills and their first two frames (the per-death part: the body, its direct state's wrapper, the dead
            // action), then 30 frames of flight. The kills wait for the spawn's fade-in to end (FadeIn frames): its end
            // gives the model its own materials back, a one-off per npc that is not the boxes' cost and would land in the
            // window for some npcs and not others
            async System.Threading.Tasks.Task<(double Ms, long Bytes, long KillBytes)> Kill(float x, SkillLevelData lv)
            {
                int first = obj + 1;
                for (int k = 0; k < Pull; k++) npcs.Add(new NpcAddedEvent(0, Dying(++obj, mob.Id, new Vector3(x + k % 10 * 300, 0, k / 10 * 300))));
                for (int f = 0; f < FadeIn; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
                long b0 = System.GC.GetAllocatedBytesForCurrentThread();
                for (int k = 0; k < Pull; k++) npcs.Hit(first + k, NpcHitKind.Splash, -10, false, HitOwner.Pc, null, Push(lv));
                long killBytes = System.GC.GetAllocatedBytesForCurrentThread() - b0;
                for (int f = 0; f < 2; f++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                    long b1 = System.GC.GetAllocatedBytesForCurrentThread();
                    npcs.Process(1 / 60f);
                    killBytes += System.GC.GetAllocatedBytesForCurrentThread() - b1;
                }
                var (ms, bytes) = await Window(npcs, 30);
                return (ms, bytes, killBytes);
            }
            // the pull without a push first; its npcs are removed before the push pull, so both pulls run with the same npcs alive
            int baseFirst = obj + 1;
            var (baseMs, baseBytes, baseKill) = await Kill(-6000, none);
            Check(npcs.PushBodies == 0, "the pushless pull made boxes");
            for (int k = 0; k < Pull; k++) npcs.Remove(baseFirst + k, false);
            for (int f = 0; f < 300; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
            int capped0 = npcs.PushBodiesCapped;
            var (flyMs, flyBytes, flyKill) = await Kill(2000, pushLevel);
            int capped = npcs.PushBodiesCapped - capped0;
            Check(capped == Pull - NpcDeathPush.MaxBodies, $"the pull capped {capped}, not {Pull - NpcDeathPush.MaxBodies}");
            int f2 = 0;
            for (; f2 < 600 && npcs.PushBodies > 0; f2++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
            Check(npcs.PushBodies == 0, $"{npcs.PushBodies} pull boxes left after 10 s");
            pull = $"{Pull} kills: {NpcDeathPush.MaxBodies} boxes, {capped} capped, all gone after {32 + f2} frames; Process median {flyMs:0.###} ms "
                + $"{flyBytes} B/frame with the boxes flying, {baseMs:0.###} ms {baseBytes} B/frame for the same deaths "
                + $"without a push ({flyMs - baseMs:+0.###;-0.###} ms); the kills and their first 2 frames {flyKill / Pull} B per death with a push, "
                + $"{baseKill / Pull} without";
            Check(flyBytes <= baseBytes + 64, $"the flying boxes allocate {flyBytes - baseBytes} B/frame");
        }
        // the heavy bosses (Black Bean 23000101, Blue Rook 23000400): each killed by the push skill, then a second one by the
        // skill without a push; NpcLayer.Process's median ms and bytes per frame over the 30 frames after each kill
        string bosses = "";
        if (pushLevel != null && none != null)
            foreach (int bid in new[] { 23000101, 23000400 })
            {
                var br = table.Rows.FirstOrDefault(r => r.Id == bid);
                if (br == null) { bosses += $" {bid} not in the data;"; continue; }
                async System.Threading.Tasks.Task<(double Ms, long Bytes, bool Flew, int Frames)> One(SkillLevelData lv)
                {
                    npcs.Add(new NpcAddedEvent(0, Dying(++obj, bid, new Vector3(12000, 0, 8000))));
                    int id = obj, b0 = npcs.PushBodies;
                    for (int f = 0; f < FadeIn; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
                    npcs.Hit(id, NpcHitKind.Cast, -10, true, HitOwner.Pc, null, Push(lv));
                    bool flew = npcs.PushBodies > b0;
                    for (int f = 0; f < 2; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
                    var (ms, bytes) = await Window(npcs, 30);
                    int f2 = 32;
                    for (; f2 < 600 && npcs.PushBodies > b0; f2++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
                    Check(npcs.PushBodies == b0, $"boss {bid}'s box was not released after {f2} frames");
                    npcs.Remove(id, false);
                    for (int f = 0; f < 60; f++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); npcs.Process(1 / 60f); }
                    return (ms, bytes, flew, f2);
                }
                await One(none);      // the boss model's first spawn and death (its caches), not measured
                var (pm, pb, flew, pf) = await One(pushLevel);
                var (nm, nb, _, _) = await One(none);
                bool pushes = (br.PushUp != 0 || br.PushBack != 0) && br.CollisionWidth > 0 && br.CollisionDepth > 0 && br.CollisionHeight > 0;
                Check(flew == pushes, $"boss {bid} (push {br.PushUp}, {br.PushBack}) {(flew ? "was" : "was not")} thrown");
                Check(pb <= nb + 64, $"boss {bid}'s flying box allocates {pb - nb} B/frame");
                bosses += $" {bid} push ({br.PushUp}, {br.PushBack}) {(flew ? $"thrown, rested after {pf} frames" : "not thrown")}: Process median "
                    + $"{pm:0.###} ms {pb} B/frame, {nm:0.###} ms {nb} B/frame without a push ({pm - nm:+0.###;-0.###} ms);";
            }
        npcs.DropPushBodies();
        GD.Print($"npc death push: {flight}; pairs: {pairs}; pull {pull}; bosses{bosses} {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The median ms of NpcLayer.Process per frame and its mean bytes per frame over <paramref name="frames"/> physics
    /// frames (the median, as a headless run's frames carry the host's spikes).</summary>
    async System.Threading.Tasks.Task<(double Ms, long Bytes)> Window(NpcLayer npcs, int frames)
    {
        var ms = new double[frames];
        long bytes = 0;
        for (int f = 0; f < frames; f++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            long b0 = System.GC.GetAllocatedBytesForCurrentThread();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            npcs.Process(1 / 60f);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            bytes += System.GC.GetAllocatedBytesForCurrentThread() - b0;
            ms[f] = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }
        System.Array.Sort(ms);
        return (ms[frames / 2], bytes / frames);
    }
}
