using System.Globalization;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The pages of the guild window and the rows of their lists.</summary>
public sealed partial class GuildCanvas
{
    const string JoinPage = "guild_join_page", SearchTab = "guild_join_page_search_guild_tab", MyTab = "guild_join_page_search_my_tab", CreatePage = "guild_create_page",
        InfoPage = "guild_info_page", MemberPage = "guild_member_page", ManagePage = "guild_manage_page", AcceptPage = "guild_accept_request_page", SkillPage = "guild_skill_page",
        EventPage = "UIGuildDialog_EventPage", Headline = EventPage + "/m_guildEventVsGame", HousePage = "guild_house_page", House = HousePage + "/m_house", HouseInfo = House + "/m_houseInfo",
        HouseNpcs = HousePage + "/m_npc", Viewer = "export_image_viewer", StoragePage = "guild_storage_page", Storage = StoragePage + "/m_storage", RaidPage = "guild_raid_page",
        RaidInfo = RaidPage + "/m_info", RaidHistory = RaidPage + "/m_history", CupPage = "guild_champion_ship_page", CupGauge = CupPage + "/m_ratingGague", CupMark = CupPage + "/m_championMark",
        HistoryPage = "guild_pvp_history_page", CurrentHead = HistoryPage + "/m_currentHeader", PastHistory = HistoryPage + "/m_prevHistory", Participate = "participate_label",
        LevelGauge = "UIGuildDialog_levelGauge";
    const string SearchRow = "guild_search_guild_renderer", AcceptRow = "guild_search_accept_request_renderer", MemberRow = "guild_member_renderer", ManageRow = "guild_manage_renderer",
        SkillRow = "guild_skill_renderer", EventRow = "UIGuildDialog_EventRenderer", NpcRow = "GuildDialog_house_npc_renderer", FacilityRow = "GuildDialog_house_facility_renderer",
        RaidRow = "guild_renderer_raid_history", MatchRow = "guild_list_match_renderer", MatchDetail = MatchRow + "/m_detail", MatchRound = MatchDetail + "/m_detailInfo1",
        SeasonRow = "guild_list_prev_match_renderer";
    const string Trophy = MemberRow + "/m_symbolIcon", Activity = "gulidactivityIcon", Money = SkillRow + "/m_moneyIcon", SkillState = SkillRow + "/m_state", SkillPicture = SkillRow + "/m_icon", SkillDisc = SkillPicture + "/m_duration",
        SaleTag = SkillRow + "/m_saleTag", SkillGlow = "export_effect_particle3", OpenMark = EventRow + "/m_openMark", RoundMark = MatchRound + "/m_result", SeasonGrade = SeasonRow + "/m_rankIcon",
        CupGround = CupGauge + "/m_gague_bg", CupFill = CupGauge + "/m_gague", ChosenSlot = Storage + "/m_slotSelectEffect";
    const float PhotoSize = 40;
    static readonly Vector2 PageAt = At(GuildWindow.PageX, GuildWindow.PageY);
    static readonly string[] Totals = { "m_totalTrophy", "m_totalItemLevel", "m_totalCharLevel" }, TotalFrames = { "trophy", "itemLevel", "charLevel" };
    static readonly (string Clip, string Text)[] CreateTexts =
    {
        ("m_createGuildText1", "$s_guild_join_create_detail_01"), ("m_createGuildText2", "$s_guild_join_create_detail_02"),
        ("m_createGuildText3", "$s_guild_join_create_detail_03"), ("m_createGuildText4", "$s_guild_join_create_detail_04"),
    };
    static readonly string[] CupGrades = { "_1", "_2", "_3", "_4", "_5", "_6", "_7" }, SeasonGrades = { "_rank1", "_rank2", "_rank3", "_rank4", "_rank5", "_rank6", "_rank7" };
    static readonly string[] SortFrames = { "contribution_", "accumContribution_", "trophy_", "itemLevel_", "raid_" };

    static string Text(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    // ---- what the window can show

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        foreach (var (clip, _) in CreateTexts) Own(p, CreatePage + "/" + clip);
        foreach (string s in new[] { SearchTab, MyTab, CreatePage, JoinPage, InfoPage, ManagePage, AcceptPage, SkillPage, EventPage, Headline, House, HouseInfo, HouseNpcs, StoragePage, Storage,
                     RaidInfo, RaidHistory, CupPage, CupGauge, HistoryPage, CurrentHead, PastHistory, LevelGauge, SearchRow, AcceptRow, MemberRow, SkillRow, EventRow, RaidRow, MatchDetail, MatchRound })
            Own(p, s);
        for (var w = GuildPopup.Grades; w <= GuildPopup.Gift; w++) Own(p, SymbolOf(w));
        AskTitleLight(p); GaugeFrame(p); GaugeMarks(p); MembersGround(p); MembersBand(p); Frame(p); Castle(p);
        Only(p, Dialog, "m_attendBG");
        Only(p, "export_slot", "m_defaultSlotBg");
        Only(p, SkillPage, "m_bgMovie");
        Only(p, HousePage, "m_bgMovie");
        Only(p, SkillRow, "m_disableBG");
        Only(p, MatchRow, "m_scoreText");
        foreach (string s in new[] { MemberRow, ManageRow }) Only(p, s, "m_masterIcon");
        ViewerFrame(p); ViewerHints(p);
        foreach (string s in new[] { Title, SaleTag, OpenMark, ChosenSlot, Participate, RaidRow + "/m_icon", TextBox, MenuGround }) p.Get(s);
        foreach (string s in new[] { Trophy, Activity, Money, SkillState, InfoPage + "/m_totalTrophy/m_totalIcon", CupMark, RoundMark, SeasonGrade }) foreach (int f in p.Timeline(s).Labels.Values) p.Get(s, f);
        foreach (string s in new[] { CupGround, CupFill }) foreach (int f in p.Timeline(s).Labels.Values) p.Get(s, f, CupWide);
        foreach (string s in new[] { ManageRow, MatchRow }) foreach (string state in new[] { "up", "selected_up" }) Own(p, s, p.State(s, state).End);
        Rests(p, ManageRow, f => Own(p, ManageRow, f));
        for (int f = p.Timeline(SkillGlow).Frames - 1; f >= 0; f--) p.Get(SkillGlow, f, GlowPlace);
        Own(p, SkillPicture);
        p.Get(SkillDisc, 1);
        Rests(p, SliderThumb);
        foreach (var bar in BarSets)
        {
            foreach (string s in new[] { bar.Up, bar.Down, bar.Thumb }) Rests(p, s);
            if (bar != SmallBar) p.Get(bar.Track);
        }
        foreach (var (symbol, width) in Buttons) Rests(p, symbol, f => { p.Get(symbol, f); if (width > 0) Face(p, symbol, f, width, 30); });
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        for (int f = p.Timeline(SlotOver).Frames - 1; f >= 0; f--) p.Get(SlotOver, f);
    }

