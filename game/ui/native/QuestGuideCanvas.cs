using System.Globalization;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The quest tracker, drawn from <see cref="NativeQuestGuide"/>. Each quest has items of its own: a row that comes, goes or glides
/// only moves and fades its root, the arrow only turns, and the light of a done quest only changes a brightness. The pictures,
/// their places and the text formats come from the player's own movie files.
/// </summary>
public sealed partial class QuestGuideCanvas : NativeWindowCanvas
{
    public const string Movie = "uiquestguidedialog";

    const string RowClip = "qg_movie_guide_entity", Entity = "qg_button_guide_entity", Ground = Entity + "/m_bg", Light = Entity + "/m_over",
        AllianceGround = Entity + "/m_allianceBG", AllianceIcon = Entity + "/m_allianceIcon", Head = Entity + "/m_title", Effect = Entity + "/m_effect",
        Icon = Effect + "/icon2", Glow = Effect + "/eff", CloseButton = Entity + "/m_close", Navi = Entity + "/m_navi", Arrow = Navi + "/arrow",
        TraceButton = Entity + "/m_trace", Sweep = RowClip + "/effect", GotoButton = "qd_button_movefield", MetLine = "qg_movie_line",
        TitleLabel = "qg_label_title", GoalLabel = "qg_label_condition", PeriodLabel = "qg_label_period",
        MissionBox = "qg_mission_entity", MissionGround = MissionBox + "/m_bg", Star = MissionBox + "/mission1", FoldButton = MissionBox + "/m_toggle",
        PageBar = "qg_dialog_body/m_pageBar", PageGround = PageBar + "/m_pageBg";

    /// <summary>The movie puts a row's entity here in its clip, the mission panel and the page bar here in the dialog.</summary>
    static readonly Vector2 EntityAt = new(-1, 0), MissionAt = new(-2, 0), BarAt = new(-2, -2);
    /// <summary>The icon's and the arrow's places are the entity's; the movie moves the icon beside a text further right.</summary>
    const float IconLeft = 19, NavigatedIconLeft = 18.5f;
    const float GroundWidth = 294, MissionWidth = 298, NavigatedTitle = 180, NavigatedGoal = 210;
    /// <summary>The line through a met goal: this far down the text, this much wider, this high for each line of the text.</summary>
    const float MetMore = 5, MetHeight = 4;
    const float MissionTitleX = 13, MissionGoalX = 23, StarStep = 19;
    const int Stars = 5;
    /// <summary>Frames of the light's clip: where it stands full under the mouse, and the loop of a done quest.</summary>
    const int LightFull = 19, BlinkFirst = 80, BlinkLoop = 81, BlinkEnd = 159;
    const string Plain = "normal", Done = "satisfied";

    static readonly StringName NodeName = "QuestTracker";
    static readonly string[] States = { "up", "over", "down" }, SelectedStates = { "selected_up", "selected_over", "selected_down" };

    /// <summary>A quest's items. A free one waits for the next quest.</summary>
    sealed class Look
    {
        public NativeQuestGuide.Row Row;
        public DrawLayer Root, Ground, Body, Light, Blink, Labels, Icon, IconLight, Glow, Navi, Arrow, Sweep;
        public Part Back, Over, Close, Trace;
        public readonly List<Part> Goto = new();
        public double Top, Opened, Blinked;
        public int Frame, OpenFrame, BlinkFrame;
        public bool Opens, Blinks;
        public string Distance;
    }

    readonly NativeQuestGuide guide;
    readonly List<Look> looks = new();
    readonly (float X, float Alpha)[] steps = new (float, float)[NativeQuestGuide.HideEnd];
    readonly Part[] pageButtons = new Part[4];
    DrawLayer list, bar, mission;
    Part fold, listFold;
    NativeSweep sweep, glow;
    Color[] iconFades, iconLights, glowFades, blinks;
    Transform2D glowPlace;
    Vector2 iconPlace;
    PictureText chapterText, indexText, titleText, goalText, periodText, distanceText, pageText, missionText;

