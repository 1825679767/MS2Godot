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

    PredictBar PredictSetup(params (int, QuickSlotEntry)[] page)
    {
        var b = new PredictBar { M = Model(), T = new ServerKeyTable() };
        b.T.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { page })));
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
}
