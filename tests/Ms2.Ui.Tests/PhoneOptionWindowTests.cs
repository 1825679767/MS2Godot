using System.Reflection;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;
using Host = Ms2.Ui.Tests.GameOptionTests.Host;

namespace Ms2.Ui.Tests;

/// <summary>The options laid out for fingers (<see cref="PhoneOptionWindow"/>): which pages and rows a phone shows, what a tap on each does,
/// and that everything is large enough and whole.</summary>
[DataFixture]
public class PhoneOptionWindowTests
{
    sealed class Win
    {
        public readonly Host Game;
        public readonly OptionForm Form;
        public PhoneOptionWindow W;
        public double Now;
        public int Closes;
        public string FieldText = "";
        public bool Keyboard;

        /// <summary>Every page and own row; the client's controls are those of the newest movie.</summary>
        public Win(PhoneScreen? screen = null, double text = 1, int scene = 0, Func<string, string> words = null, Action<GameOption.Graphic> graphic = null, string held = null)
        {
            Game = new Host { SceneId = scene };
            graphic?.Invoke(Game.Opt.GraphicOption);
            OptionFormTests.Same(Game, false, false, h => h.Dialog.AddOwnPages(new GameOptionTests.Store { LockAll = held }));
            Form = Game.Form = new OptionForm(Game.Dialog, words ?? (s => s), s => s.Length * 9, (_, _) => true);
            Game.Dialog.OnLoadComplete();
            Form.Loaded();
            Make(screen, text);
        }

