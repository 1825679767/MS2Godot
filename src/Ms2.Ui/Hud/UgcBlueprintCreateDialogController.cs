using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// CUgcViewerBlueprintImage (ugcviewerequip.cpp:1161-1300): the blueprint create dialog's picture viewer. The proxy (m_n18, m_n20,
/// m_n28 and the name) is what the item upload posts; the preview goes to the open blueprint dialog.
/// <list type="bullet">
/// <item>vfunc_3 needs a file, the current upload, the file on disk and a thumbnail path; the upload's file becomes it, and the blueprint
/// dialog (FindObject 0x4f7b, none gives 0) gets FUN_140c381b0(file).</item>
/// <item>vfunc_4 is the dialog's FUN_140c38240, vfunc_5 m_bRefreshed, vfunc_10 the proxy's m_n18.</item>
/// </list>
/// </summary>
public sealed class UgcBlueprintImageViewer : IUgcViewer
{
    readonly UgcManager manager;
    public UgcBlueprintImageViewer(UgcManager manager) { this.manager = manager; }

    /// <summary>The proxy's name (the item's trimmed name), m_n18 (the blueprint uid, the edited item's or the new one's), m_n20 (its uid) and m_n28 (its item id).</summary>
    public string Name { get; set; } = "";
    public long BlueprintUid { get; set; }
    public long ItemUid { get; set; }
    public int ItemId { get; set; }
    public bool Refreshed { get; private set; }

    public bool HasContent => false;
    public long Value => BlueprintUid;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (file == null || ctrl == null || !manager.Files.Exists(file.Path) || file.ThumbnailPath.Length == 0) return false;
        ctrl.File = file;
        if (manager.BlueprintDialog() is not { } dialog) return false;
        dialog.PreviewFile(file);
        return true;
    }

    public void Restore() => manager.BlueprintDialog()?.RestoreImage();
    public void MarkRefreshed() => Refreshed = true;
}

/// <summary>
/// UIItemBlueprintCreateDialog (client/ms2/uiitemblueprintcreatedialog.cpp, OnLoadComplete @0x140c35b30; "ItemBlueprintCreateDialog", UI
/// id 0x4f7b, movie uiitemblueprintcreatedialog): the form that turns an icon, an image and a name into a blueprint item.
/// <list type="bullet">
/// <item>OnLoadComplete reads the design row 35200000 (the creation fee: its price and price type, free when an item is edited, none
/// closes the dialog), calls initData(name text, name length, fee) and makes the upload (kind 9, the viewer
/// <see cref="UgcBlueprintImageViewer"/>, the item uid).</item>
/// <item>The icon and image buttons open the upload dialog on that upload (<see cref="UgcManager.ShowUploadInDialog"/>); its picked file
/// returns through <see cref="FileChosen"/> and the viewer's preview (<see cref="PreviewFile"/>), and shows with setImage(kind, path).</item>
/// <item>The create button is enabled with the name, icon and image all set (m_ready 7). It asks the terms box (with the fee for a new
/// blueprint); yes sets the viewer's name and asks the server (a new blueprint: RequestCube 0x3f; an edited item: the item upload).</item>
/// <item>The server's answer reaches <see cref="OnItemEditComplete"/>: a box with the item, and its button closes the dialog.</item>
/// </list>
/// The host wires the edited item's upload (<see cref="SendItemUpload"/>: CUgcManager::StartUpload, the chained icon and the main file
/// posted to the web host), the icon copy (<see cref="SaveIconImage"/>) and the feature 0xe9 check (UgcManager.BlueprintFeatureOn); the
/// fee text carries the currency icon (FUN_1418fec90). <see cref="OnItemEditComplete"/> is called by CUgcManager::OnBlueprintLookChanged @0x14188e930
/// (ugcmanager_4.cpp:3672-3694, the UGC packet's mode 0x10) through the host.
/// </summary>
public sealed class UgcBlueprintCreateDialogController : UiController
{
    public UgcBlueprintCreateDialogController(UgcManager manager) { Manager = manager; }

    public UgcManager Manager { get; }

    public const int UiId = UgcManager.BlueprintDialogId;
    /// <summary>The design row of the creation fee (CUGCDesignTable::GetData(35200000)).</summary>
    public const int FeeDesignId = 35200000;
    /// <summary>The picked file's kinds: 9 the image and 0xd1 the icon (m_type).</summary>
    public const int ImageType = 9, IconType = 0xd1;

