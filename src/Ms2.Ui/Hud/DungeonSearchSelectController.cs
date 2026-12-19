using Ms2.Avm2;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// The room picker of the dungeon search dialog, UIDungeonSearchSelectDialog (uidungeonsearchselectdialog.cpp; UI id 0x4f22, a
/// UIModalDialog, movie uidungeonsearchselectdialog, GetTypeName "DungeonSearchSelectDialog"). The search dialog's setting button
/// (FUN_140e19380) gives it the page and the rooms picked so far (InitSelection @0x140e27ed0); it lists the rooms of the page's dungeon
/// group (GetGroupRooms) as check boxes, red where the player cannot enter, and a "recommend" radio that stands for all of them. Its OK
/// button (FUN_140e281f0) hands the ticked ids to the search dialog (SetPageRooms, empty while the radio is selected) and closes. The
/// ctor sets m_nPage = 1, m_bAll = true and SetTweenEnabled(1).
/// STILL-OPEN: the list redraws the client makes on its own besides a scroll are not followed (<see cref="Tick"/>).
/// </summary>
public sealed class DungeonSearchSelectController : ModalDialogController
{
    public const int UiId = 0x4f22;                     // vfunc_48
    public override int TypeId => UiId;

    /// <summary>The check box rows of the movie (m_listItem1..11).</summary>
    public const int ItemCount = 11;

    public override string Movie => "uidungeonsearchselectdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "DungeonSearchSelectDialog";
    protected override bool TweenEnabled => true;

    /// <summary>The colours of a room's text (FUN_14183e930): white where the player can enter it, red otherwise.</summary>
    public const int EnterableColor = 0xffffff, BlockedColor = 0xff0000;

    // m_nPage, m_bAll, m_rooms (GetGroupRooms of the page), m_allRooms (the ids the search dialog offers), m_selected, m_roomOfRow.
    readonly SortedSet<uint> selected = new();
    readonly List<uint> allRooms = new();
    readonly List<DungeonRoomData> rooms = new();
    readonly int[] roomOfRow = new int[ItemCount];
    int pageNumber = 1;
    bool all = true;
    bool applying;
    int lastScroll = -1;
    object page;
    object radio;

    /// <summary>m_nPage: 1 the custom (normal) page, 2 the raid page.</summary>
    public int Page => pageNumber;
    /// <summary>m_bAll: the radio is selected and the search takes every room.</summary>
    public bool All => all;
    /// <summary>The ids ticked now (m_selected).</summary>
    public IReadOnlyCollection<uint> Selected => selected;
    /// <summary>The rooms the list shows now (m_rooms).</summary>
    public IReadOnlyList<DungeonRoomData> Rooms => rooms;

    /// <summary>The room table (GetGroupRooms).</summary>
    public Func<DungeonRoomTable> RoomTable = () => null;
    /// <summary>CanEnterDungeonRoom(room id) for the local player.</summary>
    public Func<uint, bool> CanEnterRoom = _ => false;
    /// <summary>The local player exists (the row fill returns without one).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>GetDungeonSearchDialog(0x4f1c)->SetPageRooms(page, ids); not called while the search dialog is not open.</summary>
    public Func<int, IReadOnlyCollection<uint>, bool> ApplyRooms = (_, _) => false;

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>
    /// InitSelection (@0x140e27ed0) with InitTitleAndRadio (@0x140e27f80): the page, the rooms the search dialog offers (m_allRooms)
    /// and the rooms picked so far. No pick means all of them (m_bAll); then m_selected is every offered room, else the pick. The
    /// title is s_dungeonSearchSelect_title_normal on page 1 and s_dungeonSearchSelect_title_raid otherwise, the radio shows m_bAll.
    /// </summary>
    public void InitSelection(int nPage, IEnumerable<uint> offered, IReadOnlyCollection<uint> picked)
    {
        pageNumber = nPage;
        allRooms.Clear();
        allRooms.AddRange(offered);
        all = picked == null || picked.Count == 0;
        selected.Clear();
        foreach (uint id in all ? allRooms : picked) selected.Add(id);
        rooms.Clear();
        var table = RoomTable();
        if (table != null) rooms.AddRange(table.GetGroupRooms(nPage));
        if (Host?.Entity != null) { InitTitleAndRadio(); UpdateListCount(); }
    }

