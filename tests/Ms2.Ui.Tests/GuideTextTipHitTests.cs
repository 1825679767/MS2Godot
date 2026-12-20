using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The guide text tip (uiguideevent's GuideTextTip, load layer 0x23 over the dialogs' 0x19) takes the mouse over its whole
/// text field, including the strip where the field reaches below the drawn panel. The client's dialogs are clips of one
/// AS3 movie, whose mouse entity is MovieImpl::GetTopMostEntity with testAll = avm2 (MovieImpl::ProcessMouse,
/// sfr_gfx_01i.cpp:3621). With testAll a text field under the point is the hit itself, selectable or not
/// (TextField::GetTopMostMouseEntity @0x1425b9430, sfr_gfx_03e.cpp:1312), so a dialog control under that strip (the
/// dungeon directory's daily clear "i") gets no hover while the tip is up, in the client as here. GuideTextTip sets no
/// hit-test disable (the arrows, tutorial, key icons and tooltip of the movie do), and init grows the field and onGuideTextTip
/// the panel by the same m_expandHeight, so the strip is the movie's own layout. Needs MS2_DATA; both data sets run it.
/// </summary>
[DataFixture]
public class GuideTextTipHitTests
{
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
        return box = new PackSetBox
        {
            Packs = packs, Src = TestData.Movies(packs), Tables = GameTables.Shared(packs, "en"), Keys = new KeyTable(packs, "en"),
            Strings = GuideStrings.Shared(packs, "en"),
        };
    }

    static (double L, double T, double R, double B) Bounds(UiHost h, object o, object stage)
    {
        var r = h.Invoke(o, "getBounds", stage);
        double x = Rt.ToNumber(h.Get(r, "x")), y = Rt.ToNumber(h.Get(r, "y"));
        return (x, y, x + Rt.ToNumber(h.Get(r, "width")), y + Rt.ToNumber(h.Get(r, "height")));
    }

    [Test]
    [GameData]
    public void TheTipsTextFieldTakesTheMouseBelowItsPanel()
    {
        var d = Data();
        var c = new GuideEventController { Strings = d.Strings };
        var (rt, p) = d.Src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1837; p.StageH = 1034;
        var h = new UiHost(p, c, new UiModel(d.Tables) { Keys = d.Keys });
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();

        // event 10300's tip, the one the dungeon directory raises (guide_Common.xml)
        c.QueueOrShowTextTip(1, 10300);
        Assert.That(c.IsTextTipShowing, Is.True);
        var holder = h.Get(h.Entity, "guideTextTip") as AsDisplayObject;
        Assert.That(holder, Is.Not.Null, "the shown tip");
        var field = h.FindNamed("textField", holder) as AsTextField;
        Assert.That(field, Is.Not.Null, "the tip's textField");
        // the GuideTextTip (guide_textTip) is the field's first ancestor with the panel
        object tip = field;
        while (tip != null && h.Get(tip, "m_bg") is not AsDisplayObject) tip = h.Get(tip, "parent");
        Assert.That(tip, Is.Not.Null, "the GuideTextTip over the field");
        var bg = h.Get(tip, "m_bg") as AsDisplayObject;
        Assert.That(bg, Is.Not.Null, "the tip's m_bg");
        // m_expandHeight is a private slot of GuideTextTip (the dump prints it public): read the slot itself
        var slot = ((AsObject)tip).Traits.FindAny("m_expandHeight");
        Assert.That(slot, Is.Not.Null, "GuideTextTip.m_expandHeight");
        int expand = (int)Rt.ToNumber(((AsObject)tip).Slots[slot.Slot]);
        Assert.That(expand, Is.GreaterThan(0), "init's m_expandHeight");

        // to frame 42 (the tip's stop) with the panel's 300 ms tween done
        double bgBefore = 0;
        for (int i = 0; i < 120; i++) { p.Tick(); if (i == 0) bgBefore = Rt.ToNumber(h.Get(bg, "height")); }
        var stage = h.Get(tip, "stage");
        var f = Bounds(h, field, stage);
        var b = Bounds(h, bg, stage);
        TestContext.Progress.WriteLine($"tip 10300: field {f}, panel {b}, expand {expand}, panel h {bgBefore} -> {Rt.ToNumber(h.Get(bg, "height"))}, selectable {field.selectable}");

        // the field reaches below the drawn panel: the strip the coordinator's hover sat in
        Assert.That(f.B, Is.GreaterThan(b.B + 4), "the text field ends below the panel");
        double x = (Math.Max(f.L, b.L) + Math.Min(f.R, b.R)) / 2, y = (b.B + f.B) / 2;

        // client rule (AS3 movie, testAll): the text field is the mouse entity there, selectable or not
        Assert.That(p.GetTopMostEntity(x, y, true, null), Is.SameAs(field), "testAll: the field below the panel is the mouse entity");
        // without testAll (an AS2 movie) a non-selectable field with no button parent would pass the mouse on
        if (!field.selectable)
            Assert.That(p.GetTopMostEntity(x, y, false, null), Is.Null, "no testAll: the field passes the mouse on");
        // the views' occlusion test (MovieImpl::HitTest, HitTest_ShapesNoInvisible) gives the same answer as the client's walk
        Assert.That(p.HitTestShapes(x, y), Is.True, "the view covers the dialogs below at the strip, as the client's walk does");

        // and below the field nothing of the tip takes the mouse
        double below = f.B + 4;
        Assert.That(p.GetTopMostEntity(x, below, true, null), Is.Null, "below the field the tip takes no mouse");
        Assert.That(p.HitTestShapes(x, below), Is.False, "below the field the view covers nothing");
    }
}
