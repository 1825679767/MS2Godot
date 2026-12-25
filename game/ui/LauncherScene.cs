using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Launch;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>
/// MS2Godot's own page before the login: the saved login servers, or single player (the offline flow). The client has no such page;
/// this one is drawn with its art over the backdrop the login screen shows next. The list is user://servers.json. What the page does
/// is in <see cref="ServerBrowser"/>, how it looks in a <see cref="ServerPage"/>: a window on a desktop, a full page on a phone, and
/// plain controls when the packs lack the art or cannot be read.
/// Args after `--`: --launcher-shots DIR saves the empty list, a two-entry list and the add dialog, then quits.
/// </summary>
public partial class LauncherScene : Control, ILanguageScene
{
    /// <summary>Single player was pressed: the flow starts the offline client.</summary>
    public static event Action SinglePlayer;
    /// <summary>A saved server is to be connected to: the flow starts the live mode against its address.</summary>
    public static event Action<string, int> Connect;

    static readonly Color Ground = new("14181f");

    ServerBrowser servers;
    UiAssets assets;
    Prepared art;
    ServerPage page;
    Control behind;
    MovieClipNode background;
    ServerLogo logo;
    LoginBackground.Measure backgroundSize;
    FrontEndOptions options;
    bool plain;             // the art cannot be used
    bool made;              // a page was made with it

    internal ServerBrowser Servers => servers;
    internal ServerPage Page => page;
    /// <summary>The options dialog of this page, null until it was opened.</summary>
    public FrontEndOptions Options => options;

    /// <summary>Asks a server whether it answers; a check puts its own answers here before the scene enters the tree.</summary>
    internal Func<string, int, CancellationToken, Task<ServerAnswer>> Probe = ServerProbe.Ask;

    // ---- what is read before the page comes

    /// <summary>What the page needs of the client's data, being read on workers. The window's art is null on a phone, whose page has its own.</summary>
    sealed record Prepared(UiAssets Assets, bool Phone, Task<Backdrop> Backdrop, Task<NativeWindowArt> Window, Task<NativeWindowArt> Boxes, Task<NativeWindowArt> Logo);
    /// <summary>The backdrop's movie, and its atlases on their way.</summary>
    sealed record Backdrop(UiMovie Movie, UiAssets.AtlasReads Reads);
    static Prepared ahead;

    /// <summary>Starts reading what the page draws, for a start that goes to it: the screen's other layers load meanwhile.</summary>
    internal static void Prepare()
    {
        if (ahead != null || string.IsNullOrEmpty(Settings.DataDir)) return;
        try
        {
            var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
            AtlasCache.ReadsCache(assets.Packs);        // opens the cache here, before the workers read in it
            string movie = Flow.GameFlow.SelectedLoginBgDay is { Length: > 0 } url ? LoginBackground.MovieName(url) : null;
            var backdrop = movie == null ? null : Task.Run(() => { var m = new UiMovie(assets, movie); return new Backdrop(m, assets.ReadAtlases(m.AtlasFiles(), movie)); });
            var window = ((SceneTree)Engine.GetMainLoop()).Root;
            bool phone = PhoneUi.Chosen(window);
            assets.ReadTextFonts();
            Task.Run(CompileBackdrop);
            Task.Run(phone ? CompilePhone : CompileDesktop);
            if (phone) PhoneUi.Start(assets, window, ServerPhoneWindow.Width);
            ahead = new Prepared(assets, phone, backdrop, phone ? null : NativeWindowArt.StartPage(assets, ServerCanvas.Movie, ServerCanvas.Ask),
                phone ? null : NativeWindowArt.StartPage(assets, ServerCanvas.BoxMovie, ServerCanvas.AskBoxes),
                phone ? null : NativeWindowArt.StartPage(assets, ServerLogo.Movie, ServerLogo.Ask));
        }
        catch (Exception e) { GD.PushWarning("launcher: the client's data cannot be opened: " + e.Message); }
    }

