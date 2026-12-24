using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The merat market's five preview avatars (InitAvatars @0x1412f7e40, uimeratmarketdialog.cpp:2611; GetPreview / FindPreview):
/// 0 the player's own avatar (m_spAvatarPC, <see cref="MeratMarketDialogController.AvatarPreview"/>), 1 the default body of the
/// other gender (m_spMyAvatarPC, <see cref="MeratMarketDialogController.MyAvatarPreview"/>), 2 the cube (UIAvatarCube,
/// <see cref="MeratMarketDialogController.CubeItem"/>), 3 the ridee and 4 the pet (UIAvatarPet,
/// <see cref="MeratMarketDialogController.PetAvatar"/>). ShowAvatarItem (:5050) makes one of them the shown avatar
/// (m_spAvatar) and turns it to its preview angle; its dirty bit 0x20 sets the shown avatar's camera at the next update
/// (EquipPreview @0x141308620, :5110, with bB), here <see cref="MeratMarketDialogController.FlushAvatar"/> at the end of the
/// selection.
/// </summary>
public sealed partial class MeratMarketDialogController
{
    /// <summary>m_spMyAvatarPC: the other gender's default body the products the player cannot wear are put on (index 1).</summary>
    public ShopAvatarPreview MyAvatarPreview { get; private set; }
    /// <summary>The install item the cube avatar (index 2) shows (PreviewCubeProduct: SetPreview(2, new UIAvatarCube(data))).</summary>
    public ItemData CubeItem { get; private set; }
    /// <summary>The pet avatar (index 4, CreatePetAvatar); its row is null until a pet item is shown.</summary>
    public PetPreviewAvatar PetAvatar { get; private set; }
    /// <summary>The pet item the pet avatar shows (UIAvatarPet::SetItemData).</summary>
    public ItemData PetItem { get; private set; }
    /// <summary>The shown avatar's camera (EquipPreview's bB branch); null for an avatar with no object.</summary>
    public MeratPreviewCamera Camera { get; private set; }
    /// <summary>A ride item's ridee collision depth (the riding table's collision.depth of its ridee); null: none known
    /// (EquipPreview's scale is 1.1 then).</summary>
    public Func<ItemData, float?> RideeCollisionDepth = _ => null;
    /// <summary>Raised when the shown avatar or its camera changed (the host switches its view).</summary>
    public event Action AvatarShown;

    /// <summary>Dirty bit 0x20 and m_spItemData2: the item the shown avatar's camera is set for.</summary>
    bool cameraDirty;
    ItemData cameraData;

    /// <summary>The avatar kind of a preview index (UIAvatarBase vfunc_0): 1 the two PC avatars, 2 cube, 3 ridee, 4 pet.</summary>
    public static int AvatarKindOf(int index) => index switch { 2 => 2, 3 => 3, 4 => 4, _ => 1 };

    /// <summary>The turn and zoom control of a preview index: the pet avatar's own, else the dialog's.</summary>
    public AvatarControl ControlOf(int index) => index == 4 && PetAvatar != null ? PetAvatar.Control : Avatar;

    /// <summary>The PC avatar of index 0 or 1, else null.</summary>
    public ShopAvatarPreview PcPreview(int index) => index switch { 0 => AvatarPreview, 1 => MyAvatarPreview, _ => null };

    /// <summary>EquipPreview's first test: the avatar has an object (a PC always; the cube an item; the ridee a row, never
    /// given here; the pet a row).</summary>
    public bool HasObject(int index) => index switch
    {
        0 or 1 => true,
        2 => CubeItem != null,
        4 => PetAvatar?.Row != null,
        _ => false,
    };

    /// <summary>
    /// CreatePreviewAvatar's items (avatarpc.cpp:441-454) for m_spMyAvatarPC (UIAvatarPC(nGender) -> CreatePreviewAvatar(nGender,
    /// 10000), uiavatarbase.cpp:907): the AvatarDefaultItemMale list for gender 0, else AvatarDefaultItemFemale, split by ", "
    /// (XmlSplit); an id with no item data is skipped (FUN_140523c40 fails). On the data sets seen a hair and a face only.
    /// </summary>
    public static List<int> DefaultBodyItemIds(GameTables t, int gender)
    {
        var ids = new List<int>();
        if (t == null) return ids;
        string list = gender == 0 ? t.AvatarDefaultItemMale : t.AvatarDefaultItemFemale;
        foreach (var part in (list ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, out int id) && id != 0 && t.Items.Get(id) != null) ids.Add(id);
        return ids;
    }

