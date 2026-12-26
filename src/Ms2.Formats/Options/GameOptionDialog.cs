using System;
using System.Collections.Generic;
using System.Linq;

namespace Ms2.Formats.Options;

// The C++ side of the client's options dialog (UIGameOptionDialog, client/ms2/uigameoptiondialog.cpp; the pages
// CBaseOption, client/ms2/baseoption.cpp, CGameOptionGraphicDefault, client/ms2/gameoption.cpp, CGameOptionSoundDefault,
// client/ms2/gameoptionstruct.cpp), without a UI: the movie's controls and the dialog's own calls go through
// IOptionTab and IGameOptionDialogHost. Method names follow the client's so the options movie binds to them.

/// <summary>The tab's controls as the pages reach them: Unk_GpDialog::GetTabCheckBox / GetTabSlider / GetTabRadioButton /
/// GetTabTextField / GetTabTextInput and the dropdown getter FUN_140cfcf10, all "getTabChild"(name, -1) on the movie. A
/// control the tab does not have reads as null and ignores writes, as the client skips a null pointer. A child of a clip
/// is named "clip.child" (m_playInstrumentStep's m_slider and m_isOffBgm).</summary>
public interface IOptionTab
{
    bool? IsSelected(string name);
    void SetSelected(string name, bool selected);
    float? GetValue(string name);
    void SetValue(string name, float value);
    /// <summary>ASSlider minimum / maximum. A tab without sliders of its own ranges ignores it.</summary>
    void SetRange(string name, float minimum, float maximum) { }
    /// <summary>True when a slider on the current own page may have changed since the last read. Tabs that track
    /// slider events return false while idle so per-frame <see cref="OptionPage.Update"/> avoids AVM2 calls.</summary>
    bool TakeOwnSliderChanged() => true;
    int? GetSelectedIndex(string name);
    void SetSelectedIndex(string name, int index);
    string GetText(string name);
    void SetText(string name, string text);
    /// <summary>UIComponent::SetEnabled ("enabled").</summary>
    void SetEnabled(string name, bool enabled);
    /// <summary>ASDropdownMenu::ClearItems @0x1422dfc10 then AddItemRow @0x1422dfc70 per row ({label, index}); false when
    /// there is no such dropdown.</summary>
    bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows);
    /// <summary>ASDropdownMenu::SetMenuRowCount @0x1422df5f0 ("menuRowCount").</summary>
    void SetMenuRowCount(string name, int rows);
    /// <summary>GetDataProvider()->GetItemAt(GetSelectedIndex()) ("requestItemAt") and its "index" member; null when there is
    /// no dropdown or the item is undefined or null.</summary>
    int? GetSelectedItemIndex(string name);
    /// <summary>RefreshKeyList's list calls: getTabChild("m_keyList", category) keeps its scrollPosition, clears its provider
    /// (FUN_1422dd1d0), pushes the rows (AddItem), restores scrollPosition, invalidates (vfunc_24), then
    /// getTabComponent(tabType).refreshScrollBar(). False when there is no list.</summary>
    bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows);
    /// <summary>Intentional QoL extension: updates the key-settings filter input on <paramref name="tabType"/>.</summary>
    void SetKeyFilter(int tabType, string text) { }
    /// <summary>ASMovieClip::vfunc_3 on a clip found by getTabChild (show 1 / hide 0); false when there is no clip.</summary>
    bool SetClipShown(string name, bool shown);
    /// <summary>The resolution dropdown (FillResolutionCombo @0x14124d080): ClearItems, then SetScrollBar("export_scroll")
    /// for more than 6 rows or SetMenuRowCount(rows), AddItemRow({modeid, label}) per row, SetSelectedIndex, vfunc_24(true).
    /// False when the tab has no m_resolution.</summary>
    bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected);
    /// <summary>GetTabComponent(type)->Invoke("getResolution") (@0x14124bf20): the selected row's modeid, -1 for none.</summary>
    int GetResolution(int tabType);
}

/// <summary>How a saved language change is put to use (<see cref="IGameOptionDialogHost.SwitchLanguage"/>).</summary>
public enum LanguageSwitch
{
    /// <summary>At the next start (the client's way).</summary>
    Restart,
    /// <summary>At once: the open UI shows the new language.</summary>
    Now,
    /// <summary>When the current scene ends (the field's UI is built once per session).</summary>
    NextScene,
}

/// <summary>CKeySettingParam (keytable.cpp LoadKeySettingTable): one row of an input tab's key list.</summary>
public sealed record KeySetting(long Action, int Type, int PrimaryLocked, int SecondaryLocked, int ThirdlyLocked);

/// <summary>What the input pages read of CKeyTable.</summary>
public interface IKeyTable
{
    /// <summary>GetSettingList: the category's rows, null for none.</summary>
    IReadOnlyList<KeySetting> GetSettingList(int category);
    int FindKeyByActionAndPriority(long action, int priority);
    string GetKeyName(int key);
    /// <summary>CStringTable::FUN_1418125b0: the action's label.</summary>
    string ActionName(long action);
    /// <summary>CKeyTable::SendKeysToServer (keytable.cpp:399; gameoptioninputdefault.cpp:392).</summary>
    bool SendKeysToServer() => false;
    /// <summary>CKeyTable::BackupKeys (@0x14142a510, keytable.cpp:568; gameoptioninputdefault.cpp:393,587).</summary>
    void BackupKeys() { }
    /// <summary>CKeyTable::RestoreKeysFromBackup (gameoptioninputdefault.cpp:595).</summary>
    void RestoreKeysFromBackup() { }
    /// <summary>CKeyTable::FUN_1414297e0 (@0x1414297e0, keytable.cpp:429) on DefaultKey.xml, nothing sent (ResetKeysToDefault passes 0,
    /// gameoptioninputdefault.cpp:473).</summary>
    void LoadDefaultKeyboardKeys() { }
    /// <summary>CKeyTable::FUN_141429e60 (@0x141429e60, keytable.cpp:500) on DefaultPSKey.xml (pad kind 2) or DefaultXboxKey.xml
    /// (kinds 1 and 3): the game pad keys only, then sent to the server (ResetKeysToDefault, gameoptioninputdefault.cpp:451-461).</summary>
    bool LoadDefaultPadKeys(int padKind) => false;
    /// <summary>CKeyTable::GetQuickSlotActionCount (@0x14142cbb0): the quick-slot actions m_quickSlotActions holds.</summary>
    int GetQuickSlotActionCount() => 0;
    /// <summary>CKeyTable::GetQuickSlotAction (@0x14142cbe0): the action of quick slot index, 0 past the end.</summary>
    long GetQuickSlotAction(int index) => 0;
    /// <summary>CKeyTable::FindKeyByQuickSlot (@0x14142cb40): the key bound to the slot's action at that priority, 0 for none.</summary>
    int FindKeyByQuickSlot(int index, int priority) => 0;

    // ---- the key edit (gameoptioninputdefault.cpp BeginKeyEdit, the capture in vfunc_8) ----
    /// <summary>CKeyTable::FindSettingParam (@0x141430590): the row of the action in any category; null for none.</summary>
    KeySetting FindSettingParam(long action) => null;
    /// <summary>CKeyTable::GetKeyAction (@0x14142c9e0): the action bound to the key, 0 for none.</summary>
    long GetKeyAction(int key) => 0;
    /// <summary>CKeyTable::IsKeyRebindable (@0x14142cc40).</summary>
    bool IsKeyRebindable(int key) => true;
    /// <summary>CKeyTable::FUN_141430470 (@0x141430470): the action has a row in key setting category 12 (replaced without asking).</summary>
    bool IsListedInCategory12(long action) => false;
    /// <summary>CKeyTable::IsQuickSlotAction.</summary>
    bool IsQuickSlotAction(long action) => false;
    /// <summary>CKeyTable::FUN_141430b10 (@0x141430b10): one of the prefix-only actions 0xc3501..0xc3503.</summary>
    bool IsPrefixOnlyAction(long action) => false;
    /// <summary>CKeyTable::IsGamepadShoulderKey (@0x141430c30): 0x96..0x99.</summary>
    bool IsShoulderKey(int key) => false;
    /// <summary>CKeyTable::IsGamepadKey (@0x14142cc90).</summary>
    bool IsGamepadKey(long key) => false;
    /// <summary>CKeyTable::FUN_141430cb0 (@0x141430cb0): a shoulder key with a d-pad or face button (the combine keys).</summary>
    bool IsShoulderPadCombo(int key) => false;
    /// <summary>CKeyTable::FUN_14142b1c0 (@0x14142b1c0): binds the edited key (slot 0; the shoulder move of a pad shoulder key
    /// first) and marks the table dirty; false when the binding is refused.</summary>
    bool BindEdited(int key, int type, long action, int priority, int oldKey) => false;
}

/// <summary>
/// What the input pages reach of the quick slots (the key table's page and the main player info's slots): the snapshot before a key
/// reset, the put-back on cancel and the refreshes (gameoptioninputdefault.cpp:394-398, 592-638).
/// </summary>
public interface IQuickSlots
{
    /// <summary>CKeyTable::FUN_140a700b0: the current quick slot page.</summary>
    int Page { get; }
    /// <summary>CKeyTable::GetBoundKeys (@0x14142c5d0): the keys with a valid entry, into the list (cleared first).</summary>
    void GetBoundKeys(List<int> into);
    /// <summary>CKeyTable::GetSkillIdByKey (@0x14142dad0).</summary>
    int SkillIdByKey(int key);
    /// <summary>CKeyTable::GetQuickSlotItemUidByKey (@0x14142ded0).</summary>
    long ItemUidByKey(int key);
    /// <summary>CKeyTable::FindQuickSlotBySkillAndItemUid (@0x14142e090): -1 for none.</summary>
    int FindSlot(int skillId, long itemUid);
    /// <summary>FUN_14092f690 (QuickSlotEdit.Add): puts the entry on the page's slot and sends KeyTable mode 3 (not in a skill set).</summary>
    void Put(int skillId, int itemId, long itemUid, int page, int slot);
    /// <summary>UIMainPlayerInfo::RefreshQuickSlots (@0x1419f19c0), when the main player info (0x4e5f) is open.</summary>
    void Refresh();
    /// <summary>UIMainPlayerInfo::UpdateModifiedKeys (@0x1419f1e60), when the main player info (0x4e5f) is open.</summary>
    void UpdateModifiedKeys();
}

/// <summary>One row of RefreshKeyList's list: keyGUID is the action as a string, or the int 0x49409.</summary>
public sealed record KeyRow(string Label, object KeyGuid, string PrimaryKey, string SecondaryKey, string ThirdlyKey,
    bool PrimaryEnable, bool SecondaryEnable, bool ThirdlyEnable, int IsGamePad)
{
    /// <summary>Intentional QoL extension: true when at least one unlocked, non-prefix-only slot on this row is bound.</summary>
    public bool IsClearable()
    {
        if (PrimaryEnable && !string.IsNullOrEmpty(PrimaryKey)) return true;
        if (SecondaryEnable && !string.IsNullOrEmpty(SecondaryKey) && !Equals(KeyGuid, 0x49409)) return true;
        if (IsGamePad != 0 && ThirdlyEnable && !string.IsNullOrEmpty(ThirdlyKey) && !IsPrefixOnlyGuid(KeyGuid)) return true;
        return false;
    }

    static bool IsPrefixOnlyGuid(object guid) =>
        guid is string s && (s == "800001" || s == "800002" || s == "800003");
}