    public QuestGuideCanvas(NativeQuestGuide guide, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, guide, assets, art, image, missing)
    {
        this.guide = guide;
        Name = NodeName;
    }

    /// <summary>The pictures of every state, flattened before the tracker is drawn. The boxes that follow their content's size are
    /// made as they are needed.</summary>
    public static void Ask(NativePictures pics)
    {
        Texts(pics);
        foreach (string label in pics.Timeline(Head).Labels.Keys) Labelled(pics, Head, "m_title", label);
        foreach (string label in pics.Timeline(AllianceIcon).Labels.Keys) Labelled(pics, AllianceIcon, "m_allianceIcon", label);
        foreach (int frame in pics.Timeline(Icon).Labels.Values) pics.Get(Icon, frame);
        Rests(pics, CloseButton);
        Rests(pics, TraceButton);
        Rests(pics, GotoButton);
        Rests(pics, FoldButton);
        Rests(pics, Arrow);
        Rests(pics, Star);
        foreach (string part in PageButtonParts) Rests(pics, PageBar + "/" + part);
        foreach (string label in new[] { TitleLabel, GoalLabel, PeriodLabel }) pics.Get(label, 0);
        pics.Get(PageGround, 0);
        Only(pics, PageBar, "page");
        Only(pics, Navi, "distance");
        Only(pics, MissionBox, "m_splitLine");
        Only(pics, MissionBox, "m_chapterName");
        pics.Sweep(Sweep, added: true);
        pics.Sweep(Glow);
        GroundOf(pics, 80);
        LightOf(pics, 82);
        BlinkOf(pics, 82);
    }

    static readonly string[] PageButtonParts = { "first", "prev", "next", "last" };

    // ---- the pictures

    static Vector2 At(double x, double y) => new((float)x, (float)y);

    static NativePicture Texts(NativePictures pics) => pics.Part(Entity, "texts", static (n, _) => n is "m_chapterName" or "m_questIndex", 0, Transform2D.Identity);

    /// <summary>A clip of the entity's at one of its labels, where it stands.</summary>
    static NativePicture Labelled(NativePictures pics, string path, string child, string label) =>
        pics.Get(path, pics.FrameOf(path, label), pics.TransformOf(Entity, child) ?? Transform2D.Identity);

    static NativePicture GroundOf(NativePictures pics, double height) => pics.Stretch(Ground, GroundWidth, (float)height);
    static NativePicture LightOf(NativePictures pics, double height) => pics.Stretch(Light, GroundWidth + 2, (float)height, "light", null, LightFull);
    static NativePicture BlinkOf(NativePictures pics, double height) => pics.Stretch(Light, GroundWidth + 2, (float)height, "blink", null, BlinkFirst);

    PictureText Field(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (name == null || t.Name == name) return t;
        pics.Fail("no text field " + name);
        return null;
    }

    Color[] Fades(string symbol, string child, int from, int to)
    {
        var fades = new Color[to - from + 1];
        for (int i = 0; i < fades.Length; i++) fades[i] = pics.ColorAt(symbol, child, from + i) ?? Colors.Transparent;
        return fades;
    }

    // ---- drawing

