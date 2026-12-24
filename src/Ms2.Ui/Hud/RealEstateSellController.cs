using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIRealEstateSell (ms2/client/ms2/uirealestatesell.cpp; UI id 0x4e82, GetTypeName "RealEstateSell"): the home forfeit window.
/// It shows the own home's name, address, days left, contract and extension prices; confirm asks the character's name in an
/// input box and, when it matches, plays "onSell" and sends RequestCube 6. Opened by the plot window's sell button and the
/// TalkCinematic ToggleSellUgcMapDialog (cinematiccomponent.cpp:1191, ToggleDialog(0x4e82)).
/// </summary>
public sealed class RealEstateSellController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4e82;
    public const string ConfirmTag = "confirmName";

    public override string Movie => "uirealestatesell";
    protected override bool TweenEnabled => true;   // UIRealEstateSell ctor: SetTweenEnabled(1) (uirealestatesell.cpp:84)
    protected override string EntityMethod => "initData";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uirealestatesell.cpp:111 and :137): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public RealEstateSellController() { Unloaded += keys.Give; }

    public override string TypeName => "RealEstateSell";

    /// <summary>m_178: the forfeit was sent, so the close also closes the plot window (0x4e76).</summary>
    public bool Sold { get; private set; }

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>MyPC::GetUGCMapInfo (null for none).</summary>
    public Func<ResponseCubeHomeInfo> OwnInfo = () => null;
    public Func<UgcMapTable> Maps = () => null;
    /// <summary>MyPC::vfunc_77: the character's name.</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>CubeMapInformationService::FUN_1410c3180: the current house's owner account (0 for none).</summary>
    public Func<long> CubeOwner = () => 0;
    /// <summary>DAT_143ab2820: the own account id.</summary>
    public Func<long> OwnAccountId = () => 0;
    /// <summary>CAddressTable::GetText(map id) (@0x140979570, addresstable.cpp:192-196): CStringTable FUN_141811980(3, id), the map's name.</summary>
    public Func<int, string> MapText = _ => "";
    /// <summary>CStringTable FUN_141811980(1, id): the item's name.</summary>
    public Func<int, string> ItemName = _ => "";
    public Func<int, string> Common = MessageBoxData.Common;
    public Func<long> ServerTime = () => 0;
    /// <summary>CGameRule GetUgcMapContractSaleRate / GetUgcMapExtensionSaleRate (per 10000), <see cref="UgcMapSaleRule"/>.</summary>
    public Func<uint> ContractSaleRate = () => 0;
    public Func<uint> ExtensionSaleRate = () => 0;
    /// <summary>CloseDialog(0x4e76).</summary>
    public Action CloseRealEstate = () => { };
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): the common text box.</summary>
    public Action<int> ShowCommon = id => MessageBoxQueue.ShowCommon(id, 0, null, "");
    public Action NextBox = MessageBoxQueue.Next;

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>OnLoadComplete (@0x141ab5ee0): UIDialog's, then the fill (FUN_141ab6230).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        Fill();
    }

    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    /// <summary>
    /// vfunc_28 (@0x141ab5fb0, uirealestatesell.cpp:141-172): OnClose closes; OnConfirm in a house the own account owns shows box
    /// 0x7e6, else the input box (type 10, text 0x7e4, tag "confirmName", mode 2, 0x18 characters). Others are not answered.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onconfirm":
                long owner = CubeOwner();
                if (owner != 0 && owner == OwnAccountId()) { ShowCommon(0x7e6); return true; }
                var box = MessageBoxQueue.Create(10, Common(0x7e4) ?? "", this, ConfirmTag);
                box.SetInput(2, "", 0x18, 0, 0);
                ShowBox(box);
                return true;
        }
        return false;
    }

    /// <summary>vfunc_67 (@0x141ab5e80): after a sent forfeit the plot window closes too.</summary>
    public override void Close()
    {
        keys.Give();
        if (IsClosed) return;
        if (Sold) CloseRealEstate();
        base.Close();
    }

    /// <summary>
    /// OnMessage (@0x141ab6c50, :264-290): a yes on a tag that starts with "confirmName" splits into exactly two parts
    /// (FUN_14028cb70, else unanswered) and sends with the typed name; a send closes the box. Every other answer closes the box.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        tag ??= "";
        if (tag.StartsWith(ConfirmTag, StringComparison.Ordinal) && button == 0)
        {
            var parts = tag.Split(',');
            if (parts.Length != 2) return false;
            if (SendForfeit(parts[1])) NextBox();
            return true;
        }
        NextBox();
        return true;
    }

    /// <summary>
    /// SendRequestCube (@0x141ab6ad0, :242-262): no player, nothing; a name that is not the character's shows box 0x7e5; else the
    /// movie's "onSell", RequestCube 6 and m_178 = 1.
    /// </summary>
    public bool SendForfeit(string name)
    {
        if (!HasPlayer()) return false;
        if (PlayerName() != RealName(name)) { ShowCommon(0x7e5); return false; }
        if (Host?.Entity is not { } e) return false;
        Host.Invoke(e, "onSell");
        Send(new HomeForfeitRequest());
        Sold = true;
        return true;
    }

    /// <summary>Streamer mode switched: the house's name again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) Fill();
    }

    /// <summary>
    /// FUN_141ab6230 (@0x141ab6230, :175-240): needs a player with a home, its map info and the home's group
    /// (FUN_1408a0d30(map +0x20, group +0x24)). houseName is the character's name, address the map's text, expire 0x7ce with the
    /// days to +0x30 (only when not negative), priceType 0, price / extend the contract and extension prices: meso 0x7e2,
    /// merat 0x7e3 (with FUN_1409404f0 grouping), any other item "%s x%d".
    /// </summary>
    void Fill()
    {
        if (!HasPlayer() || OwnInfo() is not { HomeExpiry: not 0 } info) return;
        if (Host?.Entity is not { } e) return;
        var maps = Maps();
        if (maps?.GroupOf(info.Field20, info.Field24) == null) return;
        var members = new List<(string, object)>
        {
            ("houseName", ShownName(PlayerName(), true)),
            ("address", MapText(info.Field20) ?? ""),
        };
        long days = (info.HomeExpiry - ServerTime()) / 86400;   // CTimeSpan::GetDays truncates toward zero
        if (days >= 0) members.Add(("expire", F(0x7ce, days)));
        members.Add(("priceType", 0));
        var contract = maps.Price(info.Field20, info.Field24, false, MesoOrMerat, ContractSaleRate()) ?? (0, 0);
        var extension = maps.Price(info.Field20, info.Field24, true, MesoOrMerat, ExtensionSaleRate()) ?? (0, 0);
        members.Add(("price", PriceText(contract.Item, contract.Price)));
        members.Add(("extend", PriceText(extension.Item, extension.Price)));
        Host.Invoke(e, "initData", Host.Obj(members.ToArray()));
    }

    static bool MesoOrMerat(int id) => DropPickup.IsMesoId(id) || DropPickup.IsMeratId(id);

    string PriceText(int item, long price) =>
        DropPickup.IsMesoId(item) ? F(0x7e2, AchieveTexts.Group(price))
        : DropPickup.IsMeratId(item) ? F(0x7e3, AchieveTexts.Group(price))
        : $"{ItemName(item)} x{(int)price}";
}
