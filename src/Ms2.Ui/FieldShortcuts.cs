using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// The field's action keys: UISceneGame::vfunc_13 (uiscenegame.cpp:1385-1587) asks IsActionKeyPressed for each of these
/// actions in turn and hands the pressed one to CKeyTable::FUN_14142b300, which is ExecuteActionKey (keytable.cpp:727-900):
/// the 4000xx rows toggle a dialog (CUIService::ToggleDialog). So a key opens a window through the key table (the
/// default table table/default/defaultkey.xml and the rows the server saved), never through a fixed physical key.
/// </summary>
public static class FieldShortcuts
{
    /// <summary>The minimap's held key, "minimapExtendView" (DIK 15, Tab, in the default table): UIMinimapDialog::vfunc_13
    /// (uiminimapentity.cpp:1346) polls it; it is not an ExecuteActionKey row.</summary>
    public const long MinimapExtendViewAction = 0x49407;

    /// <summary>The build-mode toggle key, "install" (300013 = 0x493ed, default DIK 0x30 = B; guideentity_1.cpp:119,
    /// uibuildbtnguide.cpp:80): UISceneGame::vfunc_13 (uiscenegame.cpp:1442-1450) checks IsActionKeyPressed(0x493ed),
    /// blocks on CGuideManager::IsRestricted(0x13) (GuideLimit.CubeKeyAll), and toggles MyPC::FUN_14152feb0(1, false) /
    /// MyPC::SendCraftModeOff().</summary>
    public const long InstallAction = 0x493ed;

    /// <summary>The "toggleHeadupDIsplay" action (300036), the hide-UI key: UISceneGamePlay::vfunc_14 (uiscenegame.cpp:1110) and
    /// HandleDebugHotkeys (:1491). Neither data set's defaultkey.xml binds it.</summary>
    public const long HudToggleAction = 0x49404;

    /// <summary>Whether <paramref name="dik"/> is bound to <see cref="HudToggleAction"/>; IsActionKeyPressed is not the
    /// ExecuteActionKey path, so no ride gate.</summary>
    public static bool IsHudToggleKey(KeyTable keys, int dik) => dik > 0 && keys != null && keys.IsKeyBoundToAction(dik, HudToggleAction);

    /// <summary>The four actions UISceneGame::vfunc_13 (uiscenegame.cpp:1471-1489) gives to the game menu dialog itself: 300035
    /// "My Home" (default T) and 300042 / 300043 / 300044, the hair, dye and plastic surgery shops (no default key).</summary>
    public const long HomeAction = 0x49403, BeautyHairAction = 0x4940a, BeautyItemAction = 0x4940b, BeautySkinAction = 0x4940c;

    /// <summary>The game menu entry a scene key clicks (<see cref="MenuEntryOfKey"/>).</summary>
    public enum MenuEntry
    {
        None,
        /// <summary>UIGameMenuDialog::FUN_14193b750, the home entry.</summary>
        Home,
        /// <summary>UIGameMenuDialog::FUN_14193bf70 (map type 1).</summary>
        BeautyHair,
        /// <summary>UIGameMenuDialog::FUN_14193bfd0 (map type 5).</summary>
        BeautyItem,
        /// <summary>UIGameMenuDialog::FUN_14193bfa0 (map type 3).</summary>
        BeautySkin,
    }

    /// <summary>The game menu entry <paramref name="dik"/> clicks (uiscenegame.cpp:1471-1489); the key is taken. Like the hide-UI
    /// key these rows ask IsActionKeyPressed and call the dialog directly, so ExecuteActionKey's ride gate does not apply.</summary>
    public static MenuEntry MenuEntryOfKey(KeyTable keys, int dik)
    {
        if (dik <= 0 || keys == null) return MenuEntry.None;
        if (keys.IsKeyBoundToAction(dik, HomeAction)) return MenuEntry.Home;
        if (keys.IsKeyBoundToAction(dik, BeautyHairAction)) return MenuEntry.BeautyHair;
        if (keys.IsKeyBoundToAction(dik, BeautyItemAction)) return MenuEntry.BeautyItem;
        return keys.IsKeyBoundToAction(dik, BeautySkinAction) ? MenuEntry.BeautySkin : MenuEntry.None;
    }