    /// <summary>The buttons and the widths they are drawn at (0: as they are).</summary>
    static readonly (string Symbol, double Width)[] Buttons =
    {
        (GuildWindow.Exit, 0), (GuildWindow.TabFace, 0), ("GuildDialog_EnterHouseButton", 0), ("GuildDialog_DonateButton", 0), ("GuildDialog_InviteButton", 0), ("GuildDialog_MailButton", 0),
        ("GuildDialog_AttendButton", 0), (GuildWindow.InnerFace, 110), (GuildWindow.InnerFace, 130), (GuildWindow.Back, 0), (GuildWindow.On, 0), (GuildWindow.SmallButton, 160), (GuildWindow.SmallButton, 101),
        (GuildWindow.CancelJoin, 60), (GuildWindow.Button, 60), (GuildWindow.Button, 80), (GuildWindow.Button, 100), (GuildWindow.Button, 110), (GuildWindow.CreateFace, 0), (GuildWindow.BlackBox, 132),
        (GuildWindow.BlackBox, 180), (GuildWindow.InfoSign, 0), (GuildWindow.RankButton, 100), (GuildWindow.Drop, 154), (GuildWindow.Drop, 200), (GuildWindow.Drop, 204), (GuildWindow.MemoSign, 0),
        (GuildWindow.GradeButton, 120), (GuildWindow.TypeA, 0), (GuildWindow.TypeB, 0), (GuildWindow.UpgradeSign, 0), ("export_btn_type_b_156", 0), ("export_btn_type_bb_156", 0), ("export_btn_type_b_148", 0),
        (GuildWindow.HouseFace, 0), (GuildWindow.RaidFace, 0), ("guild_button_a", 0), ("guild_button_b", 0), ("guild_button_c", 0), (GuildWindow.ShowRank, 80), (GuildWindow.GradeSign, 0),
        (GuildWindow.UnfoldSign, 0), (GuildWindow.InputFace, 204), (GuildWindow.InputFace, 324), (GuildWindow.WhiteBox, 300), (GuildWindow.WhiteBox, 208), (GuildWindow.SendFace, 0), (GuildWindow.CountFace, 200),
        (GuildWindow.MenuFace, 152), (GuildWindow.MenuFace, 128), (GuildWindow.MenuFace, 202), (GuildWindow.MenuFace, 178), (GuildWindow.MenuFace, 198), (GuildWindow.MenuFace, 174),
    };

    /// <summary>The sign for dragging has no name of its own in the file.</summary>
    const string MouseDrag = "__id29_";
    static NativePicture ViewerFrame(NativePictures p) => p.Part(Viewer, "frame", static (n, c) => n == null && c == null, 0, Transform2D.Identity);
    static NativePicture ViewerHints(NativePictures p) => p.Part(Viewer, "hints", static (n, c) => n is "m_mouseBg" or "m_mouseWheel" or MouseDrag, 0, Transform2D.Identity);

    // ---- the page

    /// <summary>A symbol's own layers with its labels.</summary>
    void Ground(DrawLayer l, string symbol, Vector2 at)
    {
        var own = Own(pics, symbol);
        DrawPicture(l, own, at);
        foreach (var t in own.Texts) Label(l, t, at);
    }

    /// <summary>A label of the game's own text, which may be marked up: one line, or as many as its field is made for.</summary>
    void Label(DrawLayer l, PictureText t, Vector2 at, double room = 0)
    {
        string s = assets.Str(t.Initial);
        if (t.Style.Wrap && t.Rect.Size.Y > 2 * assets.LineRatios(t.Style.FontClass).Height * t.Style.Size && TextWidth(t, s) > t.Rect.Size.X - 4) Lines(l, t, s, at);
        else One(l, t, s, at, room);
    }

