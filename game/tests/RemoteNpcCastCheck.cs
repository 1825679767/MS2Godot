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
/// Headless check (res://tests/remote_npc_cast.tscn) of an npc's cast play through RemoteLayer, the way a field feeds it
/// (StateSkill::FUN_1417f0940, stateskill.cpp:2206-2251):
/// - the speed is CalcNpcAsiR of the npc's attack speed (stat 0xd, from the add's current row and a later Stat packet) and the
///   motion's sequenceSpeed, at least 0.1; a motion of move type 3 plays at its sequence speed as is;
/// - the same sequence cast again plays from its start (bNoBlend) rather than going on, but the same cast (uid and motion)
///   repeated is already recorded (FUN_141673ce0) and plays nothing;
/// - the level's last motion goes to idle at its end, unless it clears doesPlayIdleOnSkillEnd: then the state holds to the
///   5 s check (FUN_1417ee120, stateskill.cpp:2951-2958, :2990);
/// - a motion's loopCount on a sequence without the loop keys holds the sequence's end (EndOfSequence :1056-1060) until the
///   next cast.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteNpcCastCheck : Node3D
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

    void Add(int obj, int npcId, int attackSpeed)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId };
        for (int r = 0; r < 3; r++) n.Stats[r] = (1000, attackSpeed);
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
    }

    void Cast(int obj, long uid, byte motion) => layer.Tracker.Events.Enqueue(new SkillUsedEvent(0,
        new SkillUse(uid, 0, obj, Skill, 1, motion, default, new System.Numerics.Vector3(1, 0, 0), default, 1f, false, false, 0, null)));

    float Position(int obj) => npcs.HoldInfo(obj, out _, out _, out var v) && v?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is { } p
        ? (float)p.CurrentAnimationPosition : -1f;

    string Playing(int obj) => npcs.HoldInfo(obj, out _, out _, out var v) && v?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is { } p
        ? p.CurrentAnimation : null;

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
        foreach (int id in new[] { 21000001, 21000002, 21000003, 21000004, 21000005, 11000001, 11000002, 11000003 })
        {
            if (table.Find(id) == null) continue;
            Add(++obj, id, 150);
            await Frame();
            string picked = null;
            if (npcs.SequenceId(obj, n => OneShot(n) && (picked = n) != null) >= 0) { npcId = id; seq = picked; break; }
        }
        if (npcId == 0) { Done("no candidate npc with a one-shot sequence"); return; }

        // the skill: motions of the npc's sequence at sequence speeds 1.2, 0.8, 1.2 with move type 3, and 1.2 again
        var skills = new SkillTable();
        var row = new SkillLevelRow { Level = 1 };
        row.Motions.Add(new SkillMotion { SequenceName = seq, SequenceSpeed = 1.2f });
        row.Motions.Add(new SkillMotion { SequenceName = seq, SequenceSpeed = 0.8f });
        row.Motions.Add(new SkillMotion { SequenceName = seq, SequenceSpeed = 1.2f, MoveType = 3 });
        row.Motions.Add(new SkillMotion { SequenceName = seq, SequenceSpeed = 0.5f });
        row.Motions.Add(new SkillMotion { SequenceName = seq, DoesPlayIdleOnSkillEnd = false });
        row.Motions.Add(new SkillMotion { SequenceName = seq });
        skills.Put(Skill, row);
        typeof(RemoteLayer).GetField("skillMotions", Private).SetValue(layer, skills);

        // attack speed 150 from the add, sequence speed 1.2: max(150/100 * 1.2, 0.1)
        Cast(obj, 601, 0);
        await Frame();
        float s = npcs.AnimSpeed(obj);
        Check(s == AttackSpeedRate.Npc(150, 1.2f) && Mathf.Abs(s - 1.8f) < 1e-4f, $"attack speed 150, sequence speed 1.2 played at {s}, not 1.8");

        // the same sequence again a while later: from its start
        // (the sequence's own position is waited for: its pose starts a load frame after the cast, in which the layer clock has
        // already run on, so a wait on the clock alone left the position at 0.28-0.31 s of the 0.333 s clip, at the check's edge;
        // and a point well inside the clip, 0.15 s: a frame of 40 ms plays 0.07 s of it at the sequence speed 1.8, and the wait
        // for 0.3 s stepped over the clip's end, to its queued Idle_A, on a frame that long)
        // (and taken on the cast's own clip: once the one-shot ends, Play's queued Idle_A runs, and a sample of the idle would let
        // the cast below start from 0 whatever the same-sequence rule does)
        string castClip = Playing(obj);
        float t0 = npcs.Now;
        while (Position(obj) <= 0.15f && Playing(obj) == castClip && npcs.Now - t0 < 3f) await Frame();
        float before = Position(obj);
        string beforeClip = Playing(obj);
        // a Stat packet's attack speed 250, sequence speed 0.8
        layer.Tracker.Events.Enqueue(new NpcAttackSpeedEvent(0, obj, 250));
        Cast(obj, 602, 1);
        await Frame();
        s = npcs.AnimSpeed(obj);
        float after = Position(obj);
        Check(Mathf.Abs(s - 2f) < 1e-4f, $"attack speed 250, sequence speed 0.8 played at {s}, not 2");
        Check(!string.IsNullOrEmpty(castClip) && beforeClip == castClip, $"the sample before the second cast was taken on {beforeClip}, not the cast's clip {castClip}");
        Check(before > 0.15f && after >= 0 && after < before - 0.05f, $"the same sequence cast again went on at {after:0.000} s (was {before:0.000} s), not from its start");

        // the same cast (uid and motion) once more: already recorded, so no state entry and no play; the sequence goes on
        // (the sequence's own position is waited for, as above: the clip is 0.333 s long and a wait on the layer clock plus a slow
        // frame ran it past its end into the queued Idle_A, whose position is 0)
        float d0 = npcs.Now;
        while (Position(obj) <= 0.05f && Playing(obj) == castClip && npcs.Now - d0 < 3f) await Frame();
        float dupBefore = Position(obj);
        string dupBeforeClip = Playing(obj);
        Cast(obj, 602, 1);
        await Frame();
        float dupAfter = Position(obj);
        string dupAfterClip = Playing(obj);
        Check(dupBeforeClip == castClip && dupAfterClip == castClip, $"the repeated cast was sampled on {dupBeforeClip} then {dupAfterClip}, not on the cast's clip {castClip}");
        Check(dupBefore > 0.05f && dupAfter >= dupBefore - 1e-3f, $"the same cast repeated took the sequence from {dupBefore:0.000} s back to {dupAfter:0.000} s");

        // move type 3: the sequence speed as is
        Cast(obj, 603, 2);
        await Frame();
        s = npcs.AnimSpeed(obj);
        Check(Mathf.Abs(s - 1.2f) < 1e-4f, $"a move type 3 motion at attack speed 250 played at {s}, not its sequence speed 1.2");

        // attack speed 5: the floor 0.1
        layer.Tracker.Events.Enqueue(new NpcAttackSpeedEvent(0, obj, 5));
        Cast(obj, 604, 3);
        await Frame();
        s = npcs.AnimSpeed(obj);
        Check(Mathf.Abs(s - 0.1f) < 1e-4f, $"attack speed 5, sequence speed 0.5 played at {s}, not the floor 0.1");

        // the level's last motion: idle at its end, or with doesPlayIdleOnSkillEnd cleared held to the 5 s check
        layer.Tracker.Events.Enqueue(new NpcAttackSpeedEvent(0, obj, 100));
        Cast(obj, 605, 5);
        await Frame();
        float idleHeld = await Held(obj);
        // the same motion with the flag cleared: a cast of its own, so the table's last-motion test reads it
        row.Motions.RemoveAt(5);
        Cast(obj, 606, 4);
        await Frame();
        float keptHeld = await Held(obj);
        Check(idleHeld >= 0 && keptHeld >= 0 && Mathf.Abs(keptHeld - idleHeld - 5f) < 0.2f,
            $"the last motion held {idleHeld:0.00} s with doesPlayIdleOnSkillEnd and {keptHeld:0.00} s without: not 5 s apart");

        // a last motion with a loopCount on a sequence without the loop keys: its repeats are never used, so the sequence's end
        // is held and the state stays until another state's entry; the next cast takes over
        row.Motions.Add(new SkillMotion { SequenceName = seq, LoopCount = 2 });
        Cast(obj, 607, 5);
        await Frame();
        float r0 = npcs.Now;
        while (npcs.Now - r0 < 2f && npcs.StateOf(obj) == 0x10) await Frame();
        Check(npcs.StateOf(obj) == 0x10, $"a looping motion without loop keys left the skill state after {npcs.Now - r0:0.00} s");
        row.Motions[5] = new SkillMotion { SequenceName = seq };
        Cast(obj, 608, 5);
        await Frame();
        float nextHeld = await Held(obj);
        Check(nextHeld >= 0 && Mathf.Abs(nextHeld - idleHeld) < 0.2f, $"the next cast after the held loop held {nextHeld:0.00} s, not {idleHeld:0.00} s");

        // a body whose loop keys are only in the kfm's companion xml (21000021 Attack_01_B: loopstart 0.02, loopend 0.38, in
        // both data sets): a loopCount 2 motion plays its two repeats and ends, 2 x 0.36 s after the same motion without them
        float loopExtra = -1f;
        const int LoopNpc = 21000021;
        if (table.Find(LoopNpc) == null) Check(false, $"npc {LoopNpc} is not in the table");
        else
        {
            int lobj = ++obj;
            Add(lobj, LoopNpc, 100);
            await Frame();
            Check(npcs.SequenceId(lobj, "Attack_01_B") >= 0, $"npc {LoopNpc} has no Attack_01_B sequence");
            row.Motions.Clear();
            row.Motions.Add(new SkillMotion { SequenceName = "Attack_01_B" });
            Cast(lobj, 611, 0);
            await Frame();
            float plain = await Held(lobj);
            row.Motions[0] = new SkillMotion { SequenceName = "Attack_01_B", LoopCount = 2 };
            Cast(lobj, 612, 0);
            await Frame();
            float looped = await Held(lobj);
            loopExtra = plain >= 0 && looped >= 0 ? looped - plain : -1f;
            Check(plain >= 0 && looped >= 0 && Mathf.Abs(loopExtra - 0.72f) < 0.2f,
                $"npc {LoopNpc} Attack_01_B held {plain:0.00} s plain and {looped:0.00} s with loopCount 2: not 0.72 s more");
        }

        Done($"npc {npcId} {seq}, same-sequence position {before:0.000} -> {after:0.000} s, last motion held {idleHeld:0.00} s, without idle on end {keptHeld:0.00} s, after a held loop {nextHeld:0.00} s, companion-xml loop {loopExtra:0.00} s more");
    }

    /// <summary>How long the npc stays in the skill state (0x10) from now; -1 when not in it or over 20 s.</summary>
    async System.Threading.Tasks.Task<float> Held(int obj)
    {
        if (npcs.StateOf(obj) != 0x10) return -1f;
        float t0 = npcs.Now;
        while (npcs.StateOf(obj) == 0x10)
        {
            if (npcs.Now - t0 > 20f) return -1f;
            await Frame();
        }
        return npcs.Now - t0;
    }

    void Done(string head)
    {
        GD.Print($"remote npc cast: {head}");
        GD.Print(fails.Count == 0 ? "remote npc cast: ok" : "remote npc cast: FAIL");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
