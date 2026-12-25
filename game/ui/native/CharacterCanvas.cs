using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The character window drawn natively: the picture of <see cref="CharacterWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// Another player's window is the same one.
/// The member "itemBothEquip" of a slot changes nothing here: the original window shows the same slot with and without it.
/// </summary>
public sealed partial class CharacterCanvas : NativeWindowCanvas
{
    public const string Movie = "uimyinfodialog";
    const string Dialog = "myinfo_dialog_body", Tab = "export_btn_tab", Row = "export_renderer_dropdown", List = "export_scrollinglist_black";
    const string Title = "myinfo_dropdown_title", Insignia = "myinfo_button_symbol", Wedding = "myinfo_icon_wedding", Jobs = "export_job_icon_myinfo";
    const string Score = "myinfo_label_stat_simple", Point = "myinfo_stat_point", Plus = "myinfo_button_statpoint_plus", Left = "myinfo_stat_remain_point";
    const string Stat = "myinfo_label_stat", StatBox = "uimyinfodialog_statlabelcontainer", Bar = "myinfo_scrollbar", BarThumb = "myinfo_thumb";
    const string Config = "myinfo_button_config", GuildLabel = "myinfo_label_guild", HomeLabel = "myinfo_label_address";
    const string Ground = "UIMyInfoDialog_slotbg_", NoInsignia = "nametag_small_mark_disabled";
    static readonly StringName NodeName = "CharacterCanvas";

    /// <summary>What a button of the window looks like: its symbol, the size that has in the library and the field of its text
    /// (from the button's edges; none for a picture only).</summary>
    readonly record struct Face(string Symbol, float Width, float Height, string Label = null);

    static Face FaceOf(CharacterSpot button) => button switch
    {
        CharacterSpot.Close => new("export_btn_exit", 26, 27),
        CharacterSpot.WebGuide => new("export_btn_type_d_b", 70, 31, "$s_common_web_guide"),   // the movie's m_webGuideButton.label
        CharacterSpot.Screenshot => new("export_btn_type_d", 52, 29),
        CharacterSpot.Picture => new("myinfo_button_profile", 52, 29),
        CharacterSpot.Motto => new("myinfo_button_todaymemo", 52, 29),
        CharacterSpot.Symbol => new(Insignia, 150, 40),
        CharacterSpot.News => new("myinfo_button_mynews", 28, 28),
        CharacterSpot.Wedding => new(Wedding, 43, 31),
        CharacterSpot.Closet => new("uimyinfodialog_btn_closet", 28, 29),
        CharacterSpot.Detail => new("myinfo_button_detail", 120, 31),
        CharacterSpot.Reset => new("export_btn_type_d_a", 70, 31, "$s_myInfo_reset_statpoint"),
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };

    /// <summary>For the checks: the text key of a button that has a fixed text.</summary>
    internal static string LabelKey(CharacterSpot button) => FaceOf(button).Label;

    readonly CharacterWindowHost host;
    readonly CharacterWindow win;
    readonly Func<Texture2D> avatarPicture;
    readonly Part[] buttons = new Part[CharacterWindow.ButtonCount], tabs = new Part[CharacterWindow.MaxTabs];
    readonly Part[] configs = new Part[CharacterWindow.MaxSlots], plus = new Part[CharacterWindow.PointRows], rows = new Part[5];
    readonly DrawLayer[] slots = new DrawLayer[CharacterWindow.MaxSlots];
    readonly DrawLayer[] litGrounds = new DrawLayer[2], litLights = new DrawLayer[2];
    readonly int[] lit = { -1, -1 };
    int litFrame = -1;
    double litTime;
    DrawLayer back, avatar, hints, grounds, clocks, period, points, scores, lightStill, lightSweep, front, picture, line, profile, stats, statTrack, list;
    Part title, statThumb, listUp, listDown, listThumb;
    bool pictureLate;
    double pictureWait;

