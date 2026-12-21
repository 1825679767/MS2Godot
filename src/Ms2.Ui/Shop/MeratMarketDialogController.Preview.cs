using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The merat market preview's model switch (uimeratmarketdialog.cpp). OpenProduct (@0x1412f07e0, :1752-1772) routes a product's
/// item to its preview path; each path ends in AddPreviewSlot (@0x1412efee0, :1698), which calls ChangeModel (@0x141308ae0,
/// :5186) with the preview index and slot kind. ChangeModel hands the movie's <c>m_charView.changeModel(index, data)</c> the
/// controls of the kind (SetPreviewControls @0x141309320), the music text (SetMusicInfo @0x141309600) and the blueprint image
/// (SetBlueprintInfo @0x141309c60); the movie shows the model house panel instead of the render target for a blueprint and
/// the music panel for a score or instrument. OnUnEquip's tail (:3670-3674) goes back to (0, 0, none) once the last icon of a
/// non-avatar or non-zero kind is gone.
/// Each path dresses or makes the avatar of its index (<c>MeratMarketDialogController.Avatars.cs</c>). The music player is in
/// <c>MeratMarketDialogController.Music.cs</c>.
/// STILL-OPEN, named:
/// <list type="bullet">
/// <item>The icons: the client keeps one icon container per slot kind (SetSlotKind; ShowEquipIcons clears the other kinds');
/// here one <see cref="PreviewEquip"/> list holds the icons of every avatar, keyed by equip slot.</item>
/// <item>The ridee avatar (3): only ShowRideeItem gives it data and nothing in this client calls it (nor ShowPetItem), so
/// index 3 never has an object; its EquipPreview scale (the riding table's collision depth x 0.018) is ported in
/// <see cref="MeratPreviewCamera"/> with the depth injected (<see cref="RideeCollisionDepth"/>), no table reads it here.</item>
/// <item>A placeable item's icon marking of the dressed keys (FUN_1418bd510) and the package icon (EquipPackageIcon): the
/// box's one icon is added, the per-key marks are not drawn.</item>
/// <item>The movie's shift key handling of a selection (FUN_140d2ce40) and the UGC look's same-look early return.</item>
/// <item>The cube's camera: <see cref="MeratPreviewCamera"/> keeps the m_camCube preset; the cube view frames the cube by its
/// bounds.</item>
/// </list>
/// </summary>
public sealed partial class MeratMarketDialogController
{
    /// <summary>m_298: the preview index of the shown product (ResetPreview: 5).</summary>
    public int PreviewIndex { get; private set; } = 5;
    /// <summary>m_29c: the slot kind of the shown product (ResetPreview: 7).</summary>
    public int PreviewKind { get; private set; } = 7;

    /// <summary>The blueprint uids (CUgcBlueprintImageProxy m_n18) waiting on each kind 9 image download, by url.</summary>
    readonly Dictionary<string, List<long>> pendingBlueprintImages = new();

    /// <summary>SlotKindOf (@0x1412f8ea0): slot 0 is 5 for a score item, 6 for a type 0x16 item, else 0; slots 1-4 are
    /// their own kind; any other slot is 7.</summary>
    public static int SlotKindOf(int slot, ItemData d) => slot switch
    {
        0 => d == null ? 0 : d.IsScoreItem ? 5 : d.IsType16 ? 6 : 0,
        1 or 2 or 3 or 4 => slot,
        _ => 7,
    };

    /// <summary>
    /// OpenProduct's dispatch (:1756-1771) as the (preview index, slot kind) its path gives AddPreviewSlot: a placeable item
    /// (PreviewBoxProduct) none here, its index comes from its drops (<see cref="PreviewBoxProduct"/>); type 0x18 (ShowLapenshardItem), a skill item
    /// (ShowFurnitureItem), type 0x17 (ShowBlueprintItem) and a ride item (PreviewProductItem) the player's avatar, index 0;
    /// an install item (PreviewCubeProduct) (2, 2); a score item (ShowKind5Item) (0, 5) with feature 0xa9; a type 0x16 item
    /// (ShowKind6Item) (0, 6) with feature 0xec; any other item, and those two without their feature, PreviewEquipProduct
    /// (:131): index 0 when the player passes the weapon filter (WeaponType::FUN_140ebb780: IsJobRecommended and
    /// IsGenderAllowed), else 1, kind SlotKindOf. The cube, ride and equip paths skip an item that is not previewable
    /// (doNotPreview).
    /// </summary>
    public (int Index, int Kind)? OpenProductSlot(ItemData d)
    {
        if (d == null) return null;
        bool previewable = d.DoNotPreview == 0;
        if (Hud.ItemPackagePreview.IsPackageItem(d)) return null;   // IsPlaceableItem (@0x14130b670, :5785): type 0x19, not UGCMapPackage
        if (d.Type == 0x18 || d.IsSkillItem || d.Type == 0x17) return (0, SlotKindOf(0, d));
        if (d.IsInstallItem) return previewable ? (2, 2) : null;
        if (d.IsRideItem) return previewable ? (0, SlotKindOf(0, d)) : null;
        if (d.IsScoreItem && Feature(0xa9)) return (0, 5);
        if (d.IsType16 && Feature(0xec)) return (0, 6);
        if (!previewable) return null;
        // The client's lapenshard, furniture, blueprint and equip paths need the local avatar; without a player ours keeps
        // index 0, and ChangeModel then does nothing without the movie.
        int index = !Model.HasLocalPlayer || d.IsJobRecommended(Model.Player.JobGroup) && d.IsGenderAllowed(Model.Player.Gender) ? 0 : 1;
        return (index, SlotKindOf(index, d));
    }

