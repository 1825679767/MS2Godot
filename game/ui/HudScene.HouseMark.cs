using System;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The sale sign marks (UIHouseMark 0x4e88, <see cref="HouseMarkController"/>). The cube map service adds one per sale post
/// of the field as its entities load (FUN_1410cf160: the MS2SalePost model, cubemapinformationservice_3.cpp:4027-4032) and
/// drops them all when the field is left (FUN_1410bc320, scenestategame.cpp:6962). The movie loads with the first mark: the
/// client loads it with every game scene (uiservice.cpp:897), and AddHouseMark keeps a mark pending until it has, so a field
/// without a sale post shows the same either way.
/// </summary>
public partial class HudScene
{
    HouseMarkController houseMark;
    /// <summary>The system sounds a field with a sale post predecodes (<see cref="UiAudio.PredecodeSounds"/>).</summary>
    static readonly string[] SalePostSounds = { HouseMarkController.PopupSound };
    readonly HouseMarkEntry houseMarkEntry = new();
    MovieDialog houseMarkMovie;

    /// <summary>The marks of the field's sale posts, once per field after its load: the login's first field and each move's
    /// (<see cref="HouseMarkEntry"/>; the old field's marks dropped first).</summary>
    void HouseMarksOnEntry()
    {
        houseMark?.Clear();
        var live = Net.LiveSession.Instance;
        if (live?.FieldId is not int field) return;
        if (GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is not World.FieldContents { Map: { } map }) return;
        var maps = live.UgcMaps();
        bool salePost = false;
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("MS2SalePost")) continue;
            // the popup's sound decoded on the pool now, not in the frame the walk first comes near a sign (a cold read
            // of the system bank and the decode); its play takes this decode
            if (!salePost) { salePost = true; UiAudio.Instance?.PredecodeSounds(SalePostSounds); }
            int group = int.TryParse(e.Get("CubeSalableGroup"), out int g) ? g : 0;
            var row = maps?.GroupOf(field, group);       // FUN_1408a0d30; a missing row leaves hideEmoticon 0
            HouseMark().Add(group, e.Position, row is null || !row.HideEmoticon);
        }
    }

    /// <summary>The controller, its movie made on first use.</summary>
    HouseMarkController HouseMark()
    {
        if (houseMark != null) return houseMark;
        var live = Net.LiveSession.Instance;
        var tables = hudModel.Tables;
        var k = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        int region = LobbyFeatures.RegionOf(assets.Packs);
        var c = houseMark = new HouseMarkController
        {
            ShowDistance = k.Int("HouseMarkShowDistance", 2000),
            ClippingUp = k.Float("HouseMarkShowClippingUp", 1500),
            ClippingDown = k.Float("HouseMarkShowClippingDown", 200),
            SaleWaitingTime = () => (int)tables.UgcHomeSaleWaitingTime,
            PopupDuration = k.Int("AddressPopupDuration", 3000),
            PopupDistance = k.Int("HouseMarkPopupDistance", 200),
            ServerTime = MasteryNow,
            PcPosition = () => (player ??= FindPlayer(this)) is { } p ? ToMs2(p.GlobalPosition) : null,
            Project = at => ProjectActionTarget(at),
            InCubeMode = () => Net.LiveSession.Instance?.CubeCraft.InCubeMode == true,
            Region = () => region,
            SoldForMerets = region != 2 ? null : group => Net.LiveSession.Instance is { FieldId: int f } ls
                && ls.UgcMaps()?.GroupOf(f, group) is { } row ? DropPickup.IsMeratId(row.ContractPriceItemCode) : null,
            IconState = HouseMarkIconState,
            SaleState = group => Net.LiveSession.Instance is { } ls && ls.FieldId is int f
                && ls.FieldPlots?.SaleState(group, ls.UgcMaps()?.SellTypeOf(f, group) == 1 ? 1 : 0) is { } s && s.State is 4 or 1
                ? (s.State, s.Value) : null,
            Address = HouseMarkAddress,
            ContractOpen = () => RealEstateOpen,
            ToggleContract = group => { if (Net.LiveSession.Instance?.FieldId is int f) ToggleRealEstate(group, f); },
            TermsBox = (text, title, ok) =>
            {
                var box = MessageBoxQueue.CreateWithCallback(text, 0x1e, (r, _) =>
                {
                    bool close = NewUgcTermsGuide().Answer(r);   // OnTermsResult (uihousemark.cpp:577): FUN_141900c80, then the action on 0
                    if (r == 0) ok();
                    return close;
                });
                box.Title = title;
                MessageBoxQueue.Show(box);
            },
            PlaySound = UiSound.PlayName,
        };
        var m = houseMarkMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (houseMarkMovie == m) houseMarkMovie = null;
            if (houseMark == c) houseMark = null;
        };
        uiRoot.AddChild(m);
        return c;
    }

    /// <summary>FUN_1410c8670 (cubemapinformationservice_3.cpp:2453-2491) over the field's plots and the own home.</summary>
    (int, int) HouseMarkIconState(int group)
    {
        if (Net.LiveSession.Instance is not { } live || live.FieldId is not int field || !hudModel.HasLocalPlayer) return (0, 0);
        int sellType = live.UgcMaps()?.SellTypeOf(field, group) ?? 0;
        int block = sellType == 1 ? 1 : 0;
        var owner = live.FieldPlots?.FindOwner(group, block);
        bool ownHomeHere = !live.Home.HasNoHome && live.Home.Info is { } info && info.Field24 == group && info.Field20 == field;
        int? sale = live.FieldPlots?.SaleState(group, block) is { } s ? s.State : null;
        return (HouseMarkController.IconStateOf(owner != null, owner != null && owner.OwnerId == live.OwnAccountId, ownHomeHere, sale), sellType);
    }

    /// <summary>UpdateAddress (uihousemark.cpp @0x14198b970): the popup's state, map, owner, price, item and address text.
    /// The map text is CAddressTable::GetText (addresstable.cpp:192-196), string table 3: the map's name.</summary>
    HouseMarkController.AddressArgs? HouseMarkAddress(int group)
    {
        if (Net.LiveSession.Instance is not { } live || live.FieldId is not int field) return null;
        var maps = live.UgcMaps();
        if (maps?.GroupOf(field, group) is not { } row) return null;
        var tables = hudModel.Tables;
        int block = row.SellType == 1 ? 1 : live.CubeMap?.MapId ?? 0;   // f1b0, or 1 for sellType 1
        var plots = live.FieldPlots;
        var owner = plots?.FindOwner(group, block);
        bool buddyHome = false;
        foreach (var b in live.Buddies.Buddies)
            if (b.HomeMapId == field && b.HomePlot == group) { buddyHome = true; break; }
        int state = HouseMarkController.AddressStateOf(owner != null, owner != null && owner.OwnerId == live.OwnAccountId, buddyHome);
        var (item, price) = maps.Price(field, group, false, id => DropPickup.IsMesoId(id) || DropPickup.IsMeratId(id), live.UgcMapSales.ContractRate) ?? (0, 0);   // FUN_1408a09d0 with GetUgcMapContractSaleRate
        string number = AchieveTexts.Group(price);   // FUN_1409404f0
        string priceText, itemText = "";
        if (DropPickup.IsMesoId(item)) priceText = ClientFormat.Format(tables.Common(0x7ec), number);
        else if (DropPickup.IsMeratId(item)) priceText = ClientFormat.Format(tables.Common(0x7ed), number);
        else { priceText = number; itemText = tables.ItemName(item); }
        int? sale = plots?.SaleState(group, block) is { } s ? s.State : null;
        bool global = ApartmentTexts != null;
        // IsGroupSalableAndUnowned: the row exists (checked above); the global client counts an apartment house's free rooms
        bool salable = global ? ApartmentDialogController.FreeRooms(row, plots, group) != 0 : plots?.FindOwner(group, 0) == null;
        bool ownApartment = global && row.SellType == 2 && !live.Home.HasNoHome && live.Home.Info is { } home && home.Field24 == group && home.Field20 == field;
        string address = HouseMarkController.AddressText(owner != null, sale, salable, tables.Common, ownApartment);
        return new HouseMarkController.AddressArgs(state, tables.MapName(field) ?? "", owner?.Name ?? "", priceText, itemText, address);
    }
}
