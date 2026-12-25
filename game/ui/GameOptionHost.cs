using System.Xml.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Formats.Text;

namespace Ms2Godot.Ui;

/// <summary>
/// The game around the options dialog (UIGameOptionDialog's calls outside its movie): the option store, the window, the
/// sound volumes, the strings and the message boxes. The movie calls go to the loaded <see cref="GameOptionController"/>.
/// </summary>
public sealed class GameOptionHost : IGameOptionDialogHost
{
    readonly PackSet packs;
    /// <summary>The common strings; a switch at once (<see cref="SwitchLanguage"/>) takes the new language's, so the notice
    /// shown after it (the voice restart) is in the new language. The box lives on the session layer and stays over the reload.</summary>
    Func<string, string> common;
    readonly GraphicOptionTable table;
    XDocument defaults;
    bool defaultsRead;

    /// <summary>The loaded movie, null while the dialog is closed.</summary>
    public GameOptionController Movie;
    public GameOptionDialog Dialog;

    public GameOptionHost(Node owner, PackSet packs, Func<string, string> common)
    {
        this.packs = packs;
        this.common = common;
        OptionTooltips.Folder = GameOptions.StringLanguage;   // the hover texts of our rows follow the game's language
        table = packs.Exists("Xml", "table/graphicoption.xml")
            ? GraphicOptionTable.Parse(PackXml.Parse(packs.Read("Xml", "table/graphicoption.xml")))
            : new GraphicOptionTable();
    }

    // ---- the movie --------------------------------------------------------------------------------------------------

    public IOptionTab Tab => Movie?.Controls ?? NoTab.Instance;
    public void Invoke(string method, params object[] args) => Movie?.Invoke(method, args);
    public string InvokeString(string method) => Movie?.InvokeString(method) ?? "";
    public void SetApplyEnabled(bool enabled) => Movie?.SetApplyEnabled(enabled);
    public void CloseDialog() => Movie?.CloseMovie();
    public int AddOwnTab(IOwnOptionTab tab) => Movie?.AddOwnTab(tab) ?? 0;
    public void EnableOwnTab() => Movie?.EnableOwnTab();
    public bool ShowTab(int index) => Movie?.ShowTab(index) ?? false;
    /// <summary>When Experimental damage_text_scale is non-default, the retail Interface slider is disabled.</summary>
    public bool IsDamageTextScaleOverridden => Settings.DamageTextScale > 0;
    /// <summary>UIDialog::vfunc_55: closed and unloaded (no movie counts as closed).</summary>
    public bool IsClosed => Movie == null || Movie.IsClosed;

    // ---- strings ----------------------------------------------------------------------------------------------------

    /// <summary>CommonString's numeric ids used by the dialog and its pages (commonstringtable.cpp).</summary>
    static readonly Dictionary<int, string> CommonKeys = new()
    {
        [0x30f] = "s_option_resolution",              // 783
        [0x310] = "s_option_resolution_wide",         // 784
        [0x476] = "s_word_cancel",                    // 1142
        [0x847] = "s_gameoption_init",                // 2119
        [0x848] = "s_gameoption_init_all",            // 2120
        [0x849] = "s_gameoption_init_current",        // 2121
        [0x84a] = "s_gameoption_quickslot_warning",   // 2122
        [0x84b] = "s_gameoption_modified_warning",    // 2123
        [0x84d] = "s_gameoption_quality_warning",     // 2125
        [0x84e] = "s_gameoption_restart_warning",     // 2126
        [0x852] = "s_gameoption_confirm_reset_layout", // 2130
    };

    public string Common(int id)
    {
        if (CommonKeys.TryGetValue(id, out var key)) return common(key) ?? "";
        if (Ms2.Formats.Text.CommonStringIds.Key(id) is { } byId) return common(byId) ?? "";
        GD.PushWarning($"options: common string 0x{id:x} has no key here");
        return "";
    }

    public string CommonByKey(string key) => common(key) ?? "";
    public string FormatStringId(int id, params object[] args) => Ms2.Quest.ClientFormat.Format(Common(id), args);

    // ---- message boxes: UIMessageBox through the message box queue (Ms2.Ui.Hud.MessageBoxQueue) ---------------------

