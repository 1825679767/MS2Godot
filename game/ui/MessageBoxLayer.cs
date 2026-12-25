using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The client's one message box layer, UIMessageBox (0x4e48), run from its movie (uimessagebox). The client registers it
/// once for the whole run (CUIService::CreateAllDialogs @0x141adf580, uiservice.cpp:2345), so it serves the login,
/// character select, create and field scenes alike: here it is a node under the tree's root that outlives scene changes,
/// over every scene's UI. Boxes reach it through <see cref="MessageBoxQueue"/>; the keys of a shown box go to it before
/// the scene sees them (UIMessageBox::vfunc_13).
/// </summary>
public partial class MessageBoxLayer : CanvasLayer
{
    static MessageBoxLayer instance;

    /// <summary>The exit box's yes, UIMessageBox::HandleGameexitButton(0) @0x1419fb480: SendRequestQuitAndDisconnect, then
    /// PostQuitMessage(0).
    /// STILL-OPEN: when the game has not begun (DAT_143ab2942) the client first calls GetClientPlatform()->vfunc_22(0x3f2, "GameEnd")
    /// (uimessagebox.cpp:1229-1230; UICharacterListDialog::QuitGame :1284-1285 does the same).</summary>
    public static event Action GameExit;
    /// <summary>A maintenanceExit box's OK (UIMessageBox::HandleMaintenanceExitButton): the quit.</summary>
    public static event Action MaintenanceExit;
    /// <summary>An alreadyReconnect box's OK (UIMessageBox::HandleAlreadyReconnectButton): the login again.</summary>
    public static event Action AlreadyReconnect;
    /// <summary>An externalBlock box's OK (UIMessageBox::HandleExternalBlockButton): the page, and whether the client quits after it.</summary>
    public static event Action<string, bool> ExternalBlock;
    /// <summary>The forced rename box's request (HandleChangeInvalidCharNameButton): the character and the name.</summary>
    public static event Action<long, string> RenameInvalidName;
    /// <summary>The forced rename box's cancel (FUN_1418f20d0).</summary>
    public static event Action RenameInvalidNameCancelled;
    /// <summary>A forcelogin box outside character select (HandleForceloginButton @0x1419fb3c0, uimessagebox.cpp:1215-1220):
    /// return to the login scene, or run UISceneLogin::FUN_141acf470 if already on it.</summary>
    public static event Action ForceLoginReturn;
    /// <summary>An unlockcash box's OK (HandleUnlockcashButton @0x1419fb8e0, uimessagebox.cpp:1313-1322): UICashShopDialog::FUN_1410356f0.</summary>
    public static event Action UnlockCash;

    static readonly string[] ClientLanguages = { "KR", "JP", "EN", "CN", "FR", "DE", "PT", "ES" };

    UiAssets layerAssets;
    UiModel layerModel;
    Window layerRoot;
    MessageBoxController controller;
    MovieDialog movie;
    As3View view;   // the box movie's view, found once when the movie is made
    BannerAdvertisingDialogController bannerAdvertising;
    MovieDialog bannerAdvertisingMovie;
    As3View bannerAdvertisingView;
    Viewport sizeSource;
    Ms2.Formats.Text.BanTextChecker names;   // FUN_141276a30: the client's checker, made at the first name
    string builtLanguage;   // the string language CommonByKey, the checker and the model's tables read

    public static MessageBoxLayer Instance => instance;
    public MessageBoxController Controller => controller;
    public BannerAdvertisingDialogController BannerAdvertising => bannerAdvertising;

