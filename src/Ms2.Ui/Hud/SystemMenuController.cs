using Ms2.Net;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>One channel row of the system menu's list (UIServerListDialog::BuildChannelList @0x141ad3370).</summary>
public readonly record struct ChannelRow(int Id);

/// <summary>
/// The C++ side of the system menu, UISystemMenuDialog (client/ms2/uisystemmenudialog.cpp; UI id 0x4e21), for its movie
/// uisystemmenudialog. The menu's layout, buttons and channel list are the movie's; this sends in the leave entry, the
/// red circle and the channel rows, and handles the movie's calls.
/// </summary>
public sealed class SystemMenuController : UiController, IMessageBoxListener, IMessageBoxTimerListener
{
    public override string Movie => "uisystemmenudialog";
    protected override bool TweenEnabled => true;   // UISystemMenuDialog ctor: SetTweenEnabled(1) (uisystemmenudialog.cpp:136)

    /// <summary>The ctor sets flag 1 (uisystemmenudialog.cpp:137): Esc reaches the field's toggle, never the dialog's own close.</summary>
    public override bool NotClosable => true;
    protected override string EntityMethod => "arrangeConrols";

    /// <summary>The field's CFieldDataCli::m_nMapType; null when the field has no field data.</summary>
    public int? MapType;
    /// <summary>Global data (region 2): the survival map types 15 and 16 have the leave entry with their own two texts.</summary>
    public bool Global;
    /// <summary>GetLeaveButtonText(map type) (@0x141b146a0); null when it cannot be made here (the entry stays hidden).</summary>
    public string LeaveText;
    /// <summary>FUN_1418fd280: the player is in a house of their own (no house state offline: false).</summary>
    public bool InOwnHouse;
    /// <summary>m_198 (SetRedCircle @0x141b144f0): the option entry's red circle.</summary>
    public bool RedCircle;
    /// <summary>GetCurrentChannel.</summary>
    public int CurrentChannel = 1;
    /// <summary>The current server's channels in map order (CMultiServer::m_channels); rows above the channel limit are
    /// already left out by the caller when the build is older than 50.</summary>
    public IReadOnlyList<ChannelRow> Channels = Array.Empty<ChannelRow>();
    /// <summary>GetStringCommon(0x579), s_word_ch.</summary>
    public string ChannelWord = "";
    /// <summary>The field's channel group name (string table 0x17 by GetFieldChannelGroupId); not used when the client
    /// country is 2 (DAT_143ab0248).</summary>
    public string ChannelGroupName = "";
    public bool CountryIs2;

    /// <summary>OpenGameOptionDialog(page) @0x141b14560: the options dialog opens on that page (0 for OnGameOption, which
    /// opens it without SetTab), then the menu closes.</summary>
    public event Action<int> OpenGameOption;
    /// <summary>OnSelectCharacter @0x141b14600: GetNetworkService()->SendRequestQuit(). The menu stays.</summary>
    public event Action SelectCharacter;
    /// <summary>FUN_1418fc760 OnGameExit (uichatballoon.cpp:463): message box 0x288 (s_msg_game_over), type 0x17.</summary>
    public event Action GameExit;
    /// <summary>OnLeaveHomeClick @0x141b13b00 (map type 3): LeaveHome (@0x141b13b30), which the HUD runs (<see cref="Ms2.Ui.HomeReturn.LeaveHome"/>).</summary>
    public event Action LeaveHome;
    /// <summary>CFieldDataCli::m_nFieldID (WorldService::GetFieldData); null when the field has no field data.</summary>
    public Func<int?> FieldId = () => null;
    /// <summary>GetDungeonName (@0x140cd7d20): string table 3 (the map names) by the field id.</summary>
    public Func<string> DungeonName = () => "";
    /// <summary>DAT_143ab2884 is a room whose m_defaultRevivalLimitCount is above 0 (GetLeaveBoxText, map type 5).</summary>
    public Func<bool> RoomHasRevivalLimit = () => false;
    /// <summary>The constants' leave box seconds (Constants +0xcfe0, RoomExitWaitSecond).</summary>
    public Func<int> LeaveBoxSeconds = () => 0;
    /// <summary>The common string by id (GetStringCommon) and by key (GetStringCommonByKey).</summary>
    public Func<int, string> CommonById;
    public Func<string, string> CommonByKey;
    /// <summary>FUN_140710590: the packet goes to the server.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73c60: show the box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200: show the next queued box.</summary>
    public Action NextBox = MessageBoxQueue.Next;

