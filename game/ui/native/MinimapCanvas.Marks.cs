using Godot;
using Ms2.Ui.Hud;
using RectD = Ms2.Avm2.Flash.RectD;
using Changes = Ms2.Ui.Hud.MinimapMarker.Changes;
using Marks = Ms2.Ui.Hud.NativeMinimap.Marks;

namespace Ms2Godot.Ui.Native;

// the marks on the map, their labels, the arrows to those beside it and the open tooltip
public sealed partial class MinimapCanvas
{
    const string Entity = "minimap_entity_", Player = "player", PlayerPicture = "minimap_mc_player", PlayerArrow = Entity + Player + "/m_arrow",
        Boss = "boss", BossEffect = Entity + Boss + "/m_effect", BossIcon = Entity + Boss + "/icon", LabelNormal = "normal", GuideWords = "minimap_label_guidearrow",
        GuideArrows = "UIMinimapDialog_fla.minimap_215";
    /// <summary>A state whose frames are more than those of a button's change runs on in a circle.</summary>
    const int LongState = 20;
    const float FadedMark = .7f;

    // by MinimapGuide
    static readonly string[] ArrowFrames = { "", "_portal", "_party", "_quest", "player" }, WordFrames = { "", "_portal", "_party", "_quest", "_party" };

    /// <summary>A mark's canvas items: what of it lies under its added light, the light, and what lies over it.</summary>
    sealed class Look
    {
        public DrawLayer Root, Under, Light, Over, Arrow, Label, Guide, GuideArrow, GuideText;
        public MinimapMarker Mark;
        public int Stamp, Layer = -1, Order = -1;
        public double GuideWidth;
        public bool HasGuide, GreyUnder, GreyLight, GreyOver;
    }

    /// <summary>What a mark's picture is at one frame of its state: pictures one after the other, each with the frames it stands for.</summary>
    sealed class MarkPicture
    {
        public readonly List<(NativePicture Picture, int First, int End)> Runs = new();
        public int Frames = 1;
        public RectD Box;
    }

    readonly Dictionary<MinimapMarker, Look> looks = new();
    readonly Stack<Look> free = new();
    readonly List<MinimapMarker> gone = new();
    int stamp;
    double drawnScale = double.NaN;

    // ---- the pictures

    static readonly string[] Common =
    {
        "normalportal", "portal", "dungeonportal", "boss_portal", "player", "other", "quest", "taxi", "taxibest", "ping", "boss", "elite_boss", "event_boss", "enemy",
        "telescope", "watchtower", "triggerobject", "quest_target_monster", "quest_target_object", "my_home", "friend_home", "uniquebox", "event_portal", "taming_pet",
    };

    /// <summary>The pictures of the marks most fields have; the others are flattened when the first of them comes.</summary>
    static void AskMarks(NativePictures pics)
    {
        foreach (string icon in Common)
        {
            if (!pics.Has(Entity + icon)) continue;
            var labels = pics.Timeline(Entity + icon).Labels;
            if (labels.Count == 0) PictureOf(pics, icon, "");
            else foreach (string label in labels.Keys) PictureOf(pics, icon, label);
        }
        pics.Get(PlayerArrow, 0);
        for (int i = 1; i < ArrowFrames.Length; i++)
        {
            pics.Get(GuideArrows, pics.FrameOf(GuideArrows, ArrowFrames[i]));
            pics.Get(GuideWords, pics.FrameOf(GuideWords, WordFrames[i]));
        }
        foreach (string label in new[] { LabelNormal, "portal", "quest" }) pics.Get(LabelOf(label), 0);
    }

    static string LabelOf(string icon) => Entity + "text_" + (icon is "portal" or "quest" ? icon : LabelNormal);

