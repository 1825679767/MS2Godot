using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item tooltips drawn without the movie: where they stand, how their boxes share two columns, and their life in
/// <see cref="TooltipController"/> (ids, delay, Esc, the pinned one's button). The numbers of the placement and of the columns are
/// those of the running original.</summary>
[NonParallelizable]
[DataFixture]
public class NativeItemTooltipTests
{
    [TearDown]
    public void Drop()
    {
        TooltipDelay.Mode = TooltipDelay.Classic;
        UiHost.Tooltips = null;
    }

    /// <summary>Fields of 300 with lines of 20, as many as the text has.</summary>
    internal sealed class Parts : ITooltipParts
    {
        public double Line = 20;
        public TipBox Field(string symbol, string child, int frame = 0) => new(10, 180, 300, 20);
        public (double X, double Y) Place(string symbol, string child) => child == "m_close" ? (365, 5) : (10, 10);
        public int Frame(string symbol, string label) => 0;
        public bool Has(string symbol) => true;
        public string Class(string symbol, string child) => symbol + "/" + child;
        public string Label(string symbol, string child) => "label " + child;
        public (double W, double H) Measure(string symbol, string child, string html, double width, bool wrap = false)
            => (100, System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", "").Length == 0 ? 5 : Line * html.Split('\n').Length * (wrap ? 2 : 1));
    }

    static Dictionary<string, object> Item(params (string Key, object Value)[] more)
    {
        var d = new Dictionary<string, object> { ["tooltip"] = ItemTooltipLayout.KindsItem, ["itemName"] = "Name", ["itemGrade"] = 1, ["iconPath"] = "a.png" };
        foreach (var (k, v) in more) d[k] = v;
        return d;
    }

    // ---- the place ----

    const double StageW = 1837, StageH = 1034;

    [TestCase(5, 900, 500, 498, 476)]
    [TestCase(5, 10, 500, 70, 476)]
    [TestCase(5, 1840, 500, 1435, 476)]
    [TestCase(5, 900, 10, 498, 60)]
    [TestCase(5, 900, 1000, 498, 764)]
    [TestCase(6, 900, 500, 960, 476)]
    [TestCase(6, 1840, 1010, 1435, 764)]
    [TestCase(0, 10, 500, 0, 476)]
    [TestCase(7, 900, 500, 900, 206)]
    [TestCase(7, 900, 10, 900, 70)]
    [TestCase(7, 1840, 1010, 1435, 716)]
    public void APanelStandsWhereTheOriginalPutsIt(int align, double x, double y, double wantX, double wantY)
        => Assert.That(ItemTooltipSpot.Of(402, 269.1, false, false, (x, y, 60, 60), align, StageW, StageH), Is.EqualTo((wantX, wantY)));

    [TestCase(6, 900, 960)]
    [TestCase(6, 1300, 496)]
    [TestCase(0, 900, 96)]
    public void ATallOneOfTwoColumnsKeepsItsBottomOnTheStage(int align, double x, double wantX)
        => Assert.That(ItemTooltipSpot.Of(804, 1026.3, false, false, (x, 500, 60, 60), align, StageW, StageH), Is.EqualTo((wantX, 7.0)));

    [Test]
    public void TheCompareTooltipTakesTheRightSideWhileItHasRoom()
    {
        foreach (int align in new[] { ItemTooltipSpot.NoAlign, 0, 5, 6, 7, 8, 9 })
        {
            Assert.That(ItemTooltipSpot.Of(799, 600, false, true, (0, 115, 50.5, 41.7), align, StageW, StageH).X, Is.EqualTo(50), "right, align " + align);
            Assert.That(ItemTooltipSpot.Of(799, 600, false, true, (988.25, 115, 50.5, 41.7), align, StageW, StageH).X, Is.EqualTo(189), "left, align " + align);
        }
    }

