using System.Collections.Generic;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The hooks the scene fills from the data tables, with the tables of each data set.</summary>
[DataFixture]
[NonParallelizable]   // the shared item table makes its rows on demand
public sealed class ControllerHookDataTests
{
    static GameTables Tables() => GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");

    /// <summary>CGuildManager::FUN_1413bb490 (guildmanager.cpp:1046): with the item table of the data set the master's gift goes
    /// out, one over the slot max does not, and the item tagged for oneself goes to nobody else.</summary>
    [Test, GameData]
    public void TheStorageGiftReadsTheItemTable()
    {
        const int toMeOnly = 20301138;   // the one item with the tag, in both data sets
        var items = Tables().Items;
        Assert.That(ItemTags.ByName(GuildBook.StorageItemOnlyToMeTag), Is.EqualTo(0xd7));
        Assert.That(new[] { items.Get(toMeOnly).StringTag, items.Get(toMeOnly).AttributeTag }.Select(ItemTags.ByName), Does.Contain(0xd7));
        int plain = 20301138 - 1;
        while (items.Get(plain) is not { SlotMax: > 1, StringTag: "" }) plain--;
        int max = (int)items.Get(plain).SlotMax;

        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var b = GuildDialogTests.InGuild();
        b.Send = sent.Add;
        b.Notice += (t, _, _) => notices.Add(t);
        b.Info.Members.Add(new GuildMember { Mode = 3, Grade = 1, Name = "Bo", CharId = 13, Level = 5, Triple = (0, 0, 0) });
        b.Info.StorageItems.Add(new GuildStorageItem { ItemId = plain, Rank = 1, Count = max + 1 });
        b.Info.StorageItems.Add(new GuildStorageItem { ItemId = toMeOnly, Rank = 1, Count = 1 });
        b.UseItems(items);

        Assert.That(b.SendStorageGift(new GuildStorageItem { ItemId = plain, Rank = 1, Count = max + 1 }, "Bo"), Is.False, "over the slot max");
        Assert.That(b.SendStorageGift(new GuildStorageItem { ItemId = toMeOnly, Rank = 1, Count = 1 }, "Bo"), Is.False, "only to oneself");
        Assert.That(notices, Is.EqualTo(new[] { "s_guild_err_storage_over_slot_max_count", "s_guild_err_storage_send_only_to_me" }));
        Assert.That(sent, Is.Empty);
        Assert.That(b.SendStorageGift(new GuildStorageItem { ItemId = plain, Rank = 1, Count = max }, "Bo"), Is.True);
        Assert.That(sent.Single(), Is.InstanceOf<GuildStorageGiftRequest>());
    }

    /// <summary>FindBestBuffItemId (@0x140dd5340, smartpush.cpp:1507) over the table's boost items: each push finds an item of its own
    /// kind among all of them, the one that lasts longest, and none in a bag of the other kinds.</summary>
    [Test, GameData]
    public void EachGatheringPushFindsItsOwnBoostItem()
    {
        var t = Tables();
        // mining, ranching, foraging, farming: the special ability and its items
        var kinds = new (int Ability, int[] Ids)[]
        {
            (0x43, Enumerable.Range(20000343, 7).ToArray()), (0x44, Enumerable.Range(20000350, 7).ToArray()),
            (0x47, Enumerable.Range(20000419, 6).Append(20000444).ToArray()), (0x48, Enumerable.Range(20000407, 6).Append(20000445).ToArray()),
        };
        int Best(IEnumerable<int> ids, int ability) => SmartPushManager.BestBuffItemId(
            ids.Where(id => t.Items.Get(id) != null).Select(id => Item.Create(t.Items.Get(id), 1)), t.Skills.Skills, t.Additional, ability);
        uint Lasts(int id)
        {
            var data = t.Items.Get(id);
            return t.Skills.Skills.GetSkillLevelData((uint)data.SkillId, data.SkillLevel).Additional
                .Max(a => t.Additional.GetLevel(a.Item1, a.Item2)?.DurationTick ?? 0);
        }
        var all = kinds.SelectMany(k => k.Ids).ToList();
        foreach (var (ability, ids) in kinds)
        {
            int best = Best(all, ability);
            Assert.That(ids, Does.Contain(best), $"ability {ability:x}");
            foreach (int id in ids)
                if (Best(new[] { id }, ability) == id)
                    Assert.That(Lasts(best), Is.GreaterThanOrEqualTo(Lasts(id)), $"ability {ability:x} item {id}");
            Assert.That(Best(all.Except(ids), ability), Is.Zero, $"ability {ability:x} in a bag without its items");
        }
    }

    /// <summary>questmanager_2.cpp:1200: the refusal names the item with the alliance quest ticket's tag 0xd1; it used to name none.</summary>
    [Test, GameData]
    public void TheAllianceTicketHasItsName()
    {
        var t = Tables();
        int id = t.Items.TagItemId(0xd1);
        Assert.That(QuestNotices.TicketName(t), id == 0 ? Is.Null : Is.Not.Null.And.Not.Empty);
        if (id != 0) Assert.That(QuestNotices.TicketName(t), Is.EqualTo(t.ItemName(id)));
    }

    /// <summary>OnCreatePC at the limit (uicharacterlistdialog.cpp:1443-1459): message 9 with the number in it.</summary>
    [Test, GameData]
    public void TheCharacterLimitBoxNamesTheLimit()
    {
        string text = CharacterListController.LimitText(Tables().Common, 37);
        Assert.That(text, Does.Contain("37").And.Not.Contain("{0"));
    }

    /// <summary>The numbers and texts the wired hooks read: the days before a storage gift (guildmanager.cpp:2972), the market's notice
    /// line (meratmarketman.cpp:1517) and the buff lines of the two extend boxes.</summary>
    [Test, GameData]
    public void TheWiredHooksHaveTheirConstantsAndTexts()
    {
        var t = Tables();
        var k = FeatureElements.Constants(TestData.Packs(DataSets.Dir()));
        Assert.That(t.GuildStorageGiftNeedPeriod, Is.EqualTo(k.Int("guildStorageGiftNeedPeriod", 7)).And.Positive);
        Assert.That(t.PropertyProtectionTime, Is.EqualTo(k.Int("PropertyProtectionTime", 0)));
        Assert.That(t.Common(0xa46), Is.Not.Null.And.Not.Empty);
        foreach (string key in new[] { "s_msg_auto_play_instrument_extend_showcurrentduration_buff_desc", "s_msg_autofishing_extend_showcurrentduration_buff_desc" })
            Assert.That(t.Common(key), Is.Not.Null.And.Not.Empty, key);
    }

    /// <summary>PCGemEquip::IsSlotHidden (@0x1412706f0, gemslot_2.cpp:219): the first transparency gem answers for the slot.</summary>
    [Test]
    public void ATransparencyGemHidesTheSlotsItNames()
    {
        var capOnly = new EquipItem { GemType = 1, GemHidden = new[] { true, false } };
        var other = new EquipItem { GemType = 2, GemHidden = new[] { true, true } };
        Assert.That(GemEquip.IsSlotHidden(new[] { other, capOnly }, 0), Is.True);
        Assert.That(GemEquip.IsSlotHidden(new[] { other, capOnly }, 1), Is.False);
        Assert.That(GemEquip.IsSlotHidden(new[] { capOnly }, 9), Is.False, "past the flags");
        Assert.That(GemEquip.IsSlotHidden(new[] { other }, 0), Is.False, "another gem's record");
        Assert.That(GemEquip.IsSlotHidden(null, 0), Is.False);
    }
}
