using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// UIMeratMarketRegisterDialog (client/ms2/uimeratmarketregisterdialog.cpp, OnLoadComplete @0x141317d60; "MeratMarketRegisterDialog", movie
/// uimeratmarketregisterdialog, entity MeratMarketRegDialog): the form that lists a design (or a music score) on the Meret market, or lists a
/// sold product again.
/// <list type="bullet">
/// <item>OnLoadComplete: initData(key, bNew, {saleDay, ad, royalty, onlyShowEnableDesigns, defaultSaleDay, defaultMinPrice, defaultMaxPrice,
/// strRegistFee, strTotalFee, errPriceMsg}, {}) with the constants of the client (<see cref="GameTables.UgcShopSellMinPrice"/> ...); a new
/// listing builds the item grid (BuildItemGrid: a bag named like the dialog, unlisted items first) and calls buildUGCItems, a resale
/// builds the product (<c>buildReSaleProduct</c>).</item>
/// <item>The callbacks: OnChangeSelectedIndex (warning, price range, fee texts), GetAlreadyRegistIndex, OnGetFee / OnGetTotalFee,
/// OnClickRegister / OnClickReRegister (item and text checks, the terms box, then <see cref="MeretMarketAddProductRequest"/> or
/// <see cref="MeretMarketResaleRequest"/> with the fee re-checked).</item>
/// </list>
/// The register fee and a music score's price bounds are the data's Lua (calcMarketRegisterFee, calcMarketSellPriceMinMaxMusicScore,
/// <see cref="MeratHeldProducts.RegisterFee"/> and <see cref="MeratHeldProducts.ScoreSellPriceBounds"/>) for the data's locale.
/// </summary>
public sealed class MeratMarketRegisterDialogController : ModalDialogController
{
    public const int UiId = 0x4ec5;
    /// <summary>UIMeratMarketRegisterDialog is a UIModalDialog (uimeratmarketregisterdialog.h:19): its type id is its key layer.</summary>
    public override int TypeId => UiId;
    public const int SlotFlags = 0x1d15, ResaleSlotFlags = 0x415;
    public const int DescriptionLimit = 200;
    public const string Bag = "MeratMarketRegisterDialog";

    public override string Movie => "uimeratmarketregisterdialog";
    protected override bool TweenEnabled => true;   // UIMeratMarketRegisterDialog ctor: SetTweenEnabled(1) (uimeratmarketregisterdialog.cpp:218)
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.MeratMarket.MeratMarketRegDialog";
    public override string TypeName => "MeratMarketRegisterDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimeratmarketregisterdialog.cpp:219)

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    // ---- host-set parts -------------------------------------------------------------------------------------------
    /// <summary>The listing candidates: the bag, worn, warehouse and cube stock items (CollectListableItems @0x141319920).</summary>
    public Func<IReadOnlyList<Item>> Candidates = () => Array.Empty<Item>();
    /// <summary>IsAlreadyListed (@0x141319f10): the item is offered on the market now.</summary>
    public Func<Item, bool> IsListed = _ => false;
    /// <summary>The register fee of an item (GetMarketRegisterFee of the count of listed designs); 0 for a music score.</summary>
    public Func<Item, long> Fee = _ => 0;
    /// <summary>FUN_140633d50 (itemsocketsystemutil.cpp:2407): CItemData::CanRegisterMeratMarket + socket gem check.</summary>
    public Func<Item, bool> CanList = _ => true;
    /// <summary>CUgcGetCostTable (Inbound Ugc 0x15, ugcdef.cpp:2642) for m_btnRoyaltyInfo tooltip (vfunc_49, uimeratmarketregisterdialog.cpp:268).</summary>
    public Func<IReadOnlyDictionary<long, int>> CostTable = () => null;
    /// <summary>FUN_1418ff110(3, fee, true): the meret balance covers the fee.</summary>
    public Func<long, bool> HasFunds = _ => true;
    /// <summary>CanFindItem: the item is still where the player keeps it.</summary>
    public Func<long, Item, bool> CanFind;
    /// <summary>CheckMarketDescription / CheckMarketProductName: the message of the ban-text checker, null when the text passes.</summary>
    public Func<string, string> BanDescription = _ => null, BanName = _ => null;
    /// <summary>FindBlockedAction(0x21) and its notice: true when the action is blocked (the host shows the notice).</summary>
    public Func<bool> Blocked = () => false;
    /// <summary>FindProduct (the resale form): the held product of a key.</summary>
    public Func<MeratKey, MeratProduct> FindProduct = _ => null;
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public Func<int, string, string, Func<int, MessageBoxData, bool>, MessageBoxData> ShowTermsBox = MessageBoxQueue.ShowTermsWithCallback;
    /// <summary>SetModeAndResaleKey (@0x1413190c0): 0 lists a new item, otherwise the resale of <see cref="ResaleKey"/>.</summary>
    public int Mode;
    public MeratKey ResaleKey = new(0, 0);
    /// <summary>A tag input limit over the constant UgcTagLengthMax (GetTagInputLimit @0x14131ca80); 0 takes the constant.</summary>
    public int TagLimit;
    /// <summary>GetProductCount (@0x140d56160): the seller's held products, for the cap of FUN_140ebc4a0.</summary>
    public Func<int> ProductCount = () => 0;
    /// <summary>The local player's gender (2 without a player), for the resale form's IsGenderAllowed.</summary>
    public Func<int> PlayerGender = () => 2;
    /// <summary>PlaySystemSound.</summary>
    public Action<string> PlaySound = UiSound.PlayName;
    /// <summary>CGuideManager::AddTrigger(kind, 0, 0).</summary>
    public Action<int> GuideTrigger = _ => { };
    /// <summary>FUN_140ebc4a0 (uimeratmarketcommon.cpp:317): the basket holds at most 100 products.</summary>
    public const int ProductCap = 100;

