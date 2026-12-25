namespace Ms2.Ui.Hud;

/// <summary>UIMainPlayerInfo (ms2/client/ms2/uimainplayerinfo.cpp): the HP/SP orb, EP gauge, name tag and the quick slots.</summary>
public sealed class MainPlayerInfoController : UiController, Skills.IBuffStrip, IDragSlotOwner
{
    /// <summary>The ctor (@0x1419ee140) and UIBuiltInDialog's (uibuiltindialog.cpp:19) have no SetTweenEnabled: m_c4 stays 0,
    /// no open / close tween.</summary>
    protected override bool TweenEnabled => false;

    public override string Movie => "uimainplayerinfo";

    /// <summary>The CommonDepth layer of the movie: its base UIBuiltInDialog's ctor sets m_2c to 14 (uibuiltindialog.cpp:21).</summary>
    public override int LoadLayer => CommonDepth.BuiltinDialog;
    protected override string EntityMethod => "enabledExpansionSlotToggle";

    /// <summary>UIMainPlayerInfo is a UIBuiltInDialog (uimainplayerinfo.h:59): the ctor's flag 0 (vfunc_56).</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4e5f, when not bTab2).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => !ctx.Tab2;

    /// <summary>GetTypeName @0x1419eea30 (uimainplayerinfo.cpp:415): "MainPlayerInfo". The guide's lookups find the
    /// panel by it (GuideUIByName2, uiguideeventarrow.cpp:679).</summary>
    public override string TypeName => "MainPlayerInfo";

    /// <summary>CGameOption game pad state m_bExpand.</summary>
    public bool SlotExpand;
    public bool SkillMinimize, CommonMinimize;
    /// <summary>The quick slot page (CKeyTable current page + 1).</summary>
    public int ShortkeyPage = 1;

    /// <summary>DAT_1439f8ccc: the bottom bar height the client keeps for the built-in HUD (set at run time, not in the
    /// decomp's data); the exp bar's 21.</summary>
    public int BottomBarHeight = 21;

    /// <summary>m_nEP[0], the EP the last setEP started from. The client seeds it (and m_nHP, m_nSP and the totals) from the local
    /// player in OnLoadInit (uimainplayerinfo.cpp:479-484), before the movie's own init; here it is seeded at the end of
    /// <see cref="OnLoadComplete"/>. KNOWN APPROXIMATION: UiHost.Load runs the init and the complete step in one call and the
    /// status events are subscribed only after it, so no EP event can fall between the two points and the seed is the same value;
    /// there is no separate load-init hook to move it to. Also unlike the client, which writes m_nEP only while m_playerInfo
    /// exists and skips a setEP when both values are unchanged, this is updated on every EP event (the model notifies only on a change).</summary>
    long prevEp;
    bool prevHpZero;

    /// <summary>DAT_1439f8cd0: the adventure level bar's height, the second bottom bar (feature 0xbd).</summary>
    public int AdventureBarHeight = 21;
    public const int AdventureLevelFeature = 0xbd;

    /// <summary>vfunc_43 (uimainplayerinfo.cpp:535): bottom centre, above the bottom bars: FUN_1418dd0c0 = height - 2, and
    /// FUN_1418dd110 = the adventure bar's height - 2 with feature 0xbd, else 0 (uibuiltindialog.cpp:45, :65).</summary>
    public override void Layout(double stageW, double stageH)
    {
        int up = -(BottomBarHeight - 2 + (Model.IsFeatureEnabled(AdventureLevelFeature) ? AdventureBarHeight - 2 : 0));
        if (PartHost != null) Host.Align(Host.Entity, 2, 0, up, NativeMainBarHost.Width, NativeMainBarHost.Height);
        else Host.Align(Host.Entity, 2, 0, up);
    }

    /// <summary>AppendMessage (@0x1419f0ef0): the movie's appendMessage(message, type) once it is loaded (m_30), the
    /// trophy progress lines' type "achieve" (FUN_1419f0bb0).</summary>
    public void AppendMessage(string message, string type)
    {
        if (Host?.Entity != null) Bar.AppendMessage(message, type);
    }

    /// <summary>
    /// Stage units the message line stands above its place in the bar. A phone's HUD puts the line over the bottom-centre dialogs
    /// (<see cref="BottomCenterAlignManager.Height"/>), whose icons it would run through; elsewhere it is 0, as in the original.
    /// </summary>
    public double MessageLift
    {
        get => messageLift;
        set
        {
            if (value == messageLift) return;
            messageLift = value;
            if (Host?.Entity != null) Bar.LiftMessage(value);
        }
    }
    double messageLift;

    /// <summary>The bar as it is drawn now: the engine's while it draws the bar, else the movie's. There is none without a host.</summary>
    IMainBarView Bar => Native != null ? Native : Host is not { } h ? null : movieBar?.Host == h ? movieBar : movieBar = new MovieMainBar(h);
    MovieMainBar movieBar;
    /// <summary>The bar the engine draws (ours), null while the movie draws it or before the load.</summary>
    public NativeMainBar Native { get; private set; }
    /// <summary>The bar when its part with the values is there (m_playerInfo), else null.</summary>
    IMainBarView Info => Bar is { HasInfo: true } b ? b : null;

    /// <summary>OnLoadComplete (uimainplayerinfo.cpp:506).</summary>
    public override void OnLoadComplete()
    {
        if (PartHost is NativeMainBarHost own)
        {
            Native = own.Make(this, SlotExpand);
            SetSlotViews(Native.Slots.Row.Views, own.Slots);
        }
        InitEffects();
        // uimainplayerinfo.cpp:499 forces SetInfinity in OnLoadInit, before m_playerInfo is fetched (:512), so there it changes
        // nothing and a buff held at load shows no mark until it changes. Here PlayerInfo already exists: the forced call shows the
        // held state at load (a deliberate fix of that edge).
        if (Model.HasLocalPlayer) SetInfinity(!(OwnBuffs?.IsInfinitySp ?? false), true);
        base.OnLoadComplete();
        slotMode = 0;                                   // m_nSlotMode = 0 (uimainplayerinfo.cpp:511)
        ChangeSkillSlot(SlotExpand ? 1 : 0);
        InitPlayerInfo();
        RefreshQuickSlots();
        bool seek = hideAndSeek;
        OnRiding(Pc.Riding);                            // vfunc_oa0_20(IsRiding) (:515)
        if (seek) SetHideAndSeekSlotMode(true);         // ours: the bar changed its form during the game
        ApplyRows();
        if (Model.ServerKeys is { Loaded: true } t) ShortkeyPage = t.CurrentPage + 1;   // SetShortkeyPageNumber(m_nQuickSlotPage + 1)
        Bar.SetPage(ShortkeyPage);
        prevEp = Pc.EpCur;
        prevHpZero = Pc.HpCur <= 0;
        if (messageLift != 0) Bar.LiftMessage(messageLift);
    }

    /// <summary>SetGamepadEnabled's call (gameoptionstruct.cpp:2594-2595): the slot mode follows the pad switch; nothing before the load (m_30 is null).</summary>
    public void SetGamePadMode(bool use)
    {
        SlotExpand = use;
        if (Bar.HasSlots) ChangeSkillSlot(use ? 1 : 0);
    }

    /// <summary>MS2InputService::GetPadKind (FUN_140a58540), for the pad key captions.</summary>
    public Func<int> PadKind = () => 0;

    /// <summary>
    /// UpdateModifiedKeys @0x1419f1e60 (uimainplayerinfo.cpp:1136-1152): with the movie loaded and the pad's expanded slot bar, the keys
    /// bound to the actions 800001, 800002 and 800003 at priority 2 give the three modifier captions (CKeyTable::FUN_141431820, upper
    /// case), passed as modifiedKey1..3 to setModifiedKey.
    /// </summary>
    public void UpdateModifiedKeys()
    {
        if (Host.Entity == null || !SlotExpand || Model.Keys is not { } keys) return;
        string Caption(int i) => keys.GamepadKeyText(keys.FindKeyByActionAndPriority(800001 + i, 2), SlotExpand, PadKind()).ToUpperInvariant();
        Bar.SetModifierCaptions(Caption(0), Caption(1), Caption(2));
    }

    /// <summary>The gamepad option's bShowSkillName (CGameOption's gamepad state, <c>m_bShowSkillName</c>).</summary>
    public Func<bool> ShowSkillName = () => true;

