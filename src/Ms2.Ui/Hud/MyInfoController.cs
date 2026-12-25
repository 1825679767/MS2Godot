using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The owner of the character window's equip slots (EquipSlot: FUN_14120d560 casts a drag slot to it).</summary>
public interface IEquipSlotOwner : IDragSlotOwner
{
    /// <summary>The name is one of the equip slots.</summary>
    bool IsEquipSlot(string name);
    /// <summary>The slot's item (vfunc_25), that item's equip slot (CItem m_68) and the bag's kind (m_nKind); null for an
    /// empty slot or another name.</summary>
    (Item Item, int Slot, int Kind)? WornSlot(string name);
    /// <summary>Unk_Inventory::RequestUnequipItem with its checks.</summary>
    void RequestUnequip(Item item);
}

/// <summary>
/// UIMyInfoDialog (client/ms2/uimyinfodialog.cpp; UI id 0x2711, the game menu's "characterinfo" entry and key action 400002)
/// over UIPCInfoDialog (uipcinfodialog.cpp), the C++ side of the character window movie uimyinfodialog
/// (GetTypeName "MyInfoDialog", @0x14132c030). It shows a <see cref="PcInfo"/> (the dialog's m_spInfo, which vfunc_65 builds
/// at open from MyPC::vfunc_125): the tabs, the profile (job, level, name, title list, address, architect score, guild,
/// prestige level, wedding mark, motto, profile image), the stat rows and the attribute points.
/// <para>The motto change opens its input box here and sends MyInfo (<see cref="ChangeTodayMemo"/>, <see cref="OnMessageBox"/>);
/// the attribute points go through <see cref="Send"/>. The title change, profile upload and screenshot are raised as
/// <see cref="Button"/>; the dialogs the buttons open as <see cref="ToggleDialog"/> / <see cref="OpenDialog"/>.</para>
/// <para>The parts whose data or code is not ported take it from a source that may be null; a null source leaves the
/// member unset (or the row's value and detail empty): the Lua scores and crit rate, the equipment abilities, the item
/// level, the achievement tally and the profile image path. A null <see cref="Shield"/> reads 0 (no local player).</para>
/// </summary>
/// <summary>A gem slot (GemSlot) as the source of a drop on a bag slot.</summary>
public interface IGemSlotOwner
{
    /// <summary>InvenSlot::vfunc_18's gem slot branch for a drop of <paramref name="source"/> on a bag slot holding
    /// <paramref name="mine"/> (null for an empty one); false when the name is not a gem slot.</summary>
    bool GemSlotDroppedOnBag(string source, Item mine);
}

public sealed class MyInfoController : UiController, IEquipSlotOwner, IGemSlotOwner, IMessageBoxListener
{

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs (vfunc_48: 0x2711 for UIMyInfoDialog, 0x4ec8 for UIPCInfoDialog).</summary>

    public override int ListedType => PcInfoDialog ? 0x4ec8 : 0x2711;

    public override string Movie => "uimyinfodialog";
    /// <summary>UIMyInfoDialog: its base UIPCInfoDialog ctor SetTweenEnabled(1) (uipcinfodialog.cpp:237). As the other half of the
    /// phone's bag it draws nothing of its own that could move, so it opens and closes at once.</summary>
    protected override bool TweenEnabled => !CoversStage;
    protected override string EntityMethod => "setTodayMemo";
    public override string TypeName => "MyInfoDialog";
    /// <summary>m_5c: UIPCInfoDialog's ctor sets it (FUN_1422dc3b0(1), uipcinfodialog.cpp:238) and UIMyInfoDialog inherits UIPCInfoDialog (uimyinfodialog.h:32).</summary>
    public override bool KeysWhileTextFocused => true;

    /// <summary>UIMyInfoDialog's m_strGemBag / m_strEquipBag (its constructor, uimyinfodialog.cpp:203).</summary>
    public const string GemBag = "MyPcInfoDialog.Gem", EquipBag = "MyPcInfoDialog.Equip";
    /// <summary>UIPCInfoDialog's own m_strGemBag / m_strEquipBag (its constructor, uipcinfodialog.cpp:235), the bags of the
    /// other player's window.</summary>
    public const string PcGemBag = "PcInfoDialog.Gem", PcEquipBag = "PcInfoDialog.Equip";

    /// <summary>
    /// The controller is UIPCInfoDialog itself (UI id 0x4ec8, the popup menu's View Character, <see cref="PcInfoRequests"/>),
    /// not UIMyInfoDialog: the same movie and type name over a record set before the open (the base vfunc_65 builds none),
    /// with the base's bags, trophy (vfunc_104: setTrophy of the record's m_3d4) and callbacks. UIMyInfoDialog's parts are
    /// left out: the symbol (SetSymbol), m_closet, the change and stat timer (vfunc_15), the codi tab check (vfunc_90) and
    /// the callbacks only it handles.
    /// </summary>
    public bool PcInfoDialog { get; init; }

