using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// TabContentsPetCompose (tabcontentspetcompose.cpp), the pet window's "petCompose" frame (label 0xcce, feature 0x8d): the pet
/// card fusion. The page keeps the pet cards of the pet tab (FUN_140cb5600: a pet with a PetDataTable row of a type other than
/// 0), the "PetEXP" items of the misc tab (string tag 0xd8), the pool and the selection (at most 12). Its three parts are kept
/// in order: PetComposePetCard (the card bag "PetComposePetCard" on m_petCard.m_itemBag), PetComposePetIngredient (the pool's
/// consume bag "PetComposePetIngredient" on m_petIngredient.m_itemBag) and PetComposePetEnchant (the selection's consume bag
/// "PetComposePetEnchantBag", the target "PetComposePetEnchantTarget", the exp bar, the cost and the submit). OnPetEnchant sends
/// RequestPet 0xc (<see cref="PetComposeRequest"/>); the answer is the item updates and ResponsePet 0xc (the fusion count),
/// the pet window's event 0xc. Content 0x37 shutdown shows notice 0x2f7 on send (tabcontentspetcompose.cpp:757).
/// The cost is CGameRule::ApplyPetComposeSale of the "PetComposeSale" game event's rate (<see cref="GameRuleSales"/>).
/// </summary>
public sealed class PetComposePage : PetSystemTab
{
    public const string Frame = "petCompose";
    public const int Label = 0xcce;
    public const string CardBag = "PetComposePetCard";
    public const string IngredientBag = "PetComposePetIngredient";
    public const string EnchantBag = "PetComposePetEnchantBag";
    public const string TargetBag = "PetComposePetEnchantTarget";
    public const string BindPetTag = "composeBindPet";         // s_143af3cd8 (uimessagebox.cpp:51)
    public const string BindPetKey = "s_msg_transfer_bind_pet_compose";
    public const string ClickSound = "pet_Button_Click";
    public const int MaxSelected = 12;
    public const int PetTab = 9, MiscTab = 3;
    public const int PetExpTag = 0xd8;
    public const int MesoFormat = 0x986;

    /// <summary>Pet window events past the pet manager's: 10 a card picked, 11 the selection changed.</summary>
    public const int CardPicked = 10, SelectionChanged = 11, FusionCount = 0xc;

    long uidPet;                                              // m_uidPet
    readonly List<long> cards = new();                        // m_petCards
    readonly List<long> candidates = new();                   // m_candidates
    readonly List<(long Uid, int Count)> pool = new();        // m_pool
    readonly List<(long Uid, int Count)> selected = new();    // m_selected
    long gainBase, gainBonus;                                 // m_nGainBase, m_nGainBonus

    public PetComposePage(PetSystemDialogController owner) : base(owner) { }

    public override string Name => Frame;
    /// <summary>TabContentsPetCompose::vfunc_8 (tabcontentspetcompose.cpp:711).</summary>
    public override int TabSubIndex => 1;
    public override int LabelId => Label;

    public long UidPet => uidPet;
    public IReadOnlyList<long> Cards => cards;
    public IReadOnlyList<long> Candidates => candidates;
    public IReadOnlyList<(long Uid, int Count)> Pool => pool;
    public IReadOnlyList<(long Uid, int Count)> Selected => selected;
    public (long Base, long Bonus) Gains => (gainBase, gainBonus);

    UiModel Model => c.Model;
    GameTables Tables => Model?.Tables;
    bool HasPlayer => Model?.HasLocalPlayer == true;
    uint MaxLevel => Tables?.PetMaxLevel ?? 50;
    uint BonusLimit => (uint)(Tables?.DailyPetEnchantMaxCount ?? 0);
    Item PetItem => c.FindItem(uidPet);
    static ushort Level(Item i) => (ushort)(i.Record?.PetLevel ?? 1);
    static long Exp(Item i) => i.Record?.PetExp ?? 0;

    // ---- the tab (vfunc_1..vfunc_6) ---------------------------------------------------------------------------------------

    /// <summary>vfunc_3 (@0x140cb43f0): the lists, the pool, the selection cleared, then each part's vfunc_4 and vfunc_3.</summary>
    public override void Show(object ui)
    {
        root = ui;
        BuildLists();
        RebuildPool();
        selected.Clear();
        if (root == null) return;
        CardBind();
        IngredientBind();
        EnchantBind();
        EnchantBar();
    }

