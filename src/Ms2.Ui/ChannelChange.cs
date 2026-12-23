using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>What WorldService::FUN_141bc80c0 reads before it sends a channel change.</summary>
public sealed class ChannelChangeState
{
    /// <summary>GetLocalPlayer() != null.</summary>
    public bool HasPlayer;
    /// <summary>GetCurrentChannel (@0x14092f640): DAT_1439f4a7c, or DAT_1439f4a80 while that is 0.</summary>
    public int Current;
    /// <summary>FUN_14092f660 (DAT_1439f4a7c == 0): the server announced no channel in ServerEnter.</summary>
    public bool NoServerChannel;
    /// <summary>FUN_140930b10 (DAT_143ab2878 != 0): the field's service type, set by RequestFieldEnter, is not 0.</summary>
    public bool ServiceTypeSet;
    /// <summary>PCBase::vfunc_65 (@0x14166ced0, pcbase.cpp:1284: m_unk_160 == 1, set by FieldAddUser.InBattle and OnUserBattle 0x2F): the player is in battle stance (s_change_ch_err_battle, 0x62b).</summary>
    public bool EmoteActive;
    /// <summary>PCBase::IsDead == 1.</summary>
    public bool Dead;
}

/// <summary>
/// WorldService::FUN_141bc80c0 @0x141bc80c0 (worldservice_1.cpp:4936), the channel change request: the local checks, their
/// notices (FUN_141275260(id, 1, 1)), and the Channel packet. Every caller (the minimap's and the system menu's
/// OnChangeChannel, the MoveChannel user command, the message box answer) goes through it.
/// </summary>
public static class ChannelChange
{
    /// <summary>The string id of the notice when no channel change is allowed (no channel from the server, or a field service type).</summary>
    public const int NoticeNotAllowed = 0x62a;
    /// <summary>The notice while an emote is active (PCBase::vfunc_65 == 1).</summary>
    public const int NoticeEmote = 0x62b;
    /// <summary>The notice while the player is dead.</summary>
    public const int NoticeDead = 0x62c;

    /// <summary>
    /// False (nothing sent) with no player or when the channel is the current one; false with a notice for the other
    /// refusals; otherwise <paramref name="prepare"/> (MyPC::SendFunctionCube) runs, the packet goes through
    /// <paramref name="send"/> and the result is true. The server answers with a GameToGame move.
    /// <paramref name="ask"/>, not the client's: what goes out right before the packet (the ask to keep the field,
    /// <see cref="SeamlessChannelMove.Ask"/>); null, and a null from it, sends nothing.
    /// </summary>
    public static bool Request(int channel, ChannelChangeState s, Action<int> notice, Action prepare, Action<IOutPacket> send, Func<short, IOutPacket> ask = null)
    {
        if (!s.HasPlayer) return false;
        if (s.Current == channel) return false;
        if (s.NoServerChannel || s.ServiceTypeSet) { notice(NoticeNotAllowed); return false; }
        if (s.EmoteActive) { notice(NoticeEmote); return false; }
        if (s.Dead) { notice(NoticeDead); return false; }
        prepare();
        if (ask?.Invoke((short)channel) is { } keep) send(keep);
        send(new ChannelRequest((short)channel));
        return true;
    }
}

/// <summary>
/// The channel rows UIServerListDialog::BuildChannelList @0x141ad3370 offers: the server's channels as an ATL::CRBMap keyed by
/// id (so ascending and without repeats), minus those above the field's limit (WorldService::FUN_141bd9870 reads
/// DAT_143add400, DynamicChannel kind 0's table, at the field's channel group id) for an account under GM level 50, the current channel always kept.
/// </summary>
public static class ChannelList
{
    public static List<int> Build(IEnumerable<int> ids, int selected, int limit, int gmLevel)
    {
        var map = new SortedSet<int>(ids);
        var rows = new List<int>();
        foreach (int id in map)
        {
            if (gmLevel < 50 && id != selected && id > limit) continue;
            rows.Add(id);
        }
        return rows;
    }
}

/// <summary>
/// CNetworkService::SaveServerAddress (@0x141539130, networkservice.cpp:577-580) and RestoreServerAddress (@0x141539180,
/// :582-588): OnServerEnter saves the active game server address when the channel is non-zero (scenestategame.cpp:2081-2082);
/// CSceneStateMove::OnUpdate (:95-110) restores it once after all retries fail when GameToGame's kind was 0x11 (channel move).
/// </summary>
public sealed class SavedServerAddress
{
    public const byte ChannelMoveKind = 0x11;

    public string Host { get; private set; } = "";
    public ushort Port { get; private set; }

    public void Save(string host, ushort port)
    {
        Host = host ?? "";
        Port = port;
    }

    /// <summary>Clears the saved game server address (used on disconnect / return to login).</summary>
    public void Clear()
    {
        Host = "";
        Port = 0;
    }

    public void NoteServerEnter(short serverEnterChannel, string currentHost, ushort currentPort)
    {
        if (serverEnterChannel != 0) Save(currentHost, currentPort);
    }

    public bool TryRestore(byte moveKind, ref bool alreadyRestored, out string host, out ushort port)
    {
        host = "";
        port = 0;
        if (alreadyRestored || moveKind != ChannelMoveKind) return false;
        if (string.IsNullOrEmpty(Host) || Port == 0) return false;
        alreadyRestored = true;
        host = Host;
        port = Port;
        return true;
    }
}