    /// <summary>
    /// The closet shortcut <paramref name="dik"/> is bound to, 0 for none: the last row of UISceneGame::vfunc_13
    /// (uiscenegame.cpp:1590-1599), with feature 0xe3 the actions 0xdbba1 to 0xdbbaa by IsActionKeyPressed. The key is taken
    /// whatever UIClosetDialog::RequestById answers, and it is not an ExecuteActionKey row, so no ride gate.
    /// </summary>
    public static long ClosetTabOfKey(KeyTable keys, int dik, Func<int, bool> featureEnabled)
    {
        if (dik <= 0 || keys == null) return 0;
        long action = keys.GetKeyAction(dik);
        return action >= Hud.ClosetDialogController.FirstKeyId
            && action < Hud.ClosetDialogController.FirstKeyId + Hud.ClosetDialogController.KeyIdCount
            && keys.IsKeyBoundToAction(dik, action)
            && featureEnabled?.Invoke(Hud.ClosetDialogController.ClosetFeature) == true ? action : 0;
    }

    /// <summary>Outcome of <see cref="ResolveInstallKey"/> for UISceneGame::vfunc_13 (uiscenegame.cpp:1442-1450).</summary>
    public enum InstallKeyAction { None, Blocked, Enter, Exit }

    /// <summary>CUIService::ToggleDialog's class ids ExecuteActionKey names.</summary>
    public const int Inventory = 0x4e2d, MyInfo = 0x2711, SkillBook = 0x4f2d, WorldMap = 0x4e42, QuestLog = 0x4e3e,
        Achieve = 0x4e73, Community = 0x4e4d, Mail = 0x4e49, Guild = 0x4e4f, LevelUpGuide = 0x4efa, DungeonRoom = 0x4ebd,
        DungeonFinder = 0x4f84, DungeonSearch = 0x4f1c, Mastery = 0x4f1e, SkillCompact = 0x4ef6, GameDictionary = 0x4f0b,
        PartySearch = 0x4eda, PvpArena = 0x4f04, Lapenshard = 0x4f6d;

    /// <summary>The arena key (400020) and its closed-season box text, shown while feature 0x4e is off (keytable.cpp:813-818; the
    /// game menu's arena entry does the same, uigamemenudialog.cpp:1821-1827).</summary>
    public const long PvpArenaAction = 400020;
    public const string PvpArenaClosedKey = "s_pvp_arena_close_test_season_msg";

    /// <summary>The key row 400020 with feature 0x4e off: ExecuteActionKey shows the s_pvp_arena_close_test_season_msg box.</summary>
    public static bool ArenaClosedBox(long action, Func<int, bool> featureEnabled) =>
        action == PvpArenaAction && featureEnabled?.Invoke(PvpArenaFeature) != true;

    /// <summary>The features ExecuteActionKey asks (CFeatureManager::IsFeatureEnabled).</summary>
    public const int FinderFeature = 0xf9, PvpArenaFeature = 0x4e, Feature4a = 0x4a, Feature8c = 0x8c, LapenshardFeature = 0xd3;

    /// <summary>ExecuteActionKey's rows that toggle one dialog: the action and the class id (400018 and the rows behind a feature are
    /// in <see cref="DialogOfAction"/>).</summary>
    static readonly Dictionary<long, int> Rows = new()
    {
        [400001] = Inventory, [400002] = MyInfo, [400005] = SkillBook, [400006] = WorldMap, [400007] = QuestLog,
        [400008] = 0x4e5b, [400009] = Achieve, [400012] = Community, [400013] = Mail, [400014] = Guild,
        [400015] = 0x4e6a, [400016] = 0x4ec1, [400017] = 0x4ebc, [400019] = 0x4ec9, [400021] = 0x4e97,
        [400022] = LevelUpGuide, [400023] = 0x4efd, [400024] = 0x4efe, [400025] = 0x4f0c, [400027] = PartySearch,
        [400029] = Mastery, [400031] = SkillCompact, [400032] = GameDictionary, [400033] = 0x4f24, [400034] = 0x4f25,
        [400036] = 0x4f53, [400037] = DungeonRoom, [800004] = 0x4f63,
    };

