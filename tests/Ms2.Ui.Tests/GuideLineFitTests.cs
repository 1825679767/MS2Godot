using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The tutorial line and the summary panel of uiguideevent (GuideTutorial.addText / GuideSummary.alignment) lay a text out
/// as one line of 46 px (the summary's own size) that never wraps; a long English line ran past both screen edges and under
/// the tutorial's Space SKIP button. Every text of the guide table, on both panes, must fit the stage of a 1280 x 720 and
/// a 1920 x 1080 window (UiScale.MovieStage at option 1: 1837 and 1922 wide). Needs MS2_DATA; both data sets run it.
/// </summary>
[DataFixture]
public class GuideLineFitTests
{
    static readonly (double W, double H)[] Stages = { (1837, 1034), (1922, 1082) };

    static PackSetBox box { get => boxBySet.Value; set => boxBySet.Value = value; }
    static readonly PerDataSet<PackSetBox> boxBySet = new();

    sealed class PackSetBox
    {
        public Ms2.Formats.Pack.PackSet Packs;
        public MovieSource Src;
        public GameTables Tables;
        public KeyTable Keys;
        public GuideStrings Strings;
    }

    static PackSetBox Data()
    {
        if (box != null) return box;
        var packs = TestData.Packs(DataSets.Dir());
        var b = new PackSetBox { Packs = packs, Src = TestData.Movies(packs), Tables = GameTables.Shared(packs, "en"), Keys = new KeyTable(packs, "en") };
        b.Strings = GuideStrings.Shared(packs, "en");
        return box = b;
    }