/// <summary>What the dialog and its pages call outside the movie's tab.</summary>
public interface IGameOptionDialogHost
{
    IOptionTab Tab { get; }
    /// <summary>The movie root's Invoke (m_30->Invoke): "initData", "setTabComponent", "enableAgreementTabButtonRedCircle".</summary>
    void Invoke(string method, params object[] args);
    /// <summary>A root Invoke read as text (FUN_141277dd0): "getCurrentTabName", "getCurrentCategoryName".</summary>
    string InvokeString(string method);
    /// <summary>FUN_140d73bc0(id, 1, this, tag): a yes/no box of a common string; the answer comes back through
    /// <see cref="GameOptionDialog.OnMessage"/> with the tag.</summary>
    void MessageBox(int stringId, string tag);
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): a notice box of a common string, no answer.</summary>
    void Notice(int stringId);
    /// <summary>CreateMessageBox(0x18) with three buttons, the title, and FUN_140d73c60 (@0x141943a30). The answer comes
    /// back through <see cref="GameOptionDialog.OnMessage"/> with an empty tag: 0 all pages, 1 this page, 2 cancel.</summary>
    void ResetBox(string title, string allPages, string currentPage, string cancel);
    /// <summary>GetStringCommon(id).</summary>
    string Common(int id);
    /// <summary>GetStringCommonByKey(key).</summary>
    string CommonByKey(string key);
    /// <summary>FormatStringId(id, args...): common string id formatted with the client's {n} / {n:spec} fields.</summary>
    string FormatStringId(int id, params object[] args);
    /// <summary>m_apply.SetEnabled (SetApplyEnabled @0x141943820).</summary>
    void SetApplyEnabled(bool enabled);
    /// <summary>UIDialog::vfunc_67: the dialog closes.</summary>
    void CloseDialog();
    /// <summary>UIDialog::vfunc_55: the dialog is closed; checked before the tab and key handlers.</summary>
    bool IsClosed { get; }
    bool IsFeatureEnabled(int feature);
    /// <summary>MS2InputService::GetPadKind (m_nPadKind, FUN_140a58540): 0 none, 1 XInput pad, 2 DualShock pad, 3 Steam pad.</summary>
    int GetPadKind() => 0;
    /// <summary>CreateMessageBox(6, s_gameoption_input_reset_message), AddStringArg(<paramref name="padArg"/>), SetButtonPreset(2) and
    /// the callback FUN_1412523d0 (vfunc_12 @0x141251e90): the callback gets the clicked button and the string arg.</summary>
    void ResetMessageBox(string padArg, Func<int, string, bool> callback) { }
    /// <summary>The global client with its feature 0xc2 "MouseContoller" (0xaf here) on: a key reset without a pad opens the key layout
    /// window (<see cref="OpenKeySettingSelect"/>) and loads no file (global 0x1409c1670).</summary>
    bool PicksKeyLayout => false;
    /// <summary>CUIService::OpenDialog of UIKeySettingSelectDialog (0x4f65, 0x4f6b in the global client).</summary>
    void OpenKeySettingSelect() { }
    /// <summary>DAT_143ab2914, compared with 0x32 for bNewBuild.</summary>
    int BuildNumber { get; }
    /// <summary>Our own page list entry (not the client's): the movie adds it after its own entries (and after our entries
    /// added before it in this load) and returns the movie index of its tab, or 0 when it has no place for it (then the
    /// dialog does not show that page).</summary>
    int AddOwnTab(IOwnOptionTab tab) => 0;
    /// <summary>Enables our own pages' tab buttons. The movie's setLobbyTab (simple mode) keeps only buttons 1, 2 and 4
    /// usable, a rule written for the client's own buttons; our pages hold graphics and reading settings, so they stay
    /// usable there.</summary>
    void EnableOwnTab() { }
    /// <summary>True when the Experimental Combat readability damage_text_scale override (user://settings.cfg) is active,
    /// so the retail Interface slider (50..150%) is disabled to maintain a single active source of truth.</summary>
    bool IsDamageTextScaleOverridden => false;
    /// <summary>FUN_140651390, the locale passed to initData.</summary>
    string Locale { get; }
    /// <summary>GFxSceneService::GetSceneId.</summary>
    int SceneId { get; }
    /// <summary>CGuideManager::IsRestricted(n).</summary>
    bool GuideRestricted(int n);
    /// <summary>CGameOption::SaveGameSettings.</summary>
    void SaveGameSettings();
    /// <summary>Ours: how many times since the start a file with settings could not be written (read-only, a full disk). The client
    /// says nothing then.</summary>
    int FailedWrites => 0;
    /// <summary>CGameOption::SaveCharacterSettings.</summary>
    void SaveCharacterSettings();
    /// <summary>CBuddyManager::SendBuddyMode20.</summary>
    void SendBuddyMode20();
    /// <summary>FUN_140d86260()->vfunc_24, the secondary password dialog.</summary>
    void OpenSecondaryPassword();

    /// <summary>The quick slots the input pages snapshot and put back; null = no HUD (nothing is snapshotted or put back).</summary>
    IQuickSlots QuickSlots => null;
    /// <summary>FUN_1412532f0's post: NotifySystem.Post(NotifyChangeGameOptionInput(optionId)).</summary>
    void NotifyChangeGameOptionInput(int optionId) { }

    /// <summary>CGameOption +0x1a0, the stored gamepad block (GetGamepadState @0x140a58500).</summary>
    GameOption.GamePad GamePad { get; }
    /// <summary>SetGamepadEnabled (@0x14125f670): the block's Use, the input service, the player info's skill slots, the upper
    /// hud's gamepad mode, then SaveCharacterSettings. <paramref name="stored"/> is the block whose Use is set.</summary>
    void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify);
    /// <summary>Opens movie tab <paramref name="index"/> (counted from 1) in the open dialog, as a click on its page list
    /// entry and category does. False when the dialog is closed or has no such tab.</summary>
    bool ShowTab(int index) => false;
    /// <summary>The pad page's save after SetGamepadEnabled (gameoptiongamepad.cpp:195-201): with the input service in the pad's
    /// cursor mode (FUN_140a58520, m_nCursorMode), the HUD mouse cursor (GetMouseCursor(6)) is unlocked and shows type 0, the
    /// hand. The cursor mode itself stays on.</summary>
    void ResetPadCursorIfCursorMode() { }
    /// <summary>CGameOption +0x1b4, the stored agreement (GetPersonalInfoAgreement @0x140a46860).</summary>
    PersonalInfoAgreement Agreement { get; }
    /// <summary>CPersonalInfoAgreement::SendAgreement (@0x141261dd0): SendOp 0xC0 with the group and the stored flags.</summary>
    void SendAgreement(int group);
    /// <summary>CPersonalInfoAgreement::FUN_141262090 (@0x141262090): the reminders follow whether group 0 is agreed.</summary>
    void RefreshAgreementReminders();
    /// <summary>CPersonalInfoAgreement::OpenLink (@0x141262650) of the detail page.</summary>
    void OpenAgreementDetail();

    // Graphic page applies (FUN_14124ce20 @0x14124ce20, vfunc_10 @0x14124d6a0)
    GameOption Options { get; }
    ScreenModes Modes { get; }
    /// <summary>The adapter name for m_devicename (GPUManager::GetAdapterName).</summary>
    string AdapterName { get; }
    /// <summary>CGameOption::GetBenchmarkLevel.</summary>
    int BenchmarkLevel { get; }
    /// <summary>CGraphicOptionTable::IsHdrSupported / IsShimmerSupported (graphicoptiontable.cpp:120-146): the level is at
    /// least the table's "hdr" / "shimmer" level (Table/graphicOption.xml), false when the table has none.</summary>
    bool IsHdrSupported(int level);
    bool IsShimmerSupported(int level);
    /// <summary>CGameOption::m_docGameDefault (FUN_1412442a0), DefaultGameOption.xml of the default option folder
    /// (GetOptionFilePath(0, true), gameoption.cpp:1693-1698); null when it could not be read.</summary>
    System.Xml.Linq.XDocument DefaultGameDocument { get; }
    /// <summary>GetSystemMetrics(SM_CXSCREEN / SM_CYSCREEN).</summary>
    (int Width, int Height) ScreenSize { get; }
    /// <summary>FUN_14151f6e0 (messageboxqueue.cpp:110): the message box layer takes a box.</summary>
    bool MessageBoxFree { get; }
    /// <summary>FUN_14151f200 (messageboxqueue.cpp): the shown box closes and the newest queued one shows, as a listener does
    /// on its answer.</summary>
    void NextMessageBox();
    /// <summary>The window request of FUN_14125e910 (ScreenModes.Switch) to carry out.</summary>
    void ApplyWindow(WindowRequest request);
    /// <summary>SetQuality(state, quality, 0) on the page state (@0x14125e1f0).</summary>
    void SetQuality(GameOption.Graphic state, int quality);
    /// <summary>SetHdr (@0x14125e300).</summary>
    void SetHdr(GameOption.Graphic state, bool on);
    /// <summary>SetShimmer (@0x14125e3b0).</summary>
    void SetShimmer(GameOption.Graphic state, bool on);
    /// <summary>CEffectService::FUN_1411a8880(step).</summary>
    void SetEffectStep(int step);
    /// <summary>Live shadow-level apply (CMainSystem::ApplyFrameLimit @0x141474450 / SetFrameLimit @0x141610410 /
    /// FUN_141610490 @0x141610490): the client does not call this from FUN_14124ce20 so shadow changes only take effect
    /// after a field change; our host updates the active field immediately.</summary>
    void SetShadowLevel(GameOption.Graphic state, int level) { }
    /// <summary>FUN_14125e4b0(state, framebuffer mode) on a changed antialiasing index, the mode from
    /// <see cref="GraphicOptionTable.GetMultisampleValue"/>. The client's body is empty and its renderer takes the mode when it
    /// is created at the next start; the game applies it to the world viewport at once.</summary>
    void SetMultisampling(GameOption.Graphic state, int fbMode);
    /// <summary>FUN_14125e5b0(state, on) on a changed vsync. Empty in the client (the renderer takes it at the next start);
    /// the game applies it to the window at once.</summary>
    void SetVsync(GameOption.Graphic state, bool on);
    /// <summary>OpenDialog / CloseDialog of dialog 0x4e7d, the frame rate.</summary>
    void ShowFrameRate(bool shown);
    /// <summary>WorldService FUN_141bd41d0 (on) / FUN_141bd4260 (off).</summary>
    void EnchantEffectChanged(bool on);

    // Sound page applies (vfunc_10 @0x1412585a0)
    /// <summary>CGameOption::FUN_1411b1f30, the sound flag block (disableJobSound).</summary>
    SoundFlag SoundFlag { get; }
    /// <summary>The instrument manager has refs (FUN_14125fe20's bgm test).</summary>
    bool InstrumentPlaying { get; }
    /// <summary>g_bAppActive.</summary>
    bool AppActive { get; }
    /// <summary>The volumes of FUN_14125fe20 for CSoundEventMgr and the sound service.</summary>
    void ApplySoundVolumes(SoundVolumes volumes);
    /// <summary>CInstrumentManager::UpdateVolume(true).</summary>
    void UpdateInstrumentVolume();

    // ---- the Game pages (Camera, Interface, Status, Battle, Community) ----
    /// <summary>CGameOption's account block (m_account, AccountOption.xml), the Community page's request switches.</summary>
    GameOption.AccountCommunity AccountCommunity { get; set; }
    /// <summary>CGameOption::FUN_1412442c0, DefaultAccountOption.xml (the Community page's reset).</summary>
    System.Xml.Linq.XDocument DefaultAccountDocument { get; }
    /// <summary>GetInterfaceChar: the character file's "interface"/"EnableMouseControl".</summary>
    GameOption.CharacterFlag MouseControlFlag { get; }
    /// <summary>GetStatusChar: the character file's "status"/"displayLearningQuestV2".</summary>
    GameOption.CharacterFlag LearningQuestFlag { get; }
    // ---- the input pages ----
    /// <summary>GetKeyTable().</summary>
    IKeyTable Keys { get; }

    // ---- the Language page ----
    /// <summary>DAT_143ab0248, the client region (0 KR, 1 JP, 2 NA, 3 CN).</summary>
    int Region { get; }
    /// <summary>CLocaleLanguage::GetLocaleData(0) @0x14064f070: gameoptionlocale.xml's row for the region (the last row in
    /// debug mode); null without the table.</summary>
    GameOptionLocale.Row LocaleData { get; }
    /// <summary>GetVoice @0x1406516c0: the voice set at start (CGameOption::LoadLanguageOption, gameoption.cpp:1847).</summary>
    int RunningVoice { get; }
    /// <summary>_access(path, 0) == 0: the CN voice check's sound files.</summary>
    bool FileExists(string path);
    /// <summary>ShowMessageBox(text, 0, 0, ""): a notice with the given text.</summary>
    void TextNotice(string text);
    /// <summary>
    /// Ours (the client asks for a restart, s_gameoption_voice_select_restart): puts a saved language change to use. The
    /// default keeps the client's restart; a host that switches says whether the open UI took the language at once
    /// (<see cref="LanguageSwitch.Now"/>) or takes it when its scene ends (<see cref="LanguageSwitch.NextScene"/>).
    /// </summary>
    LanguageSwitch SwitchLanguage(int language) => LanguageSwitch.Restart;
    /// <summary>Ours: the text of one of our own string keys (<see cref="Ms2.Formats.World.GameStrings.OwnFlashText"/>) in the
    /// language in use; the default reads our English.</summary>
    string OwnText(string key) => Ms2.Formats.World.GameStrings.OwnFlashText.TryGetValue(key, out var text) ? text : key;
    /// <summary>CMouseController::HasMode: the mouse camera is on (GetCameraFovStep / SetCameraFovStep pick its fov step).</summary>
    bool MouseCameraMode { get; }
    /// <summary>ShowMessageBox(BlockFormat(id), 1, page, tag): a yes/no box whose answer goes to the page's
    /// <see cref="OptionPage.Answer"/> (its OnMessage for the client's tags).</summary>
    void PageMessageBox(int stringId, string tag, OptionPage listener);

    /// <summary>ShowMessageBox(text, type, page, tag): a box with the given text whose answer goes to the page's
    /// <see cref="OptionPage.Answer"/> (its OnMessage for the client's tags).</summary>
    void PageTextBox(string text, int type, string tag, OptionPage listener) { }

    /// <summary>A yes/no box with the given text and a countdown of <paramref name="seconds"/> (the s_msg_popup_time line);
    /// when it runs out the box answers 1 (no). The answer goes to the page's <see cref="OptionPage.Answer"/>. Ours: the
    /// display keep question (<see cref="GraphicOptionPage.KeepDisplayTag"/>). A host without a countdown asks without one.</summary>
    void PageTimedBox(string text, string tag, int seconds, OptionPage listener) => PageTextBox(text, 1, tag, listener);

    /// <summary>The page timer's clock, in milliseconds (the client's Timer reads its own).</summary>
    long NowMs => Environment.TickCount64;

    /// <summary>FUN_141901390(release, 0x4ef3): blocks (false) or releases (true) the player's keys for the dialog.</summary>
    void BlockKeys(bool release) { }

    /// <summary>CGameOptionCamera::vfunc_10's camera side (@0x141248f10): the field's camera option switch, CameraMgr's
    /// scale and loose steps, and BGTransparencyMgr::SetUserFlags.</summary>
    void ApplyCamera(GameOption.Camera camera);
    /// <summary>Port extension: stored camera shake strength (0..150, default 100) in user://settings.cfg ([camera] shake_strength).
    /// When GameOption.xml's vibrateEffect is false, this holds the last non-zero strength to restore on re-enable.</summary>
    int CameraShakeStrength => CameraOptions.DefaultVibrateStrength;
    /// <summary>Port extension: null when the player may change camera shake strength; else the short reason it is locked
    /// (overridden by MS2_CAMERA_SHAKE_STRENGTH or res://local.cfg).</summary>
    string CameraShakeStrengthLock => null;
    /// <summary>Port extension: stores <paramref name="lastNonZeroPercent"/> (1..150) to user://settings.cfg when
    /// <paramref name="effectivePercent"/> &gt; 0 (leaving the remembered strength untouched when 0% turns vibrateEffect off)
    /// and updates the live camera shake strength to <paramref name="effectivePercent"/>.</summary>
    void SaveCameraShakeStrength(int effectivePercent, int lastNonZeroPercent) { }
    /// <summary>CGameOptionInterface::vfunc_10's dialogs (@0x1412569a0): the damage meters (0x4edf, 0x4f23) open or close
    /// by their switches, and the damage effect (0x4e3c) takes the alpha.</summary>
    void ApplyInterface(GameOption.Interface state);
    /// <summary>FUN_14125bd20: CMouseController::SetEnabled and the upper hud's input mode.</summary>
    void SetMouseControl(bool on);
    /// <summary>UISwfEntityManager::ResetLayout: every dialog's saved place is dropped.</summary>
    void ResetUiLayout();
    /// <summary>CGameOptionInterface::vfunc_11 (@0x141256b50): CUIService::FUN_141adbe00(scale, 0), and when the scale
    /// changed, UISwfEntityManager::vfunc_6.</summary>
    void UiScaleChanged(float scale);
    /// <summary>The smallest UI scale option the window lets apply (UiScale.MinOption): 0.8 on every window up to 2400 wide, then
    /// lower, down to 0.5 at 3840. The Interface page's slider reaches as far as this.</summary>
    float MinUiScale => GameOption.Interface.ClientMinScale;
    /// <summary>CGameOptionStatus::vfunc_10's hud side (@0x14125ae50): the upper hp bar (0x4e3d) and the exp bars
    /// (0x4e27, 0x4f66) follow the switches.</summary>
    void ApplyStatus(GameOption.Status state);
    /// <summary>MyPC::SendRequestRideMode6 (CGameOptionCommunity::vfunc_10, @0x14124a8d0).</summary>
    void SendRideMode(bool disableSingleRiding);
}

/// <summary>Unk_SoundFlag: "sound"/"disableJobSound" (FUN_1412603d0 / FUN_141260410, gameoptionstruct.cpp:2823-2836).</summary>
public sealed class SoundFlag
{
    public bool DisableJobSound;
    public void Load(System.Xml.Linq.XDocument d) => GameOption.Xml.ReadBool(d, "sound", "disableJobSound", ref DisableJobSound);
    public void Save(System.Xml.Linq.XDocument d) => GameOption.Xml.WriteBool(d, "sound", "disableJobSound", DisableJobSound);
    public SoundFlag Clone() => (SoundFlag)MemberwiseClone();
}

/// <summary>One row of the resolution dropdown: the adapter mode index and the label (@0x14124d080).</summary>
public readonly record struct ResolutionRow(int ModeId, int Width, int Height, string Label);

/// <summary>The sound volumes FUN_14125fe20 (gameoptionstruct.cpp:2727-2752) sets: CSoundEventMgr::SetCategoryVolume for
/// categories 0..10, SetAllMute, CInstrumentManager::Mute, and the sound service's main volume.</summary>
public sealed record SoundVolumes(float[] Category, bool AllMute, bool MuteInstruments, float MainVolume)
{
    /// <summary>The movie volume of the same state (Unk_SoundState::GetMovieVolume, gameoptionstruct.cpp:2786). FUN_14125fe20
    /// does not set it: the movie players read it from the state when they play (uicutscenemovie.cpp:397, 413). It rides
    /// here so the movie bus takes the state being saved; the save applies the page state before it is stored
    /// (CGameOptionSoundDefault::vfunc_10, gameoptionstruct.cpp:645-648).</summary>
    public float MovieVolume { get; init; } = 1f;

    public static SoundVolumes From(GameOption.Sound p, bool instrumentPlaying, bool appActive)
    {
        float bgm = p.CategoryVolume(2);
        if (p.OffBgmWhilePlayInstrument && instrumentPlaying)
            bgm = 0f;
        var c = new float[11];
        c[0] = p.CategoryVolume(0);
        c[9] = p.CategoryVolume(0);
        c[1] = p.CategoryVolume(1);
        c[2] = bgm;
        c[3] = p.CategoryVolume(3);
        c[4] = p.CategoryVolume(4);
        c[7] = p.CategoryVolume(7);
        c[5] = p.CategoryVolume(5);
        c[8] = p.CategoryVolume(8);
        c[6] = p.CategoryVolume(6);
        c[10] = p.CategoryVolume(10);
        bool mute = p.MuteAll, muteInstruments = false;
        if (!appActive && !p.PlayAll)
        {
            mute = true;
            muteInstruments = true;
        }
        return new SoundVolumes(c, mute, muteInstruments, p.MainSoundStep * 10 / 100f) { MovieVolume = p.MovieVolume };
    }
}

/// <summary>CBaseOption (baseoption.cpp, @0x140a02bc0..): a page of the dialog. Id is the page map key, Type the order
/// it was created in (m_nType, the movie's tab index for GetTabComponent).</summary>
public class OptionPage
{
    public readonly int Id, Type;
    public bool Active { get; private set; }
    public bool Pending { get; private set; }
    public bool Enabled { get; set; }
    protected GameOptionDialog Dialog { get; private set; }
    protected IGameOptionDialogHost Host => Dialog.Host;
    protected internal IOptionTab Tab => tabOverride ?? Dialog.Host.Tab;
    IOptionTab tabOverride;
    /// <summary>True while <see cref="ResetClientRow"/> runs the page's reset into a recording tab: the reset leaves the
    /// port-added rows and its side effects (the UI layout reset) alone.</summary>
    protected bool RowResetRun { get; private set; }
    /// <summary>Port-added settings shown on this tab; null when none are attached.</summary>
    public OwnOptionSlice Extras { get; internal set; }
    /// <summary>True when this tab is initialized and is the currently selected tab of the dialog.</summary>
    protected bool IsCurrentTab => Active && (Dialog == null || ReferenceEquals(Dialog.GetPageByIndex(Dialog.Tab), this));

    public OptionPage(int id, int type) { Id = id; Type = type; }
    internal void Attach(GameOptionDialog dialog) => Dialog = dialog;

    /// <summary>CBaseOption::vfunc_2 (baseoption.cpp:35), OnTabInit: the tab's movie is ready; a pending fill runs now.</summary>
    public virtual void OnTabInit()
    {
        Active = true;
        if (Pending)
        {
            FillControls();
            Pending = false;
        }
    }

    /// <summary>CBaseOption::vfunc_3 (baseoption.cpp:46): the page opens (n 1) or the dialog refreshes (n 0): fill when active, else on OnTabInit.</summary>
    public virtual void Open(int n)
    {
        if (n == 0) Extras?.ResetLoaded();
        if (Active) FillControls();
        else Pending = true;
    }

    /// <summary>CBaseOption::vfunc_4 (baseoption.cpp:55): the page closes: n 0 deactivates, else reads the controls back.</summary>
    public virtual void Close(int n)
    {
        if (n == 0) Active = false;
        else ReadControls();
    }

    /// <summary>CBaseOption::vfunc_5 (baseoption.cpp:64): a movie call the dialog did not handle; nonzero when handled.
    /// The port-added rows' call (not the client's): <c>OnOwnRowReset</c>(control) puts one row back to its default.</summary>
    public virtual int OnMovieCall(string method, object[] args)
    {
        if (string.Equals(method, "OnClientRowReset", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            var names = new List<string>(args.Length);
            foreach (var a in args) if (a?.ToString() is { Length: > 0 } n) names.Add(n);
            return ResetClientRow(names) ? 1 : 0;
        }
        if (Extras != null && args is { Length: > 0 } && string.Equals(method, "OnOwnRowReset", StringComparison.OrdinalIgnoreCase))
            return ResetOwnRow(args[0]?.ToString()) ? 1 : 0;
        return Extras?.OnMovieCall(method, args) ?? 0;
    }

    /// <summary>A box this page opened was answered (<see cref="OnMessage"/>). The host's listener calls this.</summary>
    public void Answer(string tag, int answer) => OnMessage(tag, answer);

    /// <summary>Puts the port-added row of <paramref name="control"/> back to its default as a pending change (OK or
    /// Apply keep it, Close drops it). The page's other edits are read first and stay.</summary>
    public bool ResetOwnRow(string control)
    {
        if (Extras == null || !Active) return false;
        ReadControls();
        if (!Extras.ResetRow(control)) return false;
        Extras.FillControls(Tab);
        Host.SetApplyEnabled(true);
        return true;
    }

    /// <summary>Puts the client row of <paramref name="controls"/> (a check box, a radio group, a slider or a dropdown of the
    /// client's tab) back to the client's default as a pending change, the page's other edits kept. The default is what the
    /// page's own reset (<see cref="ResetToDefaults"/>, the default game document m_docGameDefault, DefaultGameOption.xml)
    /// writes to those controls: the reset runs into a recording tab with the page state saved around it, then only the
    /// row's writes reach the movie. False when the page keeps no defaults per row (the key lists, the agreement) or its
    /// reset writes none of the controls.</summary>
    public bool ResetClientRow(IReadOnlyCollection<string> controls)
    {
        if (!Active || controls == null || controls.Count == 0) return false;
        ReadControls();
        var saved = CaptureClient();
        if (saved == null) return false;
        var real = Dialog.Host.Tab;
        var rec = new RecordingOptionTab(real);
        tabOverride = rec;
        RowResetRun = true;
        try { ResetToDefaults(); }
        finally
        {
            tabOverride = null;
            RowResetRun = false;
            RestoreClient(saved);
        }
        if (rec.Replay(real, controls) == 0) return false;
        ReadControls();
        FillControls();
        Host.SetApplyEnabled(true);
        return true;
    }

    /// <summary>The page state its reset replaces, for <see cref="ResetClientRow"/>; null = no per-row reset.</summary>
    protected virtual object CaptureClient() => null;
    /// <summary>Puts back what <see cref="CaptureClient"/> returned.</summary>
    protected virtual void RestoreClient(object saved) { }
    /// <summary>CBaseOption::vfunc_6 (baseoption.cpp:70): fill the controls from the page state.</summary>
    public virtual void FillControls() { }
    /// <summary>CBaseOption::vfunc_7 (baseoption.cpp:75): read the controls into the page state.</summary>
    public virtual void ReadControls() { }
    /// <summary>CBaseOption::vfunc_8 (baseoption.cpp:80): the page takes the key (UIGameOptionDialog::vfunc_13).</summary>
    public virtual int TakesKey() => 0;
    /// <summary>A key edit is running: the dialog hands it the pressed keys (<see cref="CaptureKey"/>) and the held pad keys
    /// (<see cref="CapturePadKeys"/>) before anything else.</summary>
    public virtual bool IsEditing => false;
    /// <summary>A keyboard key went down while <see cref="IsEditing"/> (the client polls it in vfunc_8); true when the page took it.</summary>
    public virtual bool CaptureKey(int key) => false;
    /// <summary>A keyboard key went up while <see cref="IsEditing"/>; true when the page took it.</summary>
    public virtual bool CaptureKeyUp(int key) => false;
    /// <summary>The pad's held keys while <see cref="IsEditing"/>: the shoulder key held (FindActiveComboPrefixKey(0)) and the key
    /// held (FindActiveKey(0)); true when the page took a key.</summary>
    public virtual bool CapturePadKeys(int prefix, int active) => false;
    /// <summary>CBaseOption::vfunc_9 (baseoption.cpp:86): the changes are dropped (FUN_141943d80).</summary>
    public virtual void DropChanges() => Extras?.DropChanges();
    /// <summary>CBaseOption::vfunc_10 (baseoption.cpp:91): read the controls when active, then the page applies.</summary>
    public virtual void Save()
    {
        if (Active) ReadControls();
    }
    /// <summary>CBaseOption::vfunc_11 (baseoption.cpp:98): after SaveGameSettings.</summary>
    public virtual void AfterSave() { }
    /// <summary>CBaseOption::vfunc_12 (baseoption.cpp:103): reset to the defaults.</summary>
    public virtual void ResetToDefaults()
    {
        if (!RowResetRun) Extras?.ResetToDefaults();
    }
    /// <summary>CBaseOption::vfunc_13 (baseoption.cpp:108): each frame while the dialog is open (UIGameOptionDialog::vfunc_15).</summary>
    public virtual void Update() => Extras?.Update(Tab, IsCurrentTab);
    /// <summary>IMessageListener::OnMessage: the answer of a box the page opened (0 yes).</summary>
    public virtual void OnMessage(string tag, int answer) { }
    /// <summary>CBaseOption::vfunc_14 (baseoption.cpp:113): the page state differs from the stored option.</summary>
    public virtual int HasChanges() => 0;
}

/// <summary>UIGameOptionDialog (uigameoptiondialog.cpp).</summary>
public sealed class GameOptionDialog
{
    public readonly IGameOptionDialogHost Host;
    readonly SortedDictionary<int, OptionPage> pages = new();
    // the per-frame Update walks a copy of the pages (a page may change the set); it is rebuilt only when the set changes,
    // so a frame allocates nothing
    OptionPage[] frameSnapshot;
    public int Tab { get; private set; } = 1;
    public bool Simple { get; private set; }
    int resetScope;   // m_nF1cc
    /// <summary>FUN_141254a00 (m_nF1cc): the scope the last reset ran with (0 all pages, else the current page).</summary>
    public int ResetScope => resetScope;
    bool agreementRedCircle;   // m_bF1d0

