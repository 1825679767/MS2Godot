using System.Text;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every hand port of a function of the client's precompiled Lua against the script of the data set the test runs on
/// (<see cref="ClientLua"/>), over a grid of inputs. The two data sets carry different scripts and the script asks for its
/// locale, so a port with the numbers of one set fails on the other. <see cref="EveryLuaFunctionTheSourceNamesIsSwept"/>
/// holds the list complete: a source file that names a function of the script (its Lua name or the CLua wrapper's) needs a
/// row here, or a reason in <see cref="NotPorts"/>. A port that names neither is out of its sight: cite the function.
/// </summary>
[DataFixture]
public class LuaPortSweepTests
{
    /// <summary>One function: its inputs, the port's answer and the script's as the client's wrapper reads it.</summary>
    /// <param name="Port">The port on one input, with the data's locale.</param>
    /// <param name="Script">The wrapper: what it pushes and which results it reads.</param>
    /// <param name="OnlyGms2">Only the GMS2 script has the function.</param>
    sealed record Row(string Lua, IEnumerable<double[]> Inputs, Func<double[], string, object> Port,
        Func<ClientLua, double[], object> Script, bool OnlyGms2 = false);

    static readonly PerDataSet<ClientLua> luaBySet = new();
    static ClientLua Lua()
    {
        if (luaBySet.Value != null) return luaBySet.Value;
        var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists("lua/Precompiled", "luapack64.o")) Assert.Ignore("no lua/Precompiled in the data set");
        return luaBySet.Value = new ClientLua(packs);
    }

    // ---- inputs -----------------------------------------------------------------------------------------------------

    static double[] Span(int from, int to, int step = 1)
    {
        var r = new List<double>();
        for (int i = from; i <= to; i += step) r.Add(i);
        return r.ToArray();
    }

    static double[] Of(params double[] v) => v;

    /// <summary>Every combination of the axes.</summary>
    static IEnumerable<double[]> Grid(params double[][] axes)
    {
        IEnumerable<double[]> all = new[] { Array.Empty<double>() };
        foreach (var axis in axes) all = all.SelectMany(head => axis, (head, v) => head.Append(v).ToArray());
        return all;
    }

    static readonly double[] Ranks = Span(-1, 8);
    static readonly double[] Levels = Of(0, 1, 2, 9, 10, 11, 29, 30, 49, 50, 51, 59, 60, 61, 69, 70, 71, 80, 90, 99);
    static readonly double[] Prices = Of(0, 1, 9, 10, 19, 20, 99, 100, 101, 999, 12345, 9999999, 10000000, 10000001, 123456789, 9900000000);
    static readonly double[] Subtypes = Span(0, 60);

    /// <summary>The scores' pushed structs: every job group (and two that are none) over seeded stats.</summary>
    static IEnumerable<double[]> ScoreInputs(int count, Func<Random, double[]> stats)
    {
        var random = new Random(1);
        foreach (double job in Of(0, 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120))
            for (int i = 0; i < count; i++)
            {
                var a = stats(random);
                a[0] = job;
                yield return a;
            }
    }

    static double[] OffenseStats(Random r)
    {
        var a = new double[32];
        for (int i = 1; i < a.Length; i++) a[i] = i is >= 8 and <= 10 or >= 14 and <= 24 or 26 or 30 or 31 ? (float)(r.NextDouble() * 0.5) : r.Next(0, 3000);
        a[25] = r.Next(80, 180);
        a[28] = r.Next(0, 8);
        return a;
    }

    static double[] DefenseStats(Random r)
    {
        var a = new double[20];
        for (int i = 1; i < a.Length; i++) a[i] = i >= 7 ? (float)(r.NextDouble() * 0.5) : r.Next(1, 5000);
        if (r.Next(8) == 0) a[2] = 0;
        return a;
    }

    // ---- the wrappers' reads (luautil.cpp) --------------------------------------------------------------------------

    static object[] Push(double[] a) => a.Select(x => (object)x).ToArray();
    static Func<ClientLua, double[], object> Int32(string f) => (lua, a) => (long)(int)lua.Call(f, Push(a)).Int(1);
    static Func<ClientLua, double[], object> Int64(string f) => (lua, a) => lua.Call(f, Push(a)).Int(1);
    static Func<ClientLua, double[], object> Single(string f) => (lua, a) => (float)lua.Call(f, Push(a)).Num(1);
    static Func<ClientLua, double[], object> Double(string f) => (lua, a) => lua.Call(f, Push(a)).Num(1);
    static Func<ClientLua, double[], object> Score(string f) => (lua, a) =>
        lua.Call(f, Push(a)) is { Failed: false } r ? r.Num(1) : null;

    static Row Ints(string f, IEnumerable<double[]> inputs, Func<double[], string, long> port) =>
        new(f, inputs, (a, l) => port(a, l), Int32(f));
    static Row Longs(string f, IEnumerable<double[]> inputs, Func<double[], string, long> port) =>
        new(f, inputs, (a, l) => port(a, l), Int64(f));
    static Row Floats(string f, IEnumerable<double[]> inputs, Func<double[], string, float> port) =>
        new(f, inputs, (a, l) => port(a, l), Single(f));
    static Row Doubles(string f, IEnumerable<double[]> inputs, Func<double[], string, double> port) =>
        new(f, inputs, (a, l) => port(a, l), Double(f));

    static int I(double v) => (int)v;
    static uint U(double v) => (uint)v;
    static ushort W(double v) => (ushort)v;

    static readonly Row[] Rows =
    {
        // motion speeds
        Floats("calc_msiR", Grid(Span(-10, 400)), (a, _) => MoveSpeedRate.Pc((long)a[0])),
        Floats("calc_rmsiR", Grid(Span(-10, 400)), (a, _) => MoveSpeedRate.Ridee((long)a[0])),
        Floats("calc_jmiR", Grid(Span(-10, 400)), (a, _) => MoveSpeedRate.Jump((long)a[0])) with { OnlyGms2 = true },
        // the global script's third argument is the map type; the Korean one has two and drops it
        Floats("calc_pc_asiR", Grid(Span(-10, 400), Of(0, 0.5f, 1, 1.1f, 2), Span(0, 20)),
            (a, locale) => AttackSpeedRate.Pc((long)a[0], (float)a[1], AttackSpeedRate.PcCap(locale == "NA", (int)a[2]))),
        Floats("calc_npc_asiR", Grid(Span(-10, 300), Of(0, 0.5f, 1, 1.1f, 2)), (a, _) => AttackSpeedRate.Npc((long)a[0], (float)a[1])),

        // quests
        Floats("calcQuestRewardExpFactorRateByRank", Grid(Span(-1, 12), Span(-1, 12), Span(-1, 3), Span(-1, 8)),
            (a, l) => QuestRewards.LuaExpFactorRateByRank(I(a[0]), I(a[1]), I(a[2]), I(a[3]), l)),
        Ints("calcQuestRewardFamePoint", Grid(Span(-1, 12), Span(-1, 12), Span(-1, 3), Span(-1, 8)),
            (a, l) => QuestRewards.LuaFamePoint(I(a[0]), I(a[1]), I(a[2]), I(a[3]), l)),
        Ints("calcFameCompletionTicketCount", Grid(Span(-1, 8), Span(-1, 12)), (a, _) => QuestRewards.LuaFameCompletionTicketCount(I(a[0]), I(a[1]))),
        Ints("calcResolvePaneltyPrice", Grid(Span(0, 100), Of(0, 1, 5), Span(-1, 3)), (a, _) => TalkCinematicController.ResolvePenaltyPrice(I(a[0]), I(a[2]))),

        // gathering and crafting
        Longs("calcGatheringReceipeRewardItemCount", Grid(Span(0, 20), Of(0, 100, 5000), Of(0, 100, 5000)),
            (a, _) => MasteryRecipeTable.LuaGatheringRewardItemCount(U(a[0]), U(a[1]), U(a[2]))),
        Longs("calcCraftReceipeRequireItemCount", Grid(Span(0, 20), Of(0, 100, 5000), Of(0, 100, 5000)),
            (a, _) => MasteryRecipeTable.LuaCraftRequireItemCount(U(a[0]), U(a[1]), U(a[2]))),
        Doubles("calcGatheringObjectgSuccessProp", Grid(Span(0, 40), Of(0, 1, 2, 3, 5, 8, 10, 13, 20), Of(0, 1, 2, 3, 5, 8, 10, 13, 20, 60), Of(0, 1, 2)),
            (a, l) => MasteryRecipeTable.LuaGatheringSuccessProp(U(a[0]), U(a[1]), U(a[2]), l, I(a[3]))),
        Longs("calcGatheringObjectgMaxCount", Grid(Span(0, 40), Span(0, 60)), (a, _) => MasteryRecipeTable.LuaGatheringMaxCount(U(a[0]), U(a[1]))),
        Ints("calcManufactureCompleteByMerat", Grid(Span(0, 40000, 7).Concat(Of(119, 120, 121, 3599, 3600, 3601, 7199, 7200, 7201, 10799, 10800, 10801, 28799, 28800, 28801)).ToArray()),
            (a, l) => ManufactureDialogController.MeratCost((long)a[0], l)),

        // items
        new("calcOHItemAdditionalLevel", Grid(Span(0, 6), Span(0, 6), Of(0, 1, 5, 6, 10, 15), Of(0, 1, 5, 6, 10, 15)),
            (a, l) => ItemLevels.OneHandedAdditionalLevel(U(a[0]), U(a[1]), U(a[2]), U(a[3]), l),
            (lua, a) => lua.Call("calcOHItemAdditionalLevel", Push(a)) is var r ? ((int)r.Int(1), (int)r.Int(2)) : default),
        // the KMS client has its formulas in the exe; the limit level is the script's last argument, which the port leaves out
        new("calcItemLevel", Grid(Span(0, 100), Span(0, 7), Of(13, 21, 30), Of(0, 10, 15), Of(59, 60, 70, 80))
                .Concat(Grid(Of(0, 49, 50, 60, 70, 99, 100), Span(0, 7), Subtypes, Span(-1, 16), Of(60))),
            (a, _) => ItemLevels.Script(I(a[0]), I(a[1]), I(a[2]), I(a[3])),
            (lua, a) => lua.Call("calcItemLevel", Push(a)) is { Failed: false } r ? ((int)r.Num(1), (int)r.Num(2)) : (0, 0), OnlyGms2: true),
        StaticRange("static_value_wapmax", 0x1c),
        StaticRange("static_value_ndd", 0x14),
        StaticRange("static_value_hp", 4),
        StaticRange("static_value_par", 0x19),
        StaticRange("static_value_mar", 0x1a),
        StaticRange("static_value_map", 0x18),
        StaticRange("static_value_pap", 0x17),
        new("static_rate_abp", Grid(Of(0, 1, 50, 91, 100), Span(-1, 99)),
            (a, _) => Gms2StaticFormula.RateRange(0x15, new Ms2.Formats.Tables.ItemOptionFormula.Item(I(a[1]), 0, 0, 1, false), I(a[0])),
            (lua, a) => lua.Call("static_rate_abp", a[0], 1.0, 40.0, 0.0, a[1], 4.0, 50.0, 0.0) is { Failed: false } r ? ((float)r.Num(1), (float)r.Num(2)) : (0f, 0f), OnlyGms2: true),
        ConstantValue("constant_value_wapmin", 0x1b),
        ConstantValue("constant_value_wapmax", 0x1c),
        ConstantValue("constant_value_ndd", 0x14),
        ConstantValue("constant_value_hp", 4),
        ConstantValue("constant_value_cap", 0x11),
        ConstantValue("constant_value_str", 0),
        ConstantValue("constant_value_dex", 1),
        ConstantValue("constant_value_int", 2),
        ConstantValue("constant_value_luk", 3),
        ConstantValue("constant_value_map", 0x18),
        ConstantValue("constant_value_par", 0x19),
        ConstantValue("constant_value_mar", 0x1a),
        Ints("calcUnlimitedEnchantItemLevel", Grid(Span(0, 40), Of(0, 10, 15, 20), Subtypes), (a, _) => ItemLevels.UnlimitedEnchantLevel(I(a[0]), I(a[1]), I(a[2]))),
        Ints("calcItemSocketMaxCount", Grid(Subtypes, Ranks, Levels, Span(0, 3)), (a, _) => ItemSocketTable.LuaMaxCount(I(a[0]), I(a[1]), W(a[2]), I(a[3]))),
        Ints("calcItemMergeRevertMeso", Grid(Ranks, Subtypes), (a, _) => ItemMergeRevertDialogController.CalcRevertMeso(I(a[0]), I(a[1]))),
        new("calcMeratSkinItemBreakReward", Grid(Of(0, 1, 3, 12), Ranks, Of(0, 100, 9999), Span(0, 7).Append(99).ToArray()),
            (a, l) => ItemBreakIngredientTable.CalcMeratSkinReward(I(a[3]), I(a[1]), l == "NA"),
            (lua, a) => lua.Call("calcMeratSkinItemBreakReward", Push(a)) is var r && r.Int(2) == 0 ? null : ((int, int)?)((int)r.Int(3), (int)r.Int(4))),
        // the function's own result: the wrapper reads the stack slot under it
        new("calcMeratSkinItemBreakRefundPercent", Grid(Of(0)),
            (_, l) => (long)ItemBreakIngredientTable.SkinBreakRefundPercent(l == "NA"),
            (lua, _) => lua.Call("calcMeratSkinItemBreakRefundPercent").Int(1)),
        // over the subtypes that can be remade: another one gets a crystal without a name from the script
        new("calcGetItemRemakeIngredientNew", Grid(Span(12, 22).Concat(Span(30, 34)).Concat(Of(40, 41)).Concat(Span(50, 56)).ToArray(), Span(0, 20), Span(1, 6), Of(50, 55, 57, 60, 65, 70, 80)),
            (a, _) => Remake(I(a[0]), I(a[1]), I(a[2]), I(a[3])), (lua, a) => RemakeOf(lua.Call("calcGetItemRemakeIngredientNew", Push(a))), OnlyGms2: true),

        // pets
        Ints("calc_TamingPetRank", Grid(Span(-5, 120)), (a, _) => TamingBarController.CalcTamingPetRank(I(a[0]))),
        Longs("calc_petExp", Grid(Prices, Levels), (a, _) => PetExpTable.CalcPetExp((long)a[0], W(a[1]))),
        new("calc_petEnchantExp", Grid(Of(1, 3), Ranks, Of(0, 1, 2, 50), Of(0, 1, 777, 123456), Of(0, 1, 9, 10, 29, 30, 31, 58, 59, 60, 61), Of(0, 10, 30), Of(50, 60, 70, 80)),
            (a, _) => PetFormulas.EnchantExp(I(a[0]), I(a[1]), W(a[2]), (long)a[3], U(a[4]), U(a[5]), W(a[6])),
            (lua, a) => lua.Call("calc_petEnchantExp", Push(a)) is var r ? (r.Int(1), r.Int(2)) : default),
        Ints("calc_petEnchantBookCost", Grid(Ranks), (a, _) => PetFormulas.EnchantBookCost(I(a[0]))),
        Ints("calc_petEnchantCost", Grid(Ranks, Ranks, Levels, Of(0, 5000)), (a, _) => PetFormulas.EnchantCost(I(a[0]), I(a[1]), W(a[2]), (long)a[3])),
        Ints("calc_petEvolutionCost", Grid(Ranks), (a, _) => PetFormulas.EvolutionCostOf(I(a[0]))),
        Ints("calc_petEvolutionResultLevel", Grid(Ranks, Levels), (a, _) => PetFormulas.EvolutionResultLevel(I(a[0]), W(a[1]))),

        // combat, revival, skill points
        Ints("calcKillCount", Grid(Levels, Levels, Of(0, 1, 2999, 3000, 3001, 4999, 5000, 5001, 9999, 10000, 10001, 4294967295), Of(0, 1, 50)),
            (a, _) => KillCount.Calc(I(a[0]), I(a[1]), U(a[2]), I(a[3]))),
        Ints("calcKillCountGrade", Grid(Span(0, 200)), (a, _) => KillCount.Grade(I(a[0]))),
        Doubles("calcKillCountBonusExpRate", Grid(Span(0, 200)), (a, _) => KillCount.BonusExpRate(I(a[0]))),
        new("calcKillCountMsg", Grid(Span(0, 200), Of(4, 5)), (a, _) => KillCount.Message(I(a[0]), () => I(a[1])),
            (lua, a) =>
            {
                lua.Random = (low, high) => (low, high) == (4, 5) ? I(a[1]) : throw new NotSupportedException($"random({low}, {high})");
                return lua.Call("calcKillCountMsg", a[0]).Str(1);
            }),
        Ints("calcRevivalMerat", Grid(Span(0, 99), Span(0, 12)), (a, l) => RevivalDialogController.CalcMerat(I(a[0]), I(a[1]), l)),
        Ints("calcRevivalMeso", Grid(Span(0, 99), Span(0, 5), Span(0, 3)), (a, l) => RevivalDialogController.CalcMeso(I(a[0]), I(a[1]), I(a[2]), l)),
        new("getMesoRevivalDailyMaxCount", Grid(Of(0)), (_, _) => (long)RevivalWiring.MesoRevivalDailyMax,
            (lua, _) => lua.Call("getMesoRevivalDailyMaxCount").Int(1)),
        Ints("calcAvailableSkillPoint", Grid(Span(0, 120)), (a, _) => HighlightGameMenuController.AvailableSkillPoint(I(a[0]))),
        new("cale_pc_OffenseScore", ScoreInputs(200, OffenseStats), (a, l) => CombatScore.Offense(a, l), Score("cale_pc_OffenseScore")),
        new("cale_pc_DefenseScore", ScoreInputs(200, DefenseStats), (a, _) => CombatScore.Defense(a), Score("cale_pc_DefenseScore")),

        // the field
        Ints("calcNpcSpawnWeight", Grid(Span(0, 5), Span(0, 5), Of(0, 1, 50, 99, 100, 250), Span(0, 20)),
            (a, _) => RegionSpawnTable.Weight(I(a[0]), I(a[1]), I(a[2]), I(a[3]))),
        Ints("calcTaxiCharge", Grid(Span(0, 60), Span(0, 99)), (a, _) => TaxiManager.CalcTaxiCharge(I(a[0]), W(a[1]))),
        Ints("calcAirTaxiCharge", Grid(Span(0, 99)), (a, _) => TaxiManager.CalcAirTaxiCharge(W(a[0]))),

        // the older guild levels
        Ints("calcGuildFundMax", Grid(Span(-3, 120)), (a, _) => OldGuildLevels.FundMax(I(a[0]))),
        Ints("calcGetExtendCapacity", Grid(Span(-3, 120)), (a, _) => OldGuildLevels.NextPlaces(I(a[0]))),
        Ints("calcGetExtendCapacityPrice", Grid(Span(-3, 120)), (a, _) => OldGuildLevels.NextPlacesPrice(I(a[0]))),
        Ints("calcGuildSkillCost", Grid(Of(0, 50, 60, 70), Span(-1, 90), Of(0, 1, 3, 5, 9, 10, 11, 99, 1000, 12345, 99999, 20000000)), (a, _) => OldGuildLevels.SkillCost(I(a[1]), I(a[2]))),

        // the markets
        Longs("calc_blackMarketRegisterDeposit", Grid(Prices), (a, _) => BlackMarketBook.RegisterDeposit((long)a[0])),
        new("calc_blackMarketRegisterDepositMax", Grid(Of(0)), (_, _) => BlackMarketBook.RegisterDepositMax,
            (lua, _) => lua.Call("calc_blackMarketRegisterDepositMax").Int(1)),
        new("calc_blackMarketRegisterDepositPercent", Grid(Of(0)), (_, _) => (long)BlackMarketBook.RegisterDepositPercent,
            (lua, _) => lua.Call("calc_blackMarketRegisterDepositPercent").Int(1)),
        Floats("calc_blackMarketCostRate", Grid(Ranks), (_, l) => (float)BlackMarketBook.LuaCostRate(l)),
        Longs("calc_blackMarketBuyFeeCost", Grid(Prices, Ranks, Of(0, 5), Of(0, 15)),
            (a, l) => new BlackMarketBook { Locale = l }.BuyFee(Item.Create(new ItemData(), I(a[1])), (long)a[0])),
        new("calcMarketRegisterFee", Grid(Span(0, 200)), (a, l) => MeratHeldProducts.RegisterFee(I(a[0]), l),
            (lua, a) => lua.Call("calcMarketRegisterFee", a[0], lua.Locale).Int(1)),
        new("calcMarketSellPriceMinMaxMusicScore", Grid(Of(0)), (_, l) => MeratHeldProducts.ScoreSellPriceBounds(l),
            (lua, _) => lua.Call("calcMarketSellPriceMinMaxMusicScore", lua.Locale) is var r ? (r.Int(1), r.Int(2)) : default),
    };

    static object Remake(int subtype, int count, int rarity, int level)
    {
        var item = Item.Create(new ItemData { Id = 1, Type = 1, Subtype = subtype, LevelLimit = level }, rarity);
        item.Record = new EquipItem { Id = 1, RemakeCount = count };
        return string.Join(" ", ItemRemakeOptionDialogController.Gms2RemakeIngredients(item).Select(i => $"{i.Tag}x{i.Count}"));
    }

    static object RemakeOf(ClientLua.Results r) =>
        string.Join(" ", Enumerable.Range(0, r.Count / 2).Select(i => $"{ItemTags.ByName(r.Str(2 * i + 1))}x{r.Int(2 * i + 2)}"));

    /// <summary>A static option's range (CLua::CalcOptionRange, GMS2_64 @0x1403d85f0): optionRandom, 1, equip subtype, job, level factor,
    /// rarity, level limit, 0. An error in the script leaves the caller's zeros.</summary>
    static Row StaticRange(string function, int stat) => new(function,
        Grid(Of(0, 91), Of(12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 30, 31, 32, 33, 34, 40, 41, 50, 51, 52, 53, 54, 55, 56),
            Of(0, 10, 40, 110), Of(1, 30, 49, 50, 56, 70, 92), Span(1, 6), Of(40, 50, 60, 70, 80, 90)),
        (a, _) => Gms2StaticFormula.Range(stat, new Ms2.Formats.Tables.ItemOptionFormula.Item(I(a[3]), I(a[1]), I(a[2]), 1, false), I(a[0]), I(a[4]), I(a[5])),
        (lua, a) => lua.Call(function, a[0], 1.0, a[1], a[2], a[3], a[4], a[5], 0.0) is { Failed: false } r ? (r.Int(1), r.Int(2)) : (0L, 0L), OnlyGms2: true);

    static double[] ConstantSlots => Of(12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 30, 31, 32, 33, 34, 40, 41, 50, 51, 52, 53, 54, 55, 56);
    static double[] Jobs => Of(0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110);

    /// <summary>A constant option of a pick row, the first number of the same call: optionRandom, the row's formula number, equip subtype, job,
    /// level factor, rarity, level limit, more than one job.</summary>
    static Row ConstantValue(string function, int stat) => new(function,
        (stat switch        // each axis only where the function reads it: a main stat no level factor and no rarity, only the attack and the defence the others
        {
            0 or 1 or 2 or 3 => Grid(Of(0), Of(1), Of(12, 14, 22, 30, 54), Jobs, Of(56), Of(4), Of(1, 19, 20, 21, 35, 50, 51, 52, 60, 70, 90), Of(0, 1)),
            0x14 => Grid(Of(0, 91), Of(1, 2), ConstantSlots[..12], Jobs, Of(0, 49, 92), Of(1, 4, 5, 6), Of(40, 50, 60, 70, 80, 90), Of(0)),
            0x1b or 0x1c => Grid(Of(0, 91), Of(1, 2), ConstantSlots[10..], Of(0), Of(0, 1, 30, 49, 50, 70, 92), Span(1, 6), Of(40, 50, 60, 70, 80, 90), Of(0)),
            _ => Grid(Of(0), Of(1), ConstantSlots, Of(0), Of(0, 1, 5, 6, 49, 50, 51, 57, 58, 70, 92), Span(1, 6), Of(50, 60, 70), Of(0)),
        })
            .Where(a => a[7] == 0 || a[3] == 100),
        (a, _) => Gms2ConstantFormula.Value(stat, (uint)a[1], new Ms2.Formats.Tables.ItemOptionFormula.Item(I(a[4]), I(a[2]), I(a[3]), 1, a[7] != 0), I(a[0]), I(a[5]), I(a[6])),
        (lua, a) => lua.Call(function, Push(a)) is { Failed: false } r ? r.Int(1) : 0L, OnlyGms2: true);

    /// <summary>Functions the source names without a port of its own.</summary>
    static readonly Dictionary<string, string> NotPorts = new(StringComparer.Ordinal)
    {
        ["ceil"] = "the script's helper, a common word",
        ["floor"] = "the script's helper, a common word",
        ["round"] = "the script's helper, a common word",
        ["dump"] = "the script's helper, a common word",
        ["clip_value"] = "the helper inside the speed rates, swept through them",
        ["get_locale"] = "the script's locale, which ClientLua sets",
        ["set_locale"] = "the script's locale, which ClientLua sets",
        ["calc_petEnchantBaseCost"] = "the helper inside calc_petEnchantBookCost and calc_petEnchantCost, swept through them",
        ["calcSendMailFee"] = "no port: the client computes a mail fee nobody reads",
        ["calc_pc_damage"] = "no port: only without the feature StatScore_01, which both data sets have",
    };

    // ---- the tests --------------------------------------------------------------------------------------------------

    [Test, GameData]
    public void EveryPortAnswersAsTheDatasScript()
    {
        var lua = Lua();
        var report = new StringBuilder();
        int inputs = 0, functions = 0;
        foreach (var row in Rows)
        {
            if (!lua.Has(row.Lua))
            {
                if (!row.OnlyGms2 || lua.Locale == "NA") report.AppendLine($"{row.Lua}: not in the script");
                continue;
            }
            int bad = 0, n = 0, failed = lua.Failures;
            foreach (var a in row.Inputs)
            {
                n++;
                object want = row.Script(lua, a), got = row.Port(a, lua.Locale);
                if (Equals(want, got)) continue;
                if (bad++ < 3) report.AppendLine($"{row.Lua}({string.Join(", ", a)}): the script {want ?? "fails"}, the port {got ?? "fails"}");
            }
            if (n == 0) report.AppendLine($"{row.Lua}: no input");
            else if (lua.Failures - failed >= n) report.AppendLine($"{row.Lua}: the script failed on every input");
            if (bad > 3) report.AppendLine($"{row.Lua}: {bad} of {n} inputs differ");
            inputs += n;
            functions++;
        }
        TestContext.Out.WriteLine($"{lua.Locale}: {functions} functions, {inputs} inputs");
        Assert.That(report.ToString(), Is.Empty);
    }

    static string Key(string name) => name.Replace("_", "").ToLowerInvariant();

    const uint Seed = 2166136261;
    static uint Mix(uint hash, char c) => (hash ^ c) * 16777619;

    /// <summary>The words of a text whose <see cref="Key"/> has one of the hashes: no string for the millions of others.</summary>
    static List<string> Words(string text, HashSet<uint> hashes)
    {
        var found = new List<string>();
        for (int i = 0; i < text.Length;)
        {
            if (!char.IsAsciiLetter(text[i]) && text[i] != '_') { i++; continue; }
            int from = i;
            uint hash = Seed;
            for (; i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'); i++)
                if (text[i] != '_') hash = Mix(hash, char.ToLowerInvariant(text[i]));
            if (hashes.Contains(hash)) found.Add(text[from..i]);
        }
        return found;
    }

    [Test, GameData]
    public void EveryLuaFunctionTheSourceNamesIsSwept()
    {
        var functions = Lua().Functions.ToDictionary(Key, f => f);
        var hashes = functions.Keys.Select(k => k.Aggregate(Seed, Mix)).ToHashSet();
        var named = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        foreach (var dir in new[] { "src", "game" })
            foreach (var file in Sources(Path.Combine(root, dir)))
                foreach (var word in Words(File.ReadAllText(file), hashes))
                    if (functions.TryGetValue(Key(word), out var f)) named.TryAdd(f, Path.GetRelativePath(root, file));
        var swept = Rows.Select(r => r.Lua).ToHashSet();
        Assert.That(swept, Has.Count.EqualTo(Rows.Length), "one row a function");
        Assert.That(swept.Intersect(NotPorts.Keys), Is.Empty);
        Assert.That(named.Where(n => !swept.Contains(n.Key) && !NotPorts.ContainsKey(n.Key)).Select(n => $"{n.Key} in {n.Value}"), Is.Empty,
            "a script function named in the source without a row in Rows");
        Assert.That(NotPorts.Keys.Except(named.Keys), Is.Empty, "a reason for a function the source no longer names");
    }

    /// <summary>The C# files below a folder, without the build output folders.</summary>
    static IEnumerable<string> Sources(string dir) =>
        Directory.EnumerateFiles(dir, "*.cs").Concat(Directory.EnumerateDirectories(dir)
            .Where(d => Path.GetFileName(d) is not ("bin" or "obj") && !Path.GetFileName(d).StartsWith('.')).SelectMany(Sources));
}
