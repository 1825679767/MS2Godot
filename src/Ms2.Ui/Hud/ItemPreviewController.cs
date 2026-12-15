using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemPreviewMgr::SetHudMode (@0x140d406d0, itempreview.cpp:929-947) cursor state machine: checks the cursor exists
/// before mutating <see cref="Active"/>, pairs <see cref="MouseCursorController.Lock"/> and
/// <see cref="MouseCursorController.Unlock"/> on every transition, and exposes <see cref="Exit"/> for Esc, field change,
/// logout, and HUD teardown so a locked preview cursor never outlives the scene.
/// </summary>
public sealed class ItemPreviewHudMode
{
    public bool Active { get; private set; }

    public void Set(bool on, MouseCursorController cursor)
    {
        if (on == Active) return;
        if (cursor == null) return;
        Active = on;
        if (on) { cursor.ChangeType(MouseCursorController.Preview); cursor.Lock(); }
        else { cursor.Unlock(); cursor.ChangeType(MouseCursorController.Hand); }
    }

    /// <summary>Clears preview HUD mode on Esc, field change, logout, or HUD teardown.</summary>
    public void Exit(MouseCursorController cursor)
    {
        if (!Active) return;
        Active = false;
        if (cursor == null) return;
        cursor.Unlock();
        cursor.ChangeType(MouseCursorController.Hand);
    }
}

/// <summary>
/// The item preview window, UIItemPreviewDialog (client/ms2/uiitempreviewdialog.cpp, UI id 0x4ec2, type name "ItemPreviewDialog",
/// movie uiitempreviewdialog) with the opening checks of ItemPreviewMgr::OpenPreview (@0x140d40120, itempreview.cpp:849)
/// and ItemPreview::InitWithItem / CreatePreviewItem / ApplyItemToAvatar (itempreview.cpp:80-662).
/// Resolves package items (ResolvePackage @0x141b48f90, uiugcitemeditdialog.cpp:2431), beauty coupons (ItemChangeBeauty,
/// itempreview.cpp:229-247), and gems including pet-skin gems (FUN_141b494f0 @0x141b494f0, uiugcitemeditdialog.cpp:2487),
/// drives the 3D avatar control (<see cref="AvatarControl"/> / <see cref="PetAvatar"/>), and builds the preview equipment
/// list (<see cref="Dress"/>) for the host's 3D render target (<see cref="AvatarKind"/>: Pc, Cube, Pet).
/// Camera presets: <see cref="ItemPreviewCamera"/> (SetupCameraForItem's angle per item kind and the PC camera's steps done).
/// Animation triggers of ApplyItemToAvatar (itempreview.cpp:604-612): an emotion item plays its emotion skill (<see cref="EmotionSkill"/>,
/// FUN_1418bce80), an instrument item its instrument's solo score (<see cref="InstrumentRow"/>, FUN_1418bcfc0 -> AvatarPC::PlayInstrument).
/// The top-most layer (UIItemPreviewDialog::vfunc_65, uiitempreviewdialog.cpp:97: SetTopMostLayer on a dialog that is already open) comes
/// of the host: it closes the open window and builds a new movie, which is added last and so is on top.
/// A skill item (type 5) takes ApplyItemToAvatar's first branch: FUN_1418bced0 -> AvatarPC::FUN_1409f42a0 enters StateGlide (state 0x1e) with
/// the item's glide row (<see cref="IsGlideItem"/>, <see cref="GlideItemId"/>): the idle sequence and the row's idle effect. Nothing more
/// plays of it: the glide's move is ClonePC::vfunc_68 (@0x141086ea0, clonepc.cpp:312) = false, which AvatarPC does not override, so the
/// preview avatar neither falls nor drifts and stays at its place. CAPTURE-ONLY: what retail's glide row looks like on screen (the
/// idle effect on the avatar).
/// </summary>
public sealed class ItemPreviewController : UiController
{
    public override string Movie => "uiitempreviewdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemPreviewDialog";
    /// <summary>UIItemPreviewDialog's ctor (@0x1412d5890, uiitempreviewdialog.cpp:64) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4ec2;
    /// <summary>The common strings: GetStringCommon ids of the notices and of the message.</summary>
    public const int NotPreviewableText = 0xf9, ExpiredText = 0xfa, NoSlotText = 0x9b8, PlainText = 0;
    /// <summary>FUN_1412d6330's slot: UIEquipIconContainer::EquipItem(0x81, ...) with an ASSlot(2) built by FUN_1409c3860(item,
    /// the local player, 0xd01).</summary>
    public const int EquipSlotIndex = 0x81, EquipSlotFlags = 0xd01;
    /// <summary>GEM_PETSKIN (itemgem.h): pet skin gem subtype resolved by FUN_141b494f0.</summary>
    public const int GemPetSkinType = 11;

