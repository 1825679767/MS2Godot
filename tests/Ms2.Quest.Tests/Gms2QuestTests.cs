using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>GMS2 keeps a file per quest (quest/&lt;id&gt;.xml) in place of questdata.xml, with its own reward elements and an account value of 2.
/// The data tests need MS2_GMS2_DATA.</summary>
[DataFixture]
public class Gms2QuestTests
{
    static QuestData One(string basic, string body, bool globalRewards = true)
    {
        var t = new QuestTable("NA", f => globalRewards || f != "GlobalQuestRewardItem");
        t.AddQuests(XDocument.Parse($@"<ms2><quest id=""7""><basic {basic} />{body}</quest></ms2>"));
        return t.Quest(7);
    }

    [Test]
    public void AnAccountValueOfTwoIsAnAccountQuest()
    {
        Assert.That(One(@"account=""2""", "").Account, Is.True);
        Assert.That(One(@"account=""1""", "").Account, Is.True);
        Assert.That(One(@"account=""0""", "").Account, Is.False);
        Assert.That(One("", "").Account, Is.False);
    }

    [Test]
    public void TheEssentialRowsAreTheAcceptAndCompleteRewardAndAZeroCodeIsAnEmptySlot()
    {
        var q = One("", @"<acceptReward><essentialItem code=""20000001"" rank=""1"" count=""3""/><essentialJobItem code=""0"" rank=""0"" count=""0""/></acceptReward>
            <completeReward money=""5""><essentialItem code=""20000002"" rank=""2"" count=""1""/><essentialJobItem code=""10000003"" rank=""3"" count=""1""/></completeReward>");
        Assert.That(q.AcceptRewards, Is.EqualTo(new[] { new QuestRewardItem(20000001, 1, 3) }));
        Assert.That(q.Complete.ChoiceRewards, Is.EqualTo(new[] { new QuestRewardItem(20000002, 2, 1), new QuestRewardItem(10000003, 3, 1) }));
    }

    [Test]
    public void GlobalRowsWithACodeReplaceTheEssentialRowsNotAddToThem()
    {
        var q = One("", @"<completeReward><essentialItem code=""20000002"" rank=""1"" count=""5""/><globalEssentialItem code=""20000002"" rank=""1"" count=""3""/>
            <globalEssentialJobItem code=""0"" rank=""0"" count=""0""/></completeReward>");
        Assert.That(q.Complete.ChoiceRewards, Is.EqualTo(new[] { new QuestRewardItem(20000002, 1, 3) }));
        var onlyEmpty = One("", @"<completeReward><essentialItem code=""20000002"" rank=""1"" count=""5""/><globalEssentialItem code=""0"" rank=""0"" count=""0""/></completeReward>");
        Assert.That(onlyEmpty.Complete.ChoiceRewards, Is.Empty, "a global row of zeros empties the list");
    }

    /// <summary>Only the rows of the job list ask for the job; a Korean row always does.</summary>
    [Test]
    public void OnlyTheJobListAsksForTheJob()
    {
        const string rows = @"<essentialItem code=""13000013"" rank=""1"" count=""1""/><essentialJobItem code=""15000001"" rank=""1"" count=""1""/><essentialJobItem code=""15000002"" rank=""1"" count=""1""/>";
        var q = One("", $"<acceptReward>{rows}</acceptReward><completeReward>{rows}</completeReward>");
        Assert.That((q.Complete.ForEveryone, q.AcceptForEveryone), Is.EqualTo(((int?)1, (int?)1)));
        Assert.That(q.Complete.Given(id => id == 15000002).Select(r => r.ItemId), Is.EqualTo(new[] { 13000013, 15000002 }));
        var kms = One("", @"<acceptReward><v code=""13000013"" rank=""1"" count=""1""/></acceptReward><completeReward><v code=""13000013"" rank=""1"" count=""1""/><v code=""15000002"" rank=""1"" count=""1""/></completeReward>");
        Assert.That((kms.Complete.ForEveryone, kms.AcceptForEveryone), Is.EqualTo(((int?)null, (int?)null)));
        Assert.That(kms.Complete.Given(id => id == 15000002).Select(r => r.ItemId), Is.EqualTo(new[] { 15000002 }));
    }

    /// <summary>The list the player picks one row of (the global client sends its item with the completion) has no row in the global data.</summary>
    [Test]
    [GameData("gms2")]
    public void NoGms2QuestHasRowsToPickFrom()
    {
        var packs = new PackSet(DataSets.Dir());
        var files = packs.List("Xml").Where(n => n.StartsWith("quest/") && n.EndsWith(".xml")).ToList();
        Assert.That(files, Has.Count.GreaterThan(7000));
        Assert.That(files.Where(n => System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n)).Contains("<selectedItem")), Is.Empty);
    }

    [Test]
    public void EachRewardListTakesItsOwnGlobalRows()
    {
        const string body = @"<completeReward><essentialItem code=""20000002"" rank=""1"" count=""5""/><essentialJobItem code=""10000003"" rank=""3"" count=""1""/>
            <globalEssentialItem code=""20000004"" count=""2""/></completeReward>";
        Assert.That(One("", body).Complete.ChoiceRewards, Is.EqualTo(new[] { new QuestRewardItem(20000004, 1, 2), new QuestRewardItem(10000003, 3, 1) }),
            "the job list has no global rows and keeps its own; a missing rank is 1");
        Assert.That(One("", body, globalRewards: false).Complete.ChoiceRewards, Is.EqualTo(new[] { new QuestRewardItem(20000002, 1, 5), new QuestRewardItem(10000003, 3, 1) }),
            "the feature off: the plain rows");
        var accept = One("", body.Replace("completeReward", "acceptReward"));
        Assert.That(accept.AcceptRewards, Is.EqualTo(new[] { new QuestRewardItem(20000002, 1, 5), new QuestRewardItem(10000003, 3, 1) }), "the accept reward has no global rows");
    }