    /// <summary>The picture a mark shows in a frame's state: a state of a few frames rests at its last one, a long one and what runs
    /// inside it go round.</summary>
    static MarkPicture PictureOf(NativePictures pics, string icon, string frame)
    {
        string symbol = Entity + icon;
        var p = new MarkPicture();
        var (labels, frames) = pics.Timeline(symbol);
        if (icon == Boss && frame != "die")
        {
            // the light under the boss runs, its icon does not
            p.Frames = pics.Timeline(BossEffect).Frames;
            var at = pics.TransformOf(symbol, "m_effect") ?? Transform2D.Identity;
            for (int f = 0; f < p.Frames; f++) Add(p, pics.Get(BossEffect, f, at), f);
            return Boxed(pics, p, icon);
        }
        if (icon == Boss)
        {
            Add(p, pics.Get(BossIcon, pics.State(BossIcon, frame).End, pics.TransformOf(symbol, "icon") ?? Transform2D.Identity), 0);
            return Boxed(pics, p, icon);
        }
        if (icon == Player && frame != "die")
        {
            p.Frames = Math.Max(1, pics.Timeline(PlayerPicture + "/" + NativeArt.Running).Frames);
            for (int f = 0; f < p.Frames; f++) Add(p, pics.Get(PlayerPicture, 0, Transform2D.Identity, f), f);
            return Boxed(pics, p, icon);
        }
        int first = 0, turns = frames;
        if (labels.Count > 0)
        {
            var state = pics.State(symbol, frame);
            int span = state.End - state.First + 1;
            (first, turns) = span >= LongState ? (state.First, span) : (state.End, 1);
        }
        // the player's light runs inside the picture its mark holds, also while dead
        var inner = pics.Timeline((icon == Player ? PlayerPicture : symbol) + "/" + NativeArt.Running);
        int loop = inner.Labels.Count == 0 ? inner.Frames : 1;
        p.Frames = Math.Max(turns, loop);
        for (int f = 0; f < p.Frames; f++) Add(p, FrameOf(pics, symbol, first + f % turns, loop > 1 ? f : 0), f);
        return Boxed(pics, p, icon);
    }

    /// <summary>One frame of a mark without the area it is hit by.</summary>
    static NativePicture FrameOf(NativePictures pics, string symbol, int frame, int nested) =>
        pics.Part(symbol, "look", static (name, _) => name != "m_hitarea", frame, Transform2D.Identity, nested: nested);

    static void Add(MarkPicture p, NativePicture picture, int f)
    {
        if (p.Runs.Count > 0 && Same(p.Runs[^1].Picture, picture)) p.Runs[^1] = p.Runs[^1] with { End = f + 1 };
        else p.Runs.Add((picture, f, f + 1));
    }

    static bool Same(NativePicture a, NativePicture b)
    {
        if (a.Quads.Count != b.Quads.Count) return false;
        for (int i = 0; i < a.Quads.Count; i++)
        {
            var (x, y) = (a.Quads[i], b.Quads[i]);
            if (x.File != y.File || x.Src != y.Src || x.Dst != y.Dst || x.Xf != y.Xf || x.Mul != y.Mul || x.Add != y.Add || x.Grey != y.Grey) return false;
        }
        return true;
    }

    /// <summary>What of a mark the mouse finds: its own area for it, or its picture without the light.</summary>
    static MarkPicture Boxed(NativePictures pics, MarkPicture p, string icon)
    {
        Rect2 r = default;
        if (pics.BoundsOf(Entity + icon, "m_hitarea") is { } area) r = area.Abs();
        else if (icon == Boss) r = (pics.TransformOf(Entity + icon, "icon") ?? Transform2D.Identity) * pics.Get(BossIcon, 0).Bounds;
        else
        {
            bool any = false;
            foreach (var q in p.Runs[0].Picture.Quads)
            {
                if (q.Add) continue;
                var d = q.Turned ? q.Xf * q.Dst : q.Dst;
                r = any ? r.Merge(d) : d;
                any = true;
            }
        }
        p.Box = new RectD(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);
        return p;
    }