    /// <summary>
    /// ChangeModel (@0x141308ae0, :5186): a slot outside 0..4, or no movie or <c>m_charView</c>, does nothing; else the data
    /// object of the kind and product goes to <c>m_charView.changeModel(slot, data)</c>.
    /// </summary>
    public void ChangeModel(int slot, int kind, MeratProduct product)
    {
        if (slot < 0 || slot >= 5 || Host?.Entity == null) return;
        var view = Host.Child("m_charView");
        if (Rt.IsNullish(view) || !Host.Has(view, "changeModel")) return;
        var data = Host.Obj();
        var item = ProductItemData(product);
        SetPreviewControls(data, kind, item);
        SetMusicInfo(data, product, item);
        SetBlueprintInfo(data, product);
        changingModel = true;
        try { Host.RT.Guard("merat changeModel", null, (Host, view, slot, data), static s => s.Host.Invoke(s.view, "changeModel", s.slot, s.data)); }
        finally { changingModel = false; }
    }

    /// <summary>Set while m_charView.changeModel runs: its OnChangeModel answers do not raise PreviewChanged.</summary>
    bool changingModel;

    ItemData ProductItemData(MeratProduct p)
    {
        int id = p == null ? 0 : p.Kind == 0 ? p.Premium?.ItemId ?? 0 : p.Ugc?.ItemId ?? 0;
        return id == 0 ? null : Model?.Tables.Items.Get(id);
    }

    /// <summary>SetPreviewControls (@0x141309320, :5274): kinds 0 and 1 show the model radio, the actions, unequip-all and
    /// the colouring check; kind 0 enables show-my-equip; kind 1 shows the skin colours; kind 5 the music control. A type
    /// 0x17 item with feature 0xac hides the radio, actions, colouring and both buttons and shows the music control; a type
    /// 0x16 item with feature 0xec hides them all, the music control too.</summary>
    void SetPreviewControls(AsObject data, int kind, ItemData item)
    {
        bool radio = kind is 0 or 1, showRadio = radio, myEquip = kind == 0, unequipAll = radio, skin = kind == 1, action = radio,
            coloring = radio, music = kind == 5;
        if (item is { } d)
        {
            if (d.Type == 0x17 && Feature(0xac))
            {
                showRadio = action = unequipAll = myEquip = coloring = false;
                music = true;
            }
            else if (d.IsType16 && Feature(0xec))
                showRadio = action = unequipAll = myEquip = coloring = music = false;
        }
        Host.Set(data, "showRadio", showRadio);
        Host.Set(data, "enableShowMyEquip", myEquip);
        Host.Set(data, "enableUnEquipAll", unequipAll);
        Host.Set(data, "showSkinColorList", skin);
        Host.Set(data, "showActionList", action);
        Host.Set(data, "showPreviewColoring", coloring);
        Host.Set(data, "showMusicControl", music);
    }

    /// <summary>
    /// SetMusicInfo (@0x141309600, :5317): a music UGC product (category 400..499) with feature 0xa9 gets its title (m_str30),
    /// writer (m_str28) and s_meratmarket_text_music_info of the instrument category name (GetCategoryNameById: the common
    /// text s_play_instrument_instrument_category_name_&lt;id&gt;) and the length (FUN_141b708a0 of MsToSeconds(m_n20), with
    /// seconds), shown, time "00:00"; a premium type 0x17 item with feature 0xac whose instrument has a category gets empty
    /// texts, hidden, time "00:00". Both give the music slider its maximum: the length in seconds (the premium one of the
    /// shop sample, m_62c), at least 1.
    /// </summary>
    void SetMusicInfo(AsObject data, MeratProduct product, ItemData item)
    {
        if (product == null) return;
        if (product.Kind == 1)
        {
            if (product.Ugc is not { } u || !MeratHeldProducts.IsMusicType(u) || !Feature(0xa9)) return;
            var m = u.Music;
            uint seconds = (uint)Math.Max(0, (m?.Length ?? 0) / 1000);
            string category = Model?.Tables.Common("s_play_instrument_instrument_category_name_" + (m?.Instrument ?? 0)) ?? "";
            Host.Set(data, "musicInfo", Host.Obj(("title", m?.Text30 ?? ""), ("writer", m?.Text28 ?? ""),
                ("info", CommonKey("s_meratmarket_text_music_info", category, CharacterListController.TimeSpanText(seconds, true))),
                ("infoVisible", true), ("time", "00:00")));
            SetMusicSliderMaximum((int)seconds);
        }
        else if (product.Kind == 0)
        {
            if (!Feature(0xac) || item is not { Type: 0x17 } d) return;
            if (Model?.Tables.Instruments.CategoryOfInstrument(d.InstrumentId) == null) return;
            Host.Set(data, "musicInfo", Host.Obj(("title", ""), ("writer", ""), ("info", ""), ("infoVisible", false), ("time", "00:00")));
            SetMusicSliderMaximum(SampleLength / 1000);
        }
    }