    protected override void Make()
    {
        for (int i = 0; i < steps.Length; i++)
            steps[i] = (pics.TransformAt(RowClip, "instance", i)?.Origin.X ?? 0, pics.ColorAt(RowClip, "instance", i)?.A ?? 0);
        var texts = Texts(pics);
        (chapterText, indexText) = (Field(texts, "m_chapterName"), Field(texts, "m_questIndex"));
        (titleText, goalText, periodText) = (Field(pics.Get(TitleLabel, 0), "textField"), Field(pics.Get(GoalLabel, 0), "textField"), Field(pics.Get(PeriodLabel, 0), "textField"));
        distanceText = Field(Only(pics, Navi, "distance"), "distance");
        pageText = Field(Only(pics, PageBar, "page"), "page");
        missionText = Field(Only(pics, MissionBox, "m_chapterName"), "m_chapterName");
        (sweep, glow) = (pics.Sweep(Sweep, added: true), pics.Sweep(Glow));
        int last = pics.Timeline(Effect).Frames - 1;
        (iconFades, iconLights, glowFades) = (Fades(Effect, "icon2", 0, last), Fades(Effect, "icon1", 0, last), Fades(Effect, "eff", 0, last));
        blinks = Fades(Light, "m_over", BlinkFirst, BlinkEnd);
        iconPlace = pics.PlaceOf(Entity, "m_effect") ?? Vector2.Zero;
        glowPlace = pics.TransformAt(Effect, "eff", last) ?? Transform2D.Identity;

        list = NewLayer();
        bar = NewLayer();
        for (int i = 0; i < pageButtons.Length; i++) pageButtons[i] = NewPart(PageBar + "/" + PageButtonParts[i], i, DrawPageButton, NewLayer(bar));
        mission = NewLayer();
        fold = NewPart(FoldButton, 0, DrawFold);
        listFold = NewPart(FoldButton, 1, DrawFold, NewLayer(bar));
        more = NewLayer(bar);
        strip = NewLayer();
    }

    protected override void Fill()
    {
        var what = guide.TakeMarks();
        if ((what & NativeQuestGuide.Marks.Rows) != 0) FillRows();
        if ((what & NativeQuestGuide.Marks.Bar) != 0) FillBar();
        if ((what & NativeQuestGuide.Marks.Mission) != 0) FillMission();
        if ((what & NativeQuestGuide.Marks.Strip) != 0) FillStrip();
        guide.Drawn();
    }

    void FillRows()
    {
        foreach (var look in looks)
            if (look.Row != null && !Has(look.Row)) Free(look);
        if (guide.Traced is { } traced) Fill(traced);
        for (int i = 0; i < guide.Rows.Count; i++) Fill(guide.Rows[i]);
    }

    bool Has(NativeQuestGuide.Row row)
    {
        if (ReferenceEquals(guide.Traced, row)) return true;
        for (int i = 0; i < guide.Rows.Count; i++) if (ReferenceEquals(guide.Rows[i], row)) return true;
        return false;
    }

    Look LookOf(NativeQuestGuide.Row row)
    {
        foreach (var l in looks) if (ReferenceEquals(l.Row, row)) return l;
        return null;
    }

    void Fill(NativeQuestGuide.Row row)
    {
        var mark = row.TakeMarks();
        if (LookOf(row) is not { } look)
        {
            look = LookOf(null) ?? NewLook();
            look.Row = row;
            RenderingServer.CanvasItemSetVisible(look.Root.Id, true);
            mark = NativeQuestGuide.RowMarks.All;
            (look.Frame, look.OpenFrame, look.Opened, look.Opens) = (0, -1, 0, true);
        }
        // the list below what stands on top moves without a mark on each row
        if (look.Frame != row.Frame || look.Top != guide.TopOf(row)) Place(look, row);
        if (mark == NativeQuestGuide.RowMarks.None) return;
        if ((mark & NativeQuestGuide.RowMarks.Body) != 0) DrawBody(look, row);
        if ((mark & (NativeQuestGuide.RowMarks.Body | NativeQuestGuide.RowMarks.Arrow)) != 0) DrawArrow(look, row.Quest);
        if ((mark & (NativeQuestGuide.RowMarks.Body | NativeQuestGuide.RowMarks.Looks)) != 0) DrawLooks(look, row);
    }

