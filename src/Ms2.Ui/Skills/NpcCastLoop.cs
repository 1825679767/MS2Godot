using Ms2.Net.Replay;

namespace Ms2.Ui.Skills;

/// <summary>
/// An npc's StateSkill loop (stateskill.cpp) on a layer clock: the motion's repeats (FUN_1417f0940 :2226-2238, m_nRepeat the
/// motion's loopCount, 0x14 more for a charging skill since an npc is not the own pc), the "loopstart" and "loopend" text keys
/// of the cast sequence (TextKeyEvent :844-944, <see cref="SkillLoop.OnLoopStart"/> and <see cref="SkillLoop.OnLoopEnd"/>),
/// and the hold of the sequence's end while repeats are left (EndOfSequence :1056-1060, <see cref="SkillLoop.HoldsEnd"/>).
/// An npc has no held key, so it never charges (m_bCharging stays off): the rounds are the repeats alone.
/// The sequence's position is the clock's time since its start times its speed; a loopend with a repeat left takes the
/// sequence back to loopstart plus the charge tick (SetTargetAnimation(m_nLoopSequenceId, m_fSpeed, true) and SetOffset,
/// :930-942), which activates it again, so its keys are thrown from 0 once more (loopstart again).
/// Begun with the sequence's text keys, every key the sequence passes goes through TextKeyEvent (@0x1417e7660, stateskill.cpp:778-1045) in time order, the
/// parts an npc's state has: the motion's tag effects first (:786-833, <see cref="SkillTagEffects.Plays"/>; the record's
/// m_n9c stays 0 for an npc), then "loopstart" (the record's loop effect, :844-859, outside m_bLoop), "loopend" (:867-873),
/// the current attack's point (:980-988: FireAttacksAtPoint fires it and the next ones of the same point; a next round fires
/// them again from the first, m_nAttack 0 at :926), "charging_attack" (:990-997) and the loop keep keys (:1039-1045), each
/// effect and attack handed to <see cref="IKeys"/>. The attacks follow the cast's speed as its keys do.
/// "EventSound" keys (:834-841) are a PC's only.
/// </summary>
public sealed class NpcCastLoop
{
    /// <summary>The state's loop fields.</summary>
    public readonly SkillLoop Loop = new();

    float loopStartKey = -1f, loopEndKey = -1f, chargingAttackKey = -1f, speed = 1f;
    double start;     // the clock time the sequence was at 0
    // the sequence's keys read so far (the pass is <see cref="TextKeyPass"/>; the mark restarts at an activation)
    readonly TextKeyReader read = new();
    // the sequence's text keys in time order and its duration (none past it is thrown), the motion's
    // tag effects and its attacks' points, the current attack (m_nAttack), the sink and the owner's object id
    IReadOnlyList<(double time, string text)> keys;
    double duration;
    IReadOnlyDictionary<string, string> tags;
    IReadOnlyList<string> points;
    int attack;
    bool chargingSkill;
    IKeys sink;
    int owner;

    /// <summary>What an npc's StateSkill does with the effects its sequence's keys start and stop (the caller's effect
    /// service), for the owner <c>owner</c>.</summary>
    public interface IKeys
    {
        /// <summary>The motion's tag effect of <paramref name="key"/> plays on the owner (FUN_1411a49c0 at the owner's object
        /// kind), kept by its key (m_map138).</summary>
        void TagEffect(int owner, string key);
        /// <summary>"loopstart" outside m_bLoop: the record's loop effect plays (<see cref="SkillTagEffects.Handles.LoopStart"/>);
        /// <paramref name="start"/> false: "loopend" stops it (<see cref="SkillTagEffects.Handles.LoopEnd"/>).</summary>
        void LoopEffect(int owner, bool start);
        /// <summary>"startLoopKeepEffect" (1) or "endLoopKeepEffect" (2) (<see cref="SkillTagEffects.LoopKeepKey"/>).</summary>
        void LoopKeep(int owner, int key);
        /// <summary>FireCurrentAttack (stateskill.cpp:2255-2266) of the motion's attack <paramref name="attack"/> (its index), from
        /// FireAttacksAtPoint at the key of its point.</summary>
        void Attack(int owner, int attack);
    }

