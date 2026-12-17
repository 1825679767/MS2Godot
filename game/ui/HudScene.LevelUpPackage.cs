using System;
using Godot;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Level up package: UILevelUpPackageDialog (0x4f2f, movie uileveluppackagedialog) run by its own ActionScript, its C++ side as
/// <see cref="LevelUpPackageController"/>. The game menu entry 35 opens it through FUN_14193c3c0 (uigamemenudialog.cpp:1970),
/// which refuses without a package event and without an open package quest.
/// </summary>
public partial class HudScene
{
    MovieDialog levelUpPackageMovie;
    LevelUpPackageController levelUpPackage;       // kept between opens, as the client keeps the dialog

    bool LevelUpPackageOpen => levelUpPackage != null && !levelUpPackage.IsClosed && levelUpPackageMovie != null;

    /// <summary>CUIService::ToggleDialog(0x4f2f): a click on the open dialog closes it.</summary>
    void ToggleLevelUpPackage()
    {
        if (LevelUpPackageOpen) levelUpPackage.Close();
        else OpenLevelUpPackage();
    }

    /// <summary>FUN_14193c3c0 (@0x14193c3c0, uigamemenudialog.cpp:1970-1983): no package event (CGameRule m_b40 is 0) shows
    /// s_quest_scroll_package_invalid_event; a package without an open quest shows s_quest_scroll_package_use_item_warn with the
    /// package's item name (string table 1); else the dialog opens.</summary>
    void LevelUpPackageMenu()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var rule = live?.LevelUpPackage;
        if (rule == null || rule.Package == 0) { SystemNotice("s_quest_scroll_package_invalid_event"); return; }
        if (!LevelUpPackageController.HasOpenPackageQuest(rule, QuestLogSource()?.State))
        {
            string text = ClientFormat.Format(hudModel.Tables.Common("s_quest_scroll_package_use_item_warn") ?? "",
                hudModel.Tables.StringTableText(1, rule.Package));
            SystemNoticeText(text);
            return;
        }
        ToggleLevelUpPackage();
    }

    void OpenLevelUpPackage()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (levelUpPackageMovie != null) { levelUpPackageMovie.Host.Unload(); levelUpPackageMovie.QueueFree(); levelUpPackageMovie = null; }
        var log = QuestLogSource();
        if (log == null) return;
        if (levelUpPackage == null)
        {
            levelUpPackage = new LevelUpPackageController();
            levelUpPackage.SendQuest += q => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.QuestPackageRewardRequest(q));
            levelUpPackage.MarkMenuDirty += () => gameMenu?.MarkDirty();
            levelUpPackage.Unloaded += () =>
            {
                levelUpPackageMovie?.Host.Unload();
                levelUpPackageMovie?.QueueFree();
                levelUpPackageMovie = null;
                gameMenu?.OnDialogClosed(0x4f2f);
            };
        }
        levelUpPackage.Table = questTable;
        levelUpPackage.State = log.State;
        levelUpPackage.Rule = live.LevelUpPackage;
        levelUpPackageMovie = new MovieDialog(assets, levelUpPackage, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(levelUpPackageMovie);
        gameMenu?.OnDialogOpened(0x4f2f);
    }

    /// <summary>The game menu's count (uigamemenudialog.cpp:1342-1349) and entry state follow the package event and the quests.</summary>
    Action WatchLevelUpPackage(Ms2Godot.Net.LiveSession live)
    {
        void Changed() { gameMenu?.UpdateNotifyCount(0x4f2f); gameMenu?.MarkDirty(); }
        live.LevelUpPackage.Changed += Changed;
        return () => live.LevelUpPackage.Changed -= Changed;
    }

    int LevelUpPackageNotifyCount() =>
        Ms2Godot.Net.LiveSession.Instance is { } live ? LevelUpPackageController.CompleteCount(live.LevelUpPackage, QuestLogSource()?.State) : 0;
}