    [TestCase(0, 60)]
    [TestCase(538, 251)]
    [TestCase(1256, 251)]
    [TestCase(1794, 191)]
    public void AWideCompareTooltipWithRoomOnNeitherSideEndsAtTheRightEdge(double x, double wantX)
        => Assert.That(ItemTooltipSpot.Of(1603, 659.1, false, true, (x, 282, 60, 50), 6, 1854.5, 857), Is.EqualTo((wantX, 197.0)));

    [Test]
    public void EveryPlaceKeepsTheTooltipOnTheStage()
    {
        foreach (var (w, h) in new[] { (402.0, 269.1), (804, 1026.3), (799, 700) })
            foreach (int align in new[] { -1, 0, 5, 6, 7, 8, 9 })
                foreach (var (sw, sh) in new[] { (1837.0, 1034.0), (1837, 1378), (1440, 1080), (1280, 1080) })
                    for (double x = -40; x < sw + 40; x += 97)
                        for (double y = -40; y < sh + 40; y += 83)
                        {
                            var (tx, ty) = ItemTooltipSpot.Of(w, h, false, w == 799, (x, y, 60, 60), align, sw, sh);
                            string at = $"{w}x{h} align {align} stage {sw}x{sh} owner {x},{y}: {tx},{ty}";
                            Assert.That(tx, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(sw - w + 1), at);
                            Assert.That(ty, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(Math.Max(0, sh - h) + 1), at);
                        }
    }

    [Test]
    public void ATooltipTallerThanTheStageStartsAtItsTop()
        => Assert.That(ItemTooltipSpot.Of(402, 1300, false, false, (900, 500, 60, 60), 6, StageW, StageH), Is.EqualTo((960.0, 0.0)));

    // ---- the texts ----

    [Test]
    public void AMaidsWorkStandsUnderTheUsePeriod()
    {
        var work = Texts("m_itemManufacture", ("itemUsePeriod", "until"), ("itemManufacture", "makes a ring"));
        var period = Texts("m_itemUsePeriod", ("itemUsePeriod", "until"), ("itemManufacture", "makes a ring"));
        Assert.That(work, Has.Count.EqualTo(1));
        Assert.That(work[0].Text, Is.EqualTo("makes a ring"));
        Assert.That(work[0].Y, Is.EqualTo(period[0].Y + period[0].H + 9).Within(0.01));
    }

    [TestCase("Movie/item/a.usm", TipKind.Movie)]
    [TestCase("Image/blueprint/a.png", TipKind.Image)]
    public void ABlueprintsPictureIsDrawnWhereAFilmWouldPlay(string path, TipKind kind)
    {
        var shown = ItemTooltipLayout.Make(Item(("itemMovie", path)), new Parts(), StageH).Pieces.Single(p => p.Text == path);
        Assert.That((shown.Kind, shown.W, shown.H), Is.EqualTo((kind, 384.0, 240.0)));
    }

    /// <summary>VideoTooltip.onImageLoadComplete: a picture keeps its size, is made smaller to 384 x 240 at most and is centred.</summary>
    [TestCase(384, 240, 0, 0, 384, 240)]
    [TestCase(256, 200, 64, 20, 256, 200)]
    [TestCase(256, 256, 64, 0, 256, 240)]
    [TestCase(1024, 768, 0, 0, 384, 240)]
    public void ABlueprintsPictureKeepsItsSize(double w, double h, double x, double y, double shownW, double shownH)
    {
        var p = ItemTooltipLayout.Make(Item(("itemMovie", "blueprint.png")), new Parts(), StageH).Pieces.Single(q => q.Text == "blueprint.png");
        Assert.That(p.PictureRect(w, h), Is.EqualTo((p.X + x, p.Y + y, shownW, shownH)));
        var icon = p with { OwnSize = false };
        Assert.That(icon.PictureRect(w, h), Is.EqualTo((p.X, p.Y, 384.0, 240.0)), "an icon fills its place");
    }