    /// <summary>The layer, made under the tree's root the first time it is asked for (null without client data).</summary>
    public static MessageBoxLayer Ensure(Node any)
    {
        if (instance != null && IsInstanceValid(instance)) return instance;
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir)) return null;
        instance = new MessageBoxLayer { Name = "MessageBoxLayer", Layer = UiCanvasOrder.MessageBox, ProcessMode = ProcessModeEnum.Always };
        instance.Build(UiAssets.Shared(PackSet.Shared(dataDir)), any.GetTree().Root);
        any.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);   // the movie runs from now; the node joins the tree next
        return instance;
    }

    /// <summary>HandleCoupleEmotionButton's answer: the HUD's couple host (HudScene.AnswerCoupleEmotion) while it watches.</summary>
    public static Action<int, uint, long> CoupleEmotionAnswer;

    void Build(UiAssets assets, Window root)
    {
        layerAssets = assets;
        layerRoot = root;
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the message box runs interpreted");
        builtLanguage = assets.Language;
        MessageBoxData.CommonByKey = GameTables.Shared(assets.Packs, assets.Language).Common;
        controller = new MessageBoxController { PlaySound = Ms2.Ui.UiSound.PlayName };   // PlaySystemSound (the box's sound, dialog_close)
        controller.ShowBannerAdvertising = () => OpenBannerAdvertising();   // UIMessageBox::FUN_1419f8ec0 (uimessagebox.cpp:747)
        controller.HideBannerAdvertising = ReleaseBannerAdvertising;        // UIMessageBox::ResetAfterClose (uimessagebox.cpp:775)
        controller.GameExit += () => GameExit?.Invoke();
        controller.ForceLoginReturn += () => ForceLoginReturn?.Invoke();
        controller.UnlockCash = () => UnlockCash?.Invoke();
        controller.MaintenanceExit += () => MaintenanceExit?.Invoke();
        controller.AlreadyReconnect += () => AlreadyReconnect?.Invoke();
        controller.SceneId = () => Ms2Godot.Flow.GameFlow.CurrentSceneId;   // HandleStartbypassButton's scene test
        controller.ExternalBlock += (url, quit) => ExternalBlock?.Invoke(url, quit);
        controller.RenameInvalidName += (id, name) => RenameInvalidName?.Invoke(id, name);
        controller.RenameInvalidNameCancelled += () => RenameInvalidNameCancelled?.Invoke();
        controller.CharacterNameError = name =>
        {
            names ??= Ms2.Formats.Text.BanTextChecker.FromPacks(assets.Packs, assets.Language);
            return names.CheckCharacterName(name, out var message, true) == 0 ? null : message;
        };
        controller.CheckCharName = (name, uid) => Ms2Godot.Net.LiveSession.Instance?.CheckCharName(name, uid);   // HandleChangeCharNameButton
        controller.AnswerPartyInvite = a => Ms2Godot.Net.LiveSession.Instance?.AnswerPartyInvite(a);
        controller.AnswerGuildInvite = a => Ms2Godot.Net.LiveSession.Instance?.Guilds.AnswerInvite(a);
        controller.AnswerRecallUser = a => Ms2Godot.Net.LiveSession.Instance?.AnswerRecallUser(a);
        controller.SendRecallScroll = p => Ms2Godot.Net.LiveSession.Instance?.SendTalk(p);   // HandleRecallscrollconfirmButton
        controller.SendHomeVote = () => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.HomeVoteRequest());   // HandleConfirmCommendButton
        controller.SendGuildArenaJoin = () => Ms2Godot.Net.LiveSession.Instance?.Guilds.SendPvp(3);   // HandleGuildArenaJoinButton (uimessagebox.cpp:1494)
        controller.SendCancelPvpRequest = () => Ms2Godot.Net.LiveSession.Instance?.SendPvpCancelRequest(   // OnConfirmCancelPvpRequest
            GameTables.Shared(assets.Packs, assets.Language).IndividualArenas, id => MessageBoxQueue.ShowCommon(id, 0, null, ""));
        controller.AnswerCoupleEmotion = (b, e, id) => CoupleEmotionAnswer?.Invoke(b, e, id);
        controller.UnportedTag += (b, t) => GD.Print($"message box: button {b} of tag {t}: its handler is not ported");
        layerModel = StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))
        {
            FeatureEnabledByName = f => Ms2.Ui.LobbyFeatures.IsEnabled(assets.Packs, f),   // CFeatureManager for FillObj's per-type members
        });
        controller.PadKind = () => GameOptionHost.DetectPadKind(layerModel.IsFeatureEnabled(Feature.GamePad));   // FillInputSelectList
        layerModel.OpenExternalWeb = WebBrowser.OpenExternal;   // a box's link (MessageBoxData.LinkUrl)
        movie = new MovieDialog(assets, controller, layerModel, ScreenMode.PixelSize(root));
        AddChild(movie);
        controller.DrawLayerChanged += l => { movie.DepthLayer = l; if (native != null) native.DepthLayer = l; };   // a cut scene movie draws the box with its pane (GitHub issue #65)
        // UIMessageBox::vfunc_13 @0x1419f7560 (uimessagebox.cpp:435) returns 0 with no box shown (FUN_1419f8270: m_count == 0),
        // and the typed characters (WM_CHAR, gfxmovieeventhandler.cpp:257) go to the focused field of the scene's dialog: the
        // idle layer, the root's last child, lets every key by
        view = movie.View;
        if (view != null)
        {
            view.TakesKeys = () => Drawn && !controller.DrawnNative;
            view.LiveWhileHeld = () => !controller.HeldByConnection;
        }
        controller.CloseFade = Settings.MsgBoxCloseFade;
        controller.KeyHints = Settings.MsgBoxKeyHints;
        controller.FadingChanged += OnFadingChanged;
        controller.PlayerInputNow = () => Engine.GetProcessFrames() - lastPlayerInputFrame <= 1;
        AddNative();
        MessageBoxQueue.Layer = controller;
    }

    public override void _EnterTree()
    {
        GameOptions.LanguageSwitched += FollowLanguage;
        FollowLanguage();   // a switch between Build and the deferred add
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        GetTree().NodeAdded += KeepLast;
        Relayout();
    }

    /// <summary>A new scene under the root would see the keys first (input goes from the root's last child back), so the
    /// layer moves after it.</summary>
    void KeepLast(Node n)
    {
        if (n.GetParent() == GetParent() && n != this) CallDeferred(MethodName.MoveLast);
    }

    void MoveLast()
    {
        if (GetParent() is { } p) p.MoveChild(this, -1);
        MouseCursorLayer.Instance?.MoveLast();   // the cursor movie stays last: it sees every mouse motion before the box can take it
    }

    public override void _ExitTree()
    {
        bannerAdvertising?.Close();
        CloseBannerAdvertisingMovie();
        bannerAdvertising = null;
        layerRoot = null;
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        GetTree().NodeAdded -= KeepLast;
        if (MessageBoxQueue.Layer == controller) MessageBoxQueue.Layer = null;
        GameOptions.LanguageSwitched -= FollowLanguage;
        if (instance == this) instance = null;
    }

    /// <summary>Ours (the client applies a language change at the next start): after our language switch the layer, which
    /// outlives scenes, reads the new language as the scenes built after it do. The common strings every box and
    /// FrontEndBoxes take (<see cref="MessageBoxData.CommonByKey"/>), the name checker and the model's tables follow the
    /// shared assets' language (<see cref="UiAssets.FollowLanguage"/>); the movie's own text already reads it when drawn.</summary>
    void FollowLanguage()
    {
        if (layerAssets == null || layerAssets.Language == builtLanguage) return;
        builtLanguage = layerAssets.Language;
        MessageBoxData.CommonByKey = GameTables.Shared(layerAssets.Packs, builtLanguage).Common;
        names = null;
        layerModel?.UseTables(GameTables.Shared(layerAssets.Packs, builtLanguage));
        window?.Remeasure();
    }

    int LanguageSlot()
    {
        int i = Array.IndexOf(ClientLanguages, (layerAssets?.Language ?? "").ToUpperInvariant());
        return i >= 0 ? i : 0;
    }

    /// <summary>
    /// Opens (ref-counts) the singleton UIBannerAdvertisingDialog (0x4eca, uibanneradvertisingdialog) over the
    /// persistent message-box layer so "gameexit" boxes across Login, CharacterList, and HudScene share one instance
    /// (uimessagebox.cpp:747, 775).
    /// </summary>
    public BannerAdvertisingDialogController OpenBannerAdvertising()
    {
        var live = Net.LiveSession.Instance;
        if (bannerAdvertising == null)
        {
            bannerAdvertising = new BannerAdvertisingDialogController
            {
                Store = live?.AdBanners,
                Images = Net.BannerImageService.Images,
                Language = LanguageSlot,
                ServerTime = () => Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                OpenLink = WebBrowser.OpenExternal,   // FUN_1418fe1c0: ShellExecute, no prefix expanded
                ShowRequested = ShowBannerAdvertisingMovie,
                HideRequested = CloseBannerAdvertisingMovie,
            };
            bannerAdvertising.Unloaded += CloseBannerAdvertisingMovie;
        }
        else
        {
            bannerAdvertising.Store = live?.AdBanners;
        }
        bannerAdvertising.AddRefShow();
        return bannerAdvertising;
    }

    /// <summary>Releases one show reference on UIBannerAdvertisingDialog (UIBannerAdvertisingDialog::FUN_1410312d0).</summary>
    public void ReleaseBannerAdvertising() => bannerAdvertising?.ReleaseHide();

    void ShowBannerAdvertisingMovie()
    {
        if (bannerAdvertisingMovie != null || bannerAdvertising == null || layerAssets == null || layerModel == null) return;
        var root = GetTree()?.Root ?? layerRoot;
        if (root == null) return;
        bannerAdvertisingMovie = new MovieDialog(layerAssets, bannerAdvertising, layerModel, ScreenMode.PixelSize(root));
        AddChild(bannerAdvertisingMovie);
        bannerAdvertisingView = bannerAdvertisingMovie.View;
    }

    void CloseBannerAdvertisingMovie()
    {
        bannerAdvertisingView = null;
        if (bannerAdvertisingMovie == null) return;
        bannerAdvertisingMovie.Host.Unload();
        bannerAdvertisingMovie.QueueFree();
        bannerAdvertisingMovie = null;
    }

    /// <summary>The layer's movie (CUIService's one message box movie), while it is made.</summary>
    public static MovieDialog LayerMovie => instance != null && IsInstanceValid(instance) ? instance.movie : null;

    /// <summary>The advertising banner's movie, null while none is up: the HUD resizes it with <see cref="LayerMovie"/>.</summary>
    public static MovieDialog BannerMovie => instance != null && IsInstanceValid(instance) ? instance.bannerAdvertisingMovie : null;

    /// <summary>
    /// GFxManager::ResizeMovies covers this movie as every other (gfxmanager.cpp:158): under the HUD the HUD's resize
    /// restores it with its own movies (<see cref="MovieDialog.SceneResizes"/>); in another scene the layer runs the same
    /// restore on its movie alone (<see cref="MovieDialog.Restore"/>).
    /// </summary>
    void Relayout()
    {
        if (movie == null || MovieDialog.SceneResizes) return;
        var size = GetViewport().GetVisibleRect().Size;
        MovieDialog.Restore(new[] { movie, native, bannerAdvertisingMovie }.Where(m => m != null).ToArray(), size);
    }

    public bool Shown => controller?.IsIdle == false;

    ulong lastPlayerInputFrame = ulong.MaxValue - 8;   // the process frame of the player's last key, mouse or pad button

    /// <summary>A closed box fades (MessageBoxController.CloseFade): the mouse passes the fading box by, to the scene and
    /// the HUD, and the layer hides by MessageBoxController.CloseFadeLimitMs even if the movie's OnEndClose never comes.</summary>
    void OnFadingChanged(bool fading)
    {
        if (view != null && IsInstanceValid(view)) view.SetProcessUnhandledInput(!fading);
        if (nativeView != null && IsInstanceValid(nativeView)) nativeView.SetProcessUnhandledInput(!fading);
        if (fading && IsInsideTree())
            GetTree().CreateTimer(MessageBoxController.CloseFadeLimitMs / 1000.0 + 0.05, true, false, true).Timeout += controller.EndOverdueFade;
    }

    /// <summary>The shown box's clip (the movie's box the script holds, which carries m_button0..2 as properties and sits under no name in
    /// the display list); null while no box shows and for a box the engine draws (<see cref="ButtonPoint"/>). The harness's uiclick path starts here for this movie.</summary>
    public Ms2.Avm2.Flash.AsDisplayObject BoxClip => Shown && movie?.Host != null && controller.MovieBox() as Ms2.Avm2.Flash.AsDisplayObject is { } d ? d : null;

    /// <summary>The view of what draws the shown box, or drew the last one.</summary>
    As3View BoxView => controller?.DrawnNative == true ? nativeView : view;
    /// <summary>The message boxes are drawn in this view.</summary>
    internal static bool Draws(As3View v) => v != null && instance != null && IsInstanceValid(instance) && (v == instance.view || v == instance.nativeView);
    bool ViewShown => BoxView is { } v && IsInstanceValid(v) && v.IsVisibleInTree();

    /// <summary>A box is shown and its view is drawn (its layer visible).</summary>
    public bool Drawn => Shown && ViewShown;

    /// <summary>Set when the layer consumes an InteractAction (0x493e2) press so FieldContents._PhysicsProcess does not
    /// fire field actions or NPC talk on the same physical key hold (UISwfEntityManager::FUN_1422d1c20 layer-0 order).</summary>
    public static bool ConsumedInteract;

    /// <summary>
    /// UIMessageBox::vfunc_13 @0x1419f7560 (uimessagebox.cpp:435-480) while a box is shown: Enter, Esc, the arrows, Tab,
    /// and the bound action keys go to the movie. The layer is under the root after the scene, so it sees the keys first.
    /// CInputKeyHandler::IsEnterPressed @0x14116d890 reads key id 0x1c (Return), action 0x49408 (Confirm), and — when
    /// <see cref="MessageBoxData.HasDefaultButton"/> holds and no text field is focused — action 0x493e2
    /// (Interact, Space in DefaultKey.xml). IsEscapePressed @0x14116d840 reads key id 1 (Esc) or action 0x49409 (Cancel).
    /// Movement actions 0x30d41..0x30d44 map to up/down/left/right when no text field is focused.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        // the layer is the root's last child, so it sees every event first: a press or release of a key, mouse or pad
        // button marks the player's own input for MessageBoxController.PlayerInputNow (motion and key repeats do not)
        if (e is InputEventMouseButton or InputEventJoypadButton || e is InputEventKey { Echo: false })
            lastPlayerInputFrame = Engine.GetProcessFrames();
        if (ConsumedInteract && e is InputEventKey { Pressed: false }
            && !Movement.MoveInput.ActionDown(KeyTable.InteractAction))
            ConsumedInteract = false;
        if (controller == null || controller.IsIdle || controller.HeldByConnection) return;
        if (e is InputEventMouseButton or InputEventMouseMotion) { ForwardMouse(e); return; }
        if (!ViewShown) return;
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        // the pad's cancel for the window with its mark: the box had its own chance (PadAction), and one beside that window is not answered by it
        if (k.Device == HudScene.PadKeyDevice) return;
        if (!Movement.MoveInput.IsAppActive || As3View.ImeComposing) return;
        bool textFocused = AnyTextFocused();
        string key = ResolveKey(k, textFocused);
        if (controller.InputGuarded && (key == "enter" || k.Keycode is Key.Enter or Key.KpEnter || (!textFocused && k.Keycode == Key.Space)))
        {
            // the grace of a box that took over (MessageBoxController.InputGraceMs): Enter and Space go to neither the box nor the scene
            if (Movement.MoveInput.ActionPressed(KeyTable.InteractAction, k)) ConsumedInteract = true;
            GetViewport().SetInputAsHandled();
            return;
        }
        var vp = GetViewport();   // taken before the dispatch, which can change the scene
        var box = controller.CurrentBox;     // read before the key, which can close it
        if (key != null && controller.ProcessKey(key))
        {
            if (Movement.MoveInput.ActionPressed(KeyTable.InteractAction, k)) ConsumedInteract = true;
            if (key == "enter") LogEnter(box);
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
        }
    }

    /// <summary>Gamepad press of a key-table action while a box is shown (UIMessageBox::vfunc_13 @0x1419f7560).</summary>
    public bool PadAction(long action)
    {
        if (controller == null || controller.IsIdle || controller.HeldByConnection || action == 0) return false;
        if (!ViewShown) return false;
        if (!Movement.MoveInput.IsAppActive || As3View.ImeComposing) return false;
        var box = controller.CurrentBox;
        string key = controller.ActionKeyName(action, AnyTextFocused());
        bool guarded = controller.InputGuarded;      // ProcessKey takes a guarded Enter and drops it
        if (key == null || !controller.ProcessKey(key)) return false;
        if (action == KeyTable.InteractAction) ConsumedInteract = true;
        if (key == "enter" && !guarded) LogEnter(box);
        return true;
    }

    bool AnyTextFocused() =>
        (BoxView?.Player is { } p && WindowIme.TakesText(p.Focus))
        || Ms2.Ui.InputBlock.TextFieldFocused()
        || UiFocus.IsTyping;

    string ResolveKey(InputEventKey k, bool textFocused)
    {
        if (k.Keycode == Key.Enter
            || Movement.MoveInput.ActionPressed(KeyTable.ConfirmAction, k)
            || (controller.ActionKeyName(KeyTable.InteractAction, textFocused) != null
                && Movement.MoveInput.ActionPressed(KeyTable.InteractAction, k)))
            return "enter";
        if (k.Keycode == Key.Escape || Movement.MoveInput.ActionPressed(KeyTable.CancelAction, k))
            return "escape";
        if (k.Keycode == Key.Up || (!textFocused && Movement.MoveInput.ActionPressed(KeyTable.MoveUpAction, k))) return "up";
        if (k.Keycode == Key.Left || (!textFocused && Movement.MoveInput.ActionPressed(KeyTable.MoveLeftAction, k))) return "left";
        if (k.Keycode == Key.Down || (!textFocused && Movement.MoveInput.ActionPressed(KeyTable.MoveDownAction, k))) return "down";
        if (k.Keycode == Key.Right || (!textFocused && Movement.MoveInput.ActionPressed(KeyTable.MoveRightAction, k))) return "right";
        if (k.Keycode == Key.Tab) return "tab";
        return null;
    }

    /// <summary>The box that took an Enter, so a run shows when a typed chat line went to a box instead (the layer sees the
    /// keys before the scene's chat input).</summary>
    void LogEnter(MessageBoxData box)
    {
        string text = box?.Msg ?? "";
        if (text.Length > 40) text = text.Substring(0, 40) + "...";
        GD.Print(box == null
            ? "message box: Enter taken with no current box"
            : $"message box: Enter taken by box {box.Id} type {box.Type} tag \"{box.Extra}\" listener {box.Listener?.GetType().Name ?? "-"} callback {box.HasCallback} modaless {box.Modaless} drawn {ViewShown} text \"{text}\"");
    }

    /// <summary>
    /// The movie takes the mouse where its shapes are, before the scene's Controls (a Godot-built page such as the launcher,
    /// whose Stop controls would consume the click in the GUI stage and the box's buttons would never see it). The client hands
    /// the mouse to the movies top first and stops at the movie whose shapes are hit (gfxmanager.cpp:954, gfxmovie.cpp:357): a
    /// modal box's dim backdrop covers the screen, a modaless box (party invite, trade request) only its own area, and a
    /// point it does not cover goes on to the scene and the HUD. A miss is not forwarded: the view still gets the event once
    /// through its own _UnhandledInput.
    /// </summary>
    void ForwardMouse(InputEvent e)
    {
        var at = e is InputEventMouseButton b ? b.Position : ((InputEventMouseMotion)e).Position;
        // UIBannerAdvertisingDialog (PopupModal 0x22) sits above UIMessageBox (Dialog 0x19), so check it first.
        if (bannerAdvertisingView != null && bannerAdvertisingView.HitsShapesAt(at))
        {
            var vpBanner = GetViewport();
            bannerAdvertisingView._UnhandledInput(e);
            if (IsInstanceValid(vpBanner)) vpBanner.SetInputAsHandled();
            return;
        }
        if (BoxView is not { } shown || !shown.HitsShapesAt(at)) return;
        var vp = GetViewport();
        if (e is InputEventMouseButton && controller.InputGuarded)
        {
            // the grace of a box that took over: a press or release on the box goes nowhere (the view's own
            // _UnhandledInput does not see it either)
            vp.SetInputAsHandled();
            return;
        }
        shown._UnhandledInput(e);
        if (IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    /// <summary>Scripted runs: text into the shown box's m_textInput, as typed.</summary>
    public void Type(string text)
    {
        if (movie == null || !Shown) return;
        if (controller.DrawnNative) { window.SetInputText(window.Box, text); return; }
        var h = movie.Host;
        var input = h.Get(controller.MovieBox(), "m_textInput");
        if (!Ms2.Avm2.Rt.IsNullish(input)) h.Set(input, "text", text);
    }

    /// <summary>Scripted runs: the shown box's m_checkbox<paramref name="n"/> ticked (its select event enables OK).</summary>
    public void Tick(int n)
    {
        if (movie == null || !Shown) return;
        if (controller.DrawnNative) { if (window.Box?.Checks[n] is { On: false }) window.Box.Toggle(n); return; }
        var h = movie.Host;
        var check = h.Get(controller.MovieBox(), "m_checkbox" + n);
        if (!Ms2.Avm2.Rt.IsNullish(check)) h.Set(check, "selected", true);
    }

    /// <summary>Harness: the viewport point of the shown box's button <paramref name="n"/> (m_button0..2, the centre of its
    /// bounds), where a real mouse click through the window's input goes; null without a shown box or that button.</summary>
    public Vector2? ButtonPoint(int n)
    {
        if (movie == null || view == null || !Shown) return null;
        if (controller.DrawnNative) return NativeButton(n) is { } at ? nativeView.GetGlobalTransformWithCanvas() * at : null;
        if (movie.Host.Child("m_button" + n, controller.MovieBox()) is not Ms2.Avm2.Flash.AsDisplayObject d || !d.EffectivelyVisible) return null;
        var b = d.GetBounds(null);
        return view.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
    }

    /// <summary>Harness: what is written on the shown box's button <paramref name="n"/>, key names included; null without a
    /// box or that button.</summary>
    public string ButtonLabel(int n)
    {
        if (movie == null || !Shown) return null;
        if (controller.DrawnNative) return window.Box is { } box && box.HasButton(n) ? box.Labels[n] + box.Hint(n) : null;
        return movie.Host.Child("m_button" + n, controller.MovieBox()) is { } button ? Ms2.Avm2.Rt.ToString(movie.Host.Get(button, "label")) : null;
    }

    /// <summary>A scripted click on the shown box's button <paramref name="n"/> (m_button0..2, the centre of its bounds).</summary>
    public void Click(int n)
    {
        if (movie == null || !Shown) return;
        if (controller.DrawnNative)
        {
            if (NativeButton(n) is { } at) native.Player.Click(at.X, at.Y);
            else GD.PushWarning($"message box: no button {n}");
            return;
        }
        var h = movie.Host;
        if (h.Child("m_button" + n, controller.MovieBox()) is not Ms2.Avm2.Flash.AsDisplayObject d) { GD.PushWarning($"message box: no m_button{n}"); return; }
        var b = d.GetBounds(null);
        movie.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
    }
}