    /// <summary>The other gender's default body's items (<see cref="DefaultBodyItemIds"/> of <see cref="MyAvatarPreview"/>'s gender).</summary>
    public List<int> OtherBodyItemIds() => DefaultBodyItemIds(Model?.Tables, MyAvatarPreview?.Gender() ?? (PlayerGender() == 0 ? 1 : 0));

    void InitAvatarSet()
    {
        MyAvatarPreview = new ShopAvatarPreview(Model?.Tables.ItemModels, Model?.Tables)
        {
            Gender = () => PlayerGender() == 0 ? 1 : 0, Job = PlayerJob, Now = Buyer.ServerTime, WeaponFilter = () => WeaponFilter,
        };
        PetAvatar = new PetPreviewAvatar(null);
        CubeItem = null;
        PetItem = null;
        cameraDirty = false;
        cameraData = null;
        Camera = MeratPreviewCamera.For(1, null, Model?.Tables, RideeCollisionDepth);
    }

    void ResetAvatarSet()
    {
        MyAvatarPreview?.ShowMyEquip();
        MyAvatarPreview = null;
        PetAvatar = null;
        CubeItem = null;
        PetItem = null;
        Camera = null;
        cameraDirty = false;
        cameraData = null;
    }

    /// <summary>
    /// ShowAvatarItem (@0x1413082d0, :5050): another avatar than the shown one is a change (the others hidden); else a change
    /// is no item, no shown item or another item type. With an object, a kind other than m_29c is a change too; a change marks
    /// the camera (dirty 0x20, m_spItemData2 = the item); then EquipPreview(avatar, item, bA, !bB) turns the avatar to its
    /// angle: FUN_141b48480 of the item's type and its model's first group type, without an item of the avatar's preview kind.
    /// The shown avatar becomes this one.
    /// </summary>
    void ShowAvatarItem(int index, int kind, ItemData d, bool changed)
    {
        if (index != ModelIndex) changed = true;
        if (!changed) changed = d == null || previewItemData == null || d.Type != previewItemData.Type;
        if (HasObject(index))
        {
            if (PreviewKind != kind) changed = true;
            if (changed)
            {
                cameraDirty = true;
                cameraData = d;
            }
            ControlOf(index)?.Face(PreviewAngleOf(index, d));
        }
        else
        {
            // No avatar object (:2375 skipped): the views were let go of the model view, nothing is shown, no camera.
            cameraDirty = true;
            cameraData = null;
        }
        ModelIndex = index;
    }

    /// <summary>EquipPreview's angle with bA (:5170-5178): the item's FUN_141b48480(type, first group type), else the avatar's
    /// preview kind's.</summary>
    float PreviewAngleOf(int index, ItemData d)
    {
        if (d == null) return RideeAvatar.PreviewAngle(UgcItemEditDialogController.PreviewKind(AvatarKindOf(index)));
        int group = d.ItemPreset != 0 ? Model?.Tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0 : 0;
        return RideeAvatar.PreviewAngle(d.Type, group);
    }

    /// <summary>The update's dirty 0x20 (EquipPreview(m_spAvatar, m_spItemData2, false, true)): the shown avatar's camera,
    /// then the host is told.</summary>
    void FlushAvatar()
    {
        if (cameraDirty)
        {
            cameraDirty = false;
            Camera = HasObject(ModelIndex)
                ? MeratPreviewCamera.For(AvatarKindOf(ModelIndex), cameraData, Model?.Tables, RideeCollisionDepth)
                : null;
            cameraData = null;
            // the model view takes the preset (m_spModelView->vfunc_13(kCamera), :5160): the zoom starts over from the
            // camera's steps done, the avatar keeps the angle ShowAvatarItem gave it
            if (Camera != null) ControlOf(ModelIndex)?.ResetCamera();
        }
        AvatarShown?.Invoke();
    }

    /// <summary>
    /// GetAvatarForItem (@0x14130b5b0, :5567): an action item (FUN_141b48710) the player's avatar; a pet item the pet avatar;
    /// an install item the cube; with no local player none; an item the player passes the weapon filter for the player's
    /// avatar, else the other gender's body.
    /// </summary>
    public int? AvatarIndexForItem(ItemData d)
    {
        if (d == null) return null;
        if (ItemPackagePreview.IsActionItem(d)) return 0;
        if (d.IsPetItem) return 4;
        if (d.IsInstallItem) return 2;
        if (Model == null || !Model.HasLocalPlayer) return null;
        return WeaponFilter.Passes(Model.Player.Gender, Model.Player.JobGroup, d) ? 0 : 1;
    }

