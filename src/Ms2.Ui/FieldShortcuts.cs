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
    /// instead). STILL-OPEN: 400038 asks the content shutdown flag 0x5b (FUN_14025e7b0) first and shows system message 0x2f7; 400010 / 400011 (the beauty shop sub scene 0x620001f,
    /// from level 50, DAT_143ab2914), 400028 / 400030 (the game menu's own popups) and 300014 (the Trigger packet) are not
    /// dialog toggles and are not in this table.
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
