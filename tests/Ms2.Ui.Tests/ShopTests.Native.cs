using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;
using System.Reflection;

namespace Ms2.Ui.Tests;

/// <summary>The window drawn by the client beside the movie: the same rows give the same lists.</summary>
public partial class ShopTests
{
    [Test]
    [GameData]
    public void NativeProducts_StandInTheMoviesOrder()
    {
        Packs();
        var random = new Random(7);
        foreach (int type in new[] { 0, 1, 2 })
        {
            var (h, c) = Load(NewModel(), shopType: type);
            var list = (AsDisplayObject)h.Get(c.Dialog, "m_list");
            for (int round = 0; round < 60; round++)
            {
                var rows = new List<ShopRow>();
                for (int i = 0, n = random.Next(2, round % 2 == 0 ? 13 : 40); i < n; i++)
                {
                    uint serial = (uint)(100 + random.Next(1000) * 20 + i);
                    rows.Add(new ShopRow(0, (int)serial, 20000000,
                    [
                        ("slot", "icon"), ("serialID", serial), ("itemID", 20000000u), ("label", "R" + serial), ("level", (uint)random.Next(6)), ("bgFrame", "normal"),
                        ("displayOrder", random.Next(3) == 0 ? random.Next(1, 4) : 9999), ("soldOut", 0), ("saleTag", random.Next(3) == 0 ? random.Next(1, 5) : 0),
                        ("meratItem", random.Next(5) == 0), ("premiumSlotBG", random.Next(5) == 0), ("salePrice", 5), ("salePriceText", "5"),
                    ]));
                }
                bool shuffled = round % 10 == 9;
                List(h, c, rows.ConvertAll(r => h.Obj(r.Members.ToArray())), shuffled);
                var win = new ShopWindow();
                win.SetForm((ShopForm)type);
                ((IShopWindow)win).SetProducts(rows, shuffled);
                Assert.That(win.Rows.Take(12).Select(r => "R" + r.Serial), Is.EqualTo(TextsAt(list, 60).Where(t => t.StartsWith('R'))), $"form {type} round {round}: " + string.Join(" ", rows.Select(r => $"R{r.Serial}(m{r["meratItem"]},p{r["premiumSlotBG"]},t{r["saleTag"]},o{r["displayOrder"]},l{r["level"]})")));
            }
        }
    }

    [Test]
    [GameData]
    public void NativeCategories_StandInTheMoviesOrder()
    {
        Packs();
        var random = new Random(11);
        foreach (int type in new[] { 0, 1, 2 })
        {
            var (h, c) = Load(NewModel(), shopType: type);
            var list = (AsDisplayObject)h.Get(c.Dialog, "m_categoryList");
            for (int round = 0; round < 40; round++)
            {
                var rows = new List<ShopCategoryRow> { new("R0", 0, 0) };
                for (int i = 1, n = random.Next(2, 14); i < n; i++) rows.Add(new("R" + i, random.Next(3) == 0 ? 0 : 1, random.Next(6)));
                h.Invoke(c.ShopView, "buildCategoryList", h.ToAs(rows.Select((r, i) => (object)h.Obj(("symbol", ""), ("priority", r.Priority), ("name", r.Name),
                    ("alwaysOpen", false), ("depth", r.Depth), ("tabindex", (uint)i), ("space", 1))).ToList()), 1);
                for (int i = 0; i < 3; i++) h.Player.Tick();
                var win = new ShopWindow();
                win.SetForm((ShopForm)type);
                ((IShopWindow)win).SetCategories(rows);
                Assert.That(win.Lines.Select(l => l.Name), Is.EqualTo(TextsAt(list, 1)), $"form {type} round {round}: " + string.Join(" ", rows));
            }
        }
    }

    static (UiHost, ShopController, ShopWindow) LoadNative(int shopType, ShopProduct[] products)
    {
        var (h, c, n) = LoadNativeHost(shopType, products);
        return (h, c, n.Window);
    }