    /// <summary>The avatar ItemPreview::InitWithItem (@0x140d3bc90, itempreview.cpp:116) makes for the shown data.</summary>
    public enum AvatarKind { None, Pc, Cube, Pet }

    /// <summary>FUN_141275260(id, 1, 1): the system notice text.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The avatar: a zoom command (ItemPreview::AvatarZoomIn / AvatarZoomOut), the cube's apply
    /// (ApplyPreviewToCube) and the movie's other avatar events; true when the host handled the event.</summary>
    public Action ZoomIn = () => { }, ZoomOut = () => { }, ApplyToCube = () => { };
    public Func<string, object[], bool> AvatarEvent;
    /// <summary>The server time (CItem::IsExpired).</summary>
    public Func<long> Now = () => 0;
    /// <summary>Rotation limit from Client::Constants (AvatarRotateLimit.FromConstants).</summary>
    public AvatarRotateLimit RotateLimit;
    public event Action Closed;

    /// <summary>ItemPreviewMgr::m_nArg (GetArg): the caller's mode (the shop passes 1).</summary>
    public int Arg { get; private set; }
    /// <summary>ItemPreview::m_spItem (GetSourceItem): the item that was asked for.</summary>
    public Item Source { get; private set; }
    /// <summary>ItemPreview::m_spPreview (GetPreviewItem): the item shown, null when nothing is.</summary>
    public Item Shown { get; private set; }
    /// <summary>ItemPreview::GetPreviewData (@0x140d3ce10, itempreview.cpp:270): resolved m_spData, else Shown.Data.</summary>
    public ItemData Data => resolvedData ?? Shown?.Data;
    /// <summary>The resolved package equip items (ItemPreview::m_packageItems, itempreview.cpp:129).</summary>
    public IReadOnlyList<ItemData> PackageItems => packageItems;
    /// <summary>Resolved package non-equip action/pet data (ItemPreview::m_spPackageData).</summary>
    public ItemData PackageActionData { get; private set; }
    /// <summary>Whether the PC preview falls back to a default gender avatar (UIAvatarPC(nAvatarGender, true),
    /// itempreview.cpp:126, :539-550) because a package matched nothing or an equip item disallows player gender/job.</summary>
    public bool UseDefaultAvatar { get; private set; }
    /// <summary>Gender for default UIAvatarPC(nAvatarGender, true) (itempreview.cpp:544-547): opposite of player gender
    /// when the resolved item disallows the player's gender, else the player's gender.</summary>
    public int AvatarGender { get; private set; }
    /// <summary>Whether the PC avatar keeps the player's worn equipment (FUN_140d3e450 bShowEquip, itempreview.cpp:533:
    /// false for gem subtype 5).</summary>
    public bool ShowPlayerEquip { get; private set; } = true;
    /// <summary>ItemPreview::m_spAvatar's kind; None: the client makes no avatar, so its listener never sends initData.</summary>
    public AvatarKind Avatar { get; private set; }
    /// <summary>Avatar drag/zoom state for Pc and Cube views (zero per-frame allocations).</summary>
    public AvatarControl AvatarControl { get; private set; }
    /// <summary>The PC camera's m_nStepsDone for the shown item (<see cref="ItemPreviewCamera.StepsDone"/>).</summary>
    public int StepsDone { get; private set; }
    /// <summary>ApplyItemToAvatar's emotion branch (itempreview.cpp:606-607): the emotion item's skill row, which FUN_1418bce80 enters on the
    /// PC avatar as an emotion state (PCBase::FUN_14166ed70, pcbase.cpp:3674); null for any other item.</summary>
    public Ms2.Ui.Skills.SkillData EmotionSkill { get; private set; }
    /// <summary>An instrument item's (type 0x17) instrument row and item id, for AvatarPC::PlayInstrument (FUN_1418bcfc0): the
    /// preview PC enters StatePlayInstrument; null for any other item or an instrument without a row.</summary>
    public InstrumentTable.Instrument? InstrumentRow { get; private set; }
    public int InstrumentItemId { get; private set; }
    /// <summary>ApplyItemToAvatar's first branch (itempreview.cpp:604-605): a skill item (type 5) enters the glide state on the PC avatar
    /// (FUN_1418bced0) with <see cref="GlideItemId"/> (CItemData::GetGlideItemId, itemdata.cpp:1189), its Table/glideData.xml row.</summary>
    public bool IsGlideItem { get; private set; }
    public int GlideItemId { get; private set; }
    /// <summary>Pet preview state for Pet views (reuses PetAvatarView).</summary>
    public PetPreviewAvatar PetAvatar { get; private set; }
    /// <summary>The message the window shows (m_message), "" before the movie is up.</summary>
    public string Message { get; private set; } = "";
    /// <summary>The equipment slot's object (the slot FUN_1409c3860 built), null before the movie shows it.</summary>
    public IReadOnlyList<(string, object)> EquipSlot { get; private set; }

