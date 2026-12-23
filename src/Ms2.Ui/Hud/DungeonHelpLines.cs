using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// What the chat does with a DungeonHelp packet (UIMessengerBrowser::FUN_141a230e0 and FUN_141a233d0, uimessenger.cpp:3018-3066):
/// nothing for a room without a row or a leader on the block list; else the party's deadline is set and the line goes in.
/// </summary>
public sealed class DungeonHelpLines
{
    public MessengerBrowser Browser;
    /// <summary>DungeonRoomTable::GetRoom.</summary>
    public Func<int, DungeonRoomData> RoomOf = _ => null;
    /// <summary>CBuddyManager::FUN_140ae51b0 (buddymanager.cpp:231): the character id is blocked.</summary>
    public Func<long, bool> IsBlocked = _ => false;
    /// <summary>CPartyManager::SetPartyDeadline (partymanager.cpp:1625).</summary>
    public Action<int> SetPartyDeadline = _ => { };

    public void Apply(DungeonHelpMessage m)
    {
        if (RoomOf(m.RoomId) is not { } room || IsBlocked(m.CharacterId)) return;
        SetPartyDeadline(m.PartyId);
        Browser.AddDungeonHelpLine(m, room);
    }
}