    /// <summary>The field id whose leave click shows the UGC OX quiz's warning instead of the box (OnLeaveFieldClick @0x141b13880,
    /// uisystemmenudialog.cpp:331).</summary>
    public const int LeaveWarningField = 0x3a2c94b;
    /// <summary>s_bHost of the UGC OX quiz event (unit_140dfef30_ugcoxevent.cpp): the own player hosts the running quiz.</summary>
    public Func<bool> UgcOxHost = () => false;
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords.</summary>
    public Func<string, string> ReplaceObjectAndValueWords = s => s;
    /// <summary>WorldService::FUN_141bc80c0(channel): asks to change channel; false keeps the current one selected.</summary>
    public Func<int, bool> ChangeChannel = _ => false;
    /// <summary>Server extension ChannelLoad: the channel's load percent for the dropdown word, null (the default) keeps the client's label.</summary>
    public Func<int, int?> ChannelLoad = _ => null;

    bool open;

    /// <summary>FUN_141924740: open and not closing (the ctor @0x141b12ad0 turns the tween on, as UiController opens).</summary>
    public bool IsOpen => open;

    /// <summary>The menu's leave entry shows for these map types (FUN_1403751b0: 3, 5, 7, 8, 9, 13, 14, 17, 90; the global
    /// client's also 15 and 16).</summary>
    public static bool HasLeaveEntry(int mapType, bool global = false) =>
        mapType is 3 or 5 or 7 or 8 or 9 or 13 or 14 or 17 or 90 || global && mapType is 15 or 16;

    /// <summary>
    /// GetLeaveButtonText @0x141b146a0 from the common strings by key (the numeric ids are commonstringtable.cpp's): a home
    /// is 0xaaf s_room_exit_ugc_indoor outside the design (0xabb), blueprint (0xabc) and preview (0xabd) states; 8 and 14
    /// format 0xab1 s_room_exit_massive_event with the dungeon name (GetDungeonName, "" without one), by
    /// <paramref name="format"/> when given, else ClientFormat over <paramref name="common"/>. The global
    /// client (0x140e67490) has one text for 15 and 16.
    /// </summary>
    public static string LeaveButtonText(int mapType, Func<string, string> common, int houseState = 0, string dungeonName = null,
        Func<string, object[], string> format = null, bool global = false) => mapType switch
    {
        3 => common(houseState switch
        {
            1 => "s_room_exit_msg_design",
            3 => "s_room_exit_msg_blueprint",
            2 => "s_room_exit_msg_blueprint_preview",
            _ => "s_room_exit_ugc_indoor",
        }),
        5 => common("s_room_exit_dungeon"),
        7 => common("s_room_exit_bonus"),
        8 or 14 => format != null ? format("s_room_exit_massive_event", new object[] { dungeonName ?? "" })
            : ClientFormat.Format(common("s_room_exit_massive_event") ?? "", dungeonName ?? ""),
        9 => common("s_room_exit_pvp_zone"),
        13 => common("s_room_exit_arcade"),
        15 or 16 when global => common("s_room_exit_maple_survival"),
        _ => common("s_room_exit_name_" + mapType.ToString(System.Globalization.CultureInfo.InvariantCulture)),
    };

