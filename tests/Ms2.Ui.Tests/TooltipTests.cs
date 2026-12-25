using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The tooltip movie (CommonTooltip) run by its own ActionScript with GFxMovieTooltip's C++ side, fed by the game
/// menu's TooltipManager through getUserData "getTooltip" (needs MS2_DATA).</summary>
[NonParallelizable]
[DataFixture]
public class TooltipTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static UiModel NewModel() => new(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    static (UiHost, T) Open<T>(T c, int ticks) where T : UiController
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, NewModel());
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < ticks; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine($"  [{c.Movie}] error: " + e);
        return (h, c);
    }

    [TearDown]
    public void Drop() => UiHost.Tooltips = null;

    static Dictionary<string, string> flash { get => flashBySet.Value; set => flashBySet.Value = value; }
    static readonly PerDataSet<Dictionary<string, string>> flashBySet = new();

    /// <summary>The tooltip movie draws <paramref name="data"/> (createTooltip as a dialog's TooltipManager sends it, with
    /// the movie's "$" strings from korflash): the texts it shows.</summary>
    internal static List<string> Draw(IDictionary<string, object> data) =>
        Texts(DrawStage(data).Stage).Select(t => t.Text).Where(t => t.Length > 0).ToList();

    internal static Player DrawStage(IDictionary<string, object> data)
    {
        Packs();
        if (flash == null)
        {
            flash = new();
            string folder = new Ms2.Formats.World.GameStrings(Packs(), "en").Languages[0];
            using var xr = System.Xml.XmlReader.Create(new MemoryStream(Packs().Read("Xml", $"string/{folder}/korflash.xml")));
            while (xr.Read())
                if (xr.NodeType == System.Xml.XmlNodeType.Element && xr.Name == "key" && xr.GetAttribute("id") is { } id && xr.GetAttribute("value") is { } v)
                    flash[id] = v.Replace("\\n", "\n");
        }
        var tc = new TooltipController();
        var (rt, p) = src.Open(tc.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => flash.TryGetValue(k, out var t) ? t : k;
        var th = new UiHost(p, tc, NewModel());
        Assert.That(th.Load(), Is.True);
        for (int i = 0; i < 5; i++) p.Tick();
        tc.Call("createTooltip", new object[] { 1, data, new Dictionary<string, object> { ["x"] = 600, ["y"] = 300, ["width"] = 40, ["height"] = 20 } });
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        return p;
    }

    internal static IEnumerable<AsTextField> TextFields(AsDisplayObject o) => Texts(o);

    [Test]
    public void TextTooltipIsTheClientsObject()
    {
        Assert.That(AsTooltip.Text(""), Is.Null);
        var t = AsTooltip.Text("x");
        Assert.That(t["tooltip"], Is.EqualTo("export_common_tooltip_tooltipText"));
        Assert.That(t["onDelay"], Is.EqualTo(300));
        Assert.That(t["offDelay"], Is.EqualTo(60000));
        Assert.That(t.ContainsKey("tooltipAlign"), Is.False);
    }

    static IEnumerable<AsTextField> Texts(AsDisplayObject o)
    {
        if (o is AsTextField t) yield return t;
        if (o is AsContainer c)
            foreach (var k in c.Children.ToList())
                foreach (var x in Texts(k)) yield return x;
    }

    [Test]
    [GameData]
    public void GameMenuEntryTooltipIsDrawnByTheTooltipMovie()
    {
        Packs();
        var (th, tc) = Open(new TooltipController(), 5);
        UiHost.Tooltips = tc;
        bool FeatureOn(int id) => NewModel().IsFeatureEnabled(id);
        var (h, c) = Open(new GameMenuController { Table = GameMenuTable.Load(Packs(), FeatureOn) }, 30);

        // the option entry's SystemDropdown (an ITooltip): getTooltipData = getUserData(id, "getTooltip", m_layerName)
        var data = c.GetUserData("getTooltip", new object[] { "option" });
        Assert.That(data?["text"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(NewModel().Tables.Common("s_tooltip_gamemenu_gameoption"), "")));
        Assert.That(data.ContainsKey("tooltipAlign"), Is.False, "a top entry keeps the default align");
        // a child entry (the inventory, in the character group): its key command in brackets, align 3
        var inven = c.GetUserData("getTooltip", new object[] { "inven" });
        TestContext.WriteLine("inven: " + inven?["text"]);
        Assert.That(inven?["tooltipAlign"], Is.EqualTo(3));
        string key = h.Model.Keys.GetKeyName(h.Model.Keys.FindKeyByActionAndPriority(c.Table.FindByName("inven").KeyBind, 0));
        Assert.That(inven["text"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(NewModel().Tables.Common(c.Table.FindByName("inven").Tooltip), key.Length > 0 ? "[" + key + "]" : "")));
        Assert.That(c.GetUserData("getTooltip", new object[] { "nosuchentry" }), Is.Null);

        var menus = h.Child("m_menus");
        var button = (AsDisplayObject)h.Invoke(h.Invoke(menus, "getChildByName", "option"), "getChildByName", "m_button");
        // the button's own art (its bounds also hold the closed drop-down)
        var hits = new List<(double X, double Y)>();
        for (double y = 400; y < 720; y += 2) for (double x = 900; x < 1280; x += 2)
            if (h.Player.MouseTarget(x, y) == button) hits.Add((x, y));
        Assert.That(hits, Is.Not.Empty);
        double hx = (hits.Min(p => p.X) + hits.Max(p => p.X)) / 2, hy = (hits.Min(p => p.Y) + hits.Max(p => p.Y)) / 2;
        h.Player.MouseMove(hx, hy);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); th.Player.Tick(); }
        Assert.That(h.Calls, Does.Contain("getUserData:getTooltip"));
        Assert.That(tc.Open, Has.Count.EqualTo(1), "createTooltip reached the tooltip movie");
        for (int i = 0; i < 30; i++) th.Player.Tick();
        var shown = Texts(th.Player.Stage).Select(t => t.Text).Where(t => t.Length > 0).ToList();
        TestContext.WriteLine("tooltip texts: " + string.Join(" | ", shown));
        Assert.That(shown, DataSets.Name == "cms2" ? Is.Not.Empty : Has.Some.Contains("Select channels"));

        h.Player.MouseMove(1, 1);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); th.Player.Tick(); }
        Assert.That(tc.Open, Is.Empty, "roll out destroys it");
    }

    /// <summary>Counts the "Tooltip" calls the menu's TooltipManager sends (GFxMovieMain::vfunc_4 to FindMovie(5)).</summary>
    sealed class TooltipCalls : ITooltipMovie
    {
        public readonly List<string> Calls = new();
        public void Call(string method, object[] args) => Calls.Add(method);
        public int Count(string method) => Calls.Count(m => m == method);
    }

    /// <summary>The points of the 1280x720 stage whose hit test finds <paramref name="target"/>, every 2 px.</summary>
    static List<(double X, double Y)> HitPoints(UiHost h, AsDisplayObject target)
    {
        var hits = new List<(double X, double Y)>();
        for (double y = 0; y < 720; y += 2) for (double x = 0; x < 1280; x += 2)
            if (h.Player.MouseTarget(x, y) == target) hits.Add((x, y));
        return hits;
    }

    /// <summary>
    /// TooltipManager.appendMouseEvent creates the tooltip on ROLL_OVER (showTooltipMouseEvent: createTooltip through
    /// ExternalInterface, GFxMovieTooltip::CreateTooltip @0x1422f1150) and destroys it on ROLL_OUT; nothing listens to MOUSE_MOVE.
    /// So a pointer moving inside one entry keeps one hit target and creates nothing more (the tooltip movie is its own
    /// movie, not in the menu's hit walk, so it cannot flip the target), and only a move onto the next entry creates the next one.
    /// </summary>
    [Test]
    [GameData]
    public void ATooltipIsCreatedOncePerRollOverAndMovesInsideTheEntryKeepTheTarget()
    {
        Packs();
        var tips = new TooltipCalls();
        UiHost.Tooltips = tips;
        bool FeatureOn(int id) => NewModel().IsFeatureEnabled(id);
        var (h, _) = Open(new GameMenuController { Table = GameMenuTable.Load(Packs(), FeatureOn) }, 30);
        var menus = h.Child("m_menus");
        AsDisplayObject Button(string entry) => (AsDisplayObject)h.Invoke(h.Invoke(menus, "getChildByName", entry), "getChildByName", "m_button");
        var option = Button("option");
        var home = Button("home");
        var inside = HitPoints(h, option);
        var next = HitPoints(h, home);
        Assert.That(inside, Has.Count.GreaterThan(20));
        Assert.That(next, Is.Not.Empty);

        void MoveTo((double X, double Y) at) { h.Player.MouseMove(at.X, at.Y); h.Player.Tick(); }
        MoveTo(inside[inside.Count / 2]);
        Assert.That(tips.Count("createTooltip"), Is.EqualTo(1), "the roll over creates the tooltip");
        // 40 moves spread over the entry's whole hit area
        for (int i = 0; i < 40; i++)
        {
            var at = inside[i * (inside.Count - 1) / 39];
            MoveTo(at);
            Assert.That(h.Player.MouseTarget(at.X, at.Y), Is.SameAs(option), $"the target at {at}");
        }
        Assert.That((tips.Count("createTooltip"), tips.Count("destroyTooltip")), Is.EqualTo((1, 0)), "moves inside one entry create nothing more");

        MoveTo(next[next.Count / 2]);
        Assert.That(tips.Count("createTooltip"), Is.EqualTo(2), "the next entry's roll over creates the next tooltip");
        Assert.That(tips.Calls.IndexOf("destroyTooltip"), Is.InRange(1, tips.Calls.LastIndexOf("createTooltip") - 1), "the roll out destroyed the first one before");
    }

    /// <summary>
    /// Cross-movie tooltip ID isolation: each UiHost runs its own TooltipManager whose m_tooltipID starts at 0, whereas the
    /// client shares one TooltipManager in main.gfx (GFxMovieMain::vfunc_4 -> GFxMovieTooltip::vfunc_3, gfxmoviemain.cpp:130,
    /// gfxmovietooltip.cpp:54). Two hosts both allocating local ID 1 must map to distinct IDs in CommonTooltip so destroying
    /// host B's tooltip neither closes host A's nor orphans host B's, and unloading host A cleans up its remaining tooltips.
    /// </summary>
    [Test]
    [GameData]
    public void TwoMoviesWithCollidingLocalTooltipIdsDoNotClobberOrOrphanEachOther()
    {
        Packs();
        var (th, tc) = Open(new TooltipController(), 5);
        UiHost.Tooltips = tc;

        var (hostA, _) = Open(new GameMenuController(), 10);
        var (hostB, _) = Open(new GameMenuController(), 10);
        var rectA = hostA.ToAs(new Dictionary<string, object> { ["x"] = 100.0, ["y"] = 100.0, ["width"] = 40.0, ["height"] = 20.0 });
        var rectB = hostB.ToAs(new Dictionary<string, object> { ["x"] = 300.0, ["y"] = 100.0, ["width"] = 40.0, ["height"] = 20.0 });
        var dataA = hostA.ToAs(new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_tooltipText", ["text"] = "FromA", ["onDelay"] = 0 });
        var dataB = hostB.ToAs(new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_tooltipText", ["text"] = "FromB", ["onDelay"] = 0 });

        var root = (AsContainer)th.Entity;
        int baseChildren = root.Children.Count;

        // Both hosts emit createTooltip with local ID 1 (as two fresh TooltipManagers do)
        hostA.Player.External("Tooltip", new object[] { "createTooltip", 1, dataA, rectA });
        hostB.Player.External("Tooltip", new object[] { "createTooltip", 1, dataB, rectB });
        th.Player.Tick();

        Assert.That(tc.Open, Has.Count.EqualTo(2), "two hosts' local ID 1 must map to two distinct open IDs");
        Assert.That(root.Children, Has.Count.EqualTo(baseChildren + 2), "CommonTooltip holds both tooltips");

        // Host B rolls out and destroys its local ID 1: Host A's tooltip must survive, and Host B's must be gone
        hostB.Player.External("Tooltip", new object[] { "destroyTooltip", 1 });
        th.Player.Tick();

        Assert.That(tc.Open, Has.Count.EqualTo(1), "only host B's tooltip was removed");
        Assert.That(root.Children, Has.Count.EqualTo(baseChildren + 1), "no orphaned tooltip left on CommonTooltip");
        var remainingTexts = AllTexts(root).ToList();
        Assert.That(remainingTexts, Does.Contain("FromA"), "host A's tooltip survived");
        Assert.That(remainingTexts, Does.Not.Contain("FromB"), "host B's tooltip was destroyed");

        // Unloading host A cleans up its still-open tooltip
        hostA.Unload();
        th.Player.Tick();
        Assert.That(tc.Open, Is.Empty, "unloading host A destroyed its remaining tooltip");
        Assert.That(root.Children, Has.Count.EqualTo(baseChildren), "CommonTooltip returns to baseline after unload");
        Assert.That(th.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// On a scene change, MovieDialog._ExitTree runs without Host.Unload(), while TooltipLayer stays under GetTree().Root.
    /// Calling DestroyOwnedTooltips() directly must remove only that host's tooltips from CommonTooltip and be idempotent.
    /// </summary>
    [Test]
    [GameData]
    public void DestroyOwnedTooltipsCleansUpWithoutUnload()
    {
        Packs();
        var (th, tc) = Open(new TooltipController(), 5);
        UiHost.Tooltips = tc;

        var (hostA, _) = Open(new GameMenuController(), 10);
        var (hostB, _) = Open(new GameMenuController(), 10);
        var rect = hostA.ToAs(new Dictionary<string, object> { ["x"] = 100.0, ["y"] = 100.0, ["width"] = 40.0, ["height"] = 20.0 });
        var dataA = hostA.ToAs(new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_tooltipText", ["text"] = "SceneA", ["onDelay"] = 0 });
        var dataB = hostB.ToAs(new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_tooltipText", ["text"] = "SceneB", ["onDelay"] = 0 });

        var root = (AsContainer)th.Entity;
        int baseChildren = root.Children.Count;

        hostA.Player.External("Tooltip", new object[] { "createTooltip", 1, dataA, rect });
        hostB.Player.External("Tooltip", new object[] { "createTooltip", 1, dataB, rect });
        th.Player.Tick();
        Assert.That(tc.Open, Has.Count.EqualTo(2));

        // Simulate scene exit without Host.Unload()
        hostA.DestroyOwnedTooltips();
        th.Player.Tick();
        Assert.That(tc.Open, Has.Count.EqualTo(1), "only host A's tooltip was removed");
        Assert.That(root.Children, Has.Count.EqualTo(baseChildren + 1));
        var remaining = AllTexts(root).ToList();
        Assert.That(remaining, Does.Not.Contain("SceneA"));
        Assert.That(remaining, Does.Contain("SceneB"));

        // Second call is a no-op; cleaning up host B empties CommonTooltip
        hostA.DestroyOwnedTooltips();
        hostB.DestroyOwnedTooltips();
        th.Player.Tick();
        Assert.That(tc.Open, Is.Empty);
        Assert.That(root.Children, Has.Count.EqualTo(baseChildren));
        Assert.That(th.RT.Errors, Is.Empty);
    }

    static IEnumerable<string> AllTexts(AsDisplayObject o)
    {
        if (o is AsTextField tf && !string.IsNullOrEmpty(tf.Text)) yield return tf.Text;
        if (o is AsContainer c)
            foreach (var ch in c.Children)
                foreach (var s in AllTexts(ch)) yield return s;
    }
}
