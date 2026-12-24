using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The own cast request path (CKeyTable::GetSkillIdByKey, CSkillSystem::FUN_141764e30 / CreateSkillRecord /
/// FUN_141769b70) and the cast's cooldown key (SkillLevelData::GetMotionKey) over hand-made skill rows.</summary>
public class SkillCastTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    static SkillTables Skills(params string[] skills)
    {
        var doc = XDocument.Parse("<ms2>" + string.Concat(skills) + "</ms2>");
        return new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels));
    }

    // main type 1 is not a book skill kind, so JobSystemCli gives it level 1 without a book entry
    const string Attack = "<skill id=\"100\"><basic mainType=\"1\"><kinds jump=\"101\"/>"
        + "<stateAttr autoTargeting=\"1\" autoTargetingType=\"2\" moveType=\"1\"/>"
        + "<autoTargeting autoTargetingMaxDegree=\"60\" autoTargetingMaxDistance=\"300\" autoTargetingMaxHeight=\"150\" autoTargetUseMove=\"1\"/>"
        + "</basic><level value=\"1\" sp=\"3\"><motion sequenceName=\"Attack_01\"/><motion sequenceName=\"Attack_02\" sequenceSpeed=\"1.5\" movetype=\"2\"/></level></skill>";
    const string JumpAttack = "<skill id=\"101\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"Jump_Attack\"/></level></skill>";
    // a skill that falls back to the normal attack when sp runs short (useDefaultSkill)
    const string Costly = "<skill id=\"300\"><basic mainType=\"1\"><stateAttr useDefaultSkill=\"1\"/></basic>"
        + "<level value=\"1\" sp=\"50\"><motion sequenceName=\"Big\"/></level></skill>";
    // no sequence: the cast reuse window applies
    const string Instant = "<skill id=\"400\"><basic mainType=\"1\"/><level value=\"1\"/></skill>";

    // continue skills (kinds continue): moveType 0 and 2
    const string Continue0 = "<skill id=\"500\"><basic mainType=\"1\"><kinds continue=\"1\"/></basic><level value=\"1\"><motion sequenceName=\"Spin\"/></level></skill>";
    const string Continue2 = "<skill id=\"501\"><basic mainType=\"1\"><kinds continue=\"1\"/><stateAttr moveType=\"2\"/></basic><level value=\"1\"><motion sequenceName=\"Spin\"/></level></skill>";

    static SlotWorld World(SkillTables t) => new()
    {
        Tables = t, Jobs = new JobSystem(t), Level = 10, Hp = 100, Sp = 10, Ep = 100, Field = new SlotField(),
    };

    static CastRequest Req(uint id, bool seq = true) => new(id, 1, 77, 5000) { HasSequence = seq };

    /// <summary>A double-clicked bag item's skill (inventory.cpp:1379-1397) is CreateSkillRecord only: a refusal gives nothing
    /// where the quick slot chain (FUN_141764e30) casts the useDefaultSkill fallback; a cast carries the item uid at level 1.</summary>
    [Test]
    public void ABagItemSkillHasNoDefaultSkillFallback()
    {
        var w = World(Skills(Attack, JumpAttack, Costly));
        var c = new CastWorld();
        Assert.That(SkillCast.Request(w, c, Req(300), _ => 100).Record?.Skill.Id, Is.EqualTo(100u), "the quick slot chain falls back");
        var res = SkillCast.ItemRequest(w, c, new CastRequest(0, 0, 78, 5000), 300, 0x99);
        Assert.That(res.Record, Is.Null);
        Assert.That(res.Why, Is.Not.Zero, "the sp refusal itself");

        var r = SkillCast.ItemRequest(w, c, new CastRequest(0, 0, 79, 5000), 100, 0x99).Record;
        Assert.That(r, Is.Not.Null);
        Assert.That((r.Skill.Id, r.Level.Level, r.ItemUid), Is.EqualTo((100u, (ushort)1, 0x99L)));
        Assert.That(SkillCast.ItemRequest(w, c, new CastRequest(0, 0, 80, 5000), 999, 0x99).Record, Is.Null, "no level 1 row");
    }

    /// <summary>The pet's auto potion's record (CPetInventory::UseItemSkill, petmanager.cpp:644-667; Unk_Inventory::FUN_140a63000,
    /// inventory.cpp:1333-1352): a consumable's item skill at level 1 with the row's sequence flag, the item uid and itemUse set
    /// (the record's m_bStorageItem, so vfunc_102 finds a pet bag item), no skill swap; a non-consumable or a skill with no level 1
    /// row gives nothing.</summary>
    [Test]
    public void AConsumablesUseByIdSetsItemUseOnItsLevel1Record()
    {
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld();
        var potion = new Ms2.Ui.Items.ItemData { Type = 2, SkillId = 100, SkillLevel = 3 };
        var r = SkillCast.ConsumableRequest(w, c, new CastRequest(0, 0, 81, 5000), potion, 0x77).Record;
        Assert.That(r, Is.Not.Null);
        Assert.That((r.Skill.Id, r.Level.Level, r.ItemUid, r.Flag, r.HasSequence), Is.EqualTo((100u, (ushort)1, 0x77L, true, true)));
        Assert.That(SkillCast.ConsumableRequest(w, c, new CastRequest(0, 0, 83, 5000), new Ms2.Ui.Items.ItemData { Type = 5, SkillId = 100 }, 0x77).Record,
            Is.Null, "not a consumable (FUN_14053d270)");
        Assert.That(SkillCast.ConsumableRequest(w, c, new CastRequest(0, 0, 84, 5000), new Ms2.Ui.Items.ItemData { Type = 2, SkillId = 999 }, 0x77).Record,
            Is.Null, "no level 1 row");
        Assert.That(SkillCast.ItemRequest(w, c, new CastRequest(0, 0, 85, 5000), 100, 0x77).Record?.Flag, Is.False, "a double-clicked bag item's record has no itemUse");
    }

    /// <summary>MyPC::FUN_141525480 (mypc.cpp:2379-2388), the emotion and action windows' cast, is CreateSkillRecord only, with
    /// the caller's remap as m_b38: with remap 0 a level with a sequence name is refused by FUN_141769b70's first test
    /// (skillslot.cpp:3011-3012) where the quick slot chain's request casts it, and a refusal has no useDefaultSkill fallback
    /// (no FUN_141764e30). The level is the book's (GetSkillLevel, 1 without a row).</summary>
    [Test]
    public void AnOwnUseByIdIsCreateSkillRecordWithTheCallersRemap()
    {
        var w = World(Skills(Attack, JumpAttack, Costly, SeqEmotion));
        var c = new CastWorld();
        Assert.That(SkillCast.Request(w, c, Req(90000001), _ => 100).Record, Is.Not.Null, "the quick slot chain casts it");
        var seq = SkillCast.OwnUse(w, c, new CastRequest(0, 0, 81, 5000), 90000001, false);
        Assert.That((seq.Record, seq.Why), Is.EqualTo(((CastRecord)null, 1)), "remap 0 against a sequence");

        var r = SkillCast.OwnUse(w, c, new CastRequest(0, 0, 82, 5000), 100, true).Record;
        Assert.That(r, Is.Not.Null);
        Assert.That((r.Skill.Id, r.Level.Level, r.HasSequence, r.CastId), Is.EqualTo((100u, (ushort)1, true, 82L)));

        Assert.That(SkillCast.Request(w, c, Req(300), _ => 100).Record?.Skill.Id, Is.EqualTo(100u), "the quick slot chain falls back");
        var cost = SkillCast.OwnUse(w, c, new CastRequest(0, 0, 83, 5000), 300, true);
        Assert.That(cost.Record, Is.Null, "no fallback");
        Assert.That(cost.Why, Is.Not.Zero, "the sp refusal itself");
    }

    /// <summary>FUN_14092f4e0's job branch (unit_14092f420_accountsessionstate.cpp:320-331): a learnt skill casts through
    /// FUN_141525480 with its level's HasSequenceName as the remap, so a keyless click of a sequence skill casts and one of an
    /// instant skill casts too; a skill the book has not learnt does nothing.</summary>
    [Test]
    public void AClickedJobSkillTakesItsLevelsSequenceAsTheRemap()
    {
        var w = World(Skills(Attack, Instant));
        Assert.That(QuickSlotEdit.JobSkillUse(w, 100, out bool seqRemap) && seqRemap, Is.True);
        Assert.That(QuickSlotEdit.JobSkillUse(w, 400, out bool instantRemap) && !instantRemap, Is.True);
        Assert.That(QuickSlotEdit.JobSkillUse(w, 999, out _), Is.False, "no such skill");
        var c = new CastWorld();
        Assert.That(SkillCast.OwnUse(w, c, new CastRequest(0, 0, 84, 5000), 100, seqRemap).Record, Is.Not.Null);
    }

    // a potion skill (main type 3) listing recovery effects in order: 900 heals hp, 901 sp, 902 ep, 903 nothing
    const string Potion = "<skill id=\"700\"><basic mainType=\"3\"/><level value=\"1\">"
        + "<actionAdditional additionalID=\"903\" level=\"1\"/><actionAdditional additionalID=\"901\" level=\"1\"/>"
        + "<actionAdditional additionalID=\"900\" level=\"1\"/><motion sequenceName=\"Drink\"/></level></skill>"
        + "<skill id=\"701\"><basic mainType=\"3\"/><level value=\"1\"><actionAdditional additionalID=\"902\" level=\"1\"/><motion sequenceName=\"Drink\"/></level></skill>"
        + "<skill id=\"702\"><basic mainType=\"3\"/><level value=\"1\"><actionAdditional additionalID=\"900\" level=\"1\"/><motion sequenceName=\"Drink\"/></level></skill>";

    static AdditionalLevelData Effect(string body) => AdditionalData.Load(
        XElement.Parse("<additional id=\"1\"><level level=\"1\">" + body + "</level></additional>"), _ => true).GetLevel(1);

    static SlotWorld PotionWorld(long hp, long maxHp, long sp = 10, long maxSp = 100, long ep = 5, long maxEp = 100)
    {
        var effects = new Dictionary<uint, AdditionalLevelData>
        {
            [900] = Effect("<Recovery hpRate=\"0.5\"/>"),
            [901] = Effect("<Recovery spValue=\"30\"/>"),
            [902] = Effect("<Recovery epRate=\"0.25\"/>"),
            [903] = Effect("<Basic durationTick=\"1000\"/>"),
        };
        var w = World(Skills(Potion));
        w.Hp = hp; w.MaxHp = maxHp; w.Sp = sp; w.MaxSp = maxSp; w.Ep = ep; w.MaxEp = maxEp;
        w.AdditionalLevel = (id, _) => effects.GetValueOrDefault(id);
        return w;
    }

    /// <summary>skillslot.cpp:3061-3081: an item skill whose first recovering effect heals a pool that is already full is refused
    /// with 8 (hp) / 9 (sp) / 10 (ep), and nothing is sent; one with room casts.</summary>
    [Test]
    public void APotionAtAFullPoolIsRefusedPerPool()
    {
        var c = new CastWorld();
        var full = SkillCast.ItemRequest(PotionWorld(100, 100), c, new CastRequest(0, 0, 1, 5000), 702, 0x99);
        Assert.That((full.Record, full.Why), Is.EqualTo(((CastRecord)null, 8)), "hp full");
        var room = SkillCast.ItemRequest(PotionWorld(99, 100), c, new CastRequest(0, 0, 2, 5000), 702, 0x99);
        Assert.That((room.Record != null, room.Why), Is.EqualTo((true, 0)), "hp has room");

        var spFull = SkillCast.ItemRequest(PotionWorld(100, 100, sp: 100), c, new CastRequest(0, 0, 3, 5000), 700, 0x99);
        Assert.That(spFull.Why, Is.EqualTo(9), "in the list order: 903 heals nothing, 901 heals sp (full) before the hp effect");
        var bothRoom = SkillCast.ItemRequest(PotionWorld(99, 100, sp: 70), c, new CastRequest(0, 0, 4, 5000), 700, 0x99);
        Assert.That((bothRoom.Record != null, bothRoom.Why), Is.EqualTo((true, 0)), "both recovered pools have room");
        var laterFull = SkillCast.ItemRequest(PotionWorld(100, 100, sp: 70), c, new CastRequest(0, 0, 7, 5000), 700, 0x99);
        Assert.That(laterFull.Why, Is.EqualTo(8), "the loop goes on past an effect with room to a later full one");

        var epFull = SkillCast.ItemRequest(PotionWorld(1, 100, ep: 100), c, new CastRequest(0, 0, 5, 5000), 701, 0x99);
        Assert.That(epFull.Why, Is.EqualTo(10));
        var unfed = SkillCast.ItemRequest(World(Skills(Potion)), c, new CastRequest(0, 0, 6, 5000), 702, 0x99);
        Assert.That(unfed.Record, Is.Not.Null, "a world without a max never refuses");
    }

    // a potion skill of main type 5, the type the home's potion row (kind 4) blocks
    const string HomePotion = "<skill id=\"710\"><basic mainType=\"5\"/><level value=\"1\"><motion sequenceName=\"Drink\"/></level></skill>";

    /// <summary>skillslot.cpp:3050-3053: a main type 5 skill is refused with 0x12 (notice 0x528) while the home's row 4 holds for the own
    /// pc (CubeMapInformationService::FUN_1410c3cd0): level 0 for everyone, 1 for everyone but the owner, 2 for everyone but the owner and
    /// the owner's party. The rows are the packets' (ResponseCube 0x2a / 0x2b) and the cube map's, one store.</summary>
    [Test]
    public void AHomePotionRowRefusesTheCastByLevelOwnerAndParty()
    {
        const long owner = 99, me = 5, friend = 77;
        var map = new Ms2.Net.CubeMapInfo();
        map.Apply(new LoadUgcMap(0, 7, new UgcMapHome(owner, "", "", 0, 0, 0, 0, 0, 0, 10, 5, 0, 0, 0,
            new (bool, byte)[0], new UgcMapLayout[0], new UgcMapLayout[0])));
        var rows = new HomeOptionRows(map);
        var potion = Skills(HomePotion);
        int n = 0;
        int Cast(long account, Func<long, bool> party)
        {
            var w = World(potion);
            w.CubeState = kind => map.PermissionApplies(kind, account, true, party);
            var res = SkillCast.ItemRequest(w, new CastWorld(), new CastRequest(0, 0, ++n, 5000), 710, 0x99);
            Assert.That(res.Record == null, Is.EqualTo(res.Why != 0), "a refusal sends nothing");
            return res.Why;
        }
        Func<long, bool> noParty = _ => false, withOwner = a => a == owner;

        Assert.That(Cast(me, noParty), Is.Zero, "the row is off");
        rows.Apply(new ResponseCubeRowSwitch(4, true));
        Assert.That(Cast(me, noParty), Is.EqualTo(0x12), "on, level 0: everyone");
        Assert.That(Cast(owner, noParty), Is.EqualTo(0x12), "on, level 0: the owner too");
        Assert.That(CastNotice.Of(0x12).StringId, Is.EqualTo(0x528));

        rows.Apply(new ResponseCubeRowLevel(4, 1));
        Assert.That(Cast(owner, noParty), Is.Zero, "level 1: the owner casts");
        Assert.That(Cast(me, withOwner), Is.EqualTo(0x12), "level 1: a party member of the owner is refused");
        Assert.That(Cast(friend, noParty), Is.EqualTo(0x12));

        rows.Apply(new ResponseCubeRowLevel(4, 2));
        Assert.That(Cast(owner, noParty), Is.Zero, "level 2: the owner casts");
        Assert.That(Cast(me, withOwner), Is.Zero, "level 2: the owner's party casts");
        Assert.That(Cast(me, noParty), Is.EqualTo(0x12), "level 2: anyone else is refused");

        rows.Apply(new ResponseCubeRowSwitch(4, false));
        Assert.That(Cast(me, noParty), Is.Zero, "off again");

        // another kind's row does not touch the potion cast
        rows.Apply(new ResponseCubeRowSwitch(2, true));
        Assert.That(Cast(me, noParty), Is.Zero);
    }

    [Test]
    public void TheCooldownKeyIsTheTargetingKeyCombinedWithTheMotion()
    {
        var lv = Skills(Attack).GetSkillData(100).GetLevelData(1);
        Assert.That(lv.Skill.TargetingKey, Is.EqualTo(60381815085UL),
            "1 + 150<<1 + 300<<11 + 60<<22 + 2<<32 + 1<<34 + 1<<35");
        Assert.That(lv.Motions[0].MoveKey, Is.EqualTo(100UL), "movetype 0, sequenceSpeed 1");
        Assert.That(lv.Motions[1].MoveKey, Is.EqualTo(2198UL), "2 << 10 + 1.5 * 100");
        Assert.That(lv.MotionKey(0), Is.EqualTo(0x389eb5b7c85UL));
        Assert.That(lv.MotionKey(1), Is.EqualTo(0x389eb5b44f7UL));
        Assert.That(lv.MotionKey(2), Is.EqualTo(0UL), "past the level's motions");
    }

    [Test]
    public void TheAttackKeyGivesTheWeaponsNormalAttack()
    {
        var table = WeaponActionTable.Load(XDocument.Parse(
            "<ms2><weapon rh=\"0\" lh=\"0\" normalAttack=\"10\"/><weapon rh=\"52\" lh=\"0\" normalAttack=\"100\"/><weapon rh=\"53\" lh=\"0\" normalAttack=\"0\"/></ms2>"));
        var w = World(Skills(Attack));
        var c = new CastWorld();
        Assert.That(SkillCast.AttackKeySkill(w, c, table.FindAction(52, 0), table, 0), Is.EqualTo(100u));
        Assert.That(SkillCast.AttackKeySkill(w, c, null, table, 0), Is.EqualTo(10u), "no weapon action: FindAction(0, 0)");
        Assert.That(SkillCast.AttackKeySkill(w, c, table.FindAction(53, 0), table, 555), Is.EqualTo(555u), "normalAttack 0: the right-hand item's skill");
        c.StateId = 0x1b;
        Assert.That(SkillCast.AttackKeySkill(w, c, table.FindAction(52, 0), table, 0), Is.EqualTo(0x1312d01u));
        w.IsRiding = true;
        Assert.That(SkillCast.AttackKeySkill(w, c, table.FindAction(52, 0), table, 0), Is.EqualTo(0u), "riding");
    }

    // the swim dash (mainType 11, action 0x1c, no sequence) and an emotion (mainType 14) with a sequence
    const string SwimDash = "<skill id=\"20000001\"><basic mainType=\"11\"/><level value=\"1\" ep=\"20\"/></skill>";
    const string SeqEmotion = "<skill id=\"90000001\"><basic mainType=\"14\"/><level value=\"1\"><motion sequenceName=\"Emotion_Hi\"/></level></skill>";

    /// <summary>StateSkill::FUN_1417ea570 (stateskill.cpp:1812-1815) on water: a level with a sequence that names no player
    /// state and is no emotion neither sends nor starts; a level with no sequence (FUN_1417ebc00), a state skill
    /// (UseStateSkill) and an emotion (FUN_1417eaa50) take their own routes; off water nothing is held.</summary>
    [Test]
    public void OnWaterACastWithASequenceIsHeld()
    {
        var t = Skills(Attack, Instant, SwimDash, SeqEmotion);
        CastRecord Rec(uint id) => t.GetSkillData(id) is { } d ? new CastRecord { Skill = d, Level = d.GetLevelData(1) } : null;
        CastRecord attack = Rec(100), instant = Rec(400), dash = Rec(20000001), emotion = Rec(90000001);
        Assert.That(new[] { attack, instant, dash, emotion }.Select(r => r?.Level), Has.None.Null);
        Assert.That((dash.Skill.ActionKind, emotion.Skill.IsEmotion, emotion.Level.HasSequenceName), Is.EqualTo((0x1c, true, true)));
        Assert.That(SkillCast.WaterHolds(attack, true), Is.True, "a sequence on water");
        Assert.That(SkillCast.WaterHolds(attack, false), Is.False, "off water");
        Assert.That(SkillCast.WaterHolds(instant, true), Is.False, "no sequence: FUN_1417ebc00 sends");
        Assert.That(SkillCast.WaterHolds(dash, true), Is.False, "the swim dash: UseStateSkill");
        Assert.That(SkillCast.WaterHolds(emotion, true), Is.False, "an emotion: FUN_1417eaa50");
    }

    /// <summary>MyPC::FUN_141527650 (mypc.cpp:1946-1948): the swim dash (action 0x1c) goes only from StateSwim (0x1b); in the
    /// dash itself, idle on water, on land or in a skill it is refused (notice 15: stringcommon 0x53 with the not-this-place
    /// sound); a skill naming no state passes.</summary>
    [Test]
    public void TheSwimDashGoesOnlyFromTheSwimState()
    {
        Assert.That(SkillCast.StateSkillAllowed(0x1c, new StateSkillGate { CurState = 0x1b }), Is.True);
        foreach (int state in new[] { 0x1c, 1, 2, 0x10, 6 })
            Assert.That(SkillCast.StateSkillAllowed(0x1c, new StateSkillGate { CurState = state }), Is.False, $"state {state:x}");
        Assert.That(SkillCast.StateSkillAllowed(0, new StateSkillGate { CurState = 0x1b }), Is.True, "no state skill");
        var n = CastNotice.Of(15);
        Assert.That((n.StringId, n.Sound), Is.EqualTo((0x53, CastNotice.NotThisPlaceSound)));
    }

    /// <summary>
    /// MyPC::FUN_141527650's other kinds (mypc.cpp:1935-1960): the climb skill (0x1d) needs a cube wall ahead or a cube edge
    /// to climb down (FUN_14165b500(1) / (2)) and a field whose checkClimb is set; the glide (0x1e) a field with checkFly or
    /// a GM level of 0x32 and up; the hold (0x20) a hold target in reach. Each refusal is the not-this-place notice; the
    /// world tests run only for their kind.
    /// </summary>
    [Test]
    public void TheClimbGlideAndHoldSkillsNeedTheirPlace()
    {
        int climbAsked = 0, holdAsked = 0;
        bool wall = false, target = false;
        var g = new StateSkillGate { CurState = 1, ClimbTarget = () => { climbAsked++; return wall; }, HoldTarget = () => { holdAsked++; return target; } };
        Assert.That(SkillCast.StateSkillAllowed(0x1d, g), Is.False, "climb: no wall ahead");
        wall = true;
        Assert.That(SkillCast.StateSkillAllowed(0x1d, g), Is.True, "climb: a wall ahead");
        g.FieldCheckClimb = false;
        Assert.That(SkillCast.StateSkillAllowed(0x1d, g), Is.False, "climb: the field forbids climbing");
        Assert.That(SkillCast.StateSkillAllowed(0x1e, g), Is.False, "glide: no checkFly, a player");
        g.FieldCheckFly = true;
        Assert.That(SkillCast.StateSkillAllowed(0x1e, g), Is.True, "glide: checkFly");
        g.FieldCheckFly = false;
        g.GmLevel = 0x32;
        Assert.That(SkillCast.StateSkillAllowed(0x1e, g), Is.True, "glide: GM level 0x32");
        Assert.That(SkillCast.StateSkillAllowed(0x20, g), Is.False, "hold: nothing in reach");
        target = true;
        Assert.That(SkillCast.StateSkillAllowed(0x20, g), Is.True, "hold: a target in reach");
        Assert.That((climbAsked, holdAsked), Is.EqualTo((3, 2)), "the world tests run only for their own kind");
        Assert.That(SkillCast.StateSkillAllowed(0, g), Is.True, "no state skill");
    }

    /// <summary>A glide without an item: the GMS2 client sends it with uid 0 (@gms 0x140c7f820), the KMS client ends before the send
    /// (:2024-2026).</summary>
    [Test]
    public void AGlideWithoutAnItemIsSentByTheGms2ClientOnly()
    {
        static CastRecord Record(string basic, bool gms2)
        {
            var d = SkillData.Load(XElement.Parse($"<skill id=\"606\"><basic{basic}</basic><level value=\"1\"/></skill>"),
                (e, name, _) => e.Elements(name).ToList(), gms2);
            return new CastRecord { Skill = d, Level = d.GetLevelData(1), CastId = 9 };
        }
        Assert.That(SkillCast.UseState(Record(" mainType=\"7\">", false), 0), Is.Null);
        var sent = SkillCast.UseState(Record("><kinds type=\"1\" subType=\"6\" state=\"gosGlide\"/>", true), 0);
        Assert.That(sent, Is.Not.Null);
        Assert.That(sent.ItemUid, Is.Zero);
    }

    /// <summary>
    /// FUN_141769b70 (skillslot.cpp:3031-3033): while the fall test (vfunc_99) holds, as high on a climb wall, a sequence skill
    /// is refused unless its action is 0x1e, 0x1d or 0x20; the same skill cast near the ground passes.
    /// </summary>
    [Test]
    public void HighOnAClimbWallOnlyTheStateSkillsPass()
    {
        var w = World(Skills(Attack, ClimbSeq, GlideSeq, HoldSeq));
        var c = new CastWorld { Falling = true };
        Assert.That(SkillCast.Check(w, c, w.Tables.Skills.GetSkillLevelData(100, 1), Req(100)), Is.EqualTo(1), "an attack");
        foreach (uint id in new uint[] { 604, 606, 605 })
            Assert.That(SkillCast.Check(w, c, w.Tables.Skills.GetSkillLevelData(id, 1), Req(id)), Is.Not.EqualTo(1), $"state skill {id}");
        c.Falling = false;
        Assert.That(SkillCast.Check(w, c, w.Tables.Skills.GetSkillLevelData(100, 1), Req(100)), Is.Not.EqualTo(1), "an attack near the ground");
    }

    /// <summary>
    /// vfunc_99(0) is the fall timer past 100 ms, not the fall move state: a sequence skill pressed in the first 100 ms of a
    /// fall casts, one pressed later is refused.
    /// </summary>
    [Test]
    public void ASequenceSkillCastsInTheFirstHundredMillisecondsOfAFall()
    {
        var w = World(Skills(Attack));
        var c = new CastWorld();
        int Press() => SkillCast.Check(w, c, w.Tables.Skills.GetSkillLevelData(100, 1), Req(100));
        SkillCast.OwnFalling(c, false);       // 50 ms into the fall: the timer is not past 100
        Assert.That(Press(), Is.Not.EqualTo(1), "50 ms into the fall");
        SkillCast.OwnFalling(c, true);        // at 150 ms
        Assert.That(Press(), Is.EqualTo(1), "150 ms into the fall");
    }

    /// <summary>
    /// FUN_141769b70 (skillslot.cpp:3027-3033) in a jump past its top with the fall timer past 100 ms: m_kFlyCast
    /// (EnableSkillJumpDown) set lets a sequence skill through on the jump flag alone; unset, only the rise does. The record
    /// is then the skill's jump skill (GetCastSkillId, :2041-2054), and a skill without one gives none (:2157-2163).
    /// </summary>
    [Test]
    public void AJumpPastItsTopCastsOnlyWithEnableSkillJumpDown()
    {
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld { Jumping = true, Rising = false };
        SkillCast.OwnFalling(c, true);
        int Press() => SkillCast.Check(w, c, w.Tables.Skills.GetSkillLevelData(100, 1), Req(100));
        c.ReadConstants(new Ms2.Formats.World.ClientConstants(System.Array.Empty<KeyValuePair<string, string>>()));
        Assert.That(Press(), Is.EqualTo(1), "FlyCast 0: refused past the jump's top");
        c.Rising = true;
        Assert.That(Press(), Is.Not.EqualTo(1), "FlyCast 0: the rise passes");
        c.Rising = false;
        c.ReadConstants(new Ms2.Formats.World.ClientConstants(new Dictionary<string, string> { ["EnableSkillJumpDown"] = "1" }));
        Assert.That(Press(), Is.Not.EqualTo(1), "FlyCast 1: the jump flag alone");
        Assert.That(SkillCast.CreateRecord(w, c, Req(100)).Record?.Skill.Id, Is.EqualTo(101u), "the jump skill");
        Assert.That(SkillCast.CreateRecord(w, c, Req(101)).Record, Is.Null, "101 has no jump skill (0)");
    }

    /// <summary>vfunc_100 skips the auto target in the camera modes 9 and 10 only (pcbase.cpp:2598-2599).</summary>
    [Test]
    public void TheAutoTargetIsSkippedInTheCameraModes9And10()
    {
        foreach (int mode in new[] { 0, 1, 2, 6, 8, 11, 17 })
            Assert.That(SkillCast.AutoTargetRuns(mode), Is.True, $"mode {mode}");
        Assert.That(SkillCast.AutoTargetRuns(9), Is.False);
        Assert.That(SkillCast.AutoTargetRuns(10), Is.False);
    }

    /// <summary>An item skill pressed by a key whose quick slot item is gone from the bag gives no record (reason 1, silent).</summary>
    [Test]
    public void AKeyedItemSkillNeedsItsItemInTheBag()
    {
        const string Scroll = "<skill id=\"700\"><basic mainType=\"3\"/><level value=\"1\"/></skill>";
        var w = World(Skills(Scroll));
        int count = 0;
        var c = new CastWorld { GameTime = 10, KeyItemPresent = key => SkillCast.KeyItemHeld(key, k => k == 77 ? 9000 : 0, id => id == 9000 ? count : 0) };
        var level = w.Tables.Skills.GetSkillLevelData(700, 1);
        var req = Req(700, false);
        req.Key = 77;
        Assert.That(SkillCast.Check(w, c, level, req), Is.EqualTo(1), "the stack is used up");
        count = 1;
        Assert.That(SkillCast.Check(w, c, level, req), Is.Not.EqualTo(1), "one left");
        Assert.That(SkillCast.KeyItemHeld(5, _ => 0, _ => 1), Is.False, "a key without a quick slot item");
    }

    /// <summary>The key's item is the quick slot's own item id (GetQuickSlotItemIdByKey, keytable.cpp:1562), counted over the bag:
    /// another stack of that id keeps the skill castable after the slot's own stack (its uid) is used up, and no stack of it refuses.</summary>
    [Test]
    public void AKeyedItemSkillCountsTheSlotsItemIdNotTheItemOfItsUid()
    {
        var bag = new Dictionary<long, int> { [600] = 9000 };     // uid -> item id: the slot's uid 500 is gone, uid 600 is the same item
        int Count(int id) => bag.Values.Count(v => v == id);
        Assert.That(SkillCast.KeyItemHeld(77, k => k == 77 ? 9000 : 0, Count), Is.True, "another stack of the slot's item id");
        bag.Clear();
        Assert.That(SkillCast.KeyItemHeld(77, k => k == 77 ? 9000 : 0, Count), Is.False, "no stack of it left");
    }

    /// <summary>A skill press while the own player is dead (DeadUser set the flag) gives no record, so nothing is sent: FUN_14176a380
    /// refuses with 0xc on PCBase::IsDead. A world taken while alive is brought up to date at the request.</summary>
    [Test]
    public void APressWhileDeadGivesNoRecord()
    {
        var w = World(Skills(Attack));
        var c = new CastWorld();
        var me = new MyCharacter();
        SkillCast.OwnDead(w, me);
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100).Record, Is.Not.Null, "alive");
        me.Dead = true;
        SkillCast.OwnDead(w, me);
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100), Is.EqualTo(new SkillCast.Result(null, 0xc, null)), "dead");
        me.Dead = false;
        SkillCast.OwnDead(w, me);
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100).Record, Is.Not.Null, "revived");
    }

    // a key-held dodge that costs ep and cools down without useCoolDownShowUI
    const string Dodge = "<skill id=\"610\"><basic mainType=\"1\"><kinds immediateActive=\"1\"/><stateAttr keyIsDown=\"1\"/></basic>"
        + "<level value=\"1\" ep=\"40\" cooldown=\"350\"><motion sequenceName=\"Dodge\"/></level></skill>";

    /// <summary>A cooling skill pressed outside the skill state is refused with 0x23 before any record or aim: the ctor's
    /// m_nCastAllowed 0 reaches FUN_14176a530 (skillslot.cpp:3140-3146), which State::vfunc_8 (state.cpp:633-638) keeps.</summary>
    [Test]
    public void ACoolingSkillOutsideTheSkillStateIsRefusedWithoutARecord()
    {
        var w = World(Skills(Attack, Dodge));
        w.CooldownRemain = (_, _) => 1f;
        int aims = 0;
        var c = new CastWorld { Aim = _ => aims++ };
        Assert.That(SkillCast.Request(w, c, Req(610), _ => 100), Is.EqualTo(new SkillCast.Result(null, 0x23, null)));
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100), Is.EqualTo(new SkillCast.Result(null, 0x23, null)));
        Assert.That(aims, Is.Zero, "no aim, so no turn to the target");
        Assert.That(CastNotice.Of(0x23).Shows, Is.False, "and nothing on screen");
    }

    /// <summary>In the skill state the presses run with SetShowError(0) / SetCastAllowed(1) (StateSkill::vfunc_8,
    /// stateskill.cpp:638-639 and :690-691; the end poll FUN_1417ee120, :2905-2928): a cooling skill gives its record (MyPC::vfunc_102
    /// queues it), a refusal shows no notice. Outside it the ctor's flags are back.</summary>
    [Test]
    public void TheSkillStatesInputHidesRefusalsAndLetsACoolingSkillThrough()
    {
        var w = World(Skills(Attack, Dodge));
        var c = new CastWorld();
        Assert.That((c.ShowError, c.CastAllowed), Is.EqualTo((true, false)), "CSkillSystem's ctor");

        w.CooldownRemain = (_, _) => 1f;
        SkillCast.InputStep(c, true);
        Assert.That(SkillCast.Request(w, c, Req(610), _ => 100).Record?.Skill.Id, Is.EqualTo(610u), "cooling, let through to be queued");

        w.CooldownRemain = (_, _) => 0f;
        w.Ep = 10;
        var res = SkillCast.Request(w, c, Req(610), _ => 100);
        Assert.That((res.Record, res.Why), Is.EqualTo(((CastRecord)null, 7)), "ep short");
        Assert.That(SkillCast.ShowsRefusal(c, res.Why), Is.False, "no not-enough-stamina notice in the skill state");

        SkillCast.InputStep(c, false);
        Assert.That(SkillCast.Request(w, c, Req(610), _ => 100).Why, Is.EqualTo(7));
        Assert.That(SkillCast.ShowsRefusal(c, 7), Is.True, "outside it the notice shows");
        Assert.That(SkillCast.ShowsRefusal(c, 0x23), Is.False, "a reason the notice switch does not list shows nothing");
    }

    /// <summary>CSkillSystem::FUN_141764e30's quick slot item (skillslot.cpp:2093-2103): the key's item uid goes on the record;
    /// an item the bag lacks gives nothing, one above the own level the s_err_not_enough_level notice.</summary>
    [Test]
    public void AKeysQuickSlotItemGoesOnTheRecord()
    {
        var w = World(Skills(Attack));
        var c = new CastWorld();
        bool? atLevel = true;
        var req = Req(100);
        req.Key = 3;
        Assert.That(SkillCast.Request(w, c, req, _ => 100, k => k == 3 ? 0x55 : 0, _ => atLevel).Record.ItemUid, Is.EqualTo(0x55));
        atLevel = false;
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100, _ => 0x55, _ => atLevel),
            Is.EqualTo(new SkillCast.Result(null, 0, "s_err_not_enough_level")));
        atLevel = null;
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100, _ => 0x55, _ => atLevel), Is.EqualTo(new SkillCast.Result(null, 0, null)));
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100, _ => 0, _ => atLevel).Record.ItemUid, Is.Zero, "no item on the key");
    }

    [Test]
    public void ARequestBuildsTheRecordTheCastSends()
    {
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld { Aim = r => { r.Position = new Vector3(1, 2, 3); r.Direction = new Vector3(0, 1, 0); r.Rotation = new Vector3(0, 0, 90); } };
        var res = SkillCast.Request(w, c, Req(100), _ => 100);
        Assert.That(res.Record, Is.Not.Null);
        var r = res.Record;
        Assert.That((r.Skill.Id, r.Level.Level, r.CastId, r.Motion), Is.EqualTo((100u, (ushort)1, 77L, (byte)0)));
        var p = SkillCast.Send(r, 6000, 1234, holdAttackFeature: false);
        var expect = new SkillCastRequest(77, 6000, 100, 1, 0, new Vector3(1, 2, 3), new Vector3(0, 1, 0), new Vector3(0, 0, 90),
            0f, 1234, false, 0, 0x389eb5b7c85, false);
        Assert.That(p, Is.EqualTo(expect));
        // the hold attack's record sends its attach (FUN_1417ebc00: m_bAttached = m_nB0 != 0, then m_nB0 and m_strB8)
        r.AttachId = 4321;
        r.AttachNode = "Hold_Point00";
        Assert.That(SkillCast.Send(r, 6000, 1234, holdAttackFeature: true), Is.EqualTo(expect with { HoldAttackFeature = true, AttachId = 4321, AttachNode = "Hold_Point00" }));
        r.AttachId = 0;
        r.AttachNode = "";

        c.Jumping = c.Rising = true;
        Assert.That(SkillCast.Request(w, c, Req(100), _ => 100).Record.Skill.Id, Is.EqualTo(101u), "jumping up: the jump skill");
        c.Jumping = c.Rising = false;
        Assert.That(SkillCast.Request(w, c, Req(100, seq: false), _ => 100), Is.EqualTo(new SkillCast.Result(null, 1, null)),
            "b38 must match the level's sequence");
        c.Falling = true;
        var jumpLevel = w.Tables.Skills.GetSkillLevelData(101, 1);
        Assert.That(SkillCast.Check(w, c, jumpLevel, Req(101)), Is.EqualTo(1), "a sequence skill while falling, not jumping up");
        Assert.That(SkillCast.CreateRecord(w, c, Req(101)).Record, Is.Null, "falling casts the jump skill, and 101 has none (0)");
    }

    // main type 11: action kind 0x1c, a state skill; main type 14: an emotion
    const string StateKind = "<skill id=\"600\"><basic mainType=\"11\"/><level value=\"2\"/></skill>";
    const string Emotion = "<skill id=\"601\"><basic mainType=\"14\"/><level value=\"1\"/></skill>";
    // main type 7: action kind 0x1e (glide); main type 10: 0x26 (ride / pet summon)
    const string Glide = "<skill id=\"602\"><basic mainType=\"7\"/><level value=\"1\"/></skill>";
    const string Ridee = "<skill id=\"603\"><basic mainType=\"10\"/><level value=\"1\"/></skill>";
    // main types 13, 7 and 12 (actions 0x1d climb, 0x1e glide, 0x20 hold) with a sequence
    const string ClimbSeq = "<skill id=\"604\"><basic mainType=\"13\"/><level value=\"1\"><motion sequenceName=\"Climb\"/></level></skill>";
    const string GlideSeq = "<skill id=\"606\"><basic mainType=\"7\"/><level value=\"1\"><motion sequenceName=\"Glide\"/></level></skill>";
    const string HoldSeq = "<skill id=\"605\"><basic mainType=\"12\"/><level value=\"1\"><motion sequenceName=\"Hold\"/></level></skill>";

    [Test]
    public void AStateSkillGoesAsTheStateSkillSendWithItsRecordedTick()
    {
        var t = Skills(Attack, StateKind, Emotion);
        CastRecord Rec(uint id, ushort lv) => new()
        {
            Skill = t.Skills.GetSkillData(id), Level = t.Skills.GetSkillLevelData(id, lv), Tick = 4321, CastId = 88, ItemUid = 9,
        };
        Assert.That(SkillCast.Use(Rec(600, 2), 6000, 55, false),
            Is.EqualTo(new StateSkillRequest(88, 4321, 600, 2, 0x1c, 55, 9)), "UseStateSkill: the record's tick, not the server tick");
        Assert.That(SkillCast.Use(Rec(100, 1), 6000, 55, false), Is.InstanceOf<SkillCastRequest>(), "action kind 0: the mode 0 send");
        Assert.That(SkillCast.Use(Rec(601, 1), 6000, 55, false), Is.Null, "an emotion sends its own Emote packet (FUN_1417eaa50)");
    }

    [Test]
    public void UseStateSendsNothingWhereTheClientsChecksEndWithoutASend()
    {
        var t = Skills(Attack, Glide, Ridee);
        CastRecord Rec(uint id, long uid) => new()
        {
            Skill = t.Skills.GetSkillData(id), Level = t.Skills.GetSkillLevelData(id, 1), Tick = 4321, CastId = 88, ItemUid = uid,
        };
        Assert.That(SkillCast.Use(Rec(603, 9), 6000, 55, false), Is.Null, "kind 0x26: MyPC's ride / pet summon branch sends no 0x21");
        Assert.That(SkillCast.Use(Rec(602, 0), 6000, 55, false), Is.Null, "kind 0x1e without a glide item: no send");
        Assert.That(SkillCast.Use(Rec(602, 7), 6000, 55, false), Is.EqualTo(new StateSkillRequest(88, 4321, 602, 1, 0x1e, 55, 7)));
    }

    [Test]
    public void ANextCastIsAimedFromWhereTheOwnerIsWhenItGoes()
    {
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld { Aim = r => { r.Position = new Vector3(1, 2, 3); r.Direction = new Vector3(0, -1, 0); } };
        var r = SkillCast.Request(w, c, Req(100), _ => 100).Record;
        SkillCast.Aim(r, new Vector3(40, 50, 60), 90, null, false);   // moved and turned after the press (PCBase::vfunc_100 at the end step)
        var p = SkillCast.Send(r, 6000, 0, holdAttackFeature: false);
        Assert.That(p.Position, Is.EqualTo(new Vector3(40, 50, 60)), "the position now");   // m_k50
        Assert.That(p.Direction.X, Is.EqualTo(1f).Within(1e-6f), "facing rotZ 90");
        Assert.That(p.Direction.Y, Is.EqualTo(0f).Within(1e-6f));
        Assert.That(p.Rotation, Is.EqualTo(new Vector3(0, 0, 90)));
    }

    [Test]
    public void AHeldMoveKeyAimsTheCastNotTheFacing()
    {
        // PCBase::vfunc_105 (pcbase.cpp:2812-2825): the move keys held at the cast (FUN_141683900) give the rotation
        // (FUN_14166dad0, pcbase.cpp:1487-1497); the facing counts only with none held. The fade away: the body still faces
        // left (rotZ 90, forward +x) while right (-x) is held on the cast's frame
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld();
        var r = SkillCast.Request(w, c, Req(100), _ => 100).Record;
        SkillCast.Aim(r, new Vector3(1, 2, 3), 90, new Vector3(-1, 0, 0), null, false);
        Assert.That(r.Rotation.Z, Is.EqualTo(270f).Within(1e-4f), "aimed at the held key");
        Assert.That(r.Direction.X, Is.EqualTo(-1f).Within(1e-6f));
        Assert.That(r.Direction.Y, Is.EqualTo(0f).Within(1e-6f));
        SkillCast.Aim(r, new Vector3(1, 2, 3), 90, Vector3.Zero, null, false);
        Assert.That(r.Rotation, Is.EqualTo(new Vector3(0, 0, 90)), "no key held: the facing");
        foreach (var (move, z) in new[] { (new Vector3(0, -1, 0), 0f), (new Vector3(1, 0, 0), 90f), (new Vector3(0, 1, 0), 180f),
                     (new Vector3(-0.7071068f, -0.7071068f, 0), 315f) })
            Assert.That(SkillCast.AimRotZ(12, move), Is.EqualTo(z).Within(1e-3f), $"{move}");
    }

    [Test]
    public void AContinueSkillAgainKeepsTheRunningRecordsAim()
    {
        // PCBase::vfunc_100 (pcbase.cpp:2575-2591) in the skill state
        var w = World(Skills(Attack, JumpAttack, Continue0, Continue2));
        var c = new CastWorld();
        CastRecord Rec(uint id) => SkillCast.Request(w, c, Req(id), _ => (int)id).Record;
        var running = Rec(500);
        running.Direction = new Vector3(0, 1, 0);
        running.Rotation = new Vector3(0, 0, 180);
        var next = Rec(500);
        SkillCast.Aim(next, new Vector3(40, 50, 60), 90, running, false);
        Assert.That(next.Position, Is.EqualTo(new Vector3(40, 50, 60)), "the position is the owner's now");
        Assert.That(next.Direction, Is.EqualTo(new Vector3(0, 1, 0)), "moveType 0: the running record's aim");
        Assert.That(next.Rotation, Is.EqualTo(new Vector3(0, 0, 180)));

        SkillCast.Aim(running, new Vector3(7, 8, 9), 90, running, false);   // the continue round, vfunc_100(m_spRecord, 1)
        Assert.That(running.Rotation, Is.EqualTo(new Vector3(0, 0, 180)), "the round keeps its own aim");
        Assert.That(running.Position, Is.EqualTo(new Vector3(7, 8, 9)), "at the position now");

        var other = Rec(100);
        SkillCast.Aim(other, new Vector3(40, 50, 60), 90, running, false);
        Assert.That(other.Rotation, Is.EqualTo(new Vector3(0, 0, 90)), "another skill is aimed again");

        var running2 = Rec(501);
        running2.Rotation = new Vector3(0, 0, 180);
        var next2 = Rec(501);
        SkillCast.Aim(next2, Vector3.Zero, 90, running2, false);
        Assert.That(next2.Rotation, Is.EqualTo(new Vector3(0, 0, 90)), "moveType 2 without feature 0xca: aimed again");
        SkillCast.Aim(next2, Vector3.Zero, 90, running2, true);
        Assert.That(next2.Rotation, Is.EqualTo(new Vector3(0, 0, 180)), "moveType 2 with feature 0xca: kept");
        SkillCast.Aim(next2, Vector3.Zero, 90, null, true);
        Assert.That(next2.Rotation, Is.EqualTo(new Vector3(0, 0, 90)), "no running record");
    }

    [Test]
    public void TheEndStepRunsOnceAFrame()
    {
        var once = new FrameOnce();
        Assert.That(once.Take(0), Is.True, "frame 0 is a frame");
        Assert.That(once.Take(0), Is.False, "the sequence's end ran it, the HUD's frame does not");
        Assert.That(once.Take(1), Is.True);
        Assert.That(once.Take(1), Is.False);
    }

    [Test]
    public void AnUnaffordableSkillFallsBackToTheNormalAttack()
    {
        var w = World(Skills(Attack, Costly));
        var c = new CastWorld();
        var res = SkillCast.Request(w, c, Req(300), _ => 100);
        Assert.That(res.Record?.Skill.Id, Is.EqualTo(100u), "reason 6 (sp) casts the default skill");
        Assert.That(res.Record.Origin, Is.EqualTo(300u));
        Assert.That(res.Record.HasSequence, Is.True);
        // CreateSkillRecord showed the asked skill's refusal before the default skill was asked for
        Assert.That(SkillCast.FirstNoticeOf(c, res).StringId, Is.EqualTo(0x47));
        Assert.That(SkillCast.NoticeOf(c, res).Shows, Is.False);
        w.Sp = 1;
        res = SkillCast.Request(w, c, Req(300), _ => 100);
        Assert.That(res.Record, Is.Null, "the default skill costs 3 sp too");
        Assert.That((SkillCast.FirstNoticeOf(c, res).StringId, SkillCast.NoticeOf(c, res).StringId), Is.EqualTo((0x47, 0x47)), "each refusal has its notice");
        SkillCast.InputStep(c, true);
        Assert.That((SkillCast.FirstNoticeOf(c, res).Shows, SkillCast.NoticeOf(c, res).Shows), Is.EqualTo((false, false)), "the skill state's own ask shows none");
        w.Sp = 100;
        SkillCast.InputStep(c, false);
        Assert.That(SkillCast.FirstNoticeOf(c, SkillCast.Request(w, c, Req(100), _ => 100)).Shows, Is.False, "a cast that needed no default skill");
    }

    /// <summary>The third argument of ShowSystemNotice: the global client logs every refusal in the chat but sp and ep
    /// (skillsystem_gms2.cpp:181-941), the KMS client none.</summary>
    [Test]
    public void AGlobalRefusalIsAChatLineTooButSpAndEp()
    {
        Assert.That(new[] { 2, 6, 7, 15, 28, CastGate.IsDead }.Select(w => CastNotice.Logged(w, true)), Is.EqualTo(new[] { true, false, false, true, true, true }));
        Assert.That(new[] { 2, 6, 7, 15, 28 }.Select(w => CastNotice.Logged(w, false)), Is.All.False);
    }

    [Test]
    public void TheCastReuseWindowBlocksASecondInstantCast()
    {
        var w = World(Skills(Instant));
        var c = new CastWorld { CastReuse = 0.5f, GameTime = 10 };
        var first = SkillCast.Request(w, c, Req(400, seq: false), _ => 0).Record;
        Assert.That(first, Is.Not.Null);
        SkillCast.Casted(c, first);
        Assert.That(SkillCast.Request(w, c, Req(400, seq: false), _ => 0).Why, Is.EqualTo(1), "inside the window");
        c.CastRepeat = 1;
        Assert.That(SkillCast.Request(w, c, Req(400, seq: false), _ => 0).Why, Is.EqualTo(1), "repeat only lets another skill through");
        c.GameTime = 10.6;
        Assert.That(SkillCast.Request(w, c, Req(400, seq: false), _ => 0).Record, Is.Not.Null, "after the window");
    }

    /// <summary>FUN_141764e30's two notices (skillslot.cpp:2086-2106) show whatever the world's show-error flag says; only the
    /// not-learnt one plays a sound; a reason's notice still needs the flag.</summary>
    [Test]
    public void ThePreGateNoticesShowTheirTextAndSound()
    {
        var w = World(Skills(Attack));
        var c = new CastWorld { ShowError = false };
        w.Jobs = null;
        var learnt = SkillCast.NoticeOf(c, SkillCast.Request(w, c, Req(100), _ => 100));
        Assert.That(learnt, Is.EqualTo(new CastNotice.Notice(0, "s_err_not_learn_skill", "notice_battle_failskill_incorect_weapon")));
        var w2 = World(Skills(Attack));
        var level = SkillCast.NoticeOf(c, SkillCast.Request(w2, c, Req(100), _ => 100, _ => 0x55, _ => false));
        Assert.That(level, Is.EqualTo(new CastNotice.Notice(0, "s_err_not_enough_level", null)));
        Assert.That(SkillCast.NoticeOf(c, new SkillCast.Result(null, 0, null)).Shows, Is.False, "a missing item shows nothing");
        Assert.That(SkillCast.NoticeOf(c, new SkillCast.Result(null, 7, null)).Shows, Is.False, "a reason's notice needs the flag");
        c.ShowError = true;
        Assert.That(SkillCast.NoticeOf(c, new SkillCast.Result(null, 7, null)), Is.EqualTo(CastNotice.Of(7)));
    }

    [Test]
    public void ANotLearntSkillIsRefusedWithItsNotice()
    {
        var w = World(Skills(Attack));
        w.Jobs = null;
        Assert.That(SkillCast.Request(w, new CastWorld(), Req(100), _ => 100), Is.EqualTo(new SkillCast.Result(null, 0, "s_err_not_learn_skill")));
    }

    [Test]
    public void TheSkillStateSyncGoesOnItsFirstUpdateThenOnlyWhenSomethingChanged()
    {
        var w = World(Skills(Attack, JumpAttack));
        var c = new CastWorld { Aim = r => { r.Position = new Vector3(1, 2, 3); r.Direction = new Vector3(0, 1, 0); r.Rotation = new Vector3(0, 0, 90); } };
        var r = SkillCast.Request(w, c, Req(100), _ => 100).Record;
        r.TargetDistance = 4.5f;
        var sent = new ChargeSync();
        // StateSkill::vfunc_4 (stateskill.cpp:484-487): the owner's rotation, a zero move vector (m_ptSentPos); the move
        // vector (m_pos98, the move input x +1 left, y +1 forward) differing sends (:1275)
        sent.Reset(new Vector3(0, 0, 90));
        var move = new Vector3(0, 1, 0);
        Assert.That(SkillCast.SyncIfChanged(sent, r, move, false, false), Is.EqualTo(new SkillSyncRequest(77, 100, 1, 0,
            new Vector3(1, 2, 3), new Vector3(0, 1, 0), new Vector3(0, 0, 90), move, false, false, 4.5f)));
        Assert.That(SkillCast.SyncIfChanged(sent, r, move, false, false), Is.Null, "nothing changed");
        Assert.That(SkillCast.SyncIfChanged(sent, r, move + Vector3.UnitX, false, false)?.Move, Is.EqualTo(move + Vector3.UnitX), "the move input turned");
        Assert.That(SkillCast.SyncIfChanged(sent, r, move + Vector3.UnitX, true, false)?.Charging, Is.True, "charging");
        Assert.That(SkillCast.SyncIfChanged(sent, r, move + Vector3.UnitX, true, true)?.Loop, Is.True, "the loop");
        r.Rotation = new Vector3(0, 0, 45);
        Assert.That(SkillCast.SyncIfChanged(sent, r, move + Vector3.UnitX, true, true)?.Rotation, Is.EqualTo(r.Rotation), "the record turned");
        sent.Reset(new Vector3(0, 0, 45));
        Assert.That(SkillCast.SyncIfChanged(sent, new CastRecord { Skill = r.Skill, Level = r.Level, Rotation = r.Rotation }, Vector3.Zero, false, false),
            Is.Null, "no move input with the same rotation: the first update sends nothing");

        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100000; i++) SkillCast.SyncIfChanged(sent, r, Vector3.Zero, false, false); }), Is.LessThan(512), "100000 unchanged updates");
    }

    [Test]
    public void AContinueRoundSendsModeThreeCountsTheSendAndResendsTheCharging()
    {
        var w = World(Skills(Attack, JumpAttack));
        var r = SkillCast.Request(w, new CastWorld(), Req(100), _ => 100).Record;
        // CSkillRecord::SendSkill (skillrecord.cpp:443-449): m_nSendTick, the packet, m_nSendCount++
        Assert.That(SkillCast.SendSkill(r, 5000), Is.EqualTo(new SkillRoundRequest(77, 5000)));
        Assert.That((r.SendTick, r.SendCount), Is.EqualTo((5000, 1)));
        SkillCast.SendSkill(r, 5100);
        Assert.That((r.SendTick, r.SendCount), Is.EqualTo((5100, 2)));
        // loopend (stateskill.cpp:899): m_bSentCharging = false, the same charging sync goes again
        var sent = new ChargeSync();
        sent.Reset(Vector3.Zero);
        Assert.That(SkillCast.SyncIfChanged(sent, r, Vector3.UnitX, true, false), Is.Not.Null);
        Assert.That(SkillCast.SyncIfChanged(sent, r, Vector3.UnitX, true, false), Is.Null);
        sent.ClearCharging();
        Assert.That(SkillCast.SyncIfChanged(sent, r, Vector3.UnitX, true, false)?.Charging, Is.True);
    }
}
