namespace Ms2.Avm2;

/// <summary>
/// The generator behind Math.random (Alg::Random, sfr_gfx_13.cpp:32): eight words of state and a carry, seeded from the
/// tick clock once per process (ctor @0x1425e4f80) and shared by every movie, so no movie's draws repeat from open to open.
/// A test gives its runtime one of its own with a fixed seed (<see cref="Runtime.Random"/>).
/// </summary>
public sealed class AsRandom
{
    /// <summary>The process's generator (Random_Generator1).</summary>
    public static readonly AsRandom Shared = new((uint)Environment.TickCount);

    readonly uint[] q = new uint[8];
    uint carry = 362436;
    int at = 7;

    /// <summary>SeedRandom @0x1425e5130. STILL-OPEN: a clock of exactly 0 gives the client an all-zero state; here it counts as 1.</summary>
    public AsRandom(uint seed)
    {
        uint x = seed == 0 ? 1 : seed;
        for (int i = 0; i < 8; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; q[i] = x; }
    }

    /// <summary>NextRandom @0x1425e5080: 0 to 0xFFFFFFFE. Two threads drawing at once may get the same number, no worse.</summary>
    public uint Next()
    {
        int i = at = (at + 1) & 7;
        ulong t = 716514398UL * q[i & 7] + carry;
        uint c = (uint)(t >> 32), x = unchecked((uint)t + c);
        if (x < c) { x++; c++; }
        carry = c;
        return q[i & 7] = unchecked(0xFFFFFFFE - x);
    }

    /// <summary>Math::random @0x142429fb0 (sfr_as3_04.cpp:1806): at least 0, below 1.</summary>
    public double NextDouble() => Next() / 4294967295.0;
}
