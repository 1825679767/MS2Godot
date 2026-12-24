namespace Ms2.Ui.Hud;

/// <summary>
/// What the HUD does for each game menu entry (<see cref="GameMenuTable.Defs"/>): the entry's click is its m_onClick
/// (<see cref="GameMenuDef.Action"/>) or, without one, CUIService::ToggleDialog(m_nUiId) (UIGameMenuDialog::vfunc_28
/// @0x141936e30). An entry is bound when the HUD answers its action or its dialog id, and otherwise it is listed in
/// <see cref="NotPorted"/> with the reason: a click on it does nothing and never falls back to another dialog. The lists name
/// the ids HudScene.GameMenuToggle and the actions HudScene.GameMenuAction answer (<see cref="BoundUiIds"/>,
/// <see cref="BoundActions"/>); GameMenuBindingsTests read those two methods and fail when the lists and the code differ.
/// </summary>
public static class GameMenuBindings
{
    /// <summary>The dialog ids the HUD toggles for entries without an m_onClick (and for the key rows that name them).</summary>
    public static readonly IReadOnlySet<int> BoundUiIds = new HashSet<int>
    {
        0x4e42, 0x4e49, 0x4e4d, 0x4e4f, 0x4f25, 0x4efa, 0x4e21, 0x2711, 0x4e2d, 0x4f2d, 0x4e3e, 0x4e73, 0x4e97, 0x4f0c, 0x4f1e, 0x4eda,
        0x4ef6, 0x4f0b, 0x4f53, 0x4f67, 0x4f6d, 0x4f8c, 0x4f24, 0x4f87,
        // not an entry's id: the quest button (0x4f56), the dynamic action and chat emoticon windows
        0x4f56, 0x4e7a, 0x4f80,
        // the arena (0x4f04): entry 19's action and the key row 400020 name it
        0x4f04,
        // toggled for an entry's action: job change (0x4f6b, entry 54) and attend (0x4eb8, entry 38)
        0x4f6b, 0x4eb8,
        // the pad menu bar (UIGamePadMenuDialog), key row 800004
        0x4f63,
        // toggled by entry 35's action once the package is open (FUN_14193c3c0)
        0x4f2f,
        // the pet window (0x4f38): entry 39 and the key row 400035
        0x4f38,
        // the beauty list (entry 17 "beauty", key row 400024)
        0x4efe,
        // the arcade window (0x4efd): entry 6
        0x4efd,
        // entry 15 "ugcshop" (FUN_14193b630), after CTradeManagerEx::CanStartTrade
        0x4ec1,
        // the manufacture status window (0x4ec9): the key row 400019
        0x4ec9,
        // the cash attendance window (0x4eb9): entry 53
        0x4eb9,
        // the stamp board (0x4f33): entry 37's action opens it, the toggle by id is the same opener
        0x4f33,
        // the time run board (0x4f43): entry 41's action opens it, the toggle by id is the same opener
        0x4f43,
        // the long term attendance gift window (0x4f98): entry 64's action opens it
        0x4f98,
        // the rock paper scissors window (0x4f5f): entry 47's action opens it, the toggle by id is the same opener
        0x4f5f,
        // the gallery window (0x4f59): entry 45's action opens it, the toggle by id is the same opener
        0x4f59,
        // the couple dance event window (0x4f71): entry 57's action opens it, the toggle by id is the same opener
        0x4f71,
        // the collect item group window (0x4f81): entry 60 has no action, so the toggle by id opens it
        0x4f81,
        // the bingo event window (0x4f83): entry 61 has no action, so the toggle by id opens it
        0x4f83,
        // the UGC camera (key row 400008; the menu's OnCamera button, FUN_14193e760)
        0x4e5b,
        // the VIP / Premium Club window (0x4f1b): entry 23 "vip" (FUN_14193bda0, feature 0x4a)
        0x4f1b,
        // the cash shop window (0x4ebc): entry 16 "cashshop" (FUN_14193b5b0, gated by CCashMarketMan::GetFlag)
        0x4ebc,
        // the Mushking Royale lobby (0x4fc0): entry 50 "survival" with the pass mode (feature 160) off, the pass window (0x4fc1) with it on
        0x4fc0, 0x4fc1,
        // the fishing book (0x4ee6): an extended server's entry "fishingbook"
        0x4ee6,
        // the web browser (0x4e6a): entries 14 / 36 "maver" and the key row 400015 (with no page backend, the maview home opens in
        // the system browser)
        0x4e6a,
    };

    /// <summary>The m_onClick handlers the HUD answers.</summary>
    public static readonly IReadOnlySet<string> BoundActions = new HashSet<string>
    {
        GameMenuActions.OpenLearningQuest, GameMenuActions.ToggleSystemShop, GameMenuActions.ToggleChangeJob,
        GameMenuActions.ToggleFamePointBoard, GameMenuActions.ToggleDungeonSearch, GameMenuActions.ToggleArena,
        GameMenuActions.ToggleAttend, GameMenuActions.ToggleMentoring, GameMenuActions.SelectCharacter, GameMenuActions.GameEnd, GameMenuActions.WorldChampion,
        GameMenuActions.LevelUpPackage, GameMenuActions.TogglePetSystem, GameMenuActions.ToggleUgcShop, GameMenuActions.ToggleUgcDesign,
        GameMenuActions.TogglePayback, GameMenuActions.OpenStampEvent, GameMenuActions.ToggleTimeRun, GameMenuActions.ToggleCashAttend,
        GameMenuActions.OpenLongTermAttendGift, GameMenuActions.ToggleRps, GameMenuActions.ToggleGallery,
        GameMenuActions.ToggleVip, GameMenuActions.ToggleCashShop, GameMenuActions.ReturnHome, GameMenuActions.ToggleCoupleDance,
        GameMenuActions.BeautyHair, GameMenuActions.BeautySkin, GameMenuActions.BeautyItem, GameMenuActions.EpicRestart, GameMenuActions.SkyFortress,
        GameMenuActions.ToggleFieldRewards,
    };

