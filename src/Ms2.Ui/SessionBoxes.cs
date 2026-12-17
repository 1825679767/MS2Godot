using System;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// Message boxes raised directly by session packets:
/// <list type="bullet">
/// <item><see cref="ShowVersionResult"/>: CNetworkService::OnVersionResult @0x14153af70 (networkservice.cpp:854-857) — hides
/// loading (0x3ed) and shows box 0x214 tagged "forcelogin" (handled by UIMessageBox::HandleForceloginButton).</item>
/// <item><see cref="ShowWaitingTicketUpdate"/>: CSceneStateMulti::OnWaitingTicketUpdate @0x14174f8d0
/// (scenestatemulti.cpp:733-763) — updates the open "waitingticketdialog" box text or opens a new one with common string
/// 0xac0 and cancel button 0xac1.</item>
/// <item><see cref="ShowRelocateWorldError"/>: CNetworkService::OnRelocateWorld @0x14153c0c0 (networkservice.cpp:971) — shows
/// error box 0x227 with the non-zero result code.</item>
/// </list>
/// </summary>
public static class SessionBoxes
{
    public const int VersionMismatchStringId = 0x214;
    public const int WaitingTicketMessageId = 0xac0;
    public const int WaitingTicketCancelButtonId = 0xac1;
    public const int RelocateWorldErrorId = 0x227;
    public const string WaitingTicketTag = "waitingticketdialog";

    /// <summary>CNetworkService::OnVersionResult @0x14153af70 (networkservice.cpp:854-857).</summary>
    public static MessageBoxData ShowVersionResult(Action hideLoading = null)
    {
        hideLoading?.Invoke();
        var box = MessageBoxQueue.Create(0, MessageBoxData.Common(VersionMismatchStringId), null, MessageBoxController.ForceLoginTag);
        MessageBoxQueue.Show(box);
        return box;
    }

    /// <summary>
    /// CSceneStateMulti::OnWaitingTicketUpdate @0x14174f8d0 (scenestatemulti.cpp:733-763): formats 0xac0 with
    /// <paramref name="waitingCount"/>; if the current box has extra "waitingticketdialog", updates its message in place
    /// (UIMessageBox::UpdateMessage) and returns that box; otherwise shows a new type-0 box with button 0xac1 and
    /// <paramref name="onCancel"/>.
    /// </summary>
    public static MessageBoxData ShowWaitingTicketUpdate(
        int waitingCount,
        Func<int, MessageBoxData, bool> onCancel = null,
        Action<string> updateCurrentMessage = null,
        bool isRegion3 = false,
        Action onRegion3ShowServerList = null)
    {
        if (isRegion3) onRegion3ShowServerList?.Invoke();
        string text = ClientFormat.Format(MessageBoxData.Common(WaitingTicketMessageId), waitingCount);
        var current = MessageBoxQueue.Current();
        if (current != null && current.Extra == WaitingTicketTag)
        {
            if (updateCurrentMessage != null) updateCurrentMessage(text);
            else current.Msg = text;
            return current;
        }
        var box = MessageBoxQueue.Create(0, text, null, WaitingTicketTag);
        box.SetButtonLabels(MessageBoxData.Common(WaitingTicketCancelButtonId), "", "");
        if (onCancel != null) box.Callback = onCancel;
        MessageBoxQueue.Show(box);
        return box;
    }

    /// <summary>Closes the active "waitingticketdialog" box when a queued login completes or aborts.</summary>
    public static bool CloseWaitingTicket()
    {
        if (MessageBoxQueue.Current()?.Extra != WaitingTicketTag) return false;
        MessageBoxQueue.Next();
        return true;
    }

    /// <summary>CNetworkService::OnRelocateWorld mode 2 error @0x14153c0c0 (networkservice.cpp:971).</summary>
    public static MessageBoxData ShowRelocateWorldError(int result)
    {
        string text = ClientFormat.Format(MessageBoxData.Common(RelocateWorldErrorId), result);
        var box = MessageBoxQueue.Create(0, text, null, "");
        MessageBoxQueue.Show(box);
        return box;
    }
}