    /// <summary>The ctor (@0x141941b80): the pages by key, typed in creation order. Pages the dialog does not port yet
    /// are plain CBaseOption pages.</summary>
    public GameOptionDialog(IGameOptionDialogHost host)
    {
        Host = host;
        int order = 1;
        void Add(int key, Func<int, int, OptionPage> make) => Add2(make(key, order++));
        void Add2(OptionPage p) { p.Attach(this); pages[p.Id] = p; frameSnapshot = null; }
        OptionPage Plain(int k, int t) => new(k, t);
        Add(1, (k, t) => new CameraOptionPage(k, t));
        Add(2, (k, t) => new InterfaceOptionPage(k, t));
        Add(3, (k, t) => new StatusOptionPage(k, t));
        Add(4, (k, t) => new BattleOptionPage(k, t));
        Add(5, (k, t) => new CommunityOptionPage(k, t));
        Add(6, (k, t) => new GraphicOptionPage(k, t));
        Add(7, (k, t) => new SoundOptionPage(k, t));
        bool gamePad = host.IsFeatureEnabled(0xb5);
        OptionPage Input(int k, int t) => new InputOptionPage(k, t);
        if (gamePad) Add(8, (k, t) => new GamePadOptionPage(k, t)); // CGameOptionGamePad
        Add(9, Input);                                   // CGameOptionInputDefault x5
        Add(10, Input);
        Add(11, Input);
        if (gamePad) Add(12, Input);
        Add(13, Input);
        Add(14, (k, t) => new LanguageOptionPage(k, t)); // CGameOptionLanguage
        Add(16, Plain);                                  // CGameOptionAccount
        if (host.IsFeatureEnabled(0x117)) Add(15, (k, t) => new AgreementOptionPage(k, t)); // CGameOptionPersonalInfoAgreement
    }

    /// <summary>The dtor (@0x141942810): the page map is emptied (RemoveAllPages).</summary>
    public void Dispose() => RemoveAllPages();

    /// <summary>UIGameOptionDialog::RemoveAllPages (@0x141943a00, uigameoptiondialog.cpp:427): the map drops every page.</summary>
    public void RemoveAllPages() { pages.Clear(); frameSnapshot = null; }

    /// <summary>vfunc_15 (@0x141942bf0), each frame: while the dialog is loaded and open, every page runs its frame step.</summary>
    public void Update()
    {
        if (Host.IsClosed) return;
        var snap = frameSnapshot ??= pages.Values.ToArray();
        for (int i = 0; i < snap.Length; i++) snap[i].Update();
    }

    /// <summary>UIGameOptionDialog::SetAgreementRedCircle (@0x141943900, uigameoptiondialog.cpp:410): the flag is stored and the
    /// agreement tab button follows it (CPersonalInfoAgreement::FUN_141262090 @0x141262090 calls this while group 0 is not agreed).</summary>
    public void SetAgreementRedCircle(bool show)
    {
        agreementRedCircle = show;
        UpdateAgreementRedCircle();
    }

    /// <summary>SetTab @0x141b15670 (inline in uisystemmenudialog.cpp): m_nTab, the page the next open shows.</summary>
    /// <remarks>Callers name the page by the client's number; once the movie has placed our entries the number becomes
    /// the movie's (<see cref="MovieIndex"/>), at the next load when it has not yet.</remarks>
    public void SetTab(int tab)
    {
        Tab = tab;
        clientTabPending = true;
    }
    bool clientTabPending;

    /// <summary>The movie index of the client's page number <paramref name="clientIndex"/>: our entries placed before it
    /// (an own entry in a page list, as Sound / Output) push it on by one each.</summary>
    public int MovieIndex(int clientIndex)
    {
        if (clientIndex <= 0) return clientIndex;
        int movie = clientIndex;
        // ascending: an entry at or below the index pushes it past itself, which may reach the next entry
        for (int pass = 0; pass < ownCount; pass++)
        {
            int below = 0;
            for (int i = 0; i < ownCount; i++) if (ownIndices[i] > 0 && ownIndices[i] <= movie) below++;
            if (clientIndex + below == movie) break;
            movie = clientIndex + below;
        }
        return movie;
    }

    /// <summary>The client's page number of movie index <paramref name="movieIndex"/> (the one its code compares against),
    /// 0 for one of our own pages.</summary>
    public int ClientIndex(int movieIndex)
    {
        int below = 0;
        for (int i = 0; i < ownCount; i++)
        {
            if (ownIndices[i] <= 0) continue;
            if (ownIndices[i] == movieIndex) return 0;
            if (ownIndices[i] < movieIndex) below++;
        }
        return movieIndex - below;
    }

    /// <summary>The movie index of <paramref name="page"/> (one of the client's or ours), 0 when the dialog does not show it.</summary>
    public int MovieIndexOf(OptionPage page)
    {
        if (page == null) return 0;
        for (int i = 0; i < ownCount; i++) if (ReferenceEquals(ownPages[i], page)) return ownIndices[i];
        var snap = frameSnapshot ??= pages.Values.ToArray();
        for (int i = 0; i < snap.Length; i++) if (ReferenceEquals(snap[i], page)) return MovieIndex(i + 1);
        return 0;
    }

    /// <summary>The client's page number of the open tab (<see cref="ClientIndex"/>).</summary>
    public int ClientTab => ClientIndex(Tab);

    public IEnumerable<OptionPage> Pages => pages.Values;
    public OptionPage Page(int key) => pages.TryGetValue(key, out var p) ? p : null;

    /// <summary>@0x141944460: the n-th page in map order, counted from 1. The map has 17 bins and keys 1..16, so its order
    /// is the key order.</summary>
    /// <remarks>Our own pages (<see cref="AddOwnPage"/>) sit at the movie indices the host gave them; the client's pages
    /// keep their order around them.</remarks>
    public OptionPage GetPageByIndex(int index)
    {
        var snap = frameSnapshot ??= pages.Values.ToArray();
        // our keys are the highest, so the client's pages come first in map order
        int count = snap.Length - ownCount, below = 0;
        for (int i = 0; i < ownCount; i++)
        {
            int at = ownIndices[i];
            if (at <= 0) continue;
            if (at == index) return ownPages[i];
            if (at < index) below++;
        }
        index -= below;
        return index >= 1 && index <= count ? snap[index - 1] : null;
    }

    // our own pages in the order they were added (the order of their page list entries), and each one's movie index
    OptionPage[] ownPages = new OptionPage[2];
    int[] ownIndices = new int[2];
    int ownCount;

    /// <summary>Every page of ours the game shows, kept in <paramref name="store"/>: the Accessibility button, then the
    /// side-list entries (<see cref="OwnPages.Entries"/>, Sound's Output among them) in list order. The Gamepad Settings
    /// entry comes only without the client's pad page (feature 0xb5): with it the pad rows sit on that page. The front end
    /// and the field both add them here, so the two dialogs never differ in which rows they have.</summary>
    public void AddOwnPages(IExperimentalStore store)
    {
        AddOwnPage(new AccessibilityOptionPage(store));
        AddOwnPage(new SoundOutputOptionPage(store));
        bool padPage = pages.ContainsKey((int)OwnOptionTab.GamePad);
        foreach (var e in OwnPages.Entries)
            if (e.Key != OwnPages.GamePadKey || !padPage) AddOwnPage(new OwnEntryPage(e, store));
    }

    /// <summary>A page of our own, after the client's pages (its key must be higher than theirs). It is saved, dropped and
    /// reset with them; the movie shows it once <see cref="OnLoadComplete"/> has asked the host for its entry, after any
    /// own page added before it. The first <see cref="OwnOptionPage"/> with a store also supplies the port-added sections
    /// attached to the matching original client tabs.</summary>
    public void AddOwnPage(OptionPage page)
    {
        int clientMax = 0;
        foreach (var p in pages.Values)
            if (!IsOwnPage(p) && p.Id > clientMax) clientMax = p.Id;
        if (pages.Count > 0 && page.Id <= clientMax) throw new ArgumentException("own page key must follow the client's");
        if (pages.ContainsKey(page.Id)) throw new ArgumentException("own page key already added");
        page.Attach(this);
        pages[page.Id] = page;
        frameSnapshot = null;
        if (ownCount == ownPages.Length)
        {
            Array.Resize(ref ownPages, ownCount * 2);
            Array.Resize(ref ownIndices, ownCount * 2);
        }
        ownPages[ownCount] = page;
        ownIndices[ownCount++] = 0;
        if (page is OwnOptionPage own && own.Store != null)
        {
            // its own rows' buttons follow the host as the client pages' do (Pad buttons... needs the pad page)
            own.Extras.SetActionAvailable(ActionAvailable);
            for (int i = 0; i < ExperimentalOptionPage.AllTabs.Length; i++)
            {
                var tab = ExperimentalOptionPage.AllTabs[i];
                if (pages.TryGetValue((int)tab, out var target) && !IsOwnPage(target) && target.Extras == null)
                    target.Extras = new OwnOptionSlice(tab, own.Store, ActionAvailable);
            }
        }
    }

    /// <summary>"Pad buttons..." opens the game pad key page, which exists only with the pad feature (0xb5): without it the row is
    /// not drawn. The settings backup buttons need nothing of the host.</summary>
    bool ActionAvailable(string key) => key != ExperimentalOptionPage.PadKeysAction || Host.IsFeatureEnabled(0xb5);

    bool IsOwnPage(OptionPage p)
    {
        for (int i = 0; i < ownCount; i++) if (ReferenceEquals(ownPages[i], p)) return true;
        return false;
    }

    /// <summary>The movie index of our own page <paramref name="key"/>, 0 while the movie has not placed it (or there is
    /// no such page).</summary>
    public int OwnIndexOf(int key)
    {
        for (int i = 0; i < ownCount; i++) if (ownPages[i].Id == key) return ownIndices[i];
        return 0;
    }

    /// <summary>True when movie index <paramref name="index"/> is one of our own pages.</summary>
    public bool IsOwnIndex(int index)
    {
        for (int i = 0; i < ownCount; i++) if (index > 0 && ownIndices[i] == index) return true;
        return false;
    }

    /// <summary>The port-added option slice of <paramref name="tab"/> (on its client page, or on the own page that holds
    /// its rows, as Gamepad Settings does without the client's pad page), or null when there is none.</summary>
    public OwnOptionSlice ExtrasOf(OwnOptionTab tab)
    {
        if (pages.TryGetValue((int)tab, out var p)) return p.Extras;
        for (int i = 0; i < ownCount; i++)
            if (ownPages[i].Extras is { } x && x.Tab == tab) return x;
        return null;
    }

    /// <summary>The page that shows <paramref name="tab"/>'s rows (see <see cref="ExtrasOf"/>), or null.</summary>
    public OptionPage PageOf(OwnOptionTab tab)
    {
        if (pages.TryGetValue((int)tab, out var p)) return p;
        for (int i = 0; i < ownCount; i++)
            if (ownPages[i].Extras is { } x && x.Tab == tab) return ownPages[i];
        return null;
    }

    /// <summary>The window was resized: an open Interface tab takes the new UI scale range.</summary>
    public void RefreshScaleRange() => (GetPageByIndex(2) as InterfaceOptionPage)?.RefreshScaleRange();

    /// <summary>@0x1419445c0 (FUN_141944590 @0x141944590 is the call from OnLoadComplete): the key goes only when n is 0.</summary>
    public void RemovePage(int key, int n)
    {
        if (n == 0) { pages.Remove(key); frameSnapshot = null; }
    }

    /// <summary>@0x1419428d0. initData goes through the root Invoke(string, int, int) helper (@0x141944620), setTabComponent through Invoke(int, bool, bool) (@0x141944710).</summary>
    public void OnLoadComplete()
    {
        int newBuild = Host.BuildNumber >= 0x32 ? 1 : 0;
        int gamePad = Host.IsFeatureEnabled(0xb5) ? 1 : 0;
        RemovePage(0x10, newBuild);   // FUN_141944590
        Host.Invoke("initData", Host.Locale, newBuild, gamePad);
        // entries inside a page list (Sound / Output) first, by page list, so that each later entry's movie index counts
        // the slots before it; then the page list buttons of our own, which come after every client slot
        // (a list-first entry of a list before its other entries, as the host puts it at the list's top)
        for (int i = 0; i < ownCount; i++) ownIndices[i] = 0;
        for (int group = 0; group < 16; group++)
            for (int first = 1; first >= 0; first--)
                for (int i = 0; i < ownCount; i++)
                    if (ownPages[i] is IOwnOptionTab t && t.ParentGroup == group && t.ListFirst == (first == 1))
                        ownIndices[i] = Host.AddOwnTab(t);
        for (int i = 0; i < ownCount; i++)
            if (ownPages[i] is IOwnOptionTab { ParentGroup: < 0 } t) ownIndices[i] = Host.AddOwnTab(t);
        if (clientTabPending) Tab = MovieIndex(Tab);
        clientTabPending = false;
        ApplySimpleMode();
        OpenTab(Tab);
    }

    /// <summary>UIGameOptionDialog::FUN_141943480 (@0x141943480): simple mode in scenes 0x620000d / 0x6200009 / 0x6200085 or under guide restriction 1, where
    /// only the pages of type 6, 7 and 0xe are enabled and the graphics tab opens. Our entries in the Graphics and Sound
    /// lists stay enabled with them.</summary>
    public void ApplySimpleMode()
    {
        int scene = Host.SceneId;
        Simple = scene == 0x620000d || scene == 0x6200009 || scene == 0x6200085 || Host.GuideRestricted(1);
        if (Simple) Tab = MovieIndex(6);
        foreach (var p in pages.Values)
        {
            p.Enabled = !Simple || p.Type == 6 || p.Type == 7 || p.Type == 0xe || p is IOwnOptionTab { ParentGroup: < 0 or 1 or 2 };
            p.Extras?.SetSimpleMode(Simple);
            p.Open(0);
        }
        Host.Invoke("setTabComponent", Tab, Simple, false);
        if (Simple && HasPlacedOwnPage()) Host.EnableOwnTab();   // ours, not the client's: setLobbyTab greys it as a side effect
        UpdateAgreementRedCircle();
    }

    bool HasPlacedOwnPage()
    {
        for (int i = 0; i < ownCount; i++) if (ownIndices[i] > 0) return true;
        return false;
    }

    /// <summary>UIGameOptionDialog::FUN_141943940 (@0x141943940): the agreement tab button's red circle, when the page is there.</summary>
    public void UpdateAgreementRedCircle()
    {
        if (pages.ContainsKey(0xf))
            Host.Invoke("enableAgreementTabButtonRedCircle", agreementRedCircle);
    }

    /// <summary>@0x1419436e0.</summary>
    public void OpenTab(int tab)
    {
        Tab = tab;
        if (Host.IsClosed) return;
        GetPageByIndex(Tab)?.Open(1);
    }

    /// <summary>UIGameOptionDialog::ReopenCurrentTab (@0x1419438b0, uigameoptiondialog.cpp:403-408): reopens the active tab when the dialog is open.</summary>
    public void ReopenCurrentTab()
    {
        if (Host.IsClosed) return;
        GetPageByIndex(Tab)?.Open(1);
    }

    /// <summary>@0x141943790.</summary>
    public void OnCloseTab(int tab)
    {
        if (Host.IsClosed) return;
        GetPageByIndex(tab)?.Close(1);
    }

    /// <summary>vfunc_28 @0x141942cc0: the movie's ExternalInterface calls, names compared case-insensitively. True when
    /// handled here (the client then returns 1; the rest go on to UIDialog::vfunc_28).</summary>
    public bool Call(string method, params object[] args)
    {
        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (Is(method, "OnCloseDialog")) { OnCloseDialog(); return true; }
        if (Is(method, "OnOpenTab")) { if (args.Length > 0) OpenTab(Convert.ToInt32(args[0])); return false; }
        if (Is(method, "OnCloseTab")) { OnCloseTab(Tab); return false; }
        if (Is(method, "OnUndo")) return true;
        if (Is(method, "OnInit")) { OpenResetBox(); return true; }
        if (Is(method, "OnSave")) { OnSave(); return true; }
        if (Is(method, "OnTabInit")) { if (args.Length > 0) GetPageByIndex(Convert.ToInt32(args[0]))?.OnTabInit(); return false; }
        if (Is(method, "OnSecondaryPassword")) { Host.OpenSecondaryPassword(); return true; }
        // the Gamepad page's "Pad buttons..." button (ExperimentalOptionPage.PadKeysAction) opens the pad key page
        if (Is(method, "OnOwnAction") && args is { Length: > 0 }
            && args[0]?.ToString() is ExperimentalOptionPage.PadKeysControl or ExperimentalOptionPage.PadKeysAction)
            return ShowPadKeyPage();
        var page = GetPageByIndex(Tab);
        return page != null && page.OnMovieCall(method, args) != 0;
    }

    /// <summary>Opens the game pad key page (key 12, there with the game pad feature 0xb5) on its tab, as a click on its page
    /// list entry does. False when the dialog is closed or has no pad key page.</summary>
    public bool ShowPadKeyPage()
    {
        var page = Page(12);
        if (page == null || Host.IsClosed) return false;
        if (page.Active) return true;
        for (int index = 1; GetPageByIndex(index) is { } p; index++)   // the movie's tab index, our own page counted at its place
            if (ReferenceEquals(p, page)) return Host.ShowTab(index);
        return false;
    }

    /// <summary>vfunc_13 @0x141942b10: a key while open. True when the page or the dialog took it; Esc closes.</summary>
    public bool OnKey(bool escape)
    {
        if (Host.IsClosed) return false;
        var page = GetPageByIndex(Tab);
        if (page != null && page.TakesKey() != 0) return true;
        if (!escape) return false;
        OnCloseDialog();
        return true;
    }

    /// <summary>A page runs a key edit (an input page between a focus in and its bind).</summary>
    public bool IsEditingKey
    {
        get
        {
            if (Host.IsClosed) return false;
            var snap = frameSnapshot ??= pages.Values.ToArray();
            for (int i = 0; i < snap.Length; i++) if (snap[i].IsEditing) return true;
            return false;
        }
    }

    /// <summary>A keyboard key (a client key id) went down: the editing page takes it (vfunc_8 runs before the dialog's own key).</summary>
    public bool OnKeyId(int key)
    {
        if (Host.IsClosed) return false;
        var snap = frameSnapshot ??= pages.Values.ToArray();
        for (int i = 0; i < snap.Length; i++) if (snap[i].IsEditing && snap[i].CaptureKey(key)) return true;
        return false;
    }

