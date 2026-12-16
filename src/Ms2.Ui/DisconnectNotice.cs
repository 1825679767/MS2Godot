using System;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// WindowService uMsg 0x465 (windowservice.cpp:482-555) and CReconnectionManagerCli::OnReconnectPacket kind 3
/// (reconnectionmanagercli.cpp:314-325): the message box text when a connection drops without a reconnect, when a
/// reconnect gives up, or when the server refuses/ends the session.
/// </summary>
public static class DisconnectNotice
{
    public const int DisconnectFormatId = 0x20f;
    public const int BypassDisconnectFormatId = 0xc69;
    public const string ReturnToLoginLabel = "To Login";
    public const string ExitGameLabel = "Exit Game";

    /// <summary>The client's socket error to common-string-id switch (windowservice.cpp:486-531); 0 when unmapped.</summary>
    public static int ReasonStringId(int code) => code switch
    {
        0x2714 => 0xd29,
        0x271d => 0xd2a,
        0x271e => 0xd2b,
        0x2726 => 0xd2c,
        0x2728 => 0xd2d,
        0x2733 => 0xd2e,
        0x2734 => 0xd2f,
        0x2735 => 0xd30,
        0x2736 => 0xd28,
        0x2737 => 0xd31,
        0x2738 => 0xd32,
        0x2739 or 0x273a or 0x273b or 0x273c or 0x273d or 0x273e or 0x273f => 0xd28,
        0x2740 => 0xd33,
        0x2741 => 0xd28,
        0x2742 => 0xd34,
        0x2743 => 0xd35,
        0x2744 => 0xd36,
        0x2745 => 0xd37,
        0x2746 => 0xd38,
        0x2747 => 0xd39,
        0x2748 => 0xd3a,
        0x2749 => 0xd28,
        0x274a => 0xd3b,
        0x274c => 0xd3c,
        0x274d => 0xd3d,
        0x2750 => 0xd3e,
        0x2751 => 0xd3f,
        0x2753 => 0xd40,
        0x276b or 0x276c or 0x276d => 0xd28,
        0x2775 => 0xd41,
        0x277d => 0xd28,
        0x2af9 => 0xd42,
        0x2afa => 0xd43,
        0x2afb or 0x2afc => 0xd28,
        _ => 0,
    };

    /// <summary>
    /// Formats the uMsg 0x465 disconnect message (windowservice.cpp:532-542): <c>GetStringCommon(reasonId)</c> + <c>" : "</c>
    /// (when non-empty) + <paramref name="code"/>, formatted into string <c>0x20f</c> (or <c>0xc69</c> when <paramref name="hasBypassKey"/>
    /// is true, <c>DAT_143ab2858 != 0</c>). Retail-exact text without extra suffixes.
    /// </summary>
    public static string FormatDisconnect(int code, Func<int, string> commonById, bool hasBypassKey = false)
    {
        int reasonId = ReasonStringId(code);
        string reason = reasonId != 0 ? commonById(reasonId) ?? "" : "";
        string detail = reason.Length > 0
            ? reason + " : " + code.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : code.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int formatId = hasBypassKey ? BypassDisconnectFormatId : DisconnectFormatId;
        return ClientFormat.Format(commonById(formatId) ?? "", detail);
    }

    /// <summary>
    /// Like <see cref="FormatDisconnect"/>, appending a plain-English hint (<see cref="ErrorHints.AppendSocketHint"/>)
    /// only when the client has no specific <c>s_socket_error_*</c> reason string for <paramref name="code"/>.
    /// </summary>
    public static string FormatDisconnectWithHint(int code, Func<int, string> commonById, bool hasBypassKey = false)
    {
        string raw = FormatDisconnect(code, commonById, hasBypassKey);
        int reasonId = ReasonStringId(code);
        bool hasClientReason = reasonId != 0 && !string.IsNullOrEmpty(commonById(reasonId));
        return hasClientReason ? raw : ErrorHints.AppendSocketHint(raw, code);
    }

    /// <summary>CReconnectionManagerCli::OnReconnectPacket kind 3 in game (reconnectionmanagercli.cpp:324): FormatStringId(0x20f, 0).</summary>
    public static string FormatSessionEnded(Func<int, string> commonById) =>
        ClientFormat.Format(commonById(DisconnectFormatId) ?? "", 0);

    /// <summary>Like <see cref="FormatSessionEnded"/>, appending a plain-English hint since code 0 has no client reason string.</summary>
    public static string FormatSessionEndedWithHint(Func<int, string> commonById) =>
        ErrorHints.AppendSocketHint(FormatSessionEnded(commonById), 0);

    /// <summary>CSceneStateGame::OnUpdate give-up after reconnect retries (scenestategame.cpp:1348): FormatStringId(0x20f, 7).</summary>
    public static string FormatGiveUp(Func<int, string> commonById) =>
        ClientFormat.Format(commonById(DisconnectFormatId) ?? "", 7);

    /// <summary>Like <see cref="FormatGiveUp"/>, appending a plain-English hint since code 7 has no client reason string.</summary>
    public static string FormatGiveUpWithHint(Func<int, string> commonById) =>
        ErrorHints.AppendSocketHint(FormatGiveUp(commonById), 7);

    /// <summary>
    /// Builds a two-button disconnect box offering "Return to Login" (button 0, default on Enter) beside
    /// "Exit Game" (button 1) instead of forcing an immediate application exit. Escape is disabled so pressing Esc
    /// does not accidentally exit the game.
    /// </summary>
    public static MessageBoxData BuildDisconnectBox(string text, Action onReturnToLogin, Action onExitGame)
    {
        var box = MessageBoxQueue.CreateWithCallback(text ?? "", 1, (button, _) =>
        {
            if (button == 1) onExitGame?.Invoke();
            else onReturnToLogin?.Invoke();
            return true;
        });
        box.SetButtonLabels(ReturnToLoginLabel, ExitGameLabel, "");
        box.EnterAllowed = true;
        box.NoEscape = true;
        return box;
    }
}