    static List<TipPiece> Texts(string child, params (string Key, object Value)[] more)
        => ItemTooltipLayout.Make(Item(more), new Parts(), StageH).Pieces.Where(p => p.Kind == TipKind.Text && p.Child == child).ToList();

    [Test]
    public void APlayersProductHasItsSellersLinesUnderTheirLabels()
    {
        var market = new Dictionary<string, object> { ["seller"] = "maker", ["desc"] = "a <b> & c", ["tag"] = "", ["sellcount"] = "3", ["selldate"] = "-", ["sellprice"] = "100" };
        TipPiece One(string child) => Texts(child, ("marketDesc", market)).Single();
        Assert.That(One("seller").Text, Is.EqualTo("maker"));
        Assert.That(One("title_seller").Text, Is.EqualTo("label title_seller"));
        Assert.That(One("title_seller").Y, Is.EqualTo(One("seller").Y));
        Assert.That(One("desc").Text, Is.EqualTo("a &lt;b&gt; &amp; c"), "the seller's own text is no markup");
        Assert.That(Texts("tag", ("marketDesc", market)), Is.Empty);
        Assert.That(Texts("title_tag", ("marketDesc", market)), Is.Empty, "no label without its text");
        // the movie: desc at its own place, then each line under the one before (its height and 5), 5 more after desc and date
        Assert.That(One("sellcount").Y, Is.EqualTo(One("desc").Y + 20 + 5 + 5));
        Assert.That(One("selldate").Y, Is.EqualTo(One("sellcount").Y + 25));
        Assert.That(One("sellprice").Y, Is.EqualTo(One("selldate").Y + 30));
        var box = ItemTooltipLayout.Make(Item(("marketDesc", market)), new Parts(), StageH).Pieces.Single(p => p.Kind == TipKind.Box && p.Symbol == ItemTooltipLayout.Market);
        Assert.That(box.Y + box.H, Is.EqualTo(One("sellprice").Y + 25 + 20), "the box ends 20 under its last line");
    }

    [Test]
    public void EachExtraTextHasABoxOfItsOwn()
    {
        double without = ItemTooltipLayout.Make(Item(), new Parts(), StageH).Height;
        var one = ItemTooltipLayout.Make(Item(("extraComment", "One")), new Parts(), StageH);
        var two = ItemTooltipLayout.Make(Item(("textBgArr", new List<object> { "One", "Two" })), new Parts(), StageH);
        Assert.That(two.Pieces.Where(p => p.Kind == TipKind.Text).Select(p => p.Text), Does.Contain("One").And.Contain("Two"));
        Assert.That(two.Height - without, Is.EqualTo(2 * (one.Height - without) - 6).Within(0.01), "one part, its boxes 6 over each other");
    }

    [TestCase(440, 440, "440")]
    [TestCase(12, 56, "12~56")]
    public void AStatOfOneValueIsNotShownAsARange(int min, int max, string want)
    {
        var stat = new Dictionary<string, object> { ["type"] = 2, ["title"] = "Defense", ["min"] = min, ["max"] = max };
        Assert.That(Texts("textField0", ("statDescription", stat)).Single().Text, Is.EqualTo(want));
        Assert.That(Texts("textField1", ("statDescription", stat)).Single().Text, Is.EqualTo(want));
    }

    [TestCase("itemStatus", "m_itemStatus")]
    [TestCase("itemSocket", "m_itemSocket")]
    public void LongLinesOfTheStatusAndSocketTextsBreak(string member, string child)
    {
        var text = Texts(child, (member, "one\ntwo")).Single();
        Assert.That(text.Wrap);
        Assert.That(text.H, Is.EqualTo(84), "measured as it is drawn: both rows broken once");
    }

