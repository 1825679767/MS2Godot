using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The mastery rules that live outside the dialog (MasteryEvents) and the bag count the precheck uses (InventoryCount):
/// OnMastery's modes, the mode drops of a SkillDamage record on the own player, and FUN_140a5f180.
/// </summary>
[DataFixture]
public class MasteryEventsTests
{
    static SkillDamage Damage(byte mode, int owner, int region, int target, params long[] hits) => new()
    {
        Mode = mode,
        OwnerId = owner,
        RegionId = region,
        Targets = { new HitTarget(target, hits.Select(h => new Hit(1, h)).ToArray(), default, default) },
    };

    static MasteryEvents.ExpNotice N(string key, object arg, int kind) => new(key, arg, kind);

    [Test]
    public void FishingGradeUpAndInstrumentGainTellTheirLine()
    {
        string Name(int g) => "Lv" + g;
        // scenestategame.cpp:3938-3944: the fishing lines are FUN_1412751b0(.., 10), the instrument line (:3957) is 0x14
        Assert.That(MasteryEvents.OnExpNotice(1, 5, 2, true, 3, 21, Name), Is.EqualTo(N("s_fishing_grade_up", "Lv3", TalkKind.UserNotice)));
        Assert.That(MasteryEvents.OnExpNotice(1, 5, 20, true, 21, 21, Name), Is.EqualTo(N("s_fishing_grade_up_max", "Lv21", TalkKind.UserNotice)));
        Assert.That(TalkKind.UserNotice, Is.EqualTo(10));
        Assert.That(MasteryEvents.OnExpNotice(1, 5, 2, false, 2, 21, Name), Is.Null, "no grade up, no line");
        Assert.That(MasteryEvents.OnExpNotice(2, 7, 1, false, 1, 4, Name), Is.EqualTo(N("s_play_instrument_mastery", 7u, TalkKind.SystemNotice)));
        Assert.That(MasteryEvents.OnExpNotice(2, 0, 1, false, 1, 4, Name), Is.Null, "no gain");
        Assert.That(MasteryEvents.OnExpNotice(2, 7, 4, false, 4, 4, Name), Is.Null, "the top instrument grade");
        Assert.That(MasteryEvents.OnExpNotice(3, 7, 1, true, 2, 4, Name), Is.Null, "a production type has none");
    }

