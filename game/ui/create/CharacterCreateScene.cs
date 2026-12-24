using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Look;
using Ms2Godot.World;
using Ms2Godot.Ui.Contracts;
using Ms2.Ui;

namespace Ms2Godot.Ui.Create;

/// <summary>
/// Character creation as CSceneStateMulti runs it, without a server.
/// Job pick: the lobby select field with the character list dimmed behind uicharactercreateselectdialog, run as the
/// client's own movie with UICharacterCreateSelectDialog's C++ side (<see cref="CharacterCreateSelectController"/>).
/// Create: SelectCreateJob loads the job's create map (table/lobbyfield.xml createMap, e.g. the "Character" xblock),
/// the camera is the field's Camera0 entity, the preview character stands at SpawnPointPC0 in its idle pose, dressed
/// by CreateLook, and uicharactercreatedialog runs on top as the client's own movie with UICharacterCreateDialog's C++
/// side (<see cref="CharacterCreateController"/>). Create asks for the name (a STAND-IN box: uimessagebox has no movie
/// port yet) and builds the CharacterManagement request.
/// A change of field reloads this scene (the page, job and gender carry over in static state).
/// User args (after --): --page select|create, --job CODE, --gender male|female, --hair INDEX (the hair clicked in the scripted run), --shots DIR (scripted shots, then quit), --drag-shots with it (the shots drag, turn and size a makeup and a hair instead).
/// </summary>
public partial class CharacterCreateScene : LobbyFieldScene
{
    enum Page { Select, Create }

    static Page page = Page.Select;
    static int job, gender = -1;
    static bool argsRead;
    static int hairIndex = 1;
    static readonly Random rng = new();

    // ---- entry and exit (the game flow's API; stable) ----

    /// <summary>The outgoing field frame to crossfade out over the new create/select field (set by GameFlow or SwitchTo).</summary>
    public static ImageTexture EnterFrom;
    const double CrossfadeSeconds = 0.4;
    bool switching;

    /// <summary>The scene file the flow changes to.</summary>
    public const string ScenePath = "res://ui/charcreate.tscn";

    /// <summary>
    /// Fired once when the player confirms a name that passes the client's check: the CharacterManagement create
    /// request and its encoded bytes (opcode first). Nothing is sent; the flow sends it and changes scene on the answer.
    /// Static because the scene reloads itself between the job page and the create page.
    /// </summary>
    public static event Action<Ms2.Net.Packets.CreateCharacter, byte[]> CharacterCreated;

    /// <summary>Fired when the player leaves creation from the job page (its back button): return to the character list.</summary>
    public static event Action Cancelled;

    /// <summary>
    /// Opens character creation at the job page (UICharacterCreateSelectDialog), with <paramref name="startJob"/> selected
    /// (0: the table's start job). Clears the page, job and gender a previous visit left; command line args are not read.
    /// </summary>
    public static Error Enter(SceneTree tree, int startJob = 0)
    {
        page = Page.Select; job = startJob; gender = -1; argsRead = true;
        return tree.ChangeSceneToFile(ScenePath);
    }

    /// <summary>Scripted runs: the page's Create, then the name typed into the box and OK.</summary>
    public static void ConfirmScripted(string name)
    {
        if (current?.create is not { } c) return;
        c.OnCallback("OnCreate", Array.Empty<object>());
        current.SubmitName(name);
    }
    /// <summary>Scripted runs: the look page's Create (OnCreate), which opens the name box.</summary>
    public static void OpenNameBoxScripted() => current?.create?.OnCallback("OnCreate", Array.Empty<object>());
    /// <summary>Scripted runs: the job page's Create button for its selected job (onClickCreate), which opens the look page.</summary>
    public static void PickJobScripted() { if (current?.select != null && page == Page.Select) current.ClickCreate(); }
    /// <summary>Scripted runs: the job page's tab of <paramref name="jobCode"/> (10 the Knight), as a click on it; false when
    /// the page is not up or has no such job.</summary>
    public static bool PickJobTabScripted(int jobCode)
    {
        if (current?.select == null || page != Page.Select) return false;
        int i = current.select.Jobs.FindIndex(j => j.JobCode == jobCode);
        if (i < 0) return false;
        current.ClickTab(i);
        return true;
    }
    /// <summary>Scripted runs: the job codes of the page's enabled tabs, in tab order (empty when the job page is not up).</summary>
    public static int[] EnabledJobCodesScripted() =>
        current?.select == null || page != Page.Select ? Array.Empty<int>() : current.select.Jobs.Where(j => j.Enabled).Select(j => j.JobCode).ToArray();
    /// <summary>Scripted runs: the job the job page shows now (0 when the page is not up).</summary>
    public static int ShownJobScripted => current?.select != null && page == Page.Select ? current.select.ShownJob : 0;
    /// <summary>Scripted runs: the job page's back button (CharacterCreateSelectDialog.onClickPrev), as a click on it.</summary>
    public static void ClickPrevScripted() { if (page == Page.Select && current?.selectDialog?.Host is { } h) h.Invoke(h.Entity, "onClickPrev", (object)null); }
    public static bool OnCreatePage => current != null && page == Page.Create && current.create?.State == 1;
    /// <summary>Scripted runs: the job the look page creates (SelectCreateJob's job; 0 when the look page is not up).</summary>
    public static int CreateJobScripted => current != null && page == Page.Create ? job : 0;
    /// <summary>
    /// The server refused the request (UICharacterCreateDialog::OnCreateCharacterAnswer, uicameraeditdialog.cpp:1608):
    /// failCreate and state 1 (the page takes input again). The text of a name refusal goes under the open name box's input
    /// (UIMessageBox::UpdateErrorMessage) and the box stays; any other refusal closes the box (FUN_14151f200 with no box
    /// queued, messageboxqueue.cpp:47) and returns false: the flow shows the text in a message box.
    /// </summary>
    public static bool CreateFailed(int kind, string text)
    {
        if (current?.create is not { } c) return false;
        c.CreateRefused();
        if (Ms2Godot.Net.CreateRefusalText.InNameBox(kind)) { MessageBoxLayer.Instance?.Controller.UpdateErrorMessage(text); return true; }
        ClosePrompt();
        return false;
    }