    /// <summary>A keyboard key (a client key id) went up: the editing page takes it when it waited for that release.</summary>
    public bool OnKeyUpId(int key)
    {
        if (Host.IsClosed) return false;
        var snap = frameSnapshot ??= pages.Values.ToArray();
        for (int i = 0; i < snap.Length; i++) if (snap[i].IsEditing && snap[i].CaptureKeyUp(key)) return true;
        return false;
    }

    /// <summary>The pad's held keys, each frame the pad option is on and a key edit runs. No allocation.</summary>
    public bool OnPadKeys(int prefix, int active)
    {
        if (Host.IsClosed) return false;
        var snap = frameSnapshot ??= pages.Values.ToArray();
        for (int i = 0; i < snap.Length; i++) if (snap[i].IsEditing && snap[i].CapturePadKeys(prefix, active)) return true;
        return false;
    }

    /// <summary>UIGameOptionDialog::FUN_141943a30: the reset box. The category is the movie's, or s_gameoption_init_shoutcut on tabs 9..0xd.</summary>
    public void OpenResetBox()
    {
        string tab = Host.InvokeString("getCurrentTabName");
        string category = Host.InvokeString("getCurrentCategoryName");
        if (ClientTab >= 9 && ClientTab <= 0xd)
            category = Host.CommonByKey("s_gameoption_init_shoutcut");
        Host.ResetBox(Host.Common(0x847), Host.Common(0x848), Host.FormatStringId(0x849, tab, category), Host.Common(0x476));
    }

    /// <summary>@0x141943e30: 0x84a is s_gameoption_quickslot_warning.</summary>
    public void OnSave()
    {
        if (!CanSaveQuickSlots()) Host.MessageBox(0x84a, "OnSave");
        else SaveAll();
    }

    /// <summary>UIGameOptionDialog::FUN_141943ec0 (@0x141943ec0): every page saves, the option file is written, then every page's vfunc_11.
    /// Ours: a stored row of ours that takes effect only after a restart raises the client's restart notice (0x84e
    /// s_gameoption_restart_warning, which the client raises on Apply for its own restart rows, gameoption.cpp:1344); one
    /// that takes effect on the next map, and none needing a restart, raises <see cref="NextMapNoticeKey"/> in the same
    /// notice box. A row that applies at once says nothing, as the client's rows do. When a file could not be written that is said
    /// instead (<see cref="NotSavedNoticeKey"/>), as a restart would bring the old values back.</summary>
    public void SaveAll()
    {
        int failed = Host.FailedWrites;
        foreach (var p in pages.Values.ToList()) p.Save();
        Host.SaveGameSettings();
        foreach (var p in pages.Values.ToList()) p.AfterSave();
        var applies = ExperimentalOptionPage.OptionApplies.Now;
        foreach (var p in pages.Values)
            if (p.Extras?.TakeSavedApplies() is { } a && a > applies) applies = a;
        bool reload = false;
        foreach (var p in pages.Values) reload |= p.Extras?.TakeReload() == true;
        if (reload)
            foreach (var p in pages.Values)
            {
                if (p.Extras is not { } x) continue;
                x.ResetLoaded();
                if (p.Active) x.FillControls(p.Tab);
            }
        if (Host.FailedWrites != failed) Host.TextNotice(Host.OwnText(NotSavedNoticeKey));
        else if (applies == ExperimentalOptionPage.OptionApplies.Restart) Host.Notice(0x84e);
        else if (applies == ExperimentalOptionPage.OptionApplies.NextMap) Host.TextNotice(Host.OwnText(NextMapNoticeKey));
        Host.SendBuddyMode20();
    }

    /// <summary>Our notice when a stored row of ours takes effect on the next map (the client has no such notice: its
    /// shadow level change took effect on the next field without a word).</summary>
    public const string NextMapNoticeKey = "$s_ms2godot_options_next_map";

    /// <summary>Our notice when the settings count now but their file could not be written.</summary>
    public const string NotSavedNoticeKey = "$s_ms2godot_options_not_saved";

    /// <summary>UIGameOptionDialog::FUN_141943d80 (@0x141943d80): every page drops its changes.</summary>
    public void DropAllChanges()
    {
        foreach (var p in pages.Values.ToList()) p.DropChanges();
    }

    /// <summary>UIGameOptionDialog::FUN_141944030 (@0x141944030): reset this page (n != 0) or all pages.</summary>
    public void ResetPages(int n)
    {
        resetScope = n;
        if (n != 0) GetPageByIndex(Tab)?.ResetToDefaults();
        else foreach (var p in pages.Values.ToList()) p.ResetToDefaults();
    }

    /// <summary>@0x141944150: 0x84b is s_gameoption_modified_warning.</summary>
    public void OnCloseDialog()
    {
        if (!IsNoPageChanged()) Host.MessageBox(0x84b, "OnSaveAndCheck");
        else if (!CanSaveQuickSlots()) Host.MessageBox(0x84a, "OnSaveAndCheck");
        else CloseSettled();
    }

    /// <summary>UIGameOptionDialog::FUN_141944250 (@0x141944250): simple mode skips the test; otherwise every quick-slot action
    /// except the last three (0x7a137, 0x7a138, 0x7a139) needs a primary key.</summary>
    public bool CanSaveQuickSlots()
    {
        if (Simple) return true;
        var keys = Host.Keys;
        if (keys == null) return true;
        int n = keys.GetQuickSlotActionCount();
        for (int i = 0; i < n; i++)
        {
            long a = keys.GetQuickSlotAction(i);
            if (a == 0x7a137 || a == 0x7a138 || a == 0x7a139) continue;
            if (keys.FindKeyByQuickSlot(i, 0) == 0) return false;
        }
        return true;
    }

    /// <summary>@0x141944330: the open page reads its controls back, then any page that differs counts.</summary>
    public bool IsNoPageChanged()
    {
        GetPageByIndex(Tab)?.ReadControls();
        return !pages.Values.Any(p => p.HasChanges() != 0);
    }

    /// <summary>OnMessage @0x141943010: a message box answer (0 yes / first button, 1 no / second, 2 cancel, -1 none), after
    /// FUN_14151f200 closes the box.</summary>
    public void OnMessage(string tag, int answer)
    {
        Host.NextMessageBox();
        if (tag == "OnSave")
        {
            if (answer == 0)
            {
                SaveAll();
                Host.SetApplyEnabled(false);
            }
        }
        else if (tag == "OnSaveAndCheck")
        {
            if (answer == 0) SaveAll();
            else DropAllChanges();
            CloseSettled();
        }
        else if (tag == "OnClose")
        {
            if (answer == 0) Close();
        }
        else
        {
            if (answer == 0) ResetPages(0);
            else if (answer == 1) ResetPages(1);
            if (answer != 2 && answer != -1) Host.SetApplyEnabled(true);
        }
    }

    /// <summary>@0x141943820.</summary>
    public void SetApplyEnabled(bool enabled) => Host.SetApplyEnabled(enabled);

    /// <summary>vfunc_67 @0x141942a10: every page deactivates, the dialog closes, simple mode and the tab reset. Ours: what is not saved
    /// when something else closes the dialog (all windows at once, the next map) is dropped. The client left an edited key in the key
    /// table then, neither saved nor sent, and took it for the stored one at the next open.</summary>
    public void Close()
    {
        if (pages.Values.Any(p => p.HasChanges() != 0)) DropAllChanges();
        CloseSettled();
    }

    /// <summary>The close itself: the changes are saved or dropped already, or there are none.</summary>
    void CloseSettled()
    {
        foreach (var p in pages.Values.ToList()) p.Close(0);
        Host.CloseDialog();
        Simple = false;
        Tab = 1;
    }

    /// <summary>Ours: the stored options are about to be replaced from outside (a settings import). The pages' unsaved
    /// changes and a display question's revert belong to the old ones and are dropped, and an open dialog closes, so
    /// nothing old is saved over the new ones.</summary>
    /// <returns>The display a question still open would have gone back to; null when none was.</returns>
    public GraphicOptionPage.DisplayState? CloseForReload()
    {
        DropAllChanges();
        GraphicOptionPage.DisplayState? unanswered = null;
        foreach (var p in pages.Values)
        {
            if (p is not GraphicOptionPage graphic) continue;
            unanswered ??= graphic.PendingRevert;
            graphic.ForgetRevert();
        }
        if (!Host.IsClosed) CloseSettled();
        return unanswered;
    }
}

/// <summary>CGameOptionCamera (gameoption.cpp:397-557). Port extension: replaces the original m_enableVibrateEffect checkbox
/// with a single 0-150% Camera Shake Strength slider (m_vibrateStrength); 0% writes vibrateEffect=false to GameOption.xml and
/// &gt;0% writes vibrateEffect=true, while the non-zero strength percent is stored in user://settings.cfg.</summary>
public sealed class CameraOptionPage : OptionPage
{
    public const string VibrateStrengthControl = "m_vibrateStrength", VibrateStrengthValueControl = "m_vibrateStrengthValue";

    /// <summary>Formats the single Camera Shake Strength label/value readout shown above the slider.</summary>
    public static string FormatVibrateStrengthLabel(int percent, bool locked) =>
        OptionText.Chinese ? $"镜头震动强度：{percent}%" + (locked ? "（已锁定）" : "") :
        locked ? "Camera Shake Strength: " + percent + "% (locked)" : "Camera Shake Strength: " + percent + "%";

    public GameOption.Camera State = new();
    /// <summary>Current effective shake strength percent (0..150) shown on the slider (0 when State.VibrateEffect is false).</summary>
    public int ShakeStrength = CameraOptions.DefaultVibrateStrength;
    /// <summary>Remembered non-zero strength percent (1..150, default 100) restored when camera shake goes back above 0.</summary>
    public int LastNonZeroStrength = CameraOptions.DefaultVibrateStrength;
    /// <summary>Reason the camera shake slider is greyed/locked (env or local.cfg override), null when editable.</summary>
    public string ShakeStrengthLock;
    int savedShakeStrength = CameraOptions.DefaultVibrateStrength;

    public CameraOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x1412488c0.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Host.Options.CameraOption.Clone();
            int stored = Host.CameraShakeStrength;
            ShakeStrengthLock = Host.CameraShakeStrengthLock;
            LastNonZeroStrength = CameraOptions.RememberedNonZeroStrength(stored);
            ShakeStrength = CameraOptions.EffectiveVibrateStrength(State.VibrateEffect, stored);
            savedShakeStrength = ShakeStrength;
        }
        base.Open(n);
    }

    /// <summary>GetCameraFovStep @0x14125b6e0.</summary>
    int FovStep => Host.MouseCameraMode ? State.CameraFovStepMouseMode : State.CameraFovStep;

    /// <summary>Toggles camera shake on/off: off sets 0% (keeping <see cref="LastNonZeroStrength"/>), on restores
    /// <see cref="LastNonZeroStrength"/> (default 100%).</summary>
    public void SetVibrateEnabled(bool on)
    {
        State.VibrateEffect = on;
        ShakeStrength = on ? LastNonZeroStrength : 0;
    }

    /// <summary>@0x141248960, plus port extension m_vibrateStrength slider (replaces the checkbox on screen; the hidden
    /// checkbox stays synced for existing callers).</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_enableBgTransparency", State.BgTransparency);
        Tab.SetSelected("m_enableVibrateEffect", State.VibrateEffect);
        Tab.SetValue(VibrateStrengthControl, ShakeStrength);
        Tab.SetEnabled(VibrateStrengthControl, ShakeStrengthLock == null);
        Tab.SetText(VibrateStrengthValueControl, FormatVibrateStrengthLabel(ShakeStrength, ShakeStrengthLock != null));
        Tab.SetValue("m_cameraLooseStep", State.CameraLooseStep);
        Tab.SetValue("m_cameraFovStep", FovStep);
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x141248c40; the fov step goes back by SetCameraFovStep @0x14125b720. Port extension: reads m_vibrateStrength
    /// (0% -> vibrateEffect off, &gt;0% -> on and remembered) when present and unlocked, else falls back to m_enableVibrateEffect.</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_enableBgTransparency") is bool t) State.BgTransparency = t;
        if (ShakeStrengthLock == null)
        {
            if (Tab.GetValue(VibrateStrengthControl) is float s)
            {
                int pct = CameraOptions.ClampVibrateStrength((int)MathF.Round(s));
                ShakeStrength = pct;
                State.VibrateEffect = pct > 0;
                if (pct > 0) LastNonZeroStrength = pct;
            }
            else if (Tab.IsSelected("m_enableVibrateEffect") is bool v)
            {
                SetVibrateEnabled(v);
            }
        }
        if (Tab.GetValue("m_cameraLooseStep") is float l) State.CameraLooseStep = (int)l;
        if (Tab.GetValue("m_cameraFovStep") is float f)
        {
            if (Host.MouseCameraMode) State.CameraFovStepMouseMode = (int)f;
            else State.CameraFovStep = (int)f;
        }
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x141248f10: stored, then the camera follows. Writes vibrateEffect=ShakeStrength&gt;0 to GameOption.Camera and
    /// persists non-zero strength to user://settings.cfg when changed and unlocked.</summary>
    public override void Save()
    {
        base.Save();
        if (ShakeStrengthLock == null)
        {
            State.VibrateEffect = ShakeStrength > 0;
            if (ShakeStrength > 0) LastNonZeroStrength = ShakeStrength;
            bool strengthChanged = ShakeStrength != savedShakeStrength || State.VibrateEffect != Host.Options.CameraOption.VibrateEffect;
            Host.Options.CameraOption = State.Clone();
            if (strengthChanged)
            {
                Host.SaveCameraShakeStrength(ShakeStrength, LastNonZeroStrength);
                savedShakeStrength = ShakeStrength;
            }
        }
        else
        {
            State.VibrateEffect = Host.Options.CameraOption.VibrateEffect;
            Host.Options.CameraOption = State.Clone();
        }
        Host.ApplyCamera(State);
        Extras?.Save();
    }

    /// <summary>@0x1412491c0: reset, the default document's camera block, refill.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        bool keptVibrate = State.VibrateEffect;
        State = new GameOption.Camera();
        State.Load(Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument());
        if (ShakeStrengthLock == null)
        {
            LastNonZeroStrength = CameraOptions.DefaultVibrateStrength;
            ShakeStrength = State.VibrateEffect ? CameraOptions.DefaultVibrateStrength : 0;
        }
        else
        {
            State.VibrateEffect = keptVibrate;
        }
        FillControls();
    }

    protected override object CaptureClient() => (State, ShakeStrength, LastNonZeroStrength);
    protected override void RestoreClient(object saved) =>
        (State, ShakeStrength, LastNonZeroStrength) = ((GameOption.Camera, int, int))saved;

    /// <summary>@0x141249270: memcmp of the 0x10-byte block, plus the port extension strength percent and tab extras.</summary>
    public override int HasChanges() =>
        GameOption.SameFields(State, Host.Options.CameraOption) && ShakeStrength == savedShakeStrength && (Extras?.HasChanges() ?? 0) == 0 ? 0 : 1;
}

/// <summary>CGameOptionInterface (gameoptionstruct.cpp:189-431): the interface block and the character file's mouse
/// control switch.</summary>
public sealed class InterfaceOptionPage : OptionPage
{
    public GameOption.Interface State = new();
    public bool MouseControl;
    public InterfaceOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x1412559a0.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Host.Options.InterfaceOption.Clone();
            MouseControl = Host.MouseControlFlag.Value;
        }
        base.Open(n);
    }

    /// <summary>@0x141255a40: onResetUILayout asks first (0x852 s_gameoption_confirm_reset_layout). The client returns 0
    /// after opening the box.</summary>
    public override int OnMovieCall(string method, object[] args)
    {
        if (string.Equals(method, "onResetUILayout", StringComparison.OrdinalIgnoreCase))
        {
            Host.PageMessageBox(0x852, "resetSwfLayout", this);
            return 0;
        }
        return base.OnMovieCall(method, args);
    }

    /// <summary>@0x141255b50: yes resets the layout; then the box closes (FUN_14151f200).</summary>
    public override void OnMessage(string tag, int answer)
    {
        if (answer == 0 && tag == "resetSwfLayout") Host.ResetUiLayout();
        Host.NextMessageBox();
    }

    /// <summary>The slider position FillControls showed, after the movie cut it to its range (NaN before).</summary>
    float shownSlider = float.NaN;

    /// <summary>The slider counts 200 - option * 100 in steps of 5 (movie range 80..120); a wide window raises its maximum.</summary>
    void SetScaleRange()
    {
        float sliderMax = MathF.Floor((200.0f - Host.MinUiScale * 100.0f + 1e-3f) / 5.0f) * 5.0f;
        Tab.SetRange("m_sliderUI", 80.0f, MathF.Max(120.0f, sliderMax));
    }

    /// <summary>The window changed size while this tab is open: the slider's maximum follows the new window. An untouched
    /// slider shows the stored option again (cut to the new range, and not read back as a move); a moved one keeps its
    /// position, cut to the new range.</summary>
    public void RefreshScaleRange()
    {
        if (!Active) return;
        float? at = Tab.GetValue("m_sliderUI");
        bool untouched = at is not float v || v == shownSlider;
        SetScaleRange();
        if (untouched)
        {
            Tab.SetValue("m_sliderUI", 200.0f - State.UIScale * 100.0f);
            shownSlider = Tab.GetValue("m_sliderUI") is float shown ? shown : float.NaN;
        }
        else Tab.SetValue("m_sliderUI", at.Value);
    }

    /// <summary>@0x141255c10. The UI scale slider runs 80..120 the other way round (200 - scale * 100).</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_enableMouseControl", MouseControl);
        Tab.SetSelected("m_closeDialogAll", State.EnableCloseAllDlg);
        Tab.SetSelected("m_autoDesc", State.EnableAutoDesc);
        Tab.SetSelected("m_showTipText", State.EnableShowTipText);
        Tab.SetEnabled("m_showDamageMeter", State.IndividualDamageMeterAllowed);
        Tab.SetSelected("m_showDamageMeter", State.EnableIndividualDamageMeter);
        Tab.SetEnabled("m_showChaosDamageMeter", State.ChaosDamageMeterAllowed);
        Tab.SetSelected("m_showChaosDamageMeter", State.EnableChaosDamageMeter);
        SetScaleRange();
        Tab.SetValue("m_sliderUI", 200.0f - State.UIScale * 100.0f);
        shownSlider = Tab.GetValue("m_sliderUI") is float shown ? shown : float.NaN;
        Tab.SetEnabled("m_damageTextScaleStep", !Host.IsDamageTextScaleOverridden);
        Tab.SetValue("m_damageTextScaleStep", State.DamageTextScaleStep);
        Tab.SetValue("m_damageEffectAlphaStep", State.DamageEffectAlpha);
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x1412562f0. The chaos meter switch is read only with feature 0xbe (PartyDamageMeter).</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_enableMouseControl") is bool m) MouseControl = m;
        if (Tab.IsSelected("m_closeDialogAll") is bool c) State.EnableCloseAllDlg = c;
        if (Tab.IsSelected("m_autoDesc") is bool a) State.EnableAutoDesc = a;
        if (Tab.IsSelected("m_showTipText") is bool t) State.EnableShowTipText = t;
        if (Tab.IsSelected("m_showDamageMeter") is bool d) State.EnableIndividualDamageMeter = d;
        if (Tab.IsSelected("m_showChaosDamageMeter") is bool x && Host.IsFeatureEnabled(0xbe)) State.EnableChaosDamageMeter = x;
        // an untouched slider keeps the stored option: a value outside the slider's range (0.5 chosen on a wide window, read
        // on a narrower one) is cut by the movie, and reading the cut value back would replace it
        if (Tab.GetValue("m_sliderUI") is float s && s != shownSlider) State.UIScale = (200 - (int)s) / 100.0f;
        if (!Host.IsDamageTextScaleOverridden && Tab.GetValue("m_damageTextScaleStep") is float ds)
            State.DamageTextScaleStep = Math.Clamp((int)ds, GameOption.Interface.MinDamageTextScaleStep, GameOption.Interface.ClientMaxDamageTextScaleStep);
        if (Tab.GetValue("m_damageEffectAlphaStep") is float da) State.DamageEffectAlpha = (int)da;
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x1412569a0: the meters and the damage effect, the mouse control switch (FUN_14125bd20), the blocks back,
    /// then the character file.</summary>
    public override void Save()
    {
        base.Save();
        // what was just saved is the new untouched position: a later move back to the old one is a move
        if (Active) shownSlider = Tab.GetValue("m_sliderUI") is float now ? now : float.NaN;
        Host.ApplyInterface(State);
        Host.MouseControlFlag.Value = MouseControl;
        Host.SetMouseControl(MouseControl);
        Host.Options.InterfaceOption = State.Clone();
        Host.SaveCharacterSettings();
        Extras?.Save();
    }

    /// <summary>@0x141256b50.</summary>
    public override void AfterSave() => Host.UiScaleChanged(State.UIScale);

    /// <summary>@0x141256bb0: both blocks from the default game document, refill, then the layout reset.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        var doc = Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument();
        State = new GameOption.Interface();
        State.Load(doc, Host.IsFeatureEnabled(0xbe));
        var flag = GameOption.CharacterFlag.MouseControl();
        flag.Load(doc);
        MouseControl = flag.Value;
        FillControls();
        if (!RowResetRun) Host.ResetUiLayout();
    }

    protected override object CaptureClient() => (State, MouseControl);
    protected override void RestoreClient(object saved) => (State, MouseControl) = ((GameOption.Interface, bool))saved;

    /// <summary>@0x141256ca0: memcmp of the 0x18-byte interface block only (the mouse switch is not compared), plus tab extras.</summary>
    public override int HasChanges() => GameOption.SameFields(State, Host.Options.InterfaceOption) && (Extras?.HasChanges() ?? 0) == 0 ? 0 : 1;
}