    void DrawPage()
    {
        band.Clear(); page.Clear(); photo.Clear(); over.Clear();
        drawnPage = (win.Page, win.Inner);
        switch (win.Page)
        {
            case GuildPage.Join: DrawJoin(); break;
            case GuildPage.Create:
                Ground(page, CreatePage, PageAt);
                foreach (var (clip, text) in CreateTexts) if (pics.PlaceOf(CreatePage, clip) is { } place) DrawPoint(CreatePage + "/" + clip, text, PageAt + place);
                break;
            case GuildPage.Info: DrawInfo(); break;
            case GuildPage.Member: DrawMembers(); break;
            case GuildPage.Manage:
                Ground(page, ManagePage, PageAt);
                One(page, ManagePage, "m_memberCount", Said("$s_guild_manage_guild_count", win.MemberTotal), PageAt);
                break;
            case GuildPage.Accept:
                Ground(page, AcceptPage, PageAt);
                PageNumber(AcceptPage, win.AcceptPageNumber, PageAt);
                One(page, AcceptPage, "m_memberCountText", win.TextOf("m_memberCountText"), PageAt);
                break;
            case GuildPage.Skill or GuildPage.MemberSkill: DrawSkills(); break;
            case GuildPage.Event:
                Ground(page, EventPage, PageAt);
                DrawHeadline(PageAt + (pics.PlaceOf(EventPage, "m_guildEventVsGame") ?? At(5, 48)));
                break;
            case GuildPage.House: DrawHouse(); break;
            case GuildPage.Storage:
                Ground(page, StoragePage, PageAt);
                if (win.Inner == 0) Ground(page, Storage, PageAt + (pics.PlaceOf(StoragePage, "m_storage") ?? At(56, 66)));
                else DrawPicture(page, pics.Stretch(TextBox, 545, 443), PageAt + At(6, 56));
                break;
            case GuildPage.Raid:
                Ground(page, win.Inner == 0 ? RaidInfo : RaidHistory, PageAt + At(0, 41));
                if (win.Inner == 0) One(page, RaidInfo, "m_scoreText", win.TextOf("m_scoreText"), PageAt + At(0, 41));
                break;
            case GuildPage.Championship: DrawCup(); break;
            case GuildPage.History:
                Ground(page, HistoryPage, PageAt);
                One(page, CurrentHead, "m_totalHistory", win.TextOf(win.Inner == 0 ? "m_totalHistory" : "m_prevTotal"), Ground2(CurrentHead, PageAt + (pics.PlaceOf(HistoryPage, "m_currentHeader") ?? At(7, 54))));
                // the columns' heads were never written: they say "text" in every version
                if (win.Inner == 1) DrawPicture(page, Own(pics, PastHistory), PageAt + (pics.PlaceOf(HistoryPage, "m_prevHistory") ?? default));
                break;
        }

        Vector2 Ground2(string symbol, Vector2 at) { Ground(page, symbol, at); return at; }
    }

    /// <summary>A line with its dot.</summary>
    void DrawPoint(string symbol, string text, Vector2 at)
    {
        DrawPicture(page, Own(pics, symbol), at);
        One(page, symbol, "m_text", assets.Str(text), at);
    }

    void PageNumber(string symbol, int number, Vector2 at) => One(page, symbol, "m_pageText", number.ToString(CultureInfo.InvariantCulture), at);

    void DrawJoin()
    {
        Ground(page, JoinPage, PageAt);
        var at = PageAt + At(8, 52);
        Ground(page, win.Inner == 0 ? SearchTab : MyTab, at);
        if (win.Inner == 0) PageNumber(SearchTab, win.SearchPageNumber, at);
        else One(page, MyTab, "m_text", assets.Str(Field(MyTab, "m_text").Initial), at);
    }

    /// <summary>Labels with the values beside them: a label ends before its value begins.</summary>
    void DrawLabelled(string symbol, Vector2 at, params (string Child, string Text)[] values)
    {
        var own = Own(pics, symbol);
        DrawPicture(page, own, at);
        foreach (var (child, text) in values) if (text.Length > 0) One(page, symbol, child, text, at);
        foreach (var t in own.Texts)
        {
            double room = 0;
            foreach (var (child, text) in values)
            {
                var v = Field(symbol, child);
                if (Math.Abs(v.Rect.Position.Y - t.Rect.Position.Y) > 14 || v.Rect.Position.X < t.Rect.Position.X) continue;
                double start = v.Style.Align == HorizontalAlignment.Right ? v.Rect.End.X - 2 - WidthOf(v, text) : v.Rect.Position.X;
                room = Math.Max(1, start - t.Rect.Position.X - 8);
            }
            Label(page, t, at, room);
        }
    }

    void DrawInfo()
    {
        DrawLabelled(InfoPage, PageAt, ("m_guildNameText", win.TextOf("m_guildNameText")), ("m_createdDayText", win.TextOf("m_createdDayText")), ("m_guildMemberCountText", win.TextOf("m_guildMemberCountText")),
            ("m_guildMasterNameText", win.MasterName), ("m_guildMasterInfoText", win.MasterInfo));
        // the number ends before the picture of the fund
        DrawRich(page, Line(Field(InfoPage, "m_guildCommonPurseText")), Said("$s_guild_info_fund", win.TextOf("m_guildCommonPurseText")), PageAt, middle: true, shrinks: true);
        DrawImage(page, win.TextOf("m_guildMarkImage"), PageAt + MarkAt, MarkSize, MarkSize);
        DrawImage(page, win.MasterPhoto, PageAt + (pics.PlaceOf(InfoPage, "m_profilePhoto") ?? At(237, 255)), PhotoSize, PhotoSize);
        var gauge = PageAt + (pics.PlaceOf(InfoPage, "m_guildLevelGauge") ?? At(230, 90));
        DrawPicture(page, Own(pics, LevelGauge), gauge);
        double full = GaugeWidth * win.LevelRate;
        if (full >= 1) DrawPicture(page, pics.Get(LevelGauge + "/gauge", 0, Scaled(full / 24, 1)), gauge + At(3, 3));
        if (win.Level > 0) One(page, LevelGauge, "m_guildLevelText", Said(win.MaxLevel ? "$s_guild_info_max_level" : "$s_common_level", win.Level), gauge);
        for (int i = 0; i < Totals.Length; i++)
        {
            if (pics.PlaceOf(InfoPage, Totals[i]) is not { } place) continue;
            string symbol = InfoPage + "/" + Totals[i], icon = symbol + "/m_totalIcon";
            DrawPicture(page, pics.Get(icon, pics.FrameOf(icon, TotalFrames[i])), PageAt + place);
            One(page, symbol, "m_totalText", win.TextOf(Totals[i]), PageAt + place);
        }
        if (win.ExpEvent && pics.PlaceOf(InfoPage, "m_guildExpEventImage") != null) DrawPicture(page, Only(pics, InfoPage, "m_guildExpEventImage"), PageAt);
    }
    static readonly Vector2 MarkAt = new(43, 84);
    const double MarkSize = 146, GaugeWidth = 296;

