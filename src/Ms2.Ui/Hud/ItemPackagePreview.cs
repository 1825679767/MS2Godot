using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ResolvePackage (@0x141b48f90, uiugcitemeditdialog.cpp:2431-2483) for a package item (<see cref="IsPackageItem"/>): what an
/// ItemPreview shows for it. Both ItemPreviews use it: the item preview window (<see cref="ItemPreviewController"/>, InitWithItem
/// :116-163) and the gacha shop's (<see cref="Shop.ShopAvatarPreview"/>, TryOnItem :685-720 and the avatar load's FUN_140d3d0d0
/// :310-352). ApplyItemToAvatar's package branch (itempreview.cpp:622-631) then puts <see cref="Items"/> on the PC avatar
/// (UIAvatarPC::FUN_1418bb2a0 -> FUN_1418bb3f0, uiavatarbase.cpp:1093-1140) and plays <see cref="PackageData"/>'s action
/// (ApplyToPCAvatar).
/// </summary>
public sealed class ItemPackagePreview
{
    /// <summary>m_packageItems: the equipment items the avatar wears (the ones that match the player when any does,
    /// <see cref="SplitEquips"/>, else the others).</summary>
    public List<ItemData> Items { get; } = new();
    /// <summary>*pspData: the first of <see cref="Items"/>, or the previewable non-equipment item that replaces it.</summary>
    public ItemData Data { get; private set; }
    /// <summary>*pspPackageData: the action item (FUN_141b48710) the package plays, or null.</summary>
    public ItemData PackageData { get; private set; }
    /// <summary>*pbDefault: no equipment item matched the player (the item preview window takes a default avatar then).</summary>
    public bool UseDefault { get; private set; }

    /// <summary>IsPackageItem (@0x141b49b50, uiugcitemeditdialog.cpp:2538): Type == 0x19 and not UGCMapPackage.</summary>
    public static bool IsPackageItem(ItemData d) => d != null && d.Type == 0x19 && d.FunctionName != "UGCMapPackage";

    /// <summary>FUN_141b48710 (uiugcitemeditdialog.cpp:2300): type 0x18, a skill item, type 0x17 or a ride item.</summary>
    public static bool IsActionItem(ItemData d) =>
        d != null && (d.IsEmotionItem || d.IsSkillItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsRideItem);

    /// <summary>ResolvePackage: null when the package drops nothing (the caller clears its package data then). Without a filter of
    /// the caller's the client makes a new WeaponType of the player here; <paramref name="filter"/> is that one.</summary>
    public static ItemPackagePreview Resolve(GameTables tables, ItemData data, int gender, int job, Shop.MeratWeaponFilter filter)
    {
        if (tables == null || data == null) return null;
        var equips = new List<ItemData>();
        var others = new List<ItemData>();
        CollectDrops(tables, 0, data, equips, others);
        if (equips.Count == 0 && others.Count == 0) return null;

        var r = new ItemPackagePreview();
        var matched = new List<ItemData>();
        var unmatched = new List<ItemData>();
        SplitEquips(data, equips, matched, unmatched, gender, job, filter);
        if (matched.Count > 0 || unmatched.Count > 0)
        {
            r.UseDefault = matched.Count == 0;
            var selected = r.UseDefault ? unmatched : matched;
            r.Items.AddRange(selected);
            if (selected.Count > 0) r.Data = selected[0];
            if (others.Count > 0 && !r.UseDefault && FindPreviewable(others, skipPet: true) is { } pkg)
            {
                r.Data = pkg;
                r.PackageData = pkg;
            }
        }
        else if (FindPreviewable(others, skipPet: false) is { } pkg)
        {
            if (IsActionItem(pkg)) r.PackageData = pkg;
            r.Data = pkg;
        }
        return r;
    }

    /// <summary>
    /// FUN_141b48a20 (uiugcitemeditdialog.cpp:2348): the equips of a package or limit set split into the ones the player's figure
    /// shows (<paramref name="matched"/>) and the rest. A box (<paramref name="data"/>) with a job limit (ItemLimit::HasJobLimit) is
    /// the player's when it passes the filter, one with a gender limit when that is the player's gender. With neither, or no data, the
    /// items decide: they are the player's when one that passes the filter has the player's gender, when none before it fails the
    /// filter, or when every item looked at allows both genders. An item that passes the filter matches when it has the player's
    /// gender or the box is the player's.
    /// </summary>
    public static void SplitEquips(ItemData data, List<ItemData> items, List<ItemData> matched, List<ItemData> others, int gender, int job, Shop.MeratWeaponFilter filter)
    {
        int other = gender == 0 ? 1 : 0;
        int side = 2;
        bool match;
        if (data != null && (data.HasJobLimit || data.GenderLimit != 2))
        {
            side = data.HasJobLimit ? (filter.Passes(gender, job, data) ? gender : other) : data.GenderLimit;
            match = side == gender;
        }
        else
        {
            bool allAny = true;
            foreach (var d in items)
            {
                if (d == null) continue;
                if (d.GenderLimit != 2) allAny = false;
                if (filter.Passes(gender, job, d)) { if (gender == d.GenderLimit) { side = gender; break; } }
                else side = other;
            }
            match = side != other || allAny;
        }
        foreach (var d in items)
        {
            if (d == null) continue;
            if (filter.Passes(gender, job, d) && (gender == d.GenderLimit || match)) matched.Add(d);
            else others.Add(d);
        }
    }

    /// <summary>FUN_1418bf430 / FUN_1418bf500 (uiavatarbase.cpp:2199-2243): a package item's drop box walked (to depth 3)
    /// through the unfiltered ItemDropTable::GetBoxItems, the drops split into equipment items (FUN_14053cbc0) and other items,
    /// a package among them walked in turn.</summary>
    static void CollectDrops(GameTables tables, int depth, ItemData d, List<ItemData> equips, List<ItemData> others)
    {
        if (depth > 3 || d == null) return;
        int boxId = ItemTooltip.BoxId(d, tables);
        if (boxId == 0) return;
        var drops = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        tables.IndividualDrops.GetBoxItems(boxId, drops);
        foreach (var (entry, _) in drops)
        {
            if (entry.ItemId == d.Id) continue;
            var child = tables.Items.Get(entry.ItemId);
            if (child == null) continue;
            if (child.Type == 0x19) CollectDrops(tables, depth + 1, child, equips, others);
            else (child.IsEquip ? equips : others).Add(child);
        }
    }

    /// <summary>FindPreviewablePackageItem (@0x141b49860, uiugcitemeditdialog.cpp:2513-2534): the first previewable emotion,
    /// ride, type 0x17 or skill item (or, when not <paramref name="skipPet"/>, pet item) of the package's other drops.</summary>
    public static ItemData FindPreviewable(List<ItemData> others, bool skipPet)
    {
        foreach (var d in others)
        {
            if (d == null || d.DoNotPreview != 0) continue;
            if (d.IsEmotionItem || d.IsRideItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsSkillItem) return d;
            if (!skipPet && d.IsPetItem) return d;
        }
        return null;
    }
}
