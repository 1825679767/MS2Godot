using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The dynamic action dialog: UIDynamicActionDialog (0x4e7a, movie uidynamicaction) over the live session's emotions.
/// Live, the favorite toggle sends Emote mode 4; offline the list is empty and the send is logged.
/// </summary>
public partial class HudScene
{
    DynamicActionDialogController dynamicAction;
    MovieDialog dynamicActionMovie;            // from open until the close
    Action toggleDynamicAction;                // the hook the shared messenger log calls
    static readonly EmotionList offlineEmotions = new();

    bool DynamicActionOpen => dynamicActionMovie != null && dynamicAction?.IsClosed == false;

    void DynamicAction()
    {
        if (dynamicAction != null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var t = hudModel.Tables;
        var c = dynamicAction = new DynamicActionDialogController(live?.Emotions ?? offlineEmotions)
        {
            Skill = id => t.Skills.GetSkillData(id),
            ActionName = t.SkillName,
            Reserved = t.DynamicActionReserved,
            Now = () => live?.GameSession?.ServerTime ?? 0,
            Send = p =>
            {
                if (live != null) live.SendTalk(p);
                else GD.Print($"dynamic action: {p.GetType().Name} not sent (offline)");
            },
            HasPlayer = () => GetTree().GetFirstNodeInGroup(Player.Group) is Player,
            InCubeMode = () => Ms2Godot.Net.LiveSession.Instance?.CubeCraft?.InCubeMode == true,
            UseSkill = UseOwnSkill,
            PreviewAction = PreviewSkillAction,
            TooltipPlayer = () => { QuickSlotWorld(); return SkillTooltipPlayer(slotJobs); },
        };
        c.Unloaded += () =>
        {
            dynamicActionMovie?.Host.Unload();
            dynamicActionMovie?.QueueFree();
            dynamicActionMovie = null;
        };
    }

    /// <summary>
    /// MyPC::FUN_141525480(id, 0) @0x141525480 (mypc.cpp:2379-2388): the skill's level (GetSkillLevel), FUN_141526c80's swap and
    /// CreateSkillRecord with remap 0 (<see cref="RequestOwnUse"/>, not CSkillSystem::FUN_141764e30), then MyPC::vfunc_102
    /// (<see cref="UseOwnRecord"/>) directly, not the running skill state's press.
    /// </summary>
    void UseOwnSkill(uint id)
    {
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        if (RequestOwnUse(me, QuickSlotWorld(), id, false) is { } r) UseOwnRecord(me, r);
    }

    Func<string, bool> executeEmotion;         // the hook the shared messenger log calls
    readonly List<Emotion> validEmotions = new();

    /// <summary>UIMessenger::ExecuteEmotionCommand (<see cref="MessengerBrowser.ExecuteEmotionCommand"/>) over the own
    /// emotions valid now (CSkillSystem::GetValidEmotions) and korDynamicAction's reserved words.</summary>
    bool ExecuteEmotionCommand(string text)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        validEmotions.Clear();
        (live?.Emotions ?? offlineEmotions).GetValid(live?.GameSession?.ServerTime ?? 0, validEmotions);
        bool hasPlayer = GetTree().GetFirstNodeInGroup(Player.Group) is Player;
        if (hudModel?.Tables is not { } t) return false;
        return MessengerBrowser.ExecuteEmotionCommand(text, hasPlayer, validEmotions, t.DynamicActionReserved, UseOwnSkill);
    }

    /// <summary>CUIService::ToggleDialog(0x4e7a): the messenger's eventEmotion (uimessenger.cpp:4052).</summary>
    void ToggleDynamicAction()
    {
        if (DynamicActionOpen) dynamicAction.Close();
        else OpenDynamicAction();
    }

    /// <summary>The window's keys: Enter in m_inputSearch commits the search; while an emotion is focused (onFocusIn took
    /// its key off), the next press goes to the bind (UIDynamicActionDialog::vfunc_13 @0x14192b520).</summary>
    bool DynamicActionKeys(InputEventKey k)
    {
        if (!DynamicActionOpen || !ViewShown(dynamicActionMovie)) return false;
        if (k.Keycode is Key.Enter or Key.KpEnter && dynamicAction.EnterKey()) return true;
        return dynamicAction.CapturingKey && dynamicAction.OnKey(IdOfKey(k));
    }

    void OpenDynamicAction()
    {
        DynamicAction();
        if (dynamicActionMovie != null) { dynamicActionMovie.Host.Unload(); dynamicActionMovie.QueueFree(); dynamicActionMovie = null; }
        dynamicAction.Opened();                 // vfunc_65
        dynamicActionMovie = new MovieDialog(assets, dynamicAction, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(dynamicActionMovie);
    }
}