    static (UiHost, ShopController, ShopWindowHost) LoadNativeHost(int shopType, ShopProduct[] products)
    {
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var n = new ShopWindowHost(c);
        n.Player.StageW = 1280; n.Player.StageH = 720;
        n.Window.Clock = () => (long)n.Player.Clock();
        n.Player.Translate = k => k.TrimStart('$');
        var h = new UiHost(n.Player, c, NewModel());
        var header = Header(); header.ShopType = shopType; header.ProductCount = (ushort)products.Length;
        c.ReadShopInfo(header);
        Assert.That(h.Load(), Is.True);
        c.ReadProducts(products);
        for (int i = 0; i < 5; i++) { n.Player.Tick(); c.Process(); }
        Assert.That(n.Player.RT.Errors, Is.Empty);
        return (h, c, n);
    }

    /// <summary>The movie lists <paramref name="rows"/>, passed as the controller passes its own.</summary>
    static void List(UiHost h, ShopController c, object rows, bool shuffled = false)
    {
        MethodInfo provider = null;
        for (var t = typeof(ShopController); t != null && provider == null; t = t.BaseType)
            provider = t.GetMethod("DataProvider", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        h.Invoke(c.ShopView, "buildShopList", provider.Invoke(provider.IsStatic ? null : c, [rows]), shuffled);
        h.Player.Tick();
    }

    // sixteen items twice; the first sixteen with a premium ground, ribbons, a sold-out one and a discount among them
    static readonly int[] Sixteen = [11400003, 11400012, 11400014, 11500006, 11600002, 11700027, 15100002, 15100005, 15300005, 11500399, 11300009, 15500003, 11300001, 13000003, 11400021, 15000001];
    static ShopProduct[] ThirtyTwo() => Enumerable.Range(0, 32).Select(i => new ShopProduct
    {
        Serial = i + 1, ItemId = Sixteen[i % 16], Rarity = (byte)(1 + i % 4), Price = 10 + i, OriginalPrice = i == 3 ? 40 : 10 + i, Count = 1, Categories = "CL",
        PremiumSlot = i == 5, SaleTag = i is >= 6 and < 16 ? i - 5 : 0, Label = i is >= 3 and < 9 ? i - 3 : 0,
        Limit = i == 2 ? 3 : 0, Bought = i == 2 ? 3 : 0,
    }).ToArray();

    [Test]
    [GameData]
    public void NativeProducts_OfTheControllerStandAsInTheMovie([Values(0, 1, 3)] int type)
    {
        Packs();
        var (h, c) = Load(NewModel(), shopType: type, products: ThirtyTwo());
        var (_, _, win) = LoadNative(type, ThirtyTwo());
        var names = win.Rows.Select(r => Plain((string)r["label"])).ToHashSet();
        var shown = TextsAt((AsDisplayObject)h.Get(c.Dialog, "m_list"), 60).Where(names.Contains).ToList();
        Assert.That(shown, Has.Count.EqualTo(ShopLayout.Cells));
        Assert.That(Enumerable.Range(0, ShopLayout.Cells).Select(i => Plain((string)win.Shown(i)["label"])), Is.EqualTo(shown));
    }
    static string Plain(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", "");

    [Test]
    [GameData]
    public void NativeCells_ShowTheMoviesItemCount()
    {
        Packs();
        var (h, c) = Load(NewModel());
        var list = (AsDisplayObject)h.Get(c.Dialog, "m_list");
        foreach (object n in new object[] { "", "0", "1", "3", "120", 0, 1, 3, 120 })
        {
            (string, object)[] row = [("slot", "icon"), ("serialID", 5u), ("itemID", 20000000u), ("itemCount", n), ("label", "R"), ("level", 1u), ("bgFrame", "normal"), ("displayOrder", 1), ("soldOut", 0), ("saleTag", 0), ("salePrice", 5), ("salePriceText", "P")];
            List(h, c, new List<object> { h.Obj(row) });
            var look = new BagSlotLook();
            look.Read(row.ToList());
            Assert.That(look.Over.Concat(look.Under).Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t)), Is.EqualTo(TextsAt(list, 1).Where(t => t is not ("R" or "P"))), $"{n.GetType().Name} '{n}'");
        }
    }

