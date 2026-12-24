namespace Ms2.Ui.Hud;

/// <summary>
/// The end of the field's fade-in (UILoadingProgress "OnFadeInComplete"): GFxSceneService::FUN_1422ba110 calls the scene's vfunc_58, and
/// UISceneEntity::vfunc_58 (@0x1422e82d0, uisceneentity.cpp:239) hands it to the one sub scene that is up. Only the field's own
/// (0x620001d) does anything with it: UISceneGamePlay::vfunc_58 (@0x141aca570, uiscenegame.cpp:1161-1185) runs the quest manager's part
/// (FUN_1416ca670), posts NotifyFadeInComplete (its listeners: UICutSceneCinematic, UIPopupNpcTalkDialog, UIFameContentsNotify,
/// UISidePopupTalk) and gives the pk zone notice. The cut scene's scene (0x6200041, uiscenegame.cpp:749-840) and the others have no
/// vfunc_58 of their own, so when an entry cut scene took the screen under the loading picture none of these run, and nothing runs them
/// later: the talk popup, the banners and the map's side popup wait for the next field, the pk zone keeps the state it had.
/// The sub scene is asked once, before the first listener: a talk the quest part opens does not stop the ones after it.
/// </summary>
public sealed class FieldFadeIn
{
    /// <summary>GetSubSceneId() == 0x620001d (<see cref="MovieLayers.InFieldSubScene"/>).</summary>
    public required Func<bool> InFieldSubScene { get; init; }
    /// <summary>CQuestManager::FUN_1416ca670.</summary>
    public required Action Quests { get; init; }
    /// <summary>UICutSceneCinematic's listener: ResetSkipState.</summary>
    public required Action CutScene { get; init; }
    /// <summary>UIPopupNpcTalkDialog's listener (FUN_140e770a0).</summary>
    public required Action TalkPopup { get; init; }
    /// <summary>UIFameContentsNotify's listener (@0x141ac2790).</summary>
    public required Action FameNotify { get; init; }
    /// <summary>UISidePopupTalk's listener (@0x140e87ec0).</summary>
    public required Action SidePopup { get; init; }
    /// <summary>The global client's UIMapleSurvivalPassDialog listener (@0x140697e90): the pass window opens in the mode's lobby.</summary>
    public required Action SurvivalPass { get; init; }
    /// <summary>UISceneGamePlay::vfunc_58's own pk zone notice.</summary>
    public required Action PkZone { get; init; }

    /// <summary>The fade-in is over. False when another sub scene is up: nothing ran.</summary>
    public bool Complete()
    {
        if (!InFieldSubScene()) return false;
        Quests();
        CutScene();
        TalkPopup();
        FameNotify();
        SidePopup();
        SurvivalPass();
        PkZone();
        return true;
    }
}
