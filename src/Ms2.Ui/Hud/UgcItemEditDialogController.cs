using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>CUGCDesignData's fields the dialog reads: the design's item, its grade, its price type, the sale price and the sale tag.</summary>
public sealed record UgcDesignInfo(int ItemId, int ItemGrade, int PriceType, long SalePrice, bool Visible = true, long Price = 0,
    int Category = 0, int DpOrder = 0, int SaleTag = 0);

/// <summary>One category of the dialog's category drop down (ShopCategoryTable's SortTabInfo): label, id and whether it sorts by gender.</summary>
public sealed record UgcCategory(string Label, int Id, bool SortGender);

/// <summary>
/// CUgcViewerEquip / CUgcViewerCube / CUgcViewerRidee (ugcviewerequip.cpp), the viewer AttachViewer (uiugcitemeditdialog.cpp:1457) puts
/// on the upload for the item kinds 1, 2 and 7: the item the avatar wears, previewed with the picked image. The avatar side (the
/// picked image painted on the shown model) is the host's <see cref="ShowOnAvatar"/> hook.
/// </summary>
public sealed class UgcItemViewer : IUgcViewer
{
    readonly UgcManager manager;
    public UgcItemViewer(UgcManager manager, int kind, int itemId, long itemUid)
    {
        this.manager = manager; Kind = kind; ItemId = itemId; ItemUid = itemUid;
    }

    public int Kind { get; }
    public int ItemId { get; }
    public long ItemUid { get; private set; }
    /// <summary>CUgcItemProxy fields filled by CUgcManager::SendItemUpload (@0x141881b90, ugcmanager_4.cpp:1141-1148).</summary>
    public int Count { get; set; }
    public string Name { get; set; } = "";
    public byte Rarity { get; set; } = 1;
    public long Price { get; set; }
    public int Flags { get; set; }
    /// <summary>The host's avatar side of the preview; its false is a refused preview.</summary>
    public Func<UgcUploadFile, bool> ShowOnAvatar = _ => true;
    public Action RestoreAvatar;
    public bool Refreshed { get; private set; }

    public bool HasContent => ItemId != 0;
    /// <summary>CUgcViewerEquip / Cube / Ridee::vfunc_10 (@0x1418a7100, @0x1418a7110, @0x1418a7150): the item template id.</summary>
    public long Value => (uint)ItemId;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (ctrl == null || file == null || !manager.Files.Exists(file.Path)) return false;
        if (!ShowOnAvatar(file)) return false;
        ctrl.File = file;
        return true;
    }

    public void Restore() => RestoreAvatar?.Invoke();
    public void MarkRefreshed() => Refreshed = true;
    /// <summary>CUgcViewerEquip/Cube/Ridee::vfunc_12 (@0x14189f700/@0x1418a00e0, ugcviewerequip.cpp:351,483,1144):
    /// updates m_item.m_itemUid and m_icon.m_itemUid when OnItemLookChanged arrives.</summary>
    public void SetItemUid(long itemUid) => ItemUid = itemUid;
}

/// <summary>
/// UIUGCItemEditDialog (ms2/client/ms2/uiugcitemeditdialog.cpp; UI id 0x4e69), the C++ side of uiugcitemeditdialog: the item design
/// dialog. A design (equip, cube or mount) is picked from a category and gender list, a local image from the upload folder is painted on
/// it, a name and a count are typed, and Make asks the price and sends the upload.
/// <list type="bullet">
/// <item>OnLoadComplete (@0x141b3bd60): initData (the model radios, the category and gender lists, the name limits), the design list.</item>
/// <item>OnClickMake (@0x141b43c60): checks, then the meso or meret price box; its yes sends the upload (FUN_141b40300 @0x141b40300).</item>
/// <item>The image calls go to the upload manager exactly as the profile picker's do; the answer (<see cref="OnMakeResult"/>) closes on
/// an error and asks the item's name on success.</item>
/// </list>
/// The shown model's turn and zoom (<see cref="Avatar"/>) take the movie's OnAvatar* calls; each model faces SetAvatarAngle's start angle
/// when it loads (<see cref="OnAvatarLoaded"/>), and the local player's model wears the picked design (<see cref="DressPc"/>); the movie's
/// render target is loaded once a model is made (LoadRenderTarget @0x141b3cd10). The host's preview holds all five models (0 and 2 the
/// default bodies, 3 the cube, 4 the mount), paints the picked image on the shown model and renders the thumbnail capture; a picked
/// design switches the model (FUN_141b3fb60's ChangeModel @0x141b42b20 by GetModelIndexForItem) and a cleared one goes back to model 1.
/// STILL-OPEN: the screenshot (SaveScreenshot has no host), the voucher box's layout (FUN_140d74b20).
/// Openers: the inventory's double click on a cube texture item (invenslot.cpp:788-795, the host's InventoryController.OpenUgcItemEdit)
/// the game menu's design button (FUN_14193bbe0, uigamemenudialog.cpp:1881, the host's ToggleUgcDesign with the terms box 0x1e) and the
/// cube palette's edit (uiugccubepalettedialog.cpp:1912-1943) and blueprint item use with ugc uid 0 (itemfunctiondispatch.cpp:999-1001, InventoryController.OpenBlueprintCreate) are wired. STILL-OPEN openers: the message box answer FUN_1419fb630 (uimessagebox.cpp:1266; no caller in the recovered source).
/// <see cref="ShowRenameBox"/> is called by CUgcManager::OnItemLookChanged (UGC modes 0xd-0xf, ugcmanager_4.cpp:3665-3667) through the
/// host, and the upload's 0x7c answer clears the typed name (<see cref="ClearItemName"/>, ugcmanager_4.cpp:3825). The make result
/// (<see cref="OnMakeResult"/>) arrives through UgcManager.ShowUploadResult.
/// </summary>
public sealed class UgcItemEditDialogController : UiController, IMessageBoxListener
{
    public UgcItemEditDialogController(UgcManager manager) { Manager = manager; }

    public UgcManager Manager { get; }

    public override string Movie => "uiugcitemeditdialog";
    protected override bool TweenEnabled => true;   // UIUGCItemEditDialog ctor: SetTweenEnabled(1) (uiugcitemeditdialog.cpp:246)
    protected override string EntityMethod => "initData";
    public override string TypeName => "UGCItemEditDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiugcitemeditdialog.cpp:247)

    /// <summary>vfunc_48: the dialog's UI id.</summary>
    public int DialogId => UgcManager.EquipDialogId;

