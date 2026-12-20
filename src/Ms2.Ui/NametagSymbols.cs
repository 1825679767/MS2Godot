using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// CNametagSymbolTable (commonfiles/nametagsymboltable.cpp): the name tag symbols (insignias) of Table/nametagSymbol.xml by
/// id, the rules that pick a symbol's icon (GetIconRanked, and GetIcon for the name tag) and the condition that unlocks it (CheckCondition).
/// </summary>
public sealed class NametagSymbols
{
    /// <summary>NametagConditionType (FUN_1406c67a0, nametagsymboltable.cpp:347): the conditionType names; "" or an unknown
    /// name is None.</summary>
    public enum Condition { None, Level, Enchant, Title, TrophyPoint, Vip, TencentVip, Tgp, Gm, ReturnUser, Birthday, AdventureLevel, Burning, SurvivalLevel }

    /// <summary>CNametagSymbolData: id, icon, conditionType, code, hideSymbol, buffID and buffLv (pushSymbol is not read here).</summary>
    public sealed record Symbol(ushort Id, string Icon, Condition Condition, uint Code, int HideSymbol = 0, uint BuffId = 0, ushort BuffLv = 0);

    /// <summary>
    /// The local player's state CheckCondition reads: the level, adventure level, GM grade, titles and trophy tally; the server
    /// time with the premium club end (PC m_n1190, IsVip), the birthday (m_n11e8), the mentor role (m_n11cc, FUN_14165ffe0), the
    /// survival level (m_n120c, FUN_141663b50), and each shown game-layer item's rarity and enchant level (FUN_141661e40).
    /// </summary>
    public sealed record Player(int Level, int AdventureLevel, int GmGrade, IReadOnlyCollection<uint> Titles, uint TrophySum,
        long ServerTime = 0, long PremiumTime = 0, long Birthday = 0, int MentorRole = 0, short SurvivalLevel = 0,
        IReadOnlyCollection<(int Rarity, int Enchant)> ShownGear = null, Func<ushort, bool> Burning = null);

    /// <summary>Client::Constants ShowNameTagEnchantItemGrade and ShowNameTagEnchantLevel (constantsblocks.cpp:1497-1498,
    /// defaults 4 and 7), the enchant condition's least rarity and enchant level.</summary>
    public int EnchantItemGrade = 4, EnchantLevel = 7;

    /// <summary>MentoringDataTable +0x30 (m_bShowIcon, FUN_1406c7610's flag, isShowIcon of Table/MentoringConfig.xml): the return
    /// user condition is never met without it.</summary>
    public bool MentoringShowIcon = true;

    readonly Dictionary<ushort, Symbol> symbols = new();
    readonly List<ushort> ids = new();

    /// <summary>m_arrIds: the ids in the order the file lists them (Load @0x1406c54d0 adds one per element).</summary>
    public IReadOnlyList<ushort> Ids => ids;

    public static readonly NametagSymbols Empty = new();
    NametagSymbols() { }

    /// <summary>Load (@0x1406c54d0): Table/nametagSymbol.xml's &lt;symbol&gt; elements, one per id (FUN_14028faa0).</summary>
    public NametagSymbols(PackSet packs)
    {
        const string path = "table/nametagsymbol.xml";
        if (packs == null || !packs.Exists("Xml", path)) return;
        var root = GameStrings.Parse(packs.Read("Xml", path)).Root;
        if (root == null) return;
        foreach (var e in FeatureElements.Collect(packs, root, "symbol", "id"))
        {
            var s = new Symbol((ushort)Atoi(e, "id"), (string)e.Attribute("icon") ?? "", ParseCondition((string)e.Attribute("conditionType")),
                (uint)Atoi(e, "code"), (int)Atoi(e, "hideSymbol"), (uint)Atoi(e, "buffID"), (ushort)Atoi(e, "buffLv"));
            symbols[s.Id] = s;                                               // m_map.SetAt
            ids.Add(s.Id);                                                   // m_arrIds.Add
        }
    }

    static long Atoi(XElement e, string attr) => Items.ItemData.Atoi((string)e.Attribute(attr) ?? "0");

    /// <summary>FUN_1406c67a0 (@0x1406c67a0): CompareNoCase against each name.</summary>
    static Condition ParseCondition(string s) => (s ?? "").ToLowerInvariant() switch
    {
        "level" => Condition.Level,
        "enchant" => Condition.Enchant,
        "title" => Condition.Title,
        "trophy_point" => Condition.TrophyPoint,
        "vip" => Condition.Vip,
        "tencentvip" => Condition.TencentVip,
        "tgp" => Condition.Tgp,
        "gm" => Condition.Gm,
        "return_user" => Condition.ReturnUser,
        "birthday" => Condition.Birthday,
        "adventure_level" => Condition.AdventureLevel,
        "burning" => Condition.Burning,
        "survivallevel" => Condition.SurvivalLevel,
        _ => Condition.None,
    };