        public void Make(PhoneScreen? screen = null, double text = 1)
        {
            W?.Leave();
            W = new PhoneOptionWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneOptionWindow.LayoutWidth, text), new PhonePartsTests.Letters()), Form)
            {
                Clock = () => Now, CloseAsked = () => Closes++,
            };
            W.SearchFocus = on => { if (on == Keyboard) return; Keyboard = on; W.SearchFocusChanged(on); };
            W.SearchTextSet = s => FieldText = s;
            W.Settle();
        }

        public PhonePart Part(string name)
        {
            W.Settle();
            var a = W.Areas.LastOrDefault(a => a.Find(name) != null);
            Assert.That(a, Is.Not.Null, name + " is there");
            return a.Find(name);
        }

        public bool Has(string name) { W.Settle(); return W.Areas.Any(a => a.Find(name) != null); }

        public (double X, double Y) At(string name, double along = .5)
        {
            var p = Part(name);
            var a = W.Areas.Last(a => a.Find(name) != null);
            if (a.List?.Find(name) == p) { a.List.Show(p); W.Settle(); p = Part(name); }
            var b = a.List?.Find(name) == p ? p.Box.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset) : p.Box;
            return (b.X + b.W * along, b.Y + b.H / 2.0);
        }

        public void Tap(string name, double along = .5)
        {
            var (x, y) = At(name, along);
            W.MouseDown(x, y);
            W.MouseUp(x, y, false);
            Now++;
            W.Settle();
        }

        public OptionControl Row(string name) => Form.Current.Rows.FirstOrDefault(c => c.Name == name);
        public void Page(string row)
        {
            foreach (var s in Form.Groups.SelectMany(g => g.Sheets))
                if (s.Own?.Rows?.Any(r => r.Name == row) == true || (Form.Open(s) && Row(row) != null)) { Form.Open(s); W.Settle(); return; }
            Assert.Fail("no page has " + row);
        }
        public void Hold(string name)
        {
            var (x, y) = At(name);
            W.MouseDown(x, y);
            for (int i = 0; i < 20; i++) { Now += .1; W.Advance(.1); }
            W.MouseUp(x, y, false);
            Now++;
            W.Settle();
        }
    }

    static readonly string[] DesktopOnly =
    {
        "m_resolution", "m_monitor", "m_screenModeWindow", "m_screenModeFullWindow", "m_enableMouseControl", "m_cameraMouseSensitivity", "m_cameraMouseInvertY",
        "m_systemCursor", "m_windowEdgeSnap", "m_tooltipDelay",
    };

    /// <summary>The page has no size of the window to choose: Apply leaves the screen alone, also when the list of sizes has none like
    /// the screen's. The desktop's window, which shows that list, takes the size it shows, as the original does.</summary>
    [Test, GameData]
    public void ApplyLeavesThePhonesScreenAlone([Values] bool phone)
    {
        var w = new Win(graphic: g => (g.Width, g.Height, g.ScreenMode, g.ResolutionIndex) = (3120, 1440, 2, 7));
        if (!phone) { w.W.Leave(); _ = new OptionWindow(w.Form); }
        var sheet = w.Form.Groups.SelectMany(g => g.Sheets).First(s => w.Form.Open(s) && s.Rows.Any(r => r.Name == "m_resolution"));
        Assert.That(w.Form.Current, Is.EqualTo(sheet));
        w.Game.Log.Clear();
        w.Form.SetApplyEnabled(true);
        w.Form.Apply();
        Assert.That(w.Game.Log.Any(l => l.StartsWith("window ")), Is.EqualTo(!phone), string.Join(", ", w.Game.Log));
        var g = w.Game.Opt.GraphicOption;
        if (phone) Assert.That((g.Width, g.Height, g.ScreenMode, g.ResolutionIndex), Is.EqualTo((3120, 1440, 2, 7)));
    }

    [Test, GameData]
    public void OpensOnTheTouchControlsWithTheLargeChangesFirst()
    {
        var c = new Win();
        c.W.Opened(asked: false);
        c.W.Settle();
        var names = c.W.Rows.List.Parts.Where(p => p.Look == PhoneLook.Card).Select(p => p.Name).ToList();
        Assert.That(names.Take(4), Is.EqualTo(new[] { "m_touchCompactChat", "m_touchCompact", "m_touchCompactControls", "m_touchLeftHanded" }));
        Assert.That(c.W.Pages.List.Parts[0].Look, Is.EqualTo(PhoneLook.CardOn), "its page is the first of the list");
        c.Tap("text size");
        Assert.That(c.Row("m_textSize"), Is.Not.Null, "the size of the texts is one tap away");
        var there = c.Part("m_textSize");
        var list = c.W.Rows.List;
        Assert.That(there.Box.Y >= list.Scroll.Offset && there.Box.Bottom <= list.Scroll.Offset + list.View.H, "and in view");
    }

    [Test, GameData]
    public void APageAskedForStays()
    {
        var c = new Win();
        var asked = c.Form.Groups[0].Sheets[2];
        c.Form.Open(asked);
        c.W.Opened(asked: true);
        Assert.That(c.Form.Current, Is.SameAs(asked));
        c.Form.Open(c.Form.Groups.SelectMany(g => g.Sheets).First(s => s.IsKeys));
        c.W.Opened(asked: true);
        Assert.That(c.Form.Current.IsKeys, Is.False, "a page of keys has nothing for a phone");
    }

    [Test, GameData]
    public void WhatNeedsAMouseOrADesktopStaysAway([Values] bool held)
    {
        var c = new Win(held: held ? "Set in local.cfg." : null);
        var seen = new HashSet<string>();
        int away = 0;
        foreach (var s in c.Form.Groups.SelectMany(g => g.Sheets).ToList())
        {
            if (!c.Has("page " + s.Index)) { c.Form.Open(s.Group); c.W.Settle(); }
            Assert.That(c.W.Pages.Find("page " + s.Index) == null || !s.IsKeys, $"page {s.Index} of keys");
            c.Form.Open(s);
            c.W.Settle();
            foreach (var p in c.W.Rows.List.Parts) seen.Add(p.Name);
            var notes = s.Rows.Where(r => r.Kind == OptionKind.Note && r.Shown && r.Label.Length > 0).ToList();
            int gone = notes.RemoveAll(r => PhoneOptionWindow.Away.Any(n => ExperimentalOptionPage.NoteName(n) == r.Name));
            away += gone;
            Assert.That(c.W.Rows.List.Parts.Count(p => p.Name.StartsWith("note ") && !p.Name.Contains('.')), Is.EqualTo(notes.Count), $"page {s.Index}: the notes, {gone} of rows a phone has not");
        }
        Assert.That(away > 0, Is.EqualTo(held));
        foreach (string name in DesktopOnly) Assert.That(seen, Does.Not.Contain(name));
        Assert.That(seen, Does.Contain("m_cameraFov").And.Contain("m_textSize").And.Contain("m_touchWindows"));
    }

    [Test, GameData]
    public void ATapDoesWhatTheMouseDoes()
    {
        var c = new Win();
        c.Page("m_touchLeftHanded");
        bool was = c.Row("m_touchLeftHanded").Selected;
        c.Tap("m_touchLeftHanded");
        Assert.That(c.Row("m_touchLeftHanded").Selected, Is.EqualTo(!was));
        Assert.That(c.Form.ApplyEnabled);
        c.Game.Log.Clear();
        c.Tap("apply");
        Assert.That(c.Game.Log, Is.Not.Empty, "the dialog saves or asks");
        c.Form.SetApplyEnabled(false);
        Assert.That(c.Part("apply").Off);
        int asked = c.Game.Log.Count;
        c.Tap("apply");
        Assert.That(c.Game.Log.Count, Is.EqualTo(asked), "nothing to save, nothing asked");
        c.Tap("ok");
        Assert.That(c.Game.IsClosed || c.Game.Log.Count > asked, "it closes, or asks about what is not saved");
    }

    [Test, GameData]
    public void AListOpensToTapAndTheChosenOneIsSeen()
    {
        var c = new Win();
        c.Page("m_touchCompactChat");
        var row = c.Row("m_touchCompactChat");
        int other = row.Index == 0 ? 1 : 0;
        c.Tap("list m_touchCompactChat");
        Assert.That(c.Part("choice " + row.Index).Look, Is.EqualTo(PhoneLook.Yellow));
        c.Tap("choice " + other);
        Assert.That(c.Row("m_touchCompactChat").Index, Is.EqualTo(other));
        Assert.That(c.W.Popup.Hidden, Is.True, "the list goes with the choice");
        c.Tap("m_touchCompactChat");
        Assert.That(c.W.Popup.Hidden, Is.False, "the whole row opens it");
        Assert.That(((IOptionWindow)c.W).StepBack(), Is.True);
        Assert.That(c.W.Popup.Hidden, Is.True);
        Assert.That(((IOptionWindow)c.W).StepBack(), Is.False, "then the window's turn");
    }

    [Test, GameData]
    public void ASliderFollowsAFingerThatGoesSidewaysAndLetsAScrollPass()
    {
        var c = new Win();
        c.Page("m_touchSize");
        var row = c.Row("m_touchSize");
        double before = row.Value;
        var (x, y) = c.At("slider m_touchSize", .5);
        c.W.MouseDown(x, y);
        Assert.That(c.Row("m_touchSize").Value, Is.EqualTo(before), "a finger that may be about to scroll changes nothing");
        for (int i = 1; i <= 10; i++) c.W.MouseMove(x, y - i * 20);
        c.W.MouseUp(x, y - 200, false);
        Assert.That(c.Row("m_touchSize").Value, Is.EqualTo(before));
        c.Now++;
        (x, y) = c.At("slider m_touchSize", .5);
        int offset = c.W.Rows.List.Scroll.Offset;
        c.W.MouseDown(x, y);
        for (int i = 1; i <= 10; i++) c.W.MouseMove(x + i * 60, y);
        Assert.That(c.Row("m_touchSize").Value, Is.EqualTo(row.Max));
        c.W.MouseMove(x - 900, y + 200);
        Assert.That(c.Row("m_touchSize").Value, Is.EqualTo(row.Min), "it stays with the finger");
        c.W.MouseUp(x - 900, y + 200, false);
        Assert.That(c.W.Rows.List.Scroll.Offset, Is.EqualTo(offset));
        c.Now++;
        c.Tap("slider m_touchSize", .98);
        Assert.That(c.Row("m_touchSize").Value, Is.EqualTo(row.Max), "and a tap sets it");
    }

    [Test, GameData]
    public void AFingerHeldOffersTheDefault()
    {
        var c = new Win();
        c.Page("m_touchLeftHanded");
        bool was = c.Row("m_touchLeftHanded").Selected;
        c.Tap("m_touchLeftHanded");
        int asked = 0;
        c.W.Changed += () => asked++;
        var (x, y) = c.At("m_touchLeftHanded");
        asked = 0;
        c.W.MouseDown(x, y);
        Assert.That(asked, Is.GreaterThan(0), "a finger that only lies there needs the time to go on");
        c.W.Lose();
        c.Now++;
        c.Hold("m_touchLeftHanded");
        Assert.That(c.Row("m_touchLeftHanded").Selected, Is.EqualTo(!was), "holding is no tap");
        Assert.That(c.W.Popup.Hidden, Is.False);
        c.Tap("yes");
        Assert.That(c.Row("m_touchLeftHanded").Selected, Is.EqualTo(was));
    }

    [Test, GameData]
    public void TheSearchLeadsToARowAndBack()
    {
        var c = new Win();
        c.W.Opened(asked: false);
        c.W.Settle();
        Assert.That(c.Keyboard, Is.False, "no keyboard before a tap");
        var b = c.W.SearchBox;
        c.W.MouseDown(b.X + b.W / 3.0, b.Y + b.H / 2.0); c.W.MouseUp(b.X + b.W / 3.0, b.Y + b.H / 2.0, false); c.Now++;
        Assert.That(c.Keyboard, Is.True);
        c.W.SearchChanged("shake");
        Assert.That(c.Has("hit 0"), Is.True);
        c.Tap("hit 0");
        Assert.That(c.Keyboard, Is.False);
        var found = c.W.Rows.List.Parts.Single(p => p.Look == PhoneLook.CardOn);
        int y = found.Box.Y - c.W.Rows.List.Scroll.Offset;
        Assert.That(y >= 0 && y + found.Box.H <= c.W.Rows.List.View.H, "the row is in view");
        var w = (IOptionWindow)c.W;
        Assert.That(w.StepBack() && c.Has("hit 0"), "back to the matches");
        Assert.That(w.StepBack() && c.Form.Query == "" && c.FieldText == "", "then the search goes");
        Assert.That(w.StepBack(), Is.False);
        c.W.SearchChanged("resolution");
        c.W.Settle();
        Assert.That(c.W.Rows.List.Parts.Where(p => p.Name.StartsWith("hit")).Select(p => p.Key), Does.Not.Contain("m_resolution"));
    }

    [Test, GameData]
    public void ThePageUnderAMatchStandsClearOfTheLettersAboveIt()
    {
        foreach (double text in new[] { 1, 1.25, 1.5 })
        {
            var c = new Win(text: text);
            c.W.Opened(asked: false);
            c.W.SearchChanged("shake");
            c.W.Settle();
            var p = c.W.Rows.List.Parts.First(p => p.Name == "hit 0");
            var (label, page) = (p.Texts[^2], p.Texts[^1]);
            double Cap(int size) => new PhonePartsTests.Letters().Cap(size);
            // a letter hangs a fifth of its size under the line, a Chinese or Korean one is a tenth taller than a capital
            double hangs = label.Y + Cap(label.Size) / 2 + label.Size * 0.2, tall = page.Y - Cap(page.Size) / 2 - page.Size * 0.1;
            Assert.That(tall - hangs, Is.GreaterThanOrEqualTo(c.W.M.Gap / 3.0), $"text {text}");
            double above = label.Y - Cap(label.Size) / 2 - p.Box.Y, below = p.Box.Bottom - page.Y - Cap(page.Size) / 2;
            Assert.That(above - below, Is.InRange(-2, 2), $"text {text}: as much room above as below");
            Assert.That(below, Is.GreaterThanOrEqualTo(c.W.M.Gap), $"text {text}");
        }
    }

    [Test, GameData]
    public void AMatchNamesItsPageAsTheListOfThePagesDoes()
    {
        var c = new Win(words: s => "words of " + s[1..]);
        c.W.Opened(asked: false);
        foreach (string word in new[] { "camera", "volume", "left-handed" })
        {
            c.W.SearchChanged(word);
            c.W.Settle();
            string under = c.W.Rows.List.Parts.First(p => p.Name == "hit 0").Texts[^1].Text;
            c.Tap("hit 0");
            c.W.Settle();
            Assert.That(under, Is.EqualTo(c.W.Pages.List.Parts.Single(p => p.Chosen).Label), word);
        }
    }

    [Test, GameData]
    public void AnotherScreenKeepsThePlaceAndWhatIsNotSaved()
    {
        var c = new Win();
        c.Page("m_touchSize");
        c.Tap("m_touchLeftHanded");
        bool set = c.Row("m_touchLeftHanded").Selected;
        c.At("slider m_touchSize");
        var l = c.W.Rows.List;
        l.Scroll.Jump(l.Scroll.Max / 2);
        string First() => c.W.Rows.List.Parts.First(p => p.Look == PhoneLook.Card && p.Box.Y >= c.W.Rows.List.Scroll.Offset).Name;
        string first = First();
        var page = c.Form.Current;
        c.Make(new PhoneScreen(2400, 1080, 440), 1.5);
        Assert.That(c.Form.Current, Is.SameAs(page));
        Assert.That(First(), Is.EqualTo(first));
        Assert.That(c.Row("m_touchLeftHanded").Selected, Is.EqualTo(set));
        Assert.That(c.Form.ApplyEnabled);
    }

    [Test, GameData]
    public void BeforeAFieldOnlyThePagesThatWorkThereCanBeOpened()
    {
        var c = new Win(scene: 0x6200009);
        c.W.Opened(asked: false);
        c.W.Settle();
        Assert.That(c.Form.Reachable(c.Form.Current));
        var off = c.W.Pages.List.Parts.First(p => p.Off);
        var page = c.Form.Current;
        c.Tap(off.Name);
        Assert.That(c.Form.Current, Is.SameAs(page));
    }

    /// <summary>The first row of the page, or match of the search, that is whole in the view.</summary>
    static string FirstInView(Win c)
    {
        c.W.Settle();
        var l = c.W.Rows.List;
        return l.Parts.Where(p => p.Look is PhoneLook.Card or PhoneLook.CardOn && p.Box.X == 0 && p.Box.Y >= l.Scroll.Offset).MinBy(p => p.Box.Y).Name;
    }

    static readonly PhoneScreen Turned = new(2400, 1080, 440);

    /// <summary>A page scrolled down, a word searched and the search closed again: the page stands where it stood, whichever way back.</summary>
    [Test, GameData]
    public void ASearchKeepsThePlaceInThePage([Values("cleared", "page", "turned")] string way)
    {
        var c = new Win();
        c.Page("m_touchSize");
        var page = c.Form.Current;
        var l = c.W.Rows.List;
        l.Scroll.Jump(l.Scroll.Max / 2);
        string first = FirstInView(c);
        c.W.SearchChanged("a");
        c.W.Settle();
        Assert.That(c.Has("hit 0") && c.W.Rows.List.Scroll.Offset == 0, "the matches begin at their top");
        c.W.SearchChanged("ca");
        if (way == "turned") c.Make(Turned, 1.5);
        if (way == "page") c.Tap("page " + page.Index);
        else c.W.SearchChanged("");
        c.W.Settle();
        Assert.That(c.Form.Current, Is.SameAs(page));
        Assert.That(FirstInView(c), Is.EqualTo(first));
    }

    /// <summary>A match far down the list was looked at: the way back leads to the same matches, on another screen too.</summary>
    [Test, GameData]
    public void TheMatchesKeepTheirPlace([Values] bool turned)
    {
        var c = new Win();
        c.W.Opened(asked: false);
        c.W.SearchChanged("a");
        c.W.Settle();
        var l = c.W.Rows.List;
        Assert.That(l.Scroll.Max, Is.GreaterThan(0));
        l.Scroll.Jump(l.Scroll.Max / 2);
        string first = FirstInView(c);
        if (turned) { c.Make(Turned, 1.5); Assert.That(FirstInView(c), Is.EqualTo(first), "turned with the matches open"); }
        c.Tap(first);
        Assert.That(c.Has(first), Is.False);
        if (turned) c.Make(null, 1);
        Assert.That(((IOptionWindow)c.W).StepBack(), Is.True);
        Assert.That(FirstInView(c), Is.EqualTo(first));
    }

    /// <summary>The page a match led to stays on another screen, also with its first row on top.</summary>
    [Test, GameData]
    public void ThePageOfAMatchStaysOnAnotherScreen()
    {
        var c = new Win();
        c.W.Opened(asked: false);
        c.W.SearchChanged("a");
        c.Tap("hit 0");
        c.W.Rows.List.Scroll.Jump(0);
        var page = c.Form.Current;
        c.Make(Turned, 1.5);
        Assert.That(c.Has("hit 0"), Is.False);
        Assert.That(c.Form.Current, Is.SameAs(page));
        c.W.SearchChanged("ab");
        c.Make();
        Assert.That(c.Has("hit 0") || c.Has("no matches"), "and the matches stay the matches");
    }

    /// <summary>The names in the list of the pages are of one size, also where one of them is too long for the size of the others, and
    /// the size is the same whichever group is open.</summary>
    [Test, GameData]
    public void TheNamesOfThePagesHaveOneSize([ValueSource(nameof(Screens))] PhoneScreen screen, [Values(1, 1.5)] double text)
    {
        var c = new Win(screen, text, words: s => s.Length % 3 == 0 ? s + " Bildschirmaufnahme" : s);
        var sizes = new HashSet<int>();
        foreach (var s in c.Form.Groups.SelectMany(g => g.Sheets).ToList())
        {
            c.Form.Open(s);
            c.W.Settle();
            foreach (var p in c.W.Pages.List.Parts) foreach (var t in p.Texts) sizes.Add(t.Size);
        }
        Assert.That(sizes, Has.Count.EqualTo(1), string.Join(", ", sizes));
        Assert.That(sizes.First(), Is.GreaterThanOrEqualTo(c.W.M.Least));
    }

    static readonly PhoneScreen[] Screens = { new(1280, 720, 267), new(2400, 1080, 440, Left: 90), PhonePartsTests.Phone };

    /// <summary>On every page, screen, text size and with long words: what is tapped has a finger's size, no two of a row's parts lie on
    /// each other, and every text is inside its part.</summary>
    [Test, GameData]
    public void EverythingIsLargeEnoughAndWhole([ValueSource(nameof(Screens))] PhoneScreen screen, [Values(1, 1.5)] double text, [Values] bool wordy)
    {
        var c = new Win(screen, text, words: wordy ? s => s.Length is > 3 and < 60 ? s + " Bildschirmaufnahmeeinstellungen" : s : null);
        var kit = c.W.Kit;
        int seen = 0;
        Assert.Multiple(() =>
        {
            foreach (var sheet in c.Form.Groups.SelectMany(g => g.Sheets).ToList())
            {
                c.Form.Open(sheet);
                c.W.Settle();
                foreach (var a in c.W.Areas)
                    foreach (var p in a.Parts.Concat(a.List?.Parts ?? new()))
                    {
                        string at = $"page {sheet.Index} {a.Name}: {p.Name} {p.Box}";
                        seen++;
                        if (p.Tap != null || p.Slide != null) Assert.That(Math.Min(p.Box.W, p.Box.H), Is.GreaterThanOrEqualTo(c.W.M.Tap), at);
                        if (a.List?.Parts.Contains(p) == true) Assert.That(p.Box.X >= 0 && p.Box.Right <= a.List.View.W, at);
                        foreach (var t in p.Texts)
                        {
                            double w = kit.Width(t.Text, t.Size), x = t.Align switch { PhoneAlign.Right => t.X - w, PhoneAlign.Middle => t.X - w / 2, _ => t.X };
                            if (p.Box.Empty) continue;
                            Assert.That(x >= p.Box.X - 1 && x + w <= p.Box.Right + 1, $"{at} '{t.Text}' {x}..{x + w}");
                            double cap = kit.Font.Cap(t.Size);
                            Assert.That(t.Y - cap / 2 >= p.Box.Y - 1 && t.Y + cap / 2 <= p.Box.Bottom + 1, $"{at} '{t.Text}' y {t.Y}");
                        }
                    }
                var cards = c.W.Rows.List.Parts.Where(p => p.Look is PhoneLook.Card or PhoneLook.CardOn or PhoneLook.Off && p.Box.X == 0).OrderBy(p => p.Box.Y).ToList();
                for (int i = 1; i < cards.Count; i++) Assert.That(cards[i].Box.Y, Is.GreaterThanOrEqualTo(cards[i - 1].Box.Bottom), $"page {sheet.Index} {cards[i].Name}");
            }
        });
        Assert.That(seen, Is.GreaterThan(300));
    }
}