    readonly List<ItemData> packageItems = new();
    ItemData resolvedData;
    bool closing;
    UiModel model;

    /// <summary>ItemPreviewMgr::OpenPreview's checks (the model is the opener's: the window has no host yet) and InitWithItem: false (0) for no item, no local player, a row that must not
    /// be previewed (notice 0xf9) or an expired item (notice 0xfa). On true the window may be shown.</summary>
    public bool Open(UiModel model, Item item, int arg)
    {
        if (item == null || model == null || !model.HasLocalPlayer) return false;
        this.model = model;
        var data = item.Data;
        if (data == null) return false;
        if (data.DoNotPreview != 0) { Notice(model.Tables.Common(NotPreviewableText)); return false; }
        if (IsExpired(item)) { Notice(model.Tables.Common(ExpiredText)); return false; }
        Arg = arg;
        return InitWithItem(item);
    }

    /// <summary>CItem::IsExpired (item.cpp:1303): an expiry time set and not after the server time.</summary>
    public bool IsExpired(Item item) => item.ExpiryTime > 0 && item.ExpiryTime <= Now();

    /// <summary>IsPackageItem (@0x141b49b50, uiugcitemeditdialog.cpp:2538): Type == 0x19 and not UGCMapPackage.</summary>
    public static bool IsPackageItem(ItemData d) => d != null && d.Type == 0x19 && d.FunctionName != "UGCMapPackage";