    /// <summary>InitTitleAndRadio (@0x140e27f80).</summary>
    void InitTitleAndRadio()
    {
        if (Host.Child("m_title") is { } title)
            Host.Set(title, "htmlText", pageNumber == 1 ? "$s_dungeonSearchSelect_title_normal" : "$s_dungeonSearchSelect_title_raid");
        SetRadio(all);
    }

    void SetRadio(bool value)
    {
        if (radio == null) return;
        applying = true;
        try { Host.Set(radio, "selected", value); }
        finally { applying = false; }
    }

    /// <summary>
    /// OnLoadComplete (@0x140e26eb0): UIModalDialog's, the drag bar, BindCloseButton("m_closeButton"), then m_radioRecommend, m_customPage
    /// and m_okButton (the load ends without one) with the page's m_customList and m_listItem1..11. The OK handler (FUN_140e281f0), the
    /// radio's click (OnSelectAllClick), each row's data handler (FUN_140e28280) and its check box's select (FUN_140e288f0) and click
    /// (FUN_140e28a40) handlers are set. OnRowTooltip (@0x140e286a0) is never bound: nothing in the client refers to it, so the rows have
    /// no tooltip.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        BindCloseButton("m_closeButton");
        radio = Host.Child("m_radioRecommend");
        page = Host.Child("m_customPage");
        var ok = Host.Child("m_okButton");
        if (radio == null || page == null || ok == null) { Host.RT.NoteMissing("dungeon search select: radio, page or ok button"); return; }
        var list = Host.Child("m_customList", page);
        if (list == null) { Host.RT.NoteMissing("dungeon search select: m_customList"); return; }
        Array.Clear(roomOfRow);

        Func<object[], object> onOk = _ => { Host.RT.Guard("dungeon search select ok", OnOk); return null; };
        Host.Invoke(ok, "addEventListener", "buttonClick", onOk, false, 0, false);
        Func<object[], object> onAll = _ => { Host.RT.Guard("dungeon search select all", OnSelectAllClick); return null; };
        Host.Invoke(radio, "addEventListener", "buttonClick", onAll, false, 0, false);
        for (int i = 1; i <= ItemCount; i++)
        {
            if (Host.Child("m_listItem" + i, page) is not { } item || Host.Child("m_checkBox", item) is not { } check) continue;
            int row = i - 1;
            Func<object[], object> onSelect = _ => { Host.RT.Guard("dungeon search select check", () => OnCheck(row)); return null; };
            Host.Invoke(check, "addEventListener", "select", onSelect, false, 0, false);
            Func<object[], object> onClick = _ => { Host.RT.Guard("dungeon search select click", () => OnCheckClick(row)); return null; };
            Host.Invoke(check, "addEventListener", "buttonClick", onClick, false, 0, false);
        }