    // the first of the client's movies and of the native windows is drawn here, so their code is compiled here first
    static void CompileBackdrop() => CodeAhead.Compile(typeof(UiMovie), typeof(UiScope), typeof(UiBuilder), typeof(MovieClipNode), typeof(ShapeDraw), typeof(ShapeNode), typeof(LoginBackground));
    static void CompileDesktop() => CodeAhead.Compile(typeof(ServerCanvas), typeof(NativeWindowCanvas), typeof(TextPainter), typeof(TextNode), typeof(GlyphShadow), typeof(ShapedGlyphs), typeof(FauxStyle), typeof(DrawLayer), typeof(NativePictures), typeof(NativePicture), typeof(PaintStyle),
        typeof(ServerWindow), typeof(ServerBrowser), typeof(LauncherScene), typeof(ServerDesktopPage), typeof(ServerFields), typeof(ServerLogo));
    static void CompilePhone() => CodeAhead.Compile(typeof(ServerPhonePage), typeof(ServerPhoneWindow), typeof(PhonePainter), typeof(PhoneInk), typeof(PhoneArt), typeof(PhoneKit), typeof(PhoneWindow), typeof(NativeWindowCanvas), typeof(TextPainter), typeof(TextNode), typeof(GlyphShadow), typeof(ShapedGlyphs), typeof(FauxStyle), typeof(DrawLayer), typeof(NativePictures),
        typeof(NativePicture), typeof(PaintStyle), typeof(ServerBrowser), typeof(LauncherScene), typeof(ServerFields));

    static Prepared Take()
    {
        Prepare();
        var a = ahead;
        ahead = null;
        return a;
    }

    /// <summary>What the page read stays until the login screen has it: that one shows the same backdrop.</summary>
    static UiAssets left;
    internal static UiAssets TakeAssets(PackSet packs)
    {
        var a = left;
        left = null;
        return a != null && a.Packs == packs && a.Language == GameOptions.StringLanguage ? a : null;
    }

    // ---- the scene

    public override void _EnterTree()
    {
        LobbyLayout.UseWindowPixels(this);
        UiScale.SetOptionScale(1f);     // as the login screen
    }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        RenderingServer.SetDefaultClearColor(Ground);
        SetProcess(false);
        behind = new Control { Name = "Behind", MouseFilter = MouseFilterEnum.Ignore };
        behind.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(behind);

        string path = ProjectSettings.GlobalizePath("user://" + ServerList.DefaultFileName);
        servers = new ServerBrowser(ServerList.Load(path), path)
        {
            Streaming = () => Settings.StreamerMode, Probe = Probe,
            Connecting = (host, port) => Connect?.Invoke(host, port),
            SinglePlayer = () => SinglePlayer?.Invoke(),
            Quitting = () => GetTree().Quit(0),
            LoadedFiles = () => Settings.DataDir, CommonFiles = () => Settings.CommonDataDir, LoadedGame = LoadedGame, PickFiles = PickFiles,
            Restart = (server, folder) => RunFiles.Restart(GetTree(), server, folder), EndFor = (server, folder) => RunFiles.End(GetTree(), server, folder),
            NotSaved = why => GD.PushWarning("launcher: the server list is not saved: " + why),
        };
        art = Take();
        assets = art?.Assets;
        plain = art == null;
        Func<string, string> strings = plain ? null : assets.Str;
        bool chinese = (assets?.Language ?? GameOptions.StringLanguage) == "cn";
        servers.Text = key => LaunchText.Of(key, strings, chinese);
        if (!plain) servers.Options = OpenOptions;
        if (RunFiles.TakeProblem() is { } problem) servers.FilesFailed(problem);
        BuildPage();
        _ = AddBackdrop();
        servers.Refresh();