    /// <summary>
    /// SetBlueprintInfo (@0x141309c60, :5378): with feature 0xec, a UGC product with a blueprint gets its image path: the
    /// default blueprint tooltip image (CommonResource DEFAULT_BLUEPRINT_TOOLTIP_IMAGE_PATH) while CUgcManager::FUN_1418859f0
    /// (ugcmanager_4.cpp:1933) pushes the kind 9 download (the file is not on disk and the look has a url), else the
    /// downloaded file (GetDownloadFilePath(9, FUN_141027490(url))). The download goes through <see cref="ProductIcons"/>
    /// (kind <see cref="UgcProductIcons.BlueprintImageKind"/>); its proxy carries the blueprint's uid for
    /// <see cref="OnBlueprintImageReady"/>. Without a downloader the default image stays.
    /// </summary>
    void SetBlueprintInfo(AsObject data, MeratProduct product)
    {
        if (product == null || !Feature(0xec) || !HasBlueprint(product)) return;
        string url = product.Ugc.Look?.Url ?? "";
        string path;
        if (url.Length == 0) path = "";
        else if (ProductIcons == null) path = DefaultBlueprintImage();
        else
        {
            SubscribeProductIcons();
            if (ProductIcons.Request(UgcProductIcons.BlueprintImageKind, url, out path, out string key))
            {
                if (!pendingBlueprintImages.TryGetValue(key, out var uids)) pendingBlueprintImages[key] = uids = new List<long>(1);
                if (!uids.Contains(product.Ugc.Blueprint.Uid)) uids.Add(product.Ugc.Blueprint.Uid);
                path = DefaultBlueprintImage();
            }
            else if (path.Length == 0) path = DefaultBlueprintImage();
        }
        Host.Set(data, "blueprintInfo", Host.Obj(("imagePath", path)));
    }

    string DefaultBlueprintImage() => Model?.Tables.CommonResource("DEFAULT_BLUEPRINT_TOOLTIP_IMAGE_PATH") ?? "";

    /// <summary>
    /// OnUgcDownloadComplete (@0x14130bba0, :5866) of a kind 9 download (CUgcDownloadBlueprintImage::ProcessResult
    /// @0x1418740f0 posts one per proxy, uid = the blueprint's m_n18): when the previewed product (m_spProduct) has a
    /// blueprint whose uid waited on it, <c>m_charView.updateData({type: "blueprint", imagePath})</c> loads the image into
    /// the model house panel.
    /// </summary>
    void OnBlueprintImageReady(string url, string moviePath)
    {
        if (!pendingBlueprintImages.Remove(url, out var uids)) return;
        if (SelectedProduct is not { Kind: 1, Ugc.Blueprint: { } bp } || !uids.Contains(bp.Uid)) return;
        var view = Host.Child("m_charView");
        if (Rt.IsNullish(view) || !Host.Has(view, "updateData")) return;
        var data = Host.Obj(("type", "blueprint"), ("imagePath", moviePath ?? ""));
        Host.RT.Guard("merat updateData", () => Host.Invoke(view, "updateData", data));
    }

    /// <summary>A preview path's tail: the music wound back (ShowEquipIcons), AddPreviewSlot's ChangeModel, the path's own
    /// ShowAvatarItem (avatar, kind, shown item, no change), then SetPreviewItem's state (@0x1412f9320, :2716): the shown item,
    /// the product's index and kind and the instrument manager's flag 2; the shown avatar's camera follows (dirty 0x20).</summary>
    void ShowPreviewSlot(int index, int kind, MeratProduct product, ItemData d)
    {
        RefreshMusic(true);   // ShowEquipIcons (@0x1412f7800, :2491) on every preview path before SetPreviewItem
        ChangeModel(index, kind, product);
        ShowAvatarItem(index, kind, d, false);
        PreviewIndex = index;
        PreviewKind = kind;
        SetPreviewItemFlag(d);
        FlushAvatar();
    }

    /// <summary>ResetPreview (@0x1412f7f10): no item, index 5, kind 7.</summary>
    void ResetPreviewSlot()
    {
        previewItemData = null;
        PreviewIndex = 5;
        PreviewKind = 7;
    }

    /// <summary>OnUnEquip's tail (:3670-3674): with no icon left, a shown product on another avatar than the player's two
    /// (index 2..4) or of a non-zero kind goes back to the player's model (ChangeModel(0, 0, none)).</summary>
    void ChangeModelAfterUnequip()
    {
        if (PreviewEquip.Count != 0) return;
        if (PreviewIndex is not (0 or 1) || PreviewKind != 0)
        {
            ChangeModel(0, 0, null);   // the movie's OnChangeModel shows the player's avatar
            FlushAvatar();
        }
    }
}
