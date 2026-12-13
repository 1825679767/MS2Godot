using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIWebBrowser (dialog 0x4e6a, uiupperhuddialog.cpp:2245-2460) on its movie (needs MS2_DATA): the window starts at the
/// largest size with the small-size button showing, the size buttons swap and change the window type, the page buttons reach
/// the browser manager, the news request waits for its token, the stored page comes back, and the maview sounds play.</summary>
[DataFixture]
public class WebBrowserDialogTests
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

    sealed class Pages : IWebPages
    {
        public readonly List<string> Calls = new();
        public void Open(int id, string page, string token, int windowType) => Calls.Add($"open {id} {page} {token} {windowType}");
        public void Navigate(int id, string url) => Calls.Add($"go {id} {url}");
        public void Command(int id, int kind) => Calls.Add($"cmd {id} {kind}");
        public void SetWindowType(int id, int windowType) => Calls.Add($"type {id} {windowType}");
        public void Show(int id, bool show) => Calls.Add($"show {id} {show}");
        public void Resize(int id, int width, int height) => Calls.Add($"size {id} {width}x{height}");
        public void Close(int id) => Calls.Add($"close {id}");
    }

    static (WebBrowserDialogController c, Pages pages, List<string> news) Open(Action<WebBrowserDialogController> before = null)
    {
        Setup();
        var pages = new Pages();
        var news = new List<string>();
        var c = new WebBrowserDialogController();
        c.Service.SetMaviewUrl("http://maview.test");
        c.Service.Pages = pages;
        c.NewsRequested += (flag, id) => news.Add(flag + " " + id);
        before?.Invoke(c);
        Load(c);
        return (c, pages, news);
    }

    static void Load(UiController c)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 3; i++) p.Tick();
    }

    static void Click(UiController c, string name)
    {
        var b = c.Host.Child(name);
        Assert.That(b, Is.Not.Null, name);
        c.Host.Invoke(b, "dispatchEvent", c.Host.RT.Construct(c.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
    }

    static bool Visible(UiController c, string name) => Rt.ToBoolean(c.Host.Get(c.Host.Child(name), "visible"));

    [Test, GameData]
    public void TheWindowOpensAtTheLargestSizeAndTheSizeButtonsSwap()
    {
        var (c, pages, _) = Open();
        TestContext.Out.WriteLine($"size {c.Width}x{c.Height} min {c.MinWidth}x{c.MinHeight} max {c.MaxWidth}x{c.MaxHeight} "
            + $"texture {c.TextureSize} sizing {c.Resizable}");
        Assert.That((c.MinWidth, c.MinHeight, c.MaxWidth, c.MaxHeight), Is.EqualTo((438, 708, 1700, 1003)));
        Assert.That(c.TextureSize, Is.EqualTo(1662u));
        Assert.That((c.Width, c.Height), Is.EqualTo((1700, 1003)), "onBrowserResize after setBrowserSize(max)");
        Assert.That(c.WindowType, Is.EqualTo(1));
        Assert.That(Visible(c, "m_btnMinSize"), Is.True);
        Assert.That(Visible(c, "m_btnMaxSize"), Is.False);
        Assert.That(Rt.ToNumber(c.Host.Get(c.Host.Entity, "m_targetWidth")), Is.EqualTo(1662));

        pages.Calls.Clear();
        Click(c, "m_btnMinSize");
        Assert.That((c.Width, c.Height), Is.EqualTo((438, 708)));
        Assert.That(c.WindowType, Is.EqualTo(2));
        Assert.That(Visible(c, "m_btnMinSize"), Is.False);
        Assert.That(Visible(c, "m_btnMaxSize"), Is.True);
        Assert.That(pages.Calls, Does.Contain("type 0 2"));
        Assert.That(pages.Calls[^1], Is.EqualTo("cmd 0 3"), "OnMinSizeClick ends with a reload");

        pages.Calls.Clear();
        Click(c, "m_btnMaxSize");
        Assert.That((c.Width, c.Height), Is.EqualTo((1700, 1003)));
        Assert.That(pages.Calls, Does.Contain("type 0 1"));
        Assert.That(pages.Calls[^1], Is.EqualTo("cmd 0 3"));
    }

    [Test, GameData]
    public void ThePageButtonsSendHomeBackForwardAndReload()
    {
        var (c, pages, _) = Open();
        pages.Calls.Clear();
        Click(c, "m_btnHome");
        Click(c, "m_btnPrev");
        Click(c, "m_btnNext");
        Click(c, "m_btnRefresh");
        Assert.That(pages.Calls, Is.EqualTo(new[] { "go 0 http://maview.test", "cmd 0 2", "cmd 0 1", "cmd 0 3" }));
    }

    [Test, GameData]
    public void TheMaviewHomeWaitsForTheNewsToken()
    {
        var (c, pages, news) = Open();
        Assert.That(news, Is.EqualTo(new[] { "True 0" }));
        Assert.That(pages.Calls.Any(s => s.StartsWith("open")), Is.False, "no page before the token");
        Assert.That(pages.Calls, Does.Contain("show 0 True"));
        c.OpenPage("tok");
        Assert.That(pages.Calls, Does.Contain("open 0 http://maview.test tok 1"));
        Assert.That(pages.Calls.Any(s => s.StartsWith("size 0 ")), Is.True, "the browser takes the view size");
    }

    [Test, GameData]
    public void ANavigateBeforeTheLoadOpensThePageWithoutAToken()
    {
        int opened = 0;
        var (c, pages, news) = Open(w => { w.OpenRequested += () => opened++; w.Navigate("maview:/Rank/Main", false); });
        Assert.That(opened, Is.EqualTo(1), "a closed dialog asks to be opened");
        Assert.That(news, Is.Empty);
        Assert.That(pages.Calls, Does.Contain("open 0 http://maview.test/Rank/Main  1"));
        Assert.That(c.PendingUrl, Is.Empty);

        pages.Calls.Clear();
        c.Navigate("maview:/Game/Banner", true);
        Assert.That(pages.Calls, Is.EqualTo(new[] { "go 0 http://maview.test/Game/Banner" }), "an open dialog's browser goes there now");
    }

    [Test, GameData]
    public void ASecondOpenReturnsToTheStoredPageUntilTheGameStarts()
    {
        var (c, pages, _) = Open();
        c.OpenPage("tok");
        c.Service.OnNavigated(WebBrowserDialogController.BrowserId, "http://maview.test/Rank/Guild");
        Assert.That(c.Stored, Is.EqualTo("http://maview.test/Rank/Guild"));
        c.Close();

        pages.Calls.Clear();
        Load(c);                                   // the host keeps the controller across opens
        c.OpenPage("t2");
        Assert.That(pages.Calls, Does.Contain("open 0 http://maview.test/Rank/Guild t2 1"));

        c.Close();
        c.GameStarted();
        Assert.That(c.Stored, Is.Empty);
        pages.Calls.Clear();
        Load(c);
        c.OpenPage("t3");
        Assert.That(pages.Calls, Does.Contain("open 0 http://maview.test t3 1"));
    }

    [Test, GameData]
    public void TheCloseClosesTheBrowserAndDropsTheBrowsingFlag()
    {
        var flags = new List<bool>();
        var (c, pages, _) = Open(w => w.PlayerBrowsing += flags.Add);
        Assert.That(flags, Is.EqualTo(new[] { true }));
        pages.Calls.Clear();
        c.Close();
        Assert.That(flags, Is.EqualTo(new[] { true, false }));
        Assert.That(pages.Calls, Is.EqualTo(new[] { "show 0 False", "close 0" }));
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void TheDialogPlaysTheMaviewSounds()
    {
        var got = new List<string>();
        UiSound.Requested = (n, a) => got.Add(n);
        try
        {
            var (c, _, _) = Open();
            c.Close();
        }
        finally { UiSound.Requested = null; }
        Assert.That(got, Does.Contain(WebBrowserDialogController.MaviewOpenSound));
        Assert.That(got, Does.Contain(WebBrowserDialogController.MaviewCloseSound));
        Assert.That(got, Does.Not.Contain(UiController.OpenSound));
        Assert.That(got, Does.Not.Contain(UiController.CloseSound));
    }

    [Test]
    public void TheServiceIgnoresBrowserIdsOutsideZeroToSix()
    {
        var pages = new Pages();
        var s = new WebBrowserService { Pages = pages, Log = null };
        s.Command(6, 0);
        Assert.That(pages.Calls, Is.Empty, "home with no maview address from the server");
        s.ServerEnter("http://h:1", "", "");
        s.OpenBrowser(7, null, "t", 1);
        s.OpenBrowser(-1, null, "t", 1);
        s.Command(7, 0);
        s.Command(6, 0);
        Assert.That(pages.Calls, Is.EqualTo(new[] { "go 6 http://h:1" }));
    }
}