    // ---- host-set parts -----------------------------------------------------------------------------------------------
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>ShowTermsMessageBoxWithCallback (bit, title, text, callback): the price boxes' terms box.</summary>
    public Func<int, string, string, Func<int, MessageBoxData, bool>, MessageBoxData> ShowTermsBox = MessageBoxQueue.ShowTermsWithCallback;
    /// <summary>FUN_140d74b20 (bit, title, coupon label, text, callback): the terms box with the voucher check box.</summary>
    public Func<int, string, string, string, Func<int, MessageBoxData, bool>, MessageBoxData> ShowVoucherBox = MessageBoxQueue.ShowTermsCouponWithCallback;
    /// <summary>CUGCDesignTable::GetData(item id): null for an unknown design.</summary>
    public Func<int, UgcDesignInfo> Design = _ => null;
    /// <summary>The visible designs (CUGCDesignTable's map).</summary>
    public Func<IEnumerable<UgcDesignInfo>> Designs = () => Array.Empty<UgcDesignInfo>();
    /// <summary>GetContentKind (@0x141b432f0): 1 an equip, 2 an install item, 7 a ride item, 0 else.</summary>
    public Func<int, int> ContentKind = _ => 0;
    /// <summary>The category drop down (m_tabs).</summary>
    public Func<IReadOnlyList<UgcCategory>> Categories = () => Array.Empty<UgcCategory>();
    /// <summary>The local player's gender (0 male, 1 female), -1 without a local player.</summary>
    public Func<int> Gender = () => -1;
    /// <summary>PC::GetJobGroupId() for GetModelIndexForItem (@0x141b42b20, uiugcitemeditdialog.cpp:1569); null skips job check.</summary>
    public Func<int> JobGroup;
    /// <summary>Captures (left, top, right, bottom) of the dialog render target to <paramref name="path"/> (SaveRenderTargetImage
    /// @0x14186c770, ugcmanager_1.cpp:950); returns true on success.</summary>
    public Func<int, int, int, int, string, bool> CaptureRenderTarget;
    /// <summary>Paints the picked UGC image file onto the active preview model (UgcItemViewer.ShowOnAvatar).</summary>
    public Func<UgcUploadFile, bool> PreviewTexture;
    /// <summary>Restores the active preview model's original texture (UgcItemViewer.RestoreAvatar).</summary>
    public Action RestoreTexture;
    /// <summary>CGameRule::GetSaleUgcDesignRate (@0x14047bab0): the largest rate (out of 10000) of the running design sale events.</summary>
    public Func<uint> SaleRate = () => 0;
    /// <summary>CBanTextChecker::FUN_140225630: the message of a banned name, null when the name passes.</summary>
    public Func<string, string> BanText = _ => null;
    /// <summary>The inventory tab of an item id (0..14), -1 for none (FUN_140ebcc20's tab of the design item).</summary>
    public Func<int, int> ItemTab = _ => -1;
    /// <summary>FUN_141b461b0 / FUN_141b462a0: the terms box agreement bit set before a make send.</summary>
    public Action<int> AgreeTerms = MessageBoxQueue.Agree;
    /// <summary>The empty slots of an inventory tab.</summary>
    public Func<int, int> EmptySlotCount = _ => int.MaxValue;
    /// <summary>The shown name of an inventory tab (box 0xa01's argument).</summary>
    public Func<int, string> InventoryTabName = _ => "";
    /// <summary>The first voucher item of the player (tag 5): its name, null without one.</summary>
    public Func<string> Voucher = () => null;
    /// <summary>The vouchers of the player (GetItemCountByTag(5)).</summary>
    public Func<int> VoucherCount = () => 0;
    /// <summary>FUN_1418ff110(price type, price, true) replaced; null checks the local player's money (<see cref="CanPay"/>).</summary>
    public Func<int, long, bool> HasFunds;
    /// <summary>ShowLackCurrencyMessage(price type, ..., nOpt 1 for merat) (uicommon.cpp:1068): the host's notice of a shortfall.</summary>
    public Action<int> LackCurrency;
    /// <summary>SendItemUpload (kind, count, name, price, meret flag): 1 sent, 0 refused.</summary>
    public Func<int, int, string, long, int, int> SendItemUpload = (_, _, _, _, _) => 0;
    /// <summary>The screenshot mode (FUN_140d86260 vfunc_2 is 1) and SaveScreenshot(kind).</summary>
    public Func<bool> ScreenshotMode = () => false;
    public Action<int> SaveScreenshot;
    /// <summary>s_strPCMakeUgcItem (uiugcitemeditdialog.cpp:57), a table/systemsound.xml key.</summary>
    public const string MakeSound = "PC_make_ugcItem";
    /// <summary>PlaySystemSound(<see cref="MakeSound"/>) after a sent upload.</summary>
    public Action MadeSound;
    /// <summary>CGuideManager::AddTrigger(type, 0, 0): 11 after a sent upload.</summary>
    public Action<Ms2.Ui.Guide.GuideTrigger> AddGuideTrigger;
    /// <summary>ShowSystemNotice(text).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The model radio changed (OnChangeModel): the avatar side.</summary>
    public Action<int> ModelChanged;
    /// <summary>The models 0..2 are UIAvatarPC (CreateAvatar @0x141b3da90): its OnAvatarSkinColor (the two colours) and
    /// OnAvatarClickPose (SetPose) go to the host's avatar.</summary>
    public Action<string, object[]> PcAvatarEvent;
    /// <summary>A design was picked (FUN_141b3fb60): the avatar wears it; 0 when the design is cleared (SetItem(0)).</summary>
    public Action<int> ItemWorn;
    /// <summary>m_spEditItem (SetEditItem @0x141b463b0): the item being edited, as the opener hands it over: the bag's
    /// (invenslot.cpp:793) or one made from a furniture list row, which is in no bag (uiugccubepalettedialog.cpp:1931-1943); null for
    /// a new design.</summary>
    public Ms2.Ui.Items.Item EditItem;

    // ---- state ------------------------------------------------------------------------------------------------------------
    /// <summary>m_nKind: the content kind of the picked design (0 none).</summary>
    public int Kind { get; private set; }
    /// <summary>m_nImage: the picked image (-1 none).</summary>
    public int Image { get; private set; } = -1;
    /// <summary>m_nModel: the model radio (-1 none).</summary>
    public int ModelIndex { get; private set; } = -1;
    /// <summary>
    /// m_spAvatar: the turn and zoom of the shown model's avatar (UIAvatarBase::vfunc_27's mouse handling), which the movie's
    /// OnAvatar* calls drive; null before a model is picked and after the close (ReleaseAvatars @0x141b3e370).
    /// CreateAvatar sets every model's avatar locked (SetLocked(1)): the left drag moves the model
    /// (<see cref="AvatarControl.Locked"/>), the right one turns it.
    /// </summary>
    public AvatarControl Avatar { get; private set; }
    /// <summary>The model slot of <see cref="Avatar"/> (-1 none): the avatar's class, UIAvatarPC for 0..2, follows the shown
    /// avatar, not m_nModel (an out-of-range model keeps the shown avatar, OnChangeModel @0x141b434c0).</summary>
    int avatarModel = -1;
    /// <summary>UIAvatarPC::vfunc_1's CLimitCharRotate (uiugcitemeditdialog.cpp:2551); null: no limit.</summary>
    public AvatarRotateLimit RotateLimit;
    /// <summary>m_avatars: one avatar per model radio (CreateAvatar @0x141b3da90), each keeping its own turn.</summary>
    readonly AvatarControl[] avatars = new AvatarControl[5];
    /// <summary>m_spItem: the picked design's item id (0 none) and its uid.</summary>
    public int ItemId { get; private set; }
    public long ItemUid { get; private set; }
    /// <summary>m_nCapture / m_kCapture: capture state machine (0 idle, 1 requested, 2 wait-frame -> SaveCapture; UpdateCapture
    /// @0x141b41cd0, uiugcitemeditdialog.cpp:1380).</summary>
    int captureState;
    public bool Capturing => captureState != 0;
    public (int Left, int Right, int Top, int Bottom) CaptureRect { get; private set; }
    /// <summary>m_nImagesPerPage: the movie's imageListCountPerPage.</summary>
    public int ImagesPerPage { get; private set; }
    /// <summary>m_nDirty: bit 2 the design list needs updateDesignData.</summary>
    public int Dirty;
    /// <summary>m_bEventSale: a design sale event ran when the list was built (BuildDesignItems) or changed (OnGameEventChanged).</summary>
    public bool EventSale;
    /// <summary>m_spMadeItem: the made item while the rename box is up.</summary>
    public Ms2.Ui.Items.Item MadeItem { get; private set; }
    static long uidSeed;

    string ByKey(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>vfunc_73 (@0x141b3bca0, uiugcitemeditdialog.cpp:266-277): OpenEquipUpload; an edited item's uid goes to the upload's
    /// m_itemUid, the first number of the upload request (SendUGCMode1 @0x141883170, ugcmanager_4.cpp:1441-1456).</summary>
    public bool Open()
    {
        if (!Manager.OpenEquipUpload()) return false;
        if (EditItem != null && Manager.Current is { } up) up.ItemUid = EditItem.Uid;
        return true;
    }

    /// <summary>
    /// OnLoadComplete (@0x141b3bd60): initData with the model radios (BuildModelRadios @0x141b40880: five, those up to the player's
    /// own model visible, the action list on 0..2 and the skin colours on 0 and 2), the category and gender lists
    /// (FUN_141b41090), the default text size (0xb0) and the name limits; imageListCountPerPage from the answer; the design list.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindWebGuideButton("m_webGuideButton");        // FUN_1419260d0(name, 0), uiugcitemeditdialog.cpp:284
        BindWebGuideButton("m_webGuideButton2", 2);    // FUN_1419260d0(name, 2), :285
        var radios = new List<object>();
        for (int i = 0; i < 5; i++)
        {
            bool mine = i <= 1, action = i <= 2;
            radios.Add(new Dictionary<string, object>
            {
                ["visible"] = mine, ["modelIndex"] = i, ["showRadioSelect"] = mine,
                ["showSkinColorList"] = action && i != 1, ["showActionList"] = action,
            });
        }
        var cats = Categories().Select(c => (object)new Dictionary<string, object> { ["label"] = c.Label, ["id"] = c.Id, ["sortGender"] = c.SortGender }).ToList();
        int myGender = Gender();
        // Flash keys, "$" included as the client writes them (uiugcitemeditdialog.cpp:1276-1278)
        var genders = new[] { (3, "$s_meratmarket_radio_filter_gender_all"), (1, "$s_meratmarket_radio_filter_gender_male"), (2, "$s_meratmarket_radio_filter_gender_female") };
        int selected = 0;
        var genderRows = new List<object>();
        for (int i = 0; i < genders.Length; i++)
        {
            genderRows.Add(new Dictionary<string, object> { ["label"] = genders[i].Item2, ["gender"] = genders[i].Item1 });
            if (EditItem == null && myGender >= 0 && genders[i].Item1 == myGender + 1) selected = i;
        }
        int min = Model.Tables.UgcNameLengthMin, max = Model.Tables.UgcNameLengthMax;
        var data = new Dictionary<string, object>
        {
            ["arrRadio"] = radios, ["radioSelectedIndex"] = 1, ["myModelRadioIndex"] = 1,
            ["dpCategory"] = DataProvider(cats), ["dpCategorySelectedIndex"] = 0,
            ["dpGender"] = DataProvider(genderRows), ["dpGenderSelectedIndex"] = selected,
            ["slotBindID"] = "ugcitemedit", ["defaultSize"] = 0xb0,
            ["ugcNameDefaultText"] = ClientFormat.Format(ByKey("s_ugc_itemedit_input_name"), min, max),
            ["ugcNameLengthMax"] = max,
            ["setDesignDataImpl"] = (Func<object[], object>)(a => { Host.RT.Guard("setDesignDataImpl", () => SetDesignData(a.Length > 0 ? a[0] : null)); return null; }),   // uiugcitemeditdialog.cpp:294
        };
        var ret = Host.Invoke(Host.Entity, "initData", (object)data);
        if (ret is AsObject root) ImagesPerPage = (int)Rt.ToNumber(Host.Get(root, "imageListCountPerPage"));
        BuildDesignItems();
    }

