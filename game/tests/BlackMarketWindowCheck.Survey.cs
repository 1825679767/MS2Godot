using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

public partial class BlackMarketWindowDriver
{
    /// <summary>The checks without a file of steps: what the drawn window looks like, its questions with the real message boxes, the option
    /// that puts the original window in its place, and what opening costs.</summary>
    async Task CheckAll()
    {
        Settings.TextSize = int.Parse(BlackMarketWindowCheck.Arg("--text") ?? "100");
        await Cost();
        if (Settings.OriginalInventory) return;
        await Looks();
        await Questions();
        await Switch();
        await Life();
        await SameFrame();
    }

    // ---- where the drawn things stand

    /// <summary>The drawn part of a box of the window, in its units.</summary>
    sealed class Drawn(BlackMarketWindowDriver d, DrawnInk ink, string where)
    {
        readonly float pixel = d.At(1, 0).X - d.At(0, 0).X;
        public Rect2? Find((double X, double Y, double W, double H) b, int step = 60)
        {
            Vector2 from = d.At(b.X, b.Y), corner = d.At(0, 0);
            return ink.Box(new Rect2(from, d.At(b.X + b.W, b.Y + b.H) - from), step) is { } at ? new Rect2((at.Position - corner) / pixel, at.Size / pixel) : null;
        }
        double Near => Math.Max(1, 1 / pixel) + 0.01;
        public Rect2 Ink(string what, (double X, double Y, double W, double H) b, int step = 60)
        {
            var at = Find(b, step);
            d.Check(at != null, $"{where}, {what}: nothing is drawn");
            return at ?? new Rect2((float)b.X, (float)b.Y, (float)b.W, (float)b.H);
        }
        public void Same(string what, double a, double b, double by = 0) =>
            d.Check(Math.Abs(a - b) <= Near + by, FormattableString.Invariant($"{where}, {what}: {a:0.0} and {b:0.0} are more than a pixel apart"));
        /// <summary>A label in the middle of its button, with room at both sides.</summary>
        public Rect2 Label(string what, (double X, double Y, double W, double H) b, double rim, int step = 60, double? below = null)
        {
            double high = below ?? rim;     // the shade under a button is no letter
            var at = Ink(what, (b.X + rim, b.Y + high, b.W - 2 * rim, b.H - 2 * high), step);
            Same(what + ", middle", at.GetCenter().X, b.X + b.W / 2, 0.5);
            Within(what, at, (b.X + rim, b.Y, b.W - 2 * rim, b.H));
            return at;
        }
        /// <summary>Nothing of a text reaches the sides of the place it has.</summary>
        public void Within(string what, Rect2 at, (double X, double Y, double W, double H) b) =>
            d.Check(at.Position.X > b.X + 0.5 && at.End.X < b.X + b.W - 0.5, FormattableString.Invariant($"{where}, {what} from {at.Position.X:0.0} to {at.End.X:0.0} touches its edge ({b.X:0.0} to {b.X + b.W:0.0})"));
    }

    async Task Align(string where, Action<Drawn> look)
    {
        Move(new Vector2(3, 3));
        await Seconds(0.7);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        int before = fails.Count;
        look(new Drawn(this, new DrawnInk(image), where));
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{where}-{Settings.TextSize}.png"));
        GD.Print($"   align {where}: {fails.Count - before} faults");
    }

    async Task Looks()
    {
        Open(60, 9);
        market.MesoLists(12, 3);
        await Seconds(0.8);
        await Align("start", Frame);
        Window.PickSearch();
        await Seconds(0.5);
        await Align("found", d => { Frame(d); Rows(d); Prices(d); });
        Window.PickDetails();
        await Align("conditions", d => { Frame(d); Names(d); d.Label("search", Window.Box(MarketSpot.Search), 12, 90); });
        Window.PickTab(true);
        await Align("own", d => { Frame(d); Rows(d); });
        LayOut(1002);
        await Align("to be sold", d =>
        {
            Frame(d);
            d.Label("register", Window.Box(MarketSpot.Register), 12, 90);
            foreach (var f in new[] { MarketField.Price, MarketField.Amount }) Typed(d, f);
        });
        if (!Window.Setup.Mesos) return;
        Window.PickGoods(true);
        await Align("own mesos", d => { Frame(d); Rows(d); d.Label("register", Window.Box(MarketSpot.Register), 12, 90); Typed(d, MarketField.MesoPrice); Told(d); });
        Window.PickTab(false);
        Window.PickMesoSearch();
        await Seconds(0.5);
        await Align("mesos", d => { Frame(d); Rows(d); d.Label("search", Window.Box(MarketSpot.MesoSearch), 12, 90); });
    }

