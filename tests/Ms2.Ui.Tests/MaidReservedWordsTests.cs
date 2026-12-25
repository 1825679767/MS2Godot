using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CReservedWordTable::FUN_1416fb400 (reservedwordtable.cpp:283): a maid npc's reserved words.</summary>
[DataFixture]
public class MaidReservedWordsTests
{
    const long Now = 1_797_120_000;   // 2026-12-13 00:00 UTC
    const long Day = 86400;

    static string Common(int id) => id switch
    {
        0x787 => "the owner", 0x798 => "{0}-{1}-{2} {3}:{4}", 0x799 => "till {0}-{1}-{2}", 0x7a5 => "{0} $singular:day,plural:days$",
        0x7a6 => "{0} mesos", 0x7a7 => "{0} merets", _ => null,
    };

    static MaidReservedWords.Source Source(string desc = null, (int, int)? info = null) =>
        new(Common, id => id == 3 ? desc : null, id => id == 3 ? info : null);

    static MaidRecord Maid(long expire = 0, MaidProfile profile = null) =>
        new(0, 0, 9, 0, 0, 0, 0, 3, 0, 50, 1, 0, expire, Array.Empty<int>(), profile ?? MaidProfile.Empty);

    static string Replace(string text, MaidRecord maid, MaidReservedWords.Source source = null) =>
        MaidReservedWords.Replace(text, maid, "Cleo", source ?? Source(), Now);

    static string Date(long time) { var t = Ms2.Net.MsTime.LocalTm(time); return $"{t.Year}-{t.Month}-{t.Day}"; }

    [Test]
    public void TheOwnerComesFromTheProfileThenTheDescThenTheCommonString()
    {
        const string t = "From $OwnerName$ to $MaidName$.";
        Assert.That(Replace(t, Maid(profile: new MaidProfile(OwnerName: "Mia")), Source("desc")), Is.EqualTo("From Mia to Cleo."));
        Assert.That(Replace(t, Maid(), Source("desc")), Is.EqualTo("From desc to Cleo."));
        Assert.That(Replace(t, Maid()), Is.EqualTo("From the owner to Cleo."));
        Assert.That(Replace(t, null, Source("desc")), Is.EqualTo("From the owner to Cleo."), "no GetMaid record");
    }

    [Test]
    public void ANameAPlayerWroteIsNoMarkup()
    {
        string s = Replace("$OwnerName$", Maid(profile: new MaidProfile(OwnerName: "<b>x</b>")));
        Assert.That(s, Is.EqualTo(PlayerText.Escape("<b>x</b>")).And.Not.Contain("<"));
        Assert.That(MaidReservedWords.Replace("$MaidName$", Maid(), "<i>", Source(), Now), Does.Not.Contain("<"));
    }

    /// <summary>A name with one of the words, or with an entity, in it is shown as it was written.</summary>
    [TestCase("$MaidSalary$", "$MaidSalary$")]
    [TestCase("$MaidName$", "$MaidName$")]
    [TestCase("&lt;b&gt;", "&amp;lt;b&amp;gt;")]
    [TestCase("a & b", "a &amp; b")]
    public void AWordInANameIsLeftAsWritten(string name, string want)
    {
        var maid = Maid(profile: new MaidProfile(OwnerName: name));
        Assert.That(MaidReservedWords.Replace("$OwnerName$, $MaidName$", maid, "Cleo", Source(info: (0, 5)), Now), Is.EqualTo(want + ", Cleo"));
        Assert.That(MaidReservedWords.Replace("$MaidName$, $MaidSalary$", maid, name, Source(info: (0, 5)), Now), Is.EqualTo(want + ", 5 mesos"));
    }

    [Test]
    public void TheMaidsOwnNameComesBeforeTheNpcs()
    {
        Assert.That(MaidReservedWords.NpcName(Maid(profile: new MaidProfile(Name: "Mia")), "Cleo"), Is.EqualTo("Mia"));
        Assert.That(MaidReservedWords.NpcName(Maid(), "Cleo"), Is.EqualTo("Cleo"));
        Assert.That(MaidReservedWords.NpcName(null, null), Is.Empty);
    }

