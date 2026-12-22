using System.Xml.Linq;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A held key in the skill state (StateSkill::FUN_1417eeb10, stateskill.cpp:2996-3016, and FUN_1417ee120, :2906-2909): the client
/// asks MyPC::vfunc_104 each frame, so the answer follows the pc's sp, ep, hp, skill mask, jump and fall state.
/// <see cref="HeldAsk"/> settles the request each frame and asks again only when the answer is another one.
/// </summary>
public class HeldAskTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    static string Row(uint id, string kinds, string state, string cost) =>
        $"<skill id=\"{id}\"><basic mainType=\"1\"><kinds {kinds}/><stateAttr {state}/></basic><level value=\"1\" {cost}><motion sequenceName=\"A\"/></level></skill>";

    // 50 sp 40; 51 ep 40; 52 sp 40 with the weapon's basic attack as its fallback; 53 sp 40 with skill 60 as its fallback;
    // 54 free, a jump skill of its own; 60 and 61 (the basic attack) free; 62 a free key skill
    static readonly SkillTables Tables = new(JobTable.Empty, new SkillDataTable(() => new[]
    {
        XDocument.Parse("<ms2>" + Row(50, "", "", "sp=\"40\"") + Row(51, "", "", "ep=\"40\"")
            + Row(52, "", "useDefaultSkill=\"1\"", "sp=\"40\"") + Row(53, "", "useDefaultSkillID=\"60\"", "sp=\"40\"")
            + Row(54, "jump=\"60\"", "", "") + Row(60, "", "", "") + Row(61, "", "", "") + Row(62, "", "", "") + "</ms2>"),
    }, Levels));

    const int Key = 0x1e;
    static readonly Func<int, int> NormalAttack = _ => 61;

    SlotWorld w;
    CastWorld c;
    HeldAsk ask;
    CastRecord running, next;
    SkillFollow.Window window;
    bool taken;       // FUN_1417eed70: the running record takes the next one
    int asks, autos;

    [SetUp]
    public void SetUp()
    {
        w = new SlotWorld
        {
            Tables = Tables, Jobs = new JobSystem(Tables), Level = 10, Hp = 100, Sp = 100, Ep = 100, Field = new SlotField(),
        };
        c = new CastWorld();
        ask = new HeldAsk();
        running = Record(62);
        next = null;
        window = default;
        taken = true;
        asks = autos = 0;
    }

    static CastRecord Record(uint id)
    {
        var lv = Tables.GetSkillData(id).GetLevelData(1);
        return new CastRecord { Skill = lv.Skill, Level = lv, CastId = 1 };
    }

    SkillCast.Outcome Peek(uint id) => ask.Peek(w, c, id, Key, true, NormalAttack, null, null);

    /// <summary>One frame of the poll, as the HUD runs it.</summary>
    void Frame(uint id)
    {
        var s = Tables.GetSkillData(id);
        var o = Peek(id);
        switch (ask.Next(Key, s, running, window, next, o))
        {
            case HeldAsk.Step.Keep: return;
            case HeldAsk.Step.Auto: autos++; return;
        }
        asks++;
        var r = SkillCast.Request(w, c, new CastRequest(id, 1, 7, 0) { Key = Key }, NormalAttack).Record;
        if (r == null) { ask.Refuse(Key, s, running, window, o, true); autos++; return; }
        if (!taken) { ask.Refuse(Key, s, running, window, o, false); return; }
        next = r;
        ask.Queue(r, o);
    }

    void Frames(uint id, int n) { for (int i = 0; i < n; i++) Frame(id); }

    [TestCase("sp", 50u)]
    [TestCase("ep", 51u)]
    [TestCase("hp", 50u)]
    [TestCase("mask", 50u)]
    [TestCase("dead", 50u)]
    [TestCase("jump", 50u)]
    [TestCase("fall", 50u)]
    public void RefusedKeyIsAskedAgainWhenTheCauseGoes(string cause, uint id)
    {
        void Set(bool blocked)
        {
            switch (cause)
            {
                case "sp": w.Sp = blocked ? 39 : 40; break;
                case "ep": w.Ep = blocked ? 39 : 40; break;
                case "hp": w.Hp = blocked ? 0 : 1; break;
                case "mask": w.BuffSkillMask = blocked ? 1u << 1 : 0; break;
                case "dead": w.IsDead = blocked; break;
                case "jump": c.Jumping = c.Rising = blocked; break;
                case "fall": c.Falling = blocked; break;
            }
        }
        Set(true);
        Frames(id, 5);
        Assert.That((next, asks, autos), Is.EqualTo(((CastRecord)null, 1, 5)), "one request, the auto change each frame");
        Set(false);
        Frames(id, 5);
        Assert.That(next?.Skill.Id, Is.EqualTo(id));
        Assert.That((asks, autos), Is.EqualTo((2, 5)), "asked once more, then kept");
    }

    [Test]
    public void SpThatIsStillTooLowAsksNothing()
    {
        for (w.Sp = 0; w.Sp < 40; w.Sp++) Frame(50);
        Assert.That((asks, next), Is.EqualTo((1, (CastRecord)null)));
        Frame(50);
        Assert.That(next?.Skill.Id, Is.EqualTo(50u));
    }

    [TestCase(52u, 61u)]
    [TestCase(53u, 60u)]
    public void QueuedFallbackAttackGivesWayToTheSkill(uint id, uint fallback)
    {
        w.Sp = 39;
        Frames(id, 5);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)fallback, 1)));
        w.Sp = 40;
        Frames(id, 5);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)id, 2)));
        w.Sp = 39;
        Frames(id, 5);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)fallback, 3)), "and back, as the client's record of that frame");
    }

    /// <summary>stateskill.cpp:3007-3010: no record sends the auto change and leaves m_spNext.</summary>
    [Test]
    public void QueuedRecordStaysWhenTheKeyIsRefusedLater()
    {
        Frame(50);
        var r = next;
        w.Sp = 0;
        Frames(50, 3);
        Assert.That((next, asks, autos), Is.EqualTo((r, 1, 3)));
        w.Sp = 100;
        Frames(50, 3);
        Assert.That((next, asks, autos), Is.EqualTo((r, 1, 3)), "the same request again: the queued record is it");
    }

    /// <summary>GetCastSkillId (skillslot.cpp:2146-2163): a jump turns the request into the jump skill's.</summary>
    [Test]
    public void JumpChangesTheQueuedSkill()
    {
        Frames(54, 3);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)54u, 1)));
        c.Jumping = c.Rising = true;
        Frames(54, 3);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)60u, 2)));
        c.Jumping = c.Rising = false;
        Frames(54, 3);
        Assert.That((next?.Skill.Id, asks), Is.EqualTo(((uint?)54u, 3)));
    }

    /// <summary>A refusal by the running record (FUN_1417eed70) stands until the window or the running record is another.</summary>
    [Test]
    public void RecordNotTakenIsAskedAgainInAnotherWindow()
    {
        taken = false;
        Frames(50, 5);
        Assert.That((asks, autos), Is.EqualTo((1, 0)), "a record was made: no auto change");
        window.InputCombo = true;
        Frames(50, 5);
        Assert.That(asks, Is.EqualTo(2));
        running = Record(62);
        taken = true;
        Frames(50, 5);
        Assert.That((asks, next?.Skill.Id), Is.EqualTo((3, (uint?)50u)));
    }

    /// <summary>The preview and the request come to the same skill, level, origin and reason.</summary>
    [Test]
    public void PeekIsTheRequest([Values(50u, 51u, 52u, 53u, 54u, 60u, 999u)] uint id, [Values(0, 100)] int points,
        [Values] bool jumping, [Values(0, 100)] int hp, [Values(0u, 2u)] uint mask)
    {
        w.Sp = w.Ep = points; w.Hp = hp; w.BuffSkillMask = mask; c.Jumping = c.Rising = jumping;
        var o = Peek(id);
        var r = SkillCast.Request(w, c, new CastRequest(id, 1, 7, 0) { Key = Key }, NormalAttack);
        Assert.That((o.Level, o.Why, o.Notice), Is.EqualTo((r.Record?.Level, r.Why, r.Notice)));
        Assert.That(o.Gives(r.Record), Is.EqualTo(r.Record != null));
        if (r.Record != null) Assert.That(o.Origin, Is.EqualTo(r.Record.Origin));
    }

    /// <summary>A key held for a whole cast costs no managed memory: refused, not taken, queued and queued as the fallback.</summary>
    [TestCase(50u, 0, true)]
    [TestCase(50u, 100, false)]
    [TestCase(50u, 100, true)]
    [TestCase(52u, 0, true)]
    [TestCase(53u, 0, true)]
    public void HeldKeyAllocatesNothing(uint id, int sp, bool takes)
    {
        w.Sp = sp;
        taken = takes;
        Frames(id, 200);
        long a = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            Frame(id);
            QuickSlotEdit.KeyItemSkill(w, 5, out _);
            CastGate.GlideItemId(w, 5);
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - a, Is.Zero);
        Assert.That(asks, Is.EqualTo(1));
    }
}