    public override string Movie => "uiitemblueprintcreatedialog";
    protected override bool TweenEnabled => true;   // UIItemBlueprintCreateDialog ctor: SetTweenEnabled(1) (uiitemblueprintcreatedialog.cpp:5253)
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.ItemBlueprintCreateDialog";
    public override string TypeName => "ItemBlueprintCreateDialog";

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
    /// <summary>CUGCDesignTable::GetData.</summary>
    public Func<int, UgcDesignInfo> Design = _ => null;
    /// <summary>FindItemByUid: the blueprint item being edited.</summary>
    public Func<long, Ms2.Ui.Items.Item> FindItem = _ => null;
    /// <summary>CBanTextChecker on the name: the message, null when it passes.</summary>
    public Func<string, string> BanText = _ => null;
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public Func<int, string, string, Func<int, MessageBoxData, bool>, MessageBoxData> ShowTermsBox = MessageBoxQueue.ShowTermsWithCallback;
    /// <summary>FUN_141882020 (uiitemblueprintcreatedialog.cpp:5436, the item upload of an edited blueprint item); the host starts the
    /// manager's upload (CUgcManager::StartUpload).</summary>
    public Action<UgcBlueprintImageViewer> SendItemUpload = _ => { };
    /// <summary>SendRequestCube (@0x14188feb0).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>SaveIconImage(path) (@0x14186cc30, ugcmanager_1.cpp:1013): the icon's copy; the host's UgcManager.SaveIconImage.</summary>
    public Action<string> SaveIconImage = _ => { };

    // ---- state ----------------------------------------------------------------------------------------------------------
    /// <summary>m_itemId: the item an edit opens for (0 a new blueprint).</summary>
    public long ItemId { get; private set; }
    /// <summary>m_type: the file kind the upload dialog was last opened for (0xd1 icon, 9 image).</summary>
    public int Type { get; private set; }
    /// <summary>m_ready: bit 1 the name, 2 the icon, 4 the image.</summary>
    public int Ready { get; private set; }
    /// <summary>m_dirty: bit 1 the create button needs updating.</summary>
    public int Dirty { get; private set; }
    public UgcUploadCtrl Upload { get; private set; }
    public UgcBlueprintImageViewer Viewer { get; private set; }
    public UgcUploadFile Icon { get; private set; }
    public UgcUploadFile Image { get; private set; }
    /// <summary>m_item: the made item while the result box is up.</summary>
    public Ms2.Ui.Items.Item MadeItem { get; private set; }
    /// <summary>m_fee: the creation fee's price type and cost.</summary>
    public (int Currency, long Cost) Fee { get; private set; }

    object addIcon, addImage, create, input;