    void Frame(Drawn d)
    {
        var tabs = new[] { MarketSpot.TabSearch, MarketSpot.TabSell }.Select(t => d.Label(t.ToString(), Window.Box(t), 5)).ToArray();
        d.Same("tabs, row", tabs[0].GetCenter().Y, tabs[1].GetCenter().Y, 2);
        var (back, on) = (Window.Box(MarketSpot.PageBack), Window.Box(MarketSpot.PageOn));
        d.Same("page number, middle", d.Ink("page number", (back.X + back.Width, back.Y + 6, on.X - back.X - back.Width, 24)).GetCenter().X, (back.X + back.Width + on.X) / 2, 1);
        for (var l = MarketList.Kind; l <= MarketList.MesoSale; l++)
        {
            if (!Window.Shown(l) || !Window.ListEnabled(l) || l == MarketList.MesoSale && Window.Setup.OneMesoUnit || Window.Caption(l).Length == 0) continue;
            var b = BlackMarketWindow.BoxOf(l);
            d.Within("box " + l, d.Ink("box " + l, (b.X + 3, b.Y + 5, b.Width - 33, BlackMarketWindow.BoxHeight - 10)), (b.X + 3, b.Y, b.Width - 33, BlackMarketWindow.BoxHeight));
        }
    }

    /// <summary>What names a box of the conditions stands beside it, in its row.</summary>
    void Names(Drawn d)
    {
        foreach (var (what, box) in new[] { ("name", BlackMarketWindow.BoxOf(MarketField.Name)), ("kind", BlackMarketWindow.BoxOf(MarketList.Kind)), ("job", BlackMarketWindow.BoxOf(MarketList.Job)),
            ("level", BlackMarketWindow.BoxOf(MarketField.MinLevel)), ("rank", BlackMarketWindow.BoxOf(MarketList.Rank)) })
        {
            // the room between the box above and the one below; a letter that hangs down moves the middle a little
            var at = d.Ink("title of " + what, (18, box.Y - 6, box.X - 20, BlackMarketWindow.BoxHeight + 13));
            d.Same($"title of {what}, row", at.GetCenter().Y, box.Y + BlackMarketWindow.BoxHeight / 2, 3);
        }
    }

    /// <summary>What is told above and below the price of mesos: the average in one line, the terms over the width there is.</summary>
    void Told(Drawn d)
    {
        var b = BlackMarketWindow.BoxOf(MarketField.MesoPrice);
        double high = d.Ink("average price", (b.X, b.Y - 36, b.Width, 34)).Size.Y;
        Check(high < 25, $"the average price stands in one line: {high:0} high");
        double wide = d.Ink("terms of a sale", (b.X, b.Y + 110, b.Width, 118)).Size.X;
        Check(wide > 0.7 * b.Width, $"the terms of a sale use their width: {wide:0} of {b.Width}");
    }

    void Typed(Drawn d, MarketField f)
    {
        var b = BlackMarketWindow.BoxOf(f);
        var at = d.Ink("typed " + f, (b.X + 6, b.Y + 5, b.Width - 12 - (BlackMarketWindow.HasCoin(f) ? BlackMarketWindow.CoinWidth : 0), BlackMarketWindow.BoxHeight - 10));
        d.Same($"typed {f}, row", at.GetCenter().Y, b.Y + BlackMarketWindow.BoxHeight / 2, 2.5);
    }

    void Rows(Drawn d)
    {
        Check(Window.RowCount > 0, "there are rows");
        for (int i = 0; i < Window.RowCount; i++)
        {
            double y = BlackMarketWindow.ListY + i * BlackMarketWindow.RowStep;
            var button = (BlackMarketWindow.ListX + BlackMarketWindow.ButtonX, y + BlackMarketWindow.ButtonY, BlackMarketWindow.ButtonWidth, BlackMarketWindow.ButtonHeight);
            // a button that is switched off has gray letters on gray
            var label = d.Label($"button {i}", button, 4, Window.RowEnabled(i) ? 60 : 25, 9);
            d.Same($"button {i}, row", label.GetCenter().Y, y + BlackMarketWindow.ButtonY + BlackMarketWindow.ButtonHeight / 2, 3);
            if (Window.GoodsAt(i) == null) continue;
            var slot = d.Ink($"item {i}", (BlackMarketWindow.ListX + BlackMarketWindow.SlotAt, y + BlackMarketWindow.SlotAt, BlackMarketWindow.SlotSize, BlackMarketWindow.SlotSize), 25);
            d.Same($"item {i}, middle", slot.GetCenter().X, BlackMarketWindow.ListX + BlackMarketWindow.SlotAt + BlackMarketWindow.SlotSize / 2, 6);
        }
    }

