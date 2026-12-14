using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGameMakerMainDialog (client/ms2/uigamemakermaindialog.cpp, UI id 0x4f6f, type name "GameMakerMainDialog", movie
/// uigamemakermaindialog): the script console of the game maker. vfunc_28 (@0x140c19520) takes OnOpen (a file dialog with the
/// filter "Lua Script (*.lua)|*.lua|"; the chosen path is kept and its file name goes to the movie's "setLabel"), OnPlay (reads the
/// kept file and sends Ugd, i16 0x1e and the text up to its first NUL), OnConsole (nothing) and OnExecute (the command text; empty is ignored, else the
/// same Ugd packet). vfunc_43 (@0x140c19a30) puts the entity at align 8, (-5, -5).
/// A script over 65535 bytes (the u16 length of WriteString) is not sent: a system chat line says so (our own rule, the client has none).
/// <para>STILL-OPEN: the Maple2 server has no Ugd handler; OnPlay with no kept path opens "" in the client (CFile::Open fails and
/// throws); here nothing is sent then.</para>
/// </summary>
public sealed class GameMakerMainDialogController : UiController
{
    public const int UiId = 0x4f6f;
    public const string Filter = "Lua Script (*.lua)|*.lua|";

    public override string Movie => "uigamemakermaindialog";
    protected override string EntityMethod => "setLabel";
    /// <summary>GetTypeName (@0x140c194b0).</summary>
    public override string TypeName => "GameMakerMainDialog";

    string path = "";   // m_strPath

    /// <summary>CFileDialog::DoModal for <see cref="Filter"/>: answers (path, file name) through the callback, or null when the user
    /// cancels (the client's dialog is modal; a host that cannot block answers later).</summary>
    public Action<Action<(string Path, string FileName)?>> ChooseFile = done => done(null);
    /// <summary>CFile::Open + Read of a path: the file's raw bytes, at most <see cref="MaxReadBytes"/> of them (the host reads no
    /// more, so a huge file is never loaded; what is read decides: the BOM, the first NUL and the cap are applied here); null when
    /// it cannot be read.</summary>
    public Func<string, byte[]> ReadFile = _ => null;
    /// <summary>FUN_140710590: sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>The longest script one packet carries, in bytes: the u16 length of the packet's string.</summary>
    public const int MaxScriptBytes = ushort.MaxValue;
    /// <summary>What a host reads of a file at most: the cap, a UTF-8 BOM and one byte more, so that a longer file is seen as too long.</summary>
    public const int MaxReadBytes = MaxScriptBytes + 3 + 1;
    /// <summary>The system chat line for a script over <see cref="MaxScriptBytes"/>. Our own text and guard: the client's WriteString
    /// cuts the string to its first 0xffff bytes (packet.h:68-74, Left(0xffff)); a cut script would not parse, so ours refuses it
    /// and says so.</summary>
    public const string TooLongText = "The script is longer than 65535 bytes, so it was not sent.";
    /// <summary>The system chat line for a script file that could not be read (our own: the client says nothing).</summary>
    public const string UnreadableText = "The script file could not be read.";
    /// <summary>Shows a system chat line (a host stand-in for the chat's system message).</summary>
    public Action<string> SystemMessage = _ => { };

    public string Path => path;

    /// <summary>vfunc_28 (@0x140c19520): UIDialog's, then OnOpen, OnPlay, OnConsole and OnExecute (compared without case).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnOpen", StringComparison.OrdinalIgnoreCase)) { Open(); return true; }
        if (string.Equals(name, "OnPlay", StringComparison.OrdinalIgnoreCase)) { Play(); return true; }
        if (string.Equals(name, "OnConsole", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(name, "OnExecute", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) Execute(Ms2.Avm2.Rt.ToString(args[0]));
            return true;
        }
        return false;
    }

    void Open()
    {
        ChooseFile(f =>
        {
            if (f is not { } v || IsClosed) return;
            path = v.Path;
            if (Host?.Entity != null) Host.Invoke(Host.Entity, "setLabel", v.FileName);
        });
    }

    void Play()
    {
        if (path.Length == 0) return;
        if (ReadFile(path) is not { } bytes) { SystemMessage(UnreadableText); return; }
        int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;   // our own step: a UTF-8 BOM is no script text
        int end = Array.IndexOf(bytes, (byte)0, skip);          // WriteString of the read buffer: up to the first NUL (uigamemakermaindialog.cpp:84-87)
        SendScript(bytes.AsSpan(skip, (end >= 0 ? end : bytes.Length) - skip).ToArray());
    }

    /// <summary>The Ugd packet of a script: over <see cref="MaxScriptBytes"/> bytes it is not sent and a system line says so.</summary>
    void SendScript(byte[] script)
    {
        if (script.Length > MaxScriptBytes) { SystemMessage(TooLongText); return; }
        Send(new UgdScriptRequest(script));
    }

    void Execute(string command)
    {
        if (string.IsNullOrEmpty(command)) return;
        SendScript(System.Text.Encoding.UTF8.GetBytes(command));
    }

    /// <summary>The bottom bar heights and margin FUN_1418dd0d0 sums (uibuiltindialog.cpp:53), as PopupNpcTalk keeps them.</summary>
    public int BottomBarHeight = 21, AdventureBarHeight = 21, ScreenMargin = 193;

    /// <summary>FUN_1418dd0d0: (DAT_1439f8ccc - 2) + the adventure bar's height - 2 with feature 0xbd + DAT_1439f8cc8: the top of
    /// the HUD's bottom block (the bars, the skill slots and the game menu).</summary>
    public int BottomInset
        => BottomBarHeight - 2 + (Model.IsFeatureEnabled(MainPlayerInfoController.AdventureLevelFeature) ? AdventureBarHeight - 2 : 0) + ScreenMargin;

    /// <summary>
    /// Bottom right (8), 5 in from the edge, over the HUD's bottom block. The client's own vfunc_43 (@0x140c19a30) aligns the
    /// console at ASDialog::vfunc_2(8, -5, -5), on the game menu (GameMenuController's place: 8, 5 over the bottom bars), which
    /// the retail client never showed beside it: it had no opener for the console. The Design Lab (our own feature) shows both, so
    /// the console takes the place the client gives a bottom right dialog over the HUD: FUN_1418dd0d0 above the bottom, as
    /// UIGlobalPortal's vfunc_43 (@0x1412c2730, with its own 0x3c more) does.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 8, -5, -BottomInset);
    }
}
