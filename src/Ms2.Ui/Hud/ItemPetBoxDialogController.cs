using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIItemPetBoxDialog (client/ms2/uiitempetboxdialog.cpp, UI id 0x4f2c, type name "ItemPetBoxDialog", movie uiitempetboxdialog):
/// the pet box of an OpenPetBox item (OpenPetBox @0x140d222f0 gives it the item id and opens it). The item's function xml names
/// the box item tag and the preview drop boxes; the open buttons check the boxes and send the box item's use with "single" /
/// "multi"; the server's ItemScript mode 1 shows the result slots and the pet cards.
/// A pet item's card carries its UIAvatarPet (<see cref="PetBoxCard"/>): the card clip loads the render target
/// "img://&lt;id&gt;:avatar/&lt;w&gt;/&lt;h&gt;/&lt;card&gt;" (ItemPetAvatar.loadRenderTarget), which vfunc_25 fills with the card's avatar.
/// </summary>
public sealed class ItemPetBoxDialogController : UiController
{
    public override string Movie => "uiitempetboxdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemPetBoxDialog";

    public const int UiId = 0x4f2c;
    public const string Function = "OpenPetBox";
    /// <summary>The bags' icon type and flags (CreateParam and CreateItemInfoSlot: 0x415, 0x800).</summary>
    public const int IconType = 0x415, SlotFlags = 0x800;
    /// <summary>The not enough box's yes (FUN_140e4fc50: OpenDialog(0x4ec1)).</summary>
    public const int ShopLinkDialogId = 0x4ec1;
    public const string OpenSound = "LulluOpenBox_Open", SpecialSound = "LulluOpenBox_SpecialItem_Get", TenSound = "LulluOpenBox_10Items_Open";
    public const string NotEnoughKey = "s_lullu_key_not_enough_key";
    /// <summary>m_bagId: the preview bag's id. The ctor (@0x140e4df70) default-constructs it and nothing sets it, so it is "".</summary>
    public const string BagId = "";

    int boxItemId;                                 // m_boxItemId
    bool multi;                                    // m_multi
    /// <summary>m_sent: the use went out and its result has not come back.</summary>
    public bool Sent { get; private set; }
    readonly List<ItemScriptBoxItem> result = new();
    readonly List<string> slotBinds = new();
    readonly HashSet<(int, int, int)> special1 = new(), special2 = new();   // m_special1, m_special2 (id, rank, count)
    readonly List<string> bagSlots = new();
    readonly List<PetBoxCard> cards = new();      // m_cards: the shown pet items' cards
    object singleOpen, multiOpen, previewSingle, previewMulti, itemBox, resultItem, skipEffect;

    /// <summary>The bag's count of the items with a string tag (Unk_Inventory::FUN_140a5f7b0(tag, 0)).</summary>
    public Func<int, int> TagCount = _ => 0;
    /// <summary>Unk_Inventory::FindItemByTag.</summary>
    public Func<int, Item> FindByTag = _ => null;
    /// <summary>FUN_140a63880(item, mode): the use request with the argument; false when it was not sent.</summary>
    public Func<Item, string, bool> RequestUse = (_, _) => false;
    /// <summary>The local player's job group and gender; null without one.</summary>
    public Func<(int JobGroup, int Gender)?> Self = () => null;
    /// <summary>PlaySystemSound(key, "").</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>FUN_140d73c60: shows a box.</summary>
    public Action<MessageBoxData> ShowBox = _ => { };
    /// <summary>CUIService::OpenDialog(id).</summary>
    public Action<int> OpenDialog = _ => { };

    public int BoxItemId => boxItemId;
    public IReadOnlyList<string> SlotBinds => slotBinds;
    public IReadOnlyList<string> PreviewSlots => bagSlots;
    /// <summary>The pet cards set by the last result (ShowPetCards): the pet items' cards only.</summary>
    public IReadOnlyList<PetBoxCard> Cards => cards;
    /// <summary>Raised when ClearCards drops the cards: their avatars' render targets go.</summary>
    public event Action CardsCleared;