    /// <summary>Every action ExecuteActionKey toggles a dialog for, in the default table's order of their codes.</summary>
    public static IEnumerable<long> DialogActions
    {
        get
        {
            var all = new List<long>(Rows.Keys) { 400018, 400020, 400026, 400035, 400038 };
            all.Sort();
            return all;
        }
    }

    /// <summary>
    /// The dialog ExecuteActionKey (keytable.cpp:727) toggles for <paramref name="action"/>: 0 for an action that toggles none
    /// or whose feature is off. 400018 picks the finder (0x4f84) with feature 0xf9, else the older search (0x4f1c); 400020
    /// (feature 0x4e), 400026 (0x4a), 400035 (0x8c) and 400038 (0xd3) only with their feature.
    /// 400020 with its feature off opens nothing here (<see cref="ArenaClosedBox"/> says when the key shows the closed-season box
    /// instead). The rows that toggle no dialog, and 400038's shutdown check, are <see cref="SpecialOfAction"/>'s, asked first.
    /// </summary>
    public static int DialogOfAction(long action, Func<int, bool> featureEnabled)
    {
        if (Rows.TryGetValue(action, out int id)) return id;
        bool Feature(int f) => featureEnabled?.Invoke(f) == true;
        switch (action)
        {
            case 400018: return Feature(FinderFeature) ? DungeonFinder : DungeonSearch;
            case 400020: return Feature(PvpArenaFeature) ? PvpArena : 0;
            case 400026: return Feature(Feature4a) ? 0x4f1b : 0;
            case 400035: return Feature(Feature8c) ? 0x4f38 : 0;
            case 400038: return Feature(LapenshardFeature) ? Lapenshard : 0;
            default: return 0;
        }
    }

    /// <summary>What an action key does when it is not a plain dialog toggle (<see cref="SpecialOfAction"/>).</summary>
    public enum SpecialKey
    {
        /// <summary>A plain dialog toggle, or no field action: <see cref="DialogOfAction"/> decides.</summary>
        None,
        /// <summary>The key is taken and does nothing.</summary>
        Taken,
        /// <summary>400011: the beauty shop sub scene 0x620001f alone (keytable.cpp:769-775).</summary>
        BeautyScene,
        /// <summary>400028: the game menu's design entry, UIGameMenuDialog::FUN_14193bbe0 (keytable.cpp:861-867).</summary>
        UgcDesign,
        /// <summary>400030 with the learning quest dialog 0x4f18 open: CloseDialog(0x4f18) (keytable.cpp:872-873).</summary>
        CloseLearningQuest,
        /// <summary>400030 otherwise: UIGameMenuDialog::OpenLearningQuestDialog (keytable.cpp:874-879).</summary>
        OpenLearningQuest,
        /// <summary>400038 with content 0x5b shut down: FUN_141275260(0x2f7, 1, 1) instead of the lapenshard dialog (keytable.cpp:831-840).</summary>
        ShutdownNotice,
        /// <summary>300014 (0x493ee): the Trigger packet with the single byte 4 (keytable.cpp:776-782).</summary>
        NextTrigger,
    }

    public const long BeautyDevAction = 400010, BeautySceneAction = 400011, UgcDesignAction = 400028, LearningQuestAction = 400030,
        LapenshardAction = 400038, NextTriggerAction = 300014;

    /// <summary>UISceneGame::vfunc_13 (uiscenegame.cpp:1421-1428) runs 400010 / 400011 only from GM level 0x32 (DAT_143ab2914).</summary>
    public const int GmKeyLevel = 0x32;

    /// <summary>CContentShutdown content 0x5b, which ExecuteActionKey asks before the lapenshard dialog, and its notice's common id.</summary>
    public const int LapenshardShutdownContent = 0x5b, LapenshardShutdownNotice = 0x2f7;

