using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// The GMS2 client's apartment window (UI id 0x4e75, movie uiapartmentdialog, AS3 class ApartmentDialog). The owned portal of
/// a sellType 2 group opens it (PortalAction @0x140956aa0 → @0x1404f7cd0 → the select @0x140cf5e50) in place of the room
/// request: the broker, the own door, the lobby door and the room number door. The KMS client this port follows never makes
/// the window (its ctor @0x1418b57f0 has no caller; CreateAllDialogs @0x141adf580 leaves 0x4e74 out), so only a GMS2 session
/// opens it.
/// <list type="bullet">
/// <item>The own door (m_door0, or m_door3 in the merat style) moves to the own room; the lobby door (m_door1 / m_door4) to
/// room -1; the number door (m_door2 / m_door5) asks the room number box (type 0xc, tag "roomNumber").</item>
/// <item>The broker and the contract button open the plot window (UIRealEstateDialog) on the group.</item>
/// <item>A key bound to action 0x493e2 moves to the own room.</item>
/// </list>
/// The texts are the GMS2 client's common ids (<see cref="Ms2.Formats.Text.Gms2CommonStringIds"/>), so they are held by key.
/// </summary>
public sealed class ApartmentDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4e75;
    /// <summary>The room number box's tag (its extra; the number door @0x140cf6220, the answer @0x140cf5570, mode 1 @0x140cf6010).</summary>
    public const string RoomNumberTag = "roomNumber";
    /// <summary>The own room key (action 0x493e2), also the door tooltip's key name.</summary>
    public const int MoveAction = 0x493e2;

    public override string Movie => "uiapartmentdialog";
    protected override bool TweenEnabled => true;   // UIApartmentDialog ctor @0x1418b57f0: SetTweenEnabled(1) (uiapartmentdialog.cpp:85)
    public override string TypeName => "ApartmentDialog";
    /// <summary>The AS3 ApartmentDialog's own method, which finds its clip.</summary>
    protected override string EntityMethod => "updateMyDoorTooltip";

    /// <summary>+0x178: 0 meso, 1 merat (IsMeratId of the group's contract price item).</summary>
    public int Style { get; private set; }
    /// <summary>+0x17c: 0x31 the own home is this group, 0x2f no free room, else 0 (@0x140930da0).</summary>
    public int BrokerState { get; private set; }
    /// <summary>+0x180 / +0x184 / +0x188: the portal's target map, the portal and the group (the select @0x140cf5e50).</summary>
    public int Target { get; private set; }
    public int PortalId { get; private set; }
    public int Group { get; private set; }
    /// <summary>+0x18c: the own room (the first block of the group the own account owns), 0 for none.</summary>
    public int Room { get; private set; }

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>The field's map id (0x140ee2150 on the field service).</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>GetUGCMap's table.</summary>
    public Func<UgcMapTable> Maps = () => null;
    /// <summary>CubeMapInformationService's plot tables (f138 owners); null for no service.</summary>
    public Func<CubePlots> Plots = () => null;
    /// <summary>The own home's plot (MyPC home info +0x20 map, +0x24 group); null without a home.</summary>
    public Func<(int Map, int Group)?> OwnPlot = () => null;
    /// <summary>The own account id the owner map is compared with (player +0x1b68).</summary>
    public Func<long> OwnAccountId = () => 0;
    /// <summary>The title text: CAddressTable::GetText (GMS2 @0x14050a110, CStringTable @0x140c984f0 with table 3), the map's
    /// name.</summary>
    public Func<int, string> MapText = _ => "";
    /// <summary>The common string table by key.</summary>
    public Func<string, string> CommonByKey = MessageBoxData.CommonByKey;
    /// <summary>GetActionKeyName(action, 0).</summary>
    public Func<int, string> ActionKeyName = _ => "";
    /// <summary>The key table's binding test (IsKeyBoundToAction).</summary>
    public Func<int, int, bool> KeyBound = (_, _) => false;
    /// <summary>PortalAction LastUsed (DAT_143ab288c) and SendRequestMoveFieldMode0(target, portal, group, room, "", "").</summary>
    public Action<int> SetLastUsedPortal = _ => { };
    public Action<int, int, int, int> SendMove = (_, _, _, _) => { };
    /// <summary>The plot window: open (when it is not) with SetGroupAndMapId(group, map).</summary>
    public Func<bool> RealEstateOpen = () => false;
    public Action<int, int> OpenRealEstate = (_, _) => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200: the next box.</summary>
    public Action NextBox = MessageBoxQueue.Next;

    object doorMine, doorLobby, doorNumber;

    /// <summary>The own pc's keys, UIObject::vfunc_47 (@0x14131edb0): move and skill (which holds the mouse wheel), taken in the
    /// load (uiapartmentdialog.cpp:126) and given back in the unload (vfunc_26 @0x1418b62f0, :141).</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    /// <summary>The window holds its keys.</summary>
    public bool KeysHeld => keys.Held;

    public ApartmentDialogController() { Unloaded += keys.Give; }

    /// <summary>The select (@0x140cf5e50): the portal's target, the portal and the group, before the open.</summary>
    public void Select(int target, int portalId, int group)
    {
        Target = target;
        PortalId = portalId;
        Group = group;
    }

    string Text(string key) => CommonByKey(key) ?? "";
    /// <summary>A Flash table row (the "$"-keyed text): s_apartment_myhome_tooltip is one in both data sets, not a common row.</summary>
    string Loc(string key) => Host.Player.Translate?.Invoke("$" + key) ?? "";

    /// <summary>The layout: UIDialog's centre.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    UgcMapTable.UgcGroup Row => Maps()?.GroupOf(FieldId(), Group);

    /// <summary>
    /// OnLoadComplete (@0x140cf4b70): UIDialog's; the style from the group's contract price item (IsMeratId, 0x140346960)
    /// and the movie's setStyle; the style's three doors (m_door0-2, or m_door3-5 in the merat style), the broker and the
    /// contract button get their click handlers; then the fill.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        Style = Row is { } row && DropPickup.IsMeratId(row.ContractPriceItemCode) ? 1 : 0;
        Host.Invoke(Host.Entity, "setStyle", Style);
        int first = Style == 1 ? 3 : 0;
        doorMine = Host.Child("m_door" + first);
        doorLobby = Host.Child("m_door" + (first + 1));
        doorNumber = Host.Child("m_door" + (first + 2));
        OnClick(Host.Child("m_broker"), "apartment broker", ClickBroker);
        OnClick(doorMine, "apartment own door", ClickMine);
        OnClick(doorLobby, "apartment lobby door", () => Move(-1));
        OnClick(doorNumber, "apartment number door", AskRoomNumber);
        OnClick(Host.Child("m_contractButton"), "apartment contract", Contract);
        Fill();
    }

    /// <summary>ASButton::AddClickHandler.</summary>
    void OnClick(object button, string what, Action act)
    {
        if (Rt.IsNullish(button)) return;
        Func<object[], object> click = _ => { Host.RT.Guard(what, act); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", click, false, 0, false);
    }

    /// <summary>
    /// GMS2 @0x1409308d0: the group's free rooms. No row 0; a sellType 2 row its indoorCount less the owned entries of the
    /// plot's owner map; any other row 1 while block 0 has no owner, else 0.
    /// </summary>
    public static int FreeRooms(UgcMapTable.UgcGroup row, CubePlots plots, int group)
    {
        if (row == null) return 0;
        if (row.SellType == 2) return row.IndoorCount - (plots?.OwnerCount(group) ?? 0);
        return plots?.FindOwner(group, 0) == null ? 1 : 0;
    }

    /// <summary>GMS2 @0x140930da0: 0x31 when the own home is this field's group, 0x2f with no free room, else 0.</summary>
    public static int BrokerStateOf((int Map, int Group)? own, int fieldId, int group, int freeRooms) =>
        own is { } o && o.Map == fieldId && o.Group == group ? 0x31 : freeRooms == 0 ? 0x2f : 0;

    /// <summary>
    /// The fill (@0x140cf58cb): the broker state and its lines; the own room (the first block of the group's owner map whose
    /// owner is the own account, @0x140cf58f2-@0x140cf59e5); the own door enabled with a room (0x1412d4210); the title; the
    /// own door's text (s_apartment_myhome with the room, else s_apartment_myhome_contract); the contract button while there is
    /// no room, its effect hidden; the style's emblem; the own door's tooltip (s_apartment_myhome_tooltip with the key name
    /// of action 0x493e2).
    /// </summary>
    public void Fill()
    {
        if (Host?.Entity is not { } e) return;
        var row = Row;
        var plots = Plots();
        int field = FieldId();
        BrokerState = BrokerStateOf(OwnPlot(), field, Group, FreeRooms(row, plots, Group));
        Room = 0;
        BrokerLines();
        Room = plots?.FirstBlockOwnedBy(Group, OwnAccountId()) ?? 0;
        if (!Rt.IsNullish(doorMine)) Host.Set(doorMine, "enabled", Room != 0);
        Host.SetChildText("m_title", MapText(field));
        Host.SetChildText("m_myDoorText", Room != 0
            ? ClientFormat.Format(Text("s_apartment_myhome"), Room)
            : ClientFormat.Format(Text("s_apartment_myhome_contract"), Room));
        Host.SetChildVisible("m_contractButton", Room == 0);
        Host.SetChildVisible("m_contractEffect", false);
        Host.SetChildVisible("m_emblem_normal", Style == 0);
        Host.SetChildVisible("m_emblem_merat", Style == 1);
        Host.Invoke(e, "updateMyDoorTooltip", ClientFormat.Format(Loc("s_apartment_myhome_tooltip"), ActionKeyName(MoveAction)));
    }

    /// <summary>The broker's two lines (@0x140cf6490): SetNestedChildText of m_brokerSay's m_default and m_say by the state.</summary>
    void BrokerLines()
    {
        var (def, say) = BrokerState switch
        {
            0x2f => ("s_realestate_broker_default_no_room", "s_realestate_broker_click_no_room"),
            0x31 => ("s_realestate_broker_default_my_house", "s_realestate_broker_click_my_house"),
            _ => ("s_realestate_broker_default_buy", "s_realestate_broker_click_buy"),
        };
        if (Host.Child("m_brokerSay") is not Ms2.Avm2.Flash.AsDisplayObject say0) return;
        Host.SetChildText("m_default", Text(def), say0);
        Host.SetChildText("m_say", Text(say), say0);
    }

    /// <summary>The UGC event (a contract): the fill, then the contract effect shown and played from frame 1.</summary>
    public void OnContracted()
    {
        if (Host?.Entity == null) return;
        Fill();
        var fx = Host.Child("m_contractEffect");
        if (Rt.IsNullish(fx)) return;
        Host.SetVisible(fx, true);
        Host.Invoke(fx, "gotoAndPlay", 1);
    }

    /// <summary>The broker: m_brokerSay plays "click"; with state 0 (a free room) the contract.</summary>
    void ClickBroker()
    {
        var say = Host.Child("m_brokerSay");
        if (!Rt.IsNullish(say)) Host.Invoke(say, "gotoAndPlay", "click");
        if (BrokerState == 0) Contract();
    }

    void ClickMine()
    {
        if (Room != 0) Move(Room);
    }

    /// <summary>The number door (@0x140cf6220): the input box (type 0xc) with s_apartment_input_room_number, tag "roomNumber",
    /// this window as the listener; the buttons are preset 2 (0x140dc94a0(box, 2), the SetButtonPreset shape).</summary>
    void AskRoomNumber()
    {
        var d = MessageBoxQueue.Create(0xc, Text("s_apartment_input_room_number"), this, RoomNumberTag);
        d.SetButtonPreset(2);
        ShowBox(d);
    }

    /// <summary>The move: a local player and a portal; LastUsed = the portal; RequestMoveField mode 0 (target, portal, group,
    /// room).</summary>
    public void Move(int room)
    {
        if (!HasPlayer() || PortalId == 0) return;
        SetLastUsedPortal(PortalId);
        SendMove(Target, PortalId, Group, room);
    }

    /// <summary>The contract: the plot window on the group and the field, when it is not open.</summary>
    public void Contract()
    {
        if (RealEstateOpen()) return;
        OpenRealEstate(Group, FieldId());
    }

    /// <summary>The key handler: a key bound to action 0x493e2 moves to the own room when there is one.</summary>
    public bool KeyPressed(int key)
    {
        if (!KeyBound(key, MoveAction)) return false;
        if (Room != 0) Move(Room);
        return true;
    }

    /// <summary>
    /// OnMessage of the room number box (@0x140cf5570): a tag starting "roomNumber" with button 0 splits on ','; _wtoi of
    /// floor (part 1) and number (part 2) give the room floor * 1000 + number - 1000 (0x14050a140) and the move (0x140cf5f50);
    /// the box stays. Fewer than three parts: the client throws (AtlThrow), so nothing here. Any other answer: the next box
    /// (0x140b4bba0).
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        tag ??= "";
        if (button == 0 && tag.StartsWith(RoomNumberTag, StringComparison.Ordinal))
        {
            var parts = tag.Split(',');
            if (parts.Length < 3) return true;
            int floor = Atoi(parts[1]), num = Atoi(parts[2]);
            Move(floor * 1000 + num - 1000);
            return true;
        }
        NextBox();
        return true;
    }

    /// <summary>_wtoi (ucrtbase _o__wtoi): leading white space, an optional sign, the digits; 0 for none, clamped.</summary>
    static int Atoi(string s)
    {
        s = s.TrimStart();
        int i = 0, sign = 1;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
        long v = 0;
        for (; i < s.Length && s[i] is >= '0' and <= '9'; i++) v = Math.Min(v * 10 + (s[i] - '0'), (long)int.MaxValue + 1);
        return (int)Math.Clamp(v * sign, int.MinValue, int.MaxValue);
    }

    /// <summary>
    /// CSceneStateGame::OnEnterUgcMap mode 1 (GMS2 @0x140cf6010): while the window is loaded, the message box layer's current
    /// box is the room number box, the box gets s_enter_ugcmap_result_not_exist_room as its error (UpdateErrorMessage) and the
    /// answer is used. Otherwise false.
    /// </summary>
    public bool EnterError(int mode, MessageBoxController layer)
    {
        if (Host?.Entity == null || layer == null || layer.IsIdle) return false;
        if (layer.CurrentBox is not { } box || box.Extra != RoomNumberTag || mode != 1) return false;
        layer.UpdateErrorMessage(Text("s_enter_ugcmap_result_not_exist_room"));
        return true;
    }
}