    /// <summary>
    /// vfunc_25 @0x140e4f2e0 (uiitempetboxdialog.cpp:281-300): the avatar of the render target's card, the url's last part
    /// (FUN_140718170 of the extra argument) as the index into m_cards; null when out of range. The card's camera is
    /// ApplyRideeCamera's with the farthest distance (f1c) <see cref="CardMinDistance"/>, the rest as the constants give.
    /// </summary>
    public PetPreviewAvatar CardAvatar(int index) => index >= 0 && index < cards.Count ? cards[index].Avatar : null;
    /// <summary>vfunc_25's data.f1c: the card camera's farthest distance.</summary>
    public const float CardMinDistance = 300f;

    /// <summary>SetBoxItemId @0x140e4fc30.</summary>
    public void SetBoxItemId(int id) => boxItemId = id;

    ItemData Data() => Model?.Tables.Items.Get(boxItemId);

    /// <summary>The function xml GetIntArray: the value split at ',' as ints, empty when missing.</summary>
    static List<int> XmlInts(ItemData d, string key) => d.HasFunctionXmlKey(key)
        ? d.FunctionXmlString(key).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ItemData.Atoi).ToList() : new List<int>();

    /// <summary>GetTagByName of the xml's itemTag.</summary>
    static int BoxTag(ItemData d) => ItemTags.ByName(d.FunctionXmlString("itemTag"));

    /// <summary>vfunc_67 @0x140e4e450: UIDialog's close, the cards cleared (ClearCards) and the result slots released.</summary>
    public override void Close()
    {
        base.Close();
        ClearCards();
        DestroyBag();
        ReleaseSlotBinds();
        singleOpen = multiOpen = previewSingle = previewMulti = itemBox = resultItem = skipEffect = null;
    }

    /// <summary>
    /// OnLoadComplete @0x140e4e490: the X, the open buttons (FUN_140e4fa60 with 0 single, 1 multi), the two pet previews with
    /// their close buttons (OnClosePreview), the item box, the result and the skip check box; then the preview (InitItemData).
    /// </summary>
    public override void OnLoadComplete()
    {
        multi = Sent = false;
        base.OnLoadComplete();
        if (Host.Child("m_closeButton") is { } x) Click(x, Close);   // BindCloseButton: vfunc_71 is UIDialog's (0), so the close
        else Host.RT.NoteMissing("pet box dialog: m_closeButton");
        if ((singleOpen = Host.Child("m_singleOpenButton")) != null) Click(singleOpen, () => OnSelectMode(0));
        if ((multiOpen = Host.Child("m_multiOpenButton")) != null) Click(multiOpen, () => OnSelectMode(1));
        if ((previewSingle = Host.Child("m_petPreviewSingle")) != null && Host.Child("m_petPreviewClose", previewSingle) is { } c1) Click(c1, ClosePreview);
        if ((previewMulti = Host.Child("m_petPreviewMulti")) != null && Host.Child("m_petPreviewClose", previewMulti) is { } c2) Click(c2, ClosePreview);
        itemBox = Host.Child("m_itemBox");
        resultItem = Host.Child("m_resultItem");
        skipEffect = Host.Child("m_isSkipEffect");
        InitItemData();
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>OnClosePreview @0x140e4fb70: both previews hidden.</summary>
    public void ClosePreview()
    {
        if (Host?.Entity == null) return;
        if (previewSingle != null) Host.SetVisible(previewSingle, false);
        if (previewMulti != null) Host.SetVisible(previewMulti, false);
    }

    /// <summary>FUN_140e4fa60 @0x140e4fa60: both previews hidden, 0 single, 1 multi, then the open (<see cref="TryOpen"/>).</summary>
    public void OnSelectMode(int mode)
    {
        if (Host?.Entity == null) return;
        ClosePreview();
        if (mode is not (0 or 1)) return;
        multi = mode == 1;
        TryOpen();
    }

    /// <summary>
    /// The preview list of InitItemData (@0x140e4fd60): the rows of the unCommonBoxId boxes (GetBoxItems each) whose item has
    /// data, suits the job group and allows the gender. Each kept row is special (m_special1).
    /// </summary>
    public static List<ItemDropEntry> PreviewDrops(GameTables t, ItemData data, int job, int gender)
    {
        var drops = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        foreach (int id in XmlInts(data, "unCommonBoxId")) t.IndividualDrops.GetBoxItems(id, drops);
        var kept = new List<ItemDropEntry>();
        foreach (var (d, _) in drops)
        {
            if (t.Items.Get(d.ItemId) is not { } idata) continue;
            if (!idata.IsJobRecommended(job)) continue;
            if (!idata.IsGenderAllowed(gender)) continue;
            kept.Add(d);
        }
        return kept;
    }

    /// <summary>InitItemData @0x140e4fd60: the local player and an OpenPetBox item; the preview's items (CItem::FUN_14052b130(id,
    /// rank) with the count) into the bag <see cref="BagId"/>, then initItemData with its bagId (no layout step).</summary>
    bool InitItemData()
    {
        if (Host?.Entity == null) return false;
        if (Self() is not var (job, gender)) return false;
        if (Data() is not { } data || data.FunctionName != Function) return false;
        var kept = PreviewDrops(Model.Tables, data, job, gender);
        var items = new List<Item>();
        special1.Clear();
        foreach (var d in kept)
        {
            if (Item.Create(Model.Tables.Items, d.ItemId, d.Rank) is { } item)
            {
                item.SetCountClamped(d.Count);
                items.Add(item);
            }
            special1.Add((d.ItemId, d.Rank, d.Count));
        }
        DestroyBag();
        for (int i = 0; i < items.Count; i++)
        {
            string name = BagId + "." + i.ToString(CultureInfo.InvariantCulture);
            Model.ItemSlots[name] = new ItemInfoSlot(name, items[i], i, IconType, SlotFlags);
            bagSlots.Add(name);
        }
        Host.Invoke(Host.Entity, "initItemData", Host.Obj(("bagId", BagId)));
        return true;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == BagId ? bagSlots : Array.Empty<string>();

    void DestroyBag()
    {
        foreach (var n in bagSlots) Model?.UnregisterItemSlot(n);
        bagSlots.Clear();
    }

    /// <summary>FUN_140e51ca0 @0x140e51ca0: -1 no data or no box tag; 1 fewer boxes than needed (10 for multi); 0 when it can be
    /// opened.</summary>
    public int CanOpen()
    {
        if (Data() is not { } data) return -1;
        int tag = BoxTag(data);
        if (tag == 0) return -1;
        return TagCount(tag) < (multi ? 10 : 1) ? 1 : 0;
    }

    /// <summary>
    /// FUN_140e51e40 @0x140e51e40: -1 nothing; 1 the s_lullu_key_not_enough_key box (FUN_140d73f20(text, 1)) whose yes opens
    /// 0x4ec1 (FUN_140e4fc50); 0: enableComponent(false), then with the skip effect checked the send, else the result hidden and
    /// the box's "open".
    /// </summary>
    public void TryOpen()
    {
        if (Host?.Entity == null) return;
        int r = CanOpen();
        if (r == -1) return;
        if (r == 1)
        {
            var box = MessageBoxQueue.Create(1, Model.Tables.Common(NotEnoughKey) ?? "", null, "");
            box.Callback = (button, _) => { if (button == 0) OpenDialog(ShopLinkDialogId); return true; };
            ShowBox(box);
            return;
        }
        Host.Invoke(Host.Entity, "enableComponent", false);
        if (skipEffect != null && Rt.ToBoolean(Host.Get(skipEffect, "selected"))) { SendOpenBox(); return; }
        if (resultItem != null) Host.SetVisible(resultItem, false);
        if (itemBox != null) Host.Invoke(itemBox, "gotoAndPlay", "open");
    }

    /// <summary>SendOpenBox @0x140e52110: once until the result; <see cref="CanOpen"/> not 0 hides the result and stops the box on
    /// "idle"; else "single" / "multi" as the use of the first box item (FindItemByTag); a use not sent closes the dialog.</summary>
    public void SendOpenBox()
    {
        if (Sent) return;
        string mode = multi ? "multi" : "single";
        if (CanOpen() != 0) { Idle(); return; }
        if (Data() is not { } data) return;
        if (FindByTag(BoxTag(data)) is not { } box) return;
        if (!RequestUse(box, mode)) Close();
        else Sent = true;
    }

    void Idle()
    {
        if (resultItem != null) Host.SetVisible(resultItem, false);
        if (itemBox != null) Host.Invoke(itemBox, "gotoAndStop", "idle");
    }

    /// <summary>vfunc_28 @0x140e4f1e0 after UIDialog's: onSendOpenBox sends when it can be opened, else the result hidden and the
    /// box on "idle".</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onSendOpenBox", StringComparison.OrdinalIgnoreCase)) return false;
        if (CanOpen() == 0) SendOpenBox();
        else Idle();
        return false;
    }

    /// <summary>IsSpecialItem @0x140e4fc90: the item is in either special set (id, rank, count).</summary>
    bool IsSpecial(ItemScriptBoxItem e) => special1.Contains((e.ItemId, e.Rank, e.Count)) || special2.Contains((e.ItemId, e.Rank, e.Count));

    /// <summary>
    /// vfunc_79 @0x140e4ecb0 for ItemScript: loaded only; m_sent cleared; mode 1 keeps the items (the packet's special ones in
    /// m_special2), binds them, shows the pet cards, plays "result" on the box, the open sound (and the ten sound for more than
    /// one), and the firework shown and played with the special sound when any item is special.
    /// </summary>
    public void OnResult(ItemScriptBoxResult r)
    {
        if (Host?.Entity == null || IsClosed) return;
        Sent = false;
        if (r == null || r.Mode != ItemScriptBoxResult.PetBoxMode) return;
        result.Clear();
        special2.Clear();
        bool hasSpecial = false;
        foreach (var it in r.Items)
        {
            result.Add(it);
            if (it.Special) special2.Add((it.ItemId, it.Rank, it.Count));
            if (IsSpecial(it)) hasSpecial = true;
        }
        BindResult();
        ShowPetCards();
        if (itemBox != null) Host.Invoke(itemBox, "gotoAndPlay", "result");
        PlaySound(OpenSound);
        if (result.Count > 1) PlaySound(TenSound);
        if (itemBox != null && Host.Child("m_fireworkEffect", itemBox) is { } fw)
        {
            Host.SetVisible(fw, hasSpecial);
            if (hasSpecial)
            {
                Host.Invoke(fw, "gotoAndPlay", 1);
                PlaySound(SpecialSound);
            }
        }
    }

    /// <summary>FUN_140e504e0 @0x140e504e0: one item in m_singleItem (ItemLullu_ItemPetBoxDialog_1, "{0} X {1}", the uncommon effect
    /// for a special one), SetMultiType(false); more in m_multi1..10 (ItemLullu_ItemPetBoxDialog_i, the effect shown and played for
    /// a special one; slots past the result are left as they are), SetMultiType(true).</summary>
    void BindResult()
    {
        if (result.Count == 0 || resultItem == null) return;
        ReleaseSlotBinds();
        var t = Model.Tables;
        if (result.Count == 1)
        {
            if (Host.Child("m_singleItem", resultItem) is not { } single) return;
            if (Host.Child("m_itemSlot", single) is not { } slot) return;
            if (Host.Child("m_itemName", single) is not { } label) return;
            var e = result[0];
            if (Item.Create(t.Items, e.ItemId, e.Rank) is not { } item) return;
            if (Host.Child("m_uncommonEffect", single) is { } unc) Host.SetVisible(unc, IsSpecial(e));
            item.SetCountClamped(e.Count);
            string key = $"ItemLullu_{TypeName}_1";
            Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, IconType, SlotFlags);
            Host.Set(slot, "binding", key);
            Host.Set(label, "text", ClientFormat.Format("{0} X {1}", new ItemTooltip(Model, 0).Name(item), item.Count));
            slotBinds.Add(key);
            Host.Invoke(Host.Entity, "SetMultiType", false);
            return;
        }
        for (int i = 0; i < 10 && i < result.Count; i++)
        {
            if (Host.Child("m_multi" + (i + 1).ToString(CultureInfo.InvariantCulture), resultItem) is not { } m) continue;
            if (Host.Child("m_itemSlot", m) is not { } slot) continue;
            var e = result[i];
            if (Item.Create(t.Items, e.ItemId, e.Rank) is not { } item) continue;
            item.SetCountClamped(e.Count);
            string key = $"ItemLullu_{TypeName}_{i + 1}";
            Model.ItemSlots[key] = new ItemInfoSlot(key, item, i, IconType, SlotFlags);
            slotBinds.Add(key);
            if (Host.Child("m_uncommonEffect", m) is { } unc)
            {
                bool sp = IsSpecial(e);
                Host.SetVisible(unc, sp);
                if (sp) Host.Invoke(unc, "gotoAndPlay", 1);
            }
            Host.Set(slot, "binding", key);
        }
        Host.Invoke(Host.Entity, "SetMultiType", true);
    }

    /// <summary>
    /// ShowPetCards @0x140e511f0: the cards cleared; one item fills m_petPreviewSingle.m_petCard1, more fill
    /// m_petPreviewMulti.m_petCardMovie.m_petCard1..10 (SetPetCardInfo); the preview is shown and played from frame 1. A pet
    /// item's card carries its UIAvatarPet (<see cref="AddCard"/>).
    /// </summary>
    void ShowPetCards()
    {
        ClearCards();
        if (result.Count == 0) return;
        if (result.Count == 1)
        {
            if (previewSingle == null || Host.Child("m_petCard1", previewSingle) is not { } card) return;
            SetPetCardInfo(card, result[0]);
            if (AddCard(card, result[0])) Host.SetVisible(card, true);   // c.m_clip->vfunc_3(1)
            Host.SetVisible(previewSingle, true);
            Host.Invoke(previewSingle, "gotoAndPlay", 1);
            return;
        }
        if (previewMulti == null || Host.Child("m_petCardMovie", previewMulti) is not { } movie) return;
        for (int i = 0; i < Math.Min(10, result.Count); i++)
        {
            if (Host.Child("m_petCard" + (i + 1).ToString(CultureInfo.InvariantCulture), movie) is not { } card) continue;
            SetPetCardInfo(card, result[i]);
            AddCard(card, result[i]);
        }
        Host.SetVisible(previewMulti, true);
        Host.Invoke(previewMulti, "gotoAndPlay", 1);
    }

    /// <summary>The card frame of a rank (SetPetCardInfo: 2 rare, 3 elite, 4 excellent, else normal).</summary>
    public static string CardFrame(int rank) => rank switch { 2 => "rare", 3 => "elite", 4 => "excellent", _ => "normal" };

    /// <summary>SetPetCardInfo @0x140e519b0: m_petNameText the item's name (string table 1), the card on its rank's frame.</summary>
    void SetPetCardInfo(object clip, ItemScriptBoxItem e)
    {
        if (Host.Child("m_petNameText", clip) is not { } txt) return;
        Host.Set(txt, "text", Model.Tables.ItemName(e.ItemId) ?? "");
        Host.Invoke(clip, "gotoAndStop", CardFrame(e.Rank));
    }

    /// <summary>A pet item's card (IsPetItem): a new UIAvatarPet of the item (the pet row of its GetPetId; vfunc_1 makes the
    /// model), kept in m_cards; the avatar's listener call (vfunc_o178_1 @0x140e4f610) loads the card's render target
    /// (LoadCardRenderTarget), here at once. False for an item that is no pet.</summary>
    bool AddCard(object clip, ItemScriptBoxItem e)
    {
        if (Model?.Tables.Items.Get(e.ItemId) is not { IsPetItem: true } d) return false;
        cards.Add(new PetBoxCard(clip, new PetPreviewAvatar(Model.Tables.Pets.Find((uint)d.PetId))));
        LoadCardRenderTarget(cards.Count - 1);
        return true;
    }

    /// <summary>LoadCardRenderTarget @0x140e4f6d0: the card clip's loadRenderTarget with the card's index as text.</summary>
    void LoadCardRenderTarget(int index)
    {
        if (index < 0 || index >= cards.Count || Host?.Entity == null) return;
        Host.Invoke(cards[index].Clip, "loadRenderTarget", index.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>ClearCards @0x140e4f9a0: UnloadAllRenderTargets (@0x140e4f8e0, each card clip's unloadRenderTarget), the list cleared.</summary>
    void ClearCards()
    {
        if (Host?.Entity != null)
            foreach (var c in cards) Host.Invoke(c.Clip, "unloadRenderTarget");
        bool had = cards.Count > 0;
        cards.Clear();
        if (had) CardsCleared?.Invoke();
    }

    /// <summary>ReleaseSlotBinds @0x140e4f9e0.</summary>
    void ReleaseSlotBinds()
    {
        foreach (var n in slotBinds) Model?.UnregisterItemSlot(n);
        slotBinds.Clear();
    }
}

/// <summary>A shown pet item's card clip (m_clip) and its avatar (m_avatar).</summary>
public sealed record PetBoxCard(object Clip, PetPreviewAvatar Avatar);
