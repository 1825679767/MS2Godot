namespace Ms2.Ui.Hud;

/// <summary>
/// CKillCount (commonfiles/killcount.cpp, @0x14064c590-0x14064ca50), the kill combo UIKillCount owns: the count (m_08) and
/// the tick of the last counted kill (m_0c). The rules are the client chunk's Lua functions (Data/lua/Precompiled.m2d
/// luapack64.o), which the CLua wrappers call with the arguments pushed as doubles (commonfiles/luautil.cpp:705-772):
/// calcKillCount (source lines 216-228), calcKillCountGrade (191-198), calcKillCountBonusExpRate (172-188) and
/// calcKillCountMsg (201-213).
/// </summary>
public sealed class KillCount
{
    /// <summary>calcKillCount's window: a kill less than this many milliseconds after the last counted one adds to the count.</summary>
    public const uint WindowMs = 5000;
    /// <summary>calcKillCount: a mob of this level or higher always counts; a lower one only within <see cref="LevelGap"/> levels.</summary>
    public const int AnyGapLevel = 50, LevelGap = 5;

    /// <summary>m_08, GetCount (@0x14064c800).</summary>
    public int Count { get; private set; }
    /// <summary>m_0c, GetLastKillTick (@0x14064c820): GetTickCountMs2 of the last counted kill, 0 before one.</summary>
    public uint LastKillTick { get; private set; }

    /// <summary>
    /// calcKillCount(playerLevel, mobLevel, delta, count): within the window a mob of level 50 or more, or one at most 5
    /// levels from the player, adds one; another leaves the count; past the window the count starts again at 1. The
    /// wrapper (CLua::CalcKillCount @0x140675e00) pushes the delta as an unsigned int, so a tick before the last one is a
    /// very long delta.
    /// </summary>
    public static int Calc(int playerLevel, int mobLevel, uint deltaMs, int count)
    {
        if (deltaMs >= WindowMs) return 1;
        if (AnyGapLevel <= mobLevel) return count + 1;
        return Math.Abs(playerLevel - mobLevel) <= LevelGap ? count + 1 : count;
    }

    /// <summary>calcKillCountGrade: 2 above 50 kills, 1 above 20, else 0 (the movie's killcount_ani_grade01-03).</summary>
    public static int Grade(int count) => count > 50 ? 2 : count > 20 ? 1 : 0;

    /// <summary>calcKillCountBonusExpRate: the bonus exp rate the counter shows next to the count.</summary>
    public static double BonusExpRate(int count) =>
        count > 100 ? 0.15 : count > 50 ? 0.1 : count > 40 ? 0.07 : count > 30 ? 0.04 : count > 20 ? 0.01 : 0;

    /// <summary>
    /// calcKillCountMsg (CLua::CalcKillCountMsg @0x140675c30, luautil.cpp:738): the string common key of the balloon the count shows, "" for none: s_killcount_msg1 at 30, msg2 at
    /// 40, msg3 at 50, and at 100 msg4 or msg5 by math.random(4, 5) (<paramref name="random45"/>).
    /// </summary>
    public static string Message(int count, Func<int> random45) => count switch
    {
        30 => "s_killcount_msg1",
        40 => "s_killcount_msg2",
        50 => "s_killcount_msg3",
        100 => random45() == 4 ? "s_killcount_msg4" : "s_killcount_msg5",
        _ => "",
    };

    /// <summary>
    /// RegisterKill (@0x14064c5f0): the first kill makes the count 1; a later one runs calcKillCount on the time since the
    /// last counted kill (that tick taken as now while it is still 0). True, and the tick moves to now, when the count is 1
    /// or changed: the counter is shown again.
    /// </summary>
    public bool RegisterKill(int playerLevel, int mobLevel, uint nowMs)
    {
        int old = Count;
        if (Count == 0) Count = 1;
        else
        {
            if (LastKillTick == 0) LastKillTick = nowMs;
            // the levels go in as unsigned shorts (RegisterKill(unsigned short, unsigned short))
            Count = Calc((ushort)playerLevel, (ushort)mobLevel, unchecked(nowMs - LastKillTick), Count);
        }
        if (Count != 1 && Count == old) return false;
        LastKillTick = nowMs;
        return true;
    }

    /// <summary>IsComboAlive (@0x14064c840): calcKillCount(0, 0, now - last, 1) above 1, i.e. less than the window since the
    /// last counted kill.</summary>
    public bool IsComboAlive(uint nowMs) => Calc(0, 0, unchecked(nowMs - LastKillTick), 1) > 1;

    /// <summary>Reset (@0x14064c7d0).</summary>
    public void Reset() { Count = 0; LastKillTick = 0; }

    /// <summary>GetGrade (@0x14064c710).</summary>
    public int CurrentGrade => Grade(Count);
    /// <summary>GetBonusExpRate (@0x14064c6e0).</summary>
    public double CurrentBonusExpRate => BonusExpRate(Count);
}