    /// <summary>
    /// CreateItemAvatar (@0x1412f84e0, :2390): CreatePreviewAvatar (:2403), an emotion, ride, instrument or skill item put on the
    /// player's avatar (ShowLapenshardItem / CreateCubeAvatar / ShowBlueprintItem / ShowFurnitureItem), else for a pet item
    /// CreatePetAvatar (:2243): the pet avatar's row of the item's pet id. The index of the avatar, null for none;
    /// <paramref name="shown"/> the item the icon is made of.
    /// </summary>
    int? CreateItemAvatar(ItemData d, out Item shown)
    {
        shown = null;
        if (d == null) return null;
        if (d.IsEmotionItem || d.IsRideItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsSkillItem)
        {
            var item = Item.Create(d, 1);
            var av = AvatarPreview;
            shown = av != null && av.TryOnItem(item, out var worn) ? worn ?? item : WornOrSelf(av, item);
            return 0;
        }
        if (!d.IsPetItem || PetAvatar == null) return null;
        PetAvatar.SetPet(Model?.Tables.Pets.Find((uint)d.PetId));
        PetItem = d;
        shown = Item.Create(d, 1);
        return 4;
    }

    /// <summary>The worn item of the same id (TryOnItem refuses an item already worn), else the item.</summary>
    static Item WornOrSelf(ShopAvatarPreview av, Item item)
    {
        if (av != null)
            foreach (var w in av.Items)
                if (w.ItemId == item.ItemId) return w;
        return item;
    }

    /// <summary>
    /// The preview paths of OpenProduct (@0x1412f07e0, :1752-1772) after the placeable one: the cube (PreviewCubeProduct, :1915)
    /// shows the install item on the cube avatar without dressing the player; the action, score and type 0x16 paths dress the
    /// player's avatar; an equip (PreviewEquipProduct, :131) dresses the avatar of its index (<see cref="OpenProductSlot"/>),
    /// the player's or the other gender's body.
    /// </summary>
    void OpenProduct(MeratProduct product, ItemData d, Item item)
    {
        if (ItemPackagePreview.IsPackageItem(d)) { PreviewBoxProduct(product, d, item); return; }
        if (OpenProductSlot(d) is not { } at) return;
        Item shown = item;
        int slot = ShopController.IconClass(d);
        var pieces = new List<Item>();
        MakeRoomFor(at.Kind);
        if (at.Index == 2) CubeItem = d;
        else if (PcPreview(at.Index) is { } pc)
        {
            int hand = 0;
            if (slot == 0 && !pc.IsItemWorn(item) && IconsOf(at.Kind) is { } icons)
                hand = ShopAvatarPreview.HandSlot(d, icons.ContainsKey(4), icons.ContainsKey(5), lastHand[at.Kind]);
            shown = PutOn(pc, item, hand, at.Kind, slot);
            pieces.Add(shown);
            if (slot == 0) slot = shown.Slot;
        }
        SetIcon(at.Kind, slot, shown, product, CurrentSearchId(), pieces);
        ShowPreviewSlot(at.Index, at.Kind, product, d);
    }

    /// <summary>
    /// PreviewBoxProduct (@0x1412f0b40, :1947-2021), a placeable item: its drop box walked (FUN_1418bf430,
    /// <see cref="SplitBoxItems"/>); nothing is no preview. The equips split for the box (SplitEquipItems with its data,
    /// FUN_141b48a20): the ones the player wears dress the player's avatar, else the rest dress the other gender's body
    /// (FUN_1418bb2a0 -> FUN_1418bb3f0, a new item of each), the first of them the shown item; beside them on the player's
    /// avatar the first previewable plain drop that is not a pet is made (CreateItemAvatar) and shown instead. With no
    /// equips the first previewable plain drop, a pet too, is made on its own avatar. The box takes one icon (AddPreviewSlot
    /// event 0x79) of the shown item's slot kind on that avatar.
    /// </summary>
    void PreviewBoxProduct(MeratProduct product, ItemData box, Item boxItem)
    {
        if (box?.Type != 0x19 || Model == null) return;
        var first = new List<ItemData>();
        var second = new List<ItemData>();
        SplitBoxItems(0, box, first, second);
        if (first.Count == 0 && second.Count == 0) return;
        var equip = new List<ItemData>();
        var other = new List<ItemData>();
        SplitEquipItems(box, first, equip, other);
        ItemData pick;
        int index;
        var pieces = new List<Item>();
        if (equip.Count != 0 || other.Count != 0)
        {
            if (!Model.HasLocalPlayer) return;
            bool main = equip.Count != 0;
            index = main ? 0 : 1;
            var pc = PcPreview(index);
            if (pc == null) return;
            var items = main ? equip : other;
            pick = items[0];
            if (second.Count != 0 && main && ItemPackagePreview.FindPreviewable(second, true) is { } o) pick = o;
            MakeRoomForBox(SlotKindOf(index, pick));
            foreach (var d in items) pieces.Add(PutOn(pc, Item.Create(d, 1)));
            if (!ReferenceEquals(pick, items[0]) && CreateItemAvatar(pick, out var plain) != null) pieces.Add(plain);
        }
        else
        {
            pick = ItemPackagePreview.FindPreviewable(second, false);
            if (pick == null || AvatarIndexForItem(pick) is not { } at) return;
            MakeRoomForBox(SlotKindOf(at, pick));
            if (CreateItemAvatar(pick, out var plain) is not { } made) return;
            index = made;
            pieces.Add(plain);
        }
        SetIcon(SlotKindOf(index, pick), IconBox, boxItem, product, CurrentSearchId(), pieces);
        ShowPreviewSlot(index, SlotKindOf(index, pick), product, pick);
    }
}