    /// <summary>
    /// GetLeaveBoxText @0x141b149d0 from the common strings: 0xab3 (3), 0xab7 (7), 0xab8 (8 and 14), 0xab9 (9) take the dungeon
    /// name; 5 is s_room_exit_msg_dungeon, or s_room_exit_msg_default_revival_limit_dungeon in a room with a default revival
    /// limit; 13 is s_room_exit_msg_arcade; the rest s_room_exit_msg_{type}. The global client (0x140e676f0) has one text
    /// for 15 and 16, without an argument.
    /// </summary>
    public static string LeaveBoxText(int mapType, Func<int, string> byId, Func<string, string> byKey, string dungeonName,
        bool roomHasRevivalLimit, bool global = false) => mapType switch
    {
        3 => ClientFormat.Format(byId(0xab3) ?? "", dungeonName),
        5 => ClientFormat.Format(byKey(roomHasRevivalLimit ? "s_room_exit_msg_default_revival_limit_dungeon" : "s_room_exit_msg_dungeon") ?? "", dungeonName),
        7 => ClientFormat.Format(byId(0xab7) ?? "", dungeonName),
        8 or 14 => ClientFormat.Format(byId(0xab8) ?? "", dungeonName),
        9 => ClientFormat.Format(byId(0xab9) ?? "", dungeonName),
        13 => ClientFormat.Format(byKey("s_room_exit_msg_arcade") ?? "", dungeonName),
        15 or 16 when global => byKey("s_room_exit_msg_maple_survival") ?? "",
        _ => ClientFormat.Format(byKey("s_room_exit_msg_" + mapType.ToString(System.Globalization.CultureInfo.InvariantCulture)) ?? "", dungeonName),
    };

    string ById(int id) => (CommonById ?? (i => Model?.Tables.Common(i)))(id) ?? "";
    string ByKey(string key) => (CommonByKey ?? (k => Model?.Tables.Common(k)))(key) ?? "";

    /// <summary>
    /// OnLeaveFieldClick @0x141b13880: no field data does nothing; the warning field shows the UGC OX quiz's leave warning
    /// (<see cref="ShowLeaveWarning"/>); otherwise the "leaveInField" box (GetLeaveBoxText for the field's map type, the leave button label 0x476, a countdown
    /// of the constants' seconds with the common string 0x2b8) goes to the message box layer.
    /// </summary>
    public void OnLeaveFieldClick()
    {
        if (FieldId() is not int field || MapType is not int type) return;
        if (field == LeaveWarningField)
        {
            ShowLeaveWarning();
            return;
        }
        var box = MessageBoxQueue.Create(0, LeaveBoxText(type, ById, ByKey, DungeonName(), type == 5 && RoomHasRevivalLimit(), Global), this, "leaveInField");
        box.SetButtonLabelIds(0x476, 0, 0);
        box.SetTimer(LeaveBoxSeconds(), 1, ById(0x2b8));
        ShowBox(box);
    }

    /// <summary>
    /// ShowLeaveWarning @0x140dffb50 (unit_140dfef30_ugcoxevent.cpp:341): the host's text s_ugcox_leave_warning_host with the
    /// object and value words replaced, the others' s_ugcox_leave_warning_entry, in a box of type 1 (yes/no) with this menu as
    /// the listener and the tag "leaveInField", answered by FUN_140dffdf0 (:363): yes sends the host's HomeAction (10, 9),
    /// then RequestMoveField mode 1 for everyone.
    /// </summary>
    void ShowLeaveWarning()
    {
        string msg = UgcOxHost() ? ReplaceObjectAndValueWords(ByKey("s_ugcox_leave_warning_host")) ?? "" : ByKey("s_ugcox_leave_warning_entry");
        var box = new MessageBoxData(1) { Msg = msg, Callback = OnLeaveWarning, Listener = this, Extra = "leaveInField" };
        box.SetButtonPreset(1);
        ShowBox(box);
    }

    /// <summary>FUN_140dffdf0 @0x140dffdf0 (unit_140dfef30_ugcoxevent.cpp:363): the leave warning answered.</summary>
    bool OnLeaveWarning(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        if (UgcOxHost()) Send(new UgcOxRequest(UgcOxRequest.SubHostLeave));
        Send(new RequestMoveFieldLeave());
        return true;
    }

