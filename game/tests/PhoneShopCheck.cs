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
using Ms2.Ui.Shop;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_shop.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR, --part walk|forms|trees|cost|cost-original; the density
/// and the safe edges come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the npc shop of a HudScene without a session in its layout for a phone,
/// taken through its states with real presses. Each picture is measured (<see cref="PhoneMeasure"/>), and what goes to the server is
/// counted. walk: buying, amounts, questions, buying back, the restock, selling, the switch to the original window; forms: each form of
/// the shop with many and with few goods; trees: every category list of the data, laid out; cost: the same shop opened six times, here or
/// (cost-original) in the original window, with the time and the bytes of each. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneShopCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        var size = new Vector2I(3120, 1440);
        foreach (var a in args.SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(args.SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneShopDriver { Name = "PhoneShopDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneShopDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new();
    readonly List<IOutPacket> sent = new();
    string shotDir, part = "walk";
    int shot;
    HudScene hud;
    UiModel model;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone shop FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Put(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("shopMovie");
    ShopController Shop => Field<ShopController>("shop");
    PhoneShopCanvas Canvas => Movie?.View?.Native as PhoneShopCanvas;
    PhoneShopWindow Win => Canvas?.Window;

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
        Win.Settle();
        var p = area.Find(name) ?? area.List?.Parts.FirstOrDefault(q => q.Name == name);
        if (p == null) { Check(false, name + " is not there"); return; }
        bool still = area.Parts.Contains(p);
        if (!still) { area.List.Show(p); Win.Mark(area); await Frames(2); }
        var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        await TapAt(new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f), times);
    }
    Task Choose(int serial) => Tap(Win.Goods, "goods 0 " + serial);

    async Task Look(string name)
    {
        await Move(GetWindow().GetFinalTransform().AffineInverse() * new Vector2(Wanted.X / 2f, Wanted.Y - 1));       // the hand is drawn below the screen
        await Seconds(0.15);
        for (int i = 0; i < 300 && Win.Counting && Win.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = Canvas.Set;
        if (Canvas is Node2D canvas && canvas.GetGlobalTransformWithCanvas() is var t
            && (t.Origin.Length() > 0.05f || Math.Abs(t.X.X - 1) > 0.0001f || Math.Abs(t.Y.Y - 1) > 0.0001f))
            Check(false, $"{name}: the window's corner lies at {t.Origin} of the screen, a unit is {t.X.X} by {t.Y.Y} pixels");
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image);
        GD.Print($"phone shop {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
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
        GD.Print("phone shop: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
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
            (model.Player.Level, model.Player.Mesos, model.Player.StarPointEvent) = (50, 1_234_567, true);
            FillBag();
            (model.Tables.ShopBuyConfirmPrice, model.Tables.ShopSellConfirmPrice) = (1500, 10_000);      // data without them asks before every purchase
            // as at the start of a session with these windows chosen
            ulong began = Time.GetTicksMsec();
            PhoneUi.Prepare(Field<UiAssets>("assets"), GetWindow());
            for (int i = 0; i < 6000 && PhoneUi.Working; i++) await Frames(1);
            Check(!PhoneUi.Working, "a worker is still preparing the phone windows");
            GD.Print($"phone shop: pictures and code were ready {Time.GetTicksMsec() - began} ms after their start");
            await Seconds(3);
            switch (part)
            {
                case "walk": await Walk(); break;
                case "forms": await Forms(); break;
                case "trees": await Trees(); break;
                case "cost" or "cost-original":
                    Settings.OriginalInventory = part == "cost-original";
                    Call("ShowNativeParts");
                    for (int i = 0; i < 6; i++) { await Open(0, Goods(0)); await Seconds(1); }
                    break;
                default: Check(false, "no part " + part); break;
            }
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    // ---- the goods

    static readonly int[] Things = { 11400003, 11400012, 11400014, 11500006, 11600002, 11700027, 15100002, 15100005, 15300005, 11500399, 11300009, 15500003, 11300001, 13000003, 11400021, 15000001 };
    static readonly string[] Shelves = { "CL", "CL", "CL", "PA", "GL", "SH", "BH", "BH", "BH", "PA", "CP", "BH", "CP", "RH", "CL", "RH" };

    /// <summary>Every currency, sale, limit and condition; 20 is a stack, 21 to 26 carry the conditions this player does not meet.</summary>
    ShopProduct[] Goods(int type)
    {
        var all = Things.Select((id, i) => new ShopProduct
        {
            Serial = i + 1, ItemId = id, Rarity = (byte)(1 + i % 6), Currency = (byte)(type == 4 ? 1 : i % 15), Price = (uint)(i == 0 ? 950 : 1234 * (i + 1)),
            OriginalPrice = (uint)((i == 0 ? 950 : 1234 * (i + 1)) * (i is 0 or 3 ? 2 : 1)), Count = 1, Categories = Shelves[i],
            CurrencyItemId = i % 15 == 1 || type == 4 ? 30000001 : 0, IconTag = i % 15 == 1 && type != 4 ? "honor" : "",
            Limit = i is 1 or 4 ? 5 : i == 2 ? 3 : 0, Bought = i == 2 ? 3 : 0, PremiumSlot = i == 5, SaleTag = (byte)(i >= 6 ? i - 5 : 0), Label = (byte)(i is >= 3 and < 12 ? i - 3 : 0),
        }).ToList();
        ShopProduct New(int serial, int id, uint price) => new() { Serial = serial, ItemId = id, Rarity = 1, Price = price, OriginalPrice = price, Count = 1, Bundle = 1, Categories = "CP" };
        all.Add(New(20, 20000028, 100));
        all.Add(New(21, 11400003, 500) with { GuildTrophy = 12000 });
        all.Add(New(22, 11400012, 500) with { Achieve = 23100001, AchieveGrade = 1 });
        all.Add(New(23, 11400014, 500) with { ChampionshipRank = 3, ChampionshipScore = 1500 });
        all.Add(New(24, 11500006, 500) with { GuildNpc = 2, GuildNpcLevel = 2 });
        all.Add(New(25, 11600002, 500) with { Alliance = 1, FameGrade = 3 });
        all.Add(New(26, 11700027, 90_000));
        all.Add(New(27, 11700027, 90_000_000));
        return all.ToArray();
    }

    void FillBag()
    {
        var table = model.Tables.Items;
        var book = new ItemBook { TabOf = id => InventoryTab(table, id), BaseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs) };
        var all = new[]
        {
            new EquipItem { Id = 11300001, Uid = 1001, InventorySlot = 0, Amount = 1, Rarity = 1 }, new EquipItem { Id = 11400012, Uid = 1002, InventorySlot = 1, Amount = 1, Rarity = 4 },
            new EquipItem { Id = 13000003, Uid = 1003, InventorySlot = 2, Amount = 1, Rarity = 2 }, new EquipItem { Id = 20000028, Uid = 1004, InventorySlot = 0, Amount = 37, Rarity = 1 },
        };
        foreach (var tab in all.GroupBy(i => InventoryTab(table, i.Id))) book.Apply(new ItemMessage.LoadTab((byte)tab.Key, tab.ToList()));
        Put("offlineBook", book);
        Put("offlineInventory", new InventoryView(book) { RequestMove = (_, _) => { }, RequestEquip = (_, _, _) => { }, RequestSort = (_, _) => { } });
    }
    static int InventoryTab(Ms2.Ui.Items.ItemDataTable table, int id) => id >= 20000000 ? 3 : 0;

    // ---- opening

    async Task Open(int type, ShopProduct[] goods, Func<ShopInfo, ShopInfo> head = null)
    {
        if (Shop is { IsClosed: false }) { Shop.Close(); await Seconds(0.6); }
        int gacha = model.Tables.GachaBoxes.ShopIds().FirstOrDefault();
        var info = new ShopInfo
        {
            NpcId = 11000004, ShopId = type == 4 ? gacha : 106, ShopType = type, ResetTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5400, ProductCount = (ushort)goods.Length, TabShopId = 5,
            ResetInterval = 86400, ResetEnable = type != 4, HideReset = type == 4, ResetPrice = 1000, Icon = type == 2 ? "starpoint" : "equip", HasNewTab = type != 4,
        };
        if (head != null) info = head(info);
        await model.Tables.PrefetchItems(goods.Select(g => g.ItemId).ToArray());     // as with a server: the goods reach the shop once their items are read
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var (jit, methods) = (System.Runtime.JitInfo.GetCompilationTime(true), System.Runtime.JitInfo.GetCompiledMethodCount(true));
        double ran = Ran();
        ulong t = Time.GetTicksUsec();
        Call("ShowShop", info, goods);
        double call = (Time.GetTicksUsec() - t) / 1000.0;
        ran = Ran() - ran;
        await Frames(1);
        GD.Print($"phone shop: open {type} with {goods.Length} goods: call {call:F2} ms ({ran:F2} on the processor), with its first frame {(Time.GetTicksUsec() - t) / 1000.0:F2} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB, " +
            $"{System.Runtime.JitInfo.GetCompiledMethodCount(true) - methods} methods compiled in {(System.Runtime.JitInfo.GetCompilationTime(true) - jit).TotalMilliseconds:F1} ms");
        Shop.Send = sent.Add;
        await Frames(2);
        if (!Settings.OriginalInventory) Check(Win != null, $"the phone's window opens for form {type}");
        await Seconds(0.5);
    }

    /// <summary>The milliseconds the main thread ran on a processor, 0 where the system does not say: on a busy machine a call takes longer than it costs.</summary>
    static double Ran()
    {
        string f = $"/proc/self/task/{System.Environment.ProcessId}/schedstat";
        return File.Exists(f) ? long.Parse(File.ReadAllText(f).Split(' ')[0]) / 1e6 : 0;
    }

    /// <summary>The client's pictures that the window had not asked for; those of items come as they are shown.</summary>
    IEnumerable<string> Late() => Canvas.Set.Art.Late.Where(n => n.Contains('#'));

    string Took()
    {
        string s = string.Join(" ", sent.Select(p => p switch
        {
            ShopBuyRequest b => $"buy {b.Serial}x{b.Quantity}", ShopSellRequest o => $"sell {o.ItemUid}x{o.Count}", ShopRepurchaseRequest r => $"back {r.Serial}",
            ShopResetListRequest r => $"restock {r.ResetPrice}", _ => p.GetType().Name,
        }));
        sent.Clear();
        return s;
    }
    void Sends(string want, string what) { string have = Took(); Check(have == want, $"{what}: sent \"{have}\", not \"{want}\""); }
    async Task Answer() { Shop.ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 100, 1, false)); await Frames(3); }
    async Task Back() { GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest); await Frames(4); }

    async Task Escape()
    {
        foreach (bool down in new[] { true, false }) { Input.ParseInputEvent(new InputEventKey { Pressed = down, Keycode = Key.Escape, PhysicalKeycode = Key.Escape }); await Frames(2); }
    }

    // ---- the parts

    async Task Walk()
    {
        await Open(0, Goods(0));
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        foreach (var name in Late()) Check(false, "loaded late: " + name);
        Check(Field<object>("shopArt") == null, "the desktop's pictures are made only for its own window");
        await Look("open");
        await Tap(Win.Goods, "goods slot 0"); await Look("product");
        Sends("", "a tap on a product");
        await Choose(1); await Look("sale-price");
        await Tap(Win.Details, "main", 3);
        Sends("buy 1x1", "three taps on the button");
        await Look("waiting");
        await Answer();
        foreach (var (serial, name) in new[] { (3, "sold-out"), (21, "guild"), (22, "trophy"), (23, "championship"), (24, "guild-npc"), (25, "fame"), (27, "too-dear"), (2, "paid-with-an-item"), (4, "another-currency") })
        {
            await Choose(serial); await Look(name);
            await Tap(Win.Details, "main");
            Check(Win.PopupName == null, name + ": no question");
            Sends("", name);
        }
        await Look("why");
        await Seconds(3.2);
        await Choose(26);
        await Tap(Win.Details, "main"); await Look("question");
        await Back();
        Check(Win is { PopupName: null } && !Shop.IsClosed, "the back gesture closes the question alone");
        await Tap(Win.Details, "main"); await Tap(Win.Popup, "no"); Sends("", "no");
        await Seconds(0.5);
        await Tap(Win.Details, "main"); await Tap(Win.Popup, "yes", 1); Sends("buy 26x1", "yes");
        await Answer();
        await Choose(20); await Tap(Win.Details, "one more"); await Look("amount");
        await Tap(Win.Details, "amount"); await Look("number");
        await Back();
        await Tap(Win.Details, "most"); await Look("most");
        await Tap(Win.Details, "main"); await Look("question-amount");
        await Back(); Sends("", "back");
        await Tap(Win.Bar, "money 0"); await Look("money");
        await Back();
        if (Win.Details.Find("more") != null) { await Tap(Win.Details, "more"); await Look("more"); await Back(); }
        var scroll = Win.Goods.List.Scroll;
        if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.Goods); await Look("goods-end"); scroll.Jump(0); Win.Mark(Win.Goods); }
        await Tap(Win.Goods, "time"); await Look("time");
        await Seconds(3.2);
        await Tap(Win.Goods, "usable"); await Look("usable");
        Check(Win.Shop.UsableOnly, "only what the player can use");
        await Seconds(0.4);       // the second of two quick taps does nothing
        await Tap(Win.Goods, "usable");
        Check(!Win.Shop.UsableOnly, "and all of it again");
        await Tap(Win.Kinds, "category 1"); await Look("category");
        await Tap(Win.Kinds, "category 0");
        await Tap(Win.Goods, "restock"); await Look("restock");
        await Back(); Sends("", "back from the restock");
        await Tap(Win.Goods, "restock"); await Tap(Win.Popup, "yes"); Sends("restock 1000", "the restock");
        await Answer();

        // what was sold, and the new things
        await Tap(Win.Goods, "tab 1"); await Look("back-empty");
        Shop.ReadRepurchaseStart(2);
        Shop.ReadRepurchaseAdd(new[] { Goods(0)[0] with { Serial = 501, Currency = 0, Limit = 0 }, Goods(0)[1] with { Serial = 502, Currency = 0, Limit = 0 } });
        await Frames(4);
        await Choose(501); await Look("back-tab");
        await Tap(Win.Details, "main", 2); Sends("back 501", "buying back");
        await Answer();
        Shop.ReadNewStart(new ShopNewStart(11000004, 106, 5, 3));
        Shop.ReadNewProducts(Goods(0).Take(3).Select((p, i) => new ShopNewProduct { ItemId = p.ItemId, Rarity = (byte)p.Rarity, Categories = p.Categories, ProductKind = (byte)i }).ToArray());
        await Frames(4);
        if (Win.Goods.Find("tab 2") != null) { await Tap(Win.Goods, "tab 2"); await Look("new-tab"); Took(); await Answer(); } else Check(false, "no tab for the new things");

        // the bag inside it
        await Tap(Win.Goods, "tab sell");
        await Seconds(0.3);
        Check(Win.Selling && Win.Bag is { Slots: > 0 } && Field<InventoryController>("inventory") is { IsClosed: false }, "the bag is shown to sell from");
        await Look("sell");
        await Tap(Win.Goods, "slot 0"); await Look("sell-item");
        await Tap(Win.Details, "main", 2); Sends("sell 1001x1", "selling");
        await Look("sell-waits");
        await Tap(Win.Goods, "slot 1");
        await Tap(Win.Details, "main"); await Look("sell-question");
        await Back(); Sends("", "back from the sale");
        Check(Win.Selling, "the bag is still shown");
        int etc = Enumerable.Range(0, Win.Bag.Tabs.Count).FirstOrDefault(i => Win.Bag.Tabs[i].Tab == 3);
        await Tap(Win.Kinds, "category " + etc); await Tap(Win.Goods, "slot 0"); await Look("sell-stack");
        Check(etc > 0 && Win.Bag.Tab == etc && Win.Kinds.Find("category " + etc)?.Look == PhoneLook.CellOn, "the category picked is the yellow one");
        await Tap(Win.Kinds, "category 0");
        Check(Win.Bag.Tab == 0 && Win.Kinds.Find("category 0")?.Look == PhoneLook.CellOn, "back at the first category");

        await Drawn();
        await Switch();
    }

    /// <summary>The search with the field's own keyboard, the original window and back with the shop open, and a shop closed and opened in one frame.</summary>
    async Task Switch()
    {
        await Tap(Win.Goods, "tab 0");
        await Seconds(0.3);
        Check(Win.Bag == null && Field<InventoryController>("inventory") is null or { IsClosed: true }, "the bag is gone with its tab");
        var box = Win.SearchBox;
        await TapAt(new Vector2(box.X + box.W / 2f, box.Y + box.H / 2f));
        Check(Win.Shop.SearchFocused, "a tap on the search field writes into it");
        foreach (char ch in "zzz") { Input.ParseInputEvent(new InputEventKey { Pressed = true, Unicode = ch, Keycode = Key.Z }); await Frames(1); Input.ParseInputEvent(new InputEventKey { Pressed = false, Keycode = Key.Z }); await Frames(1); }
        await Look("search");
        await Escape();
        Check(!Win.Shop.SearchFocused && !Shop.IsClosed, "the Escape key leaves the field alone");
        await Frames(3);
        Check(Win.Shop.Rows.Count == 0, $"the list is for the text \"{Win.Shop.SearchText}\": {Win.Shop.Rows.Count} goods");
        await Look("none-found");
        await Tap(Win.Bar, "clear search"); await Frames(3);
        Check(Win.Shop.Rows.Count > 0, "an empty search shows all goods");

        await Choose(2);
        var c = Shop;
        Settings.OriginalInventory = true;
        Call("ShowNativeParts"); Call("ReplaceShopView");
        await Seconds(1);
        Check(Shop == c && Win == null && !c.IsClosed && Movie != null, "the original window is shown at once");
        Settings.OriginalInventory = false;
        Call("ShowNativeParts"); Call("ReplaceShopView");
        await Seconds(0.5);
        Check(Shop == c && Win is { } w && w.Shop.Rows.Count > 0, "and the phone's again");
        await Look("after-the-original");
        await Choose(1);
        await Tap(Win.Details, "main"); Sends("buy 1x1", "it still buys");
        await Answer();
        // the close button, and a shop that is opened in the frame of the other's end
        await Tap(Win.Bar, "close");
        await Seconds(0.8);
        Check(Movie == null, "the close button closes it");
        await Open(0, Goods(0), i => i with { OpenInventory = true });
        Check(Field<Ms2.Ui.Hud.TokenPocketController>("tokenPocket") is null or { IsClosed: true }, "a shop that asks for the token pocket does not leave one under the page");
        Shop.CloseAtOnce();
        Call("ShowShop", new ShopInfo { NpcId = 11000004, ShopId = 106, ProductCount = 4, TabShopId = 5, Icon = "equip" }, Goods(0).Take(4).ToArray());
        Shop.Send = sent.Add;
        await Seconds(0.8);
        Check(Win is { } again && again.Shop.Rows.Count == 4 && Shop.Native == again.Shop, "a shop opened in the frame of another's end lives");
        if (Win == null) return;
        await Look("reopened");
        await Choose(1);
        await Tap(Win.Details, "main"); Sends("buy 1x1", "and it buys");
        await Answer();
        // a trade starts while the bag is shown to sell from: the trade opens a bag of its own, so the shop's ends before that
        await Tap(Win.Goods, "tab sell");
        await Seconds(0.3);
        Check(Win.Selling && Field<InventoryController>("inventory") is { IsClosed: false }, "the bag is shown before the trade");
        Call("CloseForTrade", ShopController.UiId);
        Check(Field<InventoryController>("inventory") is null or { IsClosed: true }, "a starting trade ends the shop's bag with the shop");
        await Seconds(0.8);
    }

    async Task Forms()
    {
        foreach (int type in new[] { 1, 2, 3, 4 })
            foreach (bool many in new[] { true, false })
            {
                await Open(type, many ? Goods(type) : Goods(type).Take(3).ToArray(), i => many ? i : i with { SellOnly = true, ResetEnable = false, HasNewTab = false });
                if (Win == null) continue;
                if (type == 2 && many)
                {
                    Shop.ReadMeratStart(3);
                    Shop.ReadMeratItems(Enumerable.Range(0, 3).Select(i => new ShopMeratItem
                    {
                        DisplayOrder = i,
                        Product = new PremiumProduct { Id = 100 + i, ItemId = 11400003 + (i == 2 ? 9 : 0), Grade = 3, ItemCount = 1, Currency = i, Price = 300 * (i + 1), SalePrice = i == 1 ? 200 : 0, SaleTag = i, Type = 0 },
                    }).ToArray());
                    await Frames(4);
                }
                if (type == 4) await Seconds(1.5);       // the character is built
                string name = $"form{type}-{(many ? "many" : "few")}";
                await Look(name);
                await Tap(Win.Goods, "goods slot 0"); await Look(name + "-chosen");
                foreach (var s in Late()) Check(false, $"{name}: loaded late: {s}");
                if (type == 2 && many && Win.Shop.Rows.FirstOrDefault(r => r.Kind == 1) is { } merat)
                {
                    await Tap(Win.Goods, $"goods 1 {merat.Serial}"); await Look("merets");
                    Took();
                    await Tap(Win.Details, "main");
                    await Seconds(0.5);
                    Sends("", "merets are asked for in a bill first");
                }
                if (type == 4 && Win.Details.Find("try on") != null) { await Tap(Win.Details, "try on"); await Seconds(1); await Look(name + "-tried-on"); }
            }
    }

    /// <summary>The category list of every shop of the data: its names whole, no key among them.</summary>
    async Task Trees()
    {
        int n = 0;
        var table = ShopCategoryTable.Of(Field<UiAssets>("assets").Packs);
        var ids = table.ShopIds().OrderBy(i => i).ToList();
        foreach (int id in ids)
        {
            var shelves = new SortedSet<string>(StringComparer.Ordinal);
            void Shelve(IEnumerable<ShopTab> tabs) { foreach (var t in tabs) { shelves.UnionWith(t.Category.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); Shelve(t.SubTabs); } }
            Shelve(table.GetTabs(id));
            await Open(0, shelves.Select((c, i) => Goods(0)[i % Things.Length] with { Serial = i + 1, Categories = c }).ToArray(), i => i with { TabShopId = id });
            Win.Settle();
            if (Win.Shop.Lines.Count == 0) { Check(false, $"shop {id} has no category"); continue; }
            foreach (var p in Win.Kinds.List.Parts)
                foreach (var t in p.Texts) if (t.Text.Contains("$s_") || t.Text.EndsWith("...", StringComparison.Ordinal)) Check(false, $"shop {id}: \"{t.Text}\"");
            if (++n % 8 == 1 || Win.Shop.Lines.Count > 12) await Look($"tree{id}");
        }
        GD.Print($"phone shop: {ids.Count} category lists");
    }

    /// <summary>An open window that nobody touches marks nothing to be drawn.</summary>
    async Task Drawn()
    {
        await Seconds(8.5);     // longer than a sale waits for its answer: the button comes back once
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
    }
}