    /// <summary>An IMessageListener: UIMsg 0's button and tag go to <paramref name="answer"/>; the listener's return is
    /// UIGameOptionDialog::OnMessage's 1 or CGameOptionInterface::OnMessage's 0 (@0x141255b50).</summary>
    sealed class Listener(Action<string, int> answer, bool handled) : IMessageBoxListener
    {
        public bool OnMessageBox(MessageBoxController sender, int button, string tag)
        {
            answer(tag, button);
            return handled;
        }
    }

    Listener dialogListener;
    Listener DialogListener => dialogListener ??= new Listener((tag, n) => Dialog?.OnMessage(tag, n), true);

    /// <summary>FUN_140d73bc0(id, 1, this, tag).</summary>
    public void MessageBox(int stringId, string tag) => MessageBoxQueue.ShowMessageBox(Common(stringId), 1, DialogListener, tag);

    /// <summary>FUN_140d73bc0(id, 0, 0, "").</summary>
    public void Notice(int stringId) => MessageBoxQueue.ShowMessageBox(Common(stringId), 0, null, "");

    /// <summary>FUN_141943a30: CreateMessageBox(0x18, "", this, ""), SetButtonLabels, SetTitle(0x847), FUN_140d73c60.</summary>
    public void ResetBox(string title, string allPages, string currentPage, string cancel)
    {
        var box = MessageBoxQueue.Create(0x18, "", DialogListener, "");
        box.SetButtonLabels(allPages, currentPage, cancel);
        box.Title = title ?? "";
        MessageBoxQueue.Show(box);
    }

    /// <summary>FUN_14151f6e0.</summary>
    public bool MessageBoxFree => MessageBoxQueue.IsIdle;

    /// <summary>FUN_14151f200.</summary>
    public void NextMessageBox() => MessageBoxQueue.Next();

    // ---- the client's state ----------------------------------------------------------------------------------------

