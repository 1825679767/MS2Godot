using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The shop used with the pad alone: what the original sends with one click is asked, what it asks itself is not asked twice.</summary>
public partial class ShopTests
{
    static (ShopWindowHost N, ShopController C, PadFocus F, List<IOutPacket> Sent, List<MessageBoxData> Boxes) PadShop()
    {
        var (h, c, n) = LoadNativeHost(0, Products());
        var (sent, boxes) = (new List<IOutPacket>(), new List<MessageBoxData>());
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.ServerTime = () => 1_000;
        h.Model.Player.Mesos = 1_000_000;
        var f = new PadFocus();
        f.Enter(n);
        PadWalk.Rest(f);
        return (n, c, f, sent, boxes);
    }

    [Test]
    [GameData]
    public void ACheapPurchaseIsAskedAndSentOnce()
    {
        var (n, c, f, sent, boxes) = PadShop();
        c.Host.Model.Tables.ShopBuyConfirmPrice = 10_000;
        Assert.That(((IPadWindow)n).TakesPad, Is.True);
        Assert.That((ShopPart)f.At.Kind, Is.EqualTo(ShopPart.Cell));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.At, sent.Count, boxes.Count), Is.EqualTo((true, 0, 0, 0)));
        Assert.That(f.Menu.Title, Does.Contain("\n"), "what, for how much, and the question");
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, sent.Count, boxes.Count), Is.EqualTo((false, 1, 0)));
        f.Act(PadAct.Confirm); f.Move(0, 1); f.Act(PadAct.Confirm);
        Assert.That(sent, Has.Count.EqualTo(1), "the shop waits for its answer");
    }

    [Test]
    [GameData]
    public void TheFocusStaysOnTheProductWhileTheShopWaitsForItsAnswer()
    {
        var (n, c, f, sent, boxes) = PadShop();
        c.Host.Model.Tables.ShopBuyConfirmPrice = 10_000;
        f.Move(1, 0);
        var at = f.At;
        var lit = n.Window.Hover;
        Assert.That((ShopPart)at.Kind, Is.EqualTo(ShopPart.Cell));
        Assert.That(lit, Is.EqualTo(new ShopHit(ShopPart.Cell, at.Index)));
        f.Act(PadAct.Confirm); f.Move(0, 1); f.Act(PadAct.Confirm);
        Assert.That((n.Window.Enabled, sent.Count), Is.EqualTo((false, 1)), "the purchase waits");
        bool closed = false;
        n.Window.CloseAsked += () => closed = true;
        PadWalk.Rest(f);
        Assert.That((f.At, n.Window.Hover), Is.EqualTo((at, ShopHit.None)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, sent.Count, boxes.Count, closed), Is.EqualTo((false, 1, 0, false)), "a press meanwhile");
        ((IShopWindow)n.Window).SetEnabled(true);
        PadWalk.Rest(f);
        Assert.That((f.At, n.Window.Hover), Is.EqualTo((at, lit)), "the same product, lit again");
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.At, sent.Count, closed), Is.EqualTo((true, 0, 1, false)), "the next press asks again");
    }

    [Test]
    [GameData]
    public void AProductThatGoesWithTheAnswerTakesTheFocusToTheNextOne()
    {
        var (n, _, f, sent, _) = PadShop();
        int last = n.Window.Rows.Count - 1;
        Assert.That(last, Is.GreaterThan(0));
        Assert.That(f.StandOn((int)ShopPart.Cell, last), Is.True);
        ((IShopWindow)n.Window).SetEnabled(false);
        ((IShopWindow)n.Window).RemoveProduct(n.Window.Rows[last].Serial);
        Assert.That(() => ((IShopWindow)n.Window).SetEnabled(true), Throws.Nothing);
        f.Tick(0, 0, 0, 0.01);
        Assert.That(((ShopPart)f.At.Kind, f.At.Index), Is.EqualTo((ShopPart.Cell, last - 1)));
        Assert.That(n.Window.Hover, Is.EqualTo(new ShopHit(ShopPart.Cell, last - 1)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, sent.Count), Is.EqualTo((false, 0)), "what came under the focus by itself is not bought");
    }

    [Test]
    [GameData]
    public void APurchaseTheOriginalAsksIsNotAskedTwice()
    {
        var (_, c, f, sent, boxes) = PadShop();
        c.Host.Model.Tables.ShopBuyConfirmPrice = 10;
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, sent.Count, boxes.Count), Is.EqualTo((false, 0, 1)));
    }

    [Test]
    [GameData]
    public void NewProductsAreAsked()
    {
        var (n, c, f, sent, _) = PadShop();
        if (!f.StandOn((int)ShopPart.Reset, 0)) { Assert.Fail("no button for new products"); return; }
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.At, sent.Count), Is.EqualTo((true, 0, 0)));
        Assert.That(f.Menu.Title, Does.Contain(c.ResetPriceText));
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(sent, Has.Count.EqualTo(1));
    }
}
