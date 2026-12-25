using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_market.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR, --part looks|filters|sell|life|questions,
/// the last also with one answer alone, as in questions:yes;
/// the density and the safe edges come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the black market of a HudScene without a session in its
/// layout for a phone, over the market of <see cref="MarketFixture"/>, taken through its states with real presses. Each picture is measured
/// (<see cref="PhoneMeasure"/>) and what goes to the server is counted. looks: the goods and each kind of listing; filters: every list and number of the search and the name; sell: the bag, the
/// own listings and the mesos; questions: buying, selling and
/// taking back with yes, no, the back gesture and Enter, pressed twice, refused and answered late; life: at rest, in the original window
/// and back, closed and opened in one frame, and what opening costs. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneMarketCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        var size = new Vector2I(3120, 1440);
        if (args.SkipWhile(a => a != "--size").Skip(1).FirstOrDefault()?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(args.SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneMarketDriver { Name = "PhoneMarketDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneMarketDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new(), asked = new();
    string shotDir, part = "looks";
    int shot;
    bool byHand;      // the market answers only when it is told to
    HudScene hud;
    UiModel model;
    MarketFixture market;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone market FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Put(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("blackMarketMovie");
    BlackMarketDialogController Market => Field<BlackMarketDialogController>("blackMarket");
    PhoneMarketCanvas Canvas => Movie?.View?.Native as PhoneMarketCanvas;
    PhoneMarketWindow Win => Canvas?.Window;

    public override void _Process(double delta) { if (!byHand) market?.Answer(); }

    // ---- presses

    void Button(Vector2 at, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });

    async Task Move(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One });
        await Frames(2);
    }

    async Task TapAt(Vector2 pixel, int times = 1)
    {
        var at = GetWindow().GetFinalTransform().AffineInverse() * pixel;
        await Move(at);
        for (int i = 0; i < times; i++) { Button(at, true); await Frames(2); Button(at, false); await Frames(2); }
    }

    /// <summary>Presses a part of the window where it stands on the screen.</summary>
    async Task Tap(PhoneArea area, string name, int times = 1)
    {
        if (Win == null) { Check(false, "no window to press " + name); return; }
        Win.Settle();
        var p = area.Find(name);
        if (p == null) { Check(false, name + " is not there"); return; }
        bool still = area.Parts.Contains(p);
        if (!still) { area.List.Show(p); Win.Mark(area); await Frames(2); }
        var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        await TapAt(new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f), times);
        await Frames(2);
    }

    Task Choose(int row) => Tap(Win.Goods, "listing " + Win.State.IdAt(row));

    async Task Press(Key key, char ch = '\0')
    {
        foreach (bool down in new[] { true, false }) { Input.ParseInputEvent(new InputEventKey { Pressed = down, Keycode = key, PhysicalKeycode = key, Unicode = down ? ch : 0 }); await Frames(2); }
    }

    async Task Back() { GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest); await Frames(4); }

    /// <summary>Types a number into the window that asks for it, and takes it.</summary>
    async Task Number(string digits)
    {
        foreach (char d in digits) await Tap(Win.Popup, d.ToString());
        await Tap(Win.Popup, "yes");
    }

    /// <summary>Goes to the category of an item of the bag and taps its slot.</summary>
    async Task LayOut(long uid)
    {
        for (int tab = 0; tab < Win.Bag.Tabs.Count; tab++)
        {
            if (Win.Bag.Tab != tab) { await Tap(Win.Kinds, "category " + tab); await Seconds(0.2); }
            for (int i = 0; i < Win.Bag.Slots; i++)
                if (Win.Bag.Controller.ShownUidAt(i) == uid) { await Tap(Win.Goods, "slot " + i); await Seconds(0.3); Check(Win.State.Sale?.Uid == uid, $"item {uid} is laid out"); return; }
        }
        Check(false, $"item {uid} is not in the bag");
    }

    async Task Look(string name)
    {
        if (Win == null) { Check(false, name + ": no window"); return; }
        await Move(GetWindow().GetFinalTransform().AffineInverse() * new Vector2(Wanted.X / 2f, Wanted.Y - 1));       // the hand is drawn below the screen
        await Seconds(0.15);
        for (int i = 0; i < 300 && Win.Counting && Win.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = Canvas.Set;
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image);
        GD.Print($"phone market {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            switch (args[i])
            {
                case "--shot-dir": shotDir = args[i + 1]; break;
                case "--part": part = args[i + 1]; break;
            }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone market: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(4);       // the field's name is drawn over the title at first
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        model = Field<UiModel>("hudModel");
        GetViewport().Disable3D = true;
        var (original, touch) = (Settings.OriginalInventory, Settings.TouchWindows);
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            Put("touchSize", Vector2.Zero);      // the options are read again
            PhoneUi.Prepare(Field<UiAssets>("assets"), GetWindow());
            for (int i = 0; i < 6000 && PhoneUi.Working; i++) await Frames(1);
            Check(!PhoneUi.Working, "a worker is still preparing the phone windows");
            await Seconds(2);
            FillBag();
            switch (part)
            {
                case "looks": await Looks(); break;
                case "filters": await Filters(); break;
                case "sell": await Selling(); break;
                case "questions": await Questions("yes", "no", "back", "Enter"); break;
                case "questions:yes" or "questions:no" or "questions:back" or "questions:Enter": await Questions(part["questions:".Length..]); break;
                case "life": await Life(); break;
                default: Check(false, "no part " + part); break;
            }
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    long gear, pile;        // two things in the bag that the market takes

    /// <summary>The offline bag's own things are bound: a weapon and a pile that can be sold are put beside them.</summary>
    void FillBag()
    {
        Call("OfflineInventory");
        var items = model.Tables.Items;
        long Take(long uid, int from, int to, int count)
        {
            for (int id = from; id < to; id++)
            {
                if (items.Get(id) is not { } d || d.SlotMax < count || (count == 1 && d.SlotMax > 1)) continue;
                var e = new EquipItem { Id = id, Uid = uid, InventorySlot = 5, Amount = count, Rarity = Math.Max(1, d.Rank) };
                e.Transfer.Rule = Ms2.Ui.Items.ItemTradeRules.RuleOf(d, e.Rarity);
                e.Transfer.Count = Ms2.Ui.Items.ItemTradeRules.NewTradeCount(d);
                if (InventoryController.ToItem(e, items) is not { } item || !Ms2.Ui.Items.ItemTradeRules.CanRegisterToBlackMarket(item, items.Get, MarketFixture.Now, out _)) continue;
                Field<ItemBook>("offlineBook").Apply(new ItemMessage.Add(e));
                GD.Print($"   item {id} x{count} is put into the bag");
                return uid;
            }
            Check(false, $"no item from {from} on can be sold");
            return 0;
        }
        gear = Take(2001, 15000001, 15009999, 1);
        pile = Take(2002, 30000001, 30009999, 90);
    }

    async Task Open(int listings, int own)
    {
        Market?.CloseAtOnce();
        market = new MarketFixture(model.Tables.Items, listings, own) { Told = asked.Add };
        market.Book.Notice += (t, _, _) => asked.Add($"notice \"{t}\"");
        model.Player.Mesos = 5_000_000_000;
        Call("UseOfflineMarket", market.Book, market.Mesos);
        market.MesoLists(9, 3);
        await model.Tables.PrefetchItems(market.Listings.Concat(market.Own).Select(p => p.ItemId).Distinct().ToArray());
        Reopen();
        await Seconds(0.5);
        Check(Win != null, "the phone's window opens");
    }

    void Reopen()
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        ulong t = Time.GetTicksUsec();
        Call("OpenBlackMarket");
        GD.Print($"   opened in {(Time.GetTicksUsec() - t) / 1000.0:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
    }

    int Sent(string what) => asked.Count(a => a.StartsWith("sent " + what, StringComparison.Ordinal));
    string LastSent() => asked.LastOrDefault(a => a.StartsWith("sent ", StringComparison.Ordinal)) ?? "nothing";

    // ---- what it looks like

    async Task Looks()
    {
        await Open(20, 4);
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        await Look("start");
        asked.Clear();
        await Tap(Win.Details, "search", 2);
        await Seconds(0.4);
        Check(Sent("BlackMarketSearchRequest") + Sent("search(") is 1 or 2 && Win.State.RowCount > 0, $"the search finds goods: {LastSent()}");
        await Look("found");
        foreach (var s in Canvas.Set.Art.Late.Where(n => n.Contains('#'))) Check(false, "loaded late: " + s);

        // each kind of listing: gear, a pile, one that is sold out, a dear one, one that has run out
        foreach (var (row, name) in new[] { (0, "gear"), (2, "pile"), (3, "sold-out"), (4, "dear"), (6, "over") })
        {
            asked.Clear();
            await Choose(row);
            Check(Sent("") == 0 && Win.ChosenRow == row, name + ": a tap on a listing only chooses it");
            await Look("listing-" + name);
        }
        await Tap(Win.Details, "main"); Check(MessageBoxQueue.Current() == null && Win.PopupName == null, "one that has run out is not bought"); await Look("why");
        await Seconds(3.2);
        if (Win.Details.Find("more") != null) { await Tap(Win.Details, "more"); await Look("more"); await Back(); Check(Win.PopupName == null && Win.ChosenRow == 6, "the back gesture closes the menu alone"); }
        await Back();
        Check(Win is { ChosenRow: -1 } && !Market.IsClosed, "and then goes from the listing to the filters");
        var scroll = Win.Goods.List.Scroll;
        if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.Goods); await Look("found-end"); scroll.Jump(0); Win.Mark(Win.Goods); }

    }

    async Task Found()
    {
        await Open(20, 4);
        await Tap(Win.Details, "search");
        await Seconds(0.4);
    }

    async Task Filters()
    {
        await Found();
        await Tap(Win.Details, "pick Kind"); await Look("kinds");
        await Tap(Win.Popup, "choice 1"); await Look("kind-chosen");
        if (Win.Details.Find("pick LowKind") != null) { await Tap(Win.Details, "pick LowKind"); await Look("low-kinds"); await Back(); }
        await Tap(Win.Details, "pick Job"); await Look("jobs"); await Back();
        for (var l = MarketList.Kind; l <= MarketList.Option0; l++)
            for (int i = 0; i < Win.State.RowsOf(l); i++)
                Check(Win.State.LabelOf(l, i) is { Length: > 0 } label && !label.All(char.IsDigit) && Win.Translate(label).Length > 0, $"{l} {i} has a name: \"{Win.State.LabelOf(l, i)}\"");
        await Tap(Win.Details, "pick Rank"); await Look("qualities"); await Tap(Win.Popup, "choice 2");
        await Tap(Win.Details, "number MinLevel"); await Look("number");
        await Number("20");
        Check(Win.State.Text(MarketField.MinLevel) == "20", $"the least level is \"{Win.State.Text(MarketField.MinLevel)}\"");
        await Tap(Win.Details, "further"); await Look("further");
        await Tap(Win.Details, "pick Option0"); await Look("stats"); await Tap(Win.Popup, "choice 2");
        await Tap(Win.Details, "number Least0"); await Look("stat-number"); await Back();
        var more = Win.Details.List.Scroll;
        if (more.Max > 0) { more.Jump(more.Max); Win.Mark(Win.Details); await Look("further-end"); }
        await Tap(Win.Details, "search");
        await Seconds(0.3);
        Check(LastSent().Contains("level 20-") && LastSent().Contains("option 1"), "the search has what was filled in: " + LastSent());
        await Tap(Win.Details, "reset"); await Look("reset");
        Check(Win.State.PickedIn(MarketList.Option0) == 0 && Win.State.Text(MarketField.MinLevel) == "20", "the further conditions are taken back, the others stay");
        await Tap(Win.Details, "further");
        foreach (string column in new[] { "level", "price" }) await Tap(Win.Goods, "sort " + column);
        Check(LastSent().StartsWith("sent search(", StringComparison.Ordinal), "sorting asks the server: " + LastSent());
        await Look("sorted");

        // the name of an item, typed
        var box = Win.SearchBox;
        await TapAt(new Vector2(box.X + box.W / 2f, box.Y + box.H / 2f));
        Check(Win.State.Focused == MarketField.Name, "a tap on the search field writes into it");
        string typed = PhoneMarkup.Text(Win.State.GoodsAt(0)?.Name ?? "a")[..1];
        await Press(Key.Q, typed[0]);
        await Seconds(0.3);
        await Look("names");
        await Back();
        await Seconds(0.3);
        Check(Win is { PopupName: null } && Market is { IsClosed: false, CloseRuns: false } && Win.State.Focused == MarketField.None, "the back gesture leaves the names and the field first");
        await TapAt(new Vector2(box.X + box.W / 2f, box.Y + box.H / 2f));
        await Press(Key.Backspace);
        await Press(Key.Q, typed[0]);
        await Seconds(0.3);
        if (Win.PopupName == "found")
        {
            string name = Win.State.LabelOf(MarketList.Names, 0);
            await Tap(Win.Popup, "found 0");
            await Seconds(1.5);
            Check(LastSent().Contains(name), $"the tapped name \"{name}\" is searched for: {LastSent()}");
            await Look("name-found");
        }
        else Check(false, $"no names for \"{typed}\"");
    }

    async Task Selling()
    {
        await Found();
        await Tap(Win.Pages, "items sell");
        await Seconds(0.3);
        Check(Win.Selling && Win.Bag is { Slots: > 0 }, "the bag is shown to sell from");
        await Look("sell");
        await LayOut(gear); await Look("sell-gear");
        Check(Win.State.Sale != null, "a tap in the bag lays the item out");
        await LayOut(pile); await Look("sell-bag-tab");
        await Tap(Win.Details, "price each"); await Look("price-number");
        await Number("99999999999");
        Check(Win.State.PriceEach == Win.State.MostEach, $"no more than the highest price: {Win.State.PriceEach} of {Win.State.MostEach}");
        await Tap(Win.Details, "price each"); await Number("1250");
        Check(Win.State.PriceEach == 1250, $"the price is {Win.State.PriceEach}");
        await Tap(Win.Details, "most"); await Look("sell-pile");
        Check(Win.State.Pieces == Win.State.Sale?.Count && Win.State.Total == 1250L * Win.State.Pieces, $"all pieces: {Win.State.Pieces}, together {Win.State.Total}");
        await Tap(Win.Details, "clear"); await Look("sell-cleared");
        Check(Win.State.Sale == null, "the item is put back");
        await Tap(Win.Goods, "tab own"); await Seconds(0.3); await Look("own");
        await Choose(0); await Look("own-listing");

        if (Win.State.Setup.Mesos)
        {
            await Tap(Win.Pages, "mesos search"); await Seconds(0.3); await Look("mesos-start");
            asked.Clear();
            await Tap(Win.Details, "search");
            Check(Sent("") == 1, "the mesos are searched for once: " + string.Join("; ", asked));
            market.MesoLists(9, 3); await Seconds(0.3); await Look("mesos");
            await Choose(0); await Look("mesos-listing");
            await Back();
            if (Win.Details.Find("pick MesoFrom") != null) { await Tap(Win.Details, "pick MesoFrom"); await Look("mesos-from"); await Back(); }
            await Tap(Win.Pages, "mesos sell"); await Seconds(0.3); await Look("mesos-sell");
            await Tap(Win.Details, "number MesoPrice"); await Number("35"); await Look("mesos-price");
            await Choose(0); await Look("mesos-own");
        }
        await Tap(Win.Pages, "items search"); await Seconds(0.3);
        await Open(0, 0);
        await Tap(Win.Details, "search"); await Seconds(0.3); await Look("none-found");
        await Tap(Win.Pages, "items sell"); await Seconds(0.3);
        await Tap(Win.Goods, "tab own"); await Seconds(0.3); await Look("own-none");
        byHand = true;
        await Tap(Win.Pages, "items search"); await Seconds(0.3); await Tap(Win.Details, "search"); await Look("waiting");
        byHand = false;
    }

    // ---- what costs or gives something

    async Task Answer(string how)
    {
        for (int i = 0; i < 90 && MessageBoxQueue.Current() == null; i++) await Frames(1);
        if (MessageBoxQueue.Current() == null) { Check(false, $"no question to answer with {how}"); return; }
        await Seconds(0.8);      // a box takes no key right after it came
        switch (how)
        {
            case "yes":
                if (MessageBoxQueue.Current().Extra == "terms") { MessageBoxLayer.Instance?.Tick(0); await Seconds(0.2); }
                hud.ClickMessageBox(0); hud.ClickMessageBox(0);
                break;
            case "no": hud.ClickMessageBox(1); break;
            case "back": await Back(); break;
            default:
                if (MessageBoxQueue.Current().Extra == "terms")
                {
                    await Press(Key.Enter);
                    Check(MessageBoxQueue.Current()?.Extra == "terms", "the terms wait for their tick");
                    MessageBoxLayer.Instance?.Tick(0);
                    await Seconds(0.2);
                }
                await Press(Key.Enter); await Press(Key.Enter);
                break;
        }
        await Seconds(0.5);
    }

    async Task ShutBoxes() { for (int i = 0; i < 9 && MessageBoxQueue.Current() != null; i++) { hud.ClickMessageBox(0); await Seconds(0.3); } }

    async Task BoxShot(string name)
    {
        await Seconds(0.8);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    async Task Questions(params string[] answers)
    {
        foreach (string how in answers)
        {
            int want = how is "yes" or "Enter" ? 1 : 0;
            byHand = false;
            await Open(20, 4);
            MarketFixture.HoldClock(Market, () => Win?.State.Waiting == true);
            await Tap(Win.Details, "search");
            await Seconds(0.4);
            byHand = true;

            // a purchase of one thing
            asked.Clear();
            await Choose(0);
            await Tap(Win.Details, "main", 2);
            await BoxShot("buy-" + how);
            Check(Sent("") == 0, "nothing is bought before the answer");
            await Answer(how);
            Check(!Market.IsClosed, $"buy, {how}: the market stays open");
            Check(Sent("BlackMarketBuyRequest") == want && Sent("") == want, $"buy, {how}: {string.Join("; ", asked)}");
            Check(Win.State.Waiting == (want == 1), $"buy, {how}: the button waits only while an answer is out");
            if (want == 1)
            {
                await Tap(Win.Details, "main", 2);
                Check(Sent("BlackMarketBuyRequest") == 1 && MessageBoxQueue.Current() == null, "nothing else is bought while an answer is out");
                await Look("buy-waits-" + how);
                market.Refuse = 1;
                market.Answer();
                await Seconds(0.4);
                await ShutBoxes();
                Check(!Win.State.Waiting, "after a refusal the listing can be bought again");
                asked.Clear();
                await Seconds(3.2);
                await Choose(0); await Tap(Win.Details, "main"); await Answer("yes");
                Check(Sent("BlackMarketBuyRequest") == 1, "and is: " + LastSent());
                market.Answer();
                await Seconds(0.4);
            }
            await ShutBoxes();

            // of a pile the pieces are asked for first
            asked.Clear();
            await Choose(2);
            await Tap(Win.Details, "main", 2);
            await BoxShot("pile-" + how);
            Check(Sent("") == 0 && MessageBoxQueue.Current() != null, "a pile asks for its pieces");
            await Answer("yes");
            if (MessageBoxQueue.Current() != null) { await BoxShot("pile-price-" + how); await Answer(how); }
            Check(Sent("BlackMarketBuyRequest") == want && Sent("") == want, $"pile, {how}: {string.Join("; ", asked)}");
            market.Answer();
            await Seconds(0.4);
            await ShutBoxes();

            // a sale from the bag
            await Tap(Win.Pages, "items sell");
            await Seconds(0.3); market.Answer(); await Seconds(0.3);
            await LayOut(pile);
            market.Answer(); await Seconds(0.2);
            await Tap(Win.Details, "price each"); await Number("250");
            asked.Clear();
            await Tap(Win.Details, "main", 2);
            await BoxShot("sell-" + how);
            Check(Sent("") == 0, "nothing is offered before the answer");
            await Answer(how);
            for (int i = 0; want == 1 && i < 3 && MessageBoxQueue.Current() != null; i++) await Answer(how == "Enter" ? "Enter" : "yes");
            Check(Sent("BlackMarketRegisterRequest") == want && Sent("") == want, $"sell, {how}: {string.Join("; ", asked)}");
            Check(want == 0 || LastSent().Contains("250"), "the sale has its price: " + LastSent());
            // the server takes the item out of the bag before it answers
            var bag = Field<ItemBook>("offlineBook");
            var sold = bag.Get(pile);
            if (want == 1)
            {
                bag.Apply(new ItemMessage.Remove(pile));
                await Seconds(0.3);
                Check(Win?.State.Sale?.Uid == pile && Win.State.Waiting, $"the page stays while the item has left the bag and the answer is out: {Win?.State.Sale?.Uid} waits {Win?.State.Waiting}");
                await Look("sold-" + how);
            }
            market.Answer(sold);
            await Seconds(0.4);
            Check(Win != null && (want == 0) == (Win.State.Sale != null), $"sell, {how}: the counter is {(want == 1 ? "empty" : "as it was")}");
            if (want == 1) bag.Apply(new ItemMessage.Add(sold));
            await ShutBoxes();

            // one of the own listings back
            await Tap(Win.Goods, "tab own");
            await Seconds(0.3);
            int own = market.Own.Count;
            asked.Clear();
            await Choose(0);
            await Tap(Win.Details, "main", 2);
            await BoxShot("take-back-" + how);
            await Answer(how);
            Check(Sent("BlackMarketCancelRequest") == want && Sent("") == want, $"take back, {how}: {string.Join("; ", asked)}");
            market.Answer();
            await Seconds(0.4);
            Check(market.Own.Count == own - want && !Win.State.Waiting, $"take back, {how}: {market.Own.Count} of {own} are left");
            await ShutBoxes();
            // one of them sold: the server tells so, and the new list has to be asked for
            market.Own.RemoveAt(0);
            market.Book.OnBlackMarket(new BlackMarketMessage.Sold { Mode = 7 });
            market.Answer();
            await Seconds(0.4);
            Check(Win.State.Told(MarketText.OwnCount).Contains($"{market.Own.Count}/{BlackMarketBook.OwnProductLimit}"), $"sold: {market.Own.Count} are left, the page says {Win.State.Told(MarketText.OwnCount)}");
            GD.Print($"   questions, {how}: done");
        }
        byHand = false;
    }

    // ---- its life

    async Task Life()
    {
        await Open(60, 9);
        await Tap(Win.Details, "search");
        await Seconds(4);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");

        // the original window and back, with what was filled in
        await Tap(Win.Details, "number MinLevel"); await Number("7");
        var c = Market;
        Settings.OriginalInventory = true;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Market == c && Win == null && !c.IsClosed && Movie != null, "the original window is shown at once");
        Settings.OriginalInventory = false;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Market == c && Win?.State.Text(MarketField.MinLevel) == "7", "and the phone's again, with what was filled in");
        await Look("after-the-original");

        // from the page with the bag, which goes with the window
        await Tap(Win.Pages, "items sell"); await Seconds(0.5);
        Check(Win.Bag != null, "the bag is open");
        await Tap(Win.Pages, "items search"); await Seconds(0.3);
        Check(Win.Bag == null && Field<InventoryController>("inventory") is null or { IsClosed: true }, "and is gone with its page");
        await Tap(Win.Pages, "items sell"); await Seconds(0.5);
        await Tap(Win.Bar, "close"); await Seconds(0.8);
        Check(Movie == null && Field<InventoryController>("inventory") is null or { IsClosed: true }, "the close button closes both");

        foreach (string which in new[] { "second", "third", "fourth" }) { GD.Print("   the " + which + " time:"); Reopen(); await Seconds(0.8); if (which != "fourth") { Market.Close(); await Seconds(0.8); } }
        for (int i = 0; i < 3; i++)
        {
            Market.Close();
            await Seconds(0.6);
            Reopen();
            Market.CloseAtOnce();
            Reopen();
            await Seconds(0.8);
            Check(Market is { IsClosed: false, Native: not null } && Win != null, "closed and opened in one frame, the window is there");
            if (Win == null) return;
            await Tap(Win.Details, "search");
            await Seconds(0.4);
            Check(Win.State.RowCount > 0, "and finds goods");
        }
        await Look("reopened");
        await Back();
        await Seconds(0.8);
        Check(Movie == null, "the back gesture closes the market when nothing is open in it");
    }
}
