using System.Xml.Linq;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The global client's rules on a Mushking Royale field that need no window: the closed bag tabs
/// (Unk_Inventory::FUN_140a661e0, @gms 0x140333820) and the skills that cannot be cast (skillsystem_gms2.cpp:710).</summary>
public class SurvivalFieldRulesTests
{
    static SurvivalItemRule Rule(List<string> notices, Func<bool> field, string tag = "") => new()
    {
        OnSurvivalField = field,
        Data = _ => new ItemData { StringTag = tag },
        TabOf = id => id,
        TabName = t => "tab" + t,
        Common = key => key == SurvivalItemRule.ClosedTabKey ? "The {0} tab cannot be accessed now." : null,
        Notice = notices.Add,
    };

    [Test]
    public void GearMountMiscAndConsumeAreClosedOnASurvivalField()
    {
        var notices = new List<string>();
        var rule = Rule(notices, () => true);
        // the item id is its tab here, in this client's numbers: consume is 10 (11 in the global client's list)
        Assert.That(Enumerable.Range(0, 16).Where(rule.Refused), Is.EqualTo(new[] { 0, 2, 7, 10 }));
        Assert.That(notices, Is.EqualTo(new[] { 0, 2, 7, 10 }.Select(t => $"The tab{t} tab cannot be accessed now.")));
    }

    [Test]
    public void AFireworkStaysUsableAndOtherFieldsHaveNoRule()
    {
        var notices = new List<string>();
        Assert.That(SurvivalItemRule.OpenTag, Is.EqualTo("Firework"));
        Assert.That(Rule(notices, () => true, "Firework").Refused(7), Is.False);
        Assert.That(Rule(notices, () => true, "SlimeFood").Refused(7), Is.True, "another tag does not open the tab");
        notices.Clear();
        Assert.That(Rule(notices, () => false).Refused(0), Is.False, "another field");
        Assert.That(Rule(notices, null).Refused(0), Is.False, "the Korean client");
        Assert.That(notices, Is.Empty);
    }

    static SkillTables Tables(string conditions) => new(JobTable.Empty, new SkillDataTable(() => new[]
    {
        XDocument.Parse($"<ms2><skill id=\"50\"><basic mainType=\"1\"/>{conditions}</skill></ms2>"),
    }, (e, name, _) => e.Elements(name).ToList(), gms2Rows: true));

    [Test]
    public void ASkillWithoutTheSurvivalMarkIsRefusedOnASurvivalField()
    {
        int Why(string attr, SlotField field)
        {
            var t = Tables($"<level value=\"1\"><beginCondition {attr}/></level>");
            var w = new SlotWorld { Tables = t, Jobs = new JobSystem(t), Level = 10, Hp = 100, Sp = 100, Ep = 100, Field = field };
            return CastGate.Condition(w, t.GetSkillData(50), 50, 0);
        }
        var survival = new SlotField { SurvivalRules = true };
        Assert.That(Why("", survival), Is.EqualTo(0x17));
        Assert.That(CastNotice.Of(0x17).Shows, Is.True, "the refusal says so");
        Assert.That(Why("allowMapleSurvival=\"1\"", survival), Is.Not.EqualTo(0x17), "a skill of the mode");
        Assert.That(Why("", new SlotField()), Is.Not.EqualTo(0x17), "another field");
    }

    [Test]
    public void EachLevelKeepsItsOwnSurvivalMark()
    {
        var d = Tables("<level value=\"1\"><beginCondition/></level><level value=\"2\"><beginCondition allowMapleSurvival=\"1\"/></level>").GetSkillData(50);
        Assert.That((d.ConditionAt(1).AllowMapleSurvival, d.ConditionAt(2).AllowMapleSurvival), Is.EqualTo((false, true)));
    }

    [Test]
    public void AnItemSkillAsksTheItemRule()
    {
        var d = SkillData.Load(XElement.Parse("<skill id=\"1001\"><basic/><level value=\"1\"/></skill>"), (e, n, _) => e.Elements(n).ToList());
        var asked = new List<int>();
        var w = new UseCheckWorld { ItemIdOfUid = uid => uid == 9 ? 20000001 : 0, SurvivalRefused = id => { asked.Add(id); return true; } };
        SkillUseCheck.Result Use(long uid) => SkillUseCheck.Check(new CastRecord { Skill = d, Level = d.GetLevelData(1), ItemUid = uid }, w, out _);
        Assert.That(Use(9), Is.EqualTo(SkillUseCheck.Result.Refused));
        Assert.That(asked, Is.EqualTo(new[] { 20000001 }));
        Assert.That((Use(0), Use(8)), Is.EqualTo((SkillUseCheck.Result.Ok, SkillUseCheck.Result.Ok)), "no item, or one not in the bag");
    }

    [Test]
    public void OnlyTheOwnSquadOnASquadFieldIsNotHostile()
    {
        Assert.That(SurvivalFieldRules.Hostile(SurvivalFieldRules.None, false), Is.False, "another field: the PvP rules decide");
        Assert.That(SurvivalFieldRules.Hostile(SurvivalFieldRules.Solo, sameParty: true), Is.True, "a party does not count alone");
        Assert.That(SurvivalFieldRules.Hostile(SurvivalFieldRules.Squad, sameParty: false), Is.True);
        Assert.That(SurvivalFieldRules.Hostile(SurvivalFieldRules.Squad, sameParty: true), Is.False);
        Assert.That(SurvivalFieldRules.SquadMate(SurvivalFieldRules.Squad, true), Is.True);
        Assert.That(SurvivalFieldRules.SquadMate(SurvivalFieldRules.Solo, true), Is.False);
    }
}
