using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The friends window drawn natively: the picture of <see cref="CommunityWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// All rows in sight are one layer; the row of the VIP service has its own, for its light moves.
/// </summary>
public sealed partial class CommunityCanvas : NativeWindowCanvas
{
    public const string Movie = "uicommunitydialog";

    const string Dialog = "community_dialog", Close = "export_btn_exit", AddFriend = "community_btn_addbuddy", AddBlocked = "community_btn_addban";
    const string Tab = "community_btn_tab", Small = "community_btn_smallsize", New = "export_icon_comp_new", Title = "export_label_title";
    const string NearbyRow = "community_renderer_player", FriendRow = "community_renderer_buddy", RequestRow = "community_renderer_recv";
    const string BlockedRow = "community_renderer_ban", HomeRow = "community_renderer_homeblock", VipGround = "community_btn_vip_bg";
    const string Trophy = "community_comp_trophy", TrophyTip = "community_tooltip_trophy", Memo = "export_input_text", Dummy = "export_dummy";
    static readonly string[] TabIcons =
        { "community_tab_icon_player", "community_tab_icon_buddy", "community_tab_icon_recv", "community_tab_icon_ban", "community_tab_icon_homeblock" };
    static readonly string[] TabLabels =
        { "$s_buddy_tab_player", "$s_buddy_tab_list", "$s_buddy_tab_recvlist", "$s_buddy_tab_banlist", "$s_buddy_tab_homeblocklist" };
    static readonly string[] EmptyTexts = { "", "$s_buddy_empty_buddy", "$s_buddy_empty_recv", "$s_buddy_empty_ban", "$s_buddy_empty_homeblock" };
    static readonly string[] States = { "up", "over", "down" }, ChosenStates = { "selected_up", "selected_over", "selected_down" };

    // the frames of the rows' symbols, and the one their small icons have in a row of someone who is away
    const int VipFrame = 9, OfflineFrame = 9, WaitingFrame = 19, IconAway = 5, SmallStep = 10, SmallDisabled = 30;
    // under this depth lies what a row's profile picture covers; the window's icon is over the light of the title bar
    const int Covered = 3, LightDepth = 47;
    // the ground of a request's message lies over the name and the line under it
    const int RequestInfo = 7;
    const double LateStep = 0.5;
    const float MemoHeight = 31;
    static readonly Rect2 PicturePlace = new(7, 6, 100, 100);
    static readonly Vector2 TabNew = new(4, 3), TipSize = new(108, 98), TrackSize = new(24, 630);
    static readonly string[] VipFields = { "m_vipGMName", "m_vipGMDesc" };

    static readonly StringName NodeName = "CommunityCanvas";
    static readonly Func<string, string, bool> Unnamed = static (n, c) => string.IsNullOrEmpty(n) && c != Efc && c != Dummy;

    /// <summary>One look of a row: its symbol and frame, and the fields the look has.</summary>
    sealed class RowLook
    {
        public string Symbol;
        public int Frame;
        public bool Away;
        public PictureText Name, Info, TodayMemo, Address, State;
        public NativePicture Under, Over, Panel, NoteIcon, HomeIcon, New, Party, Friend;
    }

    readonly CommunityWindow win;

    DrawLayer back, track, light, lightSweep, front, list, grounds, faces, grayFaces, rows, box, boxLight, vipLight, addLight, count, title, trophies;
    Part vip, scrollUp, scrollDown, scrollThumb, close, addFriend, addBlocked;
    readonly Part[] tabs = new Part[TabIcons.Length];
    NativeFieldView field;
    RowLook nearby, online, offline, waiting, request, blocked, homeBlocked;
    PictureText titleText, countText, emptyText, messageText, memoText, hintText, trophyText;
    double lateTime;
    readonly System.Collections.Generic.List<string> latePictures = new();     // portraits still on their way

    public CommunityCanvas(CommunityWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
    }

