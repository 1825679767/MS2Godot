using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class WebHostPagesTests
{
    sealed class FakeLink : IWebHostLink
    {
        public readonly List<string> Sent = new();
        public readonly Queue<string> Events = new();
        public bool Exited { get; set; }
        public bool Disposed;
        public void Send(string line) => Sent.Add(line);
        public bool TryReceive(out string line) => Events.TryDequeue(out line);
        public void Dispose() => Disposed = true;
        public void Ready() => Events.Enqueue("ready");
    }

    string dir;
    List<FakeLink> links;
    List<string> log, external;
    List<IReadOnlyList<(int, string)>> unavailable;
    WebBrowserService service;
    WebHostPages pages;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "webhost-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        links = new();
        log = new();
        external = new();
        unavailable = new();
        service = new WebBrowserService { Log = null };
        pages = new WebHostPages(service, () => { var l = new FakeLink(); links.Add(l); return l; },
            id => Path.Combine(dir, "f" + id))
        {
            Log = log.Add,
            OpenExternal = external.Add,
            Login = () => new WebLogin(11, 22, "Name\tX", 3, 40, 0, ""),
        };
        pages.Unavailable += u => unavailable.Add(u);
        service.Pages = pages;
    }

    [TearDown]
    public void TearDown()
    {
        pages.Shutdown();
        Directory.Delete(dir, true);
    }

    static string L(params object[] f) => string.Join('\t', f);

    [Test]
    public void CommandsWaitForReadyThenGoInOrder()
    {
        pages.Open(0, "http://h/a", "tok", 1);
        pages.Resize(0, 4000, 300);
        Assert.That(links, Has.Count.EqualTo(1));
        Assert.That(links[0].Sent, Is.Empty, "nothing before ready");
        links[0].Ready();
        pages.Poll();
        var sent = links[0].Sent;
        Assert.That(sent, Does.Contain(L("header", 1, "X-ms2-acc-sn", 11)));
        Assert.That(sent, Does.Contain(L("header", 1, "X-ms2-char-name", "Name X")), "tabs cleaned out of values");
        Assert.That(sent, Does.Contain(L("header", 1, "X-ms2-char-world", 1)));
        Assert.That(sent, Does.Contain(L("header", 1, "X-ms2-window-type", 1)));
        Assert.That(sent, Does.Contain(L("token", 1, "tok")));
        int open = sent.FindIndex(s => s.StartsWith("open\t1\t2048\t1024\t800\t600\t", StringComparison.Ordinal));
        Assert.That(open, Is.GreaterThan(sent.IndexOf(L("token", 1, "tok"))), "login before the open");
        Assert.That(sent[open], Does.EndWith("\thttp://h/a"));
        Assert.That(sent.Skip(open + 1), Is.EqualTo(new[] { L("focus", 1, 1), L("size", 1, 2048, 300) }), "SetViewSize caps at 2048");
    }

    [Test]
    public void OpenOnAnOpenBrowserLoadsThePageWithTheLoginAgain()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Ready();
        pages.Poll();
        links[0].Sent.Clear();
        pages.Open(0, "", "t2", 2);
        var sent = links[0].Sent;
        Assert.That(sent, Does.Contain(L("header", 1, "X-ms2-window-type", 2)));
        Assert.That(sent, Does.Contain(L("token", 1, "t2")));
        Assert.That(sent.TakeLast(2), Is.EqualTo(new[] { L("go", 1, "about:blank"), L("focus", 1, 1) }));
        Assert.That(sent.Any(s => s.StartsWith("open", StringComparison.Ordinal)), Is.False);
        Assert.That(links, Has.Count.EqualTo(1));
    }

    [Test]
    public void TheLoginHeadersAndTokenGoOutInKoreaOnly()
    {
        service.Region = () => 2;
        pages.Open(0, "http://h/a", "tok", 1);
        links[0].Ready();
        pages.Poll();
        pages.Open(0, "http://h/b", "tok", 2);
        pages.SetWindowType(0, 3);
        Assert.That(links[0].Sent.Where(s => s.StartsWith("header\t", StringComparison.Ordinal) || s.StartsWith("token\t", StringComparison.Ordinal)),
            Is.Empty, "region 2: no login headers, no token");
        service.Region = () => 0;
        links[0].Sent.Clear();
        pages.Open(0, "http://h/c", "tok", 2);
        Assert.That(links[0].Sent.Count(s => s.StartsWith("header\t", StringComparison.Ordinal)), Is.EqualTo(9));
        Assert.That(links[0].Sent, Does.Contain(L("token", 1, "tok")));
    }

    [Test]
    public void BlockedAddressesGoOnWhenAllowedElseToTheSystemBrowser()
    {
        service.AddAllowedUrls("^https?://h/");
        pages.Open(0, "http://h/a", "", 1);
        pages.Open(2, "http://h/n", "", 1);
        links[0].Ready();
        links[0].Events.Enqueue(L("blocked", 1, "http://h/b", 0));
        links[0].Events.Enqueue(L("blocked", 1, "http://evil/x", 1));
        links[0].Events.Enqueue(L("popup", 2, "http://h/pop", 1));
        pages.Poll();
        Assert.That(links[0].Sent.Last(), Is.EqualTo(L("go", 1, "http://h/b")));
        Assert.That(external, Is.EqualTo(new[] { "http://evil/x", "http://h/pop" }));
    }

    [Test]
    public void OnlyHttpAndHttpsPagesReachTheRendererInEveryRegion()
    {
        service.Region = () => 2;   // every address is allowed here
        pages.Open(0, "file:///etc/passwd", "", 1);
        links[0].Ready();
        pages.Poll();
        pages.Navigate(0, "javascript:alert(1)");
        pages.Navigate(0, "chrome://settings");
        links[0].Events.Enqueue(L("blocked", 1, "data:text/html,x"));
        links[0].Events.Enqueue(L("blocked", 1, "FILE:///srv/x"));
        pages.Poll();
        pages.Navigate(0, "HTTPS://h/ok");
        var sent = links[0].Sent;
        Assert.That(sent.Single(s => s.StartsWith("open\t", StringComparison.Ordinal)), Does.EndWith("\tabout:blank"));
        Assert.That(sent.Where(s => s.StartsWith("go\t", StringComparison.Ordinal)), Is.EqualTo(new[] { L("go", 1, "HTTPS://h/ok") }));
        Assert.That(external, Is.SupersetOf(new[] { "file:///etc/passwd", "javascript:alert(1)", "chrome://settings" }));
    }

    [Test]
    public void TheSystemBrowserOpensOnAClickAtMostOnceASecondPerPage()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Ready();
        links[0].Events.Enqueue(L("popup", 1, "http://x/script", 0));
        links[0].Events.Enqueue(L("blocked", 1, "http://x/redirect", 0));
        for (int i = 0; i < 20; i++) links[0].Events.Enqueue(L("popup", 1, "http://x/" + i, 1));
        pages.Poll();
        Assert.That(external, Is.EqualTo(new[] { "http://x/0" }), "no gesture: nothing; a burst: the first only");
    }

    [Test]
    public void TypingInAPageHoldsTheHotkeysUntilItsFieldLosesTheFocusOrItCloses()
    {
        pages.Open(0, "http://h/a", "", 1);
        pages.Open(1, "http://h/b", "", 1);
        links[0].Ready();
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.False);
        links[0].Events.Enqueue(L("edit", 1, 1));
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.True, "an editable node has the focus");
        Assert.That(pages.IsEditing(0), Is.True);
        pages.Show(0, false);
        Assert.That(pages.AnyEditing, Is.False, "the window lost the focus");
        pages.Show(0, true);
        pages.SetKeyboard(0, false);
        Assert.That(pages.AnyEditing, Is.False, "the browser takes no keys");
        pages.SetKeyboard(0, true);
        links[0].Events.Enqueue(L("edit", 1, 0));
        links[0].Events.Enqueue(L("edit", 2, 1));
        pages.Poll();
        Assert.That(pages.IsEditing(0), Is.False);
        Assert.That(pages.IsEditing(1), Is.True);
        links[0].Events.Enqueue(L("crashed", 2));
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.False, "a crashed page");
        links[0].Events.Enqueue(L("edit", 1, 1));
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.True);
        links[0].Events.Enqueue(L("closed", 1));
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.False, "the page closed");
        links[0].Events.Enqueue(L("edit", 1, 1));
        pages.Poll();
        Assert.That(pages.AnyEditing, Is.False, "a closed page's late event");
    }

    [Test]
    public void NavigationReachesTheBrowsersListener()
    {
        string heard = null;
        service.SetOnNavigate(2, u => heard = u);
        pages.Open(2, "http://h/a", "", 1);
        links[0].Ready();
        links[0].Events.Enqueue(L("nav", 1, "http://h/n"));
        links[0].Events.Enqueue(L("cursor", 1, 2));
        pages.Poll();
        Assert.That(heard, Is.EqualTo("http://h/n"));
        Assert.That(pages.CursorOf(2), Is.EqualTo(2));
    }

    [Test]
    public void LastCloseQuitsAndAnOpenAfterStartsANewRendererWithAFreshPageId()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Ready();
        pages.Poll();
        string frame = Path.Combine(dir, "f1");
        Assert.That(File.Exists(frame), Is.True);
        pages.Close(0);
        Assert.That(links[0].Sent.TakeLast(2), Is.EqualTo(new[] { L("close", 1), "quit" }));
        pages.Open(0, "http://h/b", "", 1);                 // while the old renderer quits
        Assert.That(links, Has.Count.EqualTo(1), "the cache is the old renderer's until it ends");
        links[0].Events.Enqueue(L("closed", 1));
        links[0].Exited = true;
        pages.Poll();
        Assert.That(File.Exists(frame), Is.False, "the closed page's frame file went");
        Assert.That(links[0].Disposed, Is.True);
        Assert.That(links, Has.Count.EqualTo(2));
        links[1].Ready();
        pages.Poll();
        Assert.That(links[1].Sent.Any(s => s.StartsWith("open\t2\t", StringComparison.Ordinal)), Is.True);
        Assert.That(pages.Failed, Is.False);
        Assert.That(log, Is.Empty, "a quit is not a crash");
    }

    [Test]
    public void AnOpenAndCloseWhileQuittingNeedsNoNextRenderer()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Ready();
        pages.Poll();
        pages.Close(0);
        pages.Open(0, "http://h/b", "", 1);
        pages.Close(0);
        links[0].Exited = true;
        pages.Poll();
        Assert.That(links, Has.Count.EqualTo(1));
        Assert.That(pages.Running, Is.False);
        Assert.That(Directory.GetFiles(dir), Is.Empty);
    }

    [Test]
    public void NoSandboxTurnsTheBackendOffOnceAndHandsBackTheOpenPages()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Events.Enqueue("nosandbox");
        links[0].Exited = true;
        pages.Poll();
        Assert.That(pages.Failed, Is.True);
        Assert.That(unavailable, Has.Count.EqualTo(1));
        Assert.That(unavailable[0], Is.EqualTo(new[] { (0, "http://h/a") }));
        Assert.That(log, Has.Count.EqualTo(1));
        Assert.That(Directory.GetFiles(dir), Is.Empty);
        pages.Open(0, "http://h/a", "", 1);
        pages.Poll();
        Assert.That(links, Has.Count.EqualTo(1), "no new renderer once off");
        Assert.That(log, Has.Count.EqualTo(1), "one line only");
    }

    [Test]
    public void ANotInstalledRendererTurnsTheBackendOff()
    {
        var p = new WebHostPages(service, () => null, id => Path.Combine(dir, "g" + id)) { Log = log.Add };
        int off = 0;
        p.Unavailable += _ => off++;
        p.Open(0, "http://h/a", "", 1);
        Assert.That((p.Failed, off, log.Count), Is.EqualTo((true, 1, 1)));
    }

    [Test]
    public void EndingBeforeReadyTurnsTheBackendOff()
    {
        pages.Open(0, "http://h/a", "", 1);
        links[0].Exited = true;
        pages.Poll();
        Assert.That(pages.Failed, Is.True);
    }

    [Test]
    public void CrashesDropThePagesAndTheThirdTurnsTheBackendOff()
    {
        for (int i = 0; i < WebHostPages.MaxCrashes; i++)
        {
            pages.Open(0, "http://h/a", "", 1);
            links[i].Ready();
            pages.Poll();
            links[i].Exited = true;
            pages.Poll();
            Assert.That(pages.IsOpen(0), Is.False);
            Assert.That(pages.Failed, Is.EqualTo(i == WebHostPages.MaxCrashes - 1));
        }
        Assert.That(Directory.GetFiles(dir), Is.Empty);
    }

    [Test]
    public void KeysOnlyWhenTheBrowserTakesThem()
    {
        pages.Open(2, "http://h/a", "", 1);
        links[0].Ready();
        pages.Poll();
        service.SetBrowserKeyboard(2, false);
        pages.Key(2, 0, 65, 0, 0);
        Assert.That(links[0].Sent.Any(s => s.StartsWith("key", StringComparison.Ordinal)), Is.False);
        service.SetBrowserKeyboard(2, true);
        pages.Key(2, 0, 65, 0, 2);
        pages.MouseButton(2, 5, 6, 0, false, 0, 16);
        pages.MouseWheel(2, 5, 6, 0, 120, 0);
        Assert.That(links[0].Sent.TakeLast(3), Is.EqualTo(new[]
        {
            L("key", 1, 0, 65, 0, 2), L("button", 1, 5, 6, 0, 0, 1, 16), L("wheel", 1, 5, 6, 0, 120, 0),
        }));
    }

    [Test]
    public void FramesComeThroughTheFrameFile()
    {
        pages.Open(0, "http://h/a", "", 1);
        string path = Path.Combine(dir, "f1");
        using (var host = WebFrameFileForTest(path))
        {
            var dst = new byte[4 * 4 * 4];
            Assert.That(pages.TakeFrame(0, dst, 4, 4, out _, out _), Is.False, "nothing published yet");
            var rgba = new byte[3 * 2 * 4];
            for (int i = 0; i < rgba.Length; i++) rgba[i] = (byte)(i + 1);
            host.Publish(rgba, 3, 2);
            Assert.That(pages.TakeFrame(0, dst, 4, 4, out int w, out int h), Is.True);
            Assert.That((w, h), Is.EqualTo((3, 2)));
            Assert.That(dst.AsSpan(0, 12).ToArray(), Is.EqualTo(rgba.AsSpan(0, 12).ToArray()));
            Assert.That(dst.AsSpan(16, 12).ToArray(), Is.EqualTo(rgba.AsSpan(12, 12).ToArray()), "rows land at the target stride");
            Assert.That(pages.TakeFrame(0, dst, 4, 4, out _, out _), Is.False, "taken once");
        }
    }

    [Test]
    public void APackedTakeNeedsTheFramesSize()
    {
        pages.Open(0, "http://h/a", "", 1);
        using var host = WebFrameFileForTest(Path.Combine(dir, "f1"));
        var rgba = new byte[3 * 2 * 4];
        for (int i = 0; i < rgba.Length; i++) rgba[i] = (byte)(i + 7);
        host.Publish(rgba, 3, 2);
        Assert.That(pages.PeekFrame(0, out int w, out int h), Is.True);
        Assert.That((w, h), Is.EqualTo((3, 2)));
        Assert.That(pages.TakeFrame(0, new byte[4 * 2 * 4]), Is.False, "a buffer of another size takes nothing");
        Assert.That(pages.PeekFrame(0, out _, out _), Is.True, "still there");
        var dst = new byte[rgba.Length];
        Assert.That(pages.TakeFrame(0, dst), Is.True);
        Assert.That(dst, Is.EqualTo(rgba));
        Assert.That(pages.PeekFrame(0, out _, out _), Is.False);
        host.Publish(rgba, 3, 2);
        Assert.That(pages.PeekFrame(0, out _, out _), Is.True, "the next frame after a take");
    }

    /// <summary>The renderer's side of a frame file the backend made: the same file mapped again.</summary>
    static HostFrame WebFrameFileForTest(string path) => new(path);

    sealed class HostFrame : IDisposable
    {
        readonly System.IO.MemoryMappedFiles.MemoryMappedFile map;
        readonly System.IO.MemoryMappedFiles.MemoryMappedViewAccessor view;
        public HostFrame(string path)
        {
            map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateFromFile(
                new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete), null, 0,
                System.IO.MemoryMappedFiles.MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
            view = map.CreateViewAccessor();
            Assert.That(view.ReadUInt32(0), Is.EqualTo(WebFrameFile.Magic));
        }
        public void Publish(byte[] rgba, int w, int h)
        {
            Assert.That(view.ReadUInt32(8), Is.EqualTo(view.ReadUInt32(4)), "the renderer writes only a taken frame's slot");
            view.Write(12, w);
            view.Write(16, h);
            view.WriteArray(WebFrameFile.HeaderBytes, rgba, 0, rgba.Length);
            view.Write(4, view.ReadUInt32(4) + 1);
        }
        public void Dispose() { view.Dispose(); map.Dispose(); }
    }
}
