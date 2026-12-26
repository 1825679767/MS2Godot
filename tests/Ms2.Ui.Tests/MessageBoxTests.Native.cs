using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The message boxes the engine draws, held against the same boxes of the movie: every type opens in both, and both must
/// give the same answers and stand at the same places.</summary>
public partial class MessageBoxTests
{
    sealed class AllBoxes : MessageBoxWindow
    {
        public double Wide;
        protected override bool TakesQuantities => true;
        protected override bool TakesTexts => true;
        protected override double Widest => Wide;
    }

    static MessageBoxItem Potion()
    {
        var e = new MessageBoxItem { Item = Ms2.Ui.Items.Item.Create(tables.Items, 20000028, 1), Count = 3, Max = 1234, Price = 1200, UnitCount = 1 };
        e.SetName("Red Potion", false, 1, null);
        return e;
    }

    /// <summary>A box of a type with everything that type shows.</summary>
    static MessageBoxData Sample(int type, string msg)
    {
        var b = MessageBoxQueue.Create(type, msg, new Listener(), "tag");
        b.Title = "Title";
        if (type is 3 or 4 or 0x18) b.SetButtonLabels("One", "Two", "Three");
        if (type is 0xd or 0x11 or 0x12 or 0x1a or 0x1d or 0x23 or 0x26 or 0x29 or 0x2a) b.SetItem(Potion());
        if (type is 0x2a) b.SetSecondItem(Potion());
        if (type is 0x19 or 0x1a or 0x1b or 0x1c or 0x1f) { b.SetCheckbox0("First check", false); b.SetCheckbox1("Second check", true); }
        if (type is 0x20 or 0x24 or 0x25 or 0x26) b.SetBuff(90000001, 1, "Buff desc", "Buff extra");
        if (type is 5 or 0xa) b.SetInput(0, "abc", 20, 0, 0);
        if (type == 6) b.Args.Add("0");
        if (type == 7) b.SetInput(1, "1200", 9, 0, 0);
        if (type == 8) b.SetInput(1, "", 13, 0, 0);
        if (type == 0xc) b.SetInput(1, "", 3, 0, 0);
        if (type == 0xd) b.SetInput(1, "71", 2, 0, 0);
        if (type == 0xe) { b.SetInput(2, "Solo", 0, 0, 0); b.SetCheckbox0("First check", false); }
        if (type == 0x14) b.SetCharacterInfo("Name", "Lv. 50 Knight", "");
        if (type == 0x16) b.SetChoices("Bob", new[] { "New chat", "Chat 1" });
        if (type == 0x23) b.SetRequiredItems(new[] { (20000028, 1, 2), (20000028, 1, 5) });
        if (type == 0x24)
        {
            b.SetButtonPreset(1);
            Packages(b, (60, 100, 0), (0, 55, 0), (1445, 12345, 0));
            b.SetCheckbox0("Extend it", false);
        }
        return b;
    }

    /// <summary>Every type once, and the shapes a box takes when it has less or more to show.</summary>
    static IEnumerable<(string Name, int Type, Action<MessageBoxData> More)> Shapes()
    {
        foreach (int type in DrawnTypes) yield return ($"{type:x}", type, null);
        for (int i = 0; i < 4; i++)
        {
            int first = i & 1, second = i >> 1;
            yield return ($"1e pages {first}{second}", 0x1e, b => { b.Values["ugcAttention"] = first; b.Values["ugcInfringementCenter"] = second; });
        }
        yield return ("19 first only", 0x19, b => b.SetCheckbox1("", false));
        yield return ("19 second only", 0x19, b => b.Check0Enabled = false);
        yield return ("2a one item", 0x2a, b => { b.SecondItem = null; b.Flags &= ~0x20; });
        yield return ("10 larger", 0x10, b => b.SetSize(600, 400));
        yield return ("24 without check", 0x24, b => b.SetCheckbox0("", false));
        yield return ("2 one button", 2, b => b.SetButtonLabels("One", "", ""));
        yield return ("28 one button", 0x28, b => b.SetButtonLabels("One", "", ""));
    }