    /// <summary>What the window shows, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Part(Dialog, "back", Unnamed, 0, Transform2D.Identity, null, int.MinValue, LightDepth - 1);
        pics.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, LightDepth + 1);
        AskTitleLight(pics);
        pics.Get(Title);
        foreach (string child in new[] { "m_listBg", "m_listEmptyBg", "m_textCount" }) Only(pics, Dialog, child);
        foreach (string button in new[] { Close, AddFriend, AddBlocked, Tab, Up, Down }) Rests(pics, button);
        Rests(pics, Thumb, f => pics.Get(Thumb, f, Transform2D.Identity));
        foreach (string icon in TabIcons)
            if (pics.Has(icon)) Rests(pics, icon);
        pics.Get(New);
        Rests(pics, Small, f => pics.Part(Small, "ground", Unnamed, f, Transform2D.Identity));
        foreach (int away in new[] { 0, IconAway }) pics.Get(Trophy, 0, Transform2D.Identity, away);
        pics.Get(TrophyTip);
        pics.Fitted(TrophyTip, "m_panel", 0, TipSize);
        foreach (string icon in TrophyIcons) Only(pics, TrophyTip, icon);
        Only(pics, RequestRow, "m_msg");
        Only(pics, BlockedRow, "m_textClick");
        foreach (float wide in new[] { 104f, 84f })
            for (int f = 0; f <= SmallDisabled; f += SmallStep) pics.Stretch(Small, wide, 29, "ground", Unnamed, f);
        float memo = (float)CommunityWindow.MemoWidth(pics.Has(HomeRow));
        Rests(pics, Memo, f => pics.Stretch(Memo, memo, MemoHeight, "ground", Unnamed, f));
        Rests(pics, Memo);
        pics.Fitted("export_scroll", "track", 0, TrackSize);
        foreach (string name in VipFields) VipField(pics, name);
        foreach (var look in Looks(pics)) Only(pics, look.Symbol, "m_new");
        Rests(pics, VipGround);
        pics.Part(NearbyRow, "vip", Unnamed, VipFrame, Transform2D.Identity);
    }

    static IEnumerable<RowLook> Looks(NativePictures pics)
    {
        yield return Look(pics, NearbyRow, 0);
        yield return Look(pics, FriendRow, 0);
        yield return Look(pics, FriendRow, OfflineFrame, away: true);
        yield return Look(pics, FriendRow, WaitingFrame, away: true);
        yield return Look(pics, RequestRow, 0);
        yield return Look(pics, BlockedRow, 0);
        if (pics.Has(HomeRow)) yield return Look(pics, HomeRow, 0);
    }

    static RowLook Look(NativePictures pics, string symbol, int frame, bool away = false)
    {
        // a request and the blocked ones have neither notes nor marks
        bool full = symbol is NearbyRow or FriendRow;
        NativePicture Child(string name, int nested = 0) => pics.Part(symbol, name, (n, _) => n == name, frame, Transform2D.Identity, nested: nested);
        PictureText Text(string name)
        {
            foreach (var t in Child(name).Texts)
                if (t.Name == name) return t;
            return null;
        }
        // the ban symbols have their shade over the picture, the others a line
        int covered = symbol == FriendRow ? Covered + 1 : Covered;
        return new()
        {
            Symbol = symbol, Frame = frame, Away = away,
            Under = pics.Part(symbol, "under", Unnamed, frame, Transform2D.Identity, null, int.MinValue, covered),
            Over = pics.Part(symbol, "over", Unnamed, frame, Transform2D.Identity, null, covered + 1, symbol == RequestRow ? RequestInfo : int.MaxValue),
            Panel = symbol == RequestRow ? pics.Part(symbol, "panel", Unnamed, frame, Transform2D.Identity, null, RequestInfo + 1) : null,
            NoteIcon = full ? Child("m_iconTodayMemo", away ? IconAway : 0) : null, HomeIcon = full ? Child("m_iconAddress", away ? IconAway : 0) : null,
            New = Child("m_new"), Party = full ? Child("m_iconParty") : null, Friend = symbol == NearbyRow ? Child("m_iconBuddy") : null,
            Name = Text("m_name"), Info = Text("m_charinfo"), TodayMemo = full ? Text("m_todayMemo") : null, Address = full ? Text("m_address") : null,
            State = symbol == FriendRow ? Text("m_state") : null,
        };
    }

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts)
            if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    PictureText Field(string symbol, string child) => Named(Only(pics, symbol, child), child);

    // ---- layers, back to front

    protected override void Make()
    {
        titleText = Named(pics.Get(Title), "textField");
        countText = Field(Dialog, "m_textCount");
        emptyText = Only(pics, Dialog, "m_listEmptyBg").Texts is { Count: > 0 } empty ? empty[0] : Named(Only(pics, Dialog, "m_listEmptyBg"), "textField");
        messageText = Field(RequestRow, "m_msg");
        memoText = Named(pics.Get(Memo, pics.State(Memo, "over").End), "textField");
        hintText = Field(BlockedRow, "m_textClick");
        trophyText = Named(pics.Get(Trophy), "textField");
        var looks = Looks(pics).ToArray();
        (nearby, online, offline, waiting, request, blocked) = (looks[0], looks[1], looks[2], looks[3], looks[4], looks[5]);
        homeBlocked = looks.Length > 6 ? looks[6] : blocked;

        back = NewLayer();
        list = NewLayer();
        vip = NewPart(VipGround, 0, DrawVip);
        vipLight = NewLayer(true);
        grounds = NewLayer();
        faces = NewLayer();
        grayFaces = NewLayer();
        SetGray(grayFaces, true);
        rows = NewLayer();
        box = NewLayer();
        boxLight = NewLayer(true);
        field = NewField(NewLayer(), win.Model.Field);
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(TabIcons[i], i, DrawTab);
        count = NewLayer();
        track = NewLayer();
        scrollUp = NewPart(Up, 0, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(win.ScrollRect.X, win.ScrollRect.Y)));
        scrollDown = NewPart(Down, 0, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(win.ScrollRect.X, win.ScrollRect.Y + win.ScrollRect.H - win.Scroll.Arrow)));
        scrollThumb = NewPart(Thumb, 0, p => DrawPicture(p.Layer, pics.Get(Thumb, p.Frame, Scaled(1, win.Scroll.ThumbHeight / 25)), At(win.ScrollRect.X, win.Scroll.ThumbY)));
        addBlocked = NewPart(AddBlocked, 0, DrawAdd);
        addFriend = NewPart(AddFriend, 0, DrawAdd);
        addLight = NewLayer(true);
        light = NewLayer();
        lightSweep = NewLayer(true);
        title = NewLayer();
        front = NewLayer();
        close = NewPart(Close, 0, p => DrawPicture(p.Layer, pics.Get(Close, p.Frame), At(win.Close)));
        trophies = NewLayer();
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled) DrawFrame();
        if (d == CommunityDirty.All)
        {
            PlaceField();
            field.Again();
            DrawTitle();
        }
        else if ((d & (CommunityDirty.Memo | CommunityDirty.Scroll)) != 0)
        {
            PlaceField();
        }
        if ((d & (CommunityDirty.Frame | CommunityDirty.Tabs)) != 0) DrawButtons();
        if ((d & CommunityDirty.Tabs) != 0) DrawTabs();
        if ((d & CommunityDirty.Count) != 0) DrawCount();
        if ((d & (CommunityDirty.Rows | CommunityDirty.Memo)) != 0) DrawRows();
        if ((d & CommunityDirty.Scroll) != 0) DrawScroll();
        if ((d & (CommunityDirty.Trophies | CommunityDirty.Scroll)) != 0) DrawTrophies();
    }

    void PlaceField()
    {
        var style = StyleOf(memoText);
        field.Place(style, R(win.FieldRect), assets.LineRatios(style.FontClass).Height * style.Size);
    }

    static Rect2 R(in ChatRect r) => new((float)r.X, (float)r.Y, (float)r.W, (float)r.H);
    static Vector2 At(in ChatRect r) => new((float)r.X, (float)r.Y);
    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    // ---- the frame

    void DrawFrame()
    {
        DrawPicture(back, pics.Part(Dialog, "back", Unnamed, 0, Transform2D.Identity, null, int.MinValue, LightDepth - 1), Vector2.Zero);
        DrawPicture(front, pics.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, LightDepth + 1), Vector2.Zero);
        DrawTitleLight(light, lightSweep);
    }

    void DrawTitle()
    {
        title.Clear();
        DrawText(title, titleText, assets.Str("$s_buddy_title"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
    }

    void DrawButtons()
    {
        Show(close, States[win.StateOf(CommunityPart.Close)]);
        bool blocks = win.Model.AddsBlocked;
        if (blocks || !win.Model.CanAdd) Hide(addFriend);
        if (!blocks || !win.Model.CanAdd) Hide(addBlocked);
        if (win.Model.CanAdd) Show(blocks ? addBlocked : addFriend, States[win.StateOf(CommunityPart.Add)]);
        else addLight.Clear();
    }

    // under the button in its picture
    const double ButtonShadow = 3;

    void DrawAdd(Part p)
    {
        var picture = pics.Get(p.Symbol, p.Frame);
        var at = At(win.Add);
        DrawPicture(p.Layer, picture, at);
        addLight.Clear();
        DrawPicture(addLight, picture, at, add: true);
        var label = Named(picture, "textField");
        DrawText(p.Layer, LargeText ? Beside(label, 0, win.Add.H - ButtonShadow) : label, assets.Str(p == addBlocked ? "$s_buddy_addban" : "$s_buddy_addbuddy"), at);
    }

    void DrawTabs()
    {
        for (int i = 0; i < tabs.Length; i++)
        {
            if (i >= win.Model.TabCount) { Hide(tabs[i]); continue; }
            Show(tabs[i], (i == win.Model.Tab ? ChosenStates : States)[win.StateOf(CommunityPart.Tab, i)]);
        }
    }

    void DrawTab(Part p)
    {
        var at = At(win.TabRect(p.Index));
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), at);
        var label = Named(pics.Get(Tab, pics.State(Tab, p.State).End), "textField");
        DrawTextWithin(p.Layer, label, assets.Str(TabLabels[p.Index]), at, label.Rect.Size.X - 4);
        if (win.Model.IsNew(p.Index)) DrawPicture(p.Layer, pics.Get(New), at + TabNew);
    }

    void DrawCount()
    {
        count.Clear();
        DrawRich(count, countText, win.Model.Count, Vector2.Zero, shrinks: true, bottom: true);
    }

    void DrawScroll()
    {
        track.Clear();
        DrawPicture(track, pics.Fitted("export_scroll", "track", 0, TrackSize), At(win.ScrollRect.X, win.ScrollRect.Y + win.Scroll.Arrow));
        Show(scrollUp, win.Scroll.First == 0 ? "disabled" : States[win.StateOf(CommunityPart.ScrollUp)]);
        Show(scrollDown, win.Scroll.First >= win.Scroll.Last ? "disabled" : States[win.StateOf(CommunityPart.ScrollDown)]);
        if (win.Scroll.Last == 0) Hide(scrollThumb);
        else Show(scrollThumb, States[win.Scroll.Dragging ? 2 : win.StateOf(CommunityPart.ScrollThumb)]);
    }

    // ---- the rows

    void DrawRows()
    {
        list.Clear();
        foreach (var l in new[] { grounds, faces, grayFaces, rows, box, boxLight }) l.Clear();
        latePictures.Clear();
        var model = win.Model;
        if (model.RowCount == 0)
        {
            Hide(vip);
            vipLight.Clear();
            if (EmptyTexts[model.Tab].Length == 0) return;
            DrawPicture(list, Only(pics, Dialog, "m_listEmptyBg"), Vector2.Zero);
            DrawWrapped(list, emptyText, assets.Str(EmptyTexts[model.Tab]), Vector2.Zero);
            return;
        }
        DrawPicture(list, Only(pics, Dialog, "m_listBg"), Vector2.Zero);
        bool vipSeen = false;
        for (int i = 0; i < CommunityWindow.ShownRows && win.Scroll.First + i < model.RowCount; i++)
        {
            int at = win.Scroll.First + i;
            var row = model.Rows[at];
            if (row.Vip) { vipSeen = true; vip.Index = i; Show(vip, States[win.StateOf(CommunityPart.Vip, at)]); }
            else DrawRow(row, at, i, At(win.RowAt(i).X, win.RowAt(i).Y));
        }
        if (vipSeen) return;
        Hide(vip);
        vipLight.Clear();
    }

    void DrawVip(Part p)
    {
        var (x, y) = win.RowAt(p.Index);
        var at = At(x, y);
        var ground = pics.Get(VipGround, p.Frame);
        DrawPicture(p.Layer, ground, at);
        vipLight.Clear();
        DrawPicture(vipLight, ground, at, add: true);
        DrawPicture(p.Layer, pics.Part(NearbyRow, "vip", Unnamed, VipFrame, Transform2D.Identity), at);
        foreach (var t in VipTexts) DrawText(p.Layer, t.Field, assets.Str(t.Key), at);
    }

    (PictureText Field, string Key)[] vipTexts;
    (PictureText Field, string Key)[] VipTexts => vipTexts ??= new[]
    {
        (Named(VipField(pics, VipFields[0]), VipFields[0]), "$s_buddy_vip_name"),
        (Named(VipField(pics, VipFields[1]), VipFields[1]), "$s_buddy_vip_desc"),
    };
    static NativePicture VipField(NativePictures pics, string name) => pics.Part(NearbyRow, name, (n, _) => n == name, VipFrame, Transform2D.Identity);

    RowLook LookOf(CommunityRow row) => win.Model.Tab switch
    {
        CommunityModel.Nearby => nearby,
        CommunityModel.Friends => row.Waiting ? waiting : row.Offline ? offline : online,
        CommunityModel.Requests => request,
        CommunityModel.Blocked => blocked,
        _ => homeBlocked,
    };

    void DrawRow(CommunityRow row, int index, int shown, Vector2 at)
    {
        var look = LookOf(row);
        DrawPicture(grounds, look.Under, at);
        if (row.Picture.Length > 0)
        {
            if (image(row.Picture) is { } picture)
            {
                // no colours for someone who is away or has not been answered yet
                var to = look.Away || win.Model.Tab == CommunityModel.Requests ? grayFaces : faces;
                RenderingServer.CanvasItemAddTextureRect(to.Id, new Rect2(at + PicturePlace.Position, PicturePlace.Size), picture.GetRid());
                to.Pages.Add(picture);
            }
            else if (IsDownload(row.Picture)) latePictures.Add(row.Picture);
        }
        DrawPicture(rows, look.Over, at);
        if (!row.Waiting && look.TodayMemo != null) DrawPicture(rows, look.NoteIcon, at);
        if (!row.Waiting && look.HomeIcon != null && row.Address.Length > 0) DrawPicture(rows, look.HomeIcon, at);
        if (row.New) DrawPicture(rows, look.New, at);
        Line(look.Name, row.Name, at, whole: true);
        Line(look.Info, row.Info, at);
        if (look.Panel != null) DrawPicture(rows, look.Panel, at);
        Line(look.TodayMemo, row.TodayMemo, at);
        Line(look.Address, row.Address, at);
        bool marks = win.Model.Tab is CommunityModel.Nearby or CommunityModel.Friends;
        if (marks) win.PlaceMarks(shown, Wide(look.Name, row.Name), Wide(look.Info, row.Info));
        if (LargeText && look.State != null)
            DrawTextWithin(rows, look.State, row.State, at + new Vector2(0, Math.Min(0, (float)win.VisitRect(false).Y - Foot(look.State))),
                Math.Min(look.State.Rect.Size.X - 4, look.State.Rect.End.X - 2 - (marks ? (float)win.HeadEnd(shown, row) + 4 : 0)));
        else Line(look.State, row.State, at);
        switch (win.Model.Tab)
        {
            case CommunityModel.Nearby or CommunityModel.Friends:
                if (look.Friend != null && win.ShowsFriend(row)) Mark(look, "m_iconBuddy", look.Friend, at + At(win.FriendRect(shown)));
                if (row.Party) Mark(look, "m_iconParty", look.Party, at + At(win.PartyRect(shown)));
                if (!row.Waiting) DrawTrophy(row, look.Away, at + At(win.TrophyRect(shown)));
                if (win.Model.CanVisit(index)) Button(CommunityPart.Visit, index, win.VisitRect(row.Waiting), "$s_buddy_homevisit", at, true);
                if (row.Waiting) Button(CommunityPart.Cancel, index, win.CancelRect, "$s_buddy_cancelbuddy", at, win.Model.CanAnswer(index));
                break;
            case CommunityModel.Requests:
                DrawWrapped(rows, messageText with { Rect = messageText.Rect.GrowSide(Side.Bottom, MessageRim) }, row.Message, at);
                Button(CommunityPart.Accept, index, win.AcceptRect, "$s_buddy_admit", at, win.Model.CanAnswer(index));
                Button(CommunityPart.Decline, index, win.DeclineRect, "$s_buddy_deny", at, win.Model.CanAnswer(index));
                break;
            default:
                DrawMemo(row, at);
                break;
        }
    }

    // the third line of a message ends a little under its field
    const float MessageRim = 6;

    /// <summary>A line of a row: one too long is cut at its field, a name shows whole.</summary>
    void Line(PictureText t, string s, Vector2 at, bool whole = false)
    {
        if (t != null) DrawText(rows, t, s, at, whole: whole, full: true);
    }

    /// <summary>Where a line of this field ends below, with the feet of its letters: a larger one would reach into the button under it.</summary>
    float Foot(PictureText t)
    {
        var style = StyleOf(t);
        return TextPainter.TextRect(t.Rect, t.Scale).Position.Y + assets.LineRatios(style.FontClass).Height * style.Size * t.Scale.Y;
    }

    /// <summary>How far a line goes, for what stands behind it. A larger text without room in its field is written smaller.</summary>
    double Wide(PictureText t, string s)
    {
        if (t == null) return 0;
        float full = TextWidth(t, s), drawn = DrawnWidth(t, s);
        return drawn < full ? FieldWidth(t, s) * drawn / full : FieldWidth(t, s);
    }

    /// <summary>A mark of the row's symbol at another place than the symbol has it.</summary>
    void Mark(RowLook look, string name, NativePicture mark, Vector2 at) =>
        DrawPicture(rows, mark, at - (pics.PlaceOf(look.Symbol, name) ?? Vector2.Zero));

    void DrawTrophy(CommunityRow row, bool away, Vector2 at)
    {
        DrawPicture(rows, pics.Get(Trophy, 0, Transform2D.Identity, away ? IconAway : 0), at);
        DrawText(rows, trophyText, "|       " + row.Trophy.ToString(System.Globalization.CultureInfo.InvariantCulture), at, whole: true);
    }

    void Button(CommunityPart part, int index, in ChatRect r, string label, Vector2 at, bool enabled)
    {
        int frame = enabled ? win.StateOf(part, index) * SmallStep : SmallDisabled;
        at += At(r);
        DrawPicture(rows, pics.Stretch(Small, (float)r.W, (float)r.H, "ground", Unnamed, frame), at);
        var t = Named(pics.Get(Small, frame), "textField");
        t = t with { Rect = new Rect2(t.Rect.Position, new Vector2((float)r.W - 2 * t.Rect.Position.X, t.Rect.Size.Y)) };
        DrawTextWithin(rows, LargeText ? Beside(t, 0, r.H) : t, assets.Str(label), at, t.Rect.Size.X - 4);
    }

    void DrawMemo(CommunityRow row, Vector2 at)
    {
        var r = win.MemoRect;
        if (row.Id == win.Model.Editing)
        {
            DrawPulse(box, boxLight, Memo, pics.TransformOf(BlockedRow, "m_inputMemo") ?? Transform2D.Identity, at);
            return;
        }
        int frame = win.Hover.Part == CommunityPart.Memo && win.Model.IndexOf(row.Id) == win.Hover.Index ? pics.State(Memo, "over").End : 0;
        DrawPicture(rows, pics.Stretch(Memo, (float)r.W, (float)r.H, "ground", Unnamed, frame), at + At(r));
        if (frame == 0) DrawText(rows, hintText, hintText.Initial, at);
        var t = Named(pics.Get(Memo, frame), "textField");
        var field = new Vector2((float)r.W - 2 * t.Rect.Position.X, t.Rect.Size.Y);
        DrawText(rows, t with { Rect = new Rect2(t.Rect.Position, field) }, row.Memo, at + At(r), full: true);
    }

    // ---- the trophies of the row under the mouse

    static readonly (string Label, string Value, string Key)[] TrophyLines =
    {
        ("m_combat", "m_combatValue", "$s_tooltip_trophy_combat"), ("m_adventure", "m_adventureValue", "$s_tooltip_trophy_adventure"), ("m_life", "m_lifeValue", "$s_tooltip_trophy_life"),
    };

    void DrawTrophies()
    {
        trophies.Clear();
        if (win.Hover.Part != CommunityPart.Trophy || win.Hover.Index >= win.Model.RowCount) return;
        if (win.Model.TrophiesOf?.Invoke(win.Model.Rows[win.Hover.Index].Id) is not { } counts) return;
        var picture = pics.Get(TrophyTip);
        int shown = win.Hover.Index - win.Scroll.First;
        var cup = win.TrophyRect(shown);
        var (x, y) = win.RowAt(shown);
        var at = At(x + cup.X, y + cup.Y + cup.H);
        // the labels are as long as the language has them: the values stand behind the longest
        float labels = 0, values = 0;
        Span<int> numbers = stackalloc int[] { counts.Combat, counts.Adventure, counts.Life };
        for (int i = 0; i < TrophyLines.Length; i++)
        {
            labels = Math.Max(labels, TextWidth(Named(picture, TrophyLines[i].Label), assets.Str(TrophyLines[i].Key)));
            values = Math.Max(values, TextWidth(Named(picture, TrophyLines[i].Value), Number(numbers[i])));
        }
        float wide = 41 + labels + 8 + values + 14;
        DrawPicture(trophies, pics.Fitted(TrophyTip, "m_panel", 0, new Vector2(Math.Max(wide, TipSize.X), TipSize.Y)), at);
        foreach (string icon in TrophyIcons) DrawPicture(trophies, Only(pics, TrophyTip, icon), at);
        for (int i = 0; i < TrophyLines.Length; i++)
        {
            DrawText(trophies, Named(picture, TrophyLines[i].Label), assets.Str(TrophyLines[i].Key), at, whole: true);
            var value = Named(picture, TrophyLines[i].Value);
            DrawText(trophies, value with { Rect = new Rect2(new Vector2(39 + labels + 8, value.Rect.Position.Y), value.Rect.Size) }, Number(numbers[i]), at, whole: true);
        }
    }

    static readonly string[] TrophyIcons = { "m_iconCombat", "m_iconAdventure", "m_iconLife" };
    static string Number(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    // ---- every frame

    // the caret and what the input method composes, and the pictures still on their way
    protected override bool Moves => win.Model.Editing != null || latePictures.Count > 0;

    protected override void Move(double delta)
    {
        field.Frame(delta);
        if (latePictures.Count == 0 || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        // one that never comes draws nothing again
        foreach (string name in latePictures)
            if (image(name) != null) { DrawRows(); return; }
    }
}