    readonly Dictionary<string, Dictionary<string, MarkPicture>> made = new();

    MarkPicture PictureOf(string icon, string frame)
    {
        if (!made.TryGetValue(icon, out var frames)) made[icon] = frames = new();
        if (!frames.TryGetValue(frame, out var p)) frames[frame] = p = icon == Pin ? new MarkPicture { Box = PinBox } : PictureOf(pics, icon, frame);
        return p;
    }

    /// <summary>The place a mark's picture takes about its point (<see cref="MinimapController.NativeMarkBox"/>).</summary>
    public RectD BoxOf(string icon, string frame) => PictureOf(icon, frame).Box;

    public static bool HasMark(NativePictures pics, string icon) => icon == Pin || pics.Has(Entity + icon);

    // ---- filling

    void FillMarks(Marks what)
    {
        bool moved = (what & (Marks.Field | Marks.Window)) != 0;
        if (moved)
        {
            RenderingServer.CanvasItemSetTransform(field.Id, new Transform2D(0, new Vector2((float)map.Scale, (float)map.Scale), 0, new Vector2((float)map.FieldX, (float)map.FieldY)));
            RenderingServer.CanvasItemSetTransform(group.Id, Move(map.FieldX, map.FieldY));
        }
        bool all = (what & Marks.All) == Marks.All;
        if ((what & Marks.Order) != 0) OrderMarks();
        if ((what & (Marks.Order | Marks.Window)) != 0) foreach (var look in looks.Values) Reveal(look.Label, look.Mark.Visible && look.Mark.HasLabel && Names);
        if (all)
            foreach (var (m, look) in looks)
            {
                m.TakeChanges();
                DrawMark(look, Changes.Place | Changes.Shown | Changes.Picture | Changes.Turn | Changes.Text);
            }
        else if ((what & Marks.Single) != 0)
            foreach (var m in map.ChangedMarks)
                if (looks.TryGetValue(m, out var look)) DrawMark(look, m.TakeChanges());
        map.ChangesTaken();
        if (map.Scale != drawnScale)
        {
            drawnScale = map.Scale;
            foreach (var look in looks.Values) PlaceMark(look);
        }
        if ((what & (Marks.Field | Marks.Window | Marks.Order | Marks.Single)) != 0) PlaceGuides();
        if ((what & Marks.Tip) != 0) DrawTip();
        else if (map.Tip != null && (what & (Marks.Field | Marks.Single)) != 0) PlaceTip();
    }

    bool Names => map.View is not { Names: false };

    /// <summary>Marks came or went: each has its items in its layer, in the order the map has them.</summary>
    void OrderMarks()
    {
        stamp++;
        for (int l = 0; l < rows.Length; l++)
        {
            if (l != NativeMinimap.TextLayer) Reveal(rows[l], map.LayerShown(l));
            var marks = map.LayerMarks[l];
            for (int i = 0; i < marks.Count; i++) Place(marks[i], l, i);
        }
        for (int i = 0; i < map.LooseMarks.Count; i++) Place(map.LooseMarks[i], -1, i);
        gone.Clear();
        foreach (var (m, look) in looks) if (look.Stamp != stamp) gone.Add(m);
        foreach (var m in gone) { LetGo(looks[m]); looks.Remove(m); }
        gone.Clear();
        for (int i = 0; i < map.Labels.Count; i++) RenderingServer.CanvasItemSetDrawIndex(looks[map.Labels[i]].Label.Id, i);
        // the newest arrow lies under the others
        for (int i = 0; i < map.Guides.Count; i++) RenderingServer.CanvasItemSetDrawIndex(looks[map.Guides[i]].Guide.Id, map.Guides.Count - i);
    }

