using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The system mail templates (MailTexts.Load, LoadSystemMailContent) over the data: a system mail whose content is a
/// template id shows the template's sender, subject and content, not the "SYSTEMMAILCONTENT&lt;LOCALE&gt;_&lt;id&gt;_..." markers
/// the en and de folders hold in place of text. Needs MS2_DATA (KMS) / MS2_GMS2_DATA.
/// </summary>
[DataFixture]
public class SystemMailTextTests
{
    /// <summary>The template the server names in the mail sent when a character first connects (kind 101, content the id).</summary>
    const int CreationMail = 160331001;

    /// <summary>Ids the servers send in their own code (creation, returning user, nurturing, dungeon season, the GMS2 server's creation mail).</summary>
    static readonly int[] ServerSent = { 160331001, 170531002, 180524005, 18101804, 19101804, 53000000, 50000000 };

    /// <summary>The table files whose rows name a system mail template by its systemMailID attribute.</summary>
    static readonly string[] TablesNamingMail = { "table/dungeonrankreward.xml", "table/dungeonseason.xml", "table/playgiftevent.xml" };

    static string DataOf(string variable) => variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);

    static MailTexts Load(PackSet packs, string language) =>
        MailTexts.Load(packs, new GameStrings(packs, language).Languages, LobbyFeatures.LocaleOf(packs), s => s);

    /// <summary>The data's untranslated marker, checked here on its own (not through the code under test).</summary>
    static bool Marker(string s) =>
        s != null && s.StartsWith("SYSTEMMAILCONTENT", StringComparison.Ordinal)
                  && (s.EndsWith("_SENDER", StringComparison.Ordinal) || s.EndsWith("_SUBJECT", StringComparison.Ordinal)
                      || s.EndsWith("_CONTENT", StringComparison.Ordinal));

    static bool Text(string s) => !string.IsNullOrEmpty(s) && !Marker(s);

    [Test]
    public void IsUntranslatedKnowsTheSystemMailMarkers()
    {
        Assert.That(GameStrings.IsUntranslated("SYSTEMMAILCONTENTKR_160331001_SENDER"), Is.True);
        Assert.That(GameStrings.IsUntranslated("SYSTEMMAILCONTENTCN_5_CONTENT"), Is.True);
        Assert.That(GameStrings.IsUntranslated("SYSTEMMAILCONTENTKR__SUBJECT"), Is.False, "no id");
        Assert.That(GameStrings.IsUntranslated("SYSTEMMAILCONTENTKR_12_TITLE"), Is.True, "another field: still a placeholder key of the table_id_attribute shape");
        Assert.That(GameStrings.IsUntranslated("SYSTEMMAILCONTENTKR_12"), Is.False, "no field");
        Assert.That(GameStrings.IsUntranslated("Mail"), Is.False);
    }

    [Test, GameData("kms")]
    public void TheCreationMailTakesTheKrFolderTextOnKmsData()
    {
        var packs = TestData.Packs(RcGap.KmsData());
        var kr = GameStrings.Parse(packs.Read("Xml", "string/kr/systemmailcontentkr.xml")).Root!.Elements("mail").Last(e => (string)e.Attribute("id") == CreationMail.ToString());
        foreach (var lang in new[] { "en", "de", "pt", "kr" })
        {
            var m = Load(packs, lang).GetMail(CreationMail);
            Assert.That(m, Is.Not.Null, lang);
            Assert.That((m.Sender, m.Subject, m.Content),
                Is.EqualTo(((string)kr.Attribute("sender"), (string)kr.Attribute("subject"), (string)kr.Attribute("content"))), lang);
            Assert.That(Text(m.Sender) && Text(m.Subject) && Text(m.Content), Is.True, $"{lang}: {m.Sender} / {m.Subject}");
        }
    }

    /// <summary>The Chinese files, played on a server that sends the Korean ids: every id of the folder's KR file has that file's
    /// text (the creation mail among them, which the CN file lacks), and the ids only the CN file has keep theirs.</summary>
    [Test, GameData("cms2")]
    public void TheKoreanIdsHaveChineseTextOnChineseData()
    {
        var packs = TestData.Packs(RcGap.Data("MS2_CMS2_DATA"));
        Dictionary<int, XElement> File(string name) =>
            GameStrings.Parse(packs.Read("Xml", "string/cn/" + name)).Root!.Elements("mail")
                .GroupBy(e => ReservedWords.Atoi((string)e.Attribute("id") ?? "0")).ToDictionary(g => g.Key, g => g.Last());
        var kr = File("systemmailcontentkr.xml");
        var cn = File("systemmailcontentcn.xml");
        Assert.That(kr.ContainsKey(CreationMail) && !cn.ContainsKey(CreationMail), Is.True, "the creation mail is in the KR file only");
        var rows = MailTexts.Rows(packs, new GameStrings(packs, "cn").Languages, LobbyFeatures.LocaleOf(packs));
        foreach (var (id, e) in kr.Concat(cn.Where(c => !kr.ContainsKey(c.Key))))
            if ((string)e.Attribute("subject") is { Length: > 0 } subject) Assert.That(rows[id].Subject, Is.EqualTo(subject), $"{id}");
        var m = Load(packs, "cn").GetMail(CreationMail);
        Assert.That(Text(m.Sender) && Text(m.Subject) && Text(m.Content), Is.True);
    }

    /// <summary>A scene makes its own set (its character, its language): the words of a template are replaced when the template is
    /// asked for, once, not for every template of the file when the set is made.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ATemplateGetsItsWordsWhenItIsAskedFor(string variable)
    {
        var packs = TestData.Packs(DataOf(variable));
        int calls = 0;
        var languages = new GameStrings(packs, "en").Languages;
        string locale = LobbyFeatures.LocaleOf(packs);
        var texts = MailTexts.Load(packs, languages, locale, s => { calls++; return "<" + s + ">"; });
        Assert.That(calls, Is.Zero, "making the set");
        var (id, row) = MailTexts.Rows(packs, languages, locale).First();
        var m = texts.GetMail(id);
        Assert.That((m.Id, m.Sender, m.Subject, m.Content), Is.EqualTo((id, "<" + row.Sender + ">", "<" + row.Subject + ">", "<" + row.Content + ">")));
        Assert.That(texts.GetMail(id), Is.SameAs(m));
        Assert.That(calls, Is.EqualTo(3), "sender, subject and content, once");
        Assert.That(texts.GetMail(0), Is.Null);
    }

    /// <summary>The mailbox path: a kind 101 mail whose content is the id gets the template in the fields the list row
    /// (sender, title) and the reading pane (sender, title, content) show.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AListedSystemMailShowsTheTemplateText(string variable)
    {
        var packs = TestData.Packs(DataOf(variable));
        var texts = Load(packs, "en");
        int id = ServerSent.FirstOrDefault(i => texts.GetMail(i) is { } t && Text(t.Subject));
        Assert.That(id, Is.Not.Zero, "a server-sent template with text");
        var book = new MailBook(texts);
        var mail = new MailInfo { Kind = 101, Id = 1, Sender = "", Content = id.ToString(), ExpireTime = 100_000 };
        book.Apply(new MailMessage.Listed(new[] { mail }), false, 0);
        var m = book.Find(1);
        var tpl = texts.GetMail(id);
        Assert.That((m.Sender, m.Title), Is.EqualTo((tpl.Sender, tpl.Subject)), $"template {id}");
        Assert.That(Text(m.Sender) && Text(m.Title) && Text(m.Content), Is.True, $"template {id}: {m.Sender} / {m.Title}");
    }

    /// <summary>
    /// Whole list: every template of the file the client reads, and every id the tables and the servers name, has no
    /// marker left in any field for the en language. An id with no row, or a row whose fields are empty in every folder,
    /// is the data's (printed, not failed).
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoTemplateKeepsAMarker(string variable)
    {
        var packs = TestData.Packs(DataOf(variable));
        var texts = Load(packs, "en");
        var named = new SortedSet<int>(ServerSent);
        foreach (var file in TablesNamingMail)
        {
            if (!packs.Exists("Xml", file)) continue;
            foreach (var a in GameStrings.Parse(packs.Read("Xml", file)).Descendants().Attributes("systemMailID"))
                foreach (var tok in ((string)a).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (ReservedWords.Atoi(tok) is var n and > 0) named.Add(n);
        }
        var ids = new SortedSet<int>();
        string locale = LobbyFeatures.LocaleOf(packs).ToLowerInvariant();
        foreach (var lang in new GameStrings(packs, "en").Languages)
            foreach (var file in new[] { $"string/{lang}/systemmailcontent{locale}.xml", $"string/{lang}/systemmailcontent.xml" })
                if (packs.Exists("Xml", file))
                    foreach (var e in GameStrings.Parse(packs.Read("Xml", file)).Root!.Elements("mail"))
                        ids.Add(ReservedWords.Atoi((string)e.Attribute("id") ?? "0"));
        ids.UnionWith(named);
        int ok = 0, empty = 0, missing = 0;
        var markers = new List<string>();
        foreach (int id in ids)
        {
            var m = texts.GetMail(id);
            if (m == null) { missing++; continue; }
            foreach (var f in new[] { m.Sender, m.Subject, m.Content })
                if (Marker(f)) markers.Add($"{id}: {f}");
            if (Text(m.Subject) && Text(m.Content)) ok++;
            else if (!markers.Any(s => s.StartsWith($"{id}:"))) empty++;
        }
        TestContext.Out.WriteLine($"{variable} locale {LobbyFeatures.LocaleOf(packs)}: {ids.Count} ids ({named.Count} named by tables/servers): "
                                  + $"{ok} with text, {empty} empty in the data, {missing} with no row, {markers.Count} marker fields");
        TestContext.Out.WriteLine("named with no row: " + string.Join(",", named.Where(i => texts.GetMail(i) == null)));
        Assert.That(markers, Is.Empty);
        Assert.That(ok, Is.GreaterThan(100), "the templates load");
    }
}
