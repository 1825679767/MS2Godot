using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The waiting bag moves over a bag's cells (no game data): what is predicted, confirm, keep, drop, timeout.</summary>
public class BagMovePredictionTests
{
    // tab = id / 10000000: ids 1-3 on tab 0, 20000001 on tab 2; 10 cells a tab
    static (ItemBook, InventoryView) Bag()
    {
        var b = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 10 };
        b.Apply(new ItemMessage.LoadTab(0, new[]
        {
            new EquipItem { Id = 1, Uid = 1, InventorySlot = 0, Amount = 1 },
            new EquipItem { Id = 2, Uid = 2, InventorySlot = 1, Amount = 1 },
            new EquipItem { Id = 1, Uid = 3, InventorySlot = 2, Amount = 1 },
        }));
        b.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20000001, Uid = 4, InventorySlot = 0, Amount = 1 } }));
        return (b, new InventoryView(b));
    }

    [Test]
    public void OnlyAMoveToAnEmptyCellOrASwapWithAnotherIdIsPredicted()
    {
        var (_, v) = Bag();
        var p = new BagMovePrediction(null);
        Assert.That(p.Predict(v, 0, 0, 0, 0), Is.False, "the same cell");
        Assert.That(p.Predict(v, 0, 5, 6, 0), Is.False, "an empty source");
        Assert.That(p.Predict(v, 0, 0, 10, 0), Is.False, "past the tab");
        Assert.That(p.Predict(v, 0, 0, 2, 0), Is.False, "the same id: the server may stack");
        Assert.That(p.Predict(v, 0, 0, 1, 0), Is.True, "a swap with another id");
        Assert.That((p.ShownUid(v, 0, 0), p.ShownUid(v, 0, 1)), Is.EqualTo((2L, 1L)));
        Assert.That(p.Predict(v, 0, 1, 5, 0), Is.True, "the shown item, moved on");
        Assert.That((p.ShownUid(v, 0, 0), p.ShownUid(v, 0, 1), p.ShownUid(v, 0, 5)), Is.EqualTo((2L, 0L, 1L)));
        Assert.That(p.ShownUid(v, 2, 0), Is.EqualTo(4L), "another tab is the view's");
        Assert.That(v.Cells(0)[0].Uid, Is.EqualTo(1L), "the view is not written");

        for (int i = 0; i < BagMovePrediction.MaxMoves; i++) p.Predict(v, 2, i % 2, 1 - i % 2, 0);
        Assert.That(p.Pending, Is.EqualTo(BagMovePrediction.MaxMoves), "a further move drops the oldest");
    }

    [Test]
    public void ReconcileConfirmsKeepsAndDrops()
    {
        var (b, v) = Bag();
        var shown = new List<(int, int)>();
        var p = new BagMovePrediction((t, s) => shown.Add((t, s)));
        p.Predict(v, 0, 0, 5, 0);                                             // uid 1: 0 -> 5
        p.Predict(v, 2, 0, 3, 0);                                             // tab 2: uid 4: 0 -> 3
        p.Predict(v, 0, 5, 6, 0);                                             // uid 1 on: 5 -> 6
        b.Apply(new ItemMessage.Move(0, 0, 1, 5));                           // the first answered
        p.Reconcile(v);
        Assert.That(p.Pending, Is.EqualTo(2), "the second of tab 0 waits on the answered cells; tab 2 is untouched");
        Assert.That(shown, Is.Empty);
        b.Apply(new ItemMessage.Move(0, 5, 1, 6));
        p.Reconcile(v);
        Assert.That(p.Pending, Is.EqualTo(1));
        Assert.That(p.ShownUid(v, 2, 3), Is.EqualTo(4L));

        b.Apply(new ItemMessage.Remove(4));                                   // tab 2 answered otherwise
        p.Reconcile(v);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.EqualTo(new[] { (2, 0), (2, 3) }));
    }

    [Test]
    public void TheNewestConfirmedTakesTheOlderOnesAndAMoveBuiltOnADroppedOneIsDropped()
    {
        var (b, v) = Bag();
        var shown = new List<(int, int)>();
        var p = new BagMovePrediction((t, s) => shown.Add((t, s)));
        p.Predict(v, 0, 0, 5, 0);
        p.Predict(v, 0, 5, 6, 0);
        b.Apply(new ItemMessage.Move(0, 0, 1, 5));                           // both answered before one update
        b.Apply(new ItemMessage.Move(0, 5, 1, 6));
        p.Reconcile(v);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.Empty);

        p.Predict(v, 0, 6, 7, 0);                                             // uid 1: 6 -> 7
        p.Predict(v, 0, 7, 8, 100);                                           // then 7 -> 8
        b.Apply(new ItemMessage.Remove(1));                                   // neither: both shown again
        p.Reconcile(v);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.EqualTo(new[] { (0, 6), (0, 7), (0, 7), (0, 8) }));

        shown.Clear();
        p.Predict(v, 0, 1, 7, 0);
        p.Predict(v, 0, 2, 8, 500);
        p.Expire(BagMovePrediction.TimeoutMs - 1);
        Assert.That(p.Pending, Is.EqualTo(2));
        p.Expire(BagMovePrediction.TimeoutMs);
        Assert.That(p.Pending, Is.EqualTo(1));
        Assert.That(shown, Is.EqualTo(new[] { (0, 1), (0, 7) }));
        p.Clear(false);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Has.Count.EqualTo(2));
    }
}
