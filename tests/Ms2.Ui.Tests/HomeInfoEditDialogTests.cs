using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIHomeInfoEditDialog (uihomeinfoeditdialog.cpp:84-219) and UIVisitorsBookDialog (uiupperhuddialog.cpp:1223-1313) on their
/// movies (needs MS2_DATA): the prefill, the name check before the sends (a refused name sends nothing and keeps the dialog open),
/// and the visitors book's owner name, address and news request.</summary>
[DataFixture]
public class HomeInfoEditDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    sealed class Info(IHomeInfoHost h) : HomeInfoDialogController(h);

    sealed class Edit : HomeInfoEditDialogController
    {
        public int Closed;
        public override void Close() => Closed++;
    }

    static CubeMapInfo House(long owner, string name, string message)
    {
        var info = new CubeMapInfo();
        info.Apply(new LoadUgcMap(2, 1, new UgcMapHome(owner, name, message, 0, 4, 12, 0, 0, 0, 10, 5, 0, 0, 0,
            Array.Empty<(bool, byte)>(), Array.Empty<UgcMapLayout>(), Array.Empty<UgcMapLayout>())));
        return info;
    }

    static string Table(params string[] names) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2>" + string.Concat(names.Select((n, i) => $"<key id=\"{i + 1}\" name=\"{n}\" />")) + "</ms2>";

    static BanTextChecker Checker() => new(file => file == "banWord.xml" ? Table("bad") : null, key => "<" + key + ">");

    static void Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 3; i++) p.Tick();
    }

    static (Edit c, List<IOutPacket> sent, List<MessageBoxData> boxes) OpenEdit(CubeMapInfo map, bool infoUp = true, int language = 2,
        bool checker = true)
    {
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var c = new Edit
        {
            CubeMap = () => map, Language = () => language, Common = id => "c" + id.ToString("x"),
            Checker = checker ? Checker() : null, Send = sent.Add, ShowBox = boxes.Add,
        };
        if (infoUp) { var info = new Info(new HomeInfoDialogTests.Env { CubeMap = map }) { Common = c.Common }; c.InfoDialog = () => info; }
        Load(c);
        return (c, sent, boxes);
    }

    static string Get(UiController c, string child, string prop) => Rt.ToString(c.Host.Get(c.Host.Child(child), prop));
    static void SetText(UiController c, string child, string text) => c.Host.Set(c.Host.Child(child), "text", text);

    [TestCase(0, 8)]
    [TestCase(1, 8)]
    [TestCase(2, 16)]
    [TestCase(7, 16)]
    [TestCase(9, 16)]                                                          // the switch's default
    public void TheNameLimitFollowsTheLanguage(int language, int max) =>
        Assert.That(HomeInfoEditDialogController.NameMaxChars(language), Is.EqualTo(max));

    [GameData]
    [Test]
    public void ThePrefillIsTheHomesNameAndTheCommonNoticeWithoutTheInfoDialog()
    {
        var (c, sent, _) = OpenEdit(House(42, "Home", "Hi"), infoUp: false);
        Assert.That(Get(c, "m_homeName", "text"), Is.EqualTo("Home"));
        Assert.That(Rt.ToNumber(c.Host.Get(c.Host.Child("m_homeNotice"), "maxChars")), Is.EqualTo(100));
        Assert.That(Get(c, "m_homeNotice", "text"), Is.EqualTo("c574"));
        Assert.That(sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void WithTheInfoDialogUpTheNoticeIsTheHomesMessage()
    {
        var (c, _, _) = OpenEdit(House(42, "Home", "Hi"));
        Assert.That(Get(c, "m_homeNotice", "text"), Is.EqualTo("Hi"));
        (c, _, _) = OpenEdit(House(42, "Home", ""));
        Assert.That(Get(c, "m_homeNotice", "text"), Is.EqualTo("c574"));       // sent as typed if left (the client does the same)
    }

    [GameData]
    [Test]
    public void AValidNameSendsTheNameThenTheNoticeAndCloses()
    {
        var (c, sent, boxes) = OpenEdit(House(42, "Home", "Hi"));
        SetText(c, "m_homeName", ",,My home,");
        SetText(c, "m_homeNotice", "Welcome all");
        Assert.That(c.OnCallback("onconfirm", []), Is.True);                     // compared without case
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeNameRequest("My home"), new HomeMessageRequest("Welcome all") }));
        Assert.That(boxes, Is.Empty);
        Assert.That(c.Closed, Is.EqualTo(1));
    }

    [GameData]
    [TestCase("")]
    [TestCase("My_home")]
    [TestCase("so bad")]
    public void ARefusedNameSendsNothingAndKeepsTheDialogOpen(string name)
    {
        var (c, sent, boxes) = OpenEdit(House(42, "Home", "Hi"));
        SetText(c, "m_homeName", name);
        c.OnCallback("OnConfirm", []);
        Assert.That(sent, Is.Empty);                                             // not the notice either
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0));
        Assert.That(c.Closed, Is.Zero);
    }

    [GameData]
    [Test]
    public void WithoutTheInfoDialogTheConfirmOnlyCloses()
    {
        var (c, sent, _) = OpenEdit(House(42, "Home", "Hi"), infoUp: false);
        c.OnConfirm();
        Assert.That(sent, Is.Empty);
        Assert.That(c.Closed, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void WithoutACheckerOnlyTheNoticeIsSent()
    {
        var (c, sent, _) = OpenEdit(House(42, "Home", "Hi"), checker: false);
        SetText(c, "m_homeNotice", "N");
        c.OnConfirm();
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeMessageRequest("N") }));
        Assert.That(c.Closed, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void TheVisitorsBookShowsTheHomesNameAndOpensTheOwnersPageWithTheNewsToken()
    {
        var map = House(77, "Their home", "");
        var news = new List<(bool, int)>();
        var pages = new WebBrowserDialogTests.Pages();
        var web = new WebBrowserService { Pages = pages };
        web.ServerEnter("http://h:1", "", "");
        var c = new VisitorsBookDialogController { CubeMap = () => map, ExpandUrlPrefix = web.ExpandUrlPrefix, Service = web };
        c.NewsRequested += (f, id) => news.Add((f, id));
        Load(c);
        Assert.That(Get(c, "m_homeOwnerName", "text"), Is.EqualTo("Their home"));
        Assert.That(news, Is.EqualTo(new[] { (true, 1) }));
        Assert.That(c.PendingUrl, Is.EqualTo("http://h:1/Guestbook?s=77"), "uiupperhuddialog.cpp:1264: ExpandUrlPrefix");
        Assert.That(c.BrowserVisible, Is.True);
        Assert.That((VisitorsBookDialogController.UiId, c.TypeName), Is.EqualTo((0x4ed9, "VisitorsBookDialog")));
        Assert.That(pages.Calls, Is.EqualTo(new[] { "show 1 True" }), "no page before the news token");
        pages.Calls.Clear();
        c.OpenUrl("tok");                                     // UIWebBrowserBase::vfunc_89: the news reply is the login token
        Assert.That((c.Url, c.Token, c.PendingUrl), Is.EqualTo(("http://h:1/Guestbook?s=77", "tok", "")));
        Assert.That(pages.Calls, Is.EqualTo(new[] { "open 1 http://h:1/Guestbook?s=77 tok 0", "size 1 560x700", "show 1 True" }));
        // loadRenderTarget (UIWebBrowserBase::vfunc_85): the movie loads the browser's render target image
        var urls = new List<string>();
        c.Host.Player.LoadUrl = (_, u) => urls.Add(u);
        for (int i = 0; i < 3; i++) c.Host.Player.Tick();
        TestContext.Out.WriteLine("visitors book image: " + string.Join(", ", urls));
        Assert.That(urls, Has.Exactly(1).Matches<string>(u => u.StartsWith("img://" + c.Host.Id + ":webBrowser/", StringComparison.Ordinal)));
        pages.Calls.Clear();
        c.Close();
        Assert.That(pages.Calls, Is.EqualTo(new[] { "show 1 False", "close 1" }));
    }
}