    /// <summary>The page without the band behind the count, its deepest part, which darkens the paper instead of covering it.</summary>
    static NativePicture MembersGround(NativePictures p) => p.Part(MemberPage, "ground", Unnamed_, 0, Transform2D.Identity, from: 2);
    static NativePicture MembersBand(NativePictures p) => p.Part(MemberPage, "band", Unnamed_, 0, Transform2D.Identity, to: 1);
    /// <summary>Half of the band's colour multiplied into what is under it.</summary>
    static readonly ColorMap Darkens = new(new Vector4(0.5f, 0, 0, 0), new Vector4(0, 0.5f, 0, 0), new Vector4(0, 0, 0.5f, 0), new Vector4(0, 0, 0, 1), new Vector4(0.5f, 0.5f, 0.5f, 0));

    void DrawMembers()
    {
        var own = MembersGround(pics);
        DrawPicture(band, MembersBand(pics), PageAt);
        DrawPicture(page, own, PageAt);
        foreach (var t in own.Texts) Label(page, t, PageAt);
        DrawRich(page, Line(Field(MemberPage, "m_memberCount")), Said("$s_guild_member_guild_count", win.Online, win.MemberTotal), PageAt, middle: true, shrinks: true);
    }

    void DrawSkills()
    {
        var skills = win.Skills(win.Page);
        bool member = win.Page == GuildPage.MemberSkill;
        DrawPicture(page, Only(pics, SkillPage, "m_bgMovie"), PageAt);
        Ground(page, SkillPage, PageAt);
        double end = 551 + CoinSize;
        Fund("m_guildFund", member ? "meso" : "guildFund");
        if (pics.PlaceOf(SkillPage, "m_moneyType2") != null) Fund("m_guildEventFund", "guildEventFund");   // the global client's page has one fund
        var title = Field(SkillPage, "m_title");
        string name = assets.Str(member ? "$s_guild_member_skill_title" : "$s_guild_skill_title");
        double icons = skills.Active.Count * ActiveStep, room = Math.Max(60, end - icons - title.Rect.Position.X - 30);
        One(page, title, name, PageAt, room);
        double x = title.Rect.Position.X + WidthOf(title, name, room) + 20;
        foreach (string path in skills.Active) { DrawImage(page, path, PageAt + At(x, 7), ActiveSize, ActiveSize); x += ActiveStep; }
        if (!skills.CanUse) Lines(page, Field(SkillPage, "m_notYetText"), assets.Str("$s_guild_skill_not_enough_join_date"), PageAt);

        // a number and its coin, before what stands to the right of it
        void Fund(string child, string frame)
        {
            string text = win.TextOf(child);
            if (text.Length == 0) return;
            DrawPicture(page, pics.Get(Money, pics.FrameOf(Money, frame)), PageAt + At(end - CoinSize, 13));
            var t = Field(SkillPage, child);
            t = Wide(t, end - CoinSize - 1 - t.Rect.Size.X, t.Rect.Size.X);
            One(page, t, text, PageAt);
            end -= CoinSize + 3 + WidthOf(t, text) + 3;
        }
    }
    const double ActiveStep = 32, ActiveSize = 30, CoinSize = 18;

    void DrawHeadline(Vector2 at)
    {
        Ground(page, Headline, at);
        DrawImage(page, win.TextOf("m_guildEventImageArea"), at + At(7, 7), 524, 116);
        One(page, Headline, "m_eventName", win.TextOf("m_eventName"), at, EventNameRoom);
        One(page, Headline, "m_maxUserCount", win.TextOf("m_maxUserCount"), at);
        Lines(page, Field(Headline, "m_eventDesc"), win.TextOf("m_eventDesc"), at);
    }

    void DrawHouse()
    {
        DrawPicture(page, Only(pics, HousePage, "m_bgMovie"), PageAt);
        Ground(page, HousePage, PageAt);
        if (win.Inner != 0) { Ground(page, HouseNpcs, PageAt + (pics.PlaceOf(HousePage, "m_npc") ?? At(10, 53))); return; }
        var at = PageAt + (pics.PlaceOf(HousePage, "m_house") ?? At(10, 53.45));
        var frame = at + (pics.PlaceOf(House, "m_housePreviewImage") ?? At(1.8, -6));
        DrawPicture(page, ViewerFrame(pics), frame);
        var box = win.House;
        RenderingServer.CanvasItemSetCustomRect(photo.Id, true, new Rect2(At(box.X, box.Y), At(box.Width, box.Height)));
        RenderingServer.CanvasItemSetClip(photo.Id, true);
        string path = win.TextOf("m_housePreviewImage");
        if (path.Length > 0 && image(path) is { } tex) box.SetSize(tex.GetWidth(), tex.GetHeight());
        DrawImage(photo, path, At(box.Place.X, box.Place.Y), box.Place.Width, box.Place.Height);
        DrawPicture(over, ViewerHints(pics), frame);
        Ground(over, House, at);
        One(over, House, "m_themeTitle", win.TextOf("m_themeTitle"), at);
        var info = at + (pics.PlaceOf(House, "m_houseInfo") ?? At(0, 318.55));
        Ground(over, HouseInfo, info);
        One(over, HouseInfo, "m_areaText", win.TextOf("m_areaText"), info);
    }

    static readonly Transform2D CupWide = Scaled(14.875, 1);
    const double CupWidth = 476;

    /// <summary>The bar's frame, and the marks on it, which lie over its colour.</summary>
    static NativePicture GaugeFrame(NativePictures p) => p.Part(CupGauge, "frame", Unnamed_, 0, Transform2D.Identity, to: 7);
    static NativePicture GaugeMarks(NativePictures p) => p.Part(CupGauge, "marks", Unnamed_, 0, Transform2D.Identity, from: 8);

