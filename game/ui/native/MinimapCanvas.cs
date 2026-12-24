using Godot;
using Ms2.Ui.Hud;
using RectD = Ms2.Avm2.Flash.RectD;
using Hit = Ms2.Ui.Hud.NativeMinimap.Part;
using Marks = Ms2.Ui.Hud.NativeMinimap.Marks;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The minimap, drawn from <see cref="NativeMinimap"/>. The field's picture is one texture on one item, the marks stand on an item
/// that moves with it, each on an item of its own: a walk sets two places and those of the marks that walk too, and draws nothing
/// again. A mark whose picture moves is the renderer's own flip book. The pictures, their places and the text formats come from the
/// player's own movie files. The marks are in MinimapCanvas.Marks.cs.
/// </summary>
public sealed partial class MinimapCanvas : NativeWindowCanvas
{
    public const string Movie = "uiminimapdialog";

    const string Window = "minimap_dialog_popup", MaxPanel = Window + "/m_maxpanel", PlayersPanel = Window + "/m_players", Controls = Window + "/m_controller",
        Slider = "minimap_slidermini", SliderThumb = "minimap_slidermini_thumb", CheckBox = "export_checkbox",
        IconBack = "minimap_mc_iconcheck/bg", IconRow = "minimap_mc_iconcheck_entity", IconName = "minimap_icon_", Portrait = "minimap_renderer_players",
        Row = "export_renderer_dropdown_center", RowsBack = "minimap_scrollinglist_bg", DropDown = "export_dropdown_down_ani", Tooltip = "minimap_tooltip_label_new";
    static readonly StringName NodeName = "MinimapCanvas";

    /// <summary>The words' height in a row of the channel list, and where they start in it.</summary>
    const float RowTextX = 5, RowTextY = 3, RowTextLower = .17f, RowTextHigh = 20;
    /// <summary>The bubble at a slider's thumb: how much wider than its words, how far over the thumb it starts, and its height.</summary>
    const float BubbleRoom = 28.13f, BubbleOver = 7, BubbleHigh = 26, BubbleTextX = 9.55f, BubbleTextY = 3;
    /// <summary>A mark's tooltip: what its field is larger than the words in it, which stand in its middle, the field's most width,
    /// where it lies in the box, and the box's least width.</summary>
    const float TipRoom = 8, TipGutters = 4, TipMost = 400, TipTextX = 4, TipTextY = 8, TipLeast = 40;

    readonly NativeMinimap map;
    DrawLayer back, frame, cut, field, group, guides, tip, title, players, portraits, sliders, sliderBars, bubble, titles, list, listRows;
    readonly DrawLayer[] rows = new DrawLayer[NativeMinimap.Layers.Length];
    Part[] buttons, rowParts, checks;
    Part zoomIn, zoomOut, mapThumb, backThumb, resize, morePlayers, scrollUp, scrollDown, scrollThumb;
    PictureText nameText, channelText, percentText, rowText, rowChosenText, iconText, tipText;
    string bubbleSymbol;
    Texture2D picture;

    readonly bool breaksTips;

    /// <summary><paramref name="breaksTips"/>: a long line of a mark's tooltip goes on in the next one (GMS2), else the box gets as wide (KMS).</summary>
    public MinimapCanvas(NativeMinimap map, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, bool breaksTips, Action<string> missing)
        : base(Movie, null, map, assets, art, image, missing)
    {
        (this.map, this.breaksTips) = (map, breaksTips);
        Name = NodeName;
    }

    static string PathOf(Hit p) =>
        p == NativeMinimap.Channel ? Window + "/m_channel" : p == NativeMinimap.Report ? Window + "/m_report" : p == NativeMinimap.World ? Window + "/m_world"
        : p == NativeMinimap.Search ? Window + "/m_search" : p == NativeMinimap.MinMax ? Window + "/m_minmax" : p == NativeMinimap.MorePlayers ? PlayersPanel + "/m_moreplayers"
        : p == NativeMinimap.ZoomIn ? Controls + "/m_zoomin" : p == NativeMinimap.ZoomOut ? Controls + "/m_zoomout" : Window + "/m_resize";