    /// <summary>True for the conditions <see cref="CheckCondition"/> evaluates as the client does: all but none.</summary>
    public static bool IsEvaluated(Condition c) => c is not Condition.None;

    /// <summary>Exists (@0x1406c5a70): the table has the id.</summary>
    public bool Exists(ushort id) => symbols.ContainsKey(id);

    /// <summary>IsShown (@0x1406c5c80), which the symbol dialog reads as "skip this row": the symbol is flagged hideSymbol and the
    /// local player does not meet its condition yet.</summary>
    public bool IsHiddenFor(ushort id, Player p) => Get(id) is { HideSymbol: not 0 } && CheckCondition(id, p) == 0;

    /// <summary>GetData (@0x1406c58c0): the symbol, null without one.</summary>
    public Symbol Get(ushort id) => symbols.TryGetValue(id, out var s) ? s : null;

    /// <summary>
    /// CheckCondition (@0x1406c5d60): 1 when the local player meets the symbol's condition, else 0 (also for an unknown id or
    /// a symbol without a condition): level 50, a trophy tally of 1000, the title owned, GM grade 50, adventure level 100; a shown
    /// game-layer item of <see cref="EnchantItemGrade"/> rarity enchanted to <see cref="EnchantLevel"/> (PC::FUN_141661e40,
    /// pc.cpp:3282); the premium club running (PC::IsVip, pc.cpp:2209: m_n1190 past the server time; m_n1198 is only set on the
    /// fitting doll); the mentor role 2 with the mentoring flag (FUN_14165ffe0); the birthday in the server time's month
    /// (FUN_141660030, pc.cpp:1974, both local calendar months); survival level 5 (FUN_141663b50). The Tencent VIP and TGP values
    /// (FUN_141663080, FUN_1416630c0) are set only on the Tencent build (scenestategame.cpp:11161, DAT_143ab0248 == 3), so they
    /// are 0 here. Burning (nametagsymboltable.cpp:275): MyPC::FUN_1415275b0 with the symbol id, <see cref="Player.Burning"/>
    /// (<see cref="BurningLevelupEvents.NametagMet"/>), not met without one.
    /// </summary>
    public uint CheckCondition(ushort id, Player p)
    {
        if (p == null || Get(id) is not { } s) return 0;
        return s.Condition switch
        {
            Condition.Level => p.Level >= 50 ? 1u : 0u,
            Condition.TrophyPoint => p.TrophySum >= 1000 ? 1u : 0u,
            Condition.Title => p.Titles != null && p.Titles.Contains(s.Code) ? 1u : 0u,
            Condition.Enchant => HasEnchant(p) ? 1u : 0u,
            Condition.Vip => p.PremiumTime > p.ServerTime ? 1u : 0u,
            Condition.Gm => p.GmGrade >= 50 ? 1u : 0u,
            Condition.ReturnUser => MentoringShowIcon && p.MentorRole == 2 ? 1u : 0u,
            Condition.Birthday => p.Birthday != 0 && Ms2.Net.MsTime.LocalTm(p.ServerTime).Month == Ms2.Net.MsTime.LocalTm(p.Birthday).Month ? 1u : 0u,
            Condition.AdventureLevel => p.AdventureLevel >= 100 ? 1u : 0u,
            Condition.SurvivalLevel => (ushort)p.SurvivalLevel >= 5 ? 1u : 0u,
            Condition.Burning => p.Burning != null && p.Burning(id) ? 1u : 0u,
            _ => 0,
        };
    }

    bool HasEnchant(Player p) => BestEnchant(p.ShownGear) != null;

    /// <summary>Updates <paramref name="best"/> when (<paramref name="rarity"/>, <paramref name="level"/>) meets the
    /// enchant thresholds and sorts ahead of it (Unk_PCEnchantOrder: higher level, then higher rarity; pc.cpp:3282-3310).</summary>
    public void ConsiderEnchant(ref (int Level, int Rarity)? best, int rarity, int level)
    {
        if (rarity < EnchantItemGrade || level < EnchantLevel) return;
        if (best is not { } b || level > b.Level || (level == b.Level && rarity > b.Rarity)) best = (level, rarity);
    }