    /// <summary>
    /// ItemPreview::InitWithItem (@0x140d3bc90, itempreview.cpp:116-163): resolves package items (ResolvePackage),
    /// pet-skin gems (FUN_141b494f0), and beauty coupons (CreatePreviewItem), picks AvatarKind (Pc / Cube / Pet / None),
    /// and prepares the avatar control state.
    /// </summary>
    bool InitWithItem(Item item)
    {
        var itemData = item.Data;
        packageItems.Clear();
        resolvedData = null;
        PackageActionData = null;
        UseDefaultAvatar = false;
        ShowPlayerEquip = true;
        AvatarControl = null;
        PetAvatar = null;
        EmotionSkill = null;
        InstrumentRow = null;
        InstrumentItemId = 0;
        IsGlideItem = false;
        GlideItemId = 0;
        StepsDone = 0;

        if (IsPackageItem(itemData))
        {
            if (!ResolvePackage(itemData)) { packageItems.Clear(); resolvedData = null; PackageActionData = null; }
        }
        else if (itemData.IsGemItem)
        {
            resolvedData = ResolveGemData(item);
        }
        resolvedData ??= itemData;

        // CreatePreviewItem (@0x140d3c760, itempreview.cpp:221-265)
        var preview = CreatePreviewItem(item);
        if (preview == null) return false;

        // FUN_140d3de80 (:452): beauty coupon only gets PC avatar when its package has items (verified by CreatePreviewItem)
        Avatar = AvatarFor(resolvedData, model.Tables);
        if (Avatar == AvatarKind.Pc)
        {
            int playerGender = model.Player.Gender;
            int playerJob = model.Player.JobGroup;
            if (resolvedData.IsGemItem && resolvedData.GemSubtype == 5) ShowPlayerEquip = false;   // FUN_140d3e450 :533
            // FUN_140d3e450 (itempreview.cpp:539-550): default UIAvatarPC(nAvatarGender, true) when package matched
            // nothing or single equip item is disallowed for the player's gender or job.
            if (!UseDefaultAvatar && resolvedData.IsEquip && (!resolvedData.IsGenderAllowed(playerGender) || !resolvedData.IsJobAllowed(playerJob)))
                UseDefaultAvatar = true;
            AvatarGender = resolvedData.IsGenderAllowed(playerGender) ? playerGender : (playerGender == 1 ? 0 : 1);
            // a copy of the player is made facing PlayerStartZ (FUN_1418b9e40); SetupCameraForItem then turns it (vfunc_19)
            AvatarControl = new AvatarControl(RotateLimit ?? new AvatarRotateLimit(0f, 360f), 0f, 0f, AvatarControl.PlayerStartZ);
            if (ItemPreviewCamera.Angle(resolvedData, model.Tables) is { } angle) AvatarControl.Face(angle);
            StepsDone = ItemPreviewCamera.StepsDone(resolvedData);
            if (resolvedData.IsSkillItem) { IsGlideItem = true; GlideItemId = resolvedData.GlideItemId; }
            else if (resolvedData.IsEmotionItem) EmotionSkill = model.Tables.Skills.GetSkillData((uint)resolvedData.SkillId);
            if (!resolvedData.IsSkillItem && !resolvedData.IsEmotionItem && ItemPreviewCamera.IsInstrumentItem(resolvedData) && resolvedData.InstrumentId > 0)
            {
                InstrumentRow = model.Tables.Instruments.FindInstrument(resolvedData.InstrumentId);
                InstrumentItemId = resolvedData.Id;
            }
        }
        else if (Avatar == AvatarKind.Cube)
        {
            AvatarControl = new AvatarControl(new AvatarRotateLimit(0f, 360f), 0f, 0f, 0f);
            if (ItemPreviewCamera.Angle(resolvedData, model.Tables) is { } angle) AvatarControl.Face(angle);
        }
        else if (Avatar == AvatarKind.Pet)
        {
            var petRow = resolvedData.PetId != 0 ? model.Tables.Pets.Find((uint)resolvedData.PetId) : null;
            PetAvatar = new PetPreviewAvatar(petRow);
        }

        Source = item;
        Shown = preview;
        return true;
    }