    [Test]
    public void TheRowsOfAListAreInTheirGradesColour()
    {
        var rows = Enumerable.Range(1, 7).Select(g => (object)new Dictionary<string, object> { ["itemName"] = "n" + g, ["itemGrade"] = g }).ToList();
        var names = Texts("m_itemName", ("itemPackageList", rows)).Where(p => p.Text != "Name").ToList();
        Assert.That(names.Select(p => p.Color), Is.EqualTo(new uint?[] { 0xffffff, 0xb0f350, 0x45d1ff, 0xc888ff, 0xffd533, 0xff8c37, null }));
        Assert.That(names.All(p => p.Shrink && p.Centred == true && p.H == 20), "a long name gets smaller, the rows stay 50 apart");
        Assert.That(names.Zip(names.Skip(1), (a, b) => b.Y - a.Y), Is.All.EqualTo(50).Within(1e-9));
    }

    /// <summary>The icon of a list's row is a child of the row's stretched frame: its frame and marks are drawn through the row.</summary>
    [Test]
    public void TheIconOfAListsRowIsDrawnThroughTheRow()
    {
        var rows = new List<object> { new Dictionary<string, object> { ["itemName"] = "n", ["itemGrade"] = 3, ["iconPath"] = "b.png" } };
        var made = ItemTooltipLayout.Make(Item(("itemPackageList", rows)), new Parts(), StageH);
        var icon = made.Pieces.Where(p => p.Kind == TipKind.Part && p.Within != null).ToList();
        Assert.That(icon, Is.Not.Empty);
        Assert.That(icon.Select(p => (p.Symbol, p.Within)).Distinct(), Is.EqualTo(new[] { (ItemTooltipLayout.PackageRow, "m_rankIcon") }));
    }

    [TestCase("")]
    [TestCase("Name")]
    [TestCase("</font>")]
    public void TheEnchantGaugeLiesOnItsOwnRow(string name)
    {
        TipPiece Gauge(string text) => ItemTooltipLayout.Make(Item(("itemStatus", text)), new Parts(), StageH).Pieces.Single(p => p.Kind == TipKind.Gauge);
        Assert.That(Gauge("one\ntwo\n" + name + "gauge:").Y - Gauge(name + "gauge:").Y, Is.EqualTo(80), "two rows lower, each of them broken once");
    }

    [TestCase(21, 8.1)]
    [TestCase(14, 15.1)]
    public void WhatCannotBeDoneStandsLowerOverAPriceWithoutACoin(double priceLine, double want)
    {
        var made = ItemTooltipLayout.Make(Item(("notExchange", "no"), ("itemSellPrice", "120")), new Parts { Line = priceLine }, StageH);
        double line = made.Pieces.Single(p => p.Child == "m_splitLine2").Y;
        Assert.That(made.Pieces.Single(p => p.Text == "no").Y - line, Is.EqualTo(want).Within(1e-9));
    }

    // ---- the columns ----

    static ItemTooltipLayout Rows(int boxes, double stageH = StageH) => ItemTooltipLayout.Make(
        Item(("itemStatusSet", Enumerable.Range(0, boxes).Select(i => (object)("Row " + i)).ToList())), new Parts(), stageH);

    [Test]
    public void BoxesThatDoNotFitGoToASecondColumn()
    {
        int one = Enumerable.Range(1, 40).Last(n => Rows(n).Width == 402);
        Assert.That(one, Is.InRange(5, 30));
        var (fits, over) = (Rows(one), Rows(one + 1));
        Assert.That(fits.Height, Is.LessThanOrEqualTo(StageH));
        Assert.That(over.Width, Is.EqualTo(804));
        Assert.That(over.Height, Is.EqualTo(fits.Height), "the first column stays as it was");
        var first = over.Pieces.Where(p => p.Kind == TipKind.Box && p.X >= 402).ToList();
        Assert.That(first, Has.Count.EqualTo(1), "only the box without room moved");
        Assert.That(Rows(one + 1, 1378).Width, Is.EqualTo(402), "a higher stage has room");
    }