    [Test]
    public void TheSalaryIsTheGroupedAmountInItsMoney()
    {
        Assert.That(Replace("pay $MaidSalary$!", Maid(), Source(info: (0, 1234567))), Is.EqualTo("pay 1,234,567 mesos!"));
        Assert.That(Replace("pay $MaidSalary$!", Maid(), Source(info: (1, 90))), Is.EqualTo("pay 90 merets!"));
        Assert.That(Replace("pay $MaidSalary$!", Maid()), Is.EqualTo("pay !"), "no property row");
        Assert.That(Replace("pay $MaidSalary$!", null, Source(info: (0, 5))), Is.EqualTo("pay !"), "no record");
    }

    [Test]
    public void TheEndDateIsTheExpiryOrEmptyWithoutAMaid()
    {
        long expire = Now + 3 * Day + 8 * 3600 + 30 * 60;
        var t = Ms2.Net.MsTime.LocalTm(expire);
        Assert.That(Replace("until $MaidEndDate$", Maid(expire)), Is.EqualTo($"until {t.Year}-{t.Month}-{t.Day} {t.Hour}:{t.Minute}"));
        Assert.That(Replace("until $MaidEndDate$", null), Is.EqualTo("until "));
        Assert.That(Replace("no words", null), Is.EqualTo("no words"));
    }

    /// <summary>The later of the expiry and the server time, plus the employment days (30).</summary>
    [Test]
    public void TheExtendDateCountsFromTheLaterOfTheExpiryAndNow()
    {
        Assert.That(Replace("$MaidExtendDate$", Maid(Now + 5 * Day)), Is.EqualTo("till " + Date(Now + 35 * Day)));
        Assert.That(Replace("$MaidExtendDate$", Maid(Now - 5 * Day)), Is.EqualTo("till " + Date(Now + 30 * Day)));
        Assert.That(Replace("$MaidExtendDate$", null), Is.Empty);
    }

    /// <summary>CMaid::GetOverDays (@0x14067db20): whole days since the expiry, at least 1.</summary>
    [TestCase(1L, "1 day")]
    [TestCase(Day, "1 day")]
    [TestCase(2 * Day - 1, "1 day")]
    [TestCase(2 * Day, "2 days")]
    [TestCase(-Day, "-1 days")]
    public void ThePassedDaysPickTheirSingularOrPluralWord(long over, string want) =>
        Assert.That(Replace("$MaidPassedDay$", Maid(Now - over)), Is.EqualTo(want));

    static IEnumerable<int> MaidIds(PackSet packs) => GameStrings.Parse(packs.Read("Xml", "table/maidproperty.xml")).Root.Elements("Property")
        .Select(e => int.Parse((string)e.Attribute("MaidID"), System.Globalization.CultureInfo.InvariantCulture));

    static readonly Regex MaidWord = new(@"\$(OwnerName|Maid[A-Za-z]+)\$");
    static readonly Regex Word = new(@"\$[A-Za-z][A-Za-z0-9]*(:[^$]*)?\$");