    /// <summary>vfunc_2 (@0x140cb4290): without the root nothing; 1, 2 and 0xc build the lists again; then each part's vfunc_5.</summary>
    public override void Notify(int ev)
    {
        if (root == null) return;
        if (ev is 1 or 2 or FusionCount)
        {
            BuildLists();
            RebuildPool();
            selected.Clear();
        }
        if (ev is 1 or 2 or FusionCount) CardBind();          // PetComposePetCard::vfunc_5
        if (ev is 1 or 2 or CardPicked or SelectionChanged or FusionCount) IngredientBind();   // PetComposePetIngredient::vfunc_5
        if (ev is 1 or 2 or CardPicked or SelectionChanged or FusionCount)                       // PetComposePetEnchant::vfunc_5
        {
            EnchantBind();
            EnchantBar();
            if (ev == SelectionChanged) EnchantCost();
            else if (ev == FusionCount) EnchantSuccess();
            else EnchantTarget();
        }
    }

    /// <summary>vfunc_4 (@0x140cb4150): the gains and the pet cleared, the lists emptied, each part's bags dropped. The client keeps
    /// m_ui until vfunc_1; ours drops the root here so an answer after the tab change writes nothing into the old tab's clip.</summary>
    public override void Leave()
    {
        gainBase = gainBonus = 0;
        uidPet = 0;
        cards.Clear();
        candidates.Clear();
        pool.Clear();
        selected.Clear();
        DropBags();
        root = null;
    }

    /// <summary>vfunc_1 (@0x140cb4050): each part's bags dropped (vfunc_1 -> vfunc_2), m_ui = 0, the gains 0.</summary>
    public override void Destroy()
    {
        DropBags();
        root = null;
        gainBase = gainBonus = 0;
    }

    void DropBags()
    {
        c.ReleaseBag(CardBag, false);
        c.ReleaseBag(IngredientBag, true);
        c.ReleaseBag(EnchantBag, true);
        c.ReleaseBag(TargetBag, false);
    }

