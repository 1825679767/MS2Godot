using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// UIItemEnchantDialog's model and its checks before each send (client ms2/uiitemenchantdialog.cpp).
public class ItemEnchantBookTests {
    class Rig {
        public ItemEnchantBook B = new();
        public List<Ms2.Net.Wire.IOutPacket> Sent = new();
        public Dictionary<long, Item> Inv = new();
        public List<(int, int)> Notices = new();
        public Rig() {
            B.Find = u => Inv.TryGetValue(u, out var i) ? i : null;
            B.Send = Sent.Add;
            B.Notice += (a, b) => Notices.Add((a, b));
            B.CanEnchantItem = i => i.Data.Type == 1;
        }
        public Item Add(long uid, int type = 1, int sub = 2, int level = 30, int enchant = 0, int charge = 0, int version = 1) {
            var d = new ItemData { Id = (int) uid, Type = type, Subtype = sub, LevelLimit = level };
            var it = Item.Create(d, 1);
            it.Uid = uid; it.EnchantLevel = enchant;
            it.Record = new EquipItem { Id = (int) uid, Uid = uid };
            it.Record.Enchant.Level = enchant; it.Record.Enchant.Charge = charge; it.Record.Enchant.Version = (byte) version;
            Inv[uid] = it; return it;
        }
    }

    [Test] public void SelectSendsModeOneAndTheTalkCompanion() {
        var t = new Rig(); t.Add(5);
        Assert.That(t.B.Select(5), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.Sent, Has.Count.EqualTo(2));
        Assert.That(t.Sent[0], Is.EqualTo(new ItemEnchantSelectRequest(1, 5)));
        Assert.That(t.Sent[1], Is.EqualTo(new ItemEnchantTalkRequest(false, 0, 0, 5)));
    }