    /// <summary>
    /// ExecuteActionKey's (keytable.cpp:727-900) rows that toggle no dialog, from UISceneGame::vfunc_13's key walk:
    /// 400010 / 400011 below GM level 0x32 are taken without a call (uiscenegame.cpp:1421-1428); 400011 enters the beauty shop
    /// scene alone while the local player is alive; 400028 / 400030 are the game menu's design and learning quest entries;
    /// 400038 with feature 0xd3 and content 0x5b shut down shows the notice. <paramref name="localAlive"/>: a local player that
    /// is not dead (WorldService::GetLocalPlayer, IsDead). <paramref name="learningQuestOpen"/>: IsDialogOpen(0x4f18).
    /// 400010 sets the scene's dialog mode 1 (keytable.cpp:753-768), which opens the developer beauty dialog 0x4e79
    /// (UIBeautyShopDevDialog, uiscenegame.cpp:684); STILL-OPEN: that dialog is not ported, so the key is only taken.
    /// 300014 (0x493ee) sends the Trigger packet with byte 4 (keytable.cpp:776-782); the key walk asks it at uiscenegame.cpp:1408.
    /// </summary>
    public static SpecialKey SpecialOfAction(long action, Func<int, bool> featureEnabled, Func<int, bool> shutdown, int gmLevel,
        bool localAlive, bool learningQuestOpen)
    {
        switch (action)
        {
            case BeautyDevAction: return SpecialKey.Taken;
            case BeautySceneAction: return gmLevel >= GmKeyLevel && localAlive ? SpecialKey.BeautyScene : SpecialKey.Taken;
            case NextTriggerAction: return SpecialKey.NextTrigger;
            case UgcDesignAction: return SpecialKey.UgcDesign;
            case LearningQuestAction: return learningQuestOpen ? SpecialKey.CloseLearningQuest : SpecialKey.OpenLearningQuest;
            case LapenshardAction:
                return featureEnabled?.Invoke(LapenshardFeature) == true && shutdown?.Invoke(LapenshardShutdownContent) == true
                    ? SpecialKey.ShutdownNotice : SpecialKey.None;
            default: return SpecialKey.None;
        }
    }

    /// <summary>
    /// A key press on the field: the dialog its binding toggles (<see cref="DialogOfAction"/>), 0 for none. The binding is the
    /// key table's (<see cref="KeyTable.GetKeyAction"/>), so a rebound key opens the window and the old key no longer does.
    /// </summary>
    public static int DialogOfKey(KeyTable keys, int dik, Func<int, bool> featureEnabled, out long action)
    {
        action = dik <= 0 || keys == null ? 0 : keys.GetKeyAction(dik);
        return action == 0 ? 0 : DialogOfAction(action, featureEnabled);
    }

    /// <summary>Whether <paramref name="dik"/> is bound to <see cref="InstallAction"/> (0x493ed, default B) in the key table.</summary>
    public static bool IsInstallKey(KeyTable keys, int dik) =>
        dik > 0 && keys != null && keys.IsKeyBoundToAction(dik, InstallAction);

    /// <summary>UISceneGame::vfunc_13 (uiscenegame.cpp:1442-1450): resolves a key press against <see cref="InstallAction"/>.
    /// Returns <see cref="InstallKeyAction.None"/> when the key is not bound to 0x493ed; <see cref="InstallKeyAction.Blocked"/>
    /// when guide limit 0x13 (CubeKeyAll) holds or no local player exists (the key is still consumed); <see cref="InstallKeyAction.Enter"/>
    /// when not in cube mode; <see cref="InstallKeyAction.Exit"/> when already in cube mode.</summary>
    public static InstallKeyAction ResolveInstallKey(KeyTable keys, int dik, bool restricted, bool hasLocalPlayer, bool inCubeMode)
    {
        if (!IsInstallKey(keys, dik)) return InstallKeyAction.None;
        if (restricted || !hasLocalPlayer) return InstallKeyAction.Blocked;
        return inCubeMode ? InstallKeyAction.Exit : InstallKeyAction.Enter;
    }
}
