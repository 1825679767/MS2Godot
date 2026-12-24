using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_page.tscn; args after `--`: --size WxH, --dpi N, --side N (safe edge left and right), --text N
/// (text size in percent), --shot-dir DIR): a page with every part the windows for fingers are made of, in each of its states. Each
/// picture is measured (<see cref="PhoneMeasure"/>). Then faults are put in, one at a time: each must be found by the part's name.
/// Quits with 0 when every step holds, else 1.
/// </summary>
public partial class PhonePageCheck : Node
{
    sealed class PageHost(PhoneWindow w) : PhoneWindowHost("phone page", w, 1, 1)
    {
        public override void Release() { }
    }

    sealed partial class PageCanvas(PhoneWindowHost host, UiAssets assets, PhoneArt art, PhoneInk ink, Action<string> missing)
        : PhoneCanvas("phone page", host, assets, art, ink, _ => null, missing);

    sealed class Page : PhoneWindow
    {
        public readonly PhoneArea Sheet, Middle, Grid, Side;
        public readonly PhoneSheet Shown = new();
        public int Slots = 48, Chosen = 1, Tab, Category;
        public string[] Names = { "Sort", "Dismantle", "More" };
        public string[] Tabs = { "Gear", "Outfits", "Badges" };
        public string[] Kinds = { "All", "Gear", "Outfits", "Potions", "Other", "Pets", "Tools" };
        /// <summary>Puts a fault into an area after it was laid out.</summary>
        public Action<PhoneArea> Plant;

        public Page(PhoneKit kit) : base(kit)
        {
            int side = M.S(248), grid = 4 * M.S(188) + 5 * M.Gap;
            Side = AddArea("kinds", Inside.Right - side, side, list: true);
            Grid = AddArea("grid", Side.Box.X - M.Gap - grid, grid, list: true);
            int middle = M.S(794);
            Middle = AddArea("middle", Grid.Box.X - M.Gap - middle, middle);
            Sheet = AddArea("details", Inside.X, Middle.Box.X - M.Gap - Inside.X, list: true);
            (MoneyEdges, SearchEdges, CloseEdges) = (Middle.Box, Grid.Box, Side.Box);
            SetTitle("", null);
            Amounts("1,234,567", "890");
            SearchHint = "Search";
            Fill();
        }

        public void Amounts(params string[] numbers) =>
            SetMoney(numbers.Select((n, i) => new PhoneMoney("amount " + i, i == 0 ? "component_v1#export_icon_meso" : "component_v1#export_icon_merat", n, () => { })));

        public void Fill(string name = "Name of a thing", string word = "Word")
        {
            Shown.Clear();
            (Shown.Slot, Shown.Name, Shown.Under, Shown.Limit) = (0, name, word + " under it", word + " 60");
            foreach (var t in new[] { word, "This one" }) Shown.Tabs.Add(new PhoneKit.Cell(t, t, () => { }));
            Shown.Lines.Add(new PhoneLine(PhoneLineKind.Head, word, PhoneKit.Gold));
            for (int i = 0; i < 9; i++) Shown.Lines.Add(new PhoneLine(PhoneLineKind.Main, $"{word} {1000 + 37 * i}", PhoneKit.White, i % 2 == 0 ? "+12" : "-3", i % 2 == 0 ? PhoneKit.Good : PhoneKit.Bad));
            Shown.Lines.Add(new PhoneLine(PhoneLineKind.Head, word, PhoneKit.Gold));
            for (int i = 0; i < 6; i++) Shown.Lines.Add(new PhoneLine(PhoneLineKind.Small, $"{word} of a smaller line that is long enough to need a second one {i}", 0x91a8ff));
            foreach (var t in new[] { word + " a", word + " b", word + " c" }) Shown.Row.Add(new PhoneKit.Cell(t, t, () => { }));
            Shown.Small.Add(new PhoneKit.Cell("lock", null, () => { }, Icon: "lock"));
            Shown.Small.Add(new PhoneKit.Cell("more", Names[2], () => { }));
            Shown.Main = new PhoneKit.Cell("main", word, () => { }, Look: PhoneLook.Yellow);
            MarkAll();
        }

        public void None(string say) { Shown.Clear(); (Shown.Nothing, Shown.Empty) = (true, say); MarkAll(); }