    [Test] public void SelectResetsWhatTheLimitRuleRefuses() {
        var t = new Rig(); int resets = 0; t.B.SlotReset += () => resets++;
        t.Add(1, type: 2);                      // the rule says no
        Assert.That(t.B.Select(1), Is.EqualTo(EnchantStep.Reset));
        Assert.That(resets, Is.EqualTo(1));
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantTalkRequest(false, 0, 0, 1) }));   // the talk companion still goes out
        Assert.That(t.B.Select(99), Is.EqualTo(EnchantStep.NoItem));
        var n = t.Add(9); n.Record = null;
        Assert.That(t.B.Select(9), Is.EqualTo(EnchantStep.NoItem));
    }

    [Test] public void SelectResetsAnItemItsEnchantDamaged() {
        var t = new Rig(); int resets = 0; t.B.SlotReset += () => resets++;
        t.Add(5); t.Add(6); t.B.IsDamaged = i => i.Uid == 5;
        Assert.That((t.B.Select(5), resets), Is.EqualTo((EnchantStep.Reset, 1)));
        Assert.That(t.Sent.OfType<ItemEnchantSelectRequest>(), Is.Empty);
        Assert.That(t.B.Select(6), Is.EqualTo(EnchantStep.Sent));
    }

    [Test] public void AnOldChargeAsksTheRefundFirst() {
        var t = new Rig(); t.Add(5, charge: 4000, version: 0);
        Assert.That(t.B.Select(5), Is.EqualTo(EnchantStep.AskRefund));
        Assert.That(t.Sent, Is.Empty);
        t.B.ConfirmRefund();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantRefundRequest(5) }));
        t.Add(6, charge: 0, version: 0);           // no charge: nothing to refund
        Assert.That(t.B.Select(6), Is.EqualTo(EnchantStep.Sent));
    }

    static Rig Selected(int exp, out Item it) {
        var t = new Rig(); t.B.ExpMode = (byte) exp; it = t.Add(5); t.Add(31); t.Add(32);   // the protectors are in the bag
        t.B.Apply(new ItemEnchantMessage.Info((short) exp, 5, new[] { new EnchantIngredient(1, 0, 1) }, 0, new Dictionary<int, int>(),
            exp == 1 ? new EnchantRates(40, 0, 0, 0, 0) : new EnchantRates(100, 0, 0, 0, 0), 31, 32, 0, 555, 3, 1));
        t.Sent.Clear(); return t;
    }

    [Test] public void InfoForAnotherModeClosesTheDialog() {
        var t = new Rig(); int closed = 0; t.B.CloseRequested += () => closed++;
        t.B.Apply(new ItemEnchantMessage.Info(2, 5, new EnchantIngredient[0], 0, new Dictionary<int, int>(), default, 0, 0, 0, 1, 1, 1));
        Assert.That(closed, Is.EqualTo(1)); Assert.That(t.B.Ready, Is.False); Assert.That(t.B.SelectedUid, Is.EqualTo(0));
    }

    [Test] public void OpheliaEnchantAsksProtectorOnlyWithAProtectionRate() {
        var t = Selected(1, out _);
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantRequest(5, 0), new ItemEnchantStepRequest(false, 0, 0, 2) }));
        t.B.Apply(Refused); t.Sent.Clear();
        t.B.Apply(new ItemEnchantMessage.FailStackInfo(0, 0, new long[0], new EnchantRates(40, 0, 25, 0, 0)));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.AskProtector)); Assert.That(t.Sent, Is.Empty);
        Assert.That(t.B.ConfirmProtector(2), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 32)));
        t.B.Apply(Refused); t.B.ConfirmProtector(1);
        Assert.That(t.Sent[2], Is.EqualTo(new ItemEnchantRequest(5, 31)));
        t.B.Apply(Refused); t.Inv.Remove(5); Assert.That(t.B.ConfirmProtector(1), Is.EqualTo(EnchantStep.NoItem)); Assert.That(t.Sent, Has.Count.EqualTo(4));
    }

    /// <summary>OnEnchantInfoPacket (uiitemenchantdialog.cpp:982-991): a protector uid the inventory does not hold is not kept
    /// (m_210 / m_220 stay 0), so mode 4 sends 0 for it.</summary>
    [Test] public void AProtectorUidNotInTheBagIsNotKept() {
        var t = new Rig(); t.Add(5); t.Add(31);
        t.B.Apply(new ItemEnchantMessage.Info(1, 5, new[] { new EnchantIngredient(1, 0, 1) }, 0, new Dictionary<int, int>(),
            new EnchantRates(40, 0, 25, 0, 0), 31, 32, 0, 555, 3, 1));
        Assert.That((t.B.Protector0, t.B.Protector1), Is.EqualTo((31L, 0L)));
        t.Sent.Clear();
        Assert.That(t.B.ConfirmProtector(2), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 0)));
    }

    [Test] public void AChargeAsksThePaybackBoxBeforeMode4() {
        var t = Selected(1, out var it); it.Record.Enchant.Charge = 50;
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.AskPayback));
        Assert.That(t.Sent, Is.Empty);
        t.B.ConfirmPayback();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantRequest(5, 0), new ItemEnchantStepRequest(false, 0, 0, 2) }));
    }

    [Test] public void StepRetryAndCompleteReportToTheTalk() {
        var t = Selected(1, out _);
        t.B.Talk = () => (true, 77); t.B.TalkConstant = 9;
        t.B.Retry();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantStepRequest(true, 77, 9, 4) }));
        t.Sent.Clear(); t.B.Complete();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantStepRequest(true, 77, 9, 3) }));
        t.Sent.Clear(); t.B.Talk = () => (false, 0); t.B.Step(2);
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantStepRequest(false, 0, 9, 2) }));
    }

    [Test] public void AppliedRaisesAfterTheModelChangedAndChargeKeepsThePreviousValue() {
        var t = Selected(2, out var it); it.Record.Enchant.Charge = 10;
        ItemEnchantMessage seen = null; int prev = -1;
        t.B.Applied += m => { seen = m; prev = t.B.PrevCharge; };
        var msg = new ItemEnchantMessage.ChargeChanged(5, 30);
        t.B.Apply(msg);
        Assert.That(seen, Is.SameAs(msg)); Assert.That(prev, Is.EqualTo(10)); Assert.That(it.Record.Enchant.Charge, Is.EqualTo(30));
    }

    [Test] public void PeachyEnchantSendsModeSixAfterItsBindingBox() {
        var t = Selected(2, out _);
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantExpRequest(5), new ItemEnchantStepRequest(false, 0, 0, 2) }));
        t.B.Apply(Refused); t.Sent.Clear(); t.B.NeedsBindingBox = _ => true;
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.AskBindingCharacter)); Assert.That(t.Sent, Is.Empty);
        t.B.ConfirmBinding(); Assert.That(t.Sent, Has.Count.EqualTo(2));
    }

    [Test] public void EnchantRefusesAMissingItemAndAnOldCharge() {
        var t = Selected(1, out var it);
        t.Inv.Remove(5);
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.NoItem));
        t.Inv[5] = it; it.Record.Enchant.Charge = 10; it.Record.Enchant.Version = 0;
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.AskRefund)); Assert.That(t.Sent, Is.Empty);
    }

    [Test] public void IngredientNeedsAResultAndAsksBeforeAnEnchantedOne() {
        var t = new Rig(); t.Add(7);
        Assert.That(t.B.SelectIngredient(7, 1), Is.EqualTo(EnchantStep.NotReady));
        t = Selected(1, out _); t.Add(7, enchant: 3).EnchantLevel = 3;
        t.Add(8);
        Assert.That(t.B.SelectIngredient(8, 1), Is.EqualTo(EnchantStep.Sent));
        Assert.That(t.B.SelectIngredient(7, 0), Is.EqualTo(EnchantStep.Sent));          // flag 0: no question
        t.B.Apply(List()); t.B.Apply(List());
        Assert.That(t.B.SelectIngredient(7, 1), Is.EqualTo(EnchantStep.AskEnchantedIngredient));
        t.Sent.Clear(); t.B.ConfirmEnchantedIngredient();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantIngredientRequest(7, 1) }));
        Assert.That(t.B.SelectIngredient(99, 0), Is.EqualTo(EnchantStep.NoItem));
    }

    static ItemEnchantMessage Refused => new ItemEnchantMessage.Error(3);
    static ItemEnchantMessage.FailStackList List(params long[] uids) => new(uids.Length, uids);

    [Test] public void ASecondEnchantIsNotSentBeforeTheFirstIsAnswered() {
        var t = Selected(1, out _);
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
        int sent = t.Sent.Count;
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting));
        t.Add(8);
        Assert.That((t.B.Select(8), t.B.SelectIngredient(8, 1)), Is.EqualTo((EnchantStep.Waiting, EnchantStep.Waiting)));
        t.B.ChangeFailStack(1); t.B.ConfirmPayback(); t.B.ConfirmRefund(); t.B.ConfirmBinding(); t.B.ConfirmEnchantedIngredient();
        Assert.That(t.Sent, Has.Count.EqualTo(sent), "nothing while the answer is out");
        t.B.Apply(List(8));
        Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Enchant), "a late answer to a catalyst is not this one's");
        t.B.Apply(new ItemEnchantMessage.Failure(5, new EquipItem { Id = 5, Uid = 5 }, 0, 0, 0, 0));
        Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
    }

    [Test] public void AnErrorOrAChargeEndsTheEnchantsWait() {
        foreach (var answer in new ItemEnchantMessage[] { new ItemEnchantMessage.Error(3), new ItemEnchantMessage.ChargeChanged(5, 2000) }) {
            var t = Selected(1, out _);
            t.B.Enchant(); t.B.Apply(answer);
            Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None), answer.GetType().Name);
        }
    }

    [Test] public void AnEnchantWaitsForEveryCatalystAsked() {
        var t = Selected(1, out _); t.Add(8); t.Add(9);
        Assert.That((t.B.SelectIngredient(8, 1), t.B.SelectIngredient(9, 1)), Is.EqualTo((EnchantStep.Sent, EnchantStep.Sent)));
        Assert.That(t.B.SelectIngredient(9, 1), Is.EqualTo(EnchantStep.Waiting), "the same one again");
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting));
        t.B.Apply(List(8));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting), "the second is still on its way");
        t.B.Apply(List(8, 9));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
    }

    [Test] public void AnEnchantWaitsForTheItemAskedFor() {
        var t = Selected(1, out _); t.Add(8);
        t.B.Select(8);
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting), "the window still shows the item before");
        t.B.Apply(new ItemEnchantMessage.Info(1, 8, new EnchantIngredient[0], 0, new Dictionary<int, int>(), new EnchantRates(40, 0, 0, 0, 0), 0, 0, 0, 555, 3, 1));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
    }

    [Test] public void AChoiceRefusedWithoutAWordIsOverWithTheSignSentBehindIt() {
        var t = Selected(1, out _); t.Add(8); long now = 0; bool came = false; int asked = 0;
        t.B.Clock = () => now; t.B.AskSign = () => { asked++; return () => came; };
        t.B.Select(8);
        now = ItemEnchantBook.AnswerMs - 1; Assert.That((t.B.Waits, asked), Is.EqualTo((EnchantWait.Select, 0)));
        now = ItemEnchantBook.AnswerMs; Assert.That((t.B.Waits, asked), Is.EqualTo((EnchantWait.Select, 1)));
        now += 5000; Assert.That((t.B.Waits, asked), Is.EqualTo((EnchantWait.Select, 1)), "a slow line is no refusal");
        came = true; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Select));
        now += ItemEnchantBook.SettleMs; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
    }

    static ItemEnchantMessage.FailStackInfo Count(int charges, float chance = 40) => new(charges, 0, new long[0], new EnchantRates(chance, 0, 0, 0, 0));

    /// <summary>The server answers the time ahead of what waits for its map (a save being written), so that is no sign for an enchant.</summary>
    [Test] public void AnEnchantThatIsOnlySlowIsNotPaidTwice() {
        var t = Selected(1, out _); long now = 0;
        t.B.Clock = () => now; t.B.AskSign = () => () => true;
        t.B.Apply(Count(3)); t.B.Enchant(); t.Sent.Clear();
        for (now = 0; now <= 8000; now += 100) Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Enchant), $"{now} ms");
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting));
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantFailStackRequest(3) }), "asked once, and the count stays as it is");
        t.B.Apply(new ItemEnchantMessage.Failure(5, new EquipItem { Id = 5, Uid = 5 }, 0, 0, 0, 1));
        Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
        int changes = 0; t.B.Changed += () => changes++;
        t.B.Apply(Count(3, 5));
        Assert.That((changes, t.B.Rates.Base, t.B.State), Is.EqualTo((0, 40f, 2)), "the count's answer behind the result is the next try's");
        t.B.Complete(); t.B.Apply(Count(3, 5));
        Assert.That((changes, t.B.Ended), Is.EqualTo((0, true)));
    }

    [Test] public void AnEnchantRefusedWithoutAWordIsOverWithTheCountsAnswer() {
        var t = Selected(1, out _); long now = 0;
        t.B.Clock = () => now; t.B.AskSign = () => () => false;
        t.B.Enchant(); now = ItemEnchantBook.AnswerMs; _ = t.B.Waits;
        t.B.Apply(Count(0)); Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Enchant));
        now += ItemEnchantBook.SettleMs; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
        now += ItemEnchantBook.AnswerMs; _ = t.B.Waits;
        now += ItemEnchantBook.LostMs - 1; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Enchant));
        now++; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None), "a server that never says anything");
    }

    [Test] public void AnEnchantWaitsForASlowCatalystToo() {
        var t = Selected(1, out _); t.Add(8); t.Add(9); long now = 0;
        t.B.Clock = () => now; t.B.AskSign = () => () => true;
        t.B.SelectIngredient(8, 1); t.B.SelectIngredient(9, 1);
        for (now = 0; now < 6000; now += 100) _ = t.B.Waits;
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Waiting));
        t.B.Apply(List(8)); t.B.Apply(new ItemEnchantMessage.Error(3));
        Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Material), "the count asked behind them is still out");
        t.B.Apply(Count(0));
        Assert.That(t.B.Enchant(), Is.EqualTo(EnchantStep.Sent));
    }

    [Test] public void ACatalystRefusedWithoutAWordGivesTheButtonBack() {
        var t = Selected(1, out _); t.Add(8); t.Add(9); long now = 0;
        t.B.Clock = () => now; t.B.AskSign = () => () => false;
        t.B.SelectIngredient(8, 1); t.B.SelectIngredient(9, 1);
        now = ItemEnchantBook.AnswerMs; _ = t.B.Waits;
        t.B.Apply(Count(0));
        now += ItemEnchantBook.SettleMs; Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
        t.B.SelectIngredient(8, 1); t.B.Apply(List(8));
        Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None), "nothing of the refused ones is counted any more");
    }

    /// <summary>The item's level changed on the server since it was chosen: it is told anew and nothing was tried.</summary>
    [Test] public void AnItemToldAnewAnswersAnEnchant() {
        var t = Selected(1, out _); t.B.Enchant();
        var info = new ItemEnchantMessage.Info(1, 6, new EnchantIngredient[0], 0, new Dictionary<int, int>(), new EnchantRates(30, 0, 0, 0, 0), 0, 0, 0, 555, 3, 1);
        t.B.Apply(info); Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.Enchant), "another item");
        t.B.Apply(info with { Uid = 5 }); Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None));
    }

    [Test] public void ARefundAskedAtAChoiceChoosesThatItem() {
        var t = Selected(1, out _); t.B.IsOpen = true; t.Add(6, charge: 4000, version: 0);
        t.B.Select(6); t.B.ConfirmRefund(); t.Sent.Clear();
        t.B.Apply(new ItemEnchantMessage.Refunded());
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantSelectRequest(1, 6) }));
        Assert.That(t.B.AskedFor, Is.EqualTo(6));
    }

    [Test] public void ALostSignIsAskedForAgain() {
        var t = Selected(1, out _); t.Add(8); long now = 0; int asked = 0;
        t.B.Clock = () => now; t.B.AskSign = () => { asked++; return () => false; };
        t.B.Select(8);
        for (now = 0; now < ItemEnchantBook.AnswerMs * 2 + ItemEnchantBook.SignMs; now += 100) _ = t.B.Waits;
        Assert.That((t.B.Waits, asked), Is.EqualTo((EnchantWait.Select, 2)));
        t.B.Load(); Assert.That(t.B.Waits, Is.EqualTo(EnchantWait.None), "a window opened anew waits for nothing");
    }

    [Test] public void LockedItemsAreNotIngredients() {
        var t = Selected(1, out _);
        var a = t.Add(555); a.Rarity = 3;
        var b = t.Add(555 + 1000); b.Rarity = 3;
        Assert.That(t.B.IsIngredientCandidate(a, 0), Is.True);
        a.LockState = 1; Assert.That(t.B.IsIngredientCandidate(a, 0), Is.False);
        a.LockState = 0; a.UnlockTime = 50; Assert.That(t.B.IsIngredientCandidate(a, 10), Is.False);   // unlock time ahead
        Assert.That(t.B.IsIngredientCandidate(a, 60), Is.True);
        a.Rarity = 2; Assert.That(t.B.IsIngredientCandidate(a, 60), Is.False);                         // wrong rank
        Assert.That(t.B.IsIngredientCandidate(b, 0), Is.False);                                       // wrong id
        var sel = t.Inv[5]; sel.Rarity = 3;
        Assert.That(t.B.IsIngredientCandidate(sel, 0), Is.False);                                     // the selected item itself
    }

    [Test] public void FailStackSendsThePlusOrMinusOneUnconditionally() {
        var t = Selected(1, out _);
        t.B.ChangeFailStack(-1); t.B.Apply(new ItemEnchantMessage.FailStackInfo(0, 0, new long[0], default)); t.B.ChangeFailStack(1);
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantFailStackRequest(-1), new ItemEnchantFailStackRequest(1) }));
        t.B.Apply(new ItemEnchantMessage.FailStackInfo(4, 0, new long[0], default)); t.Sent.Clear();
        t.B.ChangeFailStack(1);
        Assert.That(t.Sent[0], Is.EqualTo(new ItemEnchantFailStackRequest(5)));
    }

    [Test] public void AnOpenDialogKeepsTheBodyInACloneUntilRestore() {
        var t = Selected(1, out var it); it.EnchantLevel = 4;
        var stored = new List<EquipItem>(); t.B.StoreItem = stored.Add; t.B.IsOpen = true;
        var res = new List<(bool, long, int, int)>(); t.B.Result += (s, u, p, c) => res.Add((s, u, p, c));
        var body = new EquipItem { Id = 5, Uid = 5 }; body.Enchant.Level = 5;
        t.B.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int>()));
        t.B.Apply(new ItemEnchantMessage.ItemUpdate(5, body));
        Assert.That(stored, Is.Empty); Assert.That(t.B.Shown, Is.SameAs(body));
        t.B.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int>()));
        Assert.That(res[1].Item3, Is.EqualTo(4));         // the inventory item still has the old level
        t.B.Restore();
        Assert.That(stored, Is.EqualTo(new[] { body })); Assert.That(t.B.Shown, Is.Null);
        t.B.Restore(); Assert.That(stored, Has.Count.EqualTo(1));
    }

    [Test] public void TheFailureTypeIsKeptForTheResultTextAndClearedBySuccess() {
        var t = Selected(1, out var it); it.EnchantLevel = 4;
        var body = new EquipItem { Id = 5, Uid = 5 }; body.Enchant.Level = 4;
        int seen = -1; t.B.Result += (s, u, p, c) => seen = t.B.FailType;
        t.B.Apply(new ItemEnchantMessage.Failure(5, body, 0, 0, 0, 7));
        Assert.That(seen, Is.EqualTo(7));
        t.B.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int>()));
        Assert.That(t.B.FailType, Is.EqualTo(0));
    }

    [Test] public void TheTagMaterialIsAnIngredientToo() {
        var t = Selected(1, out var sel); sel.Rarity = 3;
        var m = t.Add(80); m.Rarity = 1; m.Count = 1;
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False);
        var asked = new List<int>(); t.B.HasStringTag = (_, k) => { asked.Add(k); return true; };
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.True); Assert.That(asked, Is.EqualTo(new[] { 0xcd }));
        m.Count = 2; Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False);
        m.Count = 1; t.B.CanUseItem = _ => false; Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False);
    }

    // FUN_1419c93a0 with the item data's own stringTag (CItemData::HasStringTag), no override: the EnchantJockerItem* names of the
    // AddItemTag list (itemdatatable.cpp:1446-1451) are the keys 0xcb..0xd0 of the base item's rank 1..6.
    [Test] public void ATaggedMaterialIsACandidateByRankAndAnUntaggedOneIsNot() {
        var t = Selected(1, out var sel); sel.Rarity = 3;           // rank 3 asks for 0xcd, EnchantJockerItemElite
        var m = t.Add(80); m.Rarity = 1; m.Count = 1;
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False, "no tag");
        m.Data.StringTag = "EnchantJockerItemElite";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.True, "the rank 3 tag");
        m.Data.StringTag = "enchantjockeritemelite";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.True, "GetTagByName compares without case");
        m.Data.StringTag = "EnchantJockerItemNormal";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False, "the rank 1 tag is not the rank 3 material");
        m.Data.StringTag = "SomethingElse";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False, "a name outside the tag list is tag 0");
        sel.Rarity = 6; m.Data.StringTag = "EnchantJockerItemEpic";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.True, "rank 6 is 0xd0, Epic");
        sel.Rarity = 0; m.Data.StringTag = "";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.True, "a base outside rank 1..6 leaves flag 0, which an untagged item holds");
        m.Data.StringTag = "EnchantJockerItemEpic";
        Assert.That(t.B.IsIngredientCandidate(m, 0), Is.False, "and a tagged one does not");
    }

    [Test] public void ResultsRaiseTheMovieEventAndErrorsTheirNotices() {
        var t = Selected(1, out var it); it.EnchantLevel = 4;
        var res = new List<(bool, long, int, int)>(); var rew = new List<(int, int, long)>();
        t.B.Result += (s, u, p, c) => res.Add((s, u, p, c)); t.B.Reward += (a, b, c) => rew.Add((a, b, c));
        var stored = new List<EquipItem>(); t.B.StoreItem = stored.Add;
        var body = new EquipItem { Id = 5, Uid = 5 }; body.Enchant.Level = 5;
        t.B.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int>()));
        Assert.That(res[0], Is.EqualTo((true, 5L, 4, 5))); Assert.That(t.B.State, Is.EqualTo(1)); Assert.That(stored, Has.Count.EqualTo(1));
        t.B.Apply(new ItemEnchantMessage.Failure(5, body, 100, 0, 0, 0));
        Assert.That(rew, Is.Empty); Assert.That(t.B.State, Is.EqualTo(2));
        t.B.Apply(new ItemEnchantMessage.Failure(5, body, 100, 2, 0, 1)); Assert.That(rew, Is.EqualTo(new[] { (100, 2, 0L) }));
        t.B.Apply(new ItemEnchantMessage.Failure(5, body, 100, 0, 9, 1)); Assert.That(rew, Has.Count.EqualTo(2));   // meso only
        t.B.Apply(new ItemEnchantMessage.Success(5, null, new Dictionary<int, int>())); Assert.That(res, Has.Count.EqualTo(4));   // unknown uid: nothing
        foreach (var c in new short[] { 1, 2, 3, 9 }) t.B.Apply(new ItemEnchantMessage.Error(c));
        Assert.That(t.Notices, Is.EqualTo(new[] { (0x94d, 0), (0x94f, 0), (0x950, 0), (0x94c, 9) }));
    }

    [Test] public void RefundedReselectsTheSelectedItem() {
        var t = Selected(1, out _);
        t.B.Apply(new ItemEnchantMessage.Refunded());
        Assert.That(t.Sent, Is.Empty);                      // the dialog is closed: nothing goes out
        t.B.IsOpen = true; t.Inv.Remove(5);                 // open: mode 1 with no item lookup
        t.B.Apply(new ItemEnchantMessage.Refunded());
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantSelectRequest(1, 5) }));
        Assert.That(t.Notices, Is.EqualTo(new[] { (0, 0), (0, 0) }));
    }

    /// <summary>scenestategame.cpp:6178-6204: the refund's box and the error notices do not ask for the window.</summary>
    [Test] public void NoticesWithoutAWindowGoToTheHud() {
        var b = new ItemEnchantBook();
        var hud = new List<(int, int)>(); var window = new List<(int, int)>();
        b.NoticeWithoutWindow = (id, arg) => hud.Add((id, arg));
        b.Apply(new ItemEnchantMessage.Refunded());
        b.Apply(new ItemEnchantMessage.Error(9));
        Assert.That(hud, Is.EqualTo(new[] { (0, 0), (ItemEnchantBook.NoticeOther, 9) }));
        System.Action<int, int> shown = (id, arg) => window.Add((id, arg));
        b.Notice += shown;                                  // the window is up: it alone shows them
        b.Apply(new ItemEnchantMessage.Refunded());
        Assert.That((hud.Count, window.Count), Is.EqualTo((2, 1)));
        b.Notice -= shown;
        b.Apply(new ItemEnchantMessage.Refunded());
        Assert.That((hud.Count, window.Count), Is.EqualTo((3, 1)));
    }

    [Test] public void ChargeChangeClearsTheFailStackUids() {
        var t = Selected(1, out var it);
        t.B.Apply(new ItemEnchantMessage.FailStackList(3, new long[] { 1, 2 }));
        t.B.Apply(new ItemEnchantMessage.ChargeChanged(5, 777));
        Assert.That(it.Record.Enchant.Charge, Is.EqualTo(777)); Assert.That(t.B.FailStackUids, Is.Empty); Assert.That(t.B.FailStackCount, Is.EqualTo(0));
    }

    [Test] public void TheTalkArgumentPicksTheMode() {
        var b = new ItemEnchantBook();
        b.SetModeByName("expMode"); Assert.That((b.ExpMode, b.Mode), Is.EqualTo(((byte) 2, 4)));
        b.SetModeByName(""); Assert.That((b.ExpMode, b.Mode), Is.EqualTo(((byte) 1, 3)));
        b.SetModeByName("other"); Assert.That((b.ExpMode, b.Mode), Is.EqualTo(((byte) 1, 3)));
    }

    [Test] public void OverEnchantedIngredientCheckRunsBeforeEnchantedCheckInPeachyMode() {
        // UIItemEnchantDialog::FUN_1419c9490 (uiitemenchantdialog.cpp:2001): Peachy mode warns when a weight-2 tag item
        // on a 2H subtype (0x1f/0x22) pushes staged weight past ResultCount; confirming still checks EnchantLevel > 0.
        var t = new Rig();
        t.B.SetModeByName("expMode");
        var baseItem = t.Add(5); baseItem.Rarity = 3; baseItem.Data.Subtype = 0x1f;
        var staged = t.Add(6); staged.Rarity = 3;
        var tagIng = t.Add(7, enchant: 2); tagIng.EnchantLevel = 2; tagIng.Count = 1;
        t.B.HasStringTag = (it, tag) => ReferenceEquals(it, tagIng) && tag == 0xcd;   // rarity 3 -> 0xcd
        t.B.Select(5);
        t.B.Apply(new ItemEnchantMessage.Info(2, 5, new EnchantIngredient[0], 0,
            new Dictionary<int, int>(), new EnchantRates(100, 0, 0, 0, 0), 0, 0, 0, 555, 3, 2));
        t.B.Apply(new ItemEnchantMessage.FailStackList(1, new long[] { 6 }));
        t.Sent.Clear();
        Assert.That(t.B.SelectIngredient(7, 1), Is.EqualTo(EnchantStep.AskOverEnchantedIngredient));
        Assert.That(t.Sent, Is.Empty);
        // Confirming over-enchanted proceeds to FUN_1419c16c0 which catches EnchantLevel > 0
        Assert.That(t.B.ConfirmOverEnchantedIngredient(), Is.EqualTo(EnchantStep.AskEnchantedIngredient));
        Assert.That(t.Sent, Is.Empty);
        t.B.ConfirmEnchantedIngredient();
        Assert.That(t.Sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new ItemEnchantIngredientRequest(7, 1) }));
    }

    [Test] public void ExpDivisorMatchesClientEnchantUtilTables() {
        var it = Item.Create(new ItemData(), 1);
        it.Record = new EquipItem();
        it.Record.Enchant.Level = 10; it.Record.Enchant.Charge = 0; it.Record.Enchant.Version = 0;
        // charge == 0 -> m_rates38[11] = 3334 (item.cpp:2387)
        Assert.That(ItemEnchantBook.ExpDivisor(it, isKms: true), Is.EqualTo(3334));
        // charge > 0, version 0 -> KR m_rates20[11] = 2000 vs non-KR m_rates8[11] = 1000
        it.Record.Enchant.Charge = 5000;
        Assert.That(ItemEnchantBook.ExpDivisor(it, isKms: true), Is.EqualTo(2000));
        Assert.That(ItemEnchantBook.ExpDivisor(it, isKms: false), Is.EqualTo(1000));
        // charge > 0, version 1 -> m_rates38[11] = 3334
        it.Record.Enchant.Version = 1;
        Assert.That(ItemEnchantBook.ExpDivisor(it, isKms: false), Is.EqualTo(3334));
        // level 15 -> next 16 out of range -> 0
        it.Record.Enchant.Level = 15;
        Assert.That(ItemEnchantBook.ExpDivisor(it, isKms: true), Is.EqualTo(0));
    }

    [Test] public void PeachyBindingBoxFollowsFeatureLevelTag99AndOwner() {
        var t = new Rig(); t.B.SetModeByName("expMode");
        var it = t.Add(5); it.Data.LevelLimit = 50; it.Record.Transfer = new ItemTransfer { HasBinding = false, BindingId = 0 };
        t.B.Select(5);
        t.B.Apply(new ItemEnchantMessage.Info(2, 5, new[] { new EnchantIngredient(0, 99, 5) }, 0,
            new Dictionary<int, int>(), new EnchantRates(100, 0, 0, 0, 0), 0, 0, 0, 555, 1, 1));
        Assert.That(t.B.NeedsPeachyBindingBox(it, true, 50, _ => 5, 100), Is.True);
        Assert.That(t.B.NeedsPeachyBindingBox(it, false, 50, _ => 5, 100), Is.False);   // feature 0x87 off
        Assert.That(t.B.NeedsPeachyBindingBox(it, true, 60, _ => 5, 100), Is.False);    // below require level
        Assert.That(t.B.NeedsPeachyBindingBox(it, true, 50, _ => 4, 100), Is.False);    // short ingredient
        it.Record.Transfer.HasBinding = true; it.Record.Transfer.BindingId = 100;
        Assert.That(t.B.NeedsPeachyBindingBox(it, true, 50, _ => 5, 100), Is.False);    // already owned by my PC
    }
}
