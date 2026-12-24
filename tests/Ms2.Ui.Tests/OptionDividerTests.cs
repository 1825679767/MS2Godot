using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>riyukuro/MS2Godot#242: the rows of ours follow the client's row layout on every page: one section line between
/// neighbouring row blocks (never two lines with no row between them), every line of ours at the x most of the page's
/// lines share, the slider labels of ours at one x and our check boxes at the page's check box x.</summary>
[DataFixture]
public class OptionDividerTests
{
    sealed record Item(AsDisplayObject Obj, double Y, double X, bool Line, bool Own);

    static double Num(UiHost h, object o, string n) => Rt.ToNumber(h.Get(o, n));

    static List<Item> VisibleChildren(UiHost h, AsDisplayObject tab, HashSet<AsDisplayObject> own, string listClass)
    {
        var list = new List<Item>();
        for (int i = 0, n = Rt.ToInt32(h.Get(tab, "numChildren")); i < n; i++)
        {
            if (h.Invoke(tab, "getChildAt", (double)i) is not AsDisplayObject c || !Rt.ToBoolean(h.Get(c, "visible"))) continue;
            string name = Rt.ToString(h.Get(c, "name"));
            if (name.EndsWith("TipArea", StringComparison.Ordinal)) continue;          // over its label
            if (listClass != null && c.Class?.Name == listClass) continue;   // a dropdown's list (parked under the rows)
            list.Add(new Item(c, Num(h, c, "y"), Num(h, c, "x"), c.Class?.Name == "bg_inven_line", own.Contains(c)));
        }
        list.Sort((a, b) => a.Y.CompareTo(b.Y));
        return list;
    }

    static double CommonLineX(List<Item> items, double fallback)
    {
        var g = items.Where(i => i.Line).GroupBy(i => i.X).OrderByDescending(x => x.Count()).FirstOrDefault();
        return g?.Key ?? fallback;
    }

