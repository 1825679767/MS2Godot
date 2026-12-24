using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// TabContentsPetEvolution (tabcontentspetevolution.cpp), the pet window's "petEvolution" frame (label 0xccf, feature 0xeb): a
/// pet at the max level (Client::Constants PetMaxLevel, m_petClass) takes pets of the same pet id and rarity as evolution points
/// and evolves once it has the points CExpTable::GetPetEvolution(level limit, rarity) asks for. Its three parts are kept in
/// order: PetEvolutionPetCard (the card bag "PetEvolutionPetCard"), PetEvolutionPetIngredient (the pool's consume bag
/// "PetEvolutionPetIngredient") and PetEvolutionPetEnchant (the selection's consume bag "PetEvolutionPetEnchantBag", the target
/// "PetEvolutionPetEnchantTarget", the preview slot "PetEvolutionPetEnchantResult", the point bar, the cost and the submit).
/// OnPetEnchant sends RequestPet 0x11 (<see cref="PetEvolveRequest"/>) with the points, else RequestPet 0x12
/// (<see cref="PetEvolutionPointRequest"/>); the answers are the item updates ResponsePet 0x11 (the pet window's event 7) and
/// 0x12 (event 8). Content 0x67 shutdown shows notice 0x2f7 on send (tabcontentspetevolution.cpp:901).
/// </summary>
public sealed class PetEvolutionPage : PetSystemTab
{
    public const string Frame = "petEvolution";
    public const int Label = 0xccf;
    public const int Feature = 0xeb;
    public const string CardBag = "PetEvolutionPetCard";
    public const string IngredientBag = "PetEvolutionPetIngredient";
    public const string EnchantBag = "PetEvolutionPetEnchantBag";
    public const string TargetBag = "PetEvolutionPetEnchantTarget";
    public const string ResultSlot = "PetEvolutionPetEnchantResult";
    public const string BindPetTag = "evolutionBindPet";       // s_143af3ce0 (uimessagebox.cpp:1023)
    public const string BindPetKey = "s_msg_transfer_bind_pet_evolution";
    public const string ClickSound = "pet_Button_Click";
    public const string SuccessSound = "pet_Evolution_Success02";
    public const string PointUpSound = "pet_Evolution_Success";
    public const int MaxSelected = 12;
    public const int PetTab = 9;
    public const int MesoFormat = 0x986;
    /// <summary>CreateItemInfoSlot's flags for the preview (FUN_140ac9e20).</summary>
    public const int ResultFlags = 0x10800;

    /// <summary>Pet window events: 7 the evolution (ResponsePet 0x11), 8 the points (ResponsePet 0x12), 10 a card picked, 11 the
    /// selection changed.</summary>
    public const int Evolved = 7, PointUp = 8, CardPicked = 10, SelectionChanged = 11;

    long uidPet;                                              // m_uidPet
    int state;                                                // m_nState
    readonly List<long> cards = new();                        // m_petCards
    readonly List<(long Uid, int Count)> pool = new();        // m_pool
    readonly List<(long Uid, int Count)> selected = new();    // m_selected

    public PetEvolutionPage(PetSystemDialogController owner) : base(owner) { }

    public override string Name => Frame;
    /// <summary>TabContentsPetEvolution::vfunc_8 (tabcontentspetevolution.cpp:862).</summary>
    public override int TabSubIndex => 4;
    public override int LabelId => Label;

    public long UidPet => uidPet;
    public int State => state;
    public IReadOnlyList<long> Cards => cards;
    public IReadOnlyList<(long Uid, int Count)> Pool => pool;
    public IReadOnlyList<(long Uid, int Count)> Selected => selected;

    UiModel Model => c.Model;
    GameTables Tables => Model?.Tables;
    bool HasPlayer => Model?.HasLocalPlayer == true;
    uint MaxLevel => Tables?.PetMaxLevel ?? 50;
    Item PetItem => c.FindItem(uidPet);
    static ushort Level(Item i) => i.PetLevel;
    static uint Point(Item i) => (uint)(i.Record?.PetEvolutionPoint ?? 0);
    uint Need(Item pet) => Tables?.PetEvolution(pet.Data?.LevelLimit ?? 1, pet.Rarity) ?? 0;

    // ---- the tab (vfunc_1..vfunc_6) ---------------------------------------------------------------------------------------

    /// <summary>vfunc_3 (@0x140acaa50): the cards, the pool, the selection cleared, then each part's vfunc_4 and vfunc_3.</summary>
    public override void Show(object ui)
    {
        root = ui;
        RebuildPetCards();
        RebuildPool();
        selected.Clear();
        if (root == null) return;
        CardBind();
        IngredientBind();
        EnchantBind();
        EnchantBar();
    }