    // ---- state -----------------------------------------------------------------------------------------------------
    public List<Item> Items { get; } = new();
    /// <summary>m_nAlreadyIndex: where the already listed items start in the grid.</summary>
    public int AlreadyIndex { get; private set; } = -1;
    public Item Selected { get; private set; }
    long fee;
    bool feeStale, feeDirty;
    bool onlyEnabled;
    MeratAddProduct request;
    bool resale;

    string Text(int id) => Model.Tables.Common(id) ?? "";
    string ByKey(string key) => Model.Tables.Common(key) ?? "";
    static string Num(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
    long MinPrice => Model.Tables.UgcShopSellMinPrice;
    long MaxPrice => Model.Tables.UgcShopSellMaxPrice;
    long BaseFee => Model.Tables.UgcShopAdFeeMerat;

    /// <summary>OnLoadComplete (@0x141317d60).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        // The request kind is the mode's (m_nMode == 0 adds); the new-listing grid also needs an empty key.
        bool isNew = Mode == 0 && ResaleKey.PremiumId == 0 && ResaleKey.UgcId == 0;
        resale = Mode != 0;
        request = null;
        int saleDay = Model.Tables.UgcShopSaleDay;
        RecalcFee(null);
        var data = new List<(string, object)>
        {
            ("saleDay", ClientFormat.Format(Text(0xa39), saleDay)),
            ("ad", ClientFormat.Format(Text(0xa3a), BaseFee)),
            ("royalty", Text(0xa3b)),
            ("onlyShowEnableDesigns", onlyEnabled),
            ("defaultSaleDay", saleDay),
            ("defaultMinPrice", (int)MinPrice),
            ("defaultMaxPrice", (int)MaxPrice),
        };
        var obj = Host.Obj(data.ToArray());
        SetFeeTexts(obj, false);
        Host.Set(obj, "errPriceMsg", PriceRangeText(MinPrice, MaxPrice));
        var grid = Host.Obj();
        Host.Invoke(Host.Entity, "initData", Bag, isNew, obj, grid);
        SetTagInputMaxChars(TagLimit > 0 ? TagLimit : Model.Tables.UgcTagLengthMax);
        if (isNew)
        {
            int rows = (int)Rt.ToNumber(Host.Get(grid, "slotRowCount")), cols = (int)Rt.ToNumber(Host.Get(grid, "slotColumnCount"));
            BuildItemGrid(cols, rows);
        }
        else if (!BuildResale()) Close();
    }

