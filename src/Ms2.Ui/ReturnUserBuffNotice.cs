using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// GameEventItemBuffCli::ShowReturnUserBuffNotice (@0x140ce4580, gameeventcli.cpp:720-727), which every running ItemBuff event does at
/// the game's start: an event of the user value 0x140 writes the common string s_event_return_user_item_buff to the chat (kind 0x14)
/// when the player's value of that type is true.
/// </summary>
public static class ReturnUserBuffNotice
{
    public const int ValueType = 0x140;
    public const string TextKey = "s_event_return_user_item_buff";

    /// <summary>How many lines the running events write now, one per event that passes.</summary>
    public static int Lines(IReadOnlyList<ItemBuffEvent> running, GameEventUserValues values)
    {
        int n = 0;
        foreach (var e in running)
            if (e.ValueType == ValueType && values.GetBool(0, e.ValueType, 0)) n++;
        return n;
    }
}