    /// <summary>The same places of the window, clicked in both, ask the controller for the same things.</summary>
    [Test]
    [GameData]
    public void NativeClicks_AskTheControllerAsTheMovieDoes([Values(0, 1, 2, 3, 4)] int type, [Values(1, 2, 3)] int times)
    {
        Packs();
        var l = ShopLayout.Of((ShopForm)type);
        var cell = l.CellAt(5);
        var places = new (string What, double X, double Y, int Button, bool Shift)[]
        {
            ("a cell", cell.X + 20, cell.Y + 100, 0, false),
            ("a cell with shift", cell.X + 20, cell.Y + 100, 0, true),
            ("a price button", cell.X + 70, cell.Y + 165, 0, false),
            ("the second category", l.CategoryAt(1).X + 40, l.CategoryAt(1).Y + 15, 0, false),
            ("the first category", l.CategoryAt(0).X + 40, l.CategoryAt(0).Y + 15, 0, false),
            ("the check box", l.Usable.Right - 12, l.Usable.Y + 14, 0, false),
            ("the check box again", l.Usable.Right - 12, l.Usable.Y + 14, 0, false),
            ("the search button", l.SearchGo.X + 10, l.SearchGo.Y + 10, 0, false),
            ("the second tab", l.TabAt(1).X + 40, l.TabAt(1).Y + 22, 0, false),
            ("the first tab", l.TabAt(0).X + 40, l.TabAt(0).Y + 22, 0, false),
            ("a cell with the right button", cell.X + 20, cell.Y + 100, 1, false),
            ("a price button with the right button", cell.X + 70, cell.Y + 165, 1, false),
            ("a cell with the right button and shift", cell.X + 20, cell.Y + 100, 1, true),
            ("a cell with the middle button", cell.X + 20, cell.Y + 100, 2, false),
            ("a category with the right button", l.CategoryAt(1).X + 40, l.CategoryAt(1).Y + 15, 1, false),
            ("the check box with the right button", l.Usable.Right - 12, l.Usable.Y + 14, 1, false),
            ("the close button with the right button", l.Close.X + 12, l.Close.Y + 12, 1, false),
            ("the close button", l.Close.X + 12, l.Close.Y + 12, 0, false),
        };
        List<string> Told(UiHost h, ShopController c)
        {
            var o = new List<string>();
            var p = h.Player;
            var ext = p.External;
            p.External = (id, args) =>
            {
                if (id == c.Movie && !(args.Length > 0 && $"{args[0]}" is "OnEndClose")) o.Add("  " + string.Join(",", args.Select(a => a is AsObject r ? "serial " + h.Get(r, "serialID") : a)));
                return ext(id, args);
            };
            foreach (var at in places)
            {
                o.Add(at.What);
                var (x, y) = ((AsDisplayObject)c.Dialog).LocalToGlobal(at.X, at.Y);
                p.ShiftKeyDown = at.Shift;
                p.MouseMove(x, y); p.Tick();
                for (int i = 0; i < (at.What == "the close button" ? 1 : times); i++)
                {
                    p.MouseButton(true, at.Button); p.Tick();
                    o.Add("  the button goes up");
                    p.MouseButton(false, at.Button); p.Tick();
                }
                p.ShiftKeyDown = false;
                c.Process();
                for (int i = 0; i < 20; i++) p.Tick();   // no double click with the next press
            }
            return o;
        }
        var (h, c) = Load(NewModel(), shopType: type, products: ThirtyTwo());
        var (nh, nc, _) = LoadNative(type, ThirtyTwo());
        var (movie, native) = (Told(h, c), Told(nh, nc));
        if (type == 4 && movie[^1].EndsWith("MouseUp")) movie.RemoveAt(movie.Count - 1);   // the closing capsule shop lets go of a figure nobody holds
        TestContext.WriteLine(string.Join("\n", movie) + "\n---- native\n" + string.Join("\n", native));
        Assert.That(native, Is.EqualTo(movie).IgnoreCase);   // the controller takes the names in either case
    }

