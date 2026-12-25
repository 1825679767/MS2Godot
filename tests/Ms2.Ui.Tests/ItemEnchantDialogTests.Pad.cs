using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Enchanting with the pad alone, over the window's real controller.</summary>
public partial class ItemEnchantDialogTests
{
    static void PadOn(Rig r, PadFocus f, EnchantPart part, int index = 0)
    {
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.StandOn((int)part, index), Is.True, $"{part} {index} is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
    }

    [GameData]
    [Test]
    public void ThePadReachesEveryPlaceOfTheEnchantWindow()
    {
        var r = new Rig(before: x => { for (int i = 0; i < 40; i++) x.Add(5 + i, 3); }, native: true);
        var f = PadWalk.On(r.N);
        Assert.That(((EnchantPart)f.At.Kind, f.At.Index), Is.EqualTo((EnchantPart.Item, 0)));
        long uid = EnchantWindowState.UidOf(r.N.Window.Items[0]);
        for (int step = 0; step < 2; step++)
        {
            foreach (var p in PadWalk.Places(r.N)) Assert.That(r.N.Window.HitTest(p.MiddleX, p.MiddleY), Is.EqualTo(new EnchantHit((EnchantPart)p.Kind, p.Index)));
            PadWalk.ReachesAll(f);
            PadWalk.CostsNothing(f);
            r.Book.Select(uid);
            r.Book.Apply(r.Info(uid));
            Ticks(r, 60);
        }
        Assert.That(((IPadWindow)r.N).FirstPlace, Is.EqualTo(((int)EnchantPart.Chosen, 0)), "with an item chosen in the bag it begins on that one");
        // the bag is gone through to its last item
        f.StandOn((int)EnchantPart.Item, r.N.Window.ItemScroll.First * EnchantWindow.Columns);
        for (int i = 0; i < 40; i++) if ((EnchantPart)f.At.Kind == EnchantPart.Item && f.At.Index + EnchantWindow.Columns < 40) f.Move(0, 1);
        Assert.That(f.At.Index, Is.GreaterThanOrEqualTo(40 - EnchantWindow.Columns));
    }

    /// <summary>An enchant without a question of the original's is asked by the pad, beginning on no; a held or bounced yes spends once.</summary>
    [GameData]
    [Test]
    public void ThePadEnchantsOnceAfterAQuestion([Values] bool good)
    {
        var r = new Rig(before: x => { x.Add(5, 3); x.Add(6, 3); }, native: true);
        var w = r.N.Window;
        var f = PadWalk.On(r.N);
        long uid = EnchantWindowState.UidOf(w.Items[0]);
        r.Sent.Clear();
        PadOn(r, f, EnchantPart.Enchant);
        Assert.That((r.Sent.Count, f.Menu.Open), Is.EqualTo((0, false)), "no item yet");
        PadOn(r, f, EnchantPart.Item);
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1));
        r.Book.Apply(r.Info(uid));
        Ticks(r, 60);
        r.Sent.Clear();
        PadOn(r, f, EnchantPart.Enchant);
        Assert.That((f.Menu.Open, f.Menu.At, r.Sent.Count), Is.EqualTo((true, 0, 0)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 0)), "it begins on no");
        PadOn(r, f, EnchantPart.Enchant);
        f.Move(0, 1);
        for (int i = 0; i < 5; i++) { f.Act(PadAct.Confirm); f.Tick(0, 0, 0, 0.016); }
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That((r.Sent.OfType<ItemEnchantRequest>().Count(), f.Menu.Open), Is.EqualTo((1, false)));
        r.Book.Apply(good ? new ItemEnchantMessage.Success(uid, r.Inv[uid].Record, new Dictionary<int, int> { [1] = 100 }) : new ItemEnchantMessage.Failure(uid, r.Inv[uid].Record, 0, 0, 0, 0));
        f.Act(PadAct.Confirm);
        Ticks(r, 100);
        r.Sent.Clear();
        // the button means another thing now: a press of that moment does nothing, the next one chooses the item again and pays nothing
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Is.Empty);
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That((r.Sent.OfType<ItemEnchantSelectRequest>().Count(), r.Sent.OfType<ItemEnchantRequest>().Count()), Is.EqualTo((1, 0)));
    }

    /// <summary>With charges on the item, or a protector that can be used, the original's own question comes and the pad adds none.</summary>
    [GameData]
    [Test]
    public void TheOriginalsQuestionIsTheOnlyOne()
    {
        var r = new Rig(before: x => x.Add(5, 3, charge: 2), native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        r.Sent.Clear();
        var f = PadWalk.On(r.N);
        PadOn(r, f, EnchantPart.Enchant);
        Assert.That((f.Menu.Open, r.Boxes.Count, r.Sent.OfType<ItemEnchantRequest>().Count()), Is.EqualTo((false, 1, 0)));
    }

    /// <summary>Another item came into the window while the question for the first was open, as the bag's button does.</summary>
    [GameData]
    [Test]
    public void AYesIsNotForAnotherItem()
    {
        var r = new Rig(before: x => { x.Add(5, 3); x.Add(6, 3); }, native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        var f = PadWalk.On(r.N);
        PadOn(r, f, EnchantPart.Enchant);
        f.Move(0, 1);
        r.Book.Select(6);
        r.Book.Apply(r.Info(6));
        r.Sent.Clear();
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Is.Empty);
        f.Tick(0, 0, 0, 0.016);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 0)));
    }
}
