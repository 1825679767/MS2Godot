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
        Assert.That(text, Does.Contain("<font color='#ff6464'>" + RemovedHeader + " Potion x30</font>"), "the removed items on one line");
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

    static Entry Item(int id, long uid) => new(id, 1, 0, 0, 1, uid);

    [Test]
    public void IdenticalItemsStackIntoOneRow()
    {
        var text = Text(O(0, Potions, Potions with { Uid = 600 }, Sword), Offer.Empty, null, 0, Name);
        Assert.That(text, Does.Contain("Potion x60<br>Sword x1 +12, limit break 2"), "two potion stacks read as one row");
        Assert.That(Lines(text).Count(l => l.Contains("Potion")), Is.EqualTo(1));
    }

    [Test]
    public void ShortNamesAllShowAndLongOnesEndInAMoreRowWithinTheLineBudget()
    {
        static string N(Entry e) => "Thing " + e.ItemId;
        var five = O(0, Enumerable.Range(10, 5).Select(i => Item(i, i)).ToArray());
        var lines = Lines(Text(five, five, null, 0, N));
        Assert.That(lines.Count(l => l.StartsWith("Thing", StringComparison.Ordinal)), Is.EqualTo(10), "short rows all fit");
        Assert.That(lines, Has.None.Contains(" more"));

        // the item table's longest name (70 characters): 3 counted lines a row
        const string longest = "Premium Stabilization Rune (LV52/Dual-Wield, Top, Bottom) Exchange Box";
        static Entry Big(int id) => new(id, 1, 15, 5, 5, id);
        var give = O(999_999_999, Enumerable.Range(10, 5).Select(Big).ToArray());
        var atLock = O(888_888_888, Enumerable.Range(20, 5).Select(Big).ToArray());
        var get = O(1, Enumerable.Range(30, 5).Select(Big).ToArray());
        var text = Text(give, get, atLock, 99_999_999, _ => longest, feeNote: "(Premium Discount)");
        lines = Lines(text);
        Assert.That(lines.Sum(TradeSummary.Lines), Is.LessThanOrEqualTo(MaxLines), "the whole text within the budget");
        int t = Array.FindIndex(lines, l => l.Contains(GetHeader));
        Assert.That(lines[t - 1], Is.EqualTo("999,999,999 mesos"));
        Assert.That(lines[t - 2], Does.Match(@"^and \d more$"), "the give side's rows end in its more row");
        Assert.That(lines.Single(l => l.StartsWith("and ", StringComparison.Ordinal) && l.Contains("(new)")), Does.Match(@"^and \d more <font"),
            "the get side's hidden rows are new: its more row says so");
        string removedLine = lines.Single(l => l.Contains(RemovedHeader));
        Assert.That(TradeSummary.Lines(removedLine), Is.LessThanOrEqualTo(RemovedLines));
        Assert.That(removedLine, Does.Contain(RemovedHeader + " " + longest + " x1 +15, limit break 5 " + More(4)));
    }

    [Test]
    public void ARemovedLineWithNoRoomForANameCountsTheItems()
    {
        string huge = new string('w', 60) + " " + new string('w', 80);    // one name past the line's budget
        var atLock = O(0, Enumerable.Range(20, 3).Select(i => Item(i, i)).ToArray());
        var text = Text(Offer.Empty, O(5), atLock, 0, _ => huge);
        Assert.That(text, Does.Contain(RemovedHeader + " 3 items</font>"));
    }

    [Test]
    public void TheLineCountLeavesTagsOutAndCountsAnEntityOnce()
    {
        Assert.That(TradeSummary.Lines(null), Is.EqualTo(0));
        Assert.That(TradeSummary.Lines(""), Is.EqualTo(1));
        Assert.That(TradeSummary.Lines("<font color='#ff6464'>" + new string('a', CharsPerLine) + "</font>"), Is.EqualTo(1));
        Assert.That(TradeSummary.Lines(new string('a', CharsPerLine - 1) + "&amp;"), Is.EqualTo(1));
        Assert.That(TradeSummary.Lines(new string('a', CharsPerLine + 1)), Is.EqualTo(2));
    }

    [Test]
    public void TheFeeNoteFollowsTheFee()
    {
        Assert.That(Text(Offer.Empty, O(50_000), null, 2_500, Name, feeNote: "(Premium Discount)"),
            Does.Contain("50,000 mesos (fee 2,500) (Premium Discount)"));
        Assert.That(Text(Offer.Empty, O(50_000), null, 0, Name, feeNote: "(Premium Discount)"),
            Does.Contain("50,000 mesos<br>").Or.EndsWith("50,000 mesos"), "no fee, no note");
    }
}