    /// <summary>vfunc_2 (@0x140aca8f0): without the root nothing; 1, 2, 7 and 8 build the lists again; then each part's vfunc_5.</summary>
    public override void Notify(int ev)
    {
        if (root == null) return;
        if (ev is 1 or 2 or Evolved or PointUp)
        {
            RebuildPetCards();
            RebuildPool();
            selected.Clear();
        }
        if (ev is 1 or 2 or Evolved or PointUp) CardBind();    // PetEvolutionPetCard::vfunc_5
        if (ev is 1 or 2 or Evolved or PointUp or CardPicked or SelectionChanged) IngredientBind();   // PetEvolutionPetIngredient::vfunc_5 (@0x140ac7d00)
        if (ev is 1 or 2 or Evolved or PointUp or CardPicked or SelectionChanged)                       // PetEvolutionPetEnchant::vfunc_5 (@0x140ac88d0)
        {
            EnchantBind();
            EnchantBar();
            if (ev == SelectionChanged) EnchantCost();
            else if (ev == PointUp) OnEvolutionPointUp();
            else if (ev == Evolved) OnEvolutionSuccess();
            else EnchantTarget();
        }
    }

    /// <summary>vfunc_4 (@0x140aca7e0): the pet cleared, the lists emptied, each part's bags dropped. The client keeps m_ui until
    /// vfunc_1; ours drops the root here so an answer after the tab change writes nothing into the old tab's clip.</summary>
    public override void Leave()
    {
        uidPet = 0;
        cards.Clear();
        pool.Clear();
        selected.Clear();
        DropBags();
        root = null;
    }

    /// <summary>vfunc_1 (@0x140aca700): each part's bags dropped (vfunc_1 -> vfunc_2), m_ui = 0.</summary>
    public override void Destroy()
    {
        DropBags();
        root = null;
    }

    /// <summary>The parts' vfunc_2: the card bag, the pool's bag, then the enchant's bag, target and preview slot (@0x140ac7e30).</summary>
    void DropBags()
    {
        c.ReleaseBag(CardBag, false);
        c.ReleaseBag(IngredientBag, true);
        c.ReleaseBag(EnchantBag, true);
        c.ReleaseBag(TargetBag, false);
        Model?.UnregisterItemSlot(ResultSlot);                  // DestroyItemInfoSlot
    }