    /// <summary>The prices of the rows end below one another, and none of them runs into the button beside it.</summary>
    void Prices(Drawn d)
    {
        double? end = null;
        for (int i = 0; i < Window.RowCount; i++)
        {
            double y = BlackMarketWindow.ListY + i * BlackMarketWindow.RowStep;
            var at = d.Ink($"price {i}", (BlackMarketWindow.ListX + 405, y + 4, BlackMarketWindow.ButtonX - 407, BlackMarketWindow.RowHeight - 8));
            Check(at.End.X < BlackMarketWindow.ListX + BlackMarketWindow.ButtonX - 2.5, $"price {i} runs into its button");
            if (end is { } e) d.Same($"price {i}, right edge", at.End.X, e, 2); else end = at.End.X;
        }
    }

    // ---- the questions, with the real boxes

    int boxes;
    void Fresh()
    {
        Open(20, 4);
        Market.ShowBox = b => { boxes++; MessageBoxQueue.Show(b); };
        Market.ShowTerms = (bit, title, text, answer) => { boxes++; return MessageBoxQueue.ShowTermsWithCallback(bit, title, text, answer); };
    }

    async Task Answer(string how)
    {
        if (MessageBoxQueue.Current() == null) { Check(false, $"no question to answer with {how}"); return; }
        switch (how)
        {
            case "yes":
                if (MessageBoxQueue.Current().Extra == "terms")
                {
                    // the terms have to be agreed to first
                    int before = Sent("");
                    hud.ClickMessageBox(0);
                    await Seconds(0.3);
                    Check(MessageBoxQueue.Current() != null && Sent("") == before, "the terms are not passed without agreeing");
                    MessageBoxLayer.Instance?.Tick(0);
                    await Seconds(0.2);
                }
                hud.ClickMessageBox(0);
                break;
            case "no": hud.ClickMessageBox(1); break;
            case "Escape": await KeyPress(Key.Escape); break;
            default: await KeyPress(Key.Enter); await KeyPress(Key.Enter); break;
        }
        await Seconds(0.5);
    }

    int Sent(string what) => asked.Count(a => a.StartsWith("sent " + what, StringComparison.Ordinal));

    /// <summary>A press on a row's button or a right click, twice in one go.</summary>
    async Task Twice((double X, double Y, double Width, double Height) b)
    {
        Move(At(b.X + b.Width / 2, b.Y + b.Height / 2));
        await Frames(3);
        for (int i = 0; i < 2; i++) { Button(MouseButton.Left, true); Button(MouseButton.Left, false); }
        await Seconds(0.8);      // a box takes no key right after it came
    }

    async Task Questions()
    {
        foreach (string how in new[] { "yes", "no", "Escape", "Enter" })
        {
            int want = how is "yes" or "Enter" ? 1 : 0;

            // a purchase
            Fresh();
            await Seconds(0.5);
            MarketFixture.HoldClock(Market, () => Window?.Waiting == true);
            Window.PickSearch();
            await Seconds(0.4);
            byHand = true;
            boxes = 0; asked.Clear();
            await Twice(PlaceOf(new[] { "row:0", "m_buy" }).Value);
            Check(boxes == 1, $"a double press on buy asks {boxes} times");
            Check(Sent("") == 0, "nothing is bought before the answer");
            await Answer(how);
            Check(Sent("BlackMarketBuyRequest") == want && Sent("") == want, $"buy, {how}: {string.Join("; ", asked)}");
            Check(Window.Waiting == (want == 1), $"buy, {how}: the buttons wait only while an answer is out");
            await Twice(PlaceOf(new[] { "row:1", "m_buy" }).Value);
            Check(want == 0 || Sent("BlackMarketBuyRequest") == 1 && MessageBoxQueue.Current() == null, "nothing else is bought while an answer is out");
            if (want == 0) await Answer("no");
            market.Refuse = 1;
            market.Answer();
            await Seconds(0.3);
            Check(!Window.Waiting && Window.RowEnabled(0), "after a refusal the listing can be bought again");
            while (MessageBoxQueue.Current() != null) { hud.ClickMessageBox(0); await Seconds(0.3); }
            market.Refuse = 0;

            // a sale
            Window.PickTab(true);
            market.Answer();
            LayOut(1002);
            await Seconds(0.5);
            market.Answer();
            await TypeText("250");
            await KeyPress(Key.Tab);
            await TypeText("7");
            boxes = 0; asked.Clear();
            await Twice(Window.Box(MarketSpot.Register));
            Check(boxes == 1, $"a double press on register asks {boxes} times");
            Check(Sent("") == 0, "nothing is offered before the answer");
            await Answer(how);
            Check(Sent("BlackMarketRegisterRequest") == want && Sent("") == want, $"register, {how}: {string.Join("; ", asked)}");
            Check(want == 0 || asked.Any(a => a.StartsWith("sent BlackMarketRegisterRequest", StringComparison.Ordinal) && a.Contains("250") && a.Contains('7')), "the sale has its price and pieces");
            market.Answer();
            await Seconds(0.3);
            while (MessageBoxQueue.Current() != null) { hud.ClickMessageBox(0); await Seconds(0.3); }

            // one of the own listings back
            int own = market.Own.Count;
            boxes = 0; asked.Clear();
            await Twice(PlaceOf(new[] { "row:0", "m_cancelSell" }).Value);
            Check(boxes == 1, $"a double press on take back asks {boxes} times");
            await Answer(how);
            Check(Sent("BlackMarketCancelRequest") == want && Sent("") == want, $"take back, {how}: {string.Join("; ", asked)}");
            market.Answer();
            await Seconds(0.3);
            Check(market.Own.Count == own - want && !Window.Waiting, $"take back, {how}: {market.Own.Count} of {own} are left");
            while (MessageBoxQueue.Current() != null) { hud.ClickMessageBox(0); await Seconds(0.3); }
            byHand = false;
            GD.Print($"   questions, {how}: done");
        }
    }