    /// <summary>FUN_1418bf430 / FUN_1418bf500 (uiavatarbase.cpp:2199-2243): recursively walks a package item's drop box
    /// (up to depth 3) via unfiltered ItemDropTable::GetBoxItems(nGroup, kDrops), splitting drops into equip items
    /// (FUN_14053cbc0) and other items.</summary>
    void CollectPackageDrops(int depth, ItemData d, List<ItemData> equips, List<ItemData> others)
    {
        if (depth > 3 || d == null) return;
        int boxId = ItemTooltip.BoxId(d, model.Tables);
        if (boxId == 0) return;
        var drops = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        model.Tables.IndividualDrops.GetBoxItems(boxId, drops);
        for (int i = 0; i < drops.Count; i++)
        {
            int id = drops[i].Entry.ItemId;
            if (id == d.Id) continue;
            var child = model.Tables.Items.Get(id);
            if (child == null) continue;
            if (child.Type != 0x19)
            {
                if (child.IsEquip) equips.Add(child);
                else others.Add(child);
            }
            else
            {
                CollectPackageDrops(depth + 1, child, equips, others);
            }
        }
    }

    /// <summary>ResolvePackage (@0x141b48f90, uiugcitemeditdialog.cpp:2431-2483): collects package drops, filters equip
    /// items by the player's gender and job (matched vs others), and selects previewable package action/pet items via
    /// FindPreviewablePackageItem (@0x141b49860, :2513).</summary>
    bool ResolvePackage(ItemData data)
    {
        var equips = new List<ItemData>();
        var others = new List<ItemData>();
        CollectPackageDrops(0, data, equips, others);
        if (equips.Count == 0 && others.Count == 0) return false;

        int gender = model.Player.Gender;
        int job = model.Player.JobGroup;
        var matched = new List<ItemData>();
        var unmatched = new List<ItemData>();
        for (int i = 0; i < equips.Count; i++)
        {
            var e = equips[i];
            if (e.IsGenderAllowed(gender) && e.IsJobAllowed(job)) matched.Add(e);
            else unmatched.Add(e);
        }

        if (matched.Count > 0 || unmatched.Count > 0)
        {
            UseDefaultAvatar = matched.Count == 0;
            var selected = UseDefaultAvatar ? unmatched : matched;
            packageItems.AddRange(selected);
            if (selected.Count > 0) resolvedData = selected[0];
            if (others.Count > 0 && !UseDefaultAvatar)
            {
                var pkg = FindPreviewablePackageItem(others, skipPet: true);
                if (pkg != null) { resolvedData = pkg; PackageActionData = pkg; }
            }
        }
        else
        {
            var pkg = FindPreviewablePackageItem(others, skipPet: false);
            if (pkg != null)
            {
                if (IsActionItem(pkg)) PackageActionData = pkg;
                resolvedData = pkg;
            }
        }
        return true;
    }

    /// <summary>FindPreviewablePackageItem (@0x141b49860, uiugcitemeditdialog.cpp:2513-2534): first previewable emotion,
    /// ride, type-0x17, skill, or (when !skipPet) pet item in the package's non-equip drops.</summary>
    internal static ItemData FindPreviewablePackageItem(List<ItemData> others, bool skipPet)
    {
        for (int i = 0; i < others.Count; i++)
        {
            var d = others[i];
            if (d == null || d.DoNotPreview != 0) continue;
            if (d.IsEmotionItem || d.IsRideItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsSkillItem) return d;
            if (!skipPet && d.IsPetItem) return d;
        }
        return null;
    }

    /// <summary>FUN_141b494f0 (@0x141b494f0, uiugcitemeditdialog.cpp:2487-2509): for a pet-skin gem (type 11), looks up
    /// the pet in CPetDataTable and returns the pet's ItemData row so InitWithItem opens a Pet avatar.</summary>
    ItemData ResolveGemData(Item item)
    {
        var d = item.Data;
        if (!d.IsGemItem) return null;
        int gemType = item.Record is { GemType: not 0 } ? item.Record.GemType : d.GemSubtype;
        if (gemType != GemPetSkinType) return null;
        int petId = item.Record is { GemPetId: not 0 } ? item.Record.GemPetId : d.Param1;
        if (petId <= 0) return null;
        var pet = model.Tables.Pets.Find((uint)petId);
        if (pet == null) return null;
        return model.Tables.Items.Get((int)pet.GetItemId());
    }

