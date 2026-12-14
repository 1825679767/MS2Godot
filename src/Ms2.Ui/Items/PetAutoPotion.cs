using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// The pet's auto potion (CPet::FUN_140b11180, unit_140b0f4c0_petactor.cpp:656-681), run from StateIdlePet::vfunc_3
/// (stateidle.cpp:812-822) each frame while the own pet idles: an owner (MyPC) that is not dead, content 3 of the
/// content shutdown not set, then once per second (<see cref="Due"/>) the rule pick (<see cref="Pick"/>), the owner's state
/// test (<see cref="CanUseSkill"/>) and CPetManager::UseItemById (petmanager.cpp:675-680: the pet bag's item first,
/// CPetInventory::UseItemSkill :644-667, then the inventory's).
/// The rules are the pet option rows (Unk_PetFoodRule key/rate/item = <see cref="PetOption.Type"/>/<see cref="PetOption.Value"/>/<see cref="PetOption.Enabled"/>).
/// </summary>
public static class PetAutoPotion
{
    /// <summary>m_tm10a8.Check(1000): the pick runs at most once per second.</summary>
    public const uint IntervalMs = 1000;

    /// <summary>Unk_IntervalTimer::Check (unit_140268010_sharedstatemap.cpp:180-190): due on the first call (<paramref name="last"/> 0)
    /// and then once the interval has passed since the last due call, which re-arms it.</summary>
    public static bool Due(ref uint last, uint now, uint interval = IntervalMs)
    {
        if (last != 0 && unchecked(now - last) < interval) return false;
        last = now;
        return true;
    }

    /// <summary>
    /// FUN_140b11c20 (petactor :807-843): the item of the rule with the lowest rate that is at or above the owner's hp percent
    /// (<c>percent &lt;= rate &amp;&amp; rate &lt; best</c>, best from 100, the first of equal rates). 0 with no hp or no max hp. A rule is
    /// skipped when its item is 0, its rate under 1 (the "off" row), or <paramref name="usable"/> refuses the item (CPetManager::FindItemById
    /// finds none, CItem::CanUseAtLevel fails, the item skill cools down (FUN_140b118f0 :775-784) or its additional is on
    /// (HasAdditionalSkill :786-805)).
    /// </summary>
    public static int Pick(IReadOnlyList<PetOption> rules, long hpCur, long hpMax, Func<int, bool> usable)
    {
        if (rules == null || hpCur == 0 || hpMax == 0) return 0;
        float percent = (float)((double)hpCur / hpMax * 100.0);
        int best = 0;
        float bestRate = 100f;
        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            if (r.Enabled == 0 || r.Value < 1f) continue;
            if (!usable(r.Enabled)) continue;
            if (percent <= r.Value && r.Value < bestRate) { best = r.Enabled; bestRate = r.Value; }
        }
        return best;
    }

    /// <summary>CPet::CanUseSkill (petactor :757-770): not in state 5 or 0x1f, nor in 0x12 when the item skill's level has a sequence.</summary>
    public static bool CanUseSkill(int ownerState, bool hasSequenceName) =>
        ownerState != 5 && ownerState != 0x1f && !(ownerState == 0x12 && hasSequenceName);

    /// <summary>HasAdditionalSkill (petactor :786-805): the level's first additional row decides: on the owner
    /// (FUN_140970020(id, level, 0, 1), <paramref name="isOn"/>) and a non-zero id. No rows: false.</summary>
    public static bool HasAdditionalOn(IReadOnlyList<(uint Id, ushort Level)> additional, Func<uint, ushort, bool> isOn)
    {
        if (additional == null || additional.Count == 0) return false;
        var (id, level) = additional[0];
        return isOn(id, level) && id != 0;
    }

    /// <summary>CPetManager::UseItemById (petmanager.cpp:675-680): the pet bag's usable item of the id
    /// (CPetInventory::UseItemById: FindUsableItemById then UseItemSkill), and when that gives 0 the bag's
    /// (Unk_Inventory::FUN_140a63000); <paramref name="use"/> is either one's record and vfunc_102. True when one was used.</summary>
    public static bool Use(Item petBagItem, Item bagItem, Func<Item, bool> use) =>
        (petBagItem != null && use(petBagItem)) || (bagItem != null && use(bagItem));
}