        protected override void Build(PhoneArea a)
        {
            if (a == Sheet) BuildSheet(a, Shown);
            else if (a == Middle)
            {
                var content = ContentOf(a);
                a.Parts.Add(Kit.Text("words", Names[0], M.S(56), PhoneKit.Gold, content.X + content.W / 2, content.Y + M.S(60), PhoneAlign.Middle, content.W));
                a.Parts.Add(Kit.Button("wide", new PhoneRect(content.X, content.Y + M.S(120), content.W, M.Button), Names[1], () => { }));
                Kit.TabRow(a.Parts, "sets", FootOf(a), Tabs.Select((t, i) => new PhoneKit.Cell("set " + i, t, () => { })).ToList(), 0, M.Big);
            }
            else if (a == Side)
            {
                var v = new PhoneRect(a.Box.X + M.CellGap, a.Box.Y + M.CellGap, a.Box.W - 2 * M.CellGap, a.Box.H - 2 * M.CellGap);
                Kit.Column(a, "kinds", v, M.S(204), Kinds.Select((k, i) => new PhoneKit.Cell("kind " + i, k, () => { Category = i; Mark(Side); }, Icon: "component_v1#export_common_mainmanu@0")).ToList(), Category);
            }
            else
            {
                var content = ContentOf(a);
                Kit.TabRow(a.Parts, "tabs", new PhoneRect(content.X, content.Y, content.W, M.Button), Tabs.Select((t, i) => new PhoneKit.Cell("tab " + i, t, () => { Tab = i; Mark(Grid); })).ToList(), Tab, M.Big);
                var view = new PhoneRect(content.X, content.Y + M.Button + M.Gap, content.W, content.H - M.Button - M.Gap);
                Kit.Slots(a.List, view, 4, M.S(188), Slots, i => "slot " + i, i => { Chosen = i; Reframe(Grid); });
                foreach (var p in a.List.Parts) p.Chosen = p.Slot == Chosen;
                Kit.ButtonRow(a.Parts, "foot", FootOf(a), new[]
                {
                    new PhoneKit.Cell("expand", "28/48", () => { }, Icon: "uimyinfodialog#myinfo_button_statpoint_plus:dark"), new PhoneKit.Cell("sort", Names[0], () => { }),
                    new PhoneKit.Cell("break", Names[1], () => { }, Why: "Nothing to take apart"), new PhoneKit.Cell("menu", Names[2], OpenMenu),
                }, M.Small, column: true);
            }
            Plant?.Invoke(a);
        }

        public void OpenMenu() => ShowMenu("menu", Grid, new[] { new PhoneKit.Cell("one", Names[0], () => { }), new PhoneKit.Cell("two", Names[1], () => { }, Why: "Not now"), new PhoneKit.Cell("three", Names[2], () => { }) });
        public void OpenAmounts() => ShowAmounts("amounts", "Amounts", MoneyEdges, new[] { ("Red", "1,000"), ("Blue", "999,999,999"), ("Free ones", "7") }, "component_v1#export_icon_merat");
        public void Number() => AskNumber(new PhoneNumberAsk("How many?", 1, 250, 1, "Yes", "No", _ => { }));
        public void Question() => AskQuestion(new PhoneQuestion("Sure?", "A question that is long enough to take more than one line of the box it stands in, so that the lines are measured too.", "Yes", "No", () => { }, true));
        public void Write(string text) => ShowSearch(text, false);
        public void Place() => StartPlacing("Tap a place", (a, p) => p.Kind == PhoneKind.Slot && p.Slot % 3 == 0, (_, _) => { });
        public void Again() => MarkAll();
        public void Picture(string title, string icon) => SetTitle(title, icon);
        public int FootMiddle => FootTop + M.Foot / 2;
        protected override void AskClose() { }
    }

    readonly List<string> fails = new();
    string shotDir;
    int shot;
    Page page;
    PageCanvas canvas;
    PhoneInk ink;
    PhoneArt art;
    PhoneWindowHost host;

