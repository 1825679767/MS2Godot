using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// TabContentsPetRemakeOption (tabcontentspetremakeoption.cpp), the pet window's "petRemakeOption" frame (label 0xcd1, feature
/// 0x9a): the pet's option group 2 rolled again through the Change Attributes packets the item dialog uses, with the window kind
/// 2. Its parts are kept in order: PetRemakeOptionPetCard (the card bag "PetRemakeOptionPetCard" on m_remakeOptionCard),
/// PetRemakeOptionPetIngredient (feature 0x9b only: the lock items' consume bag "PetRemakeOptionPetIngredient" on
/// m_remakeOptionIngredient) and PetRemakeOptionBoard (m_petRemakeOptionBoard: the target bag "PetRemakeOptionBoardTarget",
/// the cost slots, the options and the submit). The sends are ChangeAttributes 6 [2] when shown, 0 the remake (with the lock
/// item's uid), 2 the new roll applied and 3 [2] the old one kept; the answers are ChangeAttributes 6 (the roll left from
/// before), 1 (the new roll), 2 (applied) and 5 (the error), each turning input back on.
/// The GM debug buttons (OnDebug / OnClickCompareEnchant) send ChangeAttributes 7 with GM grade 0x32.
/// Content 0x4d shutdown shows notice 0x2f7 on remake and debug sends (tabcontentspetremakeoption.cpp:945, 1017, 1044);
/// UIPetSystemDialog::vfunc_3 forwards item removal to vfunc_10 (<see cref="OnItemRemoved"/>).
/// </summary>
public sealed class PetRemakeOptionPage : PetSystemTab
{
    public const string Frame = "petRemakeOption";
    public const int Label = 0xcd1;
    public const int Feature = 0x9a;
    public const int LockFeature = 0x9b;
    public const string CardBag = "PetRemakeOptionPetCard";
    public const string IngredientBag = "PetRemakeOptionPetIngredient";
    public const string TargetBag = "PetRemakeOptionBoardTarget";
    public const string BindPetTag = "remakeOptionBindPet";     // s_143af3cf8 (uimessagebox.cpp:78)
    public const string BindPetKey = "s_msg_transfer_bind_pet_remakeoption";
    public const string LockFunction = "LockItemOptionPet";
    public const int PetTab = 9;
    public const int IngredientTab = 3;
    public const int MesoTag = 0x60;
    /// <summary>BindItemToSlot's CreateItemInfoSlot flags (@0x140b94260).</summary>
    public const int SlotFlags = 0x405, TipFlags = 0x2020;

    /// <summary>Pet window events the parts take: 10 the cards again, 11 an ingredient picked, 14 a card picked.</summary>
    public const int CardsChanged = 10, IngredientPicked = 0xb, CardPicked = 0xe;

    long uidPet;                                              // m_uidPet
    long uidIngredient;                                       // m_uidIngredient
    Item pet;                                                 // m_pet
    Item petNext;                                             // m_petNext
    int petIndex;                                             // m_nPetIndex
    int ingredientIndex = -1;                                 // m_nIngredientIndex
    int state;                                                // m_nState
    readonly List<long> cards = new();                        // m_petCards
    readonly List<(long Uid, int Count)> ingredients = new(); // m_ingredients
    readonly List<string> names = new();                      // the board's m_names

    public PetRemakeOptionPage(PetSystemDialogController owner) : base(owner) { }

    public override string Name => Frame;
    /// <summary>TabContentsPetRemakeOption::vfunc_8 (@0x140b94fa0, tabcontentspetremakeoption.cpp:855).</summary>
    public override int TabSubIndex => 3;
    public override int LabelId => Label;

    public long UidPet => uidPet;
    public long UidIngredient => uidIngredient;
    public Item Pet => pet;
    public Item PetNext => petNext;
    public int State => state;
    public IReadOnlyList<long> Cards => cards;
    public IReadOnlyList<(long Uid, int Count)> Ingredients => ingredients;

    UiModel Model => c.Model;
    bool HasPlayer => Model?.HasLocalPlayer == true;
    /// <summary>The constructor's part list: the ingredient part only with feature 0x9b.</summary>
    bool HasIngredientPart => Model?.IsFeatureEnabled(LockFeature) == true;
    ItemTooltip Tip => new(Model, 0);
    string Fmt(string key, params object[] a) => ClientFormat.Format(c.T(key), a);
    static ushort Level(Item i) => (ushort)(i.Record?.PetLevel ?? 1);
    static int RemakeCount(Item i) => i.Record?.RemakeCount ?? 0;
    static int MaxLockOf(Item ingredient) => ingredient?.Data?.FunctionArgInt(0, 0) ?? 0;

    // ---- the tab (vfunc_1..vfunc_10) --------------------------------------------------------------------------------------