/// <summary>
/// The camera EquipPreview (@0x141308620, uimeratmarketdialog.cpp:5110-5183) gives the shown avatar with bB: the preset of its
/// kind (ApplyCharCamera / ApplyCubeCamera / ApplyRideeCamera, uiugcitemeditdialog.cpp:2270-2296: target the Lookat constant,
/// eye the Pos constant, the closest distance (m_fMaxDistance) the MinDistance constant, the zoom speed the ZoomVelocity
/// constant; the ctor's farthest 0, 1 step, none done), then per kind:
/// <list type="bullet">
/// <item>Cube (2): the eye added to the target, angle 135.</item>
/// <item>Ridee (3): angle 270; with a ridee item the eye scaled by its ridee's collision depth x 0.018 (1.1 without a depth)
/// and the farthest 300.</item>
/// <item>Pet (4): angle 300, the farthest 300.</item>
/// <item>PC (1): the farthest 1000, 5 steps, the eye added to the target, 2 steps done for an action item (FUN_141b48710) or a
/// score item, angle 270.</item>
/// </list>
/// The avatar sits at the origin, so the target's object offset adds nothing.
/// </summary>
public sealed record MeratPreviewCamera(int AvatarKind, (float X, float Y, float Z) Target, (float X, float Y, float Z) Eye,
    float Farthest, float Closest, float Speed, int Steps, int StepsDone, float Angle, float Scale)
{
    /// <summary>EquipPreview's ridee scale per unit of collision depth.</summary>
    public const float RideeDepthScale = 0.018f;
    /// <summary>EquipPreview's ridee scale without a collision depth.</summary>
    public const float RideeDefaultScale = 1.1f;

    /// <summary>The eye's distance from the target (the view's start distance before the steps done): |Eye - Target|.</summary>
    public float EyeDistance => MathF.Sqrt((Eye.X - Target.X) * (Eye.X - Target.X) + (Eye.Y - Target.Y) * (Eye.Y - Target.Y)
        + (Eye.Z - Target.Z) * (Eye.Z - Target.Z));

    public static MeratPreviewCamera For(int avatarKind, ItemData d, GameTables t, Func<ItemData, float?> rideeDepth)
    {
        static (float, float, float) Add((float X, float Y, float Z) a, (float X, float Y, float Z) b) => (a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        if (t == null) return null;
        switch (avatarKind)
        {
            case 2:
                return new(2, t.CubeCameraLookat, Add(t.CubeCameraPos, t.CubeCameraLookat), 0, t.CubeCameraMinDistance,
                    t.CubeCameraZoomVelocity, 1, 0, 135f, 1f);
            case 3:
            {
                if (d == null || !d.IsRideItem)
                    return new(3, t.RideeCameraLookat, t.RideeCameraPos, 0, t.RideeCameraMinDistance, t.RideeCameraZoomVelocity, 1, 0, 270f, 1f);
                float scale = rideeDepth?.Invoke(d) is float depth ? depth * RideeDepthScale : RideeDefaultScale;
                var p = t.RideeCameraPos;
                return new(3, t.RideeCameraLookat, (p.X * scale, p.Y * scale, p.Z * scale), 300, t.RideeCameraMinDistance,
                    t.RideeCameraZoomVelocity, 1, 0, 270f, scale);
            }
            case 4:
                return new(4, t.RideeCameraLookat, t.RideeCameraPos, 300, t.RideeCameraMinDistance, t.RideeCameraZoomVelocity, 1, 0, 300f, 1f);
            default:
                int done = d != null && (ItemPackagePreview.IsActionItem(d) || d.IsScoreItem) ? 2 : 0;
                return new(1, t.CharCameraLookat, Add(t.CharCameraPos, t.CharCameraLookat), 1000, t.CharCameraMinDistance,
                    t.CharCameraZoomVelocity, 5, done, 270f, 1f);
        }
    }
}
