using Ms2.Formats.World;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The party links of a chat line: UIMessenger::HandlePartyLink (@0x141a168a0, uimessenger.cpp:2302), run by the messenger movie's
/// getUserData "hyperLinkLeft" (vfunc_45, :4756) with the link's text split on ",". The first part names the link:
/// "dungeonRoom,room" (open the dungeon room dialog), "joinPartyDungeonHelper,party,leader,room" (:2365),
/// "joinPartyDungeonMember,party,leader,room" (:2407) and "inviteParty,name" (SendPartyMode1). A link with another part count does
/// nothing. The numbers are _wtoi (FUN_140718200).
/// </summary>
public sealed class PartyLinks
{
    /// <summary>The text to draw for a player's name (streamer mode's label, <see cref="UiModel.ShownName"/>).</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>The own name (MyPC vfunc_77); null without a local player.</summary>
    public Func<string> SelfName = () => null;
    /// <summary>CPartyManager::IsInParty.</summary>
    public Func<bool> IsInParty = () => false;
    /// <summary>CMyCharacter::GetDungeonEnterState (@0x140d9f880).</summary>
    public Func<int, int> EnterState = _ => 0;
    /// <summary>DungeonRoomTable::GetRoom, for ShowEnterLimitMessage (<see cref="EnterLimitNotice"/>).</summary>
    public Func<int, DungeonRoomData> RoomOf = _ => null;
    /// <summary>The limit achievement's name (enter limit 13's notice) and the limit effect's level 1 name (17's).</summary>
    public Func<int, string> AchieveName;
    public Func<uint, string> EffectName;
    /// <summary>The dungeon room's name (CStringTable::FUN_141811980(0x14, room)).</summary>
    public Func<int, string> DungeonName = _ => "";
    /// <summary>GetStringByKey.</summary>
    public Func<string, string> Key = k => k;
    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>ShowYesNoMessageBox(callback, text): the box is shown now.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_140710590: a packet goes out.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PlaySystemSound, for the invite's sound.</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>The own character's DungeonRecordManagerCli::GetRecord(room) as the server sent it; null = no record for the room
    /// (the client then reads a new zeroed one).</summary>
    public Func<int, DungeonRoomRecord> RecordOf = _ => null;
    /// <summary>UIDungeonRoomDialog::OpenRoom (0x4ebd); null = no host, the link does nothing.</summary>
    public Action<int> OpenRoom;

    /// <summary>HandlePartyLink: the link's parts (the text split on ","); nothing for an empty list or an unknown name.</summary>
    public void Handle(string[] args)
    {
        if (args == null || args.Length == 0) return;
        switch (args[0])
        {
            case "dungeonRoom":
                if (args.Length != 2) return;
                OpenRoom?.Invoke(GraphicOptionPage.Wtoi(args[1]));          // FUN_141a16c50 (:2381)
                break;
            case "joinPartyDungeonHelper":
                if (args.Length != 4) return;
                Join(GraphicOptionPage.Wtoi(args[1]), args[2], GraphicOptionPage.Wtoi(args[3]), helper: true);
                break;
            case "joinPartyDungeonMember":
                if (args.Length != 4) return;
                Join(GraphicOptionPage.Wtoi(args[1]), args[2], GraphicOptionPage.Wtoi(args[3]), helper: false);
                break;
            case "inviteParty":
                if (args.Length != 2) return;
                PartyBook.SendInvite(args[1], Send, PlaySound);              // FUN_141a17690: SendPartyMode1 (partymanager.cpp:758)
                break;
        }
    }

    /// <summary>The same for a link's text (FUN_14025a680 splits on ",").</summary>
    public void Handle(string text) => Handle((text ?? "").Split(','));

    /// <summary>DungeonRecordManagerCli::CanClaimHelperReward (@0x140b223d0): a room with no row, or one whose helper clear count is 0,
    /// has no helper reward; else the record (a new zeroed one when the player has none, so its clears are 0) needs at least that many
    /// clears (Get5c @0x140b20820, the record's i32 after the extra counts: TotalClears) and flag bit 0 (TestFlag(0) @0x14031b940).</summary>
    public static bool CanClaimHelperReward(DungeonRoomRecord record, DungeonRoomData room)
    {
        if (room == null || room.DungeonHelperRequireClearCount == 0) return false;
        int clears = record?.TotalClears ?? 0;
        return clears >= room.DungeonHelperRequireClearCount && ((record?.Flags ?? 0) & 1) != 0;
    }

    /// <summary>FUN_141a16cc0 (:2388, helper) and FUN_141a172a0 (:2407, member): no local player does nothing; the own name as the
    /// leader, a party and a dungeon enter state of 10 or more each give a notice and stop (the state through ShowEnterLimitMessage);
    /// the helper link then needs CanClaimHelperReward (else the "s_party_join_only_dungeon_expert" notice); then the yes / no box of the leader and room, whose first button sends
    /// Party 0x27 (helper) or 0x2b (member) with the party id and room, unless one of them is 0.</summary>
    void Join(int partyId, string leader, int roomId, bool helper)
    {
        string self = SelfName();
        if (self == null) return;
        if (self == leader) { Notice(Key("s_party_is_my_dungeon_help")); return; }
        if (IsInParty()) { Notice(Key("s_party_has_party")); return; }
        int state = EnterState(roomId);
        if (state >= 10)
        {
            string text = EnterLimitNotice.Text(state, RoomOf(roomId), Common, Key, AchieveName, EffectName);
            if (!string.IsNullOrEmpty(text)) Notice(text);
            return;
        }
        if (helper && !CanClaimHelperReward(RecordOf(roomId), RoomOf(roomId)))
        {
            // FUN_141a16cc0 (:2391): no room row does nothing, else the notice with the room's name and the clears it asks for
            var room = RoomOf(roomId);
            if (room == null) return;
            Notice(ClientFormat.Format(Key("s_party_join_only_dungeon_expert"), DungeonName(roomId) ?? "", room.DungeonHelperRequireClearCount));
            return;
        }
        string msg = ClientFormat.Format(Key(helper ? "s_party_join_dungeon_helper_msg" : "s_party_join_dungeon_member_msg"), ShownName(leader), DungeonName(roomId) ?? "");
        ShowBox(MessageBoxQueue.CreateWithCallback(msg, 1, (button, _) =>
        {
            if (button == 0 && partyId != 0 && roomId != 0)
                Send(helper ? new PartyDungeonHelperJoin(partyId, roomId) : new PartyDungeonMemberJoin(partyId, roomId));
            return true;
        }));
    }
}
