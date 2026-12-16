using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A bag move to an empty cell, or a swap with an item of another id, of the shown tab shows at its send and waits
/// for the server's Move (ours; InvenSlot::vfunc_18, invenslot.cpp:1141, pushes the source back and nothing moves until the
/// server's item packets do): the answer confirms it, a different answer or no answer in time shows the bag, a field change
/// drops what is waiting, and a target of the same id (the server may stack onto it) is not shown early. The view's cells are
/// never written.</summary>
public partial class InventoryTests
{
    sealed class PredictBag
    {
        public UiHost H;
        public InventoryController C;
        public ItemBook B;
        public readonly List<(long, short)> Sent = new();
        public long Now = 1000;

        /// <summary>A drag from cell <paramref name="from"/> onto cell <paramref name="to"/>, as the movie ends it.</summary>
        public void Drag(int from, int to) => NotifyDragSlot.SlotDragEnd(H.DragSlots, new object[] { "InventoryDialog." + from, "InventoryDialog." + to });

        /// <summary>The server's answer taken as the client takes it, then the dialog's update.</summary>
        public void Answer(ItemMessage m) { B.Apply(m); for (int i = 0; i < 2; i++) { H.Player.Tick(); C.Process(); } }

        /// <summary>The item uid cell <paramref name="slot"/> shows (0: empty).</summary>
        public long this[int slot] => C.InvenSlotUid("InventoryDialog." + slot) ?? -1;

        /// <summary>The uid the view's cell holds: never written by a move in flight.</summary>
        public long Cell(int slot) => C.View.Cells(C.View.Tab)[slot].Uid;
    }