    [Test]
    public void TheKmsRowsStillReadAsTheyDid()
    {
        var q = One("", @"<completeReward><v code=""20000002"" rank=""1"" count=""5""/><v code=""0"" rank=""0"" count=""0""/></completeReward>");
        Assert.That(q.Complete.ChoiceRewards, Has.Count.EqualTo(2));
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2QuestFilesLoadAsQuests()
    {
        var data = DataSets.Dir();
        var t = QuestTable.Load(new PackSet(data), new[] { "en" }, "NA", _ => true);
        var q = t.Quest(10001172);
        Assert.That(q, Is.Not.Null, "quest/10001172.xml is a quest");
        Assert.That(q.Id, Is.EqualTo(10001172));
        Assert.That(q.Complete.ChoiceRewards, Is.Not.Empty);
        Assert.That(q.Complete.ChoiceRewards.All(r => r.ItemId != 0), Is.True, "no empty slot");
        // LoadQuestFile (@0x14042c5b0) drops a file no environment of which has the client's locale; these write a content name there
        foreach (int id in new[] { 71000009, 71000194 }) Assert.That(t.Quest(id), Is.Null, $"quest {id}: its locale is no region");
        Assert.That(t.Quest(90000060)?.Account ?? false, Is.True);
        // this quest has two global items and an all zero global job row: only those two with the feature on, its own lists with it off
        Assert.That(t.Quest(50001641).Complete.ChoiceRewards.Select(r => r.ItemId), Is.EqualTo(new[] { 20000024, 20000030 }));
        var off = QuestTable.Load(new PackSet(data), new[] { "en" }, "NA", f => f != "GlobalQuestRewardItem");
        Assert.That(off.Quest(50001641).Complete.ChoiceRewards.Take(3).Select(r => r.ItemId), Is.EqualTo(new[] { 20000025, 20000031, 13100248 }));
        Assert.That(off.Quest(50001641).Complete.ChoiceRewards, Has.Count.EqualTo(15));
    }

    [Test]
    [GameData("gms2")]
    public void EveryGms2QuestHasATypeTheLoginListCanCreate()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var t = QuestTable.Load(packs, new[] { "en" }, "NA", _ => true);
        // the login quest list (OnQuest mode 0x16) skips a record whose quest has no data or a type outside 0-10, and misreads the rest;
        // the tutorial's 70000001 is a type 3 quest of the files
        Assert.That(t.Quest(70000001)?.Type, Is.EqualTo(3));
        // a file whose environments are all for another locale (locale="KR", "CN", ...) has no quest here, as in the client;
        // a file with an environment of no locale and no feature always has one
        var bad = packs.List("Xml").Where(n => n.StartsWith("quest/") && n.EndsWith(".xml"))
            .Where(n => System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n))).Root.Elements("environment")
                .Any(e => string.IsNullOrEmpty((string)e.Attribute("locale")) && string.IsNullOrEmpty((string)e.Attribute("feature"))))
            .Select(n => int.TryParse(n[6..^4], out int id) ? id : 0).Where(id => id != 0 && t.Quest(id) is not { Type: >= 0 and <= 10 }).ToList();
        Assert.That(bad, Is.Empty, "quest files without a creatable quest: " + string.Join(",", bad.Take(5)));
    }

    /// <summary>LoadQuestFile (@0x14042c5b0): exactly the files with an environment of no locale or of the client's own, whose
    /// feature the data turns on, are quests. The other regions' files and the ones that write a content name as the locale are not;
    /// a file with both kinds is one.</summary>
    [Test]
    [GameData("gms2")]
    public void AGms2QuestIsAFileWithAnEnvironmentForThisRegion()
    {
        var packs = new PackSet(DataSets.Dir());
        var t = QuestTable.Load(packs, new[] { "en" }, "NA", _ => true);
        List<int> missing = [], extra = [];
        int mixed = 0, named = 0;
        foreach (var n in packs.List("Xml").Where(n => n.StartsWith("quest/") && n.EndsWith(".xml")))
        {
            if (!int.TryParse(n[6..^4], out int id)) continue;
            var environments = XDocument.Parse(Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", n))).Root.Elements("environment")
                .Select(e => (Locale: (string)e.Attribute("locale") ?? "", Feature: (string)e.Attribute("feature") ?? "")).ToList();
            var locales = environments.Select(e => e.Locale).ToList();
            bool ours = environments.Any(e => e.Locale is "" or "NA" && Ms2.Ui.FeatureElements.IsAvailable(packs, "", e.Feature));
            if (ours && locales.Any(l => l is not ("" or "NA"))) mixed++;
            if (locales.Any(l => l is not ("" or "NA" or "KR" or "CN" or "JP" or "TH" or "TW"))) named++;
            if (ours != (t.Quest(id) != null)) (ours ? missing : extra).Add(id);
        }
        Assert.That((mixed > 0, named > 0), Is.EqualTo((true, true)), "the data has files of both kinds");
        Assert.That(missing, Is.Empty, "left out: " + string.Join(",", missing.Take(8)));
        Assert.That(extra, Is.Empty, "not for this region: " + string.Join(",", extra.Take(8)));
    }
}
