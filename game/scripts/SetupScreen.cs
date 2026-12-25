using Godot;

namespace Ms2Godot;

/// <summary>
/// Main scene. When the data folder and nif.xml are configured it hands over to the field scene; otherwise it asks for the
/// client's Data folder (and for nif.xml only when neither the submodule nor the shipped copy next to the executable is
/// found, or an explicit override is invalid) and saves the choice to user://settings.cfg. Then, when the UI code for this
/// client's Gfx.m2d is not built yet, it builds it with a progress bar (<see cref="UiCode"/>), loads it and goes on.
/// </summary>
public partial class SetupScreen : Control
{
    const string NifXmlTag = "970a623";   // a master commit of niftools/nifxml; the v0.9.x releases lack types the MS2 files need
    const string NifXmlRef = "970a6238218a106daaeb89a61bcda0eeaf9d08c4";
    const string NifXmlUrl = "https://raw.githubusercontent.com/niftools/nifxml/" + NifXmlRef + "/nif.xml";
    const string NifLicenseUrl = "https://raw.githubusercontent.com/niftools/nifxml/" + NifXmlRef + "/LICENSE";
    const string NifNotice =
        "nif.xml is the niftools project's description of the NIF file format (https://github.com/niftools/nifxml). " +
        "Downloading fetches commit " + NifXmlTag + " together with the repository's LICENSE file into the game's user " +
        "folder, and their terms apply to that copy.";

    string dataDir, nifPath;
    bool showNifRow;
    Label dataLabel, nifLabel, status;
    Button start, download;
    FileDialog dirDialog, fileDialog;
    HttpRequest http;
    string pending;
    StartupBackdrop backdrop;
    CenterContainer formCenter;
    System.Threading.Tasks.Task<Ms2.UiGen.UiGenerator.Result> uiBuild;
    volatile string uiPhase = "Checking the UI code";
    string shownPhase;
    double uiFrac;

    public override void _Ready()
    {
#if MS2_TESTHOOKS
        // Check scenes on an exported build: a release template takes no scene path on the command line (production
        // builds compile path overrides out), so MS2_CHECK_SCENE=res://tests/<scene>.tscn opens that check scene in
        // place of this screen. A path with ".." is ignored: the loader simplifies res://tests/../x to res://x, which
        // would open any scene in the pack. The player export has neither this nor the scenes.
        string check = TestHooks.Env(Hook.CHECK_SCENE);
        if (!string.IsNullOrEmpty(check) && check.StartsWith("res://tests/", System.StringComparison.Ordinal)
            && !check.Contains("..", System.StringComparison.Ordinal))
        {
            // Deferred: in _Ready the root is still adding this scene, and an immediate change logs "Parent node is
            // busy adding/removing children" when it removes it.
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, check);
            return;
        }
#endif
        StartupDisplay.ApplyInEditorRun();   // the saved window from the start, under the editor binary too (no startup file there)
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (Settings.ReadableFont || Settings.TextSize > Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent)
        {
            var theme = new Theme { DefaultFontSize = Ui.UiAssets.ScaledControlSize(16) };
            if (Ui.UiAssets.ControlReadableFont() is { } rf) theme.DefaultFont = rf;
            Theme = theme;
        }
        RunFiles.Check();       // a server's own files that cannot be used: those of all servers, and the list says why
        if (Settings.Ready)
        {
            StartupBackdrop.ResetCubeClock();
            // a data folder the player has not chosen a language on asks first (LanguagePick); a normal restart goes straight on
            bool ask = GameOptions.LanguagePickNeeded;
            bool quick = QuickSetupDue();
            backdrop = new StartupBackdrop(showProgress: !ask && !quick);
            AddChild(backdrop);
            if (ask) ShowLanguagePick(() => ThenQuickSetup(() => PrepareUiCode(false)));
            else if (quick) ThenQuickSetup(() => PrepareUiCode(false));
            else CallDeferred(nameof(PrepareUiCode), false);
            return;
        }
        dataDir = Settings.CommonDataDir;       // what is chosen here is for every start
        nifPath = Settings.NifXml;
        showNifRow = Settings.BundledNifXml == null || Settings.NifProblem(nifPath) != null;

