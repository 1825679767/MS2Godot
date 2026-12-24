using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The quest journal drawn natively: the picture of <see cref="QuestWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>). Only
/// the rows that show have layers. The detail pane's content is drawn once for a quest and then moved as a whole under the pane's
/// edges, so scrolling it draws nothing again.
/// </summary>
public sealed partial class QuestCanvas : NativeWindowCanvas
{
    public const string Movie = "uiquestdialog";
    const string Dialog = "qd_dialog_body", Tab = "export_btn_tab", SubTab = "export_renderer_category", CheckBox = "export_checkbox", WhiteBox = "export_checkbox_white";
    // the movie has no search: the field of the other windows, from the movie all share
    const string SearchField = "export_input_text_for_rbtn", Magnifier = "export_btn_search", Cross = "export_btn_cancel_s";
    const double SearchFieldWidth = 90;
    const int PulseFrames = 80;
    const string QuestRow = QuestWindowState.QuestRow, ChapterRow = QuestWindowState.ChapterRow, ContinentRow = QuestWindowState.ContinentRow, RegionRow = QuestWindowState.RegionRow;
    const string State = QuestRow + "/m_stateIcon", Name_ = QuestRow + "/m_name", New = "quest_new_icon", Opener = ChapterRow + "/icon";
    const string Info = "qd_entity_info", Content = Info + "/m_container", Goals = Content + "/summary", Rewards = Content + "/reward", Ground = "bg", GoalLabel = "qd_label_condition";
    const string InfoBar = "qd_scroll_info", InfoUp = InfoBar + "/upArrow", InfoDown = InfoBar + "/downArrow", InfoThumb = InfoBar + "/thumb", Track = "track";
    const string Panel = Dialog + "/m_setting", Action = "export_btn_type_b", Slot = "export_slot_up", ListBar = "export_scroll";
    /// <summary>More buttons than a quest has at once, and the item slots of a quest (a further one is not drawn).</summary>
    const int MaxActions = 8, MaxSlots = 64;
    static readonly StringName NodeName = "QuestCanvas";

    readonly record struct Face(string Symbol, float Width, float Height, string Label = null);
    static Face FaceOf(QuestSpot button) => button switch
    {
        QuestSpot.Close => new("export_btn_exit", 26, 27),
        QuestSpot.WebGuide => new("export_btn_type_d_b", 70, 31, "$s_common_web_guide"),
        QuestSpot.Settings => new("qd_btn_setting", 28, 29),
        QuestSpot.SettingOk => new("export_btn_type_d_a", 70, 31, "$s_worldmap_setting_ok"),
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };

    readonly QuestWindow win;
    readonly Part[] buttons = new Part[3], tabs = new Part[4], subs = new Part[3], rows = new Part[QuestWindow.ShownRows], checks = new Part[QuestWindow.ShownRows];
    readonly Part[] boxes = new Part[QuestWindowState.Settings], actions = new Part[MaxActions];
    readonly DrawLayer[] actionLights = new DrawLayer[MaxActions];
    readonly List<DrawLayer> slots = new();
    readonly List<BagSlotLook> looks = new();
    DrawLayer back, light, lightSweep, front, paper, head, view, moved, content, detailTrack, filterText, search, searchAdd, nothing, settingText, panel;
    Part listUp, listDown, listThumb, detailUp, detailDown, detailThumb, filter, searchButton, ok;
    PictureText goalField;
    RewardPainter rewards;

