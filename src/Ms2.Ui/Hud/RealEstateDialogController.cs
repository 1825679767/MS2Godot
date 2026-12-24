using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIRealEstateDialog (ms2/client/ms2/uirealestatedialog.cpp; UI id 0x4e76, GetTypeName "RealEstateDialog" @0x141ab2220): the plot
/// (house) window. For the plot of <see cref="SetGroupAndMapId"/> it shows the building, its contract and extension prices, size
/// and trophy; the own plot shows the expiry and the home name with renew, rename and sell; another's plot shows its owner (or
/// the sale wait); a free plot the contract button.
/// <list type="bullet">
/// <item>Contract asks the terms box (bit 8, 0x7fb / 0x7fc); agreed, RequestCube 2 (group, 0). A player with no home gets the
/// model house dialog 0x4f3f with the group instead (<see cref="UgcModelHouseDialogController"/>).</item>
/// <item>Renew asks the extension box; yes checks the money and sends RequestCube 9.</item>
/// <item>Rename asks an input box; a name CheckHomeName passes sends RequestCube 0x15.</item>
/// <item>Sell toggles the sell dialog 0x4e82.</item>
/// </list>
/// The ctor (@0x141ab20e0) turns the tween on, group and map 0.
/// </summary>
public sealed class RealEstateDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4e76;

    public override string Movie => "uirealestatedialog";
    protected override bool TweenEnabled => true;   // UIRealEstateDialog ctor: SetTweenEnabled(1) (uirealestatedialog.cpp:157)
    protected override string EntityMethod => "initData";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uirealestatedialog.cpp:182 and :210): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public RealEstateDialogController() { Unloaded += keys.Give; }

    public override string TypeName => "RealEstateDialog";

    /// <summary>m_nGroup / m_nMapId.</summary>
    public int Group { get; private set; }
    public int MapId { get; private set; }
    /// <summary>m_strOwnerName / m_nOwnerId of another's plot (OnReport).</summary>
    public string OwnerName { get; private set; } = "";
    public long OwnerId { get; private set; }

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>MyPC::GetUGCMapInfo (null for none).</summary>
    public Func<ResponseCubeHomeInfo> OwnInfo = () => null;
    /// <summary>GetUGCMap's table.</summary>
    public Func<UgcMapTable> Maps = () => null;
    /// <summary>CubeMapInformationService's plot tables (fe8 sale states, f138 owners); null for no service.</summary>
    public Func<CubePlots> Plots = () => null;
    /// <summary>CubeMapInformationService f1b0 (FUN_1410c3000): the field's map id.</summary>
    public Func<int> CubeMapId = () => 0;
    /// <summary>Global data's common strings by key, for the building and room of an apartment home's name; null on Korean data.</summary>
    public Func<string, string> Apartment;
    /// <summary>The global client: an apartment house on the player's field without a free room is sold out.</summary>
    public bool Global;
    /// <summary>CAddressTable::GetText(map id) (@0x140979570, addresstable.cpp:192-196): CStringTable FUN_141811980(3, id), the map's name.</summary>
    public Func<int, string> MapText = _ => "";
    /// <summary>CStringTable FUN_141811980(1, id): the item's name.</summary>
    public Func<int, string> ItemName = _ => "";
    /// <summary>FUN_14053f870(id)->GetIconPath; null for no item data.</summary>
    public Func<int, string> ItemIcon = _ => null;
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>GetLanguage.</summary>
    public Func<int> Language = () => 0;
    /// <summary>GetServerTime (unix seconds).</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>ClientConstants UgcHomeExtensionNoticeDate (days) and UgcHomeSaleWaitingTime (seconds).</summary>
    public Func<int> ExtensionNoticeDays = () => 10;
    public Func<long> SaleWaitingTime = () => 0;
    /// <summary>CGameRule GetUgcMapContractSaleRate / GetUgcMapExtensionSaleRate (per 10000, gamerule.cpp:1405-1434): the
    /// running housing sale events' largest rate (<see cref="UgcMapSaleRule"/>), 0 with none.</summary>
    public Func<uint> ContractSaleRate = () => 0;
    public Func<uint> ExtensionSaleRate = () => 0;
    /// <summary>CAchieveManager::IsCompleted.</summary>
    public Func<int, bool> AchieveCompleted = _ => false;
    /// <summary>GetAchieveData(id)->m_nMaxGrade; null for no data.</summary>
    public Func<int, int?> AchieveMaxGrade = _ => null;
    /// <summary>FUN_14093bad0(id, grade, format): the trophy's tagged title.</summary>
    public Func<int, int, string, string> TaggedTitle = (_, _, _) => "";
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords.</summary>
    public Func<string, string> Words = s => s;
    /// <summary>DAT_143ab2898: the wallet's meso.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>FUN_140d86260()->vfunc_40(price): the merat covers the price.</summary>
    public Func<long, bool> HasMerat = _ => false;
    /// <summary>CUIService::FUN_141add1f0: the merat shortage ask.</summary>
    public Action LackMerat = () => { };
    /// <summary>g_143ab2a90.FUN_140a5f180(item, 0): the item's count in the bags.</summary>
    public Func<int, long> ItemCount = _ => 0;
    /// <summary>CubeMapInformationService::GetMessageText(code).</summary>
    public Func<int, string> CubeMessage = _ => "";
    /// <summary>CommonString GetChecker; null skips the rename's check and send.</summary>
    public BanTextChecker Checker;
    /// <summary>GetMessageBoxLayer()->UpdateErrorMessage.</summary>
    public Action<string> UpdateBoxError = _ => { };
    /// <summary>ToggleDialog(0x4e82): the sell dialog.</summary>
    public Action ToggleSell = () => { };
    /// <summary>OnReport: CUserReportData(4) of the owner (id, name, map, group) to the report dialog (FUN_140d86260()->vfunc_48).
    /// The host opens the report window; none here leaves it unanswered.</summary>
    public Action<long, string, int, int> Report;
    /// <summary>SendRequestCubeMode2 without a home: the model house dialog 0x4f3f with the group (SetPlot, then the open while
    /// it is closed).</summary>
    public Action<int> OpenModelHouse = _ => { };
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ShowMessageBox(text, type, listener, tag).</summary>
    public Action<string, int, IMessageBoxListener, string> ShowMessage = (t, type, l, tag) => MessageBoxQueue.ShowMessageBox(t, type, l, tag);
    /// <summary>FUN_140d74640: the terms box.</summary>
    public Action<IMessageBoxListener, int, int, int> ShowTerms = (l, bit, title, text) => MessageBoxQueue.ShowTerms(l, bit, title, text);
    /// <summary>FUN_14151f200: the next box.</summary>
    public Action NextBox = MessageBoxQueue.Next;

    /// <summary>SetGroupAndMapId (@0x141ab4000).</summary>
    public void SetGroupAndMapId(int group, int mapId)
    {
        Group = group;
        MapId = mapId;
    }

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    bool HasNoHome => OwnInfo() is not { } i || i.HomeExpiry == 0;
    /// <summary>MyPC::FUN_141527ed0 (@0x141527ed0, mypc.cpp:2104): a home with a plot (+0x20 or +0x24 set).</summary>
    bool HasPlottedHome => OwnInfo() is { HomeExpiry: not 0 } i && (i.Field20 != 0 || i.Field24 != 0);

    /// <summary>vfunc_67 (@0x141ab22a0, :182): vfunc_47(1).</summary>
    public override void Close()
    {
        keys.Give();
        base.Close();
    }

    /// <summary>OnLoadComplete (@0x141ab2310): UIDialog's, then the fill (FUN_141ab42a0); the UGC listener goes on.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        Fill();
    }

    /// <summary>The layout: UIDialog's centre.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    /// <summary>
    /// vfunc_28 (@0x141ab2410): with no local player every call counts as answered; then UIDialog's, then (_stricmp) OnClose,
    /// OnContract, OnReport, OnChangeHomeName, onChangeAuth (nothing), onRenew, onSell.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!HasPlayer()) return true;
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "oncontract": OnContract(); return true;
            case "onreport": Report?.Invoke(OwnerId, OwnerName, MapId, Group); return true;
            case "onchangehomename": OnChangeHomeName(); return true;
            case "onchangeauth": return false;
            case "onrenew": return OnRenew();
            case "onsell": ToggleSell(); return false;
        }
        return false;
    }

    /// <summary>
    /// OnContract (:88-107): no group, nothing. A plotted home gets box 0x7f5; a trophy not completed box 0x7f6 with its tagged
    /// title (only when the trophy has data); else the terms box (bit 8, title 0x7fb, text 0x7fc).
    /// </summary>
    void OnContract()
    {
        if (Maps()?.GroupOf(MapId, Group) is not { } group) return;
        int trophy = (int)group.TrophyId;
        if (HasPlottedHome) ShowMessage(Common(0x7f5) ?? "", 0, null, "");
        else if (group.TrophyId > 0 && !AchieveCompleted(trophy))
        {
            if (AchieveMaxGrade(trophy) is int grade) ShowMessage(F(0x7f6, TaggedTitle(trophy, grade, "")), 0, null, "");
        }
        else ShowTerms(this, 8, 0x7fb, 0x7fc);
    }

    /// <summary>OnChangeHomeName (:121-133): FUN_140d73e40(10, 0x23, "changeHomeName"), input mode 3, 16 characters.</summary>
    void OnChangeHomeName()
    {
        var box = MessageBoxQueue.Create(0x23, Common(10) ?? "", this, "changeHomeName");
        box.SetInput(3, "", 0x10, 0, 0);
        ShowBox(box);
    }

    /// <summary>
    /// onRenew (:137-164): more than UgcHomeExtensionNoticeDate days left gives box 1999 (the days, the date the renewal opens:
    /// expiry - notice); else, with the group, the extension box tagged "onExtension": 0x7d1 (meso: days, grouped price), 2000
    /// (merat) or 0x7d2 (days, item name, price). Without the group the call is not answered.
    /// </summary>
    bool OnRenew()
    {
        long notice = (long)ExtensionNoticeDays() * 60 * 60 * 24;
        if (OwnInfo() is { } info && info.HomeExpiry - ServerTime() > notice)
        {
            ShowMessage(F(1999, ExtensionNoticeDays(), FormatDateTime(info.HomeExpiry - notice)), 0, null, "");
            return false;
        }
        if (Maps()?.GroupOf(MapId, Group) is not { } group) return false;
        var (item, price) = ExtensionPrice();
        int days = group.ExtensionDate;
        string text = DropPickup.IsMesoId(item) ? F(0x7d1, days, AchieveTexts.Group(price))
            : DropPickup.IsMeratId(item) ? F(2000, days, AchieveTexts.Group(price))
            : F(0x7d2, days, ItemName(item), price);
        ShowMessage(text, 1, this, "onExtension");
        return true;
    }

    (int Item, long Price) ExtensionPrice() =>
        Maps()?.Price(MapId, Group, true, MesoOrMerat, ExtensionSaleRate()) ?? (0, 0);
    (int Item, long Price) ContractPrice() =>
        Maps()?.Price(MapId, Group, false, MesoOrMerat, ContractSaleRate()) ?? (0, 0);
    static bool MesoOrMerat(int id) => DropPickup.IsMesoId(id) || DropPickup.IsMeratId(id);

    /// <summary>
    /// OnMessage (@0x141ab39f0), a box's answer: yes on the terms box sends the contract (SendRequestCubeMode2); yes on
    /// "onExtension" takes the next box, then (with the group) a meso or bag item short of the price gives
    /// GetMessageText(0x43), a merat short the shortage ask, else RequestCube 9; yes on "changeHomeName,&lt;name&gt;" (the name
    /// past the first comma, commas kept) renames (FUN_141ab3250) and takes the next box only when it passed, handled. Every
    /// other path ends on the next box, handled.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button == 0)
        {
            if (MessageBoxQueue.TermsAgreed(tag)) SendContract();
            else if (tag == "onExtension")
            {
                NextBox();
                if (Maps()?.GroupOf(MapId, Group) == null) return false;
                var (item, price) = ExtensionPrice();
                if (DropPickup.IsMesoId(item))
                {
                    if (Meso() < price) { ShowMessage(CubeMessage(0x43), 0, null, ""); return true; }
                }
                else if (DropPickup.IsMeratId(item))
                {
                    if (!HasMerat(price)) { LackMerat(); return true; }
                }
                else if (ItemCount(item) < price) { ShowMessage(CubeMessage(0x43), 0, null, ""); return true; }
                Send(new HomeExtendRequest());
            }
            else
            {
                // FUN_14028cb70(tag, parts, ",", 2) keeps empty parts: the box tag carries the typed text after "changeHomeName,"
                var parts = (tag ?? "").Split(',');
                if (parts.Length > 0 && parts[0] == "changeHomeName")
                {
                    string name = parts.Length > 2 ? tag.Replace("changeHomeName,", "") : parts.ElementAtOrDefault(1) ?? "";
                    if (ChangeHomeName(name)) NextBox();
                    return true;
                }
            }
        }
        NextBox();
        return true;
    }

    /// <summary>
    /// FUN_141ab3250 (@0x141ab3250): a name CheckHomeName passes goes out as RequestCube 0x15 (true). A refused name puts the
    /// own home's name back (when the pc has a home) and the check's text under the box's input, false. No checker: true.
    /// </summary>
    public bool ChangeHomeName(string name)
    {
        if (!HasPlayer()) return true;
        if (Checker == null) return true;
        if (Checker.CheckHomeName(name, out var error) == 0)
        {
            Send(new HomeNameRequest(name));
            return true;
        }
        if (!HasNoHome) SetHomeName(AddressTable.HomeName(OwnInfo(), Maps(), Apartment));
        UpdateBoxError(error ?? "");
        return false;
    }

    /// <summary>SendRequestCubeMode2 (@0x141ab38e0): no home opens the model house dialog with the group; else RequestCube 2
    /// with the group and 0.</summary>
    void SendContract()
    {
        if (!HasPlayer()) return;
        if (HasNoHome) OpenModelHouse(Group);
        else Send(new HomeContractRequest(Group, 0));
    }

    /// <summary>vfunc_ugc_5 (@0x141ab31f0), ResponseCube 4 (the contract made): SetContractEffect while open.</summary>
    public void OnContracted()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (!HasNoHome) SetExpireDate(OwnInfo().HomeExpiry);
        Host.Invoke(Host.Entity, "setContractEffect", 1);
    }

    /// <summary>The global client's sold out plot: an apartment house (sellType 2) of the player's field with no free room.</summary>
    public static bool IsSoldOut(bool global, UgcMapTable.UgcGroup row, CubePlots plots, int group, bool onField) =>
        global && onField && row is { SellType: 2 } && ApartmentDialogController.FreeRooms(row, plots, group) == 0;

    /// <summary>
    /// vfunc_ugc_7 (@0x141ab3400), ResponseCube 0x14 (the own home info): with a home, setHomeName; on a change with a plotted
    /// home the expiry and setContractEffect(1), with an unplotted one the plot's sale wait (state and time of the group,
    /// setWaitingDate of 0x7dd).
    /// </summary>
    public void OnHomeInfo(bool changed)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (!HasPlayer() || HasNoHome) return;
        var info = OwnInfo();
        SetHomeName(AddressTable.HomeName(info, Maps(), Apartment));
        if (!changed) return;
        if (HasPlottedHome)
        {
            SetExpireDate(info.HomeExpiry);
            Host.Invoke(Host.Entity, "setContractEffect", 1);
        }
        else if (SaleState() is { } s) SetWaitingDate(s.Time);
    }

    /// <summary>Streamer mode switched: the home's name again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (homeName != null) SetHomeName(homeName);
    }

    /// <summary>The name <see cref="SetHomeName"/> was given last.</summary>
    string homeName;

    void SetHomeName(string name)
    {
        homeName = name;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "setHomeName", ShownName(name));
    }

    void SetWaitingDate(long time)
    {
        var t = MsTime.LocalTm(time + SaleWaitingTime());
        Host.Invoke(Host.Entity, "setWaitingDate", F(0x7dd, t.Year, t.Month, t.Day, t.Hour, t.Minute));
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410c8470 (@0x1410c8470, cubemapinformationservice_3.cpp:1864-1877): the group's sale record
    /// (block 1 when the sell type is 1, else 0) when its state is 4 or 1. On the global client an apartment house (sell type 2) has
    /// no state of its own: a record the server sends for it is not read. The house mark asks the same function.
    /// </summary>
    public static (int State, long Time)? SaleStateOf(bool global, UgcMapTable maps, CubePlots plots, int map, int group)
    {
        int? sellType = maps?.SellTypeOf(map, group);
        if (global && sellType == 2) return null;
        return plots?.SaleState(group, sellType == 1 ? 1 : 0) is { State: 4 or 1 } s ? (s.State, s.Value) : null;
    }

    (int State, long Time)? SaleState() => SaleStateOf(Global, Maps(), Plots(), MapId, Group);

    /// <summary>
    /// SetExpireDate (@0x141ab4040): a time of 0 sets nothing; else the date of 0x7d9 (year, month, day), yyyy/mm/dd for a
    /// language other than 0, and the time of 0x7da (hour, minute).
    /// </summary>
    void SetExpireDate(long time)
    {
        if (Host?.Entity == null || time == 0) return;
        var t = MsTime.LocalTm(time);
        string date = Language() != 0 ? AchieveTexts.FormatDate(time) : F(0x7d9, t.Year, t.Month, t.Day);
        Host.Invoke(Host.Entity, "setExpireDate", date, F(0x7da, t.Hour, t.Minute));
    }

    /// <summary>FormatDateTime (@0x141ab5520): 0x7de of the time's year, month, day, hour and minute; empty for 0.</summary>
    string FormatDateTime(long time)
    {
        if (time == 0) return "";
        var t = MsTime.LocalTm(time);
        return F(0x7de, t.Year, t.Month, t.Day, t.Hour, t.Minute);
    }

    /// <summary>
    /// FUN_141ab42a0 (@0x141ab42a0, uirealestatedialog.cpp:536-683), the fill; nothing without the group.
    /// <list type="bullet">
    /// <item>The own plot (the info's +0x20 map and +0x24 group): initMyHouse(0), the expiry, setContractEffect(0), the home name.</item>
    /// <item>Another's plot with a sale record: initMyHouse(2) for state 4 (with the wait date), else 1; state 1 shows the owner
    /// (block by the sell type: 0, 1, or the field's map id) as the home name, with the record's time as the expiry.</item>
    /// <item>A free plot: initMyHouse(2), contractable.</item>
    /// </list>
    /// Then initData with the building's name, contract days, prices and the price type (0 meso, 1 merat, 2 item with its icon and
    /// name), the description, the building type and icon, the size, land, building count, preview, trophy and contractable.
    /// </summary>
    public void Fill()
    {
        if (!HasPlayer() || Host?.Entity == null) return;
        var maps = Maps();
        if (maps?.GroupOf(MapId, Group) is not { } group) return;
        bool own = false, contractable = false, soldOut = false;
        if (!HasNoHome && OwnInfo() is { } info && MapId == info.Field20 && Group == info.Field24) own = true;
        OwnerName = "";
        OwnerId = 0;
        if (own)
        {
            var mine = OwnInfo();
            Host.Invoke(Host.Entity, "initMyHouse", 0);
            SetExpireDate(mine.HomeExpiry);
            Host.Invoke(Host.Entity, "setContractEffect", 0);
            SetHomeName(AddressTable.HomeName(mine, maps, Apartment));
        }
        else if (SaleState() is { } s)
        {
            Host.Invoke(Host.Entity, "initMyHouse", s.State == 4 ? 2 : 1);
            if (s.State == 4) SetWaitingDate(s.Time);
            else
            {
                int kind = maps.SellTypeOf(MapId, Group) ?? 0;
                int block = kind == 0 ? 0 : kind == 1 ? 1 : CubeMapId();
                string owner = "";
                if (Plots()?.FindOwner(Group, block) is { } o)
                {
                    owner = o.Name ?? "";
                    OwnerName = owner;
                    OwnerId = o.OwnerId;
                }
                SetHomeName(owner);
                SetExpireDate(s.Time);
                Host.Invoke(Host.Entity, "setContractEffect", 0);
            }
        }
        else
        {
            soldOut = IsSoldOut(Global, group, Plots(), Group, MapId == CubeMapId());
            contractable = !soldOut;
            Host.Invoke(Host.Entity, "initMyHouse", 2);
        }

        var (item, price) = ContractPrice();
        var (extItem, extPrice) = ExtensionPrice();
        var members = new List<(string, object)>
        {
            ("buildingName", MapText(MapId) ?? ""),
            ("contractDate", F(0x7ce, group.ContractDate)),
        };
        if (group.IsMeso(DropPickup.IsMesoId)) members.Add(("priceType", 0));
        else if (DropPickup.IsMeratId(group.ContractPriceItemCode)) members.Add(("priceType", 1));   // FUN_1408ad2f0
        else
        {
            members.Add(("priceType", 2));
            members.Add(("item", (double)(uint)item));
            if (ItemIcon(item) is { } icon)
            {
                members.Add(("icon", icon));
                members.Add(("itemName", ItemName(item) ?? ""));
            }
        }
        string p = price.ToString(System.Globalization.CultureInfo.InvariantCulture);   // FUN_140719a00 ("%I64d")
        members.Add(("price", p));
        members.Add(("contractPrice", p));
        members.Add(("extensionPrice", extPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        string desc = Words(F(MesoOrMerat(extItem) ? 0x7df : 0x7e0, AchieveTexts.Group(extPrice), extItem));
        members.Add(("description", F(0x7e1, group.ContractDate, desc)));
        members.Add(("buildingIcon", group.BuildingType));
        members.Add(("buildingType", Common(group.BuildingType + 0x7d3) ?? ""));
        members.Add(("areaSize", F(0x7d7, group.Area, group.HeightLimit)));
        members.Add(("land", group.BuildingCount > 0));
        members.Add(("buildingCount", F(0x7d8, group.BuildingCount)));
        members.Add(("preview", group.PreviewIcon ?? ""));   // FUN_14016a730 widens the path
        string trophy = "";
        if (group.TrophyId > 0 && AchieveMaxGrade((int)group.TrophyId) is int grade)
            trophy = F(0x7f6, TaggedTitle((int)group.TrophyId, grade, ""));
        // bBlocked: the Korean client never sets it (:393), the global one for a sold out apartment house
        if (soldOut) trophy = Common(0x7f9) ?? "";
        members.Add(("trophy", trophy));
        members.Add(("contractable", contractable ? 1 : 0));
        members.Add(("contractableText", Common(soldOut ? 0x7f8 : 0x7fa) ?? ""));
        Host.Invoke(Host.Entity, "initData", Host.Obj(members.ToArray()));
    }
}
