using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The scripted live run's hooks for the level-up guide window (0x4efa) and the help dialogs: each goes through the dialog's own
/// callbacks, as the movie raises them.
/// </summary>
public partial class HudScene
{
    bool LevelUpGuideOpenScripted => levelUpGuideMovie != null && levelUpGuide?.IsClosed == false;

    /// <summary>Whether the named help or guide window is open (the names OpenWindowScripted opens).</summary>
    public bool WindowOpenScripted(string name) => name switch
    {
        "levelupguide" => LevelUpGuideOpenScripted,
        "dictionary" => gameDictionaryMovie != null && gameDictionary?.IsClosed == false,
        "keyboardguide" => KeyboardGuideOpen,
        "constructhelp" => ConstructHelpOpen,
        "homeinfo" => HomeInfoOpen,
        "housingpoint" => HousingPointOpen,
        "camerahelp" => cameraModeHelpMovie != null && cameraModeHelp?.IsClosed == false,
        _ => false,
    };

    /// <summary>The level-up guide's guide quests by state (claimable, claimed, locked) for the log.</summary>
    public string LevelGuideStateScripted()
    {
        if (!LevelUpGuideOpenScripted) return "not open";
        var rows = GuideQuestsScripted();
        int active = rows.Count(r => r.State == "active"), inactive = rows.Count(r => r.State == "inactive");
        return $"{rows.Count} level guide quests, {active} claimable, {inactive} claimed, {rows.Count - active - inactive} locked, player level {hudModel.Player.Level}";
    }

    /// <summary>The open guide's <paramref name="nth"/> claimable quest asked through onReceiveItem (the window's receive button);
    /// that quest id, 0 without one.</summary>
    public int LevelGuideClaimScripted(int nth)
    {
        if (!LevelUpGuideOpenScripted) return 0;
        foreach (var (id, state) in GuideQuestsScripted())
            if (state == "active" && nth-- == 0)
            {
                levelUpGuide.OnCallback("onReceiveItem", new object[] { (uint)id });
                return id;
            }
        return 0;
    }

    List<(int Id, string State)> GuideQuestsScripted()
    {
        var list = new List<(int, string)>();
        var log = QuestLogSource();
        foreach (var q in questTable?.CollectType3QuestsByGuideType(1) ?? new List<QuestData>())
        {
            if (q.Conditions.Count == 0) continue;
            var rec = log?.State?.Get(q.Id);
            list.Add((q.Id, rec is { IsActive: true, Complete: true } ? "active" : rec is { IsRewarded: true } ? "inactive" : "lock"));
        }
        return list;
    }
}