    /// <summary>Entries whose click does nothing yet, by entry id, with the client handler and the reason.</summary>
    public static readonly IReadOnlyDictionary<int, string> NotPorted = new Dictionary<int, string>
    {
        [40] = "live: the platform's live cam handler (Unk_GmNet vfunc_66) has no counterpart",
    };

    /// <summary>The dialogs a key row (ExecuteActionKey, <see cref="FieldShortcuts"/>) toggles without a game menu entry that the HUD
    /// answers itself: the dungeon room (0x4ebd), the dungeon finder (0x4f84) and the older dungeon search (0x4f1c).</summary>
    public static readonly IReadOnlySet<int> FieldKeyBound = new HashSet<int> { 0x4ebd, 0x4f84, 0x4f1c };

    /// <summary>Key rows whose dialog has no game menu entry and is not ported, by dialog id.</summary>
    public static readonly IReadOnlyDictionary<int, string> KeyOnlyNotPorted = new Dictionary<int, string>
    {
    };

    /// <summary>Whether a key row's dialog is answered by the HUD or listed as not ported (every other id is unbound).</summary>
    public static State StateOfKeyDialog(int uiId)
    {
        if (BoundUiIds.Contains(uiId) || FieldKeyBound.Contains(uiId)) return State.Bound;
        if (KeyOnlyNotPorted.ContainsKey(uiId)) return State.NotPortedListed;
        foreach (var d in GameMenuTable.Defs)
            if (d.UiId == uiId && NotPorted.ContainsKey(d.Id)) return State.NotPortedListed;
        return State.Unbound;
    }

    /// <summary>The state of one entry's click.</summary>
    public enum State
    {
        /// <summary>The HUD answers the action or the dialog id.</summary>
        Bound,
        /// <summary>The entry is listed in <see cref="NotPorted"/>.</summary>
        NotPortedListed,
        /// <summary>A group heading: its click opens its sub menu, there is no handler.</summary>
        Group,
        /// <summary>Neither bound nor listed: a click does nothing and nobody knows.</summary>
        Unbound,
    }

    public static State StateOf(GameMenuDef def)
    {
        if (def.Action == null && def.UiId == 0) return NotPorted.ContainsKey(def.Id) ? State.NotPortedListed : State.Group;
        if (NotPorted.ContainsKey(def.Id)) return State.NotPortedListed;
        if (def.Action != null) return BoundActions.Contains(def.Action) ? State.Bound : State.Unbound;
        return BoundUiIds.Contains(def.UiId) ? State.Bound : State.Unbound;
    }

    /// <summary>FUN_14193b630 (uigamemenudialog.cpp:1812-1817): the ugcshop entry opens the market only when
    /// CTradeManagerEx::CanStartTrade holds (no trade window, no partner; else its notice 0x841). No session = no trade.</summary>
    public static bool UgcShopMayOpen(TradeBook trades) => trades == null || trades.CanStartTrade();

    /// <summary>The dialog an entry's handler toggles when its condition holds (0 for none), for the handlers that are one
    /// ToggleDialog behind a condition: the arena (feature 0x4e) and the attend entry.</summary>
    public static int DialogOf(GameMenuDef def, Func<int, bool> featureEnabled) => def.Action switch
    {
        GameMenuActions.ToggleArena => ArenaOpens(featureEnabled) ? FieldShortcuts.PvpArena : 0,
        GameMenuActions.ToggleAttend => 0x4eb8,
        GameMenuActions.ToggleUgcShop => 0x4ec1,
        GameMenuActions.ToggleUgcDesign => 0x4e69,
        GameMenuActions.TogglePayback => PaybackDialogController.UiId,
        GameMenuActions.OpenStampEvent => StampEventDialogController.UiId,
        GameMenuActions.ToggleTimeRun => TimeRunEventDialogController.UiId,
        GameMenuActions.ToggleCashAttend => CashAttendDialogController.UiId,
        GameMenuActions.OpenLongTermAttendGift => LongTermAttendDialogController.UiId,
        GameMenuActions.ToggleRps => RpsEventDialogController.UiId,
        GameMenuActions.ToggleGallery => GalleryEventDialogController.UiId,
        GameMenuActions.ToggleVip => featureEnabled?.Invoke(VipDialogController.FeatureId) == true ? VipDialogController.UiId : 0,
        GameMenuActions.ToggleCashShop => CashShopDialogController.UiId,
        null => def.UiId,
        _ => 0,
    };

    /// <summary>FUN_14193b670: feature 0x4e on toggles the rank duel lobby (0x4f04), off shows the closed season box
    /// (<see cref="FieldShortcuts.PvpArenaClosedKey"/>).</summary>
    public static bool ArenaOpens(Func<int, bool> featureEnabled) => featureEnabled?.Invoke(FieldShortcuts.PvpArenaFeature) == true;
}