    /// <summary>FUN_1409adbe0 (uiugcitemeditdialog.cpp:1265, :1293): the list as a scaleform.clik.data.DataProvider member.</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>BuildDesignItems (@0x141b40c30, uiugcitemeditdialog.cpp:1199-1244): with an edited item only its own row (none when
    /// FillEditItemEntry refuses it), buildDesignItems(rows, -1, false), whose false turns the category and gender lists off; else
    /// the visible designs that FillDesignEntry accepts, buildDesignItems(rows): nothing only when the table is empty (:1222); a list
    /// with every design refused is still built, empty.</summary>
    void BuildDesignItems()
    {
        if (EditItem != null)
        {
            var own = FillEditItemEntry(EditItem) is { } edit ? new object[] { edit } : Array.Empty<object>();
            Host.Invoke(Host.Entity, "buildDesignItems", DataProvider(own), -1, false);
            return;
        }
        var designs = Designs().ToList();
        if (designs.Count == 0) return;
        EventSale = SaleRate() > 0;   // uiugcitemeditdialog.cpp:1224
        var rows = new List<object>();
        foreach (var d in designs)
            if (d.ItemId != 0 && d.Visible && FillDesignEntry(d) is { } row) rows.Add(row);
        Host.Invoke(Host.Entity, "buildDesignItems", DataProvider(rows));
    }

    /// <summary>
    /// FillDesignEntry (@0x141b3f3a0, uiugcitemeditdialog.cpp:948-970): null without item data or a slot (ASSlot::SetItemById at the
    /// design grade, count 1); else iconData, itemID, itemName (FUN_141811980(1, id)), slotMax 1, gender (FUN_140222b30 of the item's
    /// genderLimit), category and displayOrder, then SetDesignPrice (@0x141b3f960, uiugcitemeditdialog.cpp:1000-1016): only for a
    /// new design (no edit item), the list price grouped when it differs from the sale price (else ""), the sale price as the
    /// price text with its currency's icon (FUN_1418fec00), eventSale, then SetSaleTag(design saleTag, sale price, list price)
    /// (<see cref="Ms2.Ui.Shop.SaleTag.Set"/>).
    /// </summary>
    internal Dictionary<string, object> FillDesignEntry(UgcDesignInfo d)
    {
        var data = Model.Tables.Items.Get(d.ItemId);
        if (data == null) return null;
        var slot = new List<(string, object)>();
        if (!Ms2.Ui.Items.ItemSlot.BuildById(slot, d.ItemId, d.ItemGrade, 1, Model, Model.ItemSlotSources)) return null;
        var row = new Dictionary<string, object>
        {
            ["iconData"] = Host.Obj(slot.ToArray()), ["itemID"] = (uint)d.ItemId, ["itemName"] = Model.Tables.ItemName(d.ItemId),
            ["slotMax"] = 1, ["gender"] = GenderCode(data.GenderLimit), ["category"] = d.Category, ["displayOrder"] = d.DpOrder,
        };
        if (EditItem == null) SetDesignPrice(row, d);
        return row;
    }

    /// <summary>SetDesignPrice (@0x141b3f960, uiugcitemeditdialog.cpp:1000-1016): the price members of a design row.</summary>
    void SetDesignPrice(IDictionary<string, object> row, UgcDesignInfo d)
    {
        long sale = UnitPrice(d);
        row["price"] = d.Price != sale ? AchieveTexts.Group(d.Price) : "";
        row["salePrice"] = FormatPrice(Model, d.PriceType, sale);
        row["eventSale"] = EventSale;
        Ms2.Ui.Shop.SaleTag.Set(row, Model.Tables, d.SaleTag, sale, d.Price);
    }

    /// <summary>
    /// SetDesignDataImpl (@0x141b44e80, uiugcitemeditdialog.cpp:1936-1958), which the movie calls with a row's data before it draws the
    /// row: with a new design, a row whose eventSale is not the running one takes its price members again. The design list's
    /// updateDesignData after a sale came or went draws every shown row through it.
    /// </summary>
    internal void SetDesignData(object data)
    {
        if (Host?.Entity == null || EditItem != null || data is not AsObject row) return;
        if (Rt.ToBoolean(Host.Get(row, "eventSale")) == EventSale) return;
        int id = (int)Rt.ToNumber(Host.Get(row, "itemID"));
        if (id == 0 || Design(id) is not { } d) return;
        var price = new Dictionary<string, object>();
        SetDesignPrice(price, d);
        foreach (var (key, value) in price) Host.Set(row, key, value);
    }

    /// <summary>
    /// FillEditItemEntry (@0x141b3f690, uiugcitemeditdialog.cpp:973-999): null without an item, its data or a slot (SetItemById at the
    /// item's rarity, count 1); else iconData, itemID, itemName, slotMax the item's count, gender, category 0, displayOrder 1 and an
    /// empty salePrice.
    /// </summary>
    internal AsObject FillEditItemEntry(Ms2.Ui.Items.Item item)
    {
        if (item?.Data is not { } data) return null;
        var slot = new List<(string, object)>();
        if (!Ms2.Ui.Items.ItemSlot.BuildById(slot, data.Id, item.Rarity, 1, Model, Model.ItemSlotSources)) return null;
        return Host.Obj(("iconData", Host.Obj(slot.ToArray())), ("itemID", (uint)data.Id), ("itemName", Model.Tables.ItemName(data.Id)),
            ("slotMax", (int)item.Count), ("gender", GenderCode(data.GenderLimit)), ("category", 0), ("displayOrder", 1), ("salePrice", ""));
    }

    /// <summary>
    /// The per-unit price of a design (SetDesignPrice :1007, GetDesignPrice @0x141b43240 :1628): the sale price under the design
    /// sale rate, FUN_14088df20(rate, 10000, sale price) (<see cref="GameRuleSales.RemainingShare"/>).
    /// </summary>
    public long UnitPrice(UgcDesignInfo d) => GameRuleSales.RemainingShare(SaleRate(), 10000, d.SalePrice);

    /// <summary>
    /// OnGameEventChanged (@0x141b44d50, uiugcitemeditdialog.cpp:1918-1932): nothing while an item is edited; a change of a
    /// "SaleUgcDesign" event (the name as sent; the server table spells it so) with the movie loaded takes the rate again, and a
    /// sale that came or went flags the list for updateDesignData (m_nDirty |= 2).
    /// </summary>
    public void OnGameEventChanged(string eventName)
    {
        if (EditItem != null) return;
        if (eventName != "SaleUgcDesign" || IsClosed || Host?.Entity == null) return;
        bool sale = SaleRate() > 0;
        if (EventSale != sale) Dirty |= 2;
        EventSale = sale;
    }

