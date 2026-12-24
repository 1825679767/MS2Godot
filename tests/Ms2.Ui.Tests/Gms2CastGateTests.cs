using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cast check of a GMS2 skill (CSkillSystem::CheckUse @gms 0x140c3eaa0, CheckConditions @gms 0x140c42c60, CheckCost
/// @gms 0x140c42680; skillsystem_gms2.cpp:277-960): each refusal, its notice, and which of two comes first. No data.
/// </summary>
public class Gms2CastGateTests
{
    const int Id = 50, MapId = 2000001, Item = 40400082;

    static List<XElement> Rows(XElement x, string n, string _) => x.Elements(n).ToList();

    static SkillLevelData Skill(string kinds = "type=\"0\" subType=\"1\"", string attr = "", string inside = "", string level = "", int id = Id) =>
        SkillData.Load(XElement.Parse($"<skill id=\"{id}\"><basic><kinds {kinds}/></basic><level value=\"1\"><beginCondition {attr}>{inside}</beginCondition>{level}</level></skill>"),
            Rows, gms2Row: true).GetLevelData(1);

    static SlotWorld World() => new()
    {
        Field = new SlotField { Id = MapId }, Level = 60, Hp = 100, MaxHp = 1000, Sp = 100, Ep = 100, Gender = 0,
    };

    static int Why(SkillLevelData lv, Action<SlotWorld> set = null, bool showError = false)
    {
        var w = World();
        set?.Invoke(w);
        return CastGate.Why(w, lv, castAllowed: true, showError: showError);
    }

    [Test]
    public void EachConditionRefusesWithItsNotice()
    {
        void Refused(int why, int notice, SkillLevelData lv, Action<SlotWorld> fail, Action<SlotWorld> pass = null)
        {
            Assert.That(Why(lv, fail), Is.EqualTo(why), $"reason {why:x}");
            Assert.That(Why(lv, pass), Is.Zero, $"passes, reason {why:x}");
            Assert.That((CastNotice.Of(why).Shows, CastNotice.Of(why).StringId), Is.EqualTo((notice != 0, notice)), $"notice of {why:x}");
        }
        var plain = Skill();
        Refused(CastGate.IsDead, 0x54, plain, w => w.IsDead = true);
        Refused(CastGate.NeedLevel, 0xe3, Skill(attr: "level=\"50\""), w => w.Level = 49);
        Refused(CastGate.NeedGender, 0x2d, Skill(attr: "gender=\"1\""), w => w.Gender = 0, w => w.Gender = 1);
        Refused(CastGate.NeedAchieve, 0x5a, Skill(inside: "<requireAchieveCodes id=\"23100005\"/><requireAchieveGrades grade=\"2\"/>"),
            w => w.AchieveCleared = (_, _) => false, w => w.AchieveCleared = (a, g) => (a, g) == (23100005, 2));
        Refused(CastGate.NeedTarget, 0x2e, Skill(attr: "target=\"1\""), w => w.HasTarget = _ => false, w => w.HasTarget = _ => true);
        Refused(0x13, 0x61, plain, w => w.CubeState = n => n == 2);
        Refused(0x14, 0x57, Skill(inside: "<requireEffect code=\"7\"/>"), null, w => w.HasEnabledEffect = e => e == 7);
        Refused(0x17, 0x53, Skill(inside: "<requireMapCodes code=\"9\"/>"), null, w => w.Field.Id = 9);
        Refused(0x17, 0x53, plain, w => w.Field.SurvivalRules = true);
        Refused(0x18, 0x59, Skill(inside: "<hasNotAdditionalEffectGroup id=\"9\"/>"), w => w.HasEnabledEffectGroup = g => g == 9);
        Refused(0x19, 0x59, plain, w => w.IsBattleRiding = true);
        Refused(0x1a, 0x59, Skill(attr: "onlyBattleRidingState=\"1\" allowBattleRidingState=\"1\""), null, w => w.IsBattleRiding = true);
        Refused(0xe, 0x59, Skill(level: "<glideProperty onGroundDisable=\"1\"/>"), w => w.GroundDistance = () => 99f, w => w.GroundDistance = () => 100f);
        Refused(0x1c, 0x45d, Skill(inside: "<weapon lh=\"0\" rh=\"30\"/>"), w => w.Weapon = (31, 0), w => w.Weapon = (30, 0));
        Refused(CastGate.HandDisabled, 0, Skill(inside: "<weapon lh=\"0\" rh=\"30\"/>"),
            w => { w.Weapon = (30, 0); w.ItemSlotDisabled = s => s == 5; }, w => w.Weapon = (30, 0));
        Refused(0x1f, 0x59, plain, w => w.SkillUseDisabled = id => id == Id);
        // too little sp to begin says "sp", as too little for the cost; the Korean gate says "stat"
        Refused(6, 0x47, Skill(inside: "<stat sp=\"50\"/>"), w => w.Sp = 49, w => w.Sp = 50);
        Refused(5, 0x30, Skill(inside: "<stat ep=\"10\"/>"), w => w.Ep = 9, w => w.Ep = 10);
        Refused(5, 0x30, Skill(inside: "<stat hp=\"1\"/>"), w => w.Hp = 0, w => w.Hp = 1);
    }

    [Test]
    public void AnUnknownGenderAndAWorldWithoutTrophiesPass()
    {
        Assert.That(Why(Skill(attr: "gender=\"1\""), w => w.Gender = -1), Is.Zero);
        Assert.That(Why(Skill(inside: "<requireAchieveCodes id=\"23100005\"/>")), Is.Zero);
    }

    [Test]
    public void AJobSkillIsForItsJobGroups()
    {
        var t = new SkillTables(JobTable.Empty, new SkillDataTable(() => [XDocument.Parse("<ms2/>")], Rows));
        Assert.That(Why(Skill(inside: "<job code=\"330\"/>"), w => w.Jobs = new JobSystem(t)), Is.EqualTo(CastGate.NeedJob));
        Assert.That(CastNotice.Of(CastGate.NeedJob).StringId, Is.EqualTo(0x2f));
        Assert.That(Why(Skill(inside: "<job code=\"0\"/>"), w => w.Jobs = new JobSystem(t)), Is.Zero);
    }

    [Test]
    public void ANeededItemMustBeInTheBagInItsRarity()
    {
        var lv = Skill(inside: $"<item id=\"{Item}\" count=\"2\" rank=\"3\"/>");
        void Bag(SlotWorld w, params (int Rarity, int Amount)[] items)
        {
            w.ItemData = id => id == Item ? new ItemData { Type = 5 } : null;
            w.TabOf = _ => 0;
            w.Inventory = items.Select((i, n) => new EquipItem { Id = Item, Uid = n + 1, Rarity = (byte)i.Rarity, Amount = i.Amount }).ToList();
        }
        Assert.That(Why(lv), Is.EqualTo(CastGate.NeedItem));
        Assert.That(Why(lv, w => Bag(w, (3, 1), (4, 5))), Is.EqualTo(CastGate.NeedItem), "one of its rarity");
        Assert.That(Why(lv, w => Bag(w, (3, 1), (3, 1))), Is.Zero);
        Assert.That(Why(Skill(inside: $"<item id=\"{Item}\" count=\"2\"/>"), w => Bag(w, (3, 1), (4, 1))), Is.Zero, "no rank: any rarity");
        Assert.That(CastNotice.Of(CastGate.NeedItem).Shows, Is.False);
    }

    [Test]
    public void ACubeThatForbidsSkillsLetsFreeSkillsEmotionsAndClimbingPass()
    {
        void Cube(SlotWorld w) => w.CubeState = n => n == 2;
        Assert.That(Why(Skill(), Cube), Is.EqualTo(0x13));
        Assert.That(Why(Skill("type=\"0\" subType=\"6\" state=\"gosSwimDash\""), Cube), Is.EqualTo(0x13), "a swim dash is no free skill");
        Assert.That(Why(Skill("type=\"3\" subType=\"0\""), Cube), Is.Zero, "free");
        Assert.That(Why(Skill("type=\"0\" subType=\"0\" emotionType=\"1\" emotion=\"hello\""), Cube), Is.Zero, "an emotion");
    }

    /// <summary>The kinds a field or an effect forbids are the file's own subType (GetSkillUseDisableMask &amp; (1 &lt;&lt; subType)).</summary>
    [Test]
    public void AForbiddenKindIsTheFilesSubType()
    {
        for (int sub = 0; sub < 10; sub++)
        {
            var lv = Skill($"type=\"0\" subType=\"{sub}\"");
            for (int bit = 0; bit < 10; bit++)
            {
                int want = bit == sub ? 0x1e : 0;
                Assert.That(Why(lv, w => { w.Field.SkillUseDisableMask = 1u << bit; w.HeldItemSkill = Id; }), Is.EqualTo(want), $"field, kind {sub} bit {bit}");
                Assert.That(Why(lv, w => { w.BuffSkillMask = 1u << bit; w.HeldItemSkill = Id; }), Is.EqualTo(want), $"effect, kind {sub} bit {bit}");
            }
        }
        Assert.That((CastNotice.Of(0x1e).StringId, CastNotice.Of(0x1e).Sound), Is.EqualTo((0x59, CastNotice.Of(0x1f).Sound)));
    }

    [Test]
    public void TheEarlierConditionNamesTheRefusal()
    {
        var lv = Skill(attr: "level=\"50\" gender=\"1\" target=\"1\"", inside: "<requireEffect code=\"7\"/><requireMapCodes code=\"9\"/>"
            + "<requireAchieveCodes id=\"1\"/><stat sp=\"50\"/><weapon lh=\"0\" rh=\"30\"/>");
        var w = World();
        w.IsDead = true;
        w.CubeState = n => n == 2;
        w.Level = 1;
        w.AchieveCleared = (_, _) => false;
        w.IsBattleRiding = true;
        w.Sp = 0;
        w.HasTarget = _ => false;
        w.Field.SkillUseDisableMask = 1u << 1;
        var fixes = new (int Why, Action Fix)[]
        {
            (CastGate.IsDead, () => w.IsDead = false), (0x13, () => w.CubeState = _ => false), (CastGate.NeedLevel, () => w.Level = 50),
            (CastGate.NeedGender, () => w.Gender = 1), (0x14, () => w.HasEnabledEffect = _ => true), (0x17, () => w.Field.Id = 9),
            (CastGate.NeedAchieve, () => w.AchieveCleared = (_, _) => true), (0x19, () => w.IsBattleRiding = false), (6, () => w.Sp = 100),
            (CastGate.NeedTarget, () => w.HasTarget = _ => true), (0x1c, () => w.Weapon = (30, 0)), (0x1e, () => w.Field.SkillUseDisableMask = 0),
        };
        foreach (var (why, fix) in fixes)
        {
            Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(why));
            fix();
        }
        Assert.That(CastGate.Why(w, lv, true), Is.Zero);
    }

    const string Cost = "<consume><stat sp=\"20\" ep=\"30\"/></consume>";

    [Test]
    public void TheCostIsAskedInTheStatsOrder()
    {
        var lv = Skill(level: Cost);
        Assert.That((lv.Sp, lv.Ep), Is.EqualTo((20, 30)));
        Assert.That(Why(lv, w => { w.Sp = 0; w.Ep = 0; }), Is.EqualTo(6), "sp before ep");
        Assert.That(Why(lv, w => w.Ep = 29), Is.EqualTo(7));
        Assert.That(Why(lv, w => { w.Field.UseEPSkill = false; w.Sp = 0; }), Is.EqualTo(3), "a field without ep skills first");
        Assert.That(Why(lv), Is.Zero);
    }

    /// <summary>spConsumeChangeHpRate: the sp cost is paid from the hp, one more than the share, and the sp held is not asked.</summary>
    [Test]
    public void ASpCostChangedToHpAsksTheHp()
    {
        var lv = Skill(level: Cost);
        void Rate(SlotWorld w, long hp) { w.SpConsumeChangeHpRate = () => 0.2f; w.Sp = 0; w.Hp = hp; }
        // 1000 * (20 * 0.2) * 0.01 = 40
        Assert.That(Why(lv, w => Rate(w, 40)), Is.EqualTo(CastGate.NotEnoughHp));
        Assert.That(Why(lv, w => Rate(w, 41)), Is.Zero);
        Assert.That(Why(lv, w => { Rate(w, 41); w.Ep = 0; }), Is.EqualTo(7), "the ep is still asked");
        Assert.That(CastNotice.Of(CastGate.NotEnoughHp).Shows, Is.False);
    }

    /// <summary>CheckUse asks the cooldown before any condition; the cost check asks it again only with errors shown.</summary>
    [Test]
    public void TheCooldownComesBeforeTheConditions()
    {
        int Check(bool ui, bool showError, bool allowed, float left)
        {
            var w = World();
            w.CooldownRemain = (_, _) => left;
            w.Level = 1;
            var c = new CastWorld { ShowError = showError, CastAllowed = allowed, GameTime = 100 };
            return SkillCast.Check(w, c, Skill(attr: $"level=\"50\" useCoolDownShowUI=\"{(ui ? 1 : 0)}\""), new CastRequest(Id, 1, 0, 0) { HasSequence = false });
        }
        Assert.That(Check(true, true, true, 3f), Is.EqualTo(2));
        Assert.That(Check(true, false, true, 3f), Is.EqualTo(2), "errors shown or not");
        Assert.That(Check(false, true, false, 3f), Is.EqualTo(0x23));
        Assert.That(Check(false, true, true, 3f), Is.EqualTo(CastGate.NeedLevel), "a queued cast goes on to the conditions");
        Assert.That(Check(true, true, true, 0f), Is.EqualTo(CastGate.NeedLevel));

        var shown = Skill(attr: "useCoolDownShowUI=\"1\"");
        Assert.That(Why(shown, w => w.CooldownRemain = (_, _) => 3f, showError: true), Is.EqualTo(2));
        Assert.That(Why(shown, w => w.CooldownRemain = (_, _) => 3f), Is.Zero);
    }

    [Test]
    public void AHeldItemsSkillNeedsThatItem()
    {
        var lv = Skill("type=\"0\" subType=\"4\"");
        int Check(int held) => SkillCast.Check(new SlotWorld { Field = new SlotField(), Hp = 1, HeldItemSkill = held }, new CastWorld { GameTime = 100 },
            lv, new CastRequest(Id, 1, 0, 0) { HasSequence = false });
        Assert.That((Check(0), Check(Id)), Is.EqualTo((0x21, 0)));
    }

    /// <summary>A glide asks the field, not a glide item; a GM's own glide passes everywhere.</summary>
    [Test]
    public void AGlideAsksTheField()
    {
        const string glide = "type=\"3\" subType=\"7\" state=\"gosGlide\"";
        Assert.That(Why(Skill(glide)), Is.EqualTo(0xf));
        Assert.That(Why(Skill(glide), w => w.Field.CheckFly = true), Is.Zero);
        Assert.That(Why(Skill(glide), w => w.GmLevel = 0x32), Is.EqualTo(0xf));
        Assert.That(Why(Skill(glide, id: 19900011), w => w.GmLevel = 0x32), Is.Zero);
        void Survival(SlotWorld w) { w.Field.CheckFly = true; w.Field.MapType = 3; w.CubeState = n => n == 6; }
        Assert.That((Why(Skill(glide), Survival, true), Why(Skill(glide), Survival)), Is.EqualTo((0xf, 0)), "asked only with errors shown");
    }

    /// <summary>The target a skill needs is looked for with its castTarget kind in attack 0's area
    /// (FUN_1417e93a0(owner, skill, level, 1, 0)).</summary>
    [Test]
    public void ANeededTargetIsOfTheCastTargetKind()
    {
        static HitCandidate Mob(float y) => new()
        {
            Id = 2, Position = new Vector3(0, y, 0), Body = SkillHit.PlayerBody(new Vector3(0, y, 0), 0), Kind = HitKind.Npc, Team = 0, Hp = 1, HpMax = 1,
        };
        var owner = new HitCandidate { Id = 1, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1, HpMax = 1 };
        bool Has(int castTarget, float y, int include = 0)
        {
            var lv = Skill(level: $"<motion><attack point=\"a\"><range includeCaster=\"{include}\" rangeType=\"cylinder\" distance=\"300\" height=\"300\" applyTarget=\"1\" castTarget=\"{castTarget}\"/></attack></motion>");
            Assert.That(lv.Motions[0].Attacks[0].Range.CastTarget, Is.EqualTo(castTarget));
            return SkillAttackFire.HasCastTarget(lv, Vector3.Zero, 0, new[] { owner, Mob(y) }, () => 0, new(), new());
        }
        Assert.That((Has(1, 100), Has(1, 2000), Has(0, 100)), Is.EqualTo((true, false, false)), "in reach, out of reach, no kind");
        Assert.That((Has(2, 2000, include: 1), Has(2, 2000), Has(0, 2000, include: 1)), Is.EqualTo((true, false, false)),
            "the caster counts when the range takes them and the kind is a friend");
    }

    /// <summary>CheckRemapped (skillsystem_gms2.cpp:237-248): the running cast's output skill is checked at the pressed skill's
    /// level, or the highest it has below, and need not be learnt.</summary>
    [Test]
    public void TheNextComboStepIsCheckedAtThePressedSkillsLevel()
    {
        string Row(int id, string levels) => $"<skill id=\"{id}\"><basic><kinds type=\"0\" subType=\"1\"/></basic>{levels}</skill>";
        string Level(int value, int need) => $"<level value=\"{value}\"><beginCondition level=\"{need}\"/><combo inputSkill=\"50\" outputSkill=\"51\"/></level>";
        var t = new SkillTables(JobTable.Empty, new SkillDataTable(() => [XDocument.Parse("<ms2>"
            + Row(50, Level(1, 1) + Level(2, 1) + Level(3, 1)) + Row(51, Level(1, 70) + Level(2, 10)) + "</ms2>")], Rows, gms2Rows: true));
        var w = World();
        w.Tables = t;
        w.Jobs = new JobSystem(t);
        int Step(int level) => CastGate.Why(w, t.Skills.GetSkillLevelData(50, (ushort)level), castAllowed: true);
        Assert.That((Step(1), Step(3)), Is.EqualTo((0, 0)), "no cast runs");
        w.RunningLevel = () => t.Skills.GetSkillLevelData(50, 1);
        Assert.That((Step(1), Step(2), Step(3)), Is.EqualTo((CastGate.NeedLevel, 0, 0)), "level 1 of the next step needs 70");
    }

    /// <summary>The slots ask the check for every skill each frame.</summary>
    [Test]
    public void ThePerFrameCheckAllocatesNothing()
    {
        var lv = Skill(attr: "level=\"50\" target=\"1\" sp=\"10\"", inside: "<requireEffect code=\"7\"/><requireMapCodes code=\"2000001\"/>"
            + "<hasNotAdditionalEffectGroup id=\"9\"/><requireAchieveCodes id=\"23100005\"/><requireAchieveGrades grade=\"2\"/><weapon lh=\"0\" rh=\"30\"/>");
        var w = World();
        w.HasEnabledEffect = e => e == 7;
        w.HasEnabledEffectGroup = _ => false;
        w.AchieveCleared = (_, _) => true;
        w.HasTarget = _ => true;
        w.Weapon = (30, 0);
        Assert.That(CastGate.Why(w, lv, true), Is.Zero, "every condition is read");

        long Window()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) CastGate.Why(w, lv, true);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.LessThan(512), "100000 checks");
    }
}