        backdrop = new StartupBackdrop(showProgress: false);
        AddChild(backdrop);

        formCenter = new CenterContainer();
        formCenter.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(formCenter);
        var panel = StartupBackdrop.MakeFormPanel();
        formCenter.AddChild(panel);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(760, 0) };
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);

        box.AddChild(new Label { Text = GameOptions.UiText("MS2Godot setup") });
        box.AddChild(new Label { Text = GameOptions.UiText("MS2Godot contains no game data. Point it at your own MapleStory 2 client."), AutowrapMode = TextServer.AutowrapMode.WordSmart });

        box.AddChild(new Label { Text = showNifRow
            ? GameOptions.UiText("1. The client's Data folder (the one holding Xml.m2d and Resource/Model):")
            : GameOptions.UiText("The client's Data folder (the one holding Xml.m2d and Resource/Model):") });
        var row1 = new HBoxContainer();
        dataLabel = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
        var b1 = new Button { Text = GameOptions.UiText("Choose folder...") };
        b1.Pressed += () => dirDialog.PopupCenteredRatio(0.7f);
        row1.AddChild(dataLabel); row1.AddChild(b1);
        box.AddChild(row1);

        if (showNifRow)
        {
            box.AddChild(new Label { Text = GameOptions.UiText("2. nif.xml (the NIF format description the model reader uses):") });
            box.AddChild(new Label { Text = GameOptions.ChineseUi ? $"nif.xml 由 niftools 提供（https://github.com/niftools/nifxml）。下载将把版本 {NifXmlTag} 及其 LICENSE 文件保存到游戏用户目录，使用时请遵守对应许可。" : NifNotice, AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.75f) });
            var row2 = new HBoxContainer();
            nifLabel = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
            download = new Button { Text = (GameOptions.ChineseUi ? "下载 " : "Download ") + NifXmlTag };
            download.Pressed += StartDownload;
            var b2 = new Button { Text = GameOptions.UiText("Choose local file...") };
            b2.Pressed += () => fileDialog.PopupCenteredRatio(0.7f);
            row2.AddChild(nifLabel); row2.AddChild(download); row2.AddChild(b2);
            box.AddChild(row2);
        }

        status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(status);
        start = new Button { Text = GameOptions.UiText("Start"), Disabled = true };
        start.Pressed += OnStart;
        box.AddChild(start);

        // the platform's own file dialog where it has one, Godot's otherwise
        dirDialog = Settings.DataFolderDialog();
        dirDialog.DirSelected += d => { dataDir = d; Refresh(); };
        AddChild(dirDialog);
        if (showNifRow)
        {
            fileDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Title = "nif.xml", Filters = new[] { "*.xml ; XML" } };
            fileDialog.FileSelected += f => { nifPath = f; Refresh(); };
            AddChild(fileDialog);
            http = new HttpRequest();
            AddChild(http);
            http.RequestCompleted += OnHttp;
        }
        Refresh();
    }

    void Refresh()
    {
        var dp = Ms2.Ui.Launch.GameFolder.Problem(dataDir) is { } key ? Ms2.Ui.Launch.LaunchText.Of(key, chinese: GameOptions.ChineseUi) : null;
        var np = GameOptions.UiText(Settings.NifProblem(nifPath));
        dataLabel.Text = string.IsNullOrEmpty(dataDir) ? GameOptions.UiText("(not set)") : dataDir;
        if (nifLabel != null) nifLabel.Text = string.IsNullOrEmpty(nifPath) ? GameOptions.UiText("(not set)") : nifPath;
        if (pending == null) status.Text = dp != null ? (GameOptions.ChineseUi ? "数据目录：" : "Data folder: ") + dp : np != null ? "nif.xml: " + np : GameOptions.UiText("Ready.");
        start.Disabled = dp != null || np != null;
        if (download != null) download.Disabled = pending != null;
    }

    void StartDownload()
    {
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("user://nifxml"));
        pending = "nif";
        status.Text = GameOptions.UiText("Downloading nif.xml...");
        Refresh();
        var err = http.Request(NifXmlUrl);
        if (err != Error.Ok) { pending = null; status.Text = (GameOptions.ChineseUi ? "无法开始下载：" : "Download failed to start: ") + err; Refresh(); }
    }

    void OnHttp(long result, long code, string[] headers, byte[] body)
    {
        if (result != (long)HttpRequest.Result.Success || code != 200)
        {
            status.Text = GameOptions.ChineseUi ? $"下载失败（错误 {result}，HTTP {code}），请改用“选择本地文件”。" : $"Download failed (result {result}, HTTP {code}). Use \"Choose local file\" instead.";
            pending = null; Refresh(); return;
        }
        if (pending == "nif")
        {
            using (var f = Godot.FileAccess.Open(Settings.DownloadedNifXml, Godot.FileAccess.ModeFlags.Write)) f.StoreBuffer(body);
            pending = "license";
            if (http.Request(NifLicenseUrl) != Error.Ok) OnHttp((long)HttpRequest.Result.Success, 200, headers, System.Array.Empty<byte>());
            return;
        }
        if (body.Length > 0)
            using (var f = Godot.FileAccess.Open("user://nifxml/LICENSE", Godot.FileAccess.ModeFlags.Write)) f.StoreBuffer(body);
        pending = null;
        nifPath = ProjectSettings.GlobalizePath(Settings.DownloadedNifXml);
        Refresh();
    }

    void OnStart()
    {
        bool hadSettings = Godot.FileAccess.FileExists(Settings.UserConfig);
        bool hadGameOption = System.IO.File.Exists(GameOptions.FilePath);
        var err = Settings.Save(dataDir, showNifRow ? nifPath : null);
        if (err != Error.Ok) { status.Text = (GameOptions.ChineseUi ? "无法保存设置：" : "Could not save the settings: ") + err; return; }
        if (!hadSettings)
        {
            Settings.SaveQuickSetupState(Ms2.Ui.QuickSetupPlan.StateAfterStart(hadSettings, Settings.QuickSetupState));
            Settings.SaveNewsSeen(Ms2.Ui.Launch.WhatsNew.Newest);   // a new install has nothing that is new to it
        }
        if (DisplayServer.GetName() != "headless" && !Engine.IsEmbeddedInEditor())
        {
            int scr = GetWindow()?.CurrentScreen ?? -1;
            if (scr < 0 || scr >= DisplayServer.GetScreenCount()) scr = ScreenMode.Screen;
            var desk = DisplayServer.ScreenGetSize(scr);
            Settings.ApplyFirstRunUiScale(desk.X, desk.Y, DisplayServer.ScreenGetScale(scr),
                hasGameOptionFile: hadGameOption, hasSettingsFile: hadSettings);
        }
        GameOptions.Load();
        // the environment overrides the file; nothing to do for it here
        if (formCenter != null) { formCenter.QueueFree(); formCenter = null; }
        if (dirDialog != null) { dirDialog.QueueFree(); dirDialog = null; }
        if (fileDialog != null) { fileDialog.QueueFree(); fileDialog = null; }
        if (http != null) { http.QueueFree(); http = null; }
        if (GameOptions.LanguagePickNeeded) ShowLanguagePick(() => ThenQuickSetup(() => PrepareUiCode(true)));
        else ThenQuickSetup(() => PrepareUiCode(true));
    }

    /// <summary>Whether the first-run quick setup opens before login (pending, and a display to show it on).</summary>
    static bool QuickSetupDue() =>
        DisplayServer.GetName() != "headless" && Ms2.Ui.QuickSetupPlan.ShouldShow(Settings.QuickSetupState);

    /// <summary>The first-run quick setup when it is due, then <paramref name="next"/>; else <paramref name="next"/> at once.</summary>
    static void ThenQuickSetup(System.Action next)
    {
        if (!QuickSetupDue()) { next(); return; }
        Ui.QuickSetup.Open(next);
    }

    /// <summary>The language pick over the backdrop; the choice is saved with the data set (GameOptions.ConfirmLanguage), then <paramref name="next"/>.</summary>
    void ShowLanguagePick(System.Action next)
    {
        Control pick = null;
        pick = LanguagePick.Build(GameOptions.OfferedLanguages, GameOptions.PreselectedLanguage, lang =>
        {
            GameOptions.ConfirmLanguage(lang);
            pick.QueueFree();
            next();
        });
        AddChild(pick);
    }

    /// <summary>
    /// The UI code of this client: loaded when built, else built now on a worker thread (translating every UI movie's
    /// ActionScript and compiling it takes about 20 seconds). A failed build is logged and the game goes on: the movies
    /// then run in the interpreter. <paramref name="setup"/> (the player's start here, or a client whose UI code is not
    /// built: the first launch after an install) checks every cache file's body; a launch reads only their headers.
    /// </summary>
    void PrepareUiCode(bool setup)
    {
        var data = Settings.DataDir;
        var nif = Settings.NifXml;
        var navDir = ProjectSettings.GlobalizePath("user://navmesh");
        var servers = new UiCode.ServerFolders(Settings.ServerListPath, Settings.CommonDataDir);
        if (backdrop == null)
        {
            backdrop = new StartupBackdrop(showProgress: true);
            AddChild(backdrop);
        }
        backdrop.ShowProgress(GameOptions.UiText("Building the UI from your client's movies (first launch with this client)..."), indeterminate: false);
        shownPhase = null;
        Ms2.Formats.Pack.PackSet packs = null;
        DataCache.QuestConfig quests = null;
        // the archives' index files (2 MB) decide the entry lists a session reads: hashed again at every setup, so a changed
        // index never opens with an old list (the archives themselves are hashed again before a build reads them)
        try { foreach (var a in Ms2.Formats.Pack.PackIndex.Archives(data)) UiCode.Stamps.Hash(System.IO.Path.Combine(data, a + ".m2h"), reread: true); }
        catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { GD.PushWarning("table cache: " + e.Message); }
        try { packs = Ms2.Formats.Pack.PackSet.Shared(data); quests = DataCache.QuestConfig.Current(packs); }
        catch (System.Exception e) { GD.PushWarning("table cache: " + e.Message); }
        backdrop.SetTipPacks(packs);
        // the worker makes no engine call: the per-install folder and the build folders are read here, its log lines go
        // through EngineCalls
        _ = UiCode.RootPath;
        _ = Precompiled.AssemblyDirs();
        // the npc animation bake's threads: one per core but one, as many as the free memory holds (a bake holds its
        // model's clips while it runs), read here with the nif spec (engine calls)
        bool bakeNpcs = Settings.BakedNpcAnimation && packs != null;
        bool bakePcs = Settings.BakedRemoteAnimation && packs != null;
        var spec = bakeNpcs || bakePcs ? ModelBuilder.SharedSpec(nif) : null;
        var lampSpec = packs != null ? spec ?? ModelBuilder.SharedSpec(nif) : null;
        int bakeThreads = BakeThreads(OS.GetMemoryInfo());
        uiBuild = System.Threading.Tasks.Task.Run(() =>
        {
            void progress(string phase, double f) { uiPhase = phase; uiFrac = f; }
            Ms2.Formats.Cache.CacheStore.CheckBodies = setup || !UiCode.Built(data);
            try
            {
            Ms2.UiGen.UiGenerator.Result r = null;
            // a build that fails (a full disk, a file another running game holds) leaves the rest of the setup to run
            try { r = UiCode.Built(data) ? null : UiCode.Build(data, servers, progress); }
            catch (System.Exception e) { EngineCalls.Warn("UI code build failed: " + e.GetBaseException().Message); }
            // its machine code, compiled ahead of time for this machine, so no dialog's first open waits for the JIT
            if (UiCode.Built(data))
            {
                uiPhase = "Compiling the UI code for this machine";
                double? s = Precompiled.Compile(UiCode.DllPath(data));
                if (s >= 0) EngineCalls.Print($"UI code precompiled in {s:F1} s");
            }
            // the client tables the UI reads, parsed once per install (after the code: a new code key starts a new folder)
            uiPhase = "Building the UI tables";
            try
            {
                double s = UiCode.BuildTables(data);
                if (s >= 0) EngineCalls.Print($"UI tables built: additional effects in {s:F1} s");
            }
            catch (System.Exception e) { EngineCalls.Warn("UI tables build failed: " + e.Message); }
            // the client's tables the field and HUD read, once per install (UiCode.Prune keeps them with their client)
            if (packs != null)
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var built = DataCache.Build(packs, quests, progress);
                    if (built.Count > 0) { EngineCalls.Print($"table cache built: {string.Join(", ", built)} in {sw.Elapsed.TotalSeconds:F1} s"); if (r == null) UiCode.Prune(data, servers); }
                    else if (Ui.PerfLog.On) EngineCalls.Print($"table cache: all current, checked in {sw.Elapsed.TotalMilliseconds:F0} ms");
                }
                catch (System.Exception e) { EngineCalls.Warn("table cache build failed: " + e.GetBaseException().Message); }
            // the npc models' baked animation (Settings.BakedNpcAnimation), once per install: else each model's first
            // spawn bakes it while the field plays
            if (bakeNpcs)
                try
                {
                    var rep = NpcBakes.BuildAll(packs, spec, bakeThreads, f => progress("Baking the npc animations", f));
                    if (rep.Baked > 0 || rep.Failed > 0)
                        EngineCalls.Print($"npc bakes built: {rep.Baked} models ({rep.Refused} refused, {rep.Failed} failed, {rep.Current} current), {rep.Bytes / 1048576.0:F0} MB in {rep.Seconds:F1} s on {rep.Threads} threads");
                    else if (Ui.PerfLog.On) EngineCalls.Print($"npc bakes: all {rep.Current} current, checked in {rep.Seconds * 1000:F1} ms{(rep.Stamped ? " (stamp)" : "")}");
                }
                catch (System.Exception e) { EngineCalls.Warn("npc bake build failed: " + e.GetBaseException().Message); }
            // the other players' bodies' first bake (Settings.BakedRemoteAnimation), once per install: else a fresh install's
            // first field with other players bakes it while it plays
            if (bakePcs)
                try
                {
                    uiPhase = "Baking the player animations";
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int n = Net.RemoteBakes.BuildAll(packs, spec);
                    if (n == 0 && Ui.PerfLog.On) EngineCalls.Print($"pc bakes: current, checked in {sw.Elapsed.TotalMilliseconds:F1} ms");
                }
                catch (System.Exception e) { EngineCalls.Warn("pc bake build failed: " + e.GetBaseException().Message); }
            // the lamp models' heads and sights (LampHeads), once per install: else each field with the day and night cycle
            // reads its lamps' emission and faces while it loads (Settings.DayNight can be turned on at any time, so always)
            if (packs != null)
                try
                {
                    // the phase first: the file's key hashes the map, texture and effect archives before any model is read
                    progress("Reading the lamps", 0);
                    var rep = LampHeads.BuildAll(packs, lampSpec, System.Math.Max(1, System.Environment.ProcessorCount - 1), f => progress("Reading the lamps", f));
                    if (!rep.Current)
                        EngineCalls.Print($"lamp heads built: {rep.Read} models ({rep.Failed} failed), {rep.Bytes / 1024.0:F0} KB in {rep.Seconds:F1} s on {rep.Threads} threads");
                    else if (Ui.PerfLog.On) EngineCalls.Print($"lamp heads: all {rep.Held} current, checked in {rep.Seconds * 1000:F1} ms");
                }
                catch (System.Exception e) { EngineCalls.Warn("lamp head build failed: " + e.GetBaseException().Message); }
            // the start field's navmesh, once per install (NavConfig.Version): else the first session builds it while it plays
            if (packs != null)
                try
                {
                    uiPhase = "Building the start field's navigation";
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    long b0 = System.GC.GetTotalAllocatedBytes();
                    double s = NavDebug.BuildStart(packs, nif, navDir);
                    if (s >= 0) EngineCalls.Print($"navmesh {Field.StartField} built in {s:F1} s");
                    else if (Ui.PerfLog.On) EngineCalls.Print($"navmesh {Field.StartField}: current, checked in {sw.Elapsed.TotalMilliseconds:F1} ms, {(System.GC.GetTotalAllocatedBytes() - b0) >> 10} KB allocated");
                }
                catch (System.Exception e) { EngineCalls.Warn("navmesh build failed: " + e.GetBaseException().Message); }
            try { UiCode.NoteUse(data, servers); }
            catch (System.Exception e) { EngineCalls.Warn("per-install files: the folder's use is not noted: " + e.GetType().Name); }
            return r;
            }
            finally { Ms2.Formats.Cache.CacheStore.CheckBodies = false; }
        });
        SetProcess(true);
    }

    /// <summary>The setup bake's worker threads: every core but one, at most one per 768 MB of the free memory
    /// (<paramref name="mem"/>: OS.GetMemoryInfo; a bake holds its model's clips and frames while it runs, the biggest
    /// bosses ~260 MB, the mean ~23 MB; the whole data peaked at 1.3 GB on 6 threads and 2.0-2.4 GB on 31, so the share
    /// is wide), at least one.</summary>
    internal static int BakeThreads(Godot.Collections.Dictionary mem)
    {
        long free = mem.TryGetValue("available", out var v) ? v.AsInt64() : -1;
        int cores = System.Math.Max(1, System.Environment.ProcessorCount - 1);
        return free <= 0 ? System.Math.Min(cores, 4) : (int)System.Math.Clamp(free / (768L << 20), 1, cores);
    }

    public override void _Process(double delta)
    {
        if (uiBuild == null) return;
        if (!uiBuild.IsCompleted)
        {
            backdrop.SetProgress(uiFrac);
            string phase = uiPhase;
            if (!ReferenceEquals(phase, shownPhase))
            {
                shownPhase = phase;
                backdrop.SetPhase(GameOptions.UiText(phase) + (GameOptions.ChineseUi ? "…" : "..."));
            }
            return;
        }
        var task = uiBuild;
        uiBuild = null;
        if (task.IsFaulted) GD.PushWarning("UI code build failed: " + task.Exception?.GetBaseException().Message);
        else if (task.Result is { } r)
        {
            GD.Print($"UI code built: {r.Bodies} bodies, {r.Distinct} distinct, {r.MoviesAllCompiled}/{r.MoviesWithCode} movies, " +
                     $"{r.DllBytes / 1048576.0:F1} MB, read {r.ReadSeconds:F1} s, translate {r.TranslateSeconds:F1} s, compile {r.CompileSeconds:F1} s" +
                     FallbackText(r));
            foreach (var e in r.Errors) GD.PushWarning("UI code: " + e);
        }
        UiCode.Load(Settings.DataDir);
        if (!PipelineWarmup.Start(GetTree(), NextScene)) Continue();   // the pipelines of the first field, once per install
    }

    /// <summary>The bodies built as version 3, by reason, for the build line (once, when the UI build finishes).</summary>
    static string FallbackText(Ms2.UiGen.UiGenerator.Result r)
    {
        if (r.Fallbacks.Count == 0) return "";
        var sb = new System.Text.StringBuilder("; as version 3: ");
        foreach (var f in r.Fallbacks) sb.Append(sb.Length > 16 ? ", " : "").Append(f.Key).Append(' ').Append(f.Value);
        return sb.ToString();
    }

    /// <summary>To the game flow (the launcher); a census run (tools/perfgate/census.sh) goes to the offline field instead,
    /// with no login and no connection.</summary>
#if MS2_TESTHOOKS
    static string NextScene => Tests.GpuCensus.Active ? "res://ui/hud.tscn" : "res://flow/flow.tscn";
#else
    const string NextScene = "res://flow/flow.tscn";
#endif
    void Continue() => GetTree().ChangeSceneToFile(NextScene);
}