    public override void Close()
    {
        base.Close();
        // vfunc_67: the mode and resale key go back to a new listing.
        Mode = 0;
        ResaleKey = new MeratKey(0, 0);
        Items.Clear();
        Selected = null;
        request = null;
        AlreadyIndex = -1;
        fee = 0;
        feeStale = feeDirty = false;
    }

    void SetTagInputMaxChars(int limit)
    {
        if (limit <= 0) return;
        foreach (var n in new[] { "m_inputTag1", "m_inputTag2", "m_inputTag3" })
            if (Host.Child(n) is { } t) Host.Set(t, "maxChars", limit);
    }

    /// <summary>ClearTagInputs (@0x141318cc0, uimeratmarketregisterdialog.cpp:467-475): empties the three tag inputs.</summary>
    public void ClearTagInputs()
    {
        if (Host == null) return;
        foreach (var n in new[] { "m_inputTag1", "m_inputTag2", "m_inputTag3" })
            if (Host.Child(n) is { } t) Host.Set(t, "text", "");
    }

    /// <summary>ClearSelectedItem (@0x14131b7e0, uimeratmarketregisterdialog.cpp:933-936): drops the current selection.</summary>
    public void ClearSelectedItem() => Selected = null;

    string PriceRangeText(long min, long max) => ClientFormat.Format(Text(0xa3c), Num(min), Num(max));

    /// <summary>GetSellPriceRange (@0x1406a5480, meratmarketbasketinfo.cpp:2449): the constants; a design (HasCubeTextureMesh or
    /// ugc type) takes the design table's MarketMinPrice / MarketMaxPrice where above 0; a music score the script's bounds where above 0.
    /// Never below 0, and the highest is at least the lowest.</summary>
    public (long Min, long Max) SellPriceRange(ItemData data)
    {
        long min = MinPrice, max = MaxPrice;
        if (data == null) return (min, max);
        if (data.HasCubeTextureMesh || data.IsUgcType)
        {
            if (Model.Tables.UgcDesigns.Get(data.Id) is { } row)
            {
                if (row.MarketMinPrice > 0) min = row.MarketMinPrice;
                if (row.MarketMaxPrice > 0) max = row.MarketMaxPrice;
            }
        }
        else if (data.IsScoreItem)
        {
            var (scoreMin, scoreMax) = MeratHeldProducts.ScoreSellPriceBounds(Model.Tables.ServerLocale);
            if (scoreMin > 0) min = scoreMin;
            if (scoreMax > 0) max = scoreMax;
        }
        if (min < 0) min = 0;
        return (min, Math.Max(min, max));
    }

    /// <summary>GetStr200Head: m_str200 without its part from the last ','.</summary>
    public static string TagsHead(string s)
    {
        s ??= "";
        int i = s.LastIndexOf(',');
        return i < 0 ? "" : s[..i];
    }

    /// <summary>vfunc_13 (@0x1413187d0): Tab while the dialog is the top one hands the key to the movie.</summary>
    public bool Key(bool tab)
    {
        if (!tab || IsClosed || Host?.Entity == null) return false;
        Host.Invoke(Host.Entity, "onProcessKey", "onTabKey");
        return true;
    }

