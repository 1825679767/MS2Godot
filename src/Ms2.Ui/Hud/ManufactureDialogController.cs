using System.Globalization;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIManufactureDialog (ms2/client/ms2/uimanufacturedialog.cpp; UI id 0x4ec0, GetTypeName "ManufactureDialog"): the maid's
/// crafting window. The talk action OpenManufactureDialog (uitalkcinematic.cpp:1171) opens it for a maid npc with the npc's
/// object id and its maid uid, which is also the key of the maid's manufacture record (SetNpcAndManufactureId @0x1412e3480).
/// It lists the maid's recipe group, shows the selected recipe's product, lead time, maid exp and ingredients, sends the craft
/// and the receive / cancel requests (CManufactureManager::SendRequest4-10, manufacturemanager.cpp) and shows the maid's lines
/// (GetMaidText) and the reward page in the talk window. MaidCraftItem modes 4, 6-9, 10 and 11 reach it through
/// <see cref="OnCraftResult"/>, <see cref="OnReceiveResult"/>, <see cref="OnCancelResult"/> and <see cref="ShowReward"/>.
/// </summary>
public sealed class ManufactureDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4ec0;
    public const string CancelTag = "OnCancel";
    /// <summary>The feature FUN_14036d710 tests before the merat price (uimanufacturedialog.cpp:424): currency 10 instead of 3.</summary>
    public const int MeratPriceFeature = 0x102;
    /// <summary>The ability types the craft reads (GetAbilityRate): 0x3e raises the maid exp, 0x3f lowers the ingredients.</summary>
    public const int MaidExpAbility = 0x3e, IngredientAbility = 0x3f;

    public override string Movie => "uimanufacturedialog";
    protected override bool TweenEnabled => true;   // UIManufactureDialog ctor: SetTweenEnabled(1) (uimanufacturedialog.cpp:236)
    protected override string EntityMethod => "setTitle";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uimanufacturedialog.cpp:265 and :273): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public ManufactureDialogController() { Unloaded += keys.Give; }

    public override string TypeName => "ManufactureDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimanufacturedialog.cpp:235)
    public override int LoadLayer => CommonDepth.Scene;     // m_2c = 0xc (uimanufacturedialog.cpp:234), visible during NpcTalk

    /// <summary>m_nNpcId: the maid npc's object id.</summary>
    public int NpcObjectId { get; private set; }
    /// <summary>m_nManufactureId: the manufacture record's key, the maid's uid.</summary>
    public long ManufactureId { get; private set; }
    /// <summary>m_nSelected: the selected list row.</summary>
    public int Selected { get; private set; }
    /// <summary>m_nState: 0 idle, 1 crafting, 2 ready to receive.</summary>
    public int State { get; private set; }

    /// <summary>m_mapRecipes: list row → recipe id.</summary>
    readonly Dictionary<int, int> recipes = new();
    readonly List<string> rowKeys = new();
    readonly List<string> ingredientKeys = new();
    string productKey, progressKey;
    long lastTick;

    public Func<bool> HasPlayer = () => true;
    public Func<int, MaidNpc?> FindNpc = _ => null;
    public Func<MaidBook> Book = () => null;
    public Func<long> ServerTime = () => 0;
    public Func<long> TickMs = () => Environment.TickCount64;
    public Func<int, string> Common = MessageBoxData.Common;
    public Func<string, string> ReplaceValueWords = s => s;
    /// <summary>CInputKeyHandler::IsDebugMode.</summary>
    public Func<bool> DebugMode = () => false;
    public Func<int, bool> Feature;
    public Action<IOutPacket> Send = _ => { };
    public Action<int, int, IMessageBoxListener, string> ShowCommon = (id, type, l, tag) => MessageBoxQueue.ShowCommon(id, type, l, tag);
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>FUN_141275260(id, 1, 1): the system notice of a common string.</summary>
    public Action<int> Notice = _ => { };
    /// <summary>FindTalkCinematic(0x4e40).</summary>
    public Func<TalkCinematicController> Talk = () => null;
    /// <summary>The talk window's GetLowerCutGlobalY and GetIllustGlobalX, null without one.</summary>
    public Func<(int LowerCutY, int IllustX)?> TalkWindow = () => null;
    /// <summary>PlaySystemSound (GetMaidText's maid_Request, maid_Receive, maid_Receive_Jackpot, maid_Firework, maid_Cancel).</summary>
    public Action<string> PlaySystemSound = _ => { };
    /// <summary>The player's equipment GetAbilityRate(type).</summary>
    public Func<int, float> AbilityRate = _ => 0f;
    /// <summary>g_143ab2a90.FUN_140a5f180(item, rarity): the bag's count of an item (rarity 0 any).</summary>
    public Func<int, int, long> CountById = (_, _) => 0;
    /// <summary>g_143ab2a90.GetItemCountByTag(tag, rarity).</summary>
    public Func<int, int, long> CountByTag = (_, _) => 0;
    /// <summary>The client platform's vfunc_40 (the merat balance holds the cost) and vfunc_41 (the red merat with feature 0x102).</summary>
    public Func<long, bool> HasMerat = _ => false;
    public Func<long, bool> HasRedMerat = _ => false;
    /// <summary>CubeMapInformationService::FUN_1410d2fb0(home, workbench type, &amp;code): whether the home has the workbench
    /// cube and its code (the count; <see cref="CubeCellMap.WorkbenchCount"/>). Unset: no cube map, so none.</summary>
    public Func<int, (bool Ok, int Code)> Workbench = _ => (false, 0);

    bool FeatureOn(int id) => Feature != null ? Feature(id) : Model?.IsFeatureEnabled(id) == true;
    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>SetNpcAndManufactureId (@0x1412e3480): only keeps the two ids.</summary>
    public void SetNpcAndManufactureId(int npcObjectId, long manufactureId)
    {
        NpcObjectId = npcObjectId;
        ManufactureId = manufactureId;
    }

    bool Maid(out MaidNpc npc, out MaidRecord maid)
    {
        npc = default; maid = null;
        if (FindNpc(NpcObjectId) is not { } n) return false;
        if (n.MaidUid == 0 || Book()?.Find(n.MaidUid) is not { } m) return false;
        npc = n; maid = m;
        return true;
    }

    ManufactureRecord Craft() => Book() is { } b && b.TryGetCraft(ManufactureId, out var c) ? c : null;

    /// <summary>OnLoadComplete (@0x1412e2fc0): UIDialog's, then SetTitle, FillRecipeList(1) and UpdateProgress.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        SetTitle();
        FillRecipeList(true);
        UpdateProgress();
    }

    /// <summary>SetTitle (@0x1412e34c0): "setTitle" with 0x7af (the desc's specialty), 0x7b0 (the mood text 0x79f / 0x7a0 /
    /// 0x7a1 of the mood grade and the affinity level) and 0x7b1 (mood, exp, the level's exp, at least 1), 0x7b2 (mood) at the
    /// max level.</summary>
    void SetTitle()
    {
        if (Host?.Entity is not { } e || !Maid(out _, out var maid)) return;
        if (Model?.Tables?.MaidDesc(maid.MaidId) is not { } desc) return;
        string mood = Common(maid.MoodGrade switch { 0 => 0x79f, 1 => 0x7a0, _ => 0x7a1 }) ?? "";
        string exp = Model.Tables.MaidAffinityAtMax(maid.Level)
            ? F(0x7b2, maid.Mood)
            : F(0x7b1, maid.Mood, maid.Exp, Math.Max(1, Model.Tables.MaidExp(maid.Level)));
        Host.Invoke(e, "setTitle", F(0x7af, desc.Specialty), F(0x7b0, mood, maid.Level), exp);
    }

    /// <summary>
    /// FillRecipeList (@0x1412e3590): m_scrollList is emptied and gets, for each entry i of the maid's recipe group with a
    /// recipe, {id i+1, itemName, recipeID, require (0x7ab above MaidAffinityMax, else 0x7aa), available (the level is at most
    /// the maid's)}; the row's recipe is kept and the product gets the slot "ManufactureDialog.{i+1}" (index i, 0x415 when
    /// available, else 0x2415), which the row renderer binds. The last available row is selected when asked.
    /// </summary>
    void FillRecipeList(bool select)
    {
        if (Host?.Entity is null || Model?.Tables is not { } t || !Maid(out _, out var maid)) return;
        if (t.MaidRecipeGroup(maid.MaidId) is not { } group) return;
        if (Host.Child("m_scrollList") is not AsObject list) return;
        if (Host.Get(list, "dataProvider") is AsObject dp0) Host.Invoke(dp0, "cleanUp");
        int first = 0;
        for (int i = 0; i < group.Count; i++)
        {
            var r = group[i];
            if (t.MaidRecipe(r.RecipeId) is not { } recipe) continue;
            bool available = r.RequireLevel <= maid.Level;
            recipes[i] = r.RecipeId;
            if (available) first = i;
            var row = Host.Obj(("id", i + 1), ("itemName", t.ItemName(recipe.ProductItemId) ?? ""), ("recipeID", r.RecipeId),
                ("require", F(r.RequireLevel > t.MaidAffinityMax ? 0x7ab : 0x7aa, r.RequireLevel)), ("available", available ? 1 : 0));
            if (Host.Get(list, "dataProvider") is AsObject dp) Host.Invoke(dp, "push", row);
            if (Item.Create(t.Items, recipe.ProductItemId, recipe.ProductRank) is not { } item) continue;
            item.SetCountClamped(recipe.ProductCount);
            string key = $"{TypeName}.{i + 1}";
            Model.ItemSlots[key] = new ItemInfoSlot(key, item, i, available ? 0x415 : 0x2415, 0x800);
            // the client also invokes "bind"(key, i + 1, icon), which the movie does not have; the renderer binds by the key
            if (!rowKeys.Contains(key)) rowKeys.Add(key);
        }
        // ASScrollingList vfunc_24(true): invalidate and validate now
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        if (select)
        {
            Host.Set(list, "selectedIndex", first);
            Selected = first;
            SelectItem();
        }
    }

    /// <summary>
    /// UpdateProgress (@0x1412e4240): with the maid's manufacture record and its recipe, the product gets the slot
    /// "ManufactureDialog_prgress" ("bindProgress" with its name), "setItemMeratLabel" gets the merat price of the time left and
    /// the state is 1 while the ready time is ahead, else 2; without either the state is 0. Then "setProgress" (state, debug)
    /// and "updateProgressGauge" (0x7b8, 1000).
    /// </summary>
    void UpdateProgress()
    {
        if (Host?.Entity is not { } e) return;
        var t = Model?.Tables;
        State = 0;
        if (Craft() is { } craft && t?.MaidRecipe(craft.RecipeId) is { } recipe)
        {
            if (Item.Create(t.Items, recipe.ProductItemId, recipe.ProductRank) is { } item)
            {
                item.SetCountClamped(recipe.ProductCount);
                progressKey = $"{TypeName}_prgress";
                Model.UnregisterItemSlot(progressKey);
                Model.ItemSlots[progressKey] = new ItemInfoSlot(progressKey, item, 0, 0x415, 0x800);
                Host.Invoke(e, "bindProgress", progressKey, t.ItemName(recipe.ProductItemId) ?? "");
            }
            long left = craft.ReadyTime - ServerTime();
            Host.Invoke(e, "setItemMeratLabel", F(0x7ba, MeratText(MeratCost(left, Model?.Tables?.ServerLocale))));
            State = left > 0 ? 1 : 2;
        }
        Host.Invoke(e, "setProgress", State, DebugMode());
        Host.Invoke(e, "updateProgressGauge", Common(0x7b8) ?? "", 1000);
    }

    /// <summary>FUN_1418fec90(feature 0x102 ? 10 : 3, cost, 0) (uicommon.cpp:912): s_common_payment with the grouped cost and the
    /// currency's icon.</summary>
    string MeratText(long cost)
    {
        int currency = FeatureOn(MeratPriceFeature) ? 10 : 3;
        var (icon, vspace) = ShopController.CurrencyIcon(currency, 0, FeatureOn(Ms2.Ui.Feature.RedMerat));
        if (icon.Length == 0) return "";
        return ClientFormat.Format(Model?.Tables?.Common("s_common_payment") ?? "", cost.ToString("N0", CultureInfo.InvariantCulture), icon, vspace);
    }

    /// <summary>
    /// SelectItem (@0x1412e48a0): the selected row's recipe and its required level (GetRequireLevel); "selectItem" with the row,
    /// the product name, 0x7aa (level), 0x7ac (the mood grade's lead time, the maid exp raised by ability 0x3e), available (the
    /// level is the maid's or lower and nothing is crafting) and debug. The product gets "ManufactureDialog_product"; each
    /// ingredient k with item data gets "ManufactureDialog_Ingredient.{k+1}" (index k, the count lowered by ability 0x3f) and
    /// "ingredients" (k+1, the key, 0x7ad when the bag holds enough else 0x7ae, with the held count, a line break for wide
    /// numbers, and the need). A workbench recipe adds "workbench" (the row after the ingredients, the cube count text, its
    /// name 0x7bb-0x7c0).
    /// </summary>
    void SelectItem()
    {
        if (Host?.Entity is not { } e || !HasPlayer() || Model?.Tables is not { } t) return;
        if (!Maid(out _, out var maid)) return;
        if (!recipes.TryGetValue(Selected, out int recipeId)) return;
        if (t.MaidRecipe(recipeId) is not { } recipe) return;
        int grade = -1;
        if (t.MaidRecipeGroup(maid.MaidId) is { } group)
            foreach (var r in group) if (r.RecipeId == recipeId) { grade = r.RequireLevel; break; }
        if (grade < 0) return;
        bool available = grade <= maid.Level && State == 0;
        uint exp = RateUp(AbilityRate(MaidExpAbility), (uint)recipe.MaidExp);
        int lead = maid.MoodGrade switch { 0 => recipe.LeadTimeNormal, 1 => recipe.LeadTimeGood, _ => recipe.LeadTimeVeryGood };
        string cost = F(0x7ac, TimeText(lead, true, false), exp);
        Host.Invoke(e, "selectItem", Selected, t.ItemName(recipe.ProductItemId) ?? "", F(0x7aa, grade), cost, available, DebugMode());
        if (Item.Create(t.Items, recipe.ProductItemId, recipe.ProductRank) is { } product)
        {
            product.SetCountClamped(recipe.ProductCount);
            productKey = $"{TypeName}_product";
            Model.ItemSlots[productKey] = new ItemInfoSlot(productKey, product, 0, 0x415, 0x800);
            Host.Invoke(e, "bindProduct", productKey);
        }
        foreach (var k in ingredientKeys) Model.UnregisterItemSlot(k);
        ingredientKeys.Clear();
        float lower = AbilityRate(IngredientAbility);
        for (int k = 0; k < recipe.Ingredients.Count; k++)
        {
            var ing = recipe.Ingredients[k];
            if (t.Items.Get(ing.ItemId) is not { } data) continue;
            // an equipment ingredient takes the ingredient's own rarity, which MaidRecipe.xml does not carry (0)
            int rarity = data.IsEquip ? 0 : ItemTooltip.ItemRank(t.Items, ing.ItemId);
            uint need = RateDown(lower, (uint)ing.Count);
            if (Item.Create(data, rarity) is not { } item) continue;
            item.SetCountClamped((int)need);
            string key = $"{TypeName}_Ingredient.{k + 1}";
            Model.ItemSlots[key] = new ItemInfoSlot(key, item, k, 0x415, 0x800);
            ingredientKeys.Add(key);
            long have = ing.Tag == 0 ? CountById(ing.ItemId, 0) : CountByTag(ing.Tag, 0);
            string brk = have >= 10000 || (have >= 1000 && need >= 100) ? "\n" : "";
            Host.Invoke(e, "ingredients", k + 1, key, F(have >= need ? 0x7ad : 0x7ae, have, brk, need));
        }
        if (recipe.WorkbenchType > 0)
        {
            var (ok, code) = Workbench(recipe.WorkbenchType);
            string name = recipe.WorkbenchType switch
            {
                0x1c => Common(ok ? 0x7bb : 0x7bc),
                0x1d => Common(ok ? 0x7bd : 0x7be),
                0x1e => Common(ok ? 0x7bf : 0x7c0),
                _ => "",
            } ?? "";
            Host.Invoke(e, "workbench", recipe.Ingredients.Count + 1, F(ok ? 0x7ad : 0x7ae, code, "", 1), name);
        }
    }

    /// <summary>vfunc_72 (@0x1412e2fe0): while crafting, once a second: before the ready time the merat label and the gauge
    /// (the time left, the done permille of the record's total); after it state 2, "setProgress" and the full gauge.</summary>
    public void Tick()
    {
        if (IsClosed || Host?.Entity is not { } e || State != 1) return;
        long now = TickMs();
        if (lastTick + 1000 > now) return;
        lastTick = now;
        if (Craft() is not { } craft) return;
        long left = craft.ReadyTime - ServerTime();
        if (left > 0)
        {
            Host.Invoke(e, "setItemMeratLabel", F(0x7ba, MeratText(MeratCost(left, Model?.Tables?.ServerLocale))));
            int total = craft.Value3C;
            int permille = total > 0 ? (int)(1000 - left * 1000 / total) : 0;
            Host.Invoke(e, "updateProgressGauge", TimeText(left, false, true), permille);
        }
        else
        {
            State = 2;
            Host.Invoke(e, "setProgress", State, DebugMode());
            Host.Invoke(e, "updateProgressGauge", Common(0x7b8) ?? "", 1000);
        }
    }

    /// <summary>
    /// vfunc_28 (@0x1412e3040): OnClose closes; OnSelectedList keeps the row, selects it and says the select line; OnCraft
    /// and OnCraftAdmin send the row's recipe; onRecieve receives; onRecieveOrCancel receives when ready, or while crafting
    /// asks box 0x7b7 (type 1) tagged "OnCancel" (and is not handled); onRecieveByMerat and onRecieveJackpot receive.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onselectedlist":
                if (args.Length > 0) { Selected = (int)Rt.ToNumber(args[0]); OnSelected(); }
                return true;
            case "oncraft":
                if (args.Length > 0) CraftRow((int)Rt.ToNumber(args[0]), MaidCraftRequest.Craft);
                return true;
            case "oncraftadmin":
                if (args.Length > 0) CraftRow((int)Rt.ToNumber(args[0]), MaidCraftRequest.CraftAdmin);
                return true;
            case "onrecieve": Receive(); return true;
            case "onrecieveorcancel":
                if (State == 2) Receive();
                else if (State == 1) ShowCommon(0x7b7, 1, this, CancelTag);
                return false;
            case "onrecievebymerat": ReceiveByMerat(); return true;
            case "onrecievejackpot": ReceiveJackpot(); return true;
        }
        return false;
    }

    /// <summary>FUN_1412e5c90: SelectItem and the maid's select line (GetMaidText 0).</summary>
    void OnSelected()
    {
        if (Host?.Entity is null || !Maid(out var npc, out var maid)) return;
        SelectItem();
        Say(MaidText(0, npc, maid));
    }

    /// <summary>FUN_1412e5dd0 / FUN_1412e5f70: SendRequest4 / SendRequest5 with the row's recipe; any result but 1 is said.</summary>
    void CraftRow(int row, byte mode)
    {
        if (!Maid(out var npc, out var maid)) return;
        if (!recipes.TryGetValue(row, out int recipeId)) return;
        int result = mode == MaidCraftRequest.Craft ? SendCraft(recipeId) : SendNow(new MaidCraftRequest(mode, recipeId, ManufactureId), 1);
        if (result >= 0 && result != 1) Say(MaidText(result, npc, maid));
    }

    /// <summary>
    /// CManufactureManager::SendRequest4 (@0x140d509b0): without the player nothing is sent (-1 here, the client's result is
    /// unset). Each ingredient with item data needs its count lowered by ability 0x3f in the bag (by id, or by tag; an equipment
    /// ingredient's own rarity, else the item's rank), and a workbench recipe needs the home's cube; a miss is 8. Else the craft
    /// (4, recipe, id) is sent: 1.
    /// </summary>
    int SendCraft(int recipeId)
    {
        if (!HasPlayer()) return -1;
        var t = Model?.Tables;
        if (t?.MaidRecipe(recipeId) is { } recipe)
        {
            float lower = AbilityRate(IngredientAbility);
            foreach (var ing in recipe.Ingredients)
            {
                if (t.Items.Get(ing.ItemId) is not { } data) continue;
                int rarity = data.IsEquip ? 0 : ItemTooltip.ItemRank(t.Items, ing.ItemId);
                long owned = ing.Tag == 0 ? CountById(ing.ItemId, rarity) : CountByTag(ing.Tag, rarity);
                if (RateDown(lower, (uint)ing.Count) > owned) return 8;
            }
            if (recipe.WorkbenchType > 0 && !Workbench(recipe.WorkbenchType).Ok) return 8;
        }
        Send(new MaidCraftRequest(MaidCraftRequest.Craft, recipeId, ManufactureId));
        return 1;
    }

    int SendNow(IOutPacket packet, int result)
    {
        Send(packet);
        return result;
    }

    /// <summary>SendRequest6-10 (@0x140d50e70..@0x140d51280): no record is 7; receive (6) also needs the ready time passed
    /// (else 0xd); then the mode and the key are sent: 2 for 6-8, 3 for 9, 4 for 10.</summary>
    int SendId(byte mode)
    {
        if (Craft() is not { } craft) return 7;
        if (mode == 6 && craft.ReadyTime > ServerTime()) return 0xd;
        Send(new MaidCraftIdRequest(mode, ManufactureId));
        return mode switch { 9 => 3, 10 => 4, _ => 2 };
    }

    /// <summary>OnRecieve (@0x1412e6250): SendRequest6; a result other than 2 or 3 is said.</summary>
    void Receive()
    {
        if (!Maid(out var npc, out var maid)) return;
        int result = SendId(6);
        if (result is not (2 or 3)) Say(MaidText(result, npc, maid));
    }

    /// <summary>OnRecieveByMerat (@0x1412e63b0): the merat price of the time left must be held (feature 0x102: red or blue merat,
    /// else blue), else system notice 0x35; then SendRequest7; a result other than 2 or 3 is said.</summary>
    void ReceiveByMerat()
    {
        if (Craft() is not { } craft) return;
        long cost = MeratCost(craft.ReadyTime - ServerTime(), Model?.Tables?.ServerLocale);
        bool paid = FeatureOn(MeratPriceFeature) ? HasRedMerat(cost) || HasMerat(cost) : HasMerat(cost);
        if (!paid) { Notice(0x35); return; }
        if (!Maid(out var npc, out var maid)) return;
        int result = SendId(7);
        if (result is not (2 or 3)) Say(MaidText(result, npc, maid));
    }

    /// <summary>OnRecieveJackpot (@0x1412e66f0): SendRequest9; a result other than 2 or 3 is said.</summary>
    void ReceiveJackpot()
    {
        if (!Maid(out var npc, out var maid)) return;
        int result = SendId(9);
        if (result is not (2 or 3)) Say(MaidText(result, npc, maid));
    }

    /// <summary>CUserMaidManager::OnPacket mode 3 with the dialog open (maidmanager.cpp:145-153): SetTitle, and FillRecipeList(0)
    /// when the maid's affinity level rose.</summary>
    public void OnMaidUpdated(bool levelRose)
    {
        if (IsClosed || Host?.Entity is null) return;
        SetTitle();
        if (levelRose) FillRecipeList(false);
    }

    /// <summary>OnCraftResult (@0x1412e6110, MaidCraftItem 4): the result's line; 1 refreshes the progress and the selection.</summary>
    public void OnCraftResult(int result)
    {
        if (!Maid(out var npc, out var maid)) return;
        Say(MaidText(result, npc, maid));
        if (result == 1) { UpdateProgress(); SelectItem(); }
    }

    /// <summary>OnReceiveResult (@0x1412e6870, MaidCraftItem 6-9): the line; 2 or 3 refreshes.</summary>
    public void OnReceiveResult(int result)
    {
        if (!Maid(out var npc, out var maid)) return;
        Say(MaidText(result, npc, maid));
        if (result is 2 or 3) { UpdateProgress(); SelectItem(); }
    }

    /// <summary>OnCancelResult (@0x1412e6af0, MaidCraftItem 10): the line; 4 refreshes.</summary>
    public void OnCancelResult(int result)
    {
        if (!Maid(out var npc, out var maid)) return;
        Say(MaidText(result, npc, maid));
        if (result == 4) { UpdateProgress(); SelectItem(); }
    }

    /// <summary>FUN_1412e69a0: the cancel box's yes, SendRequest10; a result other than 4 is said.</summary>
    void Cancel()
    {
        if (!Maid(out var npc, out var maid)) return;
        int result = SendId(10);
        if (result != 4) Say(MaidText(result, npc, maid));
    }

    /// <summary>
    /// FUN_1412e6c30 (MaidCraftItem 11): the product (rarity, the count clamped) on the talk window's maid reward page, titled
    /// 0x7b9 for a jackpot else 0x7b8, with the exp text (0x7c4 gained, 0x7c5 lost) and the bonus text (0x7c2, with 0x7c3 of the
    /// affinity level for a merat receive).
    /// </summary>
    public void ShowReward(int itemId, int rarity, int amount, int exp, int bonus, bool jackpot, bool merat)
    {
        if (Host?.Entity is null || !Maid(out _, out var maid) || Model?.Tables is not { } t) return;
        if (Item.CreatePlain(t.Items, itemId, rarity) is not { } item) return;
        item.SetCountClamped(amount);
        if (Talk() is not { } talk) return;
        string expText = exp > 0 ? F(0x7c4, exp) : exp < 0 ? F(0x7c5, Math.Abs(exp)) : "";
        string bonusText = bonus == 0 ? "" : merat ? $"{F(0x7c2, bonus)} {F(0x7c3, maid.Level)}" : F(0x7c2, bonus);
        talk.ShowMaidRewardPage(new[] { item }, Common(jackpot ? 0x7b9 : 0x7b8) ?? "", expText, bonusText, jackpot);
    }

    void Say(string text) => Talk()?.ModifyScript(text, "");

    /// <summary>
    /// CManufactureManager::GetMaidText (@0x140d514c0): the maid's MaidManufactureMessage row by result: 0 select, 1 craft request,
    /// 2 receive, 3 jackpot, 4 cancel, 8 not enough ingredients, 0x12 expired (with the maid sounds); 5-7, 9-0x11, 0x13, 0x14 are
    /// 0x7c6 with the code, 0x15 common 0xc07; then the maid's reserved words and ReplaceValueWords. Empty without the row.
    /// </summary>
    public string MaidText(int type, MaidNpc npc, MaidRecord maid)
    {
        if (Model?.Tables?.MaidManufactureMsg(maid.MaidId) is not { } msg) return "";
        string text = "";
        switch (type)
        {
            case 0: text = msg.SelectItem; break;
            case 1: PlaySystemSound("maid_Request"); text = msg.CraftRequest; break;
            case 2: PlaySystemSound("maid_Receive"); text = msg.ReceiveItem; break;
            case 3: PlaySystemSound("maid_Receive_Jackpot"); PlaySystemSound("maid_Firework"); text = msg.ReceiveJackpot; break;
            case 4: PlaySystemSound("maid_Cancel"); text = msg.CraftCancel; break;
            case 8: text = msg.NotEnoughIngredient; break;
            case 0x12: text = msg.Expired; break;
            case 5: case 6: case 7: case 9: case 10: case 0xb: case 0xc: case 0xd: case 0xe: case 0xf: case 0x10: case 0x11:
            case 0x13: case 0x14: text = F(0x7c6, type); break;
            case 0x15: text = Common(0xc07) ?? ""; break;
        }
        return ReplaceValueWords(MaidWords(text ?? "", npc, maid));
    }

    /// <summary>CReservedWordTable::FUN_1416fb400 for the craft's maid: <see cref="MaidReservedWords"/>, the name the maid
    /// profile's, else the npc row's.</summary>
    string MaidWords(string text, MaidNpc npc, MaidRecord maid) =>
        MaidReservedWords.Replace(text, maid, MaidReservedWords.NpcName(maid, npc.Row?.Name),
            new(Common, id => Model?.Tables?.MaidDesc(id)?.OwnerName, id => Model?.Tables?.MaidInfo(id), Model?.Tables?.PeriodOfMaidEmployment ?? 30), ServerTime());

    /// <summary>OnMessage (@0x1412e2e70): a box's answer takes the next box; yes on "OnCancel" cancels the craft.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        if (button == 0 && tag == CancelTag) Cancel();
        return true;
    }

    /// <summary>vfunc_43 (@0x1412e2d30): above the talk window's lower cut at its illust's x - 0x14 (align 5), else align 1.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is not { } e) return;
        if (TalkWindow() is { } talk)
        {
            int y = talk.LowerCutY, x = talk.IllustX - 0x14;
            if (y != -1 && x != -1)
            {
                int height = (int)Math.Ceiling(Rt.ToNumber(Host.Get(e, "height")));
                Host.Align(e, 5, x, y - height - 2);
                return;
            }
        }
        Host.Align(e, 1, 0, 0);
    }

    /// <summary>vfunc_67 (@0x1412e2ad0): the ids, the selection, the state and the recipes cleared, every slot destroyed.</summary>
    public override void Close()
    {
        keys.Give();
        if (IsClosed) return;
        NpcObjectId = 0;
        ManufactureId = 0;
        Selected = 0;
        State = 0;
        lastTick = 0;
        recipes.Clear();
        if (Model != null)
        {
            foreach (var k in rowKeys) Model.UnregisterItemSlot(k);
            foreach (var k in ingredientKeys) Model.UnregisterItemSlot(k);
            if (productKey != null) Model.UnregisterItemSlot(productKey);
            if (progressKey != null) Model.UnregisterItemSlot(progressKey);
        }
        rowKeys.Clear();
        ingredientKeys.Clear();
        base.Close();
    }

    /// <summary>CGameRule::FUN_14047b7c0: a value raised by an ability rate (at least the value).</summary>
    public static uint RateUp(float rate, uint value) => rate > 0 ? (uint)Math.Max(value, value * (1f + rate)) : value;

    /// <summary>CGameRule::FUN_14047b860: a count lowered by an ability rate (at least 1).</summary>
    public static uint RateDown(float rate, uint value) => rate > 0 ? (uint)Math.Max(1f, value * (1f - rate)) : value;

    /// <summary>CLua::CalcManufactureCompleteByMerat (the client's lua): the merat price of finishing the time left now. The script
    /// takes six times the value in the CN locale (Locale_CN), before it rounds up.</summary>
    public static int MeratCost(long seconds, string locale)
    {
        double t = seconds, v;
        if (t < 120) v = t / 120;
        else if (t < 3600) v = 1 + (t - 119) / 120 * 0.85;
        else if (t < 7200) v = 26 + (t - 3599) / 120 * 0.72;
        else if (t < 10800) v = 48 + (t - 7199) / 120 * 0.61;
        else if (t < 28800) v = 67 + (t - 10799) / 120 * 0.52;
        else v = 145 + (t - 28799) / 120 * 0.44;
        if (locale == "CN") v = 6 * v;
        return (int)Math.Ceiling(v);
    }

    /// <summary>FUN_1412e1e50 (uimaidrecipelistdialog.cpp): a time span as text. Short: 0x7b3 (total hours), 0x7b4 (minutes),
    /// 0x7b5 (seconds), each only when above 0, joined. Long: seconds alone, minutes and seconds without hours, else all three,
    /// space separated. The suffix adds common 0x7b6.</summary>
    public string TimeText(long seconds, bool shortForm, bool suffix) => TimeText(Model.Tables, seconds, shortForm, suffix);

    /// <inheritdoc cref="TimeText(long, bool, bool)"/>
    public static string TimeText(GameTables tables, long seconds, bool shortForm, bool suffix)
    {
        string F(int id, long n) => ClientFormat.Format(tables?.Common(id) ?? "", n);
        long hours = seconds / 3600;
        long minutes = seconds / 60 % 60, secs = seconds % 60;
        string text;
        if (shortForm)
            text = (hours > 0 ? F(0x7b3, hours) : "") + (minutes > 0 ? F(0x7b4, minutes) : "") + (secs > 0 ? F(0x7b5, secs) : "");
        else if (hours == 0 && minutes == 0) text = F(0x7b5, secs);
        else if (hours == 0) text = $"{F(0x7b4, minutes)} {F(0x7b5, secs)}";
        else text = $"{F(0x7b3, hours)} {F(0x7b4, minutes)} {F(0x7b5, secs)}";
        return suffix ? text + (tables?.Common(0x7b6) ?? "") : text;
    }
}