        InitTitleAndRadio();
        UpdateListCount();
    }

    /// <summary>BindCloseButton (uidialog.cpp:977): the child's click runs the close.</summary>
    void BindCloseButton(string name)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("dungeon search select: " + name); return; }
        Func<object[], object> f = _ => { Close(); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>
    /// vfunc_26: UIDialog's close, then the rooms, the selection and the rows' indices cleared.
    /// </summary>
    public override void Close()
    {
        base.Close();
        rooms.Clear();
        allRooms.Clear();
        selected.Clear();
        Array.Clear(roomOfRow);
        lastScroll = -1;
        page = null;
        radio = null;
    }

    /// <summary>
    /// UpdateListCount: ASCoreList::SetEmptyItemCount(m_rooms.size()), then the list is redrawn and the rows take their data
    /// (<see cref="ApplyItems"/>).
    /// </summary>
    public void UpdateListCount()
    {
        if (Host?.Entity == null || page == null || Host.Child("m_customList", page) is not { } list) return;
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        for (int i = 0; i < rooms.Count; i++) Host.Invoke(dp, "push", new Dictionary<string, object>());
        Host.Set(list, "dataProvider", dp);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        ApplyItems();
    }

    /// <summary>OnSelectAllClick (@0x140e28170): nothing while m_bAll; else m_bAll is set, m_selected is every offered room and the list is redrawn.</summary>
    public void OnSelectAllClick()
    {
        if (all) return;
        all = true;
        selected.Clear();
        foreach (uint id in allRooms) selected.Add(id);
        UpdateListCount();
    }

    /// <summary>
    /// OK (FUN_140e281f0): the search dialog (0x4f1c), if open, takes the ticked ids as the page's rooms (none while m_bAll: the search is
    /// then over every offered room); the dialog closes either way.
    /// </summary>
    public void OnOk()
    {
        ApplyRooms(pageNumber, all ? Array.Empty<uint>() : selected.ToArray());
        Close();
    }

    /// <summary>The row's text (FUN_140e28280): GetRoomListText(room, true) in <see cref="EnterableColor"/> or <see cref="BlockedColor"/>
    /// by CanEnterDungeonRoom.</summary>
    public string RowText(DungeonRoomData room)
    {
        bool ok = CanEnterRoom(room.Id);
        return DungeonRoomInfoPanel.Colored(DungeonRoomDialogController.RoomListText(Model.Tables, room, true), ok ? EnterableColor : BlockedColor);
    }

    /// <summary>
    /// The row's data handler (FUN_140e28280): with a row or check box missing or no local player nothing happens; past m_rooms the row is
    /// hidden. Else the row shows, m_roomOfRow[row] takes the index, the check box takes HTML text (<see cref="RowText"/>) and the state
    /// of its id in m_selected. Returns false where the row stays unchanged.
    /// </summary>
    public bool ItemData(int row, int roomIndex)
    {
        if (row < 0 || row >= ItemCount || page == null) return false;
        var item = Host.Child("m_listItem" + (row + 1), page);
        var check = item == null ? null : Host.Child("m_checkBox", item);
        if (check == null || !HasLocalPlayer()) return false;
        if (roomIndex < 0 || roomIndex >= rooms.Count) { Host.Set(item, "visible", false); return true; }
        var room = rooms[roomIndex];
        Host.Set(item, "visible", true);
        roomOfRow[row] = roomIndex;
        Host.Set(item, "mouseChildren", true);
        Host.Set(check, "isHtml", true);
        Host.Set(check, "label", RowText(room));
        Host.Set(check, "selected", selected.Contains(room.Id));
        return true;
    }

    /// <summary>The movie never calls the renderers' "fnSetData" (as3-runtime-gaps.md), so the data handler runs here: each renderer reads
    /// its list index and takes <see cref="ItemData"/>. The state it sets raises "select" on the check box, so the handler is guarded.</summary>
    void ApplyItems()
    {
        applying = true;
        try
        {
            for (int i = 1; i <= ItemCount; i++)
            {
                if (Host.Child("m_listItem" + i, page) is not { } item) continue;
                ItemData(i - 1, Rt.ToInt32(Host.Get(item, "index")));
            }
        }
        finally { applying = false; }
    }

    /// <summary>The check box's select handler (FUN_140e288f0): the id of the row's room joins or leaves m_selected by the box's state.</summary>
    void OnCheck(int row)
    {
        if (applying || row < 0 || row >= ItemCount || page == null) return;
        int index = roomOfRow[row];
        if (index < 0 || index >= rooms.Count) return;
        if (Host.Child("m_listItem" + (row + 1), page) is not { } item || Host.Child("m_checkBox", item) is not { } check) return;
        uint id = rooms[index].Id;
        if (Rt.ToBoolean(Host.Get(check, "selected"))) selected.Add(id);
        else selected.Remove(id);
    }

    /// <summary>The check box's click handler (FUN_140e28a40): a pick of one room leaves "all": m_bAll is cleared and the radio unselected.</summary>
    void OnCheckClick(int row)
    {
        if (row < 0 || row >= ItemCount || page == null) return;
        all = false;
        SetRadio(false);
    }

    /// <summary>A click on the row's check box, for checks and scripted runs: the state flips (the select handler runs), then the click handler.</summary>
    public bool Toggle(int row)
    {
        if (page == null || Host.Child("m_listItem" + (row + 1), page) is not { } item || Host.Child("m_checkBox", item) is not { } check) return false;
        Host.Set(check, "selected", !Rt.ToBoolean(Host.Get(check, "selected")));
        OnCheckClick(row);
        return true;
    }

    /// <summary>The per-tick look at the list: a changed scroll position redraws the renderers, whose labels the redraw cleared.</summary>
    public void Tick()
    {
        if (Host?.Entity == null || IsClosed || page == null || Host.Child("m_customList", page) is not { } list) return;
        int pos = Rt.ToInt32(Host.Get(list, "scrollPosition"));
        if (pos == lastScroll) return;
        lastScroll = pos;
        Host.Invoke(list, "validateNow");
        ApplyItems();
    }
}