    /// <summary>FUN_140222b30(n, 0) (unit_1402226b0_featureenumhelpers.cpp:148-157): genderLimit 2 is 3 (all), 0 is 1, 1 is 2, else 0.</summary>
    static int GenderCode(int g) => g switch { 2 => 3, 0 => 1, 1 => 2, _ => 0 };

    /// <summary>vfunc_67 (@0x141b3cea0): UIDialog's close, the upload result (0x4e69), then every field back to its start.</summary>
    public override void Close()
    {
        base.Close();
        Manager.OnUploadResult(DialogId);
        // vfunc_67 sets m_spEditItem to 0: the next open is a new design.
        EditItem = null;
        Kind = 0; Image = -1; ModelIndex = -1; ItemId = 0; ItemUid = 0; captureState = 0; CaptureRect = default;
        Dirty = 0; EventSale = false; ImagesPerPage = 0; MadeItem = null;
        ReleaseAvatars();
    }

    /// <summary>ReleaseAvatars (@0x141b3e370), from vfunc_67 and the destructor: every model's avatar and m_spAvatar dropped.</summary>
    void ReleaseAvatars()
    {
        Array.Clear(avatars);
        Avatar = null;
        avatarModel = -1;
        ViewLoaded = false;   // m_spView = 0
    }

    /// <summary>vfunc_72 (@0x141b3d1b0), each frame: a design list flagged 2 calls updateDesignData, and UpdateCapture
    /// (@0x141b41cd0, uiugcitemeditdialog.cpp:1380) runs the two-frame thumbnail capture.</summary>
    public void Tick()
    {
        if (IsClosed) return;
        if ((Dirty & 2) != 0)
        {
            Host.Invoke(Host.Entity, "updateDesignData");
            Dirty &= ~2;
        }
        UpdateCapture();
    }

    /// <summary>UpdateCapture (@0x141b41cd0, uiugcitemeditdialog.cpp:1380): m_nCapture 1 -> 2 on the first frame so the
    /// render target renders the preview, then 2 -> SaveCapture + 0 on the next frame.</summary>
    void UpdateCapture()
    {
        if (captureState == 0 || Avatar == null || !ViewLoaded) return;
        if (captureState == 1) { captureState = 2; return; }
        if (captureState == 2)
        {
            SaveCapture(CaptureRect);
            captureState = 0;
        }
    }

    /// <summary>SaveCapture (@0x141b41a80, uiugcitemeditdialog.cpp:1355): saves the cropped render target PNG to
    /// <see cref="UgcManager.CaptureFilePath"/> and invokes AS3 savedCapture(pathOrEmpty).</summary>
    bool SaveCapture((int Left, int Right, int Top, int Bottom) rect)
    {
        if (Host?.Entity == null) return false;
        string path = Manager.CaptureFilePath;
        bool saved = CaptureRenderTarget != null && CaptureRenderTarget(rect.Left, rect.Top, rect.Right, rect.Bottom, path);
        Host.Invoke(Host.Entity, "savedCapture", saved ? path : "");
        return saved;
    }