/// <summary>Every skill level of the data set against the gate: a world that meets all its conditions casts it.</summary>
[DataFixture]
public class CastGateDataTests
{
    /// <summary>A skill that depends on the weapon is the own normal attack (SkillDataTable::GetWeaponSkillId @gms 0x140463cb0)
    /// for an item's skill, a cast by id and a key; every other skill is itself. The GMS2 data has three, the KMS data none.</summary>
    [Test]
    [GameData]
    public void ASkillThatDependsOnTheWeaponIsTheNormalAttack()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        const uint Normal = 10700252;
        var w = new SlotWorld { Tables = t, NormalAttackSkill = (int)Normal };
        var changed = t.Skills.Values.Select(d => d.Id).Where(id => w.WeaponSkill(id) != id).Order().ToList();
        Assert.That(changed, Is.EqualTo(DataSets.Name == "gms2" ? new uint[] { 1, 10300179, 10300184 } : Array.Empty<uint>()));
        Assert.That(changed.All(id => w.WeaponSkill(id) == Normal));
        w.HasPc = false;
        Assert.That(changed.All(id => w.WeaponSkill(id) == id), "no own pc");
    }

    /// <summary>A cube that forbids skills, over every skill: the global client lets only free skills (kinds type 3), emotions and
    /// climbing (state 0x1d) pass, so a normal attack, an object weapon's skill and a swim dash are refused; the KMS client
    /// refuses its book kinds (SkillData::FUN_1407e9f30).</summary>
    [Test]
    [GameData]
    public void ACubeThatForbidsSkillsRefusesEveryOtherKind()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        bool gms2 = DataSets.Name == "gms2";
        int refused = 0, passed = 0, normalAttacks = 0;
        var wrong = new List<string>();
        foreach (var d in t.Skills.Values)
        {
            if (d.Levels.MinBy(l => l.Level) is not { } lv) continue;
            var c = lv.Condition;
            SlotWorld World(bool cube) => new()
            {
                Tables = t, Field = new SlotField { CheckFly = true, CheckClimb = true, ShadowContinent = 1, Id = c.RequireMapCodes.Count != 0 ? (int)c.RequireMapCodes[0] : 2000001 },
                Level = 99, HasEnabledEffect = _ => true, IsBattleRiding = c.OnlyBattleRidingState, HeldItemSkill = (int)d.Id,
                Hp = 100000, Sp = 100000, Ep = 100000, Meso = long.MaxValue, CubeState = n => cube && n == 2,
                Weapon = d.Weapons.Count != 0 ? (d.Weapons[0].RightHand, d.Weapons[0].LeftHand) : null,
            };
            int open = CastGate.Why(World(false), lv, true), closed = CastGate.Why(World(true), lv, true);
            bool forbidden = gms2 ? d.Gms2Type != 3 && !d.IsEmotion && d.ActionKind != 0x1d : JobSystem.IsBookSkillKind(d);
            if (closed != (forbidden ? 0x13 : open)) wrong.Add($"{d.Id}: {closed:x} with the cube, {open:x} without");
            if (forbidden) refused++; else passed++;
            if (gms2 && forbidden && d.Gms2SubType == 1) normalAttacks++;
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
        Assert.That(refused, Is.GreaterThan(1000));
        Assert.That(passed, Is.GreaterThan(100));
        if (gms2) Assert.That(normalAttacks, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void EveryLevelPassesInAWorldThatMeetsItsConditions()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        bool gms2 = DataSets.Name == "gms2";
        int levels = 0, needItems = 0, needJobs = 0, needTrophies = 0, needTargets = 0, onGround = 0;
        var wrong = new List<string>();
        foreach (var d in t.Skills.Values)
        {
            Assert.That(d.IsGms2Row, Is.EqualTo(gms2));
            Assert.That(d.DisableBit, Is.EqualTo(1u << (gms2 ? d.Gms2SubType : d.MainType)), $"{d.Id}");
            if (!gms2) continue;
            // free skills with sub type 2 (three) have no Korean kind
            if (d.IsItemKind != (d.Gms2NotBookKind == true && !d.IsEmotion && d.Gms2SubType != 2)) wrong.Add($"{d.Id}: item kind {d.IsItemKind}, main type {d.MainType}");
            foreach (var lv in d.Levels)
            {
                levels++;
                var c = lv.Condition;
                var w = new SlotWorld
                {
                    Tables = t, Field = new SlotField { CheckFly = true, ShadowContinent = 1, Id = c.RequireMapCodes.Count != 0 ? (int)c.RequireMapCodes[0] : 2000001 },
                    Level = c.Level, Gender = c.Gender == 2 ? 0 : c.Gender, IsBattleRiding = c.OnlyBattleRidingState, HasEnabledEffect = _ => true,
                    AchieveCleared = (_, _) => true, HasTarget = _ => true, HeldItemSkill = (int)d.Id, Meso = lv.Meso, Hp = Math.Max(1, c.Hp),
                    Sp = Math.Max(c.Sp, lv.Sp), Ep = Math.Max(c.Ep, lv.Ep), Weapon = d.Weapons.Count != 0 ? (d.Weapons[0].RightHand, d.Weapons[0].LeftHand) : null,
                };
                int want = c.Jobs.Count != 0 ? CastGate.NeedJob : c.Items.Count != 0 ? CastGate.NeedItem : 0;
                int why = CastGate.Why(w, lv, true);
                if (why != want) wrong.Add($"{d.Id}/{lv.Level}: {why:x}, not {want:x}");
                if (c.Items.Count != 0) needItems++;
                if (c.Jobs.Count != 0) needJobs++;
                if (lv.OnGroundDisable)
                {
                    onGround++;
                    w.Grounded = () => true;
                    if (c.Items.Count == 0 || CastGate.Why(w, lv, true) != 0xe) wrong.Add($"{d.Id}/{lv.Level}: cast on the ground");
                    w.Grounded = () => false;
                }
                if (want != 0) continue;
                if (c.Achieves.Count != 0) { needTrophies++; w.AchieveCleared = (_, _) => false; if (CastGate.Why(w, lv, true) != CastGate.NeedAchieve) wrong.Add($"{d.Id}/{lv.Level}: trophy"); w.AchieveCleared = null; }
                if (c.Target) { needTargets++; w.HasTarget = _ => false; if (CastGate.Why(w, lv, true) != CastGate.NeedTarget) wrong.Add($"{d.Id}/{lv.Level}: target"); w.HasTarget = null; }
                w.Field.SkillUseDisableMask = 1u << d.Gms2SubType;
                if (CastGate.Why(w, lv, true) != 0x1e) wrong.Add($"{d.Id}/{lv.Level}: forbidden kind");
            }
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
        if (!gms2) return;
        Assert.That(levels, Is.GreaterThan(20000));
        Assert.That((needJobs, onGround), Is.EqualTo((1, 5)), "99999870; the five glides");
        Assert.That(new[] { needItems, needTrophies, needTargets }, Has.All.GreaterThan(0));
    }
}
