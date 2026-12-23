using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The main thing a bag item's button does, in the state the windows are in.</summary>
public enum BagMain
{
    None, Trade, Sell, Store, Dress, Outfit, Equip, Dismantle, Donate, Lock, Return, Extract, Register, Badge, Play, PetBag, Name,
    Use, Open, Read, Learn,
}

/// <summary>What can be done to change an item.</summary>
public enum BagChange { Enchant, Attributes, Sockets, Empower, Transfer, LimitBreak }

/// <summary>
/// The answer to "what can be done with this item now", for a window that has buttons where the PC has the right click, the double
/// click and the bar below the grid: the same tests (<see cref="UseMode"/>, the double click's order, each dialog's own test for
/// what it takes), so a button is there exactly when the click would do something. Nothing here sends: the window presses the
/// click <see cref="ClickOf"/> names.
/// </summary>
public sealed partial class InventoryController
{
    /// <summary>One offer: its label, and why it cannot be used now (null: it can).</summary>
    public readonly record struct BagOffer(BagMain Act, string Label, string Why)
    {
        public bool None => Act == BagMain.None;
    }

    /// <summary>The own texts of the offers ($s_ms2godot_bag_&lt;name&gt;): the game has these as sentences about the mouse only.</summary>
    public const string OfferKey = "$s_ms2godot_bag_";

    string Own(string name) => Localize(OfferKey + name);

    /// <summary>The bag item of a shown slot, as the clicks take it; null for an empty slot.</summary>
    public Item SlotItem(int slot) => Model != null && ShownItemAt(slot) is { } e ? ToItem(e, Model.Tables.Items) : null;

    /// <summary>The main button of an item: the right click's mode where the mode belongs to a window that is open or to
    /// equipment, else the double click's use.</summary>
    public BagOffer MainOffer(Item item)
    {
        if (item == null || Model == null) return default;
        int click = UseMode(item, false);
        // the hint of a refused item is 0 while the click still has a mode: the click only says no
        bool refused = click is >= 1 and <= 18 && UseMode(item, true) != click;
        string Why(string name) => refused ? Own(name) : null;
        string Word(string key, string own) => Model.Tables.Common(key) is { Length: > 0 } s ? s : Own(own);
        switch (click)
        {
            case 1: return new(BagMain.Trade, Word("s_word_trade", "trade"), refused ? TradeLimitNotice(item) ?? Own("no_trade") : null);
            case 2: return new(BagMain.Sell, Word("s_word_sell", "sell"), Why("no_sell"));
            case 3: return new(BagMain.Store, Own("store"), Why("no_store"));
            case 4: return new(BagMain.Dress, Own("dress"), Why("no_dress"));
            case 5: return new(BagMain.Outfit, Word("s_lapenshard_tabname_equip", "equip"), Unfit(item, true));
            case 6: return new(BagMain.Equip, Word("s_lapenshard_tabname_equip", "equip"), Unfit(item, true));
            case 8: case 9:
                return HeadDialog() == ItemBreakDialogController.DonationUiId
                    ? new(BagMain.Donate, Own("add"), Why("no_donate"))
                    : new(BagMain.Dismantle, Own("add"), Why("no_dismantle"));
            case 10: return new(BagMain.Lock, Own("add"), Why("no_lock"));
            case 11: return new(BagMain.Register, Own("register"), Why("no_register"));
            case 12: return new(BagMain.Badge, Word("s_lapenshard_tabname_equip", "equip"), null);
            case 13: return new(BagMain.Play, Own("add"), Why("no_play"));
            case 14: return new(BagMain.PetBag, Own("store"), null);
            case 15: return new(BagMain.Name, Own("name"), null);
            case 16: return new(BagMain.Use, Word("s_pet_training_dialog_confirm_button", "use"), null);
            case 17: return new(BagMain.Return, Own("add"), null);
            case 18: return new(BagMain.Extract, Own("add"), null);
        }
        var use = UseOf(item.Data);
        return use switch
        {
            BagMain.None => default,
            BagMain.Open => new(use, Own("open"), Unfit(item, false)),
            BagMain.Read => new(use, Own("read"), Unfit(item, false)),
            BagMain.Learn => new(use, Own("learn"), Unfit(item, false)),
            _ => new(use, Word("s_pet_training_dialog_confirm_button", "use"), Unfit(item, false)),
        };
    }

    /// <summary>Why an item is not for the character, in the words of the box that the request itself would show, in its order
    /// (<see cref="InventoryEquip.RequestEquipItem"/>, <see cref="HasUseError"/>): its time is over, or gender, job or level do not
    /// fit. What comes and goes without a word to the bag (a dead player, a cooldown) is left to the request.</summary>
    string Unfit(Item item, bool wear)
    {
        var d = item.Data;
        bool expired = item.ExpiryTime > 0 && View != null && item.ExpiryTime <= View.ServerTime() && !d.HasMaidId && (wear || !d.IsPetItem);
        if (expired && Model.Tables.Common(ExpiredKey) is { Length: > 0 } over) return over;
        if (Wearer?.Invoke() is not { } me) return null;
        string key = !d.IsGenderAllowed(me.Gender) ? GenderKey
            : !d.IsJobAllowed(me.JobGroup) ? d.Type == 1 ? EquipJobKey : DisabledJobKey
            : !d.IsLevelAllowed(me.Level) ? wear ? LowLevelKey : UseLevelKey : null;
        return key != null && Model.Tables.Common(key) is { Length: > 0 } text ? text : null;
    }

