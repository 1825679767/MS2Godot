using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The state behind UITalkManager's talk ui checks (<see cref="TalkUiGate"/>, uitalkcinematic.cpp:1419-1426): the bank
/// dialog's open state, the own player's death and the notice and box a refusal shows.
/// </summary>
public partial class HudScene
{
    /// <summary>The gate's hooks on the session (the notice is FUN_141275260's, the box FUN_140d73bc0's).</summary>
    void BindTalkUiGate(Net.LiveSession live)
    {
        var gate = live.TalkUi;
        gate.StoreOpen = () => BankOpen;
        gate.OwnDead = () => live.Me is { Dead: true };
        gate.ContentShutdown = live.ContentShutdown.IsShutdown;
        gate.Notice = SystemNotice;
        gate.Box = id => MessageBoxQueue.ShowMessageBox(Ms2.Formats.Text.CommonStringIds.Key(id) is { } key ? hudModel.Tables.Common(key) : "", 0, null, "");
    }

    void UnbindTalkUiGate(Net.LiveSession live)
    {
        var gate = live.TalkUi;
        gate.StoreOpen = () => false;
        gate.OwnDead = () => false;
        gate.ContentShutdown = _ => false;
        gate.Notice = _ => { };
        gate.Box = _ => { };
    }
}
