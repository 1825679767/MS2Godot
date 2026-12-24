using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The learnt test of a GMS2 skill (JobSystemCli::vfunc_2 @gms 0x14057cc50) and the level it is cast with (JobSystem::vfunc_1
/// @gms 0x1403b76d0): what a player who learnt nothing may cast, and that the casts, the quick slot, a click and the compact
/// tab all ask it.
/// </summary>
[DataFixture]
public class Gms2LearntSkillTests
{
    const uint Swim = 20000001, Climb = 20000011, Free = 100, Attack = 101, OtherAttack = 102, Emotion = 103;

    static List<XElement> Rows(XElement x, string n, string _) => x.Elements(n).ToList();

    static string Row(uint id, string kinds, string mainType) =>
        $"<skill id=\"{id}\"><basic mainType=\"{mainType}\"><kinds {kinds}/></basic><level value=\"1\"><motion><motionProperty sequenceName=\"A\"/></motion></level></skill>";

    static SkillTables Tables(bool gms2) => new(JobTable.Empty, new SkillDataTable(() => [XDocument.Parse("<ms2>"
        + Row(Swim, "type=\"0\" subType=\"6\" state=\"gosSwimDash\"", "11") + Row(Climb, "type=\"0\" subType=\"6\" state=\"gosClimb\"", "11")
        + Row(Free, "type=\"3\" subType=\"5\"", "1") + Row(Attack, "type=\"0\" subType=\"1\"", "1") + Row(OtherAttack, "type=\"0\" subType=\"1\"", "1")
        + Row(Emotion, "type=\"0\" subType=\"0\" emotionType=\"1\" emotion=\"hello\"", "3") + "</ms2>")], Rows, gms2Rows: gms2));

    static JobSystem Jobs(SkillTables t) => new(t) { NormalAttackSkill = () => (int)Attack };

    [Test]
    public void OnlyFreeSkillsEmotionsAndTheNormalAttackAreLearntWithoutTheBook()
    {
        var t = Tables(true);
        var jobs = Jobs(t);
        Assert.That(new[] { Swim, Climb, Free, Attack, OtherAttack, Emotion }.Select(jobs.IsLearned),
            Is.EqualTo(new[] { false, false, true, true, false, true }));
        Assert.That(jobs.IsLearned(999), Is.False, "no row");
        jobs.TierLevel = id => id == Swim ? (ushort)1 : (ushort)0;
        Assert.That(jobs.IsLearned(Swim), Is.True, "a tier level");
        // only a free skill has a level without the book
        jobs.TierLevel = _ => 0;
        Assert.That(new[] { Swim, Climb, Free, Attack, Emotion }.Select(id => jobs.LevelData(id) != null), Is.EqualTo(new[] { false, false, true, false, false }));
        Assert.That(jobs.SkillLevel(Attack), Is.EqualTo((ushort)1), "a cast without a level row is of level 1");
    }

    [Test]
    public void ACastAClickAndAStateAskIt()
    {
        var t = Tables(true);
        var w = new SlotWorld { Tables = t, Jobs = Jobs(t), Inventory = [], Level = 60, Hp = 100, MaxHp = 100, Field = new SlotField { Id = 1 } };
        string Notice(uint id) => SkillCast.Settle(w, new CastWorld(), new CastRequest(id, 1, 77, 5000), _ => 0).Notice;
        Assert.That((Notice(Swim), Notice(Attack)), Is.EqualTo((CastNotice.NotLearntKey, (string)null)));
        Assert.That((QuickSlotEdit.JobSkillUse(w, Swim, out _), QuickSlotEdit.JobSkillUse(w, Attack, out _)), Is.EqualTo((false, true)));
        // climbing and the swim dash as states, by whichever skill: a player with a book needs the two skills
        var job = new JobTable(XDocument.Parse("<ms2><job code=\"010\"><skills><skill main=\"20000011\"/><skill main=\"20000001\"/></skills></job></ms2>"),
            Rows, XDocument.Parse("<ms2><JobGroup jobCode=\"10\" subJobLevel=\"0\" subJobCode=\"100\"/></ms2>"));
        var book = new JobSystem(new SkillTables(job, t.Skills));
        Assert.That(SkillCast.StateSkillLearnt(SkillCast.ClimbState, book), Is.True, "no book yet");
        book.Read(0, 10, [new BookSkill((int)Climb, 1, false, true, false)]);
        Assert.That((SkillCast.StateSkillLearnt(SkillCast.ClimbState, book), SkillCast.StateSkillLearnt(SkillCast.SwimDashState, book),
            SkillCast.StateSkillLearnt(SkillCast.GlideState, book)), Is.EqualTo((true, false, true)));
    }

    /// <summary>SkillSlot::IsDisabled (skillslot.cpp:1448-1459): a skill with a motion and no key is grey, on the KMS client only
    /// while no skill set is held.</summary>
    [Test]
    public void ASkillSetDoesNotClearAKeylessMotionSkill()
    {
        foreach (bool gms2 in new[] { true, false })
        {
            var t = Tables(gms2);
            var w = new SlotWorld { Tables = t, Jobs = Jobs(t), Inventory = [new EquipItem { Id = 1, Amount = 1 }], SkillSetActive = true, Level = 60, Hp = 100, MaxHp = 100 };
            var keyless = SkillSlotState.DisableReasonOf(w, Attack, 0, 0, 0);
            Assert.That(t.GetSkillData(Free).GetLevelData(1).HasSequenceName);
            if (gms2) Assert.That(SkillSlotState.DisableReasonOf(w, Free, 0, 0, 0), Is.EqualTo(SlotDisableReason.Locked), "GMS2");
            else Assert.That(keyless, Is.EqualTo(SlotDisableReason.None), "KMS");
        }
    }

    [Test]
    public void TheKoreanRowsKeepTheirMainTypes()
    {
        var jobs = Jobs(Tables(false));
        Assert.That(new[] { Swim, Climb, Free, Attack, OtherAttack, Emotion }.Select(jobs.IsLearned), Is.All.True);
        Assert.That(new[] { Swim, Attack }.Select(id => jobs.LevelData(id) != null), Is.All.True);
        Assert.That(SkillCast.StateSkillLearnt(SkillCast.ClimbState, jobs), Is.True);
    }

    [Test]
    public void AskingAllocatesNothing()
    {
        var jobs = Jobs(Tables(true));
        long Window()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) { jobs.IsLearned(Swim); jobs.IsLearned(Attack); jobs.LevelData(Free); SkillCast.StateSkillLearnt(SkillCast.ClimbState, jobs); }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.LessThan(512));
    }

    /// <summary>Every job of the data set can climb and dash in water from its first book, and its own skills need the book.</summary>
    [Test]
    [GameData]
    public void EveryNewCharacterClimbsAndSwims()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        bool gms2 = DataSets.Name == "gms2";
        foreach (int group in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
        {
            if (t.Jobs.GetJobData(group) == null) continue;
            var jobs = new JobSystem(t);
            jobs.Read(UiFixture.NewCharacterSkillBook(t.Jobs, group));
            Assert.That((SkillCast.StateSkillLearnt(SkillCast.ClimbState, jobs), SkillCast.StateSkillLearnt(SkillCast.SwimDashState, jobs)), Is.EqualTo((true, true)), $"job {group}");
        }
        var none = new JobSystem(t);
        Assert.That(none.IsLearned(Swim), Is.EqualTo(!gms2));
    }
}
