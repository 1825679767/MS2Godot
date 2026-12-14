using System.Globalization;

namespace Ms2.Ui.Hud;

/// <summary>The line channel to one run of the page renderer process (engine/webhost): commands go out one line each, events
/// come back one line each, read on the game thread.</summary>
public interface IWebHostLink : IDisposable
{
    void Send(string line);
    /// <summary>The next event line the process wrote, if any.</summary>
    bool TryReceive(out string line);
    /// <summary>The process ended (and every line it wrote can be received).</summary>
    bool Exited { get; }
}

/// <summary>COffscreenWebBrowser::SetLoginInfo (offscreenwebbrowser.cpp:339): who the page requests say the player is, read when
/// a browser opens. Without a local player the name and guild are empty, the job is 1 and the level 0.</summary>
public readonly record struct WebLogin(long AccountId, long CharacterId, string CharacterName, int Job, int Level, long GuildId, string GuildName)
{
    public static readonly WebLogin None = new(0, 0, "", 1, 0, 0, "");
}

/// <summary>
/// The page backend over the page renderer process (COffscreenWebBrowser for each browser id, CWebBrowserService's CEF half):
/// the process starts with the first browser that opens and is told to quit when the last one closes, so Chromium runs only
/// while a page window is open (CEF starts once per process). Each open gets a renderer page id of its own, so a browser
/// id closed and opened again never meets its old page. Commands written before the process is ready (or while an old one is
/// still quitting) wait and go to the next one in order.
/// The page stays on addresses the game allowed: a navigation the renderer did not take comes back as "blocked" and goes on
/// here when the allow list takes it (IsAllowedURL), else to the system browser (OnBeforeBrowse); a new window a page asks for
/// goes to the system browser (OnBeforePopup). The system browser opens only on a click and at most once a second per page. When the renderer cannot run (no sandbox, ends before it is ready, or keeps
/// crashing) the backend turns itself off once (<see cref="Unavailable"/>) and the pages go back to the system browser.
/// </summary>
public sealed class WebHostPages : IWebPages
{
    /// <summary>SetViewSize (@0x1416123d0): a page view is at most 2048 x 1024.</summary>
    public const int MaxViewWidth = 2048, MaxViewHeight = 1024;
    /// <summary>A page opens the system browser at most once in this many milliseconds.</summary>
    public const int ExternalIntervalMs = 1000;
    /// <summary>The renderer may end this many times while pages are open before the backend turns itself off.</summary>
    public const int MaxCrashes = 3;

    readonly WebBrowserService service;
    readonly Func<IWebHostLink> start;
    readonly Func<int, string> framePath;

    /// <summary>Who the requests name (SetLoginInfo), read at each open.</summary>
    public Func<WebLogin> Login = () => WebLogin.None;
    /// <summary>FUN_1418fe1c0: the system browser opens the address.</summary>
    public Action<string> OpenExternal = _ => { };
    /// <summary>Where the backend's few lines go (one when it turns off, one per renderer end).</summary>
    public Action<string> Log = Console.WriteLine;
    /// <summary>The backend turned itself off; the pages that were open, by browser id, with the address each one last showed.</summary>
    public event Action<IReadOnlyList<(int Id, string Url)>> Unavailable;

    /// <summary>The backend turned itself off for this run of the game.</summary>
    public bool Failed { get; private set; }
    /// <summary>A renderer process is running (or starting, or quitting).</summary>
    public bool Running => link != null;

    sealed class Page
    {
        public int Id, HostId;
        public WebFrameFile Frame;
        public string Url = "";
        public int Cursor;
        public bool Crashed;
        public bool Editing;   // an editable node of the page has the focus ("edit")
        public long LastExternal = long.MinValue;   // when it last opened the system browser (Environment.TickCount64)
    }

