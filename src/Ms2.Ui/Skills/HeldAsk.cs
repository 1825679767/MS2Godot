using System;

namespace Ms2.Ui.Skills;

/// <summary>
/// The held key's request over the frames. StateSkill::FUN_1417eeb10 (stateskill.cpp:2996-3016) and FUN_1417ee120 (:2906-2909)
/// ask MyPC::vfunc_104 each frame a key is held and get a new record or none by what the pc has then (sp, ep, hp, the buffs'
/// skill mask, the jump and fall state, a cooldown). The port settles the request each frame without a record
/// (<see cref="Peek"/>) and makes one only when it comes to something else than the last time: a refused key is asked again when
/// what refused it is gone, and a queued fallback attack gives way to the key's skill. 0 B.
/// </summary>
public sealed class HeldAsk
{
    readonly CastRequest ask = new(0, 0, 0, 0) { NoAim = true };

    int key;
    SkillData skill;
    CastRecord running;
    SkillFollow.Window window;
    SkillCast.Outcome refused;

    CastRecord queued;
    SkillCast.Outcome queuedAs;

    /// <summary>The refused key and its skill (0 / null: none).</summary>
    public int Key => key;
    public SkillData Skill => skill;

    /// <summary>The refused request made no record (vfunc_104 null), so the auto change goes; false when the running record
    /// did not take the record (FUN_1417eed70).</summary>
    public bool NoRecord { get; private set; }

    /// <summary>What the own press of <paramref name="skillId"/> comes to now (mypc.cpp:1728-1729): <see cref="SkillCast.OwnSkill"/>'s
    /// swap, then <see cref="SkillCast.Settle"/>.</summary>
    public SkillCast.Outcome Peek(SlotWorld w, CastWorld c, uint skillId, int key, bool pollsSequence, Func<int, int> normalAttack,
        Func<int, long> keyItemUid, Func<long, bool?> itemAtLevel)
    {
        ushort level = w.Jobs?.SkillLevel(skillId) ?? 1;
        SkillCast.OwnSkill(w, ref skillId, ref level, out bool hasSequence, pollsSequence);
        Set(skillId, level, hasSequence, key);
        return SkillCast.Settle(w, c, ask, normalAttack, key != 0 ? keyItemUid : null, itemAtLevel);
    }

    /// <summary>What CreateSkillRecord gives for a level row now (the hold attack, which goes through no key).</summary>
    public SkillCast.Outcome PeekRecord(SlotWorld w, CastWorld c, SkillLevelData row)
    {
        Set(row.Skill.Id, row.Level, row.HasSequenceName, 0);
        return SkillCast.SettleRecord(w, c, ask);
    }

    void Set(uint skillId, ushort level, bool hasSequence, int key)
    {
        ask.SkillId = skillId; ask.Level = level; ask.HasSequence = hasSequence; ask.Key = key; ask.ItemUid = 0;
    }

    /// <summary>What the frame's poll does with the held key.</summary>
    public enum Step
    {
        /// <summary>Nothing: its record is the next cast, or the running record still does not take it.</summary>
        Keep,
        /// <summary>vfunc_104 gives no record: the auto change goes, the next cast stays (stateskill.cpp:3007-3010).</summary>
        Auto,
        /// <summary>The key is asked.</summary>
        Ask,
    }

    /// <summary>FUN_1417eeb10's poll of a held key against the state's next cast <paramref name="next"/> (m_spNext) and the last
    /// refusal; <paramref name="now"/> is what the key's request comes to (<see cref="Peek"/>).</summary>
    public Step Next(int key, SkillData skill, CastRecord running, in SkillFollow.Window w, CastRecord next, in SkillCast.Outcome now)
    {
        if (next != null && next.Key == key)
        {
            if (now.Level == null) return Step.Auto;
            if (Keeps(next, now)) return Step.Keep;
        }
        if (IsRefused(key, skill, running, w, now)) return NoRecord ? Step.Auto : Step.Keep;
        return Step.Ask;
    }

    /// <summary>The key was refused in the same state and window, and its request still comes to the same.</summary>
    public bool IsRefused(int key, SkillData skill, CastRecord running, in SkillFollow.Window w, in SkillCast.Outcome now) =>
        this.key == key && (object)this.skill == skill && (object)this.running == running && window.Same(w) && refused.Same(now);

    public void Refuse(int key, SkillData skill, CastRecord running, in SkillFollow.Window w, in SkillCast.Outcome now, bool noRecord)
    {
        this.key = key; this.skill = skill; this.running = running; window = w; refused = now; NoRecord = noRecord;
    }

    /// <summary>The request made <paramref name="r"/>, which is the next cast now.</summary>
    public void Queue(CastRecord r, in SkillCast.Outcome now)
    {
        queued = r; queuedAs = now;
    }

    /// <summary>The queued record <paramref name="r"/> is still what the request comes to.</summary>
    public bool Keeps(CastRecord r, in SkillCast.Outcome now) =>
        now.Gives(r) || (r != null && (object)r == queued && now.Level != null && queuedAs.Same(now));
}
