namespace Ms2.Ui.Items;

/// <summary>
/// The createType 3 constant option formulas (<see cref="Ms2.Formats.Tables.ItemOptionFormula"/>) for a client item.
/// </summary>
static class ItemOptionConstantFormula
{
    /// <summary>ItemOptionValueRef::vfunc_1 (@0x1405cf1e0, itemoptiondata_2.cpp:424-433): base value plus positive computed value.</summary>
    public static int ResolveValue(ItemData item, int stat, uint luaIndex, int baseValue, int rank)
    {
        int computed = Compute(item, stat, luaIndex, rank);
        int value = 0;
        if (baseValue != 0) value += baseValue;
        if (computed > 0) value += computed;
        return value;
    }

    /// <summary>ItemOptionValueRef::FUN_1405ce670 (@0x1405ce670, itemoptiondata_2.cpp:339-421) for <paramref name="item"/>.</summary>
    public static int Compute(ItemData item, int stat, uint luaIndex, int rank) =>
        item == null ? 0 : Ms2.Formats.Tables.ItemOptionFormula.Compute(Of(item), stat, luaIndex, rank);

    /// <summary>The inputs the formulas read of <paramref name="item"/>. The GMS2 client passes the level factor as the file has it.</summary>
    public static Ms2.Formats.Tables.ItemOptionFormula.Item Of(ItemData item) =>
        new(item.IsGms2File ? item.OptionLevelFactor : item.EffectiveOptionLevelFactor, item.EquipSubtype, GetRecommendedJob(item), item.OptionLevel, item.RecommendJobs.Count > 1);

    // @0x1405d2410 (itemoptiondata_2.cpp:1355)
    static int GetRecommendedJob(ItemData item)
    {
        if (item == null) return 0;
        foreach (int job in item.RecommendJobs)
        {
            if (job == 1 || job == 0) continue;
            return job;
        }
        return 0;
    }
}