    void Place(MinimapMarker m, int layer, int order)
    {
        bool isNew = !looks.TryGetValue(m, out var look);
        if (isNew)
        {
            looks[m] = look = free.Count > 0 ? free.Pop() : NewLook();
            look.Mark = m;
            m.TakeChanges();
        }
        look.Stamp = stamp;
        if (look.Layer != layer)
        {
            look.Layer = layer;
            if (layer >= 0) RenderingServer.CanvasItemSetParent(look.Root.Id, rows[layer].Id);
        }
        if (look.Order != order) RenderingServer.CanvasItemSetDrawIndex(look.Root.Id, look.Order = order);
        if (isNew) DrawMark(look, Changes.Place | Changes.Shown | Changes.Picture | Changes.Turn | Changes.Text);
        else if (look.HasGuide != (m.Guide != MinimapGuide.None)) DrawWords(look);
    }

    Look NewLook()
    {
        var root = InShape(NewLayer(group));
        var light = NewLayer(root, additive: true);
        RenderingServer.CanvasItemSetMaterial(light.Id, shapeOfLight.GetRid());
        var guide = NewLayer(guides);
        return new Look
        {
            Root = root, Under = InShape(NewLayer(root)), Light = light, Over = InShape(NewLayer(root)), Arrow = InShape(NewLayer(root)),
            Label = InShape(NewLayer(rows[NativeMinimap.TextLayer])), Guide = guide, GuideArrow = NewLayer(guide), GuideText = NewLayer(guide),
        };
    }

    /// <summary>A mark is gone: its items wait for the next one, without its pictures.</summary>
    void LetGo(Look look)
    {
        foreach (var l in new[] { look.Root, look.Label, look.Guide }) Reveal(l, false);
        foreach (var l in new[] { look.Under, look.Light, look.Over, look.Arrow, look.Label, look.GuideArrow, look.GuideText }) l.Clear();
        look.Mark = null;
        look.HasGuide = false;
        free.Push(look);
    }

    void DrawMark(Look look, Changes what)
    {
        var m = look.Mark;
        if ((what & (Changes.Place | Changes.Picture)) != 0) PlaceMark(look);
        if ((what & (Changes.Shown | Changes.Text)) != 0)
        {
            Reveal(look.Root, m.Visible && look.Layer >= 0);
            Reveal(look.Label, m.Visible && m.HasLabel && Names);
            float strong = m.Faded ? FadedMark : 1;
            Strength(look.Root, strong);
            Strength(look.Label, strong);
        }
        if ((what & Changes.Picture) != 0) DrawPictureOf(look);
        if ((what & Changes.Turn) != 0 && m.Icon == Player)
        {
            Reveal(look.Arrow, m.Alive);
            RenderingServer.CanvasItemSetTransform(look.Arrow.Id, new Transform2D(Mathf.DegToRad(m.Turn), Vector2.Zero));
        }
        if ((what & Changes.Text) != 0) DrawWords(look);
    }

    void PlaceMark(Look look)
    {
        var m = look.Mark;
        double x = m.X * map.Scale, y = m.Y * map.Scale;
        if (m.Size > 0 && BoxOf(m.Icon, m.Frame) is { W: > 0, H: > 0 } box)
            RenderingServer.CanvasItemSetTransform(look.Root.Id, new Transform2D(0, new Vector2((float)(m.Size / box.W), (float)(m.Size / box.H)), 0, new Vector2((float)x, (float)y)));
        else RenderingServer.CanvasItemSetTransform(look.Root.Id, Move(x, y));
        if (m.HasLabel) RenderingServer.CanvasItemSetTransform(look.Label.Id, Move(x, y));
    }