    /// <summary>Every page and answer of every npc whose talks use a maid word, in each language of the data, as the talk window shows it:
    /// no word is left, for an employed maid, one whose contract ran out and one whose record has not arrived.</summary>
    [Test, GameData]
    public void NoMaidLineOfTheDataShowsAWord()
    {
        using var packs = TestData.Packs(DataSets.Dir());
        int npcs = 0, lines = 0;
        var used = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (string language in new[] { "en", "kr", "de", "pt", "cn" }.Where(l => packs.Exists("Xml", $"string/{l}/scriptnpcmaid.xml") || packs.Exists("Xml", $"string/{l}/scriptnpc.xml")))
        {
            var scripts = NpcScriptTable.Load(packs, language);
            var tables = GameTables.Shared(packs, language);
            var source = MaidReservedWords.Source.Of(tables);
            var maids = MaidIds(packs).Select(id => Maid(Now + 5 * Day) with { MaidId = id }).ToList();
            Assert.That(maids, Is.Not.Empty, language);
            foreach (var npc in scripts.AllNpcs())
            {
                var texts = npc.Scripts.SelectMany(s => s.Contents).SelectMany(c => c.Distractors.Select(d => d.Text).Append(c.Text))
                    .Where(t => !string.IsNullOrEmpty(t)).Select(t => scripts.Resolve(t, "Player", 0)).ToList();
                if (!texts.Any(MaidWord.IsMatch)) continue;
                npcs++;
                var first = maids.Find(m => m.MaidId == npc.Id) ?? maids[npcs % maids.Count];
                foreach (string text in texts)
                {
                    lines++;
                    foreach (Match m in MaidWord.Matches(text)) used[m.Value] = used.GetValueOrDefault(m.Value) + 1;
                    foreach (var maid in new[] { first, first with { ExpireTime = Now - Day }, first with { ExpireTime = Now - 9 * Day }, null })
                    {
                        string shown = MaidReservedWords.Replace(text, maid, scripts.NpcDisplayName(npc.Id), source, Now);
                        if (Word.IsMatch(shown) || shown.Contains("{0}")) bad.Add($"{language} npc {npc.Id}: {shown}");
                    }
                    if (text.Contains("$MaidSalary$") && MaidReservedWords.Replace("$MaidSalary$", first, "", source, Now).Length == 0)
                        bad.Add($"{language} maid {first.MaidId}: no salary text");
                }
            }
        }
        TestContext.WriteLine($"{npcs} npc talks, {lines} lines; " + string.Join(", ", used.Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.That(bad, Is.Empty, $"{bad.Count}: " + string.Join("\n", bad.Take(10)));
        Assert.That(npcs, Is.GreaterThan(5));
        Assert.That(used.Keys, Is.SupersetOf(new[] { "$MaidSalary$", "$OwnerName$", "$MaidName$" }));
    }

    /// <summary>Every page and answer of every npc and quest talk of the data, for an npc that is no maid: the words the client's tables know are gone
    /// (also the two slips of the shipped texts), so no talk of the game shows one.</summary>
    [Test, GameData]
    public void NoNpcLineOfTheDataShowsAWord()
    {
        using var packs = TestData.Packs(DataSets.Dir());
        int lines = 0;
        var bad = new List<string>();
        foreach (string language in new[] { "en", "kr", "de", "pt", "cn" }.Where(l => packs.Exists("Xml", $"string/{l}/scriptnpcnam.xml") || packs.Exists("Xml", $"string/{l}/scriptnpc.xml")))
        {
            var scripts = NpcScriptTable.Load(packs, language);
            var source = MaidReservedWords.Source.Of(GameTables.Shared(packs, language));
            var quests = new QuestScriptTable(packs, (e, name, key) => FeatureElements.Collect(packs, e, name, key));
            var talks = scripts.AllNpcs().Select(n => ("npc " + n.Id, n.Scripts))
                .Concat(quests.QuestIds().Select(q => ("quest " + q, quests.ScriptIds(q).Select(id => quests.Find(q, id)).ToList())));
            foreach (var (who, list) in talks)
                foreach (var c in list.SelectMany(s => s.Contents))
                    foreach (string t in c.Distractors.Select(d => d.Text).Append(c.Text))
                    {
                        lines++;
                        string shown = MaidReservedWords.Replace(scripts.Resolve(t, "Player", 0), null, "Npc", source, Now);
                        if (Word.IsMatch(shown ?? "")) bad.Add($"{language} {who}: {shown}");
                    }
        }
        TestContext.WriteLine($"{lines} lines");
        Assert.That(bad, Is.Empty, $"{bad.Count}: " + string.Join("\n", bad.Take(10)));
        Assert.That(lines, Is.GreaterThan(1000));
    }
}