    /// <summary>vfunc_6 (@0x140cb4590): OnSelectPetCard / OnSelectPetIngredient / OnSelectPetEnchant (an index when there is an
    /// argument) and OnPetEnchant.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnSelectPetCard", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnPetCardClicked(Rt.ToInt32(args[0]));
            return true;
        }
        if (name.Equals("OnSelectPetIngredient", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnIngredientClicked(Rt.ToInt32(args[0]));
            return true;
        }
        if (name.Equals("OnSelectPetEnchant", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnEnchantClicked(Rt.ToInt32(args[0]));
            return true;
        }
        if (name.Equals("OnPetEnchant", StringComparison.OrdinalIgnoreCase))
        {
            SendComposeRequest(false);
            return true;
        }
        return false;
    }

    // ---- the lists --------------------------------------------------------------------------------------------------------

    /// <summary>FUN_140cb5600: the four lists emptied; the pet tab's items with a PetDataTable row of a type other than 0 are the
    /// cards, the misc tab's items tagged 0xd8 the candidates.</summary>
    void BuildLists()
    {
        cards.Clear();
        candidates.Clear();
        pool.Clear();
        selected.Clear();
        if (Tables == null) return;
        foreach (var item in c.TabItems(PetTab))
            if (item?.Data != null && Tables.Pets.Find((uint)item.Data.PetId) is { Type: not 0 }) cards.Add(item.Uid);
        foreach (var item in c.TabItems(MiscTab))
            if (item?.Data != null && ItemTags.ByName(item.Data.StringTag) == PetExpTag) candidates.Add(item.Uid);
    }

    /// <summary>RebuildPool (@0x140cb5970): pool and selection emptied; with the pet each card but the summoned one and the pet
    /// (count 1), then each candidate likewise with its available count.</summary>
    void RebuildPool()
    {
        pool.Clear();
        selected.Clear();
        if (PetItem == null) return;
        long summon = c.SummonUid();
        foreach (long id in cards)
            if (id != summon && id != uidPet) pool.Add((id, 1));
        foreach (long id in candidates)
        {
            if (id == summon || id == uidPet || c.FindItem(id) == null) continue;
            pool.Add((id, AvailableCount(id)));
        }
    }

    /// <summary>OnPetCardClicked (@0x140cb5c00): a valid index is the pet; the pool again, the selection cleared, event 10.</summary>
    public void OnPetCardClicked(int index)
    {
        if (index < 0 || index >= cards.Count) return;
        uidPet = cards[index];
        RebuildPool();
        selected.Clear();
        Notify(CardPicked);
    }

    /// <summary>FUN_140cb5c90: a pool entry to the selection. An item holding pet items, a lock (state 0 with an unlock time ahead
    /// of the server, or state 1) and a pet at the projected max level each give a notice; at 12 selected nothing.</summary>
    public void OnIngredientClicked(int index)
    {
        if (index < 0 || index >= pool.Count) return;
        if (PetItem == null) return;
        var (level, _) = Projected();
        long id = pool[index].Uid;
        if (c.FindItem(id) is not { } item) return;
        if (item.Record?.PetHasItems == true) c.Notice("s_err_cannot_compose_petitem_hasitem");
        else if (item.LockState == 0 && item.UnlockTime > c.ServerTime()) c.Notice("s_itemlock_invalid_petcompose");
        else if (item.LockState == 1) c.Notice("s_itemlock_invalid_petcompose");
        else if (level < MaxLevel)
        {
            if (selected.Count >= MaxSelected) return;
            if (MovePoolToSelected(id)) Notify(SelectionChanged);
        }
        else c.Notice("s_pet_not_enchant");
    }

    /// <summary>FUN_140cb5fd0: with the pet a selected entry goes back to the pool, event 11.</summary>
    public void OnEnchantClicked(int index)
    {
        if (index < 0 || index >= selected.Count) return;
        if (PetItem == null) return;
        MoveSelectedToPool(index);
        Notify(SelectionChanged);
    }

    /// <summary>MoveSelectedToPool (@0x140cb6180): with the item the entry leaves the selection and its pool count goes up (or a
    /// new entry of 1 is added).</summary>
    bool MoveSelectedToPool(int index)
    {
        long id = index >= 0 && index < selected.Count ? selected[index].Uid : 0;
        if (c.FindItem(id) == null) return false;
        selected.RemoveAt(index);
        int at = pool.FindIndex(e => e.Uid == id);
        if (at > -1) pool[at] = (id, pool[at].Count + 1);
        else pool.Add((id, 1));
        return true;
    }

    /// <summary>MovePoolToSelected (@0x140cb62e0): one of the pool entry with an available count goes to the selection (the entry
    /// leaves the pool at 0).</summary>
    bool MovePoolToSelected(long id)
    {
        int at = pool.FindIndex(e => e.Uid == id);
        if (at < 0) return false;
        if (AvailableCount(id) < 1) return false;
        int n = pool[at].Count - 1;
        if (n == 0) pool.RemoveAt(at);
        else pool[at] = (id, n);
        if (c.FindItem(id) == null) return false;
        selected.Add((id, 1));
        return true;
    }

    /// <summary>GetAvailableCount (@0x140cb6450): the item's count less the selected counts of it, 0 at least.</summary>
    public int AvailableCount(long id)
    {
        if (c.FindItem(id) is not { } item) return 0;
        uint have = item.Count;
        if (have == 0) return 0;
        int used = 0;
        foreach (var e in selected)
            if (e.Uid == id) used += e.Count;
        return have > (uint)used ? (int)(have - (uint)used) : 0;
    }

    // ---- the send ---------------------------------------------------------------------------------------------------------

    /// <summary>SendComposeRequest (@0x140cb48a0): the pet, a selection and the player; without the bind ok a pet that binds on
    /// use asks first (box 0x11 "composeBindPet", answered by <see cref="MessageBoxController.ComposeBindPet"/>); else the
    /// selected counts summed per uid in ascending uid order go out and the gains are kept for the success text.</summary>
    public void SendComposeRequest(bool bindOk)
    {
        if (PetItem is not { } pet) return;
        if (selected.Count == 0) return;
        if (!HasPlayer) return;
        if (c.IsContentShutdown(0x37))
        {
            c.NoticeText(c.Id(0x2f7));
            return;
        }
        if (!bindOk && InventoryController.NeedsBindConfirm(pet))
        {
            c.ShowBox(InventoryEquip.BindBox(Model, pet, BindPetKey, BindPetTag));
            return;
        }
        var counts = new SortedDictionary<ulong, int>();          // CRBMap<unsigned __int64, int>
        foreach (var (id, n) in selected)
            counts[(ulong)id] = (counts.TryGetValue((ulong)id, out int s) ? s : 0) + n;
        var items = new List<(long, int)>(counts.Count);
        foreach (var (id, n) in counts) items.Add(((long)id, n));
        c.Send(new PetComposeRequest(uidPet, items));
        (gainBase, gainBonus) = ComputeGains();
    }

    /// <summary>FUN_140cb4ed0: the exp of the selection. A pet item gives CalcPetEnchantExp with the running compose count (one more
    /// per pet), a 0xd8 item its first function argument; each times its count.</summary>
    public (long Base, long Bonus) ComputeGains()
    {
        if (!HasPlayer || PetItem is not { } pet) return (0, 0);
        long b = 0, bonus = 0;
        int counter = c.FusionCount();
        uint limit = BonusLimit;
        foreach (var (id, n) in selected)
        {
            if (c.FindItem(id) is not { Data: { } data } item) continue;
            long eb = 0, ex = 0;
            if (data.IsPetItem)
            {
                (eb, ex) = PetFormulas.EnchantExp(pet.Rarity, item.Rarity, Level(item), Exp(item), (uint)counter, limit, (ushort)data.LevelLimit);
                counter++;
            }
            else if (ItemTags.ByName(data.StringTag) == PetExpTag && data.FunctionArgs.Count > 0)
                eb = (uint)data.FunctionArgInt(0, 0);
            b += eb * (uint)n;
            bonus += ex * (uint)n;
        }
        return (b, bonus);
    }

    /// <summary>FUN_140cb5300: the pet's level and exp after the selection's gains; under the max level the exp levels up while
    /// it reaches the need, capped at the max (exp 0). A need of 0 stops the loop (the table has none under the max).</summary>
    public (ushort Level, long Exp) Projected()
    {
        if (PetItem is not { } pet) return (0, 0);
        ushort level = Level(pet);
        long exp = Exp(pet);
        if (!HasPlayer || level >= MaxLevel) return (level, exp);
        var (b, bonus) = ComputeGains();
        long gain = b + bonus;
        exp = gain < 0 && exp <= Math.Abs(gain) ? 0 : exp + gain;
        ushort ll = (ushort)pet.Data.LevelLimit;
        long need = Tables.PetExp.Need(level, pet.Rarity, ll);
        ushort up = 0;
        while (need > 0 && need <= exp)
        {
            exp -= need;
            up++;
            need = Tables.PetExp.Need((ushort)(level + up), pet.Rarity, ll);
        }
        if (up > 0)
        {
            level += up;
            if (level >= MaxLevel)
            {
                level = (ushort)MaxLevel;
                exp = 0;
            }
        }
        return (level, exp);
    }

    // ---- the parts --------------------------------------------------------------------------------------------------------

    object Part(string name) => root == null ? null : Host.Child(name, root);

    void BindBag(object part, string bag)
    {
        if (Host.Child("m_itemBag", part) is not { } list) return;
        Host.Set(list, "bagId", bag);
        Host.Invoke(list, "invalidate");                         // vfunc_24(true)
        Host.Invoke(list, "validateNow");
    }

    /// <summary>PetComposePetCard::vfunc_4 (@0x140cb1e60): the cards' bag on m_petCard.m_itemBag.</summary>
    void CardBind()
    {
        if (Part("m_petCard") is not { } part || Host.Child("m_itemBag", part) == null) return;
        c.ReleaseBag(CardBag, false);
        c.CreateBag(CardBag, false, cards.Select(u => (u, 1)).ToList());
        BindBag(part, CardBag);
    }

    /// <summary>PetComposePetIngredient::vfunc_4 (@0x140cb2150): the pool's consume bag on m_petIngredient.m_itemBag.</summary>
    void IngredientBind()
    {
        if (Part("m_petIngredient") is not { } part || Host.Child("m_itemBag", part) == null) return;
        c.ReleaseBag(IngredientBag, true);
        c.CreateBag(IngredientBag, true, pool.ToList());
        BindBag(part, IngredientBag);
    }

    /// <summary>PetComposePetEnchant::vfunc_4 (@0x140cb2b20): the selection's consume bag, the submit off,
    /// selectPetIngredient{sale "", meso 0}.</summary>
    void EnchantBind()
    {
        if (Part("m_petEnchant") is not { } part) return;
        if (Host.Child("m_itemBag", part) != null)
        {
            c.ReleaseBag(EnchantBag, true);
            c.CreateBag(EnchantBag, true, selected.ToList());
            BindBag(part, EnchantBag);
        }
        if (Host.Child("m_submit", part) is { } submit) Host.Set(submit, "enabled", false);
        Host.Invoke(part, "selectPetIngredient", Host.Obj(("sale", ""), ("meso", Meso(0))));
    }

    /// <summary>PetComposePetEnchant::vfunc_3 (@0x140cb2470): with the pet the submit is on under the max level with a selection;
    /// the exp bar shows the projected level and exp ("%s (%s)" of s_word_petlevel and s_common_cur_max_ingredient) or setMax.</summary>
    void EnchantBar()
    {
        if (Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        if (Host.Child("m_submit", part) is { } submit) Host.Set(submit, "enabled", Level(pet) < MaxLevel && selected.Count > 0);
        if (Host.Child("m_expBar", part) is not { } bar) return;
        var (level, exp) = Projected();
        if (level < MaxLevel)
        {
            long need = Tables.PetExp.Need(level, pet.Rarity, (ushort)pet.Data.LevelLimit);
            Host.Invoke(bar, "setText", BarText(level, exp, need));
            Host.Invoke(bar, "setPercentTween", exp, need);
        }
        else Host.Invoke(bar, "setMax");
    }

    public string BarText(ushort level, long exp, long need) =>
        $"{ClientFormat.Format(c.T("s_word_petlevel"), level)} ({ClientFormat.Format(c.T("s_common_cur_max_ingredient"), PetSystemDialogController.Num(exp), PetSystemDialogController.Num(need))})";

    string Meso(long n) => ClientFormat.Format(c.Id(MesoFormat), PetSystemDialogController.Num(n));

    /// <summary>max(0, DailyPetEnchantMaxCount - the compose count).</summary>
    public int BonusLeft() => Math.Max(0, (int)BonusLimit - c.FusionCount());

    /// <summary>FUN_140cb2fb0: with the player and the pet the target's card bag and selectPetCard{itemName, itemLevel, sale "",
    /// bonus, meso 0, petExp, bagId}; the click sound.</summary>
    void EnchantTarget()
    {
        if (!HasPlayer || Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        c.CreateBag(TargetBag, false, new List<(long, int)> { (uidPet, 1) });
        Host.Invoke(part, "selectPetCard", Host.Obj(
            ("itemName", new ItemTooltip(Model, 0).Name(pet)),
            ("itemLevel", Level(pet)),
            ("sale", ""),
            ("bonus", ClientFormat.Format(c.T("s_pet_compose_exp_bonus"), BonusLeft())),
            ("meso", Meso(0)),
            ("petExp", Exp(pet)),
            ("bagId", TargetBag)));
        c.SystemSound(ClickSound);
    }

    /// <summary>The selection's cost: Σ ApplyPetComposeSale(the pet item's CalcPetEnchantCost or CalcPetEnchantBookCost) × count.</summary>
    public long TotalCost()
    {
        if (PetItem is not { } pet) return 0;
        long total = 0;
        foreach (var (id, n) in selected)
        {
            if (c.FindItem(id) is not { Data: { } data } item) continue;
            long cost = data.IsPetItem
                ? PetFormulas.EnchantCost(pet.Rarity, item.Rarity, Level(item), Exp(item))
                : PetFormulas.EnchantBookCost(pet.Rarity);
            total += c.ComposeSale(cost) * (uint)n;
        }
        return total;
    }

    /// <summary>FUN_140cb34b0: selectPetIngredient{sale (the rate as s_pet_compose_cost_sale when above 0), meso}; the click sound.</summary>
    void EnchantCost()
    {
        if (Part("m_petEnchant") is not { } part || PetItem == null) return;
        var obj = new List<(string, object)>();
        uint sale = (uint)((float)(c.ComposeSaleRate() / 100) + 0.5f);
        if (sale > 0) obj.Add(("sale", ClientFormat.Format(c.T("s_pet_compose_cost_sale"), sale)));
        obj.Add(("meso", Meso(TotalCost())));
        Host.Invoke(part, "selectPetIngredient", Host.Obj(obj.ToArray()));
        c.SystemSound(ClickSound);
    }

    /// <summary>OnComposeSuccess (@0x140cb3a30): selectPetEnchant{bonus, successMsg s_pet_compose_compose_success(base, bonus)}.</summary>
    void EnchantSuccess()
    {
        if (!HasPlayer || Part("m_petEnchant") is not { } part || PetItem == null) return;
        Host.Invoke(part, "selectPetEnchant", Host.Obj(
            ("bonus", ClientFormat.Format(c.T("s_pet_compose_exp_bonus"), BonusLeft())),
            ("successMsg", ClientFormat.Format(c.T("s_pet_compose_compose_success"), gainBase, gainBonus))));
    }
}
