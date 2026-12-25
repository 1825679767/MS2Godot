using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bank used with the pad alone.</summary>
public partial class StoreDialogTests
{
    [Test, GameData]
    public void ThePadReachesEveryPartOfTheBankAndTakesAnItemOutOnce()
    {
        var (bag, _) = BagWith(Item(20000002, 60, 0, 1));
        var w = Rig(1234567);
        w.Book.Apply(new StorageMessage.Extend(6));
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 50, 0)));
        w.Sender.CanMove = _ => true;
        w.C.InventoryBag = () => bag;
        w.C.OpenInventory = () => w.C;
        var (_, n) = LoadNative(w.C, w.Model);
        var f = PadWalk.On(n);
        Assert.That(f.At.Is((int)StorePart.Slot, 0), Is.True);
        PadWalk.ReachesAll(f);
        n.Window.ScrollBy(new(StorePart.Slot), -99);       // the way over the slots moved them on
        Assert.That(f.StandOn((int)StorePart.Slot, 0), Is.True);
        w.Sent.Clear();
        f.Act(PadAct.Confirm);
        Assert.That(w.Sent.Select(m => m.GetType()), Is.EqualTo(new[] { typeof(StorageWithdrawRequest) }));
        w.Sent.Clear();
        f.Move(1, 0);
        Assert.That(f.Act(PadAct.Confirm), Is.False, "nothing on an empty slot");
        Assert.That(w.Sent, Is.Empty);
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    /// <summary>The bank's purse and its larger room have the original's own questions.</summary>
    [Test, GameData]
    public void TheBanksButtonsAskFirst()
    {
        var w = Rig(1234567);
        w.Book.Apply(new StorageMessage.Extend(6));
        var (_, n) = LoadNative(w.C, w.Model);
        var f = PadWalk.On(n);
        w.Sent.Clear();
        foreach (var p in PadWalk.Places(n).Where(p => p.Kind == (int)StorePart.Button))
        {
            f.StandOn(p.Kind, p.Index);
            f.Act(PadAct.Confirm);
        }
        Assert.That(w.Sent.Where(m => m is not StorageCloseRequest), Is.Empty, "the sort button is CStore::RequestClose, the others ask");
        Assert.That(w.Boxes, Is.Not.Empty);
    }

    [Test, GameData]
    public void AFrameWithTheFocusOnTheBankCostsNoMemory()
    {
        var w = Rig(1);
        var f = PadWalk.On(LoadNative(w.C, w.Model).N);
        PadWalk.CostsNothing(f);
        f.StandOn((int)StorePart.Slot, 17);
        PadWalk.CostsNothing(f);
    }
}
