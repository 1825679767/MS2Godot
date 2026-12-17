namespace Ms2.Ui.Items;

/// <summary>
/// The pet compose and evolution calcs of lua/Precompiled.m2d that the pet window calls through CLua (luautil.cpp:1246-1350).
/// A rank outside a table's rows indexes nil, so the Lua call fails and the wrapper returns 0 (its "!context->Call()" path).
/// </summary>
public static class PetFormulas
{
    static readonly long[] EnchantBase = { 3000, 5000, 10000, 30000, 50000 };
    static readonly long[] EnchantPerLevel = { 1000, 10000, 50000, 150000, 250000 };
    static readonly double[] ExpBase = { 1500, 3000, 12000, 24000, 48000 };
    static readonly double[] ExpPerLevel = { 22000, 55000, 90000, 90000, 90000 };
    static readonly long[] EvolutionCost = { 20000, 50000, 200000, 500000 };

    static bool In<T>(T[] rows, int rank) => rank >= 1 && rank <= rows.Length;

    /// <summary>The script's global floor(x, digits) with no digits: math.floor(x + FLOAT_EPSILON) (FLOAT_EPSILON = 1e-06).</summary>
    static double Floor(double x) => Math.Floor(x + 1e-06);

    /// <summary>CLua::CalcPetEnchantBookCost @0x1406790e0: calc_petEnchantBookCost(rank) = calc_petEnchantBaseCost(rank), the row
    /// 3000 / 5000 / 10000 / 30000 / 50000, read back through an int.</summary>
    public static long EnchantBookCost(int rank) => In(EnchantBase, rank) ? EnchantBase[rank - 1] : 0;

    /// <summary>
    /// CLua::CalcPetEnchantCost @0x140679260 (pet rank, ingredient rank, ingredient pet level, ingredient exp): the base cost of the
    /// pet's rank plus (level - 1, at least 0) times 1000 / 10000 / 50000 / 150000 / 250000 of that rank; the ingredient's rank and
    /// exp are not read. The wrapper casts the result through an int.
    /// </summary>
    public static long EnchantCost(int petRank, int itemRank, ushort itemLevel, long itemExp)
    {
        if (!In(EnchantBase, petRank)) return 0;
        long v = EnchantBase[petRank - 1] + Math.Max(0, itemLevel - 1) * EnchantPerLevel[petRank - 1];
        return (int)v;
    }

    /// <summary>
    /// CLua::CalcPetEnchantExp @0x140678e80 (pet rank, ingredient rank, ingredient level, ingredient exp, count so far, bonus limit,
    /// level limit) = (exp, bonus exp). The level limit's factor is 1.5 for 60, 2.25 for 70, else 1; the count goes up by one; up to
    /// the bonus limit the rate is 1 with a 3000 x factor bonus, then it falls linearly to 0.2 at the 60th, and stays there. The exp
    /// is floor(rate x base) + floor(0.8 x (per level x (level - 1, at least 0) + exp)), floor being the script's global
    /// (math.floor(x + FLOAT_EPSILON 1e-6), not math.floor: 0.664 x 4500 gives 2988). The pet's own rank is not read.
    /// </summary>
    public static (long Exp, long Bonus) EnchantExp(int petRank, int itemRank, ushort itemLevel, long itemExp, uint count, uint limit, ushort levelLimit)
    {
        if (!In(ExpBase, itemRank)) return (0, 0);
        double factor = levelLimit == 60 ? 1.5 : levelLimit == 70 ? 2.25 : 1.0;
        double baseExp = ExpBase[itemRank - 1] * factor, perLevel = ExpPerLevel[itemRank - 1] * factor;
        double n = (double)count + 1, rate, bonus = 0;
        if (n <= limit) { bonus = 3000 * factor; rate = 1; }
        else if (n < 60) rate = 1 - (n - limit) * (1 - 0.2) / (60 - (double)limit);
        else rate = 0.2;
        double exp = Floor(rate * baseExp) + Floor(0.8 * (perLevel * Math.Max(0, itemLevel - 1) + itemExp));
        return ((long)exp, (long)bonus);
    }

    /// <summary>CLua::CalcPetEvolutionCost @0x140679460: calc_petEvolutionCost(rank) = 20000 / 50000 / 200000 / 500000.</summary>
    public static long EvolutionCostOf(int rank) => In(EvolutionCost, rank) ? EvolutionCost[rank - 1] : 0;

    /// <summary>CLua::CalcPetEvolutionResultLevel @0x1406795e0 (rank, level limit): calc_petEvolutionResultLevel = 1 for ranks 1..5
    /// (the level limit is not read), read back as a u16.</summary>
    public static ushort EvolutionResultLevel(int rank, ushort levelLimit) => (ushort)(rank >= 1 && rank <= 5 ? 1 : 0);

    /// <summary>
    /// CItemOptionTable::CalcPetRemakeCost @0x1405f4bb0 (itemoptiondata_3.cpp:274) (remake count, rarity): the pet remake's cost by
    /// string tag, in its order: 0x5d five stones, 0x60 (uint)(100 x 1.15^n + 1e-5) meso and 0x5c n x 20 + 100, n being the remake
    /// count up to 14; rarity 4 and up takes twice the stones, three times the meso and five times the last. The client
    /// lowers the meso by CGameRule::ApplyPetCrystalSale ("SalePetCrystal" events); the server charges the full cost (it has no
    /// such sale), so no sale is applied here and the cost shown is the one charged.
    /// </summary>
    public static IReadOnlyList<(int Tag, int Count)> PetRemakeCost(int remakeCount, int rarity)
    {
        int n = Math.Min(remakeCount, 14);
        int stone = 5;
        uint meso = (uint)(100.0 * Math.Pow(1.15, n) + 1e-05);
        int second = n * 20 + 100;
        if (rarity >= 4)
        {
            stone *= 2;
            meso *= 3;
            second *= 5;
        }
        return new[] { (0x5d, stone), (0x60, (int)meso), (0x5c, second) };
    }
}