    /// <summary>vfunc_6 (@0x140acabf0): OnSelectPetCard / OnSelectPetIngredient / OnSelectPetEnchant / OnPetEnchantDebug (an
    /// argument when there is one) and OnPetEnchant.</summary>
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
            OnPetEnchant(false);
            return true;
        }
        if (name.Equals("OnPetEnchantDebug", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) OnPetEnchantDebug((uint)Rt.ToInt32(args[0]));
            return true;
        }
        return false;
    }

    // ---- the lists --------------------------------------------------------------------------------------------------------

    /// <summary>RebuildPetCards (@0x140acb850): the three lists emptied; the pet tab's items with a PetDataTable row of a type other
    /// than 0 at the max level are the cards.</summary>
    void RebuildPetCards()
    {
        cards.Clear();
        pool.Clear();
        selected.Clear();
        if (Tables == null) return;
        foreach (var item in c.TabItems(PetTab))
            if (item?.Data != null && Tables.Pets.Find((uint)item.Data.PetId) is { Type: not 0 } && Level(item) == MaxLevel)
                cards.Add(item.Uid);
    }

    /// <summary>RebuildPool (@0x140acba80): pool and selection emptied; with the pet and a need the pet tab's items but the summoned
    /// one and the pet with the pet's pet id and rarity (count 1).</summary>
    void RebuildPool()
    {
        pool.Clear();
        selected.Clear();
        if (PetItem is not { } pet || Need(pet) == 0) return;
        long summon = c.SummonUid();
        foreach (var item in c.TabItems(PetTab))
        {
            if (item?.Data == null || item.Uid == summon || item.Uid == uidPet) continue;
            if (item.Data.PetId != pet.Data.PetId || item.Rarity != pet.Rarity) continue;
            pool.Add((item.Uid, 1));
        }
    }

    /// <summary>OnPetCardClicked (@0x140acbd70): a valid index is the pet; the pool again, the selection cleared, event 10.</summary>
    public void OnPetCardClicked(int index)
    {
        if (index < 0 || index >= cards.Count) return;
        uidPet = cards[index];
        RebuildPool();
        selected.Clear();
        Notify(CardPicked);
    }

    /// <summary>FUN_140acbe00: a pool entry to the selection. An item holding pet items, a lock (state 0 with an unlock time ahead
    /// of the server, or state 1), the points already reached and a pet under the max level each give a notice; at 12 selected
    /// nothing.</summary>
    public void OnIngredientClicked(int index)
    {
        if (index < 0 || index >= pool.Count) return;
        if (PetItem is not { } pet) return;
        long id = pool[index].Uid;
        if (c.FindItem(id) is not { } item) return;
        uint total = Point(pet) + (uint)SelectedPointTotal();
        if (item.Record?.PetHasItems == true) c.Notice("s_err_cannot_evolution_petitem_hasitem");
        else if (item.LockState == 0 && item.UnlockTime > c.ServerTime()) c.Notice("s_itemlock_invalid_petevolution");
        else if (item.LockState == 1) c.Notice("s_itemlock_invalid_petevolution");
        else if (total >= Need(pet)) c.Notice("s_err_cannot_evolution_consume");
        else if (Level(pet) == MaxLevel)
        {
            if (selected.Count >= MaxSelected) return;
            if (MovePoolToSelected(id)) Notify(SelectionChanged);
        }
        else c.Notice("s_pet_not_evolution");
    }

    /// <summary>FUN_140acc1d0: with the pet a selected entry goes back to the pool, event 11.</summary>
    public void OnEnchantClicked(int index)
    {
        if (index < 0 || index >= selected.Count) return;
        if (PetItem == null) return;
        MoveSelectedToPool(index);
        Notify(SelectionChanged);
    }

    /// <summary>MoveSelectedToPool: with the item the entry leaves the selection and its pool count goes up (or a new entry of 1).</summary>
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

    /// <summary>MovePoolToSelected: one of the pool entry with an available count goes to the selection (the entry leaves the pool
    /// at 0).</summary>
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

    /// <summary>GetAvailableCount: the item's count less the selected counts of it, 0 at least.</summary>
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

    /// <summary>GetSelectedPointTotal (@0x140acb6f0): each selected item found gives its evolution points, 1 when it has none.</summary>
    public int SelectedPointTotal()
    {
        int total = 0;
        foreach (var (id, _) in selected)
        {
            if (c.FindItem(id) is not { } item) continue;
            uint p = Point(item);
            total += p > 0 ? (int)p : 1;
        }
        return total;
    }

    // ---- the send ---------------------------------------------------------------------------------------------------------

    /// <summary>OnPetEnchant (@0x140acaf50): the pet and the player; the state 0. With the points reached RequestPet 0x11 goes out;
    /// else with a selection, without the bind ok a pet that binds on use asks first (box 0x11 "evolutionBindPet", answered by
    /// <see cref="MessageBoxController.EvolutionBindPet"/>), then RequestPet 0x12 with the selected uids and the state is the
    /// selection's points (the success text).</summary>
    public void OnPetEnchant(bool bindOk)
    {
        if (PetItem is not { } pet) return;
        if (!HasPlayer) return;
        if (c.IsContentShutdown(0x67))
        {
            c.NoticeText(c.Id(0x2f7));
            return;
        }
        state = 0;
        if (Point(pet) >= Need(pet))
        {
            c.Send(new PetEvolveRequest(uidPet));
            return;
        }
        if (selected.Count == 0) return;
        if (!bindOk && InventoryController.NeedsBindConfirm(pet))
        {
            c.ShowBox(InventoryEquip.BindBox(Model, pet, BindPetKey, BindPetTag));
            return;
        }
        var uids = new List<long>(selected.Count);
        foreach (var (id, _) in selected) uids.Add(id);
        c.Send(new PetEvolutionPointRequest(uidPet, uids));
        state = SelectedPointTotal();
    }

    /// <summary>FUN_140acb560: with the pet short of its points the state is the given points and the chat command
    /// "/petevolutionpoint {uid} {n}" goes out (the debug buttons, shown only in the client's debug mode).</summary>
    public void OnPetEnchantDebug(uint points)
    {
        if (PetItem is not { } pet) return;
        if (Point(pet) >= Need(pet)) return;
        state = (int)points;
        c.ChatCommand(ClientFormat.Format("/petevolutionpoint {0} {1}", uidPet, points));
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

    /// <summary>PetEvolutionPetCard::vfunc_4: the cards' bag on m_petCard.m_itemBag.</summary>
    void CardBind()
    {
        if (Part("m_petCard") is not { } part || Host.Child("m_itemBag", part) == null) return;
        c.ReleaseBag(CardBag, false);
        c.CreateBag(CardBag, false, cards.Select(u => (u, 1)).ToList());
        BindBag(part, CardBag);
    }

    /// <summary>PetEvolutionPetIngredient::vfunc_4 (@0x140ac7b00): the pool's consume bag on m_petIngredient.m_itemBag.</summary>
    void IngredientBind()
    {
        if (Part("m_petIngredient") is not { } part || Host.Child("m_itemBag", part) == null) return;
        c.ReleaseBag(IngredientBag, true);
        c.CreateBag(IngredientBag, true, pool.ToList());
        BindBag(part, IngredientBag);
    }

    /// <summary>PetEvolutionPetEnchant::vfunc_4 (@0x140ac8530): the selection's consume bag, the submit off,
    /// selectPetIngredient{meso 0}.</summary>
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
        Host.Invoke(part, "selectPetIngredient", Host.Obj(("meso", Meso(0))));
    }

    /// <summary>PetEvolutionPetEnchant::vfunc_3 (@0x140ac7e80): with the pet the submit is on at the max level with a selection or
    /// with the points reached; the debug buttons follow the debug mode; the point bar shows the points with the selection's
    /// against the need (s_pet_evolution_point past the need, else "{0}/{1}").</summary>
    void EnchantBar()
    {
        if (Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        uint point = Point(pet), need = Need(pet);
        bool debug = c.DebugMode();
        if (Host.Child("m_submit", part) is { } submit)
            Host.Set(submit, "enabled", (Level(pet) == MaxLevel && selected.Count > 0) || (need > 0 && point >= need));
        if (Host.Child("m_debug", part) is { } d1) Host.SetVisible(d1, debug);
        if (Host.Child("m_debug30", part) is { } d2) Host.SetVisible(d2, debug);
        if (Host.Child("m_pointBar", part) is not { } bar) return;
        point += (uint)SelectedPointTotal();
        Host.Invoke(bar, "setText", BarText(point, need));
        Host.Invoke(bar, "setPercentTween", (int)Math.Min(point, need), (int)need);
    }

    public string BarText(uint point, uint need) => point > need
        ? ClientFormat.Format(c.T("s_pet_evolution_point"), point, need)
        : ClientFormat.Format("{0}/{1}", point, need);

    string Meso(long n) => ClientFormat.Format(c.Id(MesoFormat), PetSystemDialogController.Num(n));

    /// <summary>CItem::FUN_140528160 (item.cpp:2313): the item's name in its rarity's colour (the three name fields, :570, :641,
    /// :718).</summary>
    string ItemName(Item item) =>
        $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{new ItemTooltip(Model, 0).Name(item)}</FONT>";

    /// <summary>FUN_140ac8a00: with the player and the pet the target's card bag; no need: notice{frame "notice", s_pet_evolution_max,
    /// bagId}; else selectPetCard{frame "select", itemName, itemLevel, meso 0, petEvolutionPoint, bagId, resultMsg, requirePoint,
    /// with the points reached isEvolution and s_pet_evolution_enable_evolution, the preview}; the click sound. (The client's
    /// FUN_140b77500 on the selection's bag first is the card release, which leaves a consume bag.)</summary>
    void EnchantTarget()
    {
        if (!HasPlayer || Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        uint need = Need(pet);
        c.CreateBag(TargetBag, false, new List<(long, int)> { (uidPet, 1) });
        if (need == 0)
        {
            Host.Invoke(part, "notice", Host.Obj(
                ("frame", "notice"),
                ("evolutionMsg", c.T("s_pet_evolution_max")),
                ("bagId", TargetBag)));
        }
        else
        {
            var obj = new List<(string, object)>
            {
                ("frame", "select"),
                ("itemName", ItemName(pet)),
                ("itemLevel", Level(pet)),
                ("meso", Meso(0)),
                ("petEvolutionPoint", Point(pet)),
                ("bagId", TargetBag),
                ("resultMsg", c.T("s_pet_evolution_notice")),
                ("requirePoint", need),
            };
            if (need <= Point(pet))
            {
                obj.Add(("isEvolution", true));
                obj.Add(("evolutionMsg", c.T("s_pet_evolution_enable_evolution")));
            }
            if (Preview(part, pet) is { } preview) obj.Add(("itemName2", ItemName(preview)));
            Host.Invoke(part, "selectPetCard", Host.Obj(obj.ToArray()));
        }
        c.SystemSound(ClickSound);
    }

    /// <summary>FUN_140ac9e20: the pet with its record; the next rarity's item (CalcPetEvolutionResultLevel 0: none) with its made options, the pet's
    /// name, transfer, the result level and the option group 2 copied; on m_evolutionSlot.m_slot the result slot is made again
    /// (CreateItemInfoSlot flags 0x10800) and set; its name goes to itemName2.</summary>
    public Item Preview(object part, Item pet)
    {
        if (pet.Record is not { } src || pet.Data == null) return null;
        int next = pet.Rarity + 1;
        ushort grade = PetFormulas.EvolutionResultLevel(next, (ushort)pet.Data.LevelLimit);
        if (grade == 0) return null;
        var preview = Item.Create(pet.Data, next);
        var r = new EquipItem { Id = pet.Data.Id, Rarity = preview.Rarity, Amount = 1 };
        r.PetName = src.PetName;                              // FUN_140528b00
        r.Transfer = src.Transfer.Copy();                     // CopyTransferFrom
        r.PetLevel = grade;                                   // SetPetLevel
        r.Options = ItemOptionReader.SameShape(src.Options);
        // FUN_14052b130 makes the constant options of the next rarity (on GMS2 the static ones too); the random ones are the pet's own
        if (Tables?.ItemOptions.MadeOptions(preview) is { } made)
        {
            ItemOptionReader.CopyGroup(made, r.Options, ItemOptionReader.Constant);
            ItemOptionReader.CopyGroup(made, r.Options, ItemOptionReader.Static);
        }
        ItemOptionReader.CopyGroup(src.Options, r.Options, ItemOptionReader.Random);   // CopyGroup2From
        preview.Record = r;
        preview.MadeFromId = true;
        if (Host.Child("m_evolutionSlot", part) is not { } evo || Host.Child("m_slot", evo) is not { } slot) return null;
        if (Model == null) return null;
        Model.UnregisterItemSlot(ResultSlot);
        Model.ItemSlots[ResultSlot] = new ItemInfoSlot(ResultSlot, preview, 0, 0, ResultFlags);
        Host.Invoke(slot, "setData", ResultSlot);
        return preview;
    }

    /// <summary>FUN_140ac9140: selectPetIngredient{meso Σ CalcPetEvolutionCost(rarity) of the selected pet items}; the click sound.</summary>
    void EnchantCost()
    {
        if (Part("m_petEnchant") is not { } part || PetItem == null) return;
        Host.Invoke(part, "selectPetIngredient", Host.Obj(("meso", Meso(TotalCost()))));
        c.SystemSound(ClickSound);
    }

    public long TotalCost()
    {
        long total = 0;
        foreach (var (id, _) in selected)
            if (c.FindItem(id) is { Data: { IsPetItem: true } } item) total += PetFormulas.EvolutionCostOf(item.Rarity);
        return total;
    }

    /// <summary>OnEvolutionSuccess (@0x140ac9520): resultEvolution{itemName, resultMsg s_pet_evolution_success(state), evolutionMsg
    /// s_pet_evolution_max when no more need, bagId}; the success sound; the inventory slot refreshed and the player's pet item set
    /// again when it is this pet.</summary>
    void OnEvolutionSuccess()
    {
        if (!HasPlayer || Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        var obj = new List<(string, object)>
        {
            ("itemName", ItemName(pet)),
            ("resultMsg", ClientFormat.Format(c.T("s_pet_evolution_success"), (uint)state)),
        };
        if (Need(pet) == 0) obj.Add(("evolutionMsg", c.T("s_pet_evolution_max")));
        obj.Add(("bagId", TargetBag));
        Host.Invoke(part, "resultEvolution", Host.Obj(obj.ToArray()));
        c.SystemSound(SuccessSound);
        c.PetEvolved(uidPet);
    }

    /// <summary>OnEvolutionPointUp (@0x140ac9a60): resultEvolutionPoint{evolutionMsg s_pet_evolution_enable_evolution with the points
    /// reached, else resultMsg s_pet_evolution_pointup_success(state)}; the point sound.</summary>
    void OnEvolutionPointUp()
    {
        if (!HasPlayer || Part("m_petEnchant") is not { } part || PetItem is not { } pet) return;
        Host.Invoke(part, "resultEvolutionPoint", Need(pet) <= Point(pet)
            ? Host.Obj(("evolutionMsg", c.T("s_pet_evolution_enable_evolution")))
            : Host.Obj(("resultMsg", ClientFormat.Format(c.T("s_pet_evolution_pointup_success"), (uint)state))));
        c.SystemSound(PointUpSound);
    }
}