    [Test]
    public void TheHeightIsThatOfTheTallerColumn()
    {
        int one = Enumerable.Range(1, 40).Last(n => Rows(n).Width == 402);
        var rest = Enumerable.Range(one + 1, 3 * one).Select(n => Rows(n)).ToList();
        Assert.That(rest.Select(r => r.Height), Is.Ordered);
        Assert.That(rest[^1].Height, Is.GreaterThan(Rows(one).Height), "the second column grew past the first");
    }

    [Test]
    public void ANamedPackageHangsAtItsOwnersHeight()
    {
        var rows = new List<object> { new Dictionary<string, object> { ["itemName"] = "n", ["itemGrade"] = 3 } };
        var made = ItemTooltipLayout.Make(new Dictionary<string, object> { ["tooltip"] = ItemTooltipLayout.NamedPackage, ["itemName"] = "Box", ["itemPackageList"] = rows },
            new Parts(), StageH);
        Assert.That(made.Flush, Is.True);
        Assert.That(ItemTooltipSpot.Of(made, (900, 500, 60, 60), 6, StageW, StageH).Y, Is.EqualTo(500));
    }

    [Test]
    public void TheSecondColumnOfTheLeftItemMovesACompareTooltipToTheRight()
    {
        var many = Item(("itemStatusSet", Enumerable.Range(0, 30).Select(i => (object)("Row " + i)).ToList()));
        var made = ItemTooltipLayout.Make(new Dictionary<string, object> { ["tooltip"] = ItemTooltipLayout.Compare, ["rhsTooltip"] = many, ["lhsTooltip"] = Item() },
            new Parts(), StageH);
        Assert.That(made.IsCompare, Is.True);
        Assert.That(made.Width, Is.EqualTo(799 + 402), "with the second column");
        var boxes = made.Pieces.Where(p => p.Child == "m_background").Select(p => p.X).Distinct();
        Assert.That(boxes, Is.EqualTo(new[] { 402.0, 0, 804 }), "the item, its second column on the left, the other item");
        Assert.That(made.Pieces.Min(p => p.X), Is.GreaterThanOrEqualTo(0), "nothing left of where the tooltip is put");
        Assert.That(made.Pieces.Max(p => p.X), Is.LessThan(made.Width + 5));
    }

    [Test]
    public void TheSecondColumnOfTheRightItemLeavesACompareTooltipWhereItIs()
    {
        var many = Item(("itemStatusSet", Enumerable.Range(0, 30).Select(i => (object)("Row " + i)).ToList()));
        var made = ItemTooltipLayout.Make(new Dictionary<string, object> { ["tooltip"] = ItemTooltipLayout.Compare, ["rhsTooltip"] = Item(), ["lhsTooltip"] = many },
            new Parts(), StageH);
        Assert.That(made.Width, Is.EqualTo(799 + 402));
        Assert.That(made.Pieces.Where(p => p.Child == "m_background").Select(p => p.X).Distinct(), Is.EqualTo(new[] { 0.0, 402, 804 }));
    }

    [Test]
    public void ACompareTooltipWithTwoSecondColumnsIsFourColumnsWide()
    {
        var many = Item(("itemStatusSet", Enumerable.Range(0, 30).Select(i => (object)("Row " + i)).ToList()));
        var made = ItemTooltipLayout.Make(new Dictionary<string, object> { ["tooltip"] = ItemTooltipLayout.Compare, ["rhsTooltip"] = many, ["lhsTooltip"] = many },
            new Parts(), StageH);
        Assert.That(made.Pieces.Where(p => p.Child == "m_background").Select(p => p.X).Distinct(), Is.EqualTo(new[] { 402.0, 0, 804, 1206 }));
        Assert.That(made.Width, Is.EqualTo(799 + 2 * 402));
        double x = ItemTooltipSpot.Of(made, (1500, 300, 40, 40), 3, 1854, StageH).X;
        Assert.That(x, Is.GreaterThanOrEqualTo(0));
        Assert.That(x + made.Width, Is.LessThanOrEqualTo(1854), "all four columns on a wide stage");
    }