    Look NewLook()
    {
        var root = NewLayer(list);
        var look = new Look { Root = root };
        int index = looks.Count;
        look.Back = NewPart(Ground, index, p => Fade(looks[p.Index].Ground, GroundShade(p.Frame)), NewLayer(root));
        look.Ground = NewLayer(look.Back.Layer);
        look.Body = NewLayer(root);
        look.Over = NewPart(Light, index, p => Fade(looks[p.Index].Light, pics.ColorAt(Light, "m_over", p.Frame)?.A ?? 0), NewLayer(root));
        look.Light = NewLayer(look.Over.Layer);
        look.Blink = NewLayer(root);
        look.Labels = NewLayer(root);
        (look.Icon, look.IconLight, look.Glow) = (NewLayer(root), NewLayer(root, additive: true), NewLayer(root, additive: true));
        look.Close = NewPart(CloseButton, index, p => DrawPicture(p.Layer, pics.Get(CloseButton, p.Frame), At(looks[p.Index].Row.Close.Place.X, looks[p.Index].Row.Close.Place.Y)), NewLayer(root));
        (look.Navi, look.Arrow) = (NewLayer(root), NewLayer(root));
        look.Trace = NewPart(TraceButton, index, DrawTrace, NewLayer(root));
        look.Sweep = NewLayer(root, additive: true);
        looks.Add(look);
        return look;
    }

    float GroundShade(int frame) => (pics.ColorAt(Ground, null, frame)?.A ?? 0) / Math.Max(0.001f, pics.ColorAt(Ground, null, 0)?.A ?? 1);

