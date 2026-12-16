using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The waiting quick slot edits over a page (no game data): the server's HotBar moves, confirm, keep, drop.</summary>
public class QuickSlotPredictionTests
{
    static readonly QuickSlotEntry A = new(1, 0, 0), B = new(2, 0, 0), C = new(3, 0, 0), I = new(4, 20000001, 55);

    static ServerKeyTable Page(params (int, QuickSlotEntry)[] slots)
    {
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { slots })));
        return t;
    }

    static void Answer(ServerKeyTable t, params (int, QuickSlotEntry)[] slots) =>
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { slots })));

    [Test]
    public void AMoveFollowsTheServersHotBar()
    {
        var shown = new List<(int, int)>();
        var p = new QuickSlotPrediction((pg, s) => shown.Add((pg, s)));
        var t = Page((0, A), (4, B));
        Assert.That(p.Move(t, 0, -1, C, 0, out int src), Is.EqualTo(5), "first empty of 4..7, 0..3, 8..21");
        Assert.That(src, Is.EqualTo(-1));
        Assert.That(p.Move(t, 0, 30, I, 0, out _), Is.EqualTo(6), "a target past 21 is an append");
        Assert.That(p.Move(t, 0, 0, C, 0, out src), Is.EqualTo(0), "C already on 5 takes 0's A");
        Assert.That(src, Is.EqualTo(5));
        Assert.That((p.Expected(t, 0, 0), p.Expected(t, 0, 5)), Is.EqualTo((C, A)));
        Assert.That(p.Move(t, 0, 0, C, 0, out _), Is.EqualTo(0));
        Assert.That(p.Pending, Is.EqualTo(3), "an edit changing nothing is not kept");
        Assert.That(p.Remove(t, 0, I.SkillId, I.ItemUid, 0), Is.EqualTo(6));
        Assert.That(p.Remove(t, 0, 9, 0, 0), Is.EqualTo(-1), "not on the page: the server sends nothing");
        Assert.That(p.Expected(t, 0, 6), Is.EqualTo(default(QuickSlotEntry)));
        Assert.That(shown, Is.Empty);
    }

    [Test]
    public void ReconcileConfirmsKeepsAndDrops()
    {
        var shown = new List<(int, int)>();
        var p = new QuickSlotPrediction((pg, s) => shown.Add((pg, s)));
        var t = Page((3, A), (5, B));
        p.Move(t, 0, 3, B, 0, out _);                                         // swap: 3 = B, 5 = A
        p.Move(t, 0, -1, C, 0, out _);                                        // append: 4 = C
        Answer(t, (3, B), (5, A));                                            // the first answered: the second kept
        p.Reconcile(t);
        Assert.That(p.Pending, Is.EqualTo(1));
        Assert.That(shown, Is.Empty);
        Answer(t, (3, B), (5, A), (4, A));                                    // the append answered differently
        p.Reconcile(t);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.EqualTo(new[] { (0, 4) }));

        shown.Clear();                                                        // the newest confirmed: the older ones too
        p.Move(t, 0, -1, C, 0, out _);                                        // 6 = C
        p.Move(t, 0, -1, I, 0, out _);                                        // 7 = I
        Answer(t, (3, B), (5, A), (4, A), (6, C), (7, I));
        p.Reconcile(t);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.Empty);
    }

    [Test]
    public void AnEditBuiltOnADroppedOneIsDroppedTooAndTheTimeoutGoesInOrder()
    {
        var shown = new List<(int, int)>();
        var p = new QuickSlotPrediction((pg, s) => shown.Add((pg, s)));
        var t = Page((3, A));
        p.Move(t, 0, 4, B, 0, out _);                                         // 4 = B
        p.Move(t, 0, 4, C, 100, out _);                                       // 4 = C over B
        Answer(t, (3, A), (4, A));                                            // neither: both shown again
        p.Reconcile(t);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.EqualTo(new[] { (0, 4), (0, 4) }));

        shown.Clear();
        p.Move(t, 0, 5, B, 0, out _);
        p.Move(t, 0, 6, C, 500, out _);
        p.Expire(QuickSlotPrediction.TimeoutMs - 1);
        Assert.That(p.Pending, Is.EqualTo(2));
        p.Expire(QuickSlotPrediction.TimeoutMs);
        Assert.That(p.Pending, Is.EqualTo(1));
        Assert.That(shown, Is.EqualTo(new[] { (0, 5) }));
        p.Clear(false);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnAppendAnsweredOnAnotherSlotIsDroppedAtOnce()
    {
        var shown = new List<(int, int)>();
        var p = new QuickSlotPrediction((pg, s) => shown.Add((pg, s)));
        var t = Page((8, B));
        Assert.That(p.Move(t, 0, -1, C, 0, out _), Is.EqualTo(4), "the KMS order: 4..7 first");
        Answer(t, (0, C), (8, B));                                            // a server filling 0..21 in order put it on 0
        p.Reconcile(t);
        Assert.That(p.Pending, Is.Zero, "answered on another slot: no second icon on 4");
        Assert.That(shown, Is.EqualTo(new[] { (0, 4) }));

        shown.Clear();                                                        // an entry held twice before the edit: still waiting
        t = Page((2, A), (3, B), (5, A));
        Assert.That(p.Move(t, 0, 3, A, 0, out int src), Is.EqualTo(3));
        Assert.That(src, Is.EqualTo(2), "the server takes the first A");
        Answer(t, (2, A), (3, B), (5, A));                                    // an unrelated page: A on 5 was there before
        p.Reconcile(t);
        Assert.That(p.Pending, Is.EqualTo(1));
        Assert.That(shown, Is.Empty);
        Answer(t, (2, B), (3, A), (5, A));
        p.Reconcile(t);
        Assert.That(p.Pending, Is.Zero);
        Assert.That(shown, Is.Empty);
    }
}
