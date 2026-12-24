using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The mastery state the client keeps: the own player's exp per type (PC::GetMastery/SetMastery, the user block's
/// 12-int list: a leading 0, then fishing, instrument, mining, foraging, ranching, farming, smithing, handicrafts,
/// alchemy, cooking, pet taming), the grade rewards received (DAT_143ab31a0, UserEnv mode 9) and the gathering counts
/// (g_143ab3150, UserEnv mode 8). Session-lived; UserEnv 8 and 9 replace their map whole (scenestategame.cpp:4469-4490).
/// </summary>
public sealed class MasteryData
{
    public const int Types = 12;

    /// <summary>The user block's list was read in (once per session).</summary>
    public bool Loaded;
    public readonly uint[] Exp = new uint[Types];
    public readonly Dictionary<uint, byte> Received = new();
    public readonly Dictionary<int, int> Gathering = new();
    /// <summary>Global client only (0x142042670, the second list of UserEnv mode 8): the counts gathered at cubes in other
    /// players' homes. The Korean client has the one list.</summary>
    public readonly Dictionary<int, int> GatheringOther = new();
    /// <summary>The global protocol: other players' homes count in <see cref="GatheringOther"/>.</summary>
    public bool SeparateOtherHomes;
    /// <summary>This session's server has sent a second list with counts. The upstream Maple2 server rolls every gather from one count and
    /// always sends the second list empty: until a server fills it, there is one list, as that server has it.</summary>
    bool secondListSent;
    /// <summary>Other players' homes have their own counts.</summary>
    public bool TwoLists => SeparateOtherHomes && secondListSent;
    long lastGatherDayTime;

    /// <summary>The own user block's mastery list.</summary>
    public void Load(int[] userBlock)
    {
        Loaded = true;
        Array.Clear(Exp);
        if (userBlock == null) return;
        for (int i = 0; i < Types && i < userBlock.Length; i++) Exp[i] = (uint)userBlock[i];
    }

    /// <summary>Clears mastery exp, received rewards, and gathering counts (used on disconnect / character switch).</summary>
    public void Clear()
    {
        Loaded = false;
        Array.Clear(Exp);
        Received.Clear();
        Gathering.Clear();
        GatheringOther.Clear();
        secondListSent = false;
        lastGatherDayTime = 0;
    }

    /// <summary>FUN_140930f20 (@0x140930f20, unit_14092f420_accountsessionstate.cpp:897-909, called from
    /// worldservice_1.cpp:9916): clears <see cref="Gathering"/> (global 0x1404e8870: both lists) in-place when server time crosses into a new calendar
    /// day (<see cref="DtEventBoard.IsEarlierDay"/> in the server time zone). Zero allocations; returns true if cleared.</summary>
    public bool CheckDailyRollover(long serverTime)
    {
        if (serverTime <= 0) return false;
        if (lastGatherDayTime == 0) { lastGatherDayTime = serverTime; return false; }
        if (lastGatherDayTime == serverTime) return false;
        bool crossed = DtEventBoard.IsEarlierDay(lastGatherDayTime, serverTime);
        lastGatherDayTime = serverTime;
        if (!crossed) return false;
        Gathering.Clear();
        GatheringOther.Clear();
        return true;
    }

    public uint Get(int type) => (uint)type < Types ? Exp[type] : 0;

    /// <summary>OnUserEnv modes 8 and 9: clear, then fill. True when the message was one of them.</summary>
    public bool Apply(UserEnvMessage m)
    {
        switch (m)
        {
            case UserEnvMessage.GatheringCounts g:
                Gathering.Clear();
                foreach (var (k, v) in g.Counts) Gathering[k] = v;
                GatheringOther.Clear();
                foreach (var (k, v) in g.Second) GatheringOther[k] = v;
                secondListSent |= g.Second.Count > 0;
                return true;
            case UserEnvMessage.MasteryRewards r:
                Received.Clear();
                foreach (var (k, v) in r.Received) Received[k] = v;
                return true;
        }
        return false;
    }

    /// <summary>OnMastery mode 1: the reward id is marked received (DAT_143ab31a0.SetAt(id, 1)).</summary>
    public void MarkReceived(int rewardId) => Received[(uint)rewardId] = 1;

    /// <summary>g_143ab3150 increment (functioncubeobject.cpp:2517-2518, interactobject.cpp:1475-1476). The global client
    /// counts a cube in another player's home (<paramref name="myHome"/> false) in the second list (0x1409adc2f).</summary>
    public void AddGathering(int recipeId, int count, bool myHome = true)
    {
        if (recipeId == 0 || count <= 0) return;
        var list = TwoLists && !myHome ? GatheringOther : Gathering;
        list.TryGetValue(recipeId, out int have);
        list[recipeId] = have + count;
    }

    /// <summary>The counts a recipe's success chance is read from: the global LimitState (0x1403ce820) takes the second list
    /// for breeding and farming (types 5 and 6) in another player's home, else the first.</summary>
    public Dictionary<int, int> GatheringFor(int type, bool myHome) =>
        TwoLists && !myHome && type is 5 or 6 ? GatheringOther : Gathering;

    /// <summary>OnMastery mode 0 (scenestategame.cpp:3930-3934): stores the new exp; returns the gain, the old grade and
    /// whether the grade changed. <paramref name="grade"/> is CMasteryTable::Grade.</summary>
    public (uint Gain, int OldGrade, bool GradeUp) SetExp(int type, int exp, Func<int, uint, int> grade)
    {
        uint old = Get(type);
        int oldGrade = grade(type, old);
        uint gain = (uint)exp - old;
        if ((uint)type < Types) Exp[type] = (uint)exp;
        return (gain, oldGrade, grade(type, (uint)exp) != oldGrade);
    }
}