    string ByKey(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>OpenForItem (@0x140c36fe0): the item the dialog opens for; the host then opens the dialog.</summary>
    public void OpenForItem(long itemId) { ItemId = itemId; }

    /// <summary>OnLoadComplete (@0x140c35b30), see the class text.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        addIcon = Host.Child("m_addIcon");
        addImage = Host.Child("m_addImage");
        create = Host.Child("m_create");
        input = Host.Child("m_inputName");
        if (addIcon != null) Click(addIcon, OnAddIconClick);
        if (addImage != null) Click(addImage, OnAddImageClick);
        if (create != null) Click(create, () => OnCreateClick());
        if (input != null) Host.Invoke(input, "addEventListener", "change", (Func<object[], object>)(_ => { Host.RT.Guard("blueprint name", OnNameChanged); return null; }), false, 0, false);
        var row = Design(FeeDesignId);
        if (row == null) { Close(); return; }
        Fee = (row.PriceType, ItemId > 0 ? 0 : row.Price);
        int min = Model.Tables.UgcNameLengthMin, max = Model.Tables.UgcNameLengthMax;
        var data = new Dictionary<string, object>
        {
            ["ugcNameDefaultText"] = ClientFormat.Format(ByKey("s_ugc_itemedit_input_name"), min, max),
            ["ugcNameLengthMax"] = max,
            ["createFee"] = UgcItemEditDialogController.FormatPrice(Model, Fee.Currency, Fee.Cost),
        };
        Host.Invoke(Host.Entity, "initData", (object)data);
        Viewer = new UgcBlueprintImageViewer(Manager);
        Upload = new UgcUploadCtrl { Kind = UgcManager.BlueprintKind, Viewer = Viewer, ItemUid = ItemId, User = Manager.User() };
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("blueprint click", a); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>vfunc_26 (@0x140c369b0): the children forgotten, the upload and everything picked cleared, the upload dialog closed.</summary>
    public override void Close()
    {
        base.Close();
        addIcon = addImage = create = input = null;
        Type = 0;
        // The client's vfunc_26 (:5297) clears the current upload whatever it is; here only this dialog's own upload is cleared, so
        // an upload another dialog started meanwhile is kept (a deliberate deviation). A locked upload is left alone: its image
        // goes on to the server without the window.
        if (Upload != null && Manager.Current == Upload) Manager.SetCurrentUpload(null);
        Upload = null; Viewer = null; MadeItem = null; Icon = Image = null;
        Fee = default; ItemId = 0; Ready = 0; Dirty = 0;
        CloseImageUploadDialog();
    }

    /// <summary>CloseImageUploadDialog (@0x140c38150, :5473-5476): the upload dialog (0x4e56) is closed when it is up for kind 9.</summary>
    void CloseImageUploadDialog()
    {
        if (Manager.UploadDialog() is { OpenKind: UgcManager.BlueprintKind }) Manager.CloseDialog?.Invoke(UgcManager.UploadDialogId);
    }

    /// <summary>vfunc_72 (@0x140c37020), each frame: a dirty button state is applied.</summary>
    public void Tick()
    {
        if ((Dirty & 1) == 0) return;
        UpdateCreateButtonEnabled();
        Dirty &= ~1;
    }

    /// <summary>UpdateCreateButtonEnabled (@0x140c374b0): enabled while m_ready is 7 or more.</summary>
    void UpdateCreateButtonEnabled()
    {
        if (create != null) Host.Set(create, "enabled", Ready >= 7);
    }

    /// <summary>FUN_140c37360 (:5359-5363). The client returns on a null image without touching m_ready and sets the bit for any other
    /// (its CStringW test of the thumbnail is never false). Here a null image clears the bit and an empty thumbnail does not set it, so
    /// Create is not left enabled by a pick that was cleared (a deliberate bug fix).</summary>
    void SetReady(UgcUploadFile image, int mask)
    {
        if (image != null && image.ThumbnailPath.Length > 0) Ready |= mask; else Ready &= ~mask;
    }

    /// <summary>OnNameInputChanged: a typed name sets ready bit 1, an empty one clears it.</summary>
    public void OnNameChanged()
    {
        if (input == null) return;
        string text = Rt.ToString(Host.Get(input, "text")) ?? "";
        if (text.Length > 0) Ready |= 1; else Ready &= ~1;
        Dirty |= 1;
    }

    /// <summary>OnAddIconClick (@0x140c37540).</summary>
    public void OnAddIconClick() => AddClick(IconType, Icon);

    /// <summary>OnAddImageClick (@0x140c37620).</summary>
    public void OnAddImageClick() => AddClick(ImageType, Image);

    void AddClick(int type, UgcUploadFile file)
    {
        if (Host?.Entity == null || Upload == null) return;
        if (!Manager.ShowUploadInDialog(Upload)) return;
        Type = type;
        Upload.File = file;
    }

    /// <summary>
    /// FUN_140c381b0 (the viewer's preview): SetImage for the kind last opened. The movie takes setImage("icon" or "image", path);
    /// the icon's path is its thumbnail (and the icon is saved, SaveIconImage), the image's the file itself.
    /// </summary>
    public void PreviewFile(UgcUploadFile file)
    {
        if (Host?.Entity != null) SetImage(Type, file);
    }

    /// <summary>SetImage (@0x140c370a0, :5343-5356): always setImage(kind, path); a null file gives the path "" and a type that is
    /// neither the kind "".</summary>
    void SetImage(int type, UgcUploadFile file)
    {
        if (Host?.Entity == null) return;
        string kind = "", path = "";
        if (type == ImageType) { kind = "image"; path = file?.Path ?? ""; }
        else if (type == IconType)
        {
            kind = "icon"; path = file?.ThumbnailPath ?? "";
            if (path.Length > 0) SaveIconImage(path);
        }
        Host.Invoke(Host.Entity, "setImage", kind, path);
    }

    /// <summary>FUN_140c38240 (the viewer's restore): the picked image of the kind shows again.</summary>
    public void RestoreImage()
    {
        if (Upload == null || Manager.Current != Upload) return;
        // :5485-5496: the upload's file is the picked one of the kind even when none was picked (a cancelled pick is dropped).
        var image = Type == IconType ? Icon : Type == ImageType ? Image : null;
        Upload.File = image;
        SetImage(Type, image);
    }

    /// <summary>FUN_140c38400 (FileChosen): the upload dialog's picked file becomes the icon or the image, its ready bit is set.</summary>
    public void FileChosen()
    {
        if (Upload == null || Manager.Current != Upload) return;
        if (Type == IconType) { Icon = Upload.File; SetReady(Icon, 2); }
        else if (Type == ImageType) { Image = Upload.File; SetReady(Image, 4); }
        else return;
        Dirty |= 1;
    }

    string Name() => input == null ? "" : (Rt.ToString(Host.Get(input, "text")) ?? "").Trim();

    /// <summary>
    /// OnCreateClick (@0x140c37700): the upload dialog closes; a banned name shows the checker's message; the terms box follows (an
    /// edited item with no price line, a new blueprint with the fee).
    /// </summary>
    public bool OnCreateClick()
    {
        if (Host?.Entity == null || Upload == null) return false;
        CloseImageUploadDialog();
        string name = Name();
        if (BanText(name) is { } banned) { ShowData(MessageBoxQueue.Create(0, banned, null, "")); return false; }
        var item = Upload.ItemUid > 0 ? FindItem(Upload.ItemUid) : null;
        string price = item == null ? ClientFormat.Format(ByKey("s_ugc_item_edit_terms_price"), UgcItemEditDialogController.FormatPrice(Model, Fee.Currency, Fee.Cost)) : "";
        ShowTermsBox(10, ClientFormat.Format(ByKey("s_ugc_item_edit_terms"), price), ByKey("s_ugc_edit_terms_text_content"), OnTermsAnswer);
        return true;
    }

    /// <summary>FUN_140c37d50: no (1) keeps the form; else the viewer's name and, for an edited item, its proxy, then the upload is sent.</summary>
    bool OnTermsAnswer(int result, MessageBoxData box)
    {
        if (result == 1) return true;
        if (Upload == null || Viewer == null) return true;
        if (Image != null) Upload.File = Image;   // ensure kind 9 posts the picked banner image even if icon was picked second
        if (!Manager.SetCurrentUpload(Upload)) return true;   // locked: nothing is asked, so nothing is paid
        Viewer.Name = Name();
        var item = Upload.ItemUid > 0 ? FindItem(Upload.ItemUid) : null;
        if (item != null)
        {
            Viewer.BlueprintUid = item.BlueprintUid;   // FUN_140528540 (uiitemblueprintcreatedialog.cpp:5434)
            Viewer.ItemUid = item.Uid;
            Viewer.ItemId = item.Data?.Id ?? 0;
            SendItemUpload(Viewer);
        }
        else Send(new BlueprintUploadRequest());
        return true;
    }

    /// <summary>The host's item-gained chat line (MessengerBrowser.AddTakeItemLine); unset, none.</summary>
    public Action<Ms2.Ui.Items.Item, uint> ItemLine;

    /// <summary>
    /// OnItemEditComplete (@0x140c36b40, uiitemblueprintcreatedialog.cpp:5305): the server's made item; with this dialog's own upload
    /// current and its chained icon upload set (GetImage, <see cref="UgcUploadCtrl.ChainedImage"/>), the made item takes the icon
    /// capture file as its name (SetName of the common resource UGC_ICON_CAPTURE_FILE_FULL_PATH, :5314-5315) and the result box
    /// (type 0x11) shows it with the name; its first button clears the item's name and the made item and closes the dialog
    /// (FUN_140c37f90, :5446).
    /// </summary>
    public bool OnItemEditComplete(Ms2.Ui.Items.Item item)
    {
        if (item == null || Upload == null || Manager.Current != Upload || Upload.ChainedImage == null) return false;
        MadeItem = item;
        Manager.SetItemIconName(item, Manager.CaptureFilePath);
        string name = Name();
        var box = MessageBoxQueue.Create(0x11, ByKey("s_blueprint_msg_item_edit_complete"), null, "");
        ItemLine?.Invoke(item, item.Count);   // FUN_1412750f0(item, count, 0x2ba, 0x2b9) (:5319)
        box.SetItemEntry(item, name, 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);   // GetTrimmedName (:5320-5321)
        box.Callback = (r, _) =>
        {
            if (r == 0) { Manager.SetItemIconName(MadeItem, ""); MadeItem = null; ItemId = 0; Close(); }
            return true;
        };
        ShowData(box);
        return true;
    }
}
