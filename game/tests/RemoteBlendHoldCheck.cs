using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_blend_hold.tscn, game data) of the BLEND transition's held destination on the other PCs
/// shown through RemoteLayer, as the own player's PlaySequence holds it: NiControllerSequence::StartBlend
/// (NiControllerSequence.cpp:1096-1117) activates the destination as TRANSDEST, on its first frame (m_bHoldDestFrame) while the
/// source eases out, and it starts from that frame when the blend ends (NiControllerSequence.cpp:389-406).
/// - Idle to run at rate 1: the run stays at position 0 with play speed 0 through the blend's duration, then plays from 0.
/// - Run to walk at rate 0.5: the hold lasts the duration too: the rate is the sequence's frequency, while the blend runs on
///   the actor manager's unscaled time (NiControllerSequence.cpp:339-406, 747; NiActorManager.cpp:710-724).
/// - A hold the PC's StopAnimation (PCBase::FUN_14166e0a0) stops in the middle stays stopped after the duration.
/// - The baked route: a baked player's blend into a held destination at rate 0.5 fades over the blend's duration (not a cut,
///   not twice it) with the destination held and the source playing on, and plays on when the hold ends.
/// - The per-frame hold step allocates nothing.
/// The timed steps run at <see cref="TimeScale"/> (the frame delta and the AnimationPlayer both scale), so a 0.1 s hold spans
/// several frames at a loaded box's frame rate; <see cref="Done"/> puts the time scale back.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteBlendHoldCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Id = 5, SettleFrames = 10;
    const double TimeScale = 0.25;
    const double TimeoutSeconds = 240;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    ulong started;
    int frame, phase, bakedFor, idleAt;
    double elapsed, duration, rate;
    string toKey;
    int heldFrames, playedFrames;
    long tickBytes = -1;

    public override void _Ready()
    {
        Settings.BakedRemoteAnimation = true;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        layer = new RemoteLayer(field, builder, 1) { ItemExists = _ => true };
        var (items, _) = Look.StarterLook.Build(packs, 1, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
        var u = new FieldAddUser { ObjectId = Id, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1, Job = 10 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        u.Equips.AddRange(items);
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        started = Time.GetTicksMsec();
    }

    /// <summary>Plays action <paramref name="to"/> from the playing one at <paramref name="r"/>; false (a fail added) when
    /// the KFM's transition between them is no BLEND with a length.</summary>
    bool Start(RemotePc pc, ActionAnims.Act to, double r)
    {
        string from = pc.Anim.CurrentAnimation;
        toKey = pc.Anims.Name(to);
        var tr = pc.Anims.Transition(from, toKey) ?? pc.Anims.DefaultTransition;
        if (tr == null || tr.Type != KfmFile.TransitionType.Blend || tr.Duration <= 0)
        {
            fails.Add($"{from} to {toKey}: transition {tr?.Type} {tr?.Duration}, not a BLEND with a length");
            return false;
        }
        duration = tr.Duration; rate = r; elapsed = 0; heldFrames = 0; playedFrames = 0;
        pc.PlayAction((int)to, (float)r, false);
        return true;
    }

    /// <summary>A frame of a hold started by <see cref="Start"/>: held (position 0, speed 0) well inside the blend's
    /// duration (real time at any rate), playing from 0 well after it. True once it played for a few frames.</summary>
    bool Follow(RemotePc pc, string what, double delta)
    {
        double last = elapsed;
        elapsed += delta;
        double hold = duration;
        var a = pc.Anim;
        if (a.CurrentAnimation != toKey) { fails.Add($"{what}: {a.CurrentAnimation} playing, not {toKey} (state {pc.States.Cur:x} sub {pc.States.Sub:x}, {elapsed:0.###} s)"); return true; }
        if (elapsed < hold - 2 * delta)
        {
            heldFrames++;
            Check(a.CurrentAnimationPosition == 0 && a.GetPlayingSpeed() == 0,
                $"{what}: at {last:0.###} s of the {hold:0.###} s hold the destination is at {a.CurrentAnimationPosition:0.###} s, speed {a.GetPlayingSpeed():0.##}");
            return false;
        }
        if (elapsed < hold + 3 * delta) return false;
        playedFrames++;
        Check(a.CurrentAnimationPosition > 0 && System.Math.Abs(a.GetPlayingSpeed() - rate) < 1e-4,
            $"{what}: at {last:0.###} s, after the {hold:0.###} s hold, the destination is at {a.CurrentAnimationPosition:0.###} s, speed {a.GetPlayingSpeed():0.##}");
        if (playedFrames < 3) return false;
        Check(heldFrames > 0, $"{what}: no frame inside the {hold:0.###} s hold");
        GD.Print($"remote blend hold: {what}: {heldFrames} frames held over {hold:0.###} s, then at {a.CurrentAnimationPosition:0.###} s");
        return true;
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        frame++;
        if ((Time.GetTicksMsec() - started) / 1000.0 > TimeoutSeconds) { fails.Add($"timed out in step {phase}"); Done(); return; }
        var pc = layer.PcOf(Id);
        if (pc == null || frame < 30) return;
        switch (phase)
        {
            case 0:
                // after the spawn state (0x11) and any landing went back to the idle (sub 1)
                if (Time.GetTicksMsec() - started < 1500 || pc.States.Cur != RemotePcStates.StateIdle) return;
                if (typeof(RemotePc).GetField("blendHold", Private) == null) fails.Add("the shown players hold no blend destination (RemotePc.blendHold)");
                // the idle state with sub 0, whose frame plays nothing of its own, so the check's actions stay (the idle's
                // entry sets sub 1, stateidle.cpp:167-191: cleared after it)
                pc.States.ChangeState(RemotePcStates.StateIdle, 0, true);
                ((int[])typeof(RemotePcStates).GetField("subs", Private).GetValue(pc.States))[RemotePcStates.StateIdle] = 0;
                pc.PlayAction((int)ActionAnims.Act.Idle, 1f, true);
                idleAt = frame;
                Engine.TimeScale = TimeScale;
                GD.Print($"remote blend hold: time scale {TimeScale}, max fps {Engine.MaxFps}");
                phase = 1;
                return;
            case 1:
                if (frame < idleAt + 10) return;
                if (pc.States.Sub != 0) { fails.Add($"the idle went back to sub {pc.States.Sub} (state {pc.States.Cur:x})"); phase = 99; return; }
                phase = Start(pc, ActionAnims.Act.Run, 1) ? 2 : 99;
                return;
            case 2:
                if (Follow(pc, "idle to run at rate 1", delta)) phase = Start(pc, ActionAnims.Act.Walk, 0.5) ? 3 : 99;
                return;
            case 3:
                if (!Follow(pc, "run to walk at rate 0.5", delta)) return;
                phase = Start(pc, ActionAnims.Act.Idle, 1) ? 4 : 99;
                pc.StopAnimation();
                return;
            case 4:
                elapsed += delta;
                if (elapsed < duration + 5 * delta) return;
                Check(!pc.Anim.IsPlaying() && pc.Anim.CurrentAnimationPosition == 0,
                    $"a hold stopped by StopAnimation plays again after it ({pc.Anim.CurrentAnimation} at {pc.Anim.CurrentAnimationPosition:0.###} s)");
                if (typeof(RemotePc).GetMethod("TickBlendHold", Private) is { } m)
                {
                    var tick = m.CreateDelegate<System.Action<float>>(pc);
                    var f = typeof(RemotePc).GetField("blendHold", Private);
                    f.SetValue(pc, 1e9f);
                    tickBytes = CheckAlloc.Least(() => { for (int k = 0; k < 1000; k++) tick(1f / 60f); });
                    f.SetValue(pc, -1f);
                }
                pc.PlayAction((int)ActionAnims.Act.Idle, 1f, true);
                phase = 5;
                return;
            case 5:
            {
                // the baked route: wait for the bake, then a blend into a held destination
                var s = pc.Baked;
                if (layer.Bakes == null || s == null) { if (frame > 600) { fails.Add("the player has no bake slot"); phase = 99; } return; }
                bakedFor = s.Baked ? bakedFor + 1 : 0;
                if (bakedFor < SettleFrames) return;
                phase = Start(pc, ActionAnims.Act.Run, 0.5) ? 6 : 99;
                return;
            }
            case 6:
            {
                var bp = pc.Baked?.Player;
                if (bp == null) { fails.Add("the baked player went back to the skeleton for a blend into a baked clip"); phase = 99; return; }
                // RemoteBakes follows the AnimationPlayer in its own frame: read on the next one, inside the hold
                elapsed += delta;
                var prev = typeof(BakedPlayer).GetField("prev", Private).GetValue(bp);
                double fadeLen = (double)typeof(BakedPlayer).GetField("fadeLen", Private).GetValue(bp);
                double len = duration;
                GD.Print($"remote blend hold: baked: fade {fadeLen:0.###} s of a {len:0.###} s blend at rate {rate}, speed {bp.Speed:0.##}");
                Check(prev != null && System.Math.Abs(fadeLen - len) < 1e-3,
                    $"the baked player's blend into the held run fades over {fadeLen:0.###} s ({(prev == null ? "no source" : "a source")}), not {len:0.###} s");
                Check(bp.Speed == 0, $"the baked player plays the held run at speed {bp.Speed:0.##}");
                // the source eases out while playing (NiControllerSequence.cpp:339-406), as the skeleton route's blend list
                // plays it: its position moves through the hold
                double now = AnimClock.Now;
                var f0 = bp.FadeAt(now);
                var f1 = bp.FadeAt(now + 0.02);
                GD.Print($"remote blend hold: baked: source at {f0.PrevSec:0.####} s, 0.02 s on {f1.PrevSec:0.####} s");
                Check(f0.Prev != null && f1.Prev != null && System.Math.Abs(f1.PrevSec - f0.PrevSec) > 1e-4,
                    $"the baked source pose is frozen through the hold ({f0.PrevSec:0.####} s then {f1.PrevSec:0.####} s)");
                phase = 7;
                return;
            }
            case 7:
            {
                elapsed += delta;
                if (elapsed < duration + 5 * delta) return;
                var bp = pc.Baked?.Player;
                Check(bp != null && bp.Speed > 0, $"the baked player's run after the hold plays at speed {bp?.Speed:0.##}");
                GD.Print($"remote blend hold: 1000 hold steps allocate {tickBytes} bytes");
                Check(tickBytes == 0, $"1000 hold steps of a shown player allocated {tickBytes} bytes");
                Done();
                return;
            }
            default:
                Done();
                return;
        }
    }

    void Done()
    {
        Engine.TimeScale = 1;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote blend hold: ok" : $"remote blend hold: {fails.Count} FAILED");
        layer = null;
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }
}
