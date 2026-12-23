using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound DungeonHelp (UIMessengerBrowser::FUN_141a23060 @0x141a23060, uimessenger.cpp:3003): a party looks for people for a dungeon.
/// u8 mode; mode 0 (FUN_141a230e0) is <see cref="DungeonHelpHelper"/>, mode 1 (FUN_141a233d0) <see cref="DungeonHelpMember"/>. The client
/// leaves the body of any other mode unread, so <see cref="Read"/> gives null for one (no ExpectEnd there).
/// </summary>
public abstract record DungeonHelpMessage(int PartyId, string Leader, long AccountId, long CharacterId, int RoomId, int Members) {
    public static DungeonHelpMessage Read(ByteReader r) {
        DungeonHelpMessage m;
        switch (r.ReadByte()) {
            case 0:
                m = new DungeonHelpHelper(r.ReadInt(), r.ReadUnicodeString(), r.ReadLong(), r.ReadLong(), r.ReadInt(), r.ReadByte());
                break;
            case 1:
                m = new DungeonHelpMember(r.ReadByte(), r.ReadByte(), r.ReadInt(), r.ReadUnicodeString(), r.ReadLong(), r.ReadLong(), r.ReadInt(), r.ReadByte());
                break;
            default:
                return null;
        }
        r.ExpectEnd("DungeonHelp");
        return m;
    }
}

/// <summary>Mode 0: the party asks for a helper.</summary>
public sealed record DungeonHelpHelper(int PartyId, string Leader, long AccountId, long CharacterId, int RoomId, int Members)
    : DungeonHelpMessage(PartyId, Leader, AccountId, CharacterId, RoomId, Members);

/// <summary>Mode 1: the party asks for members; how many helpers and how many members it still needs come first.</summary>
public sealed record DungeonHelpMember(int NeedHelper, int NeedMember, int PartyId, string Leader, long AccountId, long CharacterId, int RoomId, int Members)
    : DungeonHelpMessage(PartyId, Leader, AccountId, CharacterId, RoomId, Members);
