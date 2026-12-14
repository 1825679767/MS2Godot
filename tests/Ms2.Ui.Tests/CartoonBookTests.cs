using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UICartoonDialog (uicameraeditdialog.cpp:600-850, UI id 0x4e87), the story book viewer: every book of the story book table
/// walked page by page, every story book item's book, the StoryBook packet, and the viewer run by its own movie (needs the
/// data; each case runs on its data set).
/// </summary>
[DataFixture]
public class CartoonBookTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    /// <summary>The draw calls a <see cref="CartoonBook"/> made, as a view without a movie.</summary>
    sealed class Recorder : ICartoonPages
    {
        public readonly List<string> Log = new();
        public int? Left, Right;
        public bool Prev, Next, Closed;
        public bool HasDialog => true;
        public void RemoveAll() { Left = Right = null; Log.Add("removeAll"); }
        public void SetType(int type) => Log.Add("setType " + type);
        public void SetLeftPage(StoryBookTable.Page p) { Left = p.Number; Log.Add("left " + p.Number); }
        public void SetRightPage(StoryBookTable.Page p) { Right = p.Number; Log.Add("right " + p.Number); }
        public void SetPrev(bool on) => Prev = on;
        public void SetNext(bool on) => Next = on;
        public void Close() { Closed = true; Log.Add("close"); }
    }

    static bool OnePage(int type) => type is StoryBookTable.Sketchbook or StoryBookTable.AdPaper;

    /// <summary>
    /// Every book of the table: a known type and at least one page, each image a "StoryBook/&lt;dir&gt;/&lt;file&gt;" under the
    /// image root that the packs hold. The packet opens it at page 1 (and 2 for the two-page types); onNext draws the next
    /// spread until the last page, where m_next goes off; onPrev walks back spread by spread to the first, where m_prev is off
    /// and stays off.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryBookOpensAtItsFirstPageAndTurnsToTheLastAndBack(string variable)
    {
        var t = Tables();
        var books = t.StoryBooks;
        var ids = books.Ids.OrderBy(i => i).ToList();
        Assert.That(ids.Count, Is.GreaterThan(40), "the table is read");
        string root = t.CommonResource("IMAGE_PATH");
        var problems = new List<string>();
        int pages = 0, images = 0, gaps = 0;
        string region = TablePath.Region(e => packs.Exists("Xml", e));
        var stored = packs.List("Resource/Image").Where(e => e.StartsWith("storybook/", StringComparison.OrdinalIgnoreCase)).ToList();
        var missing = new List<string>();
        foreach (int id in ids)
        {
            var b = books.GetData(id);
            if (b.Type == 0) { problems.Add($"{id}: no known type"); continue; }
            if (b.MaxPage <= 0) { problems.Add($"{id}: no pages"); continue; }
            foreach (var p in b.Pages.Values)
            {
                pages++;
                if (p.Image.Length == 0) continue;
                images++;
                if (!p.Image.StartsWith(root + "StoryBook/", StringComparison.Ordinal)) problems.Add($"{id} page {p.Number}: image {p.Image}");
                else if (ImageEntry(p.Image, region) == null)
                {
                    // a file the data holds in no folder of the book is a gap of the data (the client shows no image)
                    string file = ImageEntryName(p.Image);
                    string name = file[(file.LastIndexOf('/') + 1)..], dir = file[..(file.LastIndexOf('/') + 1)];
                    if (stored.Any(e => e.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && e.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)))
                        problems.Add($"{id} page {p.Number}: {p.Image} is in the packs but not found");
                    else missing.Add($"{id} page {p.Number}");
                }
            }
            gaps += Enumerable.Range(1, b.MaxPage).Count(n => !b.Pages.ContainsKey(n));

            var book = new CartoonBook(() => books);
            var v = new Recorder();
            int opened = 0;
            book.OnPacket(id, null, () => opened++);
            if (opened != 1) { problems.Add($"{id}: the packet opened the viewer {opened} times"); continue; }
            book.Show(v);                                  // OnLoadComplete's draw
            int per = OnePage(b.Type) ? 1 : 2;
            var lefts = new List<int>();
            for (int guard = 0; guard < 1000; guard++)
            {
                lefts.Add(book.Page - per + 1);
                if (v.Log[0] != "removeAll" || v.Log[1] != "setType " + b.Type) problems.Add($"{id}: draw starts {string.Join(",", v.Log.Take(2))}");
                if (v.Left != (b.Pages.ContainsKey(book.Page - per + 1) ? book.Page - per + 1 : null)) problems.Add($"{id}: left page {v.Left} at {book.Page}");
                if (per == 2 && v.Right != (b.Pages.ContainsKey(book.Page) ? book.Page : null)) problems.Add($"{id}: right page {v.Right} at {book.Page}");
                if (per == 1 && v.Right != null) problems.Add($"{id}: a one-page type drew a right page");
                if (v.Prev != (lefts.Count > 1)) problems.Add($"{id}: m_prev {v.Prev} on spread {lefts.Count}");
                if (v.Next != (book.Page < b.MaxPage)) problems.Add($"{id}: m_next {v.Next} at {book.Page} of {b.MaxPage}");
                if (!v.Next) break;
                v.Log.Clear();
                book.Next(v);
            }
            var expected = Enumerable.Range(0, (b.MaxPage + per - 1) / per).Select(i => 1 + i * per).ToList();
            if (!lefts.SequenceEqual(expected)) problems.Add($"{id}: spreads {string.Join(",", lefts)}, expected {string.Join(",", expected)}");
            v.Log.Clear();
            book.Next(v);                                  // at the last spread onNext draws nothing
            if (v.Log.Count != 0) problems.Add($"{id}: onNext past the last page drew {string.Join(",", v.Log)}");
            for (int i = lefts.Count - 2; i >= 0; i--)
            {
                v.Log.Clear();
                book.Prev(v);
                int left = book.Page - per + 1;
                if (left != lefts[i]) problems.Add($"{id}: back to page {left}, expected {lefts[i]}");
            }
            book.Prev(v);                                  // at the first spread onPrev redraws it
            if (book.Page - per + 1 != 1 || v.Prev) problems.Add($"{id}: onPrev on the first spread went to {book.Page - per + 1} (m_prev {v.Prev})");
            if (v.Closed) problems.Add($"{id}: the walk closed the viewer");
        }
        TestContext.Out.WriteLine($"{variable} ({region}): {ids.Count} books, {pages} pages, {images} images, {gaps} page numbers without a row, " +
            $"images the data lacks: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(40)));
    }

    /// <summary>The page image as the movie loads it: Common.getUgcUrl makes it "img://icon:" + path, the host's chain
    /// (As3View.ResolveImage) takes the url path to its Resource/Image entry.</summary>
    static string ImageEntryName(string path) => ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath("img://icon:" + path));

    /// <summary>The entry the pack read takes for it (CPackFile::Read: the locale folder first), null when none.</summary>
    static string ImageEntry(string path, string region) =>
        TablePath.ResolveEntry(e => packs.Exists("Resource/Image", e), ImageEntryName(path), region);

    /// <summary>Every item whose function is StoryBook names a book of the table with a known type and pages, so using it
    /// opens the viewer (OnBookPacket drops an unknown book or one of type 0).</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryStoryBookItemNamesABookTheViewerOpens(string variable)
    {
        var t = Tables();
        var problems = new List<string>();
        int items = 0;
        for (int id = 39000000; id < 39001000; id++)
        {
            if (t.Items.Get(id) is not { FunctionName: "StoryBook" } d) continue;
            items++;
            int book = Ms2.Ui.Items.ItemData.Atoi(d.FunctionParameter);
            if (t.StoryBooks.GetData(book) is not { } b) { problems.Add($"{id}: book {book} is not in the table"); continue; }
            if (b.Type == 0 || b.MaxPage <= 0) problems.Add($"{id}: book {book} type {b.Type}, {b.MaxPage} pages");
            int opened = 0;
            new CartoonBook(() => t.StoryBooks).OnPacket(book, null, () => opened++);
            if (opened != 1) problems.Add($"{id}: book {book} opened {opened} times");
        }
        TestContext.Out.WriteLine($"{variable}: {items} story book items");
        Assert.That(items, Is.GreaterThanOrEqualTo(50));
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    static StoryBookTable Table(params (int Id, string Type, int[] Pages)[] rows) => new(rows.Select(r =>
        new System.Xml.Linq.XElement("book", new System.Xml.Linq.XAttribute("id", r.Id), new System.Xml.Linq.XAttribute("type", r.Type),
            r.Pages.Select(n => new System.Xml.Linq.XElement("page", new System.Xml.Linq.XAttribute("number", n),
                new System.Xml.Linq.XAttribute("string", "p" + n), new System.Xml.Linq.XAttribute("image", "a/b.png"))))), "R/", null);

    /// <summary>OnBookPacket: an unknown book or a type-0 one opens nothing; an open viewer redraws from page 1 instead of
    /// opening again; book 0 is unknown too.</summary>
    [Test]
    public void ThePacketOpensOnlyAKnownTypedBookAndAnOpenViewerRedraws()
    {
        var t = Table((1, "book", new[] { 1, 2, 3 }), (2, "other", new[] { 1 }));
        var book = new CartoonBook(() => t);
        int opened = 0;
        book.OnPacket(7, null, () => opened++);
        book.OnPacket(2, null, () => opened++);
        book.OnPacket(0, null, () => opened++);
        Assert.That(opened, Is.EqualTo(0));
        var v = new Recorder();
        book.OnPacket(1, null, () => opened++);
        book.Show(v);
        book.Next(v);
        Assert.That((opened, book.Page, v.Left), Is.EqualTo((1, 4, 3)));
        book.OnPacket(1, v, () => opened++);
        Assert.That((opened, book.Page, v.Left, v.Right), Is.EqualTo((1, 2, 1, 2)));
    }

    /// <summary>A packet while the viewer is still loading: the dialog is open, so the book is taken from page 0 and the
    /// viewer is not opened again; the redraw finds no movie and draws nothing (OnLoadComplete draws the new book).</summary>
    [Test]
    public void APacketWhileTheViewerLoadsTakesTheBookWithoutOpeningAgain()
    {
        var t = Table((1, "book", new[] { 1, 2, 3 }), (2, "sketchbook", new[] { 1, 2 }));
        var book = new CartoonBook(() => t);
        var loading = new CartoonDialogController(book);
        int opened = 0;
        book.OnPacket(1, null, () => opened++);
        book.OnPacket(2, loading, () => opened++);
        Assert.That((opened, book.BookId, book.Page), Is.EqualTo((1, 2, 0)));
    }

    /// <summary>The draw with book 0 closes the viewer (vfunc_67) and draws nothing; Reset gives the ctor's layers back.</summary>
    [Test]
    public void BookZeroClosesTheViewerAndTheCloseResetsTheState()
    {
        var t = Table((1, "sketchbook", new[] { 1, 2 }));
        var book = new CartoonBook(() => t);
        var v = new Recorder();
        Assert.That(book.OpenBook(0, 0x22, 0, null, () => Assert.Fail("book 0 opens nothing")), Is.False);
        book.Show(v);
        Assert.That(v.Log, Is.EqualTo(new[] { "close" }));
        int opened = 0;
        Assert.That(book.OpenBook(1, 0x22, 0, null, () => opened++), Is.True);
        Assert.That((opened, book.BookId, book.Layer, book.EntityLayer), Is.EqualTo((1, 1, 0x22, 0)));
        book.Show(v);
        Assert.That((v.Left, v.Right, book.Page, book.Step()), Is.EqualTo(((int?)1, (int?)null, 1, 2)));
        book.Reset();
        Assert.That((book.BookId, book.Page, book.Layer, book.EntityLayer), Is.EqualTo((0, 0, CommonDepth.Dialog, 4)));
    }

    /// <summary>A book opened at 0x22 (the UGC terms guide's, FUN_141900a90) loads over the modal message box; a packet open,
    /// an open at the dialog layer and the state after the close stay with the dialogs.</summary>
    [Test]
    public void OnlyABookOpenedAtThePopupModalLayerGoesOverTheModalBox()
    {
        var t = Table((1, "sketchbook", new[] { 1, 2 }));
        var book = new CartoonBook(() => t);
        Assert.That(book.OverModal, Is.False, "the ctor's layer 0x19");
        book.OnPacket(1, null, () => { });
        Assert.That(book.OverModal, Is.False, "the book packet keeps the layer");
        book.OpenBook(1, CommonDepth.Dialog, 4, null, () => { });
        Assert.That(book.OverModal, Is.False);
        book.OpenBook(1, 0x22, 0, null, () => { });
        Assert.That((book.Layer, book.OverModal), Is.EqualTo((CommonDepth.PopupModal, true)));
        book.Reset();
        Assert.That(book.OverModal, Is.False, "the close gives layer 0x19 back");
    }

    /// <summary>FUN_1418dfb30 with the viewer already open: a layer other than 0 moves the open dialog there (RemoveFromLayer,
    /// AddToLayer, SwapDepthLayer), so a book open with the dialogs goes over the modal box when the terms guide opens it at
    /// 0x22, and the host hears of the move once; layer 0 keeps the open dialog where it is.</summary>
    [Test]
    public void AnOpenBookTheTermsGuideOpensMovesOverTheModalBox()
    {
        var t = Table((1, "sketchbook", new[] { 1, 2 }));
        var book = new CartoonBook(() => t);
        int moved = 0;
        book.LayerChanged += () => moved++;
        var v = new Recorder();
        book.OnPacket(1, null, () => { });
        Assert.That(book.OverModal, Is.False, "opened by the packet, with the dialogs");
        book.OpenBook(1, 0x22, 0, v, () => Assert.Fail("an open viewer is not opened again"));
        Assert.That((book.Layer, book.EntityLayer, book.OverModal, moved), Is.EqualTo((CommonDepth.PopupModal, 0, true, 1)));
        Assert.That((v.Left, book.Page), Is.EqualTo(((int?)1, 1)), "and redrawn from the first page");
        book.OpenBook(1, 0x22, 0, v, () => { });
        Assert.That(moved, Is.EqualTo(1), "the same layer again is no move");
        book.OpenBook(1, 0, 4, v, () => { });
        Assert.That((book.Layer, book.EntityLayer, moved), Is.EqualTo((CommonDepth.PopupModal, 0, 1)), "layer 0 keeps the open dialog's layers");
    }

    /// <summary>The pack read of a page image (CPackFile::Read): the entry with the locale folder before the file name when the
    /// archive has it, else the entry as given, else none.</summary>
    [Test]
    public void ThePageImageReadTriesTheLocaleFolderFirst()
    {
        Assert.That(TablePath.LocaleEntry("storybook/39000001/01.png", "na"), Is.EqualTo("storybook/39000001/na/01.png"));
        Assert.That(TablePath.LocaleEntry("01.png", "kr"), Is.EqualTo("kr/01.png"));
        var both = new HashSet<string> { "storybook/1/01.png", "storybook/1/na/01.png" };
        Assert.That(TablePath.ResolveEntry(both.Contains, "storybook/1/01.png", "na"), Is.EqualTo("storybook/1/na/01.png"));
        Assert.That(TablePath.ResolveEntry(both.Contains, "storybook/1/01.png", "kr"), Is.EqualTo("storybook/1/01.png"));
        Assert.That(TablePath.ResolveEntry(both.Contains, "storybook/2/01.png", "na"), Is.Null);
    }

    /// <summary>StoryBook (in 0x88): the book id and nothing after it.</summary>
    [Test]
    public void TheStoryBookPacketIsTheBookId()
    {
        var w = new ByteWriter();
        w.WriteInt(39000001);
        var m = StoryBookPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(m.BookId, Is.EqualTo(39000001));
    }

    /// <summary>
    /// The viewer run by its movie on the first story book (39000001): the packet opens it at the first spread with the
    /// page texts in m_left / m_right, m_prev off (alpha 0.3) and m_next on; the short keys Page Up and Page Down are taken
    /// while it is up. onNext (any case) and Page Down turn on, Page Up turns back; the close gives the keys back and resets
    /// the book.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheViewerMovieShowsTheBookAndTurnsWithButtonsAndKeys(string variable)
    {
        var t = Tables();
        const int id = 39000001;
        var b = t.StoryBooks.GetData(id);
        Assert.That(b, Is.Not.Null);
        var model = new UiModel(t) { HasLocalPlayer = true, Keys = new KeyTable(packs, "en") };
        var book = new CartoonBook(() => t.StoryBooks);
        CartoonDialogController c = null;
        UiHost h = null;
        Player p = null;
        book.OnPacket(id, null, () =>
        {
            c = new CartoonDialogController(book);
            var (rt, pl) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p = pl;
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k;
            h = new UiHost(p, c, model);
            Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
            foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        });
        Assert.That(c, Is.Not.Null, "the packet opened the viewer");
        Assert.That((c.LoadLayer, c.EntityLayer), Is.EqualTo((CommonDepth.Dialog, 4)));
        string Text(string side) => Rt.ToString(h.Get(h.Child("textField", h.Child(side)), "htmlText"));
        bool Enabled(string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        double Alpha(string n) => Math.Round(Rt.ToNumber(h.Get(h.Child(n), "alpha")), 2);
        int per = OnePage(b.Type) ? 1 : 2;

        Assert.That(Text("m_left"), Does.Contain(Plain(b.Pages[1].Text)));
        if (per == 2 && b.Pages.TryGetValue(2, out var right)) Assert.That(Text("m_right"), Does.Contain(Plain(right.Text)));
        Assert.That((Enabled("m_prev"), Alpha("m_prev")), Is.EqualTo((false, 0.3)));
        Assert.That((Enabled("m_next"), Alpha("m_next")), Is.EqualTo((b.MaxPage > per, b.MaxPage > per ? 1.0 : 0.3)));
        Assert.That(model.Keys.IsShortKey(CartoonBook.PrevKey) && model.Keys.IsShortKey(CartoonBook.NextKey), Is.True);

        if (b.MaxPage > per)
        {
            Assert.That(c.OnCallback("ONNEXT", Array.Empty<object>()), Is.True);
            Assert.That(book.Page, Is.EqualTo(2 * per));
            Assert.That((Enabled("m_prev"), Alpha("m_prev")), Is.EqualTo((true, 1.0)));
            Assert.That(c.KeyDown(CartoonBook.PrevKey), Is.True);
            Assert.That(book.Page, Is.EqualTo(per));
            Assert.That(Text("m_left"), Does.Contain(Plain(b.Pages[1].Text)));
            Assert.That(c.KeyDown(CartoonBook.NextKey), Is.True);
            Assert.That(book.Page, Is.EqualTo(2 * per));
            c.KeyUp(CartoonBook.NextKey);
            Assert.That(c.OnCallback("onPrev", Array.Empty<object>()), Is.True);
            Assert.That(book.Page, Is.EqualTo(per));
        }
        Assert.That(c.KeyDown(0x41), Is.False, "other keys go on");
        Assert.That(c.OnCallback("onSomething", Array.Empty<object>()), Is.False);

        c.Close();
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(model.Keys.IsShortKey(CartoonBook.PrevKey) || model.Keys.IsShortKey(CartoonBook.NextKey), Is.False);
        Assert.That((book.BookId, book.Page), Is.EqualTo((0, 0)));
    }

    /// <summary>The page text as the html text field shows it: tags dropped (the test compares a piece of it).</summary>
    static string Plain(string s)
    {
        var x = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
        int nl = x.IndexOfAny(new[] { '\n', '\r' });
        x = nl >= 0 ? x[..nl] : x;
        return x.Length > 20 ? x[..20] : x;
    }
}
