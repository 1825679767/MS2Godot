using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The options window used with the pad alone.</summary>
public partial class OptionWindowTests
{
    static (Both B, OptionWindow W, PadFocus F) PadOn(bool features = false)
    {
        var b = Open(features: features);
        return (b, b.W, PadWalk.On(b.N));
    }

    static OptionHit Hit(PadPart p) => new((OptionSpot)p.Kind, p.Index);

    static void To(PadFocus f, OptionSpot part, int index)
    {
        PadWalk.Rest(f);
        Assert.That(f.StandOn((int)part, index), Is.True, $"{part} {index}");
        PadWalk.Rest(f);
    }

    static int RowOf(OptionWindow w, Func<OptionControl, bool> which) => Enumerable.Range(0, w.Rows.Count).FirstOrDefault(i => w.Rows[i].Takes && which(w.Rows[i]), -1);

    /// <summary>Opens each page in turn that has a row like this, until one does.</summary>
    static int Find(Both b, PadFocus f, Func<OptionControl, bool> which)
    {
        foreach (int tab in b.P.Tabs.Keys.OrderBy(t => t))
        {
            b.Show(tab);
            if (b.W.OnKeys || RowOf(b.W, which) is not (>= 0 and var row)) continue;
            PadWalk.Rest(f);
            return row;
        }
        Assert.Fail("no page has such a row");
        return -1;
    }

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfEveryPage()
    {
        var (b, w, f) = PadOn(true);
        var bad = new List<string>();
        foreach (int tab in b.P.Tabs.Keys.OrderBy(t => t))
        {
            b.Show(tab);
            PadWalk.Rest(f);
            string page = b.Form.Read(w.Page.Label);
            foreach (var p in PadWalk.Places(b.N))
            {
                if (!p.Out && w.HitTest(p.MiddleX, p.MiddleY) != Hit(p)) bad.Add($"{page}: {Hit(p)} is {w.HitTest(p.MiddleX, p.MiddleY)} for the mouse");
                // a row that is gone to stands in the view
                if (Hit(p).Part != OptionSpot.Row) continue;
                f.StandOn(p.Kind, p.Index);
                if (f.At.Out || w.HitTest(f.At.MiddleX, f.At.MiddleY) != Hit(p)) bad.Add($"{page}: row {p.Index} is not in the view at {f.At.Y} to {f.At.Y + f.At.Height}, the mouse finds {w.HitTest(f.At.MiddleX, f.At.MiddleY)} there, page {w.Page.Height} at {w.Scroll.First} of {w.Scroll.Last}");
            }
            PadWalk.ReachesAll(f);
            w.TakeDirty();
            PadWalk.CostsNothing(f);
            // the right stick goes to both ends of the page
            foreach (int way in new[] { 1, -1 })
            {
                if (!w.OnKeys && RowOf(w, _ => true) is >= 0 and var row) f.StandOn((int)OptionSpot.Row, row);
                for (int i = 0; i < 400; i++) f.Roll(way);
                if (w.Scroll.First != (way > 0 ? w.Scroll.Last : 0)) bad.Add($"{page}: the stick stops at {w.Scroll.First} of {w.Scroll.Last}");
            }
        }
        Assert.That(bad, Is.Empty);
    }

    [Test, GameData]
    public void TheShoulderButtonsChangeTheBarAndTheTriggersThePage()
    {
        var (b, w, f) = PadOn(true);
        var first = b.Form.CurrentGroup;
        var groups = new HashSet<OptionGroup>();
        for (int i = 0; i < b.Form.Groups.Count; i++) { groups.Add(b.Form.CurrentGroup); f.Act(PadAct.TabAfter); }
        Assert.That(groups, Is.EquivalentTo(b.Form.Groups.Where(g => g.Enabled)));
        b.Form.Open(first);
        f.Act(PadAct.TabAfter);
        f.Act(PadAct.TabBefore);
        Assert.That(b.Form.CurrentGroup, Is.SameAs(first));
        var sheets = new HashSet<OptionSheet>();
        for (int i = 0; i < first.Sheets.Count; i++)
        {
            sheets.Add(w.Page);
            Assert.That(Hit(f.At), Is.EqualTo(w.PadFirst), "the focus begins on the page's rows");
            f.Act(PadAct.CategoryAfter);
        }
        Assert.That(sheets, Is.EquivalentTo(first.Sheets.Where(s => s.Listed)));
    }

