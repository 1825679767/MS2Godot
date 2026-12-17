using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The housing globals the cube lock check reads (MyPC::FUN_1415302e0, mypc.cpp:4445-4497), as OnResponseCube fills them
/// (scenestategame.cpp:10560-10606, :10746-10759).
/// <para>The own part (0x27): the housing grade (DAT_143ab291c), its exp (DAT_143ab2930), the day-change time
/// (DAT_143ab2928) and the grades whose reward is taken (DAT_143ab32b8). The house owner part (0x35 / 0x37): whether the pc is
/// in a house (DAT_143ab2857), its owner (DAT_143ab2938), the owner's grade (DAT_143ab2940) and trophy set
/// (DAT_143ab32d8).</para>
/// <para>0x35's two last values go to the cube map service's balance (<see cref="Ms2.Net.CubeMapInfo.SetBalance"/>).
/// The housing point dialog and the mastery dialog's sub-tabs follow 0x27 (LiveSession.HousingGradeChanged). STILL-OPEN:
/// the mastery level control and housing list (FUN_140eb2460) and the game menu 0x4e28 refresh it also runs are not ported.</para>
/// </summary>
public sealed class HousingState
{
    /// <summary>DAT_143ab291c: the own housing grade.</summary>
    public ushort Grade { get; private set; }
    /// <summary>DAT_143ab2930: the own housing exp.</summary>
    public long Exp { get; private set; }
    /// <summary>DAT_143ab2928: the time 0x27 sent, checked with IsNotRecentDayChange.</summary>
    public long DayChangeTime { get; private set; }
    /// <summary>DAT_143ab32b8 (a CAtlArray, so in packet order with repeats): the housing grades whose reward is taken.</summary>
    public readonly List<int> RewardedGrades = new();

    /// <summary>FUN_140930e10 (unit_14092f420_accountsessionstate.cpp, @0x140930e10): the grades 1 to <see cref="Grade"/> that
    /// have reward items for the job (GetInteriorItems: an item id not 0 whose item exists and recommends the job) and are not in
    /// <see cref="RewardedGrades"/>. The caller returns 0 without a local player.</summary>
    public int ClaimableGrades(Ms2.Formats.World.MasteryInteriorTable table, System.Func<int, Items.ItemData> item, int job)
    {
        if (table == null) return 0;
        int n = 0;
        for (int level = 1; level <= Grade; level++)
        {
            bool any = false;
            foreach (var g in table.Items(level))
                if (g.ItemId != 0 && item((int)g.ItemId) is { } d && d.IsJobRecommended(job)) { any = true; break; }
            if (any && !RewardedGrades.Contains(level)) n++;
        }
        return n;
    }

    /// <summary>DAT_143ab2857: set by a 0x35 for the own account.</summary>
    public bool InHouse { get; private set; }
    /// <summary>DAT_143ab2938: the house owner's id.</summary>
    public long OwnerId { get; private set; }
    /// <summary>DAT_143ab2940: the house owner's housing grade.</summary>
    public ushort OwnerGrade { get; private set; }
    /// <summary>DAT_143ab32d8: the house owner's (trophy id, grade) pairs.</summary>
    public readonly HashSet<(int Id, int Level)> OwnerTrophies = new();

    /// <summary>DAT_143ab2920: the time of the own last home vote, from a ResponseCube 0x19 for the own account
    /// (scenestategame.cpp:10325-10326); the vote button checks it with IsNotRecentDayChange.</summary>
    public long VoteTime { get; private set; }

    /// <summary>0x19 on success: only the own account's vote moves the time.</summary>
    public void Apply(ResponseCubeHomeVote m, long ownAccount)
    {
        if (m == null || m.Error != 0 || m.AccountId != ownAccount) return;
        VoteTime = m.Time;
    }

    /// <summary>HomeCommand 0 / 2 (scenestategame.cpp:7999-8016): the same time for the own account, as the server sends it at
    /// the field entry; another account's changes nothing.</summary>
    public void Apply(HomeCommandVoteTime m, long ownAccount)
    {
        if (m == null || m.AccountId != ownAccount) return;
        VoteTime = m.Time;
    }

    /// <summary>DAT_143ab291e: set by a 0x3c for the own account.</summary>
    public bool HasSecondOwner { get; private set; }
    /// <summary>DAT_143ab2948: the 0x3c owner id.</summary>
    public long SecondOwnerId { get; private set; }

    /// <summary>FUN_140930c50: in a house with a known owner.</summary>
    public bool InOwnersHouse => InHouse && OwnerId != 0;

    /// <summary>IsHousingOwner (@0x140930c90, accountsessionstate.cpp:831-840): in a house whose owner is <paramref name="id"/>.</summary>
    public bool IsHousingOwner(long id) => InHouse && OwnerId == id;

    /// <summary>FUN_140930d20 (@0x140930d20, accountsessionstate.cpp:853-862): the 0x3c flag is set and its owner is
    /// <paramref name="id"/>.</summary>
    public bool IsSecondOwner(long id) => HasSecondOwner && SecondOwnerId == id;

    /// <summary>0x3c (scenestategame.cpp:10608-10617): for the own account the flag and the owner id; <see cref="ServerEnter"/>
    /// clears them (accountsessionstate.cpp:306-307).</summary>
    public void Apply(ResponseCubeSecondOwner m, long ownAccount)
    {
        if (m == null || m.AccountId != ownAccount) return;
        HasSecondOwner = true;
        SecondOwnerId = m.OwnerId;
    }

    /// <summary>0x27 (:10560-10589): another account's packet changes nothing.</summary>
    public void Apply(ResponseCubeHousingGrade m)
    {
        if (m == null || !m.Mine) return;
        DayChangeTime = m.DayChangeTime;
        Grade = m.Grade;
        Exp = m.Exp;
        RewardedGrades.Clear();
        RewardedGrades.AddRange(m.RewardedGrades);
    }

    /// <summary>0x35 (:10590-10606): for the own account the pc is in the owner's house.</summary>
    public void Apply(ResponseCubeHouseOwner m, long ownAccount)
    {
        if (m == null || m.AccountId != ownAccount) return;
        InHouse = true;
        OwnerId = m.OwnerId;
    }

    /// <summary>0x37 (:10746-10759): the owner's grade and trophy set, replacing the old set.</summary>
    public void Apply(ResponseCubeOwnerTrophies m)
    {
        if (m == null) return;
        OwnerGrade = m.OwnerGrade;
        OwnerTrophies.Clear();
        foreach (var t in m.Trophies) OwnerTrophies.Add(t);
    }

    /// <summary>FUN_14092f420 from OnServerEnter (scenestategame.cpp:2070): the house owner part is cleared; the own part
    /// stays.</summary>
    public void ServerEnter()
    {
        InHouse = false;
        OwnerId = 0;
        OwnerGrade = 0;
        HasSecondOwner = false;
        SecondOwnerId = 0;
        OwnerTrophies.Clear();
    }

    /// <summary>Resets both own and house-owner housing state (used on disconnect / return to login).</summary>
    public void ResetAll()
    {
        Grade = 0;
        Exp = 0;
        DayChangeTime = 0;
        RewardedGrades.Clear();
        VoteTime = 0;
        ServerEnter();
    }
}
