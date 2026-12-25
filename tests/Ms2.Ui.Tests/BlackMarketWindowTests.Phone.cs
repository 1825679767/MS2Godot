using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// the market's page for a phone, over the same controller
public partial class BlackMarketWindowTests
{
    static readonly PhoneScreen[] Phones = { new(3120, 1440, 512, 145), new(2400, 1080, 400, 100), new(1280, 720, 267, 60) };

    sealed partial class Rig
    {
        public PhoneMarketWindow Phone;
        double clock;

        public Rig OnPhone(PhoneScreen s, double text = 1)
        {
            C.BeforeReplaced();
            C.Native = null;
            Phone = new PhoneMarketWindow(new PhoneKit(new PhoneMetrics(s, PhoneMarketWindow.LayoutWidth, text), new PhonePartsTests.Letters()), C) { Clock = () => clock };
            var host = new PhoneMarketHost(C, Phone);
            (host.Player.StageW, host.Player.StageH) = (s.Width, s.Height);
            Host = new UiHost(host.Player, C, new UiModel(Tables) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True);
            Phone.Settle();
            Sent.Clear();
            return this;
        }

        public void Tap(PhoneArea area, string name)
        {
            Phone.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, $"{name} of {area.Name}: {string.Join(", ", area.Parts.Concat(area.List?.Parts ?? new()).Select(q => q.Name))}");
            bool still = area.Parts.Contains(p);
            if (!still) { area.List.Show(p); Phone.Mark(area); Phone.Settle(); }
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            Phone.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
            Phone.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
            clock++;
            Phone.Settle();
        }