    /// <summary>The window's pictures, flattened before it is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        foreach (var b in NativeMinimap.Buttons) Rests(pics, PathOf(b));
        Rests(pics, PathOf(NativeMinimap.Resize));
        Rests(pics, SliderThumb);
        Rests(pics, CheckBox);
        foreach (double wide in new[] { NativeMinimap.RowWidth, NativeMinimap.RowBesideScroll }) Rests(pics, Row, f => pics.Get(Row, f, RowScale((float)wide)));
        foreach (string part in new[] { Up, Down, Thumb }) Rests(pics, part);
        float w = (float)NativeMinimap.BaseWidth, h = (float)NativeMinimap.BaseHeight;
        pics.Stretch(MaxPanel + "/m_panel", w, h);
        pics.Stretch(MaxPanel + "/m_frame", w, h);
        pics.Stretch(Window + "/m_minpanel", w, (float)NativeMinimap.TitleHeight);
        pics.Stretch(PlayersPanel + "/m_panel", w, PlayersHigh);
        RowWords(pics);
        foreach (string s in new[] { Window + "/m_fieldname", Portrait, Tooltip, RowsBack, IconBack }) pics.Get(s, 0);
        foreach (string s in new[] { "track", "m_statusBar" }) pics.Get(Slider + "/" + s, 0);
        foreach (var r in new[] { "shop", "friendly", "taming_pet", "portal", "buddy", "pc" }) if (pics.Has(IconName + r)) pics.Get(IconName + r, 0);
        pics.Get(BubbleOf(pics), 0);
        Backing(pics);
        AskMarks(pics);
    }

    /// <summary>A row of the list of marks without the area it is hit by.</summary>
    static NativePicture RowWords(NativePictures pics) => pics.Part(IconRow, "words", static (name, _) => name == "textField", 0, Transform2D.Identity);

    /// <summary>What the sliders and the zoom buttons stand on.</summary>
    static NativePicture Backing(NativePictures pics) => pics.Part(Controls, "backing", static (name, _) => name == null, 0, Transform2D.Identity);

    const float PlayersHigh = 51;

    static string BubbleOf(NativePictures pics) => pics.ClassOf(Slider, "m_tooltip") + "/" + NativeArt.Unnamed;

    protected override void Make()
    {
        nameText = TextIn(pics.Get(Window + "/m_fieldname", 0), "textField");
        channelText = TextIn(pics.Get(PathOf(NativeMinimap.Channel), 0), "textField");
        rowText = TextIn(pics.Get(Row, 0), "textField");
        rowChosenText = TextIn(pics.Get(Row, pics.FrameOf(Row, "selected_up")), "textField");
        iconText = TextIn(RowWords(pics), "textField");
        tipText = TextIn(pics.Get(Tooltip, 0), "m_textField");
        map.RowWordsWide = s => MovieWidth(iconText, s);
        percentText = TextIn(pics.Get(bubbleSymbol = BubbleOf(pics), 0), "m_percent");

        (frame, back) = (NewLayer(), NewLayer());
        cut = NewLayer();
        shapeShader ??= new Shader { Code = "shader_type canvas_item;" + ShapeCode };
        lightShader ??= new Shader { Code = "shader_type canvas_item;\nrender_mode blend_add;" + ShapeCode };
        greyShader ??= new Shader { Code = "shader_type canvas_item;\n#define GREY" + ShapeCode };
        greyLightShader ??= new Shader { Code = "shader_type canvas_item;\nrender_mode blend_add;\n#define GREY" + ShapeCode };
        (shape, shapeOfLight, shapeOfGrey) = (new ShaderMaterial { Shader = shapeShader }, new ShaderMaterial { Shader = lightShader }, new ShaderMaterial { Shader = greyShader });
        shapeOfGreyLight = new ShaderMaterial { Shader = greyLightShader };
        RenderingServer.CanvasItemSetMaterial(cut.Id, shape.GetRid());
        (field, group) = (InShape(NewLayer(cut)), InShape(NewLayer(cut)));
        for (int i = 0; i < rows.Length; i++) rows[i] = InShape(NewLayer(group));
        (guides, tip, title) = (NewLayer(), NewLayer(), NewLayer());
        (players, portraits) = (NewLayer(), NewLayer());
        morePlayers = NewPart(PathOf(NativeMinimap.MorePlayers), 0, DrawButton);
        sliders = NewLayer();
        sliderBars = NewLayer(sliders);
        (mapThumb, backThumb) = (NewPart(SliderThumb, 0, DrawThumb, NewLayer(sliders)), NewPart(SliderThumb, 1, DrawThumb, NewLayer(sliders)));
        (zoomIn, zoomOut) = (NewPart(PathOf(NativeMinimap.ZoomIn), 6, DrawButton, NewLayer(sliders)), NewPart(PathOf(NativeMinimap.ZoomOut), 7, DrawButton, NewLayer(sliders)));
        bubble = NewLayer(sliders);
        resize = NewPart(PathOf(NativeMinimap.Resize), -1, DrawButton);
        titles = NewLayer();
        buttons = new Part[5];
        for (int i = buttons.Length - 1; i >= 0; i--) buttons[i] = NewPart(PathOf(NativeMinimap.Buttons[i]), i, DrawButton);
        morePlayers.Index = Array.IndexOf(NativeMinimap.Buttons, NativeMinimap.MorePlayers);
        list = NewLayer();
        listRows = NewLayer(list);
        rowParts = new Part[NativeMinimap.MostChannels];
        for (int i = 0; i < rowParts.Length; i++) rowParts[i] = NewPart(Row, i, DrawRow, NewLayer(list));
        checks = new Part[map.IconRows.Count];
        for (int i = 0; i < checks.Length; i++) checks[i] = NewPart(CheckBox, i, DrawCheck, NewLayer(list));
        scrollUp = NewPart(Up, 0, DrawScroll, NewLayer(list));
        scrollThumb = NewPart(Thumb, 1, DrawScroll, NewLayer(list));
        scrollDown = NewPart(Down, 2, DrawScroll, NewLayer(list));
    }

    static PictureText TextIn(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        return p.Texts.Count > 0 ? p.Texts[0] : null;
    }

    static Vector2 At(RectD r) => new((float)r.X, (float)r.Y);
    static Transform2D Move(double x, double y) => new(0, new Vector2((float)x, (float)y));
    static void Strength(DrawLayer l, double alpha) => RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, (float)alpha));
    static void Reveal(DrawLayer l, bool on) => RenderingServer.CanvasItemSetVisible(l.Id, on);

    protected override void Fill()
    {
        var what = map.TakeMarks();
        if ((what & Marks.Window) != 0) DrawWindow();
        if ((what & (Marks.Sliders | Marks.Window | Marks.Picture)) != 0) SetStrengths();
        if ((what & Marks.Sliders) != 0) DrawSliders();
        if ((what & Marks.Buttons) != 0) DrawButtons();
        if ((what & Marks.Titles) != 0) DrawTitles();
        if ((what & Marks.Players) != 0) DrawPlayers();
        if ((what & Marks.List) != 0) DrawList();
        if ((what & (Marks.Fades | Marks.Window | Marks.List)) != 0) PlaceFades();
        if ((what & Marks.Picture) != 0) DrawField();
        FillMarks(what);
        map.Drawn();
    }

    // ---- the shape of the map

    /// <summary>The map's lower left corner is cut off in steps of a unit, for the grip on the panel under it, and its other corners
    /// lack a unit. <c>place</c> takes a point of the canvas to the map: its left top corner and a unit's size.</summary>
    const string ShapeCode = """

        uniform vec4 place = vec4(0.0, 0.0, 1.0, 1.0);
        uniform vec2 size = vec2(100000.0);
        varying vec2 at;
        void vertex() { at = ((MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy - place.xy) / place.zw; }
        void fragment()
        {
            vec2 near = floor(at), far = floor(size - at);
            if (near.x + far.y < 15.0 || near.x + near.y < 1.0 || far.x + near.y < 1.0 || far.x + far.y < 1.0) discard;
        #ifdef GREY
            COLOR.rgb = vec3(dot(COLOR.rgb, vec3(0.3086, 0.6094, 0.082)));     // the movies' colour matrix
        #endif
        }
        """;
    static readonly StringName ShapePlace = "place", ShapeSize = "size";
    static Shader shapeShader, lightShader, greyShader, greyLightShader;
    ShaderMaterial shape, shapeOfLight, shapeOfGrey, shapeOfGreyLight;
    Vector4 shapePlace;

    /// <summary>A layer drawn within the map's shape like the one it stands on.</summary>
    static DrawLayer InShape(DrawLayer l)
    {
        RenderingServer.CanvasItemSetUseParentMaterial(l.Id, true);
        return l;
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what == NotificationTransformChanged || what == NotificationDraw) PlaceShape();
        else if (what == NotificationPredelete) { shape?.Dispose(); shapeOfLight?.Dispose(); shapeOfGrey?.Dispose(); shapeOfGreyLight?.Dispose(); }
    }

    void SetShape(StringName what, Variant value)
    {
        RenderingServer.MaterialSetParam(shape.GetRid(), what, value);
        RenderingServer.MaterialSetParam(shapeOfLight.GetRid(), what, value);
        RenderingServer.MaterialSetParam(shapeOfGrey.GetRid(), what, value);
        RenderingServer.MaterialSetParam(shapeOfGreyLight.GetRid(), what, value);
    }

    void PlaceShape()
    {
        if (shape == null || !IsInsideTree()) return;
        var t = GetGlobalTransform();
        var (at, unit) = (t * new Vector2((float)NativeMinimap.MapX, (float)(map.PanelTop + NativeMinimap.MapY)), t.Scale);
        var place = new Vector4(at.X, at.Y, unit.X, unit.Y);
        if (place == shapePlace || unit.X <= 0 || unit.Y <= 0) return;
        shapePlace = place;
        SetShape(ShapePlace, place);
    }

    // ---- the window

    void DrawWindow()
    {
        float w = (float)map.Width, h = (float)map.Height, top = (float)map.PanelTop;
        back.Clear();
        frame.Clear();
        if (!map.Minimized)
        {
            DrawPicture(frame, pics.Stretch(MaxPanel + "/m_frame", w, h), new Vector2(0, top));
            DrawPicture(back, pics.Stretch(MaxPanel + "/m_panel", w, h), new Vector2(0, top));
        }
        Reveal(cut, !map.Minimized);
        RenderingServer.CanvasItemSetTransform(cut.Id, Move(0, top));
        RenderingServer.CanvasItemSetCustomRect(cut.Id, true,
            new Rect2((float)NativeMinimap.MapX, (float)NativeMinimap.MapY, w - (float)NativeMinimap.LessWidth, h - (float)NativeMinimap.LessHeight));
        RenderingServer.CanvasItemSetClip(cut.Id, true);
        PlaceShape();
        var size = new Vector2(w - (float)NativeMinimap.LessWidth, h - (float)NativeMinimap.LessHeight);
        SetShape(ShapeSize, size);
        RenderingServer.CanvasItemSetTransform(guides.Id, Move(NativeMinimap.MapX, top + NativeMinimap.MapY));
        title.Clear();
        if (map.HasTitle) DrawPicture(title, pics.Stretch(Window + "/m_minpanel", w, (float)NativeMinimap.TitleHeight), Vector2.Zero);
        players.Clear();
        if (map.RowShown) DrawPicture(players, pics.Stretch(PlayersPanel + "/m_panel", w, PlayersHigh), new Vector2(0, (float)NativeMinimap.PanelY));
    }

    void SetStrengths()
    {
        Strength(back, map.BackAlpha / 100);
        Reveal(frame, map.BackAlpha > 0);
        Strength(field, map.MapAlpha / 100);
    }

    void DrawField()
    {
        field.Clear();
        picture = map.Picture is { } p ? image(p.File) : null;
        if (picture == null) return;
        field.Pages.Add(picture);
        RenderingServer.CanvasItemAddTextureRect(field.Id, new Rect2(0, 0, (float)map.Picture.Width, (float)map.Picture.Height), picture.GetRid());
    }

    // ---- the buttons

    static Hit HitOf(Part p) => p.Index < 0 ? NativeMinimap.Resize : NativeMinimap.Buttons[p.Index];

    string StateOf(Hit p, bool enabled = true, bool chosen = false)
    {
        bool over = map.Hovered == p;
        if (!enabled) return chosen ? "selected_disabled" : "disabled";
        if (map.Held == p) return chosen ? "selected_down" : "down";
        return over ? chosen ? "selected_over" : "over" : chosen ? "selected_up" : "up";
    }

    void DrawButtons()
    {
        foreach (var b in buttons)
        {
            var p = HitOf(b);
            if (map.PlaceOf((object)p).W <= 0) { Hide(b); continue; }
            Show(b, p == NativeMinimap.MinMax ? StateOf(p, !map.Forced, map.Minimized) : p == NativeMinimap.Channel ? StateOf(p, true, map.Open == p) : StateOf(p));
        }
        if (map.RowShown) Show(morePlayers, StateOf(NativeMinimap.MorePlayers)); else Hide(morePlayers);
        if (map.PlaceOf((object)NativeMinimap.Resize).W > 0) Show(resize, StateOf(NativeMinimap.Resize, !map.Large && map.View == null)); else Hide(resize);
        if (map.Minimized || !map.HasTitle) { Hide(zoomIn); Hide(zoomOut); return; }
        Show(zoomIn, StateOf(NativeMinimap.ZoomIn, map.CanZoom(1)));
        Show(zoomOut, StateOf(NativeMinimap.ZoomOut, map.CanZoom(-1)));
    }

    void DrawButton(Part p)
    {
        var hit = HitOf(p);
        var at = At(map.PlaceOf((object)hit));
        if (hit == NativeMinimap.Resize) at += new Vector2(4, 13);
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), at);
    }

    void DrawTitles()
    {
        titles.Clear();
        if (!map.HasTitle) return;
        var name = map.PlaceOf((object)NativeMinimap.FieldName);
        DrawText(titles, nameText with { Rect = new Rect2(nameText.Rect.Position, new Vector2((float)name.W, nameText.Rect.Size.Y)) }, map.MapName, At(name));
        DrawText(titles, channelText, map.ChannelText, At(map.PlaceOf((object)NativeMinimap.Channel)));
    }

    // ---- the players

    bool portraitsLate;
    double lateTime;
    const double LateStep = 0.5;

    void DrawPlayers()
    {
        portraits.Clear();
        portraitsLate = false;
        var room = map.PlaceOf((object)NativeMinimap.PlayerRowPart);
        if (room.W <= 0) return;
        foreach (var p in map.Players)
        {
            var place = map.PlaceOf(p);
            if (place.W <= 0) continue;
            var at = At(place);
            if (image(p.Image) is { } face)
            {
                portraits.Pages.Add(face);
                RenderingServer.CanvasItemAddTextureRect(portraits.Id, new Rect2(at + (pics.PlaceOf(Portrait, "m_profile") ?? Vector2.One), new Vector2(PortraitSize, PortraitSize)), face.GetRid());
            }
            else portraitsLate |= !string.IsNullOrEmpty(p.Image);
            DrawPicture(portraits, pics.Get(Portrait, 0), at);
        }
        if (portraitsLate) Wake();
    }

    const float PortraitSize = 40;

    /// <summary>A portrait that is still on its way from the server is looked for again.</summary>
    protected override bool Moves => portraitsLate;
    protected override void Move(double delta)
    {
        if (!portraitsLate || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        DrawPlayers();
    }

    // ---- the sliders

    void DrawSliders()
    {
        sliderBars.Clear();
        bubble.Clear();
        bool shown = !map.Minimized && map.HasTitle;
        if (!shown) { Hide(mapThumb); Hide(backThumb); return; }
        var plus = map.PlaceOf((object)NativeMinimap.ZoomIn);       // it stands on the backing of all of them
        DrawPicture(sliderBars, Backing(pics), At(plus) - (pics.PlaceOf(Controls, "m_zoomin") ?? Vector2.Zero));
        DrawSlider(NativeMinimap.MapSlider, mapThumb, map.MapAlphaWord, map.MapAlpha);
        DrawSlider(NativeMinimap.BackSlider, backThumb, map.BackAlphaWord, map.BackAlpha);
    }

    void DrawSlider(Hit slider, Part thumb, string word, double value)
    {
        var place = map.PlaceOf((object)slider);
        var knob = map.ThumbOf(slider);
        float x = (float)place.X + (float)NativeMinimap.ThumbSize / 2, foot = (float)(place.Y + place.H), middle = (float)(knob.Y + knob.H / 2);
        DrawPicture(sliderBars, pics.Get(Slider + "/track", 0), new Vector2(x - 3, foot));
        float high = foot - 1 - middle;
        if (high > 0) DrawPicture(sliderBars, pics.Stretch(Slider + "/m_statusBar", 4, high), new Vector2(x - 2, foot - 1));
        bool held = map.Held == slider, over = map.Hovered == slider;
        Show(thumb, held ? "down" : over ? "over" : "up");
        if (!held && !over || percentText == null) return;
        string s = (word.Length > 0 ? word + " " : "") + ((int)NativeMinimap.Whole(value)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
        float text = FieldWidth(percentText, s), wide = text + BubbleRoom;
        var at = new Vector2((float)knob.X - wide, (float)knob.Y - BubbleOver);
        DrawPicture(bubble, pics.Stretch(bubbleSymbol + "/m_bg", wide, BubbleHigh), at);
        DrawText(bubble, Grown(percentText, text, new Vector2(BubbleTextX, BubbleTextY)), s, at, whole: true);
    }

    void DrawThumb(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(map.ThumbOf(p.Index == 0 ? NativeMinimap.MapSlider : NativeMinimap.BackSlider)));

    // ---- what comes and goes

    void PlaceFades()
    {
        Reveal(sliders, map.SlidersShown > 0);
        Strength(sliders, map.SlidersAlpha);
        if (map.Shown == null) return;
        bool channels = map.Shown == NativeMinimap.Channel;
        double gone = Math.Max(0, map.ListFrame - NativeMinimap.ListFrames) / (double)(NativeMinimap.ListGone - NativeMinimap.ListFrames);
        RenderingServer.CanvasItemSetTransform(list.Id, channels ? new Transform2D(0, new Vector2(0, pics.TransformAt(DropDown, "m_dummy", map.ListFrame)?.Origin.Y ?? 0)) : Transform2D.Identity);
        Strength(list, 1 - gone * gone);
    }

    // ---- the lists

    void DrawList()
    {
        listRows.Clear();
        bool channels = map.Shown == NativeMinimap.Channel, icons = map.Shown == NativeMinimap.Search;
        Reveal(list, channels || icons);
        var place = map.ListPlace;
        if (channels) DrawPicture(listRows, pics.Stretch(RowsBack, (float)place.W, (float)place.H), At(place));
        if (icons) DrawPicture(listRows, pics.Stretch(IconBack, (float)place.W, (float)place.H), At(place));
        for (int i = 0; i < rowParts.Length; i++)
        {
            int row = map.Channels.First + i;
            if (!channels || row >= map.ChannelRows.Count) { Hide(rowParts[i]); continue; }
            var r = map.ChannelRows[row];
            bool over = ReferenceEquals(map.Hovered, r);
            Show(rowParts[i], (row == map.SelectedRow ? "selected_" : "") + (over ? ReferenceEquals(map.Held, r) ? "down" : "over" : "up"));
        }
        for (int i = 0; i < checks.Length; i++)
        {
            if (!icons) { Hide(checks[i]); continue; }
            var r = map.IconRows[i];
            var at = At(map.PlaceOf(r));
            bool over = ReferenceEquals(map.Hovered, r);
            Show(checks[i], (r.On ? "selected_" : "") + (over ? "over" : "up"));
            string icon = IconName + r.Icon;
            if (r.Icon.Length > 0 && pics.Has(icon) && pics.Get(icon, 0) is var sign)     // its middle stands at the place
                DrawPicture(listRows, sign, at + (pics.PlaceOf(IconRow, "icon") ?? Vector2.Zero) - sign.Bounds.Size / 2);
            DrawText(listRows, iconText, r.Text, at, whole: true);
        }
        if (!channels || map.Channels.Last == 0) { Hide(scrollUp); Hide(scrollDown); Hide(scrollThumb); return; }
        Show(scrollUp, ScrollState(ScrollPart.Up, map.Channels.First > 0));
        Show(scrollThumb, ScrollState(ScrollPart.Thumb, true));
        Show(scrollDown, ScrollState(ScrollPart.Down, map.Channels.First < map.Channels.Last));
    }

    string ScrollState(ScrollPart part, bool on)
    {
        if (!on) return "disabled";
        bool over = map.Hovered is MinimapRow { Scroll: var at } && at == part;
        return map.Held is MinimapRow { Scroll: var held } && held == part ? "down" : over ? "over" : "up";
    }

    void DrawScroll(Part p)
    {
        var s = map.Channels;
        double y = p.Index switch { 0 => s.Y, 1 => s.ThumbY, _ => s.Y + s.Arrow + s.Track };
        var at = new Vector2((float)s.X, (float)y);
        if (p.Index != 1) { DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), at); return; }
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, new Transform2D(new Vector2(1, 0), new Vector2(0, (float)s.ThumbHeight / ThumbNatural), Vector2.Zero)), at);
    }

    const float ThumbNatural = 25, RowNatural = 171;

    static Transform2D RowScale(float wide) => new(new Vector2(wide / RowNatural, 0), new Vector2(0, 1), Vector2.Zero);

    void DrawRow(Part p)
    {
        int row = map.Channels.First + p.Index;
        if (row >= map.ChannelRows.Count) return;
        var r = map.ChannelRows[row];
        var place = map.PlaceOf(r);
        if (place.W <= 0) return;
        float w = (float)place.W;
        DrawPicture(p.Layer, pics.Get(Row, p.Frame, RowScale(w)), At(place));
        var t = TextIn(pics.Get(Row, p.Frame), "textField") ?? (row == map.SelectedRow ? rowChosenText : rowText);
        DrawText(p.Layer, t with { Rect = new Rect2(RowTextX, w < NativeMinimap.RowWidth ? RowTextY + RowTextLower : RowTextY, w - RowTextX, RowTextHigh) }, r.Text, At(place));
    }

    void DrawCheck(Part p) =>
        DrawPicture(p.Layer, pics.Get(CheckBox, p.Frame), At(map.PlaceOf(map.IconRows[p.Index])) + (pics.PlaceOf(IconRow, "checkBox") ?? Vector2.Zero));
}