    [Test]
    public void OnlyTheItemTooltipsAreTakenFromTheMovie()
    {
        foreach (var cls in new[] { ItemTooltipLayout.KindsItem, ItemTooltipLayout.KindsPackage, ItemTooltipLayout.Compare, ItemTooltipLayout.Package, ItemTooltipLayout.NamedPackage })
            Assert.That(ItemTooltipLayout.Draws(cls), Is.True, cls);
        foreach (var cls in new[] { "export_common_tooltip_text", "export_common_tooltip_kindsSkill", "export_common_tooltip_kindsAchieve", "" })
            Assert.That(ItemTooltipLayout.Draws(cls), Is.False, cls);
    }

    // ---- the life of one ----

    static readonly Dictionary<string, object> Here = new() { ["x"] = 600.0, ["y"] = 300.0, ["width"] = 40.0, ["height"] = 20.0 };

    static (TooltipPlacementTests.Movie M, ItemTooltips Tips, Func<int> Changes) Open()
    {
        var m = TooltipPlacementTests.Movie.Open(720);
        var tips = new ItemTooltips(new Parts());
        int changes = 0;
        tips.Changed += () => changes++;
        m.C.Native = tips;
        return (m, tips, () => changes);
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void ATooltipStaysOutOfTheStripsATouchScreenKeepsClear(string env)
    {
        var (m, tips, _) = Open();
        double w = m.P.StageW;
        foreach (double x in new[] { 0, w / 2, w - 40 })
        {
            var owner = new Dictionary<string, object>(Here) { ["x"] = x };
            m.C.Sides = default;
            m.Create(1, Item(), owner);
            double plain = tips.Shown[0].X, wide = tips.Shown[0].Layout.Width;
            m.C.Sides = (90, 60);
            tips.Relay(w, m.P.StageH);
            Assert.That(tips.Shown[0].X, Is.InRange(90, w - 60 - wide), $"the client's, owner at {x}: {plain} without strips");
            Destroy(m, 1);

            // the movie's own ones, a line of text
            var text = AsTooltip.Text("A line of text");
            text.SetTooltipAlign(5);
            m.C.Sides = default;
            m.Create(2, text, owner);
            var at = m.Bounds(2);
            Destroy(m, 2);
            m.C.Sides = (90, 60);
            m.Create(2, text, owner);
            var clear = m.Bounds(2);
            TestContext.WriteLine($"{env} owner at {x}: the client's {plain}, the movie's {at} -> {clear}");
            Assert.That(clear.X, Is.EqualTo(Math.Clamp(at.X, 90, w - 60 - at.W)).Within(1), $"the movie's, owner at {x}");
            Assert.That(clear.Y, Is.EqualTo(at.Y), "its height stays");
            Destroy(m, 2);
        }
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    static void Destroy(TooltipPlacementTests.Movie m, int id) => m.C.Call("destroyTooltip", new object[] { id });

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void AnItemTooltipIsMadeWithoutTheMovieAndLeavesAtOnce(string env)
    {
        var (m, tips, changes) = Open();
        m.Create(1, Item(), Here);
        Assert.That(tips.Shown, Has.Count.EqualTo(1));
        Assert.That(tips.Shown[0].Visible, Is.True, "classic: an item is shown at once");
        Assert.That(m.C.TooltipById(1), Is.Null, "the movie has none");
        Assert.That(m.C.Open, Has.Count.EqualTo(1));
        Assert.That(changes(), Is.EqualTo(1));
        m.Create(1, Item(("itemName", "Other")), Here);
        Assert.That(tips.Shown, Has.Count.EqualTo(1), "the same id replaces");
        Assert.That(tips.Shown[0].Data["itemName"], Is.EqualTo("Other"));
        Destroy(m, 1);
        Assert.That(tips.Shown, Is.Empty);
        Assert.That(m.C.Open, Is.Empty);
        int before = changes();
        Destroy(m, 1);
        Assert.That(changes(), Is.EqualTo(before), "nothing to take off");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void TheSameIdGoesFromTheMovieToTheClientAndBack(string env)
    {
        var (m, tips, _) = Open();
        m.Create(1, new(AsTooltip.Text("Hello")), Here);
        Assert.That(m.C.TooltipById(1), Is.Not.Null, "a label is the movie's");
        m.Create(1, Item(), Here);
        Assert.That(m.C.TooltipById(1), Is.Null);
        Assert.That(tips.Shown, Has.Count.EqualTo(1));
        m.Create(1, new(AsTooltip.Text("Hello")), Here);
        Assert.That(m.C.TooltipById(1), Is.Not.Null);
        Assert.That(tips.Shown, Is.Empty);
        Assert.That(m.C.Open, Has.Count.EqualTo(1));
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void TheOriginalWindowsOptionSendsThemToTheMovie(string env)
    {
        var (m, tips, _) = Open();
        m.Create(1, TooltipPlacementTests.ItemData(), Here);
        Assert.That(tips.Shown, Has.Count.EqualTo(1));
        tips.On = () => false;
        m.C.NativeToMovie();
        Assert.That(tips.Shown, Is.Empty);
        Assert.That(m.C.TooltipById(1), Is.Not.Null, "the open one is drawn by the movie now");
        Assert.That(m.Bounds(1).H, Is.GreaterThan(100));
        Destroy(m, 1);
        m.Create(2, TooltipPlacementTests.ItemData(), Here);
        Assert.That(tips.Shown, Is.Empty);
        Assert.That(m.C.TooltipById(2), Is.Not.Null);
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void SmoothHoldsTheFirstAndShowsTheNextAtOnce(string env)
    {
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var (m, tips, _) = Open();
        m.Create(1, Item(), Here);
        Assert.That(tips.Shown[0].Visible, Is.False);
        Assert.That(m.C.Held, Is.EqualTo(1));
        m.P.AdvanceTime(60);
        Assert.That(tips.Shown[0].Visible, Is.False, "60 ms");
        m.P.AdvanceTime(60);
        Assert.That(tips.Shown[0].Visible, Is.True, "120 ms");
        Assert.That(m.C.Held, Is.Zero);
        Destroy(m, 1);
        m.P.AdvanceTime(100);
        m.Create(2, Item(), Here);
        Assert.That(tips.Shown[0].Visible, Is.True, "the next, within the grace");
        Destroy(m, 2);
        m.P.AdvanceTime(400);
        m.Create(3, Item(), Here);
        Destroy(m, 3);
        m.P.AdvanceTime(400);
        Assert.That(tips.Shown, Is.Empty, "left before its time: it never shows");
        Assert.That(m.C.Held, Is.Zero);
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void APinnedOneClosesByItsButton(string env)
    {
        var (m, tips, _) = Open();
        m.Create(1, Item(("closeButton", true)), Here);
        var t = tips.Shown[0];
        var b = tips.CloseBox.At(t.X, t.Y);
        double cx = b.X + b.W / 2, cy = b.Y + b.H / 2;
        m.C.NativeMouse(cx, cy, false, false);
        Assert.That(t.Close, Is.EqualTo(1), "under the mouse");
        m.C.NativeMouse(cx, cy, true, false);
        Assert.That(t.Close, Is.EqualTo(2), "pressed");
        m.C.NativeMouse(cx - 200, cy, false, true);
        Assert.That(tips.Shown, Has.Count.EqualTo(1), "let go beside it");
        Assert.That(t.Close, Is.Zero);
        m.C.NativeMouse(cx, cy, false, true);
        Assert.That(tips.Shown, Has.Count.EqualTo(1), "let go without a press");
        m.C.NativeMouse(cx, cy, true, false);
        m.C.NativeMouse(cx, cy, false, true);
        Assert.That(tips.Shown, Is.Empty, "pressed and let go");
        Assert.That(m.C.Open, Is.Empty);
        m.Create(2, Item(), Here);
        m.C.NativeMouse(cx, cy, true, false);
        m.C.NativeMouse(cx, cy, false, true);
        Assert.That(tips.Shown, Has.Count.EqualTo(1), "one without the button");
    }

    /// <summary>Every way a tooltip can go, one after the other in one controller. Not inlined, so no local of it lives on.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (TooltipPlacementTests.Movie M, ItemTooltips Tips, List<(string How, WeakReference Tip, WeakReference Data)> Gone) ClosedOnes()
    {
        var (m, tips, _) = Open();
        var gone = new List<(string, WeakReference, WeakReference)>();
        void One(string how, Action<double, double> close, params (string Key, object Value)[] more)
        {
            m.Create(1, Item(more), Here);
            var t = tips.Shown[^1];
            gone.Add((how, new WeakReference(t), new WeakReference(t.Data)));
            var b = tips.CloseBox.At(t.X, t.Y);
            close(b.X + b.W / 2, b.Y + b.H / 2);
        }
        One("replaced under its id", (_, _) => { });
        One("destroyed", (_, _) => Destroy(m, 1));
        One("its button", (x, y) => { m.C.NativeMouse(x, y, true, false); m.C.NativeMouse(x, y, false, true); }, ("closeButton", true));
        One("destroyed with its button held down", (x, y) => { m.C.NativeMouse(x, y, true, false); Destroy(m, 1); }, ("closeButton", true));
        One("all destroyed with its button held down", (x, y) => { m.C.NativeMouse(x, y, true, false); m.C.DestroyTooltips(); }, ("closeButton", true));
        One("all destroyed", (_, _) => m.C.DestroyTooltips());
        TooltipDelay.Mode = TooltipDelay.Smooth;
        m.P.AdvanceTime(1000);
        One("destroyed while it waited", (_, _) => { Assert.That(m.C.Held, Is.EqualTo(1)); Destroy(m, 1); });
        m.P.AdvanceTime(1000);
        One("all destroyed while it waited", (_, _) => { Assert.That(m.C.Held, Is.EqualTo(1)); m.C.DestroyTooltips(); });
        m.P.AdvanceTime(1000);
        Assert.That(tips.Shown, Is.Empty);
        return (m, tips, gone);
    }

    [GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void TheKeptControllerKeepsNoClosedTooltip(string env)
    {
        // the controller and its tooltips live as long as the game
        var (m, tips, gone) = ClosedOnes();
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.Multiple(() =>
        {
            foreach (var (how, tip, data) in gone)
            {
                Assert.That(tip.IsAlive, Is.False, how);
                Assert.That(data.IsAlive, Is.False, how + ": its data");
            }
        });
        GC.KeepAlive(m);
        GC.KeepAlive(tips);
    }

    [Test]
    public void ANewStageOrTextSizeLaysTheOpenOnesOutAgain()
    {
        var parts = new Parts();
        var tips = new ItemTooltips(parts);
        var owner = (900.0, 1000.0, 60.0, 60.0);
        var t = tips.Add(1, Item(("tooltipAlign", 5), ("itemDescription", "a\nb\nc")), owner, StageW, StageH, true);
        double h = t.Layout.Height, y = t.Y;
        parts.Line = 26;
        tips.Relay(StageW, StageH);
        Assert.That(t.Layout.Height, Is.GreaterThan(h));
        Assert.That(t.Y, Is.LessThan(y), "its bottom stays on the stage");
        tips.Relay(StageW, 800);
        Assert.That(t.Y + t.Layout.Height, Is.LessThanOrEqualTo(800));
    }
}