    /// <summary>The state's entry for a cast (StateSkill::vfunc_4 then FUN_1417f0940): the loop fields anew, the repeats, and the
    /// cast sequence at <paramref name="position"/> seconds (0 when it was played from its start, which throws its keys from 0)
    /// at <paramref name="now"/>, played at <paramref name="seqSpeed"/>, with its loop keys' times (below 0: none).</summary>
    public void Begin(int loopCount, bool chargingSkill, double now, float position, float seqSpeed, float loopStart, float loopEnd) =>
        Begin(loopCount, chargingSkill, now, position, seqSpeed, loopStart, loopEnd, null, 0, null, null, null, 0);

    /// <summary>The entry as above with the sequence's text keys <paramref name="seqKeys"/> (in time order, none past
    /// <paramref name="seqDuration"/> thrown), the motion's tag effects <paramref name="tagEffects"/>, its attacks' points
    /// <paramref name="attackPoints"/> (in order) and the sink <paramref name="keySink"/> that plays the effects and fires the
    /// attacks for <paramref name="ownerId"/>. A sequence played from a later position has thrown its keys before it already.</summary>
    public void Begin(int loopCount, bool chargingSkill, double now, float position, float seqSpeed, float loopStart, float loopEnd,
        IReadOnlyList<(double time, string text)> seqKeys, double seqDuration, IReadOnlyDictionary<string, string> tagEffects,
        IReadOnlyList<string> attackPoints, IKeys keySink, int ownerId)
    {
        Loop.Reset();
        Loop.StartSequence(loopCount, chargingSkill);
        loopStartKey = loopStart;
        loopEndKey = loopEnd;
        speed = Math.Max(seqSpeed, 0.01f);
        start = now - position / speed;
        read.Mark = position > 0f ? position : TextKeyPass.FromStart;
        keys = seqKeys;
        duration = seqDuration;
        tags = tagEffects;
        points = attackPoints;
        attack = 0;
        this.chargingSkill = chargingSkill;
        sink = keySink;
        owner = ownerId;
        chargingAttackKey = KeyTime(seqKeys, ChargingAttackKey);
    }

    /// <summary>No cast sequence to follow (a cast whose sequence did not play): the keys are left out, the repeats kept.</summary>
    public void Begin(int loopCount, bool chargingSkill)
    {
        Loop.Reset();
        Loop.StartSequence(loopCount, chargingSkill);
        loopStartKey = loopEndKey = chargingAttackKey = -1f;
        keys = null;
        read.Restart();
        tags = null;
        points = null;
        sink = null;
    }

    /// <summary>EndOfSequence returns while a repeat is left.</summary>
    public bool HoldsEnd => Loop.HoldsEnd;

    /// <summary>EndOfSequence @0x1417e9130 (stateskill.cpp:1054-1070): false while a repeat is left, else m_bLoop on and
    /// m_nAttack 0 (:1066-1067) and true (<see cref="SkillLoop.EndOfSequence"/>).</summary>
    public bool EndOfSequence()
    {
        if (!Loop.EndOfSequence()) return false;
        attack = 0;
        return true;
    }

    /// <summary>The speed the sequence plays at now (m_fSpeed): the entry's, or the one the last next round took.</summary>
    public float Speed => speed;

    /// <summary>
    /// The keys the sequence passes up to <paramref name="now"/>: the time the sequence is taken back to (a next round), else
    /// -1. <paramref name="tickMs"/> is the clock in ms (GetTickCountMs2). <paramref name="rateNow"/>, when above 0, is
    /// GetMotionSpeedScale now: a next round takes it as m_fSpeed (the loopend branch reads it again, stateskill.cpp:902), both
    /// for the loop's length and for the play from loopstart (:930); otherwise the speed stays.
    /// </summary>
    public float Step(double now, uint tickMs, float rateNow = 0f)
    {
        if (keys != null) return Walk(now, tickMs, rateNow);
        if (loopStartKey < 0f && loopEndKey < 0f) return -1f;
        double pos = (now - start) * speed;
        double from = read.Mark;
        if (loopStartKey >= 0f && TextKeyPass.Crossed(from, pos, loopStartKey, false)) Loop.OnLoopStart(loopStartKey, tickMs);
        float nextSpeed = rateNow > 0f ? Math.Max(rateNow, 0.01f) : speed;
        if (loopEndKey >= 0f && TextKeyPass.Crossed(from, pos, loopEndKey, false) && Loop.OnLoopEnd((float)now, loopEndKey, nextSpeed, tickMs))
            return NextRound(now, nextSpeed);
        read.Mark = pos;
        return -1f;
    }