    static CharacterCreateScene current;
    public override void _EnterTree()
    {
        base._EnterTree(); LobbyLayout.UseWindowPixels(this); UiScale.SetLobby(true); FrontEndPadWatch.Attach(this); current = this;
        if (Net.LiveSession.Instance is { } session) (lobbySession = session).LobbyMap.Changed += OnLobbyMapChanged;
    }
    public override void _ExitTree()
    {
        if (current == this) current = null;
        if (lobbySession != null) lobbySession.LobbyMap.Changed -= OnLobbyMapChanged;
        lobbySession = null;
        LeavePartDrag();
        if (layer != null)
        {
            GetViewport().SizeChanged -= QueueRelayout;
            UiScale.Changed -= QueueRelayout;
        }
        // the create pages' art is not kept past the scene
        assets?.ReleaseKeptAtlases();
        base._ExitTree();
    }

    PackSet uiPacks;
    CreateTables tables;
    UiAssets assets;
    CanvasLayer layer;
    /// <summary>uicharacterlistdialog behind the job page.</summary>
    MovieDialog listDialog;
    /// <summary>uicharactercreateselectdialog, its C++ side and the picture of its job preview VideoPlayer.</summary>
    MovieDialog selectDialog;
    CharacterCreateSelectController select;
    MovieVideo selectVideo;
    /// <summary>uicharactercreatedialog, its C++ side and the picture of the open category's guide VideoPlayer.</summary>
    MovieDialog createDialog;
    CharacterCreateController create;
    MovieVideo createVideo;
    ModelBuilder builder;
    FieldMap map;
    string shotDir;
    Vector2I? resizeTo;
    int frame;

