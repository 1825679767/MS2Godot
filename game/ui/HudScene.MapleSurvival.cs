using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// Mushking Royale: the session's <see cref="MapleSurvivalManager"/> (CMapleSurvivalManager) and the lobby UIMapleSurvivalDialog
/// (0x4fc0, movie uimaplesurvivaldialog) as <see cref="MapleSurvivalDialogController"/>. The game menu entry 50 "survival"
/// toggles the lobby (the entry has no click action, so CUIService::ToggleDialog of its dialog id). The manager's state and season
/// changes refresh an open lobby (MushkingUI Lobby_OnState / Lobby_OnSeason, the restored client's maplesurvival.cpp).
/// </summary>
public partial class HudScene
{
    MapleSurvivalDialogController mapleSurvivalLobby;   // its C++ side, kept between opens
    MovieDialog mapleSurvivalMovie;                     // from open until the close's unload
    MapleSurvivalManager offlineSurvival;               // without a game server: a manager that sends nothing
    Action unwatchMapleSurvival;
    Action unwatchMapleSurvivalParty;
    MapleSurvivalPassDialogController mapleSurvivalPass;   // the pass window's C++ side (0x4fc1), kept between opens
    MovieDialog mapleSurvivalPassMovie;
    MapleSurvivalSkinDialogController mapleSurvivalSkin;   // the skin window's C++ side (0x4fc3), kept between opens
    MovieDialog mapleSurvivalSkinMovie;
    AvatarView mapleSurvivalSkinView;                     // the skin window's preview avatar, from its render target load until the unload
    /// <summary>The skin window's preview avatar (for the checks); null while none is made.</summary>
    public AvatarView MapleSurvivalSkinView => mapleSurvivalSkinView;
    MapleSurvivalBuyBundleDialogController mapleSurvivalBuyBundle;   // the buy bundle window (0x4fc2) while its movie is up
    MovieDialog mapleSurvivalBuyBundleMovie;
    Action unwatchMapleSurvivalBuyBundle;

    /// <summary>The manager the windows read: the session's, else an offline one.</summary>
    MapleSurvivalManager Survival => Net.LiveSession.Instance?.MapleSurvival ?? (offlineSurvival ??= HostSurvival(new MapleSurvivalManager()));

    /// <summary>The lobby while open, for checks.</summary>
    public MapleSurvivalDialogController MapleSurvivalLobby => mapleSurvivalLobby != null && !mapleSurvivalLobby.IsClosed && mapleSurvivalMovie != null ? mapleSurvivalLobby : null;

    /// <summary>The pass window while open, for checks.</summary>
    public MapleSurvivalPassDialogController MapleSurvivalPass => mapleSurvivalPass != null && !mapleSurvivalPass.IsClosed && mapleSurvivalPassMovie != null ? mapleSurvivalPass : null;

    /// <summary>The buy bundle window while open, for checks.</summary>
    public MapleSurvivalBuyBundleDialogController MapleSurvivalBuyBundle => mapleSurvivalBuyBundle != null && !mapleSurvivalBuyBundle.IsClosed && mapleSurvivalBuyBundleMovie != null ? mapleSurvivalBuyBundle : null;

    /// <summary>The skin window while open, for checks.</summary>
    public MapleSurvivalSkinDialogController MapleSurvivalSkin => mapleSurvivalSkin != null && !mapleSurvivalSkin.IsClosed && mapleSurvivalSkinMovie != null ? mapleSurvivalSkin : null;