    // the keys in (mark, pos] (none past the sequence's end), each through TextKeyEvent in order; a next round stops the walk
    // (the sequence starts again and the next step throws its keys from 0)
    float Walk(double now, uint tickMs, float rateNow)
    {
        double pos = (now - start) * speed;
        var pass = new KeySink { Loop = this, Now = now, TickMs = tickMs, RateNow = rateNow, Round = -1f };
        read.Advance(keys, pos, false, ref pass, duration);
        return pass.Round;
    }

    struct KeySink : ITextKeySink
    {
        public NpcCastLoop Loop;
        public double Now;
        public uint TickMs;
        public float RateNow, Round;
        public bool Key(double time, string text) =>
            !Loop.TextKey(text, (float)time, Now, TickMs, RateNow, out Round);
    }

    // TextKeyEvent for one key; true with the time a next round takes the sequence back to
    bool TextKey(string text, float time, double now, uint tickMs, float rateNow, out float round)
    {
        round = -1f;
        if (tags != null && tags.ContainsKey(text)
            && SkillTagEffects.Plays(KeyTime(keys, text), Loop.InLoop, false, Loop.Loop, loopStartKey, loopEndKey, chargingAttackKey))
            sink?.TagEffect(owner, text);
        if (text == LoopStartKey)
        {
            Loop.OnLoopStart(time, tickMs);
            if (!Loop.Loop) sink?.LoopEffect(owner, true);
            return false;
        }
        if (text == LoopEndKey)
        {
            sink?.LoopEffect(owner, false);
            float nextSpeed = rateNow > 0f ? Math.Max(rateNow, 0.01f) : speed;
            if (!Loop.OnLoopEnd((float)now, time, nextSpeed, tickMs)) return false;
            round = NextRound(now, nextSpeed);
            return true;
        }
        // the current attack's point (pAttack, read before the key's other tests; m_strPoint): a charging skill's m_bLoop
        // on, then FireAttacksAtPoint (:2272-2292) fires the attacks from it on while each has the same non-empty point
        // (:980-988). STILL-OPEN: the first "move0" / "move2" key takes the move branch before this test (:958-977; m_bMove0
        // and m_bMove2 are set at every owner's entry, :422-423, and again by FUN_1417f1a90 at a next round), which times
        // the record's move (CalcSkillDuration); not ported, the server moves an npc. No skill's attack point is named
        // "move0" or "move2", so the walk's attacks are the same.
        if (points != null && attack < points.Count && points[attack].Length > 0 && string.Equals(text, points[attack], StringComparison.Ordinal))
        {
            Loop.OnAttackPoint(chargingSkill);
            string point = points[attack];
            // the index moves on with no sink too (a ?. call would skip its argument's increment)
            for (; attack < points.Count && string.Equals(points[attack], point, StringComparison.Ordinal); attack++) sink?.Attack(owner, attack);
            return false;
        }
        if (text == ChargingAttackKey) { Loop.OnChargingAttack(chargingSkill); return false; }
        int keep = SkillTagEffects.LoopKeepKey(text);
        if (keep != 0) sink?.LoopKeep(owner, keep);
        return false;
    }

    // the loopend's next round (:930-942): back to loopstart plus the charge tick at the round's speed, the keys from 0
    float NextRound(double now, float nextSpeed)
    {
        speed = nextSpeed;
        float target = Loop.LoopStart + Loop.ChargeTick * 0.001f;
        start = now - target / speed;
        read.Restart();
        attack = 0;   // m_nAttack (:926): the round fires its attacks again
        return target;
    }

    /// <summary>The time of the text key <paramref name="name"/> in a sequence's keys (the first such key); -1 when none.</summary>
    public static float KeyTime(IReadOnlyList<(double time, string text)> keys, string name)
    {
        if (keys == null) return -1f;
        for (int i = 0; i < keys.Count; i++)
            if (string.Equals(keys[i].text, name, StringComparison.Ordinal)) return (float)keys[i].time;
        return -1f;
    }

    public const string LoopStartKey = "loopstart", LoopEndKey = "loopend", ChargingAttackKey = "charging_attack";
}