    void DrawPictureOf(Look look)
    {
        var m = look.Mark;
        look.Under.Clear();
        look.Light.Clear();
        look.Over.Clear();
        look.Arrow.Clear();
        bool greyUnder = false, greyLight = false, greyOver = false;
        if (m.Icon == Pin) DrawPin(look.Under); else DrawRuns(look, PictureOf(m.Icon, m.Frame), ref greyUnder, ref greyLight, ref greyOver);
        TakeColour(look.Under, ref look.GreyUnder, greyUnder, shapeOfGrey);
        TakeColour(look.Over, ref look.GreyOver, greyOver, shapeOfGrey);
        TakeColour(look.Light, ref look.GreyLight, greyLight, shapeOfGreyLight, shapeOfLight);
        if (m.Icon == Boss && m.Frame != "die") DrawPicture(look.Over, pics.Get(BossIcon, 0), pics.PlaceOf(Entity + Boss, "icon") ?? Vector2.Zero);
        if (m.Icon == Player && m.Frame != "die") DrawPicture(look.Arrow, pics.Get(PlayerArrow, 0), Vector2.Zero);
    }

    /// <summary>The runs of a mark's picture, and which of its layers want no colours.</summary>
    void DrawRuns(Look look, MarkPicture p, ref bool greyUnder, ref bool greyLight, ref bool greyOver)
    {
        var m = look.Mark;
        double fps = pics.Fps(Entity + m.Icon), length = p.Frames / fps;
        foreach (var (picture, first, end) in p.Runs)
        {
            bool runs = p.Runs.Count > 1, under = false, light = false, over = false;
            foreach (var q in picture.Quads)
            {
                if (q.Tex == null) continue;
                var layer = q.Add ? look.Light : light ? look.Over : look.Under;
                ref bool sliced = ref under, grey = ref greyUnder;
                if (q.Add) { sliced = ref light; grey = ref greyLight; }
                else if (light) { sliced = ref over; grey = ref greyOver; }
                grey |= q.Grey;
                if (!sliced && runs) RenderingServer.CanvasItemAddAnimationSlice(layer.Id, length, first / fps, end / fps);
                sliced = true;
                DrawQuad(layer, q);
            }
            if (picture.Texts.Count > 0 && m.Rank != null) DrawText(look.Over, picture.Texts[0], m.Rank, Vector2.Zero, whole: true);
        }
    }

    /// <summary>Gives a layer of a mark the material without colours, or its own again: <paramref name="plain"/>, or its parent's.</summary>
    static void TakeColour(DrawLayer l, ref bool was, bool grey, ShaderMaterial without, ShaderMaterial plain = null)
    {
        if (grey == was) return;
        was = grey;
        RenderingServer.CanvasItemSetUseParentMaterial(l.Id, !grey && plain == null);
        RenderingServer.CanvasItemSetMaterial(l.Id, grey ? without.GetRid() : plain?.GetRid() ?? default);
    }

    static void DrawQuad(DrawLayer l, in PictureQuad q)
    {
        if (q.Turned) RenderingServer.CanvasItemAddSetTransform(l.Id, q.Xf);
        q.Tex.DrawRectRegion(l.Id, q.Dst, q.Src, q.Mul);
        if (q.Turned) RenderingServer.CanvasItemAddSetTransform(l.Id, Transform2D.Identity);
        if (!l.Pages.Contains(q.Tex)) l.Pages.Add(q.Tex);
    }

    // ---- the words at the marks

    void DrawWords(Look look)
    {
        var m = look.Mark;
        look.Label.Clear();
        if (m.HasLabel && pics.Get(LabelOf(m.Icon), 0).Texts is { Count: > 0 } texts) DrawCentred(look.Label, texts[0], m.Text, 0, texts[0].Rect.Position.Y);
        look.GuideArrow.Clear();
        look.GuideText.Clear();
        look.HasGuide = m.Guide != MinimapGuide.None;
        if (!look.HasGuide) { Reveal(look.Guide, false); return; }
        int guide = (int)m.Guide;
        DrawPicture(look.GuideArrow, pics.Get(GuideArrows, pics.FrameOf(GuideArrows, ArrowFrames[guide])), Vector2.Zero);
        if (TextIn(pics.Get(GuideWords, pics.FrameOf(GuideWords, WordFrames[guide])), "textField") is not { } t) return;
        // createGuideArrow gives the words to the label as html: a quest's are its sign (s_minimap_icon_quest_*), a picture
        var words = m.GuideText.AsSpan().IndexOfAny('<', '&') >= 0 ? LayOut(t, m.GuideText) : null;
        look.GuideWidth = words?.Width ?? MovieWidth(t, m.GuideText);
        var field = new Rect2(0, 0, (float)NativeMinimap.GuideTextWidth(look.GuideWidth), (float)NativeMinimap.GuideTextHeight);
        if (words != null) DrawText(look.GuideText, t, words, field);
        else DrawText(look.GuideText, t with { Rect = field }, m.GuideText, Vector2.Zero, whole: true);
    }