    /// <summary>CFeatureManager by id (the feature table's names).</summary>
    public bool IsFeatureEnabled(int feature) => feature >= 1 && feature <= Ms2.Ui.FeatureTable.Names.Length
                                                 && Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, Ms2.Ui.FeatureTable.Names[feature - 1]);

    /// <summary>DAT_143ab2914, the account's GM level (asitemslot.cpp:1518, fishingmanager.cpp:215): 0 for a player, so
    /// initData's second argument is 0 (no account page, no debug input category).</summary>
    public int BuildNumber => 0;

    /// <summary>FUN_140651390 (localepath.cpp:309), the locale code.</summary>
    public string Locale => Ms2.Ui.LobbyFeatures.LocaleOf(packs);

    /// <summary>GFxSceneService::GetSceneId: 0 in a field (none of the simple-mode scenes); the login scene (0x6200009) and
    /// character select (0x620000d) set theirs (<see cref="FrontEndOptions"/>).</summary>
    public int SceneId { get; init; }

    /// <summary>Ours: an <see cref="ILanguageScene"/> (login, character select) switches as soon as the language's tables are built and
    /// builds its UI again; the field keeps the language for the next scene change
    /// (<see cref="GameOptions.SwitchLanguageLater"/>); a language the data does not offer keeps the client's restart.</summary>
    public LanguageSwitch SwitchLanguage(int language)
    {
        if (!GameOptions.SwitchLanguageLater(language)) return LanguageSwitch.Restart;
        if (SceneId == 0 || ((SceneTree)Engine.GetMainLoop()).CurrentScene is not ILanguageScene)
        {
            _ = GameOptions.PendingLanguageTables();   // started here, so the scene change need not wait for them
            return LanguageSwitch.NextScene;
        }
        // a notice this save raises (a voice waits for a restart) stays over the reload: the new language's text at once
        common = new GameStrings(packs, GameOptionLocale.StringDirectory(language)).Common();
        OptionTooltips.Folder = GameOptionLocale.StringDirectory(language);
        SwitchWhenBuilt(language);
        return LanguageSwitch.Now;
    }

    /// <summary>The waiting language's tables (<see cref="LanguageTablesLine"/> meanwhile), then the switch and the scene's reload, once
    /// the scene does not hold it. Another choice made meanwhile replaces this one; a scene change takes the language over
    /// (<see cref="Flow.GameFlow"/> puts it to use before the next scene).</summary>
    async void SwitchWhenBuilt(int language)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        int transition = Flow.GameFlow.Transition;
        while (GameOptions.PendingLanguage == language && Flow.GameFlow.Transition == transition)
        {
            if (GameOptions.PendingLanguageTables() is not { } tables) return;
            if (!tables.IsCompleted)
            {
                LanguageTablesLine.ShowWhile(tables);
                await tables;
                continue;   // the language can have a newer build: chosen again after another one stopped this
            }
            // no scene for a moment: it is being built again for another reason
            var scene = tree.CurrentScene;
            if (scene != null && scene is not ILanguageScene) return;
            if (scene is ILanguageScene { LanguageReloadHeld: false } ready)
            {
                if (GameOptions.ApplyPendingLanguage()) Callable.From(ready.ReloadForLanguage).CallDeferred();
                return;
            }
            await tree.ToSignal(tree.CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        }
    }

    /// <summary>Ours: one of our own keys in the language in use (the Flash table with our translation file and English).</summary>
    public string OwnText(string key) => new UiAssets(packs).Str(key);

    /// <summary>CGuideManager::IsRestricted (@0x14138c900): a running guide event holds the limit; none offline (no guide).</summary>
    public bool GuideRestricted(int n) => n >= 0 && n < Ms2.Ui.Guide.GuideManager.LimitCount
        && Ms2.Ui.Guide.GuideManager.Current?.IsRestricted((Ms2.Ui.Guide.GuideLimit)n) == true;

    public void SaveGameSettings() => GameOptions.Save();
    public int FailedWrites => SettingsFile.FailedWrites;
    public void SaveCharacterSettings() => GameOptions.SaveCharacterSettings();
    /// <summary>CBuddyManager::SendBuddyMode20 (@0x140ae55a0, buddymanager.cpp:243): Buddy mode 20 with auto-reject flag.</summary>
    public Action<bool> BuddyMode20Sent;
    public void SendBuddyMode20()
    {
        bool autoReject = AccountCommunity.DisableBuddyRequest;
        if (BuddyMode20Sent != null) BuddyMode20Sent(autoReject);
        else Net.LiveSession.Instance?.SendBuddyAutoReject(autoReject);
    }
    public void OpenSecondaryPassword() => GD.Print("options: the secondary password dialog is not available");

    public GameOption.GamePad GamePad => GameOptions.GamePad;
    public PersonalInfoAgreement Agreement => GameOptions.Agreement;

    /// <summary>SetGamepadEnabled (@0x14125f670): the block's switch, the HUD followers and the character file.</summary>
    public void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify) => GameOptions.SetGamepadEnabled(stored, use, notify);

    /// <summary>gameoptiongamepad.cpp:195-201: in the pad's cursor mode the HUD cursor is unlocked and shows the hand.</summary>
    public void ResetPadCursorIfCursorMode()
    {
        if (!Ms2.Ui.PadInput.Shared.CursorMode || MouseCursorLayer.Cursor is not { } c) return;
        c.Unlock();
        c.ChangeType(Ms2.Ui.MouseCursorController.Hand);
    }

    /// <summary>GetUGCMapInfo() != 0: the local home's map info is known (set by ResponseCube mode 0x14, <see cref="Net.LiveSession.Home"/>).
    /// Without it MyPC::SendHouseSetting returns at once, as the client does.</summary>
    public Func<bool> HasUgcMapInfo = () => Net.LiveSession.Instance?.Home.HasInfo == true;

    /// <summary>MyPC::SendHouseSetting (@0x141530720): the RequestCube 0x18 packet, then with feature 0x117 the agreement's group 1 takes the kind's flag and goes out as 0xC0.
    /// The callers are Ms2.Ui.Hud.HouseVisitQuestion (wired) and HomeOptionController (its host, HomeOptionHost, is made by HudScene.OpenHomeOption; opened by the home menu's OnHomePriority, HomeMenuDialogController).</summary>
    public void SendHouseSetting(int kind, string value, bool flag)
    {
        if (HasUgcMapInfo == null || !HasUgcMapInfo()) return;
        Net.LiveSession.Instance?.SendHouseSetting((byte) kind, value, flag);
        if (!IsFeatureEnabled(0x117)) return;
        int group = HouseSettingAgreement.Apply(Agreement, kind);
        if (group != 0) SendAgreement(group);
    }

    public void SendAgreement(int group) => Net.LiveSession.Instance?.SendPersonalInfoAgreement(group, (int)Agreement.Flags);
    /// <summary>The reminder the game menu's option entry and the system menu's option entry show (SetNotifyRedCircle7Flag,
    /// UISystemMenuDialog::SetRedCircle).</summary>
    public event Action<bool> AgreementReminder;

    /// <summary>CPersonalInfoAgreement::FUN_141262090 (@0x141262090): with feature 0x117 on, the game menu's option entry, the
    /// system menu's option entry and the options dialog's agreement tab show a red circle while group 0 is not agreed.
    /// Returns first while WorldService::HasTutorial (the field has a tutorialType; HudScene sets it from the field table).
    /// The only caller the client has that is reached on the Korean service is the dialog's (gameoptionpersonalinfoagreement.cpp:163, :179);
    /// the scene-entry caller SetFlagsAndRefresh (scenestategame.cpp:11161-11168) needs DAT_143ab0248 == 3 (China), so it is not called here.</summary>
    public Func<bool> HasTutorial = () => false;
    public void RefreshAgreementReminders()
    {
        if (HasTutorial()) return;
        if (!IsFeatureEnabled(0x117)) return;
        bool show = !Agreement.HasGroupAgreement(0);
        AgreementReminder?.Invoke(show);
        Dialog?.SetAgreementRedCircle(show);
    }
    /// <summary>CGameOptionPersonalInfoAgreement::vfunc_5 "OnDetail" (@0x140a45e50): OpenLink of the PersonalInfoAgreementURL constant.</summary>
    public void OpenAgreementDetail() => WebBrowser.Navigate(Ms2.Ui.FeatureElements.Constants(packs).String("PersonalInfoAgreementURL", ""));

    public GameOption Options => GameOptions.Current;
    public ScreenModes Modes => ScreenMode.Modes;
    public string AdapterName => RenderingServer.GetVideoAdapterName();

    /// <summary>Cached CGameOption::GetBenchmarkLevel (gameoption.cpp:1943) for Reset to Defaults and the 0x84d hardware warning.</summary>
    public int BenchmarkLevel => ScreenMode.BenchmarkLevel(packs);

    public bool IsHdrSupported(int level) => table.IsHdrSupported(level);
    public bool IsShimmerSupported(int level) => table.IsShimmerSupported(level);

    public XDocument DefaultGameDocument
    {
        get
        {
            if (defaultsRead) return defaults;
            defaultsRead = true;
            const string entry = "table/default/defaultgameoption.xml";
            if (packs.Exists("Xml", entry))
                defaults = PackXml.Parse(packs.Read("Xml", entry));
            return defaults;
        }
    }

    public (int Width, int Height) ScreenSize
    {
        get { var s = DisplayServer.ScreenGetSize(ScreenMode.Screen); return (s.X, s.Y); }
    }

    public void ApplyWindow(WindowRequest request) => ScreenMode.ApplyRequest(request);

    /// <summary>SetQuality(state, quality, 0) @0x14125e1f0: the quality (the mirror flag m_b1f is not kept here).</summary>
    public void SetQuality(GameOption.Graphic state, int quality) => state.Quality = quality;

    /// <summary>SetHdr @0x14125e300 (gameoptionstruct.cpp:2081-2090): the switch, then the running field's post-processing
    /// switch and light scale (Field.ApplyHdr).</summary>
    public void SetHdr(GameOption.Graphic state, bool on)
    {
        state.DisplayHdr = on;
        Field.Active?.ApplyHdr(state);
    }

    /// <summary>SetShimmer @0x14125e3b0 (gameoptionstruct.cpp:2093-2109): the switch, then the running field's shimmer pass
    /// (Field.ApplyShimmer).</summary>
    public void SetShimmer(GameOption.Graphic state, bool on)
    {
        state.DisplayShimmer = on;
        Field.Active?.ApplyShimmer(state);
    }

    /// <summary>CEffectService::FUN_1411a8880(step) (effectservice.cpp:2151-2155): the effect step, clamped to 1..3. The effects
    /// being made read it (<see cref="Ms2.Formats.World.EffectLod"/>), and a running one of duration 0 walks its Eff_LOD tags again.</summary>
    public void SetEffectStep(int step) => Ms2.Formats.World.EffectLod.Set(step);
    /// <summary>Live shadow-level apply (CMainSystem::ApplyFrameLimit @0x141474450 -> SetFrameLimit @0x141610410 ->
    /// FUN_141610490 @0x141610490): updates the active field's sun, map object, prop, cube and character shadows at once.</summary>
    public void SetShadowLevel(GameOption.Graphic state, int level)
    {
        state.ShadowLevel = level;
        Field.Active?.ApplyShadowLevel(level);
    }
    /// <summary>FUN_14125e4b0: the world (root) viewport's multisampling at once (RendererSettings); the client's renderer
    /// takes it at its next start.</summary>
    public void SetMultisampling(GameOption.Graphic state, int fbMode) =>
        RendererSettings.ApplyMultisample((Engine.GetMainLoop() as SceneTree)?.Root, fbMode);
    /// <summary>FUN_14125e5b0: the window's vsync at once (RendererSettings); the client's renderer takes it at its next start.</summary>
    public void SetVsync(GameOption.Graphic state, bool on) => RendererSettings.ApplyVsync(on);
    /// <summary>The HUD's frame rate dialog (UIPerformanceDialog 0x4e7d): opened when shown, else closed.</summary>
    public Action<bool> FrameRateShown;
    /// <summary>gameoption.cpp:1339-1342, on Apply: OpenDialog(0x4e7d) when the frame rate is shown, else CloseDialog(0x4e7d).</summary>
    public void ShowFrameRate(bool shown) => FrameRateShown?.Invoke(shown);
    /// <summary>
    /// WorldService::FUN_141bd41d0 / FUN_141bd4260 (gameoption.cpp:1442-1448, worldservice_1.cpp:7271-7292):
    /// toggles weapon/gear enchant effect visibility across field PCs (HudScene.ToggleEnchantGlows: each character's
    /// CEquipment::FUN_1411e6e70 / FUN_1411ea320 through EquipApplier.RefreshEnchantGlow).
    /// </summary>
    public Action<bool> EnchantEffectToggled;
    public void EnchantEffectChanged(bool on) => EnchantEffectToggled?.Invoke(on);

    public SoundFlag SoundFlag => GameOptions.SoundFlag;
    /// <summary>CInstrumentManager::GetRefs() > 0 (gameoptionstruct.cpp:2730): suppresses BGM when bOffBgmWhilePlayInstrument is set.</summary>
    public Func<bool> IsInstrumentPlaying;
    public bool InstrumentPlaying => IsInstrumentPlaying?.Invoke() ?? false;
    /// <summary>g_bAppActive: the window has the focus (<see cref="SoundMix.AppActive"/>, set by FieldAudio's focus notification).</summary>
    public bool AppActive => SoundMix.Shared.AppActive;
    public void ApplySoundVolumes(SoundVolumes volumes) => FieldAudio.ApplyVolumes(volumes);
    /// <summary>
    /// CGameOptionSoundDefault::vfunc_10 (@0x1412585a0): refreshes active instrument volume from SoundOption via
    /// CInstrumentManager::UpdateVolume(true) (gameoptionstruct.cpp:645, instrumentmanager.cpp:1265).
    /// SoundDefaultPage.Save() already calls ApplySoundVolumes immediately prior, so this only notifies the instrument player.
    /// </summary>
    public Action InstrumentVolumeUpdated;
    public void UpdateInstrumentVolume() => InstrumentVolumeUpdated?.Invoke();

    // ---- the Game pages --------------------------------------------------------------------------------------------

    public GameOption.AccountCommunity AccountCommunity
    {
        get => GameOptions.AccountCommunity;
        set => GameOptions.AccountCommunity = value;
    }

    XDocument defaultAccount;
    bool defaultAccountRead;

    public XDocument DefaultAccountDocument
    {
        get
        {
            if (defaultAccountRead) return defaultAccount;
            defaultAccountRead = true;
            const string entry = "table/default/defaultaccountoption.xml";
            if (packs.Exists("Xml", entry))
                defaultAccount = PackXml.Parse(packs.Read("Xml", entry));
            return defaultAccount;
        }
    }

    public GameOption.CharacterFlag MouseControlFlag => GameOptions.MouseControl;
    public GameOption.CharacterFlag LearningQuestFlag => GameOptions.LearningQuest;

    /// <summary>CMouseController::HasMode (@0x140ad21b0): click-to-move on the active field (<see cref="Field.MouseMode"/>);
    /// it picks the fov step the camera page shows and stores (GetCameraFovStep @0x14125b6e0).</summary>
    public bool MouseCameraMode => Field.Active?.MouseMode ?? false;

    public void PageMessageBox(int stringId, string tag, OptionPage listener) =>
        MessageBoxQueue.ShowMessageBox(Common(stringId), 1, new Listener(listener.Answer, false), tag);

    /// <summary>ShowMessageBox(text, type, page, tag) for the key edit's questions and notices. The listener is made per box.</summary>
    public void PageTextBox(string text, int type, string tag, OptionPage listener) =>
        MessageBoxQueue.ShowMessageBox(text, type, new Listener(listener.Answer, false), tag);

    /// <summary>The display keep question: a yes/no box with the client's countdown line (0x2b8 s_msg_popup_time); when the
    /// countdown runs out the box answers 1, like Esc.</summary>
    public void PageTimedBox(string text, string tag, int seconds, OptionPage listener)
    {
        var box = MessageBoxQueue.Create(1, text, new Listener(listener.Answer, false), tag);
        box.SetTimer(seconds, 1, MessageBoxData.Common(0x2b8));
        MessageBoxQueue.Show(box);
    }

    public long NowMs => System.Environment.TickCount64;

    /// <summary>FUN_141901390(release, 0x4ef3): the player's move keys are held back while a key cell waits for its key.</summary>
    public void BlockKeys(bool release) => Ms2.Ui.KeyInput.Move(release, GameOptionController.KeyEditLayer);

    /// <summary>MS2InputService::GetPadKind through DetectGamePad's rules (<see cref="Ms2.Ui.PadKinds.Detect"/>). STILL-OPEN: Godot
    /// does not tell XInput from DirectInput pads; a pad whose name says Xbox, XInput or Steam counts as the XInput one
    /// (<see cref="Ms2.Ui.PadKinds.IsXInputName"/>), every other connected pad as the DirectInput8 (dual) one.</summary>
    public int GetPadKind() => DetectPadKind(IsFeatureEnabled(0xb5));

    /// <summary><see cref="GetPadKind"/> without a host: <paramref name="padFeature"/> is feature 0xb5. Follows the single
    /// active joypad chosen by <see cref="Ms2Godot.Movement.PadPoll"/> so HUD icons and button reads always agree.</summary>
    public static int DetectPadKind(bool padFeature) => ShotPadKind != 0 ? ShotPadKind : Ms2Godot.Movement.PadPoll.DetectedKind(padFeature);

    /// <summary><see cref="DetectPadKind"/> with the pad option not counted (<see cref="Ms2Godot.Movement.PadPoll.SearchKind"/>).</summary>
    public static int SearchPadKind(bool padFeature) => ShotPadKind != 0 ? ShotPadKind : Ms2Godot.Movement.PadPoll.SearchKind(padFeature);

    /// <summary>GetInputDeviceName (@0x141900b70, uicommon.cpp:1398) now: the pad family the prompts show, else the mouse mode
    /// (<see cref="Ms2.Ui.PadKinds.InputDeviceName"/>).</summary>
    public static string InputDeviceName(Ms2.Formats.Pack.PackSet packs)
    {
        bool padFeature = Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, Ms2.Ui.FeatureTable.Names[0xb5 - 1]);
        return Ms2.Ui.PadKinds.InputDeviceName(Ms2.Ui.PadPrompts.Effective(Settings.PadPromptStyle, DetectPadKind(padFeature), Ms2Godot.Movement.PadPoll.Model), GameOptions.MouseControl.Value);
    }

    /// <summary>A shot's pad (<c>--pad-shot</c>, a headless run has no pad): the pad kind every prompt reads, 0 = the connected pad.</summary>
    public static int ShotPadKind;

    /// <summary>The HUD's opener of UIKeySettingSelectDialog, for a key reset on global data; the front end has none, and a
    /// touch device resets to the keyboard's file.</summary>
    public Action KeySettingSelectAsked;
    public bool PicksKeyLayout => KeySettingSelectAsked != null && Ms2.Ui.LobbyFeatures.RegionOf(packs) == 2
        && Ms2.Ui.Hud.KeySettingSelectController.AsksByItself(IsFeatureEnabled(0xaf), TouchDisplay.Device);
    public void OpenKeySettingSelect() => KeySettingSelectAsked?.Invoke();

    public void ResetMessageBox(string padArg, Func<int, string, bool> callback)
    {
        var box = MessageBoxQueue.Create(6, common("s_gameoption_input_reset_message"), null, "");
        box.Args.Add(padArg);
        box.SetButtonPreset(2);
        box.Callback = (button, data) => callback(button, data.Args.Count > 0 ? data.Args[0] : "");
        MessageBoxQueue.Show(box);
    }

    /// <summary>CGameOptionCamera::vfunc_10's camera part (gameoption.cpp:505-534): the active field's camera and background
    /// transparency take the saved block (<see cref="Field.ApplyCameraOption"/>); without a field the next field load reads it.</summary>
    public void ApplyCamera(GameOption.Camera camera)
    {
        Net.CameraShakes.Effects.Strength = CameraOptions.VibrateScale(camera.VibrateEffect, Settings.CameraShakeStrength);
        Field.Active?.ApplyCameraOption(camera);
    }

    public int CameraShakeStrength => Settings.CameraShakeStrength;

    public string CameraShakeStrengthLock => Settings.SourceOfCameraShakeStrength() switch
    {
        Settings.Source.Environment => "Set by the environment (MS2_CAMERA_SHAKE_STRENGTH).",
        Settings.Source.LocalCfg => "Set in local.cfg.",
        _ => null,
    };

    public void SaveCameraShakeStrength(int effectivePercent, int lastNonZeroPercent)
    {
        if (Settings.SourceOfCameraShakeStrength() != Settings.Source.Player) return;
        if (effectivePercent > 0)
        {
            var err = Settings.SaveCameraShakeStrength(lastNonZeroPercent);
            if (err != Error.Ok) GD.PushWarning($"options: {Settings.UserConfig} camera shake_strength not saved ({err})");
        }
        Net.CameraShakes.Effects.Strength = CameraOptions.ClampVibrateStrength(effectivePercent) / 100f;
    }
    /// <summary>The HUD's UIDamageEffect::SetAlpha, null without a HUD.</summary>
    public Action<int> DamageEffectAlpha;

    /// <summary>CGameOptionInterface::vfunc_10's hosted part (gameoptionstruct.cpp:388): the damage effect's SetAlpha with
    /// the option's damageEffectAlpha. The individual (0x4edf) and chaos (0x4f23) meters are hosted.</summary>
    public void ApplyInterface(GameOption.Interface state)
    {
        IndividualMeterShown?.Invoke(state.EnableIndividualDamageMeter && state.IndividualDamageMeterAllowed);   // :367-375, IsIndividualDamageMeterOn(&m_state)
        ChaosMeterShown?.Invoke(state.EnableChaosDamageMeter && state.ChaosDamageMeterAllowed);                 // :376-384, IsChaosDamageMeterOn(&m_state)
        DamageEffectAlpha?.Invoke(state.DamageEffectAlpha);
    }
    /// <summary>The HUD's chaos damage meter (UIChaosDPSDialog 0x4f23): opened while the meter is on and in a party, else closed.</summary>
    public Action<bool> ChaosMeterShown;
    /// <summary>The HUD's personal damage meter (UIIndividualDPSDialog 0x4edf): opened while the meter is on, else closed.</summary>
    public Action<bool> IndividualMeterShown;
    /// <summary>FUN_14125bd20 (gameoptionstruct.cpp:1321-1328): CMouseController::SetEnabled and the upper HUD's input mode indicator,
    /// at once; the HUD hooks it to the active field.</summary>
    public Action<bool> MouseControlApplied;
    public void SetMouseControl(bool on) => MouseControlApplied?.Invoke(on);
    /// <summary>UISwfEntityManager::ResetLayout (@0x1422d21b0, uiswfentitymanager.cpp:384, gameoptionstruct.cpp:243,414):
    /// resets all loaded UI dialogs back to their default layout positions.</summary>
    public Action UiLayoutReset;
    public void ResetUiLayout() => UiLayoutReset?.Invoke();
    /// <summary>CGameOptionInterface::vfunc_11 (@0x141256b50, gameoptionstruct.cpp:396-401): applies the new UI scale and
    /// triggers entity layout refresh only when the clamped scale actually changed.</summary>
    public Action<float> UiScaleApplied;
    public float MinUiScale => UiScale.MinOptionNow();
    public void UiScaleChanged(float scale)
    {
        if (UiScale.SetOptionScale(scale))
            UiScaleApplied?.Invoke(UiScale.OptionScale);
    }
    /// <summary>CGameOptionStatus::vfunc_10's hosted part (gameoptionstruct.cpp:1001-1016): the target HP bar's
    /// FUN_141b4ce20 with m_bDisplayMonsterGaugeValue, FUN_141b4ceb0 with m_bDisplayOnlyMyEffectToMonster, and
    /// UIExpBar/UIAdventureLevelExpBar::SetPointVisible with m_bDisplayExpValue.</summary>
    public void ApplyStatus(GameOption.Status state)
    {
        MonsterGaugeValueShown?.Invoke(state.DisplayMonsterGaugeValue);
        OnlyMyEffectToMonster?.Invoke(state.DisplayOnlyMyEffectToMonster);
        ExpValueShown?.Invoke(state.DisplayExpValue);
    }
    /// <summary>The HUD's UIUpperHpBar HP-number switch, null without a HUD.</summary>
    public Action<bool> MonsterGaugeValueShown;
    /// <summary>The HUD's UIUpperHpBar buff filter switch (FUN_141b4ceb0), null without a HUD.</summary>
    public Action<bool> OnlyMyEffectToMonster;
    /// <summary>The HUD's UIExpBar &amp; UIAdventureLevelExpBar point label switch (gameoptionstruct.cpp:1013-1016).</summary>
    public Action<bool> ExpValueShown;
    /// <summary>MyPC::SendRequestRideMode6 (@0x14152dff0, mypc.cpp:3631, gameoption.cpp:749-754): RequestRide mode 6.</summary>
    public Action<bool> RideModeSent;
    public void SendRideMode(bool disableSingleRiding)
    {
        if (RideModeSent != null) RideModeSent(disableSingleRiding);
        else Net.LiveSession.Instance?.SendRideOption(disableSingleRiding);
    }

    /// <summary>The HUD's quick slots for the input pages (the main player info's); null without a HUD.</summary>
    public IQuickSlots QuickSlots { get; set; }

    /// <summary>NotifySystem.Post(NotifyChangeGameOptionInput(id)) (FUN_1412532f0): raised for the active input page.
    /// Its one listener is UIHouseDemolishDialog::OnNotifyChangeGameOptionInput (unit_14134fc90.cpp:270-282, registered at :156),
    /// HudScene.NotifyGameOptionInput.</summary>
    public event Action<int> InputOptionChanged;
    public void NotifyChangeGameOptionInput(int optionId) => InputOptionChanged?.Invoke(optionId);

    // ---- the input pages --------------------------------------------------------------------------------------------

    IKeyTable keys;

    /// <summary>The HUD's key table when it is up, else one read from the data.</summary>
    public IKeyTable Keys
    {
        get => keys ??= new Ms2.Ui.KeyTable(packs, GameOptions.StringLanguage);
        set => keys = value;
    }

    // ---- the Language page ------------------------------------------------------------------------------------------

    public int Region => GameOptions.RegionIndex;

    GameOptionLocale locale;

    /// <summary>GetLocaleData(0): not in debug mode (IsDebugMode is the GM build's), so the region's row.</summary>
    public GameOptionLocale.Row LocaleData
    {
        get
        {
            if (locale == null)
            {
                const string entry = "table/gameoptionlocale.xml";
                locale = packs.Exists("Xml", entry)
                    ? GameOptionLocale.Parse(PackXml.Parse(packs.Read("Xml", entry)))
                    : new GameOptionLocale();
            }
            return locale.GetLocaleData(Region, false);
        }
    }

    public int RunningVoice => GameOptions.Voice;
    public bool FileExists(string path) => System.IO.File.Exists(path);
    public void TextNotice(string text) => MessageBoxQueue.ShowMessageBox(text, 0, null, "");

    /// <summary>A tab with no controls (no movie loaded): reads null, ignores writes.</summary>
    sealed class NoTab : IOptionTab
    {
        public static readonly NoTab Instance = new();
        public bool? IsSelected(string n) => null;
        public void SetSelected(string n, bool v) { }
        public float? GetValue(string n) => null;
        public void SetValue(string n, float v) { }
        public int? GetSelectedIndex(string n) => null;
        public void SetSelectedIndex(string n, int v) { }
        public string GetText(string n) => null;
        public void SetText(string n, string v) { }
        public void SetEnabled(string n, bool v) { }
        public bool SetItemRows(string n, IReadOnlyList<(string Label, int Index)> r) => false;
        public void SetMenuRowCount(string n, int r) { }
        public int? GetSelectedItemIndex(string n) => null;
        public bool SetKeyRows(int c, int t, IReadOnlyList<KeyRow> r) => false;
        public bool SetClipShown(string n, bool v) => false;
        public bool SetResolutionRows(string n, IReadOnlyList<ResolutionRow> r, int s) => false;
        public int GetResolution(int t) => -1;
    }
}
