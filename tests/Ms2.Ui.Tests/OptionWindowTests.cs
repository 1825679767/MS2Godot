using System.Reflection;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Host = Ms2.Ui.Tests.GameOptionTests.Host;

namespace Ms2.Ui.Tests;

/// <summary>The options window drawn by the engine beside its movie: the same mouse on the same stage has to do the same.</summary>
[TestFixture]
[DataFixture]
public partial class OptionWindowTests
{
    /// <summary>Both windows: the movie's of a <see cref="OptionFormTests.Pair"/> and the native one on its own stage.</summary>
    internal sealed class Both
    {
        public OptionFormTests.Pair P;
        public Host Host;
        public UiHost H;
        public OptionWindowHost N;
        public OptionWindow W => N.Window;
        public OptionForm Form => Host.Movie.Form;
        double x, y;

        public void Ticks(int n = 2)
        {
            for (int i = 0; i < n; i++) { P.H.Player.Tick(); H.Player.Tick(); N.Advance(1 / 60d); }
            Host.Dialog.Update(); P.Movie.Dialog.Update();
        }
        public void Move(double gx, double gy) { (x, y) = (gx, gy); P.H.Player.MouseMove(gx, gy); H.Player.MouseMove(gx, gy); Ticks(1); }
        public void Button(bool down) { P.H.Player.MouseButton(down); H.Player.MouseButton(down); Ticks(1); }
        public void Click(double gx, double gy, int after = 2) { Move(gx, gy); Button(true); Button(false); Ticks(after); }
        public void Wheel(int sign) { UiScrollPolicy.DispatchWheel(P.H.Player, sign, P.H.Model.EffectiveUiScrollSpeed); UiScrollPolicy.DispatchWheel(H.Player, sign, H.Model.EffectiveUiScrollSpeed); Ticks(2); }

        public (double X, double Y) Origin => N.Entity.LocalToGlobal(0, 0);
        public void ClickAt(double wx, double wy, int after = 2) { var (ox, oy) = Origin; Click(ox + wx, oy + wy, after); }

        /// <summary>The page of the movie, and how far it is scrolled.</summary>
        public AsDisplayObject MoviePage => (AsDisplayObject)P.H.Invoke(P.H.Entity, "getTabComponent", Form.Current.Index);
        public double MovieOffset => N.Entity.LocalToGlobal(0, OptionWindow.PageY).Item2 - MoviePage.LocalToGlobal(0, 0).Item2;

        public void Show(int tab) { P.Show(tab); Form.ShowTab(tab); Ticks(4); }
    }

    internal static Both Open(double stageW = 1280, double stageH = 720, bool features = false, int scene = 0)
    {
        var b = new Both { P = OptionFormTests.Open(features, scene: scene, stageW: (int)stageW, stageH: (int)stageH) };
        var h = b.P.H;
        var names = OptionFormTests.MovieNames(h);
        double bar = Rt.ToNumber(h.Get(h.Child("m_option"), "width"));
        (b.H, b.Host) = GameOptionTests.Load(0, (int)stageW, (int)stageH, host =>
        {
            OptionFormTests.Same(host, features, true, null);
            host.Movie.Form = new OptionForm(host.Dialog, t => h.Player.Translate?.Invoke(t) ?? t, t => OptionFormTests.Width(h, t), (s, n) => names.Contains((s, n)));
            b.N = new OptionWindowHost(host.Movie, bar < 645 ? 630 : 660);
            host.Stage = b.N.Player;
        }, scene);
        b.Ticks(60);   // the opening motion ends
        b.Show(b.P.Tabs.Keys.Min());
        return b;
    }

    static string S(object o) => Rt.IsNullish(o) ? "" : Rt.ToString(o);
    static (double X, double Y) At(AsObject o) => ((AsDisplayObject)o).LocalToGlobal(0, 0);