/// <summary>CGameOptionStatus (gameoptionstruct.cpp:704-1067): the status block and the character file's learning quest
/// switch.</summary>
public sealed class StatusOptionPage : OptionPage
{
    public GameOption.Status State = new(true);
    public bool LearningQuest;
    public StatusOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x141258a50.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Host.Options.StatusOption.Clone();
            LearningQuest = Host.LearningQuestFlag.Value;
        }
        base.Open(n);
    }

    static readonly (string Name, Func<GameOption.Status, bool> Get, Action<GameOption.Status, bool> Set)[] Checks =
    {
        ("m_displayMyName", s => s.DisplayMyName, (s, v) => s.DisplayMyName = v),
        ("m_displayPlayerSymbol", s => s.DisplayPlayerSymbol, (s, v) => s.DisplayPlayerSymbol = v),
        ("m_displayFriendlyName", s => s.DisplayFriendlyName, (s, v) => s.DisplayFriendlyName = v),
        ("m_displayEnemyName", s => s.DisplayEnemyName, (s, v) => s.DisplayEnemyName = v),
        ("m_displayNpcName", s => s.DisplayNpcName, (s, v) => s.DisplayNpcName = v),
        ("m_displayMonsterName", s => s.DisplayMonsterName, (s, v) => s.DisplayMonsterName = v),
        ("m_displayPcIllust", s => s.DisplayPcIllust, (s, v) => s.DisplayPcIllust = v),
        ("m_displayMonsterGaugeValue", s => s.DisplayMonsterGaugeValue, (s, v) => s.DisplayMonsterGaugeValue = v),
        ("m_displayExpValue", s => s.DisplayExpValue, (s, v) => s.DisplayExpValue = v),
        ("m_displayOnlyMyEffectToMonster", s => s.DisplayOnlyMyEffectToMonster, (s, v) => s.DisplayOnlyMyEffectToMonster = v),
        ("m_displayMyHpGauge", s => s.DisplayMyHpGauge, (s, v) => s.DisplayMyHpGauge = v),
        ("m_displayMyShieldGauge", s => s.DisplayMyShieldGauge, (s, v) => s.DisplayMyShieldGauge = v),
        ("m_displayPartyHpGauge", s => s.DisplayPartyHpGauge, (s, v) => s.DisplayPartyHpGauge = v),
        ("m_displayPartyShieldGauge", s => s.DisplayPartyShieldGauge, (s, v) => s.DisplayPartyShieldGauge = v),
        ("m_displayMonsterHpGauge", s => s.DisplayMonsterHpGauge, (s, v) => s.DisplayMonsterHpGauge = v),
    };

    static readonly (string Name, Func<GameOption.Status, bool> Get, Action<GameOption.Status, bool> Set)[] Balloons =
    {
        ("m_displayNormalChatBalloon", s => s.DisplayNormalChatBalloon, (s, v) => s.DisplayNormalChatBalloon = v),
        ("m_displayPartyChatBalloon", s => s.DisplayPartyChatBalloon, (s, v) => s.DisplayPartyChatBalloon = v),
        ("m_displayGuildChatBalloon", s => s.DisplayGuildChatBalloon, (s, v) => s.DisplayGuildChatBalloon = v),
    };

    /// <summary>@0x141258b10. The pet switches only with feature 0x8c. The GMS2 m_displayHideOtherPet box sits with them
    /// (INFERRED: the GMS2 exe is packed); a KMS movie has no such box, so it does nothing there.</summary>
    public override void FillControls()
    {
        foreach (var c in Checks) Tab.SetSelected(c.Name, c.Get(State));
        Tab.SetSelectedIndex("m_bossMonsterNotify", State.DisplayBossMonsterNotify);
        foreach (var c in Balloons) Tab.SetSelected(c.Name, c.Get(State));
        if (Host.IsFeatureEnabled(0x8c))
        {
            Tab.SetSelected("m_displayShowOnlyMyPet", State.DisplayShowOnlyMyPet);
            Tab.SetSelected("m_displayHideMyPet", State.DisplayHideMyPet);
            Tab.SetSelected("m_displayHideOtherPet", State.DisplayHideOtherPet);   // GMS2 movie only, see Status.DisplayHideOtherPet
        }
        Tab.SetSelected("m_displayHideSmartPush", State.DisplayHideSmartPush);
        Tab.SetSelected("m_displayLearningQuest", LearningQuest);
        Tab.SetSelected("m_displayHideHighlightMenu", State.DisplayHideHighlightMenu);
    }

    /// <summary>@0x141259c40.</summary>
    public override void ReadControls()
    {
        foreach (var c in Checks) if (Tab.IsSelected(c.Name) is bool v) c.Set(State, v);
        if (Tab.GetSelectedIndex("m_bossMonsterNotify") is int b) State.DisplayBossMonsterNotify = b;
        foreach (var c in Balloons) if (Tab.IsSelected(c.Name) is bool v) c.Set(State, v);
        if (Host.IsFeatureEnabled(0x8c))
        {
            if (Tab.IsSelected("m_displayShowOnlyMyPet") is bool p) State.DisplayShowOnlyMyPet = p;
            if (Tab.IsSelected("m_displayHideMyPet") is bool h) State.DisplayHideMyPet = h;
            if (Tab.IsSelected("m_displayHideOtherPet") is bool o) State.DisplayHideOtherPet = o;
        }
        if (Tab.IsSelected("m_displayHideSmartPush") is bool sp) State.DisplayHideSmartPush = sp;
        if (Tab.IsSelected("m_displayLearningQuest") is bool lq) LearningQuest = lq;
        if (Tab.IsSelected("m_displayHideHighlightMenu") is bool hm) State.DisplayHideHighlightMenu = hm;
    }

    /// <summary>@0x14125ae50: the hud bars, the blocks back (the pet change hooks FUN_14125b130 / FUN_14125b140 are empty),
    /// then the character file.</summary>
    public override void Save()
    {
        base.Save();
        Host.ApplyStatus(State);
        Host.Options.StatusOption = State.Clone();
        Host.LearningQuestFlag.Value = LearningQuest;
        Host.SaveCharacterSettings();
    }

    /// <summary>@0x14125afe0 (no CBaseOption::vfunc_12 call): both from the default game document, refill.</summary>
    public override void ResetToDefaults()
    {
        var doc = Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument();
        State = new GameOption.Status(Host.Options.StatusOption.RegionKr);
        State.Load(doc);
        var flag = GameOption.CharacterFlag.LearningQuest();
        flag.Load(doc);
        LearningQuest = flag.Value;
        FillControls();
    }

    protected override object CaptureClient() => (State, LearningQuest);
    protected override void RestoreClient(object saved) => (State, LearningQuest) = ((GameOption.Status, bool))saved;

    /// <summary>@0x14125b0b0: the 0x1c-byte block, then the 1-byte flag.</summary>
    public override int HasChanges() =>
        !GameOption.SameFields(State, Host.Options.StatusOption) || LearningQuest != Host.LearningQuestFlag.Value ? 1 : 0;
}

/// <summary>CGameOptionBattle (gameoption.cpp:180-395). The damage forms are 1 mine, 3 party, 7 all; the other damage
/// form is a bit set (1 size, 2 alpha).</summary>
public sealed class BattleOptionPage : OptionPage
{
    public GameOption.Battle State = new();
    public BattleOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x141246dd0.</summary>
    public override void Open(int n)
    {
        if (n == 0) State = Host.Options.BattleOption.Clone();
        base.Open(n);
    }

    static readonly (string Name, Func<GameOption.Battle, bool> Get, Action<GameOption.Battle, bool> Set)[] Checks =
    {
        ("m_displayMyGiveRecovery", s => s.DisplayMyGiveRecovery, (s, v) => s.DisplayMyGiveRecovery = v),
        ("m_displayMyTakeRecovery", s => s.DisplayMyTakeRecovery, (s, v) => s.DisplayMyTakeRecovery = v),
        ("m_displayPartyRecovery", s => s.DisplayPartyRecovery, (s, v) => s.DisplayPartyRecovery = v),
        ("m_displayGetMeso", s => s.DisplayGetMeso, (s, v) => s.DisplayGetMeso = v),
        ("m_displayGetExp", s => s.DisplayGetExp, (s, v) => s.DisplayGetExp = v),
        ("m_displayEpGauge", s => s.DisplayEpGauge, (s, v) => s.DisplayEpGauge = v),
    };

    static readonly (string Suffix, int Value)[] Forms = { ("Mine", 1), ("Party", 3), ("All", 7) };

    /// <summary>@0x141246e70: one radio per form is selected (a form outside 1/3/7 selects none).</summary>
    public override void FillControls()
    {
        foreach (var c in Checks) Tab.SetSelected(c.Name, c.Get(State));
        foreach (var (suffix, value) in Forms) if (State.GiveDamage == value) Tab.SetSelected("m_giveDamage" + suffix, true);
        foreach (var (suffix, value) in Forms) if (State.TakeDamage == value) Tab.SetSelected("m_takeDamage" + suffix, true);
        Tab.SetSelected("m_diffSize", (State.OtherDamageForm & 1) != 0);
        Tab.SetSelected("m_diffAlpha", (State.OtherDamageForm & 2) != 0);
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x141247770: the first selected radio of each group; the other form is rebuilt from the boxes there are.</summary>
    public override void ReadControls()
    {
        foreach (var c in Checks) if (Tab.IsSelected(c.Name) is bool v) c.Set(State, v);
        foreach (var (suffix, value) in Forms)
            if (Tab.IsSelected("m_giveDamage" + suffix) == true) { State.GiveDamage = value; break; }
        foreach (var (suffix, value) in Forms)
            if (Tab.IsSelected("m_takeDamage" + suffix) == true) { State.TakeDamage = value; break; }
        int diff = 0;
        if (Tab.IsSelected("m_diffSize") is bool size)
        {
            if (size) diff |= 1;
            State.OtherDamageForm = diff;
        }
        if (Tab.IsSelected("m_diffAlpha") is bool alpha)
        {
            if (alpha) diff |= 2;
            State.OtherDamageForm = diff;
        }
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x141248140.</summary>
    public override void Save()
    {
        base.Save();
        Host.Options.BattleOption = State.Clone();
        Extras?.Save();
    }

    /// <summary>@0x141248190.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        State = new GameOption.Battle();
        State.Load(Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument(), Host.IsFeatureEnabled(0x66));
        FillControls();
    }

    protected override object CaptureClient() => State;
    protected override void RestoreClient(object saved) => State = (GameOption.Battle)saved;

    /// <summary>@0x141248240: memcmp of the 0x14-byte block, plus tab extras.</summary>
    public override int HasChanges() => GameOption.SameFields(State, Host.Options.BattleOption) && (Extras?.HasChanges() ?? 0) == 0 ? 0 : 1;
}

/// <summary>CGameOptionCommunity (gameoption.cpp:560-783): the game file's balloons and riding switch, and the account
/// file's request switches.</summary>
public sealed class CommunityOptionPage : OptionPage
{
    public GameOption.Community State = new();
    public GameOption.AccountCommunity Account = new();
    public CommunityOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x1412493a0.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Host.Options.CommunityOption.Clone();
            Account = Host.AccountCommunity.Clone();
        }
        base.Open(n);
    }

    static readonly (string Name, Func<GameOption.AccountCommunity, bool> Get, Action<GameOption.AccountCommunity, bool> Set)[] Requests =
    {
        ("m_displayChatComfirmSuper", s => s.DisplayChatComfirmSuper, (s, v) => s.DisplayChatComfirmSuper = v),
        ("m_displayChatComfirmWorld", s => s.DisplayChatComfirmWorld, (s, v) => s.DisplayChatComfirmWorld = v),
        ("m_displayChatComfirmChannel", s => s.DisplayChatComfirmChannel, (s, v) => s.DisplayChatComfirmChannel = v),
        ("m_disablePartyRequest", s => s.DisablePartyRequest, (s, v) => s.DisablePartyRequest = v),
        ("m_disableBuddyRequest", s => s.DisableBuddyRequest, (s, v) => s.DisableBuddyRequest = v),
        ("m_disableGuildRequest", s => s.DisableGuildRequest, (s, v) => s.DisableGuildRequest = v),
        ("m_disableGroupRequest", s => s.DisableGroupRequest, (s, v) => s.DisableGroupRequest = v),
        ("m_disableWhisperNotify", s => s.DisableWhisperNotify, (s, v) => s.DisableWhisperNotify = v),
        ("m_disableTradeRequest", s => s.DisableTradeRequest, (s, v) => s.DisableTradeRequest = v),
        ("m_disableHomeRequest", s => s.DisableHomeRequest, (s, v) => s.DisableHomeRequest = v),
        ("m_disableCoupleEmotionRequest", s => s.DisableCouplemotionRequest, (s, v) => s.DisableCouplemotionRequest = v),
    };

    /// <summary>@0x141249460.</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_displayMyChatBalloon", State.DisplayMyChatBalloon);
        Tab.SetSelected("m_displayOtherChatBalloon", State.DisplayOtherChatBalloon);
        Tab.SetSelected("m_disableSingleRiding", State.DisableSingleRiding);
        foreach (var r in Requests) Tab.SetSelected(r.Name, r.Get(Account));
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x141249e50.</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_displayMyChatBalloon") is bool m) State.DisplayMyChatBalloon = m;
        if (Tab.IsSelected("m_displayOtherChatBalloon") is bool o) State.DisplayOtherChatBalloon = o;
        if (Tab.IsSelected("m_disableSingleRiding") is bool r) State.DisableSingleRiding = r;
        foreach (var q in Requests) if (Tab.IsSelected(q.Name) is bool v) q.Set(Account, v);
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x14124a8d0: a changed riding switch goes to the server, then both blocks back.</summary>
    public override void Save()
    {
        base.Save();
        if (Host.Options.CommunityOption.DisableSingleRiding != State.DisableSingleRiding) Host.SendRideMode(State.DisableSingleRiding);
        Host.Options.CommunityOption = State.Clone();
        Host.AccountCommunity = Account.Clone();
        Extras?.Save();
    }

    /// <summary>@0x14124a990: the account block from DefaultAccountOption.xml, the game block from the default game
    /// document, refill.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        Account = new GameOption.AccountCommunity();
        State = new GameOption.Community();
        Account.Load(Host.DefaultAccountDocument ?? new System.Xml.Linq.XDocument());
        State.Load(Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument());
        FillControls();
    }

    protected override object CaptureClient() => (Account, State);
    protected override void RestoreClient(object saved) =>
        (Account, State) = ((GameOption.AccountCommunity, GameOption.Community))saved;

    /// <summary>@0x14124aa70: FUN_14125d2d0 / FUN_14125d740 compare every switch, plus tab extras.</summary>
    public override int HasChanges() =>
        !GameOption.SameFields(State, Host.Options.CommunityOption) || !GameOption.SameFields(Account, Host.AccountCommunity)
        || (Extras?.HasChanges() ?? 0) != 0 ? 1 : 0;
}