    static (GuideEventController c, UiHost h, Player p) Open(double w, double hgt)
    {
        var d = Data();
        var c = new GuideEventController { Strings = d.Strings };
        var (rt, p) = d.Src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = w; p.StageH = hgt;
        var h = new UiHost(p, c, new UiModel(d.Tables) { Keys = d.Keys });
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, h, p);
    }

    static (double L, double R) Bounds(UiHost h, object o, object stage)
    {
        var r = h.Invoke(o, "getBounds", stage);
        double x = Rt.ToNumber(h.Get(r, "x"));
        return (x, x + Rt.ToNumber(h.Get(r, "width")));
    }

    /// <summary>The text ids the guide table's events show on a pane: uiTutorial's text steps, uiSummary's textId.</summary>
    static HashSet<uint> Shown(bool summary)
    {
        var ids = new HashSet<uint>();
        foreach (var e in GuideTable.Load(Data().Packs).Events.Trees())
            foreach (var a in e.Descendants("action"))
            {
                string type = (string)a.Attribute("type");
                if (!summary && type == "uiTutorial")
                    foreach (var t in a.Elements("text")) { if (uint.TryParse((string)t.Attribute("textId"), out uint id)) ids.Add(id); }
                if (summary && type == "uiSummary" && uint.TryParse((string)a.Attribute("textId"), out uint sid)) ids.Add(sid);
            }
        return ids;
    }

    /// <summary>The ids whose line runs past the stage (either pane) or under the tutorial's skip button.</summary>
    static List<string> Overflows(bool summary, double w, double hgt, out int shown)
    {
        var (c, h, p) = Open(w, hgt);
        var pane = h.Child(summary ? "guideSummary" : "guideTutorial");
        var stage = h.Get(pane, "stage");
        var container = h.Get(h.Get(pane, "m_text"), "container");
        var bad = new List<string>();
        shown = 0;
        foreach (uint id in Data().Strings.Ids)
        {
            if (Data().Strings.Text(id).Trim().Length == 0) continue;
            if (summary) c.ShowSummary(100, (int)id); else c.ShowTutorial(100, (int)id, true);
            for (int i = 0; i < 3; i++) p.Tick();
            shown++;
            var (l, r) = Bounds(h, container, stage);
            double right = w;
            if (!summary) right = Bounds(h, h.Get(h.Get(pane, "m_text"), "skipIcon"), stage).L;
            if (l < -0.5 || r > right + 0.5) bad.Add($"{id}:[{l:0},{r:0}]>{right:0}");
            if (summary) c.HideSummary(100); else c.HideTutorial(100);
        }
        return bad;
    }

    [Test]
    [GameData]
    public void EveryGuideTextFitsTheTutorialLineAt1280And1920() => FitsEverywhere(summary: false);

    [Test]
    [GameData]
    public void EveryGuideTextFitsTheSummaryPanelAt1280And1920() => FitsEverywhere(summary: true);

    static void FitsEverywhere(bool summary)
    {
        var report = new List<string>();
        foreach (var (w, hgt) in Stages)
        {
            var bad = Overflows(summary, w, hgt, out int shown);
            var used = Shown(summary);
            var badUsed = bad.Where(b => used.Contains(uint.Parse(b[..b.IndexOf(':')]))).ToList();
            TestContext.WriteLine($"{(DataSets.Dir().Contains("GMS2") ? "GMS2" : "KMS")} {(summary ? "summary" : "tutorial")} stage {w}x{hgt}: {shown} texts, {bad.Count} wider than the line; "
                + $"of the {used.Count} the guide events show there, {badUsed.Count}: {string.Join(" ", badUsed)}");
            Assert.That(shown, Is.GreaterThan(100), "the guide table's texts");
            report.AddRange(bad.Select(b => $"{w}:{b}"));
        }
        Assert.That(report, Is.Empty, "every text fits the stage (and stays left of the skip button)");
    }

    static uint TombstoneId() => Data().Strings.Ids.FirstOrDefault(i => Data().Strings.Text(i).Contains("stuck under a tombstone"));

    /// <summary>The tutorial line is on the stage, left of the skip button and centred (the client's alignment counts the
    /// icon's 148 px without the 12 px gap to the text).</summary>
    static void AssertFits(UiHost h, object pane, double w, string when)
    {
        var stage = h.Get(pane, "stage");
        var (l, r) = Bounds(h, h.Get(h.Get(pane, "m_text"), "container"), stage);
        var (sl, _) = Bounds(h, h.Get(h.Get(pane, "m_text"), "skipIcon"), stage);
        Assert.That(l, Is.GreaterThanOrEqualTo(0), when + ": left edge on screen");
        Assert.That(r, Is.LessThanOrEqualTo(sl), when + ": right edge left of the skip button");
        Assert.That(Math.Abs((l + r) * 0.5 - w * 0.5), Is.LessThan(8), when + ": centered on the stage");
    }

    [Test]
    [GameData]
    public void TheFittedLineFollowsAResizeALaterStepAndAHide()
    {
        uint id = TombstoneId();
        if (id == 0) Assert.Ignore("this data set has no tombstone tutorial line");
        uint shortId = Data().Strings.Ids.First(i => Data().Strings.Text(i).Length is > 5 and < 30 && !Data().Strings.Text(i).Contains("[["));
        var (c, h, p) = Open(1837, 1034);
        var pane = h.Child("guideTutorial");
        var container = h.Get(h.Get(pane, "m_text"), "container");
        c.ShowTutorial(100, (int)id, true);
        for (int i = 0; i < 30; i++) p.Tick();
        AssertFits(h, pane, 1837, "shown at 1837");
        // a resize lays the line out again (Layout: the movie's alignment after FitLine), both ways
        foreach (var (w, hgt) in new[] { Stages[1], Stages[0] })
        {
            p.StageW = w; p.StageH = hgt;
            c.Layout(w, hgt);
            for (int i = 0; i < 3; i++) p.Tick();
            AssertFits(h, pane, w, $"resized to {w}");
        }
        // a later step (alignment + gotoAndPlayText): a short line after the long one is not scaled, the long one again is
        c.ShowTutorial(100, (int)shortId, false);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(Rt.ToNumber(h.Get(container, "scaleX")), Is.EqualTo(1), "a short later step is not scaled");
        c.ShowTutorial(100, (int)id, false);
        for (int i = 0; i < 3; i++) p.Tick();
        AssertFits(h, pane, 1837, "a long later step");
        // a field leave hides the panes; a resize while hidden lays them out unscaled, with no offset of the old line
        c.Hide();
        c.Layout(1837, 1034);
        Assert.That(Rt.ToNumber(h.Get(container, "scaleX")), Is.EqualTo(1), "hidden: not scaled");
        Assert.That(Rt.ToNumber(h.Get(pane, "m_offsetX")), Is.EqualTo(0), "hidden: no offset of the old line");
    }

    [Test]
    [GameData]
    public void TheTombstoneLineShrinksToFitAndStaysCentered()
    {
        // the reported line (text 4040, guide event 4040 on the first tutorial field): one 46 px line 2157 wide
        uint id = TombstoneId();
        if (id == 0) Assert.Ignore("this data set has no tombstone tutorial line");
        var (c, h, p) = Open(1837, 1034);
        var pane = h.Child("guideTutorial");
        var stage = h.Get(pane, "stage");
        c.ShowTutorial(100, (int)id, true);
        for (int i = 0; i < 30; i++) p.Tick();
        var container = h.Get(h.Get(pane, "m_text"), "container");
        var (l, r) = Bounds(h, container, stage);
        var (sl, _) = Bounds(h, h.Get(h.Get(pane, "m_text"), "skipIcon"), stage);
        Assert.That(l, Is.GreaterThanOrEqualTo(0), "left edge on screen");
        Assert.That(r, Is.LessThanOrEqualTo(sl), "right edge left of the skip button");
        // centred as the client centres a line: its alignment counts the icon's 148 px without the 12 px gap to the text
        Assert.That(Math.Abs((l + r) * 0.5 - 1837 * 0.5), Is.LessThan(8), "centered on the stage");
        // a short line keeps the client's size
        uint shortId = Data().Strings.Ids.First(i => Data().Strings.Text(i).Length is > 5 and < 30 && !Data().Strings.Text(i).Contains("[["));
        c.ShowTutorial(100, (int)shortId, false);
        Assert.That(Rt.ToNumber(h.Get(container, "scaleX")), Is.EqualTo(1), "a line that fits is not scaled");
    }
}