    /// <summary>The dialog on tab 0 (uid 1 = id 1 at cell 0, uid 2 = id 2 at cell 5), its moves recorded.</summary>
    PredictBag PredictSetup()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c, book) = Load(model);
        int first = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 0).i;
        h.Set(h.Child("m_tab"), "selectedIndex", first);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.View.Tab, Is.Zero);
        var b = new PredictBag { H = h, C = c, B = book };
        c.View.RequestMove = (u, s) => b.Sent.Add((u, s));
        c.NowMs = () => b.Now;
        return b;
    }

    [Test, GameData]
    public void ABagMoveToAnEmptyCellShowsAtOnceAndTheServersMoveConfirmsIt()
    {
        var b = PredictSetup();
        b.Drag(0, 3);
        Assert.That(b.Sent, Is.EqualTo(new[] { (1L, (short)3) }), "the wire is unchanged");
        Assert.That((b[0], b[3]), Is.EqualTo((0L, 1L)), "the item shows on its target before the answer");
        Assert.That((b.Cell(0), b.Cell(3)), Is.EqualTo((1L, 0L)), "the view is not written");
        Assert.That(b.C.PredictedMoves, Is.EqualTo(1));

        b.Answer(new ItemMessage.Move(0, 0, 1, 3));                          // the server's Move: (target's uid, source cell, uid, target)
        Assert.That(b.C.PredictedMoves, Is.Zero, "confirmed");
        Assert.That((b[0], b[3]), Is.EqualTo((0L, 1L)));
        b.Now += 10_000;                                                      // nothing left to time out
        b.C.ExpireMoves();
        Assert.That(b[3], Is.EqualTo(1L));
    }

    [Test, GameData]
    public void ABagSwapKeepsThroughAnUnrelatedChangeAndRollsBackOnADifferentAnswer()
    {
        var b = PredictSetup();
        b.Drag(5, 0);                                                         // id 2 onto id 1: a swap
        Assert.That(b.Sent, Is.EqualTo(new[] { (2L, (short)0) }));
        Assert.That((b[0], b[5]), Is.EqualTo((2L, 1L)));

        b.Answer(new ItemMessage.Add(new EquipItem { Id = 4, Uid = 9, InventorySlot = 7, Amount = 1 }));   // not this move's answer
        Assert.That(b.C.PredictedMoves, Is.EqualTo(1), "kept");
        Assert.That((b[0], b[5], b[7]), Is.EqualTo((2L, 1L, 9L)));

        b.Answer(new ItemMessage.Remove(2));                                  // answered otherwise: the bag shows
        Assert.That(b.C.PredictedMoves, Is.Zero);
        Assert.That((b[0], b[5]), Is.EqualTo((1L, 0L)));
    }

    [Test, GameData]
    public void ABagMoveWithoutAnAnswerRollsBackAfterTheTimeout()
    {
        var b = PredictSetup();
        b.Drag(0, 3);
        b.Now += BagMovePrediction.TimeoutMs - 1;
        b.C.ExpireMoves();
        Assert.That((b[0], b[3]), Is.EqualTo((0L, 1L)), "still waiting");
        b.Now += 1;
        b.C.ExpireMoves();
        Assert.That(b.C.PredictedMoves, Is.Zero);
        Assert.That((b[0], b[3]), Is.EqualTo((1L, 0L)), "the bag, as the server never answered");
    }

    [Test, GameData]
    public void TwoBagMovesInFlightAreConfirmedInTurn()
    {
        var b = PredictSetup();
        b.Drag(0, 3);
        b.Drag(3, 7);                                                         // the shown item dragged on before the first answer
        Assert.That(b.Sent, Is.EqualTo(new[] { (1L, (short)3), (1L, (short)7) }), "the second sends the item it shows");
        Assert.That((b[0], b[3], b[7]), Is.EqualTo((0L, 0L, 1L)));

        b.Answer(new ItemMessage.Move(0, 0, 1, 3));                          // the first answer: the second keeps waiting
        Assert.That(b.C.PredictedMoves, Is.EqualTo(1));
        Assert.That((b[0], b[3], b[7]), Is.EqualTo((0L, 0L, 1L)));
        b.Answer(new ItemMessage.Move(0, 3, 1, 7));
        Assert.That(b.C.PredictedMoves, Is.Zero);
        Assert.That((b[0], b[3], b[7]), Is.EqualTo((0L, 0L, 1L)));
    }

    [Test, GameData]
    public void AFieldChangeDropsTheWaitingBagMovesAndASameIdTargetWaitsForTheServer()
    {
        var b = PredictSetup();
        b.Drag(0, 3);
        Assert.That((b[0], b[3], b.C.PredictedMoves), Is.EqualTo((0L, 1L, 1)), "shown before the answer");
        b.C.DropMoves();                                                      // the field move starts
        Assert.That(b.C.PredictedMoves, Is.Zero);
        Assert.That((b[0], b[3]), Is.EqualTo((1L, 0L)), "the bag shows");
        b.Answer(new ItemMessage.Move(0, 0, 1, 3));                          // a late answer is just the bag
        Assert.That((b[0], b[3]), Is.EqualTo((0L, 1L)));

        b.Answer(new ItemMessage.Add(new EquipItem { Id = 1, Uid = 8, InventorySlot = 6, Amount = 1 }));
        b.Drag(6, 3);                                                         // the same id: the server may stack onto it
        Assert.That(b.Sent, Has.Count.EqualTo(2), "still sent");
        Assert.That(b.C.PredictedMoves, Is.Zero, "not shown early");
        Assert.That((b[3], b[6]), Is.EqualTo((1L, 8L)));
    }

    [Test, GameData]
    public void TheSearchAndAnItemRefreshFindTheSlotAWaitingMoveShows()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 2);
        if (ids.Length < 2) Assert.Ignore("too few named items in this data");
        var (h, c) = DragBag(model, Bag(ids[0], 64, 0, 1), Bag(ids[1], 66, 5, 1));
        var sent = new List<(long, short)>();
        c.View.RequestMove = (u, s) => sent.Add((u, s));
        long now = 1000;
        c.NowMs = () => now;
        var pushed = new List<int>();
        var create = (AsFunction)h.RT.GetProperty(h.RT.GetClass("scaleform.clik.data.DataBinding"), Ms2.Avm2.Name.Public("createBindingImpl"));
        for (int i = 0; i < 8; i++)
        {
            int slot = i;
            create.Call(null, new object[] { InventoryController.SlotName(i), new AsPlainFunction(h.RT, new NativeMethod("seen", (_, _) => { pushed.Add(slot); return null; })), null });
        }
        string name = Name(model, c, 64);

        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0", "InventoryDialog.3" });
        Assert.That((sent.Count, c.PredictedMoves), Is.EqualTo((1, 1)), "the move waits for its answer");
        Assert.That((c.InvenSlotUid("InventoryDialog.0"), c.InvenSlotUid("InventoryDialog.3")), Is.EqualTo(((long?)0, (long?)64)));

        Assert.That(c.FindSlotBySearch(Ms2.Formats.Text.JamoSearchText.Of(name)), Is.EqualTo(3), "the slot that shows the item");
        pushed.Clear();
        c.RefreshItemSlot(64);
        Assert.That(pushed, Is.EqualTo(new[] { 3 }), "the item is pushed again where it shows");
        Assert.That(c.FindMatchingItemNames(Ms2.Formats.Text.JamoSearchText.Of(name)), Does.Contain(name));
    }
}