    /// <summary>vfunc_28 (@0x141b3c3d0) after UIDialog's: the movie's calls (_stricmp).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        int Arg() => (int)Rt.ToNumber(args.ElementAtOrDefault(0));
        // m_spAvatar->vfunc_27 before the dialog's own names (vfunc_28 @0x141b3c3d0, uiugcitemeditdialog.cpp:326)
        if (Avatar != null && Avatar.OnCallback(name, args ?? Array.Empty<object>())) return true;
        if (avatarModel is >= 0 and <= 2 && (name.Equals("OnAvatarSkinColor", StringComparison.OrdinalIgnoreCase)
                                           || name.Equals("OnAvatarClickPose", StringComparison.OrdinalIgnoreCase)))
        {
            PcAvatarEvent?.Invoke(name, args);  // UIAvatarPC::vfunc_27 @0x1418bac20 (uiavatarbase.cpp:990, :1001)
            return true;
        }
        switch (name.ToLowerInvariant())
        {
            case "onchangemodel": if (args.Length > 0) OnChangeModel(Arg()); return true;
            case "onclickopenfolder": Manager.OpenUploadFolder(Kind); return true;
            case "onchangeindexdesign": if (args.Length > 0) OnChangeIndexDesign(args[0]); return true;
            case "onchangeindeximage": if (args.Length > 0) { Image = Arg(); PreviewImage(Image); } return true;
            case "ondoubleclickimage": if (args.Length > 0) { Image = Arg(); OnDoubleClickImage(Image); } return true;
            case "onclickmake": if (args.Length > 0) OnClickMake(Arg()); return true;
            case "onimagescrollposition": if (args.Length > 0) ShowFilePage(Arg()); return true;
            case "onclickinitialize": OnClickInitialize(); return true;
            case "onclickcancle": Close(); return true;
            case "onclicknewdraw": OnClickNewDraw(); return true;
            case "onstartcapture": OnStartCapture(args); return true;
            case "onclickaddimage": OnClickAddImage(); return true;
            case "onchangeindexdropdowncategory": if (args.Length > 0) OnChangeIndexDropDownCategory(args[0]); return true;
            case "onchangeindexdropdowngender": ClearDesign(); return true;
        }
        return false;
    }

    // ---- the calls --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// OnChangeModel (@0x141b434c0): m_nModel kept; the model's avatar made once (CreateAvatar @0x141b3da90, models 0..4) and
    /// shown (ShowAvatar @0x141b3e410), so the mouse calls turn that model. A new avatar's model is loaded at once (the host's
    /// views build it in the same call), so its load answer (<see cref="OnAvatarLoaded"/>) follows here. An avatar made before is
    /// shown again and, with a picked design, SetItem(m_spItem) puts it on and faces it again (the worn call and the load answer).
    /// Only the PC models take the char turn limit: UIAvatarPC::vfunc_1 (@0x1418ba9f0) installs CLimitCharRotate, the cube
    /// (UIAvatarCube::vfunc_1 @0x1418bd9a0) and the mount (UIAvatarRidee::vfunc_1 @0x1418be280) leave m_spRotLimit empty.
    /// </summary>
    void OnChangeModel(int model)
    {
        ModelIndex = model;
        if (model < 0 || model >= avatars.Length)
        {
            ModelChanged?.Invoke(model);
            return;
        }
        var shown = Avatar;
        bool made = avatars[model] == null;
        var limit = AvatarKind(model) == 1 && RotateLimit is { } pc ? pc : new AvatarRotateLimit(0, 360);
        Avatar = avatars[model] ??= new AvatarControl(limit, 0, 0, AvatarControl.PlayerStartZ) { Locked = true };   // SetLocked(1), CreateAvatar
        avatarModel = model;
        // ShowAvatar before SetItem: the host shows the new model first, so the worn call dresses that model, not the old one.
        ModelChanged?.Invoke(model);
        if (!ReferenceEquals(shown, Avatar)) SetCameraPosition();   // ShowAvatar, uiugcitemeditdialog.cpp:752-762
        AttachViewer();                                             // ShowAvatar's tail (:767)
        if (ItemId != 0) ItemWorn?.Invoke(ItemId);
        if (made || ItemId != 0) OnAvatarLoaded(model);
        if (made) LoadRenderTarget();
    }

    /// <summary>m_spView: the render target the movie loaded (set once LoadRenderTarget asked for it; cleared by ReleaseAvatars).</summary>
    public bool ViewLoaded { get; private set; }

    /// <summary>CreateAvatar's tail: without m_spView, LoadRenderTarget (@0x141b3cd10): the movie's loadRenderTarget, which asks for
    /// "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;".</summary>
    void LoadRenderTarget()
    {
        if (ViewLoaded || Host.Entity == null) return;
        ViewLoaded = true;
        Host.Invoke(Host.Entity, "loadRenderTarget");
    }

    /// <summary>The avatar of model radio <paramref name="model"/> (m_avatars[model]), null before it is made.</summary>
    public AvatarControl ModelAvatar(int model) => model >= 0 && model < avatars.Length ? avatars[model] : null;

    /// <summary>CreateAvatar's kinds (@0x141b3da90): models 0..2 are UIAvatarPC (1), 3 UIAvatarCube (2), 4 UIAvatarRidee (3).</summary>
    public static int AvatarKind(int model) => model switch { >= 0 and <= 2 => 1, 3 => 2, 4 => 3, _ => 0 };

    /// <summary>
    /// ResetCamera (@0x141b3f180, uiugcitemeditdialog.cpp:913-944) for model radio <paramref name="model"/>, with the model at
    /// the origin: the avatar kind's camera (ApplyCharCamera, ApplyCubeCamera or ApplyRideeCamera, :2270-2296) with its eye
    /// offset moved by (-10, 0, 0), (310, 0, 80) or (225, 0, 80), and the eye then placed at the target plus that offset. In the
    /// client's axes; <c>Closest</c> is the camera's m_fMaxDistance and <c>Speed</c> its m_fSpeed (UIModelView vfunc_13).
    /// A model with no kind keeps the default camera (zero points, 0 and 100).
    /// </summary>
    public static ((float X, float Y, float Z) Target, (float X, float Y, float Z) Eye, float Closest, float Speed) ResetCamera(GameTables t, int model)
    {
        ((float X, float Y, float Z) target, (float X, float Y, float Z) pos, float closest, float speed, (float X, float Y, float Z) add) = AvatarKind(model) switch
        {
            1 => (t.CharCameraLookat, t.CharCameraPos, t.CharCameraMinDistance, t.CharCameraZoomVelocity, (-10f, 0f, 0f)),
            2 => (t.CubeCameraLookat, t.CubeCameraPos, t.CubeCameraMinDistance, t.CubeCameraZoomVelocity, (310f, 0f, 80f)),
            3 => (t.RideeCameraLookat, t.RideeCameraPos, t.RideeCameraMinDistance, t.RideeCameraZoomVelocity, (225f, 0f, 80f)),
            _ => ((0f, 0f, 0f), (0f, 0f, 0f), 0f, 100f, (0f, 0f, 0f)),
        };
        var eye = (target.X + pos.X + add.X, target.Y + pos.Y + add.Y, target.Z + pos.Z + add.Z);
        return (target, eye, closest, speed);
    }

    /// <summary>GetPreviewKind (@0x141b48430): the avatar kind's preview kind for FUN_141b48480; 2 is 6, 3 is 9, 4 (pet) is 11, else 1.</summary>
    public static int PreviewKind(int avatarKind) => avatarKind switch { 2 => 6, 3 => 9, 4 => 11, _ => 1 };

    /// <summary>
    /// SetAvatarAngle (@0x141b3e780) with bUseItem: with a picked design, its model's first group type (GetFirstGroupType) and an
    /// equip item (FUN_14053cbc0) take FUN_141b48480(1, slot); else an install item FUN_141b48480(6, 0), a ride item
    /// FUN_141b48480(9, 0), anything else 0. Without a design, FUN_141b48480(GetPreviewKind(the avatar's kind), 0).
    /// </summary>
    public float StartAngle(int model)
    {
        if (ItemId != 0)
        {
            var d = Model.Tables.Items.Get(ItemId);
            if (d == null) return 0f;
            int slot = Model.Tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
            if (slot != 0 && d.IsEquip) return RideeAvatar.PreviewAngle(1, slot);
            if (d.IsInstallItem) return RideeAvatar.PreviewAngle(6);
            if (d.IsRideItem) return RideeAvatar.PreviewAngle(9);
            return 0f;
        }
        return RideeAvatar.PreviewAngle(PreviewKind(AvatarKind(model)));
    }

    /// <summary>CreateAvatar's gender for a PC model radio (@0x141b3da90, uiugcitemeditdialog.cpp:662-708): models 0 and 1 use
    /// the local player's gender, model 2 uses the opposite gender (1 -> 0, else 1), models 3/4 return -1.</summary>
    public int ModelGender(int model)
    {
        if (AvatarKind(model) != 1) return -1;
        int g = Gender();
        if (g < 0) return -1;
        return model == 2 ? (g == 1 ? 0 : 1) : g;
    }

    /// <summary>
    /// GetModelIndexForItem (@0x141b42b20, uiugcitemeditdialog.cpp:1557-1598): chooses which of the 5 preview models
    /// (0 default own gender, 1 own PC, 2 default opposite gender, 3 cube, 4 mount) displays <paramref name="itemId"/>.
    /// </summary>
    public int GetModelIndexForItem(int itemId)
    {
        var d = Model.Tables.Items.Get(itemId);
        if (d == null) return 2;
        if (d.IsEquip)
        {
            int myGender = Gender();
            if (myGender < 0) return 2;
            // bJob = true; only a weapon (FUN_14053d2f0, itemdata.cpp:853) asks IsJobRecommended (uiugcitemeditdialog.cpp:1566-1568).
            bool jobOk = JobGroup == null || !Ms2.Ui.Items.WornEquipment.IsWeapon(d, Model.Tables.ItemModels) || d.IsJobRecommended(JobGroup());
            if (Avatar != null && AvatarKind(avatarModel) == 1 && avatarModel != 1)
            {
                if (ModelGender(avatarModel) == myGender)
                    return !d.IsGenderAllowed(myGender) ? 2 : (jobOk ? 0 : 2);
                return !d.IsGenderAllowed(myGender) ? 2 : (jobOk ? 1 : 2);
            }
            return !d.IsGenderAllowed(myGender) ? 2 : (jobOk ? 1 : 2);
        }
        if (d.IsInstallItem) return 3;
        if (d.IsRideItem) return 4;
        return 2;
    }

    /// <summary>ChangeModel (@0x141b41e80, uiugcitemeditdialog.cpp:1402): asks the movie to switch the model radio to <paramref name="model"/>.</summary>
    public void ChangeModel(int model)
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "changeModel", model);
    }

    /// <summary>
    /// FUN_141420b30 (@0x141420b30, unnamed/unit_141420a70.cpp:53-76) for a design of an either-hand weapon (group 0x13; every
    /// such design of both data sets has a skin type): the hand that holds a weapon when only one does; with both, the left (4) when
    /// only the right has a skin on, else the right (5). A body without a weapon gets 0 there, which is no slot, and the design stays
    /// off (equipment.cpp:2186); here the right hand shows it.
    /// </summary>
    int OneHandSlot(IReadOnlyList<Ms2.Net.Packets.EquipItem> own)
    {
        Ms2.Net.Packets.EquipItem left = null, right = null;
        if (own != null)
            foreach (var e in own)
                if ((int)e.Slot == 4) left = e;
                else if ((int)e.Slot == 5) right = e;
        if (left == null) return 5;
        return right == null || (HasSkin(right) && !HasSkin(left)) ? 4 : 5;
        bool HasSkin(Ms2.Net.Packets.EquipItem e) => Model.Tables.Items.Get(e.Id)?.HasSkinType == true;
    }

    /// <summary>
    /// What a PC model (models 0, 1, 2) wears: FUN_141b3fb60 (@0x141b3fb60) puts the picked design on the UIAvatarPC
    /// when the avatar is a PC, the design an equip item (its model has a first group) and IsGenderAllowed(the avatar's
    /// gender). Model 1 keeps <paramref name="own"/> minus covered slots; default bodies 0 and 2 wear only the design
    /// (CreateAvatar @0x141b3da90: UIAvatarPC(gender, true)).
    /// </summary>
    public IReadOnlyList<Ms2.Net.Packets.EquipItem> DressPc(IReadOnlyList<Ms2.Net.Packets.EquipItem> own, int model = -1)
    {
        int m = model >= 0 ? model : avatarModel;
        if (AvatarKind(m) != 1) return own;
        bool isDefaultBody = m is 0 or 2;
        if (ItemId == 0) return isDefaultBody ? Array.Empty<Ms2.Net.Packets.EquipItem>() : own;
        var d = Model.Tables.Items.Get(ItemId);
        int g = ModelGender(m);
        if (d == null || !d.IsEquip || (g >= 0 && !d.IsGenderAllowed(g)))
            return isDefaultBody ? Array.Empty<Ms2.Net.Packets.EquipItem>() : own;
        var slots = Model.Tables.ItemModels.ForItem(d)?.SlotTypes;
        if (slots == null || slots.Count == 0)
            return isDefaultBody ? Array.Empty<Ms2.Net.Packets.EquipItem>() : own;
        int hand = OneHandSlot(isDefaultBody ? null : own);
        var worn = new List<Ms2.Net.Packets.EquipItem>(isDefaultBody ? 1 : (own?.Count + 1 ?? 1));
        if (!isDefaultBody && own != null)
            foreach (var e in own)
            {
                bool covered = false;
                foreach (int t in slots) covered |= (int)e.Slot == (t == 0x13 ? hand : t);
                if (!covered) worn.Add(e);
            }
        worn.Add(new Ms2.Net.Packets.EquipItem { Id = ItemId, Uid = ItemUid, Slot = (Ms2.Net.Packets.EquipSlot)(slots[0] == 0x13 ? hand : slots[0]), Rarity = 1 });
        return worn;
    }

    /// <summary>
    /// vfunc_o178_0 (@0x141b3d7e0), a model's avatar loaded: ResetAvatarPose(avatar, true, true) (@0x141b3e640): the camera back
    /// (ResetCamera) and the model faced to <see cref="StartAngle"/> (vfunc_19(angle, 0)); then the picture frame
    /// (<see cref="SetCameraPosition"/>), and the picked image previewed again on the new model (FUN_141b43660), or without one the
    /// viewer's own look back (RefreshUploadPreview @0x141b417e0).
    /// </summary>
    public void OnAvatarLoaded(int model)
    {
        var a = model >= 0 && model < avatars.Length ? avatars[model] : null;
        if (a == null) return;
        a.ResetPosition();   // ApplyPosition (@0x1418ba280)
        a.ResetCamera();
        a.Face(StartAngle(model));
        SetCameraPosition();
        if (Image != -1) PreviewImage(Image);
        else Manager.Current?.Viewer?.Restore();
    }

    /// <summary>
    /// SetCameraPosition (@0x141b3e990, uiugcitemeditdialog.cpp:812-824): the movie's setCameraPosition with the picture frame's
    /// x and y (<see cref="CameraFrame"/>), or its third argument true (the frame in the middle of the view) when there is none.
    /// The CN region keeps the frame where it is for an item that has one.
    /// </summary>
    void SetCameraPosition()
    {
        if (Host?.Entity == null) return;
        var frame = CameraFrame();
        if (frame != null && Manager.IsRegionCn()) return;
        Host.Invoke(Host.Entity, "setCameraPosition", frame?.X ?? 0, frame?.Y ?? 0, frame == null);
    }

    /// <summary>
    /// GetCameraFrame (@0x141b3ea70, uiugcitemeditdialog.cpp:826-910): where the picture frame goes for the picked design on the
    /// model of the radio, null without a design or a model. The cube and the mount have one place. A PC model has one per equip
    /// slot (the slot the design is worn on, else its model's first group), most of them lower or wider for a female body; a
    /// one-slot weapon and slot 7 ask for the male body of models 0 and 2 only.
    /// </summary>
    public (int X, int Y)? CameraFrame()
    {
        if (ItemId == 0 || ModelAvatar(ModelIndex) == null) return null;
        var d = Model.Tables.Items.Get(ItemId);
        if (d == null) return null;
        if (AvatarKind(ModelIndex) != 1) return (0x91, 0x10e);
        int gender = ModelGender(ModelIndex);
        bool male = gender == 0, maleBody = male && ModelIndex is 0 or 2;
        int slot = Model.Tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
        // GetEquipByUid: the worn design's own slot, which is a hand for the group 0x13 (DressPc; both hands have one frame)
        if (slot == 0x13 && d.IsEquip && (gender < 0 || d.IsGenderAllowed(gender))) slot = 5;
        switch (slot)
        {
            case 8: return (male ? 0x8c : 0x96, 300);
            case 6: case 0xc: return (male ? 0x89 : 0x8e, male ? 0xa5 : 0xb4);
            case 9: return (male ? 0x91 : 0x9b, 0x177);
            case 0xb: return (male ? 0x91 : 0xa0, 0x1b8);
            case 10: case 4: case 5:
                return Ms2.Ui.Items.WornEquipment.IsTwoHanded(d, Model.Tables.ItemModels)
                    ? (male ? 0x8c : 0x96, 300) : (maleBody ? 0x5f : 0x73, 0x17c);
            case 7: return (maleBody ? 0x73 : 0x8c, 0x14f);
            default: return (0x96, 0xe6);
        }
    }

    /// <summary>
    /// OnChangeIndexDesign (@0x141b437c0): the row's itemID (0 stops), its design (none stops); a new item with a new uid;
    /// SetContentKind; FUN_141b3fb60 (switches model radio via ChangeModel when GetModelIndexForItem differs, else dresses
    /// or rebuilds the active model and faces it) and attaches the viewer (a switched model's ShowAvatar has attached it already).
    /// </summary>
    public bool OnChangeIndexDesign(object row)
    {
        if (row is not AsObject o) return false;
        int id = (int)Rt.ToNumber(Host.Get(o, "itemID"));
        if (id == 0 || Design(id) == null) return false;
        ItemId = id;
        ItemUid = Interlocked.Increment(ref uidSeed);
        SetContentKind(id);
        // FUN_141b3fb60 (@0x141b3fb60, uiugcitemeditdialog.cpp:1020): switch model radio when GetModelIndexForItem differs
        int targetModel = GetModelIndexForItem(id);
        int prevModel = ModelIndex;
        if (targetModel != prevModel) ChangeModel(targetModel);
        if (ModelIndex == prevModel)
        {
            ItemWorn?.Invoke(id);
            AttachViewer();   // before the load answer, which previews the picked image on this viewer
            OnAvatarLoaded(avatarModel);
        }
        return true;
    }

    /// <summary>
    /// The meshes a previewed image goes on (UgcItemViewer.ShowOnAvatar): the design item's &lt;ucc mesh&gt; ("" for every mesh of
    /// an item without one); null with no design item: SetItem(0) (FUN_141b3fb60, uiugcitemeditdialog.cpp:1066-1080, from ClearDesign
    /// and Restart) dresses the PC model back in its own items, which carry no previewed image.
    /// </summary>
    public string PreviewMesh() => ItemId != 0 ? Model.Tables.Items.Get(ItemId)?.UccMesh ?? "" : null;

    /// <summary>SetContentKind (@0x141b41170): a kind that changed re-reads the folder and rebuilds the list (SelectKindAndImage(kind, -1)).</summary>
    void SetContentKind(int itemId)
    {
        int kind = ContentKind(itemId);
        bool changed = Kind != kind;
        Kind = kind;
        if (changed) SelectKindAndImage(kind, -1);
    }

    /// <summary>AttachViewer (@0x141b41520): the upload takes the kind and the viewer of the kind (1, 2 and 7).</summary>
    void AttachViewer()
    {
        var up = Manager.Current;
        if (up == null) return;
        if (up.Kind != Kind) up.Kind = Kind;
        if (Kind is 1 or 2 or 7)
        {
            var viewer = new UgcItemViewer(Manager, Kind, ItemId, ItemUid);
            if (PreviewTexture != null) viewer.ShowOnAvatar = PreviewTexture;
            if (RestoreTexture != null) viewer.RestoreAvatar = RestoreTexture;
            up.Viewer = viewer;
        }
    }

    /// <summary>FUN_141b43660 (@0x141b43660): a file gone from the disk the "noexist" box 0x2e2, a refused preview notice 0x2e1.</summary>
    bool PreviewImage(int image)
    {
        if (image < 0) return true;
        if (!Manager.FileExists(image)) { Manager.Box?.Invoke(0x2e2, this, "noexist"); return false; }
        if (!Manager.Preview(Kind, image)) { Manager.CommonNotice?.Invoke(0x2e1); return false; }
        RequestCapture();
        return true;
    }

    /// <summary>RequestCapture (@0x141b41a20): the movie's requestCapture (uiugcitemeditdialog.cpp:1697 after a good preview).</summary>
    void RequestCapture()
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "requestCapture");
    }

    /// <summary>
    /// vfunc_ugc_4 (@0x141b3d770), the upload's picked file changed on the disk (<see cref="UgcManager.Update"/>): for this dialog a new
    /// capture and the picked row's thumbnail again (UpdateSelectedImage @0x141b419c0: the movie's updateSelectedImage).
    /// </summary>
    public void ThumbnailChanged(int dialog)
    {
        if (dialog != DialogId) return;
        RequestCapture();
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "updateSelectedImage");
    }

    /// <summary>OnDoubleClickImage (@0x141b43be0): -1 gives box 0x2e0; else the image opens in the editor, false when it did not
    /// (OpenFileInPaint(n, 1)'s answer, uiugcitemeditdialog.cpp:1737).</summary>
    public bool OnDoubleClickImage(int image)
    {
        if (image == -1) { Manager.Box?.Invoke(0x2e0, null, ""); return false; }
        return Manager.OpenFileInPaint(image);
    }

    void ShowFilePage(int position)
    {
        if (position == -1) return;
        BuildImageFiles(position);
    }

    /// <summary>OnClickAddImage (@0x141b44910): AddImage("./", the filter); an added file selects the kind's folder with image 0.</summary>
    void OnClickAddImage() =>
        Manager.AddImage("./", UgcManager.ImageFilter, added => { if (added && !IsClosed) SelectKindAndImage(Kind, 0); });

    /// <summary>OnClickInitialize (@0x141b44990, uiugcitemeditdialog.cpp:1837-1849): the shown avatar turned to its preview kind's
    /// angle (FUN_1418ba340, uiavatarbase.cpp:825: FUN_141b48480(GetPreviewKind(kind), 0), not the picked design's) and the camera back
    /// (ResetCamera) and the dragged model back in its place, the preview refreshed, no image.</summary>
    void OnClickInitialize()
    {
        Avatar?.ResetPosition();   // ApplyPosition (@0x1418ba280)
        Avatar?.SetupCamera(RideeAvatar.PreviewAngle(PreviewKind(AvatarKind(avatarModel))));
        Manager.Current?.Viewer?.Restore();
        SelectImage(-1);
    }

    /// <summary>OnClickNewDraw (@0x141b44a20): a viewer with content only; the kind's folder selected with image 0.</summary>
    void OnClickNewDraw()
    {
        if (!Manager.HasViewerContent()) return;
        SelectKindAndImage(Kind, 0);
    }

    /// <summary>OnStartCapture (@0x141b44a60): x, y, width, height; m_kCapture is (x, x + width, y, y + height), m_nCapture 1.</summary>
    void OnStartCapture(object[] args)
    {
        if (args.Length < 4) return;
        int x = (int)Rt.ToNumber(args[0]), y = (int)Rt.ToNumber(args[1]);
        int w = (int)Rt.ToNumber(args[2]), h = (int)Rt.ToNumber(args[3]);
        CaptureRect = (x, x + w, y, y + h);
        captureState = 1;
    }

    /// <summary>OnChangeIndexDropDownCategory (@0x141b44b90): a tab that sorts by gender picks the player's gender + 1 (else 0) for
    /// selectDropDownGender; then the design is cleared.</summary>
    void OnChangeIndexDropDownCategory(object tab)
    {
        if (tab is not AsObject o) return;
        int gender = 0;
        if (Rt.ToBoolean(Host.Get(o, "sortGender")) && Gender() is var g and >= 0) gender = g + 1;
        Host.Invoke(Host.Entity, "selectDropDownGender", gender);
        ClearDesign();
    }

    /// <summary>ClearDesign (@0x141b40220): no image, no item (FUN_141b3fb60: PC model back to own items, and ChangeModel(1) if not on
    /// model 1). Model 1 undressed is a changed model, whose load answer (<see cref="OnAvatarLoaded"/>) puts the picture frame back
    /// in the middle (inferred from UIAvatarPC::vfunc_2 @0x1418baab0 and AvatarPC::UpdateModelViewNodes @0x1409f5d20, the
    /// answer's one caller).</summary>
    void ClearDesign()
    {
        SelectImage(-1);
        bool worn = ItemId != 0;
        ItemId = 0; ItemUid = 0;
        ItemWorn?.Invoke(0);
        if (ModelIndex != 1) ChangeModel(1);   // also with no model yet (-1), uiugcitemeditdialog.cpp:1076-1080
        else if (worn) OnAvatarLoaded(avatarModel);
    }

    /// <summary>SelectKindAndImage (@0x141b40ab0): RefreshLocalFiles(kind), the first page, the image selected.</summary>
    void SelectKindAndImage(int kind, int image)
    {
        Manager.RefreshLocalFiles(kind);
        BuildImageFiles(0);
        SelectImage(image);
    }

    /// <summary>BuildImageFiles (@0x141b40b00): buildImageFiles(total, page, DataProvider of rows from FUN_14188a140(per page, page)).</summary>
    void BuildImageFiles(int page)
    {
        if (Host?.Entity == null) return;
        int per = ImagesPerPage;
        Host.Invoke(Host.Entity, "buildImageFiles", Manager.FileCount, page, DataProvider(Manager.Rows(per, page * per)));
    }

    /// <summary>SelectImage (@0x141b41700): an index of a missing file stops; else selectImage(index) is passed on.</summary>
    void SelectImage(int index)
    {
        if (Host?.Entity == null) return;
        if (index != -1)
        {
            if (Manager.GetFile(index) == null) return;
            Manager.OpenFileInPaint(index, false);
        }
        Image = index;
        Host.Invoke(Host.Entity, "selectImage", index);
    }

    /// <summary>The "noexist" box's answer: yes selects the kind's folder again and restores the preview.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button == 0 && tag == "noexist")
        {
            SelectKindAndImage(Kind, 0);
            Manager.Current?.Viewer?.Restore();
        }
        MessageBoxQueue.Next();
        return button == 0;
    }

    // ---- make ------------------------------------------------------------------------------------------------------------------

    int MakeCount() => (int)Rt.ToNumber(Host.Invoke(Host.Entity, "getMakeCount"));

    string ItemName()
    {
        var input = Host.Child("m_inputItemName");
        return input == null ? "" : (Rt.ToString(Host.Get(input, "text")) ?? "").Trim();
    }

    void Msg(string text) => ShowData(MessageBoxQueue.Create(0, text, null, ""));

    long Price(UgcDesignInfo d, int count) => EditItem != null ? 0 : UnitPrice(d) * count;

    /// <summary>
    /// OnClickMake (@0x141b43c60): no image (-1) or no design gives box 0x2e0; a zero count its box; a banned name the checker's
    /// message; an unknown design its box; (a new design) an install item the host check; an image that is not the upload's file the
    /// "noexist" box; then the price box: with a voucher the voucher terms box (meret), else the meso terms box, carrying the price.
    /// </summary>
    public bool OnClickMake(int image)
    {
        if (image == -1 || ItemId == 0) { Manager.Box?.Invoke(0x2e0, null, ""); return false; }
        int count = MakeCount();
        if (count == 0) { Msg(ByKey("s_ugc_itemedit_error_check_make_count")); return false; }
        if (BanText(ItemName()) is { } banned) { Msg(banned); return false; }
        var design = Design(ItemId);
        if (design == null) { Msg(ByKey("s_ugc_itemedit_error_invalid_design")); return false; }
        long price = 0;
        if (EditItem == null)
        {
            price = Price(design, count);
            // uiugcitemeditdialog.cpp:1781-1789: only an item that is not an install item checks the bag
            if (ContentKind(ItemId) != 2 && !HasBagRoom(ItemId)) return false;
        }
        if (!Manager.IsCurrentUploadFile(image)) { Manager.Box?.Invoke(0x2e2, this, "noexist"); return false; }
        string voucher = price > 0 ? Voucher() : null;
        string priceText = EditItem == null ? ClientFormat.Format(ByKey("s_ugc_item_edit_terms_price"), FormatPrice(Model, design.PriceType, price)) : "";   // uiugcitemeditdialog.cpp:1809
        string title = ClientFormat.Format(Model.Tables.Common(0x9d3) ?? "", priceText);
        string text = Model.Tables.Common(0x9cf) ?? "";
        // the voucher check box's label: the voucher's name in s_ugc_edit_terms_coupon_agree, its josa words resolved (FUN_140d74b20)
        var box = voucher != null
            ? ShowVoucherBox(0, title, Model.Tables.ReplaceObjectAndValueWords(ClientFormat.Format(ByKey("s_ugc_edit_terms_coupon_agree"), voucher), Model.ShownSelfName), text, OnMeratPriceBox)
            : ShowTermsBox(0, title, text, OnMesoPriceBox);
        box.Append(price);
        return true;
    }

    /// <summary>FUN_140ebcc20 (uimeratmarketcommon.cpp:425-453) for one item id: its tab short of an empty slot shows box 0xa01 (the tab's
    /// name, 1) and refuses.</summary>
    public bool HasBagRoom(int itemId)
    {
        int tab = ItemTab(itemId);
        if (!Ms2.Net.Packets.ItemBook.IsCategory(tab) || EmptySlotCount(tab) >= 1) return true;
        Msg(ClientFormat.Format(Model.Tables.Common(0xa01) ?? "", InventoryTabName(tab), 1));
        return false;
    }

    /// <summary>FUN_1418fec00(type, price, false) (uicommon.cpp:926): the price text, the number with the currency's icon through
    /// FUN_1418fec90 (s_common_payment, uicommon.cpp:912-922); the red merat icon only with feature 0x43.</summary>
    internal static string FormatPrice(UiModel model, int type, long price) =>
        Ms2.Ui.Shop.ShopController.FormatCurrencyPrice(model.Tables, model.IsFeatureEnabled(Feature.RedMerat), type, price);

    /// <summary>OnMesoPriceBox (@0x141b459d0): yes in the screenshot mode asks the screenshot box (FUN_141b461b0); else the upload sent.</summary>
    bool OnMesoPriceBox(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        PriceAnswered(box.ArgLong(0, 0), 0);
        return true;
    }

    /// <summary>OnMeratPriceBox (@0x141b45cc0): the same with the meret flag (the voucher check box) passed on.</summary>
    bool OnMeratPriceBox(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        PriceAnswered(box.ArgLong(0, 0), box.Check1Selected ? 1 : 0);
        return true;
    }

    void PriceAnswered(long price, int meret)
    {
        // OnMesoPriceBox / OnMeratPriceBox (uiugcitemeditdialog.cpp:2064, :2097): FUN_140d74e50(0) before the send.
        if (!ScreenshotMode()) { AgreeTerms(0); Send(price, meret); return; }
        var shot = MessageBoxQueue.CreateWithCallback(ByKey("s_msg_ugc_item_upload_screenshot"), 1, OnScreenshotBox);
        shot.Append(price);
        shot.Append(meret);
        shot.EnterAllowed = false;   // FUN_141a024a0(0), uiugcitemeditdialog.cpp:2056, :2087
        ShowData(shot);
    }

    /// <summary>FUN_141b461b0 / FUN_141b462a0: the upload sent whatever the answer; yes also saves the screenshot of the kind.</summary>
    bool OnScreenshotBox(int button, MessageBoxData box)
    {
        AgreeTerms(0);   // FUN_141b461b0 / FUN_141b462a0 (uiugcitemeditdialog.cpp:2133, :2156)
        Send(box.ArgLong(0, 0), box.ArgInt(1, 0));
        if (button == 0 && Manager.Current != null) SaveScreenshot?.Invoke(Manager.Current.Kind);
        return true;
    }

    /// <summary>
    /// FUN_1418ff110 (uicommon.cpp): HasEnoughCurrency (@0x1418ff1f0, uicommon.cpp:971) of the local player in the design's converted
    /// price type (1 meso, 3 merat, 9 red merat, 10 red merat or merat; ConvertPriceType @0x14088da20; others hold nothing), else
    /// <see cref="LackCurrency"/>. No local player pays nothing.
    /// </summary>
    bool CanPay(int currency, long amount)
    {
        if (HasFunds != null) return HasFunds(currency, amount);
        if (Host?.Model is not { HasLocalPlayer: true } m) return false;
        if (Ms2.Ui.Shop.CurrencyWallet.Amount(m.Player, currency, amount, () => 0, () => 0) >= amount) return true;
        LackCurrency?.Invoke(currency);
        return false;
    }

    /// <summary>
    /// FUN_141b40300 (@0x141b40300): no design, an unknown design or a price other than the design's total gives its box; with the
    /// meret flag at least one voucher, and the rest of the count paid; else the money for the total; then SendItemUpload.
    /// A sent upload plays the make sound, then adds the guide trigger 11 (OnMesoPriceBox @0x141b459d0, OnMeratPriceBox @0x141b45cc0
    /// and the screenshot answers @0x141b461b0, @0x141b462a0; uiugcitemeditdialog.cpp:2064-2165).
    /// </summary>
    public bool Send(long price, int meret)
    {
        if (ItemId == 0) { Msg(ByKey("s_ugc_itemedit_error_invalid_selected_design")); return false; }
        var design = Design(ItemId);
        if (design == null) { Msg(ByKey("s_ugc_itemedit_error_invalid_design")); return false; }
        int count = MakeCount();
        long total = Price(design, count);
        if (price != total) { Msg(ByKey("s_ugc_itemedit_error_change_price")); return false; }
        if (meret != 0)
        {
            int vouchers = VoucherCount();
            if (vouchers == 0) return false;
            if (vouchers < count && !CanPay(design.PriceType, Price(design, count - vouchers))) return false;
        }
        else if (!CanPay(design.PriceType, total)) return false;
        if (SendItemUpload(Kind, count, ItemName(), total, meret) != 1) return false;
        MadeSound?.Invoke();
        AddGuideTrigger?.Invoke(Ms2.Ui.Guide.GuideTrigger.DesignItemCreate);
        return true;
    }

    /// <summary>ClearItemName (ugcmanager_4.cpp:3827, OnUgc error 0x7c): clears m_inputItemName text.</summary>
    public void ClearItemName()
    {
        if (Host?.Entity != null && Host.Child("m_inputItemName") is { } input) Host.Set(input, "text", "");
    }

    /// <summary>OnMakeResult (@0x141b450d0): 0 gives notice 0x464; another result its message as a notice when it has one; a result
    /// that is not 0 closes the dialog.</summary>
    public void OnMakeResult(int result)
    {
        if (result == 0) Manager.CommonNotice?.Invoke(0x464);
        else if (UgcManager.ResultMessage(result) is { Length: > 0 } text) Notice(text);
        if (result != 0) Close();
    }

    /// <summary>
    /// ShowRenameBox (@0x141b45180, uiugcitemeditdialog.cpp:1990): only for an upload of kind 1, 2 or 7 with its chained icon upload
    /// (GetImage, <see cref="UgcUploadCtrl.ChainedImage"/>); the made item takes the icon capture file as its name (SetName of the
    /// common resource UGC_ICON_CAPTURE_FILE_FULL_PATH, :2001-2002), so its slot draws the captured icon; the box (type 0x11, the
    /// cube text for kind 2) shows the item entry under the name field's text; yes clears the name (:2117), starts the next upload
    /// (a failed start closes) and an edit closes, a new design starts again.
    /// </summary>
    public void ShowRenameBox(Ms2.Ui.Items.Item item)
    {
        if (item == null) return;
        var up = Manager.Current;
        if (up == null || up.Kind is not (1 or 2 or 7) || up.ChainedImage == null) return;
        MadeItem = item;
        Manager.SetItemIconName(item, Manager.CaptureFilePath);
        string text = up.Kind == 2 ? ByKey("s_msg_ugc_item_edit_complete_cube") : Model.Tables.Common(0x2ee) ?? "";
        var box = MessageBoxQueue.CreateWithCallback(text, 0x11, OnRenameBox);
        box.SetItemEntry(item, ItemName(), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        ShowData(box);
    }

    bool OnRenameBox(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        Manager.SetItemIconName(MadeItem, "");
        MadeItem = null;
        // OnRenameBox (@0x141b46070, uiugcitemeditdialog.cpp:2112-2127): a failed start closes; then an edit closes, else Restart.
        // The close (vfunc_67) zeroes m_spEditItem, so after a failed start Restart runs too, on the movie still closing.
        if (!Manager.BeginUpload()) Close();
        if (EditItem != null) Close();
        else Restart();
        return true;
    }

    /// <summary>Restart (@0x141b40270, uiugcitemeditdialog.cpp:1101): nothing without the movie (m_30, zeroed when the closed
    /// dialog's swf unloads, UISwfEntity::Unload uiswfentity.cpp:241-248); else the item cleared (SetItem(0), as
    /// <see cref="ClearDesign"/>) and the movie's restart. A dialog still playing its close tween keeps its movie, so it restarts
    /// as the client's does.</summary>
    void Restart()
    {
        if (Host?.Entity == null) return;
        bool worn = ItemId != 0;
        ItemId = 0; ItemUid = 0;
        ItemWorn?.Invoke(0);
        // SetItem(0) goes back to model 1 as well (uiugcitemeditdialog.cpp:1076-1080)
        if (ModelIndex != 1) ChangeModel(1);
        Host.Invoke(Host.Entity, "restart");
        if (worn && ModelIndex == 1) OnAvatarLoaded(1);
    }

    /// <summary>vfunc_49 (@0x141b3d370): "design" the row's item tooltip (FUN_1409e1770, flags 0x20); "image" the renderer's data.tooltip
    /// as a text tooltip, align 2, offset (-4, 1).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string kind = Rt.ToString(args.ElementAtOrDefault(0));
        if (args.ElementAtOrDefault(1) is not AsObject renderer) return null;
        if (Host.Get(renderer, "data") is not AsObject data) return null;
        if (kind == "design")
        {
            int id = (int)Rt.ToNumber(Host.Get(data, "itemID"));
            return Design(id) is { } d ? ItemTooltip.ById(Model, 0x20, id, d.ItemGrade) : null;
        }
        if (kind != "image") return null;
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(Rt.ToString(Host.Get(data, "tooltip")) ?? "")) return null;
        tip.SetTooltipAlign(2);
        tip["offsetX"] = -4;
        tip["offsetY"] = 1;
        return tip;
    }
}
