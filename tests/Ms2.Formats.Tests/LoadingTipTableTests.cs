using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>CLoadingDescriptionTable::LoadXml resolves the tips' object words as it loads them.</summary>
[DataFixture]
public class LoadingTipTableTests
{
    static readonly Regex ObjectWord = new(@"\$(item|map|skill|npc|npcTitle|npcName|npcFunction|achieve|script|pp|pp2)(:[^$]*)?\$");

    [Test]
    [GameData]
    public void TipsKeepNoObjectWords()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        foreach (var lang in new[] { "en", "kr" })
        {
            var text = new GameStrings(packs, lang);
            var raw = new LoadingTipTable(packs, text);
            var resolved = new LoadingTipTable(packs, text, new ReservedWords(text, null));
            var before = raw.Candidates(DateTime.Now).Count(t => ObjectWord.IsMatch(t));
            var left = resolved.Candidates(DateTime.Now).Where(t => ObjectWord.IsMatch(t)).ToList();
            TestContext.Out.WriteLine($"{lang}: {raw.Count} tips, {before} with object words before, {left.Count} after");
            Assert.That(resolved.Count, Is.EqualTo(raw.Count));
            Assert.That(left, Is.Empty);
        }
    }

    /// <summary>The tip periods are held against the time the caller gives (the PC's clock in the server's zone), not the PC's
    /// own zone: a one-day tip shows on its day only.</summary>
    [Test]
    public void PeriodTipsUseTheGivenTime()
    {
        var t = new LoadingTipTable(new[] { ("2026-12-8-0-0-0", "2026-12-8-23-59-59", "event") });
        Assert.That(t.Pick(new Random(1), new DateTime(2026, 12, 8, 5, 4, 5)), Is.EqualTo("event"));
        Assert.That(t.Pick(new Random(1), new DateTime(2026, 12, 7, 14, 4, 5)), Is.EqualTo(""));
    }
}