    /// <summary>ItemPreview::CreatePreviewItem (@0x140d3c760, itempreview.cpp:221-265): for ItemChangeBeauty, resolves
    /// the first coupon item from the beauty shop package (FUN_1406e5af0); for gems, clones with gem type/id populated;
    /// otherwise clones the item.</summary>
    Item CreatePreviewItem(Item item)
    {
        var d = item.Data;
        if (d.FunctionName == "ItemChangeBeauty")
        {
            if (d.FunctionArgs.Count == 0) return null;
            int packageId = d.FunctionArgInt(0, 0);
            if (packageId == 0) return null;
            var coupons = model.Tables.BeautyCoupons.CouponsOf((uint)packageId);
            for (int i = 0; i < coupons.Length; i++)
            {
                if (model.Tables.Items.Get((int)coupons[i]) is { } entry)
                {
                    var created = Item.Create(model.Tables.Items, entry.Id, Math.Max(1, entry.Rank));
                    if (created != null) return created;
                }
            }
            return null;
        }
        if (d.IsGemItem)
        {
            var copy = Item.Create(model.Tables.Items, d.Id, item.Rarity);
            if (copy == null) return null;
            copy.Uid = item.Uid;
            copy.Record = item.Record != null ? item.Record.Clone() : new EquipItem { Id = d.Id, Uid = item.Uid, Rarity = item.Rarity, Amount = 1 };
            if (copy.Record.GemType == 0) { copy.Record.GemType = (byte)d.GemSubtype; copy.Record.GemId = d.Param1; }
            return copy;
        }
        return item;
    }

    /// <summary>
    /// ItemPreview::ApplyItemToAvatar (@0x140d3eb30, itempreview.cpp:594-662): produces the equipment list for the 3D PC
    /// avatar by starting from the player's own equipment (or empty when !ShowPlayerEquip), unequipping any slots covered
    /// by the preview item(s) (with 0x13 OH mapping to slot 5 RH), and equipping the preview item(s).
    /// </summary>
    public List<EquipItem> Dress(IReadOnlyList<EquipItem> own)
    {
        var worn = new List<EquipItem>();
        if (ShowPlayerEquip && own != null)
            for (int i = 0; i < own.Count; i++) worn.Add(own[i]);
        if (model == null || Shown == null) return worn;
        var models = model.Tables.ItemModels;

        void ApplyOne(ItemData d, EquipItem sourceRec, int rarity)
        {
            if (d == null || !d.IsEquip) return;
            var m = models.Get(d.ItemPreset);
            int primarySlot = 0;
            if (m != null && m.SlotTypes.Count > 0)
            {
                for (int i = 0; i < m.SlotTypes.Count; i++)
                {
                    int t = m.SlotTypes[i] == 0x13 ? 5 : m.SlotTypes[i];
                    if (primarySlot == 0) primarySlot = t;
                    for (int w = worn.Count - 1; w >= 0; w--)
                        if ((int)worn[w].Slot == t) worn.RemoveAt(w);
                }
            }
            if (primarySlot == 0) return;
            var eq = sourceRec != null ? sourceRec.Clone() : new EquipItem { Id = d.Id, Rarity = rarity, Amount = 1 };
            eq.Slot = (EquipSlot)primarySlot;
            worn.Add(eq);
        }

        if (packageItems.Count > 0)
        {
            for (int i = 0; i < packageItems.Count; i++) ApplyOne(packageItems[i], null, Math.Max(1, packageItems[i].Rank));
        }
        else if (Shown.Data.IsEquip)
        {
            ApplyOne(Shown.Data, Shown.Record, Shown.Rarity);
        }
        return worn;
    }

    /// <summary>InitWithItem's choice (itempreview.cpp:141-146): FUN_140d3de80's kinds get the PC avatar (FUN_140d3e450), an
    /// install item the cube (CreateCubeAvatar), a pet the pet (CreatePetAvatar); anything else none.</summary>
    public static AvatarKind AvatarFor(ItemData d) => AvatarFor(d, null);

