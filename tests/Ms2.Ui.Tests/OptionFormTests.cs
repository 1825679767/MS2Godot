using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Host = Ms2.Ui.Tests.GameOptionTests.Host;

namespace Ms2.Ui.Tests;

/// <summary>The native options window's form against the movie: both run on their own dialog with the same settings, and every page has
/// to hold the same rows at the same places with the same values, whatever is done to them (needs MS2_DATA).</summary>
[DataFixture]
public class OptionFormTests
{
    internal sealed class Pair
    {
        public UiHost H;
        public Host Movie, Native;
        public OptionForm Form;
        public Dictionary<int, (int Opt, int Cat)> Tabs;

        public void Show(int tab)
        {
            var at = Tabs[tab];
            GameOptionTests.SelectAt(H, at.Opt, at.Cat);
            Settle();
            Assert.That(Form.ShowTab(tab), Is.True, $"page {tab}");
            Native.Dialog.Update();
        }

        public void Settle()
        {
            for (int i = 0; i < 2; i++) { Movie.Dialog.Update(); H.Player.Tick(); }
        }

        public AsObject Control(string name) => H.Invoke(H.Entity, "getTabChild", name, -1) as AsObject;
        public OptionControl Row(string name) => Form.Current.Rows.FirstOrDefault(c => c.Name == name);
    }

    static string S(object o) => Rt.IsNullish(o) ? "" : Rt.ToString(o);

    /// <summary>The features the pages ask about, each data set's own ones or all of them.</summary>
    static readonly int[] Features = { 0xaf, 0xb5, 0xbe, 0x96, 0xf1, 0xe1, 0x8c, 0xdd, 0xd6, 0xc3 };

    /// <summary>What both sides of a pair begin with.</summary>
    internal static void Same(Host host, bool features, bool own, Action<Host> setup)
    {
        host.MovieFeatures = features;
        if (features) foreach (int f in Features) host.Features.Add(f);
        host.Dialog = new GameOptionDialog(host);   // the pages follow the features
        if (host.Movie != null) host.Movie.Dialog = host.Dialog;
        if (own) host.Dialog.AddOwnPages(new GameOptionTests.Store());
        setup?.Invoke(host);
    }

    internal static Pair Open(bool features = false, bool own = true, int scene = 0, int tab = 0, Action<Host> setup = null, int stageW = 1282, int stageH = 722)
    {
        void Same(Host host) => OptionFormTests.Same(host, features, own, setup);
        var p = new Pair();
        (p.H, p.Movie) = GameOptionTests.Load(tab, stageW, stageH, Same, scene);
        p.Native = new Host { SceneId = scene };
        Same(p.Native);
        if (tab != 0) p.Native.Dialog.SetTab(tab);
        var names = MovieNames(p.H);
        p.Form = p.Native.Form = new OptionForm(p.Native.Dialog, t => p.H.Player.Translate?.Invoke(t) ?? t,
            t => Width(p.H, t), (symbol, name) => names.Contains((symbol, name)));
        p.Native.Dialog.OnLoadComplete();
        p.Form.Loaded();
        p.Tabs = GameOptionTests.MapTabs(p.H, p.Movie);
        p.Settle();
        return p;
    }

    /// <summary>Every named control of the client's pages in the player's movie, by the page's symbol.</summary>
    internal static HashSet<(string, string)> MovieNames(UiHost h)
    {
        var all = new HashSet<(string, string)>();
        for (int key = 1; key <= 15; key++)
        {
            string symbol = OptionRows.SymbolOf(key);
            if (h.RT.GetClass(symbol) is not { } cls || h.RT.Construct(cls, Array.Empty<object>()) is not AsContainer page) continue;
            foreach (var c in page.Children) if (S(h.Get(c, "name")) is { Length: > 0 } name) all.Add((symbol, name));
        }
        return all;
    }

