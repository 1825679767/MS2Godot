using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The item merge window, UIItemMergeOptionDialog (client/ms2/uiitemmergeoptiondialog.cpp, UI id 0x4e68, type name
/// "ItemMergeOptionDialog", movie uiitemmergeoptiondialog). The item to merge and a material are picked from two bags
/// (<c>&lt;TypeName&gt;_MergeSlotBag</c>, <c>&lt;TypeName&gt;_MaterialSlotBag</c>), the server answers each pick (RecvOp 0x74
/// modes 0, 1, 2, 4) and the merge itself is answered by modes 5 / 6, which the scene reads and hands to
/// <see cref="ShowMergeResult"/> / <see cref="ShowMergeError"/>. Phases (m_nPhase): 0 empty, 1 ready, 2 item picked, 3 material
/// picked, 4 waiting for the option answer, 5 merge sent, 6 result shown.
/// <para>STILL-OPEN: the exact option text of GetCurrentOption (FUN_140631600 / FUN_140631830: here the option name and value),
/// IsNearlyEqual's epsilon in <see cref="Layout"/> (only a zero height matters), the NpcTalk end after the result (m_nTalkId is set by the talk), the
/// item-bag sort is stable where the client's qsort is not, the slot names of the two bags, the revert dialog 0x4f3d.</para>
/// </summary>
public sealed class ItemMergeOptionDialogController : UiController
{
    public override string Movie => "uiitemmergeoptiondialog";
    /// <summary>The CommonDepth layer of the movie: UIItemMergeOptionDialog's ctor sets m_2c to 0x1b (uiitemmergeoptiondialog.cpp:317).</summary>
    public override int LoadLayer => CommonDepth.CinematicDialog;
    protected override string EntityMethod => "alignment";
    /// <summary>The talk route's dialog name (FUN_141b1eb90("ItemMergeOptionDialog"), uiinventorydialog.cpp:941; the npc talk's
    /// open-dialog action).</summary>
    public const string Name = "ItemMergeOptionDialog";
    public override string TypeName => Name;
    /// <summary>UIItemMergeOptionDialog's ctor (@0x1419ccd00, uiitemmergeoptiondialog.cpp:314) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4e68;
    public string MergeBag => TypeName + "_MergeSlotBag";
    public string MaterialBag => TypeName + "_MaterialSlotBag";
    /// <summary>The merge and material slots: FusionSlotBag::vfunc_16 (fusionslotbag.cpp:115) builds ItemInfoSlot flags 0x3b3, of
    /// which 0x80 (the slot hint) and 0x200 (the result tag) are not ported in ItemSlot; the rest, with the uid (0x100) the movie's
    /// onSelectItem reads as data.itemGUID. Tooltip 0x20.</summary>
    public const int SlotFlags = 0x3b3 & ~(0x80 | 0x200), TooltipFlags = 0x20;
    /// <summary>The warn box of a merge over merged options (common key, box type 1); the missing-item box type.</summary>
    public const int WarnBoxType = 1;
    /// <summary>The chat kind of the missing-item line.</summary>
    public const int ChatKind = 0x14;
    /// <summary>onDebug's smallest debug level (RequestMaterial).</summary>
    public const int DebugLevel = 50;

    /// <summary>CheckMerge's answers.</summary>
    public const int CheckOk = 0, CheckLackMaterial = 1, CheckLackMeso = 2, CheckNoItem = 3, CheckNoMaterial = 4;

    // ---- the outside world (the client's globals and singletons) ----

    /// <summary>FUN_140710590: the packet is sent.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FindMergeItem / Unk_Inventory::FindItemByUid: an inventory or equipped item by uid.</summary>
    public Func<long, Item> Find = _ => null;
    /// <summary>Unk_Inventory::FindItemByUid: the inventory only (CheckMerge's material). Null: Find.</summary>
    public Func<long, Item> FindBag;
    /// <summary>The inventory's category 0 items (the merge candidates).</summary>
    public Func<IEnumerable<Item>> BagItems = () => Array.Empty<Item>();
    /// <summary>The equipped items shown on layer 0.</summary>
    public Func<IEnumerable<Item>> EquippedItems = () => Array.Empty<Item>();
    /// <summary>DAT_143ab2898: the player's meso.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>How many of an item id / of an item tag the inventory holds.</summary>
    public Func<int, int> CountById = _ => 0, CountByTag = _ => 0;
    /// <summary>ShowSystemNotice (kind 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>ShowMessageBox(text, 0, 0, "") and FUN_1412751b0(text, 0x14): the missing-item box and chat line.</summary>
    public Action<string> MissingBox = _ => { }, ChatLine = _ => { };
    /// <summary>The box is shown (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>UITalkManager::FUN_141b213c0 / GetTalkNpcId and the client constant m_talk of RequestResultTalk.</summary>
    public Func<bool> TalkActive = () => false;
    public Func<int> TalkNpcId = () => 0;
    /// <summary>FindTalkCinematic(0x4e40): the talk window's GetLowerCutGlobalY and GetIllustGlobalX (each -1 without its entity),
    /// null without a talk window.</summary>
    public Func<(int LowerCutY, int IllustX)?> TalkWindow = () => null;
    public int TalkConstant;
    /// <summary>The debug level of onDebug.</summary>
    public int DebugLevelNow;
    /// <summary>Whether the GMS2 protocol/movie path is active (skips KMS Info=0 handshake; uses GMS2 tag indices, option preview and result fields).</summary>
    public bool IsGms2;
    /// <summary>The common string of a key ("" without one) and an item's name by id.</summary>
    public Func<string, string> Text;
    public Func<int, string> ItemName;

    public event Action Closed;

    // ---- the state (members of the client's dialog) ----

    /// <summary>m_nPhase.</summary>
    public int Phase { get; private set; }
    /// <summary>m_nItemUid / m_nMaterialUid.</summary>
    public long ItemUid { get; private set; }
    public long MaterialUid { get; private set; }
    /// <summary>m_bSpecial: the picked item already holds merged (group 4) options.</summary>
    public bool Special { get; private set; }
    /// <summary>m_nTalkId: the talk the result goes on with (0 none).</summary>
    public int TalkId;
    /// <summary>m_spProxy: the option proxy the last mode 2 answer carried.</summary>
    public MergeOptionProxy Proxy { get; private set; } = new(0, Array.Empty<MergeIngredient>(), Array.Empty<int>(), Array.Empty<MergeOptionRange>(), Array.Empty<MergeOptionRange>());
    /// <summary>m_items190: the material uids of the mode 1 answer.</summary>
    public IReadOnlyList<long> MaterialUids => materials;
    /// <summary>The merge / material bags' items, in their sorted order.</summary>
    public IReadOnlyList<Item> MergeItems => mergeItems;
    public IReadOnlyList<Item> MaterialItems => materialItems;

    readonly List<long> materials = new();
    readonly List<Item> mergeItems = new(), materialItems = new();
    bool closing;
    /// <summary>A merge is sent and not answered. The movie keeps its button until the answer, and the original sends again on every
    /// press: the second merge of a fresh item took another crystal and its materials without the question a merged item gets.</summary>
    bool mergeSent;
    /// <summary>The question that is open. A second press of the merge button puts another one on top; only the last one counts, so
    /// the one below cannot merge the item once more after the first merge is answered.</summary>
    MessageBoxData question;

    string T(string key) => Text != null ? Text(key) ?? key : Model?.Tables.Common(key) ?? key;
    string Loc(string key) => Host.Player.Translate?.Invoke("$" + key) ?? key;

    /// <summary>HasGroup4Options (CItemStatus): the item holds options in the merge group (4).</summary>
    public static bool HasMergedOptions(Item item) => ItemOptionReader.Any(item?.Record?.Options, ItemOptionReader.Merge);

    static bool Fusionable(Item item) => item?.Data != null && item.Data.Fusionable != 0;

    /// <summary>
    /// vfunc_43 (@0x1419cec20, uiitemmergeoptiondialog.cpp:476-503): with the talk window, y = its lower cut + 12 and x = its
    /// illustration x - 80; when neither is -1 (the tests are on the sums, so a -1 line still gives y = 11) the dialog is aligned
    /// vfunc_2(5, x, y - GetHeightCeil). If its origin then lies above the stage (LocalToGlobal y &lt; 0) it is scaled down by
    /// scale = y0 / (ceil(height) / 100) + xscale (percent) and aligned again with the scaled height; a zero height leaves the first
    /// place. Without the talk window, vfunc_2(1, 0, 0); with it but x or y -1 (line -13 or illustration x 79) the dialog is not moved.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is not { } e) return;
        if (TalkWindow() is { } talk)
        {
            int y = talk.LowerCutY + 12, x = talk.IllustX - 80;
            if (y != -1 && x != -1)
            {
                int height = (int)Math.Ceiling(Rt.ToNumber(Host.Get(e, "height")));
                Host.Align(e, 5, x, y - height);
                if (e is not Ms2.Avm2.Flash.AsDisplayObject d) return;
                double originY = d.LocalToGlobal(0, 0).Y;
                if (originY < 0.0)
                {
                    float unit = (float)height / 100.0f;
                    if (Math.Abs(unit) < 1e-6f) return;
                    float scale = (float)(originY / unit + d.scaleX * 100.0);
                    int offset = (int)((float)height * scale / 100.0f);
                    d.scaleX = scale / 100.0;
                    d.scaleY = scale / 100.0;
                    Host.Align(e, 5, x, y - offset);
                }
            }
            return; // uiitemmergeoptiondialog.cpp:497: a talk window never falls back to (1, 0, 0)
        }
        Host.Align(e, 1, 0, 0);
    }

    // ---- load / close ------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete: SetPhase(0), the bag lists, the price label, RequestInfo (mode 0).
    /// On GMS2 (no Info=0 handshake): enters phase 1 ready for selection without sending Info.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        SetPhase(IsGms2 ? 1 : 0);
        ResetMergeItems();
        ShowMergePrice(false);
        if (!IsGms2) Send(ItemMergeRequest.Info());
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    void PickFirst()
    {
        // before the open answer, and while it waits for one or merges, the window takes none
        if (FirstItem == 0 || Phase == 0 || Waiting && !refused || Host?.Entity == null || closing) return;
        long uid = FirstItem;
        FirstItem = 0;
        int n = mergeItems.FindIndex(i => i.Uid == uid);
        if (n < 0) return;
        SelectItem(uid);
        MarkPicked(n);
    }

    /// <summary>What the movie keeps of a click on its list (onSelectItem): the tile's data, with its place, in the private variable
    /// m_selected. setSelectItem puts it into the slot when the materials are answered, and updateBag then marks the tile of that place.
    /// Without it the slot stays empty.</summary>
    void MarkPicked(int n)
    {
        var data = GetBinding(SlotName(MergeBag, n));
        if (data == null) return;
        Host.Set(data, "index", n);
        Host.SetSlot(Host.Entity, "m_selected", data);
        pickedTile = n;
        ChooseTile();
    }

    int pickedTile = -1;        // of the item picked from outside

    /// <summary>The list's own choice. A list that has not drawn its tiles cannot take it and drops the mark when it does, so it is made
    /// again with the answer.</summary>
    void ChooseTile()
    {
        int n = pickedTile;
        if (n < 0) return;
        if (Host.Child("m_itemBag") is { } c && Host.Child("bag", c) is { } list && !Rt.IsNullish(Host.Invoke(list, "getRendererAt", n)))
            Host.Set(list, "selectedIndex", n);
    }

    /// <summary>Waiting for the answer to a question (4) or for the merge (5).</summary>
    bool Waiting => Phase is 4 or 5;
    /// <summary>vfunc_13: Escape or the action key may close the dialog except while <see cref="Waiting"/>. The GMS2 client's dialog
    /// has neither phases nor that function: it always closes.</summary>
    public bool CanClose => IsGms2 || !Waiting;
    /// <summary>vfunc_13 (uiitemmergeoptiondialog.cpp:430) has no UIDialog call: Esc (or action 0x493e2) is taken while it waits
    /// for the answer or merges (phase 4/5); otherwise it passes the dialog without closing it.</summary>
    public override bool EscapeKey() => !IsClosed && !CanClose;

    /// <summary>vfunc_67: both bags released, the picks cleared, phase 0.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        ItemUid = 0; MaterialUid = 0; Special = false;
        if (Model != null)
        {
            // both bags released (DragSlotBag::ClearSlots -> UnregisterBinding per slot, dragslotbag.cpp:42)
            for (int i = 0; i < mergeItems.Count; i++) Model.UnregisterBinding(SlotName(MergeBag, i));
            for (int i = 0; i < materialItems.Count; i++) Model.UnregisterBinding(SlotName(MaterialBag, i));
        }
        mergeItems.Clear(); materialItems.Clear(); materials.Clear();
        Phase = 0;
        base.Close();
        Closed?.Invoke();
    }

    void SetPhase(int phase) => (Phase, refused) = (phase, false);

    /// <summary>The question got a no (4) or the merge was refused (5). The client keeps the phase then, but the window can take another
    /// item.</summary>
    bool refused;

    // ---- the packet (CSceneStateGame::OnItemFusion) ------------------------------------------------------------------

    /// <summary>RecvOp ItemMerge (KMS 0x74 modes 0, 1, 2, 4; GMS2 0x76 modes 0=Stage, 1=Select); result/revert modes go to <see cref="ShowMergeResult"/>.</summary>
    public void OnPacket(ItemMergePacket p)
    {
        if (closing) return;
        if (p.IsMaterials)
        {
            materials.Clear();
            if (p.Materials != null) materials.AddRange(p.Materials);
            RefreshMaterialBag();
            if (Host?.Entity != null)
            {
                ChooseTile();
                if (IsGms2 || p.IsGms2) Host.Invoke(Host.Entity, "setSelectItem", UidText(ItemUid));   // GMS2 @0x140da5b50: single uid arg
                else Host.Invoke(Host.Entity, "setSelectItem", UidText(ItemUid), Special);             // KMS FUN_140fdd6b0: two args
            }
            return;
        }
        if (p.IsPreview) { OnPreview(p.Proxy); return; }
        if (p.IsGms2) return;
        switch (p.Mode)
        {
            case 0: OnInfo(p); break;
            case 4: OnOptionChoice(p.Normal, p.Special, p.Value); break;
        }
    }

    /// <summary>Mode 0: sub 0 is phase 1; otherwise the previous option's item is looked up: missing is the missing-item
    /// notice and phase 1; found is the picked item with the previous option (setPrevMergeOption).</summary>
    void OnInfo(ItemMergePacket p)
    {
        if (p.Sub == 0) { SetPhase(1); PickFirst(); return; }
        if (p.Sub == 2 || Find(p.Uid) == null)
        {
            ShowMissingItem(p.ItemId);
            SetPhase(1);
            PickFirst();
            return;
        }
        FirstItem = 0;      // the old result is to be answered first
        ItemUid = p.Uid;
        Special = true;
        if (Host?.Entity != null)
            Host.Invoke(Host.Entity, "setPrevMergeOption", UidText(ItemUid));   // FUN_140719530(m_nItemUid) (:829)
        OnOptionChoice(p.Normal, p.Special, p.Value);
    }

    /// <summary>ShowMissingItem: the item name in the text, as a box and a chat line.</summary>
    public void ShowMissingItem(int itemId)
    {
        string text = ClientFormat.Format(T("s_item_merge_option_error_prev_option_item_not_exist"), ItemName?.Invoke(itemId) ?? "");
        MissingBox(text);
        ChatLine(text);
    }

    /// <summary>FUN_1419d12f0 (mode 2): the new proxy; with the picked item still there the ingredient, the static
    /// ingredients, the option preview and the price are shown.</summary>
    void OnPreview(MergeOptionProxy proxy)
    {
        if (proxy != null) Proxy = proxy;
        if (Find(ItemUid) is not { } item) return;
        RefreshSelectedIngredient();
        ApplyMergeItem();
        ShowOptionPreview();
        ShowMergePrice(true);
    }

    /// <summary>FUN_1419d1490 (mode 4 and the previous-option path): the old option text next to the new one, then onMerge; phase 4.</summary>
    void OnOptionChoice(int normal, int special, int value)
    {
        mergeSent = false;
        var item = Find(ItemUid);
        if (item == null) return;                         // FindMergeItem(m_nItemUid) == 0: back before the phase
        if (Host?.Entity != null)
        {
            string oldText = CurrentOptionText(item);
            string newText = normal != -1 ? StatOptionText(normal, value) : special != 0 ? SpecialOptionText(special, value) : "";
            Host.Invoke(Host.Entity, "selectOption", Host.Obj(
                ("oldOption", ClientFormat.Format(T("s_item_merge_option_old_option"), oldText)),
                ("newOption", ClientFormat.Format(T("s_item_merge_option_new_option"), newText)),
                ("iconPath", item?.IconPath ?? ""),
                ("itemGrade", item?.Rarity ?? 0),
                ("itemName", ColoredName(item))));
            Host.Invoke(Host.Entity, "onMerge");
        }
        SetPhase(4);
    }

    /// <summary>ShowMergeResult (scene packet KMS mode 5 / GMS2 mode 3 with the item read): setResult, and onMerge unless the
    /// item was already merged on KMS (GMS2 @0x140da5ef0 sets option1..option5 and always calls onMerge); m_nTalkId = 0; phase 6.</summary>
    public void ShowMergeResult(Item item)
    {
        if (closing || item == null) return;
        mergeSent = false;
        if (Host?.Entity != null)
        {
            if (IsGms2)
            {
                var args = new List<(string, object)>
                {
                    ("iconPath", item.IconPath ?? ""),
                    ("itemGrade", item.Rarity),
                    ("itemName", ColoredName(item)),
                };
                for (int step = 1; step <= 5; step++)
                {
                    string opt = OptionTextForGroup(item, 3 + step);
                    if (opt.Length > 0)
                        args.Add(("option" + step.ToString(CultureInfo.InvariantCulture),
                            ClientFormat.Format(T("s_item_merge_option_result"), step, opt)));
                }
                Host.Invoke(Host.Entity, "setResult", Host.Obj(args.ToArray()));
                Host.Invoke(Host.Entity, "onMerge");
            }
            else
            {
                Host.Invoke(Host.Entity, "setResult", Host.Obj(
                    ("iconPath", item.IconPath ?? ""),
                    ("itemGrade", item.Rarity),
                    ("itemName", ColoredName(item)),
                    ("option", CurrentOptionText(item))));
                if (!Special) Host.Invoke(Host.Entity, "onMerge");
            }
        }
        TalkId = 0;
        SetPhase(6);
    }

    /// <summary>ShowMergeError: the notice of the code (an unknown code shows nothing).</summary>
    public void ShowMergeError(int error)
    {
        mergeSent = false;
        string key = error switch
        {
            3 => "s_item_merge_option_error_invalid_mergeitem",
            4 => "s_item_merge_option_error_invalid_material",
            1 => "s_item_merge_option_error_lack_material",
            9 => "s_item_merge_option_error_unknown",
            5 => "s_item_merge_option_error_invalid_merge_scroll",
            6 => "s_item_merge_option_error_invalid_revert_rank",
            7 => "s_item_merge_option_error_invalid_revert_option",
            2 => "s_item_merge_option_error_lack_meso",
            _ => null,
        };
        if (key != null) Notice(T(key));
        if (Phase == 5) { refused = true; PickFirst(); }
    }

    // ---- the movie's commands (vfunc_28) -----------------------------------------------------------------------------

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onmergeitemselect": SelectItem(ParseUid(args)); return true;
            case "onmaterialitemselect": SelectMaterial(ParseUid(args)); return true;
            case "onmerge":
                // GMS2 @0x140da2d40 checks, asks about and merges the two uids the movie shows: a pick that waits for its answer is not shown yet
                if (IsGms2 && args is { Length: >= 2 }) ClickMerge(ParseUid(args), ParseUid(args, 1));
                else ClickMerge();
                return true;
            case "onshowresult": Send(ResultTalk()); return true;
            case "onresetdialog": ResetDialog(); return true;
            case "ondebug":
                if (DebugLevelNow >= DebugLevel) Send(ItemMergeRequest.Material(ItemUid, MaterialUid));
                return true;
            case "onmergeselectoption":
                Send(ItemMergeRequest.ChoiceOf((byte)(args.Length > 0 && Rt.ToBoolean(args[0]) ? 1 : 0)));
                return true;
        }
        return false;
    }

    static long ParseUid(object[] args, int index = 0)
    {
        if (args == null || args.Length <= index) return 0;
        object a = args[index];
        if (a is string s) return long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : 0;
        return a == null ? 0 : (long)Rt.ToNumber(a);
    }

    /// <summary>onMergeItemSelect: ignored while empty (phase 0); the item and whether it already holds merged options are
    /// kept, phase 2, RequestSelection (mode 1).</summary>
    public void SelectItem(long uid)
    {
        if (Phase == 0) return;
        mergeSent = false;
        pickedTile = -1;
        ItemUid = uid;
        if (Find(uid) is { } found) Special = HasMergedOptions(found);     // not found: m_bSpecial is kept
        SetPhase(2);
        Send(ItemMergeRequest.Selection(uid));
    }

    /// <summary>onMaterialItemSelect: the material is kept, phase 3, RequestPreview (mode 2).</summary>
    public void SelectMaterial(long uid)
    {
        mergeSent = false;
        MaterialUid = uid;
        SetPhase(3);
        Send(ItemMergeRequest.Preview(ItemUid, uid));
    }

    /// <summary>CheckMerge: 3 no item, 4 no material, 2 meso short, 1 an ingredient short (counted by tag when it has one, else
    /// by item id), else 0.</summary>
    public int CheckMerge() => CheckMerge(ItemUid, MaterialUid);

    int CheckMerge(long itemUid, long materialUid)
    {
        if (Find(itemUid) == null) return CheckNoItem;
        if ((FindBag ?? Find)(materialUid) == null) return CheckNoMaterial;
        if (Meso() < Proxy.Meso) return CheckLackMeso;
        foreach (var ing in Proxy.Ingredients)
            if (Have(ing) < ing.C) return CheckLackMaterial;
        return CheckOk;
    }

    int Have(MergeIngredient ing)
    {
        int tag = ItemTags.FromWire(ing.B, IsGms2);
        return tag != 0 ? CountByTag(tag) : CountById(ing.A);
    }

    /// <summary>onMerge: a refused check is its notice; an item that already holds merged options asks first (the warn box,
    /// phase 4; its first button merges), else the merge is sent (mode 3) and the phase is 5. The GMS2 client (@0x140da2d40) keeps the
    /// two uids in the box, so its answer merges what was asked about, not what is picked by then.</summary>
    public void ClickMerge() => ClickMerge(ItemUid, MaterialUid);

    void ClickMerge(long itemUid, long materialUid)
    {
        if (mergeSent) return;
        int err = CheckMerge(itemUid, materialUid);
        if (err != CheckOk) { ShowMergeError(err); return; }
        if (HasMergedOptions(Find(itemUid)))
        {
            var box = MessageBoxQueue.Create(WarnBoxType, T("s_item_merge_option_warn"), null, "");
            box.Callback = ConfirmMerge;
            if (IsGms2) { box.Append(itemUid); box.Append(materialUid); }
            box.EnterAllowed = false;   // FUN_141a024a0(0), uiitemmergeoptiondialog.cpp:548
            question = box;
            ShowData(box);
            SetPhase(4);
            return;
        }
        RequestMerge(itemUid, materialUid);
    }

    bool ConfirmMerge(int button, MessageBoxData box)
    {
        if (box != question) return true;
        if (button != 0) { refused = Phase == 4; PickFirst(); }
        else if (!closing) RequestMerge(IsGms2 ? box.ArgLong(0, 0) : ItemUid, IsGms2 ? box.ArgLong(1, 0) : MaterialUid);
        return true;
    }

    void RequestMerge(long item, long material)
    {
        if (mergeSent) return;
        mergeSent = true;
        question = null;
        Send(ItemMergeRequest.Merge(item, material));
        SetPhase(5);
    }

    /// <summary>RequestResultTalk.</summary>
    public ItemMergeResultTalkRequest ResultTalk() => new(TalkActive(), TalkNpcId(), TalkConstant, (short)TalkId);

    /// <summary>onResetDialog (uiitemmergeoptiondialog.cpp:565): the bags rebuilt, the button's price written again, phase 1. The
    /// last preview stays, so the Korean button keeps its price until the next one; the global one goes back to 0.</summary>
    public void ResetDialog()
    {
        mergeSent = false;
        ResetMergeItems();
        ShowMergePrice(false);
        SetPhase(1);
        PickFirst();
    }

    // ---- the bags ----------------------------------------------------------------------------------------------------

    /// <summary>CompareMergeItems' rank: equipped (not in the bag) 16, merged options 8, plus the rarity; higher first.</summary>
    static int SortRank(Item item, bool equipped) => (equipped ? 16 : 0) | (HasMergedOptions(item) ? 8 : 0) | item.Rarity;

    /// <summary>ResetMergeItems: the fusionable bag items and the equipped ones, sorted by rank, bound under the merge bag.</summary>
    public void ResetMergeItems()
    {
        var all = new List<(Item item, int rank)>();
        foreach (var i in BagItems()) if (Fusionable(i)) all.Add((i, SortRank(i, false)));
        foreach (var i in EquippedItems()) if (Fusionable(i)) all.Add((i, SortRank(i, true)));
        mergeItems.Clear();
        mergeItems.AddRange(all.OrderByDescending(a => a.rank).Select(a => a.item));
        BindBag(MergeBag, "m_itemBag", mergeItems.Count);
    }

    /// <summary>RefreshMaterialBag (@0x1419d0ba0, :779): the material uids of mode 1 as the server sent them (m_items190), with no
    /// fusionable test and no sort: the crystals are not fusionable themselves. A uid no longer in the inventory is skipped.</summary>
    public void RefreshMaterialBag()
    {
        materialItems.Clear();
        foreach (long uid in materials)
            if (Find(uid) is { } i) materialItems.Add(i);
        BindBag(MaterialBag, "m_ingredientBag", materialItems.Count);
    }

    /// <summary>ResetMergeItems (:631) and RefreshSelectedIngredient (:784): the bag id goes on the clip's "bag" tile list
    /// (FUN_140accef0), not on the m_itemBag / m_ingredientBag clip itself.</summary>
    void BindBag(string bag, string child, int count)
    {
        if (Host?.Entity == null || closing) return;
        if (Host.Child(child) is { } c && Host.Child("bag", c) is { } list) Host.Set(list, "bagId", bag);
        for (int i = 0; i < count; i++) Host.Push(SlotName(bag, i));
    }

    /// <summary>A click on the bag tile of the uid as the player clicks it: the tile's ButtonEvent.CLICK, which the tile list turns
    /// into ITEM_CLICK for the movie's onSelectItem / onSelectIngredient (data.itemGUID). False with no such tile.</summary>
    public bool ClickBagTile(long uid, bool material)
    {
        if (Host?.Entity == null || closing || Host.Child(material ? "m_ingredientBag" : "m_itemBag") is not { } c
            || Host.Child("bag", c) is not { } list) return false;
        var cls = Host.RT.GetClass("scaleform.clik.events.ButtonEvent");
        string id = UidText(uid);
        int count = (material ? materialItems : mergeItems).Count;
        for (int i = 0; i < count; i++)
        {
            var r = Host.Invoke(list, "getRendererAt", i);
            if (Rt.IsNullish(r) || Host.Get(r, "data") is not { } data || Rt.IsNullish(data) || Rt.ToString(Host.Get(data, "itemGUID")) != id) continue;
            Host.Invoke(r, "dispatchEvent", Host.RT.Construct(cls, new object[] { Host.Get(cls, "CLICK"), true, false, 0, 0, false, false }));
            return true;
        }
        return false;
    }

    public static string SlotName(string bag, int i) => bag + "." + i.ToString(CultureInfo.InvariantCulture);

    bool ParseSlot(string name, out List<Item> list, out int index)
    {
        list = null; index = -1;
        foreach (var (bag, l) in new[] { (MergeBag, mergeItems), (MaterialBag, materialItems) })
        {
            if (!name.StartsWith(bag + ".", StringComparison.Ordinal)) continue;
            list = l;
            return int.TryParse(name.AsSpan(bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index) && index < l.Count;
        }
        return false;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag)
    {
        if (bag == MergeBag) return Enumerable.Range(0, mergeItems.Count).Select(i => SlotName(bag, i));
        if (bag == MaterialBag) return Enumerable.Range(0, materialItems.Count).Select(i => SlotName(bag, i));
        return Array.Empty<string>();
    }

    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out var list, out int i) || Model == null) return base.GetBinding(name);
        var slot = new List<(string, object)>();
        if (!ItemSlot.Build(slot, list[i], Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources)) return null;
        slot.Add(("mergeStep", HasMergedOptions(list[i])));   // FusionSlotBag::FUN_14123a650: HasGroup4Options
        return Host.Obj(slot.ToArray());
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out var list, out int i)) return base.GetSlotTooltip(name);
        if (Host?.Entity is { } entity && Rt.ToBoolean(Host.Get(entity, "m_merging"))) return new AsTooltip();   // CanShowTooltip (:1074-1080), the slots' check (fusionslotbag.cpp:125)
        var tip = new ItemTooltip(Model, TooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(list[i]) ? tip.Data : new AsTooltip();
    }

    /// <summary>
    /// vfunc_45 (uiitemmergeoptiondialog.cpp:448), after UIObject's: "getTooltipByGUID" (the uid text, FUN_141b71960) is
    /// FUN_1409e0d40 of FindMergeItem(uid), "getTooltipByID" (id, rank) is FUN_1409e1770, both ASTooltip(player, 0x20, 2).
    /// </summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (string.Equals(name, "getTooltipByGUID", StringComparison.OrdinalIgnoreCase))
        {
            long uid = args is { Length: > 0 } && long.TryParse(Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var u) ? u : 0;
            var tip = new ItemTooltip(Model, TooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return Find(uid) is { } item && tip.Fill(item) ? tip.Data : null;
        }
        if (string.Equals(name, "getTooltipByID", StringComparison.OrdinalIgnoreCase))
        {
            int id = args is { Length: > 0 } ? (int)Rt.ToUint32(args[0]) : 0;
            int rank = args is { Length: > 1 } ? (int)Rt.ToUint32(args[1]) : 0;
            return ItemTooltip.ById(Model, TooltipFlags, id, rank);
        }
        return base.GetUserData(name, args);
    }

    /// <summary>vfunc_45's "isMergeable": true.</summary>
    public override object GetUserValue(string name, object[] args)
        => string.Equals(name, "isMergeable", StringComparison.OrdinalIgnoreCase) ? true : base.GetUserValue(name, args);

    // ---- the shown pieces --------------------------------------------------------------------------------------------

    static string UidText(long uid) => uid.ToString(CultureInfo.InvariantCulture);

    /// <summary>RefreshSelectedIngredient: setIngredient {iconPath, itemGrade, index (in the material uids), itemGUID}.</summary>
    void RefreshSelectedIngredient()
    {
        if (Host?.Entity == null || (FindBag ?? Find)(MaterialUid) is not { } mat) return;
        Host.Invoke(Host.Entity, "setIngredient", Host.Obj(("iconPath", mat.IconPath ?? ""), ("itemGrade", mat.Rarity),
            ("index", materials.IndexOf(MaterialUid)), ("itemGUID", UidText(MaterialUid))));
    }

    /// <summary>The rank of an item id (the table's rank).</summary>
    int RankOfId(int id) => Model?.Tables.Items.Get(id)?.Rank ?? 0;

    /// <summary>The window's item events, from its load until it goes (the dispatcher, uiitemmergeoptiondialog.cpp:406, :426): an item
    /// that came into the bag (vfunc_2 @0x1419ce4f0) or changed there (vfunc_4 @0x1419ce5b0) counts the ingredients again while the
    /// picked item is held. An item that left does nothing (vfunc_3 @0x1419ce590 is empty).</summary>
    public void OnBagItemAddedOrUpdated()
    {
        if (!IsClosed && Find(ItemUid) != null) ApplyMergeItem();
    }

    /// <summary>ApplyMergeItem: a row per proxy ingredient (icon, grade, "have / need" in the enable or disable text, id), the
    /// list "ingredient&lt;n&gt;" and "ready" (false when any is short); setStaticIngredient. An ingredient without item data has
    /// no row and does not count for "ready" (uiitemmergeoptiondialog.cpp:669); the others keep their numbers.</summary>
    public void ApplyMergeItem()
    {
        if (Host?.Entity == null) return;
        bool ready = true;
        var args = new List<(string, object)>();
        for (int i = 0; i < Proxy.Ingredients.Length; i++)
        {
            var ing = Proxy.Ingredients[i];
            int tag = ItemTags.FromWire(ing.B, IsGms2);
            int itemId = ing.A != 0 ? ing.A : Model?.Tables.Items.TagItemId(tag) ?? 0;   // CIngredientInfo::GetItemId (@0x14026b500)
            if (Model?.Tables.Items.Get(itemId) is not { } data) continue;
            int have = Have(ing);
            bool enough = have >= ing.C;
            if (!enough) ready = false;
            string text = ClientFormat.Format(T(enough ? "s_item_merge_option_material_count_enable" : "s_item_merge_option_material_count_disable"), have, ing.C);
            args.Add(("ingredient" + (i + 1).ToString(CultureInfo.InvariantCulture),
                Host.Obj(("iconPath", data.IconPath), ("itemGrade", RankOfId(itemId)), ("itemCount", text), ("itemID", itemId))));
        }
        args.Add(("ready", ready));
        Host.Invoke(Host.Entity, "setStaticIngredient", Host.Obj(args.ToArray()));
    }

    /// <summary>The fixed order of the option preview, the constructor's table (uiitemmergeoptiondialog.cpp:319-367) as
    /// (stat type, special) pairs; -1 stat is a special option.</summary>
    static readonly (int stat, int special)[] OrderTable =
    {
        (4,0),(7,0),(10,0),(0,0),(1,0),(2,0),(3,0),(14,0),(27,0),(29,0),(23,0),(24,0),(31,0),(-1,26),(-1,27),(15,0),(17,0),(18,0),
        (-1,24),(-1,25),(-1,19),(-1,18),(-1,23),(-1,22),(-1,20),(-1,21),(-1,12),(-1,7),(-1,16),(13,0),(-1,35),(-1,54),(20,0),(25,0),
        (26,0),(16,0),(19,0),(-1,37),(-1,38),(-1,29),(-1,28),(-1,33),(-1,32),(-1,30),(-1,31),(-1,34),(-1,36),(5,0),(-1,55),
    };
    static readonly Dictionary<(int, int), int> OptionOrder = BuildOrder();

    static Dictionary<(int, int), int> BuildOrder()
    {
        var d = new Dictionary<(int, int), int>();
        for (int i = 0; i < OrderTable.Length; i++) d[OrderTable[i]] = i;
        return d;
    }

    /// <summary>OptionLess: by the fixed order, an option not in it last; two of those by their names.</summary>
    public static int CompareOptions((int stat, int special) a, (int stat, int special) b, Func<(int stat, int special), string> name)
    {
        int la = OptionOrder.TryGetValue(a, out int x) ? x : int.MaxValue;
        int lb = OptionOrder.TryGetValue(b, out int y) ? y : int.MaxValue;
        if (la == int.MaxValue && lb == int.MaxValue) return string.CompareOrdinal(name(a), name(b));
        return la.CompareTo(lb);
    }

    /// <summary>OptionLess::GetName: the stat's common text, else the special's name.</summary>
    string OptionName((int stat, int special) o) =>
        o.stat != -1 ? Model.Tables.StatName(o.stat) : o.special != 0 ? Model.Tables.SpecialAbilityName(o.special) : "";

    static string RatePercent(float rate) => ClientFormat.Format("{0:0.1f}", rate * 100.0f) + "%";

    string StatValue(int stat, int v) => Model.Tables.ItemOptions.IsStatRate(stat) ? RatePercent(v / 1000.0f) : v.ToString(CultureInfo.InvariantCulture);
    string SpecialValue(int sp, int v) => Model.Tables.ItemOptions.IsSpecialRate(sp) ? RatePercent(v / 1000.0f) : v.ToString(CultureInfo.InvariantCulture);

    ItemTooltip Tip => new(Model, 0);

    /// <summary>CItem::FUN_140528160 (selectOption :905, setResult :917): the item's full name (enchant, own design, pet) in its rarity's
    /// colour.</summary>
    internal string ColoredName(Item item) => item == null || Model == null ? ""
        : $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{ItemTooltip.FormatName(Model.Tables, item)}</FONT>";

    /// <summary>FUN_1409e0bf0 / FUN_1409e0970 (:874-877; FUN_140631600 in GetCurrentOption :1104): the value in the stat's own value text,
    /// as the item tooltip writes it.</summary>
    internal string StatOptionText(int stat, int value) => Tip.StatValue(stat, value);
    /// <summary>A skill level-up tier (IsSkillLevelUpTier) shows GetSATypeName alone (FUN_1419d1490, uiitemmergeoptiondialog.cpp:880;
    /// GetCurrentOption, :1116); another special its value in its own value text (:884-894, FUN_140631830 :1118).</summary>
    internal string SpecialOptionText(int sp, int value) => Ms2.Ui.Skills.SkillTierOptionTable.IsTierAbility(sp) ? Model.Tables.SpecialAbilityName(sp)
        : Tip.SpecialValue(sp, value, null);

    /// <summary>GetCurrentOption: the item's first valued group 4 stat, else its first valued special; "" without one.</summary>
    internal string CurrentOptionText(Item item) => OptionTextForGroup(item, 4);

    string OptionTextForGroup(Item item, int group)
    {
        var o = item?.Record?.Options;
        if (o == null || Model == null || group >= o.Stat.Length) return "";
        foreach (var (stat, special, v) in ItemOptionReader.Group(o, group))
            return stat == -1 && Ms2.Ui.Skills.SkillTierOptionTable.IsTierAbility(special) ? Model.Tables.SpecialAbilityName(special)
                : Tip.OptionText(stat, special, v, null);
        return "";
    }

    /// <summary>ShowOptionPreview: the normal and the special ranges in one list sorted by <see cref="CompareOptions"/>, one line each as
    /// "name min~max" in the current-option wrapper, joined with newlines; KMS setOptionPreview {title, options},
    /// GMS2 (@0x140da4610) setOptionPreview {currentGrade, stepN, optionN} using flat Min~Max or RateMin~RateMax.</summary>
    public void ShowOptionPreview()
    {
        if (Host?.Entity == null || Model == null) return;
        string options = PreviewText();
        if (IsGms2)
        {
            int step = Proxy.Step > 0 ? Proxy.Step : 1;
            string s = step.ToString(CultureInfo.InvariantCulture);
            Host.Invoke(Host.Entity, "setOptionPreview", Host.Obj(
                ("currentGrade", step),
                ("step" + s, ClientFormat.Format(T("s_item_merge_option_grade_current"), step)),
                ("option" + s, options)));
        }
        else Host.Invoke(Host.Entity, "setOptionPreview", Host.Obj(("title", T("s_item_merge_option_grade_current")), ("options", options)));
    }

    /// <summary>The preview's lines, joined with newlines.</summary>
    internal string PreviewText()
    {
        // one list of both kinds, then one sort (:688-701)
        var rows = Proxy.Normal.Select(r => (key: ((int)r.Key, 0), r))
            .Concat(Proxy.Special.Select(r => (key: (-1, (int)r.Key), r))).ToList();
        rows.Sort((a, b) => CompareOptions(a.key, b.key, OptionName));
        var built = new List<string>(rows.Count);
        foreach (var row in rows)
        {
            bool special = row.key.Item1 == -1;
            string min, max;
            if (IsGms2)
            {
                if (row.r.Min <= row.r.Max && (row.r.Min != 0 || row.r.Max != 0))
                {
                    min = row.r.Min.ToString(CultureInfo.InvariantCulture);
                    max = row.r.Max.ToString(CultureInfo.InvariantCulture);
                }
                else if (row.r.RateMin <= row.r.RateMax && (row.r.RateMin != 0f || row.r.RateMax != 0f))
                {
                    min = RatePercent(row.r.RateMin);
                    max = RatePercent(row.r.RateMax);
                }
                else continue;
            }
            else
            {
                min = special ? SpecialValue(row.key.Item2, row.r.Min) : StatValue(row.key.Item1, row.r.Min);
                max = special ? SpecialValue(row.key.Item2, row.r.Max) : StatValue(row.key.Item1, row.r.Max);
            }
            string line = ClientFormat.Format("{0} {1}~{2}", OptionName(row.key), min, max);
            built.Add(ClientFormat.Format(T("s_item_merge_option_current"), line));
        }
        return string.Join("\n", built);
    }

    /// <summary>ShowMergePrice (uiitemmergeoptiondialog.cpp:794): the merge button's label is the meso cost text. ASButton::FUN_1422cdfb0
    /// (asbutton.cpp:68) sets the button's "label" member; the button has no setLabel method. Without an item the
    /// global client writes 0 (@0x140da5940 in its exe), the Korean one the last preview's price.</summary>
    public void ShowMergePrice(bool hasItem)
    {
        if (Host?.Entity == null) return;
        if (Host.Child("m_merge") is { } b)
            Host.Set(b, "label", ClientFormat.Format(T("s_item_merge_option_consume_meso"), (IsGms2 && !hasItem ? 0 : Proxy.Meso).ToString("N0", CultureInfo.InvariantCulture)));
    }
}