        public void FindOnPhone(params BlackMarketProduct[] found)
        {
            Pass(1200);
            Tap(Phone.Details, "search");
            Pass(1200);
            Assert.That(Take().OfType<BlackMarketSearchRequest>().Count(), Is.EqualTo(1), "one search");
            Book.OnBlackMarket(new BlackMarketMessage.SearchResult(found));
            C.ReplyReceived(4);
            Phone.Settle();
        }
    }

    [Test, GameData]
    public void OnAPhoneATapChoosesAndTheButtonBuysOnce([ValueSource(nameof(Phones))] PhoneScreen screen)
    {
        var r = new Rig().OnPhone(screen);
        r.FindOnPhone(r.Product(1), r.Product(2));
        r.Tap(r.Phone.Goods, "listing 2");
        Assert.That((r.Boxes.Count, r.Sent.Count, r.Phone.ChosenRow), Is.EqualTo((0, 0, 1)), "a tap only chooses");
        r.Tap(r.Phone.Details, "main");
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)), "asked first");
        var box = r.Boxes[^1];
        box.Callback(0, box); box.Callback(0, box);
        Assert.That(r.Take().OfType<BlackMarketBuyRequest>().Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (2L, 1) }));
        r.Boxes.Clear();
        r.Pass(600);
        r.Tap(r.Phone.Details, "main");
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)), "nothing more while an answer is out");
    }

    [Test, GameData]
    public void OnAPhoneTheButtonIsForThePriceItWasDrawnWith()
    {
        var r = new Rig().OnPhone(Phones[0]);
        r.FindOnPhone(r.Product(1), r.Product(2));
        r.Tap(r.Phone.Goods, "listing 1");
        var main = r.Phone.Details.Find("main");
        var dearer = r.Product(1);
        dearer.UnitPrice = 5000;
        r.Pass(1200);
        r.Phone.State.PickSearch();
        r.Pass(1200);
        Assert.That(r.Take().OfType<BlackMarketSearchRequest>().Count(), Is.EqualTo(1), "searched again");
        r.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(new[] { r.Product(2), dearer }));
        r.C.ReplyReceived(4);
        main.Tap();
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)), "the price is another one by now");
        r.Phone.Settle();
        if (r.Phone.ChosenRow < 0) r.Tap(r.Phone.Goods, "listing 1");
        r.Tap(r.Phone.Details, "main");
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "drawn anew, it asks");
    }

    [Test, GameData]
    public void OnAPhoneTheBackGestureGoesFromTheInnermost()
    {
        var r = new Rig().OnPhone(Phones[0]);
        r.FindOnPhone(r.Product(1));
        r.Tap(r.Phone.Goods, "listing 1");
        Assert.That(r.Phone.State.StepBack(), Is.True);
        Assert.That(r.Phone.ChosenRow, Is.EqualTo(-1), "the filters again");
        r.Tap(r.Phone.Details, "pick Kind");
        Assert.That(r.Phone.PopupName, Is.Not.Null);
        Assert.That(r.Phone.State.StepBack(), Is.True);
        Assert.That(r.Phone.PopupName, Is.Null);
        Assert.That(r.Phone.State.StepBack(), Is.False, "then the market itself");
    }

    [Test, GameData]
    public void OnAPhoneOwnListingsAreTakenBackOnce()
    {
        var r = new Rig().OnPhone(Phones[2], 1.5);
        r.Own(r.Product(4, seller: 77));
        r.Tap(r.Phone.Pages, "items sell");
        r.Take();
        Assert.That(r.Phone.Selling, Is.False, "without a bag the own listings are there");
        r.Tap(r.Phone.Goods, "listing 4");
        r.Tap(r.Phone.Details, "main");
        var box = r.Boxes[^1];
        box.Callback(0, box); box.Callback(0, box);
        Assert.That(r.Take().OfType<BlackMarketCancelRequest>().Select(c => c.Id), Is.EqualTo(new[] { 4L }));
    }

    [Test, GameData]
    public void APhoneThatIsTurnedShowsTheSameGoodsAndTheSameChoice([Values] bool own)
    {
        var r = new Rig().OnPhone(Phones[2]);
        var goods = Enumerable.Range(1, 10).Select(i => r.Product(i, seller: own ? 77 : 5)).ToArray();
        if (own)
        {
            r.Own(goods);
            r.Phone.Open(true, false);
            r.Phone.ShowOwn(true);
        }
        else r.FindOnPhone(goods);
        r.Tap(r.Phone.Goods, "page on");
        long id = r.Phone.State.IdAt(2);
        r.Tap(r.Phone.Goods, "listing " + id);
        var (before, filled) = (r.Phone, r.Phone.State.Fill);
        r.OnPhone(Phones[1]);
        r.Phone.State.Fill = filled;
        r.Phone.Follow(before);
        r.Phone.Settle();
        Assert.That((r.Phone.Selling, r.Phone.State.PageNumber, r.Phone.ChosenRow, r.Phone.State.IdAt(2)), Is.EqualTo((false, 2, 2, id)));
        var list = r.Phone.Goods.List;
        var card = r.Phone.Goods.Find("listing " + id);
        Assert.That((card.Box.Y >= list.Scroll.Offset, card.Box.Y + card.Box.H <= list.Scroll.Offset + list.View.H), Is.EqualTo((true, true)), "in sight");
    }

    [Test, GameData]
    public void OnAPhoneTheEndOfASaleIsNotCutForTheCount([ValueSource(nameof(Phones))] PhoneScreen screen, [Values(1.0, 1.5)] double text)
    {
        string[] NoteWith(int count)
        {
            var r = new Rig { Words = { [0x91d] = "Zu haben bis {0}-{1}-{2}, {3}:{4} Uhr", [0x91b] = "1 for {0} mesos" } }.OnPhone(screen, text);
            r.Own(r.Product(4, count, seller: 77));
            r.Phone.Open(true, false);
            r.Phone.ShowOwn(true);
            r.Phone.Settle();
            var texts = r.Phone.Goods.Find("listing 4").Texts;
            int last = texts.Max(t => t.Y);
            return texts.Where(t => t.Y == last).OrderBy(t => t.Align).Select(t => t.Text).ToArray();
        }
        string whole = NoteWith(1).Single();
        foreach (int count in new[] { 2, 345, 12345 })
        {
            var many = NoteWith(count);
            Assert.That(many[0], Is.EqualTo(whole), $"{screen.Width} {count}: {string.Join(" | ", many)}");
        }
    }
}