    void DrawCup()
    {
        Ground(page, CupPage, PageAt);
        foreach (string s in new[] { "m_titleText", "m_periodText", "m_belongGuildText", "m_seasonResult" }) One(page, CupPage, s, win.TextOf(s), PageAt);
        // with a sign in front of the words
        DrawRich(page, Line(Field(Participate, TextField)), win.TextOf("m_participate"), PageAt + (pics.PlaceOf(CupPage, "m_participate") ?? At(52, 425)), null, middle: true, shrinks: true);
        string grade = CupGrades[Math.Clamp(win.RatingGrade, 1, CupGrades.Length) - 1];
        DrawPicture(page, pics.Get(CupMark, pics.FrameOf(CupMark, grade)), PageAt + (pics.PlaceOf(CupPage, "m_championMark") ?? At(133, 61)));
        var at = PageAt + (pics.PlaceOf(CupPage, "m_ratingGague") ?? At(31, 328));
        var bar = at + At(23, 23);
        DrawPicture(over, GaugeFrame(pics), at);
        DrawPicture(over, pics.Get(CupGround, pics.FrameOf(CupGround, grade), CupWide), bar);
        DrawPicture(over, GaugeMarks(pics), at);
        string text = win.TextOf("rating");
        One(over, CupGauge, "m_whiteText", text, at);
        // the part of the bar that is full, and of the text on it
        Full(new Rect2(bar, At(CupWidth * win.RatingRate, 34)));

        void Full(Rect2 full)
        {
            fill.Clear();
            RenderingServer.CanvasItemSetCustomRect(fill.Id, true, full);
            RenderingServer.CanvasItemSetClip(fill.Id, true);
            if (full.Size.X < 1) return;
            DrawPicture(fill, pics.Get(CupFill, pics.FrameOf(CupFill, grade), CupWide), bar);
            DrawPicture(fill, GaugeMarks(pics), at);
            One(fill, CupGauge, "m_blackText", text, at);
        }
    }

    // ---- the lists

    /// <summary>A row: its ground and texts, and over them what moves.</summary>
    sealed class RowSet { public Part Body; public DrawLayer Disc, Spark, Tag; }
    readonly List<RowSet> rowSets = new();

    static string RowSymbol(GuildPage page, int inner) => (page, inner) switch
    {
        (GuildPage.Join, _) => SearchRow, (GuildPage.Accept, _) => AcceptRow, (GuildPage.Member, _) => MemberRow, (GuildPage.Manage, _) => ManageRow,
        (GuildPage.Skill or GuildPage.MemberSkill, _) => SkillRow, (GuildPage.Event, _) => EventRow, (GuildPage.House, 0) => FacilityRow, (GuildPage.House, _) => NpcRow,
        (GuildPage.Raid, 1) => RaidRow, (GuildPage.History, 1) => SeasonRow, _ => null,
    };

    (GuildPage Page, int Inner) longDrawn;
    object longShown;
    int longOpen;

    void DrawList(bool pageToo)
    {
        var l = win.ListNow;
        // a chosen battle's ground and a skill's light are wider than the list
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, new Rect2(At(l.X - 8, l.Y), At(l.RowWidth + 16, Math.Max(1, l.ViewHeight))));
        RenderingServer.CanvasItemSetClip(view.Id, true);
        DrawSlots();
        var (first, end) = win.ShownRows;
        string symbol = win.Page == GuildPage.Storage ? null : RowSymbol(win.Page, win.Inner);
        if (symbol == null) end = first;
        for (int i = first; i < end; i++)
        {
            if (rowSets.Count <= i - first)
                rowSets.Add(new RowSet { Body = NewPart(symbol, i, DrawRow, NewLayer(rowsBox)), Disc = NewLayer(rowsBox), Spark = NewLayer(rowsBox, true), Tag = NewLayer(rowsBox) });
            var p = rowSets[i - first].Body;
            if (p.Index != i || p.Symbol != symbol) (p.Index, p.Symbol, p.State) = (i, symbol, null);
            Clear(rowSets[i - first]);
            Show(p, RowState(i));
        }
        for (int i = end - first; i < rowSets.Count; i++) { Clear(rowSets[i]); if (rowSets[i].Body.State != null) Hide(rowSets[i].Body); }
        DrawLong(l, pageToo);