    /// <summary>The same products pressed in both windows send the same packets and ask the same questions: one that costs little and one
    /// that costs much, a stack, one with a limit that is used up, two the player cannot pay, a double click, a press while the
    /// server's answer is awaited, what was sold before, and the restock.</summary>
    [Test]
    [GameData]
    public void NativePurchases_SendWhatTheMovieSends([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var products = new ShopProduct[]
        {
            new() { Serial = 11, ItemId = 11400003, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL" },
            new() { Serial = 12, ItemId = 11400012, Rarity = 1, Price = 5000, OriginalPrice = 9000, Count = 1, Categories = "CL" },
            StackableProduct() with { Serial = 13, Categories = "CL" },
            new() { Serial = 14, ItemId = 11400014, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL", Limit = 2, Bought = 2 },
            new() { Serial = 15, ItemId = 11500006, Rarity = 1, Price = 90_000_000, OriginalPrice = 90_000_000, Count = 1, Categories = "CL" },
            new() { Serial = 16, ItemId = 11600002, Rarity = 1, Currency = 1, CurrencyItemId = 30000001, IconTag = "honor", Price = 3, OriginalPrice = 3, Count = 1, Categories = "CL" },
            new() { Serial = 17, ItemId = 11700027, Rarity = 1, Currency = 3, Price = 30, OriginalPrice = 30, Count = 1, Categories = "CL" },
            StackableProduct() with { Serial = 18, Categories = "CL", Limit = 3, Bought = 1 },
        };
        var l = ShopLayout.Of((ShopForm)type);
        List<string> Told(UiHost h, ShopController c)
        {
            var o = new List<string>();
            (c.Model.Player.Mesos, c.Model.Player.StarPointEvent) = (1_000_000, true);
            c.Model.Tables.ShopBuyConfirmPrice = 1500;
            c.Send = x => o.Add("  sent " + x);
            c.ShowBox = b => o.Add($"  box {b.Type} '{b.Extra}' {b.Msg}");
            c.CloseBox = () => o.Add("  box closed");
            var p = h.Player;
            c.Request += (name, args) => o.Add($"  request {name} {string.Join(",", args ?? [])}");
            if (type == 2)
            {
                c.ReadMeratStart(2);
                c.ReadMeratItems([
                    new() { DisplayOrder = 0, Product = new() { Id = 7001, Type = 2, ItemId = 11400003, Grade = 1, ItemCount = 1, Currency = 0, Price = 500, SalePrice = 500 } },
                    new() { DisplayOrder = 1, Product = new() { Id = 7002, Type = 2, ItemId = 11400012, Grade = 1, ItemCount = 1, Currency = 1, Price = 90, SalePrice = 80, SaleTag = 1 } }]);
                c.RefreshPremium();
            }
            void Press(string what, double x, double y, int times = 1, int button = 0)
            {
                for (int i = 0; i < 20; i++) p.Tick();   // no double click with the last press
                o.Add(what);
                var (gx, gy) = ((AsDisplayObject)c.Dialog).LocalToGlobal(x, y);
                p.MouseMove(gx, gy); p.Tick();
                for (int i = 0; i < times; i++) { p.MouseButton(true, button); p.Tick(); p.MouseButton(false, button); p.Tick(); }
                c.Process();
                o.Add("  enabled " + c.ShopEnabled);
            }
            void Answer() => c.ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 100, 1, false));
            ShopBox BuyAt(int i) => l.CellAt(i) with { X = l.CellAt(i).X + l.Buy.X, Y = l.CellAt(i).Y + l.Buy.Y };
            for (int i = 0; i < 8; i++)
            {
                Press($"price {i}", BuyAt(i).X + 70, BuyAt(i).Y + 19); Answer();
                Press($"right button {i}", l.CellAt(i).X + 20, l.CellAt(i).Y + 100, button: 1); Answer();
            }
            Press("a double click", BuyAt(0).X + 70, BuyAt(0).Y + 19, 2);
            Press("a double click on a question", BuyAt(1).X + 70, BuyAt(1).Y + 19, 2);
            Press("another before the answer", BuyAt(1).X + 70, BuyAt(1).Y + 19);
            Press("the right button before the answer", BuyAt(1).X + 70, BuyAt(1).Y + 19, button: 1);
            Press("a tab before the answer", l.TabAt(1).X + 40, l.TabAt(1).Y + 22);
            Answer();
            c.ReadRepurchaseAdd([products[0] with { Serial = 501 }, products[1] with { Serial = 502 }]);
            Press("the other tab", l.TabAt(1).X + 40, l.TabAt(1).Y + 22);
            Press("back", BuyAt(1).X + 70, BuyAt(1).Y + 19, 2);
            Answer();
            c.ReadRepurchaseRemoval(502);
            Press("back again", BuyAt(1).X + 70, BuyAt(1).Y + 19);
            Press("the first tab", l.TabAt(0).X + 40, l.TabAt(0).Y + 22);
            if (l.Reset.Width > 0) Press("restock", l.Reset.X + 60, l.Reset.Y + 20, 2);
            return o;
        }
        var (h, c) = Load(NewModel(), shopType: type, products: products);
        var (nh, nc, _) = LoadNative(type, products);
        var (movie, native) = (Told(h, c), Told(nh, nc));
        TestContext.WriteLine(string.Join("\n", movie) + "\n---- native\n" + string.Join("\n", native));
        Assert.That(movie.Count(s => s.StartsWith("  sent")), Is.AtLeast(type is 2 or 4 ? 1 : 3), "the places are right");
        Assert.That(native, Is.EqualTo(movie));
    }

    /// <summary>The search field takes what the movie's takes.</summary>
    [Test]
    [GameData]
    public void NativeSearch_TakesAsMuchTextAsTheMovies([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        static AsTextField Input(object o) => o is AsTextField { type: "input" } f ? f : o is AsContainer k ? k.Children.ToArray().Select(Input).FirstOrDefault(x => x != null) : null;
        var (_, c) = Load(NewModel(), shopType: type);
        var (_, _, n) = LoadNativeHost(type, Products());
        var movie = Input(c.Dialog);
        Assert.That((n.Search.maxChars, n.Search.multiline, n.Search.restrict), Is.EqualTo((movie.maxChars, movie.multiline, movie.restrict)));
    }

    /// <summary>The tooltips stand where the movie's stand: the same place in the window and size asked for with the mouse on the same part.</summary>
    [Test]
    [GameData]
    public void NativeTooltips_AskForTheMoviesPlaces([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var l = ShopLayout.Of((ShopForm)type);
        List<(string Part, double X, double Y, double Width, double Height)> Told(UiHost h, ShopController c)
        {
            var told = new List<(string, double, double, double, double)>();
            string part = "";
            var ext = h.Player.External;
            h.Player.External = (id, args) =>
            {
                if (id == "Tooltip" && "createTooltip".Equals(args[0]) && args[^1] is AsObject at)
                {
                    double N(string k) => Convert.ToDouble(at.GetDynamic(k));
                    var (left, top) = ((AsDisplayObject)c.Dialog).LocalToGlobal(0, 0);
                    told.Add((part, N("x") - left, N("y") - top, N("width"), N("height")));
                }
                return ext(id, args);
            };
            void On(string name, double x, double y)
            {
                part = name;
                foreach (var (px, py) in new[] { (5.0, 300.0), (x, y) })
                {
                    var (sx, sy) = ((AsDisplayObject)c.Dialog).LocalToGlobal(px, py);
                    h.Player.MouseMove(sx, sy);
                    h.Player.Tick();
                }
            }
            void Mid(string name, ShopBox b) => On(name, b.X + b.Width / 2, b.Y + b.Height / 2);
            for (int i = 0; i < 60; i++) h.Player.Tick();   // the window has come to its place
            Mid("tab 0", l.TabAt(0));
            Mid("tab 1", l.TabAt(1));
            On("check box", l.Usable.Right - 14, l.Usable.Y + 16);
            On("search", l.Search.X + 60, l.Search.Y + 15);
            Mid("cell", l.CellAt(1));
            Mid("restock", l.Reset);
            Mid("coins", l.Coins);
            Mid("unequip all", l.UnequipAll);
            Mid("my equip", l.MyEquip);
            return told;
        }
        var (h, c) = Load(NewModel(), shopType: type);
        var movie = Told(h, c);
        var (nh, nc, _) = LoadNative(type, Products());
        var native = Told(nh, nc);
        TestContext.WriteLine(string.Join("\n", movie) + "\n---- native\n" + string.Join("\n", native));
        foreach (var m in movie)
        {
            var n = native.SingleOrDefault(t => t.Part == m.Part);
            // the right edge: the check box grows to the left with its text, which has no words here
            Assert.That(new[] { n.X + n.Width, n.Y, n.Height }, Is.EqualTo(new[] { m.X + m.Width, m.Y, m.Height }).Within(0.6), m.Part);
        }
        Assert.That(movie.Select(t => t.Part), Is.SupersetOf(new[] { "tab 0", "tab 1", "search" }));
    }

    /// <summary>A window opens over the resting mouse and closes again (the item preview after a click): the product under the mouse
    /// lights up and its tooltip comes back, though the mouse did not move.</summary>
    [Test]
    [GameData]
    public void NativeHover_ComesBackWhenAWindowOverTheMouseCloses()
    {
        Packs();
        var (h, c, win) = LoadNative(0, ThirtyTwo());
        var p = h.Player;
        int tips = 0;
        var ext = p.External;
        p.External = (id, args) => { if (id == "Tooltip" && "createTooltip".Equals(args[0])) tips++; return ext(id, args); };
        var cell = ShopLayout.Of(ShopForm.Plain).CellAt(2);
        var (x, y) = ((AsDisplayObject)c.Dialog).LocalToGlobal(cell.X + 20, cell.Y + 100);
        p.MouseMove(x, y); p.Tick();
        var on = win.Hover;
        Assert.That((on.Part, tips), Is.EqualTo((ShopPart.Cell, 1)));
        p.MouseRetest(true); p.Tick();
        Assert.That(win.Hover, Is.EqualTo(ShopHit.None));
        p.MouseRetest(false); p.Tick();
        Assert.That((win.Hover, tips), Is.EqualTo((on, 2)));
    }

    /// <summary>An item let go on the shop goes the way of the bag's own sale, with its checks and questions; a shop that waits for
    /// an answer, and one that is closing, take nothing.</summary>
    [Test]
    [GameData]
    public void NativeShop_SellsWhatIsDroppedOnItOnlyWhileItAnswers([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var (h, c, n) = LoadNativeHost(type, ThirtyTwo());
        var (_, _, from) = LoadNativeHost(0, []);
        var item = Item.Create(c.Model.Tables.Items, 11400003, 1);
        var asked = new List<string>();
        int sold = 0;
        c.FindInventorySlotItem = key => { asked.Add(key); return key == "InventoryDialog.3" ? item : null; };
        c.SellInventoryItem = i => { Assert.That(i, Is.SameAs(item)); sold++; };
        c.Request += (name, _) => Assert.That(name, Is.EqualTo("sell"), "sold without the bag's questions");
        var stage = new UiStage();
        stage.Add(h, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        n.Join(stage);
        var (left, top) = ((AsDisplayObject)c.Dialog).LocalToGlobal(0, 0);
        void Drop(string binding, double x, double y)
        {
            n.Player.MouseMove(left + x, top + y);
            var sprite = (AsSprite)from.Player.RT.GetClass("flash.display.Sprite").Construct();
            stage.StartNativeDrag(from.Player, sprite, binding);
            stage.EndNativeDrag(from.Player, sprite);
        }
        var l = n.Window.Layout;
        var cell = l.CellAt(1);
        Drop("InventoryDialog.3", cell.X + 20, cell.Y + 60);
        Assert.That((sold, asked.Count), Is.EqualTo((1, 1)));
        Drop("SkillDialog.3", cell.X + 20, cell.Y + 60);
        Assert.That((sold, asked.Count), Is.EqualTo((1, 2)), "a slot that holds no item of the bag");
        Drop("InventoryDialog.3", l.Panel.Right + 400, cell.Y);
        Assert.That(asked, Has.Count.EqualTo(2), "beside the shop");
        ((IShopWindow)n.Window).SetEnabled(false);
        Drop("InventoryDialog.3", cell.X + 20, cell.Y + 60);
        Assert.That(asked, Has.Count.EqualTo(2), "the shop waits for an answer");
        ((IShopWindow)n.Window).SetEnabled(true);
        c.RequestClose();
        Assert.That(n.Running, "it still fades");
        Drop("InventoryDialog.3", cell.X + 20, cell.Y + 60);
        Assert.That(asked, Has.Count.EqualTo(2), "the shop is closing");
    }

    /// <summary>The answer to a purchase marks the bought product, though its box stood open while another category was picked.</summary>
    [Test]
    [GameData]
    public void NativeProducts_TheBoughtOneIsMarkedAfterTheListChanged()
    {
        Packs();
        var products = ThirtyTwo();
        foreach (var p in products) (p.Price, p.OriginalPrice, p.Limit, p.Bought, p.Categories) = (5_000_000, 5_000_000, 1, 0, p.Serial % 2 == 0 ? "CL" : "RH");
        var (h, c, win) = LoadNative(0, products);
        c.Model.Player.Mesos = 100_000_000;
        int serial = win.Rows[4].Serial, boxes = 0;
        c.ShowBox = _ => boxes++;
        win.Buy(4);
        Assert.That(boxes, Is.EqualTo(1), "the price is asked first");
        var before = new List<int>();
        for (int line = 1; line < win.Lines.Count && before.IndexOf(serial) is -1 or 4; line++)
        {
            win.PickCategory(win.Lines[line].Row);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
            before = win.Rows.Select(r => r.Serial).ToList();
        }
        Assert.That(before, Does.Contain(serial));
        Assert.That(before.IndexOf(serial), Is.Not.EqualTo(4), "it stands elsewhere now; the categories: " + string.Join(", ", win.Lines.Select(x => x.Name)) + "; the list: " + string.Join(",", before));
        c.ReadProductUpdate(new ShopProductUpdate(serial, 1));
        Assert.That(win.Rows.Select(r => r.Serial), Is.EqualTo(before));
        Assert.That(win.Rows.Where(win.IsSoldOut).Select(r => r.Serial), Is.EqualTo(new[] { serial }));
    }

    /// <summary>The shown texts, row by row; <paramref name="row"/>: how far apart the rows are.</summary>
    static List<string> TextsAt(AsDisplayObject list, double row)
    {
        var l = new List<(double Y, double X, string T)>();
        void Walk(AsDisplayObject d)
        {
            if (d is AsTextField t && !string.IsNullOrEmpty(t.Text)) { var (x, y) = t.LocalToGlobal(0, 0); l.Add((Math.Round(y / row), x, t.Text)); }
            if (d is AsContainer k) foreach (var ch in k.Children) if (ch.visible) Walk(ch);
        }
        Walk(list);
        l.Sort();
        return l.ConvertAll(t => t.T);
    }

    /// <summary>Another window is put beside the shop, and the shop is kept on the stage, by its size.</summary>
    [Test]
    [GameData]
    public void NativeWindow_IsAsLargeAsTheMovieForTheOtherWindows([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var (h, c) = Load(NewModel(), shopType: type, products: Products());
        var (nh, nc, _) = LoadNative(type, Products());
        var (movie, native) = (c.DialogBounds(), nc.DialogBounds());   // the place from the top is the opening's
        Assert.That((native.Width, native.Height, native.X), Is.EqualTo((movie.Width, movie.Height, movie.X)));
    }

    /// <summary>The preview button stands where the movie shows it, and the movie shows no recipe button.</summary>
    [Test]
    [GameData]
    public void NativeCellButton_StandsWhereTheMovieShowsIt([Values(0, 1, 2, 3, 4)] int type, [Values(0, 2)] int kind)
    {
        Packs();
        var (h, c) = Load(NewModel(), shopType: type, newTab: kind == 2);
        if (kind == 2) h.Set(h.Get(c.ShopView, "m_tab"), "selectedIndex", 2);   // the new items have a cell of their own
        var list = (AsDisplayObject)h.Get(c.Dialog, "m_list");
        var (_, _, w) = LoadNative(type, Products());
        foreach (var (recipe, preview) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            (string, object)[] row = [("slot", "icon"), ("serialID", 5u), ("itemID", 20000000u), ("itemCount", 1), ("label", "R"), ("level", 1u), ("bgFrame", "normal"), ("displayOrder", 1), ("soldOut", 0), ("saleTag", 0), ("salePrice", 5), ("salePriceText", "P"), ("productType", kind), ("showRecipe", recipe), ("showPreview", preview)];
            List(h, c, new List<object> { h.Obj(row) });
            var shown = new List<(string, double, double)>();
            void Walk(AsDisplayObject d)
            {
                if (!d.visible) return;
                if (d.InstanceName is "m_recipe" or "m_preview") shown.Add((d.InstanceName, d.x, d.y));
                if (d is AsContainer k) foreach (var x in k.Children.ToArray()) Walk(x);
            }
            Walk(list);
            var button = w.Layout.CellButton(kind == 2);
            bool has = w.HasPreview(new ShopRow(kind, 5, 20000000, [("showPreview", preview)]));
            Assert.That(shown, Is.EqualTo(has ? new[] { ("m_preview", button.X, button.Y) } : []), $"recipe {recipe}, preview {preview}");
        }
    }

    // the window's objects stay in this frame: the test keeps only the controller and weak references
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (ShopController C, WeakReference Window, WeakReference Player, WeakReference Runtime) ClosedNative(int shopType)
    {
        var (h, c, n) = LoadNativeHost(shopType, ThirtyTwo());
        n.Reset();
        h.Unload();
        h.Release();
        n.Release();
        return (c, new WeakReference(n.Window), new WeakReference(n.Player), new WeakReference(n.Player.RT));
    }

    [Test, GameData]
    public void AClosedNativeShopsControllerKeepsNoWindow([Values(0, 1, 2, 3, 4)] int type)
    {
        Packs();
        var (c, window, player, runtime) = ClosedNative(type);
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.Multiple(() =>
        {
            Assert.That(window.IsAlive, Is.False, "the window");
            Assert.That(player.IsAlive, Is.False, "its player");
            Assert.That(runtime.IsAlive, Is.False, "and its runtime");
            // what the game still tells a closed shop's controller
            Assert.That(() => c.RefreshPremium(), Throws.Nothing);
            Assert.That(() => c.UpdateGachaCoin(), Throws.Nothing);
            Assert.That(() => c.ReadRepurchaseStart(0), Throws.Nothing);
            Assert.That(() => c.ReadRepurchaseRemoval(1), Throws.Nothing);
            Assert.That(() => c.ReadProducts(Products()), Throws.Nothing);
            Assert.That(() => c.GameEventChanged(1, "NpcShopTalk", 0), Throws.Nothing);
            Assert.That(() => c.RequestClose(), Throws.Nothing);
            Assert.That(() => c.Process(), Throws.Nothing);
        });
    }
}