    /// <summary>
    /// SkillSlot::GetDisplayName @0x14175fe60 (skillslot.cpp:1077) of slot <paramref name="i"/>: with no item found (vfunc_25) and an
    /// item id, the item's name (string table 1); else, for a found item the quick slot data accepts (CItemData::FUN_14053e460), the
    /// name of the slot's item id, else the skill's name (string table 4); a name still empty is the found item's own name
    /// (CItem::FUN_140527b10), "" without an item. "" for an index outside the bag (GetSlot returns no slot).
    /// </summary>
    public string SlotDisplayName(int i)
    {
        if (i < 0 || i >= SlotCount) return "";
        var e = Shown(i);
        var w = World();
        var item = new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid).Item();
        string str;
        if (item == null && e.ItemId != 0) str = Model.Tables.ItemName(e.ItemId);
        else if (item != null && w.ItemData(item.Id) is { IsQuickSlotUsable: true }) str = Model.Tables.ItemName(e.ItemId);
        else str = Model.Tables.SkillName((uint)e.SkillId);
        if (str.Length == 0 && item != null && InventoryController.ToItem(item, Model.Tables.Items) is { } it)
            str = Items.ItemTooltip.FormatName(Model.Tables, it);
        return str;
    }

    /// <summary>
    /// UIMainPlayerInfo::ShowModifiedKeySelect @0x1419f22a0 (uimainplayerinfo.cpp:1177-1198), which MS2InputService::WasKeyPressedGated
    /// calls when the first held shoulder button changes (<see cref="PadInput.ModifiedKeySelect"/>): nothing before the movie loads;
    /// else the combination's index is its key's action less 800001 (the actions 800001, 800002 and 800003 are L2, R2 and L1 in
    /// the default pad tables, which the user can rebind, and give rows 0, 1 and 2), and the movie's showModifiedKeySelect gets { index, bPress, showSkillName, slotNames }, the names of the eight slots
    /// from index * 8 (<see cref="SlotDisplayName"/>, "" for a slot the bag lacks). The box, arrow and highlight are the movie's.
    /// </summary>
    public void ShowModifiedKeySelect(int key, bool press)
    {
        if (Host.Entity == null || Model.Keys is not { } keys) return;
        int index = (int)(keys.GetKeyAction(key) - 800001);
        int first = index * 8;
        var names = new List<string>(8);
        for (int k = 0; k < 8; k++) names.Add(SlotDisplayName(first + k));
        Bar.ShowModifierSlots(index, press, ShowSkillName(), names);
    }

    /// <summary>ChangeSkillSlot (uimainplayerinfo.cpp:1121): m_30.changeSkillSlot(slot, showKey), then SyncSlotMode.</summary>
    void ChangeSkillSlot(int slot)
    {
        Bar.SetPadSlots(slot, PadKind() != PadKinds.Dual);   // bShowKey: the dual pad shows no key captions (:1126)
        UpdateModifiedKeys();
        UpdateEffectPositions();
        SyncSlotMode();
    }

    /// <summary>m_nSlotMode: 1 while riding a mount with useRidingUI or in Hide and Seek seeker slot mode, else 0.</summary>
    int slotMode;
    /// <summary>m_nHideMask: the hide reasons (<see cref="SetHideReason"/>).</summary>
    uint hideMask;
    /// <summary>The hide reason of Hide and Seek hider / arcade mode (scenestategame.cpp:5263, :5284, :8226).</summary>
    public const uint ArcadeHideReason = 2;
    /// <summary>The hide reason of a mount whose hidePCInfo is 2 (FUN_1419f16b0's SetHideReason(4, bShow)).</summary>
    public const uint RideHideReason = 4;
    /// <summary>The hide reason of StateObserver 0x3f (stateobserver.cpp:411, :431).</summary>
    public const uint ObserverHideReason = 8;
    /// <summary>Hide reason for CUIService::FUN_141ad9e50 bTab2 (PlotMode == 2, uiservice.cpp:728,737-739).</summary>
    public const uint Tab2HideReason = 16;

    /// <summary>Current hide-reason bitmask (m_nHideMask), for checks.</summary>
    public uint HideMask => hideMask;
    /// <summary>Current slot mode (m_nSlotMode: 0 normal, 1 riding / hide-and-seek), for checks.</summary>
    public int SlotMode => slotMode;

    /// <summary>SyncSlotMode @0x1419f18f0 (uimainplayerinfo.cpp:1058-1063): m_slot.onSlotModeChange(m_nSlotMode).</summary>
    void SyncSlotMode() => Bar.SetSlotMode(slotMode);

    /// <summary>SetHideAndSeekSlotMode @0x1419f2720 (uimainplayerinfo.cpp:1246-1258): toggles slot mode 1/0, syncs slot mode,
    /// and notifies m_playerInfo.onHideAndSeek(hideAndSeek).</summary>
    public void SetHideAndSeekSlotMode(bool hideAndSeek)
    {
        if (Info is not { } info) return;
        int mode = hideAndSeek ? 1 : 0;
        if (!hideAndSeek) this.hideAndSeek = false;
        if (slotMode == mode) return;
        slotMode = mode;
        this.hideAndSeek = hideAndSeek;
        SyncSlotMode();
        info.SetHideAndSeek(hideAndSeek);
    }

    /// <summary>The slot mode is the hide-and-seek game's, not a mount's: a bar that is loaded again goes back to it.</summary>
    bool hideAndSeek;

    /// <summary>SetHideReason @0x1419f1d10 (uimainplayerinfo.cpp:1107-1118): the reason's bit is set when hidden and
    /// cleared when shown; the dialog shows (UIDialog::vfunc_8(1)) only with no reason left.</summary>
    public void SetHideReason(uint mask, bool show)
    {
        if (!show) hideMask |= mask; else hideMask &= ~mask;
        if (Host?.Entity != null) Host.SetVisible(Host.Entity, hideMask == 0);
    }

    // ---- the buff strip ----

    /// <summary>m_effectManager: the "m_effectManager" clip's buffs and debuffs; null before the load.</summary>
    BuffEffectManager effects;
    /// <summary>m_pending: the buffs added or updated before the load, by key.</summary>
    readonly Dictionary<int, Skills.AdditionalBuff> pendingBuffs = new();
    /// <summary>GetTickCountMs2, the add tick and cooldown ring clock.</summary>
    public Func<uint> TickMs = () => (uint)Environment.TickCount64;
    /// <summary>IsUpperTargetId (the buff list's).</summary>
    public Func<int, bool> IsUpperTargetId = _ => false;
    /// <summary>Optional expiring icon pulse under 3s remaining (Experimental -> Combat, off by default).</summary>
    public bool ExpiringPulse { get; private set; }
    /// <summary>The own buff strip manager (for checks), null before load.</summary>
    public BuffEffectManager Effects => effects;

    /// <summary>The font of the own buffs' texts where there is no icon of the movie's.</summary>
    public string IconFont;

    /// <summary>Enables or disables the optional expiring icon pulse live.</summary>
    public void SetExpiringPulse(bool on)
    {
        ExpiringPulse = on;
        effects?.SetExpiringPulse(on);
    }

    /// <summary>The effect part of OnLoadInit (uimainplayerinfo.cpp:485, with a local player): the manager over m_effectManager
    /// with tooltip align 5, 0x15 shown, 7 columns, rows going up; its positions; then the pending buffs.</summary>
    void InitEffects()
    {
        if (!Model.HasLocalPlayer || Host.Child("m_effectManager") is not { } clip) return;
        effects = new BuffEffectManager(Host, Model, clip) { TooltipAlign = 5, Max = 0x15, Columns = 7, Up = true, TickMs = () => TickMs(), IsUpperTargetId = id => IsUpperTargetId(id), IconFont = IconFont };
        effects.SetExpiringPulse(ExpiringPulse);
        UpdateEffectPositions();
        ApplyNativeBuffs();
        foreach (var b in pendingBuffs.Values.ToList()) AddBuffEffect(b);
        pendingBuffs.Clear();
    }

    /// <summary>vfunc_26 @0x1419ef330 (uimainplayerinfo.cpp:527-532): the effect manager goes with the movie, whose clips it holds
    /// (the strip of the native icons too); so do the slots' objects. Ours: the running buffs wait for the next load, as those do that
    /// come before the first one, since the bar is loaded again when it changes between the movie's form and ours. The touch buttons are
    /// not the bar's and stay.</summary>
    protected internal override void OnUnload()
    {
        if (effects != null) foreach (var b in effects.Held) pendingBuffs[b.Key] = b;
        effects = null;
        Array.Clear(slotObjects);
        slotViews = null;
        slotBar = null;
        Native = null;
        infinityHidden = null;
    }

    bool nativeBuffs;
    /// <summary>Whether the engine draws the buff icons (ours) and not the movie. It may change while buffs run.</summary>
    public bool NativeBuffs
    {
        get => nativeBuffs;
        set { nativeBuffs = value; ApplyNativeBuffs(); }
    }
    /// <summary>The buff icons the engine draws, null while the movie draws its own.</summary>
    public BuffStrip BuffStrip => effects?.Strip;
    /// <summary>A strip came to be drawn (true), or is going (false).</summary>
    public Action<BuffStrip, bool> BuffStripChanged;

    void ApplyNativeBuffs()
    {
        if (effects == null || nativeBuffs == (effects.Strip != null)) return;
        if (nativeBuffs)
        {
            var strip = new BuffStrip(Host, Host.Child("m_effectManager"));
            effects.SetStrip(strip);
            BuffStripChanged?.Invoke(strip, true);
            return;
        }
        var old = effects.Strip;
        effects.SetStrip(null);
        BuffStripChanged?.Invoke(old, false);
        old.Remove();
    }

    /// <summary>UpdateEffectPositions @0x1419f21b0: the buffs at (-395, -12) and the debuffs at (0x48, -12); with the expanded
    /// pad (-478, -60) and (0x5d, -60).</summary>
    void UpdateEffectPositions()
    {
        if (effects == null) return;
        if (SlotExpand) effects.SetPosA(-478, -60); else effects.SetPosA(-395, -12);
        if (SlotExpand) effects.SetPosB(0x5d, -60); else effects.SetPosB(0x48, -12);
    }

    /// <summary>Whether the buff strip draws an effect of additional effect <paramref name="id"/>.</summary>
    public bool BuffShown(uint id) => effects?.ShowsId(id) == true;

    /// <summary>AddBuffEffect @0x1419f0fe0: to the manager, else pending; then FUN_1419f37f0(5).</summary>
    public void AddBuffEffect(Skills.AdditionalBuff buff)
    {
        if (effects != null) effects.AddEffect(buff);
        else pendingBuffs[buff.Key] = buff;
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>UpdateBuffEffect @0x1419f10b0.</summary>
    public void UpdateBuffEffect(Skills.AdditionalBuff buff)
    {
        if (effects != null) effects.UpdateEffect(buff);
        else pendingBuffs[buff.Key] = buff;
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>RemoveBuffEffect @0x1419f1180.</summary>
    public void RemoveBuffEffect(int key)
    {
        if (effects != null) effects.RemoveEffect(key);
        else pendingBuffs.Remove(key);
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>The local player's buff list, which makes the custom effects (AdditionalCustomCli); null = none yet.</summary>
    public Skills.AdditionalBuffList OwnBuffs;
    /// <summary>The local player's object id (the custom effects' caster and owner).</summary>
    public Func<int> LocalObjectId = () => 0;

    /// <summary>GetBuffEffectId (uimainplayerinfo.cpp:1455): a custom effect's strip key, its id + 1000000000.</summary>
    public static int GetBuffEffectId(int id) => id + 1000000000;

    /// <summary>The local player's invincible tracker (<c>LiveSession.Invincible</c>), so post-revive / portal protection
    /// countdowns follow its exact existing expiry with no clock drift or per-frame allocation; null uses server ticks.</summary>
    public InvincibleBlink Invincible;
    Func<uint> invincibleRemain;

    /// <summary>AddCustomBuffEffect @0x1419f1200: nothing without a local player; else the id's old custom effect removed, a
    /// new AdditionalCustomCli (key GetBuffEffectId, level 1 of the id, ending at <paramref name="endTick"/>, count 1) added
    /// when valid, then FUN_1419f37f0(5).</summary>
    public void AddCustomBuffEffect(int id, int endTick)
    {
        if (Host?.Model?.HasLocalPlayer != true || OwnBuffs == null) return;
        RemoveCustomBuffEffect(id);
        var buff = OwnBuffs.Custom(GetBuffEffectId(id), (uint)id, (uint)endTick, 1, LocalObjectId());
        if (buff.IsValid) AddBuffEffect(buff);
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>RemoveCustomBuffEffect @0x1419f1370: RemoveBuffEffect of the id's key, then FUN_1419f37f0(5).</summary>
    public void RemoveCustomBuffEffect(int id)
    {
        RemoveBuffEffect(GetBuffEffectId(id));
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>The MyPC part of PC::FUN_141661370 (pc.cpp:3386-3406): the running timer's custom effect removed, then on a
    /// start with an end tick (<see cref="InvincibleBlink.BuffEnd"/>, 0 for other timers) or active <see cref="Invincible"/>
    /// the new timer's icon is added to the local buff row with an immediate countdown tied to <see cref="Invincible"/>'s
    /// existing expiry when bound.</summary>
    public void InvincibleBuff(int oldTimerId, int timerId, int endTick)
    {
        if (oldTimerId != 0) RemoveCustomBuffEffect(oldTimerId);
        if (timerId == 0) return;
        bool tracked = Invincible is { Active: true } inv && inv.TimerId == timerId;
        if (endTick == 0 && !tracked) return;
        if (Host?.Model?.HasLocalPlayer != true || OwnBuffs == null) return;
        RemoveCustomBuffEffect(timerId);
        uint tickEnd = endTick != 0 ? (uint)endTick : Invincible.EndMs;
        var buff = OwnBuffs.Custom(GetBuffEffectId(timerId), (uint)timerId, tickEnd, 1, LocalObjectId());
        if (buff.IsValid)
        {
            buff.ImmediateTimer = true;
            if (tracked)
            {
                buff.DurationOverride = (uint)Invincible.Duration;
                buff.RemainOverride = invincibleRemain ??= () => Invincible?.RemainingMs(TickMs()) ?? 0u;
            }
            AddBuffEffect(buff);
        }
        QueueSlotRefresh(RefreshGray | RefreshRecharge);
    }

    /// <summary>The custom buff id of the revival penalty (0x5f5e103, pc.cpp:2027).</summary>
    public const int RevivalPenaltyBuffId = 100000003;

    /// <summary>The MyPC part of PC::FUN_1416619d0 (pc.cpp:2021-2030): with an end tick above 0 the revival penalty's custom buff is
    /// added, ending at it; with 0 it is removed.</summary>
    public void RevivalPenaltyBuff(uint endTick)
    {
        if (endTick > 0) AddCustomBuffEffect(RevivalPenaltyBuffId, unchecked((int)endTick));
        else RemoveCustomBuffEffect(RevivalPenaltyBuffId);
    }

    /// <summary>The custom buff id of the dungeon entry's timer (0x5f5e117, notifydebugstate.cpp:176).</summary>
    public const int DungeonExpireBuffId = 100000023;

    /// <summary>The player info's part of CMyCharacter::SetExpireAndUpdateTimer @0x140d9f310 (notifydebugstate.cpp:166-183): with the server
    /// time (seconds) before <paramref name="expire"/> the timer's custom buff is added, ending that many seconds after the server tick;
    /// else it is removed.</summary>
    public void DungeonExpireBuff(long expire, long serverTime, int serverTick)
    {
        if (serverTime < expire) AddCustomBuffEffect(DungeonExpireBuffId, unchecked(serverTick + (int)((expire - serverTime) * 1000)));
        else RemoveCustomBuffEffect(DungeonExpireBuffId);
    }

    /// <summary>m_bInfinity: the infinity mark is hidden (SetInfinity's first argument), null before the first call.</summary>
    bool? infinityHidden;

    /// <summary>
    /// SetInfinity @0x1419f13b0 (uimainplayerinfo.cpp:973): unchanged and not forced, nothing; nothing either while the mount
    /// portrait shows a ridee (m_ridee) or without m_playerInfo; else the state is kept and m_playerInfo plays onHideInfinity
    /// (<paramref name="hide"/>) or onShowInfinity.
    /// </summary>
    public void SetInfinity(bool hide, bool force)
    {
        if (infinityHidden == hide && !force) return;
        if (AvatarRidee != null) return;
        if (Info is not { } info) return;
        infinityHidden = hide;
        info.SetInfinity(!hide);
    }

    /// <summary>AdditionalCliList::UpdateInfinitySP @0x1409734b0 (additionalcli_2.cpp:1150), the last step of the own list's
    /// Update each frame: SetInfinity(not <see cref="Skills.AdditionalBuffList.IsInfinitySp"/>, not forced).</summary>
    public void UpdateInfinitySp()
    {
        if (OwnBuffs == null) return;
        SetInfinity(!OwnBuffs.IsInfinitySp, false);
    }

    /// <summary>The effect part of vfunc_15 @0x1419ef820, every frame with a local player: m_effectManager-&gt;Update().</summary>
    public void UpdateEffects()
    {
        if (!Model.HasLocalPlayer) return;
        effects?.Update();
    }

    /// <summary>RefreshQuickSlots @0x1419f19c0 (uimainplayerinfo.cpp:1071-1090): m_slot.updateBindSlot(expand), then with a local
    /// player whose skill system has a set, the set fills the slots again (<see cref="ApplySkillSetToQuickSlots"/>) and a set
    /// without slotLock loads its layout. The slot contents come through DataBinding ("&lt;slot name&gt;.N" bindings).</summary>
    public void RefreshQuickSlots()
    {
        Bar.BindSlots(SlotExpand);
        if (!Model.HasLocalPlayer || Model.SkillSets.Current is not { } set) return;
        ApplySkillSetToQuickSlots(set);
        if (!set.SlotLock) LoadKeySetting(set.KeySettingName);
    }

    /// <summary>Streamer mode: hides own character name in the bottom HUD nameplate.</summary>
    public Func<bool> StreamerMode;

    string ShownPlayerName() =>
        Ms2.Formats.Options.StreamerMode.PlayerName(Pc.NameWithTitle, isSelf: true, StreamerMode?.Invoke() ?? IsStreamerMode);

    public override void OnStreamerModeChanged() => RefreshName();

    /// <summary>Refreshes the displayed own character name when Streamer mode toggles.</summary>
    public void RefreshName()
    {
        Info?.SetName(ShownPlayerName());
    }

    /// <summary>InitPlayerInfo (uimainplayerinfo.cpp:1394): m_playerInfo visible, then init(obj).</summary>
    void InitPlayerInfo()
    {
        if (Info is not { } info) return;
        info.ShowInfo();
        info.Init(new(Pc.Riding, (uint)Pc.Level, (uint)Pc.SubJob, Model.Tables.JobName(Pc.SubJob), ShownPlayerName(), Pc.HpCur, Pc.HpMax,
            (uint)Pc.SpCur, (uint)Pc.SpMax, (uint)Pc.EpCur, (uint)Pc.EpMax, Pc.Battle));
        info.SetName(ShownPlayerName());      // UpdateName
    }

    /// <summary>UIMainPlayerInfo::PlayHit (@0x1419f1820, uimainplayerinfo.cpp:1049), from MyPC::vfunc_112 (mypc.cpp:4913-4918): a
    /// damage record took HP from the own PC.</summary>
    public void PlayHit() => Info?.Hit();

    /// <summary>UIMainPlayerInfo::SetBattle (@0x1419f1880, uimainplayerinfo.cpp:1056), from MyPC::vfunc_66 (mypc.cpp:1060-1073): the
    /// own PC's battle stance changed.</summary>
    public void SetBattle(bool on)
    {
        if (Pc.Battle == on) return;
        Pc.Battle = on;
        Info?.SetBattle(on);
    }

    /// <summary>
    /// vfunc_oa0_20 @0x1419f0460 (uimainplayerinfo.cpp:795-835), the riding status event: nothing when the mount hides the
    /// main player info (FUN_1419f16b0); else the riding object (riding, HP, SP) and slot mode 0, or for a mount with
    /// useRidingUI slot mode 1 with rideOff (enableRideOffUI) and rideeName (string table 0x31); onRiding is sent only
    /// when the slot mode changes, after SyncSlotMode. Before that the mount portrait's render target is unloaded and the
    /// last avatar dropped (:804-805), and slot mode 1 makes the ridden row's avatar (<see cref="AvatarRidee"/>, :826-827);
    /// after onRiding slot mode 1 loads the render target again (:834-835). An unchanged slot mode returns before onRiding,
    /// so a ride from one riding-UI mount onto another keeps the render target unloaded, as in the client.
    /// STILL-OPEN: vfunc_16 / vfunc_26 (the dialog hidden: UnloadRenderTarget) and vfunc_17 (shown in slot mode 1:
    /// LoadRenderTarget) have no hook here; the HUD keeps this movie loaded.
    /// </summary>
    void OnRiding(bool riding)
    {
        if (Info is not { } info) return;
        if (!PcInfoTag(info)) return;
        UnloadRenderTarget();
        SetAvatarRidee(null);                           // m_ridee = 0
        var ridee = riding ? Pc.Ridee : null;
        int mode = RidingUi.SlotMode(riding, ridee);
        if (mode == 1) SetAvatarRidee(ridee);           // new UIAvatarRidee(holder->GetData()), vfunc_1(0)
        if (slotMode == mode) return;
        slotMode = mode;
        hideAndSeek = false;
        SyncSlotMode();
        info.Ride(new(riding, Pc.HpCur, Pc.HpMax, (uint)Pc.SpCur, (uint)Pc.SpMax,
            mode == 1 ? Model.Tables.StringTableText(0x31, ridee.Id) ?? "" : null, mode == 1 && ridee.EnableRideOffUI));
        if (slotMode == 1) LoadRenderTarget();
    }

    /// <summary>m_ridee: the riding row the mount portrait (UIAvatarRidee) shows, null without one.</summary>
    public RideeRow AvatarRidee { get; private set; }

    /// <summary>The mount portrait's avatar changed (<see cref="AvatarRidee"/>); the host drops the old model and makes the
    /// new one when the movie loads the render target.</summary>
    public event Action<RideeRow> AvatarRideeChanged;

    void SetAvatarRidee(RideeRow row)
    {
        if (ReferenceEquals(AvatarRidee, row)) return;
        AvatarRidee = row;
        AvatarRideeChanged?.Invoke(row);
    }

    /// <summary>LoadRenderTarget @0x1419f3280 (uimainplayerinfo.cpp:1429-1434): m_playerInfo.loadRenderTarget, which the
    /// RideeInfo clip turns into a load of "img://&lt;movie&gt;:faceView/100/100".</summary>
    void LoadRenderTarget() => Info?.LoadMountPicture();

    /// <summary>UnloadRenderTarget @0x1419f32f0 (:1437-1443): m_camera dropped, m_playerInfo.unloadRenderTarget.</summary>
    void UnloadRenderTarget() => Info?.UnloadMountPicture();

    /// <summary>FUN_1419f16b0 @0x1419f16b0 (uimainplayerinfo.cpp:1025-1045): visibleTag(1) unless the mount's hidePCInfo is
    /// set, and SetHideReason(4, shown) where shown is false only for hidePCInfo 2; returns shown.</summary>
    bool PcInfoTag(IMainBarView info)
    {
        var ridee = Pc.Riding ? Pc.Ridee : null;
        bool shown = RidingUi.MainInfoShown(ridee);
        info.ShowTag(RidingUi.PcInfoShown(ridee));
        SetHideReason(RideHideReason, shown);
        return shown;
    }

    /// <summary>The status listener slots vfunc_oa0_3..9 (uimainplayerinfo.cpp:703-759, 1021).</summary>
    public override void OnStatus(StatusEvent e)
    {
        var info = Info;
        switch (e)
        {
            case StatusEvent.Hp: info?.SetHp((int)Pc.HpCur, (int)Pc.HpMax); break;
            case StatusEvent.Sp: info?.SetSp((uint)Pc.SpCur, (uint)Pc.SpMax); break;
            case StatusEvent.Ep: info?.SetEp((uint)prevEp, (uint)Pc.EpCur, (uint)Pc.EpMax); prevEp = Pc.EpCur; break;
            case StatusEvent.Job: info?.SetJob((uint)Pc.SubJob, Model.Tables.JobName(Pc.SubJob)); break;
            case StatusEvent.Name: info?.SetName(ShownPlayerName()); break;
            case StatusEvent.Level: info?.SetLevel((uint)Pc.Level); break;
            case StatusEvent.Riding: OnRiding(Pc.Riding); break;
        }
        bool hpZeroFlip = false;
        if (e is StatusEvent.Hp)
        {
            bool zero = Pc.HpCur <= 0;
            hpZeroFlip = zero != prevHpZero;
            prevHpZero = zero;
        }
        // :717-763; an HP change refreshes only while the own buffs' spConsumeChangeHpRate is not nearly 0 (vfunc_oa0_3, :733);
        // deliberate improvement: also refresh on an HP 0 <-> >0 flip so death/revive updates slots on the next frame
        // even when no SP/buff/revival-penalty packet accompanies it.
        if (e is StatusEvent.Sp or StatusEvent.Ep or StatusEvent.Level
            || (e is StatusEvent.Hp && (hpZeroFlip || (Model.HasLocalPlayer && MathF.Abs(OwnBuffs?.SpConsumeChangeHpRate ?? 0f) > 1e-6f))))
            QueueSlotRefresh(RefreshGray);
    }

    /// <summary>UIMainPlayerInfo::GetSlotName (uimainplayerinfo.cpp:1074, :1424): the slot bag "SlotInfo.skill.0", 0x19 slots
    /// named "&lt;bag&gt;.&lt;i&gt;" (FUN_1422cc860).</summary>
    public const string SlotBag = "SlotInfo.skill.0";
    public const int SlotCount = 0x19;
    static readonly string[] SlotBindingNames = BuildSlotBindingNames();
    /// <summary>A quick slot's name, by which a drag names it.</summary>
    public static string SlotNameOf(int slot) => SlotBindingNames[slot];
    static string[] BuildSlotBindingNames()
    {
        var names = new string[SlotCount];
        for (int i = 0; i < SlotCount; i++) names[i] = SlotBag + "." + i;
        return names;
    }
    /// <summary>The SkillSlot ctor's m_kKeys (skillslot.cpp:310): slots 22..24 follow actions 300003, 300033, 300001 instead
    /// of their quick slot action.</summary>
    static readonly Dictionary<int, long> SlotKeys = new() { [0x16] = 0x493e3, [0x17] = 0x49401, [0x18] = 0x493e1 };
    const int PetRankFeature = 0x8c;

    /// <summary>The player a skill tooltip reads (its job system, quests, quick slots, hands); null = no player.</summary>
    public Func<Skills.SkillTooltipPlayer> TooltipPlayer;

    /// <summary>The local player state the quick slots read (inventory, skill book, field, ...); null = a world with no player
    /// state beyond the model's tables and level.</summary>
    public Func<Skills.SlotWorld> SlotWorld;

    /// <summary>The world kept for the duration of a single <see cref="FlushSlotRefresh"/> pass so any synchronous
    /// <see cref="GetBinding"/> rebind reuses it without rebuilding the world.</summary>
    Skills.SlotWorld activeFlushWorld;

    /// <summary>The fed player state, else one with only the model's tables and level.</summary>
    Skills.SlotWorld World() => activeFlushWorld ?? SlotWorld?.Invoke()
        ?? new Skills.SlotWorld { Tables = Model.Tables.Skills, ItemData = Model.Tables.Items.Get, ItemIcon = e => Items.Item.GetIconPath(e, Model.Tables.Items.Get(e.Id), Model.Tables), Level = Model.Player.Level, HasPc = Model.HasLocalPlayer };

    /// <summary>Each quick slot's own AS object, the data its binding was made with (SkillSlot::m_value18); null = not bound.</summary>
    readonly object[] slotObjects = new object[SlotCount];

    /// <summary>SkillSlot::vfunc_9 @0x14175dec0 (skillslot.cpp:668): the slot keeps its AS object, whose startIconTween
    /// (m_spTween) <see cref="StartIconTween"/> calls.</summary>
    public override void OnBindData(string name, object data)
    {
        int i = SlotIndex(name);
        if (i >= 0) slotObjects[i] = data;
    }

    /// <summary>The slots the engine draws (ours), in the place of the movie's; null while the movie draws them.</summary>
    IQuickSlotView[] slotViews;
    /// <summary>The slots of the touch buttons (ours), which show beside the bar's, whoever draws those; null without them.</summary>
    IQuickSlotView[] touchViews;
    /// <summary>What <see cref="SkillBar"/> is while the engine draws the slots.</summary>
    object slotBar;

    /// <summary>The quick slots are drawn by <paramref name="views"/> from now on (null: by the movie), which show what they hold at
    /// once; <paramref name="bar"/> is the object they are in.</summary>
    internal void SetSlotViews(IQuickSlotView[] views, object bar = null)
    {
        (slotViews, slotBar) = (views, bar);
        if (views != null) RebindSlots();
    }

    /// <summary><paramref name="views"/> show the quick slots a second time from now on (null: no longer).</summary>
    public void SetTouchViews(IQuickSlotView[] views)
    {
        touchViews = views;
        if (views != null) RebindSlots();
    }

    /// <summary>The object quick slot <paramref name="i"/> stands at: the one the movie bound it with, or the drawn slot's; null = none.</summary>
    public object SlotObject(int i) => i < 0 || i >= SlotCount ? null : slotViews != null ? slotViews[i].Place : slotObjects[i];

    /// <summary>Something shows quick slot <paramref name="i"/>, so it can be told of a change.</summary>
    bool HasSlot(int i) => slotViews != null || touchViews != null || slotObjects[i] != null;

    /// <summary>What quick slot <paramref name="i"/> holds is told to what shows it (SkillSlot::vfunc_10).</summary>
    void PushSlot(int i)
    {
        if (slotViews != null)
        {
            slotMembers.Clear();
            BuildSlot(i, slotMembers);
            slotViews[i].Show(slotMembers);
            touchViews?[i].Show(slotMembers);
            Native?.Controls.SlotTold(i);
        }
        else Host.Push(SlotBindingNames[i]);                                    // the touch button's slot hears of it in GetBinding
    }

    readonly List<(string Name, object Value)> slotMembers = new(20);

    // the calls a slot gets beside its data

    void SetSlotElement(int i, uint element, string icon, bool gray)
    {
        if (slotViews != null) slotViews[i].SetElement(element, icon, gray);
        else if (slotObjects[i] is { } o) Host?.Invoke(o, "setElementEffectV2", (double)element, icon, gray, true);
        touchViews?[i].SetElement(element, icon, gray);
    }

    void ClearSlotElement(int i, string icon, bool gray)
    {
        if (slotViews != null) slotViews[i].ClearElement(icon, gray);
        else if (slotObjects[i] is { } o) Host?.Invoke(o, "clearElementEffectV2", icon, gray, true);
        touchViews?[i].ClearElement(icon, gray);
    }

    void StartSlotCooldown(int i, float remain, float total)
    {
        if (slotViews != null) slotViews[i].StartCooldown(remain, total);
        else if (slotObjects[i] is { } o) Host?.Invoke(o, "onCooldownStart", (double)remain, (double)total);
        touchViews?[i].StartCooldown(remain, total);
    }

    void EndSlotCooldown(int i)
    {
        if (slotViews != null) slotViews[i].EndCooldown();
        else if (slotObjects[i] is { } o) Host?.Invoke(o, "onCooldownEnd");
        touchViews?[i].EndCooldown();
    }

    /// <summary>The size of quick slot <paramref name="i"/>'s icon, which a click shrinks for a moment: 1 at rest, NaN without the slot.</summary>
    public double SlotIconScale(int i) =>
        i < 0 || i >= SlotCount ? double.NaN
        : slotViews != null ? slotViews[i].IconScale
        : slotObjects[i] is { } o && Host?.Get(o, "contentCanvas") is { } c ? Ms2.Avm2.Rt.ToNumber(Host.Get(c, "scaleX")) : double.NaN;

    /// <summary>The bar the quick slots, the page arrows and number and the two minimise buttons are in (SlotInfo's m_skillCommon,
    /// with the pad's bar m_gamePadSkillCommon); null = no movie.</summary>
    public object SkillBar => slotViews != null ? slotBar : Host?.Entity != null && Host.Child("m_slot") is { } s ? Host.Get(s, SlotExpand ? "m_gamePadSkillCommon" : "m_skillCommon") : null;

    /// <summary>25-bit mask of quick slots whose Flash display object is currently effectively visible (0 B).</summary>
    public uint VisibleSlotMask()
    {
        uint mask = 0;
        for (int i = 0; i < SlotCount; i++)
            if (SlotObject(i) is Ms2.Avm2.Flash.AsDisplayObject d && d.EffectivelyVisible)
                mask |= 1u << i;
        return mask;
    }

    /// <summary>CInputKeyHandler::FUN_14116d7a0(0xf), <see cref="InputBlock"/>.</summary>
    public Func<bool> InputBlocked = () => InputBlock.Active;

    /// <summary>SkillSlot::FUN_14175f200 (skillslot.cpp:902): unless input is blocked (<see cref="InputBlocked"/>), the slot's
    /// startIconTween (BaseSlot: the icon's shrink and grow tween, unless it already runs).</summary>
    void StartIconTween(int i)
    {
        if (InputBlocked()) return;
        if (slotViews != null) slotViews[i].TweenIcon();
        else if (slotObjects[i] is { } o) Host?.Invoke(o, "startIconTween");
        touchViews?[i].TweenIcon();
    }

    /// <summary>UIMainPlayerInfo::FUN_1419f1c80 @0x1419f1c80 (uimainplayerinfo.cpp:1093-1104), run first by MyPC::vfunc_104
    /// (mypc.cpp:1679-1681): each quick slot whose action key (0x7a121 + i) was pressed this frame
    /// (CKeyTable::IsActionKeyPressed over <paramref name="wasPressed"/>) starts its icon tween (<see cref="StartIconTween"/>),
    /// as a click does. A short key and a key whose slot gives no skill still tween. 0 B.</summary>
    public void StartPressedKeyTweens(Func<int, bool> wasPressed)
    {
        if (Model?.Keys is not { } keys) return;
        for (int i = 0; i < SlotCount; i++)
            if (keys.IsActionKeyPressed(KeyTable.FirstQuickSlotAction + i, wasPressed)) StartIconTween(i);
    }

    /// <summary>
    /// SkillSlot::vfunc_8 @0x14175e9e0 (skillslot.cpp:793): the slot object a bound quick slot holds, for the current page's
    /// entry (CKeyTable::GetQuickSlotEntry, keytable.cpp:1574; all zero = an empty slot). The state comes from
    /// <see cref="Skills.SkillSlotState"/>; the cooldown and recharge parts read the live session's cooldown table (<see cref="Skills.SkillCooltimes"/>),
    /// 0 offline. A bound slot then gets its element refresh (<see cref="ElementRefresh"/>, :869), so a slot rebuilt while a
    /// changeSkill replacement is active shows the replacement's element effect at once.
    /// </summary>
    public override object GetBinding(string name)
    {
        if (!name.StartsWith(SlotBag + ".", StringComparison.Ordinal)
            || !int.TryParse(name.AsSpan(SlotBag.Length + 1), System.Globalization.NumberStyles.None, null, out var i) || i >= SlotCount)
            return null;
        var d = new List<(string, object)>(20);                                 // ASSlot(2): an object of movie 2 (asitemslot.cpp:740)
        BuildSlot(i, d);
        var data = Host.Obj(d.ToArray());
        touchViews?[i].Show(d);
        return data;
    }

    /// <summary>The members quick slot <paramref name="i"/> is shown with (SkillSlot::vfunc_8).</summary>
    void BuildSlot(int i, List<(string, object)> d)
    {
        var e = Shown(i);
        var w = World();
        var s = new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid);
        int hotkey = Hotkey(i);
        float total = s.CooldownDuration(), remain = s.CooldownRemain();
        if (w.HasPc && s.SkillId != 0 && w.Tables.GetSkillData(s.SkillId) is { Condition.UseCoolDownShowUI: false })
        {
            total = 0;
            remain = 0;
        }
        var item = s.Item();
        if (item != null) d.Add(("itemGrade", item.Rarity));                    // FUN_1409adc90; the ugc tag needs the ugc block (not kept)
        string icon = s.IconName();
        shownIcon[i] = icon;                                                    // m_strIcon = GetIconName() (:817)
        cooling[i] = remain > 0f;                                               // m_bCooling (:860)
        if (s.Replacement() is { } r && r.Icon.Length != 0) icon = r.Icon;    // FUN_141761530: the replacement's own icon
        slotHasIcon[i] = !string.IsNullOrEmpty(icon);
        if (Model.IsFeatureEnabled(PetRankFeature))
        {
            if (item != null && w.ItemData(item.Id) is { IsPetItem: true })
            {
                d.Add(("itemPetRank", item.Rarity));
                d.Add(("dropShadowDisable", 1));
            }
        }
        else d.Add(("itemPet", s.IsPetItem ? 1 : 0));
        d.Add(("iconPath", icon));
        var reason = e.IsEmpty ? Skills.SlotDisableReason.None : s.DisableReason(hotkey);
        bool gray = e.IsEmpty ? s.IsDisabled(hotkey) : reason != Skills.SlotDisableReason.None;
        int count = s.ItemCount(false);
        d.Add(("grayColor", gray ? 1 : 0));
        d.Add(("itemCount", count));
        shown[i] = (gray, count, s.RechargeRemaining);
        SetSlotReason(i, slotHasIcon[i] ? reason : Skills.SlotDisableReason.None);
        d.Add(("itemPcBang", s.IsPcBangItem ? 1 : 0));
        d.Add(("itemLock", 0));                                                 // FUN_14175cc60 returns 0
        d.Add(("shortcutKey", Model.Keys.GetSlotKeyLabel(hotkey)));
        d.Add(("itemVIP", s.IsVipItem ? 1 : 0));
        d.Add(("disableDrag", IsFixedOrBound(i)));                              // IsFixed || HasKeyBinding (:1433)
        if (s.RechargeMax > 0) d.Add(("rechargeRemainCount", s.RechargeRemaining));
        d.Add(("totalTime", (double)total));                                    // ASSlot::SetTotalTime / SetRemainTime (:1066, :1060)
        d.Add(("remainTime", (double)remain));
        // SetCooldownStrings (:1072): GetStringCommon 0x5cb/0x5ca/0x5cc/0x5ce = s_word_sec/min/hour/day (commonstringtable.cpp:3095)
        d.Add(("cooldownSecStr", Model.Tables.Common("s_word_sec") ?? ""));
        d.Add(("cooldownMinStr", Model.Tables.Common("s_word_min") ?? ""));
        d.Add(("cooldownHourStr", Model.Tables.Common("s_word_hour") ?? ""));
        d.Add(("cooldownDayStr", Model.Tables.Common("s_word_day") ?? ""));
        // :869: FUN_14175f510 after the slot data is built and before PushBinding hands it to the slot's setter; it returns early
        // until vfunc_9 bound the slot root (:966), here the slot's AS object (OnBindData runs before the first push)
        if (HasSlot(i)) ElementRefresh(i, s);
    }

    /// <summary>
    /// SkillSlot::vfunc_0 (ITooltip, skillslot.cpp:716) through NotifyDragSlot::GetSlotTooltip: another name goes to the
    /// shared binding table (the base); an empty object when the slot gives none. A filled tooltip of a slot that is not fixed (IsFixed() == 0,
    /// :725; a slotLock skill set fixes its slots) gets the right-click remove hint, SetEnablePuton(GetStringCommon(0x759)) = s_msg_rclick_putoff_qslot.
    /// - An item id whose item is gone: ASTooltip(player, 0x40, 2).FUN_1409e1770(id, GetItemRank(id)) (:722), GetItemRank
    ///   being the data's default rank (its rank field, 1 when that is 0).
    /// - An item that FUN_14053e460 allows: FUN_1409e0d40 over the item, the same flags.
    /// - Else the skill: none for an item kind skill (FUN_1407e9d70); a key bound slot (22..24) gets its action's text
    ///   (GetActionLabel, :1467) aligned 5; else FUN_1409e1c50(skill, the book's level or 1, 0) with flags 0x40.
    /// </summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!name.StartsWith(SlotBag + ".", StringComparison.Ordinal)
            || !int.TryParse(name.AsSpan(SlotBag.Length + 1), System.Globalization.NumberStyles.None, null, out var i) || i >= SlotCount)
            return base.GetSlotTooltip(name);
        return SlotTooltip(i) ?? new AsTooltip();
    }

    const int SlotTooltipFlags = 0x40;

    internal AsTooltip SlotTooltip(int i)
    {
        var e = Shown(i);
        var w = World();
        var s = new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid);
        var item = s.Item();
        string removeHint = Model.Tables.Common("s_msg_rclick_putoff_qslot") ?? "";     // 0x759
        if (item == null && e.ItemId != 0)
        {
            var gone = new Items.ItemTooltip(Model, SlotTooltipFlags);
            int rank = Items.ItemTooltip.ItemRank(Model.Tables.Items, e.ItemId);
            if (!gone.FillById(e.ItemId, rank)) return null;
            if (!IsFixed(i)) gone.SetEnablePuton(removeHint);
            return gone.Data;
        }
        if (item != null && w.ItemData(item.Id) is { } data && data.IsQuickSlotUsable)
        {
            if (!Model.HasLocalPlayer) return null;
            var tip = new Items.ItemTooltip(Model, SlotTooltipFlags);
            if (!tip.Fill(InventoryController.ToItem(item, Model.Tables.Items))) return null;
            if (!IsFixed(i)) tip.SetEnablePuton(removeHint);
            return tip.Data;
        }
        uint skillId = s.EffectiveSkillId;
        if (w.Tables.GetSkillData(skillId) is { IsItemKind: true }) return null;
        if (SlotKeys.TryGetValue(i, out var action))
        {
            var text = AsTooltip.Text(ActionLabel(action));
            text?.SetTooltipAlign(5);
            return text;
        }
        if (!Model.HasLocalPlayer) return null;
        var player = TooltipPlayer?.Invoke();
        int level = w.Jobs?.LevelData(skillId)?.Level ?? 1;
        var skillTip = Skills.SkillTooltip.Build(Model.Tables, player, skillId, level, SlotTooltipFlags, false);
        if (skillTip == null) return null;
        if (!IsFixed(i)) skillTip["enablePuton"] = removeHint;
        return skillTip;
    }

    /// <summary>SkillSlot::GetActionLabel (skillslot.cpp:1467): the text of a key bound slot's action.</summary>
    string ActionLabel(long action) => action switch
    {
        0x493e3 => Model.Tables.Common("s_quick_slot_item_get") ?? "",
        0x49401 => Model.Tables.Common("s_quick_slot_attack") ?? "",
        0x493e1 => Model.Tables.Common("s_quick_slot_jump") ?? "",
        _ => "",
    };

    // ---- the slot refresh: queued flags flushed on the next dirty frame (deliberate improvement over uimainplayerinfo.cpp:639's 200 ms poll) ----

    public const int RefreshGray = 1, RefreshItemCount = 2, RefreshRecharge = 4, RefreshElement = 8;
    /// <summary>The icon each slot last showed (SkillSlot m_strIcon), whether its element effect is cleared (m_bUsable, false
    /// until the first clear) and whether it shows a cooldown (m_bCooling).</summary>
    readonly string[] shownIcon = new string[SlotCount];
    readonly bool[] elementCleared = new bool[SlotCount], cooling = new bool[SlotCount], slotHasIcon = new bool[SlotCount];
    /// <summary>The gray state, item count and recharge count each slot last showed (SkillSlot m_nDisabled, m_nItemCount,
    /// m_nRecharge).</summary>
    readonly (bool Gray, int ItemCount, int Recharge)[] shown = new (bool, int, int)[SlotCount];
    /// <summary>The distinct unusable reason of each non-empty quick slot (empty slots always stay <see cref="Skills.SlotDisableReason.None"/>).</summary>
    readonly Skills.SlotDisableReason[] slotReasons = new Skills.SlotDisableReason[SlotCount];
    int pendingRefresh;

    /// <summary>Bumped whenever any quick slot's <see cref="Skills.SlotDisableReason"/> changes so an overlay can redraw on change only.</summary>
    public int SlotReasonsVersion { get; private set; }

    /// <summary>The current unusable reason of quick slot <paramref name="i"/> (<see cref="Skills.SlotDisableReason.None"/> when usable or empty).</summary>
    public Skills.SlotDisableReason SlotReason(int i) => i >= 0 && i < SlotCount ? slotReasons[i] : Skills.SlotDisableReason.None;

    void SetSlotReason(int i, Skills.SlotDisableReason reason)
    {
        if (slotReasons[i] == reason) return;
        slotReasons[i] = reason;
        SlotReasonsVersion++;
    }

    /// <summary>FUN_1419f37f0 (uimainplayerinfo.cpp:1527): queue a refresh of every slot. The client queues
    /// <see cref="RefreshGray"/> on a level, HP, SP or EP change (vfunc_oa0_9/3/4/5, :713-763) and on a bag item added or removed
    /// (vfunc_21/22, :839-849); gray | recharge on buff and cooldown changes, and the buff list's 0xd adds
    /// <see cref="RefreshElement"/>.</summary>
    public void QueueSlotRefresh(int flags) => pendingRefresh |= flags;
    /// <summary>The refresh flags queued for the next frame.</summary>
    internal int PendingSlotRefresh => pendingRefresh;
    /// <summary>True when at least one refresh flag is queued for the next frame.</summary>
    public bool HasPendingSlotRefresh => pendingRefresh != 0;
    /// <summary>True when <see cref="RefreshGray"/> is queued for the next frame.</summary>
    public bool HasPendingGrayRefresh => (pendingRefresh & RefreshGray) != 0;

    /// <summary>
    /// UIMainPlayerInfo::FUN_1419f3590 (uimainplayerinfo.cpp:1476), flushed on the next dirty frame instead of the
    /// original client's 200 ms timer (:639): SkillSlotBag::RefreshAllSlots (skillslot.cpp:1590) gives each slot
    /// SkillSlot::FUN_14175f280 (:912) with the queued flags, and a slot whose gray state, item count or recharge count
    /// changed is updated. Allocation-free when no slot pushes a rebind.
    /// </summary>
    public void FlushSlotRefresh()
    {
        int flags = pendingRefresh;
        if (flags == 0) return;
        pendingRefresh = 0;
        var w = World();
        activeFlushWorld = w;
        try
        {
            for (int i = 0; i < SlotCount; i++)
            {
                var e = Shown(i);
                var was = shown[i];
                bool changed = false;
                if ((flags & RefreshGray) != 0)
                {
                    if (e.IsEmpty)
                    {
                        SetSlotReason(i, Skills.SlotDisableReason.None);
                        if (Skills.SkillSlotState.DisableReasonOf(w, 0, 0, 0, Hotkey(i)) != Skills.SlotDisableReason.None != was.Gray)
                            changed = true;
                    }
                    else
                    {
                        var reason = Skills.SkillSlotState.DisableReasonOf(w, (uint)e.SkillId, e.ItemId, e.ItemUid, Hotkey(i));
                        SetSlotReason(i, slotHasIcon[i] ? reason : Skills.SlotDisableReason.None);
                        if ((reason != Skills.SlotDisableReason.None) != was.Gray)
                            changed = true;
                    }
                }
                if (!changed && (flags & RefreshItemCount) != 0
                    && Skills.SkillSlotState.ItemCountOf(w, (uint)e.SkillId, e.ItemId, e.ItemUid, false) != was.ItemCount)
                    changed = true;
                if (!changed && (flags & RefreshRecharge) != 0
                    && Skills.SkillSlotState.RechargeRemainingOf(w, (uint)e.SkillId) != was.Recharge)
                    changed = true;
                if (changed) PushSlot(i);
                // flag 8 runs FUN_14175f510 once (:959); a pushed slot already ran it in its vfunc_8 build (GetBinding, :869)
                else if ((flags & RefreshElement) != 0 && HasSlot(i))
                    ElementRefresh(i, new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid));
            }
        }
        finally
        {
            activeFlushWorld = null;
        }
    }

    /// <summary>
    /// SkillSlot::FUN_14175f510 @0x14175f510 (skillslot.cpp:964-1043), flag 8 of FUN_14175f280 (:959): the slot follows its
    /// changeSkill replacement (<see cref="Skills.SkillSlotState.Replacement"/>). With one, the slot's setElementEffectV2(element,
    /// icon, gray, true) shows the replacement's icon with its element effect (clearElementEffectV2 when the replacement's
    /// disableChangeSkillIconEffect is set) and the cooldown key is the replacement's (the slot skill's with the flag). Without one,
    /// a changed icon, or an element effect not cleared yet, gets clearElementEffectV2(icon, gray, true). The slot then shows the
    /// cooldown of that key (NotifyCooldownStart: onCooldownStart), else, when something changed or it showed one, ends it
    /// (NotifyCooldownEnd: onCooldownEnd). The AS methods set data.iconPath and redraw the icon (SkillSlot.setElementEffectV2,
    /// uimainplayerinfo.gfx). Without a replacement the client reads the slot skill's icon (GetSkillIconName :1214), "" for a
    /// slot with no skill, which would blank an item slot's icon; here the slot's own icon (GetIconName, what vfunc_8 shows) is
    /// read, the same for a skill slot.
    /// </summary>
    void ElementRefresh(int i, Skills.SkillSlotState s)
    {
        var e = Shown(i);
        var reason = e.IsEmpty ? Skills.SlotDisableReason.None : s.DisableReason(Hotkey(i));
        bool gray = e.IsEmpty ? s.IsDisabled(Hotkey(i)) : reason != Skills.SlotDisableReason.None;
        bool changed = gray != shown[i].Gray;
        shown[i].Gray = gray;
        ulong key = s.SkillId;
        var own = s.SkillId != 0 ? s.W.Tables.GetSkillData(s.SkillId) : null;
        string effectiveIcon;
        if (s.Replacement() is { } r)
        {
            changed = true;
            string icon = r.Icon ?? "";
            effectiveIcon = icon;
            if (r.DisableChangeSkillIconEffect)
            {
                ClearSlotElement(i, icon, gray);
                elementCleared[i] = true;
                if (own != null) key = own.CooldownKey;
            }
            else
            {
                SetSlotElement(i, (uint)r.Element, icon, gray);
                elementCleared[i] = false;
                key = r.CooldownKey;
            }
        }
        else
        {
            string icon = s.IconName();
            effectiveIcon = icon;
            if (shownIcon[i] != icon) { shownIcon[i] = icon; changed = true; }
            if (changed || !elementCleared[i])
            {
                ClearSlotElement(i, icon, gray);
                elementCleared[i] = true;
            }
            if (own != null) key = own.CooldownKey;
        }
        slotHasIcon[i] = !string.IsNullOrEmpty(effectiveIcon);
        SetSlotReason(i, slotHasIcon[i] ? reason : Skills.SlotDisableReason.None);
        if (s.NotifyCooldownStart(key, out float remain, out float total))
        {
            StartSlotCooldown(i, remain, total);
            cooling[i] = true;
            return;
        }
        if ((changed || cooling[i]) && s.NotifyCooldownEnd(key)) EndSlotCooldown(i);
        cooling[i] = false;
    }

    /// <summary>
    /// UIMainPlayerInfo::vfunc_oa0_25 @0x1419f0280 (uimainplayerinfo.cpp:774) with SkillSlot::vfunc_23 @0x14175f0c0 (skillslot.cpp:880)
    /// on every quick slot: a cooldown started on <paramref name="key"/> (<see cref="Skills.SkillCooltimes.Started"/>). A slot whose
    /// skill shows it runs the slot's onCooldownStart(remain, total) and queues the gray and recharge refresh (FUN_1419f37f0(5)).
    /// STILL-OPEN: the ChromaSDK SetCooldown call.
    /// </summary>
    public void OnCooldownStarted(ulong key)
    {
        var w = World();
        for (int i = 0; i < SlotCount; i++)
        {
            if (!HasSlot(i)) continue;
            var e = Shown(i);
            if (!new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid).NotifyCooldownStart(key, out float remain, out float total)) continue;
            StartSlotCooldown(i, remain, total);
            QueueSlotRefresh(RefreshGray | RefreshRecharge);
        }
    }

    /// <summary>
    /// UIMainPlayerInfo::vfunc_oa0_26 @0x1419f0320 (:781) with SkillSlot::vfunc_24 @0x14175f180 (skillslot.cpp:892): a cooldown ended on
    /// <paramref name="key"/> (<see cref="Skills.SkillCooltimes.Ended"/>). A slot whose skill has no time left runs the slot's
    /// onCooldownEnd (the ready flash) and queues the gray and recharge refresh. STILL-OPEN: the ChromaSDK ResetCooldown call.
    /// </summary>
    public void OnCooldownEnded(ulong key)
    {
        var w = World();
        for (int i = 0; i < SlotCount; i++)
        {
            if (!HasSlot(i)) continue;
            var e = Shown(i);
            if (!new Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid).NotifyCooldownEnd(key)) continue;
            EndSlotCooldown(i);
            QueueSlotRefresh(RefreshGray | RefreshRecharge);
        }
    }

    /// <summary>
    /// Pushes every slot again (each SkillSlot's vfunc_8 rebuild): when the player state the slots read first arrives or is
    /// replaced (the own FieldAddUser's skill book, a Job packet), and for a bag change, where the client's UpdateSlotForItem
    /// (uimainplayerinfo.cpp:1357) rebinds the item's slot (vfunc_10) before queueing the gray refresh.
    /// </summary>
    public void RebindSlots()
    {
        for (int i = 0; i < SlotCount; i++) PushSlot(i);
    }

    /// <summary>SkillSlotBag::vfunc_ugc_2 @0x1417638f0 (skillslot.cpp:1624): a bag item's UGC icon arrived; the slot holding that
    /// item (FindSlotByItemUid, :1610: the first whose item uid is it) rebinds (vfunc_10), so its icon is CItem::GetIconPath's again.</summary>
    public void RefreshItemSlot(long uid)
    {
        if (uid == 0) return;
        for (int i = 0; i < SlotCount; i++)
            if (Shown(i).ItemUid == uid) { PushSlot(i); return; }
    }

    /// <summary>
    /// SkillSlot::vfunc_25 @0x14175fbf0 of slot <paramref name="i"/> (<see cref="Skills.SkillSlotState.Item"/>): the uid of the item
    /// the shown slot finds (by its uid, item id or skill), 0 when none; CKeyTable::GetQuickSlotItemUidByKey (keytable.cpp:1546)
    /// reads it through the main player info's GetSlot.
    /// </summary>
    public long SlotItemUid(int i)
    {
        if (i < 0 || i >= SlotCount) return 0;
        var e = Shown(i);
        return new Skills.SkillSlotState(World(), (uint)e.SkillId, e.ItemId, e.ItemUid).Item()?.Uid ?? 0;
    }

    /// <summary><see cref="SlotItemUid(int)"/> over a world the caller keeps, for the held key's check each frame. 0 B.</summary>
    public long SlotItemUid(int i, Skills.SlotWorld w)
    {
        if (i < 0 || i >= SlotCount) return 0;
        var e = Shown(i);
        return Skills.SkillSlotState.ItemOf(w, (uint)e.SkillId, e.ItemId, e.ItemUid)?.Uid ?? 0;
    }

    /// <summary>
    /// The skill, item id and item uid each slot shows (SkillSlot m_nSkillId, m_nItemId, m_nItemUid): the slot's own copy, which
    /// SkillSlotBag::vfunc_16 (skillslot.cpp:1635) builds from the current page (GetQuickSlotEntry) and
    /// <see cref="OnShortkeyPageNotify"/> reloads; a quick slot edit outside a skill set changes only this copy.
    /// </summary>
    readonly Ms2.Net.Packets.QuickSlotEntry[] slotFields = new Ms2.Net.Packets.QuickSlotEntry[SlotCount];
    /// <summary>The page <see cref="slotFields"/> came from; -1 until the bag is built from a key table.</summary>
    public int SlotFieldsPage { get; private set; } = -1;

    /// <summary>Slot <paramref name="i"/>'s own entry (<see cref="slotFields"/>); the first read builds them from the current
    /// page (vfunc_16).</summary>
    public Ms2.Net.Packets.QuickSlotEntry ShownEntry(int i) => i >= 0 && i < SlotCount ? Shown(i) : default;

    /// <summary>Port extension (the pad radial menu): the icon slot <paramref name="i"/> shows, as <see cref="GetBinding"/>
    /// picks it (the replacement's own icon first), "" for none.</summary>
    public string SlotIconName(int i)
    {
        if (i < 0 || i >= SlotCount) return "";
        var e = Shown(i);
        var s = new Skills.SkillSlotState(World(), (uint)e.SkillId, e.ItemId, e.ItemUid);
        return s.Replacement() is { } r && r.Icon.Length != 0 ? r.Icon : s.IconName() ?? "";
    }

    Ms2.Net.Packets.QuickSlotEntry Shown(int i)
    {
        if (SlotFieldsPage < 0 && Model.ServerKeys is { } t)
        {
            SlotFieldsPage = t.CurrentPage;
            for (int k = 0; k < SlotCount; k++)
                slotFields[k] = predicted != null ? predicted.Expected(t, t.CurrentPage, k) : t.Entry(t.CurrentPage, k);
        }
        return slotFields[i];
    }

    static readonly int[] UpdateOrder = { 4, 5, 6, 7, 0, 1, 2, 3, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24 };

    /// <summary>The quick slot edits sent and not yet answered (<see cref="Skills.QuickSlotPrediction"/>, not in the client):
    /// their slots show the server's expected answer at once, and a page notify, a timeout or a field move settles them.</summary>
    Skills.QuickSlotPrediction predicted;
    Skills.QuickSlotPrediction Predicted => predicted ??= new Skills.QuickSlotPrediction(ReshowSlot);
    /// <summary>The clock of <see cref="Predicted"/>'s timeout, in ms.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;
    /// <summary>The quick slot edits waiting for the server's answer.</summary>
    public int PredictedEdits => predicted?.Pending ?? 0;

    /// <summary>A slot of a settled or dropped edit on the shown page takes its expected entry (the page, or a later waiting
    /// edit's) and is pushed.</summary>
    void ReshowSlot(int page, int slot)
    {
        if (Model.ServerKeys is not { } t || page != t.CurrentPage || page != SlotFieldsPage || slot < 0 || slot >= SlotCount) return;
        ShowExpected(t, page, slot);
    }

    void ShowExpected(Ms2.Net.Packets.ServerKeyTable t, int page, int slot)
    {
        var e = Predicted.Expected(t, page, slot);
        if (e.IsEmpty) ClearSlot(slot); else slotFields[slot] = e;
        PushSlot(slot);
    }

    /// <summary>A mode 3 / 4 edit sent on the shown page: the slots the server is expected to change show it at once.</summary>
    void PredictMove(Ms2.Net.Packets.ServerKeyTable t, int page, int target, Ms2.Net.Packets.QuickSlotEntry q)
    {
        int at = Predicted.Move(t, page, target, q, NowMs(), out int source);
        if (page != t.CurrentPage || page != SlotFieldsPage) return;
        if (at >= 0) ShowExpected(t, page, at);
        if (source >= 0) ShowExpected(t, page, source);
    }

    /// <summary>The waiting edits sent <see cref="Skills.QuickSlotPrediction.TimeoutMs"/> ago or more are dropped: their slots
    /// show the server's page again.</summary>
    public void ExpirePredictions() { if (predicted is { Pending: > 0 }) predicted.Expire(NowMs()); }

    /// <summary>A field move: the waiting edits are dropped and their slots show the server's page; a later answer still
    /// reloads the slots through <see cref="OnShortkeyPageNotify"/>.</summary>
    public void DropPredictions() => predicted?.Clear(true);

    /// <summary>
    /// UIMainPlayerInfo::OnShortkeyPageNotify (uimainplayerinfo.cpp:997), which CKeyTable::SetQuickSlotPage (keytable.cpp:2547)
    /// posts from OnKeyTable mode 0 and 7 (keytable.cpp:285-370): setShortkeyPageNumber(cur + 1), then
    /// UpdateQuickSlots @0x1419f2560 (:1209) forced when the page changed. It walks the slots in the order 4..7, 0..3, 8..24: a
    /// slot whose page entry is empty empties (vfunc_11) and is pushed (vfunc_10); a slot whose entry equals its own is skipped
    /// unless forced; else it takes the entry and is pushed. A mode 7 while the key table is locked (a skill set) takes no pages
    /// and posts nothing (<see cref="Ms2.Net.Packets.ServerKeyTable.Apply"/>, keytable.cpp:355).
    /// </summary>
    public void OnShortkeyPageNotify(int prev, int cur)
    {
        ShortkeyPage = cur + 1;
        Bar.SetPage(ShortkeyPage);
        if (Model.ServerKeys is not { } t) return;
        bool force = prev != cur || SlotFieldsPage < 0;
        SlotFieldsPage = t.CurrentPage;
        predicted?.Reconcile(t);                                                // the waiting edits: confirmed, kept or dropped
        foreach (int i in UpdateOrder)
        {
            var e = predicted != null ? predicted.Expected(t, t.CurrentPage, i) : t.Entry(t.CurrentPage, i);
            if (!e.IsEmpty && !force && e.Equals(slotFields[i])) continue;
            if (e.IsEmpty) ClearSlot(i);                                        // vfunc_11
            else slotFields[i] = e;
            PushSlot(i);
        }
    }

    /// <summary>A KeyTable packet taken into <see cref="UiModel.ServerKeys"/>: when SetQuickSlotPage took its page
    /// (<see cref="Ms2.Net.Packets.ServerKeyTable.PageNotified"/>), the NotifyShortkeyPage it posts
    /// (<see cref="OnShortkeyPageNotify"/>); else the slots keep their own entries. Ours: a mode 0 while a skill set has the slots
    /// (a server that sends the whole table at a ride off, with an effect's set still on) leaves the set there; its pages are the
    /// player's own, which come back with the unlock.</summary>
    public void OnKeyTable()
    {
        if (Model.ServerKeys is { PageNotified: true, Locked: true } && Model.SkillSets.Current != null) { ApplySkillSet(); return; }
        if (Model.ServerKeys is { PageNotified: true } t) OnShortkeyPageNotify(SlotFieldsPage, t.CurrentPage);
    }

    // ---- the skill set (a mount's skill bar) -------------------------------------------------------------------------------

    /// <summary>
    /// CSkillSystem::ApplySkillSet @0x1417683d0 (skillslot.cpp:2624) of the own skill system's current set
    /// (<see cref="UiModel.SkillSets"/>): without a set the key table leaves skill set mode (<see cref="ReleaseSkillSet"/>);
    /// else the set fills the quick slots (<see cref="ApplySkillSetToQuickSlots"/>) and a set without slotLock loads the
    /// player's own layout of it (<see cref="LoadKeySetting"/>). MyPC::vfunc_120 / vfunc_121 call it after AddSkillSet /
    /// RemoveSkillSet of the ridee's skillSetID (mypc.cpp:3301-3305, :3354-3358).
    /// </summary>
    public void ApplySkillSet()
    {
        var set = Model.SkillSets.Current;
        if (set == null) { ReleaseSkillSet(); return; }
        ApplySkillSetToQuickSlots(set);
        if (!set.SlotLock) LoadKeySetting(set.KeySettingName);
    }

    /// <summary>
    /// CKeyTable::ApplySkillSetToQuickSlots @0x14142e8c0 (keytable.cpp:1780-1832): the key table is locked (m_nLocked 1: key sends
    /// and the server's mode 7 pages are ignored) and its pages emptied, keeping their count; without the current page nothing
    /// more. NotifySkillSetMode(true) turns the page buttons off (<see cref="OnSkillSetMode"/>). Then the slots in the update
    /// order 4..7, 0..3, 8..24 each empty (vfunc_11) and take the set's next skill id, else its next item id as the item's skill
    /// and the id (uid 0), both written to the page too. An item id without item data writes an empty entry and the slot is
    /// left as it is (the loop continues before SetFixed and vfunc_10). With slotLock the slot is fixed, so it can not be
    /// dragged on or cleared; then it is pushed (vfunc_10). A slot past the set's ids stays empty, fixed with slotLock.
    /// </summary>
    public void ApplySkillSetToQuickSlots(Skills.SkillSet set)
    {
        if (set == null || Model.ServerKeys is not { } t) return;
        predicted?.Clear(false);                                                // the set fills the slots and the page
        t.Locked = true;
        Model.Keys.Locked = true;
        t.ClearPages();
        if (!t.HasPage(t.CurrentPage)) return;
        OnSkillSetMode(true);
        if (Host?.Entity == null) return;                                       // FindMainPlayerInfo(0x4e5f)
        SlotFieldsPage = t.CurrentPage;
        var w = World();
        int skill = 0, item = 0;
        foreach (int i in UpdateOrder)
        {
            ClearSlot(i);                                                       // vfunc_11
            if (skill < set.SkillIds.Count)
            {
                var e = new Ms2.Net.Packets.QuickSlotEntry(set.SkillIds[skill++], 0, 0);
                t.SetEntry(t.CurrentPage, i, e);
                slotFields[i] = e;
            }
            else if (item < set.ItemIds.Count)
            {
                int itemId = Model.SurvivalSkins.Shown(set.ItemIds[item++]);    // FUN_14142f870 keeps the id in the Korean client
                if (w.ItemData(itemId) is not { } d)
                {
                    t.SetEntry(t.CurrentPage, i, default);
                    continue;
                }
                var e = new Ms2.Net.Packets.QuickSlotEntry(d.SkillId, itemId, 0);
                t.SetEntry(t.CurrentPage, i, e);
                slotFields[i] = e;
            }
            if (set.SlotLock) fixedSlots[i] = true;                             // SetFixed(1)
            PushSlot(i);                                                        // vfunc_10
        }
    }

    /// <summary>
    /// CKeyTable::ApplyItemListToQuickSlots @0x14142ece0 (keytable.cpp:1836-1870): locks the key table, empties quick slot
    /// pages keeping their count, posts NotifySkillSetMode(true), and fills the 25 slots in UpdateOrder (4..7, 0..3, 8..24)
    /// with (skill 0, itemIds[n], uid 0) for each n &lt; itemIds.Count, marking every slot fixed and pushing it.
    /// Used by UGC OX quiz host (FUN_140e00fd0, unit_140dfef30_ugcoxevent.cpp:657-674).
    /// </summary>
    public void ApplyItemListToQuickSlots(IReadOnlyList<int> itemIds)
    {
        if (Model.ServerKeys is not { } t) return;
        predicted?.Clear(false);                                                // the list fills the slots and the page
        t.Locked = true;
        Model.Keys.Locked = true;
        t.ClearPages();
        if (!t.HasPage(t.CurrentPage)) return;
        OnSkillSetMode(true);
        if (Host?.Entity == null) return;                                       // FindMainPlayerInfo(0x4e5f)
        SlotFieldsPage = t.CurrentPage;
        for (int n = 0; n < UpdateOrder.Length; n++)
        {
            int i = UpdateOrder[n];
            ClearSlot(i);                                                       // vfunc_11
            if (itemIds != null && n < itemIds.Count)
            {
                var e = new Ms2.Net.Packets.QuickSlotEntry(0, itemIds[n], 0);
                t.SetEntry(t.CurrentPage, i, e);
                slotFields[i] = e;
            }
            fixedSlots[i] = true;                                               // SetFixed(1)
            PushSlot(i);                                                        // vfunc_10
        }
    }

    /// <summary>
    /// CKeyTable::SendKeyTableMode7 @0x14142f700 (keytable.cpp:2021-2034): nothing unless locked; the quick slots empty
    /// (UIMainPlayerInfo::ClearQuickSlots @0x1419f2a90, vfunc_11 in the update order), the lock is lifted, NotifySkillSetMode(false)
    /// turns the page buttons on, the changed keys go out (SendKeysToServer), then KeyTable mode 7 asks the server for the
    /// pages, whose mode 7 answer fills the slots again (<see cref="OnShortkeyPageNotify"/>). Ours: the player's own pages, kept
    /// by the lock (<see cref="Ms2.Net.Packets.ServerKeyTable.Locked"/>), are shown at once, as a server may not answer.
    /// </summary>
    public void ReleaseSkillSet()
    {
        if (Model.ServerKeys is not { Locked: true } t) return;
        predicted?.Clear(false);
        if (Host?.Entity != null)
            foreach (int i in UpdateOrder)
            {
                ClearSlot(i);
                PushSlot(i);
            }
        t.Locked = false;                                                       // the player's own pages are back
        Model.Keys.Locked = false;
        OnSkillSetMode(false);
        Model.Keys.SendKeysToServer();
        Send(new Ms2.Net.Packets.KeyTableUnlockRequest());
        if (Host?.Entity == null) return;
        SlotFieldsPage = -1;                                                    // every slot takes its entry
        OnShortkeyPageNotify(t.CurrentPage, t.CurrentPage);
    }

    /// <summary>
    /// The NotifySkillSetMode post's listeners: UIMainPlayerInfo::OnSkillSetModeNotify @0x1419f1580 (uimainplayerinfo.cpp:1008)
    /// is EnablePageButton(!mode) (:1238, m_30.enablePageButton), and <see cref="SkillSetModeChanged"/> for the others
    /// (UIUpperHudDialog::OnSkillSetMode, uiupperhuddialog.cpp:602).
    /// </summary>
    internal void OnSkillSetMode(bool mode)
    {
        if (Host?.Entity != null) Bar.EnablePages(!mode);
        SkillSetModeChanged?.Invoke(mode);
    }

    /// <summary>NotifySkillSetMode(mode) for the other listeners.</summary>
    public event Action<bool> SkillSetModeChanged;

    /// <summary>The key setting file of a set: "keySetting_{name}.xml" in the character folder (keytable.cpp:2087, :2098).</summary>
    public static string KeySettingFile(string name) => $"keySetting_{name}.xml";

    /// <summary>
    /// CKeyTable::SaveKeySetting @0x14142f8b0 (keytable.cpp:2064-2091): the 25 slots' own item and skill ids in index order as
    /// &lt;ms2&gt;&lt;setting index itemId skillId/&gt; (FUN_14142f830: a survival skin's item as the default one) in the character folder. Nothing without the
    /// slot bar or a folder.
    /// </summary>
    public void SaveKeySetting(string name)
    {
        if (Host?.Entity == null || Host.Folder == null) return;
        var root = new System.Xml.Linq.XElement("ms2");
        for (int i = 0; i < SlotCount; i++)
        {
            var e = WithItem(Shown(i), Model.SurvivalSkins.Saved(Shown(i).ItemId));
            root.Add(new System.Xml.Linq.XElement("setting", new System.Xml.Linq.XAttribute("index", i),
                new System.Xml.Linq.XAttribute("itemId", (uint)e.ItemId), new System.Xml.Linq.XAttribute("skillId", (uint)e.SkillId)));
        }
        var doc = new System.Xml.Linq.XDocument(new System.Xml.Linq.XDeclaration("1.0", "utf-8", null), root);
        Host.Folder.Write(KeySettingFile(name), doc.Declaration + "\n" + root);
    }

    /// <summary>The entry with another item in the item's place (a survival skin's or its default one) and that item's skill.</summary>
    Ms2.Net.Packets.QuickSlotEntry WithItem(Ms2.Net.Packets.QuickSlotEntry e, int itemId) =>
        itemId == e.ItemId ? e : e with { ItemId = itemId, SkillId = World().ItemData(itemId) is { } d ? d.SkillId : e.SkillId };

    /// <summary>
    /// CKeyTable::LoadKeySetting @0x14142fc10 (keytable.cpp:2094-2145): with the file and its &lt;ms2&gt; root the pages are emptied
    /// (their count kept); each &lt;setting&gt; with an index 0..25 empties its slot (vfunc_11; 25 has no slot), and one with an
    /// item or skill id sets it on the current page (SetQuickSlotEntry, uid 0) and on the slot, which is pushed (vfunc_10).
    /// </summary>
    public void LoadKeySetting(string name)
    {
        if (Host?.Entity == null || Model.ServerKeys is not { } t) return;
        var text = Host.Folder?.Read(KeySettingFile(name));
        if (text == null) return;
        System.Xml.Linq.XElement root;
        try { root = System.Xml.Linq.XDocument.Parse(text).Root; }
        catch (System.Xml.XmlException) { return; }                           // TiXmlDocument::LoadFile fails
        if (root?.Name != "ms2") return;
        t.ClearPages();
        foreach (var n in root.Elements("setting"))
        {
            int index = Attr(n, "index", -1);
            int itemId = Attr(n, "itemId", 0), skillId = Attr(n, "skillId", 0);
            if (index < 0 || index >= SlotCount) continue;                    // above 25, or 25 (no slot)
            ClearSlot(index);                                                   // vfunc_11
            if (itemId == 0 && skillId == 0) continue;
            var e = WithItem(new Ms2.Net.Packets.QuickSlotEntry(skillId, itemId, 0), Model.SurvivalSkins.Shown(itemId));
            t.SetEntry(t.CurrentPage, index, e);
            slotFields[index] = e;
            PushSlot(index);                                                    // vfunc_10
        }
    }

    // GetIntAttr / GetUIntAttr: the attribute's number, else the default
    static int Attr(System.Xml.Linq.XElement e, string name, int def) =>
        long.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? unchecked((int)v) : def;

    /// <summary>GetHotkey(0) (skillslot.cpp:1235); GetHotkeyText (:1229) is its key name.</summary>
    int Hotkey(int slot)
    {
        var keys = Model.Keys;
        return SlotKeys.TryGetValue(slot, out var action) ? keys.FindKeyByActionAndPriority(action, 0) : keys.FindKeyByQuickSlot(slot, 0);
    }

    // ---- the quick slot edits ---------------------------------------------------------------------------------------------

    /// <summary>The KeyTable sends of the quick slot edits (FUN_140710590).</summary>
    public Action<Ms2.Net.Wire.IOutPacket> Send = _ => { };
    /// <summary>FUN_141275260(id, 1, 1): a system notice of a common string id.</summary>
    public Action<int> Notice = _ => { };
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): a notice box of a common string id.</summary>
    public Action<int> NoticeBox = _ => { };

    /// <summary>UIMainPlayerInfo::FUN_1419f29c0 (uimainplayerinfo.cpp:1288): every one of the 25 quick slots (in the update
    /// order) shows a skill; also 1 when the slot bar is not bound.</summary>
    public bool QuickSlotsFull()
    {
        if (Host?.Entity == null) return true;
        foreach (int i in UpdateOrder)
            if (Shown(i).SkillId == 0) return false;
        return true;
    }

    /// <summary>CQuestManagerCommon::IsQuestRewarded.</summary>
    public Func<int, bool> QuestRewarded = _ => false;

    /// <summary>The own player stands in a field (WorldService::GetLocalPlayer).</summary>
    public Func<bool> InField = () => true;

    /// <summary>
    /// UIMainPlayerInfo::vfunc_2 @0x1419f09e0 (uimainplayerinfo.cpp:946), an item that came into the bag:
    /// CKeyTable::FUN_14142f1c0 puts a job item (<see cref="Skills.QuickSlotEdit.JobItemSlot"/>) on its own slot when that is
    /// empty, no shown slot has the item and the job's quests are rewarded, and sends it. On a survival field of the global client
    /// only a survival item (the item file's survival mark) goes on by itself, by FUN_14142ef50: with a skill set on
    /// (m_nLocked 1) and no shown slot with the item, the first free slot takes it, and nothing is sent.
    /// The bag a server sends before its field comes in puts nothing on: there the client has no own player and no main bar yet
    /// (WorldService::FUN_141bbc580 ended the old field's), so a slot the player left empty stays empty over a channel change.
    /// </summary>
    public void OnItemAdded(Ms2.Net.Packets.EquipItem item)
    {
        if (Host?.Entity == null || Model.ServerKeys is not { } t || !InField()) return;
        bool survival = OnSurvivalField?.Invoke() == true;
        int slot = Skills.QuickSlotEdit.JobItemSlot(item.Id);
        if (survival ? !t.Locked : slot == -1 || !Shown(slot).IsEmpty) return;
        var w = World();
        if (w.ItemData(item.Id) is not { } d || survival && d.Survival == 0) return;
        int skill = Skills.QuickSlotEdit.ItemSkillId(w, d), page = t.CurrentPage;
        long uid = survival ? Skills.QuickSlotEdit.SlotUid(w, d, skill, item.Uid) : item.Uid;
        if (Skills.QuickSlotEdit.HasSlotMatch(Shown, skill, item.Id, uid, Skills.QuickSlotEdit.ShownSlotCount)) return;
        if (survival) slot = Skills.QuickSlotEdit.FirstFreeSlot(Shown);
        else if (!Skills.QuickSlotEdit.JobItemQuestsDone(Model.Player.JobGroup, QuestRewarded)) return;
        if (slot == -1 || !t.HasPage(page) || page != SlotFieldsPage) return;
        var e = new Ms2.Net.Packets.QuickSlotEntry(skill, item.Id, uid);
        t.SetEntry(page, slot, e);
        slotFields[slot] = e;
        fixedSlots[slot] = false;                                               // SetFixed(0)
        PushSlot(slot);                                                         // vfunc_10
        Model.Keys?.RebuildActionKeyMaps();
        if (!survival) Skills.QuickSlotEdit.Add(w, Model.IsFeatureEnabled, Send, Notice, skill, item.Id, uid, page, slot);
    }

    /// <summary>
    /// InvenSlot::vfunc_14 case 7 (invenslot.cpp:960), a bag item's right click in use mode 7: an item passing FUN_14053e460;
    /// its skill (FUN_141769320); a ride item with a UGC mesh and no UGC id: box 0x2e8 and nothing more. The uid sent is
    /// <see cref="Skills.QuickSlotEdit.SlotUid"/>. Then
    /// FUN_14092fac0 (<see cref="Skills.QuickSlotEdit.Append"/>) on the key table's page (CKeyTable::FUN_140a700b0).
    /// </summary>
    public bool AddItemFromBag(Items.Item item)
    {
        var d = item?.Data;
        if (d == null || !d.IsQuickSlotUsable) return false;
        var w = World();
        int skill = Skills.QuickSlotEdit.ItemSkillId(w, d);
        if (d.IsRideItem && d.HasCubeTextureMesh && item.Record?.Ugc is not { Uid: > 0 })
        {
            NoticeBox(Skills.QuickSlotEdit.RideUgcNotice);
            return false;
        }
        long uid = Skills.QuickSlotEdit.SlotUid(w, d, skill, item.Uid);
        int page = Model.ServerKeys?.CurrentPage ?? 0;
        if (!Skills.QuickSlotEdit.Append(w, Model.IsFeatureEnabled, Send, Notice, QuickSlotsFull(), skill, item.ItemId, uid, page)) return false;
        if (!w.SkillSetActive && Model.ServerKeys is { } t) PredictMove(t, page, -1, new Ms2.Net.Packets.QuickSlotEntry(skill, item.ItemId, uid));
        return true;
    }

    /// <summary>
    /// UISkillBookTreeDialog::RegisterShortcut @0x140ec91c0 (uiskillbookautodistributedialog.cpp:708), a skill book slot's right
    /// click: FUN_14092fac0 (<see cref="Skills.QuickSlotEdit.Append"/>) with the skill alone on the key table's page
    /// (CKeyTable::FUN_140a700b0).
    /// </summary>
    public bool AddSkillFromBook(int skillId)
    {
        int page = Model.ServerKeys?.CurrentPage ?? 0;
        var w = World();
        if (!Skills.QuickSlotEdit.Append(w, Model.IsFeatureEnabled, Send, Notice, QuickSlotsFull(), skillId, 0, 0, page)) return false;
        if (!w.SkillSetActive && Model.ServerKeys is { } t) PredictMove(t, page, -1, new Ms2.Net.Packets.QuickSlotEntry(skillId, 0, 0));
        return true;
    }

    /// <summary>
    /// The quick slot index of a name ("&lt;bag&gt;.&lt;i&gt;", i below 0x19), else -1: SkillSlotBag names its slots
    /// "SlotInfo.skill.0.&lt;i&gt;" (GetSlotName @0x1419f31f0, uimainplayerinfo.cpp:1424, with FUN_1417633f0(.., 0x19)) and
    /// SkillSlot::GetIndex is that i, which FUN_14092f690 sends as mode 3's slot (skillslot.cpp:522, :552). Slot i's key is the
    /// one bound to action 500001 + i (SkillSlot::FUN_141760a10 skillslot.cpp:1246; CKeyTable::InitKeys m_quickSlotActions,
    /// keytable.cpp:653; FindKeyByQuickSlot :1202), so with DefaultKey.xml slots 0-7 are Q W E R A S D F, 8-15 the keys 1-8
    /// (the slot labelled "2" is index 9), 16-21 Insert Home PageUp Delete End PageDown, and 22-24 have none.
    /// </summary>
    static int SlotIndex(string name) =>
        name != null && name.StartsWith(SlotBag + ".", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(SlotBag.Length + 1), System.Globalization.NumberStyles.None, null, out var i) && i < SlotCount ? i : -1;

    /// <summary>SkillSlot::IsFixed / SetFixed (m_bFixed, skillslot.cpp:387-396): set on the slots a slotLock skill set fills
    /// (<see cref="ApplySkillSetToQuickSlots"/>), cleared with the slot (vfunc_11, :497); a slot tooltip's remove hint and
    /// FUN_141761990 test it (skillslot.cpp:725, :1433).</summary>
    readonly bool[] fixedSlots = new bool[SlotCount];

    internal bool IsFixed(int slot) => fixedSlots[slot];

    /// <summary>SkillSlot::FUN_141761990 (skillslot.cpp:1433): IsFixed or a key bound slot (22..24).</summary>
    public bool IsFixedOrBound(int slot) => IsFixed(slot) || SlotKeys.ContainsKey(slot);

    /// <summary>SkillSlot::vfunc_11 @0x14175d3f0 (skillslot.cpp:491): the slot's skill, item and fixed flag cleared.</summary>
    void ClearSlot(int i)
    {
        slotFields[i] = default;
        fixedSlots[i] = false;
        slotHasIcon[i] = false;
        SetSlotReason(i, Skills.SlotDisableReason.None);
    }

    /// <summary>A SkillSlot of the bar.</summary>
    public bool IsDragSlot(string name) => SlotIndex(name) >= 0;

    /// <summary>DragSlot::vfunc_10: the slot pushed again.</summary>
    public void RefreshSlot(string name) { if (SlotIndex(name) is >= 0 and var i) PushSlot(i); }

    /// <summary>
    /// SkillSlot::vfunc_18 @0x14175d530 (skillslot.cpp:507). A fixed or key bound slot only pushes both again. Else by the source:
    /// - another quick slot: <see cref="Skills.QuickSlotEdit.Add"/> of the source's entry on this slot; when taken the two
    ///   slots swap their own entries, and with a skill set (FUN_140930d70) SetQuickSlotEntry writes both to the page;
    /// - a book slot (<see cref="SkillBookTreeController.BookSkillId"/>, BookSlot::FUN_140a366a0): Add of the skill alone; when
    ///   taken this slot holds it (the page is not written);
    /// - a bag slot (InvenSlot, <see cref="IInvenSlotOwner.InvenSlotUid"/>): <see cref="Skills.QuickSlotEdit.AddFromInventory"/>;
    ///   when taken this slot holds its entry, written to the page only with a skill set.
    /// Outside a skill set the page changes only by the server's KeyTable mode 0 / 7 (<see cref="OnShortkeyPageNotify"/>); there
    /// (ours) the slots do not take the client's copies but the slots the server is expected to change (<see cref="PredictMove"/>),
    /// which a refused or unanswered edit puts back. Then the source and this slot are pushed again (vfunc_10).
    /// - a worn red lapenshard slot (<see cref="ILapenshardSlotOwner.QuickSlotSkillOf"/>, skillslot.cpp:612-640): Add of its
    ///   skill alone, taken as a book's.
    /// </summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        int i = SlotIndex(name);
        if (i >= 0 && !IsFixedOrBound(i) && Model.ServerKeys is { } t)
        {
            int page = t.CurrentPage;                                           // CKeyTable::FUN_140a700b0
            var w = World();
            if (sourceOwner == this && SlotIndex(source) is var j and >= 0)
            {
                var from = Shown(j);
                var to = Shown(i);
                if (Skills.QuickSlotEdit.Add(w, Model.IsFeatureEnabled, Send, Notice, from.SkillId, from.ItemId, from.ItemUid, page, i))
                {
                    if (w.SkillSetActive)                                       // :531-545
                    {
                        slotFields[j] = to;                                     // skillslot.cpp:516-530
                        slotFields[i] = from;
                        t.SetEntry(t.CurrentPage, i, from);
                        t.SetEntry(t.CurrentPage, j, to);
                    }
                    else PredictMove(t, page, i, from);                         // ours: the slots the server swaps
                }
            }
            else if (sourceOwner is SkillBookTreeController book)
            {
                int skill = (int)book.BookSkillId(source);
                if (Skills.QuickSlotEdit.Add(w, Model.IsFeatureEnabled, Send, Notice, skill, 0, 0, page, i))
                {
                    var e = new Ms2.Net.Packets.QuickSlotEntry(skill, 0, 0);
                    if (w.SkillSetActive) slotFields[i] = e;
                    else PredictMove(t, page, i, e);                            // ours: the slots the server changes
                }
            }
            else if (sourceOwner is IInvenSlotOwner bag && bag.InvenSlotUid(source) is long uid)
            {
                if (Skills.QuickSlotEdit.AddFromInventory(w, Model.IsFeatureEnabled, Send, Notice, NoticeBox, uid, page, i) is { } e)
                {
                    if (w.SkillSetActive)                                       // skillslot.cpp:590-604
                    {
                        slotFields[i] = e;
                        t.SetEntry(t.CurrentPage, i, e);
                    }
                    else PredictMove(t, page, i, e);                            // ours: the slots the server changes
                }
            }
            else if (sourceOwner is ILapenshardSlotOwner lapen && lapen.QuickSlotSkillOf(source) is > 0 and var lapenSkill)
            {
                // skillslot.cpp:612-640: the worn red lapenshard's skill alone, as a book's
                if (Skills.QuickSlotEdit.Add(w, Model.IsFeatureEnabled, Send, Notice, lapenSkill, 0, 0, page, i))
                {
                    var e = new Ms2.Net.Packets.QuickSlotEntry(lapenSkill, 0, 0);
                    if (w.SkillSetActive) slotFields[i] = e;
                    else PredictMove(t, page, i, e);                            // ours: the slots the server changes
                }
            }
        }
        sourceOwner?.RefreshSlot(source);
        RefreshSlot(name);
    }

    /// <summary>GFxManager::FUN_1422aeed0(2): the cursor is over the UI, as last sampled (the host wires the movies' hit
    /// test). True by default: a drag off a slot returns it.</summary>
    public Func<bool> CursorOverUi = () => true;

    /// <summary>NotifyDragSlot::SlotDragEnd (notifydragslot.cpp:113-118) for a quick slot dropped on no drag slot: over the UI
    /// the slot is pushed again (vfunc_12); over the world it is emptied by SkillSlot::vfunc_17 @0x14175d2b0 (skillslot.cpp:463),
    /// the right click's remove without its icon tween (<see cref="RemoveSlot"/> is vfunc_14, the tween and then vfunc_17).</summary>
    public void SlotDropUnresolved(string name)
    {
        int i = SlotIndex(name);
        if (i < 0 || CursorOverUi()) { RefreshSlot(name); return; }
        DropSlotOff(i);
    }

    /// <summary>
    /// SkillSlot::vfunc_14 @0x14175d260 (skillslot.cpp:454) then vfunc_17 @0x14175d2b0 (:463), the right click: a fixed or key
    /// bound slot does nothing; else <see cref="Skills.QuickSlotEdit.Remove"/> of its own entry; refused, the slot is pushed again
    /// (vfunc_12); with a skill set the page slot FindQuickSlotBySkillAndItem @0x14142e150 finds is emptied; then the slot empties
    /// (vfunc_11) and is pushed. After the mode 5 send, CKeyTable::FUN_14142f470 (<see cref="Skills.QuickSlotEdit.PutBackJobItem"/>)
    /// may put the bag's job item of slot 8 or 9 back on the page (and on the slot when the page is the current one); it reads
    /// the shown slots before the slot empties, and vfunc_11 still empties the shown slot until the next page notify.
    /// vfunc_14 runs the icon tween (<see cref="StartIconTween"/>) after the fixed or bound check, before vfunc_17.
    /// Outside a skill set (ours) the slot the server empties (<see cref="Skills.QuickSlotPrediction.Remove"/>) and this slot show
    /// their expected entries instead of vfunc_11, so a refused or unanswered remove is put back.
    /// </summary>
    public void RemoveSlot(int i)
    {
        if (i < 0 || i >= SlotCount || IsFixedOrBound(i)) return;
        StartIconTween(i);                                                      // skillslot.cpp:458
        DropSlotOff(i);
    }

    /// <summary>SkillSlot::vfunc_17 (skillslot.cpp:463-483): the remove of <see cref="RemoveSlot"/> after its icon tween.</summary>
    void DropSlotOff(int i)
    {
        if (i < 0 || i >= SlotCount || IsFixedOrBound(i)) return;
        if (Model.ServerKeys is not { } t) return;
        int page = t.CurrentPage;
        var e = Shown(i);
        var w = World();
        int k = -1;
        if (!Skills.QuickSlotEdit.Remove(w, Send, Notice, e.SkillId, e.ItemId, e.ItemUid, page, i,
                () =>
                {
                    // ours: recorded over the page before the put back writes it, so the slot shows empty until the
                    // answer or the timeout, as vfunc_11 leaves it until the next page notify
                    k = Predicted.Remove(t, page, e.SkillId, e.ItemUid, NowMs());
                    Skills.QuickSlotEdit.PutBackJobItem(w, Model.IsFeatureEnabled, Send, Notice, Shown,
                        (slot, entry) => { t.SetEntry(page, slot, entry); if (page == t.CurrentPage && page == SlotFieldsPage) slotFields[slot] = entry; }, page, i,
                        () => Model.Keys?.RebuildActionKeyMaps());
                }))
        {
            PushSlot(i);                                                        // vfunc_12
            return;
        }
        if (w.SkillSetActive)                                                   // skillslot.cpp:470-480
        {
            int found = t.FindQuickSlotBySkillAndItem(e.SkillId, e.ItemId, e.ItemUid);
            if (found != -1) t.SetEntry(t.CurrentPage, found, default);
            ClearSlot(i);                                                       // vfunc_11
            PushSlot(i);
            return;
        }
        // ours: the slot the server empties (its first with the skill and uid) shows it, and this slot its expected entry
        if (page != SlotFieldsPage) { PushSlot(i); return; }
        if (k >= 0) ShowExpected(t, page, k);
        if (k != i) ShowExpected(t, page, i);
    }

    /// <summary>A clicked slot's key press (WorldService::FUN_141bc9fd0: the key queued as pressed).</summary>
    public Action<int> PressKey = _ => { };
    /// <summary>A clicked slot's skill without a key (FUN_14092f4e0, <see cref="Skills.QuickSlotEdit.UseSkillById"/>).</summary>
    public Action<uint> UseSkill = _ => { };
    /// <summary>Keyless click fallback for a UGCMapOX quick-slot item (<c>keytable.cpp:991-996</c>, <c>FUN_140dffeb0</c>).</summary>
    public Action<Items.ItemData> UseUgcOxSlotItem;
    /// <summary>GetKeyState(VK_SHIFT) &amp; 0x8000.</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>ShowSystemNotice(GetStringCommonByKey(key), 1, 1).</summary>
    public Action<string> NoticeText = _ => { };

    /// <summary>
    /// SkillSlot::vfunc_13 @0x14175cdd0 (skillslot.cpp:399), the click to use: <see cref="Skills.SkillSlotState.Click"/> of the
    /// current page's entry with the slot's key (<see cref="Hotkey"/>), then the slot pushed again (vfunc_10). The icon tween
    /// (<see cref="StartIconTween"/>) comes first.
    /// </summary>
    public void UseSlot(int i)
    {
        if (i < 0 || i >= SlotCount) return;
        StartIconTween(i);                                                      // skillslot.cpp:401
        var e = Shown(i);
        var click = new Skills.SkillSlotState(World(), (uint)e.SkillId, e.ItemId, e.ItemUid).Click(Hotkey(i));
        switch (click.Kind)
        {
            case Skills.SlotClickKind.Notice: Notice(click.Value); break;
            case Skills.SlotClickKind.NoticeText: NoticeText(click.TextKey); break;
            case Skills.SlotClickKind.Press: PressKey(click.Value); break;
            case Skills.SlotClickKind.Cast: UseSkill((uint)click.Value); break;
            case Skills.SlotClickKind.None:
                if (e.ItemId != 0 && Model?.Tables.Items.Get(e.ItemId) is { IsUgcMapOX: true } oxData)
                    UseUgcOxSlotItem?.Invoke(oxData);
                break;
        }
        PushSlot(i);
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse @0x142302210 (notifydragslot.cpp:33) for a quick slot: button 0 without shift (GetKeyState(VK_SHIFT),
    /// <see cref="ShiftHeld"/>) is vfunc_13 (<see cref="UseSlot"/>),
    /// button 1 (the right click) vfunc_14 (<see cref="RemoveSlot"/>), SkillSlot keeping DragSlot's vfunc_19 (0).
    /// </summary>
    bool SlotUse(object[] args)
    {
        int i = SlotIndex(args.ElementAtOrDefault(0) as string);
        if (i < 0) return false;
        int button = args.Length < 2 ? 0 : Convert.ToInt32(args[1], System.Globalization.CultureInfo.InvariantCulture);
        if (button == 0) { if (!ShiftHeld()) UseSlot(i); }
        else if (button == 1) RemoveSlot(i);
        else return false;
        return true;
    }

    /// <summary>The dismount button of the riding slots (shown for a mount with useRidingUI and enableRideOffUI): the host sends
    /// <see cref="RideOff.RequestFromUi"/>.</summary>
    public Action RideOffRequested;

    /// <summary>Raised when the player switches quick slot pages (onNextPage / onPrevPage -> CKeyTable::SetQuickSlotPage -> SendKeyTableMode8, keytable.cpp:2558).</summary>
    public event Action<int> QuickSlotPageChanged;

    /// <summary>FUN_140930d70 (uimainplayerinfo.cpp:1488-1489, 1504-1505; unit_14092f420_accountsessionstate.cpp:865-871):
    /// true when the local PC's skill system has a skill set (<see cref="UiModel.SkillSets"/>), blocking quick-slot page changes.</summary>
    public Func<bool> HasSkillSet;

    /// <summary>The own field is a Mushking Royale field of the global client (IsSurvivalField); null or false: the Korean rules.</summary>
    public Func<bool> OnSurvivalField;
    /// <summary>The rows are held by the field: the skill row open, the common row folded, no toggle.</summary>
    public bool RowsFixed { get; private set; }
    /// <summary>The two extra rows as they are drawn (true = folded).</summary>
    public bool SkillRowFolded => !RowsFixed && SkillMinimize;
    public bool CommonRowFolded => RowsFixed || CommonMinimize;

    /// <summary>OnLoadComplete's rows. The global client on a survival field: expansionSlotActive(0, 1), then
    /// enabledExpansionSlotToggle(0), and the player's own folding is kept for the next field; else (and in the Korean client)
    /// the toggles work and the rows are as the player left them. The client's bar loads again in each field; this one stays,
    /// so <see cref="FieldEntered"/> asks again.</summary>
    void ApplyRows()
    {
        RowsFixed = OnSurvivalField?.Invoke() == true;
        if (!RowsFixed) Bar.EnableRowToggles(true);
        Bar.FoldRows(SkillRowFolded, CommonRowFolded);
        if (RowsFixed) Bar.EnableRowToggles(false);
    }

    /// <summary>The own field changed: the rows go by the new field's rule.</summary>
    public void FieldEntered()
    {
        if (Host?.Entity != null && (OnSurvivalField?.Invoke() == true) != RowsFixed) ApplyRows();
    }

    /// <summary>One of the two extra quick slot rows was folded or unfolded. Ours: a change is written at once, the client writes the
    /// file when the bar goes.</summary>
    bool FoldRow(ref bool folded, object[] args)
    {
        if (args.Length == 0 || RowsFixed) return true;
        bool now = Ms2.Avm2.Rt.ToBoolean(args[0]);
        if (now == folded) return true;
        folded = now;
        SaveTransform();
        return true;
    }

    /// <summary>UIMainPlayerInfo::vfunc_53 (@0x1419eeb20, uimainplayerinfo.cpp:435-440).</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        s.SetAttr("skillMinimize", SkillMinimize);
        s.SetAttr("commonMinimize", CommonMinimize);
    }

    /// <summary>UIMainPlayerInfo::vfunc_54 (@0x1419eeb80, :443-448): a file without the two attributes leaves both rows as they are.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        s.GetAttr("skillMinimize", ref SkillMinimize);
        s.GetAttr("commonMinimize", ref CommonMinimize);
    }

    /// <summary>vfunc_53 does not call UIDialog's: the bar's file holds the two rows and no position.</summary>
    public override void SaveTransform()
    {
        if (Host?.Entity == null || Host.Folder == null) return;
        var s = new DialogSettings(TypeName);
        SaveSettings(s);
        Host.Folder.Write(TypeName + ".xml", s.ToString());
    }

    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        ApplyRows();
    }

    bool InSkillSet() => HasSkillSet != null ? HasSkillSet() : Model.SkillSets.Current != null;

    /// <summary>The quick slot page keys (key options, category 11): 300046 to 300048 show page 1 to 3, 300049 the next one. Neither
    /// data set's default table binds them.</summary>
    public const long FirstPageAction = 0x4940e, NextPageAction = 0x49411;

    /// <summary>The page action <paramref name="dik"/> is bound to, 0 for none.</summary>
    public static long PageActionOfKey(KeyTable keys, int dik)
    {
        if (dik <= 0 || keys == null) return 0;
        for (long a = FirstPageAction; a <= NextPageAction; a++)
            if (keys.IsKeyBoundToAction(dik, a)) return a;
        return 0;
    }

    /// <summary>The page change is refused while the local player has a skill set.</summary>
    public const string PageLockedKey = "s_err_cannot_change_shortkey_page";

    /// <summary>
    /// UIMainPlayerInfo::vfunc_13 (uimainplayerinfo.cpp:644-662), a key press on the shown bar: true when it takes the key. No
    /// local player, a held lift and build mode leave it to the scene; then FUN_1419f2b60 (:1320-1354): with a skill set any page
    /// key shows <see cref="PageLockedKey"/>, else 300046 to 300048 set that page and 300049 is the bar's next page button. Ours: the
    /// quiz host's item list locks the slots like a set; there the client's key turns to an emptied page and the items are gone.
    /// </summary>
    public bool PageKey(KeyTable keys, int dik, bool holdsLift, bool buildMode)
    {
        long action = PageActionOfKey(keys, dik);
        if (action == 0 || !Model.HasLocalPlayer || holdsLift || buildMode) return false;
        if (PagesLocked) NoticeText(PageLockedKey);
        else if (action == NextPageAction) NextPage();
        else if (Model.ServerKeys is { Loaded: true } t) SetQuickSlotPage(t, (int)(action - FirstPageAction));
        return true;
    }

    /// <summary>CKeyTable::SetQuickSlotPage(page, true) (@0x141431ae0, keytable.cpp:2546-2558): a page the table lacks changes
    /// nothing; else it posts NotifyShortkeyPage and sends mode 8, also for the page already shown.</summary>
    void SetQuickSlotPage(Ms2.Net.Packets.ServerKeyTable t, int page)
    {
        int was = t.CurrentPage;
        if (!t.SetCurrentPage(page)) return;
        OnShortkeyPageNotify(was, page);
        QuickSlotPageChanged?.Invoke(page);
    }

    /// <summary>A skill set (FUN_140930d70), or ours: the quiz host's item list. It empties the pages too and lies on the current
    /// one only, so another page would show empty slots and the items would be gone.</summary>
    bool PagesLocked => InSkillSet() || Model.ServerKeys is { Locked: true };

    /// <summary>UIMainPlayerInfo::OnNextPage (@0x1419f36c0, uimainplayerinfo.cpp:1502-1513).</summary>
    void NextPage()
    {
        if (PagesLocked) return;
        if (Model.ServerKeys is { Loaded: true } t)
        {
            if (t.PageCount > 0) SetQuickSlotPage(t, (t.CurrentPage + 1) % t.PageCount);
        }
        else { ShortkeyPage++; Bar.SetPage(ShortkeyPage); }
    }

    /// <summary>UIMainPlayerInfo::OnPrevPage (@0x1419f3630, uimainplayerinfo.cpp:1486-1499).</summary>
    void PrevPage()
    {
        if (PagesLocked) return;
        if (Model.ServerKeys is { Loaded: true } t)
        {
            if (t.PageCount > 0) SetQuickSlotPage(t, (t.CurrentPage + t.PageCount - 1) % t.PageCount);
        }
        else if (ShortkeyPage > 1) { ShortkeyPage--; Bar.SetPage(ShortkeyPage); }
    }

    /// <summary>Syncs the displayed 1-based page number from <see cref="UiModel.ServerKeys"/> (SetShortkeyPageNumber, uimainplayerinfo.cpp:1202).</summary>
    public void SyncQuickSlotPage()
    {
        if (Model.ServerKeys is { Loaded: true } t) ShortkeyPage = t.CurrentPage + 1;
        if (Host?.Entity != null) Bar.SetPage(ShortkeyPage);
    }

    public override bool OnCallback(string name, object[] args)
    {
        switch (name)
        {
            case "notifySlotUse": return SlotUse(args);
            case "onNextPage": NextPage(); return true;
            case "onPrevPage": PrevPage(); return true;
            case "onRideOff": RideOffRequested?.Invoke(); return true;   // UIMainPlayerInfo::OnRideOff (@0x1419f3370, :1446-1452)
            // :588-598: the toggle's argument is its new state, true for folded; without one nothing changes
            case "OnToggleSkillExpansionSlot": return FoldRow(ref SkillMinimize, args);
            case "OnToggleCommonExpansionSlot": return FoldRow(ref CommonMinimize, args);
        }
        return false;
    }
}