    /// <summary>The window that shows the character in place of the movie (<see cref="BagUiMode.Native"/>); null = the movie.</summary>
    public ICharacterWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };
    /// <summary>With the phone bag this is the bag's other half.</summary>
    protected override bool ListedLast => CoversStage;

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    /// <summary>s_nUseOpenAnim (uimyinfodialog.cpp:151, @0x143af4550, set by SetUseOpenAnim @0x141a5d0a0): EquipWeaponTutorial's isUse while that
    /// guide action runs (guideaction.cpp:1078-1090), 0 otherwise. UIPCInfoDialog (<see cref="PcInfoDialog"/>) does not read it.</summary>
    public Func<int> UseOpenAnim = static () => 0;

    /// <summary>
    /// UIMyInfoDialog::vfunc_43 (@0x141a58be0, uimyinfodialog.cpp:280-293): while the flag is set the window goes left of centre,
    /// ASDisplayObject::vfunc_2(3, 200, 0) (the alignment call, as the bag's AlignTo(4, -200, 0)), and loses its drag,
    /// FUN_141923710(0) = ASWindow::SetCanDrag(0). Otherwise UIDialog's (<see cref="UiController.Layout"/>). The client never
    /// turns the drag back on, but OnEndClose unloads the movie (uidialog.cpp:894-900), so it is back at the next open; ours builds
    /// a new movie per open.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (PcInfoDialog || UseOpenAnim() == 0) { base.Layout(stageW, stageH); return; }
        AlignTo(3, 200, 0);
        if (Native != null) Native.SetCanDrag(false);
        else Host.Invoke("setCanDrag", false);
    }
    /// <summary>The <see cref="PcInfoDialog"/>'s request state; its record is cleared at the close.</summary>
    public PcInfoRequests Requests;
    /// <summary>The dialog's m_strGemBag / m_strEquipBag: <see cref="GemBag"/> / <see cref="EquipBag"/>, or
    /// <see cref="PcGemBag"/> / <see cref="PcEquipBag"/> for <see cref="PcInfoDialog"/>.</summary>
    public string GemBagName => PcInfoDialog ? PcGemBag : GemBag;
    public string EquipBagName => PcInfoDialog ? PcEquipBag : EquipBag;

    /// <summary>MyPC::vfunc_125 at open (vfunc_65) and in RebuildPCInfo; null = no local player (the dialog does not open).</summary>
    public Func<PcInfo> Record;
    /// <summary>MyPC::GetStatPointManager (vfunc_87 reads it for the local record).</summary>
    public StatPointBook StatPoints;
    /// <summary>GetOffenseScore (@0x141334890, uipcinfodialog.cpp:1431-1494). With feature 0xdf (StatScore_01) the port's
    /// <see cref="CombatScore"/> is used. Without it the client asks CLua::CalcPcDamage (luautil.cpp:1506-1524, the call through
    /// FUN_1406747a0 :528-543) for the Lua calc_pc_damage (s = p0 + p1 / 1.07 + p2 / 0.95; max(s * max(1 - p4, 0) + s * p4 * p3,
    /// 1)); that branch is not ported because feature 0xdf is on in the KMS and GMS2 feature.xml, so neither data set reaches
    /// it.</summary>
    public Func<PcInfo, long> OffenseScore;
    /// <summary>CLua::FUN_140674a70(value, 0, critical): the critical damage rate GetBasicStat(0x12) shows, by default
    /// <see cref="CombatScore.CriticalDamageRate"/>.</summary>
    public Func<long, float, long, float> CritRate = CombatScore.CriticalDamageRate;
    /// <summary>The record's m_3cc / m_3d0 (vfunc_126: the worn items' levels) where the port's own sum does not know them
    /// (Lua); null leaves the port's sum.</summary>
    public Func<PcInfo, (uint Total, uint Additional)?> ItemLevel;
    /// <summary>AdditionalCliList::GetTotalShieldValue of the local player, for its own record only; null reads 0.</summary>
    public Func<long> Shield;
    /// <summary>UIMyInfoDialog::vfunc_104 (@0x141a5ae90): CAchieveManager::GetTally()->Sum().</summary>
    public Func<uint> AchieveTally;
    /// <summary>The local PC's name tag symbol (PCBase::FUN_141661e00 = m_n10f8: the own FieldAddUser's, PC::FUN_141661d40).
    /// CSceneStateGame::OnNametag (scenestategame.cpp:7314-7331) changes it later and marks the dialog changed (MyCharacter.Apply).</summary>
    public Func<ushort> SymbolId = () => 0;
    /// <summary>The local player's GM grade (GetGmGrade), for the symbol's gm condition.</summary>
    public Func<int> GmGrade = () => 0;
    /// <summary>The local player's full symbol state (CheckCondition always reads the local PC); null falls back to the record's
    /// level, adventure level, titles, <see cref="GmGrade"/> and <see cref="AchieveTally"/>.</summary>
    public Func<NametagSymbols.Player> SymbolPlayer;
    /// <summary>GetProfileImagePath (@0x141336c90): FUN_14016a730(FUN_141028be0(character id, picture, 1, "")).</summary>
    public Func<PcInfo, string> ProfileImagePath;

    /// <summary>CUIService::ToggleDialog of a button: onSymbolClick 0x4ed5, onWedding 0x4f8c.</summary>
    public event Action<int> ToggleDialog;
    /// <summary>CUIService::OpenDialog: OnConfig 0x4e75 (after DAT_1439f9284 = the gem item's slot).</summary>
    public event Action<int> OpenDialog;
    /// <summary>A button whose client path sends a request or opens a part not here, by its callback name.</summary>
    public event Action<string> Button;
    /// <summary>FUN_141275260(id, 1, 1) (unit_141274d10_uihelpers.cpp:267): ShowSystemNotice of a common string, by its key.</summary>
    public event Action<string> SystemNotice;
    /// <summary>The local player's inventory (g_143ab2a90): its bag-room check and the unequip request.</summary>
    public Ms2.Net.Packets.InventoryView Inventory;
    /// <summary>CInputKeyHandler::IsActionKeyDown(action, 0, 0): 0x49406, MS2DragSlot::vfunc_19's preview key.</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>The local PC's battle stance (PCBase::vfunc_65), for <see cref="CanChangeStatPoints"/>.</summary>
    public Func<bool> InBattle = () => false;
    /// <summary>WorldService::GetFieldData is set (the current field's data is known).</summary>
    public Func<bool> FieldKnown = () => false;
    /// <summary>CFieldDataCli::HasLimitContent(0x10) of the current field (uimyinfodialog.cpp:896).</summary>
    public Func<bool> FieldLimitsStatPoints = () => false;
    /// <summary>The own field is a Mushking Royale field of the global client: the stat points cannot be spent there and a veil
    /// covers their panel (uimyinfodialog.cpp:333-342).</summary>
    public Func<bool> OnSurvivalField = () => false;
    /// <summary>FUN_140710590 of the stat point requests; false when the packet went nowhere. Null: nothing is sent.</summary>
    public Func<Ms2.Net.Wire.IOutPacket, bool> Send;

    PcInfo info;           // m_spInfo
    int tab;               // m_nTab
    bool dirty;            // m_208 (profile at the next vfunc_15)
    bool bagDirty;         // m_20c (and the bag with it)
    long statsDueMs = -1;  // m_218 (the stat lists 100 ms later)
    bool avatarBuffsDirty; // m_210 (the avatar's effects cloned again when m_218 runs out)
    int pendingPoints;     // m_250: the points a held plus button added, not sent yet
    bool heldPointsSent;   // m_254: the held points went out; the stat point rows wait for the status change

    public PcInfo Info => info;
    public int Tab => tab;

    bool Feature(int id) => Model.IsFeatureEnabled(id);
    string Localize(string key) => Host.Player.Translate?.Invoke(key) ?? key;
    string Common(string key) => Model.Tables.Common(key) ?? "";
    object Child(string name) => Host.Child(name);

    /// <summary>
    /// vfunc_65 (@0x141a58310) then OnLoadComplete: the record from MyPC::vfunc_125, UIPCInfoDialog::OnLoadComplete
    /// (@0x14132dc20), then UIMyInfoDialog's (@0x141a58ca0): m_closet shown with feature 0xe3; then vfunc_46.
    /// </summary>
    public override void OnLoadComplete()
    {
        info = Record?.Invoke();
        base.OnLoadComplete();
        bool codi = Feature(0x8e);
        if (info != null && !info.IsLocal) codi = info.CodiActive;
        if (Host.Entity != null)
        {
            var tabs = new List<CharacterTab>
            {
                new("$s_myInfo_game", "$s_tooltip_myinfo_tab_equip", 0, false),
                new("$s_myInfo_skin", "$s_tooltip_myinfo_tab_skin", 1, false),
            };
            if (codi) tabs.Add(new("$s_myInfo_codi", "$s_tooltip_myinfo_tab_codi", 3, false));
            tabs.Add(new("$s_myInfo_badge", "$s_tooltip_myinfo_tab_badge", 2, true));
            if (Native != null) Native.SetTabs(tabs);
            else Host.Invoke("initData", Host.Obj(("dpTab", DataProvider(tabs.ConvertAll(TabRow)))));
        }
        Profile();
        Memo();
        Stats();
        Bag(tab);
        SetProfileImage(ProfilePath());
        if (Native != null) NativeParts();
        // m_myNews's click handler is OnClickMyNews (raised by the movie's click through OnCallback)
        if (Child("m_screenshot") is { } shot)
        {
            bool on = info != null && info.IsLocal && Feature(0xf7);
            Host.Set(shot, "enabled", on);
            Host.SetVisible(shot, on);
        }
        if (!PcInfoDialog) BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0), uimyinfodialog.cpp:312 (UIPCInfoDialog has none)
        if (!PcInfoDialog && Child("m_closet") is { } closet)
        {
            Host.SetVisible(closet, Feature(0xe3));
            // the movie sends no callback for m_closet: the client adds the click itself, which opens UIClosetDialog (0x4f76)
            Func<object[], object> open = _ => { Host.RT.Guard("closet button", () => ToggleDialog?.Invoke(0x4f76)); return null; };
            Host.Invoke(closet, "addEventListener", "buttonClick", open, false, 0, false);
        }
        if (veilShown = Veiled) ShowVeil();
        HideFeatureButtons();
        LoadRenderTarget();
    }

    bool Veiled => !PcInfoDialog && OnSurvivalField();
    bool veilShown;

    /// <summary>The veil over the movie's stat point panel, or the native window's stat point buttons, as <see cref="veilShown"/>
    /// says.</summary>
    /// <remarks>Ours: a window left open over a field change follows the field. The client sets the veil once, as it opens.</remarks>
    void ShowVeil()
    {
        if (Native != null) { if (info != null) StatPointRows(); }
        else if (Child("m_veilPanelOfEditStatPoint") is { } veil) Host.SetVisible(veil, veilShown);
    }

    /// <summary>The native window's buttons as <see cref="OnLoadComplete"/> and <see cref="HideFeatureButtons"/> leave the movie's.</summary>
    void NativeParts()
    {
        Native.SetPart(CharacterPart.Screenshot, info != null && info.IsLocal && Feature(0xf7));
        Native.SetPart(CharacterPart.WebGuide, !PcInfoDialog && HasWebGuide());
        Native.SetPart(CharacterPart.Closet, !PcInfoDialog && Feature(0xe3));
        Native.SetPart(CharacterPart.News, Feature(0x3b));
    }

    /// <summary>A click on the closet button (UIClosetDialog 0x4f76).</summary>
    public void OpenCloset() { if (!PcInfoDialog) ToggleDialog?.Invoke(0x4f76); }
    /// <summary>A click on the guide button.</summary>
    public void OpenGuide() { if (!PcInfoDialog) OpenWebGuide(); }

    /// <summary>
    /// The avatar the window shows (m_spAvatar: vfunc_65 makes a UIAvatarPC of the local player, its vfunc_1 sets the y
    /// turn limit), facing the camera (0, 0, <see cref="AvatarControl.PlayerStartZ"/>). Null while closed or without a record.
    /// </summary>
    public AvatarControl Avatar { get; private set; }
    /// <summary>UIAvatarPC::vfunc_1's CLimitCharRotate; null: no limit.</summary>
    public AvatarRotateLimit RotateLimit;

    /// <summary>
    /// LoadRenderTarget (@0x141a5d5d0) from vfunc_17 (@0x141a5d410): the movie's loadRenderTarget loads
    /// "img://&lt;id&gt;:avatar/&lt;w&gt;/&lt;h&gt;" (the render view vfunc_25 @0x141a5d0c0 sets up) into m_renderTarget and
    /// takes the avatar's mouse calls once loaded. vfunc_o178_1 (@0x141a5d450) also passes showActionList to initData
    /// (<see cref="InitAvatarData"/>), but the window has no pose list: the movie's MyInfoDialog.initData reads dpTab alone, and
    /// unlike the item preview's and the gacha shop's initAvatarData it never shows an m_actionList (AvatarController.buildActionList),
    /// so no OnAvatarClickPose or OnAvatarSkinColor comes from it.
    /// </summary>
    void LoadRenderTarget()
    {
        if (Host.Entity == null || info == null) return;
        Avatar = new AvatarControl(RotateLimit ?? new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        if (Native != null) { Native.ShowAvatar(true); return; }
        Host.Invoke("loadRenderTarget");
        InitAvatarData();
    }

    /// <summary>
    /// UIMyInfoDialog::vfunc_o178_1 (@0x141a5d450, uimyinfodialog.cpp:1239-1256) and UIPCInfoDialog's (@0x1413373f0,
    /// uipcinfodialog.cpp:1850-1867), the avatar's "loaded" event: loadRenderTarget again, then initData with
    /// showActionList = true for a PC avatar. UIAvatarPC constructed from a PC* (uimyinfodialog.cpp:234 -> CreateAvatarFromPC,
    /// avatarpc.cpp:361-380) or PCRecord (uipcinfodialog.cpp:275,332 -> CreateAvatarFromPCRecord, avatarpc.cpp:469-490) has
    /// m_nType == 0, so the pAv->GetType() == 1 branch (FUN_1418bee30 skinColors/skinColorSelectedIndex) never runs here.
    /// </summary>
    void InitAvatarData()
    {
        if (Host.Entity == null || Avatar == null) return;
        Host.Invoke("loadRenderTarget");
        Host.Invoke("initData", Host.Obj(("showActionList", true)));
    }

    object TabRow(CharacterTab t) =>
        Host.Obj(("tabIndex", t.Tab), ("label", t.Label), ("equipFrame", t.Badges ? "gem" : "equip"),
            ("tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", t.Tooltip), ("align", "topLeft"))));

    /// <summary>UIPCInfoDialog::vfunc_46 (@0x14132da70): m_myNews hidden without feature 0x3b, m_wedding without 0x104.</summary>
    void HideFeatureButtons()
    {
        if (!Feature(0x3b) && Child("m_myNews") is { } news) Host.SetVisible(news, false);
        if (!Feature(0x104) && Child("m_wedding") is { } wedding) Host.SetVisible(wedding, false);
    }

    /// <summary>UIMyInfoDialog::vfunc_67 (@0x141a58630) and UIPCInfoDialog's (@0x14132d530): the bags dropped, the record
    /// and tab cleared, UIDialog's close.</summary>
    public override void Close()
    {
        if (Avatar != null && Native != null) Native.ShowAvatar(false);
        else if (Avatar != null && Host.Entity != null) Host.Invoke("unloadRenderTarget");   // vfunc_16 (@0x141a5d3e0)
        Avatar = null;
        info = null;
        if (Requests != null) Requests.Info = null;           // UIPCInfoDialog::vfunc_67: m_spInfo = 0
        tab = 0;
        dirty = false; bagDirty = false; statsDueMs = -1; codiWaitMs = 0;
        avatarBuffsDirty = false;   // (uimyinfodialog.cpp:261)
        pendingPoints = 0; heldPointsSent = false;   // m_250, m_254 (uimyinfodialog.cpp:266-267)
        holdRefused = false;
        base.Close();
    }

    /// <summary>FUN_141a5a560 (@0x141a5a560): the record changed; the profile is rebuilt at the next vfunc_15 and the stat
    /// lists 100 ms after (m_218.Start(100)).</summary>
    public void MarkChanged(long nowMs)
    {
        if (IsClosed || PcInfoDialog) return;
        dirty = true;
        statsDueMs = nowMs + 100;
    }

    /// <summary>MarkDirty (@0x141a5a5c0), and the item event dispatcher's put-on / put-off (vfunc_21 @0x141a59bd0,
    /// vfunc_22 @0x141a59cf0): <see cref="MarkChanged"/> and m_20c, so the next vfunc_15 builds the equip / gem bag again.</summary>
    public void MarkDirty(long nowMs)
    {
        if (IsClosed) return;
        MarkChanged(nowMs);
        bagDirty = true;
    }

    /// <summary>vfunc_15 (@0x141a593e0): RebuildPCInfo(1, 0, m_20c) when marked, RebuildPCInfo(0, 1, 0) when the timer ran
    /// out.</summary>
    public void Process(long nowMs)
    {
        if (IsClosed || Host.Entity == null || PcInfoDialog) return;
        if (veilShown != Veiled) { veilShown = !veilShown; ShowVeil(); }
        if (dirty) { Rebuild(true, false, bagDirty); dirty = false; bagDirty = false; }
        if (statsDueMs >= 0 && nowMs >= statsDueMs)
        {
            Rebuild(false, true);
            if (avatarBuffsDirty)
            {
                if (Avatar != null) AvatarBuffsDirty?.Invoke();   // m_spAvatar's AvatarPC::FUN_1409f64a0 (uimyinfodialog.cpp:353-361)
                avatarBuffsDirty = false;
            }
            statsDueMs = -1;
        }
        TickCodiPeriod(nowMs);
    }

    /// <summary>FUN_141a5a640 (@0x141a5a640, uimyinfodialog.cpp:670-682), the NotifyChangeBuff listener (registered at :309): once
    /// the movie is loaded (m_30), an added or removed own effect that is an own continuous keep effect (FUN_14096d6b0,
    /// <see cref="Skills.AdditionalBuff.IsOwnContinuousKeepEffect"/>) sets m_210, so the timer's run-out in <see cref="Process"/>
    /// marks the avatar (<see cref="AvatarBuffsDirty"/>). Only the own window listens.</summary>
    public void OnBuffChanged(Skills.AdditionalBuff changed)
    {
        if (Host.Entity == null || PcInfoDialog) return;
        if (changed != null && changed.IsOwnContinuousKeepEffect) avatarBuffsDirty = true;
    }

    /// <summary>AvatarPC::FUN_1409f64a0 (m_bDirty) of the window's avatar: its next update clones the own continuous keep
    /// effects again (AvatarPC::vfunc_53, avatarpc.cpp:822-836: ClonePC::vfunc_151).</summary>
    public event Action AvatarBuffsDirty;

    /// <summary>RebuildPCInfo (@0x141a5ab10): a new record from MyPC::vfunc_125, then vfunc_84, vfunc_86 and / or vfunc_88
    /// (the bag of the shown tab).</summary>
    void Rebuild(bool profile, bool stats, bool bag = false)
    {
        if (info == null) return;
        var r = Record?.Invoke();
        if (r == null) return;
        info = r;
        if (profile) Profile();
        if (stats) Stats();
        if (bag) Bag(tab);
    }

    // ---- vfunc_84: the profile -------------------------------------------------------------------------------------

    /// <summary>vfunc_84 (@0x14132fb40), then UIMyInfoDialog's override (@0x141a5ae40): <see cref="Symbol"/>.</summary>
    void Profile()
    {
        if (info == null) { ClearProfile(); return; }
        JobText(info.SubJob);
        if (Native != null) Native.SetLevel(info.Level);
        else if (Child("m_level") is { } level) Host.Set(level, "text", info.Level.ToString(CultureInfo.InvariantCulture));
        if (Native != null) Native.SetName(ShownName(info.Name, info.IsLocal));
        else Host.Invoke(Host.Entity, "setName", ShownName(info.Name, info.IsLocal));
        Trophy();
        Address(info.HomeAddress);
        if (Child("m_interior_point") is { } interior)            // vfunc_102(m_3d8, m_3dc): FormatStringId(0x25, nRank, nPoint)
        {
            Host.Set(interior, "enabled", true);
            Host.Set(interior, "text", Format(Common("s_char_info_home_commend"), info.HomeCommendMonthly, info.HomeCommendPoint));
        }
        Titles();
        if (Child("m_character") is { } ch)                       // vfunc_100: "%s_%d" of the gender and job group
            Host.Invoke(ch, "gotoAndStop", (info.Gender == 0 ? "MALE" : "FEMALE") + "_" + info.JobGroup.ToString(CultureInfo.InvariantCulture));
        Guild();
        Adventure(info.PrestigeLevel);
        Wedding();
        if (!PcInfoDialog) Symbol();
    }

    /// <summary>
    /// UIMyInfoDialog::SetSymbol (@0x141a5ac90) with the local PC's symbol: setSymbol(its name from string table 0x27, the
    /// ranked icon, CheckCondition == 0). The movie draws the icon disabled while the condition is not met. The trophy
    /// condition reads the achievement tally (none = 0).
    /// </summary>
    void Symbol()
    {
        ushort id = SymbolId?.Invoke() ?? 0;
        var table = Model.Tables.NametagSymbols;
        var player = SymbolPlayer?.Invoke() ?? new NametagSymbols.Player(info.Level, info.PrestigeLevel, GmGrade?.Invoke() ?? 0, info.Titles, AchieveTally?.Invoke() ?? 0);
        string title = Model.Tables.NametagSymbolTitle(id), icon = table.IconRanked(id, player);
        bool disabled = table.CheckCondition(id, player) == 0;
        if (Native != null) Native.SetSymbol(title, icon, disabled);
        else Host.Invoke("setSymbol", new object[] { title, icon, disabled });
    }

    /// <summary>ClearProfile (@0x141333090): no name, trophy 0, m_title disabled.</summary>
    void ClearProfile()
    {
        if (Native != null) { Native.ClearProfile(); return; }
        Host.Invoke(Host.Entity, "setName", "");
        Host.Invoke("setTrophy", 0u);
        if (Child("m_title") is { } t) Host.Set(t, "enabled", false);
    }

    /// <summary>vfunc_94 (@0x141333180): m_jobImage to frame "_%d", m_job's text the job name (string table 6).</summary>
    void JobText(int job)
    {
        if (Native != null) { Native.SetJob(job, Model.Tables.JobName(job)); return; }
        if (Child("m_jobImage") is { } img) Host.Invoke(img, "gotoAndStop", "_" + ((uint)job).ToString(CultureInfo.InvariantCulture));
        if (Child("m_job") is { } j) Host.Set(j, "text", Model.Tables.JobName(job));
    }

    /// <summary>UIMyInfoDialog::vfunc_104 (@0x141a5ae90): setTrophy(the achievement tally's sum); UIPCInfoDialog's
    /// (@0x141334320): setTrophy of the record's trophy (m_3d4) as unsigned.</summary>
    void Trophy()
    {
        if (!PcInfoDialog && AchieveTally == null) return;
        uint trophy = PcInfoDialog ? (uint)info.Trophy : AchieveTally();
        if (Native != null) Native.SetTrophy(trophy);
        else Host.Invoke("setTrophy", trophy);
    }

    /// <summary>vfunc_101 (@0x141333dd0): enabled with an address; the local player's empty one is GetStringCommon(0x22).</summary>
    void Address(string address)
    {
        string shown = Ms2.Formats.Options.StreamerMode.MemoOrAddress(address, IsStreamerMode);
        string text = info.IsLocal && shown.Length == 0 ? Common("s_char_info_ugcmap") : shown;
        if (Native != null) { Native.SetHome(text, shown.Length > 0); return; }
        if (Child("m_address") is not { } a) return;
        Host.Set(a, "enabled", shown.Length > 0);
        Host.Set(a, "text", text);
    }

    /// <summary>vfunc_103 (@0x141334120): FormatStringId(0x24, guild, grade); no guild: GetStringCommon(0x21) for the local
    /// player, else empty; enabled only with a guild.</summary>
    void Guild()
    {
        string guildName = Ms2.Formats.Options.StreamerMode.GuildName(info.GuildName, IsStreamerMode);
        string text = "";
        if (guildName.Length == 0) { if (info.IsLocal) text = Common("s_char_info_guild"); }
        else text = Format(Common("s_char_info_guild_name"), guildName, info.GuildGrade);
        if (Native != null) { Native.SetGuild(text, guildName.Length > 0); return; }
        if (Child("m_guild") is not { } g) return;
        Host.Set(g, "enabled", guildName.Length > 0);
        Host.Set(g, "text", text);
    }

    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        Profile();
        if (info != null) ShowMemo(shownMotto);
    }

    /// <summary>vfunc_105 (@0x141334390): m_adventureLevel's text, it and its icon hidden for 0.</summary>
    void Adventure(int level)
    {
        if (Native != null) { Native.SetPrestige(level); return; }
        if (Child("m_adventureLevel") is { } l)
        {
            Host.Set(l, "text", level.ToString(CultureInfo.InvariantCulture));
            Host.SetVisible(l, level != 0);
        }
        if (Child("m_adventureLevelIcon") is { } icon) Host.SetVisible(icon, level != 0);
    }

    /// <summary>vfunc_106 (@0x141334550): the wedding state's frame (1 promise, 2 marriage, 3 / 4 coolingoff), shown; 0 and 5
    /// hide it. Its tooltip is <see cref="WeddingTooltipText"/>. Ours: none when the text is empty, where the client draws an empty
    /// box; the GMS2 tables have the feature on without its sentences.</summary>
    void Wedding()
    {
        int s = info.Wedding;
        if (Native != null)
        {
            // a state without a frame of its own shows the first one, as a clip that was sent nowhere does
            var mark = s switch { 0 or 5 => WeddingMark.None, 1 => WeddingMark.Promise, 3 or 4 => WeddingMark.CoolingOff, _ => WeddingMark.Marriage };
            Native.SetWedding(mark);
            Native.SetPart(CharacterPart.Wedding, mark != WeddingMark.None && Feature(0x104));
            return;
        }
        if (Child("m_wedding") is not { } w) return;
        if (s == 0 || s == 5) { Host.SetVisible(w, false); return; }
        string frame = s switch { 1 => "promise", 2 => "marriage", 3 or 4 => "coolingoff", _ => null };
        if (frame != null) Host.Invoke(w, "gotoAndStop", frame);
        Host.SetVisible(w, true);
        if (!registered.Add(w)) return;                                     // the tooltip reads the record at the time it shows
        SetExternalTooltipFunction(w, () => WeddingTooltipText() is { Length: > 0 } text ? TextTooltip(text) : null);
        RegisterMouseEvent(w);
    }

    /// <summary>GetWeddingTooltip (@0x14132f5d0, uipcinfodialog.cpp:802), with a local player only: the partner (the name of the two
    /// that is not the record's) and, promised, the promise's time plus 7 days (AddDays), married, the days since the marriage
    /// (GetDayNumberDifference to the server time). A server that does not send that time gets no tooltip instead of a wrong date.</summary>
    public string WeddingTooltipText()
    {
        if (!Model.HasLocalPlayer || info == null) return null;
        // the tooltip is html: the name is shown as typed
        string shownPartner = PlayerText.Escape(ShownName(info.Name == info.WeddingName1 ? info.WeddingName2 : info.WeddingName1));
        switch (info.Wedding)
        {
            case 1 when info.WeddingPromiseTime > 0:
                var t = Ms2.Net.MsTime.LocalTm(info.WeddingPromiseTime + 7 * 86400L);
                return Format(Common("s_wedding_state_promise"), shownPartner,
                              Format(Common("s_common_year_month_day_hour"), t.Year, t.Month, t.Day, t.Hour));
            case 2 when info.WeddingMarriageTime > 0:
                return Format(Common("s_wedding_state_marriage"), shownPartner,
                              WeddingTable.DayNumberDifference(info.WeddingMarriageTime, ServerTime?.Invoke() ?? 0));
            case 3 or 4: return Format(Common("s_wedding_state_coolingoff"), shownPartner);
            default: return null;
        }
    }

    /// <summary>vfunc_96 (@0x141333420): the titles sorted by name (qsort CompareTitleNames, wcscmp); the local player's
    /// list is a "no title" row (id 0) and each title with a name, the shown title selected, disabled without titles, at
    /// most 5 menu rows; another player's is its one title, disabled. Ours: the client selects the sorted position + 1 and sizes
    /// the menu by all titles, which is off by the titles without a name; here both go by the rows shown.</summary>
    void Titles()
    {
        var sorted = info.Titles.OrderBy(id => Model.Tables.TitleName((int)id), StringComparer.Ordinal).ToList();
        if (Native != null) { NativeTitles(sorted); return; }
        if (Child("m_title") is not { } menu) return;
        var dp = Host.Get(menu, "dataProvider");
        Host.Invoke(dp, "cleanUp");                                         // ASDropdownMenu::ClearItems
        if (info.IsLocal)
        {
            Host.Invoke(dp, "push", Host.Obj(("label", Model.Tables.TitleName(0)), ("id", 0)));
            int selected = 0, rows = 1;
            foreach (uint id in sorted)
            {
                string label = Model.Tables.TitleName((int)id);
                if (label.Length == 0) continue;
                Host.Invoke(dp, "push", Host.Obj(("label", label), ("id", id)));
                if (id == (uint)info.Title) selected = rows;
                rows++;
            }
            Host.Set(menu, "selectedIndex", selected);
            if (sorted.Count == 0) Host.Set(menu, "enabled", false);
            Host.Set(menu, "menuRowCount", (uint)Math.Min(rows, 5));
        }
        else
        {
            if ((uint)info.Title > 0)
            {
                Host.Invoke(dp, "push", Host.Obj(("label", Model.Tables.TitleName(info.Title, info.Gender))));
                Host.Set(menu, "selectedIndex", 0);
            }
            Host.Set(menu, "enabled", false);
        }
        Host.Invoke(menu, "invalidate");                                    // vfunc_24(true)
        Host.Invoke(menu, "validateNow");
    }

    /// <summary><see cref="Titles"/> for the native window.</summary>
    void NativeTitles(List<uint> sorted)
    {
        var rows = new List<CharacterTitle>();
        if (!info.IsLocal)
        {
            bool any = (uint)info.Title > 0;
            if (any) rows.Add(new((uint)info.Title, Model.Tables.TitleName(info.Title, info.Gender)));
            Native.SetTitles(rows, any ? 0 : -1, 1, false);
            return;
        }
        rows.Add(new(0, Model.Tables.TitleName(0)));
        int selected = 0;
        foreach (uint id in sorted)
        {
            string label = Model.Tables.TitleName((int)id);
            if (label.Length == 0) continue;
            if (id == (uint)info.Title) selected = rows.Count;
            rows.Add(new(id, label));
        }
        Native.SetTitles(rows, selected, Math.Min(rows.Count, 5), sorted.Count > 0);
    }

    /// <summary>
    /// UIMyInfoDialog::OnTitleChange @0x141a5a8d0 (uimyinfodialog.cpp:705-726): nothing without a record; title 0 takes the
    /// title off (RequestUserEnv 1, 0); any other id is sent only when the record's title list (m_aIds) holds it. Nothing
    /// changes here: the name tag and the menu follow the server's UserEnv mode 1.
    /// </summary>
    void OnTitleChange(int title)
    {
        if (info == null) return;
        if (title != 0 && !info.Titles.Contains((uint)title)) return;
        Send?.Invoke(new Ms2.Net.Packets.UserEnvTitleRequest(title));
    }

    /// <summary>vfunc_85 / vfunc_99 (@0x141333bb0): setTodayMemo(motto, local).</summary>
    void Memo()
    {
        if (info == null) return;
        ShowMemo(info.Motto);
    }

    string shownMotto = "";      // the motto last given to the movie (OnMyInfo's is newer than the record's)
    bool hiddenMotto;            // the motto box opened empty because streamer mode hides the motto

    /// <summary>setTodayMemo(motto, local). Streamer mode shows the button's own text for no motto: the movie keeps its old
    /// text for an empty one.</summary>
    void ShowMemo(string motto)
    {
        shownMotto = motto ?? "";
        string text = IsStreamerMode && shownMotto.Length > 0 ? "$s_myinfo_empty_todaymemo" : PlayerText.Escape(shownMotto);
        if (Native != null) Native.SetMotto(info.IsLocal);
        else Host.Invoke(Host.Entity, "setTodayMemo", text, info.IsLocal);
    }

    string ProfilePath() => info == null || ProfileImagePath == null ? "" : ProfileImagePath(info) ?? "";

    /// <summary>vfunc_98 (@0x141333980): setProfile(path) for a non-empty path, m_profile enabled with the "enable" label
    /// for the local player, else disabled with the "disable" label.</summary>
    void SetProfileImage(string path)
    {
        if (info == null || path.Length == 0) return;
        if (Native != null)
        {
            Native.SetPicture(path, info.IsLocal, info.IsLocal ? "$s_myInfo_menu_select_profile_enable" : "$s_myInfo_menu_select_profile_disable");
            return;
        }
        Host.Invoke(Host.Entity, "setProfile", path);
        if (Child("m_profile") is not { } p) return;
        Host.Set(p, "enabled", info.IsLocal);
        Host.Set(p, "label", info.IsLocal ? "$s_myInfo_menu_select_profile_enable" : "$s_myInfo_menu_select_profile_disable");
    }

    /// <summary>ShowProfileImage (@0x14132faf0): while open, vfunc_98 of <paramref name="path"/> (the upload dialog's
    /// preview of a picked file's thumbnail).</summary>
    public void ShowProfileImage(string path)
    {
        if (IsClosed) return;
        SetProfileImage(path ?? "");
    }

    /// <summary>
    /// UIPCInfoDialog::vfunc_79's loaded branch (uipcinfodialog.cpp:527): the record (<see cref="Record"/>) taken again and
    /// shown: vfunc_84, 85, 86, vfunc_88(m_nTab), vfunc_98 of GetProfileImagePath.
    /// </summary>
    public void ShowRecord()
    {
        if (Host.Entity == null) return;
        info = Record?.Invoke();
        Profile();
        Memo();
        Stats();
        Bag(tab);
        SetProfileImage(ProfilePath());
        if (info != null) LoadRenderTarget();
    }

    /// <summary>RefreshProfileImage (@0x14132fa90): vfunc_98 of GetProfileImagePath, the stored picture again.</summary>
    public void RefreshProfileImage() => SetProfileImage(ProfilePath());

    /// <summary>
    /// UIPCInfoDialog's UIUGCEventDispatcher listener (uipcinfodialog.cpp:545): a picture for the shown character, while
    /// the window is open, becomes its picture and is shown again (vfunc_98 of the picture's path).
    /// </summary>
    public void OnProfileImage(long characterId, string key)
    {
        if (info == null || IsClosed || characterId == 0 || info.CharacterId != characterId) return;
        info.Picture = key ?? "";
        SetProfileImage(ProfilePath());
    }

    // ---- vfunc_86 / vfunc_87: the stats ----------------------------------------------------------------------------

    /// <summary>vfunc_86's rows (@0x14132ff30) by group: basic (GetBasicStat) or special stat and its id. The shield row follows group 0.</summary>
    static readonly (bool Basic, int Stat)[][] StatRows =
    {
        new[] { (true, 4), (true, 7), (true, 10), (true, 0), (true, 1), (true, 2), (true, 3), (true, 0xe) },
        new[] { (true, 0x1b), (true, 0x1d), (true, 0x17), (true, 0x18), (true, 0x1f), (false, 0x1a), (false, 0x1b), (true, 0xf), (true, 0x11),
            (true, 0x12), (false, 0x18), (false, 0x19), (false, 0x13), (false, 0x12), (false, 0x17), (false, 0x16), (false, 0x14), (false, 0x15),
            (false, 0xc), (false, 7), (false, 0x10), (false, 0xce), (true, 0xd), (false, 0x23), (false, 0x36) },
        new[] { (true, 0x14), (true, 0x19), (true, 0x1a), (true, 0x10), (true, 0x13), (false, 0x25), (false, 0x26), (false, 0x1d), (false, 0x1c),
            (false, 0x21), (false, 0x20), (false, 0x1e), (false, 0x1f), (true, 0x15), (false, 0xcc), (false, 0x22), (false, 0x24), (true, 5),
            (false, 0x37) },
    };

    /// <summary>The GMS2 client's rows (GMS2_64 vfunc_86 @0x140a4dfd0): bonus attack is stat 0x21, and it has no shield row and neither
    /// special stat 0xce nor 0xcc, which its data gives no name.</summary>
    static readonly (bool Basic, int Stat)[][] StatRowsGms2 = Array.ConvertAll(StatRows,
        g => g.Where(r => r is not (false, 0xce or 0xcc)).Select(r => r is (true, 0x1d) ? (true, 0x21) : r).ToArray());

    /// <summary>vfunc_86 (@0x14132ff30): the item level, attack and defense labels, m_statLabelManager.setData(rows), vfunc_87.</summary>
    void Stats()
    {
        if (info == null) return;
        bool score = Feature(0xdf);
        if (Native != null)
        {
            if ((ItemLevel?.Invoke(info) ?? KnownItemLevel()) is var (all, added))
                Native.SetItemLevel(all.ToString(CultureInfo.InvariantCulture), Format("{0} + ({1})", all - added, added),
                    "$s_tooltip_myinfo_stat_itemLevel_ohAdditional");
        }
        else if (Child("m_itemLevelInfo") is AsDisplayObject il && (ItemLevel?.Invoke(info) ?? KnownItemLevel()) is var (total, additional))
        {
            Host.SetChildText("detail", Format("{0} + ({1})", total - additional, additional), il);
            Host.SetChildText("value", total.ToString(CultureInfo.InvariantCulture), il);
            Host.Invoke(il, "changeTooltipText", Localize("$s_tooltip_myinfo_stat_itemLevel_ohAdditional"));
        }
        ScoreLabel("m_attackInfo", score ? OffenseScoreLua() : OffenseScore?.Invoke(info), score, "attackScore");
        long? defense = score ? DefenseScoreLua() : info.Stats2[0x14];
        ScoreLabel("m_defenseInfo", defense, score, "defenseScore");
        object labels = Native == null ? Child("m_statLabelManager") : null;
        if (Native != null || labels != null)
        {
            var rows = new List<CharacterStat>();
            var groups = Model.Tables.Locale == "NA" ? StatRowsGms2 : StatRows;
            for (int g = 0; g < groups.Length; g++)
            {
                int n = 0;
                foreach (var (basic, stat) in groups[g]) rows.Add(basic ? BasicRow(stat, g, n++) : SpecialRow(stat, g, n++));
                if (g == 0 && groups == StatRows) rows.Add(ShieldRow(g, n));
            }
            if (Native != null) Native.SetStats(rows);
            else
            {
                var array = Host.RT.Construct(Host.RT.GetClass("Array"), Array.Empty<object>());
                foreach (var stat in rows)
                    Host.Invoke(array, "push", Host.Obj(("containerIndex", (uint)stat.Group), ("labelIndex", (uint)stat.Index), ("name", stat.Name), ("value", stat.Value), ("detail", stat.Detail)));
                Host.Invoke(labels, "setData", array);
            }
        }
        StatPointRows();
    }

    /// <summary>
    /// The record's m_3cc / m_3d0: PC::vfunc_125 (pc.cpp:4154) zeroes them and vfunc_126 adds the layer-0 items' levels
    /// (<see cref="ItemLevels.Worn"/>; layers 1 and 2 add nothing). PC::CanUseItem here is its first test,
    /// <see cref="ItemLevels.Usable"/>; its PC bang, VIP, wedding and owner tests are not (the shown player's worn items
    /// passed them when worn). Null, the label left, without the shown player's items or when an item level is not known.
    /// </summary>
    (uint, uint)? KnownItemLevel()
    {
        var maps = EquipMaps(info);
        if (maps == null) return null;
        long now = ServerTime?.Invoke() ?? 0;
        return ItemLevels.Worn(maps[0], Model.Tables.BothHandGearScorePenaltyDiv, Model.Tables.Locale, it => ItemLevels.Usable(it, now));
    }

    /// <summary>The attack / defense label: detail "", value "{0}" of the score; with feature 0xdf the html label text and
    /// ASLabel::SetTooltipData of an ASTooltip (class export_common_tooltip_tooltipText, text, onDelay 300, offDelay 5000,
    /// tooltipAlign 4). A score not here leaves the value.</summary>
    void ScoreLabel(string name, long? value, bool feature, string key)
    {
        if (Native != null)
        {
            Native.SetScore(key == "attackScore", value?.ToString(CultureInfo.InvariantCulture), feature ? "$s_myInfo_label_" + key : null,
                feature ? "$s_tooltip_myinfo_stat_" + key : null);
            return;
        }
        if (Child(name) is not AsDisplayObject l) return;
        Host.SetChildText("detail", "", l);
        if (value is long v) Host.SetChildText("value", v.ToString(CultureInfo.InvariantCulture), l);
        if (!feature) return;
        if (Host.FindNamed("textField", l) is { } tf) Host.Set(tf, "htmlText", Localize("$s_myInfo_label_" + key));
        SetTooltipData(l, Host.Obj(("tooltip", "export_common_tooltip_tooltipText"), ("text", "$s_tooltip_myinfo_stat_" + key),
            ("onDelay", 300), ("offDelay", 5000), ("tooltipAlign", 4)));
    }

    /// <summary>ASUIComponent::SetTooltipData (asuicomponent.cpp:228): "_tooltipData", then RegisterTooltip (:247, once per
    /// component: FUN_1422c6380 = the movie's TooltipManager.registerMouseEvent).</summary>
    void SetTooltipData(object c, object data)
    {
        Host.Set(c, "_tooltipData", data);
        if (registered.Add(c)) RegisterMouseEvent(c);
    }
    readonly HashSet<object> registered = new(ReferenceEqualityComparer.Instance);

    /// <summary>UIMyInfoDialog::vfunc_26 (uimyinfodialog.cpp:272, run by UISwfEntity::Unload, uiswfentity.cpp:241) drops the
    /// dialog's per-movie values (m_258 and m_280 set to 0) after UIPCInfoDialog's own; the components registered once each are
    /// the movie's and go with it here.</summary>
    protected internal override void OnUnload() => registered.Clear();

    /// <summary>ASTooltipManager::RegisterMouseEvent (astooltipmanager.cpp:26): TooltipManager.registerMouseEvent(obj).</summary>
    void RegisterMouseEvent(object c)
    {
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", c);
    }

    /// <summary>ASMovieClip::SetExternalTooltipFunction (asmovieclip.cpp:285): the function member "externalTooltipFunction",
    /// which TooltipManager.showTooltipMouseEvent calls for the tooltip data.</summary>
    void SetExternalTooltipFunction(object c, Func<object> tooltip) =>
        Host.Set(c, "externalTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("externalTooltipFunction", (_, _) => tooltip())));

    /// <summary>An ASTooltip(pc, 1, 2) with class export_common_tooltip_tooltipText, tooltipAlign 4 and the text.</summary>
    object TextTooltip(string text) =>
        Host.Obj(("tooltip", "export_common_tooltip_tooltipText"), ("tooltipAlign", 4), ("text", text));

    /// <summary>FUN_14132eed0 (@0x14132eed0): GetStringCommonByKey("s_char_info_stat_point_tooltip_" + GetStatName(stat)); none
    /// without a local player.</summary>
    object StatPointTooltip(int stat) =>
        Model.HasLocalPlayer ? TextTooltip(StatPointText(stat)) : null;

    string StatPointText(int stat) => Common("s_char_info_stat_point_tooltip_" + Model.Tables.StatOption(stat));

    /// <summary>The tooltip of a stat point line, or of the points left (<paramref name="row"/> -1); null for none.</summary>
    public string StatPointTooltipText(int row) =>
        row < 0 ? (info is { IsLocal: true } ? RemainText() : null)
        : CostId(row) is int stat && Model.HasLocalPlayer ? StatPointText(stat) : null;

    /// <summary>The value a stat point line shows with <paramref name="held"/> more points in it.</summary>
    string StatPointValue(int stat, uint held) =>
        ((stat == 4 ? info.Stats0[stat] : info.Stats2[stat]) + (held == 0 ? 0 : (long)StatPointBook.PointValue(stat, held))).ToString(CultureInfo.InvariantCulture);

    /// <summary>FUN_14132f020 (@0x14132f020): with feature 0xbd and the level at least AdventureLevelStartLevel (Constants
    /// m_9298) "s_char_info_stat_point_by_reason_with_adventure_level" of the total and the extras 2, 1, 3, 4; else
    /// "s_char_info_stat_point_by_reason" of the total and the extras 2, 1, 3.</summary>
    object RemainTooltip() => RemainText() is { } text ? TextTooltip(text) : null;

    string RemainText()
    {
        if (!Model.HasLocalPlayer || StatPoints == null || info == null) return null;
        var p = StatPoints;
        string text = Feature(0xbd) && info.Level >= Model.Tables.AdventureLevelStartLevel
            ? Format(Common("s_char_info_stat_point_by_reason_with_adventure_level"), (uint)p.Total, p.GetExtra(2), p.GetExtra(1), p.GetExtra(3), p.GetExtra(4))
            : Format(Common("s_char_info_stat_point_by_reason"), (uint)p.Total, p.GetExtra(2), p.GetExtra(1), p.GetExtra(3));
        return text;
    }

    /// <summary>GetOffenseScore's feature 0xdf branch (<see cref="CombatScore"/>); null while a stat it reads is not known (the
    /// equipment abilities, m_3b0).</summary>
    long? OffenseScoreLua()
    {
        var a = CombatScore.OffenseArgs(info.JobGroup, info.Stats0, AverageStat(), s => Basic(s)?.Total, (s, t) => Special(s, t)?.Total,
            MainHandRarity(), Model.Tables.Locale == "NA");
        return a == null ? null : CombatScore.Result(CombatScore.Offense(a, Model.Tables.Locale));
    }

    /// <summary>GetDefenseScore's feature 0xdf branch (<see cref="CombatScore"/>); null while a stat it reads is not known.</summary>
    long? DefenseScoreLua()
    {
        var a = CombatScore.DefenseArgs(info.JobGroup, info.Stats0, s => Basic(s)?.Total, (s, t) => Special(s, t)?.Total);
        return a == null ? null : CombatScore.Result(CombatScore.Defense(a));
    }

    /// <summary>PCInfo::FUN_140dbaa10 (pcinfo.cpp:174): the rarity of the layer-0 item in slot 5, 0 without one.</summary>
    int MainHandRarity() => EquipMaps(info) is { } m && m[0].TryGetValue(5, out var it) && it != null ? it.Rarity : 0;

    /// <summary>GetAverageStat (@0x141335780): (Stats2[0x1b] + Stats2[0x1c]) * 0.5f.</summary>
    long AverageStat() => (long)((float)(info.Stats2[0x1b] + info.Stats2[0x1c]) * 0.5f);

    /// <summary>GetSpecialStat (@0x141335d20): base 0, bonus = total = m_3b0[stat] (/ 10 when bTenth); null without the
    /// equipment abilities. A record without them gets the worn items' part (<see cref="WornEquipment.Abilities"/>).</summary>
    (float Base, float Bonus, float Total)? Special(int stat, bool tenth)
    {
        long now = ServerTime?.Invoke() ?? 0;
        info.Special ??= WornEquipment.Abilities(info, Model.Tables.Items, Model.Tables.ItemModels, it => ItemLevels.Usable(it, now));
        if (info.Special == null) return null;
        int v = info.Special.TryGetValue(stat, out var x) ? x : 0;
        float f = tenth ? v / 10.0f : v;
        return (0f, f, 0f + f);
    }

    /// <summary>GetBasicStat (@0x141335940); null when a part it needs is not here.</summary>
    (float Base, float Bonus, float Total)? Basic(int stat)
    {
        float b = info.Stats1[stat], bonus = info.Stats0[stat] - b, t = info.Stats2[stat];
        if (stat is 4 or 10 or 7) t = info.Stats0[stat];
        else if (stat is 0x1b or 0x1c) { b = 0f; bonus = AverageStat(); t = bonus; }
        else if (stat is 0x1f or 0x15) { b /= 10.0f; bonus /= 10.0f; t /= 10.0f; }
        else if (stat == 0x12)
        {
            if (CritRate == null || Special(0xcb, false) is not var (_, crit, _)) return null;
            long critical = (long)crit;
            b = CritRate((long)b, 0f, 0) * 100.0f;
            bonus = (bonus + critical) * 0.1f;
            t = CritRate((long)t, 0f, critical) * 100.0f;
        }
        else if (stat == 0x11)
        {
            if (Special(0xca, false) is not var (_, acc, _)) return null;
            long accuracy = (long)acc;
            bonus += accuracy;
            t += accuracy;
        }
        return (b, bonus, t);
    }

    static string F1(float f) => f.ToString("F1", CultureInfo.InvariantCulture);
    static string I(float f) => ((long)f).ToString(CultureInfo.InvariantCulture);

    static CharacterStat Row(int container, int label, string name, string value, string detail) => new(container, label, name, value, detail);

    /// <summary>BuildBasicStatRow (@0x141335e00): rate stats (0xd, 0xe, 0x12, 0x15, 0x1f) as "{0:0.1f}" in s_common_percent,
    /// others "{0}"; detail "base+bonus" for a positive bonus, "basebonus" for a negative one, else "-".</summary>
    CharacterStat BasicRow(int stat, int container, int label)
    {
        string name = Model.Tables.StatName(stat);
        if (Basic(stat) is not var (b, bonus, t)) return Row(container, label, name, "", "");
        bool rate = stat is 0xd or 0xe or 0x12 or 0x15 or 0x1f;
        string value = rate ? Format(Common("s_common_percent"), F1(t)) : I(t);
        string detail = bonus > 0f ? (rate ? F1(b) + "+" + F1(bonus) : "(" + I(b) + "+" + I(bonus) + ")")
            : bonus < 0f ? (rate ? F1(b) + F1(bonus) : "(" + I(b) + I(bonus) + ")")
            : "-";
        return Row(container, label, name, value, detail);
    }

    /// <summary>BuildSpecialStatRow (@0x1413363d0): tenths (not 0x36 / 0x37) as "{0:0.1f}" in s_common_percent; detail "-" for
    /// no bonus.</summary>
    CharacterStat SpecialRow(int stat, int container, int label)
    {
        string name = Model.Tables.SpecialAbilityName(stat);
        bool tenth = stat is not (0x36 or 0x37);
        if (Special(stat, tenth) is not var (b, bonus, t)) return Row(container, label, name, "", "");
        string value = tenth ? Format(Common("s_common_percent"), F1(t)) : I(t);
        string detail = bonus == 0f ? "-"
            : bonus >= 0f ? (tenth ? F1(b) + "+" + F1(bonus) : "(" + I(b) + "+" + I(bonus) + ")")
            : (tenth ? F1(b) + F1(bonus) : "(" + I(b) + I(bonus) + ")");
        return Row(container, label, name, value, detail);
    }

    /// <summary>BuildShieldRow (@0x1413369a0, uipcinfodialog.cpp:1741-1762): "s_pc_info_name_shield", the local player's
    /// shield total ("{0}", 0 without a local player), detail "-". Ours: another player's record says nothing of a shield, so its
    /// value is "-" too; the client shows the own one there.</summary>
    CharacterStat ShieldRow(int container, int label) =>
        Row(container, label, Common("s_pc_info_name_shield"), info.IsLocal ? (Shield?.Invoke() ?? 0).ToString(CultureInfo.InvariantCulture) : "-", "-");

    /// <summary>
    /// vfunc_87 (@0x1413322c0): per cost stat (GetCostIds) m_statPoint{i+1}: m_Label the stat name, m_point Stats0[4] for
    /// health else Stats2; for the local record m_point orange (0xffa200) with points put in, m_plus disabled with none
    /// remaining. m_resetStatPoint enabled with points used; m_remainPoint's m_remainStatPoint the remaining (orange when
    /// any) for the local record, else hidden. (The rows' tooltips, FUN_14132eed0 / FUN_14132f020, are not here.)
    /// </summary>
    void StatPointRows()
    {
        if (heldPointsSent) return;                         // UIMyInfoDialog::vfunc_87 (@0x141a5d060): m_254 set, nothing
        int remaining = 0, used = 0;
        if (info.IsLocal)
        {
            if (StatPoints == null) return;
            remaining = StatPoints.Remaining; used = StatPoints.Used;
        }
        var ids = StatPointBook.CostIds;
        if (Native != null)
        {
            for (int i = 0; i < ids.Length; i++)
                Native.SetStatPoint(i, Model.Tables.StatName(ids[i]), StatPointValue(ids[i], 0), info.IsLocal && (uint)StatPoints.GetStatPoints(ids[i]) > 0, (uint)remaining != 0 && !Veiled);
            Native.SetStatPoints(info.IsLocal ? (uint)remaining : null, (uint)used > 0 && !Veiled);
            return;
        }
        for (int i = 0; i < ids.Length; i++)
        {
            if (Child("m_statPoint" + (i + 1).ToString(CultureInfo.InvariantCulture)) is not AsDisplayObject row) continue;
            int stat = ids[i];
            Host.SetChildText("m_Label", Model.Tables.StatName(stat), row);
            long v = stat == 4 ? info.Stats0[stat] : info.Stats2[stat];
            Host.SetChildText("m_point", v.ToString(CultureInfo.InvariantCulture), row);
            if (info.IsLocal && Host.FindNamed("m_point", row) is { } point)
                Host.Set(point, "textColor", (uint)StatPoints.GetStatPoints(stat) > 0 ? 0xffa200u : 0xffffffu);
            if (Host.Child("m_plus", row) is { } plus)
            {
                if ((uint)remaining == 0) Host.Set(plus, "enabled", false);
                else if (!Rt.ToBoolean(Host.Get(plus, "enabled"))) Host.Set(plus, "enabled", true);
            }
            SetExternalTooltipFunction(row, () => StatPointTooltip(stat));
            RegisterMouseEvent(row);
        }
        if (Child("m_resetStatPoint") is { } reset) Host.Set(reset, "enabled", (uint)used > 0);
        if (Child("m_remainPoint") is AsDisplayObject remain && Host.FindNamed("m_remainStatPoint", remain) is { } text)
        {
            Host.SetVisible(text, info.IsLocal);
            if (info.IsLocal)
            {
                Host.Set(text, "text", ((uint)remaining).ToString(CultureInfo.InvariantCulture));
                Host.Set(text, "textColor", (uint)remaining > 0 ? 0xffa200u : 0xffffffu);
            }
        }
        if (info.IsLocal && Child("m_remainPoint") is { } remainClip)
        {
            SetExternalTooltipFunction(remainClip, RemainTooltip);
            RegisterMouseEvent(remainClip);
        }
    }

    // ---- the stat point buttons: vfunc_91, OnAddStatPointRepeat, FUN_141a5cf30, the reset box and vfunc_92 ---------------

    /// <summary>
    /// vfunc_93 (@0x141a5b470, uimyinfodialog.cpp:883): may the stat points change now. Not without a local player; in battle
    /// (PCBase::vfunc_65) the box s_msg_skillbook_set_disable_battle; not without the field's data; in a field whose
    /// limitContent has 0x10 (HasLimitContent(0x10)) the box s_msg_skillbook_set_disable_field. Each refusal is false.
    /// </summary>
    /// <remarks>Ours: <paramref name="told"/> leaves the box out. The client opens one for every repeat of a held button. Under the
    /// veil nothing changes, also for a button held or a box left open since before the field.</remarks>
    bool CanChangeStatPoints(bool told = false)
    {
        if (Model == null || !Model.HasLocalPlayer || Veiled) return false;
        if (InBattle()) return Refuse("s_msg_skillbook_set_disable_battle");
        if (!FieldKnown()) return false;
        if (FieldLimitsStatPoints()) return Refuse("s_msg_skillbook_set_disable_field");
        return true;

        bool Refuse(string key)
        {
            if (!told) ShowBox(MessageBoxQueue.Create(0, Common(key), null, ""));
            return false;
        }
    }

    bool holdRefused;       // the held plus button was refused, and the player told so

    /// <summary>The stat key of row <paramref name="row"/> (GetCostIds); null outside the list.</summary>
    static int? CostId(int row) => row >= 0 && row < StatPointBook.CostIds.Length ? StatPointBook.CostIds[row] : null;

    /// <summary>CStatPointManager::RequestAdd through <see cref="Send"/>; over the stat's cap the system notice
    /// s_char_info_limit_stat_point (ShowSystemNotice(text, 1, 1)).</summary>
    void RequestAdd(int stat, int amount)
    {
        if (StatPoints == null) return;
        var packet = StatPoints.RequestAdd(stat, amount, Model.Tables.StatPointLimit[stat], out bool overLimit);
        if (overLimit) SystemNotice?.Invoke("s_char_info_limit_stat_point");
        if (packet != null) Send?.Invoke(packet);
    }

    /// <summary>vfunc_91 (@0x141a5af10, uimyinfodialog.cpp:798), the plus button's OnAddStatPoint with the row's number less one:
    /// with a local player, the record and the movie, <see cref="CanChangeStatPoints"/>, a row in the list, RequestAdd(stat, 1)
    /// and m_250 = 0.</summary>
    void AddStatPoint(int row)
    {
        if (Model == null || !Model.HasLocalPlayer || info == null || Host.Entity == null) return;
        if (!CanChangeStatPoints()) return;
        if (CostId(row) is not int stat) return;
        RequestAdd(stat, 1);
        pendingPoints = 0;
    }

    /// <summary>
    /// OnAddStatPointRepeat (@0x141a5b080, uimyinfodialog.cpp:819), the held plus button: the same checks as
    /// <see cref="AddStatPoint"/>; when the remaining points (unsigned) are not above m_250, or the stat's cap is not above its
    /// points plus m_250, the held points go out (<see cref="SendHeldPoints"/>); otherwise, while m_254 is clear, m_250 grows by
    /// one and the row shows it (<see cref="UpdateStatPointRow"/>).
    /// </summary>
    void AddStatPointRepeat(int row)
    {
        if (Model == null || !Model.HasLocalPlayer || info == null || Host.Entity == null || StatPoints == null) return;
        holdRefused = !CanChangeStatPoints(holdRefused);
        if (holdRefused) return;
        if (CostId(row) is not int stat) return;
        uint total = (uint)(StatPoints.GetStatPoints(stat) + pendingPoints);
        uint remaining = (uint)StatPoints.Remaining;
        if (remaining <= (uint)pendingPoints || (uint)Model.Tables.StatPointLimit[stat] <= total)
        {
            SendHeldPoints(row);
            return;
        }
        if (!heldPointsSent)
        {
            pendingPoints++;
            UpdateStatPointRow(row);
        }
    }

    /// <summary>FUN_141a5cf30 (@0x141a5cf30, uimyinfodialog.cpp:1174), the plus button let go (OnAddStatPointStop): with a local
    /// player and m_250 above 0, RequestAdd(stat, m_250), m_250 = 0 and m_254 set. The client's row check lets the row one past
    /// the list through (GetCount() &lt; row) and reads past the array; here that row does nothing.</summary>
    void SendHeldPoints(int row)
    {
        if (Model == null || !Model.HasLocalPlayer) return;
        if ((uint)pendingPoints == 0) return;
        if (Veiled) { pendingPoints = 0; return; }     // ours, as in CanChangeStatPoints: held since before the field
        if (CostId(row) is not int stat) return;
        RequestAdd(stat, pendingPoints);
        pendingPoints = 0;
        heldPointsSent = true;
    }

    /// <summary>
    /// UpdateStatPointRow (@0x141a5c7c0, uimyinfodialog.cpp:1114), the local record only: the remaining less m_250 and the used
    /// plus m_250; row m_statPoint{row+1}'s m_point the stat (Stats0 for health, else Stats2) plus FUN_140837770(stat, m_250),
    /// orange with points put in or held, its m_plus disabled with none remaining or the cap reached (it is never enabled
    /// here); m_resetStatPoint enabled with points used; m_remainStatPoint the remaining, orange when any.
    /// </summary>
    void UpdateStatPointRow(int row)
    {
        if (info == null || !info.IsLocal || StatPoints == null || CostId(row) is not int stat) return;
        uint remaining = (uint)StatPoints.Remaining - (uint)pendingPoints;
        uint used = (uint)StatPoints.Used + (uint)pendingPoints;
        if (Native != null)
        {
            uint own = (uint)StatPoints.GetStatPoints(stat) + (uint)pendingPoints;
            Native.SetStatPoint(row, Model.Tables.StatName(stat), StatPointValue(stat, (uint)pendingPoints), own > 0,
                remaining == 0 || (uint)Model.Tables.StatPointLimit[stat] <= own ? false : null);
            Native.SetStatPoints(remaining, used > 0 && !Veiled);
            return;
        }
        if (Child("m_statPoint" + (row + 1).ToString(CultureInfo.InvariantCulture)) is AsDisplayObject r)
        {
            long v = (stat == 4 ? info.Stats0[stat] : info.Stats2[stat]) + (long)StatPointBook.PointValue(stat, (uint)pendingPoints);
            Host.SetChildText("m_point", v.ToString(CultureInfo.InvariantCulture), r);
            uint spent = (uint)StatPoints.GetStatPoints(stat);
            if (Host.FindNamed("m_point", r) is { } point)
                Host.Set(point, "textColor", spent > 0 || (uint)pendingPoints > 0 ? 0xffa200u : 0xffffffu);
            if (Host.Child("m_plus", r) is { } plus
                && (remaining == 0 || (uint)Model.Tables.StatPointLimit[stat] <= spent + (uint)pendingPoints))
                Host.Set(plus, "enabled", false);
        }
        if (Child("m_resetStatPoint") is { } reset) Host.Set(reset, "enabled", used > 0);
        if (Child("m_remainPoint") is AsDisplayObject remain && Host.FindNamed("m_remainStatPoint", remain) is { } text)
        {
            Host.Set(text, "text", remaining.ToString(CultureInfo.InvariantCulture));
            Host.Set(text, "textColor", remaining > 0 ? 0xffa200u : 0xffffffu);
        }
    }

    /// <summary>UIPCInfoDialog::vfunc_28's OnResetStatPoint (uipcinfodialog.cpp:706): when <see cref="CanChangeStatPoints"/>, the
    /// yes / no box s_char_info_reset_stat_point answered by <see cref="OnResetStatPointsAnswer"/>.</summary>
    void ResetStatPointsBox()
    {
        if (!CanChangeStatPoints()) return;
        var box = MessageBoxQueue.Create(1, Common("s_char_info_reset_stat_point"), null, "");
        box.Callback = OnResetStatPointsAnswer;
        ShowBox(box);
    }

    /// <summary>OnResetStatPointsAnswer (@0x14132ee90, uipcinfodialog.cpp:743): yes (0) runs <see cref="ResetStatPoints"/>; the
    /// box closes (FUN_14151f200).</summary>
    bool OnResetStatPointsAnswer(int result, MessageBoxData box)
    {
        if (result == 0) ResetStatPoints();
        MessageBoxQueue.Next();
        return true;
    }

    /// <summary>vfunc_92 (@0x141a5b2c0, uimyinfodialog.cpp:850): with the record and the movie, <see cref="CanChangeStatPoints"/>
    /// again and a local player, m_250 = 0, m_254 cleared and RequestReset.</summary>
    void ResetStatPoints()
    {
        if (info == null || Host.Entity == null) return;
        if (!CanChangeStatPoints()) return;
        if (Model == null || !Model.HasLocalPlayer || StatPoints == null) return;
        pendingPoints = 0;
        heldPointsSent = false;
        if (StatPoints.RequestReset() is { } packet) Send?.Invoke(packet);
    }

    /// <summary>vfunc_oa0_2 (@0x141a599a0, uimyinfodialog.cpp:443): the own Stat changed a stat other than health, spirit and
    /// stamina; m_254 cleared, then <see cref="MarkChanged"/>.</summary>
    public void OtherStatsChanged(long nowMs)
    {
        heldPointsSent = false;
        MarkChanged(nowMs);
    }

    /// <summary>The server answered with the stat point book: the held points are no longer waited for, then
    /// <see cref="MarkChanged"/>. The original waits for another stat only, so points put in health alone, which
    /// <see cref="OtherStatsChanged"/> does not report, would keep every row waiting until some other stat changes.</summary>
    void StatPointsChanged(long nowMs)
    {
        heldPointsSent = false;
        MarkChanged(nowMs);
    }

    /// <summary>The own record's hooks while the window is loaded; returns the unwatch. The record's Changed is the client's
    /// status listeners, every one FUN_141a5a560 (<see cref="MarkChanged"/>): among them the level (vfunc_oa0_9 @0x141a59aa0,
    /// uimyinfodialog.cpp:474, status 6 at a level up) and the job (vfunc_oa0_7 @0x141a59b20, :486, status 4 on a job change),
    /// which <see cref="MyCharacter.Apply(LevelUp)"/> and <see cref="MyCharacter.ApplyJob"/> raise; the stat point book
    /// <see cref="StatPointsChanged"/>; put-on / put-off <see cref="MarkDirty"/> (vfunc_21 / vfunc_22); the other stats <see cref="OtherStatsChanged"/>.</summary>
    public Action WatchRecord(MyCharacter me, Func<long> nowMs)
    {
        void Changed() => MarkChanged(nowMs());
        void EquipChanged() => MarkDirty(nowMs());
        void GemChanged(EquipItem _) => MarkDirty(nowMs());
        void OtherStats() => OtherStatsChanged(nowMs());
        void StatPoints() => StatPointsChanged(nowMs());
        me.OwnGemPutOn += GemChanged; me.OwnGemTakenOff += GemChanged;
        me.Changed += Changed; me.StatPoints.Changed += StatPoints; me.EquipChanged += EquipChanged; me.OtherStatsChanged += OtherStats;
        return () => { me.OwnGemPutOn -= GemChanged; me.OwnGemTakenOff -= GemChanged; me.Changed -= Changed; me.StatPoints.Changed -= StatPoints; me.EquipChanged -= EquipChanged; me.OtherStatsChanged -= OtherStats; };
    }

    /// <summary>Ours: the open window follows the wedding state (<see cref="WeddingManagerState.ProxyChanged"/>), so a promise, a marriage or a divorce changes the mark at once. The
    /// client's window reads the wedding only with the next change of the character. The result unsubscribes.</summary>
    public Action WatchWedding(WeddingManagerState wedding, Func<long> nowMs)
    {
        void Changed() => MarkChanged(nowMs());
        wedding.ProxyChanged += Changed;
        return () => wedding.ProxyChanged -= Changed;
    }

    // ---- vfunc_88: the equipment bag -------------------------------------------------------------------------------

    /// <summary>vfunc_88 (@0x141332e00): tab 2 the gem bag (FUN_14126e2f0) over the record, else the equip bag of
    /// GetEquipBagKindForTab (0 -> 0, 1 -> 1, 3 -> 2, else none; CreateEquipSlotBag) over the record; equipBagID = the bag's
    /// name. A bag keeps the record it was made with (EquipSlotBag / GemSlotBag m_spPC).</summary>
    void Bag(int t)
    {
        if (Host.Entity == null || info == null) return;
        if (t == 2) gemBagRecord = info;
        else
        {
            int kind = t switch { 0 => 0, 1 => 1, 3 => 2, _ => 6 };
            if (kind != 6) { equipBagRecord = info; equipBagKind = kind; }
        }
        ShownBag = t == 2 ? GemBagName : EquipBagName;
        if (Native != null)
        {
            var slots = new List<(string, string)>();
            foreach (var name in GetBagSlotBindings(ShownBag)) slots.Add((name, SlotKind(name) ?? ""));
            Native.SetSlots(slots);
            return;
        }
        Host.Set(Host.Entity, "equipBagID", ShownBag);       // a setter only: it reads GameDataModel.getBagSlotBindings
        // the new bag's slots notify their bindings (NotifyBinding): the slots already bound show the new record
        foreach (var name in GetBagSlotBindings(ShownBag)) Host.Push(name);
    }

    PcInfo equipBagRecord, gemBagRecord;
    int equipBagKind;
    PcInfo mapsRecord;
    Dictionary<int, Item>[] maps;

    /// <summary>EquipSlotBag's slots (equipslot.cpp:426): index -> Unk_InventoryEquipSlot, kind 1 / 2 and kind 0.</summary>
    static readonly int[] SkinSlots = { 6, 0xe, 0xd, 0xc, 8, 10, 9, 0x10, 7, 0xb, 5, 4 };
    static readonly int[] GearSlots = { 6, 0xe, 0xf, 0x11, 8, 10, 9, 0x10, 7, 0xb, 5, 4 };
    /// <summary>GemSlotBag's slots (gemslot.cpp): index -> GemType.</summary>
    static readonly int[] GemTypes = { 1, 5, 3, 2, 4, 6, 9, 8, 7, 10, 11, 12 };

    /// <summary>The gem bag slot index of a gem type; -1 for none.</summary>
    public static int GemSlotIndex(int gemType) => Array.IndexOf(GemTypes, gemType);

    /// <summary>What the empty slots of all bags show, for a window that prepares its pictures.</summary>
    public static IEnumerable<string> SlotKinds => SkinSlots.Concat(GearSlots).Distinct().Select(ItemModelTable.SlotName).Concat(GemTypes.Select(GemTypeName));

    static int[] SlotsOf(int kind) => kind == 1 || kind == 2 ? SkinSlots : GearSlots;

    /// <summary>EquipSlotBag::vfunc_15 (equipslot.cpp:478): StringFormat("{0}.{1}", bag, the equip slot); GemSlotBag "%s.%d" of
    /// the index. (The equip slot is written as its number here; the movie only passes the names back.)</summary>
    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == EquipBagName && equipBagRecord != null ? SlotsOf(equipBagKind).Select(s => EquipBagName + "." + s.ToString(CultureInfo.InvariantCulture))
        : bag == GemBagName && gemBagRecord != null ? Enumerable.Range(0, GemTypes.Length).Select(i => GemBagName + "." + i.ToString(CultureInfo.InvariantCulture))
        : Array.Empty<string>();

    /// <summary>The record's equipment layer maps (<see cref="WornEquipment.Layers"/>), kept for the record.</summary>
    Dictionary<int, Item>[] EquipMaps(PcInfo r)
    {
        if (r?.Equips == null) return null;
        if (ReferenceEquals(r, mapsRecord)) return maps;
        var m = WornEquipment.Layers(r, Model.Tables.Items);
        mapsRecord = r; maps = m;
        return m;
    }

    /// <summary>PCInfo::GetEquipItemByKind (pcinfo.cpp:155): kind 0 / 1 / 2 the layer map, else none.</summary>
    Item EquipItemByKind(PcInfo r, int kind, int slot) =>
        kind is >= 0 and <= 2 && EquipMaps(r) is { } m && m[kind].TryGetValue(slot, out var it) ? it : null;

    /// <summary>CItemData::FUN_14053d460 (<see cref="WornEquipment.IsTwoHanded"/>).</summary>
    bool TwoHanded(ItemData d) => WornEquipment.IsTwoHanded(d, Model.Tables.ItemModels);
    /// <summary>CItemData::FUN_14053d2b0 (itemdata.cpp:848): equip subtype 0x16 (a suit over the pants).</summary>
    static bool Suit(ItemData d) => d.EquipSubtype == 0x16;

    /// <summary>EquipSlot::FUN_14120ce90 (equipslot.cpp:294): the slot's item; an empty LH shows a two-handed RH item, an empty
    /// PA a suit CL item.</summary>
    Item EquipSlotItem(PcInfo r, int kind, int slot)
    {
        var it = EquipItemByKind(r, kind, slot);
        if (it != null) return it;
        if (slot == 4) { it = EquipItemByKind(r, kind, 5); return it != null && TwoHanded(it.Data) ? it : null; }
        if (slot == 9) { it = EquipItemByKind(r, kind, 8); return it != null && Suit(it.Data) ? it : null; }
        return null;
    }

    /// <summary>
    /// EquipSlot::vfunc_9 (@0x14120cd40) / GemSlot::vfunc_9 (@0x14126e080): the bound slot's m_strSlotType is its equip slot's
    /// name (FUN_1405451e0) / gem type's name, which EquipSlot.setSlotType / setSlotBg read for the empty slot's frame and
    /// silhouette (UIMyInfoDialog_slotbg_&lt;type&gt;); without it the slot keeps its instance name and shows neither.
    /// </summary>
    public override void OnBindData(string name, object data)
    {
        if (SlotKind(name) is { } type) Host.Set(data, "m_strSlotType", type);
    }

    /// <summary>The name an empty slot's picture has; null for a binding that is not a slot of this window.</summary>
    string SlotKind(string name)
    {
        if (name.StartsWith(EquipBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(EquipBagName.Length + 1), out int slot))
            return ItemModelTable.SlotName(slot);
        if (name.StartsWith(GemBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(GemBagName.Length + 1), out int index)
            && index >= 0 && index < GemTypes.Length)
            return GemTypeName(GemTypes[index]);
        return null;
    }

    /// <summary>What a slot shows, written into <paramref name="members"/> (emptied first); false for an empty slot.</summary>
    public bool SlotMembers(string name, List<(string, object)> members)
    {
        members.Clear();
        if (name.StartsWith(EquipBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(EquipBagName.Length + 1), out int slot))
            return EquipMembers(slot, members);
        return name.StartsWith(GemBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(GemBagName.Length + 1), out int index)
            && GemMembers(index, members);
    }

    /// <summary>The item in an equipment or badge slot, null for none.</summary>
    public Item ShownItem(string name) => WornSlot(name)?.Item
        ?? (name.StartsWith(GemBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(GemBagName.Length + 1), out int index) ? GemSlotItem(index) : null);

    /// <summary>The item in an equipment or badge slot (its uid), 0 for none.</summary>
    public long ItemIn(string name)
    {
        if (WornSlot(name) is { } worn) return worn.Item.Uid;
        return IndexIn(GemBagName, name) is >= 0 and var index ? GemSlotItem(index)?.Uid ?? 0 : 0;
    }

    void PushSlot(string name)
    {
        if (Native != null) Native.SlotChanged(name);
        else Host.Push(name);
    }

    /// <summary>
    /// EquipSlot::vfunc_8 (@0x14120cae0) / GemSlot::vfunc_8 (gemslot.cpp:264) for the bags' names; other names go to the base.
    /// </summary>
    public override object GetBinding(string name)
    {
        if (name.StartsWith(EquipBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(EquipBagName.Length + 1), out int slot))
            return EquipBinding(slot);
        if (name.StartsWith(GemBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(GemBagName.Length + 1), out int index))
            return GemBinding(index);
        return base.GetBinding(name);
    }

    /// <summary>
    /// EquipSlot::vfunc_8: null without a record, a local player or an item; else ASSlot::SetEquipItem with flags 0x49 (| 4
    /// for the local record): FUN_1409c3860, then itemBothEquip (asitemslot.cpp:1386: a skin item with a layer-0 item at its
    /// slot, or another item with a layer-1 one; read from the record's maps here, the local player's equipment in the
    /// client); grayColor for a two-handed item in LH or a suit in PA; disable for the local record's layer-2 slots while the
    /// title layer is not active. Ours: another player's items have the no-drag flag 0x400; the client lets them be dragged onto
    /// the own bag, where they take off or change the own ones.
    /// </summary>
    object EquipBinding(int slot)
    {
        var o = new List<(string, object)>();
        return EquipMembers(slot, o) ? Host.Obj(o.ToArray()) : null;
    }

    bool EquipMembers(int slot, List<(string, object)> o)
    {
        var r = equipBagRecord;
        if (r == null || Model == null || !Model.HasLocalPlayer) return false;
        var item = EquipSlotItem(r, equipBagKind, slot);
        if (item == null) return false;
        int flags = 0x49 | (r.IsLocal ? 4 : 0x400);
        if (!ItemSlot.Build(o, item, true, flags, Model, Model.ItemSlotSources)) return false;
        var m = EquipMaps(r);
        bool both = item.Data.HasSkinType ? m[0].ContainsKey(slot) : m[1].ContainsKey(slot);
        o.Add(("itemBothEquip", both ? 1 : 0));
        if (slot == 4 && TwoHanded(item.Data)) o.Add(("grayColor", 1));
        else if (slot == 9 && Suit(item.Data)) o.Add(("grayColor", 1));
        if (r.IsLocal && equipBagKind == 2 && !CodiLayerActive(r)) o.Add(("disable", 1));
        return true;
    }

    /// <summary>
    /// Ours: a UGC item icon arrived (UIUGCEventDispatcher::OnItemIcon, CUgcDownloadItemIcon::ProcessResult, ugcmanager_2.cpp:609).
    /// The client's equip slots do not listen (the icon of an item is fetched when it is read, ahead of the window); here the
    /// shown equip slot whose item's look has that icon (<see cref="UgcProductIcons.IconOf"/>) is pushed again, so CItem::GetIconPath
    /// draws the design.
    /// </summary>
    public void RefreshUgcIcon(int kind, string iconKey)
    {
        var r = equipBagRecord;
        if (r == null || IsClosed || Model == null || string.IsNullOrEmpty(iconKey)) return;
        foreach (int s in SlotsOf(equipBagKind))
            if (EquipSlotItem(r, equipBagKind, s)?.Record is { HasUgc: true } rec && UgcProductIcons.IconOf(rec.Ugc) == (kind, iconKey))
                PushSlot(EquipBagName + "." + s.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>CEquipmentSlotLayerInfo::IsActive (m_bActive = !FUN_1411df700, equipment.cpp:401): not active while the layer is
    /// featured (kind 2, feature 0x8e) and never started or ended.</summary>
    bool CodiLayerActive(PcInfo r)
    {
        if (!Feature(0x8e)) return true;
        if (r.CodiStart == 0) return false;
        return !(r.CodiEnd > 0 && (ServerTime?.Invoke() ?? 0) >= r.CodiEnd);
    }

    /// <summary>IsValidGemType (unit_1402226b0_featureenumhelpers.cpp:219): 1, 3, 4 always, the others by their feature.</summary>
    bool IsValidGemType(int type) => type switch
    {
        1 or 3 or 4 => true,
        5 => Feature(0x67), 6 => Feature(0x68), 2 => Feature(0x66), 7 => Feature(0x69), 8 => Feature(0x6a),
        9 => Feature(0x9d), 10 => Feature(0x6b), 11 => Feature(0x6c), 12 => Feature(0x6d),
        _ => false,
    };

    /// <summary>
    /// GemSlot::vfunc_8: null without a record or a local player, or for a valid gem type without an item; else "lock" (not a
    /// valid gem type) and, for a gem item (PCInfo::FindItemByGemType, pcinfo.cpp:113: the first with that gem type),
    /// FUN_1409c3860 with flags 0x49 (| 4 for the local record, | 0x400 for another as in <see cref="EquipBinding"/>), "config" (the local record and subtype 1) and "gemSystem".
    /// </summary>
    object GemBinding(int index)
    {
        var o = new List<(string, object)>();
        return GemMembers(index, o) ? Host.Obj(o.ToArray()) : null;
    }

    bool GemMembers(int index, List<(string, object)> o)
    {
        var r = gemBagRecord;
        if (r == null || Model == null || !Model.HasLocalPlayer || (uint)index >= GemTypes.Length) return false;
        int type = GemTypes[index];
        bool locked = !IsValidGemType(type);
        var e = r.Gems?.FirstOrDefault(g => g.GemType == type);
        var item = e != null ? InventoryController.ToItem(e, Model.Tables.Items) : null;
        if (!locked && item == null) return false;
        o.Add(("lock", locked));
        if (item != null && item.Data.IsGemItem)
        {
            int flags = 0x49 | (r.IsLocal ? 4 : 0x400);
            if (ItemSlot.Build(o, item, true, flags, Model, Model.ItemSlotSources))
            {
                o.Add(("config", r.IsLocal && item.Data.GemSubtype == 1));
                o.Add(("gemSystem", (int)e.GemType));
            }
        }
        return true;
    }

    /// <summary>
    /// The slots' ITooltip::vfunc_0 through NotifyDragSlot::GetSlotTooltip: another name goes to the shared binding table (the base); an
    /// empty object when the slot gives none (GetSlotTooltip makes the object before asking the slot).
    /// </summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name.StartsWith(EquipBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(EquipBagName.Length + 1), out int slot)
            && equipBagRecord != null && SlotsOf(equipBagKind).Contains(slot))
            return EquipTooltip(slot) ?? new AsTooltip();
        if (name.StartsWith(GemBagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(GemBagName.Length + 1), out int index)
            && gemBagRecord != null && (uint)index < GemTypes.Length)
            return GemTooltip(index) ?? new AsTooltip();
        return base.GetSlotTooltip(name);
    }

    /// <summary>ASTooltip(the local player, 0x200 for the own record (PCInfo m_3c0) else 0x100, 2). The owner's character
    /// id and name are the record's when it is the local player's; otherwise not known here (the binding's own name).</summary>
    ItemTooltip NewItemTooltip(PcInfo r) => new(Model, r.IsLocal ? 0x200 : 0x100) { Owner = r.IsLocal ? (r.CharacterId, r.Name) : null, Localize = Localize };

    /// <summary>
    /// EquipSlot::vfunc_0 (equipslot.cpp:208): none without a record or a local player; ASTooltip(player, 0x200 for the own
    /// record (PCInfo m_3c0) else 0x100, 2) over FUN_14120ce90's item; when it fills, SetEnablePuton(GetStringCommon(0x752)).
    /// Then, the slot being enabled (MS2DragSlot::IsEnabled; EquipSlot's ctor sets it, equipslot.cpp:112), SetEnablePreview.
    /// </summary>
    AsTooltip EquipTooltip(int slot)
    {
        var r = equipBagRecord;
        if (r == null || !Model.HasLocalPlayer) return null;
        var tip = NewItemTooltip(r);
        var item = EquipSlotItem(r, equipBagKind, slot);
        if (!tip.Fill(item)) return null;
        tip.SetEnablePuton(Common("s_msg_rclick_putoff_equip"));                  // 0x752
        tip.SetEnablePreview(item);
        return tip.Data;
    }

    /// <summary>
    /// GemSlot::vfunc_0 (gemslot.cpp:227): none without a record, a local player or for a gem type that is not valid; a
    /// gem item: ASTooltip(player, 0x200 own / 0x100, 2) and, when it fills, SetEnablePuton(vfunc_22), the base
    /// DragSlot::vfunc_22's "" (dragslot.cpp:142); no item: the text tooltip "$s_tooltip_myinfo_gem_" + Name_140219b10(type) (commonenum.cpp:625),
    /// align 3.
    /// </summary>
    AsTooltip GemTooltip(int index)
    {
        var r = gemBagRecord;
        if (r == null || !Model.HasLocalPlayer) return null;
        int type = GemTypes[index];
        if (!IsValidGemType(type)) return null;
        var e = r.Gems?.FirstOrDefault(g => g.GemType == type);
        var item = e != null ? InventoryController.ToItem(e, Model.Tables.Items) : null;
        if (item != null)
        {
            var tip = NewItemTooltip(r);
            if (!tip.Fill(item)) return null;
            tip.SetEnablePuton("");
            return tip.Data;
        }
        var text = AsTooltip.Text("$s_tooltip_myinfo_gem_" + GemTypeName(type));
        text?.SetTooltipAlign(3);
        return text;
    }

    /// <summary>Name_140219b10 (commonenum.cpp:625): the gem type's name.</summary>
    static string GemTypeName(int type) => type switch
    {
        1 => "trans", 2 => "dmgFont", 3 => "chatBalloon", 4 => "nameTag", 5 => "tomb", 6 => "swim", 7 => "charEffect",
        8 => "fishing", 9 => "autoMastery", 10 => "effect", 0xb => "petSkin", 0xc => "meta", _ => "",
    };

    /// <summary>The bag name last given to equipBagID.</summary>
    public string ShownBag { get; private set; }

    /// <summary>UIMyInfoDialog::vfunc_90 (@0x141a5b3b0): the base's (m_nTab, vfunc_88); the codi tab (3) checks its period
    /// (FUN_141a5c410) and shows it (FUN_141a5b6c0); another tab empties m_equip.m_period.</summary>
    void ChangeTab(int t)
    {
        if (PcInfoDialog)                                                   // UIPCInfoDialog::vfunc_90 (@0x141333000)
        {
            if (Host.Entity == null) return;
            tab = t;
            Bag(tab);
            return;
        }
        int old = tab;
        tab = t;
        Bag(tab);
        if (t == 3) { CodiTabCheck(old, t); CodiPeriod(); }
        else PeriodText("");
    }

    /// <summary>The message box key of FUN_141a5c410 (GetStringCommonByKey).</summary>
    public const string CodiTabNotActiveKey = "s_char_info_changetab_not_active_codi_tab";

    /// <summary>FUN_141a5c410 (@0x141a5c410): the title layer's period state 0 or 4 shows a type-0 box (FUN_140d73f20, shown
    /// by FUN_140d73c60) answered by OnCodiTabChangeAnswer with the tab before.</summary>
    void CodiTabCheck(int before, int t)
    {
        if (t != 3 || info == null) return;
        int state = info.GetCodiPeriodState(Feature(0x8e), ServerTime?.Invoke() ?? 0);
        if (state != 0 && state != 4) return;
        var box = MessageBoxQueue.CreateWithCallback(MessageBoxData.CommonByKey(CodiTabNotActiveKey) ?? "", 0, (button, _) => OnCodiTabChangeAnswer(button, before));
        ShowBox(box);
    }

    /// <summary>OnCodiTabChangeAnswer (@0x141a5c640): OK (0) puts m_tab back on the tab before (its value as the button
    /// index, as the client does) when the record has no layer-2 items (m_mapEquip2 empty).</summary>
    bool OnCodiTabChangeAnswer(int button, int before)
    {
        if (button != 0) return true;
        if (Host.Entity == null || before == tab || info == null || info.CodiItems != 0) return true;
        if (Native != null) Native.SelectTab(before);
        else if (Child("m_tab") is { } bar) Host.Set(bar, "selectedIndex", before);
        return true;
    }

    /// <summary>CodiAvatarRefresh: host hook to re-dress the character window's 3D avatar when the active codi tab
    /// changes (UIMyInfoDialog::OnActiveMyCodiTabNotify @0x141a5c1a0, uimyinfodialog.cpp:1030).</summary>
    public Action CodiAvatarRefresh;

    /// <summary>UIMyInfoDialog::OnActiveMyCodiTabNotify (@0x141a5c1a0, uimyinfodialog.cpp:1030): updates the codi tab
    /// period label (FUN_141a5b6c0) and refreshes the paper-doll avatar.</summary>
    public void OnActiveMyCodiTabNotify()
    {
        if (IsClosed || Host?.Entity == null) return;
        CodiPeriod();
        CodiAvatarRefresh?.Invoke();
    }

    /// <summary>UIMyInfoDialog::FUN_141a5c220 (@0x141a5c220, uimyinfodialog.cpp:1037): updates the codi tab state and
    /// refreshes the paper-doll avatar when the codi tab period expires or activates.</summary>
    public void OnActiveCodiTabChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (tab == 3) CodiPeriod();
        CodiAvatarRefresh?.Invoke();
    }

    /// <summary>FUN_141a5b6c0 (@0x141a5b6c0) for the codi tab: state 1 "s_char_info_codi_tab_period_fmt" of the time left
    /// (days / hours / minutes, or "s_item_word_s_shortly"), state 3 "s_char_info_codi_tab_expired", else empty, as
    /// m_equip.m_period's html text. In state 1 it is written again when the shown unit runs out (m_268 / m_274,
    /// <see cref="CodiPeriodWait"/>).</summary>
    void CodiPeriod()
    {
        if (Host.Entity == null || tab != 3 || info == null) return;
        long now = ServerTime?.Invoke() ?? 0;
        string text = "";
        codiWaitMs = 0; codiSinceMs = -1;
        switch (info.GetCodiPeriodState(Feature(0x8e), now))
        {
            case 1:
                if (now < info.CodiEnd)
                {
                    var left = TimeSpan.FromSeconds(info.CodiEnd - now);
                    string remain = left.Days > 0 ? Format(Common("s_item_word_d"), left.Days)
                        : left.Hours > 0 ? Format(Common("s_item_word_h"), left.Hours)
                        : left.Minutes > 0 ? Format(Common("s_item_word_m"), left.Minutes)
                        : Common("s_item_word_s_shortly");
                    text = Format(Common("s_char_info_codi_tab_period_fmt"), remain);
                    codiWaitMs = CodiPeriodWait(left);
                }
                break;
            case 3: text = Common("s_char_info_codi_tab_expired"); break;
        }
        PeriodText(text, true);
    }

    /// <summary>m_274 and m_268: the wait until the period text is written again (0 none) and the tick it runs from (-1: the next
    /// <see cref="Process"/>).</summary>
    long codiWaitMs, codiSinceMs = -1;

    /// <summary>FUN_141a5b6c0's m_274 (uimyinfodialog.cpp:941-967) in ms: the part of the time left below the shown unit, but only its
    /// largest unit: days shown, the hours, else the minutes, else the seconds; hours shown, the minutes, else the seconds; else the
    /// seconds; a second when that is 0.</summary>
    public static long CodiPeriodWait(TimeSpan left)
    {
        long s = left.Days > 0 && left.Hours > 0 ? left.Hours * 3600L
            : (left.Days > 0 || left.Hours > 0) && left.Minutes > 0 ? left.Minutes * 60L
            : left.Seconds;
        return s == 0 ? 1000 : s * 1000;
    }

    /// <summary>UIMyInfoDialog::vfunc_15 (uimyinfodialog.cpp:367): the wait is over, FUN_141a5b6c0 again.</summary>
    void TickCodiPeriod(long nowMs)
    {
        if (codiWaitMs == 0) return;
        if (codiSinceMs < 0) codiSinceMs = nowMs;
        else if (nowMs - codiSinceMs >= codiWaitMs) CodiPeriod();
    }

    /// <summary>UIMyInfoDialog::vfunc_dl_3 (@0x141a5a320, uimyinfodialog.cpp:614-636): a bag item starts dragging; the movie's
    /// onDragStart gets "gem" for a gem (type 7), else the name of the item model's first slot, and lights the slots it fits.
    /// Only the own window listens (:307).</summary>
    public void OnInventoryDragStart(Items.Item item)
    {
        if (DragKind(item) is not { } kind) return;
        if (Native != null) Native.SetDragKind(kind); else Host.Invoke(Host.Entity, "onDragStart", kind);
    }

    /// <summary>The kind <see cref="OnInventoryDragStart"/> gives the movie; null when nothing listens or no item is held.</summary>
    public string DragKind(Items.Item item)
    {
        if (PcInfoDialog || IsClosed || Host?.Entity == null || item?.Data == null) return null;
        return item.Data.IsGemItem ? "gem"
            : Items.ItemModelTable.SlotName(Model.Tables.ItemModels.Get(item.Data.ItemPreset)?.FirstSlotType ?? 0);
    }

    /// <summary>UIMyInfoDialog::vfunc_dl_4 (@0x141a5a4e0, uimyinfodialog.cpp:639-644): the drag's end, onDragEnd.</summary>
    public void OnInventoryDragEnd()
    {
        if (Native != null) { Native.SetDragKind(null); return; }           // also when it closed during the drag
        if (PcInfoDialog || IsClosed || Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "onDragEnd");
    }

    /// <summary>m_258: m_equip's m_period (SetTextHTMLW for the period, SetTextW("") on another tab).</summary>
    void PeriodText(string text, bool html = false)
    {
        if (Host.Entity == null) return;
        if (Native != null) { Native.SetPeriod(text); return; }
        if (Child("m_equip") is not AsDisplayObject equip || Host.FindNamed("m_period", equip) is not { } period) return;
        Host.Set(period, html ? "htmlText" : "text", text);
    }

    /// <summary>FUN_140d73c60: the box goes to the message box queue.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>GetServerTime (seconds).</summary>
    public Func<long> ServerTime;

    // ---- the motto ---------------------------------------------------------------------------------------------------

    /// <summary>The motto box's tag (OnChangeTodayMemo's CreateMessageBox, uimyinfodialog.cpp:696).</summary>
    public const string TodayMemoTag = "changeTodayMemo";
    /// <summary>SetInput's character limit for the motto (0x14).</summary>
    public const int TodayMemoMaxLength = 0x14;
    /// <summary>The local player's motto (PC::GetName of MyPC: m_strName1030, the motto); null takes the record's.</summary>
    public Func<string> OwnMotto;
    /// <summary>CBanTextChecker::FUN_1402260c0 (CheckTypes(0xd8, true), commonstringtable.cpp:952): null when the motto passes,
    /// else the message. The client skips the check without a checker; so does a null here.</summary>
    public Func<string, string> CheckMotto;
    /// <summary>The last motto sent, for checks.</summary>
    public string SentMotto { get; private set; }

    /// <summary>
    /// OnChangeTodayMemo (@0x141a5a750, uimyinfodialog.cpp:691): with a local player, a type 5 box of common string 0x301
    /// tagged <see cref="TodayMemoTag"/> with this as its listener, SetInput(0, the own motto, 0x14, 0, 0), queued
    /// (FUN_140d73c60).
    /// </summary>
    /// <remarks>In streamer mode the box opens empty, and an empty answer keeps the motto.</remarks>
    public void ChangeTodayMemo()
    {
        if (Model == null || !Model.HasLocalPlayer) return;
        var box = MessageBoxQueue.Create(5, MessageBoxData.Common(0x301), this, TodayMemoTag);
        string motto = StoredMotto();
        hiddenMotto = IsStreamerMode && motto.Length > 0;
        box.SetInput(0, hiddenMotto ? "" : motto, TodayMemoMaxLength, 0, 0);
        ShowBox(box);
    }

    string StoredMotto() => OwnMotto?.Invoke() ?? info?.Motto ?? "";

    /// <summary>
    /// UIPCInfoDialog::OnMessage (@0x14132e4d0, uipcinfodialog.cpp:628): a box's answer closes the box (FUN_14151f200); a yes
    /// whose tag splits on "," into exactly two parts (FUN_14028cb70) with <see cref="TodayMemoTag"/> first takes the second
    /// as the motto. A motto the checker refuses shows its message in a plain box; else MyInfo u8 0 with the motto is sent.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        MessageBoxQueue.Next();
        if (button != 0) return true;
        var parts = (tag ?? "").Split(',');
        if (parts.Length != 2 || parts[0] != TodayMemoTag) return true;
        string memo = parts[1].Length == 0 && hiddenMotto ? StoredMotto() : parts[1];
        if (CheckMotto?.Invoke(memo) is { } refused)
        {
            ShowBox(MessageBoxQueue.Create(0, refused, this, ""));
            return true;
        }
        SentMotto = memo;
        Send?.Invoke(new MyInfoMottoRequest(memo));
        return true;
    }

    /// <summary>vfunc_99 (UIMyInfoDialog @0x141a5b690 -> UIPCInfoDialog @0x141333bb0, uipcinfodialog.cpp:1289), from OnMyInfo's
    /// result 0: setTodayMemo(motto, the record's local flag) while the record is set; the record itself is not changed.</summary>
    public void TodayMemoChanged(string memo)
    {
        if (info == null || Host?.Entity == null) return;
        ShowMemo(memo);
    }

    // ---- vfunc_28: the movie's calls -------------------------------------------------------------------------------

    /// <summary>
    /// UIMyInfoDialog::vfunc_28 (@0x141a595a0) after UIPCInfoDialog's (@0x14132e890). The callbacks that return 1 there do here;
    /// those that fall through to the avatar's vfunc_27 return false.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        int Arg(int i) => args.Length > i ? (int)Rt.ToNumber(args[i]) : 0;
        if (PcInfoDialog)
        {
            switch (name.ToLowerInvariant())                                   // UIPCInfoDialog::vfunc_28 alone
            {
                case "onremoveslot": return true;
                case "onchangetab": if (args.Length > 0) ChangeTab(Arg(0)); break;
                case "ondetailinfo": Stats(); return true;
                case "onaddstatpoint": return true;                             // vfunc_91 is empty
                case "onresetstatpoint": return true;                           // vfunc_93 returns 0: no box
                case "onclickmynews": Button?.Invoke(name); return true;        // m_myNews's click handler (OnClickMyNews)
                case "notifyslotuse": return SlotUse(args);
            }
            return Avatar?.OnCallback(name, args) == true;
        }
        switch (name.ToLowerInvariant())
        {
            case "onremoveslot": return true;                                       // vfunc_89: the bags dropped
            case "onchangetab":                                                     // not returned as handled
                if (args.Length > 0) ChangeTab(Arg(0));
                return false;
            case "ondetailinfo": Stats(); return true;
            case "onaddstatpoint":                                                  // UIPCInfoDialog::vfunc_28 (uipcinfodialog.cpp:697)
                if (args.Length > 0) AddStatPoint(Arg(0) - 1);
                return true;
            case "onresetstatpoint": ResetStatPointsBox(); return true;             // (uipcinfodialog.cpp:706)
            case "onaddstatpointrepeat":                                            // (uimyinfodialog.cpp:421)
                if (args.Length > 0) AddStatPointRepeat(Arg(0) - 1);
                break;
            case "onaddstatpointstop":                                              // (uimyinfodialog.cpp:429)
                holdRefused = false;
                if (args.Length > 0) SendHeldPoints(Arg(0) - 1);
                break;
            case "onchangeprofile":                                                 // CUgcManager::OpenProfileUpload
                Button?.Invoke(name); return true;
            case "onchangetodaymemo": ChangeTodayMemo(); return true;               // (uimyinfodialog.cpp:381)
            case "onconfig":                                                        // (uimyinfodialog.cpp:386)
                if (args.Length > 0) OnConfig(Arg(0));
                return false;
            case "ontitlechange":                                                   // (uimyinfodialog.cpp:394-400): PopUInt
                if (args.Length > 0) OnTitleChange((int)(uint)Rt.ToNumber(args[0]));
                return false;
            case "onscreenshot":
                Button?.Invoke(name); return false;
            case "onsymbolclick": ToggleDialog?.Invoke(0x4ed5); return false;
            case "onwedding": ToggleDialog?.Invoke(0x4f8c); return false;
            case "onclickmynews": Button?.Invoke(name); return true;
            case "notifyslotuse": return SlotUse(args);
        }
        return Avatar?.OnCallback(name, args) == true;                          // m_spAvatar->vfunc_27
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse (notifydragslot.cpp:33) for a slot of the equip bag: the button is the second argument (0
    /// without one). Button 0 is EquipSlot::vfunc_13 (equipslot.cpp:116), nothing. Button 1: MS2DragSlot::vfunc_19 (the slot
    /// is enabled, EquipSlot's ctor, equipslot.cpp:112) with action 0x49406 held calls MS2DragSlot::vfunc_16 (@0x140a7bbd0,
    /// ms2dragslot.cpp:46-56: ItemPreviewMgr::OpenPreview(item, 0) when IsHudOn), else <see cref="Unequip"/>. A gem bag slot
    /// (GemSlot, gemslot.cpp:104, m_bEnabled stays 0): button 1 always runs GemSlot::vfunc_14: for the local record
    /// (FUN_140dba1c0) its gem (vfunc_25), <see cref="UnequipGem"/>. The client guards none against a repeat.
    /// </summary>
    bool SlotUse(object[] args)
    {
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (args.Length > 0 && args[0] is string n && n.StartsWith(EquipBagName + ".", StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(EquipBagName.Length + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
        {
            if (button != 1) return true;
            if (ActionKeyDown(0x49406))
            {
                if (PreviewItem != null)
                {
                    if (equipBagRecord != null && EquipSlotItem(equipBagRecord, equipBagKind, slot) is { } pv && IsPreviewHudOn())
                        PreviewItem(pv);
                }
                else Button?.Invoke("notifySlotUse");
                return true;
            }
            Unequip(slot);
            return true;
        }
        if (args.Length > 0 && args[0] is string g && GemIndexOf(g) is int index and >= 0)
        {
            if (button != 1) return true;
            if (gemBagRecord is { IsLocal: true } && GemSlotItem(index) is { } gem) UnequipGem(gem);    // GemSlot::vfunc_14, gemslot.cpp:145
            return true;
        }
        Button?.Invoke("notifySlotUse");
        return true;
    }

    /// <summary>The common string ids the unequip shows (commonstringtable.cpp:1684, :1824).</summary>
    public const string PutOffErrorKey = "s_item_err_putoff", InventoryFullKey = "s_err_inventory";

    /// <summary>g_ItemFunctionFlags (0x142d568c0, read by CItem::HasAnyEquipSlotOf, item.cpp:1373): the model group types of a
    /// worn part that cannot be taken off.</summary>
    internal static readonly int[] FixedPartGroups = { 1, 2, 3, 18 };

    /// <summary>
    /// EquipSlot::vfunc_14 (equipslot.cpp:121): the slot's item (vfunc_25, <see cref="EquipSlotItem"/>), none: nothing; else
    /// Unk_Inventory::RequestUnequipItem (inventory.cpp:1278): while the guide restricts taking items off (IsRestricted(5),
    /// :1279): notice 2185 (<see cref="Guide.GuideManager.ItemPutOnOffNotice"/>); no local player, nothing; the local player's worn item of the uid
    /// (PC::FUN_141655b80), none (a record not the local player's): nothing; CItem::HasAnyEquipSlotOf (a model group of
    /// <see cref="FixedPartGroups"/>): box 207 (FUN_140d73bc0: ShowMessageBox(GetStringCommon(207), 0)); FUN_140a655b0
    /// (:1563): no empty cell in the item's tab (<see cref="Ms2.Net.Packets.InventoryView.HasEmptyCell"/>): system notice 67.
    /// Then the unequip request: nothing is taken off here, the server's equip packets do. A dead local player (IsDead, :1282)
    /// gets box 66 (<see cref="DeadKey"/>) before the item is looked up; FUN_140a655b0's own dead check (:1568) is then never
    /// reached.
    /// The request is followed by the item's material sound (<see cref="ItemSound"/>, :1295-1299); no empty cell plays the bag
    /// warning (<see cref="InventoryController.BagWarningSound"/>, PlaySystemSound(DAT_143ab78e8) after notice 67).
    /// </summary>
    void Unequip(int slot)
    {
        var r = equipBagRecord;
        if (r == null || Model == null) return;
        if (EquipSlotItem(r, equipBagKind, slot) is { } item) RequestUnequip(item);
    }

    /// <summary>Unk_Inventory::RequestUnequipItem's part after the slot (see <see cref="Unequip"/>) for a worn item of the shown
    /// equip bag's record. Another player's record: nothing, also none of the notices the client shows before it looks.</summary>
    public void RequestUnequip(Item item)
    {
        if (item == null || equipBagRecord is not { IsLocal: true } || Model == null) return;
        if (Guide.GuideManager.Current?.IsRestricted(Guide.GuideLimit.ItemPutOff) == true)
        { SystemNotice?.Invoke(Guide.GuideManager.ItemPutOnOffNotice); return; }
        if (!Model.HasLocalPlayer) return;
        if (LocalPlayerDead()) { ShowCommonBox(DeadKey); return; }       // inventory.cpp:1282
        if (Inventory == null) return;
        var model = Model.Tables.ItemModels.Get(item.Data.ItemPreset);
        if (model != null && FixedPartGroups.Any(model.HasSlotType))
        {
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(PutOffErrorKey) ?? "", null, ""));
            return;
        }
        if (!Inventory.HasEmptyCell(Inventory.TabOfItem(item.Data.Id)))
        { SystemNotice?.Invoke(InventoryFullKey); WarningSound?.Invoke(InventoryController.BagWarningSound); return; }
        Inventory.RequestUnequip?.Invoke(item.Uid);
        ItemSound?.Invoke(item);
    }

    /// <summary>The equip bag slot of a binding name (EquipSlot, FUN_14120d560): its item (vfunc_25), that item's equip slot
    /// (CItem m_68, the record's slot) and the bag's kind (m_nKind); null for another name or an empty slot.</summary>
    public (Item Item, int Slot, int Kind)? WornSlot(string name)
    {
        if (equipBagRecord == null || Model == null || IndexIn(EquipBagName, name) is not (>= 0 and var slot)) return null;
        var item = EquipSlotItem(equipBagRecord, equipBagKind, slot);
        return item == null ? null : (item, (int)(item.Record?.Slot ?? 0), equipBagKind);
    }

    /// <summary>What a drop takes from the slot: nothing of another player's.</summary>
    (Item Item, int Slot, int Kind)? IEquipSlotOwner.WornSlot(string name) => equipBagRecord is { IsLocal: true } ? WornSlot(name) : null;

    // ---- the drag slots (EquipSlot, GemSlot), through NotifyDragSlot -----------------------------------------------

    /// <summary>A slot of the shown equip bag (an EquipSlot).</summary>
    public bool IsEquipSlot(string name) => GetBagSlotBindings(EquipBagName).Contains(name);

    /// <summary>The equip bag's slots (EquipSlot) and the gem bag's (GemSlot).</summary>
    public bool IsDragSlot(string name) => IsEquipSlot(name) || GetBagSlotBindings(GemBagName).Contains(name);

    /// <summary>EquipSlot::vfunc_20 (@0x14120c5e0, equipslot.cpp:186) and GemSlot::vfunc_20 (@0x14126d500, gemslot.cpp:164): the
    /// material sound of the slot's item (vfunc_25); none for an empty slot.</summary>
    public void SlotDragStarted(string name) => PlaySlotSound(name);

    /// <summary>EquipSlot::vfunc_21 (@0x14120c750, :197) and GemSlot::vfunc_21 (@0x14126d670, :175): the sound again.</summary>
    public void SlotDragDone(string name) => PlaySlotSound(name);

    void PlaySlotSound(string name)
    {
        var item = GemIndexOf(name) is int gem and >= 0 ? GemSlotItem(gem) : WornSlot(name)?.Item;
        if (item != null) ItemSound?.Invoke(item);
    }

    /// <summary>DragSlot::vfunc_10: the slot pushed again.</summary>
    public void RefreshSlot(string name) { if (IsDragSlot(name)) PushSlot(name); }

    /// <summary>
    /// The destination's vfunc_18. An equip slot: <see cref="DroppedOnEquipSlot"/>; a gem slot: <see cref="DroppedOnGemSlot"/>.
    /// Both end with the source's vfunc_10 (pushed again: nothing is worn until the server's equip packets say so), except a
    /// gem slot without a local player.
    /// </summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsEquipSlot(name)) DroppedOnEquipSlot(int.Parse(name.AsSpan(EquipBagName.Length + 1), NumberStyles.Integer, CultureInfo.InvariantCulture), source, sourceOwner);
        else if (GetBagSlotBindings(GemBagName).Contains(name))
        {
            if (!DroppedOnGemSlot(int.Parse(name.AsSpan(GemBagName.Length + 1), NumberStyles.Integer, CultureInfo.InvariantCulture), source, sourceOwner)) return;
        }
        sourceOwner.RefreshSlot(source);
    }

    /// <summary>
    /// EquipSlot::vfunc_18 (equipslot.cpp:151). A bag slot (InvenSlot, <see cref="IInvenSlotOwner"/>): FindItemByUid of its
    /// item uid; found and <see cref="CanPutOn"/>: RequestEquipItem(item, m_nSlot, m_nKind, 0). Another equip slot
    /// (FUN_14120d560): its item (vfunc_25) and this slot's; when <see cref="CanSwapEquippedItems"/> over this bag's record
    /// (m_spPC): the swap request (ItemEquip mode 2: the dragged item's uid, this slot). Any other source: nothing. Another
    /// player's slot takes nothing (the client swaps there too).
    /// </summary>
    void DroppedOnEquipSlot(int slot, string source, IDragSlotOwner sourceOwner)
    {
        var r = equipBagRecord;
        if (r is not { IsLocal: true } || Model == null) return;
        if (sourceOwner is IInvenSlotOwner bag && bag.InvenSlotUid(source) is long uid)
        {
            if (bag.FindItem(uid) is { } item && CanPutOn(item, slot, bag)) bag.RequestEquipItem(item, slot, equipBagKind);
        }
        else if (sourceOwner is IEquipSlotOwner equips && equips.IsEquipSlot(source))
        {
            var from = equips.WornSlot(source)?.Item;
            var mine = EquipSlotItem(r, equipBagKind, slot);
            if (CanSwapEquippedItems(from, mine, r)) Inventory?.RequestSwapEquip?.Invoke(from.Uid, (byte)slot);
        }
    }

    /// <summary>
    /// EquipSlot::FUN_14120d2e0 (equipslot.cpp:358): not the local record (FUN_14120d1f0: m_spPC and PCInfo m_3c0): false. Kind
    /// 1 or 2 and the item has no skin type (CItem::HasSkin, item.cpp:850): kind 2 box s_item_err_Invalid_slot_codi, else box
    /// 0xd3 (211); false. The item's model (GetModelOrEmpty) without this slot's group type: box 0xd3; false. Then
    /// CanEquipItem(item, m_nSlot, m_nKind) (<see cref="IInvenSlotOwner.CanEquipItem"/>).
    /// </summary>
    bool CanPutOn(Item item, int slot, IInvenSlotOwner bag)
    {
        if (equipBagRecord is not { IsLocal: true }) return false;
        if (equipBagKind is 1 or 2 && !item.Data.HasSkinType)
        {
            ShowCommonBox(equipBagKind == 2 ? InventoryController.InvalidCodiSlotKey : InventoryController.InvalidSlotKey);
            return false;
        }
        if (Model.Tables.ItemModels.Get(item.Data.ItemPreset)?.HasSlotType(slot) != true)
        {
            ShowCommonBox(InventoryController.InvalidSlotKey);
            return false;
        }
        return bag.CanEquipItem(item, slot, equipBagKind);
    }

    /// <summary>The box GetStringCommon(0xd5) (commonstringtable.cpp:1830) shows.</summary>
    public const string SwapHandsKey = "s_item_err_cash_putoff";

    /// <summary>
    /// CanSwapEquippedItems @0x141421230 (unit_1414210f0.cpp:49): no first item, or one that is not equip subtype 0x1f / 0x22
    /// (CItemData::FUN_14053d510, itemdata.cpp:925): false. The record's kind-1 items (GetEquipItemSet1, m_mapEquip1: the
    /// skin layer, PCInfo::GetEquipItemByKind kind 1; exe 0x141421318 / 0x141421339 call 0x140dba790) at slots 4 and 5:
    /// both: each, and the second item when there is one, must be of those subtypes; neither: the second item, when there is
    /// one, must be; only one: box 0xd5; false. Else true.
    /// </summary>
    bool CanSwapEquippedItems(Item first, Item second, PcInfo r)
    {
        static bool Swappable(Item i) => i.Data.EquipSubtype is 0x1f or 0x22;
        if (first == null || !Swappable(first)) return false;
        var four = EquipItemByKind(r, 1, 4);
        var five = EquipItemByKind(r, 1, 5);
        if (four != null && five != null)
        {
            if (!Swappable(four) || !Swappable(five)) return false;
            if (second != null && !Swappable(second)) return false;
        }
        else if (four == null && five == null)
        {
            if (second != null && !Swappable(second)) return false;
        }
        else
        {
            ShowCommonBox(SwapHandsKey);
            return false;
        }
        return true;
    }

    /// <summary>
    /// GemSlot::vfunc_18 (gemslot.cpp:117). The local record (m_spPC, FUN_140dba1c0): no local player: false (no vfunc_10);
    /// a bag slot: FindItemByUid of its item uid; FUN_14126d880 (:194: a gem item, type 7, the local record) and its gem type
    /// (GetGem()->vfunc_1()) this slot's: the worn gem of that type, from the local actor's PCGemEquip
    /// (<see cref="LocalGems"/>, GetLocalPlayer()->GetGemEquip()->GetItemByGemType, :134), gives the slot (its GetSlot,
    /// else -1) and <see cref="EquipGem"/>(item, slot, 0). Else nothing. True: the caller pushes the source again.
    /// </summary>
    bool DroppedOnGemSlot(int index, string source, IDragSlotOwner sourceOwner)
    {
        var r = gemBagRecord;
        if (r == null || !r.IsLocal || (uint)index >= GemTypes.Length) return true;
        if (Model == null || !Model.HasLocalPlayer) return false;
        if (sourceOwner is not IInvenSlotOwner bag || bag.InvenSlotUid(source) is not long uid) return true;
        var item = bag.FindItem(uid);
        if (item == null || item.Data.Type != 7) return true;
        int type = GemTypes[index];
        if ((item.Record?.GemType ?? 0) != type) return true;
        int slot = (LocalGems != null ? LocalGems() : r.Gems)?.FirstOrDefault(g => g.GemType == type) is { } worn ? worn.BadgeSlot : -1;
        EquipGem(item, slot, false);
        return true;
    }

    /// <summary>The local actor's live PCGemEquip (MyPC::GetGemEquip), which OnBadgeEquip (inbound 0x7f) keeps current;
    /// unset: the record's gems.</summary>
    public Func<IReadOnlyList<EquipItem>> LocalGems;

    /// <summary>
    /// OnBadgeEquip mode 4 (scenestategame.cpp:11075): the i16 error's system notice (FUN_141275260(id, 1, 1)):
    /// 0 s_gem_error_inventory_full (0xaa9), 1 s_gem_error_InvalidSlot (0xaaa), 2 s_gem_error_InvalidItem (0xaab),
    /// 3 s_gem_error_Expired (0xaac), 4 s_gem_error_PCBang (0xaad), 5 with feature 0x4a s_gem_error_VIP
    /// (GetStringCommonByKey), any other s_gem_error_unknown (0xaae) (commonstringtable.cpp:4337-4342).
    /// </summary>
    public static string GemEquipErrorKey(int error, bool vipFeature) => error switch
    {
        0 => "s_gem_error_inventory_full",
        1 => "s_gem_error_InvalidSlot",
        2 => "s_gem_error_InvalidItem",
        3 => "s_gem_error_Expired",
        4 => "s_gem_error_PCBang",
        5 when vipFeature => "s_gem_error_VIP",
        _ => "s_gem_error_unknown",
    };

    /// <summary>PCBase::IsDead of the local player (the live MyCharacter.Dead); unset: false.</summary>
    public Func<bool> LocalPlayerDead = () => false;

    /// <summary>The gem bind box's tag (s_useBindGemEquipItem, gemslot_2.cpp:31), which HandlePlainTag answers
    /// (uimessagebox.cpp:1062).</summary>
    public const string BindOnGemEquipBox = "useBindGemEquipItem";

    /// <summary>The box GetStringCommon(0x42) (commonstringtable.cpp:1683) shows.</summary>
    public const string DeadKey = "s_err_unable";

    /// <summary>
    /// EquipGem @0x141271960 (gemslot_2.cpp:441): no item or no local player: false. Dead: box 0x42; false. Unless
    /// <paramref name="skipBinding"/>, an item that binds on equip and is not bound (HasBindingRule, no HasBinding) asks first:
    /// box 17 with s_msg_transfer_bind_when_equip and the player's name (vfunc_77), tag <see cref="BindOnGemEquipBox"/>, the
    /// slot appended (Append&lt;int&gt;), the item uid and entry (FUN_140527b10 the name, 1, 0, -1, -1, 1), buttons 1143 / 1144,
    /// shown; true. Else the gem equip request (BadgeEquip mode 0: the uid, the slot as an unsigned char) and the item's
    /// material sound (<see cref="ItemSound"/>); true. Nothing is put on here: the server's badge packets do.
    /// </summary>
    public bool EquipGem(Item item, int slot, bool skipBinding)
    {
        if (item == null || Model == null || !Model.HasLocalPlayer) return false;
        if (LocalPlayerDead()) { ShowCommonBox(DeadKey); return false; }
        if (!skipBinding && InventoryController.NeedsBindConfirm(item))
        {
            string text = Ms2.Quest.ClientFormat.Format(Model.Tables.Common(InventoryController.BindOnEquipKey) ?? "", ShownName(Pc.Name, true));
            var box = MessageBoxQueue.Create(17, text, null, BindOnGemEquipBox);
            box.Append(slot);
            box.ItemUid = item.Uid;
            box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            box.SetButtonLabelIds(1143, 1144, 0);
            ShowBox(box);
            return true;
        }
        Inventory?.RequestEquipGem?.Invoke(item.Uid, (byte)slot);
        ItemSound?.Invoke(item);
        return true;
    }

    /// <summary>The item's material sound ("ms2sound/sound/item", CEffectService::FUN_1411a5110), as UnequipGem plays it.</summary>
    public Action<Item> ItemSound;

    /// <summary>PlaySystemSound: a warning sound by its name.</summary>
    public Action<string> WarningSound;

    /// <summary>
    /// UnequipGem @0x141271f90 (gemslot_2.cpp:485): no item or no local player: false. Dead: box 0x42; false. Else the gem
    /// unequip request (BadgeEquip mode 1: the item's slot, CItem::GetSlot, the gem's badge slot) and the item's material
    /// sound; true. Nothing is taken off here: the server's badge packets do.
    /// </summary>
    public bool UnequipGem(Item item)
    {
        if (item == null || Model == null || !Model.HasLocalPlayer) return false;
        if (LocalPlayerDead()) { ShowCommonBox(DeadKey); return false; }
        Inventory?.RequestUnequipGem?.Invoke(item.Record?.BadgeSlot ?? (byte)0);
        ItemSound?.Invoke(item);
        return true;
    }

    /// <summary>DAT_1439f9284: the slot of the gem the setting dialog (0x4e75) sets; -1 before any OnConfig. The client keeps it
    /// for the process; here per window.</summary>
    public int GemSettingSlot { get; private set; } = -1;

    /// <summary>OnConfig @0x141a5a9f0 (uimyinfodialog.cpp:729): no record, nothing; the record's first gem of the type
    /// (PCInfo::FindItemByGemType), none, nothing; else its slot (CItem::GetSlot, the badge slot) becomes the setting
    /// dialog's and CUIService::OpenDialog(0x4e75).</summary>
    void OnConfig(int gemType)
    {
        if (info == null) return;
        var gem = info.Gems?.FirstOrDefault(g => g != null && g.GemType == gemType);
        if (gem == null) return;
        GemSettingSlot = gem.BadgeSlot;
        OpenDialog?.Invoke(0x4e75);
    }

    /// <summary>The number of a slot name "bag.number", -1 for another bag's. Asked every frame a slot has the pad's focus: no string is built.</summary>
    static int IndexIn(string bag, string name) =>
        name.Length > bag.Length && name[bag.Length] == '.' && name.StartsWith(bag, StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int i) ? i : -1;

    /// <summary>The gem bag slot index of a binding name; -1 for another name.</summary>
    int GemIndexOf(string name) =>
        gemBagRecord != null && IndexIn(GemBagName, name) is >= 0 and var i && i < GemTypes.Length ? i : -1;

    /// <summary>GemSlot::vfunc_25 (gemslot.cpp:186): the record's gem of the slot's type (PCInfo::FindItemByGemType, the
    /// first with that gem type); null without a record or such a gem.</summary>
    Item GemSlotItem(int index)
    {
        EquipItem e = null;
        if (gemBagRecord?.Gems is { } gems)
            foreach (var g in gems) if (g.GemType == GemTypes[index]) { e = g; break; }
        return e != null && Model != null ? InventoryController.ToItem(e, Model.Tables.Items) : null;
    }

    /// <summary>CItemData::FUN_14053e900 (itemdata.cpp:1460): a gem item's subtype, else 0.</summary>
    static int GemKind(Item item) => item.Data.IsGemItem ? item.Data.Subtype : 0;

    /// <summary>
    /// InvenSlot::vfunc_18 (invenslot.cpp:1207), a gem slot dropped on a bag slot. The slot's gem (vfunc_25), none: nothing.
    /// The bag slot's item a gem (CItem::IsGem): of another kind (<see cref="GemKind"/>) than the worn gem,
    /// <see cref="UnequipGem"/> of the worn one; the same kind and that kind the slot's gem type (GetGemType),
    /// <see cref="EquipGem"/>(the bag's gem, the worn gem's slot, 0). Any other bag item or an empty cell: UnequipGem. Then
    /// the gem slot's vfunc_10 (pushed again). The client does not check the record is the local player's here, and takes the own
    /// gem off for another's; here nothing but the push is done for that one.
    /// </summary>
    public bool GemSlotDroppedOnBag(string source, Item mine)
    {
        int index = GemIndexOf(source);
        if (index < 0) return false;
        if (gemBagRecord.IsLocal && GemSlotItem(index) is { } gem)
        {
            if (mine != null && mine.Data.IsGemItem)
            {
                int kind = GemKind(mine);
                if (kind != GemKind(gem)) UnequipGem(gem);
                else if (GemTypes[index] == kind) EquipGem(mine, gem.Record?.BadgeSlot ?? 0, false);
            }
            else UnequipGem(gem);
        }
        RefreshSlot(source);
        return true;
    }

    /// <summary>HandleUseBindGemEquipItemButton @0x1419fe110 (uimessagebox.cpp:1907), the yes: FindItemByUid of the box's item
    /// uid, then EquipGem(item, arg 0, 1). False when the inventory no longer has the item (the handler's 0).</summary>
    public bool ConfirmBindGemEquip(long uid, int slot)
    {
        if (Inventory?.FindByUid(uid) is not { } e || Model == null) return false;
        var item = InventoryController.ToItem(e, Model.Tables.Items);
        if (item == null) return false;
        EquipGem(item, slot, true);
        return true;
    }

    void ShowCommonBox(string key) => ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(key) ?? "", null, ""));

    /// <summary>
    /// The open FUN_1422aeed0(2) branch picks vfunc_12 or vfunc_17; for both slot kinds both are vfunc_10
    /// (DragSlot::vfunc_12, EquipSlot::vfunc_17 equipslot.cpp:145, GemSlot::vfunc_17 gemslot.cpp:111): the slot pushed again.
    /// </summary>
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ASDataProvider: a scaleform.clik.data.DataProvider with the values pushed.</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>StringFormat (Ms2.Quest.ClientFormat: "{n}" and its number formats, as "{3:02d}").</summary>
    static string Format(string f, params object[] args) => Ms2.Quest.ClientFormat.Format(f, args);
}