/// <summary>CGameOptionInputDefault (gameoptioninputdefault.cpp), pages 9..13: the key list of keySetting.xml's category
/// (the page id) with the bound keys, and the key edit: a focus in on a key cell unbinds the slot and blocks the player's keys,
/// the next key pressed (or the shoulder key released, on the pad) binds it, a bound key asks first (0x84f) and an action of
/// category 12 is replaced without asking. The keys go to the server on save (<see cref="Save"/>). The mouse buttons are keys too: InitKeys
/// makes a key for every id 1..0xcf the key name table names (the middle, side and extra buttons 0xca..0xcf; 0xc8 and 0xc9 have
/// no name), FindActiveKey(0) polls all of them through IsKeyDownGated and IsKeyDown reads a mouse id as button id - 200
/// (keytable.cpp:622, :1646; ms2inputservice.cpp:415-423). The editor takes any id its host passes to <see cref="GameOptionDialog.OnKeyId"/>;
/// the game feeds it the middle and the two side buttons as ids 0xca..0xcc (Ms2.Ui.MouseKeys), and reads them back as held
/// and as key events like a keyboard key. Ids 0xcd..0xcf (buttons 5..7) stay unbound: Godot has no button for them. The wheel under
/// Ctrl, Shift or Alt is a key too (our addition, <see cref="WheelKeys"/>): the game feeds a notch as its id, and a modifier pressed
/// in the edit binds on its release so the notch can come first.</summary>
public sealed class InputOptionPage : OptionPage
{
    public InputOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x141250c10: n 0 runs the base (fill or pend) and ends any edit; otherwise the list is refreshed.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            base.Open(n);
            if (Id == 9) Host.Keys?.BackupKeys();
            LeaveEdit();
            changed = false;
            confirm = false;
            quickSlots.Clear();      // a reset of an earlier open is over: what was on the slots then is not to come back
            filter = "";
            Tab.SetKeyFilter(Type, "");
        }
        else RefreshKeyList(Type);
    }

    /// <summary>@0x141250c80: n 0 ends any edit.</summary>
    public override void Close(int n)
    {
        base.Close(n);
        if (n == 0) LeaveEdit();
    }

    // ---- the key edit (gameoptioninputdefault.cpp) ----

    /// <summary>The edited setting (m_spEdit with its priority), the key the slot had (m_nOldKey), the confirm box up (m_bConfirm),
    /// the page changed (m_bChanged), the player's keys released (m_nRelease), the re-release deadline (m_timer, -1 off) and the shoulder
    /// key held on the pad (s_nHeldKey).</summary>
    bool editing, confirm, changed, released = true;
    long editAction, timerEnd = -1;
    int editType, editPriority, oldKey, heldKey;
    /// <summary>A Ctrl, Shift or Alt pressed during the edit (our addition for the wheel keys, <see cref="WheelKeys"/>): a wheel
    /// notch while it is held binds the wheel key, its release binds the modifier itself.</summary>
    int heldModifier;

    public override bool IsEditing => editing;

    /// <summary>vfunc_14 (@0x141251d90): m_bChanged.</summary>
    public override int HasChanges() => changed ? 1 : 0;

    /// <summary>FUN_141252cf0 (@0x141252cf0): blocks or releases the player's keys, once per change.</summary>
    void ReleaseKeys(bool release)
    {
        if (released == release) return;
        released = release;
        Host.BlockKeys(release);
    }

    /// <summary>vfunc_13 (@0x141251490): 300 ms after a bind the player's keys are released.</summary>
    public override void Update()
    {
        if (timerEnd < 0 || Host.NowMs < timerEnd) return;
        timerEnd = -1;
        ReleaseKeys(true);
    }

    /// <summary>FUN_141252460 (@0x141252460): leaves the edit; an edit of a prefix-only action (a pad shoulder key's) is first
    /// put back as it was (FUN_141252840(0)).</summary>
    void LeaveEdit()
    {
        if (!editing || !(Host.Keys?.IsPrefixOnlyAction(editAction) ?? false))
        {
            editing = false;
            oldKey = 0;
            timerEnd = -1;
            ReleaseKeys(true);
        }
        else CancelEdit(0);
    }

    /// <summary>BeginKeyEdit (@0x1412525c0): a focus in on a key cell. The action comes as the row's keyGUID (a string, or the int of
    /// action 0x49409); its slot is unbound, the player's keys are blocked and Apply is enabled.</summary>
    void BeginKeyEdit(object keyGuid, int priority)
    {
        changed = true;
        long action = ActionOf(keyGuid);
        if (action == 0) return;
        var keys = Host.Keys;
        if (keys?.FindSettingParam(action) is { } param)
        {
            oldKey = keys.FindKeyByActionAndPriority(action, priority);
            editing = true;
            heldModifier = 0;
            editAction = action;
            editType = param.Type;
            editPriority = priority;
            if (oldKey != 0) keys.BindEdited(oldKey, 0, 0, priority, -1);       // FUN_1412524d0: the slot is unbound
            ReleaseKeys(false);
        }
        Host.SetApplyEnabled(true);                                                // FUN_140a02d90(1)
    }

    /// <summary>atoi of the keyGUID (ActionToString writes the action as %I64u; the 0x49409 row sends the int).</summary>
    static long ActionOf(object keyGuid)
    {
        if (keyGuid is string str)
        {
            int i = 0;
            while (i < str.Length && char.IsWhiteSpace(str[i])) i++;
            long value = 0;
            for (; i < str.Length && str[i] >= '0' && str[i] <= '9'; i++) value = value * 10 + (str[i] - '0');
            return value;
        }
        return keyGuid == null ? 0 : Convert.ToInt64(keyGuid, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>FUN_141252700 (@0x141252700): binds the edited slot to the key; on success the list refreshes, the 300 ms timer starts
    /// and the edit ends.</summary>
    void Bind(int key)
    {
        if (!editing || key == 0 || Host.Keys == null) return;
        if (!Host.Keys.BindEdited(key, editType, editAction, editPriority, oldKey)) return;
        RefreshKeyList(Type);
        timerEnd = Host.NowMs + 300;
        editing = false;
        oldKey = 0;
    }

    /// <summary>FUN_141252840 (@0x141252840): the slot gets its old key back, and the notice (with this page as the listener).</summary>
    void CancelEdit(int messageId)
    {
        Bind(oldKey);
        if (messageId != 0) Host.PageTextBox(Host.Common(messageId), 0, "", this);
    }

    /// <summary>FUN_141252d40 (@0x141252d40): whether the key may be bound to the edited slot; a pad shoulder action takes only a
    /// shoulder key (0x853), a shoulder key only a shoulder action, the third key only a pad key (0x855) and the others no pad key
    /// (0x854); a refusal cancels the edit with the notice.</summary>
    bool KeyFitsEdit(int key)
    {
        var keys = Host.Keys;
        bool prefixOnly = keys.IsPrefixOnlyAction(editAction);
        if (prefixOnly && !keys.IsShoulderKey(key)) { CancelEdit(0x853); return false; }
        if (keys.IsShoulderKey(key) && keys.IsPrefixOnlyAction(keys.GetKeyAction(key)) && !prefixOnly) { CancelEdit(0x853); return false; }
        if (editPriority == 2)
        {
            if (key < 0x91 || WheelKeys.IsWheelKey(key)) { CancelEdit(0x855); return false; }   // a wheel key is no pad key
        }
        else if (keys.IsGamepadKey(key)) { CancelEdit(0x854); return false; }
        return true;
    }

    /// <summary>A keyboard key goes down (the client polls FindActiveKey(0)): nothing is held, so the key is the capture. A Ctrl, Shift
    /// or Alt waits for its release instead (<see cref="CaptureKeyUp"/>), so a wheel notch with it held binds the wheel key; any
    /// other key pressed meanwhile is the capture.</summary>
    public override bool CaptureKey(int key)
    {
        if (!editing || confirm || Host.IsClosed) return false;
        heldKey = 0;
        if (WheelKeys.IsModifierKey(key)) { heldModifier = key; return true; }
        heldModifier = 0;
        return Take(key);
    }

    /// <summary>A keyboard key goes up: the waiting modifier is the capture (<see cref="CaptureKey"/>).</summary>
    public override bool CaptureKeyUp(int key)
    {
        if (heldModifier == 0 || key != heldModifier) return false;
        heldModifier = 0;
        if (!editing || confirm || Host.IsClosed) return false;
        return Take(key);
    }

    /// <summary>vfunc_8's pad polling: with a shoulder key held, a combine key with it is waited out, another key held with it is the
    /// capture, and the shoulder alone is remembered; the remembered shoulder key is the capture once nothing is held.</summary>
    public override bool CapturePadKeys(int prefix, int active)
    {
        if (!editing || confirm || Host.IsClosed) return false;
        int key = 0;
        if (prefix != 0)
        {
            if (prefix == active) { heldKey = prefix; return false; }
            if (Host.Keys.IsShoulderPadCombo(active)) { heldKey = 0; return false; }
            if (active == 0) { heldKey = prefix; return false; }
            heldKey = 0;
            key = active;
        }
        else if (active != 0) { heldKey = 0; key = active; }
        else if (heldKey != 0) { key = heldKey; heldKey = 0; }
        else return false;
        return Take(key);
    }

    /// <summary>The captured key of vfunc_8 (:78-120): the key must fit the slot (else the confirm wait with the notice up), be
    /// rebindable (else 0x84c), and when another action holds it that one is replaced after a question (0x84f, the action's name; a
    /// quick slot's with its key), without one for an action of category 12.</summary>
    bool Take(int key)
    {
        if (!KeyFitsEdit(key))
        {
            confirm = true;
            heldKey = 0;
            return true;      // the client's 0: ours arrives as an event, and the refused key is not to act in the game either
        }
        var keys = Host.Keys;
        if (!keys.IsKeyRebindable(key))
        {
            Host.Notice(0x84c);
            return true;
        }
        long action = keys.GetKeyAction(key);
        if (action == 0 || keys.IsListedInCategory12(action)) { Bind(key); return true; }
        string name = keys.IsQuickSlotAction(action) ? $"{keys.ActionName(action)}[{keys.GetKeyName(key)}]" : keys.ActionName(action);
        confirm = true;
        Host.PageTextBox(Host.FormatStringId(0x84f, name), 1, key.ToString(System.Globalization.CultureInfo.InvariantCulture), this);
        return true;
    }

    /// <summary>OnMessage (@0x141252f20): the answer of the 0x84f question (tag = the key) or of a notice (tag empty): the box closes;
    /// yes binds the key, any other answer puts the old key back; then the edit ends (FUN_141252460).</summary>
    public override void OnMessage(string tag, int answer)
    {
        confirm = false;
        Host.NextMessageBox();
        int key = int.TryParse(tag, out var k) ? k : 0;
        if (answer == 0) Bind(key);
        else if (editing && oldKey != 0) Bind(oldKey);
        LeaveEdit();
    }

    /// <summary>@0x1412514e0.</summary>
    public override void FillControls() => RefreshKeyList(Type);
    /// <summary>@0x141251510.</summary>
    public override void ReadControls() => RefreshKeyList(Type);

    /// <summary>m_mapQuickSlots (+0x98): the quick slots as they were before a key reset, slot to (skill, item uid); the entry's
    /// item id stays 0 (the client's Unk_SsQuickEntry sets the skill and the uid only, :355-357).</summary>
    readonly Dictionary<int, (int SkillId, long ItemUid)> quickSlots = new();
    readonly List<int> boundKeys = new();

    /// <summary>FUN_141252c10 (@0x141252c10, gameoptioninputdefault.cpp:642-650): pages 9..12 are in their tab when it is the
    /// dialog's; the rest compare with tab 9.</summary>
    bool InTab() => Id >= 9 && Id <= 12 ? Type == Dialog.ClientTab : Type == 9;

    /// <summary>FUN_1412532f0 (@0x1412532f0, :843-848): posts NotifyChangeGameOptionInput(id) while the page is active.</summary>
    void NotifyChanged()
    {
        if (Active) Host.NotifyChangeGameOptionInput(Id);
    }

    /// <summary>FUN_141252970 (@0x141252970, :602-622): in the tab, the snapshot is rebuilt from every bound key: its skill and item
    /// uid, and the slot of the current page holding both (-1 is left out).</summary>
    void SnapshotQuickSlots()
    {
        if (!InTab()) return;
        quickSlots.Clear();
        var q = Host.QuickSlots;
        if (q == null) return;
        q.GetBoundKeys(boundKeys);
        foreach (int key in boundKeys)
        {
            int skill = q.SkillIdByKey(key);
            long uid = q.ItemUidByKey(key);
            int slot = q.FindSlot(skill, uid);
            if (slot != -1) quickSlots[slot] = (skill, uid);
        }
    }

    /// <summary>FUN_141252ae0 (@0x141252ae0, :625-638): each snapshot entry goes back on its slot of the current page
    /// (FUN_14092f690), then RefreshQuickSlots and the notify.</summary>
    void PutBackQuickSlots()
    {
        var q = Host.QuickSlots;
        if (q != null)
        {
            int page = q.Page;
            foreach (var (slot, e) in quickSlots) q.Put(e.SkillId, 0, e.ItemUid, page, slot);
            q.Refresh();
        }
        NotifyChanged();
    }

    /// <summary>
    /// ResetKeysToDefault(nPadKind) (@0x141252200, gameoptioninputdefault.cpp:444-485): in the tab, the quick slots are snapshotted;
    /// with the game pad feature (0xb5) on, pad kind 2 loads DefaultPSKey.xml and kinds 1 and 3 DefaultXboxKey.xml through
    /// FUN_141429e60 (sent to the server); any other kind, or the feature off, loads DefaultKey.xml with nothing sent
    /// (the global client, 0x1409c1670, opens the key layout window there: <see cref="IGameOptionDialogHost.PicksKeyLayout"/>). Then the slots
    /// refresh and the notify posts; the list refreshes when the tab is current; the edit is dropped (m_spEdit = 0). Ours: default keys
    /// are a change like an edited key, so closing the dialog asks about them.
    /// </summary>
    void ResetKeysToDefault(int padKind)
    {
        if (InTab())
        {
            SnapshotQuickSlots();
            if (Host.IsFeatureEnabled(0xb5) && padKind is 1 or 2 or 3) { Host.Keys?.LoadDefaultPadKeys(padKind); changed = true; }
            else if (Host.PicksKeyLayout) Host.OpenKeySettingSelect();
            else { Host.Keys?.LoadDefaultKeyboardKeys(); changed = true; }
            Host.QuickSlots?.Refresh();
            NotifyChanged();
        }
        if (Dialog.ClientTab == Type) RefreshKeyList(Type);
        editing = false;
    }

    /// <summary>vfunc_12 (@0x141251e90, :402-432): a page reset (FUN_141254a00 != 0) with the game pad feature (0xb5) on, in its tab,
    /// asks s_gameoption_input_reset_message first (the pad arg is whether a pad is connected) and resets from the answer
    /// (<see cref="OnResetMessage"/>); with the feature off the keyboard file loads (pad kind 0); a reset of all pages resets for
    /// the connected pad's kind.</summary>
    public override void ResetToDefaults()
    {
        if (Dialog.ResetScope == 0) { ResetKeysToDefault(Host.GetPadKind()); return; }
        if (!Host.IsFeatureEnabled(0xb5)) { ResetKeysToDefault(0); return; }
        if (InTab()) Host.ResetMessageBox(Host.GetPadKind() != 0 ? "1" : "0", OnResetMessage);
    }

    /// <summary>FUN_1412523d0 (@0x1412523d0, :623-635): the first button resets: a pad arg of 0 for the keyboard file, otherwise for
    /// the connected pad's kind. Handled either way.</summary>
    bool OnResetMessage(int button, string padArg)
    {
        if (button == 0) ResetKeysToDefault((int.TryParse(padArg, out var pad) ? pad : 0) == 0 ? 0 : Host.GetPadKind());
        return true;
    }

    /// <summary>vfunc_9 (@0x141251db0, gameoptioninputdefault.cpp:378-385, 592-638): page 9 restores keys from backup (FUN_141252940),
    /// then puts the snapshot's quick slots back (FUN_141252ae0). Ours: the page is unchanged and its snapshot used up after it.</summary>
    public override void DropChanges()
    {
        changed = false;
        if (Id == 9)
        {
            Host.Keys?.RestoreKeysFromBackup();
            PutBackQuickSlots();
        }
        quickSlots.Clear();
    }

    /// <summary>vfunc_10 (@0x141251df0, gameoptioninputdefault.cpp:389-400): sends dirty keys to server, backs up on page 9, drops the
    /// snapshot, UpdateModifiedKeys on the main player info and posts the notify.</summary>
    public override void Save()
    {
        base.Save();
        Host.Keys?.SendKeysToServer();
        if (Id == 9) Host.Keys?.BackupKeys();
        quickSlots.Clear();
        Host.QuickSlots?.UpdateModifiedKeys();
        NotifyChanged();
        changed = false;
    }

    /// <summary>Intentional QoL extension over CGameOptionInputDefault (gameoptioninputdefault.cpp:150): substring filter
    /// applied to key rows (action name, keyboard bindings and gamepad bindings); empty shows every row.</summary>
    string filter = "";
    public string Filter => filter;

    /// <summary>Sets the key-row filter text and refreshes the current category list.</summary>
    public void SetFilter(string text)
    {
        string next = text ?? "";
        if (filter == next) return;
        filter = next;
        RefreshKeyList(Type);
    }

    /// <summary>
    /// Intentional QoL extension over CGameOptionInputDefault (gameoptioninputdefault.cpp): unbinds a single unlocked slot
    /// (primary 0, secondary 1, or gamepad/thirdly 2) of the row identified by <paramref name="keyGuid"/>. Locked slots,
    /// prefix-only shoulder actions (0xc3501..0xc3503), and action 0x49409's fixed Esc secondary slot are never cleared.
    /// Returns true when a binding was cleared.
    /// </summary>
    public bool ClearKey(object keyGuid, int priority)
    {
        if (confirm) return false;
        long action = ActionOf(keyGuid);
        if (action == 0 || priority is < 0 or > 2) return false;
        var keys = Host.Keys;
        if (keys?.FindSettingParam(action) is not { } param) return false;
        if (!SlotClearable(keys, param, priority)) return false;

        if (editing && editAction == action && editPriority == priority)
        {
            // BeginKeyEdit already unbound oldKey; finish the edit leaving the slot unbound.
            editing = false;
            oldKey = 0;
            timerEnd = -1;
            ReleaseKeys(true);
            changed = true;
            Host.SetApplyEnabled(true);
            RefreshKeyList(Type);
            return true;
        }
        LeaveEdit();
        if (!UnbindSlot(keys, param, priority)) return false;
        changed = true;
        Host.SetApplyEnabled(true);
        RefreshKeyList(Type);
        return true;
    }

    /// <summary>
    /// Intentional QoL extension over CGameOptionInputDefault (gameoptioninputdefault.cpp): unbinds every unlocked slot
    /// (keyboard primary/secondary and gamepad thirdly when feature 0xb5 is on) on the row identified by
    /// <paramref name="keyGuid"/>. Returns true when at least one binding was cleared.
    /// </summary>
    public bool ClearRow(object keyGuid)
    {
        if (confirm) return false;
        long action = ActionOf(keyGuid);
        if (action == 0) return false;
        var keys = Host.Keys;
        if (keys?.FindSettingParam(action) is not { } param) return false;

        bool cleared = false;
        if (editing && editAction == action && SlotClearable(keys, param, editPriority))
        {
            int editedSlot = editPriority;
            editing = false;
            oldKey = 0;
            timerEnd = -1;
            ReleaseKeys(true);
            cleared = true;
            for (int p = 0; p < 3; p++)
                if (p != editedSlot && UnbindSlot(keys, param, p)) cleared = true;
        }
        else
        {
            LeaveEdit();
            for (int p = 0; p < 3; p++)
                if (UnbindSlot(keys, param, p)) cleared = true;
        }
        if (!cleared) return false;
        changed = true;
        Host.SetApplyEnabled(true);
        RefreshKeyList(Type);
        return true;
    }

    bool SlotClearable(IKeyTable keys, KeySetting param, int priority) => priority switch
    {
        0 => param.PrimaryLocked == 0,
        1 => param.SecondaryLocked == 0 && param.Action != 0x49409,
        2 => Host.IsFeatureEnabled(0xb5) && param.ThirdlyLocked == 0 && !keys.IsPrefixOnlyAction(param.Action),
        _ => false,
    };

    bool UnbindSlot(IKeyTable keys, KeySetting param, int priority)
    {
        if (!SlotClearable(keys, param, priority)) return false;
        int bound = keys.FindKeyByActionAndPriority(param.Action, priority);
        if (bound == 0) return false;
        return keys.BindEdited(bound, 0, 0, priority, -1);
    }

    static bool MatchesFilter(KeyRow row, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string needle = Text.JamoSearchText.Lower(Text.JamoSearchText.Of(query.Trim()));
        if (needle.Length == 0) return true;
        return ContainsKeyText(row.Label, needle)
            || ContainsKeyText(row.PrimaryKey, needle)
            || ContainsKeyText(row.SecondaryKey, needle)
            || ContainsKeyText(row.ThirdlyKey, needle);
    }

    static bool ContainsKeyText(string text, string needle)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return Text.JamoSearchText.Lower(Text.JamoSearchText.Of(text)).Contains(needle, StringComparison.Ordinal);
    }

    /// <summary>RefreshKeyList @0x141250cc0: a row per setting of the page id's category. Action 0x49409 shows key 1 as
    /// its second key and keeps an int keyGUID; the third key shows only with the game pad feature (0xb5). Intentional QoL
    /// extension: rows are filtered by <see cref="Filter"/> when non-empty and carry <see cref="KeyRow.CanClear"/>.</summary>
    public void RefreshKeyList(int category)
    {
        var keys = Host.Keys;
        bool pad = Host.IsFeatureEnabled(0xb5);
        var rows = new List<KeyRow>();
        if (keys?.GetSettingList(Id) is { } list)
            foreach (var k in list)
            {
                int primary = keys.FindKeyByActionAndPriority(k.Action, 0);
                int secondary = keys.FindKeyByActionAndPriority(k.Action, 1);
                int thirdly = keys.FindKeyByActionAndPriority(k.Action, 2);
                bool special = k.Action == 0x49409;
                var row = new KeyRow(keys.ActionName(k.Action),
                    special ? 0x49409 : k.Action.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    keys.GetKeyName(primary), special ? keys.GetKeyName(1) : keys.GetKeyName(secondary),
                    pad ? keys.GetKeyName(thirdly) : "",
                    k.PrimaryLocked == 0, k.SecondaryLocked == 0, k.ThirdlyLocked == 0, pad ? 1 : 0);
                if (MatchesFilter(row, filter)) rows.Add(row);
            }
        Tab.SetKeyRows(category, Type, rows);
    }

    /// <summary>@0x141251a30: OnSelectCategory refreshes the list for the category given; onFocusIn* starts the key edit of the
    /// row's action in the slot (primary 0, secondary 1, thirdly 2), onFocusOut* ends it unless the confirm box is up.
    /// Intentional QoL extensions: onKeyFilter updates the row filter, onClearRow / onClearKey unbind unlocked slots, and
    /// onCancelKeyEdit leaves an active edit when the filter input takes focus.</summary>
    public override int OnMovieCall(string name, object[] args)
    {
        if (string.Equals(name, "OnSelectCategory", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) RefreshKeyList(Convert.ToInt32(args[0], System.Globalization.CultureInfo.InvariantCulture));
            return 1;
        }
        if (string.Equals(name, "onKeyFilter", StringComparison.OrdinalIgnoreCase))
        {
            SetFilter(args is { Length: > 0 } && args[0] != null ? Convert.ToString(args[0], System.Globalization.CultureInfo.InvariantCulture) : "");
            return 1;
        }
        if (string.Equals(name, "onClearRow", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) ClearRow(args[0]);
            return 1;
        }
        if (string.Equals(name, "onClearKey", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 1 }) ClearKey(args[0], Convert.ToInt32(args[1], System.Globalization.CultureInfo.InvariantCulture));
            return 1;
        }
        if (string.Equals(name, "onCancelKeyEdit", StringComparison.OrdinalIgnoreCase))
        {
            LeaveEdit();
            return 1;
        }
        for (int i = 0; i < FocusIn.Length; i++)
        {
            if (string.Equals(name, FocusIn[i], StringComparison.OrdinalIgnoreCase))
            {
                BeginKeyEdit(args is { Length: > 0 } ? args[0] : null, i);
                return 1;
            }
            if (string.Equals(name, FocusOut[i], StringComparison.OrdinalIgnoreCase))
            {
                if (!confirm) LeaveEdit();
                return 1;
            }
        }
        return 0;
    }

    static readonly string[] FocusIn = { "onFocusInPrimary", "onFocusInSecondary", "onFocusInThirdly" };
    static readonly string[] FocusOut = { "onFocusOutPrimary", "onFocusOutSecondary", "onFocusOutThirdly" };
}