    /// <summary>The manager's host calls: the strings, ShowSystemNotice(text, 2, 1), the system sounds and the pass mode feature.
    /// The HUD model is made after the session is watched, so each is looked up when used.</summary>
    MapleSurvivalManager HostSurvival(MapleSurvivalManager m)
    {
        m.CommonByKey = key => hudModel?.Tables?.Common(key) ?? "";
        m.Common = id => hudModel?.Tables?.Common(id) ?? "";
        m.SystemLine = text => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, 2, true); };
        m.SystemNotice = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, kind, true); };
        m.Sound = key => FieldAudio.Instance?.PlayUi(key);
        m.Gms2 = () => Net.LiveSession.Instance?.GameProfile?.IsGms2 == true;
        m.PassMode = () => hudModel?.IsFeatureEnabled(MapleSurvivalManager.PassModeFeature) == true;
        // the squad register reads the party (CPartyManager) at the click: in a party, the chief, the member count, the squad flag
        m.Party = () => partyBook is not { } book ? default
            : new MapleSurvivalManager.SquadParty(book.IsInParty, book.IsLeader(Net.LiveSession.Instance?.CharacterId ?? 0), book.Members.Count, book.SurvivalSquadRegistered);
        // the global client's own rules
        m.OnSurvivalField = OnGlobalSurvivalField;
        m.SoloShutdown = () => Net.LiveSession.Instance?.EventStates.IsEnabled("ShutdownMapleSurvival") == true;
        m.SquadShutdown = () => Net.LiveSession.Instance?.EventStates.IsEnabled("ShutdownMapleSurvivalSquad") == true;
        m.TableOpen = () => hudModel is not { Tables.MapleSurvival: { } table } || table.IsOpen(hudModel.Now);
        m.SkinName = id => hudModel?.Tables?.MapleSurvivalSkinName(id) ?? "";
        m.SkinKnown = (slot, id) => hudModel?.Tables?.MapleSurvival is not { } skins || skins.Skins.GetValueOrDefault(id)?.Slot == slot;
        m.ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind);
        m.MedalNotice = (id, text) => EnsureRewardNotify().ShowIconNotice(hudModel?.Tables?.MapleSurvival?.Skins.GetValueOrDefault(id)?.MainImagePath ?? "", text, 1);
        return m;
    }

    /// <summary>The game menu's entry 50 on the global client (@0x140d4d8a0): while the mode is not open a closed window stays closed and
    /// a notice names its next open time, or says that there is none.</summary>
    bool MapleSurvivalMenuClosed(bool shown)
    {
        if (shown || !Survival.Gms2() || Survival.IsOpen) return false;
        SystemNoticeText(MapleSurvivalManager.ClosedText(hudModel?.Tables?.MapleSurvival?.NextOpen(hudModel.Now),
            key => hudModel?.Tables?.Common(key) ?? ""), 1, true);
        return true;
    }

    /// <summary>The pass window's refresh on the party book's messages; once per scene, after <see cref="WatchParty"/> (which is what
    /// sets <c>partyBook</c>: the book is not known when <see cref="WatchMapleSurvival"/> runs from BuildHud).</summary>
    void WatchMapleSurvivalParty()
    {
        if (partyBook == null || unwatchMapleSurvivalParty != null) return;
        unwatchMapleSurvivalParty = MapleSurvivalPassDialogController.FollowParty(partyBook, () => MapleSurvivalPass);
    }

    void WatchMapleSurvival()
    {
        unwatchMapleSurvival?.Invoke();
        unwatchMapleSurvival = null;
        var m = HostSurvival(Survival);
        Action onState = () => MapleSurvivalLobby?.RefreshState();
        Action onSeason = () => MapleSurvivalLobby?.RefreshSeason();
        m.StateChanged += onState;
        m.LobbySeasonChanged += onSeason;
        Action passState = () => MapleSurvivalPass?.RefreshState();
        Action passSeason = () => MapleSurvivalPass?.RefreshSeason();
        Action passRecord = () => MapleSurvivalPass?.RefreshRecord();
        Action passSkins = () => { MapleSurvivalPass?.RefreshSkins(); MapleSurvivalSkin?.RefreshSkins(); };   // Pass_OnSkins, Skin_OnSkins
        m.StateChanged += passState;
        m.PassSeasonChanged += passSeason;
        m.RecordChanged += passRecord;
        m.SkinsChanged += passSkins;
        Action menuState = () => gameMenu?.OnSurvivalState();       // UIGameMenuDialog::OnNotifySurvivalState
        m.StateChanged += menuState;
        Action passItem = () => CastItemSkill(BagItem(m.PassItemUid));
        m.PassItemDue += passItem;
        var items = Net.LiveSession.Instance?.Items;
        Action<long> passItemChanged = _ => MapleSurvivalPass?.RefreshPassItem();
        Action<Ms2.Net.Packets.EquipItem, bool> passItemRemoved = (_, _) => MapleSurvivalPass?.RefreshPassItem();
        if (items != null) { items.Changed += passItemChanged; items.Removed += passItemRemoved; }
        WatchSurvivalGame(m);
        unwatchMapleSurvival = () =>
        {
            m.PassItemDue -= passItem;
            if (items != null) { items.Changed -= passItemChanged; items.Removed -= passItemRemoved; }
            UnwatchSurvivalGame();
            m.StateChanged -= onState;
            m.LobbySeasonChanged -= onSeason;
            m.StateChanged -= passState;
            m.PassSeasonChanged -= passSeason;
            m.RecordChanged -= passRecord;
            m.SkinsChanged -= passSkins;
            m.StateChanged -= menuState;
            if (mapleSurvivalPassMovie != null) { mapleSurvivalPassMovie.Host.Unload(); mapleSurvivalPassMovie.QueueFree(); mapleSurvivalPassMovie = null; }
            mapleSurvivalPass = null;
            FreeMapleSurvivalSkinMovie();
            mapleSurvivalSkin = null;
            if (mapleSurvivalMovie != null) { mapleSurvivalMovie.Host.Unload(); mapleSurvivalMovie.QueueFree(); mapleSurvivalMovie = null; }
            mapleSurvivalLobby = null;
        };
    }

    void UnwatchMapleSurvival()
    {
        unwatchMapleSurvivalParty?.Invoke();
        unwatchMapleSurvivalParty = null;
        unwatchMapleSurvival?.Invoke();
        unwatchMapleSurvival = null;
        unwatchMapleSurvivalBuyBundle?.Invoke();   // the session's bundle slot outlives the HUD
        UnwatchSurvivalGame();           // already run by the lobby's unwatch above; named here so the teardown reaches it plainly
    }

    /// <summary>The menu entry, for the live check.</summary>
    internal void MapleSurvivalMenuScripted() => GameMenuToggle(MapleSurvivalDialogController.UiId);

    void ToggleMapleSurvival()
    {
        if (MapleSurvivalLobby is { } open) { open.Close(); return; }
        OpenMapleSurvival();
    }

    /// <summary>OpenDialog(0x4fc0): the lobby movie over the manager; its OnLoadComplete shows the state and the season.</summary>
    void OpenMapleSurvival()
    {
        if (MapleSurvivalLobby != null || GuideRefusesOpen(MapleSurvivalDialogController.Name)) return;
        if (mapleSurvivalMovie != null) { mapleSurvivalMovie.Host.Unload(); mapleSurvivalMovie.QueueFree(); mapleSurvivalMovie = null; }
        var survival = Survival;
        if (mapleSurvivalLobby == null || mapleSurvivalLobby.Survival != survival)
        {
            var c = mapleSurvivalLobby = new MapleSurvivalDialogController(survival)
            {
                CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
                SystemNotice = text => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, 2, true); },
                Table = () => hudModel?.Tables?.MapleSurvival,
                FeatureEnabled = id => hudModel?.IsFeatureEnabled(id) == true,
                SeasonRewardUrl = () => hudModel?.Tables?.MapleSurvivalSeasonRewardUrl ?? "",
                // OpenMapleSurvivalRanking: UIGameRankingDialog::SelectCategory(type, sub), then OpenDialog(0x4f24).
                OpenRanking = (type, sub) => { EnsureGameRanking().SelectCategory(type, sub); OpenGameRanking(null); },
                CurrentSeason = SurvivalSeason,
            };
            c.Unloaded += () =>
            {
                if (mapleSurvivalLobby != c) return;
                mapleSurvivalMovie?.Host.Unload();
                mapleSurvivalMovie?.QueueFree();
                mapleSurvivalMovie = null;
            };
        }
        mapleSurvivalMovie = new MovieDialog(assets, mapleSurvivalLobby, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(mapleSurvivalMovie);
    }

    /// <summary>The running season of SeasonData_MapleSurvival.</summary>
    Ms2.Formats.World.SeasonDataTable.Season SurvivalSeason() =>
        hudModel?.Tables?.SeasonTable("MapleSurvival")?.Current(GuildServerTime(), Ms2.Net.MsTime.CalcZoneOffset);

    bool HasMerets(long price) => hudModel is { HasLocalPlayer: true } && Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) >= price;

    /// <summary>The global pass window's OnFadeInComplete (<see cref="MapleSurvivalManager.OpensPassAt"/>).</summary>
    public void SurvivalPassOnFadeIn()
    {
        if (Survival.OpensPassAt(Net.LiveSession.Instance?.FieldId)) OpenMapleSurvivalPass();
    }

    void ToggleMapleSurvivalPass()
    {
        if (MapleSurvivalPass is { } open) { open.Close(); return; }
        OpenMapleSurvivalPass();
    }

    /// <summary>OpenDialog(0x4fc1): the pass window over the same manager (game menu entry 50 with the pass mode feature 160).</summary>
    void OpenMapleSurvivalPass()
    {
        if (MapleSurvivalPass != null || GuideRefusesOpen(MapleSurvivalPassDialogController.Name)) return;
        if (mapleSurvivalPassMovie != null) { mapleSurvivalPassMovie.Host.Unload(); mapleSurvivalPassMovie.QueueFree(); mapleSurvivalPassMovie = null; }
        var survival = Survival;
        if (mapleSurvivalPass == null || mapleSurvivalPass.Survival != survival)
        {
            var c = mapleSurvivalPass = new MapleSurvivalPassDialogController(survival)
            {
                CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
                SystemNotice = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, kind, true); },
                Table = () => hudModel?.Tables?.MapleSurvival,
                FeatureEnabled = id => hudModel?.IsFeatureEnabled(id) == true,
                SeasonRewardUrl = () => hudModel?.Tables?.MapleSurvivalSeasonRewardUrl ?? "",
                OpenRanking = (type, sub) => { EnsureGameRanking().SelectCategory(type, sub); OpenGameRanking(null); },
                OpenSkinWindow = OpenMapleSurvivalSkin,
                PassBundleActive = () => Net.LiveSession.Instance?.MapleSurvivalPassBundle.On == true,
                OpenBuyBundle = OpenMapleSurvivalBuyBundle,
                CurrentSeason = SurvivalSeason,
                Now = () => hudModel?.Now ?? DateTime.UnixEpoch,
                HasMerets = HasMerets,
                BagItem = BagItem,
            };
            c.Unloaded += () =>
            {
                if (mapleSurvivalPass != c) return;
                mapleSurvivalPassMovie?.Host.Unload();
                mapleSurvivalPassMovie?.QueueFree();
                mapleSurvivalPassMovie = null;
            };
        }
        mapleSurvivalPassMovie = new MovieDialog(assets, mapleSurvivalPass, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(mapleSurvivalPassMovie);
    }

    /// <summary>
    /// OpenDialog(0x4fc2) from the pass window's buy while the pass bundle event runs: UIMapleSurvivalBuyBundleDialog over the
    /// session's bundle slot. MushkingUI::BuyBundle_OnBundle (the slot set or cleared) refreshes the open window, which closes once
    /// the bundle is gone.
    /// </summary>
    void OpenMapleSurvivalBuyBundle()
    {
        if (MapleSurvivalBuyBundle != null || Net.LiveSession.Instance is not { } live) return;
        if (GuideRefusesOpen(MapleSurvivalBuyBundleDialogController.Name)) return;
        unwatchMapleSurvivalBuyBundle?.Invoke();
        if (mapleSurvivalBuyBundleMovie != null) { mapleSurvivalBuyBundleMovie.Host.Unload(); mapleSurvivalBuyBundleMovie.QueueFree(); mapleSurvivalBuyBundleMovie = null; }
        var c = mapleSurvivalBuyBundle = new MapleSurvivalBuyBundleDialogController(Survival)
        {
            Bundle = live.MapleSurvivalPassBundle,
            CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
            SystemNotice = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, kind, true); },
            SeasonPrice = () => hudModel?.Tables?.MapleSurvival?.OnSale(hudModel.Now, Survival.SeasonId)?.PassPrice ?? 0,
            HasMerets = HasMerets,
        };
        Action changed = () => { if (!c.IsClosed) c.Refresh(); };
        live.MapleSurvivalPassBundle.Changed += changed;
        unwatchMapleSurvivalBuyBundle = () =>
        {
            unwatchMapleSurvivalBuyBundle = null;
            live.MapleSurvivalPassBundle.Changed -= changed;
        };
        var m = mapleSurvivalBuyBundleMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            unwatchMapleSurvivalBuyBundle?.Invoke();
            m.Host.Unload();
            m.QueueFree();
            if (mapleSurvivalBuyBundleMovie == m) { mapleSurvivalBuyBundleMovie = null; mapleSurvivalBuyBundle = null; }
        };
        uiRoot.AddChild(m);
    }

    /// <summary>OnItemSelect's preview on the window avatar: category 0 the tail row, 1 the mount item (ShowRidee with the
    /// item's ridee row), 2 the glider item (its glide row).</summary>
    void PreviewMapleSurvivalSkin(int category, int value)
    {
        if (mapleSurvivalSkinView is not { } view) return;
        if (category == 0) { view.PreviewSkinTail(value); return; }
        var item = hudModel?.Tables?.Items?.Get(value);
        if (category == 1) view.PreviewSkinRide(value, item?.IsRideItem == true, item?.RideeId ?? 0);
        else if (category == 2 && item != null)
            view.PreviewSkinGlide((slotGlides ??= Ms2.Ui.Skills.GlideDataTable.Shared(assets.Packs)).Find(item.GlideItemId));
    }

    void FreeMapleSurvivalSkinMovie()
    {
        mapleSurvivalSkinView?.QueueFree();
        mapleSurvivalSkinView = null;
        if (mapleSurvivalSkinMovie != null) { mapleSurvivalSkinMovie.Host.Unload(); mapleSurvivalSkinMovie.QueueFree(); mapleSurvivalSkinMovie = null; }
    }

    /// <summary>
    /// The pass window's "+" on a skin slot (OnSkinPlus, the restore's maplesurvivalpassdialog.cpp:760-775): SetSlot on the skin window,
    /// then OpenDialog(0x4fc3) while it is closed, else its layer raised and its list refreshed. The movie's m_skinPreview loads
    /// "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;": the character window's paper doll of the local player at the Mushking shrink
    /// (1 + the scale of additional effect 71000068 level 1, as AdditionalCli scales the body) with the dialog's camera
    /// (minimum distance 300, the target 30 lower).
    /// </summary>
    void OpenMapleSurvivalSkin(int slot)
    {
        var survival = Survival;
        if (mapleSurvivalSkin == null || mapleSurvivalSkin.Survival != survival)
        {
            FreeMapleSurvivalSkinMovie();
            var made = mapleSurvivalSkin = new MapleSurvivalSkinDialogController(survival)
            {
                CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
                SystemNotice = text => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, 1, true); },
                Table = () => hudModel?.Tables?.MapleSurvival,
                SkinName = id => hudModel?.Tables?.MapleSurvivalSkinName(id) ?? "",
                SkinDescription = id => hudModel?.Tables?.MapleSurvivalSkinDescription(id) ?? "",
                HasLocalPlayer = () => GetTree().GetFirstNodeInGroup(Player.Group) is Player,
                RotateLimit = avatarLimit ??= AvatarRotateLimit.FromConstants(assets.Packs),
                StopTail = () => mapleSurvivalSkinView?.StopSkinTail(),
                PreviewSkin = PreviewMapleSurvivalSkin,
            };
            made.Unloaded += () => { if (mapleSurvivalSkin == made) FreeMapleSurvivalSkinMovie(); };
        }
        var c = mapleSurvivalSkin;
        c.SetSlot(slot);
        if (MapleSurvivalSkin != null)
        {
            uiRoot.MoveChild(mapleSurvivalSkinMovie, -1);   // SetTopMostLayer
            c.RefreshSkins();
            return;
        }
        if (GuideRefusesOpen(MapleSurvivalSkinDialogController.Name)) return;
        FreeMapleSurvivalSkinMovie();
        var m = mapleSurvivalSkinMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        string avatar = "img://" + m.Host.Id + ":avatar/";
        float scale = 1f + (hudModel?.Tables?.Additional.GetLevel(MapleSurvivalSkinDialogController.ShrinkEffect, 1)?.Scale ?? 0f);
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.Avatar == null) return null;
                if (mapleSurvivalSkinView == null && AvatarView.SizeOf(url) is { } size
                    && (mapleSurvivalSkinView = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.Avatar,
                        MapleSurvivalSkinDialogController.CameraMinDistance, modelScale: scale,
                        targetDrop: MapleSurvivalSkinDialogController.CameraTargetDrop)) != null)
                    AddChild(mapleSurvivalSkinView);
                return mapleSurvivalSkinView?.Image;
            };
        uiRoot.AddChild(m);
    }
}