    /// <summary>
    /// PC::FUN_141661e40 (@0x141661e40, pc.cpp:3282-3310): of the shown game-layer items whose rarity reaches
    /// <see cref="EnchantItemGrade"/> and whose enchant level reaches <see cref="EnchantLevel"/> the one that sorts first
    /// (Unk_PCEnchantOrder: the higher enchant level, then the higher rarity). Null when no item qualifies. The UINameTag call
    /// (uinametag.cpp:521-525) sets the symbol "enchant" with "grade" = the level (the movie's text) and "rank" = the rarity
    /// (the movie's mark class: 4 excellent, 5 legendary, 6 artifact).
    /// </summary>
    public (int Level, int Rarity)? BestEnchant(IReadOnlyCollection<(int Rarity, int Enchant)> gear)
    {
        if (gear == null) return null;
        (int Level, int Rarity)? best = null;
        foreach (var (rarity, enchant) in gear) ConsiderEnchant(ref best, rarity, enchant);
        return best;
    }

    /// <summary>Zero-allocation PC::FUN_141661e40 (pc.cpp:3282-3310) over a player's worn list: considers only game-layer items
    /// (non-zero slot where <paramref name="isShownGameItem"/> is true) without allocating a temporary list.</summary>
    public (int Level, int Rarity)? BestEnchant(IReadOnlyList<Ms2.Net.Packets.EquipItem> worn, Func<int, bool> isShownGameItem)
    {
        if (worn == null || isShownGameItem == null) return null;
        (int Level, int Rarity)? best = null;
        for (int i = 0; i < worn.Count; i++)
        {
            var e = worn[i];
            if ((int)e.Slot == 0 || !isShownGameItem(e.Id)) continue;
            ConsiderEnchant(ref best, e.Rarity, e.Enchant?.Level ?? 0);
        }
        return best;
    }

    /// <summary>UINameTag::Entity::FUN_141a5ff60 (uinametag.cpp:518-526): scans <paramref name="worn"/> only when
    /// <paramref name="id"/> is a <see cref="Condition.Enchant"/> symbol; zero allocations and zero item lookups otherwise.</summary>
    public (int Level, int Rarity)? BestEnchantFor(ushort id, IReadOnlyList<Ms2.Net.Packets.EquipItem> worn, Func<int, bool> isShownGameItem) =>
        Get(id) is { Condition: Condition.Enchant } ? BestEnchant(worn, isShownGameItem) : null;

    /// <summary>GetIconRanked (@0x1406c61a0): the icon, with the adventure level step (GetAdventureLevelIcon @0x1406c6990)
    /// or the survival level step (GetSurvivalLevelIcon @0x1406c6ab0); "" for an unknown id.</summary>
    public string IconRanked(ushort id, Player p)
    {
        if (Get(id) is not { } s) return "";
        return s.Condition switch
        {
            Condition.AdventureLevel => Step(s.Icon, (ushort)(p?.AdventureLevel ?? 0), AdventureSteps, 100),
            Condition.SurvivalLevel => Step(s.Icon, (ushort)(p?.SurvivalLevel ?? 0), SurvivalSteps, 5),
            _ => s.Icon,
        };
    }

    /// <summary>
    /// GetIcon (@0x1406c6360, nametagsymboltable.cpp:304), the icon the name tag shows (UINameTag::Entity, uinametag.cpp:528):
    /// a trophy symbol takes the step of the player's proxy trophy tally (WorldService::FindProxyObject by object id, its
    /// m_score.Sum(): under 2000 "1000", under 3000 "2000", else "3000"; the bare icon without a proxy,
    /// <paramref name="proxyTrophySum"/> null); a level symbol is "level50" to "level90" for a level in [step, step + 10)
    /// (PC::vfunc_78), else ""; a Tencent VIP symbol is the icon and its grade (0 off the Tencent build, see
    /// <see cref="CheckCondition"/>); any other symbol is <see cref="IconRanked"/>. "" for an unknown id.
    /// </summary>
    public string Icon(ushort id, Player p, int? proxyTrophySum)
    {
        if (Get(id) is not { } s) return "";
        switch (s.Condition)
        {
            case Condition.TrophyPoint:
                if (proxyTrophySum is not { } sum) return s.Icon;
                return s.Icon + (sum < 2000 ? "1000" : sum < 3000 ? "2000" : "3000");
            case Condition.Level:
            {
                ushort level = (ushort)(p?.Level ?? 0);
                for (int step = 50; step <= 90; step += 10)
                    if (level >= step && level < step + 10) return "level" + step.ToString(CultureInfo.InvariantCulture);
                return "";
            }
            case Condition.TencentVip:
                return s.Icon + "0";
            default:
                return IconRanked(id, p);
        }
    }

    static readonly ushort[] AdventureSteps = { 1000, 700, 500, 300, 100 }, SurvivalSteps = { 60, 55, 45, 35, 25, 15, 5 };

    static string Step(string icon, ushort value, ushort[] steps, int last)
    {
        foreach (var step in steps)
            if (value >= step) return icon + "_" + step.ToString(CultureInfo.InvariantCulture);
        return icon + "_" + last.ToString(CultureInfo.InvariantCulture);
    }
}