/// <summary>CGameOptionGamePad (gameoptiongamepad.cpp): two check boxes and the vibration box, three sliders; the state is a
/// copy of CGameOption's gamepad block.</summary>
public sealed class GamePadOptionPage : OptionPage
{
    public readonly GameOption.GamePad State = new();
    public GamePadOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x140a57240: n 0 copies the stored block.</summary>
    public override void Open(int n)
    {
        if (n == 0) State.CopyFrom(Host.GamePad);
        base.Open(n);
    }

    /// <summary>@0x140a572e0; the sensitivities show x100.</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_bGamePadUse", State.Use);
        Tab.SetSelected("m_bShowSkillName", State.ShowSkillName);
        Tab.SetValue("m_gamePadLStickMoveSensitivity", State.LStick);
        Tab.SetSelected("m_bVibration", State.Vibration);
        Tab.SetValue("m_sensitivityH", State.SensitivityH * 100f);
        Tab.SetValue("m_sensitivityV", State.SensitivityV * 100f);
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x140a57730: the left stick (feature 0xd6) and vibration (0xc3) read as 0 / false without their feature; the
    /// sensitivities have a floor of 0.01.</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_bGamePadUse") is bool use) State.Use = use;
        if (Tab.IsSelected("m_bShowSkillName") is bool skill) State.ShowSkillName = skill;
        if (Tab.GetValue("m_gamePadLStickMoveSensitivity") is float stick) State.LStick = Host.IsFeatureEnabled(0xd6) ? (int)stick : 0;
        if (Tab.IsSelected("m_bVibration") is bool vibration) State.Vibration = Host.IsFeatureEnabled(0xc3) && vibration;
        if (Tab.GetValue("m_sensitivityH") is float h) State.SensitivityH = Math.Max(h / 100f, 0.01f);
        if (Tab.GetValue("m_sensitivityV") is float v) State.SensitivityV = Math.Max(v / 100f, 0.01f);
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x140a57c20: the stored block takes the state, then SetGamepadEnabled(state.Use, notify), then with the input
    /// service in the pad's cursor mode the mouse cursor is unlocked and shows the hand (<see cref="IGameOptionDialogHost.ResetPadCursorIfCursorMode"/>).</summary>
    public override void Save()
    {
        base.Save();
        Host.GamePad.CopyFrom(State);
        Host.SetGamepadEnabled(Host.GamePad, State.Use, true);
        Host.ResetPadCursorIfCursorMode();
        Extras?.Save();
    }

    /// <summary>@0x140a57d00: the defaults, then the default game document's gamepad section (FUN_1412442a0).</summary>
    public override void ResetToDefaults()
    {
        State.Reset();
        var d = Host.DefaultGameDocument;
        if (d != null) State.Load(d, Host.IsFeatureEnabled(0xc3), Host.IsFeatureEnabled(0xd6));
        base.ResetToDefaults();
        FillControls();
    }

    protected override object CaptureClient()
    {
        var copy = new GameOption.GamePad();
        copy.CopyFrom(State);
        return copy;
    }
    protected override void RestoreClient(object saved) => State.CopyFrom((GameOption.GamePad)saved);

    /// <summary>@0x140a57db0 (a memcmp).</summary>
    public override int HasChanges() => State.SameAs(Host.GamePad) && (Extras?.HasChanges() ?? 0) == 0 ? 0 : 1;
}

/// <summary>CGameOptionPersonalInfoAgreement (gameoptionpersonalinfoagreement.cpp): the agree / deny radio buttons of the log
/// sending question.</summary>
public sealed class AgreementOptionPage : OptionPage
{
    public readonly PersonalInfoAgreement State = new();
    public AgreementOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x140a45dd0: n 0 copies the stored agreement.</summary>
    public override void Open(int n)
    {
        if (n == 0) State.CopyFrom(Host.Agreement);
        base.Open(n);
    }

    /// <summary>@0x140a45e50: the detail button.</summary>
    public override int OnMovieCall(string method, object[] args)
    {
        if (string.Equals(method, "OnDetail", StringComparison.OrdinalIgnoreCase)) Host.OpenAgreementDetail();
        return 0;
    }

    /// <summary>@0x140a45ed0.</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_sendLogAgree", State.Agree);
        Tab.SetSelected("m_sendLogDeny", !State.Agree);
    }

    /// <summary>@0x140a46040: agree and deny each only set their answer when selected, then group 0 takes mode 2 (agree) or 4 on
    /// the page copy, and the reminders refresh.</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_sendLogAgree") == true) State.Agree = true;
        if (Tab.IsSelected("m_sendLogDeny") == true) State.Agree = false;
        State.SetGroup(0, State.Agree ? 2u : 4u);
        Host.RefreshAgreementReminders();
    }

    /// <summary>@0x140a461f0 (no region gate): when the answer or group 0's agreement differs from the stored one, the stored
    /// agreement takes the page copy and the answer goes to the server. The stored word is filled from the server only for
    /// region 3 (scenestategame.cpp:11161-11168, SetFlagsAndRefresh); on the Korean service nothing fills it, so it stays 0,
    /// group 0 is never agreed and every Save sends mode 2 (agree) or 4 (deny), as the client does.
    /// FUN_141262090 (@0x141262090, gameoptionstruct.cpp:3503-3518) is the host's RefreshAgreementReminders (the menu icons'
    /// red circles included). The host's HasTutorial hook is its first check (WorldService::HasTutorial, the field's tutorialType).
    /// The call at scene entry (SetFlagsAndRefresh, scenestategame.cpp:11161-11168) needs DAT_143ab0248 == 3 (China) and is not made
    /// on the Korean service. OpenLink (:3597) navigates UIWebBrowserBase 0x4e6a; the host opens
    /// the PersonalInfoAgreementURL constant in the system browser (WebPage). MyPC::SendHouseSetting (mypc.cpp:4385-4396) sends the same 0xC0 after
    /// the RequestCube 0x18 packet (HouseSettingRequest; the host's SendHouseSetting). The house visit question and the home option dialog (its other caller, HomeOptionHost) are wired.</summary>
    public override void Save()
    {
        base.Save();
        var stored = Host.Agreement;
        if (State.Agree != stored.Agree || !stored.HasGroupAgreement(0))
        {
            int mode = State.Agree ? 2 : 4;
            stored.CopyFrom(State);
            Host.SendAgreement(mode);
            Host.RefreshAgreementReminders();
        }
    }

    /// <summary>@0x140a462f0: the page copy's answer is cleared and re-derived from its flags.</summary>
    public override void ResetToDefaults()
    {
        State.Agree = false;
        State.RefreshAgree();
        FillControls();
    }

    /// <summary>@0x140a46390.</summary>
    public override int HasChanges() => State.Agree != Host.Agreement.Agree ? 1 : 0;
}

/// <summary>CGameOptionLanguage (gameoptionlanguage.cpp): the language, region and voice dropdowns, filled from
/// gameoptionlocale.xml's row; the state is CGameOption's language block (languageIndex, voiceIndex).</summary>
public sealed class LanguageOptionPage : OptionPage
{
    public GameOption.Language State = new(0);
    public LanguageOptionPage(int id, int type) : base(id, type) { }

    static GameOption.Language Copy(GameOption.Language l) => new(0) { LanguageIndex = l.LanguageIndex, VoiceIndex = l.VoiceIndex };

    /// <summary>@0x140cfb4e0: n 0 copies the block, otherwise the dropdowns are filled (FUN_140cfbf50).</summary>
    public override void Open(int n)
    {
        if (n == 0) State = Copy(Host.Options.LanguageOption);
        else Fill();
        base.Open(n);
    }

    /// <summary>FUN_140cfbf50 (@0x140cfbf50): each dropdown gets ClearItems and a {label, index} row per code; three rows or
    /// fewer set menuRowCount, one row disables it. NA's region dropdown holds the connect block's region name
    /// ("stage" when empty), selected and disabled.</summary>
    void Fill()
    {
        var row = Host.LocaleData;
        if (row == null) return;
        FillList("m_languageSelect", row.Languages, c => "s_gameoption_language_" + c, GameOptionLocale.GetLanguageId);
        if (Host.Region == 2)
        {
            string region = Host.Options.ConnectOption.Region;
            if (string.IsNullOrEmpty(region)) region = "stage";
            if (Tab.SetItemRows("m_regionSelect", new[] { (Host.CommonByKey("s_gameoption_region_" + region), 0) }))
            {
                Tab.SetMenuRowCount("m_regionSelect", 1);
                Tab.SetSelectedIndex("m_regionSelect", 0);
                Tab.SetEnabled("m_regionSelect", false);
            }
        }
        else FillList("m_regionSelect", row.Regions, c => "s_gameoption_region_" + c, GameOptionLocale.RegionId);
        FillList("m_voiceSelect", row.Voices, c => "s_gameoption_voice_" + c, GameOptionLocale.GetLanguageId);
    }

    void FillList(string name, string[] codes, Func<string, string> key, Func<string, int> index)
    {
        var rows = codes.Select(c => (Host.CommonByKey(key(c)), index(c))).ToList();
        if (!Tab.SetItemRows(name, rows)) return;
        if (codes.Length <= 3) Tab.SetMenuRowCount(name, codes.Length);
        if (codes.Length == 1) Tab.SetEnabled(name, false);
    }

    /// <summary>@0x140cfb590: each dropdown selects the row whose code matches. The client's region loop counts the region
    /// codes but compares the voice codes to the region's code; kept.</summary>
    public override void FillControls()
    {
        var row = Host.LocaleData;
        if (row == null) return;
        Select("m_languageSelect", row.Languages.Length, i => row.Languages[i], GameOptionLocale.LanguageCode(State.LanguageIndex));
        Select("m_regionSelect", row.Regions.Length, i => i < row.Voices.Length ? row.Voices[i] : null, GameOptionLocale.RegionCode(Host.Region));
        Select("m_voiceSelect", row.Voices.Length, i => row.Voices[i], GameOptionLocale.LanguageCode(State.VoiceIndex));
    }

    void Select(string name, int count, Func<int, string> code, string want)
    {
        for (int i = 0; i < count; i++)
            if (string.Equals(code(i), want, StringComparison.OrdinalIgnoreCase)) { Tab.SetSelectedIndex(name, i); break; }
    }

    /// <summary>@0x140cfb9e0: the selected rows' "index".</summary>
    public override void ReadControls()
    {
        if (Tab.GetSelectedItemIndex("m_languageSelect") is int l) State.LanguageIndex = l;
        if (Tab.GetSelectedItemIndex("m_voiceSelect") is int v) State.VoiceIndex = v;
    }

    internal static readonly string[] KorVoiceFiles =
    {
        "./Data/Sound/MS2Sound_AttackVoice_Kor_def.fsb", "./Data/Sound/MS2Sound_Emotion_Kor_def.fsb",
        "./Data/Sound/MS2Sound_Voice_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice2_Kor_def.fsb",
        "./Data/Sound/MS2Sound_Voice3_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice4_Kor_def.fsb",
        "./Data/Sound/MS2Sound_Voice5_Kor_def.fsb", "./Data/Sound/MS2Sound_Voice6_Kor_def.fsb",
    };

    /// <summary>FUN_140cfbcd0 (@0x140cfbcd0): only CN checks; its Chinese voice is always there, the Korean one needs its
    /// sound files.</summary>
    bool VoiceAvailable(int voice)
    {
        if (Host.Region != 3) return true;
        if (voice == 3) return true;
        if (voice == 0) return KorVoiceFiles.All(Host.FileExists);
        return false;
    }

    /// <summary>@0x140cfcb20: a changed language asks for a restart; a changed voice is checked (a missing one goes back with
    /// s_gameoption_voice_select_warning) and asks for a restart when it differs from the running voice; then stored. Ours:
    /// a changed language goes to <see cref="IGameOptionDialogHost.SwitchLanguage"/> after the store, and the restart notice
    /// shows only when the host keeps the restart (or the voice asks for one); a switch at the scene's end says so
    /// (<see cref="LanguageNextSceneKey"/>).</summary>
    public override void Save()
    {
        base.Save();
        var stored = Host.Options.LanguageOption;
        bool languageChanged = State.LanguageIndex != stored.LanguageIndex;
        bool restart = false;
        if (State.VoiceIndex != stored.VoiceIndex)
        {
            bool ok = VoiceAvailable(State.VoiceIndex);
            if (!ok)
            {
                State.VoiceIndex = stored.VoiceIndex;
                Tab.SetSelectedIndex("m_voiceSelect", State.VoiceIndex);
                Host.TextNotice(Host.CommonByKey("s_gameoption_voice_select_warning"));
            }
            else if (Host.RunningVoice != State.VoiceIndex) restart = true;
        }
        Host.Options.LanguageOption = Copy(State);
        var kind = languageChanged ? Host.SwitchLanguage(State.LanguageIndex) : LanguageSwitch.Now;
        if (restart || kind == LanguageSwitch.Restart) Host.TextNotice(Host.CommonByKey("s_gameoption_voice_select_restart"));
        else if (kind == LanguageSwitch.NextScene) Host.TextNotice(Host.OwnText(LanguageNextSceneKey));
    }

    /// <summary>Our notice when the new language waits for the field's UI to end (<see cref="LanguageSwitch.NextScene"/>).</summary>
    public const string LanguageNextSceneKey = "$s_ms2godot_language_next_scene";
    /// <summary>Our line while the new language's tables are written.</summary>
    public const string LanguagePreparingKey = "$s_ms2godot_language_preparing";

    /// <summary>@0x140cfce00: reset to the region's values, read the default game document, refill.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        State = new GameOption.Language(Host.Region);
        State.Load(Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument());
        FillControls();
    }

    protected override object CaptureClient() => State;
    protected override void RestoreClient(object saved) => State = (GameOption.Language)saved;

    /// <summary>@0x140cfceb0.</summary>
    public override int HasChanges() =>
        State.LanguageIndex != Host.Options.LanguageOption.LanguageIndex || State.VoiceIndex != Host.Options.LanguageOption.VoiceIndex ? 1 : 0;
}

/// <summary>CGameOptionGraphicDefault (gameoption.cpp). The page state is a copy of the graphic and optimizer options
/// (m_state, m_state2), stored back on save.</summary>
public sealed class GraphicOptionPage : OptionPage
{
    public GameOption.Graphic State = new();
    public GameOption.Optimizer State2 = new();
    bool filled;   // m_n74: onDisplayQuality is ignored until the controls are filled

    public GraphicOptionPage(int id, int type) : base(id, type) { }

    GameOption.Graphic Global => Host.Options.GraphicOption;
    GameOption.Optimizer Global2 => Host.Options.OptimizerOption;

