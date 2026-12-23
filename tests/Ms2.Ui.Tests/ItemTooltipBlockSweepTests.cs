using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Which lines the tooltip of every item has, against the client's own conditions written as data: a member that is missing,
/// that is there without its condition, or that no row names is reported with the item's id. The two lists follow FUN_1409e0d40
/// (astooltip.cpp:4675, an item) and FUN_1409e1770 (:4808, an item id); the conditions are read from the item data and the
/// tables. Two rows share a lookup with the tooltip, so a fault in it would not show here: a box's drawn items (GetBoxItems) and a
/// merge stone's slots (ItemMergeOptionTable). Only that a line is there is compared, not its text.
/// </summary>
[DataFixture]
public class ItemTooltipBlockSweepTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static PackSet Packs() => packs.Value ??= TestData.Packs(DataSets.Dir());

    /// <summary>A member of the tooltip and when the client sets it: true it must be there, false it must not, null what decides
    /// it is not in the item data (the reason stands in <paramref name="Source"/>).</summary>
    sealed record Block(string Member, string Source, Func<ItemData, bool?> When);

    UiModel m;
    GameTables T => m.Tables;
    bool On(int feature) => m.IsFeatureEnabled(feature);

    static bool? Always(ItemData d) => true;
    static bool? Never(ItemData d) => false;
    static bool? Unknown(ItemData d) => null;

    bool HasHousing(ItemData d) => T.Housing?.Get(d.Id) != null;

    /// <summary>FUN_1409d5920 and FUN_1409d7900: a box's contents, a couple effect box's item, else a list the function names.</summary>
    bool? HasList(ItemData d)
    {
        if (d.Type == 0x19)
        {
            var drops = new List<ItemDropEntry>();
            int box = d.OpenItemBoxId;
            if (d.HasFunctionXml || box == 0) return null;                          // ItemFunction::GetBoxId reads the xml forms
            return T.IndividualDrops.GetBoxItems(T.Items, box, m.Player.JobGroup, m.Player.Gender, true, drops) && drops.Count > 0 ? true : null;
        }
        if (d.FunctionName is "ItemChangeBeauty" or "ItemRemakeScroll") return null;
        if (d.FunctionName == "OpenCoupleEffectBox")
            return d.FunctionArgs.Count >= 2 && T.Items.Get(d.FunctionArgInt(0, 0)) != null && d.FunctionArgInt(1, 0) != 0;
        return false;
    }

    /// <summary>FUN_1409d1d80 (:2375): the rows of the full layout in their order.</summary>
    bool? HasStatText(ItemData d)
    {
        if (T.ItemDescription(d.Id, "mainDescription").Length > 0) return true;
        if (d.Type == 0xb) return T.Pets.TypeOf((uint)d.PetId) == 1;
        if (d.FunctionName is "ChatEmoticonAdd" or "QuestStart") return d.FunctionName == "QuestStart" ? true : null;
        return MaidRow(d) == true ? true : null;                                    // FUN_1409d4760 and the score text
    }

    /// <summary>FUN_1409d6730 (:3037) and SetMaidInfo (:822).</summary>
    bool? MaidRow(ItemData d) => d.MaidId > 0 && T.MaidSpecialty(d.MaidId) != null && T.MaidInfo(d.MaidId) != null;

    bool? HasSetRows(ItemData d) => T.SetItems.HasSetItem(d.OriginOrItemId) ? null : HasHousingSet(d);

    bool? HasHousingSet(ItemData d) => T.Housing?.Get(d.Id) is { SetItemId: not 0 } ? null : false;

    /// <summary>FUN_1409cb7b0 / FUN_1409cd5b0: a merge stone's option ranges.</summary>
    bool? HasMerge(ItemData d)
    {
        if (d.Subtype != 2 && !ItemMergeOptionTable.IsGms2Stone(d)) return false;
        if (T.MergeOptions.Find(null, d) is not { } slot) return false;
        return new[] { slot.FirstOrDefault(o => o.Stat != -1), slot.FirstOrDefault(o => o.Special != 0) }
            .Any(o => o != null && ItemMergeOptionTable.IsSet(o.FirstMin, o.FirstMax));
    }

    /// <summary>FUN_1409d8800 / FUN_1409d88e0 (:3347, :3359), for an item without a design or score of its own.</summary>
    bool? HasMarketLine(ItemData d)
    {
        bool market = d.UccMesh.Length > 0 || (d.Type == 0x16 && On(0xec)) || (d.Type != 0x16 && d.Type == 0xc && On(0xa9));
        return market && !d.EnableRegisterMeratMarket;
    }

    /// <summary>FUN_1409d88e0 (:3380): a score that is no custom note cannot be registered whatever its data says.</summary>
    bool? HasMarketLineOfItem(ItemData d) => HasMarketLine(d) == true || (d.Type == 0xc && !d.CustomNote && d.UccMesh.Length == 0 && On(0xa9));

    /// <summary>CItem::FUN_140525a80 (item.cpp:1688): an equip item is used when it is a design's template, has a function or opens a shop.</summary>
    static bool? HasUseHint(ItemData d)
    {
        return d.Type == 1 && d.UccMesh.Length == 0 && d.FunctionName.Length == 0 && d.ShopId <= 0 ? false : null;
    }

    /// <summary>The members both forms set alike.</summary>
    IEnumerable<Block> Shared()
    {
        foreach (var flag in new[] { "tooltip", "itemCash", "itemSkin", "itemPcBang", "itemVIP", "itemWedding", "itemName", "itemGrade", "itemKinds", "iconPath", "itemPiece", "itemPetSkin", "tooltipAlign" })
            yield return new(flag, ":4675, :4808", Always);
        yield return new("itemPet", "SetItemPetFlag without feature 0x8c", _ => !On(0x8c));
        yield return new("itemPetRank", "SetItemPetRankAndDisableShadow", d => On(0x8c) && d.Type == 0xb);
        yield return new("dropShadowDisable", "SetItemPetRankAndDisableShadow", d => On(0x8c) && d.Type == 0xb);
        yield return new("itemDescription", ":2131, :2916", Always);
        yield return new("notExchange", ":1772: left out by an install item without a housing row", d => d.Type != 6 || HasHousing(d));
        yield return new("itemSellPrice", ":1788: the transfer rule and the housing sale decide", d => d.Type == 6 && !HasHousing(d) ? false : null);
        yield return new("itemPackageList", ":2892, :3200", HasList);
        yield return new("extraDescription", ":3014, with a local player", Always);
        yield return new("gemstoneLevel", ":472", d => d.Type == 0xd && (ushort)T.GemstoneUpgrades.Level(d.Id) != 0);
        yield return new("previewSuperWorldChat", ":3294", d => d.FunctionName == "SuperWorldChat");
        yield return new("itemSeason", ":3179: the gacha box table decides", d => d.OpenGachaBoxParam0 == 0 && !T.GachaBoxes.IsCoinItem(d.Id) ? false : null);
        yield return new("itemUsePeriod", ":3070", d => d.UsePeriod > 0 || d.PCBang || d.ExpirationTime > 0 || d.ExpirationType is 1 or 2 || d.TermTag.Length != 0);
        yield return new("extraCommentAlign", ":3771: an emoticon item with pictures", d => d.FunctionName == "ChatEmoticonAdd" ? null : false);
    }

    IEnumerable<Block> OfItem() => Shared().Concat(new Block[]
    {
        new("itemMovie", ":871: a blueprint's comes from its look", d => d.Type != 0x16),
        new("ugctag", ":300", Always),
        new("ugcItemLimitRegister", ":3359", HasMarketLineOfItem),
        new("itemGuideDescription", ":2178: left out by an install item without a housing row, but not for a design's own text", d => d.Type != 6 || HasHousing(d) ? true : null),
        new("statDescription", ":2375", HasStatText),
        new("itemStatus", ":1102: the rolled options decide", d => HasMerge(d) == true ? false : null),
        new("itemStatusSet", ":920", HasSetRows),
        new("itemSocket", ":1577, only with feature 0x2e", d => On(0x2e) ? null : false),
        new("itemMerge", ":1715", HasMerge),
        new("itemCreateTime", ":1849: a made item has no design and no writer", Never),
        new("designOrgItemName", ":1849", Never),
        new("itemCompare", ":2020: nothing to compare with", Never),
        new("itemDamage", ":267: a skill or weapon text", Unknown),
        new("itemManufacture", ":822: no own maid here", Never),
        new("extraComment", ":2574", d => d.FunctionName == "ChatEmoticonAdd" || d.Type is 0xc or 0xd or 0x10 ? null : false),
        new("itemIconLock", ":2681", Always),
        new("itemIconUnLock", ":2681", Always),
        new("itemLockInfo", ":2681: not locked", Never),
        new("itemBreakIngredientList", ":3315: nothing says it can be broken", Never),
        new("petEvolution", ":2721: a new pet has no level", Never),
        new("petEvolutionGauge", ":2721", Never),
        new("petEvolutionPercent", ":2721", Never),
        new("unlimited", ":2752: not enchanted", Never),
        new("itemEquip", ":1736: not worn", Never),
        new("enablePuton", ":1736, FUN_1409e6c80", d => d.Type is 1 ? true : null),
        new("enableCompareSwap", ":1736: after enablePuton", Unknown),
        new("enableUseDbClick", ":1736, CItem::FUN_140525a80", HasUseHint),
        new("enablePreview", "another window's", Never),
        new("customizeColor", ":2499, IsCustomizable", Unknown),
        new("customizeColorData", ":2536: after customizeColor", Unknown),
        new("itemQuestInfo", ":2623: no quest links it", Never),
        new("questBeginAble", ":2623", Never),
        new("questProgress", ":2623", Never),
        new("itemEnchantExpString", ":1343, :1409: the enchant table and the pet's level decide", d => d.Type is 1 or 0xb ? null : false),
        new("itemEnchantExpPercent", ":1344, :1410", d => d.Type is 1 or 0xb ? null : false),
    });

    IEnumerable<Block> OfId() => Shared().Concat(new Block[]
    {
        new("itemMovie", ":2855", Always),
        new("ugcItemLimitRegister", ":3347", HasMarketLine),
        new("itemGuideDescription", ":2925", d => d.Type != 6 || HasHousing(d)),
        new("statDescription", ":2984, :3037", d => T.ItemDescription(d.Id, "mainDescription").Length > 0 || MaidRow(d) == true ? true : d.FunctionName == "ChatEmoticonAdd" ? null : false),
        new("itemStatusSet", ":1071", HasHousingSet),
        new("extraComment", ":3166", d => d.FunctionName == "ChatEmoticonAdd" ? null : false),
        new("itemBreakIngredientList", ":3330: the break table decides", Unknown),
    });

    void Sweep(IEnumerable<Block> list, Func<ItemData, IReadOnlyDictionary<string, object>> make)
    {
        var blocks = list.ToList();
        Assert.That(blocks.Select(b => b.Member), Is.Unique);
        var known = blocks.Select(b => b.Member).ToHashSet();
        var wrong = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        void Wrong(string what, int id) { if (!wrong.TryGetValue(what, out var ids)) wrong[what] = ids = new(); ids.Add(id); }
        int items = 0;
        var shown = new Dictionary<string, int>();
        foreach (var d in T.Items.Ids().Distinct().Select(T.Items.Get).Where(d => d != null))
        {
            if (make(d) is not { } data) { Wrong("no tooltip", d.Id); continue; }
            items++;
            foreach (var key in data.Keys)
            {
                shown[key] = shown.GetValueOrDefault(key) + 1;
                if (!known.Contains(key)) Wrong(key + " is in no row", d.Id);
            }
            foreach (var b in blocks)
                if (b.When(d) is { } want && want != data.ContainsKey(b.Member)) Wrong($"{b.Member} {(want ? "missing" : "without its condition")} ({b.Source})", d.Id);
        }
        TestContext.Out.WriteLine($"{items} items; " + string.Join(", ", shown.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Key + " " + s.Value)));
        Assert.That(items, Is.GreaterThan(1000));
        Assert.That(wrong.Select(w => $"{w.Key}: {w.Value.Count} items, e.g. {string.Join(" ", w.Value.Take(5))}"), Is.Empty);
    }

    [SetUp]
    public void MakeModel() => m = new UiModel(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    [Test]
    [GameData]
    public void EveryItemHasTheLinesTheClientGivesIt() => Sweep(OfItem(), d =>
    {
        var tip = new ItemTooltip(m, 0x80) { Owner = (2, "Solo"), OwnerWearsUid = _ => false, Localize = k => k };
        return tip.Fill(Item.Create(d, Math.Max(1, d.Rank))) ? tip.Data : null;
    });

    [Test]
    [GameData]
    public void EveryItemIdHasTheLinesTheClientGivesIt() => Sweep(OfId(), d =>
    {
        var tip = new ItemTooltip(m, 0) { Localize = k => k };
        return tip.FillById(d.Id, Math.Max(1, d.Rank)) ? tip.Data : null;
    });
}