    /// <summary>OnMessage @0x141b131c0: the "leaveInField" box answered 0 shows the next queued box (FUN_14151f200).</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button == 0 && tag == "leaveInField") NextBox();
        return false;
    }

    /// <summary>OnMessage 0x7d2 (@0x141b131c0): the leave box's countdown ended; RequestMoveField with mode 1.</summary>
    public void OnTimerComplete(MessageBoxController sender, string extra) => Send(new RequestMoveFieldLeave());

    /// <summary>OnLoadInit @0x141b12d50, then OnLoadComplete @0x141b132d0 (UIDialog's, setTopMostEnable(1), Notify).
    /// OnLoadInit runs here, after the movie's first frames, as the host has no separate load-init step.</summary>
    public override void OnLoadComplete()
    {
        OnLoadInit();
        base.OnLoadComplete();
        open = true;
        Host.Invoke("setTopMostEnable", true);   // FUN_141923680(1): ASWindow::SetTopMostEnable
        Notify();
    }

    void OnLoadInit()
    {
        var exitRoom = Host.Child("m_exitRoom");
        if (MapType is int t && HasLeaveEntry(t, Global) && (t == 3 || !InOwnHouse))
        {
            if (LeaveText != null && exitRoom != null)
            {
                Func<object[], object> click = _ => { if (t == 3) LeaveHome?.Invoke(); else OnLeaveFieldClick(); return null; };
                Host.Invoke(exitRoom, "addEventListener", "buttonClick", click, false, 0, false);   // ASButton::AddClickHandler
                Host.Set(exitRoom, "label", LeaveText);                                              // FUN_1422cdfb0
                Host.SetVisible(exitRoom, true);                                                     // vfunc_3(1)
            }
            else Host.RT.NoteMissing($"system menu: the leave entry's text for map type {t}");
        }
        Host.Invoke("arrangeConrols");
        if (Host.Has(Host.Entity, "setSystemOptionNotifyRedCircle")) Host.Invoke("setSystemOptionNotifyRedCircle", RedCircle);
    }

    /// <summary>
    /// Notify @0x141b13640: m_180 = the current channel; the rows {id, label, labelDropdown = "{0} {1}" of s_word_ch and the
    /// id} with the current one's index (BuildChannelList @0x141ad3370); the prefix is the channel group name and a space
    /// when there is one.
    /// </summary>
    public void Notify()
    {
        if (Host?.Entity == null) return;
        int selected = 0, i = 0;
        var rows = new List<object>();
        bool sm = IsStreamerMode;
        foreach (var c in Channels)
        {
            string label = Ms2.Formats.Options.StreamerMode.ChannelLabel(
                ChannelWord + " " + c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), sm);
            rows.Add(new Dictionary<string, object> { ["id"] = c.Id, ["label"] = label, ["labelDropdown"] = ChannelLoadLabel.Decorate(label, ChannelLoad(c.Id)) });
            if (c.Id == CurrentChannel) selected = i;
            i++;
        }
        string name = CountryIs2 ? "" : Ms2.Formats.Options.StreamerMode.ChannelGroup(ChannelGroupName, sm);
        string prefix = name.Length == 0 ? "" : name + " ";
        Host.Invoke("buildChannelList", rows, selected, prefix);
    }

    public override void OnStreamerModeChanged() => Notify();

    /// <summary>SelectCurrentChannel @0x141b14630.</summary>
    public void SelectCurrentChannel()
    {
        if (Host?.Entity != null) Host.Invoke("setSelectedChannel", CurrentChannel);
    }

    /// <summary>vfunc_67 (UIDialog's close; UISystemMenuDialog's also sets m_180 = 0).</summary>
    public override void Close()
    {
        open = false;
        base.Close();
    }

    /// <summary>vfunc_28 @0x141b13330: FUN_1418fc760's calls (OnGameExit, OnGameOption), then the menu's. UIDialog's
    /// (OnCloseDialog, OnEndClose, the drag calls) are taken by the host first.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, "OnGameExit")) { GameExit?.Invoke(); return true; }
        if (Is(name, "OnGameOption")) { OpenGameOption?.Invoke(0); return true; }
        if (Is(name, "OnGameOptionDialog")) { OpenGameOptionDialog(1); return true; }
        if (Is(name, "OnSelectCharacter")) { SelectCharacter?.Invoke(); return true; }
        if (Is(name, "onGraphic")) { OpenGameOptionDialog(6); return true; }
        if (Is(name, "OnChangeChannel"))
        {
            if (args.Length > 0 && !ChangeChannel(Avm2.Rt.ToInt32(args[0]))) SelectCurrentChannel();
            return true;
        }
        return false;
    }

    void OpenGameOptionDialog(int page)
    {
        OpenGameOption?.Invoke(page);
        Close();
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