    static void Fade(DrawLayer l, float alpha) => RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, alpha));

    void Free(Look look)
    {
        look.Row = null;
        look.Opens = look.Blinks = false;
        RenderingServer.CanvasItemSetVisible(look.Root.Id, false);
        foreach (var l in new[] { look.Ground, look.Body, look.Light, look.Blink, look.Labels, look.Icon, look.IconLight, look.Glow, look.Navi, look.Arrow, look.Sweep }) l.Clear();
        look.Distance = null;
        foreach (var p in new[] { look.Back, look.Over, look.Close, look.Trace }) Hide(p);
        foreach (var p in look.Goto) Hide(p);
    }

    void Place(Look look, NativeQuestGuide.Row row)
    {
        (look.Frame, look.Top) = (row.Frame, guide.TopOf(row));
        var (x, alpha) = steps[Math.Clamp(row.Frame, 1, steps.Length) - 1];
        RenderingServer.CanvasItemSetTransform(look.Root.Id, new Transform2D(0, At(x, look.Top)));
        Fade(look.Root, alpha);
    }

    void DrawBody(Look look, NativeQuestGuide.Row row)
    {
        var q = row.Quest;
        double ground = row.Height - 2;
        look.Ground.Clear();
        DrawPicture(look.Ground, GroundOf(pics, ground), new Vector2(0, 1));
        look.Light.Clear();
        DrawPicture(look.Light, LightOf(pics, row.Height), EntityAt);
        look.Blink.Clear();
        if (q.Satisfied) DrawPicture(look.Blink, BlinkOf(pics, row.Height), EntityAt);

        var body = look.Body;
        body.Clear();
        string alliance = q.Alliance != null && pics.Timeline(Head).Labels.ContainsKey(q.Alliance) ? q.Alliance : null;
        if (alliance != null)
        {
            var at = pics.PlaceOf(Entity, "m_allianceBG") ?? Vector2.Zero;
            var size = pics.BoundsOf(Entity, "m_allianceBG")?.Size ?? Vector2.Zero;
            DrawPicture(body, pics.Stretch(AllianceGround, size.X, (float)(ground - NativeQuestGuide.HeadHeight), alliance, null, pics.FrameOf(AllianceGround, alliance)), at + EntityAt);
            DrawPicture(body, Labelled(pics, AllianceIcon, "m_allianceIcon", alliance), EntityAt);
        }
        DrawPicture(body, Labelled(pics, Head, "m_title", alliance ?? Plain), EntityAt);
        DrawText(body, indexText, q.QuestIndex, EntityAt);
        DrawText(body, chapterText, q.ChapterName, EntityAt);

        var labels = look.Labels;
        labels.Clear();
        double x = row.BodyX;
        DrawGrowing(labels, q.Navigated ? Narrow(titleText, NavigatedTitle) : titleText, row.Title, At(x, NativeQuestGuide.LineTop));
        var goal = q.Navigated ? Narrow(goalText, NavigatedGoal) : goalText;
        for (int i = 0; i < row.GoalAt.Length; i++) DrawGoal(labels, goal, row.GoalText[i], At(x, row.GoalY[i]), row.GoalMet[i]);
        if (row.ShowsLeft) DrawGrowing(labels, goal, "… (+" + row.Left.ToString(CultureInfo.InvariantCulture) + ")", At(x, row.MoreY));
        if (row.ShowsPeriod) DrawGrowing(labels, periodText, q.Period, At(x, row.PeriodY));

        DrawIcon(look, q, (float)x);
        while (look.Goto.Count < row.Goto.Length) look.Goto.Add(NewPart(GotoButton, looks.IndexOf(look) * 16 + look.Goto.Count, DrawGoto, NewLayer(look.Root)));
        for (int i = row.Goto.Length; i < look.Goto.Count; i++) Hide(look.Goto[i]);
    }

    /// <summary>A text with markup in a field that is as high as its lines are.</summary>
    void DrawGrowing(DrawLayer l, PictureText t, string html, Vector2 at)
    {
        if (!string.IsNullOrEmpty(html)) DrawBlock(l, t, BlockOf(t, html), at);
    }

    static PictureText Narrow(PictureText t, float width) => t with { Rect = new Rect2(t.Rect.Position, new Vector2(width, t.Rect.Size.Y)) };

    void DrawGoal(DrawLayer l, PictureText field, string text, Vector2 at, NativeQuestGuide.MetLine met)
    {
        DrawGrowing(l, field, text, at);
        for (int i = 0; i < met.Wide?.Length; i++)
            DrawPicture(l, pics.Stretch(MetLine, (float)met.Wide[i] + MetMore, MetHeight), at + At(0, Math.Floor(((i + 0.5) * met.Step - MetHeight / 2) * 20) / 20));
    }

    // ---- the icon and what plays when a quest appears

    void DrawIcon(Look look, QuestFrameItem q, float x)
    {
        var at = new Vector2(x - (q.Navigated ? NavigatedIconLeft : IconLeft), iconPlace.Y);
        var face = pics.Get(Icon, pics.FrameOf(Icon, q.Icon));
        look.Icon.Clear();
        DrawPicture(look.Icon, face, at);
        look.IconLight.Clear();
        if (look.Opens) DrawPicture(look.IconLight, face, at);
        look.Glow.Clear();
        if (q.Icon == Done)
        {
            RenderingServer.CanvasItemSetTransform(look.Glow.Id, new Transform2D(glowPlace.X, glowPlace.Y, glowPlace.Origin + at));
            glow.Draw(look.Glow);
        }
        ShowOpening(look, Math.Max(0, look.OpenFrame));
    }

    void ShowOpening(Look look, int frame)
    {
        int f = look.Opens ? Math.Min(frame, iconFades.Length - 1) : iconFades.Length - 1;
        RenderingServer.CanvasItemSetModulate(look.Icon.Id, iconFades[f]);
        RenderingServer.CanvasItemSetModulate(look.IconLight.Id, iconLights[f]);
        RenderingServer.CanvasItemSetModulate(look.Glow.Id, glowFades[f]);
    }

    protected override bool Moves
    {
        get
        {
            foreach (var l in looks) if (l.Row != null && (l.Opens || l.Blinks)) return true;
            return false;
        }
    }

    protected override void Move(double delta)
    {
        foreach (var look in looks)
        {
            if (look.Opens)
            {
                look.Opened += delta;
                int f = (int)(look.Opened * Fps);
                if (f != look.OpenFrame)
                {
                    look.OpenFrame = f;
                    look.Opens = f < Math.Max(iconFades.Length, sweep.Frames);
                    look.Sweep.Clear();
                    if (look.Opens) sweep.DrawFrame(look.Sweep, f);
                    else look.IconLight.Clear();
                    ShowOpening(look, f);
                }
            }
            if (!look.Blinks) continue;
            look.Blinked += delta;
            int b = (int)(look.Blinked * Fps), at = b == 0 ? 0 : BlinkLoop - BlinkFirst + (b - 1) % (BlinkEnd - BlinkLoop + 1);
            if (at == look.BlinkFrame) continue;
            look.BlinkFrame = at;
            RenderingServer.CanvasItemSetModulate(look.Blink.Id, blinks[at]);
        }
    }

    // ---- the mouse's looks

    void DrawLooks(Look look, NativeQuestGuide.Row row)
    {
        int face = guide.FrameLook(row);
        Show(look.Back, States[face]);
        bool blinks = row.Quest.Satisfied && face == 0;
        if (blinks != look.Blinks)
        {
            (look.Blinks, look.Blinked, look.BlinkFrame) = (blinks, 0, 0);
            RenderingServer.CanvasItemSetModulate(look.Blink.Id, this.blinks[0]);
        }
        RenderingServer.CanvasItemSetVisible(look.Blink.Id, blinks);
        Show(look.Over, States[face]);
        if (guide.Hovered(row)) Show(look.Close, States[guide.LookOf(row.Close)]);
        else if (look.Close.State != null) Hide(look.Close);
        if (row.Quest.Navigated) Show(look.Trace, (row.Quest == guide.Shows.Traced ? SelectedStates : States)[guide.LookOf(row.Trace)]);
        else if (look.Trace.State != null) Hide(look.Trace);
        for (int i = 0; i < row.Goto.Length; i++) Show(look.Goto[i], States[guide.LookOf(row.Goto[i])]);
    }

    void DrawTrace(Part p)
    {
        var row = looks[p.Index].Row;
        var at = At(row.Trace.Place.X, row.Trace.Place.Y);
        var face = pics.Get(TraceButton, p.Frame);
        DrawPicture(p.Layer, face, at);
        if (Field(face, null) is { } t) DrawText(p.Layer, t, assets.Str(row.Quest == guide.Shows.Traced ? "$s_quest_on" : "$s_quest_off"), at);
    }

    void DrawGoto(Part p)
    {
        var b = looks[p.Index / 16].Row.Goto[p.Index % 16];
        var at = At(b.Place.X, b.Place.Y);
        var face = pics.Get(GotoButton, p.Frame);
        bool narrow = b.Place.W < NativeQuestGuide.ButtonWidth;
        DrawPicture(p.Layer, narrow ? pics.Stretch(GotoButton, (float)b.Place.W, (float)b.Place.H, "narrow", null, p.Frame) : face, at);
        if (Field(face, "textField") is not { } t) return;
        if (narrow) DrawTextWithin(p.Layer, Narrow(t, (float)b.Place.W - 2 * t.Rect.Position.X), assets.Str(GotoText(b.Name)), at, (float)b.Place.W - 2 * t.Rect.Position.X, middle: true);
        else DrawText(p.Layer, t, assets.Str(GotoText(b.Name)), at);
    }

    static string GotoText(string name) => name switch
    {
        "gotoNpc" => "$s_quest_guide_move_field",
        "gotoDungeon" => "$s_quest_guide_move_dungeon",
        "gotoReEntry" => "$s_quest_guide_move_reentry",
        "gotoDispatch" => "$s_quest_guide_dispatch",
        "partyFind" => "$s_quest_guide_party_find",
        "partyFindCancel" => "$s_quest_guide_party_find_cancel",
        _ => "",
    };

    void DrawArrow(Look look, QuestFrameItem q)
    {
        if (!q.Navigated)
        {
            if (look.Distance == null) return;
            look.Navi.Clear();
            look.Arrow.Clear();
            look.Distance = null;
            return;
        }
        var navi = (pics.PlaceOf(Entity, "m_navi") ?? Vector2.Zero) + EntityAt;
        RenderingServer.CanvasItemSetTransform(look.Arrow.Id, new Transform2D(Mathf.DegToRad(-(float)q.ArrowTurn), navi + (pics.PlaceOf(Navi, "arrow") ?? Vector2.Zero)));
        string shown = (q.ArrowOn ? "+" : "-") + q.Distance;
        if (shown == look.Distance) return;
        look.Distance = shown;
        look.Arrow.Clear();
        DrawPicture(look.Arrow, pics.Get(Arrow, pics.FrameOf(Arrow, q.ArrowOn ? "arrow" : "unable")), Vector2.Zero);
        look.Navi.Clear();
        DrawText(look.Navi, Middle(distanceText), q.Distance, navi);
    }

    // ---- the page bar

    void FillBar()
    {
        bool shown = guide.BarShown;
        RenderingServer.CanvasItemSetVisible(bar.Id, shown);
        bar.Clear();
        if (!shown) return;
        bool compact = guide.Compact != null;
        RenderingServer.CanvasItemSetTransform(bar.Id, new Transform2D(0, At(0, guide.BarY)));
        DrawPicture(bar, pics.Get(PageGround, 0), BarAt + (pics.PlaceOf(PageBar, "m_pageBg") ?? Vector2.Zero));
        DrawText(bar, pageText, (guide.Page + 1).ToString(CultureInfo.InvariantCulture), BarAt + At(compact ? NativeQuestGuide.CompactPageX : 0, 0));
        for (int i = 0; i < pageButtons.Length; i++)
        {
            var b = guide.PageButtons[i];
            if (compact && !NativeQuestGuide.InCompact(b)) { if (pageButtons[i].State != null) Hide(pageButtons[i]); continue; }
            RenderingServer.CanvasItemSetTransform(pageButtons[i].Layer.Id, new Transform2D(0, At(guide.PlaceOf(b).X - b.Place.X, 0)));
            Show(pageButtons[i], guide.Enabled(b) ? States[guide.LookOf(b)] : "disabled");
        }
        FillCompactBar(compact);
    }

    void DrawPageButton(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(guide.PageButtons[p.Index].Place.X, guide.PageButtons[p.Index].Place.Y));

    // ---- the field's mission or the dungeon's goals

    void FillMission()
    {
        mission.Clear();
        if (guide.MissionHeight <= 0 || guide.Shows.Mission is not { } m)
        {
            if (fold.State != null) Hide(fold);
            return;
        }
        var place = new Transform2D(0, At(0, guide.MissionY));
        RenderingServer.CanvasItemSetTransform(mission.Id, place);
        RenderingServer.CanvasItemSetTransform(fold.Layer.Id, place);
        DrawPicture(mission, pics.Stretch(MissionGround, MissionWidth, (float)guide.MissionHeight), MissionAt);
        DrawText(mission, missionText, assets.Str(m.Dungeon ? "$s_questguide_dungeon_play_info" : "$s_questguide_mission_field"), MissionAt);
        // the movie keeps the minus when the goals come folded with the field; the button's own folded look shows here every time
        Show(fold, (guide.MissionFolded ? SelectedStates : States)[guide.LookOf(guide.Fold)]);
        if (!m.Dungeon) DrawStars(m);
        if (guide.MissionFolded) return;
        DrawPicture(mission, Only(pics, MissionBox, "m_splitLine"), MissionAt);
        foreach (var line in guide.MissionLines)
            if (line.Title != null) DrawText(mission, titleText, assets.Str("$" + line.Title), At(MissionTitleX, line.Y));
            else DrawGoal(mission, goalText, line.Goal.Text, At(MissionGoalX, line.Y), line.Met);
    }

    void DrawStars(QuestMission m)
    {
        var first = (pics.PlaceOf(MissionBox, "mission1") ?? Vector2.Zero) + MissionAt;
        int n = Math.Min(Stars, m.Goals.Count);
        for (int i = 0; i < n; i++)
            DrawPicture(mission, pics.Get(Star, pics.FrameOf(Star, m.Goals[i].Met ? "on" : "off")), first + new Vector2((Stars - n + i) * StarStep, 0));
    }

    void DrawFold(Part p) => DrawPicture(p.Layer, pics.Get(FoldButton, p.Frame), At(NativeQuestGuide.FoldPlace.X, NativeQuestGuide.FoldPlace.Y));
}
