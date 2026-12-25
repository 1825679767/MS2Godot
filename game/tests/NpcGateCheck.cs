using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_gate.tscn) of live npcs (NpcLayer) under the off-screen animation gate
/// (world/OffscreenAnimation.AddLive): five of one mob model, all added on the same frame and run by NpcLayer's frame,
/// a camera looking down at the first (the twin, always in view). The others stand out of view.
/// <list type="bullet">
/// <item>Out of view, on its looping idle past the cross-fade, a mob's player stops.</item>
/// <item>A dead mob, and a mob with a node hung on its skeleton (an effect on a bone), keep running out of view.</item>
/// <item>A mob with an effect part on a bone's shared node (EffectAttach's) runs out of view while the part is there; once
/// the part is gone the empty node stays (it is shared and kept) and the mob stops again. The node taken again is placed at
/// the pose the mob shows now.</item>
/// <item>A one-shot played on a stopped mob and on its twin on the same frame: the mob runs while it plays and until the
/// idle it queued has started, and has its twin's pose at every frame of it; then it stops again.</item>
/// <item>An effect's one-time read of a stopped mob's bone frames (EffectAttach.FrameOf) pays the time it owes: every bone's
/// frame, in the mob's own space, is its twin's.</item>
/// <item>A read of a stopped mob's sequence (NpcLayer.CurrentAnimation) pays the time it owes: its pose is its twin's.</item>
/// <item>When the camera turns to take in all of them, the stopped mob runs again from its twin's pose.</item>
/// </list>
/// With the engine's poses on (Settings.NativeNpcPoses) a body draws its pose from the clock, so its player stops on
/// its idle in view too, and its skeleton is posed only when read: the poses compared are the engine's at the clock, after both
/// players paid what they owe.
/// Steps are timed on NpcLayer's clock, so the check holds at any frame rate. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcGateCheck : Node3D
{
    const int Twin = 1, Subject = 2, DeadOne = 3, Hung = 4, Spare = 5, Released = 6, FirstDead = 7;
    readonly List<string> fails = new();
    NpcLayer npcs;
    OffscreenAnimation gate;
    Camera3D cam;
    string attack, oneShotName;
    // the released mob's effect parts, one on each bone's shared node (EffectAttach's), and where each node was at the release
    readonly List<(string Bone, Node3D Part, EffectBoneNode3D Node, Vector3 At)> released = new();
    int phase, frame, poseFrames, deadClears = -1;
    ulong firstDeadFrame;   // the frame the first dead one died on (the second dies a frame later), 0 once done
    bool baked;
    float phaseAt;
    FieldAudio audio;
    int voice;
    ulong voiceFrame;
    bool voiceSeen;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); npcs = null; }
        if (npcs == null) Finish();
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        cam = new Camera3D { Fov = 60, Far = 20000, Position = new Vector3(0, 1000, 0), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0) };
        AddChild(cam);
        cam.MakeCurrent();
        gate = new OffscreenAnimation();
        // every npc picks its death sequence at its spawn from the row's list at random (CNpc init, GetRandomDefaultAction); the
        // check needs the first dead mob and the second to play the same clip, so every pick is the list's first
        var layer = new NpcLayer(packs, builder, table, this) { GateOf = () => gate, Rand = new FirstPick() };
        AddChild(gate);
        audio = new FieldAudio();
        AddChild(audio);
        if (!audio.Open(Settings.DataDir, packs)) { fails.Add("no sound bank"); return; }
        // the first hostile mob with a model, an idle and a one-shot attack (a second add of an object id replaces the first)
        foreach (var row in table.Rows.Where(r => r.Id >= 21000000 && r.Id < 21100000 && r.Friendly == 0).OrderBy(r => r.Id).Take(40))
        {
            layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Twin, NpcId = row.Id }));
            string found = null;
            layer.SequenceId(Twin, n => { if (found == null && n.StartsWith("Attack_", StringComparison.OrdinalIgnoreCase)) found = n; return found != null; });
            if (found == null || layer.SequenceId(Twin, n => string.Equals(n, "Idle_A", StringComparison.OrdinalIgnoreCase)) < 0 || Player(layer, Twin) == null || Skeleton(layer, Twin) == null || layer.CurrentAnimation(Twin) == null) continue;
            for (int id = Subject; id <= FirstDead; id++) layer.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = id, NpcId = row.Id }));
            attack = found;
            baked = BakedPlayer.Of(Skeleton(layer, Twin)) != null;
            if (baked != NativePoses.On) fails.Add($"the engine's poses are {(NativePoses.On ? "on" : "off")}, the npc is {(baked ? "" : "not ")}posed by it");
            GD.Print($"npc gate check: npc {row.Id} ({layer.ModelOf(Twin)?.Kfm}), one-shot {attack}{(baked ? ", posed by the engine" : "")}");
            break;
        }
        if (attack == null) { fails.Add("no mob with an idle and an attack"); return; }
        GetNode<Node3D>($"Npc{Subject}").Position = new Vector3(3000, 0, 0);
        GetNode<Node3D>($"Npc{DeadOne}").Position = new Vector3(-3000, 0, 0);
        GetNode<Node3D>($"Npc{Hung}").Position = new Vector3(0, 0, 3000);
        GetNode<Node3D>($"Npc{Spare}").Position = new Vector3(0, 0, -3000);
        GetNode<Node3D>($"Npc{Released}").Position = new Vector3(3000, 0, 3000);
        GetNode<Node3D>($"Npc{FirstDead}").Position = new Vector3(-3000, 0, 3000);
        for (int id = Twin; id <= Released; id++)
            if (!gate.Has(Player(layer, id))) fails.Add($"live npc {id} is not registered");
        npcs = layer;
        AddChild(new BeforePlayers { Run = Session });
        // the checks: after the players and after the gate's pass (the same last priority, a later child)
        AddChild(new BeforePlayers { Run = Check, ProcessPriority = int.MaxValue });
    }

    static AnimationPlayer Player(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();

    static Skeleton3D Skeleton(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();

    /// <summary>The session's part of each frame, before the players run (a live packet's handling, then NpcLayer's frame).</summary>
    void Session(double delta)
    {
        if (npcs == null) return;
        float t = npcs.Now;
        if (firstDeadFrame != 0 && Engine.GetProcessFrames() > firstDeadFrame)
        {
            // a frame after the first dead one's death, so the clear its own first play of the clip made has gone by
            firstDeadFrame = 0;
            deadClears = 0;
            var firstPlayer = Player(npcs, FirstDead);
            // the clip's own end clears the player's caches (it stops): only a clear while it still runs is the second death's
            firstPlayer.CachesCleared += () =>
            {
                if (firstPlayer.IsPlaying() && firstPlayer.CurrentAnimationPosition < firstPlayer.GetAnimation(firstPlayer.CurrentAnimation).Length - 0.1) deadClears++;
            };
            npcs.Die(Spare, true);
            // the count tells something only while both play the same clip and the first one's still runs
            if (firstPlayer.CurrentAnimation != Player(npcs, Spare).CurrentAnimation || !firstPlayer.IsPlaying())
                fails.Add($"the second death plays {Player(npcs, Spare).CurrentAnimation}, the first dead one {firstPlayer.CurrentAnimation} (playing {firstPlayer.IsPlaying()})");
        }
        switch (phase)
        {
            case 0 when t >= 0.05f:
                npcs.Die(DeadOne, true);
                var sk = Skeleton(npcs, Hung);
                sk.AddChild(new BoneAttachment3D { BoneName = sk.GetBoneName(0) });
                // an effect part on every bone's shared node (EffectAttach.BoneNode, here through a sound's parent node): which bone
                // moves on the idle is not known beforehand, and one that does not move would not tell a node left where it was
                var rsk = Skeleton(npcs, Released);
                for (int b = 0; b < rsk.GetBoneCount(); b++)
                {
                    string bone = rsk.GetBoneName(b);
                    var part = new Node3D { Name = "part" };
                    if (EffectAttach.SoundParent(npcs.RootOf(Released), bone) is EffectBoneNode3D node) { node.AddChild(part); released.Add((bone, part, node, default)); }
                    else part.Free();
                }
                if (released.Count == 0) fails.Add("no effect part is on a bone node of EffectAttach's");
                phase = 1; phaseAt = t;
                break;
            case 9 when Engine.GetProcessFrames() > voiceFrame && !voiceSeen:
                // the frame after the voice started, where NpcLayer's own frame decides whether the skeleton is posed (it runs
                // before FieldAudio's pass, which holds a followed node): the bone node is not idle
                voiceSeen = true;
                if (released[0].Node.Idle(Engine.GetProcessFrames())) fails.Add("the empty bone node a voice follows is idle on the frame after it started: NpcLayer skips posing its skeleton");
                break;
            case 2 when t >= phaseAt + 0.5f:
                // the one-shot on the stopped mob and its twin on the same frame
                Expect(Subject, true, "out of view on its idle, before the one-shot");
                Expect(Released, true, "its effect part gone, the empty bone node left, out of view");
                Retaken();
                oneShotName = npcs.PlaySequence(Subject, attack);
                string twin = npcs.PlaySequence(Twin, attack);
                if (oneShotName == null || oneShotName != twin) fails.Add($"the one-shot {attack} did not play ({oneShotName}, {twin})");
                // a second death of the same model plays the clip the first dead one holds: its player's caches stay. The first one
                // dies now and the count stops where its own clip ends (a player that stops clears its caches)
                npcs.Die(FirstDead, true);
                firstDeadFrame = Engine.GetProcessFrames();
                phase = 3; phaseAt = t;
                break;
            case 4 when t >= phaseAt + 0.5f:
                // an effect placed at the stopped mob's bones reads the pose it would show now
                Expect(Subject, true, "stopped again before the effect's read");
                if (deadClears != 0) fails.Add($"a second death cleared the first dead one's caches {deadClears} times");
                BoneFrames();
                Same("the stopped mob after an effect's read");
                phase = 5; phaseAt = t;
                break;
            case 5 when t >= phaseAt + 0.5f:
                // a read pays what it owes
                Expect(Subject, true, "stopped again before the read");
                string cur = npcs.CurrentAnimation(Subject);
                if (cur != Player(npcs, Twin).CurrentAnimation) fails.Add($"the read gives {cur}, the twin plays {Player(npcs, Twin).CurrentAnimation}");
                Same("the stopped mob after a read");
                phase = 8; phaseAt = t;
                break;
        }
        npcs.Process((float)delta);
    }

    /// <summary>The frame's checks, once the players have run and the gate has stopped or started them.</summary>
    void Check(double delta)
    {
        if (npcs == null) return;
        frame++;
        float t = npcs.Now;
        if (frame > 20000 || t > 30f) { fails.Add($"timed out in phase {phase}"); Finish(); return; }
        switch (phase)
        {
            case 1 when t >= phaseAt + 1.0f:
                Expect(Subject, true, "out of view on its looping idle");
                Expect(Spare, true, "a second one out of view on its looping idle");
                Expect(Twin, baked, baked ? "in view, baked (its pose comes from the clock)" : "in view");
                if (!Player(npcs, Twin).IsPlaying() || Player(npcs, Twin).GetAnimation(Player(npcs, Twin).CurrentAnimation)?.LoopMode != Animation.LoopModeEnum.Linear)
                    fails.Add($"the twin is not on a looping idle ({Player(npcs, Twin).CurrentAnimation})");
                Expect(DeadOne, false, "dead, out of view");
                Expect(Hung, false, "a node on its skeleton, out of view");
                Expect(Released, false, "an effect part on a bone, out of view");
                // the effect ends: its parts leave the shared nodes, the nodes stay (each where it is now)
                for (int k = 0; k < released.Count; k++)
                {
                    var r = released[k];
                    released[k] = (r.Bone, null, r.Node, r.Node.GlobalPosition);
                    r.Part.Free();
                }
                phase = 2; phaseAt = t;
                break;
            case 3:
                // while the one-shot plays and its idle starts, the mob runs and has its twin's pose
                if (gate.IsPaused(Player(npcs, Subject)))
                {
                    var p = Player(npcs, Subject);
                    if (t < phaseAt + p.GetAnimation(oneShotName).Length) fails.Add($"stopped {t - phaseAt:0.000} s into the one-shot");
                    else { phase = 4; phaseAt = t; }
                    break;
                }
                Same("the one-shot");
                poseFrames++;
                break;
            case 8:
            {
                // a sound that starts following the stopped mob's empty bone node, on a frame after FieldAudio's own pass (this
                // runs after every node's): the node is held from the start, so the next frame's pass finds the mob running
                Expect(Released, true, "stopped before the voice starts");
                var root = npcs.RootOf(Released);
                var bone = EffectAttach.SoundParent(root, released[0].Bone) as EffectBoneNode3D;
                voice = bone == null ? 0 : audio.PlayEventVoice(DropEffects.SoundGroup + "/09200002", bone.GlobalPosition, 0, 1, bone);
                if (voice == 0) { fails.Add("no voice follows the empty bone node"); phase = 6; break; }
                voiceFrame = Engine.GetProcessFrames();
                phase = 9;
                break;
            }
            case 9 when Engine.GetProcessFrames() > voiceFrame:
                Expect(Released, false, "a voice follows its empty bone node, the frame after it started");
                phase = 10;
                break;
            case 10 when Engine.GetProcessFrames() >= voiceFrame + 3:
                Expect(Released, false, "a voice follows its empty bone node, while it plays");
                audio.StopEffectSound(voice, false);
                voiceFrame = Engine.GetProcessFrames();
                phase = 11;
                break;
            case 11 when Engine.GetProcessFrames() >= voiceFrame + 4:
                Expect(Released, true, "the voice stopped: the mob stops again");
                phase = 6;
                break;
            case 6:
                // the camera takes in all of them: the stopped one runs again, from its twin's pose
                cam.Position = new Vector3(0, 8000, 0);
                phase = 7;
                break;
            case 7:
                Expect(Subject, baked, "in view after the turn");
                Same("the mob back in view");
                GD.Print($"npc gate check: {poseFrames} one-shot frames compared, back in view at {t:0.000} s");
                Finish();
                break;
        }
    }

    /// <summary>The released mob's bone nodes taken again by a new effect are at the pose the mob shows now (its stopped player
    /// pays what it owes first), though nothing posed the skeleton for them while they were empty. Each node is read at once
    /// (as a caller reads it), before anything poses the skeleton; the check must see a node that was left behind, so a bone
    /// that moved since the release is required.</summary>
    void Retaken()
    {
        var root = npcs.RootOf(Released);
        var sk = Skeleton(npcs, Released);
        var got = new Vector3[released.Count];
        for (int k = 0; k < released.Count; k++)
        {
            var node = EffectAttach.SoundParent(root, released[k].Bone);
            if (node != released[k].Node) { fails.Add($"the bone node of {released[k].Bone} is not the one kept"); return; }
            got[k] = node.GlobalPosition;
        }
        OffscreenAnimation.SettleSkeleton(sk);
        float worst = 0, moved = 0;
        string at = null;
        for (int k = 0; k < released.Count; k++)
        {
            var want = sk.GlobalTransform * sk.GetBoneGlobalPose(sk.FindBone(released[k].Bone));
            float d = got[k].DistanceTo(want.Origin);
            if (d > worst) { worst = d; at = released[k].Bone; }
            moved = Math.Max(moved, released[k].At.DistanceTo(want.Origin));
        }
        GD.Print($"npc gate check: {released.Count} empty bone nodes taken again: worst {worst:G3} from the pose (bone {at}), a bone moved {moved:G3} since the release");
        if (moved < 0.05f) fails.Add($"no bone moved since the release ({moved}): the check cannot tell a node left where it was");
        if (worst > 0.01f) fails.Add($"the bone node of {at} taken again is {worst} from the pose drawn now");
    }

    /// <summary>Each bone's frame as an effect reads it (EffectAttach.FrameOf) on the subject, the first read of a stopped one,
    /// and on its twin, each in its own root's space.</summary>
    void BoneFrames()
    {
        var a = npcs.RootOf(Subject); var b = npcs.RootOf(Twin);
        var sk = Skeleton(npcs, Twin);
        float worst = 0;
        string at = null;
        for (int i = 0; i < sk.GetBoneCount(); i++)
        {
            string bone = sk.GetBoneName(i);
            if (EffectAttach.FrameOf(a, bone) is not { } x || EffectAttach.FrameOf(b, bone) is not { } y) { fails.Add($"no frame for {bone}"); return; }
            float d = ((a.GlobalTransform.AffineInverse() * x).Origin - (b.GlobalTransform.AffineInverse() * y).Origin).Length();
            if (d > worst) { worst = d; at = bone; }
        }
        if (worst > 1e-2f) fails.Add($"an effect's read of the stopped mob: bone {at} is {worst} from its twin's at {npcs.Now:0.000} s");
    }

    void Expect(int id, bool paused, string what)
    {
        var p = Player(npcs, id);
        if (p == null) { fails.Add($"{what}: no player"); return; }
        if (gate.IsPaused(p) != paused || (p.ProcessMode == ProcessModeEnum.Disabled) != paused)
            fails.Add($"{what}: {(paused ? "runs" : "stopped")} at {npcs.Now:0.000} s, should be {(paused ? "stopped" : "running")}");
    }

    /// <summary>The subject's sequence, play position and bone poses are its twin's.</summary>
    void Same(string what)
    {
        var p = Player(npcs, Subject); var q = Player(npcs, Twin);
        if (baked) { gate.Settle(p); gate.Settle(q); }   // both may stop in view: each pays what it owes, as a read would
        if (p.CurrentAnimation != q.CurrentAnimation) { fails.Add($"{what}: plays {p.CurrentAnimation}, its twin {q.CurrentAnimation}"); return; }
        double dp = Math.Abs(p.CurrentAnimationPosition - q.CurrentAnimationPosition);
        if (dp > 1e-4) fails.Add($"{what}: play position {p.CurrentAnimationPosition:0.00000}, its twin {q.CurrentAnimationPosition:0.00000}");
        var a = Skeleton(npcs, Subject); var b = Skeleton(npcs, Twin);
        BakedPlayer ba = baked ? BakedPlayer.Of(a) : null, bb = baked ? BakedPlayer.Of(b) : null;
        float worst = 0;
        for (int i = 0; i < a.GetBoneCount(); i++)
        {
            var x = baked ? ba.BoneGlobal(i, AnimClock.Now) : a.GetBonePose(i); var y = baked ? bb.BoneGlobal(i, AnimClock.Now) : b.GetBonePose(i);
            worst = Math.Max(worst, (x.Origin - y.Origin).Length());
            worst = Math.Max(worst, (x.Basis.X - y.Basis.X).Length() + (x.Basis.Y - y.Basis.Y).Length() + (x.Basis.Z - y.Basis.Z).Length());
        }
        if (worst > 1e-3f) fails.Add($"{what}: a bone pose differs from its twin's by {worst} at {npcs.Now:0.000} s");
    }

    void Finish()
    {
        GD.Print($"npc gate check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        npcs = null;
    }

    /// <summary>A random source that picks the first entry of every list (Next(n) is 0).</summary>
    sealed class FirstPick : Random
    {
        public override int Next(int maxValue) => 0;
    }

    /// <summary>Runs <see cref="Run"/> with the frame's delta each frame, before the players (process priority -1) unless
    /// given another priority.</summary>
    sealed partial class BeforePlayers : Node
    {
        public Action<double> Run;
        public BeforePlayers() { ProcessPriority = -1; }
        public override void _Process(double delta) => Run?.Invoke(delta);
    }
}