    /// <summary>vfunc_3 (@0x140b94aa0): both lists, each part's vfunc_4 then vfunc_3, state 0, input off and ChangeAttributes 6
    /// [2]. A send the server does not take (GMS2) leaves input on and the state at 1.</summary>
    public override void Show(object ui)
    {
        root = ui;
        RebuildPetCards();
        RebuildIngredients();
        if (root == null) return;
        CardBind();
        if (HasIngredientPart) IngredientBind();
        BoardClear();
        BoardLabels();
        SetState(0);
        c.SetInputEnabled(false);
        if (c.Send(ChangeAttributesRequest.PetOpened())) return;
        // GMS2 does not take ChangeAttributes 6, so no answer comes: the cards are open at once (the item dialog's state 1 there).
        c.SetInputEnabled(true);
        SetState(1);
    }

    /// <summary>vfunc_2 (@0x140b94980): without the root nothing; 1 and 2 build both lists again; then each part's vfunc_5.</summary>
    public override void Notify(int ev)
    {
        if (root == null) return;
        if (ev is 1 or 2)
        {
            RebuildPetCards();
            RebuildIngredients();
        }
        if (ev is 1 or 2 or CardsChanged) CardBind();                                       // PetRemakeOptionPetCard::vfunc_5
        if (HasIngredientPart && ev is 1 or 2 or IngredientPicked or 12) IngredientBind();  // PetRemakeOptionPetIngredient::vfunc_5
        if (ev == CardPicked) { BoardLabels(); SelectPetCard(); }                           // PetRemakeOptionBoard::vfunc_5
        else if (ev == IngredientPicked) SelectIngredientItem();
    }

    /// <summary>vfunc_4 (@0x140b94860): state 0, both uids cleared, the lists emptied, each part's vfunc_2.</summary>
    public override void Leave()
    {
        SetState(0);
        uidPet = uidIngredient = 0;
        cards.Clear();
        ingredients.Clear();
        DropBags();
        root = null;
        c.SetInputEnabled(true);   // the client's movie goes with the window; ours stays, so a wait left open must not lock it
    }

    /// <summary>vfunc_1 (@0x140b94710): each part's vfunc_1, the root and the picks cleared.</summary>
    public override void Destroy()
    {
        DropBags();
        root = null;
        uidPet = uidIngredient = 0;
        pet = petNext = null;
        petIndex = 0;
        ingredientIndex = -1;
    }

    /// <summary>The parts' vfunc_2: the card bag, the ingredient's consume bag, the board's target bag and its slots.</summary>
    void DropBags()
    {
        c.ReleaseBag(CardBag, false);
        c.ReleaseBag(IngredientBag, true);
        c.ReleaseBag(TargetBag, false);
        foreach (var n in names) Model?.UnregisterItemSlot(n);    // DestroyItemInfoSlot
        names.Clear();
    }