        StreamerModeBadge.Ensure(this);
        if (Settings.UpdateCheck) AddChild(new UpdateNoticeBanner { Name = "UpdateNoticeBanner" });
        Settings.StreamerModeChanged += OnStreamerModeChanged;
        GetViewport().SizeChanged += QueueRelayout;
        UiScale.Changed += QueueRelayout;
        // whether a pad is on stands in the options, whose defaults are in the packs: the page works without them
        try { FrontEndPadWatch.Attach(this); }
        catch (Exception e) { GD.PushWarning("launcher: no pad: " + e.Message); }
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.LAUNCHER_SHOTS) shotDir = args[i + 1];
        if (shotDir != null) { DirAccess.MakeDirRecursiveAbsolute(shotDir); _ = ShotScript(); }
    }

    public override void _ExitTree()
    {
        Settings.StreamerModeChanged -= OnStreamerModeChanged;
        GetViewport().SizeChanged -= QueueRelayout;
        UiScale.Changed -= QueueRelayout;
        servers.Close();
        if (logo == null && art?.Logo is { IsCompletedSuccessfully: true } unused) unused.Result.EndReads();     // no room for it
        left = assets;
    }

    // ---- the looks

    /// <summary>The page in the look for this screen; the plain one when the art of the others is not whole.</summary>
    void BuildPage()
    {
        if (page != null) { RemoveChild(page); page.QueueFree(); page = null; }
        if (!plain)
        {
            try { page = MakePage(); }
            catch (Exception e) { GD.PushWarning($"launcher: drawn without the client's art ({e.Message})"); }
        }
        if (page == null)
        {
            plain = true;
            behind.Visible = false;
            page = new ServerPlainPage(servers);
        }
        if (options is { IsOpen: true }) page.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        AddChild(page);
        MoveChild(page, 1);
        PlaceLogo();
    }

    ServerPage MakePage()
    {
        var window = GetWindow();
        // the first page takes the answer it was prepared for: asking the display again waits for the picture being shown (25 ms)
        bool phone = made ? PhoneUi.Chosen(window) : art.Phone;
        made = true;
        if (phone && PhoneUi.For(assets, window, ServerPhoneWindow.Width) is { } set) return new ServerPhonePage(servers, assets, set, Missing);
        var main = NativeWindowArt.Finish(art.Window, assets, ServerCanvas.Movie, ServerCanvas.Ask);
        var boxes = NativeWindowArt.Finish(art.Boxes, assets, ServerCanvas.BoxMovie, ServerCanvas.AskBoxes);
        if ((main.Pictures.Broken ?? boxes.Pictures.Broken) is { } what) throw new System.IO.FileNotFoundException(what);
        return new ServerDesktopPage(servers, assets, main, boxes, Missing);
    }

    /// <summary>A picture turned out to be missing when it was drawn.</summary>
    internal void Missing(string what)
    {
        if (plain || !IsInstanceValid(this) || !IsInsideTree()) return;
        GD.PushWarning($"launcher: drawn without the client's art ({what})");
        plain = true;
        BuildPage();
    }

    /// <summary>
    /// The backdrop the login screen shows next, without its opening clouds: that one still brings them. Its nodes and textures take
    /// the main thread 50 to 100 ms, so the page is drawn first and the backdrop comes up behind it.
    /// </summary>
    async Task AddBackdrop()
    {
        if (art?.Backdrop is not { } reading) { BackdropDone = true; return; }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        try
        {
            var backdrop = await reading;
            if (IsInstanceValid(this) && IsInsideTree() && !plain) ShowBackdrop(backdrop.Movie);
            UiAssets.DropAtlasReads(backdrop.Reads);
        }
        catch (Exception e) { GD.PushWarning("launcher backdrop: " + e.Message); }
        BackdropDone = true;
    }

    /// <summary>The backdrop stands, or there is none; for the checks.</summary>
    internal bool BackdropDone { get; private set; }

    void ShowBackdrop(UiMovie movie)
    {
        background = movie.BuildRoot();
        backgroundSize = LoginBackground.Measured(background);
        LoginBackground.Fit(background, ScreenMode.PixelSize(GetWindow()), backgroundSize);
        behind.AddChild(background);
        behind.MoveChild(background, 0);        // the logo stands on it
        LoginBackground.Rest(background, !Settings.ReduceUiMotion);
        if (Settings.ReduceUiMotion) return;
        var cover = new ColorRect { Color = Ground, MouseFilter = MouseFilterEnum.Ignore };
        cover.SetAnchorsPreset(LayoutPreset.FullRect);
        behind.AddChild(cover);
        behind.MoveChild(cover, 1);
        var fade = cover.CreateTween();
        fade.TweenProperty(cover, "color:a", 0f, FadeSeconds);
        fade.TweenCallback(Callable.From(cover.QueueFree));
    }

    const float FadeSeconds = 0.25f;

    void PlaceLogo()
    {
        var room = page.LogoRoom;
        if (plain || room.Size == Vector2.Zero) { if (logo != null) logo.Visible = false; return; }
        if (logo == null)
        {
            try
            {
                logo = new ServerLogo(NativeWindowArt.Finish(art.Logo, assets, ServerLogo.Movie, ServerLogo.Ask));
                behind.AddChild(logo);
            }
            catch (Exception e) { GD.PushWarning("launcher logo: " + e.Message); logo = null; return; }
        }
        logo.Visible = !logo.Empty;
        if (logo.Visible) logo.Place(room);
    }

    bool relayoutQueued;
    void QueueRelayout()
    {
        if (relayoutQueued) return;
        relayoutQueued = true;
        CallDeferred(MethodName.Relayout);
    }

    void Relayout()
    {
        relayoutQueued = false;
        if (!IsInsideTree()) return;
        if (background != null) LoginBackground.Fit(background, ScreenMode.PixelSize(GetWindow()), backgroundSize);
        // a page for fingers is made for one size of the screen
        if (!plain && (page is ServerPhonePage || PhoneUi.Chosen(GetWindow()))) { BuildPage(); return; }
        page.Relayout();
        PlaceLogo();
    }

    void OnStreamerModeChanged(bool on)
    {
        servers.StreamingChanged();
        page.StreamingChanged();
    }

    // ---- the servers' own game files

    /// <summary>The version of the loaded files, when they can be read.</summary>
    static ServerKind LoadedGame()
    {
        try { return GameFolder.KindOf(PackSet.Shared(Settings.DataDir)); }
        catch (Exception) { return ServerKind.Unknown; }
    }

    FileDialog folders;

    void PickFiles()
    {
        if (folders != null) return;
        folders = Settings.DataFolderDialog();
        folders.DirSelected += dir => { PickDone(); servers.ChoseFiles(dir); };
        folders.Canceled += PickDone;
        AddChild(folders);
        folders.PopupCenteredRatio(0.7f);
    }

    void PickDone()
    {
        if (folders == null) return;
        folders.QueueFree();
        folders = null;
    }

    // ---- options, language

    int textSize;

    void OpenOptions()
    {
        if (options == null) AddChild(options = new FrontEndOptions(assets, Flow.GameFlow.SceneIdFor(Flow.GameFlow.State.Login)));
        try { options.Open(); }
        catch (Exception e)     // the art is damaged: a dialog open by half would keep the page's keys
        {
            GD.PushWarning("launcher: the options cannot be drawn: " + e.Message);
            options.QueueFree();
            options = null;
            return;
        }
        // The server page covers the viewport and consumes GUI clicks before the
        // options movie receives _UnhandledInput. Keep it drawn but non-interactive.
        page.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        textSize = Settings.TextSize;
        SetProcess(true);
    }

    /// <summary>Runs while the options are open: a text size or an interface option saved there shows at once.</summary>
    public override void _Process(double delta)
    {
        bool phone = !plain && PhoneUi.Chosen(GetWindow());
        if (textSize != Settings.TextSize || !plain && phone != page is ServerPhonePage) { textSize = Settings.TextSize; if (phone == page is ServerPhonePage) Relayout(); else BuildPage(); }
        if (!options.IsOpen)
        {
            page.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
            SetProcess(false);
        }
    }

    public void ReloadForLanguage()
    {
        if (IsInstanceValid(this) && IsInsideTree()) GetTree().ReloadCurrentScene();
    }

    public bool LanguageReloadHeld => servers.Question != ServerAsk.None || ILanguageScene.Held(options);

    // ---- keys

    /// <summary>Something else over the page has the keys: the options, the choice of a folder, a message box.</summary>
    bool Covered => options is { IsOpen: true } || folders != null || Ms2.Ui.Hud.MessageBoxQueue.Current() != null;

    public override void _Input(InputEvent e)
    {
        FrontEndPadWatch.OnInput(this, e);
        if (e is not InputEventKey { Pressed: true } key || Covered || !page.Pressed(key)) return;
        if (IsInsideTree()) GetViewport().SetInputAsHandled();
    }

    /// <summary>A device's back button (<see cref="PhoneWindows"/>): one step (with the keyboard up that is the keyboard), and on the page itself the question whether to quit. False
    /// when something over the page is to take it.</summary>
    internal bool GoBack()
    {
        if (servers == null || !IsInsideTree() || Covered) return false;
        if (TouchDisplay.Keyboard(GetViewport()) > 0f && GetViewport().GuiGetFocusOwner() is LineEdit field) field.ReleaseFocus();
        else servers.Back();
        return true;
    }

    // ---- scripted shots

    string shotDir;

    async Task ShotScript()
    {
        await Until(() => BackdropDone, 600);
        await Frames(30);
        Shot("01_launcher_empty.png");
        // both addresses are reserved for documentation and tests, so no run ever reaches a real server
        AddServer("Test range A", "192.0.2.1:6553");
        AddServer("Test range B", "198.51.100.7:6553");
        await Until(() => servers.Pending == 0, 900);
        await Frames(5);
        Shot("02_launcher_two_servers.png");
        servers.AskAdd();
        await Frames(5);
        Shot("03_launcher_add.png");
        GetTree().Quit(0);
    }

    void AddServer(string name, string address)
    {
        servers.AskAdd();
        (servers.NameText, servers.AddressText) = (name, address);
        servers.Yes();
    }

    // wall-clock waits (LiveWait): the counts are frames at 60 a second, whatever the frame rate is
    Task Frames(int n) => LiveWait.Frames(GetTree(), n);

    Task Until(Func<bool> done, int maxFrames) => LiveWait.Until(GetTree(), done, maxFrames);

    void Shot(string file)
    {
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, file));
        GD.Print("launcher: shot " + file);
    }
}
