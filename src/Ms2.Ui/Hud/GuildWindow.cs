using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the guild window.</summary>
public enum GuildSpot
{
    None, Body, DragBar, Close, Tab, EnterHouse, Donate, Invite, Mail, Attend, InnerTab, Row,
    Search, SearchByName, TurnBack, TurnOn, Join, Create, Accept, Reject, Listed,
    ChangeMark, ChangeNotice, Propensity, Capacity, Leave, Rank, Gauge, ExpInfo, GoldInfo,
    Sort, Memo, EditGrades, ChangeMaster, MemberGrade, Expel,
    UseSkill, UpgradeSkill, VsGame, VsInfo, Event,
    UpgradeHouse, HousePicture, Npc, Slot, Gift, Dungeon, Inform, Pvp, PvpRank, GradeHelp, Counts, Unfold,
    ScrollUp, ScrollDown, ScrollThumb, ScrollTrack,
    Popup, PopupBar, PopupClose, PopupOk, PopupCancel, GradeTab, Right, Field, NewGrade, Slider, Type, Receiver,
    PopupUp, PopupDown, PopupThumb, PopupTrack,
    MenuRow, MenuUp, MenuDown, MenuThumb, MenuTrack,
}

/// <summary>A part and which one of its kind (the tab, the row, the field).</summary>
public readonly record struct GuildHit(GuildSpot Part, int Index = 0)
{
    public static readonly GuildHit None = new(GuildSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(GuildHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>Where a part belongs: what is drawn over what, and what is cut at the list's edges.</summary>
public enum GuildArea { Frame, Page, List, Popup, Menu }

/// <summary>A list that drops down from a box of the window.</summary>
public enum GuildMenu { None, Sort, Grade, Receiver }

/// <summary>The texts typed in the window.</summary>
public enum GuildField { None, GradeName, MailTitle, MailBody, Count }

/// <summary>One part the mouse finds: its place, the symbol of the player's file it is drawn with (null: the canvas draws it as part of
/// something else) and its label.</summary>
public struct GuildPart
{
    public GuildArea Area;
    public GuildHit Hit;
    public double X, Y, Width, Height;
    public string Symbol, Label;
    /// <summary>The label is the player's text, not a key.</summary>
    public bool Plain;
    public bool Enabled, Selected;
    /// <summary>It asks the server for something: it waits while another request has no answer.</summary>
    public bool Asks;

    public readonly bool Has(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>
/// The guild window drawn without its movie, in the original's layout: where its parts are, and what the mouse does to them
/// (<see cref="GuildWindowState"/> holds what they show). It has no engine reference: the canvas reads it, <see cref="GuildWindowHost"/>
/// feeds it. The numbers are the places of the player's file (symbol guild_dialog and those of its pages).
/// </summary>
public sealed partial class GuildWindow : GuildWindowState, IDrawnWindow
{
    public const double Width = 780, Height = 717, BarHeight = 55;
    /// <summary>Where the pages have their corner.</summary>
    public const double PageX = 168, PageY = 80;
    public const double TabX = 14, TabY = 75, TabStep = 31, TabWidth = 139;
    public const double BarWidth = 22, Arrow = 22;
    public const double MenuRowHeight = 26;
    public const int MenuRows = 8;
    /// <summary>What an arrow or a notch moves a text by.</summary>
    public const int TextStep = 25;
    /// <summary>A request that takes longer than this turns its buttons gray.</summary>
    const double SlowAfter = 0.3;
    const int TooltipAlign = 1;

    /// <summary>How high a page's text is drawn (the notice, the storage's history). The canvas sets it.</summary>
    public Func<GuildPage, string, double> TextHeight = static (_, text) => text.Length == 0 ? 0 : 19;
    /// <summary>How wide a name is drawn that has a sign behind it: a member's in the list, the game's of the event page. The canvas sets it.</summary>
    public Func<GuildPage, string, double> NameWidth = static (_, name) => name.Length * 10;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<GuildHit, GuildHit> Hovered;
    /// <summary>A place of the window on the stage.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);
    public Action WindowDrag, WindowDrop;
    /// <summary>A press in a typed field, or in none of them.</summary>
    public Action<GuildField> FieldPicked = static _ => { };
    /// <summary>The letter's bar moved to a line.</summary>
    public Action<int> TextMoved;
    public Action Changed { get; set; }

    /// <summary>The movie's frame reaches further down than its pictures.</summary>
    public override (double Width, double Height) CentredSize => (Width, 733);

    public readonly ListScroll List = new(), Letter = new(), MenuBar = new();
    /// <summary>The house's picture, moved and enlarged with the mouse.</summary>
    public readonly PictureView House = new(PageX + 22, PageY + 49, 538, 269);

    public GuildWindow()
    {
        foreach (var s in new[] { List, Letter, MenuBar }) s.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        List.Moved = () => Mark(GuildDirty.List);
        Letter.Moved = () => { TextMoved?.Invoke(Letter.First); Mark(GuildDirty.Popup); };
        MenuBar.Moved = () => Mark(GuildDirty.Popup);
        House.Moved = () => Mark(GuildDirty.Page);
    }

    // ---- what is dirty

    GuildDirty dirty = GuildDirty.All;
    bool laid;

    protected override void Mark(GuildDirty what)
    {
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if ((what & ~(GuildDirty.Look | GuildDirty.Time)) != 0) laid = false;
        if (first) Changed?.Invoke();
        if (laid) return;
        KeepPress();
        var over = hover;
        if (hover.Part != GuildSpot.None) SetHover(HitTest(mouseX, mouseY));
        // another item can lie under the mouse now
        if (hover == over && hover.Part == GuildSpot.Slot) Hovered?.Invoke(over, over);
    }

    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != GuildDirty.None;
    /// <summary>Everything is drawn again; the texts may have another size now.</summary>
    public void MarkAll() { laid = false; dirty = GuildDirty.All; Changed?.Invoke(); }
    public GuildDirty TakeDirty() { var d = dirty; dirty = GuildDirty.None; return d; }

    protected override void PageOpened() { CloseMenu(); List.MoveTo(0); House.Reset(); }
    protected override void PopupChanged() { CloseMenu(); (PopupShiftX, PopupShiftY) = (0, 0); Letter.MoveTo(0); }
    protected override void RowsChanged() { if (Menu == GuildMenu.Receiver) CloseMenu(); }

    // ---- the lists

    /// <summary>A page's list: its corner in the window, the size of a row and how many show. <see cref="Text"/>: one text that scrolls
    /// by the point instead of rows.</summary>
    public readonly record struct Rows(double X, double Y, double RowWidth, double RowHeight, int Shown, int Count, double BarX, double BarY, double BarHeight)
    {
        public bool Text { get; init; }
        public double ViewHeight => Text ? RowHeight : Shown * RowHeight;
    }

    const int SlotColumns = 7, SlotRows = 5;
    public const double SlotSize = 60, SlotStep = 63;
    const double MatchRow = 62, MatchDetail = 185;

    static Rows At(double x, double y, double width, double row, int shown, int count, double barX = 0, double barY = 0, double barHeight = 0) =>
        new(PageX + x, PageY + y, width, row, shown, count, PageX + barX, PageY + barY, barHeight);

    /// <summary>The list of the open page and tab.</summary>
    public Rows ListNow => (Page, Inner) switch
    {
        (GuildPage.Join, 0) => At(11, 110, 560, 42, 9, Search.Count),
        (GuildPage.Join, _) => At(11, 52, 560, 42, 11, MyRequests.Count),
        (GuildPage.Accept, _) => At(11, 48, 560, 62, 7, Requests.Count),
        (GuildPage.Member, _) => At(11, 48, 536, 62, 7, Members.Count, 551, 48, 435),
        (GuildPage.Manage, _) => At(11, 48, 536, 62, 7, Managed.Count, 551, 48, 436),
        (GuildPage.Skill or GuildPage.MemberSkill, _) => At(10, 48, 538, 98, 5, Skills(Page).CanUse ? Skills(Page).Rows.Count : 0, 551, 48, 498),
        (GuildPage.Event, _) => At(5, 296, 542, 123, 2, Events.Count, 551, 296, 250),
        (GuildPage.House, 0) => At(130, 416, 409, 25, 5, Facilities.Count, 543, 412, 123),
        (GuildPage.House, _) => At(23, 101, 515, 62, 7, Npcs.Count),
        (GuildPage.Storage, 0) => At(56, 152, 438, SlotStep, SlotRows, (StorageSlots().Count + SlotColumns - 1) / SlotColumns, 551, 152, 312),
        (GuildPage.Storage, _) => Of(At(6, 56, 545, 443, 1, 1, 551, 56, 443), GuildPage.Storage, TextOf("m_history")),
        (GuildPage.Raid, 1) => At(12, 44, 530, 62, 8, Raids.Count, 553, 48, 495),
        (GuildPage.Info, _) => Of(At(232, 417, 318, 82, 1, 1, 551, 386, 113), GuildPage.Info, TextOf("m_guildNotifyText")),
        (GuildPage.History, 0) => At(10, 115, 537, 434, 1, (int)Math.Ceiling(MatchTop(Matches.Count)), 551, 113, 435) with { Text = true },
        (GuildPage.History, _) => At(15, 149, 531, 31, 13, Seasons.Count, 551, 113, 435),
        _ => default,
    };

    Rows Of(Rows r, GuildPage page, string text) => r with { Text = true, Count = text.Length == 0 ? 0 : (int)Math.Ceiling(TextHeight(page, text)) };

    /// <summary>How far below the first battle another one begins: the rounds of the unfolded one move those after it down.</summary>
    public double MatchTop(int row) => row * MatchRow + (Unfolded >= 0 && row > Unfolded ? MatchDetail : 0);
    public const double MatchFirst = 8;

    /// <summary>The scroll bar of the open page's list is in the window, with somewhere to go or not.</summary>
    public bool ListBar { get; private set; }

    /// <summary>Where a row of the open list lies in the window.</summary>
    public (double X, double Y) RowPlace(int row) => ListNow is { } l ? (l.X, l.Y + (row - List.First) * l.RowHeight) : default;

    // ---- the parts

    readonly List<GuildPart> parts = new();
    /// <summary>The parts from the back to the front.</summary>
    public IReadOnlyList<GuildPart> Parts { get { Lay(); return parts; } }

    void Add(GuildArea area, GuildSpot spot, int index, double x, double y, double w, double h, string symbol = null, string label = null, bool enabled = true,
        bool selected = false, bool asks = false, bool plain = false) =>
        parts.Add(new GuildPart
        {
            Area = area, Hit = new(spot, index), X = x, Y = y, Width = w, Height = h, Symbol = symbol, Label = label, Enabled = enabled && !(asks && Slow), Selected = selected,
            Asks = asks, Plain = plain,
        });
    /// <summary>A part of the page, by its place on the page.</summary>
    void Put(GuildSpot spot, double x, double y, double w, double h, string symbol = null, string label = null, bool enabled = true, bool selected = false, bool asks = false, int index = 0) =>
        Add(GuildArea.Page, spot, index, PageX + x, PageY + y, w, h, symbol, label, enabled, selected, asks);
    /// <summary>A part of a row, by its place in the row.</summary>
    void InRow(GuildSpot spot, int row, double x, double y, double w, double h, string symbol = null, string label = null, bool enabled = true, bool selected = false, bool asks = false)
    {
        var (left, top) = RowPlace(row);
        Add(GuildArea.List, spot, row, left + x, top + y, w, h, symbol, label, enabled, selected, asks);
    }

    public const string Button = "guild_btn_ch_home", GradeButton = "guild_grade_manage_btn", RankButton = "guild_rank_btn", ShowRank = "show_rank", CancelJoin = "guild_btn_type_d_c",
        SmallButton = "export_btn_type_d_b", TypeA = "export_btn_type_a", TypeB = "export_btn_type_b", Exit = "export_btn_exit", InfoSign = "export_btn_info", TabFace = "guild_renderer_tab",
        InnerFace = "tab_guild_report", Back = "export_btn_page_prev", On = "export_btn_page_next", BlackBox = "export_checkboxt_black", WhiteBox = "export_checkbox_white",
        Drop = "export_dropdown_ani", MenuFace = "export_renderer_dropdown", UpgradeSign = "guild_skill_upgrade_button", MemoSign = "guildMemoButton", UnfoldSign = "guild_button_expand",
        GradeSign = "guild_chamiponship_tooltip", CreateFace = "guild_button_create", HouseFace = "UIguildhousetheme_btn_a", RaidFace = "guild_raid_enter_btn", SendFace = "export_btn_type_b_186",
        InputFace = "export_input_text_common", CountFace = "UIGuildDialog_Storage_popup_cnt_textbox";

    void Lay()
    {
        if (laid) return;
        laid = true;
        parts.Clear();
        PlaceBars();
        LayFrame();
        LayPage();
        if (Popup != GuildPopup.None) LayPopup();
        if (Menu != GuildMenu.None) LayMenu();
    }

    Rows rowsLaid;      // the page's list as it was laid out last: a page of text measures it anew each time it is asked
    void PlaceBars()
    {
        var l = rowsLaid = ListNow;
        ListBar = l.BarHeight > 0;
        List.Unit = l.Text ? TextStep : 1;
        List.Place(l.BarX, l.BarY, BarWidth, Arrow, Math.Max(0, l.BarHeight - 2 * Arrow));
        if (l.Text) List.SetRows(l.Count > l.RowHeight ? l.Count : 0, Math.Max(1, (int)l.RowHeight));
        else List.SetRows(l.Count, Math.Max(1, l.Shown));
    }

    bool Asks(int tab) => Tabs[tab].Page == GuildPage.Accept && Asking > 0;

    void LayFrame()
    {
        const GuildArea f = GuildArea.Frame;
        Add(f, GuildSpot.DragBar, 0, 0, 0, Width, BarHeight);
        Add(f, GuildSpot.Close, 0, 740, 16, 26, 27, Exit);
        for (int i = 0; i < Tabs.Count; i++) Add(f, GuildSpot.Tab, i, TabX, TabY + i * TabStep, TabWidth, TabStep, TabFace, Asks(i) ? ClientFormat.Format(Translate(AskingTab), Asking) : Tabs[i].Label, selected: i == Category, plain: Asks(i));
        if (!InGuild) return;
        Add(f, GuildSpot.EnterHouse, 0, 19, 667, 140, 32, "GuildDialog_EnterHouseButton", "$s_guild_main_join_house", asks: true);
        Add(f, GuildSpot.Donate, 0, 171, 667, 140, 32, "GuildDialog_DonateButton", "$s_guild_main_donate", asks: true);
        Add(f, GuildSpot.Invite, 0, 322, 667, 140, 32, "GuildDialog_InviteButton", "$s_guild_main_invite", CanInvite, asks: true);
        Add(f, GuildSpot.Mail, 0, 473, 667, 140, 32, "GuildDialog_MailButton", "$s_guild_main_guild_mail", CanMail);
        Add(f, GuildSpot.Attend, 0, 624, 667, 140, 32, "GuildDialog_AttendButton", "$s_guild_main_attend", asks: true);
    }

    /// <summary>Where the page's own tabs begin and how far apart they are.</summary>
    static (double X, double Y, double Step) InnerBar(GuildPage page) => page switch
    {
        GuildPage.Join => (10, 5, 110), GuildPage.House => (12, 5, 130), GuildPage.Storage => (9, 7, 130), GuildPage.Raid => (0, 0, 130), _ => (9, 7, 110),
    };

    void LayPage()
    {
        var inner = InnerTabs(Page);
        var (tabX, tabY, step) = InnerBar(Page);
        for (int i = 0; i < inner.Count; i++) Put(GuildSpot.InnerTab, tabX + i * step, tabY, step, 37, InnerFace, inner[i], selected: i == Inner, index: i);
        switch (Page)
        {
            case GuildPage.Join: LayJoin(); break;
            case GuildPage.Create: Put(GuildSpot.Create, 188, 462, 229, 60, CreateFace, "$s_guild_join_button_create_nrew_guild", asks: true); break;
            case GuildPage.Info: LayInfo(); break;
            case GuildPage.Member: LayMembers(); break;
            case GuildPage.Manage: LayManage(); break;
            case GuildPage.Accept: LayAccept(); break;
            case GuildPage.Skill or GuildPage.MemberSkill: LaySkills(); break;
            case GuildPage.Event: LayEvents(); break;
            case GuildPage.House: LayHouse(); break;
            case GuildPage.Storage when Inner == 0: LayStorage(); break;
            case GuildPage.Raid when Inner == 0: Put(GuildSpot.Dungeon, 197, 483, 189, 60, RaidFace, "$s_guild_raid_info_open_dungeon_dialog_button"); break;
            case GuildPage.Championship: LayChampionship(); break;
            case GuildPage.History: LayHistory(); break;
        }
        if (ListBar) Bar(List, GuildArea.Page, GuildSpot.ScrollUp);
    }

    /// <summary>The four parts of a scroll bar.</summary>
    void Bar(ListScroll s, GuildArea area, GuildSpot up)
    {
        Add(area, up + 3, 0, s.X, s.Y + s.Arrow, s.Width, s.Track, enabled: s.Last > 0);
        Add(area, up, 0, s.X, s.Y, s.Width, s.Arrow, enabled: s.First > 0);
        Add(area, up + 1, 0, s.X, s.Y + s.Arrow + s.Track, s.Width, s.Arrow, enabled: s.First < s.Last);
        if (s.Last > 0) Add(area, up + 2, 0, s.X, s.ThumbY, s.Width, s.ThumbHeight);
    }

    /// <summary>The rows the list shows now.</summary>
    public (int First, int End) ShownRows { get { var l = ListNow; return l.Text ? (0, 0) : (List.First, Math.Min(l.Count, List.First + l.Shown)); } }

    void EachRow(Action<int> lay)
    {
        var (first, end) = ShownRows;
        for (int i = first; i < end; i++) lay(i);
    }

    void Turn()
    {
        Put(GuildSpot.TurnBack, 239, 511, 36, 36, Back, enabled: CanTurn(false));
        Put(GuildSpot.TurnOn, 307, 511, 36, 36, On, enabled: CanTurn(true));
    }

    void LayJoin()
    {
        if (Inner == 0)
        {
            Put(GuildSpot.Search, 241, 62, 160, 31, SmallButton, "$s_guild_search_search");
            Put(GuildSpot.SearchByName, 403, 62, 160, 31, SmallButton, "$s_guild_search_serach_by_name");
            Turn();
        }
        EachRow(i =>
        {
            InRow(GuildSpot.Row, i, 0, 0, 560, 42);
            bool asked = JoinRows[i].Asked;
            InRow(GuildSpot.Join, i, 492, 6, 60, 31, asked ? CancelJoin : Button, asked ? "$s_guild_search_request_cancel_join" : "$s_guild_search_request_join_guild", asks: true);
        });
    }

    void LayAccept()
    {
        Put(GuildSpot.Listed, 450, 8, 150 - 18, 31, BlackBox, "$s_guild_search_register_search_check", selected: Listed, asks: true);
        Turn();
        EachRow(i =>
        {
            InRow(GuildSpot.Row, i, 0, 0, 560, 61);
            InRow(GuildSpot.Accept, i, 389, 16, 80, 31, Button, "$s_guild_search_accept_request_join", asks: true);
            InRow(GuildSpot.Reject, i, 471, 16, 80, 31, Button, "$s_guild_search_reject_request_join", asks: true);
        });
    }

    void LayInfo()
    {
        Put(GuildSpot.Gauge, 230, 90, 302, 26);
        Put(GuildSpot.ExpInfo, 536, 92, 22, 22, InfoSign);
        Put(GuildSpot.GoldInfo, 536, 127, 22, 22, InfoSign);
        Put(GuildSpot.Rank, 459, 306, 100, 32, RankButton, "$s_guild_info_button_guild_rank");
        Put(GuildSpot.ChangeMark, 20, 513, 100, 31, Button, "$s_guild_info_button_change_mark", CanChangeMark);
        Put(GuildSpot.ChangeNotice, 123, 513, 100, 31, Button, "$s_guild_info_button_change_master", CanChangeNotice, asks: true);
        Put(GuildSpot.Propensity, 226, 513, 110, 31, Button, "$s_guild_info_button_change_propensity");
        if (SellsRoom) Put(GuildSpot.Capacity, 339, 513, 110, 31, Button, "$s_guild_info_button_extend_capacity", IsMaster, asks: true);
        Put(GuildSpot.Leave, 462, 513, 100, 31, Button, IsMaster ? "$s_guild_info_button_break_guild" : "$s_guild_info_button_leave_guild", asks: true);
    }

    void LayMembers()
    {
        Put(GuildSpot.Sort, 419, 5, 154, 30, Drop, SortLabels[Sort], selected: Menu == GuildMenu.Sort);
        EachRow(i =>
        {
            InRow(GuildSpot.Row, i, 0, 0, 536, 61);
            var m = Members[i];
            if (m.Memo.Length == 0 && !m.Me) return;
            double x = Math.Min((m.Master ? 98 : 62) + NameWidth(Page, m.Name) + 4, MemoEnd);
            InRow(GuildSpot.Memo, i, x, 7, 24, 25, MemoSign, selected: m.Memo.Length > 0, asks: true);
        });
    }
    /// <summary>The memo's sign stands before the place of the member's map.</summary>
    const double MemoEnd = 300;

    void LayManage()
    {
        EachRow(i => InRow(GuildSpot.Row, i, 0, 0, 536, 61, selected: Managed[i] == Chosen));
        Put(GuildSpot.EditGrades, 20, 513, 120, 31, GradeButton, "$s_guild_manage_button_grade_auth");
        bool any = Chosen != null;
        Put(GuildSpot.ChangeMaster, 256, 513, 100, 31, Button, "$s_guild_manage_button", any, asks: true);
        Put(GuildSpot.MemberGrade, 359, 513, 100, 31, Button, "$s_guild_manage_change_grade", any, asks: true);
        Put(GuildSpot.Expel, 462, 513, 100, 31, Button, "$s_guild_manage_expel_member", any, asks: true);
    }

    void LaySkills()
    {
        var rows = Skills(Page).Rows;
        EachRow(i =>
        {
            InRow(GuildSpot.Row, i, 0, 0, 538, 97);
            if (rows[i].State == 0) InRow(GuildSpot.UseSkill, i, 423, 10, 106, 42, TypeB, "$s_guild_skill_use_button", asks: true);
            if (rows[i].CanUpgrade) InRow(GuildSpot.UpgradeSkill, i, 59, 16, 22, 23, UpgradeSign, asks: true);
        });
    }

    void LayEvents()
    {
        Put(GuildSpot.VsInfo, 5 + 12 + NameWidth(Page, TextOf("m_eventName")) + 9, 48 + 136, 22, 22, InfoSign);
        if (VsGameOn)
            Put(GuildSpot.VsGame, 380, 185, 156, 42, VsGameRegistered ? "export_btn_type_bb_156" : "export_btn_type_b_156",
                VsGameRegistered ? "$s_guild_event_vsGame_unregister" : "$s_guild_event_vsGame_register", asks: true);
        EachRow(i =>
        {
            var e = Events[i];
            InRow(GuildSpot.Row, i, 0, 0, 542, 122);
            if (e.State is 0 or 1) InRow(GuildSpot.Event, i, 375, 8, 156, 42, e.State == 0 ? "export_btn_type_b_156" : "export_btn_type_bb_156", e.State == 0 ? "$s_guild_event_start" : "$s_guild_event_join", asks: true);
        });
    }

    void LayHouse()
    {
        if (Inner == 0)
        {
            Add(GuildArea.Page, GuildSpot.HousePicture, 0, House.X, House.Y, House.Width, House.Height);
            Put(GuildSpot.UpgradeHouse, 197, 253, 189, 60, HouseFace, "$s_guild_house_upgrade_view");
            return;
        }
        EachRow(i => InRow(GuildSpot.Npc, i, 365, 6, 148, 38, "export_btn_type_b_148", Npcs[i].Cost, Npcs[i].CanUpgrade, asks: true));
    }

    /// <summary>The place of a shown slot in the window.</summary>
    public (double X, double Y) SlotPlace(int slot) =>
        (PageX + 56 + slot % SlotColumns * SlotStep, PageY + 152 + (slot / SlotColumns - List.First) * SlotStep);
    /// <summary>The slots on show: the first one and the one after the last.</summary>
    public (int First, int End) ShownSlots => (List.First * SlotColumns, Math.Min(StorageSlots().Count, (List.First + SlotRows) * SlotColumns));

    void LayStorage()
    {
        var (first, end) = ShownSlots;
        for (int i = first; i < end; i++)
        {
            var (x, y) = SlotPlace(i);
            Add(GuildArea.List, GuildSpot.Slot, i, x, y, SlotSize, SlotSize, selected: StorageSlots()[i] == Slot);
        }
        Put(GuildSpot.Gift, 242, 516, 101, 31, SmallButton, "$s_guild_stroage_gift", asks: true);
    }

    void LayChampionship()
    {
        Put(GuildSpot.Counts, 52, 425, 478, 30);
        Put(GuildSpot.Inform, 10, 476, 180, 31, BlackBox, "$s_guild_championship_notify_matching", selected: InformArena);
        if (PvpState is >= 0 and <= 2)
            Put(GuildSpot.Pvp, 196, 473, 189, 60, PvpState switch { 0 => "guild_button_a", 1 => "guild_button_b", _ => "guild_button_c" },
                PvpState switch { 0 => "$s_guild_championship_regist_pvp_button", 1 => "$s_guild_championship_unregist_pvp_button", _ => "$s_guild_championship_join_pvp_button" }, asks: true);
        Put(GuildSpot.PvpRank, 452, 395, 80, 31, ShowRank, "$s_guild_championship_view_rank");
        Put(GuildSpot.GradeHelp, 400, 319, 146, 55, GradeSign, "$s_guild_championship_grade_tooltip");
    }

    void LayHistory()
    {
        Put(GuildSpot.PvpRank, 466, 64, 80, 31, ShowRank, "$s_guild_championship_view_rank");
        if (Inner != 0) return;
        var l = ListNow;
        for (int i = 0; i < Matches.Count; i++)
        {
            double top = l.Y + MatchFirst + MatchTop(i) - List.First;
            if (Matches[i].NoFight || top + MatchRow <= l.Y || top >= l.Y + l.RowHeight) continue;
            Add(GuildArea.List, GuildSpot.Unfold, i, l.X + 502, top + 24, 22, 22, UnfoldSign, selected: i == Unfolded);
        }
    }

    // ---- the small windows

    /// <summary>How far the small window was dragged from where it opens.</summary>
    public double PopupShiftX { get; private set; }
    public double PopupShiftY { get; private set; }

    /// <summary>The size of the small window on show and where it opens.</summary>
    static (double X, double Y, double Width, double Height) PopupPlace(GuildPopup popup) => popup switch
    {
        GuildPopup.Grades => (155, 130, 470, 473),
        GuildPopup.MemberGrade => (211, 272, 358, 189),
        GuildPopup.Donate => (211, 261, 358, 210),
        GuildPopup.Propensity => (161, 119, 458, 496),
        GuildPopup.Mail => (155, 146, 470, 442),
        GuildPopup.Gift => (211, 206, 358, 318),
        _ => default,
    };
    public (double X, double Y, double Width, double Height) PopupBox => PopupPlace(Popup) is var (x, y, w, h) ? (x + PopupShiftX, y + PopupShiftY, w, h) : default;

    public const double RightsX = 155.5, RightsY = 161.5, RightsStep = 31, SliderX = 39, SliderY = 134, SliderWidth = 285;
    /// <summary>A press on the bar counts from a little left of its start, measured on the original window.</summary>
    const double SliderPress = SliderX - 3;
    public const double LetterX = 119, LetterY = 105, LetterWidth = 292, LetterHeight = 246;

    /// <summary>A typed field's box in the window, empty while its small window is closed. The host takes a field away that <see cref="Covered"/> says a list lies over.</summary>
    public (double X, double Y, double Width, double Height) FieldBox(GuildField field)
    {
        var (x, y, _, _) = PopupBox;
        return (Popup, field) switch
        {
            (GuildPopup.Grades, GuildField.GradeName) => (x + 157, y + 88, 204, 30),
            (GuildPopup.Mail, GuildField.MailTitle) => (x + LetterX, y + 62, 324, 30),
            (GuildPopup.Mail, GuildField.MailBody) => (x + LetterX, y + LetterY, LetterWidth, LetterHeight),
            (GuildPopup.Gift, GuildField.Count) => (x + 80, y + 212, 200, 30),
            _ => default,
        };
    }

    /// <summary>Where the letters of a typed field stand: inside its box.</summary>
    public (double X, double Y, double Width, double Height) TypedBox(GuildField field)
    {
        var (x, y, w, h) = FieldBox(field);
        const double rim = 6;
        return h == 0 ? default : field == GuildField.MailBody ? (x + rim, y + rim, w - 2 * rim, h - 2 * rim) : (x + rim, y, w - 2 * rim, h);
    }

    GuildField focus;
    /// <summary>The field the caret is in.</summary>
    public GuildField Focus { get => focus; set { if (focus != value) { focus = value; Mark(GuildDirty.Look); } } }

    /// <summary>An open list lies over the field.</summary>
    public bool Covered(GuildField field)
    {
        var (f, m) = (FieldBox(field), MenuBox);
        return m.Height > 0 && f.Height > 0 && f.X < m.X + m.Width && m.X < f.X + f.Width && f.Y < m.Y + m.Height && m.Y < f.Y + f.Height;
    }

    void InPopup(GuildSpot spot, int index, double x, double y, double w, double h, string symbol = null, string label = null, bool enabled = true, bool selected = false, bool asks = false, bool plain = false)
    {
        var box = PopupBox;
        Add(GuildArea.Popup, spot, index, box.X + x, box.Y + y, w, h, symbol, label, enabled, selected, asks, plain);
    }

    void Answers(double x, double y, bool enabled = true, bool asks = true)
    {
        InPopup(GuildSpot.PopupOk, 0, x, y, 106, 42, TypeA, "$s_common_confirm", enabled, asks: asks);
        InPopup(GuildSpot.PopupCancel, 0, x + 106, y, 106, 42, TypeA, "$s_common_cancel");
    }

    void LayPopup()
    {
        var (_, _, w, h) = PopupBox;
        InPopup(GuildSpot.Popup, 0, 0, 0, w, h);
        InPopup(GuildSpot.PopupBar, 0, 0, 0, w, Popup is GuildPopup.Grades or GuildPopup.Mail ? 50 : 24);
        switch (Popup)
        {
            case GuildPopup.Grades:
                InPopup(GuildSpot.PopupClose, 0, 433, 11, 26, 27, Exit);
                for (int i = 0; i < Edited.Count; i++) InPopup(GuildSpot.GradeTab, i, 11, 58 + i * TabStep, 137, TabStep, TabFace, Edited[i].Name, selected: i == EditGrade, plain: true);
                InPopup(GuildSpot.Field, (int)GuildField.GradeName, 157, 88, 204, 30, InputFace);
                for (int i = 0, line = 0; i < GradeRights.Length; i++)
                    if (RightShown(i)) InPopup(GuildSpot.Right, i, RightsX, RightsY + line++ * RightsStep, 300, RightsStep, WhiteBox, "$s_guild_grade_popup_auth_0" + (char)('1' + i), RightEditable, RightOn(i));
                Answers(129, 423);
                break;
            case GuildPopup.MemberGrade:
                InPopup(GuildSpot.NewGrade, 0, 77, 79, 204, 30, Drop, GradeOf(NewGrade)?.Name ?? "", selected: Menu == GuildMenu.Grade, plain: true);
                Answers(73, 139);
                break;
            case GuildPopup.Donate:
                InPopup(GuildSpot.Slider, 0, SliderX - 14, SliderY - 10, SliderWidth + 28, 32);
                Answers(73, 159);
                break;
            case GuildPopup.Propensity:
                for (int i = 0; i < PropensityTypes; i++)
                {
                    int group = PropensityGroup(i), first = group switch { 0 => 0, 1 => 8, _ => 12 };
                    double top = group switch { 0 => 61, 1 => 246, _ => 371 };
                    InPopup(GuildSpot.Type, i, 21 + i % 2 * 210, top + (i - first) / 2 * 30, 208, 30, WhiteBox, TypeLabels[i], PropensityEditable, PropensityOn(i));
                }
                Answers(123, 445, PropensityEditable, asks: PropensityKind == GuildKind);
                break;
            case GuildPopup.Mail:
                InPopup(GuildSpot.PopupClose, 0, 433, 11, 26, 27, Exit);
                InPopup(GuildSpot.Field, (int)GuildField.MailTitle, LetterX, 62, 324, 30, InputFace);
                InPopup(GuildSpot.Field, (int)GuildField.MailBody, LetterX, LetterY, LetterWidth, LetterHeight);
                InPopup(GuildSpot.PopupOk, 0, 138, 392, 186, 42, SendFace, "$s_guild_mail_send", asks: true);
                var box = PopupBox;
                Letter.Place(box.X + 416, box.Y + 108, 24, 25, 240 - 50);
                Bar(Letter, GuildArea.Popup, GuildSpot.PopupUp);
                break;
            case GuildPopup.Gift:
                InPopup(GuildSpot.Receiver, 0, 80, 167, 200, 30, Drop, GiftTo?.Name ?? PickReceiverText, selected: Menu == GuildMenu.Receiver, plain: GiftTo != null);
                InPopup(GuildSpot.Field, (int)GuildField.Count, 80, 212, 200, 30, CountFace);
                Answers(73, 267, GiftTo != null);
                break;
        }
    }

    const string PickReceiverText = "$s_guild_stroage_gift_popup_select_member";
    static readonly string[] TypeLabels = Enumerable.Range(1, PropensityTypes).Select(i => "$s_guild_search_propensity_type" + i).ToArray();

    /// <summary>How many lines the letter has, how many of them show, and the first shown.</summary>
    public void TextLines(int lines, int shown, int first)
    {
        var moved = Letter.Moved;
        Letter.Moved = null;
        Letter.SetRows(lines, shown);
        Letter.MoveTo(first);
        Letter.Moved = moved;
        Mark(GuildDirty.Popup);
    }

    // ---- the lists that drop down

    public GuildMenu Menu { get; private set; }

    /// <summary>The orders are shown all at once.</summary>
    int MenuShown => Math.Min(Menu == GuildMenu.Sort ? SortLabels.Length : MenuRows, MenuCount);
    int MenuCount => Menu switch { GuildMenu.Sort => SortCount, GuildMenu.Grade => Math.Max(0, GradeRows.Count - 1), GuildMenu.Receiver => Receivers.Count, _ => 0 };
    string MenuLabel(int row) => Menu switch { GuildMenu.Sort => SortLabels[row], GuildMenu.Grade => GradeOf(row + 1)?.Name ?? "", GuildMenu.Receiver => Receivers[row].Name, _ => "" };
    int MenuChosen => Menu switch { GuildMenu.Sort => Sort, GuildMenu.Grade => NewGrade - 1, _ => -1 };
    bool MenuPick(int row) => Menu == GuildMenu.Receiver ? Receivers[row] == GiftTo : row == MenuChosen;

    /// <summary>The open list, below its box, or above it where the window ends; its bar takes the right end.</summary>
    public (double X, double Y, double Width, double Height) MenuBox
    {
        get
        {
            if (Menu == GuildMenu.None) return default;
            var p = PopupBox;
            var (x, y, w) = Menu switch { GuildMenu.Sort => (PageX + 419, PageY + 5, 154.0), GuildMenu.Grade => (p.X + 77, p.Y + 79, 204.0), _ => (p.X + 80, p.Y + 167, 200.0) };
            double h = MenuShown * MenuRowHeight + 2;
            return (x, y + 30 + h > Height ? y - h : y + 30, w, h);
        }
    }

    void OpenMenu(GuildMenu menu)
    {
        if (Menu == menu) { CloseMenu(); return; }
        Menu = menu;
        if (MenuCount == 0) { Menu = GuildMenu.None; return; }
        MenuBar.SetRows(MenuCount, MenuShown);
        MenuBar.MoveTo(0);
        Mark(GuildDirty.Page | GuildDirty.Popup);
        FieldsDue();
    }

    public void CloseMenu()
    {
        if (Menu == GuildMenu.None) return;
        Menu = GuildMenu.None;
        MenuBar.Release();
        Mark(GuildDirty.Page | GuildDirty.Popup);
        FieldsDue();
    }

    void LayMenu()
    {
        var (x, y, w, h) = MenuBox;
        MenuBar.SetRows(MenuCount, MenuShown);
        bool bar = MenuBar.Last > 0;
        for (int i = 0; i < MenuShown; i++)
        {
            int row = i + MenuBar.First;
            Add(GuildArea.Menu, GuildSpot.MenuRow, row, x + 1, y + 1 + i * MenuRowHeight, bar ? w - 26 : w - 2, MenuRowHeight, MenuFace, MenuLabel(row), selected: MenuPick(row), plain: Menu != GuildMenu.Sort);
        }
        if (!bar) return;
        MenuBar.Place(x + w - 25, y + 1, 24, 25, h - 52);
        Bar(MenuBar, GuildArea.Menu, GuildSpot.MenuUp);
    }

    void PickMenu(int row)
    {
        switch (Menu)
        {
            case GuildMenu.Sort: SetSort(row); break;
            case GuildMenu.Grade: PickNewGrade(row + 1); break;
            case GuildMenu.Receiver when (uint)row < (uint)Receivers.Count: PickReceiver(Receivers[row].Name); break;
        }
        CloseMenu();
    }

    public override bool StepBack()
    {
        if (Menu == GuildMenu.None) return base.StepBack();
        CloseMenu();
        return true;
    }

    // ---- places

    /// <summary>The part at a place of the window. While a small window is open nothing behind it can be reached, the tabs, the buttons
    /// at the bottom, the title bar and the window's own close button included.</summary>
    public GuildHit HitTest(double x, double y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return GuildHit.None;
        Lay();
        var list = ListNow;
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            if (!p.Has(x, y) || Popup != GuildPopup.None && p.Area is (GuildArea.Frame or GuildArea.Page or GuildArea.List)) continue;
            if (p.Area == GuildArea.List && (y < list.Y || y >= list.Y + list.ViewHeight)) continue;
            return p.Hit;
        }
        return new(GuildSpot.Body);
    }

    /// <summary>The part of a hit, null when it is no longer there.</summary>
    public GuildPart? PartOf(GuildHit hit)
    {
        Lay();
        for (int i = parts.Count - 1; i >= 0; i--) if (parts[i].Hit == hit) return parts[i];
        return null;
    }

    /// <summary>The part takes a press.</summary>
    public bool Takes(GuildHit hit) => PartOf(hit) is not { } p || p.Enabled && !(p.Asks && Waiting);

    // ---- the mouse

    GuildHit hover = GuildHit.None, pressed = GuildHit.None;
    double mouseX, mouseY, grabX, grabY;
    bool barTaken;
    public GuildHit Hover => hover;
    public GuildHit Pressed => pressed;
    public bool Pressing => pressed.Part != GuildSpot.None;

    void SetHover(GuildHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(GuildDirty.Look);
        Hovered?.Invoke(from, to);
    }

    void SetPressed(GuildHit to)
    {
        if (to == pressed) return;
        pressed = to;
        Mark(GuildDirty.Look);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (List.Dragging) { List.Drag(y); return; }
        if (Letter.Dragging) { Letter.Drag(y); return; }
        if (MenuBar.Dragging) { MenuBar.Drag(y); return; }
        switch (pressed.Part)
        {
            case GuildSpot.Slider: Slide(x); return;
            case GuildSpot.HousePicture: House.Drag(x, y); return;
            case GuildSpot.PopupBar: MovePopup(x - grabX, y - grabY); return;
        }
        SetHover(HitTest(x, y));
    }

    void Slide(double x)
    {
        if (DonateMax > 1) PickDonateCount(1 + (int)Math.Round((x - PopupBox.X - SliderPress) / SliderWidth * (DonateMax - 1)));
    }

    void MovePopup(double dx, double dy)
    {
        var (x, y, w, h) = PopupPlace(Popup);
        (dx, dy) = (Math.Clamp(dx, -x, Width - w - x), Math.Clamp(dy, -y, Height - h - y));
        if (dx == PopupShiftX && dy == PopupShiftY) return;
        (PopupShiftX, PopupShiftY) = (dx, dy);
        Mark(GuildDirty.Popup);
        FieldsDue();
    }

    // what the pressed part stood for when the button went down
    string pressedKey;

    string KeyOf(GuildHit h)
    {
        int i = h.Index;
        string own = h.Part switch
        {
            GuildSpot.Row => RowKey(i),
            GuildSpot.Join => (uint)i < (uint)JoinRows.Count ? JoinRows[i].GuildId + JoinRows[i].State : null,
            GuildSpot.Accept or GuildSpot.Reject => (uint)i < (uint)Requests.Count ? Requests[i].RequestId : null,
            GuildSpot.UseSkill or GuildSpot.UpgradeSkill => Skills(Page).Rows is var r && (uint)i < (uint)r.Count ? r[i].Id + "/" + r[i].State : null,
            GuildSpot.Event => (uint)i < (uint)Events.Count ? Events[i].Id + "/" + Events[i].State : null,
            GuildSpot.Npc => (uint)i < (uint)Npcs.Count ? Npcs[i].Type + Npcs[i].Cost : null,
            GuildSpot.Slot => (uint)i < (uint)StorageSlots().Count ? StorageItem(StorageSlots()[i])?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            GuildSpot.Tab => (uint)i < (uint)Tabs.Count ? Tabs[i].Name : null,
            GuildSpot.ChangeMaster or GuildSpot.MemberGrade or GuildSpot.Expel => Chosen?.Name,
            GuildSpot.Leave => IsMaster ? "break" : "leave",
            GuildSpot.Pvp => PvpState.ToString(System.Globalization.CultureInfo.InvariantCulture),
            GuildSpot.VsGame => VsGameRegistered ? "off" : "on",
            _ => "",
        };
        return own == null ? null : (int)Page + "/" + (int)Popup + "/" + own;
    }

    string RowKey(int i) => Page switch
    {
        GuildPage.Member => (uint)i < (uint)Members.Count ? Members[i].Name : null,
        GuildPage.Manage => (uint)i < (uint)Managed.Count ? Managed[i].Name : null,
        GuildPage.Accept => (uint)i < (uint)Requests.Count ? Requests[i].CharId : null,
        GuildPage.Join => (uint)i < (uint)JoinRows.Count ? JoinRows[i].GuildId : null,
        _ => "",
    };

    /// <summary>A press is for what it began on: when the server's answer puts something else in its place, it ends.</summary>
    void KeepPress() { if (Pressing && KeyOf(pressed) != pressedKey) LetGo(); }

    void LetGo()
    {
        SetPressed(GuildHit.None);
        List.Release(); Letter.Release(); MenuBar.Release(); House.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone() { SetHover(GuildHit.None); LetGo(); }
    public void PressedOutside() => CloseMenu();

    static readonly PressSounds PartSounds = PressSounds.Of(
        (GuildSpot.None, "no part"), (GuildSpot.Body, "the window's picture"), (GuildSpot.DragBar, "the title bar"), (GuildSpot.Gauge, "a gauge"), (GuildSpot.Counts, "a text"),
        (GuildSpot.HousePicture, "a picture that is dragged"), (GuildSpot.Slot, "an item's slot"), (GuildSpot.ScrollTrack, "a scroll bar's track"), (GuildSpot.Popup, "a small window's ground"),
        (GuildSpot.PopupBar, "a small window's ground"), (GuildSpot.Field, "a typed text"), (GuildSpot.PopupTrack, "a scroll bar's track"), (GuildSpot.MenuTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y)
    {
        var h = HitTest(x, y);
        // only the master's page has rows to choose
        return h.Part == GuildSpot.Row && Page != GuildPage.Manage || !Takes(h) ? null : PartSounds[(int)h.Part];
    }

    ScrollPart PartOfBar(GuildSpot spot, out ListScroll of)
    {
        of = spot switch { >= GuildSpot.ScrollUp and <= GuildSpot.ScrollTrack => List, >= GuildSpot.PopupUp and <= GuildSpot.PopupTrack => Letter, >= GuildSpot.MenuUp and <= GuildSpot.MenuTrack => MenuBar, _ => null };
        if (of == null) return ScrollPart.None;
        var first = of == List ? GuildSpot.ScrollUp : of == Letter ? GuildSpot.PopupUp : GuildSpot.MenuUp;
        return (int)(spot - first) switch { 0 => ScrollPart.Up, 1 => ScrollPart.Down, 2 => ScrollPart.Thumb, _ => ScrollPart.Track };
    }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        // a press beside an open list closes it, and is not one on what lies there; its own box closes it by itself
        if (Menu != GuildMenu.None && PartOf(hover)?.Area != GuildArea.Menu && hover.Part is not (GuildSpot.Sort or GuildSpot.NewGrade or GuildSpot.Receiver)) { CloseMenu(); return; }
        SetPressed(hover);
        pressedKey = KeyOf(pressed);
        FieldPicked(hover.Part == GuildSpot.Field ? (GuildField)hover.Index : GuildField.None);
        if (PartOfBar(hover.Part, out var bar) is not ScrollPart.None and var part) { if (Takes(hover)) bar.Press(part, y); return; }
        switch (hover.Part)
        {
            case GuildSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case GuildSpot.PopupBar: (grabX, grabY) = (x - PopupShiftX, y - PopupShiftY); break;
            case GuildSpot.Slider: Slide(x); break;
            case GuildSpot.HousePicture: House.Take(x, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == GuildSpot.None || hover != from || !Takes(from)) return;
        Click(from);
    }

    /// <summary>Whether a button's words, <paramref name="width"/> wide in one line, stay clearly larger in two: a long label of another
    /// language would shrink until nobody can read it. <paramref name="line"/>: how high a line is.</summary>
    public static bool InTwoLines(string label, double width, double line, double room, double height)
    {
        if (width <= room || !label.Contains(' ')) return false;
        // words do not part evenly
        double two = Math.Min(1, Math.Min(room / (width * .6), height / (2 * line)));
        return two > room / width * 1.2;
    }

    /// <summary>A click this soon after the last one at its place, in milliseconds, is the second of a double click.</summary>
    public const int DoubleClickMs = 500;
    public Func<long> ClockMs = static () => Environment.TickCount64;
    long? clickedAt;
    double clickedX, clickedY;

    /// <summary>These send at once and change what lies under the mouse: the answer to the first click of a double click can be here
    /// before the second one, which would then answer the next who asks, take a request back that was just made, or enter an event.</summary>
    bool SecondClick(GuildSpot part)
    {
        if (part is not (GuildSpot.Join or GuildSpot.Accept or GuildSpot.Reject or GuildSpot.Listed or GuildSpot.VsGame or GuildSpot.Event)) return false;
        long now = ClockMs();
        if (now - clickedAt < DoubleClickMs && Math.Abs(mouseX - clickedX) < 8 && Math.Abs(mouseY - clickedY) < 8) return true;
        (clickedAt, clickedX, clickedY) = (now, mouseX, mouseY);
        return false;
    }

    void Click(GuildHit h)
    {
        if (SecondClick(h.Part)) return;
        int i = h.Index;
        switch (h.Part)
        {
            case GuildSpot.Close: CloseAsked?.Invoke(); break;
            case GuildSpot.Tab: PickTab(i); break;
            case GuildSpot.EnterHouse: PickHouse(); break;
            case GuildSpot.Donate: PickDonate(); break;
            case GuildSpot.Invite: PickInvite(); break;
            case GuildSpot.Mail: PickMail(); break;
            case GuildSpot.Attend: PickAttend(); break;
            case GuildSpot.InnerTab: CloseMenu(); PickInner(i); List.MoveTo(0); break;
            case GuildSpot.Row when Page == GuildPage.Manage: PickMember(Managed[i].Name); break;
            case GuildSpot.Search: PickSearch(); break;
            case GuildSpot.SearchByName: PickSearchByName(); break;
            case GuildSpot.TurnBack: PickTurn(false); break;
            case GuildSpot.TurnOn: PickTurn(true); break;
            case GuildSpot.Join: PickJoin(i); break;
            case GuildSpot.Create: PickCreate(); break;
            case GuildSpot.Accept: PickAnswer(i, true); break;
            case GuildSpot.Reject: PickAnswer(i, false); break;
            case GuildSpot.Listed: PickListed(); break;
            case GuildSpot.ChangeMark: PickMark(); break;
            case GuildSpot.ChangeNotice: PickNotice(); break;
            case GuildSpot.Propensity: PickPropensity(); break;
            case GuildSpot.Capacity: PickCapacity(); break;
            case GuildSpot.Leave: PickLeave(); break;
            case GuildSpot.Rank: PickRank(); break;
            case GuildSpot.Sort: OpenMenu(GuildMenu.Sort); break;
            case GuildSpot.Memo: PickMemo(); break;
            case GuildSpot.EditGrades: PickGrades(); break;
            case GuildSpot.ChangeMaster: PickChangeMaster(); break;
            case GuildSpot.MemberGrade: PickMemberGrade(); break;
            case GuildSpot.Expel: PickExpel(); break;
            case GuildSpot.UseSkill: PickSkill(Skills(Page).Rows[i].Id, false); break;
            case GuildSpot.UpgradeSkill: PickSkill(Skills(Page).Rows[i].Id, true); break;
            case GuildSpot.VsGame: PickVsGame(); break;
            case GuildSpot.Event: PickEvent(Events[i].Id); break;
            case GuildSpot.UpgradeHouse: PickUpgradeHouse(); break;
            case GuildSpot.Npc: PickNpc(Npcs[i].Type); break;
            case GuildSpot.Slot: PickSlot(StorageSlots()[i]); break;
            case GuildSpot.Gift: PickGift(); break;
            case GuildSpot.Dungeon: PickDungeon(); break;
            case GuildSpot.Inform: PickInform(); break;
            case GuildSpot.Pvp: PickPvp(); break;
            case GuildSpot.PvpRank: PickPvpRank(); break;
            case GuildSpot.Unfold: PickUnfold(i); break;
            case GuildSpot.PopupClose or GuildSpot.PopupCancel: ClosePopup(); break;
            case GuildSpot.PopupOk: PickOk(); break;
            case GuildSpot.GradeTab: PickEditGrade(i); break;
            case GuildSpot.Right: PickRight(i); break;
            case GuildSpot.NewGrade: OpenMenu(GuildMenu.Grade); break;
            case GuildSpot.Type: PickType(i); break;
            case GuildSpot.Receiver: OpenMenu(GuildMenu.Receiver); break;
            case GuildSpot.MenuRow: PickMenu(i); break;
        }
    }

    /// <summary>The first button of the small window on show.</summary>
    public void PickOk()
    {
        switch (Popup)
        {
            case GuildPopup.Grades: PickGradesOk(); break;
            case GuildPopup.MemberGrade: PickMemberGradeOk(); break;
            case GuildPopup.Donate: PickDonateOk(); break;
            case GuildPopup.Propensity: PickPropensityOk(); break;
            case GuildPopup.Mail: PickSend(); break;
            case GuildPopup.Gift: PickGiftOk(); break;
        }
    }

    string rightKey;
    /// <summary>The rows of the open page have a menu.</summary>
    public bool HasMenu => Page is GuildPage.Member or GuildPage.Accept or GuildPage.Join;
    public void RightDown(double x, double y)
    {
        MouseMove(x, y);
        rightKey = hover.Part == GuildSpot.Row && HasMenu ? KeyOf(hover) : null;
    }
    /// <summary>The menu of a member, of one who asks, or of a found guild's master.</summary>
    public void RightUp(double x, double y)
    {
        string key = rightKey;
        rightKey = null;
        if (key == null) return;
        MouseMove(x, y);
        if (hover.Part != GuildSpot.Row || KeyOf(hover) != key) return;
        var (sx, sy) = OnStage(x, y);
        switch (Page)
        {
            case GuildPage.Member: PickMemberMenu(Members[hover.Index].Name, sx, sy); break;
            case GuildPage.Accept: PickRequestMenu(hover.Index, sx, sy); break;
            case GuildPage.Join: PickMasterMenu(hover.Index, sx, sy); break;
        }
    }

    // ---- the wheel and time

    ListScroll Under(double x, double y)
    {
        if (Menu != GuildMenu.None) return MenuBar.Last > 0 && MenuBox is var (mx, my, mw, mh) && x >= mx && x < mx + mw && y >= my && y < my + mh ? MenuBar : null;
        if (Popup != GuildPopup.None)
            return Popup == GuildPopup.Mail && FieldBox(GuildField.MailBody) is var (fx, fy, fw, fh) && x >= fx && x < Letter.X + Letter.Width && y >= fy && y < fy + fh ? Letter : null;
        var l = ListNow;
        return l.BarHeight > 0 && x >= l.X && x < List.X + List.Width && y >= Math.Min(l.Y, List.Y) && y < Math.Max(l.Y + l.ViewHeight, List.Y + l.BarHeight) ? List : null;
    }

    bool OnHouse(double x, double y) => Popup == GuildPopup.None && Page == GuildPage.House && Inner == 0 && House.Has(x, y);

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y)
    {
        Lay();
        var s = Under(x, y);
        return s is not { Last: > 0 } ? 0 : s == MenuBar ? MenuRowHeight : s == Letter ? LetterLine : ListNow.Text ? TextStep : ListNow.RowHeight;
    }
    /// <summary>How high a line of the letter is; the host sets it.</summary>
    public double LetterLine = 24;

    public bool Wheel(double x, double y, int steps)
    {
        Lay();
        if (OnHouse(x, y)) { House.Zoom(steps); return true; }
        if (Under(x, y) is not { } s) return false;
        s.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    /// <summary>The last request is out for longer than a moment.</summary>
    public bool Slow { get; private set; }
    double waited;
    public bool Counting => List.Repeating || Letter.Repeating || MenuBar.Repeating || Waiting && !Slow || Slow && !Waiting;

    /// <summary>Lets <paramref name="dt"/> seconds pass for a held arrow and an open request.</summary>
    public void Advance(double dt)
    {
        bool over = hover == pressed;
        if (List.Repeating) List.Advance(dt, over);
        if (Letter.Repeating) Letter.Advance(dt, over);
        if (MenuBar.Repeating) MenuBar.Advance(dt, over);
        waited = Waiting ? waited + dt : 0;
        if (Slow == waited > SlowAfter) return;
        Slow = !Slow;
        Mark(GuildDirty.Frame | GuildDirty.Page | GuildDirty.List | GuildDirty.Popup);
    }

    // ---- tooltips

    /// <summary>The binding of a slot under the mouse, null for another part.</summary>
    public string Binding(GuildHit h) => h.Part == GuildSpot.Slot && (uint)h.Index < (uint)StorageSlots().Count ? StorageSlots()[h.Index] : null;

    /// <summary>What the controller knows a part's tooltip by, null for a part without one.</summary>
    public object[] TooltipName(GuildHit h) => h.Part switch
    {
        GuildSpot.Gauge => new object[] { "m_guildLevelGauge" },
        GuildSpot.ExpInfo => new object[] { "m_expInfo" },
        GuildSpot.GoldInfo => new object[] { "m_goldInfo" },
        GuildSpot.Counts => new object[] { "m_participate" },
        GuildSpot.GradeHelp => new object[] { "campionship_grade" },
        GuildSpot.Row or GuildSpot.Memo when Page == GuildPage.Member && (uint)h.Index < (uint)Members.Count => new object[] { "member_memo", Members[h.Index].Name },
        _ => null,
    };
    /// <summary>The part's place, which its tooltip stands at.</summary>
    public (double X, double Y, double Width, double Height) TooltipPlace(GuildHit h) => PartOf(h) is { } p ? (p.X, p.Y, p.Width, p.Height) : default;
}
