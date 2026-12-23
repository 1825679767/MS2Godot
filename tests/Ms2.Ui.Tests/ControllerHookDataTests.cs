using System.Collections.Generic;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The hooks the scene fills from the data tables, with the tables of each data set.</summary>
[DataFixture]
public sealed class ControllerHookDataTests
[NonParallelizable]   // the shared item table makes its rows on demand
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
}
