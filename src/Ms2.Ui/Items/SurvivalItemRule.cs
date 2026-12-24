using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Items;

/// <summary>
/// The global client's item rule on a Mushking Royale field (Unk_Inventory::FUN_140a661e0, @gms 0x140333820): an item of the gear,
/// mount, misc or consume tab cannot be put on, used, moved between the bags or bought, unless it is a firework (item tag 0x7e);
/// the notice names the closed tab. The Korean client's function always allows, so a host leaves <see cref="OnSurvivalField"/>
/// null there.
/// </summary>
public sealed class SurvivalItemRule
{
    /// <summary>The refusal's text, "The {0} tab cannot be accessed now." (common id 0x72 of the global client).</summary>
    public const string ClosedTabKey = "s_err_check_survival_with";

    /// <summary>The item tag that keeps an item usable (HasStringTag(0x7e), numbered as the global client does).</summary>
    public static readonly string OpenTag = ItemTags.NameOf(0x7e, true);

    /// <summary>HasStringTag(0x7e): the item is a firework.</summary>
    public static bool IsFirework(ItemData d) =>
        d != null && ItemTags.ByName(d.StringTag) is int tag and not 0 && tag == ItemTags.ByName(OpenTag);

    /// <summary>The own field is a Mushking Royale field of the global client; null: the rule does not exist.</summary>
    public Func<bool> OnSurvivalField;
    /// <summary>The item's data and its bag tab (FUN_140a617f0).</summary>
    public Func<int, ItemData> Data = _ => null;
    public Func<int, int> TabOf = _ => -1;
    /// <summary>GetInventoryTabName and the common text of a key.</summary>
    public Func<int, string> TabName = _ => "";
    public Func<string, string> Common = _ => null;
    /// <summary>FUN_141275460(text, 1, 1): the center line and its chat line.</summary>
    public Action<string> Notice;

    /// <summary>A bag tab (this client's number) the rule closes: the mask 0x885 over the global client's numbers, gear 0, mounts 2,
    /// misc 7 and consume 11.</summary>
    public static bool IsClosedTab(int tab) => Gms2InventoryTab.ToWire(tab) is 0 or 2 or 7 or 11;

    /// <summary>The item cannot be touched here; shows the notice.</summary>
    public bool Refused(int itemId)
    {
        if (OnSurvivalField?.Invoke() != true) return false;
        if (IsFirework(Data(itemId))) return false;
        int tab = TabOf(itemId);
        if (!IsClosedTab(tab)) return false;
        Notice?.Invoke(ClientFormat.Format(Common(ClosedTabKey) ?? "", TabName(tab)));
        return true;
    }
}