    internal static double Width(UiHost h, string text)
    {
        if (ruler == null || !ReferenceEquals(rulerHost, h))
        {
            var tab = h.Invoke(h.Entity, "getTabComponent", 1) as AsContainer;
            ruler = (AsTextField)tab.Children.First(c => c is AsTextField);
            rulerHost = h;
        }
        string was = S(h.Get(ruler, "text"));
        h.Set(ruler, "text", text);
        double w = Accessibility.DrawnText.Width(h, ruler);
        h.Set(ruler, "text", was);
        return w;
    }
    [ThreadStatic] static AsTextField ruler;
    [ThreadStatic] static UiHost rulerHost;

    [Test, GameData]
    public void TheResetQuestionNamesThePageInWords()
    {
        var p = Open(features: true);
        p.H.Player.Translate = key => key.StartsWith("$s_gameoption_") ? "words of " + key[1..] : null;
        foreach (int tab in p.Tabs.Keys)
        {
            p.Show(tab);
            foreach (string name in new[] { "getCurrentTabName", "getCurrentCategoryName" })
            {
                string words = p.Native.InvokeString(name);
                Assert.That(words, Is.EqualTo(p.Movie.InvokeString(name)), $"page {tab}, {name}");
                Assert.That(words, Is.Not.Empty.And.Not.StartWith("$"), $"page {tab}, {name}");
            }
        }
    }

    sealed record Seen(OptionKind Kind, string Name, string Label, double X, double Y, bool Shown, bool Enabled, bool Selected, double Value, double Min, double Max, int Index, string Items);

    static OptionKind? KindOf(AsObject o)
    {
        string c = o.Class.Name;
        bool Has(string s) => c.Contains(s, StringComparison.OrdinalIgnoreCase);
        return o is AsTextField ? OptionKind.Heading : Has("line") ? OptionKind.Line : Has("radio") ? OptionKind.Radio : Has("checkbox") ? OptionKind.Check
            : Has("slider") ? OptionKind.Slider : Has("dropdown_ani") ? OptionKind.Drop : Has("btn") ? OptionKind.Button : Has("input") ? OptionKind.Input : null;
    }

    static List<Seen> MoviePage(UiHost h, int tab)
    {
        var list = new List<Seen>();
        void Walk(AsObject parent, string prefix, double x0, double y0)
        {
            for (int i = 0, n = Rt.ToInt32(h.Get(parent, "numChildren")); i < n; i++)
            {
                if (h.Invoke(parent, "getChildAt", (double)i) is not AsObject c || !Rt.ToBoolean(h.Get(c, "visible"))) continue;
                string name = S(h.Get(c, "name"));
                double x = x0 + Rt.ToNumber(h.Get(c, "x")), y = y0 + Rt.ToNumber(h.Get(c, "y"));
                if (KindOf(c) is not { } kind)
                {
                    if (name == "m_playInstrumentStep") Walk(c, name + ".", x, y);
                    continue;
                }
                if (name.EndsWith("TipArea")) continue;
                if (name.StartsWith("instance") || name.StartsWith("root")) name = "";
                string items = "";
                if (kind == OptionKind.Drop && h.Get(c, "dataProvider") is AsObject dp)
                    for (int k = 0; k < Rt.ToInt32(h.Get(dp, "length")); k++) items += S(h.Get(h.Invoke(dp, "requestItemAt", (double)k), "label")) + "|";
                string label = kind is OptionKind.Heading or OptionKind.Input ? S(h.Get(c, "text")) : kind is OptionKind.Check or OptionKind.Radio or OptionKind.Button ? S(h.Get(c, "label")) : "";
                list.Add(new(kind, prefix + name, label, x, y, true, kind is OptionKind.Heading or OptionKind.Line || Rt.ToBoolean(h.Get(c, "enabled")),
                    kind is OptionKind.Check or OptionKind.Radio && Rt.ToBoolean(h.Get(c, "selected")),
                    kind == OptionKind.Slider ? Rt.ToNumber(h.Get(c, "value")) : 0, kind == OptionKind.Slider ? Rt.ToNumber(h.Get(c, "minimum")) : 0,
                    kind == OptionKind.Slider ? Rt.ToNumber(h.Get(c, "maximum")) : 0, kind == OptionKind.Drop ? Rt.ToInt32(h.Get(c, "selectedIndex")) : -1, items));
            }
        }
        if (h.Invoke(h.Entity, "getTabComponent", tab) is AsObject page) Walk(page, "", 0, 0);
        return list;
    }

