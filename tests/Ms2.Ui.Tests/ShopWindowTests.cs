using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The shop window without a movie (<see cref="ShopWindow"/>): where its parts are, what the mouse does to them, and what is drawn again.</summary>
[TestFixture]
public partial class ShopWindowTests
{
    sealed class Shop
    {
        public readonly ShopWindow W = new();
        public IShopWindow I => W;
        public readonly List<string> Sent = new();
        public long Now = 1000;
        public ShopLayout L => W.Layout;

        public Shop(int products = 20, ShopForm form = ShopForm.Plain, bool restock = true)
        {
            W.Clock = () => Now;
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args.Select(a => a switch { ShopRow r => "serial " + r.Serial, ShopWorn w => "worn " + w.Slot, _ => a })) + ")");
            W.WindowDrag = () => Sent.Add("bar down");
            W.WindowDrop = () => Sent.Add("bar up");
            W.CloseAsked = () => Sent.Add("close");
            W.GuideAsked = () => Sent.Add("guide");
            W.SearchFocus = on => Sent.Add("focus " + on);
            W.SetForm(form);
            I.Start(new ShopStart(form, "Shop", "", "", false, [new(0, "Items", "a"), new(1, "Buy Back", "b"), new(2, "New", "c")], "", 0));
            W.UsableWidth = 160;
            if (restock) I.SetReset(new ShopResetLine(true, "", true, "10", ""));
            I.SetCategories([new("All", 0, 0), new("Weapon", 1, 2), new("Armor", 1, 1)]);
            Fill(products);
            Drawn();
            Sent.Clear();
        }

        public static ShopRow Row(int serial, params (string, object)[] more) => new(0, serial, (uint)(20000000 + serial),
            [("slot", "icon"), ("iconPath", "a.png"), ("itemID", 20000000u + (uint)serial), ("serialID", serial), ("label", "R" + serial), .. more]);
        public void Fill(int n) => I.SetProducts(Enumerable.Range(1, n).Select(i => Row(i)).ToArray(), true);
        public (ShopDirty Parts, int[] Cells) Drawn()
        {
            var parts = W.TakeDirty();
            uint bits = W.TakeCells();
            W.TakeLit();
            return (parts, Enumerable.Range(0, ShopLayout.Cells).Where(i => (bits & 1u << i) != 0).ToArray());
        }
        public static (double X, double Y) Mid(ShopBox b) => (b.X + b.Width / 2, b.Y + b.Height / 2);
        public (double X, double Y) Buy(int shown) { var c = L.CellAt(shown); return (c.X + L.Buy.X + 20, c.Y + L.Buy.Y + 10); }
        public void Click((double X, double Y) at, bool shift = false) { W.MouseDown(at.X, at.Y); W.MouseUp(at.X, at.Y, shift); }
        public void RightClick((double X, double Y) at) { W.RightDown(at.X, at.Y); W.RightUp(at.X, at.Y); }
        public string[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
        public ShopPart At((double X, double Y) p) => W.HitTest(p.X, p.Y).Part;
    }

    static readonly ShopForm[] Forms = Enum.GetValues<ShopForm>();

    // a long text brings the check box over the last tab: the movie has it in front of the tabs in the wooden and star shops, behind them in the plain one
    [TestCase(ShopForm.Plain, false)]
    [TestCase(ShopForm.Wander, true)]
    [TestCase(ShopForm.Star, true)]
    [TestCase(ShopForm.Pssb, true)]
    public void ALongCheckBoxAndTheLastTab(ShopForm form, bool box)
    {
        var s = new Shop(form: form);
        var tab = s.L.TabAt(2);
        s.W.UsableWidth = s.L.Usable.Right - tab.X - tab.Width / 2;
        Assert.That(s.At((tab.X + tab.Width - 5, s.L.Usable.Y + 15)), Is.EqualTo(box ? ShopPart.Usable : ShopPart.Tab));
    }

    [TestCaseSource(nameof(Forms))]
    public void EveryPartIsFoundAtItsPlace(ShopForm form)
    {
        var s = new Shop(form: form);
        var l = s.L;
        Assert.That(s.At(Shop.Mid(l.Close)), Is.EqualTo(ShopPart.Close));
        Assert.That(s.At(Shop.Mid(l.TabAt(1))), Is.EqualTo(ShopPart.Tab));
        Assert.That(s.At(Shop.Mid(s.W.UsableBox)), Is.EqualTo(ShopPart.Usable));
        Assert.That(s.At(Shop.Mid(l.Search)), Is.EqualTo(ShopPart.Search));
        Assert.That(s.At(Shop.Mid(l.SearchGo)), Is.EqualTo(ShopPart.SearchGo));
        Assert.That(s.At(Shop.Mid(l.CategoryAt(2))), Is.EqualTo(ShopPart.Category));
        for (int i = 0; i < ShopLayout.Cells; i++)
        {
            Assert.That(s.W.HitTest(l.CellAt(i).X + 10, l.CellAt(i).Y + 100), Is.EqualTo(new ShopHit(ShopPart.Cell, i)));
            Assert.That(s.W.HitTest(s.Buy(i).X, s.Buy(i).Y), Is.EqualTo(new ShopHit(ShopPart.Buy, i)));
        }
        Assert.That(s.At((l.Scroll.X + 10, l.Scroll.Y + 5)), Is.EqualTo(ShopPart.ScrollUp));
        Assert.That(s.At((-300, -300)), Is.EqualTo(ShopPart.None));
        Assert.That(s.W.ResetButtonShown, Is.EqualTo(l.Reset.Width > 0));
        if (s.W.ResetButtonShown) Assert.That(s.At(Shop.Mid(l.Reset)), Is.EqualTo(ShopPart.Reset));
    }

    [Test]
    public void ClicksAskForTheProductUnderTheMouse()
    {
        var s = new Shop();
        s.Click(s.Buy(2));
        s.Click((s.L.CellAt(3).X + 10, s.L.CellAt(3).Y + 100));
        s.Click((s.L.CellAt(3).X + 10, s.L.CellAt(3).Y + 100), shift: true);
        s.RightClick((s.L.CellAt(4).X + 10, s.L.CellAt(4).Y + 100));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onBuyItem(serial 3,2)", "onUsePreview(serial 4)", "onUseLink(serial 4)", "onBuyItem(serial 5,4)" }));
        var (x, y) = Shop.Mid(s.L.CellAt(0));
        s.W.Wheel(x, y, -1);
        s.Click(s.Buy(0));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onBuyItem(serial 5,4)" }), "a row further down");
    }

    /// <summary>The wooden cells' frames stand out over the gaps between them; the original has no place between two of them where a press is lost.</summary>
    [TestCase(ShopForm.Wander), TestCase(ShopForm.Pssb), TestCase(ShopForm.Gacha)]
    public void TheFrameOfAWoodenCellTakesThePress(ShopForm form)
    {
        var s = new Shop(form: form);
        var (a, b, below) = (s.L.CellAt(0), s.L.CellAt(1), s.L.CellAt(ShopLayout.Columns));
        Assert.That(s.W.HitTest(a.X - 3, a.Y + 60).Index, Is.EqualTo(0), "left of the first");
        Assert.That(s.At((a.X - 3, a.Y + 60)), Is.EqualTo(s.At((a.X + 3, a.Y + 60))), "the frame is the cell's own");
        Assert.That(s.W.HitTest(b.X - 3, b.Y + 60).Index, Is.EqualTo(1), "between two columns");
        Assert.That(s.W.HitTest(below.X + 60, below.Y - 3).Index, Is.EqualTo(ShopLayout.Columns), "between two rows");
    }

    /// <summary>A tab's box begins above its picture, where the original's tab takes no press.</summary>
    [Test]
    public void ATabTakesThePressFromItsPictureOn([Values] ShopForm form)
    {
        var s = new Shop(form: form);
        var t = s.L.TabAt(1);
        Assert.That(s.At((t.X + 40, t.Y + 3)), Is.Not.EqualTo(ShopPart.Tab));
        Assert.That(s.At((t.X + 40, t.Y + s.L.TabTipDrop + 1)), Is.EqualTo(ShopPart.Tab));
        Assert.That(s.At((t.X + 40, t.Bottom - 1)), Is.EqualTo(ShopPart.Tab));
    }

    /// <summary>The original answers Shift on a price with both: it asks for the purchase and puts the link into the chat.</summary>
    [Test]
    public void ShiftOnAPriceBuysAndLinks()
    {
        var s = new Shop();
        s.Click(s.Buy(2), shift: true);
        Assert.That(s.Take(), Is.EqualTo(new[] { "onBuyItem(serial 3,2)", "onUseLink(serial 3)" }));
        s.Click(s.Buy(2), shift: true);
        Assert.That(s.Take(), Is.Empty, "the second press of a double click");
    }

    [Test]
    public void TheSearchBoxsEdgeTakesTheCursorToo()
    {
        var s = new Shop();
        double x = s.L.Search.X + 3, y = s.L.Search.Y + 3;
        s.W.MouseDown(x, y);
        Assert.That(s.Sent, Does.Contain("focus True"));
        s.W.MouseUp(x, y, false);
        s.W.SearchFocusChanged(true);
        s.Sent.Clear();
        s.W.MouseDown(x, y);
        Assert.That(s.Sent, Is.Empty, "it has the cursor already");
    }

    /// <summary>A part looks pressed until the held mouse has left it once; back on it, it is a part under the mouse again, with its tooltip.</summary>
    [Test]
    public void AHeldPartLooksPressedOnlyUntilTheMouseLeavesIt()
    {
        var s = new Shop();
        var c = s.L.CellAt(0);
        double x = c.X + 10, y = c.Y + 10;
        s.W.MouseMove(x, y);
        s.W.MouseDown(x, y);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((s.W.Hover, true)));
        s.W.MouseMove(-20, -20);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((ShopHit.None, true)), "away");
        s.W.MouseMove(x, y);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((ShopHit.None, false)), "back");
        Assert.That(s.W.Pressed, Is.EqualTo(s.W.Hover), "letting go is still its click");
        s.W.MouseUp(x, y, false);
        s.W.MouseDown(x, y);
        Assert.That(s.W.Down, Is.EqualTo(s.W.Hover), "a new press");
    }

    /// <summary>No tooltip comes while a button is held; the part the button is let go on shows its own.</summary>
    [Test]
    public void ThePartAPressEndsOnIsHoveredAgain()
    {
        var s = new Shop();
        var told = new List<string>();
        s.W.Hovered += (from, to) => told.Add($"{from.Part} {from.Index} > {to.Part} {to.Index} {(s.W.Pressing ? "held" : "free")}");
        (double X, double Y) At(int shown) { var c = s.L.CellAt(shown); return (c.X + 10, c.Y + 10); }
        s.W.MouseMove(At(0).X, At(0).Y);
        s.W.MouseDown(At(0).X, At(0).Y);
        s.W.MouseMove(At(1).X, At(1).Y);
        s.W.MouseUp(At(1).X, At(1).Y, false);
        Assert.That(told, Is.EqualTo(new[] { "None 0 > Cell 0 free", "Cell 0 > Cell 1 held", "Cell 1 > Cell 1 free" }));
        Assert.That(s.Take(), Is.Empty);
        told.Clear();
        s.W.MouseDown(At(1).X, At(1).Y);
        s.W.MouseUp(At(1).X, At(1).Y, false);
        Assert.That(told, Is.Empty, "a click where the mouse rests");
    }

    [Test]
    public void APressIsForTheProductItMet()
    {
        var s = new Shop();
        var (x, y) = s.Buy(1);
        s.W.MouseDown(x, y);
        s.I.SetProducts(Enumerable.Range(50, 20).Select(i => Shop.Row(i)).ToArray(), true);
        s.W.MouseUp(x, y, false);
        Assert.That(s.Take(), Is.Empty, "the list was sent again under the held button");
        s.W.RightDown(x, y);
        s.I.RemoveProduct(51);
        s.W.RightUp(x, y);
        Assert.That(s.Take(), Is.Empty, "the product is gone and the next one moved up");
        s.W.MouseDown(x, y);
        s.W.MouseUp(s.Buy(2).X, y, false);
        s.W.MouseDown(x, y);
        s.W.MouseGone();
        s.W.MouseUp(x, y, false);
        Assert.That(s.Take(), Is.Empty, "let go elsewhere, or beside the window");
        s.W.MouseDown(x, y);
        s.RightClick((x, y));
        Assert.That(s.Take(), Is.Empty, "no right click while the left button is held");
    }

    [Test]
    public void TheRightButtonBuysNothingInTheCapsuleShop([Values] ShopForm form)
    {
        var s = new Shop(form: form);
        s.RightClick(s.Buy(1));
        Assert.That(s.Take().Select(c => c.Split('(')[0]), Is.EqualTo(new[] { form == ShopForm.Gacha ? "onRightClick" : "onBuyItem" }));
    }

    [Test]
    public void ADoubleClickOnAPriceBuysOnce()
    {
        var s = new Shop();
        string[] Names() => s.Take().Select(c => c.Split('(')[0]).ToArray();
        s.Click(s.Buy(1));
        Assert.That(Names(), Is.EqualTo(new[] { "onBuyItem" }));
        s.Now += ShopWindow.BuyAgainAfter - 1;
        s.Click(s.Buy(1));
        Assert.That(Names(), Is.Empty);
        s.Click(s.Buy(2));
        Assert.That(Names(), Is.EqualTo(new[] { "onBuyItem" }), "the next product's button is its own");
        s.RightClick(s.Buy(1));
        Assert.That(Names(), Is.EqualTo(new[] { "onBuyItem" }), "the right button is not held");
        s.Now += 1;
        s.Click(s.Buy(1));
        Assert.That(Names(), Is.EqualTo(new[] { "onBuyItem" }), "a press that was not taken holds nothing longer");
    }

    [Test]
    public void APressIsForTheCategoryItMet()
    {
        var s = new Shop();
        var (x, y) = Shop.Mid(s.L.CategoryAt(1));
        s.W.MouseDown(x, y);
        s.I.SetCategories([new("All", 0, 0), new("Ring", 1, 2), new("Cape", 1, 1)]);
        s.Take();
        s.W.MouseUp(x, y, false);
        Assert.That(s.Take(), Is.Empty, "another category stands there now");
        s.Click((x, y));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onChangeCategory(2)" }));
    }

    /// <summary>The answer to a purchase comes after its box, and the list can be another one by then.</summary>
    [Test]
    public void ABoughtProductIsFoundByItsNumber()
    {
        var s = new Shop(3);
        s.I.SetProducts([Shop.Row(3), new ShopRow(1, 2, 20000002, [("label", "meret")]), Shop.Row(2)], true);
        s.I.UpdateProduct(Shop.Row(2, ("soldOut", 1)));
        Assert.That(s.W.Rows.Select(r => (r.Kind, r.Serial, s.W.IsSoldOut(r))), Is.EqualTo(new[] { (0, 3, false), (1, 2, false), (0, 2, true) }));
        s.Drawn();
        s.I.UpdateProduct(Shop.Row(9, ("soldOut", 1)));
        Assert.That(s.W.Rows, Has.Count.EqualTo(3), "a product that is not listed changes nothing");
        Assert.That(s.Drawn().Cells, Is.Empty);
    }

    [Test]
    public void ASoldOutProductHasNoPriceButton()
    {
        var s = new Shop();
        s.I.SetProducts([Shop.Row(1, ("soldOut", 1)), Shop.Row(2, ("showPreview", true)), Shop.Row(3, ("showRecipe", true)), new ShopRow(2, 4, 20000004, [("label", "new")])], true);
        Assert.That(s.At(s.Buy(0)), Is.EqualTo(ShopPart.Cell));
        (double X, double Y) Button(int i) => (s.L.CellAt(i).X + s.L.CellButton(false).X + 5, s.L.CellAt(i).Y + s.L.CellButton(false).Y + 5);
        Assert.That(new[] { s.At(Button(0)), s.At(Button(1)), s.At(Button(2)) }, Is.EqualTo(new[] { ShopPart.Cell, ShopPart.Preview, ShopPart.Cell }), "a recipe has no button, as in the movie");
        s.Take();
        s.Click(Button(1));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onClickPreview(serial 2)", "onUsePreview(serial 2)" }));
        s.Click(s.Buy(3));
        s.RightClick(s.Buy(3));
        Assert.That(s.Take(), Is.Empty, "a new item is only shown");
        Assert.That(s.At(Shop.Mid(s.L.CellAt(5))), Is.EqualTo(ShopPart.Body), "no product, no cell");
    }

    [Test]
    public void TabsAndCategoriesAreToldOnce()
    {
        var s = new Shop();
        s.Click(Shop.Mid(s.L.TabAt(1)));
        s.Click(Shop.Mid(s.L.TabAt(1)));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onChangeTab(1)" }));
        Assert.That(s.W.Lines.Select(l => l.Name), Is.EqualTo(new[] { "All", "Armor", "Weapon" }), "by priority");
        s.Click(Shop.Mid(s.L.CategoryAt(1)));
        s.Click(Shop.Mid(s.L.CategoryAt(1)));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onChangeCategory(2)" }), "its place in the controller's list");
        s.I.SetNew(2, true);
        Assert.That(s.W.IsNew(2), Is.True);
        Assert.That(s.Drawn().Parts, Is.EqualTo(ShopDirty.Tabs | ShopDirty.Categories | ShopDirty.Lights));
    }

    [Test]
    public void ACapsuleShopSellsOnAndShowsNoPreview()
    {
        var s = new Shop(form: ShopForm.Gacha);
        s.I.SetProducts([Shop.Row(1, ("soldOut", 1), ("showPreview", true))], true);
        Assert.That(s.At(s.Buy(0)), Is.EqualTo(ShopPart.Buy), "a sold-out product keeps its button there");
        Assert.That(s.W.HasPreview(s.W.Rows[0]), Is.False);
    }

    [Test]
    public void AStarShopStartsWithNoCoins() => Assert.That(new Shop(form: ShopForm.Star).W.Coins, Is.EqualTo("0"));

    /// <summary>What a click does can be asked without the mouse, and refuses the same.</summary>
    [Test]
    public void TheActionsKeepTheChecksOfAClick()
    {
        var s = new Shop();
        s.I.SetProducts([Shop.Row(1, ("showPreview", true)), new ShopRow(2, 2, 20000002, [("label", "new")])], true);
        Action[] all = [() => s.W.Buy(0), () => s.W.Use(0), () => s.W.Link(0), () => s.W.Preview(0), s.W.Search, s.W.ToggleUsable, s.W.Restock];
        foreach (var act in all) act();
        Assert.That(s.Take(), Is.EqualTo(new[] { "onBuyItem(serial 1,0)", "onUsePreview(serial 1)", "onUseLink(serial 1)", "onClickPreview(serial 1)", "onUsePreview(serial 1)",
            "onSearch()", "onCheckEnableItems(True)", "onResetList()" }));
        foreach (int i in new[] { 1, 2, -1 }) { s.W.Buy(i); s.W.Use(i); s.W.Link(i); s.W.Preview(i); }
        s.W.PickPose(1); s.W.UnequipAll(); s.W.ShowMyEquip(); s.W.ShowMainItems(); s.W.Unequip(0);
        Assert.That(s.Take(), Is.Empty, "only shown, not in the list, or not in this shop");
        s.I.SetEnabled(false);
        foreach (var act in all) act();
        s.W.PickTab(1);
        s.W.PickCategory(1);
        s.W.Sell("InventoryDialog.0");
        Assert.That(s.Take(), Is.Empty, "the shop waits for an answer");
    }

    [Test]
    public void AWaitingShopOnlyCloses()
    {
        var s = new Shop();
        var (x, y) = s.Buy(0);
        s.W.MouseDown(x, y);
        s.I.SetEnabled(false);
        s.W.MouseUp(x, y, false);
        s.RightClick((x, y));
        s.Click(Shop.Mid(s.L.TabAt(1)));
        s.Click(Shop.Mid(s.L.Reset));
        Assert.That(s.W.Wheel(x, y, 1), Is.False);
        Assert.That(s.Take(), Is.Empty);
        s.Click(Shop.Mid(s.L.Close));
        Assert.That(s.Take(), Is.EqualTo(new[] { "close" }));
        s.I.SetEnabled(true);
        s.Click((x, y));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onBuyItem(serial 1,0)" }));
    }

    [Test]
    public void OnlyTheTouchedPartsAreDrawnAgain()
    {
        var s = new Shop();
        s.W.MouseMove(s.Buy(1).X, s.Buy(1).Y);
        Assert.That((s.W.TakeDirty(), s.W.TakeCells()), Is.EqualTo((ShopDirty.None, 0u)), "a hover only moves lights");
        Assert.That(s.W.TakeLit(), Is.Not.Zero);
        Assert.That(s.W.Dirty, Is.False);
        s.W.MouseMove(s.Buy(1).X + 1, s.Buy(1).Y);
        Assert.That(s.W.Dirty, Is.False, "nor does a move on the same part");
        s.I.UpdateProduct(Shop.Row(4, ("soldOut", 1)));
        Assert.That(s.Drawn(), Is.EqualTo((ShopDirty.None, new[] { 3 })).Using<(ShopDirty, int[])>((a, b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2)));
        s.I.UpdateProduct(Shop.Row(16, ("soldOut", 1)));
        Assert.That(s.W.Dirty, Is.False, "a row out of sight");
    }

    [Test]
    public void TheGaugeRunsDownByQuarterPixelsAndEnds()
    {
        var s = new Shop();
        s.I.SetTimer(100, 100);
        Assert.That(s.W.GaugeAt, Is.Zero);
        s.Drawn();
        s.Now += 10;
        s.W.Tick();
        Assert.That(s.W.Dirty, Is.False, "less than a quarter");
        s.Now += 49_990;
        s.W.Tick();
        Assert.That((s.W.GaugeAt, s.W.TakeDirty()), Is.EqualTo((s.L.Gauge.Width / 2, ShopDirty.Gauge)));
        s.I.EndTimer();
        Assert.That((s.W.TimerOver, s.W.GaugeAt), Is.EqualTo((true, s.L.Gauge.Width - 1)));
        s.I.SetTimer(100, 100);
        Assert.That(s.W.TimerOver, Is.False, "a restock starts it anew");
    }

    [Test]
    public void AShopWithoutRestockIsShorter()
    {
        var s = new Shop(restock: false);
        Assert.That(s.W.PanelHeight, Is.EqualTo(s.L.ShortHeight));
        Assert.That((s.W.GaugeShown, s.W.ResetButtonShown), Is.EqualTo((false, false)));
        Assert.That(s.At(Shop.Mid(s.L.Reset)), Is.EqualTo(ShopPart.None));
        s.I.SetReset(new ShopResetLine(true, "", false, "", ""));
        Assert.That((s.W.PanelHeight, s.W.ResetButtonShown), Is.EqualTo((s.L.Panel.Height, false)));
    }

    [Test]
    public void TheShopsNoticeGivesWayToTheRestockBar()
    {
        var s = new Shop(form: ShopForm.Pssb, restock: false);
        s.I.Start(s.W.Opened with { Notice = "take the crates apart" });
        Assert.That(s.W.Notice, Is.EqualTo("take the crates apart"));
        s.I.SetReset(new ShopResetLine(true, "", true, "10", ""));
        Assert.That(s.W.Notice, Is.Empty);
        s.I.SetReset(new ShopResetLine(false, "", false, "", ""));
        Assert.That(s.W.Notice, Is.EqualTo("take the crates apart"));
    }

    [Test]
    public void TheFigureIsTurnedAndTheWornItemsTakenOff()
    {
        var s = new Shop(form: ShopForm.Gacha);
        s.I.ShowAvatar(true);
        var (x, y) = Shop.Mid(s.L.Figure);
        s.W.MouseDown(x, y);
        s.W.MouseMove(x + 5, y + 2);
        s.W.MouseUp(x + 5, y + 2, false);
        Assert.That(s.Take(), Is.EqualTo(new[] { "OnAvatarMouseDown(0)", "OnAvatarMouseMove(0,5,2)", "OnAvatarMouseUp()" }));
        s.W.MouseDown(x, y);
        s.W.MouseGone();
        Assert.That(s.Take(), Is.EqualTo(new[] { "OnAvatarMouseDown(0)", "OnAvatarMouseUp()" }), "a turn cut off ends");
        s.I.SetWorn(3, [("itemID", 5u), ("iconPath", "a.png")], null);
        s.I.SetWorn(4, [("itemID", 6u), ("iconPath", "b.png")], null);
        Assert.That(s.W.Worn.Select(w => w.Slot), Is.EqualTo(new[] { 4, 3 }), "the newest at the top");
        s.Click(Shop.Mid(ShopLayout.WornDelete(1)));
        Assert.That(s.Take(), Is.EqualTo(new[] { "onUnequip(3,worn 3)" }));
        s.I.RemoveWorn(3);
        Assert.That(s.W.Worn, Has.Count.EqualTo(1));
    }
}