    public QuestCanvas(QuestWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
        win.NameWidth = name => TextWidth(Named(pics.Get(Name_), "textField"), name);
        win.TextHeight = (story, html) => html.Length == 0 ? 0 : BlockOf(story ? StoryField : GoalField, html).Height;
        win.LinkAt = (text, x, y) => BlockOf(text < 0 ? StoryField : GoalField, text < 0 ? win.Story : win.Goals[text].Text).FieldLinkAt(x, y);
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    string StateOf(QuestHit hit, bool enabled = true) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string SelectedStateOf(QuestHit hit, bool enabled = true) => !enabled ? "selected_disabled" : win.Hover != hit ? "selected_up" : win.Pressed == hit ? "selected_down" : "selected_over";
    string StateOf(QuestHit hit, bool selected, bool enabled) => selected ? SelectedStateOf(hit, enabled) : StateOf(hit, enabled);
    /// <summary>A bar's thumb stays down while it is dragged away from.</summary>
    string ThumbState(QuestSpot thumb) => win.Pressed.Part == thumb ? "down" : win.Hover.Part == thumb ? "over" : "up";

    // ---- the pictures

    static readonly Func<string, string, bool> Unnamed = static (n, c) => n == null && c != Efc, All = static (_, _) => true;
    static NativePicture BackOf(NativePictures p) => p.Part(Dialog, "back", Unnamed, 0, Transform2D.Identity, null, int.MinValue, 1);
    static NativePicture FrontOf(NativePictures p) => p.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, 3);
    static NativePicture PaperOf(NativePictures p, string state) => p.Part(Dialog, "paper", All, p.FrameOf(Dialog + "/m_paper", state), Transform2D.Identity, "m_paper");
    static NativePicture RowFace(NativePictures p, string row, int frame) => p.Part(row, "face", static (n, _) => n is null or "m_bg", frame, Transform2D.Identity);
    static NativePicture RowTexts(NativePictures p, string row, int frame) => p.Part(row, "texts", static (n, _) => n is "textField" or "m_level" or "m_field" or "m_code", frame, Transform2D.Identity);
    static NativePicture TabFace(NativePictures p, int frame, Transform2D place) => p.Part(Tab, "tab", static (n, _) => n is null or "textField", frame, place);
    static NativePicture BlockHead(NativePictures p, string block) => p.Part(block, "head", Unnamed, 0, Transform2D.Identity);
    static NativePicture PanelBack(NativePictures p) => p.Part(Panel, "back", Unnamed, 0, Transform2D.Identity);
    static readonly Transform2D TabPlace = Scaled(QuestWindow.TabWidth / 72, 1), BoxPlace = Scaled(QuestWindow.BoxWidth / 120, 1),
        SearchPlace = Scaled(QuestWindow.SearchWidth / SearchFieldWidth, 1);
    static readonly Vector2 ListTrackSize = At(QuestWindow.ListBarWidth, QuestWindow.ListTrack);
    static readonly string[] PaperStates = { "normal", "progress", "complete" }, WindowTexts = { "textField", "m_properLevelTf", "m_progressOnlyTf", "m_settingTxt" };
    static readonly string[] HeadTexts = { "m_title", "m_standardLevel", "m_date", "m_mainquest" };

    /// <summary>Everything the window can show but the grounds of the detail pane's blocks, which are as high as their texts.</summary>
    public static void Ask(NativePictures p)
    {
        BackOf(p); FrontOf(p); PanelBack(p); BlockHead(p, Goals); BlockHead(p, Rewards);
        AskTitleLight(p);
        foreach (string s in PaperStates) PaperOf(p, s);
        for (var b = QuestSpot.Close; b <= QuestSpot.Settings; b++) Rests(p, FaceOf(b).Symbol);
        Rests(p, FaceOf(QuestSpot.SettingOk).Symbol);
        var guide = Scaled(52 / 70.0, 29 / 31.0);
        Rests(p, FaceOf(QuestSpot.WebGuide).Symbol, f => p.Get(FaceOf(QuestSpot.WebGuide).Symbol, f, guide));
        Rests(p, Tab, f => { TabFace(p, f, TabPlace); TabFace(p, f, Transform2D.Identity); });
        Rests(p, WhiteBox, f => { p.Get(WhiteBox, f); p.Get(WhiteBox, f, BoxPlace); });
        Rests(p, SearchField, f => p.Get(SearchField, f, SearchPlace));
        p.Get(SearchField);
        foreach (string s in new[] { Magnifier, Cross, SubTab, CheckBox, Up, Down, Thumb, InfoUp, InfoDown, InfoThumb, Action }) Rests(p, s);
        foreach (string s in new[] { QuestRow, ChapterRow, ContinentRow, RegionRow }) Rests(p, s, f => { RowFace(p, s, f); if (s != QuestRow) RowTexts(p, s, f); });
        foreach (string s in new[] { State, Opener }) foreach (int f in p.Timeline(s).Labels.Values) p.Get(s, f);
        foreach (string s in new[] { Name_, GoalLabel, Slot, New, "export_label_title" }) p.Get(s);
        foreach (string s in WindowTexts) Only(p, Dialog, s);
        foreach (string s in HeadTexts) Only(p, Info, s);
        Only(p, Content, "story");
        p.Fitted(ListBar, Track, 0, ListTrackSize);
        foreach (double view in new[] { QuestWindow.ActiveView, QuestWindow.WholeView }) p.Fitted(InfoBar, Track, 0, InfoTrackSize(view));
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        RewardPainter.Ask(p);
    }