    static List<Seen> FormPage(OptionForm form) => form.Current.Rows.Where(c => c.Shown).Select(c => new Seen(
        c.Kind is OptionKind.Note or OptionKind.Text or OptionKind.Value ? OptionKind.Heading : c.Kind, c.Name, c.Kind == OptionKind.Input ? c.Text : c.Label, c.X, c.Y, true, c.Enabled,
        c.Selected, c.Value, c.Min, c.Max, c.Kind == OptionKind.Drop ? c.Index : -1, string.Concat(c.Items.Select(i => i + "|")))).ToList();

    /// <summary>What differs between the open page and the movie's.</summary>
    static List<string> Differences(Pair p, int tab, double within = 1) => Differences(p.H, p.Form, tab, within);
    internal static List<string> Differences(UiHost h, OptionForm of, int tab, double within = 1)
    {
        var bad = new List<string>();
        if (of.Current.IsKeys) return bad;
        var movie = MoviePage(h, tab);
        var form = FormPage(of);
        string page = $"page {tab} {of.Current.Label}: ";
        string Told(string t) => (h.Player.Translate?.Invoke(t) ?? t).Trim();
        foreach (var m in movie)
        {
            Seen f = null;
            if (m.Name.StartsWith("m_") && m.Kind != OptionKind.Line) f = form.Find(x => x.Name == m.Name);
            else f = form.Where(x => x.Kind == m.Kind && (m.Kind == OptionKind.Line || Told(x.Label) == Told(m.Label))).OrderBy(x => Math.Abs(x.Y - m.Y)).FirstOrDefault();
            if (f == null) { if (m.Kind != OptionKind.Heading || m.Label != "") bad.Add(page + "missing " + m); continue; }
            form.Remove(f);
            if (Math.Abs(f.Y - m.Y) > within) bad.Add($"{page}{m.Kind} {m.Name} '{m.Label}' y {f.Y:0.##} is {m.Y:0.##} in the movie");
            if (Math.Abs(f.X - m.X) > 1.5) bad.Add($"{page}{m.Kind} {m.Name} '{m.Label}' x {f.X:0.##} is {m.X:0.##} in the movie");
            if (Told(f.Label) != Told(m.Label) || f.Enabled != m.Enabled || f.Selected != m.Selected || f.Value != m.Value || f.Min != m.Min || f.Max != m.Max || f.Index != m.Index || f.Items != m.Items)
                bad.Add(page + m.Name + ": " + string.Join(", ", typeof(Seen).GetProperties().Where(q => q.Name is not ("X" or "Y" or "Kind" or "Name") && !Equals(q.GetValue(f), q.GetValue(m)))
                    .Select(q => $"{q.Name} {q.GetValue(f)} is {q.GetValue(m)}")));
        }
        foreach (var f in form) bad.Add(page + "too much " + f);
        return bad;
    }