    /// <summary>Every page scrolls as far as the end of its last row.</summary>
    [Test, GameData]
    public void TheEndOfEveryPageCanBeSeen([Values] bool features)
    {
        var b = Open(features: features);
        var bad = new List<string>();
        foreach (int tab in b.P.Tabs.Keys)
        {
            b.Show(tab);
            if (b.W.OnKeys) continue;
            var last = b.Form.Current.Rows.Where(c => c.Shown && c.Kind != OptionKind.Line).MaxBy(c => c.Bottom);
            double seen = b.W.Scroll.Last + OptionWindow.ViewY + OptionWindow.ViewHeight - OptionWindow.PageY;
            if (last != null && last.Bottom > seen) bad.Add($"page {tab}: {last.Kind} {last.Name} ends at {last.Bottom:0}, the view at {seen:0}");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    [Test, GameData]
    public void EverythingStandsWhereTheMovieHasIt([Values(1280, 1920, 2560)] int width, [Values(720, 1080)] int height)
    {
        var b = Open(width, height);
        var h = b.P.H;
        var bad = new List<string>();
        var (ox, oy) = b.Origin;
        void Same(string what, object o, OptionBox box, double off = 1)
        {
            if (o is not AsDisplayObject) { bad.Add(what + " is not in the movie"); return; }
            var (x, y) = At((AsObject)o);
            if (Math.Abs(x - ox - box.X) > off || Math.Abs(y - oy - box.Y) > off) bad.Add($"{what} at {box.X:0.##},{box.Y:0.##} is {x - ox:0.##},{y - oy:0.##} in the movie");
        }
        Same("the window", h.Entity, new(0, 0, 0, 0), 0.6);
        Same("close", h.Child("m_close"), OptionWindow.CloseBox);
        Same("defaults", h.Child("m_init"), OptionWindow.DefaultsBox);
        Same("apply", h.Child("m_apply"), OptionWindow.ApplyBox);
        Same("ok", h.Child("m_ok"), OptionWindow.OkBox);
        Same("scroll bar", h.Child("m_scrollBar"), new(b.W.Scroll.X, b.W.Scroll.Y, 0, 0));
        Same("search", h.Invoke(h.Entity, "getChildByName", "m_optionSearch"), OptionWindow.SearchBox);
        Same("hits", h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits"), OptionWindow.HitsBox);
        void Buttons(string name, OptionSpot spot, int count)
        {
            var seen = new List<AsObject>();
            void Walk(AsContainer c)
            {
                for (int i = 0; i < c.numChildren; i++)
                    if (c.getChildAt(i) is AsContainer k) { if (k.visible && S(h.Get(k, "label")) != "") seen.Add(k); else Walk(k); }
            }
            Walk((AsContainer)h.Child(name));
            Assert.That(seen, Has.Count.EqualTo(count), name);
            foreach (var (o, i) in seen.OrderBy(o => At(o).X + 10 * At(o).Y).Select((o, i) => (o, i))) Same(name + i, o, b.W.Box(new(spot, i)));
        }
        Buttons("m_option", OptionSpot.Group, b.Form.Groups.Count);
        Buttons("m_category", OptionSpot.Sheet, b.Form.CurrentGroup.Sheets.Count(s => s.Listed));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>The first two ticks or buttons to choose with of a page, whole in its view.</summary>
    static OptionControl[] TwoTicks(Both b)
    {
        foreach (int tab in b.P.Tabs.Keys.Order())
        {
            b.Show(tab);
            var two = b.W.Rows.Where(c => c.Kind == OptionKind.Check && c.Takes && c.Shown && b.W.BoxOf(c) is var o && b.W.HitTest(o.X + 8, o.Y + 8).Part == OptionSpot.Row).Take(2).ToArray();
            if (two.Length == 2) return two;
        }
        Assert.Fail("no page has two ticks");
        return null;
    }

    /// <summary>The right button takes a row back to its default as a click: it goes down and up on the same row, as the movie hears it.
    /// Let go here after a press beside the window (the camera was turned), or on another row, it does nothing.</summary>
    [Test, GameData]
    public void TheRightButtonHasToGoDownOnTheRow()
    {
        var b = Open();
        var (one, two) = TwoTicks(b) is var t ? (t[0], t[1]) : default;
        (double X, double Y) At(OptionControl c) { var o = b.W.BoxOf(c); return (o.X + 8, o.Y + 8); }
        var (x, y) = At(one);
        // away from the default, so that a reset shows
        b.Form.Reset(one);
        b.Form.Press(one);
        bool set = one.Selected;
        b.W.RightUp(x, y);
        Assert.That(one.Selected, Is.EqualTo(set), "pressed beside the window");
        var (x2, y2) = At(two);
        b.W.RightDown(x2, y2);
        b.W.RightUp(x, y);
        Assert.That(one.Selected, Is.EqualTo(set), "pressed on another row");
        b.W.RightDown(x, y);
        b.W.RightUp(-1, -1);
        b.W.RightUp(x, y);
        Assert.That(one.Selected, Is.EqualTo(set), "the press ended beside the window");
        b.W.RightDown(x, y);
        b.W.RightUp(x, y);
        Assert.That(one.Selected, Is.EqualTo(!set), "a click");
    }

    /// <summary>A row is pressed and another page comes before the button is let go: what lies there now was not pressed.</summary>
    [Test, GameData]
    public void APressDoesNotGoOverToAnotherPage()
    {
        var b = Open();
        var row = TwoTicks(b)[0];
        int tab = b.Form.Current.Index;
        var o = b.W.BoxOf(row);
        b.W.MouseDown(o.X + 8, o.Y + 8);
        Assert.That(b.W.Pressing);
        b.Form.ShowTab(b.P.Tabs.Keys.Order().First(i => i != tab));
        Assert.That(b.W.Pressing, Is.False);
        bool set = row.Selected;
        b.Form.ShowTab(tab);
        b.W.MouseUp(o.X + 8, o.Y + 8, false);
        Assert.That(row.Selected, Is.EqualTo(set));
    }

    /// <summary>The list of matches speaks the player's language: how many there are, and the page of each as the window's own lists
    /// call it.</summary>
    [Test, GameData]
    public void TheMatchesAreInThePlayersLanguage()
    {
        var host = new Host();
        OptionFormTests.Same(host, false, true, null);
        var form = host.Form = new OptionForm(host.Dialog, s => s == "$s_ms2godot_option_matches" ? "{0} Treffer" : "words of " + s[1..], s => s.Length * 9, (_, _) => true);
        host.Dialog.OnLoadComplete();
        form.Loaded();
        var w = new OptionWindow(form);
        form.Search("a");
        Assert.That(w.MenuText(0), Is.EqualTo(form.Hits.Count + " Treffer"));
        var lists = form.Groups.SelectMany(g => g.Sheets.Select(s => form.Read(s.Label)).Append(form.Read(g.Label))).ToHashSet();
        for (int i = 0; i < form.Hits.Count; i++) Assert.That(lists, Does.Contain(w.MenuText(i + 1)[..^(form.Hits[i].Label.Length + 2)]));
        Assert.That(form.Hits.Any(h => !lists.Contains(h.Page)), "a page whose own name is another one");
        form.Search("no such row");
        Assert.That(w.MenuText(0), Is.EqualTo("words of s_ms2godot_option_no_match"));
    }

    /// <summary>The last syllable is still being composed when the button of the search or a key of the filtered list is pressed: it
    /// belongs to what is looked for. The list under the mouse is another one then, so no key of it is taken up.</summary>
    [Test, GameData]
    public void WhatIsBeingComposedIsLookedForToo()
    {
        var b = Open(features: true);
        var comp = new ImeComposition();
        b.W.FinishTyping = f => f.Finish(comp);
        string text = b.Form.Read(b.W.Rows.First(c => c.Kind == OptionKind.Check && c.Takes && c.Label.Length > 0).Label);
        void Compose(NativeTextField f, string end)
        {
            f.Pens = t => Enumerable.Range(0, t.Length + 1).Select(i => i * 8.0).ToArray();
            f.Focus(true);
            comp.Update(end, end.Length, 0);
            f.Update(comp);
            Assert.That(f.Composing);
        }
        b.W.SearchField.SetText(text[..^1]);
        Compose(b.W.SearchField, text[^1..]);
        var go = OptionWindow.GoBox;
        b.W.MouseDown(go.X + go.Width / 2, go.Y + go.Height / 2);
        b.W.MouseUp(go.X + go.Width / 2, go.Y + go.Height / 2, false);
        Assert.That((b.Form.Query, b.W.SearchField.Focused, comp.Active), Is.EqualTo((text, false, false)));

        b.Show(b.P.Tabs.Keys.First(t => { b.Show(t); return b.W.OnKeys; }));
        int all = b.W.Page.KeyRows.Count;
        string name = b.Form.Read(b.W.Page.KeyRows[^1].Label);
        Compose(b.W.FilterField, name);
        var cell = b.W.Box(new(OptionSpot.Cell, b.W.Scroll.First * 4));
        b.W.MouseDown(cell.X + 5, cell.Y + 5);
        b.W.MouseUp(cell.X + 5, cell.Y + 5, false);
        Assert.That((b.W.FilterField.Text, b.W.FilterField.Focused, b.W.Page.KeyRows.Count < all, b.Form.Cell == null), Is.EqualTo((name, false, true, true)));
    }

    /// <summary>A key table with one skill slot that has a key or none.</summary>
    sealed class OneSlot : IKeyTable
    {
        public bool Bound = true;
        public IReadOnlyList<KeySetting> GetSettingList(int category) => Array.Empty<KeySetting>();
        public int FindKeyByActionAndPriority(long action, int priority) => 0;
        public string GetKeyName(int key) => "";
        public string ActionName(long action) => "";
        public int GetQuickSlotActionCount() => 1;
        public long GetQuickSlotAction(int index) => 1;
        public int FindKeyByQuickSlot(int index, int priority) => Bound ? 65 : 0;
    }

    /// <summary>Apply goes on with a change and off when it is pressed, whatever saving asks first, as in the movie.</summary>
    [Test, GameData]
    public void ApplyGoesOnAndOffAsInTheMovie()
    {
        const int Wait = 40;      // the movie takes no second press sooner
        var b = Open();
        var h = b.P.H;
        var slots = new OneSlot();
        b.P.Movie.OverrideKeys = b.Host.OverrideKeys = slots;
        b.P.Movie.SetApplyEnabled(false);
        var bad = new List<string>();
        void Step(string what, bool on, int saved, int asked)
        {
            string State(Host host, bool apply) => $"apply {apply}, saved {host.Log.Count(l => l == "save")}, asked {host.Log.Count(l => l == "box 84a OnSave")}";
            string movie = State(b.P.Movie, Rt.ToBoolean(h.Get(h.Child("m_apply"), "enabled"))), ours = State(b.Host, b.Form.ApplyEnabled);
            if (movie != ours) bad.Add($"{what}: {ours}, in the movie {movie}");
            if (movie != $"apply {on}, saved {saved}, asked {asked}") bad.Add($"{what}: the movie has {movie}");
        }
        var apply = OptionWindow.ApplyBox;
        void Press() => b.ClickAt(apply.X + apply.Width / 2, apply.Y + apply.Height / 2, Wait);
        var tick = b.W.Rows.First(c => c.Shown && c.Takes && c.Kind == OptionKind.Check && b.W.BoxOf(c).Bottom < 600);
        var box = b.W.BoxOf(tick);
        void Change() => b.ClickAt(box.X + 8, box.Y + box.Height / 2, Wait);
        void Answer(int n) { b.P.Movie.Dialog.OnMessage("OnSave", n); b.Host.Dialog.OnMessage("OnSave", n); b.Ticks(Wait); }
        Press();
        Step("pressed while off", false, 0, 0);
        Change();
        Step("changed", true, 0, 0);
        Press();
        Step("pressed", false, 1, 0);
        Press();
        Step("pressed again", false, 1, 0);
        slots.Bound = false;
        Change();
        Press();
        Step("pressed without a key", false, 1, 1);
        Answer(1);
        Step("answered no", false, 1, 1);
        Change();
        Press();
        Answer(0);
        Step("answered yes", false, 2, 2);
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>Every row of every page pressed at its left end, in its middle and at its right end, the page wheeled to it.</summary>
    [Test, GameData]
    public void TheMouseDoesWhatItDoesInTheMovie([Values] bool features)
    {
        var b = Open(features: features);
        var bad = new List<string>();
        int pressed = 0, lists = 0;
        var shut = new HashSet<string>();
        void Compare(string when)
        {
            foreach (var d in OptionFormTests.Differences(b.P.H, b.Form, b.Form.Current.Index)) if (!bad.Exists(o => o.EndsWith(d))) bad.Add($"{when}: {d}");
            // at its end ours goes on as far as the last row does; the movie stops with that row cut
            double past = b.W.Scroll.First == b.W.Scroll.Last ? 6 : 1;
            if ((b.W.Offset - b.MovieOffset > past || b.MovieOffset - b.W.Offset > 1) && !b.W.OnKeys) bad.Add($"{when}: scrolled {b.W.Offset} is {b.MovieOffset:0.##} in the movie");
        }
        foreach (int tab in b.P.Tabs.Keys)
        {
            b.Show(tab);
            if (b.W.OnKeys) continue;
            string page = $"page {tab} {b.Form.Current.Label}";
            var (ox, oy) = b.Origin;
            for (int guard = 0; b.W.Offset > 0 && guard < 60; guard++) { b.Move(ox + 400, oy + 300); b.Wheel(1); }
            Compare(page);
            foreach (var c in b.W.Rows.Where(c => c.Shown && c.Kind is OptionKind.Check or OptionKind.Radio or OptionKind.Slider or OptionKind.Drop).OrderBy(c => c.Y).ToList())
            {
                for (int guard = 0; b.W.BoxOf(c).Bottom > (c.Kind == OptionKind.Drop ? 500 : 600) && b.W.Scroll.First < b.W.Scroll.Last && guard < 60; guard++) { b.Move(ox + 630, oy + 300); b.Wheel(-1); }
                var box = b.W.BoxOf(c);
                double cy = box.Y + box.Height / 2;
                // a slider in the middle of a step: the movie's tracks are up to three units longer or shorter than each other
                double steps = c.Kind == OptionKind.Slider ? Math.Round((c.Max - c.Min) / c.Step) : 1;
                double half = c.Kind == OptionKind.Slider ? (OptionWindow.SliderLead + OptionWindow.SliderRange * Math.Floor(steps / 2) / steps) / box.Width : 0.5;
                foreach (double part in c.Kind == OptionKind.Drop ? new[] { 0.5 } : new[] { 0.02, half, 0.97 })
                {
                    string when = $"{page} {c.Kind} {c.Name} pressed at {part}";
                    b.ClickAt(box.X + box.Width * part, cy);
                    pressed++;
                    if (c.Kind == OptionKind.Drop && c.Takes && c.Items.Count > 0)
                    {
                        lists++;
                        b.Ticks(20);
                        if (!b.W.MenuOpen) { bad.Add(when + ": no list"); continue; }
                        int row = b.W.MenuBar.First + (c.Index == b.W.MenuBar.First ? 1 : 0);
                        var r = b.W.Box(new(OptionSpot.MenuRow, Math.Min(row, c.Items.Count - 1)));
                        b.ClickAt(r.X + 12, r.Y + r.Height / 2, 20);
                        if (b.W.MenuOpen) bad.Add(when + ": the list stays");
                        // three lists of the Graphics page close again in the movie when it runs without a screen: they are picked for it
                        if (b.P.Control(c.Name) is { } o && Rt.ToInt32(b.P.H.Get(o, "selectedIndex")) != c.Index) { shut.Add(c.Name); b.P.H.Set(o, "selectedIndex", c.Index); b.Ticks(2); }
                    }
                    Compare(when);
                }
            }
        }
        TestContext.WriteLine($"{pressed} presses, {lists} lists");
        Assert.That(pressed, Is.GreaterThan(100));
        Assert.That(lists, Is.GreaterThan(5));
        Assert.That(shut, Is.SubsetOf(new[] { "m_shadow", "m_optimalHide", "m_multisampling" }));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    const int Space = 32, Enter = 13, End = 35, Home = 36, Left = 37, Up = 38, Right = 39, Down = 40, Delete = 46, PageUp = 33, PageDown = 34;

    /// <summary>The row pressed last has the keys, in the movie and here.</summary>
    [Test, GameData]
    public void TheKeysDoWhatTheyDoInTheMovie()
    {
        var b = Open(features: true);
        var bad = new List<string>();
        int kinds = 0;
        foreach (int tab in b.P.Tabs.Keys)
        {
            b.Show(tab);
            if (b.W.OnKeys) continue;
            var (ox, oy) = b.Origin;
            for (int guard = 0; b.W.Offset > 0 && guard < 60; guard++) { b.Move(ox + 400, oy + 300); b.Wheel(1); }
            foreach (var kind in new[] { OptionKind.Check, OptionKind.Radio, OptionKind.Slider })
            {
                if (b.W.Rows.FirstOrDefault(c => c.Kind == kind && c.Takes && b.W.BoxOf(c).Bottom < 600) is not { } c) continue;
                kinds++;
                var box = b.W.BoxOf(c);
                b.ClickAt(box.X + box.Width * (kind == OptionKind.Slider ? .4 : .02), box.Y + box.Height / 2);
                foreach (uint key in new uint[] { Space, Enter, Left, Left, Right, Up, Down, Home, End, PageUp, PageDown, Delete })
                {
                    b.P.H.Player.Key(key, 0, true, false); b.H.Player.Key(key, 0, true, false);
                    b.P.H.Player.Key(key, 0, false, false); b.H.Player.Key(key, 0, false, false);
                    b.Ticks(2);
                    foreach (var d in OptionFormTests.Differences(b.P.H, b.Form, b.Form.Current.Index)) bad.Add($"page {tab} {kind} {c.Name}, key {key}: {d}");
                }
            }
        }
        Assert.That(kinds, Is.GreaterThan(10));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    /// <summary>A page begins at its top, whatever the page before it was scrolled to; one that was left is there again where it was.</summary>
    [Test, GameData]
    public void APageBeginsAtItsTop()
    {
        var b = Open(features: true);
        int seen = 0;
        foreach (int from in b.P.Tabs.Keys)
            foreach (int to in b.P.Tabs.Keys)
            {
                if (from == to) continue;
                b.Form.ShowTab(from);
                if (b.W.Scroll.Last == 0) continue;
                b.W.Scroll.MoveTo(b.W.Scroll.Last);
                b.Form.ShowTab(to);
                Assert.That(b.W.Scroll.First, Is.Zero, $"page {to} after the end of {from}");
                seen++;
            }
        Assert.That(seen, Is.GreaterThan(50));
    }

    /// <summary>The stage gets smaller around the open window, as a larger interface size does: the window is whole on it, with its buttons
    /// under the page. A place the player gave it stays as long as the stage does.</summary>
    [Test, GameData]
    public void AWindowThatFitsStaysWholeOnASmallerStage()
    {
        var b = Open(1920, 1080);
        foreach (var c in new[] { b.P.Movie.Movie, b.Host.Movie })
        {
            var e = (AsDisplayObject)c.Host.Entity;
            typeof(UiController).GetField("placedFromFile", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(c, true);     // its place is the player's
            (e.x, e.y) = (1200, 600);
            c.LayoutAndClear(1920, 1080);
            Assert.That((e.x, e.y), Is.EqualTo((1200.0, 600.0)), "a layout on the same stage moves nothing");
            c.RestoreDevice(1920, 1080, 1160, 696);
            c.LayoutAndClear(1160, 696);
            Assert.That(e.x, Is.InRange(0, 1160 - 681), "from left to right");
            Assert.That(e.y, Is.InRange(0, 696 - OptionWindow.ApplyBox.Bottom), "from top to bottom");
        }
    }

    /// <summary>The window is made anew for the same form (another size, another kind of window): its page, its place and what is not
    /// saved are the same, and the window before it has let go.</summary>
    [Test, GameData]
    public void AnotherWindowGoesOnWhereTheFirstOneStood()
    {
        var b = Open();
        int tab = b.P.Tabs.Keys.First(t => b.Form.ShowTab(t) && b.W.Scroll.Last > 100 && !b.W.OnKeys && b.W.Rows.Any(r => r.Kind == OptionKind.Check && r.Takes));
        var c = b.W.Rows.First(r => r.Kind == OptionKind.Check && r.Takes);
        bool was = c.Selected;
        b.Form.Press(c);
        b.W.Scroll.MoveTo(100);
        var (sheet, form, first) = (b.Form.Current, b.Form, b.W);
        first.Leave();
        var next = new OptionWindow(form);
        Assert.That(next.Page, Is.SameAs(sheet));
        Assert.That(next.Scroll.First, Is.EqualTo(100));
        Assert.That(c.Selected, Is.EqualTo(!was));
        Assert.That(form.ApplyEnabled);
        first.TakeDirty();
        form.Press(c);
        Assert.That(first.Dirty, Is.False, "the first window hears nothing any more");
        Assert.That(next.Dirty);

        // the controller of the next window takes the form as it is: the dialog's pages are not loaded again
        var again = new GameOptionController { Dialog = b.Host.Dialog };
        b.Host.Log.Clear();
        again.Continue(form);
        Assert.That(again.Form.Current, Is.SameAs(sheet));
        Assert.That(b.Host.Log, Is.Empty);
    }
}