    readonly Page[] pages = new Page[WebBrowserService.MaxBrowsers];
    readonly Dictionary<int, Page> byHost = new();
    readonly (int W, int H)[] sizes = new (int, int)[WebBrowserService.MaxBrowsers];
    readonly bool[] focused = new bool[WebBrowserService.MaxBrowsers];
    readonly bool[] keyboard = new bool[WebBrowserService.MaxBrowsers];
    int nextHostId = 1;
    int crashes;

    IWebHostLink link;
    bool ready, quitting;
    readonly List<string> waiting = new();   // for the process that is starting
    readonly List<string> next = new();      // for the one after the process that is quitting

    public WebHostPages(WebBrowserService service, Func<IWebHostLink> start, Func<int, string> framePath)
    {
        this.service = service;
        this.start = start;
        this.framePath = framePath;
        for (int i = 0; i < sizes.Length; i++) { sizes[i] = (800, 600); keyboard[i] = true; }
    }

    static bool Valid(int id) => (uint)id < WebBrowserService.MaxBrowsers;

    /// <summary>An address the page renderer may show: http, https or the empty page. Any other scheme (file:, data:,
    /// javascript:, chrome:, ...) never reaches it, in every region; the game hands such an address to the system browser,
    /// which opens only http and https too.</summary>
    public static bool WebScheme(string url) =>
        string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase)
        || Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
    static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    static string I(long v) => v.ToString(CultureInfo.InvariantCulture);

    void Send(string line)
    {
        if (quitting) next.Add(line);
        else if (link == null || !ready) waiting.Add(line);
        else link.Send(line);
    }

    void Send(string c, Page p, params object[] args)
    {
        var parts = new string[args.Length + 2];
        parts[0] = c;
        parts[1] = I(p.HostId);
        for (int i = 0; i < args.Length; i++)
            parts[i + 2] = args[i] switch { int n => I(n), long n => I(n), bool b => b ? "1" : "0", _ => Clean(args[i]?.ToString()) };
        Send(string.Join('\t', parts));
    }

    void StartProcess()
    {
        if (Failed || link != null) return;
        try { link = start(); }
        catch (Exception e) { Fail("the page renderer did not start (" + e.Message + ")"); return; }
        if (link == null) { Fail("the page renderer is not installed"); return; }
        ready = false;
        quitting = false;
    }

    /// <summary>SetLoginInfo's headers for the page's requests; the token goes on the first request only. Only in KR (region 0):
    /// OnBeforeResourceLoad (@0x141613710) adds none elsewhere, and outside KR a page may go on to any address.</summary>
    void SendLogin(Page p, string token, int windowType)
    {
        if (service.Region() != 0) return;
        var l = Login();
        Send("header", p, "X-ms2-acc-sn", l.AccountId);
        Send("header", p, "X-ms2-char-sn", l.CharacterId);
        Send("header", p, "X-ms2-char-name", l.CharacterName ?? "");
        Send("header", p, "X-ms2-char-job", l.Job);
        Send("header", p, "X-ms2-char-level", l.Level);
        Send("header", p, "X-ms2-char-world", 1);
        Send("header", p, "X-ms2-guild-sn", l.GuildId);
        Send("header", p, "X-ms2-guild-name", l.GuildName ?? "");
        Send("header", p, "X-ms2-window-type", windowType);
        if (!string.IsNullOrEmpty(token)) Send("token", p, token);
    }

    /// <summary>OpenBrowser: a new browser opens at the page with the login info; an open one takes the login info again and
    /// loads the page. Either way it is focused.</summary>
    public void Open(int id, string page, string token, int windowType)
    {
        if (Failed || !Valid(id)) return;
        string url = string.IsNullOrEmpty(page) ? "about:blank" : page;
        if (!WebScheme(url))
        {
            OpenExternal(url);
            url = "about:blank";
        }
        if (pages[id] is { } open)
        {
            SendLogin(open, token, windowType);
            Send("go", open, url);
        }
        else
        {
            if (link == null) StartProcess();
            if (Failed) return;
            var p = new Page { Id = id, HostId = nextHostId++, Url = url };
            try { p.Frame = WebFrameFile.Create(framePath(p.HostId), MaxViewWidth, MaxViewHeight); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log("web: no frame file for the page renderer (" + e.Message + ")");
                return;
            }
            pages[id] = p;
            byHost[p.HostId] = p;
            SendLogin(p, token, windowType);
            var (w, h) = sizes[id];
            Send("open", p, MaxViewWidth, MaxViewHeight, w, h, p.Frame.Path, url);
        }
        focused[id] = true;
        Send("focus", pages[id], true);
    }

    public void Navigate(int id, string url)
    {
        if (!Valid(id) || pages[id] is not { } p || string.IsNullOrEmpty(url)) return;
        if (WebScheme(url)) Send("go", p, url);
        else OpenExternal(url);
    }

    public void Command(int id, int kind)
    {
        if (Valid(id) && pages[id] is { } p && kind is >= 1 and <= 3) Send("cmd", p, kind);
    }

    public void SetWindowType(int id, int windowType)
    {
        if (Valid(id) && pages[id] is { } p && service.Region() == 0) Send("header", p, "X-ms2-window-type", windowType);
    }

    /// <summary>ShowBrowser: the page's focus follows the dialog's (SendFocusEvent).</summary>
    public void Show(int id, bool show)
    {
        if (!Valid(id)) return;
        focused[id] = show;
        if (pages[id] is { } p) Send("focus", p, show);
    }

    /// <summary>SetViewSize: at most 2048 x 1024, and at least one pixel.</summary>
    public void Resize(int id, int width, int height)
    {
        if (!Valid(id)) return;
        sizes[id] = (Math.Clamp(width, 1, MaxViewWidth), Math.Clamp(height, 1, MaxViewHeight));
        if (pages[id] is { } p) Send("size", p, sizes[id].W, sizes[id].H);
    }

    /// <summary>CloseBrowser: the page closes; with no page left the renderer quits. The frame file goes when the renderer
    /// says the page closed (or when it ends).</summary>
    public void Close(int id)
    {
        if (!Valid(id) || pages[id] is not { } p) return;
        pages[id] = null;
        focused[id] = false;
        Send("close", p);
        if (link == null || !Array.TrueForAll(pages, x => x == null)) return;
        if (quitting) next.Clear();   // every page opened since the quit closed again: no next renderer needed
        else
        {
            Send("quit");
            quitting = true;
        }
    }

    /// <summary>SetBrowserKeyboard: whether the browser takes keys (the notice's page takes none).</summary>
    public void SetKeyboard(int id, bool on) { if (Valid(id)) keyboard[id] = on; }

    /// <summary>Whether browser <paramref name="id"/> has a page open here.</summary>
    public bool IsOpen(int id) => Valid(id) && pages[id] != null;

    /// <summary>The cursor the page asks for at the mouse (cef_cursor_type_t; 0 the arrow).</summary>
    public int CursorOf(int id) => Valid(id) && pages[id] is { } p ? p.Cursor : 0;

    // ---- input (UIWebBrowserBase::vfunc_74 -> CWebBrowserService::FUN_141b78910 -> COffscreenWebBrowser) ---------------------

    public void MouseMove(int id, int x, int y, int mods) { if (Valid(id) && pages[id] is { } p) Send("mouse", p, x, y, mods); }
    public void MouseLeave(int id, int x, int y, int mods) { if (Valid(id) && pages[id] is { } p) Send("leave", p, x, y, mods); }

    /// <summary><paramref name="button"/> 0 left, 1 middle, 2 right.</summary>
    public void MouseButton(int id, int x, int y, int button, bool up, int clicks, int mods)
    {
        if (Valid(id) && pages[id] is { } p) Send("button", p, x, y, button, up, Math.Max(1, clicks), mods);
    }

    public void MouseWheel(int id, int x, int y, int dx, int dy, int mods)
    {
        if (Valid(id) && pages[id] is { } p) Send("wheel", p, x, y, dx, dy, mods);
    }

    /// <summary>OnKeyEvent: nothing while the browser takes no keys. <paramref name="type"/> 0 down, 1 up, 2 a character.</summary>
    public void Key(int id, int type, int windowsKeyCode, int character, int mods)
    {
        if (Valid(id) && keyboard[id] && pages[id] is { } p) Send("key", p, type, windowsKeyCode, character, mods);
    }

    /// <summary>The newest frame of browser <paramref name="id"/>'s page, when a new one came (see <see cref="WebFrameFile.TryTake"/>).</summary>
    public bool TakeFrame(int id, byte[] dst, int dstWidth, int dstHeight, out int width, out int height)
    {
        width = height = 0;
        return Valid(id) && pages[id] is { Frame: { } f } && f.TryTake(dst, dstWidth, dstHeight, out width, out height);
    }

    /// <summary>Whether browser <paramref name="id"/>'s page has a new frame, and its size (see <see cref="WebFrameFile.Peek"/>).</summary>
    public bool PeekFrame(int id, out int width, out int height)
    {
        width = height = 0;
        return Valid(id) && pages[id] is { Frame: { } f } && f.Peek(out width, out height);
    }

    /// <summary>The frame <see cref="PeekFrame"/> saw, packed into <paramref name="dst"/> (see <see cref="WebFrameFile.Take"/>).</summary>
    public bool TakeFrame(int id, byte[] dst) => Valid(id) && pages[id] is { Frame: { } f } && f.Take(dst);

    /// <summary>Whether browser <paramref name="id"/> is open and its dialog has the focus (ShowBrowser).</summary>
    public bool IsFocused(int id) => Valid(id) && pages[id] != null && focused[id];

    /// <summary>Whether browser <paramref name="id"/> takes keys (SetBrowserKeyboard).</summary>
    public bool TakesKeys(int id) => Valid(id) && keyboard[id];

    /// <summary>CCefMS2ClientApp::OnFocusedNodeChanged (@0x140cc03f0): an editable node of browser <paramref name="id"/>'s
    /// page has the focus, and the page takes the keys (open, focused, SetBrowserKeyboard on, not crashed).</summary>
    public bool IsEditing(int id) => Valid(id) && pages[id] is { Editing: true, Crashed: false } && focused[id] && keyboard[id];

    /// <summary>CWebBrowserService's text focus (webbrowserservice.cpp:219), which CUIService::IsTextFieldFocused reads
    /// (uiservice.cpp:1364): some page is being typed in, so the game's hotkeys stay off.</summary>
    public bool AnyEditing
    {
        get
        {
            for (int i = 0; i < pages.Length; i++) if (IsEditing(i)) return true;
            return false;
        }
    }

    // ---- events -------------------------------------------------------------------------------------------------------

    /// <summary>The renderer's events handled, on the game thread; a renderer that ended is cleaned up, and the next one starts
    /// for commands that wait for it.</summary>
    public void Poll()
    {
        if (link == null)
        {
            if (next.Count > 0 && !Failed) Restart();
            return;
        }
        while (link != null && link.TryReceive(out string line)) Handle(line);
        if (link == null || !link.Exited) return;
        while (link.TryReceive(out string line)) Handle(line);
        if (link == null) return;
        bool wasReady = ready, wasQuitting = quitting;
        link.Dispose();
        link = null;
        ready = quitting = false;
        foreach (var p in byHost.Values) if (Array.IndexOf(pages, p) < 0) p.Frame?.Dispose();
        foreach (var k in byHost.Where(kv => Array.IndexOf(pages, kv.Value) < 0).Select(kv => kv.Key).ToList()) byHost.Remove(k);
        if (!wasReady) { Fail("the page renderer ended before it was ready"); return; }
        if (!wasQuitting)
        {
            // the renderer ended with pages open: they are gone; a later open starts it again
            crashes++;
            Log("web: the page renderer ended with pages open");
            DropOpenPages();
            if (crashes >= MaxCrashes) { Fail("the page renderer ended " + crashes + " times"); return; }
        }
        if (next.Count > 0) Restart();
    }

    void Restart()
    {
        waiting.AddRange(next);
        next.Clear();
        StartProcess();
    }

    void DropOpenPages()
    {
        for (int i = 0; i < pages.Length; i++)
        {
            if (pages[i] is not { } p) continue;
            p.Frame?.Dispose();
            byHost.Remove(p.HostId);
            pages[i] = null;
        }
        waiting.Clear();
    }

    void Handle(string line)
    {
        var f = line.Split('\t');
        switch (f[0])
        {
            case "ready":
                ready = true;
                foreach (string l in waiting) link.Send(l);
                waiting.Clear();
                return;
            case "nosandbox":
                Fail("the browser sandbox cannot run here (unprivileged user namespaces are off)");
                return;
        }
        if (f.Length < 2 || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hostId)
            || !byHost.TryGetValue(hostId, out var p)) return;
        bool live = pages[p.Id] == p;
        string arg = f.Length >= 3 ? f[2] : "";
        switch (f[0])
        {
            case "nav":
                if (!live) return;
                p.Url = arg;
                service.OnNavigated(p.Id, arg);
                return;
            case "blocked":
                if (!live) return;
                if (WebScheme(arg) && service.IsAllowedUrl(arg)) Send("go", p, arg);
                else External(p, arg, f.Length >= 4 && f[3] == "1");
                return;
            case "popup":
                if (live) External(p, arg, f.Length >= 4 && f[3] == "1");
                return;
            case "cursor":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c)) p.Cursor = c;
                return;
            case "edit":
                if (live) p.Editing = arg == "1";
                return;
            case "crashed":
                p.Editing = false;
                if (live && !p.Crashed) { p.Crashed = true; Log("web: the page of browser " + p.Id + " crashed"); }
                return;
            case "error":
                Log("web: page renderer error for browser " + p.Id + ": " + arg);
                return;
            case "closed":
                if (live) pages[p.Id] = null;
                p.Frame?.Dispose();
                byHost.Remove(hostId);
                return;
        }
    }

    /// <summary>OnBeforeBrowse / OnBeforePopup's system browser: only for an address the player clicked (the renderer's user
    /// gesture flag), and at most once a second for each page, so a page script cannot open system browser windows without end
    /// (the client opens every one).</summary>
    void External(Page p, string url, bool gesture)
    {
        if (!gesture) return;
        long now = Environment.TickCount64;
        if (p.LastExternal != long.MinValue && now - p.LastExternal < ExternalIntervalMs) return;
        p.LastExternal = now;
        OpenExternal(url);
    }

    void Fail(string why)
    {
        if (Failed) return;
        Failed = true;
        Log("web: in-client pages off, " + why + "; pages open in the system browser");
        var open = new List<(int, string)>();
        for (int i = 0; i < pages.Length; i++) if (pages[i] is { } p) open.Add((i, p.Url));
        DropOpenPages();
        foreach (var p in byHost.Values) p.Frame?.Dispose();
        byHost.Clear();
        next.Clear();
        if (link != null)
        {
            try { link.Send("quit"); } catch (IOException) { } catch (ObjectDisposedException) { }
            link.Dispose();
            link = null;
        }
        ready = quitting = false;
        Unavailable?.Invoke(open);
    }

    /// <summary>The game ends: the renderer is told to quit and the frame files go.</summary>
    public void Shutdown()
    {
        if (link != null)
        {
            try { link.Send("quit"); } catch (IOException) { } catch (ObjectDisposedException) { }
            link.Dispose();
            link = null;
        }
        DropOpenPages();
        foreach (var p in byHost.Values) p.Frame?.Dispose();
        byHost.Clear();
        next.Clear();
    }
}