    [Test, GameData]
    public void EveryPageIsTheMovies([Values] bool features, [Values] bool own)
    {
        var p = Open(features, own);
        Assert.That(p.Form.ApplyEnabled, Is.False);
        var bad = new List<string>();
        foreach (int tab in p.Tabs.Keys)
        {
            Assert.That(p.Movie.Dialog.GetPageByIndex(tab)?.Id, Is.EqualTo(p.Native.Dialog.GetPageByIndex(tab)?.Id), $"page {tab}");
            p.Show(tab);
            Assert.That(p.Native.Dialog.Tab, Is.EqualTo(p.Movie.Dialog.Tab));
            bad.AddRange(Differences(p, tab));
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    /// <summary>A row that something outside the player's settings holds (the environment, local.cfg) says so and takes nothing.</summary>
    [Test, GameData]
    public void AHeldRowSaysWhoHoldsIt()
    {
        const string who = "Set in local.cfg.";
        var p = Open(own: false, setup: h => h.Dialog.AddOwnPages(new GameOptionTests.Store { LockAll = who }));
        var bad = new List<string>();
        int held = 0;
        foreach (int tab in p.Tabs.Keys)
        {
            p.Show(tab);
            bad.AddRange(Differences(p, tab, 1.5));
            var rows = p.Form.Current.Rows;
            foreach (var c in rows)
            {
                if (!c.Own || c.Kind is not (OptionKind.Check or OptionKind.Slider or OptionKind.Drop) || !c.Shown) continue;
                held++;
                if (c.Takes) bad.Add($"page {tab}: {c.Name} can be changed");
                if (p.Form.Press(c) || p.Form.Slide(c, c.Value == c.Min ? c.Max : c.Min) || p.Form.Choose(c, c.Index == 0 ? 1 : 0) || p.Form.Reset(c)) bad.Add($"page {tab}: {c.Name} changed");
                string note = ExperimentalOptionPage.NoteName(c.Name);
                if (!rows.Any(n => n.Name == note && n.Shown && n.Label == who)) bad.Add($"page {tab}: {c.Name} does not say why");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
        Assert.That(held, Is.GreaterThan(20));
        Assert.That(p.Form.ApplyEnabled, Is.False);
    }

    /// <summary>The options as they stand, every field of every group.</summary>
    static string Kept(Host host) => JsonSerializer.Serialize(host.Opt, dump) + JsonSerializer.Serialize(host.AccountCommunity, dump)
        + JsonSerializer.Serialize(host.GamePad, dump) + JsonSerializer.Serialize(host.Flag, dump);
    static readonly JsonSerializerOptions dump = new() { IncludeFields = true, WriteIndented = true, ReferenceHandler = ReferenceHandler.IgnoreCycles };

    static List<string> KeptDifferences(Pair p, string when)
    {
        string[] f = Kept(p.Native).Split('\n'), m = Kept(p.Movie).Split('\n');
        var bad = new List<string>();
        for (int i = 0; i < Math.Max(f.Length, m.Length); i++)
            if (f.ElementAtOrDefault(i) != m.ElementAtOrDefault(i)) bad.Add($"{when}: kept {f.ElementAtOrDefault(i)} is {m.ElementAtOrDefault(i)}");
        return bad;
    }

    static IEnumerable<string> Done(Host h) => h.Log.Where(l => !l.StartsWith("apply "));

    /// <summary>The same change on both: a tick flipped, a slider to its other end, the next entry of a list.</summary>
    static void Change(Pair p, OptionControl c)
    {
        var o = p.Control(c.Name);
        Assert.That(o, Is.Not.Null, c.Name);
        switch (c.Kind)
        {
            case OptionKind.Check: p.H.Set(o, "selected", !Rt.ToBoolean(p.H.Get(o, "selected"))); p.Form.Press(c); break;
            case OptionKind.Radio: p.H.Set(o, "selected", true); p.Form.Press(c); break;
            case OptionKind.Slider:
                double to = c.Value > (c.Min + c.Max) / 2 ? c.Min : c.Max;
                p.H.Set(o, "value", to);
                p.Form.Slide(c, to);
                break;
            case OptionKind.Drop:
                int next = c.Items.Count == 0 ? -1 : (c.Index + 1) % c.Items.Count;
                if (next < 0) break;
                p.H.Set(o, "selectedIndex", next);
                p.Form.Choose(c, next);
                break;
        }
        p.Settle();
        p.Native.Dialog.Update();
    }

    /// <summary>Every control of every page changed, one after the other, then applied: both save the same; then the defaults, of the
    /// page and of all.</summary>
    [Test, GameData]
    public void EveryChangeIsTheMovies([Values] bool features)
    {
        var p = Open(features);
        var bad = new List<string>();
        foreach (int tab in p.Tabs.Keys)
        {
            p.Show(tab);
            if (p.Form.Current.IsKeys) continue;
            foreach (var c in p.Form.Current.Rows.Where(c => c.Name.Length > 0).ToList())
            {
                if (!c.Takes || c.Kind is OptionKind.Radio && c.Selected) continue;
                Change(p, c);
                foreach (var d in Differences(p, tab)) if (!bad.Exists(b => b.EndsWith(d))) bad.Add($"after {c.Name}: {d}");
                if (c.Kind != OptionKind.Button) Assert.That(p.Form.ApplyEnabled, Is.True, c.Name);
            }
        }
        p.Movie.Log.Clear(); p.Native.Log.Clear();
        p.Movie.Dialog.Call("OnSave"); p.Form.Apply();
        p.Settle();
        Assert.That(Done(p.Native), Is.EqualTo(Done(p.Movie)));
        // the movie's own button was not pressed here; OptionWindowTests.ApplyGoesOnAndOffAsInTheMovie presses both
        Assert.That(p.Form.ApplyEnabled, Is.False);
        bad.AddRange(KeptDifferences(p, "applied"));
        foreach (int which in new[] { 0, 1 })
        {
            p.Show(1);
            // the answers of the question behind the button for the defaults
            p.Movie.Dialog.OnMessage("OnInit", which); p.Native.Dialog.OnMessage("OnInit", which);
            Assert.That(p.Form.ApplyEnabled, Is.True, $"defaults {which} can be applied");
            p.Settle(); p.Native.Dialog.Update();
            foreach (int tab in p.Tabs.Keys)
            {
                p.Show(tab);
                foreach (var d in Differences(p, tab)) bad.Add($"defaults {which}: {d}");
            }
        }
        p.Movie.Dialog.Call("OnSave"); p.Form.Apply();
        bad.AddRange(KeptDifferences(p, "defaults applied"));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    /// <summary>Reads the options from a file with every number outside of what its row can have, as an older version's or an edited file may
    /// have them. How many there are.</summary>
    static int Spoil(GameOption opt, string value)
    {
        var file = new XDocument(new XElement("ms2"));
        opt.Save(file);
        int n = 0;
        foreach (var a in file.Descendants().Attributes())
            if (!a.Name.LocalName.Contains("ersion") && double.TryParse(a.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) { a.Value = value; n++; }
        opt.Load(file, _ => true);
        return n;
    }

    /// <summary>A stored number no row can have shows as in the movie, and the same is kept of it by Apply.</summary>
    [Test, GameData]
    public void NumbersOutOfRangeAreTheMovies([Values("-7", "0", "100000")] string value, [Values] bool features)
    {
        int n = 0;
        var p = Open(features, setup: host => n = Spoil(host.Opt, value));
        Assert.That(n, Is.GreaterThan(20));
        var bad = new List<string>();
        foreach (int tab in p.Tabs.Keys)
        {
            p.Show(tab);
            bad.AddRange(Differences(p, tab));
        }
        p.Form.SetApplyEnabled(true);
        p.Movie.Dialog.Call("OnSave"); p.Form.Apply();
        bad.AddRange(KeptDifferences(p, "applied"));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    /// <summary>A row put back alone takes the same rows with it, and the search finds the same rows and pages.</summary>
    [Test, GameData]
    public void SearchAndRowResetsAreTheMovies([Values] bool features)
    {
        var p = Open(features);
        var h = p.H;
        var ev = h.RT.GetClass("flash.events.Event");
        var input = h.Invoke(h.Entity, "getChildByName", "m_optionSearch");
        var dp = h.Get(h.Invoke(h.Entity, "getChildByName", "m_optionSearchHits"), "dataProvider");
        var bad = new List<string>();
        int found = 0;
        foreach (var text in new[] { "a", "e", "sound", "frame rate", "camera", "scale", "level", "hide", "chat", "zzzz", "" })
        {
            h.Set(input, "text", text);
            h.Invoke(input, "dispatchEvent", h.RT.Construct(ev, new object[] { "change" }));
            h.Player.Tick(); h.Player.Tick();
            p.Form.Search(text);
            var movie = new List<string>();
            for (int i = 1; i < Rt.ToInt32(h.Get(dp, "length")); i++) movie.Add(S(h.Get(h.Invoke(dp, "requestItemAt", (double)i), "label")));
            var form = p.Form.Hits.Select(OptionForm.HitText).ToList();
            found += form.Count;
            bad.AddRange(movie.Except(form).Select(t => $"search '{text}' misses {t}"));
            bad.AddRange(form.Except(movie).Select(t => $"search '{text}' also finds {t}"));
            if (movie.Count != form.Count) bad.Add($"search '{text}' {form.Count} rows, {movie.Count} in the movie");
            p.Form.Dim();
            foreach (var c in p.Form.Current.Rows)
                if (c.Name.Length > 0 && c.Shown && p.Control(c.Name) is { } o && Rt.ToNumber(h.Get(o, "alpha")) < 0.9 != c.Dimmed) bad.Add($"search '{text}' {c.Name} dimmed {c.Dimmed}");
        }
        Assert.That(found, Is.GreaterThan(20));
        foreach (int tab in p.Tabs.Keys)
        {
            p.Show(tab);
            if (p.Form.Current.IsKeys) continue;
            var rows = p.Form.Current.Rows.Where(c => c.Name.Length > 0 && c.Kind is OptionKind.Check or OptionKind.Radio or OptionKind.Slider or OptionKind.Drop).ToList();
            foreach (var c in rows) if (c.Takes) Change(p, c);
            foreach (var c in rows)
            {
                if (!c.Takes) continue;
                h.Invoke(p.Control(c.Name), "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "rightClick", true }));
                p.Form.Reset(c);
                p.Settle(); p.Native.Dialog.Update();
                foreach (var d in Differences(p, tab)) if (!bad.Exists(b => b.EndsWith(d))) bad.Add($"reset of {c.Name}: {d}");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    /// <summary>In simple mode (before the character is in the world) only the pages the movie leaves open can be opened.</summary>
    [Test, GameData]
    public void SimpleModeIsTheMovies([Values] bool own)
    {
        var p = Open(own: own, scene: 0x6200009);
        Assert.That(p.Form.Current.Key, Is.EqualTo(6), "it opens on Graphics");
        var buttons = p.H.Get(p.H.Entity, "m_option");
        var dp = p.H.Get(buttons, "dataProvider");
        Assert.That(p.Form.Groups, Has.Count.EqualTo(Rt.ToInt32(p.H.Get(dp, "length"))));
        for (int i = 0; i < p.Form.Groups.Count; i++)
        {
            var b = p.H.Invoke(buttons, "getButtonAt", (double)i);
            Assert.That(p.Form.Groups[i].Enabled, Is.EqualTo(Rt.ToBoolean(p.H.Get(b, "enabled"))), p.Form.Groups[i].Label);
        }
        Assert.That(p.Form.Open(p.Form.Groups[0]), Is.False);
        Assert.That(p.Form.Current.Key, Is.EqualTo(6));
    }

    /// <summary>A key cell waits for its key and takes it; pressed, it loses its old one, as in the client, and shows so once it is
    /// left. The filter narrows the list.</summary>
    [Test, GameData]
    public void KeyCellsTakeAKey()
    {
        var p = Open(true, setup: h => h.OverrideKeys = GameOptionTests.NewKeys());
        var form = p.Form;
        var d = p.Native.Dialog;
        Assert.That(form.ShowTab(d.MovieIndex(9)), Is.True);
        var sheet = form.Current;
        int all = sheet.KeyRows.Count;
        Assert.That(sheet.IsKeys && all > 5);
        Assert.That(form.ApplyEnabled, Is.False);
        KeyRow Row(object guid) => sheet.KeyRows.First(r => Equals(r.KeyGuid, guid));
        var guid = sheet.KeyRows.First(r => OptionForm.Unlocked(r, 0) && OptionForm.KeyOf(r, 0).Length > 0).KeyGuid;
        string was = OptionForm.KeyOf(Row(guid), 0);

        form.EditKey(Row(guid), 0);
        Assert.That(form.Cell, Is.EqualTo(new KeyCell(guid, 0)));
        Assert.That(d.IsEditingKey, Is.True);
        form.LeaveCell();
        Assert.That(form.Cell, Is.Null);
        Assert.That(d.IsEditingKey, Is.False);
        Assert.That(OptionForm.KeyOf(Row(guid), 0), Is.Empty, "left without a key");

        // a page change in the middle of it ends it too
        form.EditKey(Row(guid), 0);
        Assert.That(form.ShowTab(d.MovieIndex(10)) && form.ShowTab(d.MovieIndex(9)), Is.True);
        Assert.That(form.Cell, Is.Null);
        Assert.That(d.IsEditingKey, Is.False);
        sheet = form.Current;

        // a key another action has: the question holds the cell
        var keys = p.Native.Keys;
        int taken = Enumerable.Range(0x30, 0x40).First(k => keys.IsKeyRebindable(k) && keys.GetKeyAction(k) != 0 && !keys.IsListedInCategory12(keys.GetKeyAction(k))
            && keys.GetKeyAction(k).ToString() != guid.ToString());
        int free = Enumerable.Range(0x30, 0x50).First(k => keys.IsKeyRebindable(k) && keys.GetKeyAction(k) == 0 && !string.IsNullOrEmpty(keys.GetKeyName(k)));
        form.EditKey(Row(guid), 0);
        Assert.That(d.OnKeyId(taken), Is.True);
        form.Settle();
        form.LeaveCell();
        Assert.That(form.Cell, Is.Not.Null, "it waits for the answer");
        d.GetPageByIndex(d.Tab).OnMessage(taken.ToString(), 1);
        form.Settle();
        Assert.That(form.Cell, Is.Null);
        Assert.That(OptionForm.KeyOf(Row(guid), 0), Is.Empty);

        form.EditKey(Row(guid), 0);
        Assert.That(d.OnKeyId(free), Is.True);
        form.Settle();
        Assert.That(form.Cell, Is.Null, "the key ends the edit");
        Assert.That(OptionForm.KeyOf(Row(guid), 0), Is.EqualTo(keys.GetKeyName(free)).And.Not.EqualTo(was));
        Assert.That(form.ApplyEnabled, Is.True);

        form.ClearKey(Row(guid), 0);
        Assert.That(OptionForm.KeyOf(Row(guid), 0), Is.Empty);
        form.ClearKeys(sheet.KeyRows.First(r => r.IsClearable()));

        string label = form.Read(Row(guid).Label);
        form.EditKey(Row(guid), 0);
        form.FilterFocused();
        Assert.That(form.Cell, Is.Null, "the filter takes the keyboard");
        form.FilterKeys(label);
        Assert.That(sheet.KeyRows.Count, Is.GreaterThan(0).And.LessThan(all));
        form.FilterKeys("");
        Assert.That(sheet.KeyRows, Has.Count.EqualTo(all));
    }

    /// <summary>With something to apply the way out asks first, on OK as on the close button; without, it closes.</summary>
    [Test, GameData]
    public void ClosingAsksOnlyWithAChange()
    {
        var p = Open();
        p.Form.Close();
        Assert.That(p.Native.Log, Does.Contain("close"));
        p = Open();
        p.Form.Press(p.Form.Current.Rows.First(c => c.Kind == OptionKind.Check && c.Takes));
        p.Native.Log.Clear();
        p.Form.Close();
        Assert.That(p.Native.Log, Has.None.EqualTo("close"));
        Assert.That(p.Native.Log, Has.Some.Contains("box"), "it asks");
        p.Form.Apply();
        p.Native.Log.Clear();
        p.Form.Close();
        Assert.That(p.Native.Log, Does.Contain("close"));
    }
}