    [Test, GameData]
    public void TheDirectionsMoveASlider()
    {
        var (b, w, f) = PadOn();
        int row = Find(b, f, c => c.Kind == OptionKind.Slider && c.Value > c.Min);
        To(f, OptionSpot.Row, row);
        var c = w.Rows[row];
        float was = c.Value;
        Assert.That(((IPadWindow)b.N).WordFor(f.At), Is.Null);
        f.Move(-1, 0);
        Assert.That((c.Value, Hit(f.At).Index, b.Form.ApplyEnabled), Is.EqualTo((was - c.Step, row, true)));
        for (int i = 0; i < 300 && c.Value > c.Min; i++) f.Move(-1, 0);
        f.Move(-1, 0);
        Assert.That((c.Value, Hit(f.At).Index), Is.EqualTo((c.Min, row)), "at its end the focus stays");
        // its list takes it back after a question
        f.Act(PadAct.Menu);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, c.Value), Is.EqualTo((false, c.Min)), "it begins on no");
        f.Act(PadAct.Menu);
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(c.Value, Is.Not.EqualTo(c.Min));
    }

    [Test, GameData]
    public void AListIsOpenedChosenFromAndLeft()
    {
        var (b, w, f) = PadOn();
        int row = Find(b, f, c => c.Kind == OptionKind.Drop && c.Items.Count > 1);
        var c = w.Rows[row];
        To(f, OptionSpot.Row, row);
        int was = c.Index;
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        Assert.That((w.MenuOwner, Hit(f.At)), Is.EqualTo((c, new OptionHit(OptionSpot.MenuRow, was))));
        PadWalk.ReachesAll(f);
        Assert.That(f.Act(PadAct.TabAfter), Is.False, "the bar waits while a list is open");
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        PadWalk.Rest(f);
        Assert.That((w.MenuOpen, Hit(f.At), c.Index), Is.EqualTo((false, new OptionHit(OptionSpot.Row, row), was)));
        Assert.That(f.Act(PadAct.Cancel), Is.False, "then the window itself closes");
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        f.Move(0, was == 0 ? 1 : -1);
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        Assert.That((w.MenuOpen, Hit(f.At), c.Index), Is.EqualTo((false, new OptionHit(OptionSpot.Row, row), was == 0 ? 1 : was - 1)));
    }

    [Test, GameData]
    public void TheSearchIsTypedAndItsMatchGoneTo()
    {
        var (b, w, f) = PadOn();
        To(f, OptionSpot.Hits, 0);
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        Assert.That((f.At.Index, ((IPadWindow)b.N).WordFor(f.At)), Is.EqualTo((0, (string)null)), "nothing is searched: only the number of matches");
        f.Act(PadAct.Cancel);
        PadWalk.Rest(f);
        Assert.That(Hit(f.At).Part, Is.EqualTo(OptionSpot.Hits));
        To(f, OptionSpot.Search, 0);
        f.Act(PadAct.Confirm);
        Assert.That(w.SearchField.Focused, Is.True);
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        Assert.That(w.SearchField.Focused, Is.False);
        // a row far down on another page, by its own text
        b.Show(b.P.Tabs.Keys.Max());
        int row = Enumerable.Range(0, w.Rows.Count).Last(i => w.Rows[i] is { Kind: OptionKind.Check, Takes: true, Own: true, Label.Length: > 0 });
        string text = b.Form.Read(w.Rows[row].Label);
        b.Show(b.P.Tabs.Keys.Min());
        b.Form.Search(text);
        Assert.That(b.Form.Hits, Is.Not.Empty);
        To(f, OptionSpot.Hits, 0);
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        Assert.That(Hit(f.At), Is.EqualTo(new OptionHit(OptionSpot.MenuRow, 1)), "on the first match");
        f.Act(PadAct.Confirm);
        PadWalk.Rest(f);
        Assert.That((w.MenuOpen, Hit(f.At).Part, w.Rows[f.At.Index]), Is.EqualTo((false, OptionSpot.Row, w.Focused)), "the focus is on the match");
    }

    /// <summary>The focus leaves the search with a syllable still being composed: it is looked for too.</summary>
    [Test, GameData]
    public void WhatIsBeingComposedStaysWhenTheFocusLeaves()
    {
        var (b, w, f) = PadOn();
        var comp = new ImeComposition();
        w.FinishTyping = t => t.Finish(comp);
        To(f, OptionSpot.Search, 0);
        f.Act(PadAct.Confirm);
        w.SearchField.Pens = t => Enumerable.Range(0, t.Length + 1).Select(i => i * 8.0).ToArray();
        comp.Update("so", 2, 0);
        w.SearchField.Update(comp);
        Assert.That((w.SearchField.Composing, b.Form.Query), Is.EqualTo((true, "")));
        To(f, OptionSpot.Defaults, 0);
        Assert.That((w.SearchField.Focused, b.Form.Query), Is.EqualTo((false, "so")));
    }

    [Test, GameData]
    public void AKeyCellWaitsAndIsLeft()
    {
        var (b, w, f) = PadOn();
        b.Show(b.P.Tabs.Keys.First(t => { b.Show(t); return w.OnKeys; }));
        PadWalk.Rest(f);
        int cell = PadWalk.Places(b.N).First(p => Hit(p).Part == OptionSpot.Cell && w.PadResets(Hit(p))).Index;
        To(f, OptionSpot.Cell, cell);
        f.Act(PadAct.Confirm);
        Assert.That(b.Form.Cell, Is.Not.Null);
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        Assert.That(b.Form.Cell, Is.Null);
    }
}
