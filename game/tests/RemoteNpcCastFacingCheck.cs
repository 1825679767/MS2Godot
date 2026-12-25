using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using SkillMotion = Ms2.Formats.World.SkillMotion;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_npc_cast_facing.tscn) of an npc's facing when it casts, through RemoteLayer the way a
/// field feeds it: StateSkill's entry (stateskill.cpp:446-447) faces a non-player owner at once to the cast record's
/// rotation (SetTargetYaw then vfunc_21), so an npc with a turn cap (rotationSpeed) does not turn toward it during the
/// wind-up.
/// - A cast whose rotation differs from the npc's facing draws the npc at the cast's yaw on the frame it enters 0x10.
/// - A sync block without the rotate flag that carries the cast's yaw just before the cast (the order a field sends them
///   in: NpcControl, then SkillUse) leaves no turn to the cast either.
/// - The facing holds until the npc leaves the skill state.
/// - A cast whose rotation is exactly zero (left unset by some servers) faces the npc at once to its latest sync block's yaw,
///   not to yaw 0, and holds it through the cast.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteNpcCastFacingCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Skill = 99000002;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    NpcLayer npcs;

    static bool OneShot(string n) => n.Length > 0 && !n.Contains("Idle", System.StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Walk", System.StringComparison.OrdinalIgnoreCase) && !n.StartsWith("Run", System.StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Dead", System.StringComparison.OrdinalIgnoreCase) && !n.Contains("Loop", System.StringComparison.OrdinalIgnoreCase);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1);
        npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        _ = Guarded(packs);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    void Add(int obj, int npcId) => layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = npcId }));

    void Cast(int obj, long uid, float yaw) => layer.Tracker.Events.Enqueue(new SkillUsedEvent(0,
        new SkillUse(uid, 0, obj, Skill, 1, 0, default, new System.Numerics.Vector3(1, 0, 0), new System.Numerics.Vector3(0, 0, yaw),
            1f, false, false, 0, null)));

    /// <summary>A sync block of the idle state facing <paramref name="yaw"/>, without the rotate flag.</summary>
    void Block(int obj, float yaw, ushort serial) => layer.Tracker.Events.Enqueue(new NpcMovedEvent(0,
        new NpcSync { ObjectId = obj, RotationZ = yaw, State = 1, Serial = serial, Sequence = -1, AnimSpeed = 1 }));

    /// <summary>The npc's drawn yaw in degrees, wrapped to [-180, 180).</summary>
    float Drawn(int obj) => Mathf.Wrap(Mathf.RadToDeg(npcs.Info(obj)?.yaw ?? float.NaN), -180f, 180f);

    static float Off(float a, float b) => Mathf.Abs(Mathf.Wrap(a - b, -180f, 180f));

    /// <summary>A throw fails the check: a task nobody waits for keeps it to itself, and the scene never ended.</summary>
    async System.Threading.Tasks.Task Guarded(PackSet packs)
    {
        try { await Run(packs); }
        catch (System.Exception e) { fails.Add(e.ToString()); Done("threw"); }
    }

    async System.Threading.Tasks.Task Run(PackSet packs)
    {
        var table = new NpcTable(packs);
        int obj = 0, npcId = 0; string seq = null;
        // the boss of the report first, then plain field mobs; each needs a turn cap and a one-shot sequence
        foreach (int id in new[] { 21000062, 21000001, 21000002, 21000003, 21000004, 21000005 })
        {
            if (!(table.Find(id) is { RotationSpeed: > 0 })) continue;
            Add(++obj, id);
            await Frame();
            string picked = null;
            if (npcs.SequenceId(obj, n => OneShot(n) && (picked = n) != null) >= 0 && npcs.HoldInfo(obj, out _, out _, out var v) && v != null)
            { npcId = id; seq = picked; break; }
        }
        if (npcId == 0) { Done("no candidate npc with a turn cap, a model and a one-shot sequence"); return; }
        float cap = table.Find(npcId).RotationSpeed;

        var skills = new SkillTable();
        var row = new SkillLevelRow { Level = 1 };
        row.Motions.Add(new SkillMotion { SequenceName = seq });
        skills.Put(Skill, row);
        typeof(RemoteLayer).GetField("skillMotions", Private).SetValue(layer, skills);

        // the cast alone: its rotation is the first the npc hears of the new facing
        float start = Drawn(obj);
        float yaw1 = Mathf.Wrap(start + 150f, -180f, 180f);
        float f0 = npcs.Now;
        Cast(obj, 601, yaw1);
        await Frame();
        float frame1 = npcs.Now - f0;
        Check(npcs.StateOf(obj) == 0x10, $"the cast left the npc in {npcs.StateOf(obj)}, not 0x10");
        float d1 = Drawn(obj);
        Check(Off(d1, yaw1) < 0.5f, $"the npc facing {start:0.0} drew {d1:0.0} on the cast's frame, not the cast's {yaw1:0.0}");
        float worst = 0;
        while (npcs.StateOf(obj) == 0x10 && npcs.Now - f0 < 20f)
        {
            await Frame();
            worst = Mathf.Max(worst, Off(Drawn(obj), yaw1));
        }
        Check(worst < 0.5f, $"the npc strayed {worst:0.0} from the cast's yaw during the cast");

        // the field's order: a sync block without the rotate flag carrying the new yaw, then the cast of the same yaw
        float before = Drawn(obj);
        float yaw2 = Mathf.Wrap(before - 160f, -180f, 180f);
        f0 = npcs.Now;
        Block(obj, yaw2, 7);
        Cast(obj, 602, yaw2);
        await Frame();
        float frame2 = npcs.Now - f0;
        Check(npcs.StateOf(obj) == 0x10, $"the second cast left the npc in {npcs.StateOf(obj)}, not 0x10");
        float d2 = Drawn(obj);
        Check(Off(d2, yaw2) < 0.5f, $"the npc facing {before:0.0} drew {d2:0.0} on the frame of a block and cast at {yaw2:0.0}");
        while (npcs.StateOf(obj) == 0x10 && npcs.Now - f0 < 20f) await Frame();

        // a zero cast rotation: the facing is the latest block's, far from yaw 0
        float before3 = Drawn(obj);
        float yaw3 = Off(before3, 120f) > Off(before3, -120f) ? 120f : -120f;
        f0 = npcs.Now;
        Block(obj, yaw3, 8);
        Cast(obj, 603, 0f);
        await Frame();
        Check(npcs.StateOf(obj) == 0x10, $"the zero cast left the npc in {npcs.StateOf(obj)}, not 0x10");
        float d3 = Drawn(obj);
        Check(Off(d3, yaw3) < 0.5f, $"the npc facing {before3:0.0} drew {d3:0.0} on the frame of a block at {yaw3:0.0} and a cast of rotation 0");
        worst = 0;
        while (npcs.StateOf(obj) == 0x10 && npcs.Now - f0 < 20f)
        {
            await Frame();
            worst = Mathf.Max(worst, Off(Drawn(obj), yaw3));
        }
        Check(worst < 0.5f, $"the npc strayed {worst:0.0} from the block's yaw during a cast of rotation 0");
        Done($"npc {npcId} {seq}, turn cap {cap:0}/s, cast frames {frame1:0.000} s and {frame2:0.000} s, drawn {d1:0.0} for {yaw1:0.0}, {d2:0.0} for {yaw2:0.0}, {d3:0.0} for a zero cast after {yaw3:0.0}");
    }

    void Done(string head)
    {
        GD.Print($"remote npc cast facing: {head}");
        GD.Print(fails.Count == 0 ? "remote npc cast facing: ok" : "remote npc cast facing: FAIL");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