    static GameEventMessage PetMasteryEvents(byte kind, params GameRuleSaleEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { GameRuleSaleEvents = e };

    static GameEventMessage RemovedIds(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void PetTamingGainTellsItsLineByTheRunningEventOfItsSubType()
    {
        // scenestategame.cpp:3961-3982: subType 0xc80 asks IsPetMasteryEventActive (m_d88), any other FUN_14047f300 (m_dd8)
        string Name(int g) => "Lv" + g;
        const int other = 7;
        ExpNoticeOf(null, MasteryEvents.PetMasterySubType, "s_pettaming_mastery");
        var rule = new GameRuleSales();
        ExpNoticeOf(rule, MasteryEvents.PetMasterySubType, "s_pettaming_mastery");
        ExpNoticeOf(rule, other, "s_pettaming_mastery");
        // an event with a pet mastery rate and no taming rate: only the 0xc80 subType sees it
        rule.Apply(PetMasteryEvents(0, new GameRuleSaleEvent(GameRuleSaleKind.PetMastery, 1, 5000, TamingRate: 0)));
        ExpNoticeOf(rule, MasteryEvents.PetMasterySubType, "s_pettaming_mastery_event");
        ExpNoticeOf(rule, other, "s_pettaming_mastery");
        // a second event with a taming rate and no mastery rate: the other subTypes see it
        rule.Apply(PetMasteryEvents(0, new GameRuleSaleEvent(GameRuleSaleKind.PetMastery, 2, 0, TamingRate: 2000)));
        ExpNoticeOf(rule, other, "s_pettaming_mastery_event");
        // removing by id takes both rates of the event
        rule.Apply(RemovedIds(1));
        ExpNoticeOf(rule, MasteryEvents.PetMasterySubType, "s_pettaming_mastery");
        ExpNoticeOf(rule, other, "s_pettaming_mastery_event");
        rule.Apply(RemovedIds(2));
        ExpNoticeOf(rule, other, "s_pettaming_mastery");

        void ExpNoticeOf(GameRuleSales r, int subType, string key)
        {
            // the line comes on every pet taming exp change, grade up or not, with the gain as its argument, kind 0x14
            Assert.That(MasteryEvents.OnExpNotice(0xb, 12, 1, false, 1, 4, Name, subType, r),
                Is.EqualTo(N(key, 12u, TalkKind.SystemNotice)), $"subType {subType:x}");
        }
    }

    [Test]
    public void AnOpenFishingBookAndInstrumentBarAreRefreshedByTheirExpChange()
    {
        // scenestategame.cpp:3945-3954: type 1 redoes the open book's SetFisher, type 2 the open instrument dialog's mastery bar
        Assert.That(MasteryEvents.OnExpChanged(1, false).FisherBook, Is.True);
        Assert.That(MasteryEvents.OnExpChanged(2, false).InstrumentBar, Is.True);
        foreach (int type in new[] { 0xb, 3, 5, 7 })
        {
            var u = MasteryEvents.OnExpChanged(type, true);
            Assert.That((u.FisherBook, u.InstrumentBar), Is.EqualTo((false, false)), $"type {type}");
        }
    }

    [Test]
    [GameData]
    public void TheNoticeStringsExistInTheData()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        foreach (var key in new[] { "s_fishing_grade_up", "s_fishing_grade_up_max", "s_play_instrument_mastery", "s_pettaming_mastery", "s_pettaming_mastery_event" })
            Assert.That(tables.Common(key), Is.Not.Null.And.Not.Empty, key);
    }

    [Test]
    public void ModeThreeNeedsItsPcAndModeFiveItsRegion()
    {
        // mode 6 as the reader builds it: no owner (0, not in the field), one record per target; the record's own id is
        // the target, so the object test must look at it and not at the unset owner
        var splash = Damage(6, 0, 0, 5, -2);
        Assert.That(MasteryEvents.SelfRecords(splash, 5, _ => true, id => id == 5, _ => true), Is.EqualTo(new long[] { -2 }),
            "mode 6: the record's own object (5) is in the field");
        Assert.That(MasteryEvents.SelfRecords(splash, 5, _ => true, _ => false, _ => true), Is.Empty,
            "mode 6: no object in the field, no record");
        Assert.That(MasteryEvents.SelfRecords(splash, 6, _ => true, id => id == 5, _ => true), Is.Empty, "not the own object");

        var d3 = Damage(3, 77, 0, 5, -10);
        d3.TargetId = 5;
        Assert.That(MasteryEvents.SelfRecords(d3, 5, _ => false, _ => true, _ => true), Is.Empty, "mode 3: the PC hit is not in the field");
        Assert.That(MasteryEvents.SelfRecords(d3, 5, id => id == 77, _ => true, _ => true), Is.Empty,
            "mode 3: OnDotDamage tests the object hit (the second int), not the attacker");
        Assert.That(MasteryEvents.SelfRecords(d3, 5, id => id == 5, _ => true, _ => false), Is.EqualTo(new long[] { -10 }));

        var d5 = Damage(5, 77, 900, 5, -20);
        Assert.That(MasteryEvents.SelfRecords(d5, 5, _ => true, _ => true, _ => false), Is.Empty, "mode 5: the region skill object is gone");
        Assert.That(MasteryEvents.SelfRecords(d5, 5, _ => false, _ => true, id => id == 900), Is.EqualTo(new long[] { -20 }));

        var d1 = Damage(1, 0, 0, 5, -3, -4);
        Assert.That(MasteryEvents.SelfRecords(d1, 5, _ => false, _ => false, _ => false), Is.EqualTo(new long[] { -7 }), "mode 1 has no owner test");
        Assert.That(MasteryEvents.SelfRecords(d1, 6, _ => true, _ => true, _ => true), Is.Empty, "another target");
        Assert.That(MasteryEvents.SelfRecords(Damage(0, 0, 0, 5, -1), 5, _ => true, _ => true, _ => true), Is.Empty, "mode 0 is a cast");
    }

    [Test]
    public void AHealDoesNotCancelWhereAHitDoes()
    {
        Assert.That(MasteryEvents.CancelsCraft(-1), Is.True);
        Assert.That(MasteryEvents.CancelsCraft(0), Is.False);
        Assert.That(MasteryEvents.CancelsCraft(30), Is.False);
    }

    [Test]
    public void ModeZeroSkipsTheOtherSystemsAndRedrawsTabsOnlyOnAGradeUp()
    {
        foreach (int type in new[] { 1, 2, 0xb })
        {
            var u = MasteryEvents.OnExpChanged(type, true);
            Assert.That((u.Dialog, u.Tabs, u.GameMenu, u.LevelGuide, u.FieldObjects, u.HomemadeCubeSounds), Is.EqualTo((false, false, false, false, 0, false)), $"type {type}");
        }

        var same = MasteryEvents.OnExpChanged(7, false);
        Assert.That((same.Dialog, same.Tabs, same.GameMenu), Is.EqualTo((true, false, false)));

        var up = MasteryEvents.OnExpChanged(7, true);
        Assert.That((up.Dialog, up.Tabs, up.GameMenu), Is.EqualTo((true, true, true)), "a grade up redoes the tabs and the menu count");
    }

    [Test]
    public void ModeZeroRedoesTheGatheringObjectsForTheProductionTypes()
    {
        foreach (int type in new[] { 3, 4, 5, 6 })
            Assert.That(MasteryEvents.OnExpChanged(type, false).FieldObjects, Is.EqualTo(6), $"type {type}");
        foreach (int type in new[] { 0, 1, 2, 7, 8, 9, 10, 0xb })
            Assert.That(MasteryEvents.OnExpChanged(type, true).FieldObjects, Is.EqualTo(0), $"type {type}");
    }

    [Test]
    public void ModeOneAddsTheLevelGuideAndRedrawsAlways()
    {
        var u = MasteryEvents.OnRewardReceived(7003);
        Assert.That(u.LevelGuide, Is.True);
        Assert.That((u.Type, u.Grade), Is.EqualTo((7, 3)));
        Assert.That((u.Dialog, u.Tabs, u.GameMenu), Is.EqualTo((true, true, true)));
        Assert.That(MasteryEvents.OnCrafted(7).Tabs, Is.False, "mode 2 only sets the pending sub");
    }

    // ---- FUN_140a5f180 -------------------------------------------------------------------------------------------

    static EquipItem Item(int id, int rarity = 1, int amount = 2, long expires = 0) => new()
    {
        Id = id, Rarity = rarity, Amount = amount, ExpiryTime = expires,
    };

    static ItemDataTable Table()
    {
        var d = DataSets.Dir();
        return GameTables.Shared(new Ms2.Formats.Pack.PackSet(d), "en").Items;
    }

    const int Potion = 20000004, PetItem = 60000001, MaidItem = 50800001;   // consumable, pet and maid (itemdata/002, /600, /508)

    [Test]
    [GameData]
    public void TheCountSkipsItemsTheCharacterMayNotUse()
    {
        var table = Table();
        int id = Potion;
        Assert.That(table.Get(id), Is.Not.Null, "the consumable's data");

        var items = new[]
        {
            Item(id),
            Item(id, amount: 3),
            Item(id, rarity: 2, amount: 5),
            new EquipItem { Id = id, Rarity = 1, Amount = 9, Transfer = { HasBinding = true, BindingId = 999 } },
            new EquipItem { Id = id, Rarity = 1, Amount = 9, ExpiryTime = 50 },
        };
        Assert.That(InventoryCount.ById(items, table, id, 0, 100, 1000), Is.EqualTo(10), "every rarity; the other character's binding and the expired one do not count");
        Assert.That(InventoryCount.ById(items, table, id, 2, 100, 1000), Is.EqualTo(5), "rarity 2 only");
        Assert.That(InventoryCount.ById(items, table, id, 3, 100, 1000), Is.Zero);
    }

    [Test]
    [GameData]
    public void TheFirstUidOfAnIdSkipsWhatTheCharacterMayNotUseAndGivesNoneWithoutData()
    {
        var table = Table();
        var items = new[]
        {
            new EquipItem { Id = Potion + 1, Uid = 10 },
            new EquipItem { Id = Potion, Uid = 11, ExpiryTime = 50 },                                  // expired
            new EquipItem { Id = Potion, Uid = 12, Transfer = { HasBinding = true, BindingId = 999 } },   // bound to another
            new EquipItem { Id = Potion, Uid = 13 },
            new EquipItem { Id = Potion, Uid = 14 },
        };
        Assert.That(InventoryCount.FirstUidById(items, table, Potion, 5, 100), Is.EqualTo(13), "the first usable one in bag order");
        Assert.That(InventoryCount.FirstUidById(items, table, Potion, 999, 100), Is.EqualTo(12), "bound to this character: usable");
        Assert.That(InventoryCount.FirstUidById(items, table, Potion, 5, 10), Is.EqualTo(11), "not yet expired");
        Assert.That(InventoryCount.FirstUidById(items, table, 0, 5, 100), Is.Zero, "id 0");
        Assert.That(InventoryCount.FirstUidById(items, table, 2, 5, 100), Is.Zero, "an id with no data");
        Assert.That(InventoryCount.FirstUidById(items, table, Potion + 2, 5, 100), Is.Zero, "none of the id in the bag");
        Assert.That(InventoryCount.FirstUidById(null, table, Potion, 5, 100), Is.Zero);
    }

    [Test]
    [GameData]
    public void APetAndAMaidItemAreUsableAfterTheirExpiryWhereAnItemIsNot()
    {
        var table = Table();
        Assert.That(table.Get(PetItem)?.IsPetItem, Is.True, "the pet item's data");
        var pet = new[] { new EquipItem { Id = PetItem, Rarity = 1, Amount = 1, ExpiryTime = 50 } };
        Assert.That(InventoryCount.ById(pet, table, PetItem, 0, 1, 1000), Is.EqualTo(1), "a pet is exempt from IsExpired");

        Assert.That(table.Get(MaidItem)?.HasMaidId, Is.True, "the maid item's data");
        var maid = new[] { new EquipItem { Id = MaidItem, Rarity = 1, Amount = 1, ExpiryTime = 50 } };
        Assert.That(InventoryCount.ById(maid, table, MaidItem, 0, 1, 1000), Is.EqualTo(1), "HasMaidId keeps an expired maid usable");
    }
}