    /// <summary>vfunc_6 (@0x140b94c90): OnSelectPetCard / OnSelectPetIngredient (an index when there is one) and OnPetRemakeOption
    /// are taken; GetEnableLockOption, OnClickApply, OnClickRetry and the debug buttons run but return false.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnSelectPetCard", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnSelectPetCard(Rt.ToInt32(args[0]));
            return true;
        }
        if (name.Equals("OnSelectPetIngredient", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnSelectPetIngredient(Rt.ToInt32(args[0]));
            return true;
        }
        if (name.Equals("OnPetRemakeOption", StringComparison.OrdinalIgnoreCase))
        {
            OnPetRemakeOption(false);
            return true;
        }
        if (name.Equals("GetEnableLockOption", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnGetEnableLockOption((uint)Rt.ToInt32(args[0]), args.Length > 1 ? (uint)Rt.ToInt32(args[1]) : 0);
            return false;
        }
        if (name.Equals("OnClickApply", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnClickApply(Rt.ToInt32(args[0]));
            return false;
        }
        if (name.Equals("OnClickRetry", StringComparison.OrdinalIgnoreCase))
        {
            OnClickRetry();
            return false;
        }
        if (name.Equals("OnDebug", StringComparison.OrdinalIgnoreCase))
        {
            SendDebug();
            return false;
        }
        if (name.Equals("OnClickCompareEnchant", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) SendCompareEnchant(Rt.ToString(args[0]));
            return false;
        }
        return false;
    }

    /// <summary>The GM debug sends' common part (tabcontentspetremakeoption.cpp:1014-1024, 1041-1051): the pet in the inventory
    /// and the local player, content 0x4d shutdown notice 0x2f7, then GM grade 0x32 (DAT_143ab2914).</summary>
    bool CanSendDebug()
    {
        if (c.FindItem(uidPet) == null || Model is not { HasLocalPlayer: true }) return false;
        if (c.IsContentShutdown(0x4d))
        {
            c.NoticeText(c.Id(0x2f7));
            return false;
        }
        return c.GmGrade() >= 0x32;
    }

    /// <summary>SendChangeAttributesMode7 (@0x140b95c40, OnDebug): state 4, ChangeAttributes 7 with the pet, kind 0, value 0.</summary>
    public void SendDebug()
    {
        if (!CanSendDebug()) return;
        SetState(4);
        c.Send(ChangeAttributesRequest.Debug(uidPet));
    }

    /// <summary>FUN_140b95db0 (OnClickCompareEnchant): the typed count without its commas (ParseUIntW: _wtoi), 0 meaning 100000;
    /// state 4, ChangeAttributes 7 with the pet, kind 2 and the count.</summary>
    public void SendCompareEnchant(string text)
    {
        if (!CanSendDebug()) return;
        SetState(4);
        int n = PetSystemDialogController.Wtoi((text ?? "").Replace(",", ""));
        c.Send(ChangeAttributesRequest.Debug(uidPet, 2, n == 0 ? 100000 : n));
    }

    /// <summary>vfunc_10 (@0x140b950b0, tabcontentspetremakeoption.cpp:881): a pet item drops the pick; state 1, the cards again, event 10.</summary>
    public override void OnItemRemoved(Item item) => OnPetItemChanged(item);

    /// <summary>vfunc_10 (@0x140b950b0): a pet item drops the pick; state 1, the cards again, event 10.</summary>
    public void OnPetItemChanged(Item item)
    {
        if (item?.Data?.IsPetItem != true) return;
        SetState(1);
        uidPet = 0;
        pet = null;
        RebuildPetCards();
        Notify(CardsChanged);
    }

    // ---- the lists --------------------------------------------------------------------------------------------------------

    /// <summary>RebuildPetCards: the pet tab's items with a PetDataTable row whose option group 2 can be remade
    /// (CanRemakeOption(2)).</summary>
    void RebuildPetCards()
    {
        cards.Clear();
        if (Model == null) return;
        foreach (var item in c.TabItems(PetTab))
            if (item?.Data != null && Model.Tables.Pets.Find((uint)item.Data.PetId) != null && ItemTooltip.CanRemakeOption(item, 2))
                cards.Add(item.Uid);
    }

    /// <summary>RebuildIngredients: tab 3's lock items (string tag 0x68, function LockItemOptionPet with a lock count above 0) with
    /// their counts; a picked ingredient that is gone is cleared.</summary>
    void RebuildIngredients()
    {
        ingredients.Clear();
        foreach (var item in c.TabItems(IngredientTab))
        {
            if (item?.Data == null || item.Uid == 0 || item.Count == 0) continue;
            if (ItemTags.ByName(item.Data.StringTag) != 0x68 || item.Data.FunctionName != LockFunction) continue;
            if (MaxLockOf(item) <= 0) continue;
            ingredients.Add((item.Uid, (int)item.Count));
        }
        if (uidIngredient != 0 && c.FindItem(uidIngredient) == null)
        {
            uidIngredient = 0;
            ingredientIndex = -1;
        }
    }

    /// <summary>FUN_140b97170: a card picked outside states 0 and 4; a pet that can be remade is the pick, state 2, event 14.</summary>
    public void OnSelectPetCard(int index)
    {
        if (state is 0 or 4) return;
        if (index < 0 || index >= cards.Count) return;
        pet = petNext = null;
        if (c.FindItem(cards[index]) is not { } item || !ItemTooltip.CanRemakeOption(item, 2)) return;
        pet = item;
        petIndex = index;
        uidPet = item.Uid;
        SetState(2);
        Notify(CardPicked);
    }

    /// <summary>FUN_140b972f0: a lock item picked outside state 4; state 3, event 11.</summary>
    public void OnSelectPetIngredient(int index)
    {
        if (state == 4) return;
        if (index < 0 || index >= ingredients.Count) return;
        ingredientIndex = index;
        uidIngredient = ingredients[index].Uid;
        SetState(3);
        Notify(IngredientPicked);
    }

    /// <summary>SetState: the state; the ingredient bag takes clicks in states 2 and 3 (FUN_140b96560).</summary>
    void SetState(int s)
    {
        state = s;
        IngredientEnable();
    }

    void IngredientEnable()
    {
        if (Part("m_remakeOptionIngredient") is { } part && Host.Child("m_itemBag", part) is { } bag)
            Host.Set(bag, "enabled", state is 2 or 3);
    }

    // ---- the parts --------------------------------------------------------------------------------------------------------

    object Part(string name) => root == null ? null : Host.Child(name, root);

    void BindBag(object part, string bag)
    {
        if (Host.Child("m_itemBag", part) is not { } list) return;
        Host.Set(list, "bagId", bag);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");                      // vfunc_24(true)
    }

    /// <summary>PetRemakeOptionPetCard::vfunc_4 (@0x140b91590): the cards' bag on m_remakeOptionCard.m_itemBag.</summary>
    void CardBind()
    {
        if (Part("m_remakeOptionCard") is not { } part) return;
        c.ReleaseBag(CardBag, false);
        if (Host.Child("m_itemBag", part) == null) return;
        c.CreateBag(CardBag, false, cards.Select(u => (u, 1)).ToList());
        BindBag(part, CardBag);
    }

    /// <summary>PetRemakeOptionPetIngredient::vfunc_4 (@0x140b918e0): the lock items' consume bag, updateBag with the picked index,
    /// then the bag's enable.</summary>
    void IngredientBind()
    {
        if (Part("m_remakeOptionIngredient") is not { } part) return;
        if (Host.Child("m_itemBag", part) != null)
        {
            c.ReleaseBag(IngredientBag, true);
            c.CreateBag(IngredientBag, true, ingredients);
            BindBag(part, IngredientBag);
        }
        Host.Invoke(part, "updateBag", ingredientIndex);
        IngredientEnable();
    }

    /// <summary>PetRemakeOptionBoard::vfunc_3 (@0x140b91cd0): the submit's label, m_debug shown in debug mode only, the compare
    /// button and the debug count hidden.</summary>
    void BoardLabels()
    {
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        if (Host.Child("m_submit", board) is { } submit) Host.Set(submit, "label", c.T("s_pet_remake_option_submit"));   // FUN_1422cdfb0
        if (Host.Child("m_debug", board) is { } debug) Host.Set(debug, "visible", c.DebugMode());
        if (Host.Child("m_compareEnchant", board) is { } compare) Host.Set(compare, "visible", false);
        if (Host.Child("m_debugEnchantCount", board) is { } count) Host.Set(count, "visible", false);
    }

    /// <summary>PetRemakeOptionBoard::vfunc_4 (@0x140b920b0): the submit off and ClearData.</summary>
    void BoardClear()
    {
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        if (Host.Child("m_submit", board) is { } submit) Host.Set(submit, "enabled", false);
        Host.Invoke(board, "ClearData");
    }

    void SubmitLabel(object board, string key)
    {
        if (Host.Child("m_submit", board) is { } submit) Host.Set(submit, "label", c.T(key));
    }

    /// <summary>FUN_140b92da0: the picked pet on the target bag; selectPetCard{itemName, itemLevel, bagId, remakeCount, the cost
    /// list and fee, currentOption, currentOptionCount, enableLock, maxOptionLockCount (the lock item's count, at most the options
    /// less one)}; the submit takes clicks when the cost is held (or in debug mode).</summary>
    void SelectPetCard()
    {
        if (Part("m_petRemakeOptionBoard") is not { } board || c.FindItem(uidPet) is not { } item) return;
        uint maxLock = 0;
        if (uidIngredient != 0 && c.FindItem(uidIngredient) is { } ingredient) maxLock = (uint)MaxLockOf(ingredient);
        c.CreateBag(TargetBag, false, new[] { (item.Uid, 1) });
        var obj = new List<(string, object)>
        {
            ("itemName", Tip.Name(item)),
            ("itemLevel", (int)Level(item)),
            ("bagId", TargetBag),
            ("remakeCount", Fmt("s_pet_remake_option_count", RemakeCount(item))),
        };
        bool enough = FillIngredientList(obj, item) || c.DebugMode();
        if (Host.Child("m_submit", board) is { } submit) Host.Set(submit, "enabled", enough);
        string option = Tip.RemakeOptionText(item, 2, true, out int count);
        maxLock = Math.Min(unchecked((uint)(count - 1)), maxLock);
        obj.Add(("currentOption", option));
        obj.Add(("currentOptionCount", (uint)count));
        obj.Add(("enableLock", ItemRemakeOptionDialogController.CanLockOptions(item, Model.Tables.ItemModels, Model.IsFeatureEnabled)));
        obj.Add(("maxOptionLockCount", maxLock));
        Host.Invoke(board, "selectPetCard", Host.Obj(obj.ToArray()));
    }

    /// <summary>FUN_140b93460: with a LockItemOptionPet ingredient and the pet, selectIngredientItem{maxOptionLockCount}.</summary>
    void SelectIngredientItem()
    {
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        if (c.FindItem(uidIngredient) is not { Data: { } d } || d.FunctionName != LockFunction) return;
        if (c.FindItem(uidPet) is not { } item) return;
        Tip.RemakeOptionText(item, 2, false, out int count);
        uint maxLock = Math.Min(unchecked((uint)(count - 1)), (uint)d.FunctionArgInt(0, 0));
        Host.Invoke(board, "selectIngredientItem", Host.Obj(("maxOptionLockCount", maxLock)));
    }

    /// <summary>
    /// FillIngredientList (@0x140b937c0): the pet's CalcPetRemakeCost entries, each made as an item of the needed count on the slot
    /// "PetRemakeOptionBoardTarget.ingredient.{i}" (binding) with its countText; the counts are cut by the sale
    /// (FUN_140616c50: the game rule's or the equipment's ability 0xad rate). A meso entry short of the held count costs 1000 per
    /// missing one (the fee), and is not held when the meso can not pay it. remakeFee is always set; m_saleDesc shows the sale. False
    /// when an entry is not held (or the meso can not pay).
    /// </summary>
    bool FillIngredientList(List<(string, object)> obj, Item item)
    {
        if (item?.Data == null || Model == null) return false;
        if (Model.Tables.Pets.Find((uint)item.Data.PetId) == null) return false;
        var cost = PetFormulas.PetRemakeCost(RemakeCount(item), item.Rarity);
        uint rate = HasPlayer ? (uint)(long)(c.AbilityRate(0xad) * 10000.0f) : 0;
        int sale = ItemRemakeOptionDialogController.Sale(c.SaleRate(item.Data), rate, out uint discount);
        long fee = 0;
        bool enough = true;
        var list = new List<object>();
        for (int i = 0; i < cost.Count; i++)
        {
            var (tag, need) = cost[i];
            int itemId = Model.Tables.Items.TagItemId(tag);
            if (itemId == 0) continue;
            var it = Item.Create(Model.Tables.Items, itemId, ItemTooltip.ItemRank(Model.Tables.Items, itemId));
            if (it?.Data == null) continue;
            it.Count = (uint)need;
            string key = TargetBag + ".ingredient." + i.ToString(CultureInfo.InvariantCulture);
            string binding = BindItemToSlot(it, key);
            int have = HaveOf(it);
            int count = sale != 0 ? ItemRemakeOptionDialogController.DiscountedIngredientCount(need, discount, Model.Tables.IngredientFeeReduceLimit) : need;
            if (tag != MesoTag && have < count) enough = false;
            if (tag == MesoTag && count > have)
            {
                fee = (long)(count - have) * ItemRemakeOptionDialogController.FeePerUnit;
                if (c.Meso() < fee) enough = false;
            }
            list.Add(Host.Obj(("binding", binding), ("countText", IngredientCountText(have, count))));
        }
        obj.Add(("ingredient", list));
        obj.Add(("remakeFee", Fmt("s_itemenchant_fee", AchieveTexts.Group(fee))));
        if (Part("m_petRemakeOptionBoard") is { } board && Host.Child("m_saleDesc", board) is { } desc)
        {
            string text = sale switch
            {
                1 => Fmt("s_pet_remake_sale_desc", discount * 0.01f),
                2 => Fmt("s_pet_remake_sa_sale_desc", discount * 0.01f),
                _ => "",
            };
            Host.Set(desc, "htmlText", text);
        }
        return enough;
    }

    /// <summary>BindItemToSlot (@0x140b94260): the slot made again (flags 0x405, 0x2020) and kept in the board's names.</summary>
    string BindItemToSlot(Item item, string key)
    {
        Model.UnregisterItemSlot(key);
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, SlotFlags, TipFlags);
        names.Add(key);
        return key;
    }

    /// <summary>FUN_140b94340: the held count of the item's string tag (GetItemCountByTag(tag, 0)), 0 without a tag.</summary>
    int HaveOf(Item item)
    {
        if (item?.Data == null) return 0;
        int tag = ItemTags.ByName(item.Data.StringTag);
        return tag != 0 ? c.CountByTag(tag, 0) : 0;
    }

    string IngredientCountText(int have, int need) =>
        have < need ? Fmt("s_common_cur_max_ingredient_lack", have, need) : Fmt("s_common_cur_max_ingredient", have, need);

    string Colored(string name, int rank) => $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";
    /// <summary>CItem::FUN_140528160: the item's name in its rarity's colour.</summary>
    string ColoredName(Item item) => Colored(Tip.Name(item), item.Rarity);

    /// <summary>FUN_140619760: the lock item's name in the level's colour, or its own rank's for 0.</summary>
    string LockItemText(int lockId, int level)
    {
        if (lockId == 0) return "";
        int id = Model.Tables.Items.TagItemId(lockId);
        int rank = level != 0 ? level : ItemTooltip.ItemRank(Model.Tables.Items, id);
        return Colored(Model.Tables.ItemName(id), rank);
    }

    /// <summary>PetRemakeOptionBoard::vfunc_6 (@0x140b92270): setRemakeResult{itemName, remakeCount, remakeStat0 the current
    /// options, remakeStat1 the new ones, selectedStatIndex 0}; the submit reads apply.</summary>
    void ShowRemakeResult(Item cur, Item next)
    {
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        Host.Invoke(board, "setRemakeResult", Host.Obj(
            ("itemName", ColoredName(cur)),
            ("remakeCount", Fmt("s_pet_remake_option_count", RemakeCount(cur))),
            ("remakeStat0", Tip.RemakeOptionText("s_pet_remake_cur_random_option", cur, 2, true, out _)),
            ("remakeStat1", Tip.RemakeOptionText("s_pet_remake_new_random_option", next, 2, true, out _)),
            ("selectedStatIndex", 0)));
        SubmitLabel(board, "s_pet_remake_option_apply");
    }

    /// <summary>PetRemakeOptionBoard::vfunc_7 (@0x140b92740): the pick (0 the current, else the new roll); the new roll sends
    /// ChangeAttributes 2 with its uid, the current one 3 [2]; selectComplete{remakeStatFinal, remakeCount}, the pick stored, the
    /// submit reads retry.</summary>
    void ApplySelection(int select)
    {
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        var picked = select == 0 ? pet : petNext;
        if (picked == null) return;
        if (ReferenceEquals(picked, petNext)) c.Send(ChangeAttributesRequest.Apply(picked.Uid));
        else c.Send(ChangeAttributesRequest.PetKeep());
        Host.Invoke(board, "selectComplete", Host.Obj(
            ("remakeStatFinal", Tip.RemakeOptionText(picked, 2, true, out _)),
            ("remakeCount", Fmt("s_pet_remake_option_count", RemakeCount(picked)))));
        ApplyRemadeItem(picked);
        SubmitLabel(board, "s_pet_remake_option_retry");
    }

    // ---- the remake -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140b95280(bUsePoint): with the pet and the player. Unless confirmed, a pet that binds on use and is not bound asks the
    /// bind box (0x11, "remakeOptionBindPet", answered by <see cref="PetSystemDialogController.AnswerBindPet{T}"/>). No lock
    /// picked: with a lock item s_pet_remake_ask_have_not_lock asks first, else the remake goes. Locks picked: with the lock item
    /// and a lock id, s_pet_remake_ask_lock_item_option (locked count, the item's lock count, the locked rows, its name, the count
    /// again) asks first; coming from the answered bind box (<paramref name="bindOk"/>), FUN_14151f200 first moves the box queue
    /// on (the bind box closes) before that ask is queued.
    /// </summary>
    public void OnPetRemakeOption(bool bindOk)
    {
        if (c.FindItem(uidPet) is not { } item || !HasPlayer) return;
        if (c.IsContentShutdown(0x4d))
        {
            c.NoticeText(c.Id(0x2f7));
            return;
        }
        if (!bindOk && InventoryController.NeedsBindConfirm(item))
        {
            c.ShowBox(InventoryEquip.BindBox(Model, item, BindPetKey, BindPetTag));
            return;
        }
        var locked = LockedIndexes();
        if (locked.Count == 0)
        {
            if (uidIngredient != 0)
            {
                if (c.FindItem(uidIngredient) is not { } ingredient) return;
                AskThenRemake(Fmt("s_pet_remake_ask_have_not_lock", ColoredName(ingredient)));   // FUN_140b964c0
                return;
            }
            SendRemakeRequest();
            return;
        }
        if (c.FindItem(uidIngredient) is not { } lockItem) return;
        if (ItemRemakeOptionDialogController.LockItemId(item, Model.Tables.ItemModels) == 0) return;
        if (bindOk) c.NextBox();                                                                          // FUN_14151f200 (:990-991)
        if (item.Record?.Options == null) return;
        int maxLock = MaxLockOf(lockItem);
        AskThenRemake(Fmt("s_pet_remake_ask_lock_item_option", (uint)locked.Count, (uint)maxLock, LockedOptionText(item, locked),
            ColoredName(lockItem), (uint)maxLock));                                                       // FUN_140b964f0
    }

    /// <summary>ShowYesNoMessageBox: the yes (0) sends the remake.</summary>
    void AskThenRemake(string ask) =>
        c.ShowBox(MessageBoxQueue.CreateWithCallback(ask, 1, (b, _) => { if (b == 0) SendRemakeRequest(); return true; }));

    /// <summary>
    /// SendRemakeRequest (@0x140b95f90): a pet that can not be remade gives s_pet_remake_error_server_impossible. Locks need the
    /// pet's lock id (else the same notice) and a held lock item of it (else the notice box naming it); each locked row becomes a
    /// lock (Unk_RemakeStat::FUN_140619290). ChangeAttributes 0 with the pet, the lock item and the locks; state 4, input off.
    /// </summary>
    public void SendRemakeRequest()
    {
        if (c.FindItem(uidPet) is not { } item) return;
        if (!ItemTooltip.CanRemakeOption(item, 2)) { c.NoticeText(c.T("s_pet_remake_error_server_impossible")); return; }
        var locked = LockedIndexes();
        var locks = new List<RemakeLock>();
        if (locked.Count > 0)
        {
            int lockId = ItemRemakeOptionDialogController.LockItemId(item, Model.Tables.ItemModels);
            if (lockId == 0) { c.NoticeText(c.T("s_pet_remake_error_server_impossible")); return; }
            int level = ItemRemakeOptionDialogController.LockItemLevel(item, Model.IsFeatureEnabled);
            if (c.CountByTag(lockId, level) <= 0)
            {
                string text = Fmt("s_itemremake_notice_disable_lock_item_option_when_click_remake", LockItemText(lockId, level));
                c.ShowBox(MessageBoxQueue.CreateWithCallback(text, 0, (_, _) => true));
                return;
            }
            var tip = Tip;
            foreach (int i in locked)
                if (tip.RemakeOptionLock(item, 2, i, out int index, out int value)) locks.Add(new RemakeLock((byte)index, (short)value));
        }
        c.Send(ChangeAttributesRequest.PetRemake(uidPet, uidIngredient, locks.ToArray()));
        SetState(4);
        c.SetInputEnabled(false);
    }

    /// <summary>FUN_140b96b60: the board's getLockOptionIndex array.</summary>
    List<int> LockedIndexes()
    {
        var list = new List<int>();
        if (Part("m_petRemakeOptionBoard") is { } board && Host.Invoke(board, "getLockOptionIndex") is AsArray a)
            foreach (var v in a.Items) list.Add(Rt.ToInt32(v));
        return list;
    }

    /// <summary>GetLockedOptionText: the pet's rows (GetOptionText of Unk_RemakeStat(2, pet, false)) split at the line breaks, each
    /// locked row and a line break; a row past the end is skipped.</summary>
    string LockedOptionText(Item item, List<int> locked)
    {
        var rows = Tip.RemakeOptionText(item, 2, false, out _).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        foreach (int i in locked)
            if (i >= 0 && i < rows.Length) sb.Append(rows[i]).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// OnGetEnableLockOption (@0x140b973b0): with the pet picked, feature 0x9b and the pet held. A lock count of 0 gives
    /// s_pet_remake_notice_disable_lock_item_option (its words replaced); the locks at the count give the lock item's limit box
    /// when the count is the item's own, else s_pet_remake_notice_lock_item_option_max_count.
    /// </summary>
    public void OnGetEnableLockOption(uint locked, uint max)
    {
        if (uidPet == 0 || Model?.IsFeatureEnabled(LockFeature) != true || c.FindItem(uidPet) == null) return;
        if (max == 0)
        {
            Box(c.ReplaceWords(c.T("s_pet_remake_notice_disable_lock_item_option")));
            return;
        }
        if (max > locked) return;
        if (c.FindItem(uidIngredient) is not { Data: { } d } ingredient || d.FunctionName != LockFunction) return;
        uint limit = (uint)d.FunctionArgInt(0, 0);
        if (limit == max) Box(Fmt("s_pet_remake_notice_lock_item_option_limit", ColoredName(ingredient), limit));
        else Box(c.T("s_pet_remake_notice_lock_item_option_max_count"));
    }

    /// <summary>ShowMessageBox(text, 0, 0, "").</summary>
    void Box(string text) => c.ShowBox(MessageBoxQueue.Create(0, text, null, ""));

    /// <summary>OnClickApply (@0x140b97520): state 5; no pick (-1) gives s_pet_remake_error_server_fail_apply_option, else the
    /// board applies it.</summary>
    public void OnClickApply(int select)
    {
        SetState(5);
        if (select == -1) { c.NoticeText(c.T("s_pet_remake_error_server_fail_apply_option")); return; }
        ApplySelection(select);
    }

    /// <summary>OnClickRetry: the card bag's selection back on the pet, state 2, event 14.</summary>
    public void OnClickRetry()
    {
        if (Part("m_remakeOptionCard") is { } card && Host.Child("m_itemBag", card) is { } bag) Host.Set(bag, "selectedIndex", petIndex);
        SetState(2);
        Notify(CardPicked);
    }

    /// <summary>
    /// ApplyRemadeItem (@0x140b96960, tabcontentspetremakeoption.cpp:1199): with the player and the pet held, the item is stored
    /// over it (FUN_1412a1650); the summoned pet takes it again (PC::SetPetItem); it is the pick; then the equipment's refresh
    /// (FUN_1411e7660) and MyInfo 0x2711's MarkDirty (:1217-1220).
    /// </summary>
    void ApplyRemadeItem(Item item)
    {
        if (!HasPlayer || item == null || c.FindItem(item.Uid) == null) return;
        c.Store(item);
        if (c.SummonUid() == item.Uid) c.PetEvolved(item.Uid);
        pet = item;
        c.RemadeApplied();
    }

    // ---- the answers ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_9 (@0x140b94fc0): without the root nothing; else input on and the kind's handler (6 the roll left from before, 1 the
    /// new roll, 2 applied, 5 the error). <paramref name="readBody"/> reads the item body that follows into a copy of the given
    /// record.
    /// </summary>
    public void OnPacket(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (root == null) return;
        c.SetInputEnabled(true);
        if (p.IsGms2)
        {
            switch (p.Kind)
            {
                case 1: OnRemakePreview(p, readBody); break;
                case 2: OnRemakeApplied(p, readBody); break;
                case 4: OnRemakeError(p); break;
            }
            return;
        }
        switch (p.Kind)
        {
            case 6: OnRemakeResult(p, readBody); break;
            case 1: OnRemakePreview(p, readBody); break;
            case 2: OnRemakeApplied(p, readBody); break;
            case 5: OnRemakeError(p); break;
        }
    }

    static Item Remade(Item item, Func<EquipItem, EquipItem> readBody)
    {
        var n = item.Clone();
        if (readBody != null && item.Record != null) n.Record = readBody(item.Record);
        return n;
    }

    /// <summary>
    /// OnRemakeResult (@0x140b97c90), kind 6: 0 nothing left (state 1); 2, or the item gone, the item's notice box (state 1); an
    /// item that can not be remade its notice (state 1). Else state 4 with the item picked, the new roll read, the result shown,
    /// the submit on and SetBasicInfo{itemName, itemLevel, bagId, remakeCount}.
    /// </summary>
    void OnRemakeResult(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (p.Result == 0) { SetState(1); return; }
        if (p.Result == 2) { ShowPrevOptionItemNotExist(p.ItemId); SetState(1); return; }
        var item = c.FindItem(p.Uid);
        if (item == null) { ShowPrevOptionItemNotExist(p.ItemId); SetState(1); return; }
        if (!ItemTooltip.CanRemakeOption(item, 2))
        {
            c.NoticeText(c.T("s_itemremake_error_server_impossible"));
            SetState(1);
            return;
        }
        SetState(4);
        pet = item;
        uidPet = p.Uid;
        int at = cards.IndexOf(uidPet);
        if (at >= 0) petIndex = at;
        petNext = Remade(pet, readBody);
        ShowNext(uidPet);
        if (Part("m_petRemakeOptionBoard") is not { } board) return;
        if (Host.Child("m_submit", board) is { } submit) Host.Set(submit, "enabled", true);
        c.CreateBag(TargetBag, false, new[] { (uidPet, 1) });
        Host.Invoke(board, "SetBasicInfo", Host.Obj(
            ("itemName", Tip.Name(pet)),
            ("itemLevel", (int)Level(pet)),
            ("bagId", TargetBag),
            ("remakeCount", Fmt("s_pet_remake_option_count", RemakeCount(pet)))));
    }

    /// <summary>OnRemakePreview (@0x140b98430), kind 1: the new roll read over a copy of the pet, then shown.</summary>
    void OnRemakePreview(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (pet == null) return;
        petNext = Remade(pet, readBody);
        ShowNext(p.ApplyUid);
    }

    /// <summary>OnRemakeApplied (@0x140b98520), kind 2: the applied item read over the new roll; its uid's item is stored.</summary>
    void OnRemakeApplied(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (petNext == null) return;
        petNext = Remade(petNext, readBody);
        if (p.ApplyUid == petNext.Uid) ApplyRemadeItem(petNext);
    }

    /// <summary>OnRemakeError, kind 5: a remake out (state 4) with flag 0 goes back to the pick (2); the code's notice with the
    /// flag and the code.</summary>
    void OnRemakeError(ChangeAttributesPacket p)
    {
        if (state == 4 && p.Flag == 0) SetState(2);
        string key = p.Code switch
        {
            1 => "s_itemremake_error_server_not_in_inven",
            2 => "s_itemremake_error_server_impossible",
            3 or 4 => "s_itemremake_error_server_null_status",
            5 => "s_itemremake_error_server_lack_price",
            6 or 7 => "s_itemremake_error_server_fail_apply_option",
            9 => "s_itemremake_error_server_fail_lack_lock_consume_item",
            10 => "s_content_shutdown_notice",
            _ => "s_itemremake_error_server_default",
        };
        c.NoticeText(Fmt(key, (int)p.Flag, p.Code));
    }

    /// <summary>FUN_140b988d0 (:1592): the pet's remake count and transfer data follow the new roll (SetRemakeCount,
    /// CopyTransferFrom); an item that is gone gives its notice, else the result is shown, the lock items listed again and
    /// event 11.</summary>
    void ShowNext(long uid)
    {
        if (pet?.Record != null && petNext?.Record != null && !ReferenceEquals(pet.Record, petNext.Record))
        {
            pet.Record.RemakeCount = petNext.Record.RemakeCount;
            pet.Record.Transfer = petNext.Record.Transfer.Copy();
        }
        if (c.FindItem(uid) == null) { c.NoticeText(c.T("s_itemremake_error_server_not_in_inven")); return; }
        ShowRemakeResult(pet, petNext);
        RebuildIngredients();
        Notify(IngredientPicked);
    }

    /// <summary>FUN_140b98ad0 (:1609): a type 0 box naming the item, and the same text as a chat line of kind 0x14.</summary>
    void ShowPrevOptionItemNotExist(int itemId)
    {
        string text = Fmt("s_itemremake_error_prev_option_item_not_exist", Model.Tables.ItemName(itemId));
        Box(text);
        c.ChatLine(text, TalkKind.SystemNotice);
    }

    public override IEnumerable<string> BagSlotBindings(string bag) => null;
}
