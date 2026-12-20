using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A quick slot edit shows on the bar at its send and waits for the server's KeyTable mode 7 (ours; the client shows
/// a right click append only at the answer, keytable.cpp:285-370, and a page notify that does not answer a drag puts the page
/// back, uimainplayerinfo.cpp:1209): the answer confirms it, a different answer or no answer in time shows the server's page,
/// and a field change drops what is waiting.</summary>
public partial class HudTests
{
    static readonly QuickSlotEntry SkA = new(10500001, 0, 0), SkB = new(10500011, 0, 0), SkC = new(10500021, 0, 0);

    sealed class PredictBar
    {
        public UiModel M;
        public ServerKeyTable T;
        public MainPlayerInfoController C;
        public readonly List<Ms2.Net.Wire.IOutPacket> Sent = new();
        public long Now = 1000;
        public bool SkillSet;

        /// <summary>The server's mode 7 of page 0 holding <paramref name="slots"/>, taken as the client takes it.</summary>
        public void Answer(params (int, QuickSlotEntry)[] slots)
        {
            T.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0,
                new IReadOnlyList<(int, QuickSlotEntry)>[] { slots })));
            C.OnKeyTable();
        }

        public QuickSlotEntry this[int slot] => C.ShownEntry(slot);
    }

    PredictBar PredictSetup(params (int, QuickSlotEntry)[] page) => PredictPages(page);

    /// <summary>The bar over the given quick slot pages, page 0 shown.</summary>
    PredictBar PredictPages(params IReadOnlyList<(int, QuickSlotEntry)>[] pages)
    {
        var b = new PredictBar { M = Model(), T = new ServerKeyTable() };
        b.T.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0, pages)));
        b.M.Keys = new KeyTable(packs, "en"); b.M.ServerKeys = b.T; b.M.Keys.Apply(b.T);
        b.C = new MainPlayerInfoController
        {
            SlotWorld = () => new Ms2.Ui.Skills.SlotWorld { Tables = b.M.Tables.Skills, HasPc = true, SkillSetActive = b.SkillSet },
            NowMs = () => b.Now,
        };
        b.C.Send = b.Sent.Add;
        Load(b.C, b.M);
        return b;
    }

    static string QS(int i) => MainPlayerInfoController.SlotBag + "." + i;

    [Test, GameData]
    public void ARightClickAppendShowsAtOnceAndTheAnswerConfirmsIt()
    {
        var b = PredictSetup((4, SkA));
        Assert.That(b.C.AddSkillFromBook(SkB.SkillId), Is.True);
        Assert.That(b.Sent, Is.EqualTo(new[] { new KeyTableAddQuickSlotRequest(0, SkB) }), "the wire is unchanged");
        Assert.That(b[5], Is.EqualTo(SkB), "the server's first free slot (4..7, 0..3, 8..21) shows before the answer");
        Assert.That(b.T.Entry(0, 5), Is.EqualTo(default(QuickSlotEntry)), "the page is not written");
        Assert.That(b.C.PredictedEdits, Is.EqualTo(1));

        b.Answer((4, SkA), (5, SkB));
        Assert.That(b.C.PredictedEdits, Is.Zero, "confirmed");
        Assert.That((b[4], b[5]), Is.EqualTo((SkA, SkB)));
        b.Now += 10_000;                                                      // nothing left to time out
        b.C.ExpirePredictions();
        Assert.That(b[5], Is.EqualTo(SkB));
    }

    [Test, GameData]
    public void ADragSwapKeepsItsSlotsThroughAnUnrelatedPageNotifyAndRollsBackOnADifferentAnswer()
    {
        var b = PredictSetup((3, SkA), (5, SkB));
        b.C.SlotDroppedOn(QS(3), QS(5), b.C);                                 // slot 5 (B) onto slot 3 (A): a swap
        Assert.That(b.Sent, Is.EqualTo(new[] { new KeyTableSetQuickSlotRequest(0, SkB.SkillId, 0, 0, 3) }));
        Assert.That((b[3], b[5]), Is.EqualTo((SkB, SkA)));

        b.C.OnShortkeyPageNotify(0, 0);                                       // a page notify not answering it: kept (ours)
        Assert.That((b[3], b[5]), Is.EqualTo((SkB, SkA)));
        Assert.That(b.C.PredictedEdits, Is.EqualTo(1));

        b.Answer((3, SkA), (5, SkC));                                         // answered differently: the server's page shows
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[3], b[5]), Is.EqualTo((SkA, SkC)));
    }

    [Test, GameData]
    public void AnEditWithoutAnAnswerRollsBackAfterTheTimeout()
    {
        var b = PredictSetup((3, SkA), (5, SkB));
        b.C.SlotDroppedOn(QS(3), QS(5), b.C);
        Assert.That(b.C.AddSkillFromBook(SkC.SkillId), Is.True);
        Assert.That((b[3], b[4], b[5]), Is.EqualTo((SkB, SkC, SkA)));

        b.Now += Ms2.Ui.Skills.QuickSlotPrediction.TimeoutMs - 1;
        b.C.ExpirePredictions();
        Assert.That((b[3], b[4], b[5]), Is.EqualTo((SkB, SkC, SkA)), "still waiting");
        b.Now += 1;
        b.C.ExpirePredictions();
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[3], b[4], b[5]), Is.EqualTo((SkA, default(QuickSlotEntry), SkB)), "the server's page, as it never answered");
    }

    [Test, GameData]
    public void TwoEditsInFlightAreConfirmedInTurnAndAnAnswerCoveringBothConfirmsBoth()
    {
        var b = PredictSetup();
        Assert.That(b.C.AddSkillFromBook(SkA.SkillId), Is.True);
        Assert.That(b.C.AddSkillFromBook(SkB.SkillId), Is.True);
        Assert.That((b[4], b[5]), Is.EqualTo((SkA, SkB)), "the second append takes the next free slot of the expected page");
        Assert.That(b.Sent, Has.Count.EqualTo(2));

        b.Answer((4, SkA));                                                   // the first answer: the second keeps waiting
        Assert.That(b.C.PredictedEdits, Is.EqualTo(1));
        Assert.That((b[4], b[5]), Is.EqualTo((SkA, SkB)));
        b.Answer((4, SkA), (5, SkB));
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[4], b[5]), Is.EqualTo((SkA, SkB)));

        b.C.RemoveSlot(4);                                                    // a remove and an append, one answer for both
        Assert.That(b.C.AddSkillFromBook(SkC.SkillId), Is.True);
        Assert.That((b[4], b[5]), Is.EqualTo((SkC, SkB)), "the append takes the slot the remove emptied");
        b.Answer((4, SkC), (5, SkB));
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[4], b[5]), Is.EqualTo((SkC, SkB)));
    }

    [Test, GameData]
    public void AFieldChangeDropsTheWaitingEditsAndASkillSetPredictsNothing()
    {
        var b = PredictSetup((3, SkA));
        Assert.That(b.C.AddSkillFromBook(SkB.SkillId), Is.True);
        Assert.That(b[4], Is.EqualTo(SkB));
        b.C.DropPredictions();                                                // the field move starts
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[3], b[4]), Is.EqualTo((SkA, default(QuickSlotEntry))), "the server's page shows");
        b.Answer((3, SkA), (4, SkB));                                         // a late answer is just the page
        Assert.That(b[4], Is.EqualTo(SkB));

        b.SkillSet = true;                                                    // a skill set writes the page itself, sends nothing
        b.C.SlotDroppedOn(QS(5), QS(3), b.C);
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That(b.Sent, Has.Count.EqualTo(1));
    }

    sealed class WornLapenshards : ILapenshardSlotOwner
    {
        public int Skill;
        public int Refreshed;
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) => Refreshed++;
        public void SlotDropUnresolved(string name) { }
        public int QuickSlotSkillOf(string name) => name == "red" ? Skill : 0;
    }

    [Test, GameData]
    public void AWornRedLapenshardDroppedOnAQuickSlotPutsItsSkillThere()
    {
        // SkillSlot::vfunc_18 (skillslot.cpp:612-640): the lapenshard's skill alone, as a book's
        var b = PredictSetup((4, SkA));
        var lap = new WornLapenshards { Skill = SkB.SkillId };
        b.C.SlotDroppedOn(QS(6), "blue", lap);                               // not a worn red slot: nothing
        Assert.That(b.Sent, Is.Empty);
        b.C.SlotDroppedOn(QS(6), "red", lap);
        Assert.That(b.Sent, Is.EqualTo(new[] { new KeyTableSetQuickSlotRequest(0, SkB.SkillId, 0, 0, 6) }), "the wire is a book drop's");
        Assert.That(b[6], Is.EqualTo(SkB), "the slot the server fills shows at once");
        Assert.That(lap.Refreshed, Is.EqualTo(2), "the source is pushed again either way");
    }

    [Test, GameData]
    public void ADragOfAnEntryTheBarHoldsTwiceShowsTheServersSwapAndRollsBack()
    {
        var b = PredictSetup((2, SkA), (3, SkB), (5, SkA));
        b.C.SlotDroppedOn(QS(3), QS(5), b.C);                                 // slot 5 (A) onto 3: the server finds A on 2 first
        Assert.That(b.Sent, Is.EqualTo(new[] { new KeyTableSetQuickSlotRequest(0, SkA.SkillId, 0, 0, 3) }));
        Assert.That((b[2], b[3], b[5]), Is.EqualTo((SkB, SkA, SkA)), "the slots the server swaps");
        b.Now += Ms2.Ui.Skills.QuickSlotPrediction.TimeoutMs;
        b.C.ExpirePredictions();
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[2], b[3], b[5]), Is.EqualTo((SkA, SkB, SkA)), "the server's page, as it never answered");
    }

    [Test, GameData]
    public void AQuickSlotDroppedOnTheWorldIsEmptiedAndOverTheUiItStays()
    {
        // NotifyDragSlot::SlotDragEnd (notifydragslot.cpp:113-118): no drag slot under the drop, FUN_1422aeed0(2) set (over the UI)
        // is vfunc_12, the slot pushed again; clear (over the world) is SkillSlot::vfunc_17 (skillslot.cpp:463), the remove
        var b = PredictSetup((2, SkA), (5, SkB));
        b.C.CursorOverUi = () => true;
        b.C.SlotDropUnresolved(QS(2));
        Assert.That(b.Sent, Is.Empty, "over the UI the slot only returns");
        Assert.That(b[2], Is.EqualTo(SkA));

        b.C.CursorOverUi = () => false;
        b.C.SlotDropUnresolved(QS(2));
        Assert.That(b.Sent, Has.Count.EqualTo(1), "over the world the key table remove goes out");
        Assert.That(b[2], Is.EqualTo(default(QuickSlotEntry)), "the slot shows empty");
        Assert.That(b[5], Is.EqualTo(SkB), "the other slot is untouched");

        b.C.SlotDropUnresolved("not a quick slot");                           // not one of ours: pushed again, no remove
        Assert.That(b.Sent, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void ARemoveOfAnEntryTheBarHoldsTwiceShowsTheServersSlotAndRollsBack()
    {
        var b = PredictSetup((2, SkA), (5, SkA));
        b.C.RemoveSlot(5);                                                    // the server empties the first slot holding A
        Assert.That(b.Sent, Has.Count.EqualTo(1));
        Assert.That((b[2], b[5]), Is.EqualTo((default(QuickSlotEntry), SkA)));
        b.Now += Ms2.Ui.Skills.QuickSlotPrediction.TimeoutMs;
        b.C.ExpirePredictions();
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[2], b[5]), Is.EqualTo((SkA, SkA)));
    }

    [Test, GameData]
    public void APageSwitchShowsTheNewPageAndItsEditsRollBack()
    {
        var b = PredictPages(new[] { (0, SkA) }, new[] { (0, SkC) });
        Assert.That(b[0], Is.EqualTo(SkA));
        b.C.OnCallback("onNextPage", Array.Empty<object>());                 // SetQuickSlotPage posts NotifyShortkeyPage
        Assert.That((b.T.CurrentPage, b.C.SlotFieldsPage), Is.EqualTo((1, 1)));
        Assert.That(b[0], Is.EqualTo(SkC), "the slots show the new page");

        Assert.That(b.C.AddSkillFromBook(SkB.SkillId), Is.True);
        Assert.That(b.Sent, Has.Some.EqualTo(new KeyTableAddQuickSlotRequest(1, SkB)));
        Assert.That(b[4], Is.EqualTo(SkB));
        b.C.SlotDroppedOn(QS(1), QS(0), b.C);                                 // C onto empty 1
        Assert.That((b[0], b[1]), Is.EqualTo((default(QuickSlotEntry), SkC)));
        b.Now += Ms2.Ui.Skills.QuickSlotPrediction.TimeoutMs;
        b.C.ExpirePredictions();
        Assert.That(b.C.PredictedEdits, Is.Zero);
        Assert.That((b[0], b[1], b[4]), Is.EqualTo((SkC, default(QuickSlotEntry), default(QuickSlotEntry))), "page 1 as the server holds it");

        b.C.OnCallback("onPrevPage", Array.Empty<object>());
        Assert.That((b.T.CurrentPage, b.C.SlotFieldsPage, b[0]), Is.EqualTo((0, 0, SkA)));
    }

    [Test, GameData]
    public void TheQuizItemListDropsTheWaitingEditsAndItsSlotsStayFixed()
    {
        var b = PredictSetup((3, SkA), (5, SkB));
        b.C.SlotDroppedOn(QS(3), QS(5), b.C);
        Assert.That(b.C.PredictedEdits, Is.EqualTo(1));
        b.C.ApplyItemListToQuickSlots(new[] { 20000001 });                    // slot 4 holds the item, the rest are empty
        Assert.That(b.C.PredictedEdits, Is.Zero, "the list fills the slots and the page");
        b.Now += Ms2.Ui.Skills.QuickSlotPrediction.TimeoutMs;
        b.C.ExpirePredictions();
        Assert.That((b[3], b[4], b[5]), Is.EqualTo((default(QuickSlotEntry), new QuickSlotEntry(0, 20000001, 0), default(QuickSlotEntry))));
        Assert.That((b.C.IsFixed(3), b.C.IsFixed(4), b.C.IsFixed(5)), Is.EqualTo((true, true, true)));
    }
}
