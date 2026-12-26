using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// FurnishingStorage mode 5 (CSceneStateGame::OnFurnishingStorage, scenestategame.cpp:2771-2785): the item event dispatcher's
/// vfunc_16 for a stored stack, which UIMessengerBrowser::vfunc_17 (uimessenger.cpp:3534) writes as the bag's new-item line
/// (FUN_1412750f0, 0x2ba / 0x2b9) with the packet's count.
/// </summary>
[DataFixture]
public class FurnishingNoticeTests
{
    [Test, GameData]
    public void TheObtainedNoticeOfAStoredStackWritesTheTakeItemLine()
    {
        var m = HudTests.Model();
        var log = new MessengerBrowser(m);
        var stock = new FurnishingStock();
        var unwatch = log.WatchFurnishing(stock);
        const int id = 50100001;
        var e = new EquipItem { Id = id, Uid = 0x55, Rarity = 1, Amount = 4 };
        stock.Apply(new FurnishingStorage(3, 1, id, 0x55, 1, 0, e, 0));
        var item = InventoryController.ToItem(e, m.Tables.Items);
        Assert.That(item, Is.Not.Null, $"{DataSets.Var} item {id}");
        string name = new ItemTooltip(m, 0).Name(item);
        int before = log.Logs.Count();

        stock.Apply(new FurnishingStorage(5, 0, 0, 0x55, 0, 0, null, 2));
        Assert.That(log.Logs.Count(), Is.EqualTo(before + 1), "mode 5 of a stored stack writes one line");
        Assert.That(log.Logs.Last().Kind, Is.EqualTo(TalkKind.Item));
        Assert.That(log.Logs.Last().Msg, DataSets.Name == "cms2" ? Does.Contain($"{name}</FONT></a>").And.Contain("2") : Does.Contain($"{name}</FONT></a> x2"));

        // an uid the storage does not hold: FindItemByUid finds nothing, no line
        stock.Apply(new FurnishingStorage(5, 0, 0, 0x66, 0, 0, null, 3));
        Assert.That(log.Logs.Count(), Is.EqualTo(before + 1));

        unwatch();
        stock.Apply(new FurnishingStorage(5, 0, 0, 0x55, 0, 0, null, 1));
        Assert.That(log.Logs.Count(), Is.EqualTo(before + 1), "unwatched");
    }

    /// <summary>A bulk build (a model house, an interior package) sends ResponseCube 0x20, one mode 5 per cube, then 0x21: MyPC
    /// m_n15e4 (scenestategame.cpp:10378-10393) holds every line of the build (:2777-2783); a single buy after it writes one.</summary>
    [Test, GameData]
    public void ACubeBuildWritesNoTakeItemLineUntilItEnds()
    {
        var m = HudTests.Model();
        var log = new MessengerBrowser(m);
        var hold = new CubeNoticeHold();
        var stock = new FurnishingStock { Hold = hold };
        var unwatch = log.WatchFurnishing(stock);
        const int id = 50100001;
        stock.Apply(new FurnishingStorage(3, 1, id, 0x55, 1, 0, new EquipItem { Id = id, Uid = 0x55, Rarity = 1, Amount = 40 }, 0));
        int before = log.Logs.Count();

        Assert.That(hold.Apply(CubeNoticeHold.ModeHold, ownPc: true), Is.True);
        for (int i = 0; i < 40; i++) stock.Apply(new FurnishingStorage(5, 0, 0, 0x55, 0, 0, null, 1));
        Assert.That(log.Logs.Count(), Is.EqualTo(before), "held: no line during the build");
        hold.Apply(CubeNoticeHold.ModeRelease, ownPc: true);
        stock.Apply(new FurnishingStorage(5, 0, 0, 0x55, 0, 0, null, 1));
        Assert.That(log.Logs.Count(), Is.EqualTo(before + 1), "a single buy after the build: one line");
        unwatch();
    }
}