    /// <summary>@0x14124abe0: n 0 copies the stored options into the page state.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Global.Clone();
            State2 = Global2.Clone();
            filled = false;
        }
        base.Open(n);
    }

    /// <summary>@0x14124ac90: onDisplayQuality(level) from the quality slider. The hdr box, the shadow index and the
    /// effect step follow the level; a level above the benchmark warns once (0x84d s_gameoption_quality_warning).</summary>
    public override int OnMovieCall(string method, object[] args)
    {
        if (!string.Equals(method, "onDisplayQuality", StringComparison.OrdinalIgnoreCase) || !filled || args.Length == 0)
            return base.OnMovieCall(method, args);
        int level = Convert.ToInt32(args[0]);
        Tab.SetSelected("m_hdr", Host.IsHdrSupported(level));
        if (level >= 3) Tab.SetSelectedIndex("m_shadow", 2);
        else if (level >= 2) Tab.SetSelectedIndex("m_shadow", 1);
        else if (level >= 0) Tab.SetSelectedIndex("m_shadow", 0);
        Tab.SetValue("m_effectStep", Math.Max(level, 1));
        if (level > Host.BenchmarkLevel && level != State.Quality && Host.MessageBoxFree)
            Host.Notice(0x84d);
        return 0;
    }

    /// <summary>@0x14124aff0.</summary>
    public override void FillControls()
    {
        FillResolutionCombo();
        Tab.SetSelected("m_screenModeWindow", State.ScreenMode == 1);
        Tab.SetSelected("m_screenModeFullWindow", State.ScreenMode == 2);
        Tab.SetSelected("m_showFrameRate", State.ShowFrameRate);
        Tab.SetValue("m_effectStep", State.EffectStep);
        Tab.SetValue("m_quality", State.Quality);
        Tab.SetSelected("m_hdr", State.DisplayHdr);
        Tab.SetSelected("m_shimmer", State.DisplayShimmer);
        Tab.SetSelectedIndex("m_multisampling", State.MultisamplingIndex);
        Tab.SetSelected("m_vsync", State.Vsync);
        Tab.SetSelected("m_enchantEffect", State.ShowEnchantEffect);
        int shadow = State.ShadowLevel;
        if (shadow >= 3) Tab.SetSelectedIndex("m_shadow", 2);
        else if (shadow >= 2) Tab.SetSelectedIndex("m_shadow", 1);
        else if (shadow >= 0) Tab.SetSelectedIndex("m_shadow", 0);
        Tab.SetText("m_devicename", Host.AdapterName);
        Tab.SetSelectedIndex("m_optimalHide", State2.OptimalHide);
        Tab.SetSelected("m_hideAlways", State2.HideAlways);
        Tab.SetSelected("m_hideBossBattle", State2.HideBossBattle);
        Tab.SetSelected("m_showParty", State2.ShowParty);
        Tab.SetSelected("m_showGuild", State2.ShowGuild);
        Tab.SetSelected("m_showCustom", State2.ShowCustom);
        Tab.SetText("m_customInput", State2.CustomCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Tab.SetSelected("m_showPhysx", State2.ShowPhysx);
        filled = true;
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x14124bf20.</summary>
    public override void ReadControls()
    {
        int res = Tab.GetResolution(Type);
        if (res != -1)
        {
            State.ResolutionIndex = res;
            GetModeSize(res, ref State.Width, ref State.Height);
        }
        if (Tab.IsSelected("m_screenModeWindow") == true) State.ScreenMode = 1;
        if (Tab.IsSelected("m_screenModeFullWindow") == true) State.ScreenMode = 2;
        if (Tab.IsSelected("m_showFrameRate") is bool fr) State.ShowFrameRate = fr;
        if (Tab.GetValue("m_effectStep") is float es) State.EffectStep = (int)es;
        if (Tab.GetValue("m_quality") is float q) State.Quality = (int)q;
        if (Tab.IsSelected("m_hdr") is bool hdr) State.DisplayHdr = hdr;
        if (Tab.IsSelected("m_shimmer") is bool sh) State.DisplayShimmer = sh;
        if (Tab.GetSelectedIndex("m_shadow") is int sd)
        {
            if (sd == 0) State.ShadowLevel = 0;
            else if (sd == 1) State.ShadowLevel = 2;
            else if (sd == 2) State.ShadowLevel = 3;
        }
        if (Tab.IsSelected("m_vsync") is bool vs) State.Vsync = vs;
        if (Tab.IsSelected("m_enchantEffect") is bool en) State.ShowEnchantEffect = en;
        if (Tab.GetSelectedIndex("m_multisampling") is int ms) State.MultisamplingIndex = ms;
        if (Tab.GetSelectedIndex("m_optimalHide") is int oh) State2.OptimalHide = oh;
        if (Tab.IsSelected("m_hideAlways") is bool ha) State2.HideAlways = ha;
        if (Tab.IsSelected("m_hideBossBattle") is bool hb) State2.HideBossBattle = hb;
        if (Tab.IsSelected("m_showParty") is bool sp) State2.ShowParty = sp;
        if (Tab.IsSelected("m_showGuild") is bool sg) State2.ShowGuild = sg;
        if (Tab.IsSelected("m_showCustom") is bool sc) State2.ShowCustom = sc;
        if (Tab.GetText("m_customInput") is string ci) State2.CustomCount = Wtoi(ci);
        if (Tab.IsSelected("m_showPhysx") is bool ph) State2.ShowPhysx = ph;
        Extras?.ReadControls(Tab);
    }

    /// <summary>FUN_1407181a0, _wtoi: leading blanks, a sign, then digits; 0 when there are none.</summary>
    public static int Wtoi(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || (s[i] >= '\t' && s[i] <= '\r'))) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) neg = s[i++] == '-';
        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9' && v <= int.MaxValue) v = v * 10 + (s[i++] - '0');
        if (v > int.MaxValue) return neg ? int.MinValue : int.MaxValue;
        return (int)(neg ? -v : v);
    }

    /// <summary>CGameOptionGraphicDefault::FUN_14124ce20 @0x14124ce20: carry out what changed against the stored option. A changed screen mode or row
    /// switches through FUN_14125e910 on the stored option and takes its size back. Multisampling and vsync call their
    /// setters FUN_14125e4b0 / FUN_14125e5b0 (gameoption.cpp:1329-1338). Intentional deviation from retail: in the client
    /// those setters have empty bodies (gameoptionstruct.cpp:2112,2136) so it raises restart notice 0x84e (:1344) and does
    /// not apply shadowLevel until the next field; our engine applies antialiasing, vsync and shadowLevel live, so none of
    /// them raise 0x84e.
    /// Returns true when the window was switched (ours: the display keep question asks about it).</summary>
    public bool ApplyChangedSettings()
    {
        var g = Global;
        bool switched = false;
        if (State.ScreenMode != g.ScreenMode || State.ResolutionIndex != g.ResolutionIndex)
        {
            var req = Host.Modes.Switch(g, State.ScreenMode, State.ResolutionIndex, out _);
            if (req != null) { Host.ApplyWindow(req.Value); switched = true; }
            State.Width = g.Width;
            State.Height = g.Height;
        }
        if (State.Quality != g.Quality) Host.SetQuality(State, State.Quality);
        if (State.DisplayHdr != g.DisplayHdr) Host.SetHdr(State, State.DisplayHdr);
        if (State.DisplayShimmer != g.DisplayShimmer) Host.SetShimmer(State, State.DisplayShimmer);
        if (State.EffectStep != g.EffectStep) Host.SetEffectStep(State.EffectStep);
        if (State.ShadowLevel != g.ShadowLevel) Host.SetShadowLevel(State, State.ShadowLevel);
        if (State.MultisamplingIndex != g.MultisamplingIndex)
            Host.SetMultisampling(State, GraphicOptionTable.GetMultisampleValue(State.MultisamplingIndex));
        if (State.Vsync != g.Vsync)
            Host.SetVsync(State, State.Vsync);
        Host.ShowFrameRate(State.ShowFrameRate);
        return switched;
    }

    /// <summary>@0x14124d6a0: apply, then the page state becomes the stored option (FUN_14125dff0 / FUN_14125ef60).
    /// FUN_14125ef90(&amp;m_state2) runs on the page copy after it is stored.
    /// Ours: a switched window or a changed monitor asks <see cref="KeepDisplayQuestion"/> after the save
    /// (<see cref="AfterSave"/>).</summary>
    public override void Save()
    {
        base.Save();
        var before = new DisplayState(Global.ScreenMode, Global.ResolutionIndex, Global.Width, Global.Height, Extras?.StoredChoice(MonitorKey));
        bool oldEnchant = Global.ShowEnchantEffect;
        bool switched = ApplyChangedSettings();
        Host.Options.GraphicOption = State.Clone();
        Host.Options.OptimizerOption = State2.Clone();
        if (State.ShowEnchantEffect != oldEnchant)
            Host.EnchantEffectChanged(State.ShowEnchantEffect);
        Extras?.Save();
        // a question left unanswered far past its countdown was dropped (a message box queue cleared while it waited): it
        // no longer holds the revert, so this change asks again
        if (revertTo != null && Host.NowMs - keepAskedMs > KeepStaleMs) revertTo = null;
        if ((switched || before.Monitor != Extras?.StoredChoice(MonitorKey)) && revertTo == null)
        {
            revertTo = before;
            askKeep = true;
        }
    }

    // ---- ours: display change safety (the client keeps a new mode at once, with no way back if the screen goes dark) ----

    /// <summary>The tag of the display keep question.</summary>
    public const string KeepDisplayTag = "keepDisplay";
    /// <summary>How long the display keep question waits before it reverts.</summary>
    public const int KeepDisplaySeconds = 15;
    /// <summary>The display keep question: yes keeps the new mode; no, Esc or the countdown running out reverts.</summary>
    public const string KeepDisplayQuestion = "Keep these display settings?";
    /// <summary>The Graphics tab's monitor row (port-added, <see cref="ExperimentalOptionPage"/>).</summary>
    public const string MonitorKey = "monitor";

    /// <summary>The stored display a keep question reverts to: screen mode, resolution row and size, and the monitor
    /// (null when the monitor row was never filled).</summary>
    public readonly record struct DisplayState(int ScreenMode, int ResolutionIndex, int Width, int Height, int? Monitor);

    DisplayState? revertTo;
    bool askKeep;
    long keepAskedMs;
    /// <summary>How long after it was asked a keep question still holds its revert: its countdown and a margin for a box
    /// shown late.</summary>
    const long KeepStaleMs = (KeepDisplaySeconds + 15) * 1000L;

    /// <summary>The display a pending keep question reverts to; null when none is pending.</summary>
    public DisplayState? PendingRevert => revertTo;

    /// <summary>The stored options are replaced from outside (a settings import): the display the pending question would go
    /// back to is not theirs, so its answer changes nothing.</summary>
    public void ForgetRevert()
    {
        revertTo = null;
        askKeep = false;
    }

    /// <summary>After SaveGameSettings: a switched display asks whether to keep it, with a countdown.</summary>
    public override void AfterSave()
    {
        if (!askKeep) return;
        askKeep = false;
        keepAskedMs = Host.NowMs;
        Host.PageTimedBox(OptionText.Text(KeepDisplayQuestion), KeepDisplayTag, KeepDisplaySeconds, this);
    }

    /// <summary>The display keep question's answer: 0 keeps; anything else (no, Esc, the countdown) reverts.</summary>
    public override void OnMessage(string tag, int answer)
    {
        if (tag != KeepDisplayTag) { base.OnMessage(tag, answer); return; }
        Host.NextMessageBox();
        if (answer == 0) revertTo = null;
        else RevertDisplay();
    }

    /// <summary>Puts the display back as it was stored before the change: the monitor, then the window, stored and saved.
    /// An open page keeps its other pending edits and shows the old mode.</summary>
    void RevertDisplay()
    {
        if (revertTo is not { } prev) return;
        revertTo = null;
        if (Active) ReadControls();
        if (prev.Monitor is int monitor) Extras?.RestoreChoice(MonitorKey, monitor);
        State.ScreenMode = prev.ScreenMode;
        State.ResolutionIndex = prev.ResolutionIndex;
        State.Width = prev.Width;
        State.Height = prev.Height;
        GameOptionReapply.RevertWindow(Host, prev);
        if (Active) FillControls();
    }

    /// <summary>@0x14124d7a0: the defaults (FUN_14125d8c0, then LoadGameOptionGraphic of the default document in its
    /// default form; FUN_14125ec50, then LoadGameOptionOptimizer of the default document), then refill.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        var doc = Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument();
        var (w, h) = Host.ScreenSize;
        State = new GameOption.Graphic();
        State.LoadDefault(doc, Host.BenchmarkLevel, Host.IsHdrSupported, Host.IsShimmerSupported, Host.Modes, w, h);
        State2 = new GameOption.Optimizer();
        State2.Load(doc);
        FillControls();
    }

    protected override object CaptureClient() => (State, State2);
    protected override void RestoreClient(object saved) => (State, State2) = ((GameOption.Graphic, GameOption.Optimizer))saved;

    /// <summary>@0x14124d890: either block differs from the stored option, or tab extras differ.</summary>
    public override int HasChanges() => GameOption.SameFields(State, Global) && GameOption.SameFields(State2, Global2) && (Extras?.HasChanges() ?? 0) == 0 ? 0 : 1;

    /// <summary>@0x14124d080.</summary>
    public void FillResolutionCombo()
    {
        var rows = ResolutionRows(Host.Modes, Host.FormatStringId);
        if (rows.Count == 0) return;
        int selected = 0;
        for (int j = 0; j < rows.Count; j++)
            if (rows[j].Width == State.Width && rows[j].Height == State.Height)
                selected = j;
        Tab.SetResolutionRows("m_resolution", rows, selected);
    }

    /// <summary>The rows of FillResolutionCombo: the usable modes (FUN_14125e7e0) by mode index, sorted by width then height
    /// (Unk_GoResModeLess @0x14124fdc0, a stable order is not promised by std::sort but equal sizes cannot occur in the
    /// unique mode list), labelled with 0x310 s_option_resolution_wide when the ratio is at least 1.59, else 0x30f
    /// s_option_resolution, both formatted with (width, height, ratio a, ratio b).</summary>
    public static List<ResolutionRow> ResolutionRows(ScreenModes modes, Func<int, object[], string> format)
    {
        var rows = new List<ResolutionRow>();
        for (int i = 0; i < modes.Modes.Count; i++)
            if (ScreenModes.Usable(modes.Modes[i]))
                rows.Add(new ResolutionRow(i, modes.Modes[i].Width, modes.Modes[i].Height, null));
        rows.Sort((a, b) => a.Width != b.Width ? a.Width.CompareTo(b.Width) : a.Height.CompareTo(b.Height));
        for (int j = 0; j < rows.Count; j++)
        {
            var (a, b) = GetAspectRatio(rows[j].Width, rows[j].Height);
            int id = (float)a / b >= 1.59f ? 0x310 : 0x30f;
            rows[j] = rows[j] with { Label = format(id, new object[] { rows[j].Width, rows[j].Height, a, b }) };
        }
        return rows;
    }

    /// <summary>@0x14124d5f0: the size of an adapter mode; unchanged when there is no such mode.</summary>
    void GetModeSize(int index, ref int width, ref int height)
    {
        var m = Host.Modes;
        if (index < 0 || index >= m.Modes.Count) return;
        width = m.Modes[index].Width;
        height = m.Modes[index].Height;
    }

    /// <summary>Gcd @0x14124d900.</summary>
    public static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            int r = a % b;
            a = b;
            b = r;
        }
        return Math.Abs(a);
    }

    /// <summary>RoundHalfUp @0x14124d950: the integer part, plus one when the fraction is at least 0.5.</summary>
    public static float RoundHalfUp(float f)
    {
        float i = (int)f;
        return 0.5f <= f - i ? MathF.Ceiling(i + 1f) : i;
    }

    /// <summary>GetAspectRatio @0x14124d9d0 (gameoption.cpp:1499-1556): the reduced ratio; ratios in [1.6, 1.67) are
    /// scaled to a 16-wide form, other large ones are rounded to a tenth (under 1.57) or to x:9.</summary>
    public static (int A, int B) GetAspectRatio(int width, int height)
    {
        int g = Gcd(width, height);
        int a = width, b = height;
        if (1 < g)
        {
            a /= g;
            b /= g;
        }
        bool scale = 0x10 < a;
        if (!scale)
        {
            float r = (float)a / b;
            if (r < 1.6f || 1.67f <= r)
                scale = 5 < a;
            else
            {
                int mul = (int)(16.0f / a);
                a *= mul;
                b *= mul;
                if (a < 0x10 && (g = Gcd(a, b)) > 1)
                {
                    a /= g;
                    b /= g;
                }
            }
        }
        if (scale)
        {
            float r = (float)a / b;
            float scaled = r < 1.6f ? RoundHalfUp(r * 10.0f) : r * 10.0f;
            if (r < 1.57f)
            {
                int n = (int)scaled;
                float mul = (float)n / a;
                a = n;
                b = (int)RoundHalfUp(b * mul);
                float r2 = (float)a / b;
                if ((r2 < 1.6f || 1.67f <= r2) && (g = Gcd(a, b)) > 1)
                {
                    a /= g;
                    b /= g;
                }
            }
            else
            {
                float mul = 9.0f / b;
                a = (int)RoundHalfUp(a * mul);
                b = 9;
            }
        }
        return (a, b);
    }
}

/// <summary>CGameOptionSoundDefault (gameoptionstruct.cpp:440-680).</summary>
public sealed class SoundOptionPage : OptionPage
{
    public GameOption.Sound State = new();
    public SoundFlag Flag = new();

    public SoundOptionPage(int id, int type) : base(id, type) { }

    /// <summary>@0x141256dd0.</summary>
    public override void Open(int n)
    {
        if (n == 0)
        {
            State = Host.Options.SoundOption.Clone();
            Flag = Host.SoundFlag.Clone();
        }
        base.Open(n);
    }

    static readonly (string Name, Func<GameOption.Sound, int> Get, Action<GameOption.Sound, int> Set)[] Steps =
    {
        ("m_mainSoundStep", s => s.MainSoundStep, (s, v) => s.MainSoundStep = v),
        ("m_effectSoundStep", s => s.EffectSoundStep, (s, v) => s.EffectSoundStep = v),
        ("m_enviromentSoundStep", s => s.EnviromentSoundStep, (s, v) => s.EnviromentSoundStep = v),
        ("m_uiSoundStep", s => s.UiSoundStep, (s, v) => s.UiSoundStep = v),
        ("m_npcSoundStep", s => s.NpcSoundStep, (s, v) => s.NpcSoundStep = v),
        ("m_bossSoundStep", s => s.BossSoundStep, (s, v) => s.BossSoundStep = v),
        ("m_bgmSoundStep", s => s.BgmSoundStep, (s, v) => s.BgmSoundStep = v),
        ("m_systemSoundStep", s => s.SystemSoundStep, (s, v) => s.SystemSoundStep = v),
        ("m_movieSoundStep", s => s.MovieSoundStep, (s, v) => s.MovieSoundStep = v),
    };

    /// <summary>@0x141256e90. The instrument row shows only with feature 10.</summary>
    public override void FillControls()
    {
        Tab.SetSelected("m_bMuteAll", State.MuteAll);
        Tab.SetSelected("m_bPlayAll", State.PlayAll);
        Tab.SetSelected("m_disableJobSound", Flag.DisableJobSound);
        foreach (var s in Steps) Tab.SetValue(s.Name, s.Get(State));
        if (Host.IsFeatureEnabled(10))
        {
            if (Tab.SetClipShown("m_playInstrumentStep", true))
            {
                Tab.SetValue("m_playInstrumentStep.m_slider", State.InstrumentSoundStep);
                Tab.SetSelected("m_playInstrumentStep.m_isOffBgm", State.OffBgmWhilePlayInstrument);
            }
        }
        else Tab.SetClipShown("m_playInstrumentStep", false);
        Tab.SetValue("m_charSoundStep", State.CharSoundStep);
        if (Active) Extras?.FillControls(Tab);
    }

    /// <summary>@0x141257a90.</summary>
    public override void ReadControls()
    {
        if (Tab.IsSelected("m_bMuteAll") is bool m) State.MuteAll = m;
        if (Tab.IsSelected("m_bPlayAll") is bool p) State.PlayAll = p;
        if (Tab.IsSelected("m_disableJobSound") is bool j) Flag.DisableJobSound = j;
        foreach (var s in Steps)
            if (Tab.GetValue(s.Name) is float v) s.Set(State, (int)v);
        if (Host.IsFeatureEnabled(10))
        {
            if (Tab.GetValue("m_playInstrumentStep.m_slider") is float iv) State.InstrumentSoundStep = (int)iv;
            if (Tab.IsSelected("m_playInstrumentStep.m_isOffBgm") is bool off) State.OffBgmWhilePlayInstrument = off;
        }
        if (Tab.GetValue("m_charSoundStep") is float c) State.CharSoundStep = (int)c;
        Extras?.ReadControls(Tab);
    }

    /// <summary>@0x1412585a0: the page's volumes are set (FUN_14125fe20 on the page state), then stored, the instruments
    /// follow, and the character settings are written.</summary>
    public override void Save()
    {
        base.Save();
        Host.ApplySoundVolumes(SoundVolumes.From(State, Host.InstrumentPlaying, Host.AppActive));
        Host.Options.SoundOption = State.Clone();
        Host.SoundFlag.DisableJobSound = Flag.DisableJobSound;
        Host.UpdateInstrumentVolume();
        Host.SaveCharacterSettings();
        Extras?.Save();
    }

    /// <summary>@0x141258650: the defaults (FUN_14125f740 + LoadGameOptionSound of the default document, FUN_1412603b0 +
    /// FUN_1412603d0), then refill.</summary>
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        var doc = Host.DefaultGameDocument ?? new System.Xml.Linq.XDocument();
        State = new GameOption.Sound();
        State.Load(doc);
        Flag = new SoundFlag();
        Flag.Load(doc);
        FillControls();
    }

    protected override object CaptureClient() => (State, Flag);
    protected override void RestoreClient(object saved) => (State, Flag) = ((GameOption.Sound, SoundFlag))saved;

    /// <summary>@0x141258730: as the client has it, the native page counts as changed only when both the state and the flag
    /// differ; tab extras count on their own.</summary>
    public override int HasChanges()
    {
        if ((Extras?.HasChanges() ?? 0) != 0) return 1;
        if (GameOption.SameFields(State, Host.Options.SoundOption)) return 0;
        if (Flag.DisableJobSound == Host.SoundFlag.DisableJobSound) return 0;
        return 1;
    }
}
