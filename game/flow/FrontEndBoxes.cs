using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Flow;

/// <summary>
/// The front-end's message boxes, shown in the client's one message box layer (<see cref="Ui.MessageBoxLayer"/>): the
/// login refusal notice, the character delete confirmation and the character name box.
/// </summary>
public static class FrontEndBoxes
{
    /// <summary>GetStringCommon by id for the ids used here (commonstringtable.cpp).</summary>
    static readonly Dictionary<int, string> Keys = new()
    {
        [1] = "s_char_input_name", [4] = "s_char_ask_delete", [5] = "s_char_ask_delete_with_wait",
        [7] = "s_char_ask_delete_confirm_checkbox",
    };

    public static string Common(int id) => Keys.TryGetValue(id, out var k) ? MessageBoxData.CommonByKey(k) ?? "" : "";
    static string Format(int id, params object[] args) => ClientFormat.Format(Common(id), args);

    /// <summary>
    /// CNetworkService::OnLoginResult (networkservice.cpp:991-1066): the refused result's box (<see cref="LoginRefusalBox.Build"/>),
    /// shown now (FUN_140d73c60). Result 7 sets <see cref="Ms2.Net.MsTime.SetTimeZone"/> and reads start and end as the two i64
    /// after the block type and an i32 and an i64 (LoginResultPacket.Restricted); result 0x1a's buy button opens the founders
    /// page (OnFoundersMsgBoxResult). STILL-OPEN: 0x1a's scene change (FUN_1417e25a0(0x6200085), mode select) is gated on
    /// feature 0xd8 (MushKingRoyaleModeSelect, False on KMS restore and GMS2).
    /// </summary>
    public static void LoginRefused(LoginResult r)
    {
        long start = 0, end = 0;
        if (r.State == 7 && r.Tail is { Length: >= 28 } t) { start = System.BitConverter.ToInt64(t, 12); end = System.BitConverter.ToInt64(t, 20); }
        var box = LoginRefusalBox.Build(r.State, r.Const1, r.Message, start, end, r.TimeBase,
            (button, _) => { if (button == 0) Ms2.Ui.RuntimeStderr.ForChild(() => Godot.OS.ShellOpen(LoginRefusalBox.FoundersUrl)); return true; }, r.TimeZone);
        MessageBoxQueue.Show(LoginRefusalBox.EnrichHint(box, r.State, r.Const1));
    }

    /// <summary>FUN_141b708a0 @0x141b708a0 (util.cpp:999): a time span as text.</summary>
    public static string Duration(uint seconds, bool showSeconds) => CharacterListController.TimeSpanText(seconds, showSeconds);

    /// <summary>
    /// UICharacterListDialog::vfunc_28 "OnDeletePC" (uicharacterlistdialog.cpp:2222-2244): a character at or above
    /// CharacterDestroyDivisionLevel gets s_char_ask_delete_with_wait (the limit, CharacterDestroyWaitSecond as text, the
    /// name), a lower one s_char_ask_delete (the name); then box 0xe tagged "deletePC" with a name input and the checkbox. The
    /// dialog answers it (<see cref="CharacterListController.OnMessageBox"/>).
    /// </summary>
    public static MessageBoxData DeleteConfirm(CharacterEntry pc, int divisionLevel, uint waitSeconds, CharacterListController listener)
    {
        string name = listener.ShownCharacterName(pc.User.Name);
        string msg = pc.User.Level >= divisionLevel
            ? Format(5, divisionLevel, Duration(waitSeconds, false), name)
            : Format(4, name);
        if (string.IsNullOrEmpty(msg)) return null;
        var box = MessageBoxQueue.Create(0xe, msg, listener, "deletePC");
        box.SetInput(2, "", 0, 0, 0);
        box.SetCheckbox0(Common(7), false);
        MessageBoxQueue.Show(box);   // FUN_140d73c60
        return box;
    }

    /// <summary>
    /// UICharacterCreateDialog::OnCreate @0x1418e6210 (uicameraeditdialog.cpp:2127): FUN_140d73e40(10, 1, 0, "") (common
    /// string 1), SetInput(2, "", 12, 0, 0), the callback FUN_1418e7790: OK passes the box's answer string (m_str218, the
    /// movie's "," + typed name) trimmed of ',' to <paramref name="submit"/> and keeps the box; any other button closes it.
    /// The box closes on the server's answer (FUN_14151f200 in vfunc_79 / OnCreateCharacterAnswer).
    /// </summary>
    public static MessageBoxData NameBox(System.Action<string> submit)
    {
        var box = MessageBoxQueue.CreateWithCallback(Common(1), 10, (n, d) =>
        {
            if (n != 0) return true;
            submit?.Invoke((d.ClickedTag ?? "").Trim(','));
            return false;
        });
        box.SetInput(2, "", 12, 0, 0);
        MessageBoxQueue.Show(box);
        return box;
    }
}
