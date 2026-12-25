using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// What UIRpsEventDialog (0x4f5f, client/ms2/uirpseventdialog.cpp) reads outside its movie: the held rock paper scissors event (CGameRule::GetRps)
/// and the character's user values of it (attend table list 0, DAT_143ab2fc0, under the event's key m_48): 0x708 the play count, 0x709 the
/// received reward indexes, comma separated.
/// The banner minigame itself is the live session's (LiveSession.MicroGameRps); the three checks of "onOpenBanner" and the banner
/// component's open flag are hooks the HUD sets, "not in the game" without them.
/// </summary>
public sealed class RpsBoard
{
    /// <summary>The user value types: the play count and the received reward indexes.</summary>
    public const int PlayCountType = 0x708, ReceivedType = 0x709;
    /// <summary>The attend table list the values are in.</summary>
    public const int ValueList = 0;

    /// <summary>CGameRule::GetRps.</summary>
    public Func<RpsEvent> Event = () => null;
    public GameEventUserValues Values;
    public Action<IOutPacket> Send = _ => { };

    /// <summary>FUN_140b883c0: the minigame is available (the first check of onOpenBanner, notice 0xcfd).</summary>
    public Func<bool> MinigameAvailable = () => false;
    /// <summary>FUN_140b7f400(player): the player may start it (the second check, notice 0xcff).</summary>
    public Func<bool> PlayerMayStart = () => false;
    /// <summary>The player action state's current state is 0x1e (the third check, notice 0xcfe).</summary>
    public Func<bool> InReadyState = () => false;
    /// <summary>The avatar's banner component is open (FUN_140f48d40 of the component vfunc_87 returns).</summary>
    public Func<bool> BannerOpen = () => false;

    /// <summary>GetCurrentPlayCount (@0x140e832d0): user value 0x708, 0 without an event.</summary>
    public int PlayCount()
    {
        var e = Event();
        return e == null || Values == null ? 0 : Values.GetInt(ValueList, PlayCountType, e.Key);
    }

    /// <summary>FUN_140e83200 (@0x140e83200): the received indexes, the value 0x709 split at "," as ParseIntArray does (each part atoi).</summary>
    public List<int> Received()
    {
        var list = new List<int>();
        var e = Event();
        if (e == null || Values == null) return list;
        string text = Values.GetString(ValueList, ReceivedType, e.Key) ?? "";
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            list.Add(ReservedWords.Atoi(part));
        return list;
    }

    /// <summary>FUN_140e841a0 (@0x140e841a0): the rewards not received yet whose play count is reached, the game menu's count.</summary>
    public int ClaimableCount()
    {
        var e = Event();
        if (e == null) return 0;
        int played = PlayCount();
        var received = Received();
        int n = 0;
        for (int i = 0; i < e.Rewards.Count; i++)
        {
            if (received.Contains(i)) continue;
            if (played >= e.Rewards[i].Count) n++;
        }
        return n;
    }

    /// <summary>RequestReward (@0x140e83fa0): an index outside the rows or a row above the play count sends nothing, else Microgame u16 10 + i32.</summary>
    public bool RequestReward(int index)
    {
        var e = Event();
        if (e == null) return false;
        if (index < 0 || index >= e.Rewards.Count) return false;
        if (e.Rewards[index].Count > PlayCount()) return false;
        Send(new RpsRewardRequest(index));
        return true;
    }
}
