using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// One form of the target bar, drawn from <see cref="NativeTargetBar"/>. The two colours of the fill are drawn once, each into an
/// item that shows a part of it; while the fill moves only those parts and the place of the two edge lights are set, so a hit
/// costs the HP text and nothing else is drawn again. The pictures, their places and the text formats come from the player's own
/// movie files.
/// </summary>
public sealed partial class TargetBarCanvas : NativeWindowCanvas
{
    public const string Movie = "uiupperhpbar";

    // by the form's kind (NativeTargetBar.Forms)
    static readonly string[] Entities = { "upperhp_entity_accum_damage", "upperhp_entity_boss", "upperhp_entity_elite", "upperhp_entity_normal" };
    static readonly string[] MarkKeys = { null, "$s_upper_hpbar_boss", "$s_upper_hpbar_elite", null };
    // the masks of the fill, inside the bar's clip: their left edge, the tops of the trail's and of the front's, and their height
    const float FillX = 1;
    static readonly (float Trail, float Front, float High)[] FillY = { (0, 0, 56), (4, 2, 58), (0, 0, 41), (0, 0, 41) };

    const string Bar = "m_progressBar", Front = "m_status", TrailLight = "m_leadlight", FrontLight = "m_light", LevelClip = "m_level", Tag = "m_tag",
        JobIcon = "m_jobIcon", StepIcon = "m_stepIcon", Groove = "m_gaugeBG";
    /// <summary>The mark's field starts here in its box; the box is so much wider than the text, and than the field.</summary>
    const float TagTextX = 2, TagRoom = 9, TagTextLess = 4;
    /// <summary>The running movie shows a step's front this much wider than its file has it (1332.75 for 672), so a full bar ends in the
    /// middle of its run of colours. The other forms' fronts have one colour from end to end.</summary>
    const float StepWide = 1332.75f / 672;
    /// <summary>What is kept free between the name and the type.</summary>
    const float TypeGap = 5;
    /// <summary>What stands before the type.</summary>
    const string TypeMark = "| ";
    /// <summary>A text field's margin.</summary>
    const float Gutter = 2;
    const int Steps = 6;

    static readonly StringName[] NodeNames = { "TargetBarStages", "TargetBarBoss", "TargetBarElite", "TargetBarNormal" };

    readonly NativeTargetBar bar;
    readonly int kind;
    readonly string gauge, status;
    readonly Func<string, double> hpWidth;
    DrawLayer stage, trail, front, trailLight, frontLight, glow, marks, texts, hp;
    Rid trailCut, frontCut;
    Vector2 barAt;
    NativePicture level, trailPicture, trailEdge, frontEdge;
    PictureText nameText, typeText, hpText, levelText, tagText;
    int stageDrawn = -1;

    public TargetBarCanvas(NativeTargetBar bar, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, bar, assets, art, image, missing)
    {
        this.bar = bar;
        kind = bar.Is.Kind;
        (gauge, status) = Paths(kind);
        hpWidth = s => LaidOut(hpText, s);
        Name = NodeNames[kind];
    }

    public override void _Notification(int what)
    {
        // the texts are made for the screen's pixels: once when the bar has its size, not for each frame it grows
        if (what == NotificationTransformChanged && bar is { Popping: true })
        {
            // the engine tells of the next move only when the place of this one was read
            GetGlobalTransform();
            return;
        }
        base._Notification(what);
    }

    static (string Gauge, string Bar) Paths(int kind) => (Entities[kind] + "/m_gauge", Entities[kind] + "/m_gauge/" + Bar);

