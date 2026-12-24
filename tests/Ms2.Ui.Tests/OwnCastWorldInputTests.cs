using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// What the own cast gate (CSkillSystem::FUN_14176a8c0, skillslot.cpp:3150) reads from the player instead of a default: the
/// enabled effect of a requireEffect, the enabled effect groups (AdditionalCliList::HasEnabledInGroup, additionalcli_2.cpp:1056),
/// the lapenshard skill grades (MyPC::UpdateLapenshardGrades, mypc.cpp:4294) and the emotion level (FUN_14176ba90).
/// </summary>
[DataFixture]
public class OwnCastWorldInputTests
{
    static BuffPacket Add(int key, uint id, ushort level = 1) => new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 1000, id, level, 1, 1), 0);

    static AdditionalBuffList Hold(params (uint Id, AdditionalLevelData Level)[] effects)
    {
        var list = new AdditionalBuffList((id, _) => effects.FirstOrDefault(e => e.Id == id).Level);
        int key = 1;
        foreach (var e in effects) list.Add(Add(key++, e.Id));
        return list;
    }

    [Test]
    public void AnEnabledEffectGroupIsFoundByTheLevelsGroup()
    {
        var list = Hold((10, new AdditionalLevelData { Level = 1, Group = 33 }), (11, new AdditionalLevelData { Level = 1 }));
        Assert.That(list.HasEnabledInGroup(33), Is.True);
        Assert.That(list.HasEnabledInGroup(34), Is.False);
        list.Find(1).Enabled = 0;
        Assert.That(list.HasEnabledInGroup(33), Is.False, "a disabled effect is skipped");
    }

    [Test]
    public void TheSlotWorldReadsTheOwnBuffsForRequiredEffectsAndBlockedGroups()
    {
        AdditionalBuffList buffs = null;
        var w = new SlotWorld();
        w.TakeBuffs(() => buffs);
        Assert.That((w.HasEnabledEffect(10), w.HasEnabledEffectGroup(33)), Is.EqualTo((false, false)), "no list");
        buffs = Hold((10, new AdditionalLevelData { Level = 1, Group = 33 }));
        Assert.That((w.HasEnabledEffect(10), w.HasEnabledEffect(11), w.HasEnabledEffectGroup(33)), Is.EqualTo((true, false, true)),
            "the list that is there when asked");
    }

    [Test]
    public void ALapenshardGradeIsTheHighestLevelOfTheRedShardsOfASkill()
    {
        var worn = new LapenshardData();
        worn.Apply(new LapenshardMessage.Worn(new[] { (1, 100), (2, 101), (3, 102), (4, 103), (5, 104) }));
        var mask = new Dictionary<int, uint> { [100] = 1, [101] = 1, [102] = 2, [103] = 1 };
        var skill = new Dictionary<int, (int, int)> { [100] = (900, 2), [101] = (900, 3), [102] = (901, 5), [103] = (902, 4), [104] = (903, 1) };
        var grades = worn.SkillGrades(_ => true, id => mask.TryGetValue(id, out var m) ? m : null,
            id => skill.TryGetValue(id, out var s) ? s : null);
        Assert.That(grades, Is.EquivalentTo(new Dictionary<int, ushort> { [900] = 3, [902] = 4 }),
            "the blue shard and the row-less mask give nothing; the higher of two red shards wins");
        var v = worn.Version;
        worn.Apply(new LapenshardMessage.Unequipped(2));
        Assert.That(worn.Version, Is.GreaterThan(v));
        Assert.That(worn.SkillGrades(_ => true, id => mask.TryGetValue(id, out var m) ? m : null, id => skill.TryGetValue(id, out var s) ? s : null)[900], Is.EqualTo((ushort)2));
    }

    [Test]
    public void AnEmotionsLevelIsTheFirstOfItsId()
    {
        var list = new EmotionList();
        list.Apply(new EmoteMessage.Learn(new EmoteEntry(5, 2, true, 0, 0, false)), 0);
        list.Apply(new EmoteMessage.Learn(new EmoteEntry(5, 3, true, 0, 0, false)), 0);
        Assert.That((list.LevelOf(5), list.LevelOf(6)), Is.EqualTo(((ushort?)2, (ushort?)null)));
    }

    /// <summary>Every additional effect level of the data set: <c>&lt;Basic group&gt;</c> is read, and a list holding the level has
    /// the group enabled and no other.</summary>
    [Test]
    [GameData]
    public void EveryEffectLevelsGroupIsReadAndFound()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int levels = 0, grouped = 0;
        var wrong = new List<string>();
        foreach (var row in AdditionalControlFieldSweepTests.Rows(packs))
        {
            var d = AdditionalData.Load(row, _ => true);
            if (d == null) continue;
            var raws = row.Elements("level").ToList();
            for (int i = 0; i < raws.Count && i < d.Levels.Count; i++)
            {
                levels++;
                var lv = d.Levels[i];
                int data = int.TryParse((string)raws[i].Element("Basic")?.Attribute("group"), out var g) ? g : 0;
                if (lv.Group != data) wrong.Add($"effect {d.Id} level {lv.Level}: group {lv.Group}, data {data}");
                if (data == 0) continue;
                grouped++;
                var list = new AdditionalBuffList((_, _) => lv);
                list.Add(Add(1, d.Id, lv.Level));
                if (!list.HasEnabledInGroup(data) || list.HasEnabledInGroup(data + 1)) wrong.Add($"effect {d.Id} level {lv.Level}: group {data} not found alone");
            }
        }
        TestContext.Progress.WriteLine($"effect groups ({DataSets.Name}): {levels} levels, {grouped} with a group; wrong {wrong.Count}");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
        Assert.That(grouped, Is.GreaterThan(0), "the data has grouped effects");
    }

    /// <summary>Every skill with a requireEffect: the gate refuses it with 0x14 while the own buffs lack an effect and passes that
    /// check once the buffs hold every one (<see cref="SlotWorld.TakeBuffs"/>).</summary>
    [Test]
    [GameData]
    public void EveryRequireEffectSkillPassesOnceTheBuffsHoldItsEffects()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        int skills = 0, wrong = 0;
        foreach (var s in tables.Skills.Skills.Values)
        {
            if (s.Condition.RequireEffect.Count == 0 || s.ActionKind == 0x1e) continue;
            skills++;
            var w = WorldFor(s, 100);
            AdditionalBuffList buffs = Hold();
            w.TakeBuffs(() => buffs);
            if (SkillCastGate(w, s) != 0x14) wrong++;
            buffs = Hold(s.Condition.RequireEffect.Select(id => (id, new AdditionalLevelData { Level = 1 })).ToArray());
            if (SkillCastGate(w, s) == 0x14) wrong++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {skills} requireEffect skills; wrong {wrong}");
        Assert.That(wrong, Is.EqualTo(0));
        Assert.That(skills, Is.GreaterThan(0), "the data has requireEffect skills");
    }

    /// <summary>A world that meets what the global client asks before the effects and the sp: the level, the gender and the map.</summary>
    static SlotWorld WorldFor(SkillData s, int sp) => new()
    {
        Field = new SlotField { Id = s.Condition.RequireMapCodes.Count != 0 ? (int)s.Condition.RequireMapCodes[0] : 1, CheckFly = true, ShadowContinent = 1 },
        Level = s.Condition.Level, Gender = s.Condition.Gender == 2 ? 0 : s.Condition.Gender, Hp = 100, Sp = sp,
    };

    static int SkillCastGate(SlotWorld w, SkillData s) => CastGate.Condition(w, s, s.Id, 0);

    [Test]
    public void TheUseCheckRefusesTheGrabAndInstrumentStatesAndABusyHold()
    {
        var d = SkillData.Load(XElement.Parse("<skill id=\"200\"><basic mainType=\"0\"/><level value=\"1\"/></skill>"),
            (e, name, _) => e.Elements(name).ToList());
        var r = new CastRecord { Skill = d, Level = d.GetLevelData(1), HasSequence = true, Key = 0x2c };
        SkillUseCheck.Result Use(UseCheckWorld w) => SkillUseCheck.Check(r, w, out _);
        Assert.That(Use(new UseCheckWorld { StateId = 0x10 }), Is.EqualTo(SkillUseCheck.Result.Ok));
        Assert.That(Use(new UseCheckWorld { StateId = SkillUseCheck.StateGrabTarget }), Is.EqualTo(SkillUseCheck.Result.Refused), "mypc.cpp:2434");
        Assert.That(Use(new UseCheckWorld { StateId = SkillUseCheck.StatePlayInstrument }), Is.EqualTo(SkillUseCheck.Result.Refused));
        Assert.That(Use(new UseCheckWorld { HoldBusy = true }), Is.EqualTo(SkillUseCheck.Result.Refused), "FUN_141527960");
    }

    static List<XElement> Rows(XElement x, string n, string _) => x.Elements(n).ToList();

    /// <summary>A GMS2 skill keeps its condition SP as beginCondition/stat@sp; the KMS file's condition@sp stays first.</summary>
    [Test]
    public void AGms2ConditionTakesItsSpFromTheStatRow()
    {
        var e = XElement.Parse("<skill id=\"5\"><basic/><level value=\"1\"><beginCondition><stat sp=\"20\"/></beginCondition></level></skill>");
        Assert.That(SkillData.Load(e, Rows, gms2Row: true).Condition.Sp, Is.EqualTo(20));
        var kms = XElement.Parse("<skill id=\"5\"><basic><condition sp=\"7\"/></basic><level value=\"1\"/></skill>");
        Assert.That(SkillData.Load(kms, Rows).Condition.Sp, Is.EqualTo(7));
    }

    /// <summary>Whole list: every skill whose condition holds an SP refuses one point short and passes at it: 0xb (s_err_stat) in the
    /// Korean client, 6 (s_err_lack_sp) in the global one (skillsystem_gms2.cpp:499).</summary>
    [Test]
    [GameData]
    public void EveryConditionSpRefusesOnePointShort()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        int skills = 0, wrong = 0;
        foreach (var s in tables.Skills.Skills.Values)
        {
            if (s.Condition.Sp <= 0 || s.ActionKind == 0x1e) continue;
            skills++;
            int lack = s.IsGms2Row ? 6 : 0xb;
            var w = WorldFor(s, s.Condition.Sp - 1);
            var buffs = Hold(s.Condition.RequireEffect.Select(id => (id, new AdditionalLevelData { Level = 1 })).ToArray());
            w.TakeBuffs(() => buffs);
            int a = SkillCastGate(w, s);
            w.Sp = s.Condition.Sp;
            int b = SkillCastGate(w, s);
            if (a != lack || b == lack) { wrong++; TestContext.Progress.WriteLine($"skill {s.Id}: sp {s.Condition.Sp}: short {a}, at {b}"); }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {skills} condition sp skills; wrong {wrong}");
        Assert.That(wrong, Is.EqualTo(0));
        if (!UiDataRows.IsKr(packs)) Assert.That(tables.Skills.Skills.GetSkillLevelData(10300221, 1).Skill.Condition.Sp, Is.EqualTo(20));
    }

    /// <summary>Whole list: an item kind skill without an item uid is refused, any other goes on; with an item that binds on use and
    /// is not bound the bind box asks first (the skill id appended), its yes (the record switched off) and a pet or bound item go on,
    /// a missing item refuses; the box's yes reaches the cast with the box's item and skill.</summary>
    [Test]
    [GameData]
    public void AnItemSkillNeedsItsItemAndAsksFirstWhenTheItemBindsOnUse()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        int itemKind = 0, wrong = 0;
        foreach (var s in tables.Skills.Skills.Values)
        {
            var none = new CastRecord { Skill = s };
            if (ItemSkillBind.Check(none, _ => null) != (s.IsItemKind ? ItemSkillBind.Step.Refused : ItemSkillBind.Step.Go)) wrong++;
            if (s.IsItemKind) itemKind++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {itemKind} item kind skills; wrong {wrong}");
        Assert.That(wrong, Is.EqualTo(0));

        int plain = Enumerable.Range(20000000, 2000).First(id => tables.Items.Get(id) is { IsPetItem: false });
        var item = Ms2.Ui.Items.Item.Create(tables.Items, plain, 1);
        item.Uid = 9;
        var skill = tables.Skills.Skills.Values.First(x => x.IsItemKind);
        var r = new CastRecord { Skill = skill, ItemUid = 9 };
        Func<long, Ms2.Ui.Items.Item> find = uid => uid == 9 ? item : null;
        Assert.That(ItemSkillBind.Check(r, find), Is.EqualTo(ItemSkillBind.Step.Go), "no binding rule");
        item.Record = new EquipItem { Id = plain, Uid = 9, Transfer = { Rule = 8 } };
        Assert.That(ItemSkillBind.Check(r, find), Is.EqualTo(ItemSkillBind.Step.Ask), "binds on use, not bound");
        Assert.That(ItemSkillBind.Check(new CastRecord { Skill = skill, ItemUid = 8 }, find), Is.EqualTo(ItemSkillBind.Step.Refused), "item gone");
        r.NoBindCheck = true;
        Assert.That(ItemSkillBind.Check(r, find), Is.EqualTo(ItemSkillBind.Step.Go), "the yes's record is not asked again");
        r.NoBindCheck = false;
        item.Record.Transfer.HasBinding = true;
        Assert.That(ItemSkillBind.Check(r, find), Is.EqualTo(ItemSkillBind.Step.Go), "already bound");

        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.Name = "Tester";
        var box = ItemSkillBind.Box(model, item, skill.Id);
        Assert.That((box.Type, box.Extra, box.ItemUid, box.Args.Single()), Is.EqualTo((0x11, "useBindItemSkill", 9L, skill.Id.ToString())));
        var calls = new List<(long, uint)>();
        var boxes = new Ms2.Ui.Hud.MessageBoxController { UseBindItemSkill = (uid, id) => { calls.Add((uid, id)); return true; }, data = box };
        Assert.That(boxes.HandlePlainTag(1, ItemSkillBind.Tag), Is.True, "no: nothing cast");
        Assert.That(calls, Is.Empty);
        Assert.That(boxes.HandlePlainTag(0, ItemSkillBind.Tag), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { (9L, skill.Id) }), "yes: the box's item and skill");
        boxes.UseBindItemSkill = (_, _) => false;
        Assert.That(boxes.HandlePlainTag(0, ItemSkillBind.Tag), Is.False, "no record: the handler's 0");
        boxes.data = null;
        Assert.That(boxes.HandlePlainTag(0, ItemSkillBind.Tag), Is.True, "no box record: 1");
    }

    /// <summary>MyPC::vfunc_102's item lookup (mypc.cpp:1172-1176): the bag first, then, only for a record with itemUse
    /// (m_bStorageItem), the pet bag. A pet bag potion with itemUse goes on (or asks when it binds on use and is not bound); without
    /// itemUse it is refused; a bag item is found either way.</summary>
    [Test]
    [GameData]
    public void AnItemUseRecordFindsItsItemInThePetBag()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        int plain = Enumerable.Range(20000000, 2000).First(id => tables.Items.Get(id) is { IsPetItem: false });
        var pet = Ms2.Ui.Items.Item.Create(tables.Items, plain, 1);
        pet.Uid = 21;
        var bag = Ms2.Ui.Items.Item.Create(tables.Items, plain, 1);
        bag.Uid = 22;
        var skill = tables.Skills.Skills.Values.First(x => x.IsItemKind);
        Func<long, Ms2.Ui.Items.Item> find = uid => uid == 22 ? bag : null;
        Func<long, Ms2.Ui.Items.Item> findPet = uid => uid == 21 ? pet : null;

        Assert.That(ItemSkillBind.Check(new CastRecord { Skill = skill, ItemUid = 21 }, find, findPet), Is.EqualTo(ItemSkillBind.Step.Refused), "no itemUse: the bag only");
        var use = new CastRecord { Skill = skill, ItemUid = 21, Flag = true };
        Assert.That(ItemSkillBind.Check(use, find, findPet), Is.EqualTo(ItemSkillBind.Step.Go), "itemUse: the pet bag's item");
        Assert.That(ItemSkillBind.Find(use, find, findPet), Is.SameAs(pet));
        pet.Record = new EquipItem { Id = plain, Uid = 21, Transfer = { Rule = 8 } };
        Assert.That(ItemSkillBind.Check(use, find, findPet), Is.EqualTo(ItemSkillBind.Step.Ask), "a pet bag item that binds on use asks first");
        Assert.That(ItemSkillBind.Check(new CastRecord { Skill = skill, ItemUid = 22, Flag = true }, find, findPet), Is.EqualTo(ItemSkillBind.Step.Go), "the bag first");
        Assert.That(ItemSkillBind.Check(new CastRecord { Skill = skill, ItemUid = 22 }, find, findPet), Is.EqualTo(ItemSkillBind.Step.Go));
        Assert.That(ItemSkillBind.Check(new CastRecord { Skill = skill, ItemUid = 23, Flag = true }, find, findPet), Is.EqualTo(ItemSkillBind.Step.Refused), "in neither");
    }
}
