using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PCBase::vfunc_53's order (pcbase.cpp:3727-3743, <see cref="ActorFrame"/>): the state manager's Update (:3730) first, the buff
/// list's (m_unk_748.Update, :3742) last, for an npc (CNpc::vfunc_53, unit_14108e1e0 :2349-2352) and the own pc (PC::vfunc_53,
/// pc.cpp:4436). StateStun's frame reads the stun the list kept at its last update (FUN_1409709b0, statestun.cpp:127-128), so
/// a stun buff that goes ends the state one frame after the list lets go of it, and a StateStun its own sequence end left
/// (statestun.cpp:166-171) is entered again by the buff in the same frame.
/// </summary>
public class ActorFrameOrderTests
{
    const double Dt = 1 / 60.0;
    static readonly AdditionalLevelData PlainStun = new() { Level = 1, Stun = 1 };
    static readonly AdditionalLevelData SnareStun = new() { Level = 1, Stun = 4 };
    static AdditionalLevelData Level(uint id, ushort level) => id switch { 1 => PlainStun, 4 => SnareStun, _ => null };
    static BuffPacket Add(int key, uint id) => new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 1000, id, 1, 1, 1), 0);

    /// <summary>An npc as the port runs it: its StateStun (NpcLayer.StunStep), its buff list (RemoteLayer.TickNpcBuffs) and the
    /// "end" keys of the sequence playing on its body (NpcLayer.Inst.SeqEnd).</summary>
    sealed class Npc
    {
        public readonly StunState Stun = new() { Rand = () => 0 };
        public readonly AdditionalBuffList Buffs = new(Level);
        public SequenceEndClock Body;
        public bool InStun;
        public int Frame;
        public readonly List<string> Log = new();
    }

    readonly struct NpcFrame : IActorFrame
    {
        readonly Npc n;
        public NpcFrame(Npc n) => this.n = n;

        public void StateFrame()
        {
            if (!n.InStun) return;
            double now = n.Frame * Dt;
            if (n.Stun.Step(n.Buffs.IsStunned, n.Body, now - Dt, now, "") != StunState.StepResult.Leaves) return;
            n.InStun = false;
            n.Log.Add($"{n.Frame} leaves");
        }

        public void BuffUpdate()
        {
            n.Buffs.UpdateEffects();
            if (n.Buffs.UpdateStun(true, false) is not { } s || !n.Stun.BuffEnter(n.InStun, s.Stun, s.Sub, s.Animation)) return;
            n.InStun = true;
            n.Log.Add($"{n.Frame} enters");
        }
    }

    static void Run(Npc n, int frames, int removeBefore = -1)
    {
        for (int f = 0; f < frames; f++)
        {
            n.Frame++;
            if (n.Frame == removeBefore) n.Buffs.Remove(1, 7);   // the packet, before the frame
            var frame = new NpcFrame(n);
            ActorFrame.Run(ref frame);
        }
    }

    [Test]
    public void AnNpcsStunEndsTheFrameAfterItsBuffGoes()
    {
        var n = new Npc();
        n.Buffs.Add(Add(1, 1));
        Run(n, 30, removeBefore: 20);
        // frame 20: StateStun still reads the kept stun, then the list's sum clears it; frame 21: the plain sub leaves
        Assert.That(n.Log, Is.EqualTo(new[] { "1 enters", "21 leaves" }));
    }

    [Test]
    public void AnNpcsSnareEndIsEnteredAgainInTheSameFrame()
    {
        // no npc model has Snare_A: the idle playing on (a 2 s loop) throws its "end" into StateStun, whose 0x42 leaves
        var n = new Npc { Body = SequenceEndClock.Start(0, 2.0, 2.0, true) };
        n.Buffs.Add(Add(1, 4));
        int idleFrames = 0;
        for (int f = 0; f < 250; f++) { Run(n, 1); if (n.Frame > 1 && !n.InStun) idleFrames++; }
        Assert.That(n.Log, Has.Count.EqualTo(5), string.Join(", ", n.Log));
        Assert.That(n.Log[0], Is.EqualTo("1 enters"));
        for (int k = 0; k < 2; k++)
        {
            string leaves = n.Log[1 + 2 * k], enters = n.Log[2 + 2 * k];
            Assert.That(leaves, Does.EndWith(" leaves"));
            Assert.That(enters, Is.EqualTo(leaves.Replace("leaves", "enters")), "the same frame");
            Assert.That(int.Parse(leaves.Split(' ')[0]), Is.EqualTo(120 * (k + 1)).Within(1));
        }
        Assert.That(idleFrames, Is.Zero, "no frame ends outside StateStun");
    }

    [Test]
    public void AStunnedNpcsFrameAllocatesNothing()
    {
        // the npcs' frame's per-frame part (NpcLayer.StunStep's step and clock, TickNpcBuffs' list update) through ActorFrame
        var n = new Npc { Body = SequenceEndClock.Start(0, 2.0, 2.0, true) };
        n.Buffs.Add(Add(1, 1));
        Run(n, 10);
        Assert.That(n.InStun, Is.True);
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            Run(n, 600);
            least = System.Math.Min(least, System.GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"600 stunned npc frames: {least} bytes");
        Assert.That(least, Is.Zero);
    }

    /// <summary>The own pc as LiveSession.TickOwnStateExit runs it (OwnFrame: OwnStateFrame, then OwnBuffUpdate).</summary>
    readonly struct OwnFrame : IActorFrame
    {
        readonly MyCharacter me;
        readonly OwnStateExit exit;
        readonly AdditionalBuffList list;
        public OwnFrame(MyCharacter me, OwnStateExit exit, AdditionalBuffList list) { this.me = me; this.exit = exit; this.list = list; }

        public void StateFrame()
        {
            int st = exit.State;
            if (st != 0 && exit.Advance(Dt, me.State, list.IsStunned)) me.LeaveServerState(st);
        }

        public void BuffUpdate()
        {
            list.SumIfDirty();
            if (list.StunEntry(true) is not { } s) return;
            list.LatchStun(s.Stun);
            if (exit.EnterBuffStun(s.Stun, s.Sub, s.Animation)) me.EnterOwnState(0x12);
        }
    }

    [Test]
    public void TheOwnStunEndsTheFrameAfterItsBuffGoes()
    {
        const int Self = 9;
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = Self, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        me.Apply(u);
        var exit = new OwnStateExit { Stun = { Rand = () => 0 }, SequenceLength = n => n.Length > 0 ? 0.5 : null,
            SequenceCycle = n => n.Length > 0 ? new EmotionPlay(true, 0.5, false, 0.5) : default };
        me.StateEntered += st => { if (exit.Enter(st, Self)) me.LeaveServerState(st); };
        var list = new AdditionalBuffList(Level);
        list.Add(Add(1, 1));
        var log = new List<string>();
        for (int f = 1; f <= 30; f++)
        {
            if (f == 20) list.Remove(1, 7);
            int was = me.State;
            var frame = new OwnFrame(me, exit, list);
            ActorFrame.Run(ref frame);
            if (me.State != was) log.Add($"{f} {(me.State == 0x12 ? "enters" : "leaves")}");
        }
        Assert.That(log, Is.EqualTo(new[] { "1 enters", "21 leaves" }));
    }
}