    /// <summary>The pictures of all four forms, flattened before the first bar is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        for (int kind = 0; kind < Entities.Length; kind++)
        {
            var (gauge, status) = Paths(kind);
            Back(pics, gauge);
            foreach (string part in new[] { TrailOf(kind), TrailLight, FrontLight }) Piece(pics, status, part);
            if (kind != 0) { Piece(pics, status, Front); Only(pics, gauge, LevelClip); NoLevel(pics, gauge); NoLevelLight(pics, gauge); }
            if (kind < 3) TagBox(pics, gauge, 100);
            Texts(pics, gauge);
            if (kind < 2) Gloss(pics, gauge);
            if (kind == 1) JobPlate(pics, gauge);
            if (kind == 0)
                for (int step = 1; step <= Steps; step++) { Step(pics, status, Front, step, StepWide); Step(pics, gauge, StepIcon, step); Step(pics, gauge, Groove, step); }
        }
    }

    // ---- the pictures

    static string TrailOf(int kind) => kind == 2 ? Groove : "m_leadstatus";

    /// <summary>One of the pictures without a name, by its place in the clip.</summary>
    static NativePicture Unnamed(NativePictures pics, string symbol, string part, int index)
    {
        int n = 0;
        return pics.Part(symbol, part, (name, _) => string.IsNullOrEmpty(name) && n++ == index, 0, Transform2D.Identity);
    }

    static NativePicture Back(NativePictures pics, string gauge) => Unnamed(pics, gauge, "back", 0);
    static NativePicture JobPlate(NativePictures pics, string gauge) => Unnamed(pics, gauge, "job plate", 1);
    static NativePicture Gloss(NativePictures pics, string gauge) => Unnamed(pics, gauge, "gloss", gauge.StartsWith(Entities[1]) ? 2 : 1);
    static NativePicture Texts(NativePictures pics, string gauge) => pics.Part(gauge, "texts", (name, _) => name is "m_name" or "m_type" or "m_hp", 0, Transform2D.Identity);

    /// <summary>A piece of the bar's clip, where it stands there.</summary>
    static NativePicture Piece(NativePictures pics, string bar, string part) => Only(pics, bar, part);

    /// <summary>A clip with a label for each step, at the one of <paramref name="step"/>, where it stands in <paramref name="symbol"/>
    /// and <paramref name="wide"/> times as wide.</summary>
    static NativePicture Step(NativePictures pics, string symbol, string part, int step, float wide = 1)
    {
        string path = symbol + "/" + part;
        var place = pics.TransformOf(symbol, part) ?? Transform2D.Identity;
        return pics.Get(path, pics.FrameOf(path, "Step" + step), new Transform2D(place.X * wide, place.Y, place.Origin));
    }

    /// <summary>The question mark on the plate of a target without a level: the clip's end, where its part "unknown" stops. The light
    /// under it runs on by itself: <see cref="NoLevelLight"/>.</summary>
    static NativePicture NoLevel(NativePictures pics, string gauge)
    {
        string path = gauge + "/" + LevelClip;
        int n = 0;
        return pics.Part(path, "question mark", (_, _) => n++ > 0, Math.Max(0, pics.Timeline(path).Frames - 1), pics.TransformOf(gauge, LevelClip) ?? Transform2D.Identity);
    }

    static NativeSweep NoLevelLight(NativePictures pics, string gauge) => pics.Sweep($"{gauge}/{LevelClip}/{NativeArt.Running}");

    static NativePicture TagBox(NativePictures pics, string gauge, float width)
    {
        string path = gauge + "/" + Tag;
        return pics.Stretch(path, width, pics.BoundsOf(gauge, Tag)?.Size.Y ?? 0, "box", (name, _) => string.IsNullOrEmpty(name));
    }

    // ---- drawing

    protected override void Make()
    {
        barAt = pics.PlaceOf(gauge, Bar) ?? Vector2.Zero;
        level = kind == 0 ? null : Only(pics, gauge, LevelClip);
        (trailPicture, trailEdge, frontEdge) = (Piece(pics, status, TrailOf(kind)), Piece(pics, status, TrailLight), Piece(pics, status, FrontLight));
        foreach (var t in Texts(pics, gauge).Texts)
            if (t.Name == "m_name") nameText = t;
            else if (t.Name == "m_type") typeText = t;
            else if (t.Name == "m_hp") hpText = t;
        if (level is { Texts.Count: > 0 }) levelText = level.Texts[0];
        if (kind < 3 && pics.Get(gauge + "/" + Tag, 0) is { Texts.Count: > 0 } tag) tagText = tag.Texts[0];

        DrawPicture(NewLayer(), Back(pics, gauge), Vector2.Zero);
        stage = NewLayer();
        (trail, front) = (BarLayer(), BarLayer());
        trailCut = trail.Cut(default);
        trailPicture.Draw(trailCut, Vector2.Zero);
        (trailLight, frontLight) = (BarLayer(), BarLayer());
        DrawPicture(trailLight, trailEdge, new Vector2(-EdgeX(TrailLight), 0));
        DrawPicture(frontLight, frontEdge, new Vector2(-EdgeX(FrontLight), 0));
        (glow, marks, texts, hp) = (NewLayer(), NewLayer(), NewLayer(), NewLayer());
        if (kind < 2) DrawPicture(NewLayer(), Gloss(pics, gauge), Vector2.Zero);
    }

    DrawLayer BarLayer()
    {
        var l = NewLayer();
        RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, barAt));
        return l;
    }

    float EdgeX(string light) => pics.PlaceOf(status, light)?.X ?? 0;

    protected override void Fill()
    {
        var what = bar.TakeMarks();
        if ((what & NativeTargetBar.Marks.Stage) != 0) DrawStage();
        if ((what & (NativeTargetBar.Marks.Fill | NativeTargetBar.Marks.Stage)) != 0) PlaceFill();
        if ((what & NativeTargetBar.Marks.Texts) != 0) DrawTexts();
        if ((what & (NativeTargetBar.Marks.Texts | NativeTargetBar.Marks.Hp)) != 0) DrawHp();
        bar.Drawn();
    }

    /// <summary>The front of the fill, and what goes with the step of an accumulated-damage bar: its icon, and from the third step
    /// on the colour of the step before behind the fill.</summary>
    void DrawStage()
    {
        int step = kind == 0 ? Math.Clamp(bar.Stage, 1, Steps) : 0;
        if (step == stageDrawn) return;
        stageDrawn = step;
        front.Clear();
        frontCut = front.Cut(default);
        (kind == 0 ? Step(pics, status, Front, step, StepWide) : Piece(pics, status, Front)).Draw(frontCut, Vector2.Zero);
        if (kind != 0) return;
        stage.Clear();
        DrawPicture(stage, Step(pics, gauge, StepIcon, step), Vector2.Zero);
        if (step > 2) DrawPicture(stage, Step(pics, gauge, Groove, step - 1), Vector2.Zero);
    }

    void PlaceFill()
    {
        var fill = bar.Fill;
        var (trailY, frontY, high) = FillY[kind];
        float w = (float)fill.Front, lead = (float)fill.Trail, light = (float)fill.Light;
        RenderingServer.CanvasItemSetVisible(front.Id, bar.Filled);
        RenderingServer.CanvasItemSetVisible(trail.Id, bar.Filled);
        RenderingServer.CanvasItemSetCustomRect(frontCut, true, new Rect2(FillX, frontY, w, high));
        RenderingServer.CanvasItemSetCustomRect(trailCut, true, new Rect2(FillX, trailY, lead, high));
        // at the front also while the bar fills up, where the movie's comes a frame late
        PlaceLight(frontLight, w, light);
        PlaceLight(trailLight, lead, light);
    }

    void PlaceLight(DrawLayer l, float at, float light)
    {
        RenderingServer.CanvasItemSetVisible(l.Id, light > 0 && bar.Filled);
        if (light <= 0) return;
        RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, barAt + new Vector2(FillX + at, 0)));
        RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, light));
    }

    bool glowing;

    /// <summary>The light of the plate without a level: the renderer plays it, so it is laid down once and not with each text.</summary>
    void DrawGlow(bool on)
    {
        if (on == glowing) return;
        glowing = on;
        glow.Clear();
        if (on) NoLevelLight(pics, gauge).Draw(glow, pics.PlaceOf(gauge, LevelClip) ?? Vector2.Zero);
    }

    /// <summary>Where the name, the mark and the type end.</summary>
    double leftEnd;

    void DrawTexts()
    {
        DrawGlow(level != null && bar.Level <= 0);
        marks.Clear();
        texts.Clear();
        leftEnd = 0;
        if (level != null) DrawPicture(marks, bar.Level > 0 ? level : NoLevel(pics, gauge), Vector2.Zero);
        if (levelText != null && bar.Level > 0) DrawText(texts, levelText, LevelString(bar.Level), Vector2.Zero);
        if (kind == 1) DrawJob();

        // without a mark the name stands in the mark's place
        float nameX = (kind is 1 or 2 ? pics.PlaceOf(gauge, Tag)?.X : null) ?? nameText?.Rect.Position.X ?? 0;
        string mark = !bar.HasMark ? null : kind == 0 ? bar.Title : MarkKeys[kind] is { } key ? assets.Str(key) : null;
        if (mark != null && tagText != null) nameX = DrawMark(mark);
        if (nameText == null) return;

        float room = nameText.Rect.Size.X - 2 * Gutter, wide = (float)LaidOut(nameText, bar.Name, room);
        if (wide > 0)
        {
            DrawTextWithin(texts, nameText, bar.Name, new Vector2(nameX - nameText.Rect.Position.X, 0), room, bar.Dead ? Grey : null, middle: true);
            leftEnd = Math.Max(leftEnd, nameX + Gutter + Math.Min(wide, room));
        }
        if (typeText == null || bar.Type.Length == 0) return;
        string type = TypeMark + bar.Type;
        float x = Twips(nameX + wide + TypeGap), typeWide = (float)LaidOut(typeText, type);
        float field = (float)NativeTargetBar.TypeRoom(x, typeText.Rect.Size.X, typeWide, hpText.Rect.End.X);
        DrawText(texts, typeText with { Rect = new Rect2(x, typeText.Rect.Position.Y, field, typeText.Rect.Size.Y) }, type, Vector2.Zero, full: true);
        leftEnd = Math.Max(leftEnd, x + Gutter + Math.Min(typeWide, Math.Max(0, field - 2 * Gutter)));
    }

    static readonly Color Grey = Color.Color8((byte)(NativeTargetBar.DeadName >> 16), (byte)(NativeTargetBar.DeadName >> 8 & 255), (byte)(NativeTargetBar.DeadName & 255));

    /// <summary>A place as a movie keeps it, in twentieths of a pixel.</summary>
    static float Twips(float at) => MathF.Floor(at * 20 + .5f) / 20;

    static string LevelString(int level) => level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The boss or elite mark, or the title of an accumulated-damage bar: a box as wide as its text. Returns where it ends.</summary>
    float DrawMark(string s)
    {
        var at = pics.PlaceOf(gauge, Tag) ?? Vector2.Zero;
        float wide = MathF.Ceiling((float)LaidOut(tagText, s) - .01f) + TagRoom;
        DrawPicture(marks, TagBox(pics, gauge, wide), at);
        DrawText(texts, tagText with { Rect = new Rect2(TagTextX, tagText.Rect.Position.Y, wide - TagTextLess, tagText.Rect.Size.Y) }, s, at, whole: true);
        leftEnd = at.X + wide;
        return at.X + wide;
    }

    void DrawJob()
    {
        string path = gauge + "/" + JobIcon;
        DrawPicture(marks, JobPlate(pics, gauge), Vector2.Zero);
        var labels = pics.Timeline(path).Labels;
        if (!labels.TryGetValue("_" + bar.Job.ToString(System.Globalization.CultureInfo.InvariantCulture), out int frame) && !labels.TryGetValue("_0", out frame)) return;
        DrawPicture(marks, pics.Get(path, frame), pics.PlaceOf(gauge, JobIcon) ?? Vector2.Zero);
    }

    void DrawHp()
    {
        hp.Clear();
        if (hpText == null || !bar.HpShown) return;
        var at = hpText.Rect;
        var (s, wide) = bar.FitHp(at.Position.X, at.Size.X, leftEnd, bar.PlainHp?.Invoke() == true, hpWidth);
        float w = (float)wide;
        DrawTextWithin(hp, hpText with { Rect = new Rect2(at.End.X - w, at.Position.Y, w, at.Size.Y) }, s, Vector2.Zero, w - 2 * Gutter, middle: true);
    }
}