    // ---- the grid -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140633d50 (@0x140633d50, itemsocketsystemutil.cpp:2407): CItemTransfer::CanRegisterMeratMarket (CItemData::CanRegisterMeratMarket
    /// itemdata.cpp:1104) and CItemSocket::CheckGemsMeratMarketRegistrable (itemsocket.cpp:835, 732: every slotted gem has
    /// enableRegisterMeratMarket).
    /// </summary>
    public static bool CanRegisterItem(Item item, ItemDataTable itemTable, Func<int, bool> feature)
    {
        if (item?.Data == null) return false;
        var d = item.Data;
        bool allowed;
        if (d.IsUgcType) allowed = (feature?.Invoke(0xec) ?? false) && d.EnableRegisterMeratMarket;
        else if (d.IsScoreItem) allowed = (feature?.Invoke(0xa9) ?? false) && d.EnableRegisterMeratMarket;
        else allowed = d.EnableRegisterMeratMarket;
        if (!allowed) return false;
        if (item.Record?.Socket is { Gems.Count: > 0 } sock && itemTable != null)
        {
            foreach (var g in sock.Gems)
            {
                if (g == null || g.GemId == 0) continue;
                if (itemTable.Get(g.GemId) is not { EnableRegisterMeratMarket: true }) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// FUN_1406a5a50 (@0x1406a5a50, meratmarketbasketinfo.cpp:2597): whether an item from the bag, worn, warehouse or cube
    /// stock can be listed on the UGC market by <paramref name="accountId"/> (blueprint with feature 0xec, UGC design with
    /// non-zero ugc uid, or written rarity-2 music score with feature 0xa9 and state 0, each its owner's and passing
    /// <see cref="CanRegisterItem"/>). A look that is still the template or that is blocked is refused.
    /// </summary>
    public static bool IsListableCandidate(Item item, long accountId, ItemDataTable itemTable, Func<int, bool> feature)
    {
        if (item?.Data == null || item.Record == null) return false;
        var d = item.Data;
        var r = item.Record;
        if (d.IsUgcType)
        {
            if (!(feature?.Invoke(0xec) ?? false)) return false;
            if (r.Blueprint is not { Uid: not 0 } plan || !Sellable(r.Ugc)) return false;
            // the blueprint's own account (m_blueprint.m_n40), an exact match (an unknown account, 0, owns nothing of ours)
            if (plan.AccountId != accountId) return false;
            return CanRegisterItem(item, itemTable, feature);
        }
        if (d.HasCubeTextureMesh || r.HasUgc)
        {
            if (r.Ugc is not { Uid: > 0 } u || !Sellable(u)) return false;
            // meratmarketbasketinfo.cpp:2625: CItem::FUN_140526060 requires exact owner match.
            if (u.AccountId != accountId) return false;
            return CanRegisterItem(item, itemTable, feature);
        }
        if ((feature?.Invoke(0xa9) ?? false) && r.HasMusic && !string.IsNullOrEmpty(r.MusicWriter))
        {
            if (r.MusicState != 0 || item.Rarity != 2) return false;
            if (r.MusicOwnerId != accountId) return false;          // m_nNoteId
            // meratmarketbasketinfo.cpp:2644-2646 (CItem::FUN_140527340 item.cpp:371 vs ItemMusicScore::GetPlayCount):
            // only unused scores (RemainUses == MusicPlayCount) may be listed.
            if (r.RemainUses != d.MusicPlayCount) return false;
            return CanRegisterItem(item, itemTable, feature);
        }
        return false;

        // CUgcItemLook::FUN_1408934f0 (uid 1 or state 1, the template) and FUN_140893520 (state 2)
        static bool Sellable(UgcLook look) => look != null && look.Uid != 1 && look.State is not (1 or 2);
    }

    /// <summary>BuildItemGrid (@0x14131a880) with CollectListableItems (@0x141319920, uimeratmarketregisterdialog.cpp:614):
    /// dedupes designs by UGC uid (m_mapUgc), keeps written scores, places unlisted items first and listed ones after;
    /// the bag is padded to whole lines of the grid.</summary>
    public bool BuildItemGrid(int columns, int rows)
    {
        if (Host?.Entity == null || columns <= 0 || rows <= 0) return false;
        Items.Clear();
        var listed = new List<Item>();
        var seenUgc = new HashSet<long>();
        foreach (var it in Candidates())
        {
            if (it == null) continue;
            if (it.Record != null && (it.Data?.HasCubeTextureMesh == true || it.Data?.IsUgcType == true || it.Record.HasUgc))
            {
                long ugcUid = it.Record.Ugc?.Uid ?? 0;
                if (ugcUid == 0 || !seenUgc.Add(ugcUid)) continue;
            }
            if (IsListed(it)) listed.Add(it); else Items.Add(it);
        }
        AlreadyIndex = Items.Count;
        Items.AddRange(listed);
        int slots = rows * columns;
        if (Items.Count > slots)
        {
            int lines = Items.Count / columns;
            if (Items.Count % columns > 1) lines++;
            slots = columns * lines;
        }
        SlotCount = slots;
        Host.Invoke(Host.Entity, "buildUGCItems", Bag);
        return true;
    }

    public int SlotCount { get; private set; }
    public static string SlotName(int i) => Bag + "." + i.ToString(CultureInfo.InvariantCulture);
    bool ParseSlot(string name, out int i)
    {
        i = -1;
        return name is { } n && n.StartsWith(Bag + ".", StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(Bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out i);
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag != Bag ? Array.Empty<string>() : Enumerable.Range(0, SlotCount).Select(SlotName);

    Item ItemAt(int i) => i >= 0 && i < Items.Count ? Items[i] : null;

    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetBinding(name);
        var item = ItemAt(i);
        if (item == null || Model == null || !Model.HasLocalPlayer) return null;
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetSlotTooltip(name);
        var item = ItemAt(i);
        if (Model == null || !Model.HasLocalPlayer) return new AsTooltip();
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return item == null || !tip.Fill(item) ? new AsTooltip() : tip.Data;
    }

    /// <summary>vfunc_49 (@0x141317860, uimeratmarketregisterdialog.cpp:262): m_btnRoyaltyInfo formats CUgcGetCostTable
    /// charge brackets into s_meratmarket_tooltip_charge (align 5); m_selectedItem delegates to the slot tooltip at args[1].</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return null;
        string name = Rt.ToString(args[0]) ?? "";
        if (string.Equals(name, "m_btnRoyaltyInfo", StringComparison.OrdinalIgnoreCase))
        {
            var table = CostTable?.Invoke();
            if (table == null || table.Count == 0) return null;
            string charge = MeratMarketRows.FormatChargeTable(table, Model, false, 0);
            var tip = new AsTooltip();
            tip["tooltip"] = "export_common_tooltip_tooltipText";
            tip["text"] = ClientFormat.Format(ByKey("s_meratmarket_tooltip_charge"), charge);
            tip.SetTooltipAlign(5);
            return tip;
        }
        if (string.Equals(name, "m_selectedItem", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
        {
            int index = (int)Rt.ToNumber(args[1]);
            if (index < 0 || ItemAt(index) == null) return null;
            return GetSlotTooltip(SlotName(index));
        }
        return base.GetTooltip(args);
    }

    // ---- the resale form ---------------------------------------------------------------------------------------------

    /// <summary>FUN_14131a100 (@0x14131a100): the "list again" form of a held product; false closes the dialog (0x4ec5).</summary>
    bool BuildResale()
    {
        Selected = null;
        if (FindProduct(ResaleKey) is not { Ugc: { } u } product) return false;
        var data = Model.Tables.Items.Get(u.ItemId);
        if (data == null) return false;
        // CreateProductItem (:745): the product's own look, blueprint or score, at the item's grade
        var item = MeratProductTooltip.CreateItem(Model, product);
        if (item == null) return false;
        Selected = item;
        var (min, max) = SellPriceRange(data);
        var slot = new List<(string, object)>
        {
            ("disable", !data.IsGenderAllowed(PlayerGender())),
            ("warningMsg", data.IsScoreItem ? "$s_meratmarket_text_register_notice_warning_music_score" : ""),
            ("productOID", MeratMarketRows.Key(product.Key)),
            ("salePrice", u.Price),
            ("itemName", MeratMarketRows.PlainProductName(product, Model)),
            ("desc", u.Description ?? ""),
            ("saleTags", TagsHead(u.Title)),
            ("minPrice", (int)min), ("maxPrice", (int)max),
            ("errPriceMsg", PriceRangeText(min, max)),
        };
        if (Model.HasLocalPlayer) ItemSlot.Build(slot, item, true, ResaleSlotFlags, Model, Model.ItemSlotSources);
        // uimeratmarketregisterdialog.cpp:745-747: attach product tooltip on resale slot.
        if (MeratProductTooltip.Of(Model, product, Host?.Player?.Translate) is { } tip)
            slot.Add(("tooltip", Host.ToAs(tip)));
        feeStale = true;
        var obj = Host.Obj(slot.ToArray());
        SetFeeTexts(obj, false);
        Host.Invoke(Host.Entity, "buildReSaleProduct", obj);
        return true;
    }

    // ---- fees ------------------------------------------------------------------------------------------------------------

    /// <summary>GetRegisterFee (@0x14131ac80): with <paramref name="recalc"/> the cached fee is refreshed (a score has none).</summary>
    long RegisterFee(bool addBase, Item item, bool recalc)
    {
        long f = fee;
        if (recalc)
        {
            f = item != null && !item.Data.IsScoreItem ? Fee(item) : 0;
            long old = fee;
            fee = f;
            if (feeDirty && old != f) { Host.Invoke(Host.Entity, "invalidateFee"); feeDirty = false; }
            feeStale = false;
        }
        return addBase ? f + BaseFee : f;
    }

    void RecalcFee(Item item) => RegisterFee(false, item, true);

    /// <summary>SetFeeTexts (@0x14131b4e0).</summary>
    void SetFeeTexts(object obj, bool addBase)
    {
        string feeText, total;
        if (Selected != null)
        {
            long t = RegisterFee(addBase, Selected, feeStale);
            // uimeratmarketregisterdialog.cpp:920-921: FUN_1418fec00(3, fee/total, false), the merat icon
            feeText = UgcItemEditDialogController.FormatPrice(Model, 3, fee);
            total = UgcItemEditDialogController.FormatPrice(Model, 3, t);
        }
        else
        {
            feeText = ByKey("s_meratmarket_register_fee_default");
            total = ByKey("s_meratmarket_register_total_fee_default");
        }
        Host.Set(obj, "strRegistFee", feeText);
        Host.Set(obj, "strTotalFee", total);
    }

    /// <summary>vfunc_15 (each frame): a stale fee is recalculated.</summary>
    public void Tick()
    {
        if (Host?.Entity == null || !feeStale) return;
        RegisterFee(false, Selected, true);
    }

    /// <summary>OnProductChanged (@0x141318a20): the market changed; the fee is recalculated at the next frame.</summary>
    public void ProductChanged() { if (Host?.Entity != null) feeStale = true; }

    /// <summary>FindItemIndex (@0x1413197a0, uimeratmarketregisterdialog.cpp:585-609): finds a registered product in the
    /// grid by design UGC uid (non-music) or music item uid (music), covering bag, worn, furnishing and cube stock items.</summary>
    public int FindItemIndex(MeratUgcProduct ugc)
    {
        if (ugc == null || Items.Count == 0) return -1;
        bool isMusic = MeratHeldProducts.IsMusicType(ugc);
        for (int i = 0; i < Items.Count; i++)
        {
            var it = Items[i];
            if (it == null) continue;
            if (!isMusic)
            {
                long lookUid = ugc.Look?.Uid ?? 0;
                if (lookUid != 0 && it.Record?.Ugc?.Uid == lookUid) return i;
            }
            else if (it.Uid == (ugc.Music?.ItemUid ?? 0)) return i;
        }
        return -1;
    }

    /// <summary>FUN_141318aa0 (@0x141318aa0, uimeratmarketregisterdialog.cpp:440-464): moves a registered product's grid item to the listed end.</summary>
    public void ItemRegistered(MeratProduct product)
    {
        if (Host?.Entity == null || product?.Ugc == null) return;
        int index = FindItemIndex(product.Ugc);
        if (index >= 0) MoveRegisteredItem(index);
    }

    /// <summary>FUN_141318aa0: a design or score of the grid was listed; the grid item moves to the listed end.</summary>
    public void ItemRegistered(long itemUid)
    {
        if (Host?.Entity == null) return;
        int index = Items.FindIndex(i => i != null && i.Uid == itemUid);
        if (index >= 0) MoveRegisteredItem(index);
    }

    void MoveRegisteredItem(int index)
    {
        int newIndex = -1;
        if (AlreadyIndex > 0)
        {
            AlreadyIndex = Math.Max(AlreadyIndex - 1, 0);
            var moved = Items[index];
            Items.RemoveAt(index);
            newIndex = Items.Count;
            Items.Add(moved);
        }
        feeDirty = true;
        Host.Invoke(Host.Entity, "registerItemComplete", index, newIndex);
    }

    // ---- callbacks -------------------------------------------------------------------------------------------------------

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onchangeselectedindex": if (args.Length >= 3) ChangeSelected((int)Rt.ToNumber(args[0]), Rt.ToBoolean(args[1]), args[2]); return true;
            case "getalreadyregistindex": if (args.Length >= 2) { Host.Set(args[0], "startIndex", AlreadyIndex); onlyEnabled = Rt.ToBoolean(args[1]); } return true;
            case "onclickregister": if (args.Length >= 6) ClickRegister(args); return true;
            case "onclickreregister": if (args.Length >= 6) ClickReRegister(args); return true;
            case "ongetfee":
            case "ongettotalfee": if (args.Length >= 2) SetFeeTexts(args[1], Rt.ToBoolean(args[0])); return true;
        }
        return base.OnCallback(name, args);
    }

    /// <summary>OnChangeSelectedIndex (@0x14131c570).</summary>
    void ChangeSelected(int index, bool addBase, object obj)
    {
        var old = Selected;
        Selected = null;
        // No early return on a null obj: the client's sets on it do nothing, the selection, sound and fee still change.
        bool hasObj = !Rt.IsNullish(obj);
        if (index >= 0) Selected = ItemAt(index);
        bool changed;
        if (Selected != null)
        {
            string warning = IsListed(Selected) ? "$s_meratmarket_text_register_notice_already"
                : Selected.Data.IsScoreItem ? "$s_meratmarket_text_register_notice_warning_music_score" : "";
            var (min, max) = SellPriceRange(Selected.Data);
            if (hasObj)
            {
                Host.Set(obj, "warningMsg", warning);
                Host.Set(obj, "minPrice", (int)min);
                Host.Set(obj, "maxPrice", (int)max);
                Host.Set(obj, "errPriceMsg", PriceRangeText(min, max));
            }
            PlaySound("Market_ItemChoice");
            changed = old == null || old.Data.EquipSubtype != Selected.Data.EquipSubtype;
        }
        else changed = old != null;
        if (changed) feeStale = true;
        if (hasObj) SetFeeTexts(obj, addBase);
    }

    /// <summary>The fee checks of FUN_14131ae60 (@0x14131ae60): with <paramref name="checkStale"/> the fee is recalculated and a changed
    /// fee shows the box that asks to refresh it.</summary>
    bool FeeAllowed(bool addBase, bool checkStale, out long outFee)
    {
        outFee = 0;
        long f;
        if (checkStale)
        {
            long cached = RegisterFee(addBase, Selected, false);
            f = RegisterFee(addBase, Selected, true);
            if (cached != f)
            {
                ShowData(MessageBoxQueue.CreateWithCallback(ByKey("s_ugc_itemedit_error_check_register_fee"), 0, OnForceUpdateFee));
                return false;
            }
        }
        else f = RegisterFee(addBase, Selected, false);
        outFee = f;
        return HasFunds(f);
    }

    /// <summary>OnForceUpdateFeeMsgBox (@0x141319180): OK asks the movie to refresh the fee (forceUpdateFee).</summary>
    bool OnForceUpdateFee(int button, MessageBoxData box)
    {
        if (button == 0 && Host?.Entity != null) Host.Invoke(Host.Entity, "forceUpdateFee");
        return true;
    }

    /// <summary>ValidateTexts (@0x14131b0e0).</summary>
    bool ValidateTexts(string description, string name)
    {
        if (Blocked()) return false;
        if (BanDescription(description) is { } d) { ShowData(MessageBoxQueue.Create(0, d, null, "")); return false; }
        if (BanName(name) is { } n) { ShowData(MessageBoxQueue.Create(0, n, null, "")); return false; }
        if (description.Length > DescriptionLimit)
        {
            ShowData(MessageBoxQueue.Create(0, ClientFormat.Format(Text(0xa38), DescriptionLimit), null, ""));
            return false;
        }
        return true;
    }

    void Notice(int id) => ShowData(MessageBoxQueue.Create(0, Text(id), null, ""));

    /// <summary>OnClickRegister (@0x14131b810): (data, index, saleDay, name, description, advertise).</summary>
    void ClickRegister(object[] a)
    {
        if (Rt.IsNullish(a[0])) return;
        string guid = Rt.ToString(Host.Get(a[0], "itemGUID")) ?? "";
        int index = (int)Rt.ToNumber(a[1]);
        uint saleDay = (uint)Rt.ToNumber(a[2]);
        string name = Rt.ToString(a[3]) ?? "", desc = Rt.ToString(a[4]) ?? "";
        bool advertise = Rt.ToBoolean(a[5]);
        long.TryParse(guid, NumberStyles.Integer, CultureInfo.InvariantCulture, out long uid);
        var item = ItemAt(index);
        if (item != null && item.Uid != uid) item = null;
        bool found = CanFind != null ? CanFind(uid, item) : item != null;
        if (!found) { Notice(0xa3e); return; }
        if (item != null && IsListed(item)) { Notice(0xa3f); return; }
        if (item == null || !CanList(item)) { Notice(0xa07); return; }
        if (ProductCount() >= ProductCap) { ShowData(MessageBoxQueue.Create(0, ClientFormat.Format(Text(0xa29), ProductCap), null, "")); return; }
        if (!FeeAllowed(advertise, false, out _)) return;
        if (!ValidateTexts(desc, name)) return;
        request = new MeratAddProduct(uid, saleDay, advertise, name, desc, 0);
        ShowTerms();
    }

    /// <summary>OnClickReRegister (@0x14131c010).</summary>
    void ClickReRegister(object[] a)
    {
        if (Rt.IsNullish(a[0])) return;
        string oid = Rt.ToString(Host.Get(a[0], "productOID")) ?? "";
        uint saleDay = (uint)Rt.ToNumber(a[2]);
        string name = Rt.ToString(a[3]) ?? "", desc = Rt.ToString(a[4]) ?? "";
        bool advertise = Rt.ToBoolean(a[5]);
        if (!FeeAllowed(advertise, false, out _)) return;
        if (!ValidateTexts(desc, name)) return;
        long ugcId = oid.StartsWith("U_", StringComparison.Ordinal) && long.TryParse(oid.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : ResaleKey.UgcId;
        request = new MeratAddProduct(ugcId, saleDay, advertise, name, desc, 0);
        ShowTerms();
    }

    void ShowTerms() => ShowTermsBox(0, Text(0x9da), Text(0x9db), OnTermsAnswer);

    /// <summary>FUN_141319100 (@0x141319100): yes sends the request once (consumes pending request so double-click cannot resend).</summary>
    bool OnTermsAnswer(int button, MessageBoxData box)
    {
        var pending = request;
        request = null;
        if (button == 0 && pending != null) SendRegisterRequest(pending);
        return true;
    }

    /// <summary>SendRegisterRequest (@0x14131aa90): the fee is checked once more and becomes the request's price. A resale goes
    /// through SendMeretMarketMode18 (meratmarketman.cpp:495-504), which finds the held product by its ugc id and sends that
    /// product's own uid; no held product, no send.</summary>
    void SendRegisterRequest(MeratAddProduct pending)
    {
        if (!FeeAllowed(pending.Enabled, true, out long f)) return;
        var final = pending with { Price = f };
        if (resale)
        {
            if (FindProduct(new MeratKey(0, final.Product)) is not { Ugc: { } u }) return;
            final = final with { Product = u.Uid };
        }
        if (resale) { Send(new MeretMarketResaleRequest(final)); return; }
        Send(new MeretMarketAddProductRequest(final));
        GuideTrigger(5);
    }
}