    static AvatarKind AvatarFor(ItemData d, GameTables tables) =>
        WearsOnPc(d, tables) ? AvatarKind.Pc : d.IsInstallItem ? AvatarKind.Cube : d.IsPetItem ? AvatarKind.Pet : AvatarKind.None;

    /// <summary>ItemPreview::FUN_140d3de80 (itempreview.cpp:452): an equipment item (FUN_14053cbc0), type 0x18 (FUN_14053ce40),
    /// a skill item, type 0x17 (FUN_14053cd50), a ride item, a gem of subtype 5, 8 or 6 (FUN_14053e900), or an ItemChangeBeauty
    /// coupon whose package has items.</summary>
    static bool WearsOnPc(ItemData d, GameTables tables)
    {
        if (d.IsEquip || d.IsEmotionItem || d.IsSkillItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsRideItem || d.GemSubtype is 5 or 8 or 6)
            return true;
        if (d.FunctionName == "ItemChangeBeauty" && tables != null && d.FunctionArgs.Count > 0)
        {
            int packageId = d.FunctionArgInt(0, 0);
            return packageId != 0 && tables.BeautyCoupons.CouponsOf((uint)packageId).Length > 0;
        }
        return false;
    }

    /// <summary>FUN_141b48710 (uiugcitemeditdialog.cpp:2300): type 0x18, a skill item, type 0x17 or a ride item.</summary>
    static bool IsActionItem(ItemData d) => d.IsEmotionItem || d.IsSkillItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsRideItem;