    /// <param name="avatarPicture">The picture of the figure, null while there is none.</param>
    public CharacterCanvas(CharacterWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Func<Texture2D> avatarPicture,
        Action<string> missing) : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win, this.avatarPicture) = (host, host.Window, avatarPicture);
        Name = NodeName;
        win.TextWidth = WidthOf;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    string StateOf(CharacterHit hit, bool enabled) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string SelectedStateOf(CharacterHit hit) => win.Hover != hit ? "selected_up" : win.Pressed == hit ? "selected_down" : "selected_over";
    string StateOf(CharacterSpot part) => win.Pressed.Part == part ? "down" : win.Hover.Part == part ? "over" : "up";

    // ---- the pictures

    static readonly Func<string, string, bool> Decoration = static (n, c) => n == null && c != Efc;
    static NativePicture BackOf(NativePictures p, bool wide) => p.Part(Dialog, "back", Decoration, wide ? 10 : 0, Transform2D.Identity, null, int.MinValue, 461);
    static NativePicture FrontOf(NativePictures p) => p.Part(Dialog, "front", Decoration, 0, Transform2D.Identity, null, 463, 475);
    static NativePicture LineOf(NativePictures p) => p.Part(Dialog, "line", Decoration, 0, Transform2D.Identity, null, 476, 510);
    static NativePicture TitleFace(NativePictures p, int frame, Transform2D place) => p.Part(Title, "bar", static (_, _) => true, frame, place, null, int.MinValue, 1);
    static NativePicture TitleArrow(NativePictures p, int frame) => p.Part(Title, "arrow", static (n, _) => n == null, frame, Transform2D.Identity, null, 2);
    static NativePicture TabFace(NativePictures p, int frame, Transform2D place) => p.Part(Tab, "tab", static (n, _) => n == null || n == "textField", frame, place);
    static NativePicture Mark(NativePictures p, string mark, bool off) => p.Get(mark, p.State(mark, off ? "disabled" : "normal").End);
    static NativePicture InsigniaFace(NativePictures p, int frame, Transform2D place) => p.Part(Insignia, "face", static (n, _) => n != "m_icon", frame, place);
    static NativePicture Hints(NativePictures p) => p.Part(Dialog, "hints", static (n, _) => n is "m_mouseBg" or "m_mouseRClick" or "m_mouseWheel", 0, Transform2D.Identity);
    static readonly Transform2D TabPlace = Scaled(CharacterWindow.TabWidth / 72, 1);

    /// <summary>The buttons drawn at another size than their symbol's, for <see cref="Ask"/>. Those as wide as their text are made
    /// at the first open.</summary>
    static readonly (CharacterSpot Button, double Width, double Height)[] Sized =
    {
        (CharacterSpot.WebGuide, 52, 29), (CharacterSpot.Screenshot, 200, 29), (CharacterSpot.Picture, 104, 29), (CharacterSpot.Motto, 104, 29), (CharacterSpot.Reset, 140, 31),
    };
    /// <summary>The window's own labels and marks drawn one by one, where they stand in it.</summary>
    static readonly string[] OwnParts = { "textField", "m_name", "m_trophyIcon", "m_trophyPoint", "m_job", "m_level", "m_adventureLevelIcon", "m_adventureLevel" };
    /// <summary>Everything the window can show, prepared before it is first opened.</summary>
    public static void Ask(NativePictures p)
    {
        BackOf(p, false); BackOf(p, true); FrontOf(p); LineOf(p); Hints(p);
        AskTitleLight(p);
        for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
            if (b != CharacterSpot.Wedding) Rests(p, FaceOf(b).Symbol);
        foreach (var (b, w, h) in Sized)
        {
            var place = Scaled(w / FaceOf(b).Width, h / FaceOf(b).Height);
            Rests(p, FaceOf(b).Symbol, f => p.Get(FaceOf(b).Symbol, f, place));
        }
        Rests(p, Insignia, f => InsigniaFace(p, f, Transform2D.Identity));
        Rests(p, Tab, f => { TabFace(p, f, TabPlace); TabFace(p, f, Transform2D.Identity); });
        Rests(p, Title, f => { p.Get(Title, f); TitleFace(p, f, Transform2D.Identity); TitleArrow(p, f); });
        foreach (string s in new[] { Plus, Config, BarThumb, Row, Up, Down, Thumb }) Rests(p, s);
        foreach (string s in new[] { Score, Point, Left, Stat, List, Bar, Title, Insignia, FaceOf(CharacterSpot.Detail).Symbol }) p.Get(s);
        Mark(p, NoInsignia, false); Mark(p, NoInsignia, true);
        foreach (string s in new[] { GuildLabel, HomeLabel }) { p.Get(s, p.FrameOf(s, "default")); p.Get(s, p.FrameOf(s, "disabled")); }
        foreach (int f in p.Timeline(Jobs).Labels.Values) p.Get(Jobs, f);
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
        foreach (string s in OwnParts) Only(p, Dialog, s);
        foreach (string s in MyInfoController.SlotKinds) p.Get(Ground + s);
        p.Get(Ground + "empty"); p.Get(Ground + "lock");
        LitLight(p);
        p.Get(Clock, 1);
        p.Get(StatBox, 9);
    }

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, default, "");
    }

    /// <summary>The field of one of the window's own labels, where it stands in the window.</summary>
    PictureText Field(string child) => Only(pics, Dialog, child).Texts is { Count: > 0 } t ? t[0] : Named(Only(pics, Dialog, child), child);

    static PictureText Within(PictureText t, double x, double y, double width) => t with { Rect = new Rect2(At(x, y), new Vector2((float)width, t.Rect.Size.Y)) };

    /// <summary>The insignia button's label stays at its normal size at every text size, as the original's: a field this low does not grow.</summary>
    static PictureText Kept(PictureText t) => t with { Rect = new Rect2(t.Rect.Position, new Vector2(t.Rect.Size.X, Math.Min(t.Rect.Size.Y, 22))) };

    double WidthOf(CharacterText field, string s) => TextWidth(field switch
    {
        CharacterText.Name => Field("m_name"),
        CharacterText.Trophy => Field("m_trophyPoint"),
        CharacterText.Symbol => Kept(Named(pics.Get(Insignia), "textField")),
        CharacterText.Detail => Named(pics.Get(FaceOf(CharacterSpot.Detail).Symbol), "textField"),
        _ => Named(pics.Get(Title), "textField"),
    }, s);

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        avatar = NewLayer();
        hints = NewLayer();
        grounds = NewLayer();
        for (int i = 0; i < litGrounds.Length; i++) litGrounds[i] = NewLayer();
        for (int i = 0; i < slots.Length; i++) slots[i] = NewLayer();
        clocks = NewLayer();
        MakeGlow();
        for (int i = 0; i < litLights.Length; i++) litLights[i] = NewLayer();
        for (int i = 0; i < configs.Length; i++) configs[i] = NewPart(Config, i, DrawConfig);
        period = NewLayer();
        Button(CharacterSpot.Reset);
        points = NewLayer();
        for (int i = 0; i < plus.Length; i++) plus[i] = NewPart(Plus, i, DrawPlus);
        scores = NewLayer();
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(Tab, i, DrawTab);
        Button(CharacterSpot.Detail);
        Button(CharacterSpot.Symbol);
        lightStill = NewLayer();
        lightSweep = NewLayer(true);
        front = NewLayer();
        Button(CharacterSpot.Close);
        Button(CharacterSpot.WebGuide);
        Button(CharacterSpot.Screenshot);
        Button(CharacterSpot.Picture);
        Button(CharacterSpot.Motto);
        picture = NewLayer();
        line = NewLayer();
        profile = NewLayer();
        title = NewPart(Title, 0, DrawTitle);
        Button(CharacterSpot.News);
        Button(CharacterSpot.Closet);
        Button(CharacterSpot.Wedding);
        stats = NewLayer();
        statTrack = NewLayer();
        statThumb = NewPart(BarThumb, 0, p => DrawPicture(p.Layer, pics.Get(BarThumb, p.Frame), At(CharacterWindow.StatBarX, CharacterWindow.StatBarY + win.StatThumbY)));
        list = NewLayer();
        listUp = NewPart(Up, 0, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(ListBarX, CharacterWindow.ListY)));
        listDown = NewPart(Down, 0, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(ListBarX, CharacterWindow.ListY + win.TitleListHeight - CharacterWindow.ListArrow)));
        listThumb = NewPart(Thumb, 0, p => DrawPicture(p.Layer, pics.Get(Thumb, p.Frame, Scaled(1, win.TitleBar.ThumbHeight / 25)), At(ListBarX, win.TitleBar.ThumbY)));
        // over the scroll bar: a long title reaches a little into it
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawTitleRow);
    }

    const double ListBarX = CharacterWindow.ListX + CharacterWindow.ListWidth - CharacterWindow.ListBar;

    void Button(CharacterSpot b) => buttons[b - CharacterSpot.Close] = NewPart(FaceOf(b).Symbol, (int)b, DrawButton);

    protected override void Fill()
    {
        var d = win.TakeDirty();
        ulong changed = win.TakeSlots();
        if (!Filled) DrawFront();
        if ((d & CharacterDirty.Back) != 0) { back.Clear(); DrawPicture(back, BackOf(pics, win.Wide), Vector2.Zero); }
        if ((d & CharacterDirty.Avatar) != 0) DrawAvatar();
        if ((d & CharacterDirty.Tabs) != 0) DrawTabs();
        bool relit = (changed != 0 || (d & (CharacterDirty.Lit | CharacterDirty.Motion)) != 0) && FindLit();
        if (changed != 0 || relit) DrawSlots(changed);
        if (changed != 0 || relit || (d & CharacterDirty.Clocks) != 0) DrawClocks();
        if ((d & CharacterDirty.Period) != 0) DrawPeriod();
        if ((d & CharacterDirty.Points) != 0) DrawPoints();
        if ((d & CharacterDirty.Scores) != 0) DrawScores();
        if ((d & CharacterDirty.Buttons) != 0) DrawButtons();
        if ((d & CharacterDirty.Picture) != 0) DrawPortrait();
        if ((d & CharacterDirty.Profile) != 0) DrawProfile();
        if ((d & CharacterDirty.Title) != 0) Show(title, !win.TitlesEnabled ? "disabled" : win.TitlesOpen ? "selected_up" : StateOf(new(CharacterSpot.Title), true));
        if ((d & CharacterDirty.TitleList) != 0) DrawTitles();
        if ((d & CharacterDirty.Stats) != 0) DrawStats();
        if ((d & (CharacterDirty.Stats | CharacterDirty.StatBar)) != 0) DrawStatBar();
        if (changed != 0 || (d & CharacterDirty.Motion) != 0) ShowHover();
    }

    void DrawFront()
    {
        DrawTitleLight(lightStill, lightSweep);
        DrawPicture(front, FrontOf(pics), Vector2.Zero);
        DrawText(front, Field("textField"), assets.Str("$s_myInfo_title"), Vector2.Zero);
        DrawPicture(line, LineOf(pics), Vector2.Zero);
    }

    // ---- buttons

    void DrawButtons()
    {
        for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
        {
            var p = buttons[b - CharacterSpot.Close];
            if (!win.Shown(b)) Hide(p);
            else if (b == CharacterSpot.Wedding)
            {
                // the picture keeps its place for all three marks
                p.Layer.Clear();
                DrawPicture(p.Layer, pics.Get(Wedding, pics.FrameOf(Wedding, win.Wedding switch { WeddingMark.Promise => "promise", WeddingMark.CoolingOff => "coolingoff", _ => "marriage" })),
                    At(win.Box(b).X, 64));
            }
            else Show(p, StateOf(new CharacterHit(b), win.Enabled(b)));
        }
    }

    void DrawButton(Part p)
    {
        var b = (CharacterSpot)p.Index;
        var face = FaceOf(b);
        var (x, y, w, h) = win.Box(b);
        var at = At(x, y);
        double k = w / face.Width;
        var place = Scaled(k, h / face.Height);
        // a stretched button's text is not stretched
        DrawPicture(p.Layer, b == CharacterSpot.Symbol ? InsigniaFace(pics, p.Frame, place) : pics.Get(face.Symbol, p.Frame, place), at);
        string label = b switch
        {
            CharacterSpot.Picture => win.PictureText,
            CharacterSpot.Motto => win.MottoText,
            CharacterSpot.Symbol => win.SymbolText,
            CharacterSpot.Detail => win.DetailText,
            _ => face.Label == null ? null : assets.Str(face.Label),
        };
        if (b == CharacterSpot.Symbol) DrawInsignia(p.Layer, at + At(w - 37, 7));
        if (string.IsNullOrEmpty(label)) return;
        var t = Named(pics.Get(face.Symbol, p.Frame), "textField") with { Scale = Vector2.One };
        if (b == CharacterSpot.Symbol) DrawText(p.Layer, Within(Kept(t), 10, 9, w - 62), label, at, whole: true);
        else if (b == CharacterSpot.Detail) DrawText(p.Layer, Within(t, 1, 5, w - 20), label, at, whole: true);
        else DrawText(p.Layer, Within(t, 1, 5, w - 2), label, at);
    }

    // the mark keeps its size and its distance to the button's right edge
    void DrawInsignia(DrawLayer l, Vector2 at)
    {
        if (!pics.Has(win.SymbolMark)) return;
        DrawPicture(l, Mark(pics, win.SymbolMark, win.SymbolOff), at);
    }

    // ---- the head

    void DrawPortrait()
    {
        picture.Clear();
        pictureLate = false;
        if (string.IsNullOrEmpty(win.PicturePath)) return;
        if (image(win.PicturePath) is not { } tex) { pictureLate = IsDownload(win.PicturePath); pictureWait = 0; return; }
        picture.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(picture.Id, new Rect2(At(CharacterWindow.PictureX, CharacterWindow.PictureY), At(CharacterWindow.PictureSize, CharacterWindow.PictureSize)), tex.GetRid(), false, Colors.White);
    }

    // a portrait that is still on its way is looked for twice a second
    protected override bool Moves => pictureLate || litFrame >= 0;
    protected override void Move(double delta)
    {
        if (litFrame >= 0)
        {
            int f = (int)((litTime += delta) * Fps) % CharacterWindow.LitFrames;
            if (f != litFrame) SizeLit(f);
        }
        if (!pictureLate || (pictureWait += delta) < 0.5) return;
        pictureWait = 0;
        if (image(win.PicturePath) != null) DrawPortrait();
    }

    void DrawProfile()
    {
        profile.Clear();
        DrawText(profile, Field("m_name"), win.Name, Vector2.Zero);
        DrawWrapped(profile, Named(pics.Get(GuildLabel, pics.FrameOf(GuildLabel, win.GuildOn ? "default" : "disabled")), "textField"), assets.Str(win.Guild), At(163, 163));
        DrawWrapped(profile, Named(pics.Get(HomeLabel, pics.FrameOf(HomeLabel, win.HomeOn ? "default" : "disabled")), "textField"), assets.Str(win.Home), At(163, 187));
        // the number ends at a fixed place, its picture stands before it
        double x = win.TrophyX;
        DrawPicture(profile, Only(pics, Dialog, "m_trophyIcon"), At(x - CharacterWindow.TrophyIconGap - (pics.PlaceOf(Dialog, "m_trophyIcon")?.X ?? 0), 0));
        var trophy = Field("m_trophyPoint");
        DrawText(profile, trophy, win.TrophyText, At(x - (pics.PlaceOf(Dialog, "m_trophyPoint")?.X ?? 0), 0), whole: true);
        if (win.Job > 0 && pics.Timeline(Jobs).Labels.TryGetValue("_" + win.Job, out int frame))
            DrawPicture(profile, pics.Get(Jobs, frame), pics.PlaceOf(Dialog, "m_jobImage") ?? At(617, 77));
        DrawText(profile, Middle(Field("m_job")), assets.Str(win.JobName), Vector2.Zero);
        DrawText(profile, Field("m_level"), Number(win.Level), Vector2.Zero);
        if (win.Prestige <= 0) return;
        DrawPicture(profile, Only(pics, Dialog, "m_adventureLevelIcon"), Vector2.Zero);
        DrawText(profile, Field("m_adventureLevel"), Number(win.Prestige), Vector2.Zero);
    }

    static string Number(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    void DrawTitle(Part p)
    {
        var at = At(CharacterWindow.TitleX, CharacterWindow.TitleY);
        double w = win.TitleButtonWidth;
        DrawPicture(p.Layer, TitleFace(pics, p.Frame, Scaled(w / CharacterWindow.TitleWidth, 1)), at);
        if (win.TitlesEnabled) DrawPicture(p.Layer, TitleArrow(pics, p.Frame), at + At(w - CharacterWindow.TitleWidth, 0));
        DrawText(p.Layer, Within(Named(pics.Get(Title, p.Frame), "textField"), 0, 2, w), win.TitleText, at, whole: true);
    }

    void DrawTitles()
    {
        list.Clear();
        int n = win.TitlesOpen ? win.ShownTitles : 0;
        if (n > 0)
            DrawPicture(list, pics.Get(List, 0, Scaled((CharacterWindow.ListWidth + 2) / 20, (win.TitleListHeight + 2) / 20)), At(CharacterWindow.ListX - 1, CharacterWindow.ListY - 1));
        for (int i = 0; i < rows.Length; i++)
        {
            int t = win.FirstTitle + i;
            var hit = new CharacterHit(CharacterSpot.TitleRow, t);
            if (i >= n) Hide(rows[i]); else Show(rows[i], t == win.SelectedTitle ? SelectedStateOf(hit) : StateOf(hit, true));
        }
        if (n == 0) { Hide(listUp); Hide(listDown); Hide(listThumb); return; }
        Show(listUp, StateOf(new CharacterHit(CharacterSpot.TitleUp), win.TitleBar.First > 0));
        Show(listDown, StateOf(new CharacterHit(CharacterSpot.TitleDown), win.TitleBar.First < win.TitleBar.Last));
        if (win.TitleBar.Last == 0) Hide(listThumb); else Show(listThumb, StateOf(CharacterSpot.TitleThumb));
    }

    void DrawTitleRow(Part p)
    {
        int i = win.FirstTitle + p.Index;
        if (i >= win.Titles.Count) return;
        var at = At(CharacterWindow.ListX, CharacterWindow.ListY + p.Index * CharacterWindow.ListRow);
        double w = CharacterWindow.ListWidth - CharacterWindow.ListBar;
        DrawPicture(p.Layer, pics.Get(Row, p.Frame, Scaled(w / 171, 1)), at);
        if (pics.Get(Row, p.Frame).Texts is { Count: > 0 } t) DrawText(p.Layer, Within(t[0], 5, 3, CharacterWindow.ListWidth - 6), assets.Str(win.Titles[i].Name), at);
    }

    // ---- the equipment

    void DrawTabs()
    {
        for (int i = 0; i < tabs.Length; i++)
        {
            var hit = new CharacterHit(CharacterSpot.Tab, i);
            if (i >= win.Tabs.Count) Hide(tabs[i]); else Show(tabs[i], i == win.SelectedTab ? SelectedStateOf(hit) : StateOf(hit, true));
        }
    }

    void DrawTab(Part p)
    {
        var at = At(CharacterWindow.TabX + p.Index * CharacterWindow.TabStep, CharacterWindow.TabY);
        DrawPicture(p.Layer, TabFace(pics, p.Frame, TabPlace), at);
        // the tab is stretched, its text is not
        var t = Named(TabFace(pics, p.Frame, Transform2D.Identity), "textField");
        DrawText(p.Layer, Within(t, 1, t.Rect.Position.Y, CharacterWindow.TabWidth - 2), assets.Str(win.Tabs[p.Index].Label), at);
    }

    void DrawSlots(ulong changed)
    {
        grounds.Clear();
        for (int i = 0; i < slots.Length; i++)
        {
            if (i >= win.SlotCount) { slots[i].Clear(); continue; }
            var look = win.LookOf(i);
            var (x, y) = win.SlotPlace(i);
            int l = Array.IndexOf(lit, i);
            var ground = pics.Get(Ground + (look.Lock ? "lock" : look.Item.Empty ? win.Kind(i) : "empty"));
            if (l >= 0) { litGrounds[l].Clear(); DrawPicture(litGrounds[l], ground, Vector2.Zero); }
            else
            {
                DrawPicture(grounds, ground, At(x, y));
                RenderingServer.CanvasItemSetTransform(slots[i].Id, new Transform2D(0, At(x + CharacterWindow.IconInset, y + CharacterWindow.IconInset)));
            }
            if ((changed & 1ul << i) == 0) continue;
            DrawSlot(i);
            SetDark(slots[i], look.Dark);
        }
        if (litFrame >= 0) SizeLit(litFrame);
    }

    // ---- the slots a dragged bag item goes into: they grow and shrink with a light on them

    static NativePicture LitLight(NativePictures p) => p.Part("myinfo_slot_equip", "light", static (n, _) => n == null, 80, Transform2D.Identity);

    /// <summary>Whether other slots are lit than before; their light starts then.</summary>
    bool FindLit()
    {
        int a = -1, b = -1;
        for (int i = 0; i < win.SlotCount; i++) if (win.Lit(i)) { if (a < 0) a = i; else if (b < 0) b = i; }
        if (a == lit[0] && b == lit[1]) return false;
        (lit[0], lit[1]) = (a, b);
        for (int l = 0; l < lit.Length; l++)
        {
            litGrounds[l].Clear(); litLights[l].Clear();
            if (lit[l] >= 0) DrawPicture(litLights[l], LitLight(pics), Vector2.Zero);
        }
        litFrame = a >= 0 ? 0 : -1;
        litTime = 0;
        return true;
    }

    void SizeLit(int f)
    {
        litFrame = f;
        var (slot, light) = CharacterWindow.LitSize(f);
        for (int l = 0; l < lit.Length; l++)
        {
            if (lit[l] < 0) continue;
            var (x, y) = win.SlotPlace(lit[l]);
            Size(litGrounds[l], x, y, 0, slot);
            Size(slots[lit[l]], x, y, CharacterWindow.IconInset, slot);
            Size(litLights[l], x, y, 0, light);        // the picture has the light where the slot has it
        }
        // about the slot's middle
        static void Size(DrawLayer layer, double x, double y, double inset, double k)
        {
            const double half = CharacterWindow.SlotSize / 2;
            var place = Scaled(k, k);
            place.Origin = At(x + half - (half - inset) * k, y + half - (half - inset) * k);
            RenderingServer.CanvasItemSetTransform(layer.Id, place);
        }
    }

    /// <summary>What a lit slot's three pictures are drawn at now, for the scene check.</summary>
    public (int Slot, int Frame)[] LitNow => lit.Where(i => i >= 0).Select(i => (i, litFrame)).ToArray();

    protected override void DrawSlot(int shown) => DrawSlotLook(slots[shown], shown, win.LookOf(shown).Item, shown == win.DraggedSlot);
    protected override BagSlotLook ShownLook(int shown) => shown < win.SlotCount ? win.LookOf(shown).Item : null;
    protected override BagSlotLook DraggedLook => win.DraggedSlot is >= 0 and var i ? win.LookOf(i).Item : null;
    protected override string SlotLight => "UIMyInfoDialog_fla.item_slot_over_17";

    void DrawClocks()
    {
        clocks.Clear();
        if (!win.Counting) return;
        for (int i = 0; i < win.SlotCount; i++)
        {
            var (remain, total) = win.Cooldown(i);
            if (total <= 0 || Array.IndexOf(lit, i) >= 0) continue;       // a lit slot shows no clock
            var (x, y) = win.SlotPlace(i);
            DrawClock(clocks, At(x + CharacterWindow.IconInset, y + CharacterWindow.IconInset), win.LookOf(i).Item, remain, total);
        }
    }

    /// <summary>What follows the mouse over the slots: the light on the slot and the small buttons.</summary>
    void ShowHover()
    {
        int over = win.Hover.Part == CharacterSpot.Slot ? win.Hover.Index : -1;
        var (x, y) = over >= 0 ? win.SlotPlace(over) : default;
        GlowOn(over, At(x + CharacterWindow.IconInset, y + CharacterWindow.IconInset));
        for (int i = 0; i < configs.Length; i++)
            if (i < win.SlotCount && win.LookOf(i).Config) Show(configs[i], StateOf(new CharacterHit(CharacterSpot.Config, i), true)); else Hide(configs[i]);
    }

    void DrawConfig(Part p)
    {
        var (x, y) = win.SlotPlace(p.Index);
        DrawPicture(p.Layer, pics.Get(Config, p.Frame), At(x + CharacterWindow.ConfigX, y + CharacterWindow.ConfigY));
    }

    void DrawPeriod()
    {
        period.Clear();
        if (string.IsNullOrEmpty(win.Period)) return;
        var t = Named(pics.Part(Dialog, "period", static (n, _) => n == "m_period", 0, Transform2D.Identity, "m_equip"), "m_period");
        DrawRich(period, t, assets.Str(win.Period), Vector2.Zero);
    }

    void DrawAvatar()
    {
        avatar.Clear();
        hints.Clear();
        if (win.AvatarShown && avatarPicture() is { } tex)
        {
            avatar.Pages.Add(tex);
            RenderingServer.CanvasItemAddTextureRect(avatar.Id, new Rect2(At(CharacterWindow.AvatarX, CharacterWindow.AvatarY), At(CharacterWindow.AvatarWidth, CharacterWindow.AvatarHeight)), tex.GetRid(), false, Colors.White);
        }
        if (win.AvatarHints) DrawPicture(hints, Hints(pics), Vector2.Zero);
    }

    // ---- the scores and the points

    void DrawScores()
    {
        scores.Clear();
        DrawScore(win.ItemLevel, At(456.2, 270.95));
        DrawScore(win.Attack, At(456.2, 329));
        DrawScore(win.Defense, At(455.2, 386));
    }

    void DrawScore(in CharacterScore s, Vector2 at)
    {
        var p = pics.Get(Score);
        var (label, color) = Coloured(assets.Str(s.Label));
        DrawTextWithin(scores, Named(p, "textField"), label, at, 116, color, middle: true);
        DrawText(scores, Middle(Named(p, "value")), s.Value, at);
        DrawText(scores, Named(p, "detail"), s.Detail, at);
    }

    /// <summary>A label that is one text in one colour: the text and the colour its markup names.</summary>
    static (string, Color?) Coloured(string s)
    {
        if (s == null || !s.Contains('<')) return (s, null);
        Color? c = null;
        int i = s.IndexOf("color=", StringComparison.OrdinalIgnoreCase);
        if (i >= 0 && i + 14 <= s.Length && s[i + 7] == '#' && uint.TryParse(s.AsSpan(i + 8, 6), System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
            c = Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        var plain = new System.Text.StringBuilder();
        bool tag = false;
        foreach (char ch in s)
            if (ch == '<') tag = true; else if (ch == '>') tag = false; else if (!tag) plain.Append(ch);
        return (plain.ToString(), c);
    }

    static readonly Color SpentColor = Color.Color8(0xff, 0xa2, 0);

    void DrawPoints()
    {
        points.Clear();
        var p = pics.Get(Point);
        for (int i = 0; i < plus.Length; i++)
        {
            var row = win.Point(i);
            var at = At(CharacterWindow.PointX, CharacterWindow.PointY + i * CharacterWindow.PointStep);
            DrawText(points, Middle(Named(p, "m_Label")), assets.Str(row.Name), at);
            DrawText(points, Named(p, "m_point"), row.Value, at, row.Spent ? SpentColor : Colors.White);
            Show(plus[i], StateOf(new CharacterHit(CharacterSpot.StatPlus, i), row.CanAdd));
        }
        var left = pics.Get(Left);
        var to = At(CharacterWindow.LeftX, CharacterWindow.LeftY);
        DrawText(points, Named(left, "m_remainStatPointLabel"), assets.Str("$s_myInfo_remain_statpoint"), to);
        if (win.PointsLeft is { } n) DrawText(points, Named(left, "m_remainStatPoint"), Number(n), to, n > 0 ? SpentColor : Colors.White);
    }

    void DrawPlus(Part p) =>
        DrawPicture(p.Layer, pics.Get(Plus, p.Frame), At(CharacterWindow.PointX + CharacterWindow.PlusX, CharacterWindow.PointY + p.Index * CharacterWindow.PointStep));

    // ---- the list of all stats

    /// <summary>A named child of a symbol, made as large as a place of the window through its own grid.</summary>
    void DrawFitted(DrawLayer l, string symbol, string child, int frame, Rect2 to) => DrawPicture(l, pics.Fitted(symbol, child, frame, to.Size), to.Position);

    void DrawStats()
    {
        stats.Clear();
        if (!win.Wide) return;
        // clearing takes the item's clip with it
        RenderingServer.CanvasItemSetCustomRect(stats.Id, true, new Rect2(At(CharacterWindow.StatX, CharacterWindow.StatY), At(CharacterWindow.StatWidth, CharacterWindow.StatHeight)));
        RenderingServer.CanvasItemSetClip(stats.Id, true);
        var p = pics.Get(Stat);
        PictureText name = Named(p, "m_statName"), value = Named(p, "m_statValue"), detail = Named(p, "m_statDetail");
        double top = CharacterWindow.StatOriginY - win.StatOffset, end = CharacterWindow.StatY + CharacterWindow.StatHeight;
        for (int g = 0; g < win.Groups.Count; g++)
        {
            var group = win.Groups[g];
            double y = top + group.Y;
            // every second group stands on its own ground
            if (g % 2 == 1)
                DrawFitted(stats, StatBox, "m_background", 9, new Rect2(At(CharacterWindow.StatOriginX, y - 7), At(CharacterWindow.StatWidth + 1, group.Rows * CharacterWindow.StatRow + 14)));
            for (int i = 0; i < group.Rows; i++)
            {
                double rowY = y + i * CharacterWindow.StatRow;
                if (rowY + CharacterWindow.StatRow <= CharacterWindow.StatY || rowY >= end) continue;
                var s = win.Stats[group.First + i];
                var at = At(CharacterWindow.StatOriginX + 7, rowY);
                DrawTextWithin(stats, name, assets.Str(s.Name), at, 166, middle: !name.Style.Wrap);   // a one-line field that shrinks its text centres it
                DrawText(stats, value, s.Value, at);
                DrawText(stats, detail, string.IsNullOrEmpty(s.Detail) ? "-" : s.Detail, at);
            }
        }
    }

    void DrawStatBar()
    {
        statTrack.Clear();
        if (!win.Wide || win.LastStatScroll <= 0) { Hide(statThumb); return; }
        DrawFitted(statTrack, Bar, "track", 0, new Rect2(At(CharacterWindow.StatBarX, CharacterWindow.StatBarY), At(CharacterWindow.StatBarWidth, CharacterWindow.StatBarHeight)));
        Show(statThumb, StateOf(CharacterSpot.StatThumb));
    }
}