    void DrawCentred(DrawLayer l, PictureText t, string s, float x, float y)
    {
        float wide = FieldWidth(t, s);
        DrawText(l, Grown(t, wide, new Vector2(x - wide / 2, y)), s, Vector2.Zero, whole: true);
    }

    /// <summary>The width of a movie's field round a text.</summary>
    float FieldWidth(PictureText t, string s) => (float)MovieWidth(t, s) + 4;

    /// <summary>A centred field that has grown to both sides for its text, at another place: its left end is no whole unit any
    /// more, and its line stands by that.</summary>
    static PictureText Grown(PictureText t, float wide, Vector2 at) =>
        t with { Rect = new Rect2(at, wide, t.Rect.Size.Y), Start = new Vector2(t.Start.X - (wide - t.Rect.Size.X) / 2 / t.Scale.X, t.Start.Y) };

    void PlaceGuides()
    {
        foreach (var m in map.Guides)
        {
            var look = looks[m];
            var place = map.GuideOf(m, look.GuideWidth);
            Reveal(look.Guide, place != null);
            Reveal(look.GuideText, Names);
            if (place is not { } at) continue;
            RenderingServer.CanvasItemSetTransform(look.GuideArrow.Id, new Transform2D(Mathf.DegToRad((float)at.Turn), new Vector2((float)at.X, (float)at.Y)));
            RenderingServer.CanvasItemSetTransform(look.GuideText.Id, Move(at.TextX, at.TextY));
        }
    }

    // ---- the tooltip of the mark under the mouse

    float tipWide, tipHigh;

    void DrawTip()
    {
        tip.Clear();
        if (map.Tip == null || tipText == null) return;
        string html = map.TipText.Replace("\n", "<br>");
        var words = LayOut(tipText, html);
        double read = words.Width;
        if (!map.TipText.Contains('<'))
        {
            read = 0;
            foreach (string line in map.TipText.Split('\n')) read = Math.Max(read, MovieWidth(tipText, line));
        }
        float wide = (float)Math.Ceiling(read) + TipRoom;
        if (breaksTips && wide > TipMost) (words, wide) = (LayOut(tipText, html, TipMost - TipGutters), TipMost);
        (tipWide, tipHigh) = (Math.Max(TipLeast, wide + 2 * TipTextX), words.Height + TipRoom + 2 * TipTextY);
        DrawPicture(tip, pics.Stretch(Tooltip + "/m_panel", tipWide, tipHigh), Vector2.Zero);
        var field = new Rect2(TipTextX, TipTextY + (TipRoom - TipGutters) / 2, tipWide - 2 * TipTextX, words.Height + TipGutters);
        if (words.Count == 1 && !map.TipText.Contains('<')) DrawText(tip, tipText with { Rect = field }, map.TipText, Vector2.Zero, whole: true);
        else DrawText(tip, tipText, words, field);
        PlaceTip();
    }

    void PlaceTip()
    {
        if (map.Tip == null) return;
        var (x, y) = map.TipPlace(tipWide, tipHigh);
        RenderingServer.CanvasItemSetTransform(tip.Id, Move(x, y));
    }
}