    protected override string FieldNameFor(string defaultName)
    {
        var args = TestHooks.Args();
        if (!argsRead)
        {
            argsRead = true;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == Flag.PAGE) page = args[i + 1] == "create" ? Page.Create : Page.Select;
                if (args[i] == Flag.JOB && int.TryParse(args[i + 1], out int j)) job = j;
                if (args[i] == Flag.HAIR && int.TryParse(args[i + 1], out int h)) hairIndex = h;
                if (args[i] == Flag.GENDER) gender = args[i + 1].StartsWith("m", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            }
        }
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == Flag.SHOTS) shotDir = args[i + 1];
            if (args[i] == Flag.RESIZE && args[i + 1].Split('x') is [var w, var h] && int.TryParse(w, out int rw) && int.TryParse(h, out int rh)) resizeTo = new Vector2I(rw, rh);
        }
        dragShots = Flag.DRAG_SHOTS != null && Array.IndexOf(args, Flag.DRAG_SHOTS) >= 0;
        if (string.IsNullOrEmpty(Settings.DataDir)) return defaultName;
        uiPacks = PackSet.Shared(Settings.DataDir);
        tables = new CreateTables(uiPacks);
        if (job == 0 && page == Page.Create)
        {
            // the create page opened by itself (--page create): the job page's start job (FUN_140f30150)
            var t = new CharacterCreateSelectController { Rng = rng };
            t.Load(uiPacks, new UiAssets(uiPacks).Language);
            job = t.PickJob();
        }
        if (gender < 0) gender = rng.Next(2);
        mapId = PageMap();
        return tables.XBlockOf(mapId) ?? defaultName;
    }

    /// <summary>The field of the page: the lobby map first (CSceneStateMulti::GetLobbyMap), else the job's create map on the create
    /// page (EnterCreateMode, scenestatemulti.cpp:817) or the select map on the job page (EnterSelectMode, :807).</summary>
    int PageMap() => CharacterListScene.LobbyMapOr(uiPacks, tables, page == Page.Create ? tables.CreateMap(job) : tables.SelectMap(1));

    int mapId;
    Net.LiveSession lobbySession;

    /// <summary>CSceneStateMulti::OnGameEventChanged (@0x14174ffb0, scenestatemulti.cpp:839): a LobbyMap event came or went, the
    /// mode enters itself again; the field is loaded again when the map it picks is another one.</summary>
    void OnLobbyMapChanged()
    {
        if (tables == null || !IsInsideTree() || PageMap() == mapId) return;
        Callable.From(() => SwitchTo(page)).CallDeferred();
    }

    protected override void OnFieldBuilt(ModelBuilder builder, FieldMap map, string fieldName)
    {
        this.builder = builder; this.map = map; fieldXBlock = fieldName;
        PlaceLobby(map);
        GD.Print($"character create: {page} page, field {fieldName}, job {job}, gender {gender}");

        assets = new UiAssets(packs);
        layer = new CanvasLayer { Name = "UI" };
        AddChild(layer);
        if (page == Page.Select) BuildSelect();
        else BuildCreate();
        var fade = AddCrossfade(EnterFrom);
        EnterFrom = null;
        if (fade != null) StartCrossfade(fade);
        // the client sizes every movie to the back buffer: on a window resize the open dialogs align again
        // (UIDialog::vfunc_43 -> alignment), as on the login screen and the character list
        GetViewport().SizeChanged += QueueRelayout;
        UiScale.Changed += QueueRelayout;
    }

    TextureRect AddCrossfade(ImageTexture from)
    {
        if (from == null) return null;
        var top = new CanvasLayer { Name = "Crossfade", Layer = layer.Layer - 1 };
        var rect = new TextureRect
        {
            Texture = from, Size = GetViewport().GetVisibleRect().Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);     // it follows the window's size
        top.AddChild(rect);
        AddChild(top);
        return rect;
    }

    async void StartCrossfade(TextureRect fade)
    {
        await DrawnFrame.Next(GetTree());
        if (!IsInstanceValid(this) || !IsInsideTree() || !IsInstanceValid(fade)) return;
        var tween = CreateTween();
        tween.TweenProperty(fade, "modulate:a", 0f, CrossfadeSeconds);
        tween.TweenCallback(Callable.From(fade.GetParent().QueueFree));
    }

    bool relayoutQueued;
    void QueueRelayout()
    {
        if (relayoutQueued) return;
        relayoutQueued = true;
        CallDeferred(MethodName.Relayout);
    }

    /// <summary>The open page built again at the new window's UI scale, in the state the player left it.</summary>
    void Relayout()
    {
        relayoutQueued = false;
        if (!IsInsideTree()) return;
        var window = Screen().Window;
        // the job page's movies align again in place (UIDialog::vfunc_43 -> alignment), as on the character list
        listDialog?.Relayout(window);
        selectDialog?.Relayout(window);
        createDialog?.Relayout(window);
        guideMovieDialog?.Relayout(window);
    }

    /// <summary>The window in pixels (LobbyLayout.UseWindowPixels), its UI scale and movie stage (LobbyLayout).</summary>
    (Vector2 Window, float U, Vector2 Stage) Screen()
    {
        var window = GetViewport().GetVisibleRect().Size;
        return (window, UiScale.For(window), UiScale.MovieStage(window));
    }

    // ---- job pick ----

    /// <summary>
    /// The job page: the character list behind it as the select scene left it, then uicharactercreateselectdialog
    /// (OnLoadComplete -> initData, which plays the page's popup). Its answers: OnEndPopdown after onClickCreate is
    /// CSceneStateMulti::SelectCreateJob (the create page on the job's create map); after onClickPrev the flow goes back
    /// to the character list.
    /// </summary>
    void BuildSelect()
    {
        var window = Screen().Window;
        // the character list stays behind, dimmed by the job page's m_fullBg
        try
        {
            // the select scene's dialog as it was when the job page opened over it (UICharacterListDialog::OnEndPopdown
            // 0x620001c -> SelectCreateJob): the flow's characters, at the popup's end, taking no input
            var list = CharacterListScene.NewController(assets, uiPacks ?? packs, new LobbyCharacterData(packs, assets.Language), Flow.Session.List());
            list.KeepRow = Flow.Session.SelectedIndex;
            listDialog = CharacterListScene.OpenList(assets, list, window);
            listDialog.Step(CharacterListScene.PopupFrames);
            list.SetInput(false);
            layer.AddChild(listDialog);
        }
        catch (Exception ex) { GD.PushWarning("character list: " + ex.Message); }

        select = new CharacterCreateSelectController { Rng = rng, KeepJob = job };
        select.Load(uiPacks ?? packs, assets.Language);
        select.SelectCreateJob += j => { job = j; gender = rng.Next(2); SwitchTo(Page.Create); };
        select.PlayMusic += cue => WithAudio(a => a.PlayBgm(cue));
        select.PlayVoice += voice => WithAudio(a => PlayJobVoice(a, voice));
        select.StopMusic += () => WithAudio(a => a.PlayMapBgm(FieldAudio.FieldBgm(packs, fieldXBlock)));
        select.Closed += () =>
        {
            GD.Print("job pick: back to the character list");
            if (Audio is { } a && IsInstanceValid(a)) a.CarryVoice(jobVoice);   // the list is on the same map: the line goes on
            Cancelled?.Invoke();
        };
        selectDialog = new MovieDialog(assets, select, StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))), window);
        layer.AddChild(selectDialog);
        selectVideo = new MovieVideo(selectDialog, uiPacks ?? packs, () =>
            selectDialog.Host.Get(selectDialog.Host.Entity, "m_content") is { } content ? selectDialog.Host.Get(content, "m_moviePlayer") : null);
        selectDialog.AddChild(selectVideo);
    }

    string fieldXBlock;

    /// <summary>The page's sounds on the field's audio. The page opens (and shows its first job) while the field is still built:
    /// the field's audio starts right after with the field's own music, so the job's follows it at the frame's end.</summary>
    void WithAudio(Action<FieldAudio> play)
    {
        if (Audio != null) { play(Audio); return; }
        Callable.From(() => { if (IsInstanceValid(this) && IsInsideTree() && Audio is { } a && IsInstanceValid(a)) play(a); }).CallDeferred();
    }

    /// <summary>The job's spoken line. The client places it at the world's origin and moves its listener with the camera's target
    /// only (CSoundService, soundservice.cpp:978); with no target on this screen (inferred: nothing here sets one) the listener is
    /// still at the origin too. Here the listener is the camera then, so the line is at the camera: full volume, as there.</summary>
    void PlayJobVoice(FieldAudio a, string voice)
    {
        var cam = GetViewport()?.GetCamera3D();
        // PlayVoiceAt starts nothing with "mute all" on (NpcTalk.PlayVoiceAt): the line does not come in when the option goes off
        jobVoice = GameOptions.Current.SoundOption.MuteAll ? 0 : a.PlayEventVoice(voice, cam?.GlobalPosition ?? Vector3.Zero, 0, 1, cam);
    }

    int jobVoice;
    /// <summary>Scripted runs: the scene's audio, the voice of the job line said last (0 for none), and the shown job's row.</summary>
    public static (FieldAudio Audio, int Voice, CharacterCreateSelectController.Job Job) JobSoundScripted =>
        (current?.Audio, current?.jobVoice ?? 0, current?.select?.Jobs.Find(j => j.JobCode == current.select.ShownJob));

    /// <summary>The page's Create button (CharacterCreateSelectContent.onClickCreate), as a click on it.</summary>
    void ClickCreate()
    {
        if (selectDialog?.Host is { } h && h.Get(h.Entity, "m_content") is { } content) h.Invoke(content, "onClickCreate", (object)null);
    }

    /// <summary>The tab renderers of m_tab and m_tab2 (CLIK ButtonBar), in arrTab order: even indices in m_tab when there are more than six.</summary>
    List<object> Tabs()
    {
        var tabs = new List<object>();
        if (selectDialog?.Host is not { } h || h.Get(h.Entity, "m_content") is not { } content) return tabs;
        var bars = new[] { h.Get(content, "m_tab"), h.Get(content, "m_tab2") };
        var lists = bars.Select(b => Renderers(h, b)).ToArray();
        bool two = lists[0].Count > 0;
        for (int i = 0; i < select.Jobs.Count; i++)
        {
            var l = two ? lists[i % 2] : lists[1];
            int k = two ? i / 2 : i;
            if (k < l.Count) tabs.Add(l[k]);
        }
        return tabs;
    }

    static List<object> Renderers(UiHost h, object bar)
    {
        var r = new List<object>();
        if (bar == null) return r;
        int n = (int)Ms2.Avm2.Rt.ToNumber(h.Get(h.Get(bar, "dataProvider"), "length"));
        for (int i = 0; i < n; i++) r.Add(h.Invoke(bar, "getButtonAt", i));
        return r;
    }

    /// <summary>The tab of arrTab index <paramref name="index"/>, clicked through the mouse.</summary>
    void ClickTab(int index)
    {
        var tabs = Tabs();
        if (index < 0 || index >= tabs.Count || tabs[index] is not Ms2.Avm2.Flash.AsDisplayObject t) return;
        var b = t.GetBounds(null);
        float s = UiScale.For(Screen().Window);
        ClickAt(UiScale.MovieOrigin + new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2)) * s);
    }

    /// <summary>The tab next to the selected one in the same bar (tabs alternate between the two bars): for the shots.</summary>
    int NeighbourTab()
    {
        int i = Math.Max(0, select.Jobs.FindIndex(j => j.JobCode == select.ShownJob));
        return i >= 2 ? i - 2 : i + 2;
    }

    int padCategory;

    /// <summary>Pad navigation on the job pick page: steps to the previous or next enabled job tab.</summary>
    public bool PadStepJob(int delta)
    {
        if (page != Page.Select || select == null || select.Jobs.Count == 0 || delta == 0) return false;
        int cur = select.Jobs.FindIndex(j => j.JobCode == select.ShownJob);
        int dir = delta > 0 ? 1 : -1;
        int n = select.Jobs.Count;
        int start = cur < 0 ? 0 : cur;
        for (int step = 1; step <= n; step++)
        {
            int idx = (start + dir * step + n) % n;
            if (!select.Jobs[idx].Enabled) continue;
            if (idx == cur) return false;
            ClickTab(idx);
            return true;
        }
        return false;
    }

    /// <summary>Pad Confirm on the job pick page: advances to the character customization page.</summary>
    public void PadConfirm()
    {
        if (page == Page.Select && select != null) ClickCreate();
    }

    /// <summary>Pad Cancel on character create: returns to character select from job pick, or to job pick from customize.</summary>
    public void PadCancel()
    {
        if (page == Page.Select) ClickPrevScripted();
        else if (page == Page.Create && create?.State == 1) create.OnCallback("OnSceneLobbySelect", Array.Empty<object>());
    }

    /// <summary>Pad navigation on the customization page: cycles the 7 appearance categories (0..6).</summary>
    public bool PadStepCategory(int delta)
    {
        if (page != Page.Create || create?.State != 1 || createDialog?.Host == null || delta == 0) return false;
        int next = FrontEndPad.StepCategoryIndex(create.Category, padCategory, delta, 7);
        padCategory = next;
        ClickCategory(next);
        return true;
    }

    // ---- create ----

    /// <summary>
    /// The create page: the preview actor (CSceneStateMulti::FUN_14174ec40 on the map's load: a random gender's look with the
    /// job outfit's select rows), then uicharactercreatedialog (OnLoadComplete -> initData; the movie pops up after
    /// buildCurrentItems). Its OnEndPopdown goes back to the job page (0x4c8: the select scene, then the job pick reopens).
    /// </summary>
    void BuildCreate()
    {
        var window = Screen().Window;
        var look = new CreateLook(packs, ColorPalettes.Of(packs), assets.Language) { Rng = rng };
        look.Create(gender, job, true);
        create = new CharacterCreateController
        {
            Look = look,
            Server = Flow.Session.ServerInfo(assets),
            NoCharacters = Flow.Session.List().Count == 0,
            // GetStringCommon: stringcommon.xml (the UI's korflash table has none of the s_char_err keys)
            Common = new GameStrings(assets.Packs, assets.Language).Common(),
            CheckName = CheckName,
        };
        create.ActorReplaced += () => { newActor = true; pose.Exit(); };
        SetUpPartDrag();
        create.LookChanged += RebuildPreview;
        create.NameAsked += OpenPrompt;
        create.NameError += m => MessageBoxLayer.Instance?.Controller.UpdateErrorMessage(m);   // UIMessageBox::UpdateErrorMessage
        create.CreateRequested += Created;
        create.Back += () => SwitchTo(Page.Select);
        create.GuideAsked += OpenGuideMovie;   // OpenDialog(0x4ea7)
        RebuildPreview();
        createDialog = new MovieDialog(assets, create, StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))), window);
        layer.AddChild(createDialog);
        // CustomOption.playMovie: the open category's m_custom VideoPlayer (in m_moviedummy)
        createVideo = new MovieVideo(createDialog, uiPacks ?? packs, () =>
            CurrentContent() is { } content && createDialog.Host.Get(content, "m_custom") is Ms2.Avm2.AsObject custom
                ? createDialog.Host.Get(custom, "m_moviePlayer") : null);
        createDialog.AddChild(createVideo);
    }

    /// <summary>The next preview is a new character (the first one, a job, gender or random change): it is not turned.</summary>
    bool newActor = true;

    void RebuildPreview()
    {
        if (create == null) return;
        gender = create.Look.Gender;
        try
        {
            var (visual, anim) = create.Look.Build(builder);
            ShowPreview(visual, anim, keepTurn: !newActor);
            newActor = false;
            PreviewDressed();
        }
        catch (Exception ex) { GD.PushWarning("preview: " + ex.Message); }
    }

    /// <summary>OnCreate: the client's name box in the message box layer (FUN_140d73e40(10, 1), callback FUN_1418e7790).</summary>
    void OpenPrompt()
    {
        MessageBoxLayer.Ensure(this);
        Flow.FrontEndBoxes.NameBox(text => create.SubmitName(text));
    }

    /// <summary>FUN_14151f200: the shown box (the name box) closes.</summary>
    static void ClosePrompt() => Ms2.Ui.Hud.MessageBoxQueue.Next();

    /// <summary>Scripted runs: the name as the box's OK would pass it.</summary>
    void SubmitName(string name) => create.SubmitName(name);

    /// <summary>Scripted runs: the server's refusal of the sent request, as the flow passes it on.</summary>
    void RefuseScripted(int kind)
    {
        string text = Ms2Godot.Net.CreateRefusalText.For(kind, "Tester01", create.Common);
        bool inBox = CreateFailed(kind, text);
        GD.Print($"create shots: refusal {kind}: state {create.State}, in the name box {inBox}, box open {MessageBoxLayer.Instance?.Shown == true}, text \"{text}\"");
    }

    void Created(Ms2.Net.Packets.CreateCharacter packet)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)packet.Op);
        packet.Write(w);
        var bytes = w.ToArray();
        GD.Print($"create request: {packet.Op} {bytes.Length} bytes, gender {packet.Gender}, job {packet.JobGroup}, name \"{packet.Name}\", " +
                 $"items {string.Join(" ", Ms2.Net.Packets.CreateCharacter.DecodeItems(packet.Items).Select(i => $"{i.Slot}:{i.Id}/{i.Color.Index}"))}");
        CharacterCreated?.Invoke(packet, bytes);
    }

    Ms2.Formats.Text.BanTextChecker nameChecker;

    /// <summary>FUN_141276a30: the client's text checker (BanTextChecker.CheckCharacterName); null when the name passes.</summary>
    string CheckName(string name)
    {
        nameChecker ??= Ms2.Formats.Text.BanTextChecker.FromPacks(assets.Packs, assets.Language);
        return nameChecker.CheckCharacterName(name, out var message) == 0 ? null : message;
    }

    /// <summary>A page on another field: capture the outgoing 3D field for a smooth crossfade, then reload the scene.</summary>
    async void SwitchTo(Page next)
    {
        if (switching) return;
        switching = true;
        var image = await CharacterListScene.CaptureField(this);
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        EnterFrom = image != null ? ImageTexture.CreateFromImage(image) : null;
        page = next;
        CallDeferred(MethodName.Reload);
    }

    void Reload()
    {
        GetTree().ReloadCurrentScene();
    }

    public override void _Input(InputEvent e)
    {
        FrontEndPadWatch.OnInput(this, e);
        if (partDragHost != null) AvatarDragHost.Feed(partDragHost.Input, e);   // a release under a box counts too; a box starts no drag
        if (MessageBoxLayer.Instance?.Drawn == true) return;   // a shown box takes the keys (UIMessageBox::vfunc_13)
        if (GuideMovieShown)
        {
            // UIIGuideMovieDialog (modal) takes the keys: Esc (vfunc_69 -> onEscapeKey) and Enter (vfunc_13, key 0x1c)
            if (e is InputEventKey { Pressed: true, Echo: false } gk && (gk.Keycode == Key.Escape && guideMovie.EscapeKey() || gk.Keycode == Key.Enter && guideMovie.TakesKey(0x1c)))
                GetViewport().SetInputAsHandled();
            return;
        }
        // UICharacterCreateDialog::vfunc_13: Enter (key 0x1c) while the page takes input -> onEnterKey; the job page's Enter
        // does nothing (CharacterCreateSelectDialog.onEnterKey returns)
        var vp = GetViewport();   // taken before the dispatch, which can change the scene
        if (page == Page.Select && select != null && e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && select.EscapeKey())
        {
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
            return;
        }
        if (create != null) TurnPreviewInput(e);   // GitHub issue #54: UICharacterCreateDialog's m_pCamera (UICameraEditDialog) turns the preview; the job page has none
        if (e is InputEventKey { Pressed: true, Echo: false } k && k.Keycode == Key.Enter && MovieDialog.IsViewShown(createDialog) && create?.OnEnterKey() == true)
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    // ---- scripted shots ----

    void ClickAt(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        create?.Update();
        blend.Tick(PreviewAnim, (float)delta);
        if (shotDir == null) return;
        frame++;
        if (resizeTo is { } to) { ResizeShots(to); return; }
        if (dragShots && page == Page.Create) { DragShots(); return; }
        if (page == Page.Select)
        {
            if (frame == 45) Save("create_jobselect.png");
            if (frame == 46) ClickTab(NeighbourTab());   // the selected tab's neighbour in its bar, through the mouse
            if (frame == 75) Save("create_jobselect_clicked.png");
            if (frame == 160) { var p = selectVideo?.Player; Save("create_jobselect_video.png"); GD.Print($"job video {p?.MovieName}: {p?.Video?.Width}x{p?.Video?.Height} at {p?.Video?.FrameRate} fps, t {p?.Time:F2} s"); }
            if (frame == 161) ClickCreate();
        }
        else
        {
            // the guide video's first frame decoded before a shot (scripted runs only)
            if (frame is 59 or 89 or 349 or 399) { createVideo?.Sync(); createVideo?.Player.ShowFirstFrame(); }
            if (frame == 60) Save($"create_page_{job}.png");
            if (frame == 60) _ = SaveProfileShot($"create_profile_{job}.png");
            if (frame == 61) { var hair = Renderer("m_editItemList", hairIndex); ClickObj(hair); }
            if (frame == 66) ClickObj(Renderer("m_colorList", 3));
            if (frame == 90) { Save($"create_hair_{job}.png"); }
            if (frame == 91) ClickObj(Content(create.Look.Gender == 0 ? "m_female" : "m_male"));
            if (frame == 120) Save($"create_gender_{job}.png");
            if (frame == 121) ClickObj(Content("m_random"));
            if (frame == 150) Save($"create_random_{job}.png");
            for (int c = 1; c < 7; c++)
            {
                if (frame == 150 + c * 20) ClickCategory(c);
                if (frame == 150 + c * 20 + 19) Save($"create_category{c}_{job}.png");
            }
            if (frame == 300) { ClickCategory(2); }
            if (frame == 320) { PickEditable(); }
            if (frame == 350) Save($"create_custom_makeup_{job}.png");
            if (frame == 351) ClickCategory(0);
            if (frame == 371) PickEditable();
            if (frame == 400) Save($"create_custom_hair_{job}.png");
            if (frame == 401) ClickObj(Content("m_create"));
            if (frame == 420) { Save($"create_name_prompt_{job}.png"); SubmitName("Tester01"); }
            // the answer refusing the request: a name refusal (kind 1) keeps the box with its error; another kind (6) closes it
            if (frame == 425) RefuseScripted(1);
            if (frame == 430) Save($"create_name_refused_{job}.png");
            if (frame == 431) RefuseScripted(6);
            if (frame == 440) Save($"create_refused_closed_{job}.png");
            if (frame == 450) { packs.Dispose(); GetTree().Quit(0); }
        }
    }

    /// <summary>
    /// --resize WxH: the page in a changed state (job page: the neighbour tab clicked; create page: the makeup category with
    /// an editable item and its option panel open, and the name box open), one shot, then the window resized and a second shot.
    /// </summary>
    void ResizeShots(Vector2I to)
    {
        string name = page == Page.Select ? "create_jobselect" : $"create_page_{job}";
        if (frame == 45)
        {
            if (page == Page.Select) ClickTab(NeighbourTab());
            else ClickCategory(2);
        }
        if (frame == 65 && page == Page.Create) PickEditable();
        if (frame == 80 && page == Page.Create) ClickObj(Content("m_create"));
        if (frame == 90) Save($"{name}_before.png");
        if (frame == 91) GetWindow().Size = to;
        if (frame == 150) { Save($"{name}_resized_{to.X}x{to.Y}.png"); packs.Dispose(); GetTree().Quit(0); }
    }

    // ---- the create movie's objects, for the scripted shots ----

    /// <summary>The open category's CharacterCreateContent (m_content.m_page.getCurrentContent()), or null.</summary>
    Ms2.Avm2.AsObject CurrentContent()
    {
        var h = createDialog?.Host;
        if (h?.Entity == null || h.Get(h.Get(h.Entity, "m_content"), "m_page") is not Ms2.Avm2.AsObject page) return null;
        return h.Invoke(page, "getCurrentContent") as Ms2.Avm2.AsObject;
    }

    object Content(string child)
    {
        var h = createDialog.Host;
        return h.Get(h.Get(h.Entity, "m_content"), child);
    }

    /// <summary>The renderer of the open category's list (m_editItemList or m_colorList) at <paramref name="index"/>.</summary>
    object Renderer(string list, int index)
    {
        var h = createDialog.Host;
        var content = CurrentContent();
        return content == null ? null : h.Invoke(h.Get(content, list), "getRendererAt", index);
    }

    /// <summary>A click at the middle of a movie display object.</summary>
    void ClickObj(object o)
    {
        if (o is not Ms2.Avm2.Flash.AsDisplayObject d) { GD.Print("create shots: nothing to click"); return; }
        var b = d.GetBounds(null);
        float s = UiScale.For(Screen().Window);
        ClickAt(UiScale.MovieOrigin + new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2)) * s);
    }

    /// <summary>The category button <paramref name="index"/> of m_page (its ButtonGroup), clicked.</summary>
    void ClickCategory(int index)
    {
        var h = createDialog.Host;
        var group = h.Get(h.Get(h.Get(h.Entity, "m_content"), "m_page"), "m_categoryGroup");
        ClickObj(group == null ? null : h.Invoke(group, "getButtonAt", index));
    }

    /// <summary>Scripted runs: the open category's first editable item, preferring one with position presets, clicked.</summary>
    void PickEditable()
    {
        var h = createDialog.Host;
        var content = CurrentContent();
        var dp = content == null ? null : h.Get(h.Get(content, "m_editItemList"), "dataProvider");
        int n = dp == null ? 0 : (int)Ms2.Avm2.Rt.ToNumber(h.Get(dp, "length"));
        int pick = -1, fallback = -1;
        for (int i = 0; i < n; i++)
        {
            var row = h.Get(dp, i.ToString());
            if (!Ms2.Avm2.Rt.ToBoolean(h.Get(row, "editable"))) continue;
            int id = int.TryParse(Ms2.Avm2.Rt.ToString(h.Get(row, "itemid")), out int v) ? v : 0;
            if (fallback < 0) fallback = i;
            if (create.Look.Customize(id).Positions.Count > 0) { pick = i; break; }
        }
        if (pick < 0) pick = fallback;
        GD.Print($"create shots: editable row {pick} of {n}");
        if (pick >= 0) ClickObj(Renderer("m_editItemList", pick));
    }

    /// <summary>
    /// CUgcManager::FUN_141880600 (@0x141880600) on the create answer: the preview character's head from the scene alone
    /// (GetScreenshotBuffer(1), textureutil.cpp:546; GFxRenderSingleThread::CopyBackBufferToRenderTexture,
    /// gfxrendersinglethread.cpp:235-255, 300-315), cut by <see cref="ProfileImages.ShotRect"/> between its Eff_UI
    /// point and its Eff_Body bone, then ConvertThumbnail's 107x107 PNG. Null off the create page, without the points, or
    /// for a rect outside the screen or a grab that stays empty. Renders the live 3D world into a one-shot offscreen
    /// <see cref="SubViewport"/> (<see cref="Grab3DOffscreen"/>) so the main viewport's UI never blinks out; falls back to
    /// <see cref="GrabWithoutUi"/> if the offscreen grab returns null.
    /// </summary>
    public static async System.Threading.Tasks.Task<byte[]> ProfileShot()
    {
        var s = current;
        if (s == null || page != Page.Create || s.preview == null || s.camera == null || s.create == null) return null;
        var visual = s.preview.GetChildCount() > 0 ? s.preview.GetChild(0) as Node3D : null;
        var model = visual?.GetNodeOrNull<Node3D>("Model");
        if (model == null) return null;
        var rows = EffectDummyTable.Load(s.packs).Pc(s.create.Look.Gender);
        var top = DummyAnchor.Point(rows, "Eff_UI", model, s.create.Look.RootName);
        // Eff_Body: the body's own node when it has one, else its row's parent bone (Bip01 Spine1; the row's offset is 0)
        var sk = model.GetNodeOrNull<Skeleton3D>(ModelBuilder.SkeletonName);
        int bone = sk?.FindBone("Eff_Body") ?? -1;
        if (bone < 0 && sk != null && rows?.FirstOrDefault(r => r.Name == "Eff_Body") is { } row) bone = ModelBuilder.FindBone(sk, row.ParentNode); // perf-ok: once per profile shot
        if (top == null || bone < 0) { GD.Print($"profile shot: no {(top == null ? "Eff_UI" : "Eff_Body")} point"); return null; }
        var body = (sk.GlobalTransform * sk.GetBoneGlobalPose(bone)).Origin;

        var main = s.GetViewport();
        var size = (Vector2)ScreenMode.PictureSize(main);
        var visible = main.GetVisibleRect().Size;
        Vector2 scale = new(visible.X > 0 ? size.X / visible.X : 1, visible.Y > 0 ? size.Y / visible.Y : 1);
        var t = s.camera.UnprojectPosition(top.Value) * scale;
        var b = s.camera.UnprojectPosition(body) * scale;
        var r = ProfileImages.ShotRect(t.X, t.Y, b.Y);
        if (r.Right <= r.Left || r.Bottom <= r.Top || r.Right > size.X || r.Bottom > size.Y)
        {
            GD.Print($"profile shot: rect {r} outside {size}");
            return null;
        }

        System.Func<Image, byte[]> crop = img =>
        {
            float sx = size.X > 0 ? img.GetWidth() / size.X : 1f;
            float sy = size.Y > 0 ? img.GetHeight() / size.Y : 1f;
            int lx = Mathf.Clamp(Mathf.RoundToInt(r.Left * sx), 0, img.GetWidth() - 1);
            int ty = Mathf.Clamp(Mathf.RoundToInt(r.Top * sy), 0, img.GetHeight() - 1);
            int rw = Mathf.Clamp(Mathf.RoundToInt((r.Right - r.Left) * sx), 1, img.GetWidth() - lx);
            int rh = Mathf.Clamp(Mathf.RoundToInt((r.Bottom - r.Top) * sy), 1, img.GetHeight() - ty);
            using var head = img.GetRegion(new Rect2I(lx, ty, rw, rh));
            head.Convert(Image.Format.Rgba8);
            head.Resize(ProfileImages.ThumbnailSize, ProfileImages.ThumbnailSize, Image.Interpolation.Trilinear);
            if (!ProfileImages.HasContent(head.GetData(), ProfileImages.ThumbnailSize, ProfileImages.ThumbnailSize)) return null;
            if (TestHooks.Env(Hook.PROFILE_SHOT) is { Length: > 0 } keep) head.SavePng(keep);   // the shot, for a look
            return head.SavePngToBuffer();
        };

        byte[] png = await Grab3DOffscreen(main, s.camera, s, crop);
        if (png == null && GodotObject.IsInstanceValid(s) && current == s)
            png = await GrabWithoutUi(main, s, crop);
        if (!GodotObject.IsInstanceValid(s) || current != s) return null;   // the page went away during the grab
        GD.Print(png == null ? $"profile shot: rect {r} of {size} came back empty" : $"profile shot: rect {r} of {size}");
        return png;
    }

    /// <summary>
    /// Captures the live 3D scene (including its canvas-mode sky/backdrop layers) into a one-shot offscreen
    /// <see cref="SubViewport"/> sharing <paramref name="main"/>'s <see cref="World3D"/> and matching
    /// <paramref name="cam"/>, so no UI <see cref="CanvasLayer"/> is ever hidden or blinked out
    /// (GetScreenshotBuffer(1), textureutil.cpp:546). Returns null if the scene frees or leaves the tree before the
    /// render finishes.
    /// </summary>
    public static async System.Threading.Tasks.Task<byte[]> Grab3DOffscreen(Viewport main, Camera3D cam, Node scene, System.Func<Image, byte[]> take)
    {
        if (main == null || cam == null || !GodotObject.IsInstanceValid(cam) || !GodotObject.IsInstanceValid(scene) || !scene.IsInsideTree()) return null;
        // the picture's real size: a root drawn at the screen's pixels reports its texture with the stretch applied twice
        // (2880x1620 at 1080), and its 3D scale already carries the content ratio, so the copy matches it at this size
        var sz = main.GetTexture() != null ? ScreenMode.PictureSize(main) : Vector2I.Zero;
        int w = sz.X, h = sz.Y;
        if (w <= 0 || h <= 0) return null;

        var tree = scene.GetTree();
        var sub = new SubViewport
        {
            Size = new Vector2I(w, h),
            World3D = main.World3D,
            OwnWorld3D = false,
            TransparentBg = false,
            Msaa3D = main.Msaa3D,
            ScreenSpaceAA = main.ScreenSpaceAA,
            UseTaa = main.UseTaa,
            UseDebanding = main.UseDebanding,
            AnisotropicFilteringLevel = main.AnisotropicFilteringLevel,
            TextureMipmapBias = main.TextureMipmapBias,
            Scaling3DMode = main.Scaling3DMode,
            Scaling3DScale = main.Scaling3DScale,
            PositionalShadowAtlasSize = main.PositionalShadowAtlasSize,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            GuiDisableInput = true,
            HandleInputLocally = false,
        };
        var clone = new Camera3D
        {
            Projection = cam.Projection,
            Fov = cam.Fov,
            Size = cam.Size,
            Near = cam.Near,
            Far = cam.Far,
            KeepAspect = cam.KeepAspect,
            HOffset = cam.HOffset,
            VOffset = cam.VOffset,
            CullMask = cam.CullMask,
            Environment = cam.Environment,
            Attributes = cam.Attributes,
            Compositor = cam.Compositor,
        };
        sub.AddChild(clone);
        // FieldBackdrop draws the sky on a low CanvasLayer referenced by WorldEnvironment (BGMode.Canvas);
        // duplicate those background canvas layers into sub so the offscreen capture shows the same sky as the page.
        if ((cam.Environment ?? main.World3D?.Environment) is { BackgroundMode: Godot.Environment.BGMode.Canvas } env)
        {
            var raw = main.FindChildren("*", nameof(CanvasLayer), true, false); // perf-ok: once per profile shot
            using var own = (Godot.Collections.Array)raw;
            for (int i = 0; i < raw.Count; i++)
                if (raw[i] is CanvasLayer { Visible: true } bg && bg.Layer <= env.BackgroundCanvasMaxLayer && bg.GetViewport() == main)
                    sub.AddChild(bg.Duplicate());
        }
        tree.Root.AddChild(sub);
        clone.GlobalTransform = cam.GlobalTransform;
        clone.Current = true;
        try
        {
            byte[] png = null;
            for (int attempt = 0; attempt < 3 && png == null; attempt++)
            {
                sub.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                bool drawn = await DrawnFrame.Next(tree);
                if (!drawn || !GodotObject.IsInstanceValid(scene) || !scene.IsInsideTree() || !GodotObject.IsInstanceValid(sub) || !sub.IsInsideTree()) return null;
                using var img = sub.GetTexture()?.GetImage();
                if (img != null) png = take(img);
            }
            return png;
        }
        finally
        {
            if (GodotObject.IsInstanceValid(sub)) sub.QueueFree();
        }
    }

    /// <summary>
    /// The main viewport's image with every UI canvas off, handed to <paramref name="take"/> until it returns a result (up to
    /// four grabs, each waiting longer for the draw). The viewport's cull mask and the canvas layers under the tree root and
    /// under <paramref name="scene"/> (the box that asks to confirm the name draws past the cull mask) are given back on every
    /// exit, including <paramref name="scene"/> being freed or leaving the tree meanwhile (the login connection lost): the
    /// awaiter is the tree, so the wait resumes then and ends the grab with null.
    /// </summary>
    public static async System.Threading.Tasks.Task<byte[]> GrabWithoutUi(Viewport main, Node scene, System.Func<Image, byte[]> take)
    {
        var tree = scene.GetTree();
        byte[] png = null;
        var cullMask = main.CanvasCullMask;
        main.CanvasCullMask = 0;
        var hidden = new System.Collections.Generic.List<CanvasLayer>();
        foreach (var holder in new Node[] { tree.Root, scene })
            foreach (var child in holder.GetChildren()) // perf-ok: once per profile shot, two nodes
                if (child is CanvasLayer cl && cl.Visible) { cl.Visible = false; hidden.Add(cl); }
        try
        {
            for (int attempt = 0; attempt < 4 && png == null; attempt++)
            {
                for (int i = 0; i < 8 + attempt * 6; i++) await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                // the awaiter is the tree: a page freed meanwhile ends the grab here, the finally gives the UI back
                if (!GodotObject.IsInstanceValid(scene) || !scene.IsInsideTree()) break;
                var img = main.GetTexture().GetImage();
                if (img != null) png = take(img);
            }
        }
        finally { main.CanvasCullMask = cullMask; foreach (var cl in hidden) if (GodotObject.IsInstanceValid(cl)) cl.Visible = true; }
        return png;
    }

    async System.Threading.Tasks.Task SaveProfileShot(string name)
    {
        var png = await ProfileShot();
        if (png == null) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(shotDir, name), png);
        GD.Print("saved " + name);
    }

    void Save(string name)
    {
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, name));
        GD.Print("saved " + name);
    }
}