    /// <summary>What the double click does with an item (<see cref="DoubleClick"/>, the same order): None for one it leaves alone.</summary>
    static BagMain UseOf(ItemData d)
    {
        if (d.IsScoreItem || d.HasCubeTextureMesh) return BagMain.Use;
        if (d.HasFunction)
        {
            string f = d.FunctionName ?? "";
            if (f == "StoryBook") return BagMain.Read;
            return f.StartsWith("Open", StringComparison.Ordinal) && f.Contains("Box", StringComparison.Ordinal) || f == "SelectItemBox"
                ? BagMain.Open : BagMain.Use;
        }
        if (d.ShopId > 0) return BagMain.Open;
        if (d.IsPetItem) return BagMain.Use;
        if (d.IsGms2SkillBook || d.IsEmotionItem) return BagMain.Learn;
        // the item skill's cast takes these three types with a skill
        return d.Type is 2 or 5 or 9 && d.SkillId != 0 ? BagMain.Use : BagMain.None;
    }

    /// <summary>The changes this item allows, in the order they are shown; the ones it does not allow are not in it.</summary>
    public void Changes(Item item, List<BagChange> into)
    {
        into.Clear();
        if (item == null || Model == null) return;
        var d = item.Data;
        if (Model.Tables.ItemOptions.CanEnchant(item)) into.Add(BagChange.Enchant);
        if (ItemTooltip.CanRemakeOption(item, BonusAttributes)) into.Add(BagChange.Attributes);
        if (Feature(0x2e) && ItemSocketScroll.CanUseSocket(item, Feature)) into.Add(BagChange.Sockets);
        if (Feature(0x6f) && d.Fusionable != 0) into.Add(BagChange.Empower);
        if (Feature(0xa6) && Model.Tables.EnchantTransform.CanTransform(item, Now)) into.Add(BagChange.Transfer);
        if (Feature(0x10d) && d.UnlimitedEnchantMaxGrade != 0 && item.UnlimitedEnchantLevel != d.UnlimitedEnchantMaxGrade
            && (item.UnlimitedEnchantLevel != 0 || Model.Tables.ItemOptions.IsMaxGrade(item)))
            into.Add(BagChange.LimitBreak);
    }

    /// <summary>The option group Change Attributes rolls, as its dialog asks for it.</summary>
    const int BonusAttributes = 2;

    /// <summary>The item a change is started for, while its button is pressed; 0 for a press that is for none.</summary>
    public long ChangeItem { get; private set; }

    /// <summary>Presses a button for an item: the dialog that opens has the item in it.</summary>
    public void WithItem(long uid, Action press)
    {
        ChangeItem = uid;
        try { press(); }
        finally { ChangeItem = 0; }
    }

    /// <summary>The label of a change: the bag's own button text.</summary>
    public string ChangeLabel(BagChange change) => Localize(change switch
    {
        BagChange.Enchant => "$s_inventory_item_enchant",
        BagChange.Attributes => "$s_inventory_item_remakeoption",
        BagChange.Sockets => "$s_inventory_item_socket_and_gemstone",
        BagChange.Empower => "$s_inventory_item_merge",
        BagChange.Transfer => "$s_inventory_item_enchant_transform",
        _ => "$s_inventory_unlimited_enchant",
    });

    /// <summary>The bag button that opens a change's dialog, by the name the window reports.</summary>
    public static string ChangeCall(BagChange change) => change switch
    {
        BagChange.Enchant => "onClickItemEnchant",
        BagChange.Attributes => "onClickItemRemakeOption",
        BagChange.Sockets => "onClickItemSocketAndGem",
        BagChange.Empower => "onClickItemMerge",
        BagChange.Transfer => "onClickItemEnchantTransform",
        _ => "onClickUnlimitedEnchant",
    };

    /// <summary>The button the main offer presses: 1 the right click, 0 the double click.</summary>
    public static int ClickOf(BagMain act) => act is BagMain.Use or BagMain.Open or BagMain.Read or BagMain.Learn ? 0 : 1;

    /// <summary>The item can go to a quick slot from here.</summary>
    public bool OffersQuickSlot(Item item) => item != null && item.Data.IsQuickSlotUsable && AddToQuickSlot != null;

    public bool IsLocked(Item item) => item?.Record?.LockState == 1;

    /// <summary>The item can be locked, or is locked and can be unlocked: both are done in the lock dialog.</summary>
    public bool OffersLock(Item item) =>
        item != null && (IsLocked(item) || ItemLockDialogController.CanBeItemLocked(item.Record, item.Data));

    /// <summary>The item can be looked at on the character before it is worn.</summary>
    public bool OffersPreview(Item item) =>
        item != null && PreviewItem != null && item.Data.Type == 1 && item.Data.DoNotPreview == 0
        && !(item.ExpiryTime > 0 && item.ExpiryTime <= View.ServerTime());
}
