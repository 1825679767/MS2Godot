using System;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>The login server's connection outside the field: how a game start ended, and a connection lost on the login,
/// character select or create scene (the window service's socket messages, <see cref="Ms2.Ui.FrontEndConnection"/>).</summary>
public partial class LiveSession
{
    /// <summary>How <see cref="EnterAsync"/> ended.</summary>
    public enum EnterEnd
    {
        /// <summary>The game server's RequestFieldEnter came: the field loads.</summary>
        Entered,
        /// <summary>The login server refused the start (LoginToGame with a result, <see cref="EnterResult.Answer"/>).</summary>
        Refused,
        /// <summary>The game server's connect failed (window message 0x467, the code in <see cref="EnterResult.Code"/>).</summary>
        ConnectFailed,
        /// <summary>The game server refused the key (its MoveResult error in <see cref="EnterResult.Code"/>).</summary>
        MoveRefused,
        /// <summary>The entry ended and the server had said why in a notice: its box is <see cref="EnterResult.Box"/>, the code is the
        /// notice's kind (5: the server ends the session with it).</summary>
        Notice,
        /// <summary>The login connection was gone (<see cref="EnterResult.Code"/>: the socket error, 0 for a clean close).</summary>
        Dropped,
        /// <summary>Anything else: no answer in time, the game connection lost before the field; the code is that connection's.</summary>
        Failed,
    }

    public readonly record struct EnterResult(EnterEnd End, int Code = 0, LoginToGame Answer = null, Ms2.Ui.Hud.MessageBoxData Box = null);

    /// <summary>The box of a server's notice on the way in (<see cref="Ms2.Ui.Hud.EntryNotice"/>), null when it has no text here.</summary>
    static Ms2.Ui.Hud.MessageBoxData EntryNoticeBox(NoticeMessage n, bool gms2, CharacterEntry who)
    {
        string language = GameOptions.StringLanguage;
        var tables = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), language);
        var box = Ms2.Ui.Hud.EntryNotice.Build(n, gms2, tables, language, who?.User.Name ?? "");
        GD.Print($"live: the server's notice on the way in, kind {n.Kind} flags 0x{n.Flags:x}: {(box == null ? "no text" : $"box '{box.Msg}'")}");
        return box;
    }

    /// <summary>The message box notices of an entry that came before its HUD: <see cref="ShowEntryNotices"/> shows them.</summary>
    readonly System.Collections.Generic.List<NoticeMessage> entryNotices = new();

    /// <summary>The new HUD takes the notices of the entry it is for. A box shown at the entry itself would go with the change to
    /// the loading scene (<see cref="Ms2.Ui.Hud.SceneChange"/>).</summary>
    public void ShowEntryNotices()
    {
        foreach (var n in entryNotices)
            if (EntryNoticeBox(n, GameProfile.IsGms2, chosen) is { } box) Ms2.Ui.Hud.MessageBoxQueue.Show(box);
        entryNotices.Clear();
    }

    /// <summary>The login connection closed with a socket error while it was the session's (window message 0x465 outside the
    /// field): the code. Raised on the main thread.</summary>
    public event Action<int> LoginConnectionLost;

    /// <summary>The socket error of the last login whose connect failed (window message 0x467); 0 when it did not fail at the
    /// connect.</summary>
    public int LastConnectError { get; private set; }

    /// <summary>The last login's ServerList had no server (CSceneStateLogin::OnPacket, scenestatelogin.cpp:121-129: box 0x20e with 0).</summary>
    public bool LastServerListEmpty { get; private set; }

    /// <summary>True from the good LoginToGame on: the login server ends its session after it (a clean close), which is the
    /// move, not a loss.</summary>
    bool leavingLogin;

    /// <summary>The socket error that ended the login connection, 0 for a clean close or while it is open.</summary>
    public int LoginCloseCode => Ms2.Ui.FrontEndConnection.CodeOf(login?.Failure);

    /// <summary>The session's login connection from now on, watched for a close (<see cref="OnLoginClosed"/>).</summary>
    void UseLogin(TcpTransport t)
    {
        login = t;
        leavingLogin = false;
        t.Closed += () => OnLoginClosed(t);
    }

    /// <summary>
    /// A start that failed after its LoginToGame. The client never comes back from there: ConnectTo closed the login socket
    /// itself (networkservice.cpp:465-471), CSceneStateMulti retries the game server five times, 10 s apart, and then shows
    /// box 0x20f/7 and ends the process (CSceneStateMulti::OnUpdate @0x14174e150, scenestatemulti.cpp:393-424). Here the
    /// character list is still up, so the hand-over is taken back: the login connection is the session's again (a socket error
    /// on it is a loss once more) and a game connection already taken goes. The server ends the login connection with a good
    /// LoginToGame, so it is mostly gone by now; who shows the list asks <see cref="LoginConnected"/>.
    /// </summary>
    void HandOverFailed()
    {
        leavingLogin = false;
        if (game is not { } g) return;
        game = null;
        FieldRewards.Clear();
        entry = null;
        gameGeneration++;   // its late events are not the next start's
        g.Dispose();
    }

    /// <summary>
    /// CGameSocket::OnClose (gamesocket.cpp:221-236) for the login connection: only a close with a socket error on the
    /// session's connection reaches the window service (0x465); a clean close by the server (error 0) and our own close
    /// (Dispose: no failure) only log, as the client's else branch does. Decided on the main thread, where a start's end is.
    /// </summary>
    void OnLoginClosed(TcpTransport t)
    {
        if (t.Failure == null) return;
        Callable.From(() =>
        {
            if (login != t) return;
            int code = Ms2.Ui.FrontEndConnection.CodeOf(t.Failure);
            if (code == 0 || leavingLogin)
            {
                GD.Print($"live: login connection closed ({t.Failure.Message}), no socket error or the move's own close: nothing is shown, as in the client");
                return;
            }
            GD.Print($"live: login connection lost, socket error {code} ({t.Failure.Message})");
            LoginConnectionLost?.Invoke(code);
        }).CallDeferred();
    }
}
