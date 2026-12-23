using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The home design changed flag of the cube answers (FUN_1410c4850, FUN_1410c4b50 and FUN_1410c4e20,
/// cubemapinformationservice_3.cpp:2706-2777) and the fitting doll sweep before a demolish (MyPC::FUN_14152f3c0 and
/// FUN_14152f140, mypc.cpp:4096-4147; FUN_140a66200, inventory.cpp:1661-1690).
/// </summary>
public class FittingDollDemolishTests
{
    const int Known = 50100001, OtherKnown = 50100002, Unknown = 50199999;
    const long OwnAccount = 500, OtherAccount = 600, Self = 1, Alt = 2, Stranger = 77;
    static bool Exists(int id) => id is Known or OtherKnown;
    static CubeItemInfo Item(int id, long uid = 0) => new() { ItemId = id, InstanceId = uid, Count = 1 };

    static CubeCellMap Home(int plotMode)
    {
        var m = new CubeCellMap();
        m.SetHome(OwnAccount, 10, 5, false, plotMode);
        return m;
    }

    static ResponseCubePlace PlaceAt(int key, int id, byte error = 0) => new(ResponseCubePlace.ModePlace, error, 1, key, Item: Item(id));
    static ResponseCubePlace ReplaceAt(int key, int id, byte error = 0) => new(ResponseCubePlace.ModeReplace, error, 1, key, Item: Item(id));

    [Test]
    public void APlaceAnswerMarksTheDesignOnlyInBuildModesWithTheTimerAndAKnownItem()
    {
        // FUN_1410c4850 (:2717-2722): CreateCube branch, then f248 and f330 1 or 3
        int key = CubeCell.Key(1, 2, 0);
        foreach (int mode in new[] { 1, 3 })
            Assert.That(Home(mode).MarksDesignChanged(PlaceAt(key, Known), Exists, true), Is.True, $"plot mode {mode}");
        foreach (int mode in new[] { 0, 2, 4 })
            Assert.That(Home(mode).MarksDesignChanged(PlaceAt(key, Known), Exists, true), Is.False, $"plot mode {mode}");
        var m = Home(1);
        Assert.That(m.MarksDesignChanged(PlaceAt(key, Known), Exists, false), Is.False, "timer flag off");
        Assert.That(m.MarksDesignChanged(PlaceAt(key, Unknown), Exists, true), Is.False, "no item data: no CreateCube");
        Assert.That(m.MarksDesignChanged(PlaceAt(key, Known, error: 3), Exists, true), Is.False, "an error answer");
        Assert.That(m.MarksDesignChanged(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 1, key), Exists, true), Is.False, "no item");
        Assert.That(m.MarksDesignChanged((ResponseCubePlace)null, Exists, true), Is.False);
    }

    [Test]
    public void AReplaceAnswerMarksTheDesignForAPlacedCubeOrAKnownNewItemInPlotModeOne()
    {
        // FUN_1410c4e20 (:2757-2772): GetCubeAtPoint must find a cube; the old placed cube and the new item each mark it
        var m = Home(1);
        int empty = CubeCell.Key(0, 0, 0), map = CubeCell.Key(1, 0, 0), placed = CubeCell.Key(2, 0, 0);
        m.AddMapCube(map);
        Assert.That(m.Place(placed, Item(Known, 9), Exists), Is.True);
        Assert.That(m.MarksDesignChanged(ReplaceAt(empty, Known), Exists, true), Is.False, "no cube at the cell");
        Assert.That(m.MarksDesignChanged(ReplaceAt(map, Unknown), Exists, true), Is.False, "a map cube and no new cube");
        Assert.That(m.MarksDesignChanged(ReplaceAt(map, Known), Exists, true), Is.True, "the new cube");
        Assert.That(m.MarksDesignChanged(ReplaceAt(placed, Unknown), Exists, true), Is.True, "the placed cube's removal");
        Assert.That(m.MarksDesignChanged(ReplaceAt(placed, Known), Exists, false), Is.False, "timer flag off");
        Assert.That(m.MarksDesignChanged(ReplaceAt(placed, Known, error: 1), Exists, true), Is.False, "an error answer");
        Assert.That(m.SendAway(placed, 100, 0), Is.True);
        Assert.That(m.MarksDesignChanged(ReplaceAt(placed, Known), Exists, true), Is.False, "an away cube is not at the point");

        var build3 = Home(3);
        Assert.That(build3.Place(placed, Item(Known, 9), Exists), Is.True);
        Assert.That(build3.MarksDesignChanged(ReplaceAt(placed, Known), Exists, true), Is.False, "plot mode 3 never marks a replace");
    }

    [Test]
    public void ARemoveAnswerMarksTheDesignOnlyForAPlayerPlacedCube()
    {
        // FUN_1410c4b50 (:2733-2741): the fb8 cube at the cell, f330 1 and f248
        var m = Home(1);
        int map = CubeCell.Key(1, 1, 0), placed = CubeCell.Key(3, 1, 0);
        m.AddMapCube(map);
        Assert.That(m.Place(placed, Item(Known), Exists), Is.True);
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, map), true), Is.False, "a map cube");
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, CubeCell.Key(9, 9, 0)), true), Is.False, "an empty cell");
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, placed), true), Is.True);
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, unchecked((int)0x5a000000) | placed), true), Is.True, "the cell's high byte");
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, placed), false), Is.False, "timer flag off");
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(4, 1, placed), true), Is.False, "an error answer");
        var build3 = Home(3);
        Assert.That(build3.Place(placed, Item(Known), Exists), Is.True);
        Assert.That(build3.MarksDesignChanged(new ResponseCubeRemove(0, 1, placed), true), Is.False, "plot mode 3");
        Assert.That(m.Apply(new ResponseCubeRemove(0, 1, placed)), Is.True);
        Assert.That(m.MarksDesignChanged(new ResponseCubeRemove(0, 1, placed), true), Is.False, "the cube is gone");
    }

    [Test]
    public void APlacedCubeIsFoundByItsItemInstance()
    {
        var m = Home(1);
        int key = CubeCell.Key(4, 4, 1);
        m.AddMapCube(CubeCell.Key(0, 0, 0));
        Assert.That(m.Place(key, Item(Known, 4242), Exists, group: 3, floor: 2), Is.True);
        Assert.That(m.TryPlacedCubeOf(4242, out var t), Is.True);
        Assert.That((t.Group, t.Floor), Is.EqualTo((3, 2)));
        Assert.That(m.TryPlacedCubeOf(4243, out _), Is.False);
        Assert.That(m.TryPlacedCubeOf(0, out _), Is.False, "a map cube carries no instance");
    }

    static EquipItem Worn(long uid, long transferOwner = 0, long gemOwner = 0)
    {
        var it = new EquipItem { Id = 11400001, Uid = uid };
        if (transferOwner != 0) { it.Transfer.HasBinding = true; it.Transfer.BindingId = transferOwner; }
        if (gemOwner != 0) it.Socket.Gems.Add(new SocketGem { GemId = 40100001, HasBind = true, BindCharacterId = gemOwner });
        return it;
    }

    static bool OnAccount(long id) => id is Self or Alt;

    static bool HandBack(EquipItem it) => FittingDollDemolish.HandBack(it, null, true, false, Self, false, OnAccount);

    static (CubeCellMap Cells, List<FittingDollEntity> Dolls) Plot()
    {
        var m = Home(1);
        m.Plots.SetOwner(1, 0, "own", OwnAccount);
        m.Plots.SetOwner(2, 0, "other", OtherAccount);
        var dolls = new List<FittingDollEntity>();
        FittingDollEntity Doll(int objectId, long uid, int group, int x, bool placed = true)
        {
            if (placed) Assert.That(m.Place(CubeCell.Key(x, 0, 0), Item(Known, uid), Exists, group: group), Is.True);
            var d = new FittingDollEntity { ObjectId = objectId, InstanceId = uid, ItemId = Known };
            dolls.Add(d);
            return d;
        }
        var a = Doll(5, 7001, 1, 0);
        a.Worn[3] = Worn(1001, transferOwner: Stranger);
        a.Worn[1] = Worn(1002, transferOwner: Self);
        a.Worn[2] = Worn(1003, gemOwner: Stranger);
        a.Worn[4] = Worn(1004, transferOwner: Alt);
        a.Worn[5] = Worn(1005);
        Doll(2, 7002, 1, 1);
        Doll(9, 7003, 2, 2).Worn[1] = Worn(1006, transferOwner: Stranger);
        Doll(1, 7004, 1, 3, placed: false).Worn[1] = Worn(1007, transferOwner: Stranger);
        return (m, dolls);
    }

    [Test]
    public void TheDemolishSweepHandsBackForeignBoundItemsOfTheOwnPlotsDollsThenClosesEachDoll()
    {
        // FUN_14152f3c0: dolls in object id order, only on a plot the own account owns; FUN_14152f140: mode 9 per refused
        // item (reason 4 or 5), then mode 10
        var (cells, dolls) = Plot();
        var sent = new List<IOutPacket>();
        int n = FittingDollDemolish.Send(dolls, cells, OwnAccount, HandBack, sent.Add);
        Assert.That(sent, Is.EqualTo(new IOutPacket[]
        {
            new FittingDollPlotRequest(7002),
            new FittingDollItemRequest(7001, 1003),
            new FittingDollItemRequest(7001, 1001),
            new FittingDollPlotRequest(7001),
        }));
        Assert.That(n, Is.EqualTo(4));
        Assert.That(a(sent[1]), Is.EqualTo(new byte[] { 9, 0x59, 0x1b, 0, 0, 0, 0, 0, 0, 0xeb, 3, 0, 0, 0, 0, 0, 0 }));
        Assert.That(a(sent[3]), Is.EqualTo(new byte[] { 10, 0x59, 0x1b, 0, 0, 0, 0, 0, 0 }));

        sent.Clear();
        Assert.That(FittingDollDemolish.Send(dolls, cells, OtherAccount, HandBack, sent.Add), Is.EqualTo(2), "the other plot's doll");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new FittingDollItemRequest(7003, 1006), new FittingDollPlotRequest(7003) }));
        sent.Clear();
        Assert.That(FittingDollDemolish.Send(dolls, cells, 0, HandBack, sent.Add), Is.Zero, "no plot owned");
        Assert.That(sent, Is.Empty);
        Assert.That(FittingDollDemolish.Send(Array.Empty<FittingDollEntity>(), cells, OwnAccount, HandBack, sent.Add), Is.Zero);
        Assert.That(sent, Is.Empty);

        static byte[] a(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
    }

    [Test]
    public void TheRemoveReturnHandsBackOneDollOfTheOwnPlotByItsCubeUid()
    {
        // MyPC::FUN_14152f140 alone (the cube remove): the doll of that id, on a plot the own account owns
        var (cells, dolls) = Plot();
        var sent = new List<IOutPacket>();
        Assert.That(FittingDollDemolish.Return(7001, dolls, cells, OwnAccount, HandBack, sent.Add), Is.EqualTo(3));
        Assert.That(sent, Is.EqualTo(new IOutPacket[]
        {
            new FittingDollItemRequest(7001, 1003),
            new FittingDollItemRequest(7001, 1001),
            new FittingDollPlotRequest(7001),
        }));
        sent.Clear();
        Assert.That(FittingDollDemolish.Return(7002, dolls, cells, OwnAccount, HandBack, sent.Add), Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new FittingDollPlotRequest(7002) }), "nothing to hand back still closes");
        sent.Clear();
        Assert.That(FittingDollDemolish.Return(7003, dolls, cells, OwnAccount, HandBack, sent.Add), Is.Zero, "another account's plot");
        Assert.That(FittingDollDemolish.Return(7004, dolls, cells, OwnAccount, HandBack, sent.Add), Is.Zero, "no placed cube");
        Assert.That(FittingDollDemolish.Return(9999, dolls, cells, OwnAccount, HandBack, sent.Add), Is.Zero, "no doll of that id");
        Assert.That(FittingDollDemolish.Return(7001, dolls, null, OwnAccount, HandBack, sent.Add), Is.Zero);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public void TheOwnPlayerItemCheckGivesTheClientsReasons()
    {
        // FUN_140a66200 (inventory.cpp:1661-1690)
        int Reason(EquipItem it, ItemData data = null, bool hasPlayer = true, bool dead = false, bool skinShare = false)
        {
            bool ok = ItemBinding.UsableByOwnPlayer(it, data, hasPlayer, dead, Self, skinShare, OnAccount, out int r);
            return ok ? 0 : r;
        }
        Assert.That(Reason(Worn(1)), Is.Zero, "unbound");
        Assert.That(Reason(Worn(1, transferOwner: Self)), Is.Zero, "bound to the player");
        Assert.That(Reason(Worn(1, transferOwner: Alt)), Is.EqualTo(3));
        Assert.That(Reason(Worn(1, gemOwner: Alt)), Is.EqualTo(2));
        Assert.That(Reason(Worn(1, transferOwner: Stranger)), Is.EqualTo(4));
        Assert.That(Reason(Worn(1, gemOwner: Stranger)), Is.EqualTo(5));
        Assert.That(Reason(Worn(1, transferOwner: Stranger, gemOwner: Stranger)), Is.EqualTo(4), "the transfer binding first");
        Assert.That(Reason(Worn(1, transferOwner: Stranger), hasPlayer: false), Is.EqualTo(1));
        Assert.That(Reason(Worn(1), dead: true), Is.EqualTo(1));
        Assert.That(Reason(null), Is.EqualTo(1));
        var skin = new ItemData { Id = 11400001, SkinType = 1 };
        Assert.That(Reason(Worn(1, transferOwner: Stranger), skin, skinShare: true), Is.Zero, "the account skin rule");
        Assert.That(Reason(Worn(1, gemOwner: Stranger), skin, skinShare: true), Is.EqualTo(2), "a gem under the skin rule");
        Assert.That(Reason(Worn(1, transferOwner: Stranger), skin), Is.EqualTo(4), "the skin rule off");
        Assert.That(HandBack(Worn(1, transferOwner: Alt)), Is.False);
        Assert.That(HandBack(Worn(1, gemOwner: Stranger)), Is.True);
    }

    /// <summary>FittingDollSlot::DestroyDollItem's question (fittingdollslot_2.cpp:329): why the item cannot come back to the bag, and
    /// whose it is.</summary>
    [Test]
    public void AnItemBoundToAnotherIsNamedBeforeItIsDestroyed()
    {
        static (int, string) Ask(EquipItem it, bool dead = false) => FittingDollDemolish.DestroyReason(it, null, true, dead, Self, false, OnAccount);
        var strangers = Worn(1, transferOwner: Stranger);
        strangers.Transfer.BindingName = "Zoe";
        Assert.That(Ask(strangers), Is.EqualTo((4, "Zoe")));
        Assert.That(Ask(Worn(2, gemOwner: Stranger)).Item1, Is.EqualTo(5));
        Assert.That(Ask(Worn(3, transferOwner: Alt)).Item1, Is.EqualTo(3));
        Assert.That(Ask(Worn(4, transferOwner: Self)), Is.EqualTo((0, "")));
        Assert.That(Ask(Worn(5)), Is.EqualTo((0, "")));
        Assert.That(Ask(Worn(6), dead: true).Item1, Is.EqualTo(1));
    }
}