    static void Packages(MessageBoxData b, params (int Minutes, long Merat, long Meso)[] rows)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            b.Values[$"autoActionMinute{i}"] = (uint)rows[i].Minutes;
            b.Values[$"autoActionMerat{i}"] = (double)rows[i].Merat;
            b.Values[$"autoActionMeso{i}"] = (double)rows[i].Meso;
        }
        b.Values["packageCount"] = rows.Length;
        b.Values["firstUseRedMerat"] = false;
        b.Values["actionName"] = "Fishing";
        b.Values["saleRate"] = 0u;
    }

    /// <summary>A window in front of the movie, whose closing movement ends when <c>end</c> is called.</summary>
    static (AllBoxes Window, List<string> Calls, Action End) Native(MessageBoxController c, UiHost h)
    {
        var calls = new List<string>();
        var w = new AllBoxes { Translate = h.Player.Translate, NewField = () => h.Obj(), Stage = () => (1280, 720) };
        bool leaving = false;
        w.Leaving = () => leaving = true;
        w.Report = (name, args) =>
        {
            calls.Add(Call(name, args));
            c.OnCallback(name, args);
        };
        c.Native = w;
        return (w, calls, () => { if (leaving) w.EndClose(); leaving = false; });
    }

    /// <summary>A call without the box and its number, which differ.</summary>
    static string Call(string name, object[] args) => name == "OnClick" ? $"{name} {Rt.ToNumber(args[0])} '{args[2]}'" : name + string.Concat(args.Select(a => " " + a));

    static readonly int[] DrawnTypes = MessageBoxLayout.Drawn.Order().ToArray();

    [Test]
    [GameData]
    public void EveryKeyAndButtonOfADrawnBoxAnswersAsTheMoviesDoes()
    {
        var (h, c) = Load();
        c.InputGraceMs = 0;      // one box right behind the other
        var was = h.Player.External;
        var movie = new List<string>();
        h.Player.External = (id, a) =>
        {
            if (a.Length > 0 && a[0] is string name && name != "OnTopMostLayer") movie.Add(Call(name, a[1..]));
            return was(id, a);
        };
        var (window, native, end) = Native(c, h);
        Assert.Multiple(() =>
        {
            foreach (int type in DrawnTypes)
                foreach (var what in new[] { "enter", "escape", "all0", "all1", "button0", "button1", "button2" })
                {
                    var labels = Sample(type, "Sure?");
                    if (what.StartsWith("button") && type is not (0x21 or 0x22 or 0x1e) && (what[^1] switch { '0' => labels.Btn0, '1' => labels.Btn1, _ => labels.Btn2 }) is null or "") continue;
                    if (what == "button2" && type is 0x21 or 0x22 or 0x1e || what == "button1" && type == 0x22) continue;
                    // answering no keeps the box open, so an answer given twice shows
                    List<string> Run(bool drawn, List<string> calls)
                    {
                        MessageBoxQueue.Clear(0);
                        c.Native = drawn ? window : null;
                        MessageBoxQueue.Show(Sample(type, "Sure?"));
                        for (int i = 0; i < 15; i++) h.Player.Tick();
                        Assert.That(c.DrawnNative, Is.EqualTo(drawn), $"{type:x}");
                        calls.Clear();
                        switch (what)
                        {
                            case "enter" or "escape": c.ProcessKey(what); break;
                            case "all0" or "all1": c.CloseAll(what[^1] - '0'); break;
                            default:
                                if (!drawn) { Click(h, "m_" + what); break; }
                                var place = window.Laid.Find(BoxItem.Button, what[^1] - '0');
                                window.MouseDown(place.X + 5, place.Y + 5);
                                window.MouseUp(place.X + 5, place.Y + 5, false);
                                break;
                        }
                        for (int i = 0; i < 12; i++) h.Player.Tick();
                        end();
                        return calls.ToList();
                    }
                    var theirs = Run(false, movie);
                    // when every box is closed the movie tells the end of a movement as well, of a box the controller has let go
                    if (what == "all0") theirs.Remove("OnEndClose");
                    // a press on a button that waits goes through to the movie's box and picks it up; that is no answer
                    theirs.RemoveAll(call => call is "OnStartDrag" or "OnStopDrag");
                    // the movie's list box answers a click twice
                    if (type == 0x25 && theirs.Count == 2 && theirs[0] == theirs[1]) theirs.RemoveAt(1);
                    Assert.That(Run(true, native), Is.EqualTo(theirs), $"{type:x} {what}");
                }
        });
        h.Player.External = was;
    }

    const string Middle = "Do you really want to do this? It takes a while and cannot be undone once it has started.";

    /// <summary>The places at 100 %: with one line, and with a message of several lines, whose height is taken from the movie.</summary>
    [Test]
    [GameData]
    public void ADrawnBoxStandsAndGrowsAsTheMoviesDoes([Values(1, 3, 40)] int lines)
    {
        var (h, c) = Load();
        var (window, _, _) = Native(c, h);
        var off = new List<string>();
        int compared = 0;
        foreach (var (name, type, more) in Shapes())
        {
            MessageBoxData Make(string text) { var b = Sample(type, text); more?.Invoke(b); return b; }
            // with several lines the movie writes over what is under them in these two
            if (lines > 1 && type is 0x24 or 0x28) continue;
            // a scene without a frame: its field and buttons lie in a clip, and it has its own test
            if (type == MessageBoxContent.ExitPicture) continue;
            // more than any field shows: only the papers' bar is compared, the others grow
            if (lines > 3 && MessageBoxLayout.Of(type)?.Scrolls != true) continue;
            string msg = lines == 1 ? "Sure?" : string.Join("\n", Enumerable.Repeat("Sure?", lines));
            MessageBoxQueue.Clear(0);
            c.Native = null;
            MessageBoxQueue.Show(Make(msg));
            for (int i = 0; i < 25; i++) h.Player.Tick();
            var box = (AsDisplayObject)Box(h);
            var whole = box.GetBounds(null);
            var theirs = new Dictionary<string, (double X, double Y, double W, double H)>();
            var heights = new Dictionary<string, double>();
            void Read(AsContainer from)
            {
                foreach (var k in from.Children)
                {
                    if (k is not { visible: true } || string.IsNullOrEmpty(k.name)) continue;
                    var b = k.GetBounds(null);
                    theirs.TryAdd(k.name, (b.X - box.x, b.Y - box.y, b.W, b.H));
                    if (k is AsTextField t) heights.TryAdd(k.name, t.textHeight);
                }
            }
            Read((AsContainer)box);
            MessageBoxQueue.Clear(0);

            // the letters of this host are higher than the game's, and the name over a craft grows with them
            window.Measure = (e, text, width) => (heights.TryGetValue(e.Name, out double had) ? had : 18, type == 0x23 && e.Name == "m_name" ? 1 : 22);
            c.Native = window;
            MessageBoxQueue.Show(Make(msg));
            void Compare(string what, double a, double b, double by = 1.1) { compared++; if (Math.Abs(a - b) > by) off.Add($"{name} {what}: {a:0.#}, movie {b:0.#}"); }
            // the frame alone: the glow of a slot reaches over the box
            var frame = theirs.TryGetValue("m_bg", out var bg) ? bg : (X: 0, Y: 0, W: whole.W, H: whole.H);
            Compare("width", window.Laid.Width, frame.W, 3);
            Compare("height", window.Laid.Height, frame.H, 3);
            if (MessageBoxLayout.Of(type)?.Scrolls == true)
            {
                // without its two pages' buttons the movie's paper cuts a long text off; here it scrolls as with them
                if (lines > 3 && (name == "1e pages 00" || name == "1e" && DataSets.Name == "cms2")) continue;
                Compare("has a bar", window.Laid.Scroll != null ? 1 : 0, theirs.ContainsKey("m_scroll") ? 1 : 0, 0);
                if (window.Laid.Scroll is { } bar && theirs.TryGetValue("m_scroll", out var scroll))
                {
                    Compare("bar x", bar.X, scroll.X, 0.6);
                    // from its message: the letters of this host move what stands under a title
                    Compare("bar y", bar.Y - window.Laid.Message.Y, scroll.Y - theirs[window.Laid.Message.Of.Name].Y, 0.6);
                    Compare("bar width", bar.Width, scroll.W, 0.6);
                    // of a field cut to whole lines the bar keeps the height
                    Compare("bar height", bar.Height, scroll.H, 0.6);
                }
            }
            if (lines > 3) continue;
            foreach (var p in window.Laid.Places)
            {
                // the movie leaves its list where a longer message runs into it
                if (lines > 1 && p.Of.Item == BoxItem.DropDown) continue;
                // a check box here is the whole row a click counts in
                if (!theirs.TryGetValue(p.Of.Item == BoxItem.Check && theirs.ContainsKey(p.Of.Name + "Hitarea") ? p.Of.Name + "Hitarea" : p.Of.Name ?? "", out var t)) continue;
                // the movie counts a gap after the last thing a craft takes, so its row stands two to the left of the middle
                Compare(p.Of.Name + " x", p.X, t.X, p.Of.Item == BoxItem.Needed ? 2.1 : 1.2);
                // under a name that grew the movie's message comes two nearer to it
                Compare(p.Of.Name + " y", p.Y, t.Y, type == 0x23 && p.Of.Item == BoxItem.Message ? 2.1 : 1.1);
                if (p.Of.Item is BoxItem.Dark) { Compare(p.Of.Name + " width", p.Width, t.W); Compare(p.Of.Name + " height", p.Height, t.H); }
            }
        }
        foreach (var s in off) TestContext.WriteLine(s);
        Assert.That(compared, Is.GreaterThan(lines > 3 ? 20 : 150));
        Assert.That(off, Is.Empty);
    }

    /// <summary>The places the movie's field took under labels of these heights, read from the running movie. The game's own letters are lower
    /// than this host's, so the comparison above sees one height only.</summary>
    [TestCase(0, 1, 74)]
    [TestCase(10, 1, 84)]
    [TestCase(13.75, 1, 87)]
    [TestCase(18, 1, 92)]
    [TestCase(25, 1, 99)]
    [TestCase(38, 2, 108)]
    [GameData]
    public void TheFieldUnderACheckStandsByItsLabelsHeight(double height, int lines, double y)
    {
        var (h, c) = Load();
        var (window, _, _) = Native(c, h);
        window.Measure = (e, _, _) => e.Item == BoxItem.Check ? (height, height / lines) : (18, 22);
        MessageBoxQueue.Show(Sample(0xe, "Sure?"));
        var field = window.Laid.Places.Find(p => p.Of.Item == BoxItem.Input);
        Assert.That(field.Y, Is.EqualTo(y));
        Assert.That(field.Height, Is.EqualTo(30));
        Assert.That(window.Laid.Height, Is.EqualTo(209), "the box has room for all of these");
    }

    [Test]
    [GameData]
    public void AHighLabelOverTheFieldMakesTheBoxGrow()
    {
        var (h, c) = Load();
        var (window, _, _) = Native(c, h);
        window.Measure = (e, _, _) => e.Item == BoxItem.Check ? (80, 20) : (18, 22);
        MessageBoxQueue.Show(Sample(0xe, "Sure?"));
        BoxPlace Of(BoxItem item) => window.Laid.Places.Find(p => p.Of.Item == item);
        var (check, field, button, dark) = (Of(BoxItem.Check), Of(BoxItem.Input), Of(BoxItem.Button), Of(BoxItem.Dark));
        Assert.That(field.Y, Is.GreaterThanOrEqualTo(check.Y + 80));
        Assert.That(field.Height, Is.EqualTo(30));
        Assert.That(dark.Y + dark.Height, Is.GreaterThan(field.Y + field.Height));
        Assert.That(button.Y, Is.GreaterThan(field.Y + field.Height));
        Assert.That(window.Laid.Height, Is.GreaterThan(209));
    }
}