    /// <summary>FUN_141b487f0 (uiugcitemeditdialog.cpp:2311): no action list for FUN_141b48710's kinds or a gem of subtype 5, 8
    /// or 6; true for anything else.</summary>
    public static bool ShowsActionList(ItemData d) => !IsActionItem(d) && d.GemSubtype is not (5 or 8 or 6);

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Source == null) { Close(); return; }       // m_30 == 0: vfunc_67 (the preview cleared)
        LoadRenderTarget();
        ShowItem();
        InitData();
    }

    /// <summary>
    /// vfunc_25 (@0x1412d5cb0, :132), the avatar's draw into the render target: m_message is the no-slot text 0x9b8 when the
    /// caller's mode is not 0 and the shown item's model has a palette (CItemData::FUN_14053e260) with no first default colour
    /// (FUN_14053e2b0(0) == -1), else common 0; then the source item's equipment slot (FUN_1412d6330). The client runs it
    /// at each draw of the avatar; with no avatar here it runs once, when the movie is up.
    /// </summary>
    void ShowItem()
    {
        bool noSlot = Shown != null && Arg != 0 && model.Tables.ItemModels.ForItem(Shown.Data) is { Palette: not 0 } m && m.DefaultColor(0) == -1;
        Message = model.Tables.Common(noSlot ? NoSlotText : PlainText) ?? "";
        if (Host?.Child("m_message") is not { } text) return;
        Host.Set(text, "text", Message);
        ShowEquipSlot(Source);
    }

    /// <summary>
    /// FUN_1412d6330 (:221): nothing without the item or m_equip (OnLoadComplete makes it over "m_equipContainer"). The slot is
    /// an ASSlot(2) from FUN_1409c3860(item, the local player, 0xd01); UIEquipIconContainer::EquipItem(0x81) makes the icon with
    /// the clip's equipItem(0x81, slot) (CreateEquipIcon, uiequipiconcontainer.cpp:149; a later draw's ChangeEquipIcon :170
    /// does not happen here, see <see cref="ShowItem"/>); then the icon's tooltip is GetItemTooltip
    /// (ASEquipIcon::FUN_1409b9240: ASUIComponent::SetGetTooltipFunction, asuicomponent.cpp:202, setGetTooltipFunction then
    /// RegisterTooltip).
    /// </summary>
    void ShowEquipSlot(Item item)
    {
        if (item == null || Host.Child("m_equipContainer") is not { } clip) return;
        var slot = new List<(string, object)>();
        ItemSlot.Build(slot, item, model.HasLocalPlayer, EquipSlotFlags, model);
        EquipSlot = slot;
        var value = Host.Obj(slot.ToArray());
        var icon = Host.Invoke(clip, "equipItem", (uint)EquipSlotIndex, value);
        if (Rt.IsNullish(icon)) return;
        Host.Invoke(icon, "setGetTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("getTooltip", (_, _) => Host.ToAs(GetItemTooltip()))));
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", icon);   // RegisterTooltip: FUN_1422c6380
    }

    /// <summary>GetItemTooltip (@0x1412d66e0, :240): the source item with a local player, ASTooltip(player, 2, 2) filled by
    /// FUN_1409e0d40, align 5; null (no return value) otherwise.</summary>
    public AsTooltip GetItemTooltip()
    {
        if (Source == null || model == null || !model.HasLocalPlayer) return null;
        var tip = new ItemTooltip(model, 2) { Localize = k => Host?.Player.Translate?.Invoke(k) ?? k };
        if (!tip.Fill(Source)) return null;
        tip.Data.SetTooltipAlign(5);
        return tip.Data;
    }

    /// <summary>vfunc_o178_1 (:175), the avatar's "loaded" event: the render target again, then initData; for an AvatarPC its
    /// showActionList (FUN_141b487f0 of the shown data, true without one). No avatar, no event: nothing is sent.</summary>
    void InitData()
    {
        if (Host?.Entity == null || Avatar == AvatarKind.None) return;
        var data = Avatar == AvatarKind.Pc && Data != null ? Host.Obj(("showActionList", ShowsActionList(Data))) : Host.Obj();
        Host.Invoke(Host.Entity, "initData", data);
    }

    /// <summary>LoadRenderTarget / UnloadRenderTarget (@0x1412d6270, @0x1412d62d0).</summary>
    void LoadRenderTarget() { if (Host?.Entity != null) Host.Invoke(Host.Entity, "loadRenderTarget"); }
    void UnloadRenderTarget() { if (Host?.Entity != null) Host.Invoke(Host.Entity, "unloadRenderTarget"); }

    /// <summary>vfunc_28 (@0x1412d5c40): UIDialog::vfunc_28 first (onclosedialog), then the movie's avatar events go to the preview's
    /// avatar (ItemPreviewMgr::HandleAvatarEvent @0x140d409e0 -> ItemPreview::OnAvatarEvent @0x140d3d580 -> UIAvatarBase::vfunc_27
    /// @0x1418b9390: OnAvatarMouseDown, OnAvatarMouseWheel, OnAvatarMouseMove; UIAvatarPC::vfunc_27 @0x1418bac20: OnAvatarSkinColor,
    /// OnAvatarClickPose). The client answers no other callback; the host's avatar takes these five.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclosedialog":
                return base.OnCallback(name, args);
            case "onavatarmousedown":
            case "onavatarmousewheel":
            case "onavatarmousemove":
            case "onavatarskincolor":
            case "onavatarclickpose":
                if (AvatarEvent != null && AvatarEvent(name, args)) return true;
                if (Avatar == AvatarKind.Pet && PetAvatar != null) return PetAvatar.OnCallback(name, args);
                if (AvatarControl == null) return false;
                return Avatar == AvatarKind.Pc ? AvatarControl.OnPcCallback(name, args) : AvatarControl.OnCallback(name, args);
            default:
                return base.OnCallback(name, args);
        }
    }

    /// <summary>vfunc_26 / vfunc_67: the render target released, the preview cleared.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        UnloadRenderTarget();
        Source = Shown = null;
        resolvedData = null;
        PackageActionData = null;
        packageItems.Clear();
        AvatarControl = null;
        PetAvatar = null;
        EmotionSkill = null;
        InstrumentRow = null;
        InstrumentItemId = 0;
        IsGlideItem = false;
        GlideItemId = 0;
        StepsDone = 0;
        base.Close();
        Closed?.Invoke();
    }
}
