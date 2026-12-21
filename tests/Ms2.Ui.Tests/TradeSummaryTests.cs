using NUnit.Framework;
using static Ms2.Ui.TradeSummary;

namespace Ms2.Ui.Tests;

/// <summary>The trade summary box text (TradeSummary, this port's own feature): both sides' items with counts, enchant and
/// limit break levels, the mesos and the fee, the empty side and the change since the first lock.</summary>
public class TradeSummaryTests
{
    static string Name(Entry e) => e.ItemId switch { 1 => "Sword", 2 => "Potion", 3 => "Cape <A>", _ => "" };

    static Offer O(long meso, params Entry[] items) => new(items, meso);

    static readonly Entry Sword = new(1, 1, 12, 2, 4, 501);
    static readonly Entry Potions = new(2, 30, 0, 0, 1, 502);
    static readonly Entry Cape = new(3, 1, 5, 0, 3, 503);

    static string[] Lines(string text) => text.Split("<br>");

    [Test]
    public void BothSidesListTheirItemsAndMesos()
    {
        var text = Text(O(1_500_000, Sword, Potions), O(250_000, Cape), O(250_000, Cape), 12_500, Name);
        var lines = Lines(text);
        int give = Array.FindIndex(lines, l => l.Contains(GiveHeader)), get = Array.FindIndex(lines, l => l.Contains(GetHeader));
        Assert.That(give, Is.GreaterThan(-1).And.LessThan(get), "the give block comes before the get block");
        Assert.That(lines[(give + 1)..get].Where(l => l.Length > 0),
            Is.EqualTo(new[] { "Sword x1 +12, limit break 2", "Potion x30", "1,500,000 mesos" }));
        Assert.That(lines[(get + 1)..], Is.EqualTo(new[] { "Cape &lt;A&gt; x1 +5", "250,000 mesos (fee 12,500)" }),
            "the name escaped for the html box, the fee the window shows; no warning for an unchanged offer");
        Assert.That(text, Does.Not.Contain(ChangedWarning).And.Not.Contain(GetNothingWarning));
    }

    [Test]
    public void ALimitBreakWithoutEnchantAndAnUnknownNameStillRead()
    {
        Assert.That(ItemLine(new Entry(9, 2, 0, 3, 1, 1), Name, null), Is.EqualTo("Item 9 x2 limit break 3"));
        Assert.That(ItemLine(Sword, Name, r => 0xff_e5_a3_00u), Does.StartWith("<font color='#e5a300'>Sword</font> x1"),
            "the rarity colour of the client's item text");
    }

    [Test]
    public void AnEmptySideReadsNothingAndGettingNothingWarns()
    {
        var text = Text(O(0, Sword), Offer.Empty, Offer.Empty, 0, Name);
        var lines = Lines(text);
        int get = Array.FindIndex(lines, l => l.Contains(GetHeader));
        Assert.That(lines[get + 1], Is.EqualTo(NothingLine));
        Assert.That(text, Does.Contain(GetNothingWarning));
        Assert.That(text, Does.Not.Contain(ChangedWarning));

        var gift = Text(Offer.Empty, O(10_000), null, 0, Name);
        Assert.That(Lines(gift)[Array.FindIndex(Lines(gift), l => l.Contains(GiveHeader)) + 1], Is.EqualTo(NothingLine));
        Assert.That(gift, Does.Not.Contain(GetNothingWarning), "giving nothing is no warning: a gift to the player");
    }

    [Test]
    public void AChangedOfferSinceTheFirstLockWarnsAndMarksTheDifference()
    {
        var atLock = O(250_000, Cape, Potions);
        var swapped = O(200_000, Potions with { Count = 3 }, Cape);
        var text = Text(O(0, Sword), swapped, atLock, 0, Name);
        Assert.That(text, Does.Contain(ChangedWarning));
        Assert.That(text, Does.Contain("Potion x3 <font color='#ff6464'>(new)</font>"));
        Assert.That(text, Does.Contain("Cape &lt;A&gt; x1 +5<br>"), "the cape is still offered: not tagged");
        Assert.That(text, Does.Contain(RemovedHeader + "</font><br><font color='#ff6464'>Potion x30</font>"));
        Assert.That(text, Does.Contain("200,000 mesos <font color='#ff6464'>(was 250,000)</font>"));
    }

    [Test]
    public void TheSameOfferInOtherSlotsIsNoChange()
    {
        Assert.That(Changed(O(5, Cape, Potions), O(5, Potions, Cape)), Is.False);
        Assert.That(Changed(O(5, Cape), O(6, Cape)), Is.True, "other mesos");
        Assert.That(Changed(O(5, Cape), O(5, Cape with { Enchant = 4 })), Is.True, "another enchant level");
        Assert.That(Changed(O(5, Cape), O(5, Cape, Cape)), Is.True, "one more of the same");
        Assert.That(Changed(null, O(5, Cape)), Is.False, "never locked: nothing to compare");
    }

    [Test]
    public void MesosTakenBackToZeroStillShowWhatWasOffered()
    {
        var text = Text(O(0, Sword), Offer.Empty, O(250_000), 0, Name);
        Assert.That(text, Does.Contain("0 mesos <font color='#ff6464'>(was 250,000)</font>"));
        Assert.That(text, Does.Contain(ChangedWarning).And.Contain(GetNothingWarning));
    }
}