        static void Clear(RowSet r) { r.Disc.Clear(); r.Spark.Clear(); r.Tag.Clear(); }
    }

    string RowState(int row)
    {
        bool over = win.Hover.Part == GuildSpot.Row && win.Hover.Index == row;
        if (win.Page == GuildPage.Manage && win.Managed[row] == win.Chosen) return over ? "selected_over" : "selected_up";
        return over ? "over" : "up";
    }

    /// <summary>Only a member who is managed looks another way under the mouse.</summary>
    void LookAtRows()
    {
        if (win.Page != GuildPage.Manage) return;
        var (first, end) = win.ShownRows;
        for (int i = first; i < end; i++) if (rowSets[i - first].Body is var p && RowState(i) is var s && p.State != s) Show(p, s);
    }

    /// <summary>What scrolls by the point: the notice, the storage's history and the battles. It is drawn once and then moved.</summary>
    void DrawLong(in GuildWindow.Rows l, bool pageToo)
    {
        if (!l.Text) { if (longShown != null) { moved.Clear(); longShown = null; } return; }
        Put(moved, new Transform2D(0, At(l.X, l.Y - win.List.First)));
        bool battles = win.Page == GuildPage.History;
        object what = battles ? win.Matches : win.TextOf(win.Page == GuildPage.Storage ? "m_history" : "m_guildNotifyText");
        if (!pageToo && !battles && longDrawn == drawnPage && Equals(longShown, what)) return;
        if (battles && !pageToo && longDrawn == drawnPage && longShown == what && longOpen == win.Unfolded && !marksCame()) return;
        (longDrawn, longShown, longOpen) = (drawnPage, what, win.Unfolded);
        moved.Clear();
        if (battles) { for (int i = 0; i < win.Matches.Count; i++) DrawMatch(i, At(0, GuildWindow.MatchFirst + win.MatchTop(i))); return; }
        var t = LongField(win.Page);
        string s = win.Page == GuildPage.Storage ? (string)what : Escape((string)what);
        if (s.Length > 0) DrawBlock(moved, t, BlockOf(t, s), Vector2.Zero, (GetGlobalTransformWithCanvas() * At(0, l.Y - win.List.First)).Y);

        // a guild's mark is told after the battles
        bool marksCame() { int n = 0; foreach (var m in win.Matches) n += win.MarkOf(m.LeftId).Length + win.MarkOf(m.RightId).Length; bool other = n != marksDrawn; marksDrawn = n; return other; }
    }
    int marksDrawn;

    /// <summary>The field of a text that scrolls, from its own corner.</summary>
    PictureText LongField(GuildPage p)
    {
        if (p != GuildPage.Storage) return Field(InfoPage, "m_guildNotifyText") is var n ? n with { Rect = new Rect2(default, n.Rect.Size) } : null;
        var t = Field(TextBox, TextField);
        return t with { Rect = new Rect2(6, 4, 545 - 12, 443 - 8), Style = t.Style.Wrapped() };
    }

    void DrawRow(Part p)
    {
        var (x, y) = win.RowPlace(p.Index);
        var at = At(x, y);
        if (p.Symbol == NpcRow) at.Y += 2;
        switch (p.Symbol)
        {
            case SearchRow: DrawSearchRow(p.Layer, win.JoinRows[p.Index], at); break;
            case AcceptRow: DrawAcceptRow(p.Layer, win.Requests[p.Index], at); break;
            case MemberRow: DrawMemberRow(p.Layer, win.Members[p.Index], at); break;
            case ManageRow: DrawManageRow(p, win.Managed[p.Index], at); break;
            case SkillRow: DrawSkillRow(p.Layer, rowSets[p.Index - win.List.First], win.Skills(win.Page).Rows[p.Index], at); break;
            case EventRow: DrawEventRow(p.Layer, win.Events[p.Index], at); break;
            case NpcRow:
                Stacked(p.Layer, Field(NpcRow, "m_shopName"), win.Npcs[p.Index].Name, at);
                Stacked(p.Layer, Field(NpcRow, "m_condition"), win.Npcs[p.Index].Condition, at);
                break;
            case FacilityRow:
                One(p.Layer, FacilityRow, "m_facility1", win.Facilities[p.Index].One, at);
                One(p.Layer, FacilityRow, "m_facility2", win.Facilities[p.Index].Two, at);
                break;
            case RaidRow:
                DrawPicture(p.Layer, Own(pics, RaidRow), at);
                One(p.Layer, RaidRow, "m_text", win.Raids[p.Index].Text, at);
                if (win.Raids[p.Index].Complete) DrawPicture(p.Layer, Only(pics, RaidRow, "m_icon"), at);
                break;
            case SeasonRow: DrawSeasonRow(p.Layer, win.Seasons[p.Index], at); break;
        }
    }

    void DrawSearchRow(DrawLayer l, GuildSearchRow r, Vector2 at)
    {
        DrawPicture(l, Own(pics, SearchRow), at);
        One(l, SearchRow, "m_guildName", r.Guild, at);
        One(l, SearchRow, "m_levelText", Said("$s_common_level", r.Level), at);
        One(l, SearchRow, "m_masterName", r.Master, at);
        One(l, SearchRow, "m_capacity", r.Capacity, at);
        One(l, SearchRow, "m_trophyPoint", Text(r.Trophy), at);
        DrawPicture(l, pics.Get(Trophy, pics.FrameOf(Trophy, "trophy_online")), at + (pics.PlaceOf(SearchRow, "m_trophyIcon") ?? At(402, 10)));
    }

    /// <summary>A number at a row's right end with its sign before it, the sign <paramref name="gap"/> before the number. Gives where the sign begins.</summary>
    double Counted(DrawLayer l, PictureText t, long number, string sign, string frame, double right, double gap, double y, Vector2 at, Color? color = null)
    {
        string s = Text(number);
        t = Wide(t, right - 90, 90);
        double left = right - 4 - WidthOf(t, s);
        One(l, t, s, at, 0, color);
        DrawPicture(l, pics.Get(sign, pics.FrameOf(sign, frame)), at + At(left - gap, y));
        return left - gap;
    }

    void DrawAcceptRow(DrawLayer l, GuildAcceptRow r, Vector2 at)
    {
        DrawPicture(l, Own(pics, AcceptRow), at);
        DrawImage(l, r.Photo, at + At(10, 11), PhotoSize, PhotoSize);
        double end = Counted(l, Field(AcceptRow, "m_trophyPoint"), r.Trophy, Trophy, "trophy_online", 375, 25, 31, at);
        One(l, AcceptRow, "m_name", r.Name, at);
        One(l, AcceptRow, "m_info", r.Info, at, end - 62 - 8);
    }

    static readonly Color Offline = Color.Color8(0x70, 0x70, 0x70);
    /// <summary>The master's crown moves the name to the right.</summary>
    const double Crown = 36, NameRoom = 200, PlaceRoom = 194, EventNameRoom = 320;

    PictureText NameField(string row, bool master) => Field(row, "m_name") is var t && master ? Wide(t, t.Rect.Position.X + Crown, t.Rect.Size.X) : t;

    void DrawMemberRow(DrawLayer l, GuildMemberRow m, Vector2 at)
    {
        DrawPicture(l, Own(pics, MemberRow), at);
        DrawImage(l, m.Photo, at + At(10, 11), PhotoSize, PhotoSize);
        if (m.Master) DrawPicture(l, Only(pics, MemberRow, "m_masterIcon"), at);
        Color? gray = m.Offline ? Offline : null;
        One(l, NameField(MemberRow, m.Master), m.Name, at, NameRoom, gray);
        One(l, MemberRow, "m_location", m.Location, at, PlaceRoom, gray);
        double end = 520;
        if (GuildWindowState.SortNumber(m, (GuildSort)win.Sort) is { } number && win.Sort >= (int)GuildSort.Contribution)
            end = Counted(l, Field(MemberRow, "m_symbolPoint"), number, Trophy, SortFrames[win.Sort - (int)GuildSort.Contribution] + (m.Offline ? "offline" : "online"), 522, 25, 31, at, gray);
        var info = Field(MemberRow, "m_info");
        if (m.Master) info = Wide(info, info.Rect.Position.X + Crown, info.Rect.Size.X);
        One(l, info, m.Info, at + At(0, 3), end - info.Rect.Position.X - 8, gray);
    }

    /// <summary>Lines that are broken by hand, each in the whole width of the field.</summary>
    void Stacked(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        float step = assets.LineRatios(t.Style.FontClass).Height * t.Style.Size + (t.Style.Leading ?? 0);
        foreach (string line in s.Split('\n')) { One(l, t, line.TrimEnd('\r'), at); at.Y += step; }
    }

    void DrawManageRow(Part p, GuildMemberRow m, Vector2 at)
    {
        var l = p.Layer;
        DrawPicture(l, Own(pics, ManageRow, p.Frame), at);
        DrawImage(l, m.Photo, at + At(10, 11), PhotoSize, PhotoSize);
        if (m.Master) DrawPicture(l, Only(pics, ManageRow, "m_masterIcon"), at);
        Color? gray = m.Offline ? Offline : null;
        One(l, NameField(ManageRow, m.Master), m.Name, at, 0, gray);
        double end = Counted(l, Field(ManageRow, "m_trophyPoint"), m.Trophy, Trophy, m.Offline ? "trophy_offline" : "trophy_online", 521, 26, 31, at, gray);
        end = Counted(l, Field(ManageRow, "m_guildContributionPoint"), m.Contribution, Activity, m.Offline ? "offline" : "online", end - 6, 25, 31, at, gray);
        var info = Field(ManageRow, "m_info");
        if (m.Master) info = Wide(info, info.Rect.Position.X + Crown, info.Rect.Size.X);
        One(l, info, m.Info, at + At(0, 3), end - info.Rect.Position.X - 8, gray);
    }

    static readonly Color Lacking = Color.Color8(0xC0, 0, 0);
    static readonly Transform2D GlowPlace = Scaled(1.957, 1.957);
    static readonly Vector2 SkillIcon = new(18, 19);

    void DrawSkillRow(DrawLayer l, RowSet set, GuildSkillRow r, Vector2 at)
    {
        DrawPicture(l, Own(pics, SkillRow), at);
        DrawPicture(l, Own(pics, SkillPicture), at + SkillIcon - At(2, 2));
        DrawImage(l, r.Icon, at + SkillIcon, 60, 60);
        var price = Field(SkillRow, "m_requireFund");
        One(l, price, r.Price, at, 0, r.Enough ? null : Lacking);
        var name = Field(SkillRow, "m_skillName");
        One(l, name, r.Name, at, price.Rect.End.X - WidthOf(price, r.Price) - 8 - name.Rect.Position.X);
        DrawRich(l, Line(Field(SkillRow, "m_skillInfo")), r.Info, at, null, middle: true, shrinks: true);
        Lines(l, Field(SkillRow, "m_skillDesc"), r.Desc, at);
        DrawPicture(l, pics.Get(Money, pics.FrameOf(Money, win.Page == GuildPage.MemberSkill ? "meso" : r.Type == 2 ? "guildEventFund" : "guildFund")), at + (pics.PlaceOf(SkillRow, "m_moneyIcon") ?? At(399, 14)));
        if (r.State != 0)
        {
            var button = pics.Get(SkillState, pics.FrameOf(SkillState, r.State == 3 ? "inuse" : "standby"));
            var place = at + (pics.PlaceOf(SkillRow, "m_state") ?? At(427, 12));
            DrawPicture(l, button, place);
            One(l, Named(button, TextField), r.StateText, place);
        }
        if (r.State == 1) DrawPicture(set.Tag, Only(pics, SkillRow, "m_disableBG"), at);
        if (r.Sale > 0)
        {
            var place = at + (pics.PlaceOf(SkillRow, "m_saleTag") ?? At(16, 17));
            DrawPicture(set.Tag, pics.Get(SaleTag), place);
            One(set.Tag, SaleTag, TextField, r.Sale + "%", place);
        }
        DrawDisc(set, r, at);
        if (r.State != 3) return;
        int frames = pics.Timeline(SkillGlow).Frames;
        Put(set.Spark, new Transform2D(0, at + SkillIcon - At(15, 15)));
        for (int f = 0; f < frames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(set.Spark.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            TalkClip.DrawAll(set.Spark, pics.Get(SkillGlow, f, GlowPlace));
        }
    }

    /// <summary>The time a skill in use has left: the dark disc grows and darkens as it goes.</summary>
    void DrawDisc(RowSet set, GuildSkillRow r, Vector2 at)
    {
        set.Disc.Clear();
        if (r.State != 3) return;
        var disc = pics.Get(SkillDisc, 1);
        float gone = (float)Math.Clamp(r.Rate, 0, 1);
        if (disc.Quads.Count > 0) DrawDisc(set.Disc, disc.Quads[0] with { Mul = new Color(1, 1, 1, 0.3f + 0.4f * gone) }, at + SkillIcon, 0, gone * MathF.Tau);
        if (r.Left > 0 && disc.Texts.Count > 0) One(set.Disc, disc.Texts[0], win.LeftText(r.Left), at + SkillIcon);
    }

    void DrawTimes()
    {
        if (win.Page is not (GuildPage.Skill or GuildPage.MemberSkill)) return;
        var (first, end) = win.ShownRows;
        for (int i = first; i < end && i - first < rowSets.Count; i++)
        {
            var (x, y) = win.RowPlace(i);
            DrawDisc(rowSets[i - first], win.Skills(win.Page).Rows[i], At(x, y));
        }
    }

    void DrawEventRow(DrawLayer l, GuildEventRow r, Vector2 at)
    {
        DrawPicture(l, Own(pics, EventRow), at);
        DrawImage(l, r.Picture, at + At(6, 6), 148, 110);
        One(l, EventRow, "m_eventName", r.Name, at);
        One(l, EventRow, "m_maxUserCount", r.MaxUser, at);
        Lines(l, Field(EventRow, "m_eventDesc"), r.Desc, at);
        if (!r.Open) return;
        var place = at + (pics.PlaceOf(EventRow, "m_openMark") ?? At(-4, 3));
        var mark = pics.Get(OpenMark);
        DrawPicture(l, mark, place);
        foreach (var t in mark.Texts) One(l, t, assets.Str(t.Initial), place);
    }

    void DrawSeasonRow(DrawLayer l, GuildSeasonRow r, Vector2 at)
    {
        DrawPicture(l, Own(pics, SeasonRow), at);
        One(l, SeasonRow, "m_seasonName", r.Season, at + At(15, 0));
        One(l, SeasonRow, "m_combatHistory", r.Result, at);
        var icon = pics.PlaceOf(SeasonRow, "m_rankIcon") ?? At(397, -1);
        var rank = Field(SeasonRow, "m_rank");
        One(l, rank, r.Rank, at - At(38, 0), rank.Rect.End.X - 38 - icon.X - 24);
        if (r.Grade >= 1 && r.Grade <= SeasonGrades.Length) DrawPicture(l, pics.Get(SeasonGrade, pics.FrameOf(SeasonGrade, SeasonGrades[r.Grade - 1])), at + icon);
    }

    void DrawMatch(int row, Vector2 at)
    {
        var r = win.Matches[row];
        bool open = row == win.Unfolded;
        if (open) DrawRounds(r, at + (pics.PlaceOf(MatchRow, "m_detail") ?? At(-6, 54)));
        DrawPicture(moved, Own(pics, MatchRow, pics.State(MatchRow, open ? "selected_up" : "up").End), at);
        DrawImage(moved, win.MarkOf(r.LeftId), at + (pics.PlaceOf(MatchRow, "m_leftMark") ?? At(159, 3.75)), PhotoSize, PhotoSize);
        DrawImage(moved, win.MarkOf(r.RightId), at + (pics.PlaceOf(MatchRow, "m_rightMark") ?? At(298, 3.75)), PhotoSize, PhotoSize);
        One(moved, MatchRow, "m_scoreText", r.Score, at + At(0, 9));
        One(moved, MatchRow, "m_leftGuildName", r.LeftGuild, at);
        One(moved, MatchRow, "m_rightGuildName", r.RightGuild, at);
        One(moved, MatchRow, "m_timeText", r.Time, at);
    }

    void DrawRounds(GuildMatchRow r, Vector2 at)
    {
        DrawPicture(moved, Own(pics, MatchDetail), at);
        for (int i = 0; i < r.Won.Count; i++)
        {
            if (r.Left[i].Length + r.Right[i].Length == 0) continue;        // a round nobody came to
            var line = at + At(0, 12 + 34 * i);
            DrawPicture(moved, pics.Get(RoundMark, pics.FrameOf(RoundMark, r.Won[i] ? "win" : "lose"), Scaled(2.17, 1)), line + (pics.PlaceOf(MatchRound, "m_result") ?? At(232, 2)));
            DrawPicture(moved, Own(pics, MatchRound), line);
            One(moved, MatchRound, "m_resultText", assets.Str(r.Won[i] ? "$s_guild_championship_history_detail_winText" : "$s_guild_championship_history_detail_loseText"), line);
            DrawRich(moved, Line(Field(MatchRound, "m_left")), r.Left[i], line, null, middle: true, shrinks: true);
            DrawRich(moved, Line(Field(MatchRound, "m_right")), r.Right[i], line, null, middle: true, shrinks: true);
        }
    }

    // ---- the storage's slots

    const int StorageShown = 35, GiftSlot = StorageShown;
    readonly DrawLayer[] slots = new DrawLayer[StorageShown], picked = new DrawLayer[1];
    readonly BagSlotLook[] looks = new BagSlotLook[StorageShown + 1];
    DrawLayer fill;

    void MakeSlots(DrawLayer inside)
    {
        fill = NewLayer();
        for (int i = 0; i < slots.Length; i++) slots[i] = NewLayer(inside);
        for (int i = 0; i < looks.Length; i++) looks[i] = new BagSlotLook();
        picked[0] = NewLayer(inside);
        MakeGlow(inside);
    }

    void DrawSlots()
    {
        picked[0].Clear();
        if (win.Page != GuildPage.Championship) fill.Clear();
        bool storage = win.Page == GuildPage.Storage && win.Inner == 0;
        var (first, end) = storage ? win.ShownSlots : (0, 0);
        for (int i = 0; i < slots.Length; i++)
        {
            if (first + i >= end)
            {
                if (!looks[i].Empty) { looks[i].Read(null); DrawSlot(i); }
                continue;
            }
            string binding = win.StorageSlots()[first + i];
            var (x, y) = win.SlotPlace(first + i);
            RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, At(x, y)));
            win.ReadSlot(binding, looks[i]);
            DrawSlot(i);
            if (binding == win.Slot) DrawPicture(picked[0], pics.Get(ChosenSlot), At(x, y));
        }
    }

    protected override void DrawSlot(int shown) => DrawSlotLook(shown == GiftSlot ? popupSlot : slots[shown], shown, looks[shown], false);
    protected override BagSlotLook ShownLook(int shown) => shown < looks.Length ? looks[shown] : null;

    void LightSlot()
    {
        int slot = win.Hover.Part == GuildSpot.Slot ? win.Hover.Index : -1;
        if (slot >= 0 && win.SlotPlace(slot) is var (x, y)) GlowOn(slot, At(x, y)); else GlowOn(-1, default);
    }
}