    static string Arg(string name, string none) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? none;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone page FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<PhoneMeasure> Look(string name)
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null && name != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        return PhoneMeasure.Of(page, ink, art, image);
    }

    async Task State(string name, Action into, Action back = null)
    {
        into?.Invoke();
        var c = await Look(name);
        GD.Print($"phone page {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        back?.Invoke();
    }

    public override void _Ready() => _ = RunAll();

    async Task RunAll()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); GD.Print("phone page FAIL: " + e); }
        GD.Print(fails.Count == 0 ? "phone page OK" : $"phone page: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var size = Arg("--size", "3120x1440").Split('x').Select(int.Parse).ToArray();
        int dpi = int.Parse(Arg("--dpi", "512")), side = int.Parse(Arg("--side", "145")), text = int.Parse(Arg("--text", "100"));
        shotDir = Arg("--shot-dir", null);
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size[0], size[1]));
        ScreenMode.UseWindowPixels(GetWindow());
        await Frames(5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == size[0] && (int)have.Y == size[1], $"the window is {have}, not {size[0]}x{size[1]}");

        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var metrics = new PhoneMetrics(new PhoneScreen(size[0], size[1], dpi, Left: side, Right: side), 2826, text / 100.0);
        art = PhoneArt.Finish(PhoneArt.Start(assets, metrics, new[] { "component_v1#export_common_mainmanu@10", "component_v1#export_common_mainmanu@0", "component_v1#export_icon_meso", "component_v1#export_icon_merat", "uimyinfodialog#myinfo_button_statpoint_plus:dark" }));
        foreach (var name in art.Missing) Check(false, "no picture for " + name);
        ink = new PhoneInk(assets, art.Shape);
        page = new Page(new PhoneKit(metrics, ink));
        page.Picture("Page", "component_v1#export_common_mainmanu@10");
        host = new PageHost(page);
        canvas = new PageCanvas(host, assets, art, ink, what => Check(false, "missing: " + what));
        var layer = new CanvasLayer { Layer = 100 };
        AddChild(layer);
        layer.AddChild(new ColorRect { Color = new Color(0.35f, 0.5f, 0.4f), Size = new Vector2(size[0], size[1]) });
        layer.AddChild(canvas);

        await State("page", null);
        await State("tab", () => { page.Tab = 2; page.Category = 3; page.Again(); });
        await State("nothing", () => page.None("Tap a thing to see what it is"), () => page.Fill());
        await State("one-amount", () => page.Amounts("0"));
        await State("large-amounts", () => page.Amounts("9,999,999,999", "9,999,999"), () => page.Amounts("1,234,567", "890"));
        await State("long-names", () =>
        {
            page.Names = new[] { "Aufr\u00e4umen und sortieren", "Zerlegungswerkstatt", "Weitere Funktionen" };
            page.Tabs = new[] { "Ausr\u00fcstungsgegenst\u00e4nde", "Verkleidungen", "Abzeichen" };
            page.Kinds = new[] { "Alle Gegenst\u00e4nde", "Ausr\u00fcstung", "Verkleidungen", "Verbrauchsg\u00fcter", "Sonstiges", "Begleiter", "Werkzeuge" };
            page.Fill("Ein au\u00dferordentlich langer Name, der in keine einzige Zeile hineinpasst", "Verst\u00e4rkung");
        }, () =>
        {
            page.Names = new[] { "Sort", "Dismantle", "More" };
            page.Tabs = new[] { "Gear", "Outfits", "Badges" };
            page.Kinds = new[] { "All", "Gear", "Outfits", "Potions", "Other", "Pets", "Tools" };
            page.Fill();
        });
        await State("written", () => page.Write("a word"), () => page.Write(""));
        // a finger holds the lists, so they may stand between two rows
        void Hold(PhoneArea a, int at) { a.List.Scroll.Jump(at); a.List.Scroll.Press(0, 0); }
        await State("swiped", () => { Hold(page.Grid, 137); Hold(page.Sheet, 91); Hold(page.Side, 150); page.Again(); },
            () => { foreach (var a in new[] { page.Grid, page.Sheet, page.Side }) { a.List.Scroll.Cancel(); a.List.Scroll.Jump(0); } page.Again(); });
        await State("placing", page.Place, page.Back);
        await State("menu", page.OpenMenu, page.ClosePopup);
        await State("amounts", page.OpenAmounts, page.ClosePopup);
        await State("number", page.Number, page.ClosePopup);
        await State("question", page.Question, page.ClosePopup);
        await State("note", () => page.Say("Nothing to take apart"));
        while (page.Counting) await Frames(1);
        await Swipe();
        await Planted();
    }

    void Mouse(bool? down, double x, double y)
    {
        if (down == true) page.MouseDown(x, y);
        else if (down == false) page.MouseUp(x, y, false);
        else page.MouseMove(x, y);
    }

    /// <summary>The list stands under the finger in the picture of the same frame, and nothing is laid out or drawn again.</summary>
    async Task Swipe()
    {
        var view = page.Grid.List.View;
        double x = view.X + view.W / 2.0, y = view.Bottom - 60;
        Mouse(true, x, y);
        Mouse(null, x, y - metricsSwipe());
        var c = await Look(null);
        double from = y - metricsSwipe();
        int before = page.Grid.List.Scroll.Offset;
        long bytes = long.MaxValue;     // down, up and down again: what the runtime makes once is not a move's
        for (int round = 0; round < 3; round++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 100; i++) Mouse(null, x, round == 1 ? from - 100 + i : from - i);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - start);
        }
        Check(bytes == 0, $"{bytes} bytes in 100 moves");
        Check(page.Grid.List.Scroll.Offset - before == 100, $"the list moved {page.Grid.List.Scroll.Offset - before} under a finger that moved 100");
        Check(!page.Dirty, "a swipe marks an area to be drawn again");
        GD.Print($"phone page swipe: {bytes} bytes in 100 moves");
        c = await Look("swiping");
        foreach (var f in c.Faults) Check(false, "swiping: " + f);
        Mouse(false, x, from - 100);
        while (page.Counting) await Frames(1);
        page.Grid.List.Scroll.Jump(0);
        page.Again();
        double metricsSwipe() => page.M.Swipe + 4;
    }

    async Task Planted()
    {
        static PhoneText Moved(PhoneText t, int x, int y) => t with { X = t.X + x, Y = t.Y + y };
        var plants = new (string Name, string Part, Action<PhoneArea> Do)[]
        {
            ("a text 3 pixels to the right", "grid / sort", a => { if (a.Find("sort") is { } p) p.Texts[0] = Moved(p.Texts[0], 3, 0); }),
            ("a text 3 pixels down", "grid / tab 1", a => { if (a.Find("tab 1") is { } p) p.Texts[0] = Moved(p.Texts[0], 0, 3); }),
            ("a picture 3 pixels to the left", "grid / expand", a => { if (a.Find("expand") is { } p) p.Icons[0] = p.Icons[0] with { Box = p.Icons[0].Box.Moved(-3, 0) }; }),
            ("a button 2 pixels taller than its row", "grid / menu", a => { if (a.Find("menu") is { } p) p.Box = new PhoneRect(p.Box.X, p.Box.Y, p.Box.W, p.Box.H + 2); }),
            ("a gap 4 pixels wider", "grid / foot", a => { if (a.Find("sort") is { } p) { p.Box = p.Box.Moved(4, 0); p.Texts[0] = Moved(p.Texts[0], 4, 0); } }),
            ("a button too small for a finger", "details / lock", a => { if (a.Find("lock") is { } p) p.Box = p.Box.Less(20); }),
            ("a text over a button", "details / details name", a => { if (a.Parts.FirstOrDefault(p => p.Kind == PhoneKind.Text) is { } p && a.Name == "details") { p.Name = "details name"; p.Texts[0] = p.Texts[0] with { Y = page.FootMiddle }; } }),
            ("a frame cut at the edge of its list", "grid / ", a => { if (a.Name == "grid") a.List.Rim = 0; }),
            ("the frame of a slot under the edge of its list", "grid / list", a =>
            {
                if (a.Name != "grid") return;
                a.List.Rim = page.M.Gap;
                foreach (var p in a.List.Parts) p.Chosen = p.Box.Y == a.List.View.H + page.M.Gap;
            }),
            ("a cell cut at the end of its column", "kind", a => { if (a.Find("kinds next") != null) { a.List.View = a.List.View with { H = a.List.View.H - 20 }; a.List.Sized(); } }),
            ("a close button that leaves its edge", "title bar / close", a => { }),
            ("an amount out of the middle", "title bar / money", a => { }),
        };
        var kinds = page.Kinds;
        page.Kinds = Enumerable.Range(0, 24).Select(i => kinds[i % kinds.Length]).ToArray();     // more than a column of any screen holds
        foreach (var (name, part, put) in plants)
        {
            page.Plant = put;
            page.Again();
            if (name.StartsWith("a close") || name.StartsWith("an amount"))
            {
                // the title bar is laid out by the window itself
                page.Settle();
                if (name.StartsWith("a close")) { var p = page.Bar.Find("close"); p.Box = p.Box.Moved(-5, 0); p.Icons[0] = p.Icons[0] with { Box = p.Icons[0].Box.Moved(-5, 0) }; }
                else { var p = page.Bar.Find("money"); for (int i = 0; i < p.Texts.Count; i++) p.Texts[i] = Moved(p.Texts[i], 8, 0); for (int i = 0; i < p.Icons.Count; i++) p.Icons[i] = p.Icons[i] with { Box = p.Icons[i].Box.Moved(8, 0) }; }
            }
            var c = await Look(null);
            Check(c.Faults.Any(f => f.StartsWith(part)), $"planted {name}: not found at {part}; found: {string.Join("; ", c.Faults)}");
            GD.Print($"phone page planted {name}: {c.Faults.FirstOrDefault(f => f.StartsWith(part)) ?? "NOT FOUND"}");
        }
        // what is drawn elsewhere than the layout says
        page.Plant = null;
        page.Kinds = kinds;
        page.Again();
        await Frames(3);
        canvas.Position += new Vector2(3, 0);
        var off = await Look(null);
        Check(off.Faults.Any(f => f.Contains("drawn at")), "a window drawn 3 pixels beside its layout is not found");
        canvas.Position -= new Vector2(3, 0);
        page.Again();
        await State("after", null);
    }
}