    static Vector2 InfoTrackSize(double view) => At(QuestWindow.DetailBarWidth, view - 2 * QuestWindow.DetailArrow);

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    PictureText Field(string symbol, string child) => Named(Only(pics, symbol, child), child);
    PictureText StoryField => Field(Content, "story");
    /// <summary>A goal's field breaks its lines in this window.</summary>
    PictureText GoalField => goalField ??= Named(pics.Get(GoalLabel), "textField") is var t ? t with { Style = t.Style.Wrapped() } : null;

    static PictureText Within(PictureText t, double x, double y, double width) => t with { Rect = new Rect2(At(x, y), new Vector2((float)width, t.Rect.Size.Y)) };

    // ---- layers, from the back to the front

    protected override void Make()
    {
        rewards = new RewardPainter(this);
        back = NewLayer();
        light = NewLayer();
        lightSweep = NewLayer(true);
        front = NewLayer();
        paper = NewLayer();
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(Tab, i, DrawTab);
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(QuestRow, i, DrawRow);
        nothing = NewLayer();
        for (int i = 0; i < checks.Length; i++)
            checks[i] = NewPart(CheckBox, i, static p => { });
        foreach (var c in checks) c.Draw = p => DrawPicture(p.Layer, pics.Get(CheckBox, p.Frame), At(QuestWindow.ListX + QuestWindow.CheckX, QuestWindow.ListY + p.Index * QuestWindow.RowHeight + QuestWindow.CheckY));
        listUp = NewPart(Up, 0, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(QuestWindow.ListBarX, QuestWindow.ListBarY)));
        listDown = NewPart(Down, 0, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(QuestWindow.ListBarX, QuestWindow.ListBarY + QuestWindow.ListArrow + QuestWindow.ListTrack)));
        listThumb = NewPart(Thumb, 0, p => DrawPicture(p.Layer, pics.Get(Thumb, p.Frame, Scaled(1, win.List.ThumbHeight / 25)), At(QuestWindow.ListBarX, win.List.ThumbY)));
        head = NewLayer();
        view = NewLayer();
        moved = NewLayer(false, view);
        content = NewLayer(false, moved);
        // the slots are made when a quest has them, over the content and under their light
        slotsUnder = NewLayer(false, moved);
        MakeGlow(moved);
        detailTrack = NewLayer();
        detailUp = NewPart(InfoUp, 0, p => DrawPicture(p.Layer, pics.Get(InfoUp, p.Frame), At(QuestWindow.DetailBarX, QuestWindow.ViewY)));
        detailDown = NewPart(InfoDown, 0, p => DrawPicture(p.Layer, pics.Get(InfoDown, p.Frame), At(QuestWindow.DetailBarX, QuestWindow.ViewY + win.View - QuestWindow.DetailArrow)));
        detailThumb = NewPart(InfoThumb, 0, p => DrawPicture(p.Layer, pics.Get(InfoThumb, p.Frame, Scaled(1, win.Content.ThumbHeight / 22)), At(QuestWindow.DetailBarX, win.Content.ThumbY)));
        for (int i = 0; i < actions.Length; i++)
        {
            actions[i] = NewPart(Action, i, DrawAction);
            actionLights[i] = NewLayer(true);
        }
        for (int i = 0; i < subs.Length; i++) subs[i] = NewPart(SubTab, i, DrawSubTab);
        filterText = NewLayer();
        filter = NewPart(CheckBox, 0, p => DrawPicture(p.Layer, pics.Get(CheckBox, p.Frame), At(QuestWindow.FilterX, QuestWindow.FilterY)));
        search = NewLayer();
        searchAdd = NewLayer(true);
        searchButton = NewPart(Magnifier, 0, p => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), SearchButtonAt(p.Symbol)));
        settingText = NewLayer();
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(FaceOf(QuestSpot.Close + i).Symbol, (int)QuestSpot.Close + i, DrawButton);
        panel = NewLayer();
        for (int i = 0; i < boxes.Length; i++) boxes[i] = NewPart(WhiteBox, i, DrawBox);
        ok = NewPart(FaceOf(QuestSpot.SettingOk).Symbol, (int)QuestSpot.SettingOk, DrawButton);
    }

    DrawLayer slotsUnder;

    protected override void Fill()
    {
        var d = win.TakeDirty();
        uint changed = win.TakeRows();
        if (!Filled) DrawTitleLight(light, lightSweep);
        if ((d & QuestDirty.Back) != 0) DrawBack();
        if ((d & QuestDirty.Paper) != 0) DrawPaper();
        if ((d & QuestDirty.Tabs) != 0) DrawTabs();
        if ((d & QuestDirty.SubTabs) != 0) DrawSubTabs();
        if ((d & QuestDirty.Filter) != 0) DrawFilter();
        if ((d & QuestDirty.Search) != 0) DrawSearch();
        if (changed != 0) DrawRows(changed);
        if ((d & QuestDirty.ListBar) != 0) { DrawListBar(); DrawNothing(); }
        if ((d & QuestDirty.Head) != 0) DrawHead();
        if ((d & QuestDirty.Detail) != 0) DrawDetail();
        if ((d & (QuestDirty.Detail | QuestDirty.DetailPlace)) != 0) PlaceDetail();
        if ((d & QuestDirty.Actions) != 0) DrawActions();
        if ((d & QuestDirty.Buttons) != 0) DrawButtons();
        if ((d & QuestDirty.Panel) != 0) DrawPanel();
        if ((d & (QuestDirty.Detail | QuestDirty.Motion)) != 0) ShowHover();
    }

    // ---- the frame

    void DrawBack()
    {
        back.Clear(); front.Clear(); settingText.Clear();
        DrawPicture(back, BackOf(pics), Vector2.Zero);
        DrawPicture(front, FrontOf(pics), Vector2.Zero);
        DrawPicture(front, pics.Fitted(ListBar, Track, 0, ListTrackSize), At(QuestWindow.ListBarX, QuestWindow.ListBarY + QuestWindow.ListArrow));
        var title = Named(pics.Get("export_label_title"), "textField");
        DrawText(front, title, assets.Str("$s_quest_information"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
        DrawText(front, Field(Dialog, "textField"), assets.Str("$s_quest_alramadd_quest_max"), Vector2.Zero);
        DrawText(settingText, Field(Dialog, "m_settingTxt"), assets.Str("$s_quest_setting"), Vector2.Zero);
    }

    void DrawPaper()
    {
        paper.Clear();
        // the list of what can be started has a paper of its own; the others share the third
        var pic = PaperOf(pics, !win.Hint ? "normal" : win.SubTab == 0 ? "progress" : "complete");
        DrawPicture(paper, pic, Vector2.Zero);
        if (win.Hint && pic.Texts.Count > 0) DrawWrapped(paper, pic.Texts[0], assets.Str(win.HintText), Vector2.Zero);
    }

    void DrawButtons()
    {
        for (int i = 0; i < buttons.Length; i++)
        {
            var b = QuestSpot.Close + i;
            if (b == QuestSpot.WebGuide && !win.Guide) Hide(buttons[i]); else Show(buttons[i], StateOf(new QuestHit(b)));
        }
    }

    void DrawButton(Part p)
    {
        var face = FaceOf((QuestSpot)p.Index);
        var (x, y, w, h) = QuestWindow.Box((QuestSpot)p.Index);
        DrawPicture(p.Layer, pics.Get(face.Symbol, p.Frame, w == face.Width && h == face.Height ? Transform2D.Identity : Scaled(w / face.Width, h / face.Height)), At(x, y));
        // a stretched button's text is not stretched
        if (face.Label != null) DrawFitted(p.Layer, Within(Named(pics.Get(face.Symbol, p.Frame), "textField"), 1, 5, w - 2), assets.Str(face.Label), At(x, y), (float)w - 6);
    }

    void DrawTabs()
    {
        for (int i = 0; i < tabs.Length; i++)
            if (i >= win.Tabs) Hide(tabs[i]); else Show(tabs[i], StateOf(new QuestHit(QuestSpot.Tab, i), i == win.Tab, true));
    }

    void DrawTab(Part p)
    {
        var at = At(QuestWindow.TabX + p.Index * QuestWindow.TabStep, QuestWindow.TabY);
        DrawPicture(p.Layer, TabFace(pics, p.Frame, TabPlace), at);
        var t = Named(TabFace(pics, p.Frame, Transform2D.Identity), "textField");
        DrawFitted(p.Layer, Within(t, 1, t.Rect.Position.Y, QuestWindow.TabWidth - 2), assets.Str(QuestWindowState.TabLabel(p.Index)), at, (float)QuestWindow.TabWidth - 6);
    }

    void DrawSubTabs()
    {
        for (int i = 0; i < subs.Length; i++)
            if (i >= win.SubTabs) Hide(subs[i]); else Show(subs[i], StateOf(new QuestHit(QuestSpot.SubTab, i), i == win.SubTab, true));
    }

    const float SubTabRoom = 130;

    void DrawSubTab(Part p)
    {
        var at = At(QuestWindow.SubX, QuestWindow.SubY + p.Index * QuestWindow.SubStep);
        var pic = pics.Get(SubTab, p.Frame);
        DrawPicture(p.Layer, pic, at);
        var t = Named(pic, "textField");
        t = t with { Rect = new Rect2(t.Rect.Position.X, t.Rect.Position.Y, 134, 30) };
        // all lists' names are as large as the widest of them can be
        float width = TextWidth(t, assets.Str(win.SubTabLabel(p.Index))), widest = SubTabRoom;
        for (int i = 0; i < win.SubTabs; i++) widest = Math.Max(widest, TextWidth(t, assets.Str(win.SubTabLabel(i))));
        DrawTextWithin(p.Layer, t, assets.Str(win.SubTabLabel(p.Index)), at, widest > SubTabRoom ? SubTabRoom * width / widest : SubTabRoom, null, true);
    }

    void DrawFilter()
    {
        filterText.Clear();
        var t = Beside(Field(Dialog, win.ProgressOnlyShown ? "m_progressOnlyTf" : "m_properLevelTf"), QuestWindow.FilterY, QuestWindow.FilterSize);
        // the search stands left of it
        t = Within(t, QuestWindow.FilterTextX, t.Rect.Position.Y, QuestWindow.FilterTextEnd - QuestWindow.FilterTextX);
        string label = assets.Str(win.FilterLabel);
        // one made smaller for its room stands halfway down the box beside it
        if (TextWidth(t, label) > t.Rect.Size.X - 4) t = t with { Rect = new Rect2(t.Rect.Position.X, (float)QuestWindow.FilterY, t.Rect.Size.X, (float)QuestWindow.FilterSize) };
        DrawFitted(filterText, t, label, Vector2.Zero, t.Rect.Size.X - 4);
        Show(filter, StateOf(new QuestHit(QuestSpot.Filter), win.FilterOn, win.FilterEnabled));
    }

    // ---- the search

    static readonly Vector2 SearchCorner = At(QuestWindow.SearchX, QuestWindow.SearchY);
    static readonly Color SearchHintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    /// <summary>The cross is smaller than the magnifier and stands in its middle.</summary>
    Vector2 SearchButtonAt(string symbol) => At(QuestWindow.SearchButtonX, QuestWindow.SearchButtonY)
        + (symbol == Magnifier ? Vector2.Zero : ((At(QuestWindow.SearchButtonWidth, QuestWindow.SearchButtonHeight) - pics.Get(symbol).Bounds.Size) / 2).Round());

    void DrawSearch()
    {
        search.Clear(); searchAdd.Clear();
        if (win.SearchFocused)
        {
            // the renderer plays the light's frames, nothing is drawn again for them
            int frame = pics.State(SearchField, "focused").End;
            for (int f = 0; f < PulseFrames; f++)
            {
                var pic = pics.Get(SearchField, frame, SearchPlace, f);
                RenderingServer.CanvasItemAddAnimationSlice(search.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(search.Id, SearchCorner, Colors.White);
                if (!pic.HasAdd) continue;
                RenderingServer.CanvasItemAddAnimationSlice(searchAdd.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(searchAdd.Id, SearchCorner, Colors.White, true);
            }
        }
        else
        {
            DrawPicture(search, pics.Get(SearchField, pics.State(SearchField, win.Hover.Part == QuestSpot.Search ? "over" : "default").End, SearchPlace), SearchCorner);
            // the hint begins where a typed text does
            if (win.SearchText.Length == 0)
            {
                var t = Named(pics.Get(SearchField), "textField");
                float left = t.Rect.Position.X, room = (float)(QuestWindow.SearchButtonX - QuestWindow.SearchX) - left;
                DrawTextWithin(search, t with { Rect = new Rect2(t.Rect.Position, new Vector2(room, t.Rect.Size.Y)) }, assets.Str(QuestWindowState.SearchHint), SearchCorner, room - 4, SearchHintColor, true);
            }
        }
        string symbol = win.SearchText.Length > 0 ? Cross : Magnifier;
        if (searchButton.Symbol != symbol) (searchButton.Symbol, searchButton.State) = (symbol, null);
        Show(searchButton, StateOf(new QuestHit(QuestSpot.SearchButton)));
    }

    // ---- the list

    void DrawRows(uint changed)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            if ((changed & 1u << i) == 0) continue;
            int row = win.List.First + i;
            var part = rows[i];
            if (row >= win.RowCount) { Hide(part); Hide(checks[i]); continue; }
            var n = win.Row(row);
            if (part.Symbol != n.Renderer) { part.Symbol = n.Renderer; part.State = null; }
            var hit = new QuestHit(QuestSpot.Row, row);
            // the row is lit under its box too
            if (win.Hover == new QuestHit(QuestSpot.Check, row)) hit = win.Hover;
            Show(part, row == win.Selected ? SelectedStateOf(hit) : StateOf(hit));
            if (QuestWindowState.HasCheck(n)) Show(checks[i], StateOf(new QuestHit(QuestSpot.Check, row), QuestWindowState.Checked(n), QuestWindowState.CanCheck(n)));
            else Hide(checks[i]);
        }
    }

    /// <summary>From the end of a new quest's name to its mark.</summary>
    const float NewGap = 8;

    void DrawRow(Part p)
    {
        int row = win.List.First + p.Index;
        if (row >= win.RowCount) return;
        var n = win.Row(row);
        var at = At(QuestWindow.ListX, QuestWindow.ListY + p.Index * QuestWindow.RowHeight);
        var l = p.Layer;
        DrawPicture(l, RowFace(pics, p.Symbol, p.Frame), at);
        var texts = p.Symbol == QuestRow ? null : RowTexts(pics, p.Symbol, p.Frame);   // a quest's name is a symbol of its own
        switch (p.Symbol)
        {
            case QuestRow:
                var name = Named(pics.Get(Name_), "textField");
                var nameAt = pics.PlaceOf(QuestRow, "m_name") ?? default;
                float end = (float)QuestWindow.RowWidth;
                if (QuestWindowState.StateOf(n) is { Length: > 0 } state && pics.Timeline(State).Labels.TryGetValue(state, out int frame))
                {
                    var stateAt = pics.PlaceOf(QuestRow, "m_stateIcon") ?? default;
                    var sign = pics.Get(State, frame);
                    DrawPicture(l, sign, at + stateAt);
                    if (sign.Bounds.Size.X > 0) end = stateAt.X + sign.Bounds.Position.X;     // some states have none
                }
                if (!QuestWindowState.HasNew(n)) { DrawText(l, name, n.Label, at + nameAt); break; }
                // the mark stands after the name, which leaves it the room before the state's sign
                var mark = pics.Get(New);
                var newAt = pics.PlaceOf(QuestRow, "m_new") ?? default;
                float left = nameAt.X + name.Rect.Position.X, room = end - left - 4 - 2 * NewGap - mark.Bounds.Size.X;
                if (name.Rect.Size.X - 4 > room) name = name with { Rect = new Rect2(name.Rect.Position, new Vector2(room + 4, name.Rect.Size.Y)) };
                float width = DrawText(l, name, n.Label, at + nameAt);
                DrawPicture(l, mark, at + new Vector2(left + 2 + width + NewGap - mark.Bounds.Position.X, newAt.Y));
                break;
            case ChapterRow:
                // the texts and the sign go down together with the pressed row
                float down = texts.Texts[0].Rect.Position.Y - RowTexts(pics, ChapterRow, 0).Texts[0].Rect.Position.Y;
                DrawPicture(l, pics.Get(Opener, pics.FrameOf(Opener, win.Opened(n) ? "collapse" : "expand")), at + (pics.PlaceOf(ChapterRow, "icon") ?? default) + new Vector2(0, down));
                DrawText(l, Named(texts, "textField"), n.Label, at);
                DrawText(l, Named(texts, "m_level"), n.Level, at);
                break;
            case ContinentRow:
                DrawText(l, Named(texts, "textField"), n.Label, at);
                break;
            case RegionRow:
                DrawText(l, Named(texts, "m_field"), n.Field, at);
                DrawText(l, Named(texts, "m_code"), n.Code, at);
                break;
        }
    }

    void DrawListBar()
    {
        var bar = win.List;
        Show(listUp, StateOf(new QuestHit(QuestSpot.ListUp), bar.First > 0));
        Show(listDown, StateOf(new QuestHit(QuestSpot.ListDown), bar.First < bar.Last));
        if (bar.Last == 0) Hide(listThumb); else Show(listThumb, ThumbState(QuestSpot.ListThumb));
    }

    /// <summary>In the first row's place, in the middle, when the search finds nothing.</summary>
    void DrawNothing()
    {
        nothing.Clear();
        if (!win.NothingFound) return;
        var name = Beside(Named(pics.Get(Name_), "textField"), QuestWindow.ListY, QuestWindow.RowHeight);
        string s = assets.Str(QuestWindowState.NothingFoundText);
        float room = (float)QuestWindow.RowWidth - 8, width = Math.Min(room, TextWidth(name, s) + 4);
        DrawFitted(nothing, Within(name, QuestWindow.ListX + (QuestWindow.RowWidth - width) / 2, name.Rect.Position.Y, width), s, Vector2.Zero, room - 4);
    }

    // ---- the shown quest

    void DrawHead()
    {
        head.Clear();
        var at = At(QuestWindow.HeadX, QuestWindow.HeadY);
        if (win.Main) DrawPicture(head, Only(pics, Info, "m_mainquest"), at);
        if (win.Id == 0) return;
        var title = Field(Info, "m_title");
        DrawFitted(head, title, win.Title.TrimEnd(), at, title.Rect.Size.X - 4);   // spaces after a name do not count for its middle
        DrawText(head, Field(Info, "m_standardLevel"), win.Level, at);
        DrawText(head, Field(Info, "m_date"), win.Date, at);
    }

    int SlotOf(QuestHit h) => h.Part switch { QuestSpot.Goal => h.Index, QuestSpot.Reward => win.Goals.Count + h.Index, _ => -1 };
    QuestHit HitOf(int slot) => slot < win.Goals.Count ? new(QuestSpot.Goal, slot) : new(QuestSpot.Reward, slot - win.Goals.Count);
    int SlotCount => win.Id == 0 ? 0 : Math.Min(MaxSlots, win.Goals.Count + win.Rewards.Slots.Count);

    /// <summary>A slot's corner in the content.</summary>
    Vector2 SlotAt(int slot)
    {
        var (x, y) = win.SlotPlace(HitOf(slot));
        return At(x - QuestWindow.ContentX, y - QuestWindow.ContentY + win.Content.First);
    }

    void DrawDetail()
    {
        content.Clear();
        int count = SlotCount;
        while (slots.Count < count) { slots.Add(NewLayer(false, slotsUnder)); looks.Add(new BagSlotLook()); }
        for (int i = 0; i < slots.Count; i++) if (i >= count || win.Binding(HitOf(i)) is not { Length: > 0 }) slots[i].Clear();
        if (win.Id == 0) return;
        var screen = GetGlobalTransformWithCanvas();
        float top = (screen * At(0, QuestWindow.ContentY - win.Content.First)).Y;
        if (win.Story.Length > 0) DrawBlock(content, StoryField, BlockOf(StoryField, win.Story), Vector2.Zero, top);
        if (win.GoalsY >= 0)
        {
            DrawBlockGround(Goals, "$s_quest_condition", win.GoalsY, win.GoalsGround);
            var (x, y) = win.GoalsCorner;
            for (int i = 0; i < win.Goals.Count; i++)
                if (win.Goals[i].Text.Length > 0) DrawBlock(content, GoalField, BlockOf(GoalField, win.Goals[i].Text), At(x, y + win.GoalPlace(i).Y), top);
        }
        if (win.RewardsY >= 0)
        {
            DrawBlockGround(Rewards, "$s_quest_reward", win.RewardsY, win.RewardsGround);
            var (x, y) = win.RewardsCorner;
            rewards.Draw(content, win.Rewards, At(x, y));
        }
        for (int i = 0; i < count; i++)
        {
            if (win.Binding(HitOf(i)) is not { Length: > 0 } binding) continue;
            var at = SlotAt(i);
            DrawPicture(content, pics.Get(Slot), at);
            RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, at));
            win.ReadSlot(binding, looks[i]);
            DrawSlot(i);
        }
    }

    void DrawBlockGround(string block, string label, double y, double height)
    {
        var at = At(QuestWindow.BlockX, y);
        DrawPicture(content, pics.Stretch(block + "/" + Ground, (float)QuestWindow.BlockWidth, (float)height), at + (pics.PlaceOf(block, Ground) ?? default));
        var pic = BlockHead(pics, block);
        DrawPicture(content, pic, at);
        if (pic.Texts.Count > 0) DrawText(content, pic.Texts[0], assets.Str(label), at);
    }

    protected override void DrawSlot(int shown) => DrawSlotLook(slots[shown], shown, looks[shown], false);
    protected override BagSlotLook ShownLook(int shown) => shown < SlotCount ? looks[shown] : null;

    /// <summary>The pane's edges, how far its content is scrolled, and its bar.</summary>
    void PlaceDetail()
    {
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, new Rect2(At(QuestWindow.ViewX, QuestWindow.ViewY), At(QuestWindow.ViewWidth, win.View)));
        RenderingServer.CanvasItemSetClip(view.Id, true);
        RenderingServer.CanvasItemSetTransform(moved.Id, new Transform2D(0, At(QuestWindow.ContentX, QuestWindow.ContentY - win.Content.First)));
        detailTrack.Clear();
        var bar = win.Content;
        DrawPicture(detailTrack, pics.Fitted(InfoBar, Track, 0, InfoTrackSize(win.View)), At(QuestWindow.DetailBarX, QuestWindow.ViewY + QuestWindow.DetailArrow));
        Show(detailUp, StateOf(new QuestHit(QuestSpot.DetailUp), bar.First > 0));
        Show(detailDown, StateOf(new QuestHit(QuestSpot.DetailDown), bar.First < bar.Last));
        if (bar.Last == 0) Hide(detailThumb); else Show(detailThumb, ThumbState(QuestSpot.DetailThumb));
    }

    void DrawActions()
    {
        for (int i = 0; i < actions.Length; i++)
        {
            actionLights[i].Clear();
            if (win.Id == 0 || i >= win.Actions.Count) Hide(actions[i]); else Show(actions[i], StateOf(new QuestHit(QuestSpot.Action, i)));
        }
    }

    void DrawAction(Part p)
    {
        if (p.Index >= win.Actions.Count) return;
        var at = At(win.ActionX(p.Index), QuestWindow.ActionY);
        var pic = pics.Get(Action, p.Frame);
        DrawPicture(p.Layer, pic, at);
        actionLights[p.Index].Clear();
        if (pic.HasAdd) DrawPicture(actionLights[p.Index], pic, at, true);
        var t = Named(pic, "textField");
        DrawFitted(p.Layer, t, assets.Str(win.Actions[p.Index].Label), at, t.Rect.Size.X - 4);
    }

    /// <summary>A one-line text at its own place, or smaller and in the middle of its field when it is wider than its room.</summary>
    void DrawFitted(DrawLayer l, PictureText t, string s, Vector2 at, float room) => DrawTextWithin(l, t, s, at, room, middle: TextWidth(t, s) > room);

    /// <summary>The links of the shown quest's story, each with the middle of its first char from the story's corner.</summary>
    public List<(string Url, Vector2 At)> StoryLinks() => win.Id == 0 || win.Story.Length == 0 ? new() : BlockOf(StoryField, win.Story).LinkPoints();

    void ShowHover()
    {
        int slot = SlotOf(win.Hover);
        GlowOn(slot, slot < 0 ? default : SlotAt(slot));
    }

    // ---- the indicator options

    void DrawPanel()
    {
        panel.Clear();
        if (!win.SettingsOpen)
        {
            foreach (var b in boxes) Hide(b);
            Hide(ok);
            return;
        }
        DrawPicture(panel, PanelBack(pics), At(QuestWindow.PanelX, QuestWindow.PanelY));
        for (int i = 0; i < boxes.Length; i++) Show(boxes[i], StateOf(new QuestHit(QuestSpot.SettingBox, i), win.Setting(i), true));
        Show(ok, StateOf(new QuestHit(QuestSpot.SettingOk)));
    }

    void DrawBox(Part p)
    {
        var at = At(QuestWindow.BoxX, QuestWindow.BoxY + QuestWindow.BoxInset + p.Index * QuestWindow.BoxStep);
        DrawPicture(p.Layer, pics.Get(WhiteBox, p.Frame, BoxPlace), at);
        var t = BoxText(p.Frame);
        var block = BlockOf(t, assets.Str(QuestWindowState.SettingLabel(p.Index)));
        float size = BoxTextSize(t);
        DrawBlock(p.Layer, t, block, at - new Vector2(0, block.Lower(StyleOf(t)) * size), size: size);
    }

    PictureText BoxText(int frame) => Beside(Within(Named(pics.Get(WhiteBox, frame), "textField"), 29, 1, QuestWindow.BoxWidth - 29), 0, QuestWindow.CheckSize);

    /// <summary>The size all options are drawn at: less than the full one when the widest has no room in the panel.</summary>
    float BoxTextSize(PictureText t)
    {
        float widest = 1;
        for (int i = 0; i < QuestWindowState.Settings; i++) widest = Math.Max(widest, BlockOf(t, assets.Str(QuestWindowState.SettingLabel(i))).Width);
        return Math.Min(1, (t.Rect.Size.X - 4) / widest);
    }
}