    /// <summary>Every page of the dialog, each opened by its list entry: no two lines without a row between them, the
    /// lines under our first row at the page's line x, our slider labels at one x, our check boxes at the page's check box
    /// x (the Graphics page's on our own pages). Before, a block of ours under a client row ending with a line added a
    /// second line, and our lines sat at the Graphics page's x 0 line.</summary>
    [Test]
    [GameData]
    public void EveryPageHasOneLineBetweenRowBlocks()
    {
        var store = new GameOptionTests.Store();
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var d = host.Dialog;
        var map = GameOptionTests.MapTabs(h, host);
        var graphic = h.Invoke(h.Entity, "getTabComponent", d.MovieIndex(6)) as AsDisplayObject;
        var vsync = h.Get(graphic, "m_vsync") as AsDisplayObject;
        double graphicCheckX = Num(h, vsync, "x");
        string checkClass = vsync?.Class?.Name;
        string listClass = (h.Get(h.Get(graphic, "m_shadow"), "m_dropdownAni") as AsObject)?.Class?.Name;
        Assert.That(listClass, Is.Not.Null);
        var labelXs = new List<(string, double)>();
        int pages = 0, ownRows = 0;
        foreach (var (index, at) in map)
        {
            GameOptionTests.SelectAt(h, at.Opt, at.Cat);
            var page = d.GetPageByIndex(index);
            if (page?.Extras?.Rows is not { Count: > 0 } rows) continue;
            var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
            Assert.That(tab, Is.Not.Null, $"page {index} is in the container");
            var own = new HashSet<AsDisplayObject>();
            var checks = new List<AsDisplayObject>();
            var sliderLabels = new List<(string, AsDisplayObject)>();
            foreach (var r in rows)
            {
                if (string.IsNullOrEmpty(r.Name)) continue;
                if (h.Invoke(tab, "getChildByName", r.Name) is AsDisplayObject o)
                {
                    own.Add(o);
                    if (r.Kind == OwnRowKind.Check) checks.Add(o);
                }
                if (h.Invoke(tab, "getChildByName", ExperimentalOptionPage.LabelName(r.Name)) is AsDisplayObject l)
                {
                    own.Add(l);
                    if (r.Kind == OwnRowKind.Slider) sliderLabels.Add((r.Name, l));
                }
            }
            bool ownPage = page is OwnOptionPage;
            var items = VisibleChildren(h, tab, own, listClass);
            // our lines are the lines among our rows (the page's client lines above our first row are the client's)
            double firstOwn = items.Where(i => i.Own).Select(i => i.Y).DefaultIfEmpty(double.NaN).Min();
            if (double.IsNaN(firstOwn)) continue;   // every row of ours here is hidden
            pages++;
            ownRows += own.Count;
            double lineX = CommonLineX(items, double.NaN);
            double checkX = ownPage ? graphicCheckX
                : items.Where(i => !i.Own && i.Obj.Class?.Name == checkClass).Select(i => i.X).DefaultIfEmpty(graphicCheckX).First();
            string where = $"page {index} ({page.Id})";
            for (int i = 1; i < items.Count; i++)
                Assert.That(items[i].Line && items[i - 1].Line, Is.False,
                    $"{where}: two lines with no row between them at y {items[i - 1].Y} and {items[i].Y}");
            foreach (var it in items.Where(i => i.Line && i.Y >= firstOwn))
                Assert.That(it.X, Is.EqualTo(lineX), $"{where}: the line at y {it.Y} sits at the page's line x");
            foreach (var c in checks.Where(c => Rt.ToBoolean(h.Get(c, "visible"))))
                Assert.That(Num(h, c, "x"), Is.EqualTo(checkX), $"{where}: {Rt.ToString(h.Get(c, "name"))} at the page's check box x");
            foreach (var (n, l) in sliderLabels) labelXs.Add(($"{where} {n}", Num(h, l, "x")));
        }
        Assert.That(pages, Is.GreaterThan(20), "the pages with rows of ours");
        TestContext.WriteLine($"{pages} pages, {ownRows} objects of ours, {labelXs.Count} slider labels");
        Assert.That(labelXs, Is.Not.Empty);
        foreach (var (n, x) in labelXs) Assert.That(x, Is.EqualTo(labelXs[0].Item2), $"{n}: the slider labels share one x");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>Our slider rows on a client page keep that page's own slider steps (line to slider, slider to next line):
    /// the Camera and Interface pages 38 and 33, the Sound page 30 and 23, the Gamepad page 35 and 37 (its lines come with
    /// its configUI); the line of ours under a client slider too, and our lines at the page's line x.
    /// Before, ours used the Sound page's on every page, tighter than the client's rows above them.</summary>
    [TestCase(1, 38, 33)]
    [TestCase(2, 38, 33)]
    [TestCase(7, 30, 23)]
    [TestCase(8, 35, 37)]
    [GameData]
    public void SlidersKeepThePagesSteps(int pageId, double lineToSlider, double sliderToLine)
    {
        var store = new GameOptionTests.Store();
        var (h, host) = GameOptionTests.Load(0, setup: x =>
        {
            x.Features.Add(0xb5);   // the dialog makes the Gamepad page in its constructor
            x.Dialog = x.Movie.Dialog = new GameOptionDialog(x);
            x.Dialog.AddOwnPages(store);
        });
        int index = host.Dialog.MovieIndex(pageId);
        var map = GameOptionTests.MapTabs(h, host);
        Assert.That(map.TryGetValue(index, out var at), Is.True, $"page {pageId} is in the lists");
        GameOptionTests.SelectAt(h, at.Opt, at.Cat);
        var page = host.Dialog.GetPageByIndex(index);
        var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
        var own = new HashSet<AsDisplayObject>();
        foreach (var r in page.Extras.Rows)
            if (!string.IsNullOrEmpty(r.Name) && h.Invoke(tab, "getChildByName", r.Name) is AsDisplayObject o) own.Add(o);
        string sliderClass = own.Select(o => o.Class?.Name).First(n => n == "export_slider_gauge");
        var items = VisibleChildren(h, tab, own, null);
        var lines = items.Where(i => i.Line).Select(i => i.Y).ToList();
        double firstOwn = items.Where(i => i.Own).Min(i => i.Y);
        double lineX = CommonLineX(items.Where(i => i.Y < firstOwn).ToList(), double.NaN);
        foreach (var it in items.Where(i => i.Line && i.Y > firstOwn))
            Assert.That(it.X, Is.EqualTo(lineX), $"our line at y {it.Y} at the page's line x");
        int client = 0, ours = 0;
        foreach (var it in items.Where(i => i.Obj.Class?.Name == sliderClass))
        {
            // the lines right above and right below it (none under the page's last row)
            double above = lines.Where(y => y < it.Y).DefaultIfEmpty(double.NaN).Max();
            double below = lines.Where(y => y > it.Y).DefaultIfEmpty(double.NaN).Min();
            string what = $"{(it.Own ? "our" : "the client's")} {Rt.ToString(h.Get(it.Obj, "name"))} at y {it.Y}";
            Assert.That(it.Y - above, Is.EqualTo(lineToSlider).Within(0.6), $"{what}: from the line above");
            if (!double.IsNaN(below)) Assert.That(below - it.Y, Is.EqualTo(sliderToLine).Within(0.6), $"{what}: to the line below");
            if (it.Own) ours++; else client++;
        }
        Assert.That(client, Is.GreaterThanOrEqualTo(2), "sliders of the client's");
        Assert.That(ours, Is.GreaterThanOrEqualTo(1), "sliders of ours");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The dropdowns of ours between two section lines share one x and one width, the row with a custom value's
    /// field (the frame limit) too, whose field sits right of its dropdown; and every fixed item's text fits the box
    /// (168 wide shows whole). Before, the frame limit's dropdown stood 34 right of the background limit's, and the pad
    /// prompt style read "Original (the game's own,".</summary>
    [Test]
    [GameData]
    public void DropdownsOfOneBlockAlign()
    {
        const double textRoom = 170;
        var store = new GameOptionTests.Store();
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(store));
        int seen = 0, inputs = 0;
        foreach (var (index, at) in GameOptionTests.MapTabs(h, host))
        {
            GameOptionTests.SelectAt(h, at.Opt, at.Cat);
            if (host.Dialog.GetPageByIndex(index)?.Extras?.Rows is not { Count: > 0 } rows) continue;
            var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
            double x = double.NaN, w = double.NaN;
            foreach (var r in rows)
            {
                if (r.Kind is OwnRowKind.Line or OwnRowKind.Header) x = double.NaN;
                if (r.Kind != OwnRowKind.Choice || h.Invoke(tab, "getChildByName", r.Name) is not AsDisplayObject dd) continue;
                if (double.IsNaN(x)) x = Num(h, dd, "x");
                if (double.IsNaN(w)) w = Num(h, dd, "width");
                Assert.That(Num(h, dd, "x"), Is.EqualTo(x).Within(0.01), $"{r.Name}: at its block's dropdown x");
                Assert.That(Num(h, dd, "width"), Is.EqualTo(w).Within(0.01), $"{r.Name}: as wide as the page's others");
                if (!string.IsNullOrEmpty(r.SecondaryName) && h.Invoke(tab, "getChildByName", r.SecondaryName) is AsDisplayObject ti)
                {
                    inputs++;
                    Assert.That(Num(h, ti, "x"), Is.GreaterThan(x + w).And.LessThan(x + w + 20), $"{r.SecondaryName}: right of its dropdown");
                    double lineEnd = VisibleChildren(h, tab, [], null).Where(i => i.Line).Max(i => Num(h, i.Obj, "x") + Num(h, i.Obj, "width"));
                    double fieldEnd = Num(h, ti, "x") + Num(h, ti, "width");
                    TestContext.WriteLine($"{r.SecondaryName}: ends at {fieldEnd}, the section lines at {lineEnd}");
                    Assert.That(fieldEnd, Is.LessThanOrEqualTo(lineEnd), $"{r.SecondaryName}: inside the page, where its section lines end");
                }
                seen++;
                if (h.Invoke(tab, "getChildByName", ExperimentalOptionPage.LabelName(r.Name)) is not AsTextField label
                    || r.Name is "m_audioDevice" or "m_ttsVoice") continue;   // the machine's own names
                string old = Rt.ToString(h.Get(label, "text"));
                foreach (string item in r.Items ?? [])
                {
                    h.Set(label, "text", item);
                    Assert.That(Num(h, label, "textWidth"), Is.LessThanOrEqualTo(textRoom), $"{r.Name}: \"{item}\" fits its box");
                }
                h.Set(label, "text", old);
            }
        }
        Assert.That(seen, Is.GreaterThan(15));
        Assert.That(inputs, Is.EqualTo(1), "the frame limit's custom value");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>At every text size our dropdowns and the custom value's field end inside the page (where its section lines end) and
    /// a dropdown starts right of its label as drawn. Before, the dropdowns were placed by the 100 % label.</summary>
    [TestCase(100)]
    [TestCase(125)]
    [TestCase(150)]
    [GameData]
    [NonParallelizable]   // sets DrawnText.Percent, which every controller reads
    public void DropdownsClearTheirLabelsAtEveryTextSize(int percent)
    {
        var was = Accessibility.DrawnText.Percent;
        Accessibility.DrawnText.Percent = () => percent;
        try
        {
            var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(new GameOptionTests.Store()));
            int seen = 0;
            foreach (var (index, at) in GameOptionTests.MapTabs(h, host))
            {
                GameOptionTests.SelectAt(h, at.Opt, at.Cat);
                if (host.Dialog.GetPageByIndex(index)?.Extras?.Rows is not { Count: > 0 } rows) continue;
                var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
                var lines = VisibleChildren(h, tab, [], null).Where(i => i.Line).ToList();
                double end = lines.Count == 0 ? double.NaN : lines.Max(i => Num(h, i.Obj, "x") + Num(h, i.Obj, "width"));
                foreach (var r in rows)
                {
                    if (r.Kind != OwnRowKind.Choice || h.Invoke(tab, "getChildByName", r.Name) is not AsDisplayObject dd
                        || h.Invoke(tab, "getChildByName", ExperimentalOptionPage.LabelName(r.Name)) is not AsTextField label) continue;
                    double right = Num(h, dd, "x") + Num(h, dd, "width");
                    if (!string.IsNullOrEmpty(r.SecondaryName) && h.Invoke(tab, "getChildByName", r.SecondaryName) is AsDisplayObject ti)
                        right = Num(h, ti, "x") + Num(h, ti, "width");
                    double text = Num(h, label, "x") + Accessibility.DrawnText.Width(h, label);
                    TestContext.WriteLine($"{percent} %, {r.Name}: text to {text:0.#}, box {Num(h, dd, "x"):0.#}, ends {right:0.#} of {end:0.#}");
                    Assert.That(Num(h, dd, "x"), Is.GreaterThanOrEqualTo(text), $"{r.Name}: right of its label");
                    if (!double.IsNaN(end)) Assert.That(right, Is.LessThanOrEqualTo(end + 0.01), $"{r.Name}: inside the page");
                    seen++;
                }
            }
            Assert.That(seen, Is.GreaterThan(15));
            Assert.That(h.RT.Errors, Is.Empty);
        }
        finally { Accessibility.DrawnText.Percent = was; }
    }

    /// <summary>The frame limit's number field shows only while the dropdown stands on Custom, and is never empty then. Before, it
    /// stood empty beside "Off".</summary>
    [Test]
    [GameData]
    public void CustomValueFieldShowsOnlyForCustom()
    {
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(new GameOptionTests.Store()));
        int index = host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.Performance));
        var at = GameOptionTests.MapTabs(h, host)[index];
        GameOptionTests.SelectAt(h, at.Opt, at.Cat);
        var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
        var dd = h.Invoke(tab, "getChildByName", "m_frameLimit") as AsDisplayObject;
        var field = h.Invoke(tab, "getChildByName", "m_frameLimitCustom") as AsDisplayObject;
        bool Shown() => Rt.ToBoolean(h.Get(field, "visible"));
        void Pick(int i)
        {
            h.Set(dd, "selectedIndex", i);
            h.Invoke(dd, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" }));
            host.Dialog.Update();
        }
        Assert.That(Shown(), Is.False, "off: no field");
        Pick(FrameLimiter.CustomPresetIndex);
        Assert.That(Shown(), Is.True, "custom: its field");
        Assert.That(Rt.ToString(h.Get(field, "text")), Is.EqualTo("60"));
        Pick(2);
        Assert.That(Shown(), Is.False, "a preset: no field");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The Backup and Support buttons stand in three groups (settings, support, setup and news) with one line between two
    /// groups and none inside one, and the buttons of a group do not touch. Before, a line stood under every button.</summary>
    [Test]
    [GameData]
    public void SupportButtonsStandInGroups()
    {
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(new GameOptionTests.Store()));
        int index = host.Dialog.MovieIndexOf(host.Dialog.PageOf(OwnOptionTab.Backup));
        var rows = host.Dialog.GetPageByIndex(index).Extras.Rows;
        Assert.That(string.Join(' ', rows.Select(r => r.Kind == OwnRowKind.Line ? "|" : r.Name)), Is.EqualTo(
            "m_updateCheck | m_exportSettings m_importSettings m_settingsProfiles | m_bugReportCopy m_openLogFolder | m_quickSetup m_whatsNew"));
        var at = GameOptionTests.MapTabs(h, host)[index];
        GameOptionTests.SelectAt(h, at.Opt, at.Cat);
        var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
        double bottom = double.NaN;
        foreach (var r in rows)
        {
            if (r.Kind != OwnRowKind.Button) continue;
            var b = h.Invoke(tab, "getChildByName", r.Name) as AsDisplayObject;
            TestContext.WriteLine($"{r.Name}: y {Num(h, b, "y")}, {Num(h, b, "height")} high");
            if (!double.IsNaN(bottom)) Assert.That(Num(h, b, "y") - bottom, Is.GreaterThan(0), $"{r.Name}: clear of the one above");
            bottom = Num(h, b, "y") + Num(h, b, "height");
        }
    }

    /// <summary>The reason line under a locked row starts below the row's control, a dropdown's too (its text touched the
    /// box's lower edge, at the 27 a check box takes).</summary>
    [Test]
    [GameData]
    public void LockReasonClearsItsRow()
    {
        var store = new GameOptionTests.Store();
        foreach (var ch in ExperimentalOptionPage.Choices) store.Locks[ch.Key] = "Not available here.";
        foreach (var o in ExperimentalOptionPage.Options) store.Locks[o.Key] = "Not available here.";
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(store));
        int dropdowns = 0, checks = 0;
        foreach (var (index, at) in GameOptionTests.MapTabs(h, host))
        {
            GameOptionTests.SelectAt(h, at.Opt, at.Cat);
            if (host.Dialog.GetPageByIndex(index)?.Extras?.Rows is not { Count: > 0 } rows) continue;
            var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
            foreach (var r in rows)
            {
                if (r.Kind is not (OwnRowKind.Choice or OwnRowKind.Check)
                    || h.Invoke(tab, "getChildByName", ExperimentalOptionPage.NoteName(r.Name)) is not AsDisplayObject note
                    || h.Invoke(tab, "getChildByName", r.Name) is not AsDisplayObject row) continue;
                double step = Num(h, note, "y") - Num(h, row, "y");
                if (r.Kind == OwnRowKind.Check) { checks++; Assert.That(step, Is.EqualTo(27).Within(0.01), r.Name); continue; }
                dropdowns++;
                Assert.That(step, Is.GreaterThanOrEqualTo(Num(h, row, "height")), $"{r.Name}: its reason starts under the box");
            }
        }
        Assert.That(dropdowns, Is.GreaterThan(5));
        Assert.That(checks, Is.GreaterThan(5));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>With the instrument row shown (feature 10), the non-KR configUI hides the Sound page's m_splitJobSound and
    /// the character volume had no line above it: the line comes back at the instrument row's y + 83 (its KR place) and the
    /// character volume label 7 under it, as the KR page draws them (a build that keeps the line and has no character
    /// volume row starts our rows 7 under it).</summary>
    [Test]
    [GameData]
    public void SoundSplitLineUnderTheInstrumentRow()
    {
        var store = new GameOptionTests.Store();
        var (h, host) = GameOptionTests.Load(7, setup: x => { x.Features.Add(10); x.Dialog.AddOwnPages(store); });
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var tab = h.Invoke(h.Entity, "getTabComponent", host.Dialog.MovieIndex(7)) as AsDisplayObject;
        var inst = h.Get(tab, "m_playInstrumentStep") as AsDisplayObject;
        var split = h.Get(tab, "m_splitJobSound") as AsDisplayObject;
        Assert.That(Rt.ToBoolean(h.Get(inst, "visible")), Is.True, "the instrument row shows with feature 10");
        Assert.That(Rt.ToBoolean(h.Get(split, "visible")), Is.True, "the line under it shows");
        double iy = Num(h, inst, "y");
        Assert.That(Num(h, split, "y"), Is.EqualTo(iy + 83).Within(0.01));
        // the row under the line (the character volume label; on a build without that row, our first row's label)
        double next = double.MaxValue;
        for (int i = 0, n = Rt.ToInt32(h.Get(tab, "numChildren")); i < n; i++)
            if (h.Invoke(tab, "getChildAt", (double)i) is AsDisplayObject c && Rt.ToBoolean(h.Get(c, "visible"))
                && c.Class?.Name != "bg_inven_line" && Num(h, c, "y") > iy + 83)
                next = Math.Min(next, Num(h, c, "y"));
        Assert.That(next, Is.EqualTo(iy + 83 + 7).Within(0.01), "the next row starts 7 under the line");
        if (h.Get(tab, "m_charSoundStep") is AsDisplayObject slider)
            Assert.That(Num(h, slider, "y"), Is.EqualTo(iy + 83 + 7 + 23).Within(0.01), "the character volume follows it");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A slider row's tooltip is on a hover area over its label (the client's slider keeps its tooltip for its
    /// value bubble), and a dropdown row's label shows the tip too, as the client's do: the mouse at the label's text
    /// reaches the area, which carries the row's tip; a dropdown's area ends before the dropdown.</summary>
    [TestCase(OwnRowKind.Slider)]
    [TestCase(OwnRowKind.Choice)]
    [GameData]
    public void LabelHoverReachesTheTipArea(OwnRowKind kind)
    {
        var store = new GameOptionTests.Store();
        var (h, host) = GameOptionTests.Load(0, setup: x => x.Dialog.AddOwnPages(store));
        var d = host.Dialog;
        var map = GameOptionTests.MapTabs(h, host);
        var p = h.Player;
        int tried = 0;
        foreach (var (index, at) in map)
        {
            if (d.GetPageByIndex(index) is not OwnOptionPage page) continue;
            var row = page.Rows.FirstOrDefault(r => r.Kind == kind && !string.IsNullOrEmpty(r.Tip));
            if (row.Name == null) continue;
            GameOptionTests.SelectAt(h, at.Opt, at.Cat);
            var tab = h.Invoke(h.Get(h.Entity, "m_container"), "getChildAt", 0.0) as AsDisplayObject;
            var label = h.Invoke(tab, "getChildByName", ExperimentalOptionPage.LabelName(row.Name)) as AsDisplayObject;
            var area = h.Invoke(tab, "getChildByName", GameOptionController.TipAreaName(row.Name)) as AsDisplayObject;
            Assert.That(label, Is.Not.Null);
            Assert.That(area, Is.Not.Null, $"{row.Name} has a hover area");
            if (Num(h, label, "y") > 400) continue;   // under the pane's mask without a scroll
            var r = p.Call(label, "getBounds", p.Stage);
            double x = Num(h, r, "x") + Num(h, r, "width") / 2;
            if (kind == OwnRowKind.Choice)
            {
                x = Num(h, r, "x") + 8;
                var dd = h.Invoke(tab, "getChildByName", row.Name);
                Assert.That(Num(h, area, "x") + Num(h, area, "width"), Is.LessThanOrEqualTo(Num(h, dd, "x")), $"{row.Name}: ends before the dropdown");
            }
            double y = Num(h, r, "y") + Num(h, r, "height") / 2;
            bool reached = false;
            for (AsDisplayObject t = p.MouseTarget(x, y); t != null; t = t.Parent) reached |= t == area;
            Assert.That(reached, Is.True, $"{row.Name}: the mouse at its label ({x:F0},{y:F0}) reaches the hover area");
            Assert.That(h.Get(area, "_tooltipData") is AsObject tip ? Rt.ToString(h.Get(tip, "text")) : null, Is.EqualTo(row.Tip),
                $"{row.Name}: the area carries the row's tip");
            tried++;
        }
        Assert.That(tried, Is.GreaterThanOrEqualTo(3));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
