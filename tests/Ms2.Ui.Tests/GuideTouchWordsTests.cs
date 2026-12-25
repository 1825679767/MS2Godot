using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guide movie after a finger: its sentences and key caps name the touch buttons (<see cref="TouchWords.GuideShown"/>).</summary>
[DataFixture]
[NonParallelizable]
public class GuideTouchWordsTests
{
    sealed class Box
    {
        public MovieSource Src;
        public GameTables Tables;
        public KeyTable Keys;
        public GuideStrings Strings;
    }

    static readonly PerDataSet<Box> boxBySet = new();

    static Box Data()
    {
        if (boxBySet.Value != null) return boxBySet.Value;
        var packs = TestData.Packs(DataSets.Dir());
        return boxBySet.Value = new Box
        {
            Src = TestData.Movies(packs), Tables = GameTables.Shared(packs, "en"), Keys = new KeyTable(packs, "en"),
            Strings = GuideStrings.Shared(packs, "en"),
        };
    }

    [TearDown]
    public void Off() => TouchWords.On = false;

    static (GuideEventController c, UiHost h, Player p) Open(Box d)
    {
        var c = new GuideEventController { Strings = d.Strings };
        var (rt, p) = d.Src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(d.Tables) { Keys = d.Keys });
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, h, p);
    }

    static List<object> Caps(UiHost h, object pane)
    {
        var line = h.Get(h.Get(h.Get(pane, "m_text"), "container"), "instance");
        int n = (int)Rt.ToNumber(h.Get(line, "numChildren"));
        return Enumerable.Range(0, n).Select(i => h.Invoke(line, "getChildAt", i)).Where(o => (o as AsObject)?.Class?.LocalName == "guide_key").ToList();
    }

    static string Name(UiHost h, object cap) =>
        Rt.ToBoolean(h.Get(h.Get(cap, "arrow"), "visible")) ? "arrow" : Rt.ToString(h.Get(h.Get(cap, "textField"), "text"));

    static readonly Regex Tag = new(@"\[\[(key\w+):([^\]]*)\]\]");
    static readonly string[] Buttons = { "jump", "totalAction", "get", "attack", "dialogInventory", "dialogMyInfo" };

    /// <summary>Every guide text with a key, on the tutorial line and in the summary: a changed one draws only the names of the
    /// actions, arrows and the window's X, each name inside its cap; one that is not changed asks for a key no finger has.</summary>
    [Test]
    [GameData]
    public void EveryGuideTextDrawsButtonsForAFinger()
    {
        var d = Data();
        var (c, h, p) = Open(d);
        var names = Buttons.Select(b => d.Keys.ActionName(GuideNames.ActionId(b))).ToHashSet();
        Assert.That(names, Has.None.Empty, "each button's action has a name");
        var bad = new List<string>();
        int swapped = 0, stays = 0;
        TouchWords.On = true;
        foreach (uint id in d.Strings.Ids)
        {
            var own = d.Strings.Text(id);
            if (!Tag.IsMatch(own) || Tag.Replace(own, "").Trim().Length == 0) continue;      // a row of nothing but a key is a test row of the client's
            var shown = c.GetGuideText(id);
            if (Tag.Matches(shown).Any(m => m.Groups[1].Value is "keyAction" or "keyActionSub"))
            {
                stays++;
                if (Tag.Matches(shown).Count != Tag.Matches(own).Count) bad.Add($"{id} half changed: {shown}");
                if (!Regex.IsMatch(own, "actionSlot|gamePad|stick", RegexOptions.IgnoreCase)) TestContext.Out.WriteLine($"stays {id}: {own}");
                continue;
            }
            swapped++;
            foreach (var pane in new[] { "guideTutorial", "guideSummary" })
            {
                bool summary = pane == "guideSummary";
                if (summary) c.ShowSummary(300, (int)id); else c.ShowTutorial(300, (int)id, true);
                foreach (var cap in Caps(h, h.Child(pane)))
                {
                    var name = Name(h, cap);
                    if (name is not ("arrow" or "X") && !names.Contains(name)) bad.Add($"{id} {pane} has a cap '{name}': {shown}");
                    if (name == "arrow") continue;
                    var field = h.Get(cap, "textField");
                    double words = Rt.ToNumber(h.Get(field, "textWidth")), room = Rt.ToNumber(h.Get(cap, "width"));
                    if (words > room) bad.Add($"{id} {pane}: '{name}' is {words:0} wide in a cap of {room:0}");
                }
                if (summary) c.HideSummary(300); else c.HideTutorial(300);
            }
        }
        TestContext.Out.WriteLine($"{swapped} texts with a finger's caps, {stays} stay");
        Assert.That(bad, Is.Empty);
        Assert.That(swapped, Is.GreaterThan(40));
    }

    static string Tip(Box d, uint id)
    {
        var (c, h, p) = Open(d);
        c.QueueOrShowTextTip(1, (int)id);
        for (int i = 0; i < 60; i++) p.Tick();
        return Rt.ToString(h.Get(h.FindNamed("textField", h.Get(h.Entity, "guideTextTip") as AsDisplayObject), "text"));
    }

    /// <summary>The first tutorial's tip: its window closes with the X for a finger.</summary>
    [Test]
    [GameData]
    public void TheTipOfTheFirstTutorial()
    {
        var d = Data();
        if (d.Strings.Text(2900).Length == 0) Assert.Ignore("no text 2900");
        Assert.That(Tip(d, 2900), Does.Not.Contain("[X]").And.Not.Contain("[["));
        TouchWords.On = true;
        Assert.That(Tip(d, 2900), Does.Contain("[X]").And.Not.Contain("[["));
    }

    /// <summary>A tip has no caps: a key's tag is its name in brackets, never the tag itself.</summary>
    [Test]
    [GameData]
    public void ATipNamesTheKeyOfATag()
    {
        var d = Data();
        uint id = d.Strings.Ids.First(i => d.Strings.Text(i).Contains("[[keyAction:totalAction]]"));
        Assert.That(Tip(d, id), Does.Contain("[" + d.Keys.GetKeyName(d.Keys.FindKeyByActionAndPriority(GuideNames.ActionId("totalAction"), 0)) + "]").And.Not.Contain("[["));
        TouchWords.On = true;
        Assert.That(Tip(d, id), Does.Contain("[" + d.Keys.ActionName(GuideNames.ActionId("totalAction")) + "]").And.Not.Contain("[["));
    }
}