    async Task TypeText(string text) { foreach (char ch in text) await KeyPress((Key)char.ToUpperInvariant(ch), ch); await Seconds(0.1); }

    // ---- the option, and a window that is closed and opened in one frame

    async Task Switch()
    {
        foreach (int page in new[] { 0, 1 })
        {
            Open(20, 4);
            await Seconds(0.5);
            Window.Enter(MarketField.MinLevel, "7");
            Window.PickSearch();
            Window.PickTab(page == 1);
            await Seconds(0.5);
            Settings.OriginalInventory = true;
            Call("ShowNativeParts");       // what the option's row does
            await Seconds(1);
            Check(Market is { IsClosed: false, Native: null } && Movie?.Host.Entity != null, "the option brings the original window at once");
            // the original always opens on its first page
            if (page == 1) Check(hud.ClickBlackMarket("m_buttonBar", "tab:1"), "the original window has its tab");
            await Seconds(0.5);
            await Shot($"switched-classic-{page}");
            Settings.OriginalInventory = false;
            Call("ShowNativeParts");
            await Seconds(1);
            Check(Market.Native != null && Window.Page == page, $"and back, on page {page}");
            Check(Window.Text(MarketField.MinLevel) == "7", $"with what was filled in: {Window.Text(MarketField.MinLevel)}");
            Check(page == 0 || Window.RowCount > 0, $"page {page} has its rows again");
            await Shot($"switched-back-{page}");
        }
    }

    /// <summary>An open window that nobody touches draws nothing.</summary>
    async Task Life()
    {
        Open(20, 4);
        Window.PickSearch();
        Move(new Vector2(3, 3));
        await Seconds(1);
        int drawn = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Window.Dirty) drawn++; }
        Check(drawn == 0, $"{drawn} of 60 frames draw though nothing changes");
    }

    async Task SameFrame()
    {
        for (int i = 0; i < 3; i++)
        {
            Market.Close();
            await Seconds(0.6);
            Call("OpenBlackMarket");
            Market.CloseAtOnce();
            Call("OpenBlackMarket");
            await Seconds(0.8);
            Check(Market is { IsClosed: false, Native: not null } && Movie?.Host.Entity != null, "closed and opened in one frame, the window is there");
            Window.PickSearch();
            await Seconds(0.4);
            Check(Window.RowCount == BlackMarketWindowState.PageRows, $"and finds goods: {Window.RowCount} rows");
        }
        await Shot("reopened");
    }

    // ---- what it costs

    async Task Cost()
    {
        Open(60, 9);
        await Seconds(0.8);
        foreach (string which in new[] { "second", "third", "fourth" })
        {
            Market.Close();
            await Seconds(0.8);
            var watch = Stopwatch.StartNew();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            Call("OpenBlackMarket");
            GD.Print($"   cost {which}: {watch.Elapsed.TotalMilliseconds:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
            await Seconds(0.8);
        }
    }
}
