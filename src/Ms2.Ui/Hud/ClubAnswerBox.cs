namespace Ms2.Ui.Hud;

/// <summary>
/// The two answer boxes of the club packet handler: the create vote (@0x140b166d0, string 0x345, clubcli.cpp:1053) and the invite
/// (@0x140b16d20, string 0x348, clubcli.cpp:1117). Both are a yes / no box with a 20 s timer (common 0x2b8 s_msg_popup_time), modaless,
/// not blocking (FUN_141a02460) and not answered by Enter (FUN_141a024a0(0)).
/// </summary>
public static class ClubAnswerBox
{
    /// <summary>The box, not shown yet; <paramref name="answer"/> gets the button (<see cref="ClubBook"/>'s Box event).</summary>
    public static MessageBoxData Create(string text, Action<int> answer)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => { answer(button); return true; });
        box.SetTimer(ClubBook.BoxSeconds, 1, MessageBoxData.Common(0x2b8));
        box.NoInputBlock = true;
        box.Modaless = true;
        box.EnterAllowed = false;
        return box;
    }
}
