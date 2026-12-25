using Ms2.Ui.Pad;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The shop window's places for the pad: every one is a place its own mouse finds.</summary>
public partial class ShopWindowTests
{
    [TestCaseSource(nameof(Forms))]
    public void EveryPadPlaceIsThePartTheMouseFindsThere(ShopForm form)
    {
        var s = new Shop(form: form);
        var parts = new PadParts();
        s.W.PadPlaces(parts);
        Assert.That(parts.Count, Is.GreaterThan(ShopLayout.Cells));
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var hit = s.W.HitTest(p.MiddleX, p.MiddleY);
            // the middle of a product may be its buy button: the same product; the mouse counts the products from the first shown
            if ((ShopPart)p.Kind == ShopPart.Cell) Assert.That((hit.Part is ShopPart.Cell or ShopPart.Buy, hit.Index), Is.EqualTo((true, p.Index)), p.ToString());
            else if ((ShopPart)p.Kind == ShopPart.WornDelete) Assert.That((hit.Part is ShopPart.Worn or ShopPart.WornDelete, hit.Index), Is.EqualTo((true, p.Index)), p.ToString());
            else Assert.That((hit.Part, hit.Index), Is.EqualTo(((ShopPart)p.Kind, p.Index)), p.ToString());
        }
    }

    [Test]
    public void TheShouldersAndTriggersStepTheTabsAndCategoriesRound()
    {
        var s = new Shop();
        Assert.That((s.W.StepTab(-1), s.W.SelectedTab), Is.EqualTo((true, 2)));
        s.W.StepTab(1);
        Assert.That(s.W.SelectedTab, Is.Zero);
        int line = s.W.SelectedLine;
        Assert.That((s.W.StepLine(1), s.W.SelectedLine), Is.EqualTo((true, line + 1)));
        s.W.StepLine(-1);
        Assert.That(s.W.SelectedLine, Is.EqualTo(line));
    }

    [Test]
    public void ThePadScrollsTheProductsByRowsUntilTheEnd()
    {
        var s = new Shop(40);
        int steps = 0;
        while (s.W.ScrollBy(1)) steps++;
        Assert.That(steps, Is.GreaterThan(3));
        Assert.That(s.W.FirstCell, Is.GreaterThan(0));
        var parts = new PadParts();
        s.W.PadPlaces(parts);
        Assert.That(parts.Find((int)ShopPart.Cell, 39), Is.GreaterThanOrEqualTo(0), "the last product is a place");
    }
}
