using System.Globalization;
using Godot;
using Ms2.Ui.Hud;
using Marks = Ms2.Ui.Hud.NativeMainInfo.Marks;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The main bar's middle, drawn from <see cref="NativeMainInfo"/>: HP, SP, EP and the job, or the mount with its two bars, and the
/// line of news over them. Each part is laid down once on an item of its own; what moves is that item's place, how much of it shows
/// and the cut of a fill. The state says which frame of the player's own movie file a part stands at, and its place, its size and its
/// pictures there are read from that file.
/// </summary>
public sealed partial class MainInfoCanvas : NativeWindowCanvas
{
    public const string Movie = "uimainplayerinfo";

    const string Body = "playerinfo_dialog_playerinfo", StatPart = "m_stat", Stat = Body + "/" + StatPart, HpPart = "m_hp", SpPart = "m_sp", EpPart = "m_ep", Ep = Stat + "/" + EpPart + "/gauge",
        JobPart = "m_job", JobIcon = Stat + "/" + JobPart + "/icon", BattlePart = "battle", Battle = Stat + "/" + JobPart + "/" + BattlePart, IconPart = "icon",
        InfinityPart = "m_infinity", SpName = "spTxt", WarningPart = "m_hpWarning", HitPart = "m_effect", EdgeLine = "line", Endless = "infinity",
        TagPart = "m_tag", MountPart = "m_ridee", Mount = Body + "/" + MountPart, LeavePart = "m_rideOff", FacePart = "m_renderTarget", MountNamePart = "m_rideeName",
        Gage = "m_gage", Front = "m_status", Trail = "m_leadstatus", FrontMask = "m_mask", TrailMask = "m_leadmask", FrontLight = "m_light", BarNumbers = "m_stat",
        News = "playerinfo_dialog_body/m_message", NewsText = "textField";
    static readonly string[] MountBarParts = ["m_rideeHP", "m_rideeSP"], Steps = ["step1", "step2"],
        NumberParts = ["hpTxt", SpName, "m_curHp", "m_maxHp", "m_curSp", "m_maxSp"];

    /// <summary>The unnamed children of the hexagon and of the mount's picture, in the file's order.</summary>
    const int StatGround = 0, HalfFill = 0, MountGround = 0, MountFrame = 2;
    /// <summary>The top of a half's fill, and how far over the fill's edge the bright line's own zero lies (it is turned).</summary>
    const float FillTop = -2, LineOver = 5;
    /// <summary>The frame in which the whole hexagon stands.</summary>
    const int Entered = 15;
    /// <summary>The news' middle, and how far left of the text its mark stands: 16, and half of the field's own margin of 24.</summary>
    const float NewsMiddle = 350, MarkRoom = 28;
    /// <summary>The frames of the endless light's own particle, counted from the light's frame <see cref="ParticleFrom"/>: it comes with
    /// the next one and is on its second frame there.</summary>
    const int ParticleFrom = 6, ParticleLast = 59;

    /// <summary>One of the two halves: its fill behind a cut that grows with it, and the line on the fill's edge.</summary>
    sealed class Half
    {
        public DrawLayer Place, Line, Endless;
        public Rid Cut;
        public float Wide, LineX;
        public OutlineRows Outline;
        public NativePicture LinePicture;
        public int LineAt = int.MinValue;
    }

    /// <summary>A bar of the mount: a front and a trail behind it, each cut by a box that moves.</summary>
    sealed class MountBar
    {
        public DrawLayer Place, TrailCut, FrontCut, Light, Numbers;
        public PartTrack At;
        public Rect2 TrailMask, FrontMask;
        public Transform2D LightAt;
        public PictureText Text;
        public string Path, Shown;
    }

    /// <summary>One of the hexagon's six texts, on an item of its own: a change of one draws only that one.</summary>
    sealed class Number
    {
        public DrawLayer Layer;
        public PictureText Text;
        public string Shown;
        public bool White;
    }

    /// <summary>One of the two lines of news.</summary>
    sealed class NewsLine
    {
        public DrawLayer Layer;
        public PartTrack At;
        public string Icon;
        public int Mark;
    }

    readonly NativeMainInfo state;
    readonly Half hp = new(), sp = new();
    readonly MountBar[] bars = [new(), new()];
    readonly NewsLine[] news = [new(), new()];
    Number[] numbers;
    NativePicture[][] epPictures;
    DrawLayer stat, warning, hit, job, jobIcon, battle, infinity, infinityAdded, ep, epAdded, tag, mount, face, leave, mountName;
    PartTrack statAt, hitAt, jobAt, battleAt, tagAt, mountAt, mountNameAt;
    PictureText tagText, mountNameText, newsText;
    float[] warningLight;
    Transform2D infinityAt, leaveAt;
    Vector2[] faceOutline;
    int infinityDrawn = -1, leaveDrawn = -1;

    public MainInfoCanvas(NativeMainInfo state, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, state, assets, art, image, missing)
    {
        this.state = state;
        Name = "MainInfoCanvas";
    }

    // ---- the pictures

    /// <summary>The middle's pictures, flattened before it is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        Unnamed(pics, Stat, "ground", StatGround);
        foreach (string half in new[] { HpPart, SpPart })
        {
            Unnamed(pics, Stat + "/" + half, "fill", HalfFill);
            pics.Get($"{Stat}/{half}/{EdgeLine}", 0);
        }
        Only(pics, Stat + "/" + SpPart, Endless);
        Warning(pics);
        pics.Get(Stat + "/" + HitPart, 0);
        Numbers(pics);
        for (int f = 1; f < pics.Timeline(Stat + "/" + InfinityPart).Frames; f++) Infinity(pics, f);
        for (int i = 0; i < NativeMainInfo.EpGauges; i++)
            for (int f = 0; f < pics.Timeline(Ep + i).Frames; f++) EpPicture(pics, i, f);
        TagField(pics);
        Unnamed(pics, Mount, "ground", MountGround);
        Unnamed(pics, Mount, "frame", MountFrame);
        Rests(pics, Mount + "/" + LeavePart);
        pics.Get(Body + "/" + MountNamePart, 0);
        foreach (string bar in MountBarParts)
        {
            string path = Body + "/" + bar;
            BarBack(pics, path);
            foreach (string part in new[] { Front, Trail }) Only(pics, path + "/" + Gage, part);
            pics.Get($"{path}/{Gage}/{FrontLight}", 0);
        }
        pics.Get(News + "/" + Steps[0], 0);
        foreach (string step in Steps) Rests(pics, $"{News}/{step}/{IconPart}");
    }

    static NativePicture Numbers(NativePictures pics) => pics.Part(Stat, "numbers", (name, _) => Array.IndexOf(NumberParts, name) >= 0, 0, Transform2D.Identity);
    static NativePicture TagField(NativePictures pics) => pics.Part(Body, "tag", (name, _) => name == TagPart, Entered, Transform2D.Identity);
    static NativePicture BarBack(NativePictures pics, string bar) => pics.Part(bar, "back", (name, _) => name != Gage, 0, Transform2D.Identity);
    static NativePicture EpPicture(NativePictures pics, int i, int frame) =>
        pics.Get(Ep + i, frame, pics.TransformOf(Stat + "/" + EpPart, "gauge" + i) ?? Transform2D.Identity);
    static NativePicture Infinity(NativePictures pics, int frame) =>
        pics.Get(Stat + "/" + InfinityPart, frame, Transform2D.Identity, Math.Clamp(frame - ParticleFrom, 0, ParticleLast));

    /// <summary>The light of a low HP at each of its frames, and how bright the picture is in each: only that changes.</summary>
    static (NativePicture Picture, float[] Light) Warning(NativePictures pics)
    {
        string path = Stat + "/" + WarningPart;
        var light = new float[pics.Timeline(path).Frames];
        NativePicture best = null;
        float most = 0;
        for (int f = 0; f < light.Length; f++)
        {
            var p = pics.Get(path, f);
            light[f] = p.Quads.Count > 0 ? p.Quads[0].Mul.A : 0;
            if (light[f] > most) (best, most) = (p, light[f]);
        }
        for (int f = 0; f < light.Length && most > 0; f++) light[f] /= most;
        return (best, light);
    }

    /// <summary>A job's frame of a clip of job marks.</summary>
    NativePicture JobMark(string path)
    {
        var labels = pics.Timeline(path).Labels;
        return labels.TryGetValue("_" + state.Job.ToString(CultureInfo.InvariantCulture), out int frame) || labels.TryGetValue("_0", out frame) ? pics.Get(path, frame) : null;
    }

    // ---- the parts, once

    protected override void Make()
    {
        var places = new PicturePlaces(pics);
        PartTrack Track(string symbol, string part) => PartTrack.Of(places, symbol, part);

        // the hexagon
        (statAt, hitAt, jobAt, battleAt) = (Track(Body, StatPart), Track(Stat, HitPart), Track(Stat, JobPart), Track(Battle, IconPart));
        stat = NewLayer();
        DrawPicture(NewLayer(stat), Unnamed(pics, Stat, "ground", StatGround), Vector2.Zero);
        MakeHalf(sp, SpPart);
        MakeHalf(hp, HpPart);
        warning = NewLayer(stat, true);
        Put(warning, pics.TransformOf(Stat, WarningPart));
        (var glare, warningLight) = Warning(pics);
        if (glare != null) DrawPicture(warning, glare, Vector2.Zero, true);
        hit = NewLayer(stat);
        DrawPicture(hit, pics.Get(Stat + "/" + HitPart, 0), Vector2.Zero);
        job = NewLayer(stat);
        jobIcon = NewLayer(job);
        Put(jobIcon, pics.TransformOf(Stat + "/" + JobPart, IconPart));
        var fight = NewLayer(job);
        Put(fight, pics.TransformOf(Stat + "/" + JobPart, BattlePart));
        battle = NewLayer(fight);
        infinity = NewLayer(stat);
        infinityAdded = NewLayer(stat, true);
        infinityAt = pics.TransformOf(Stat, InfinityPart) ?? Transform2D.Identity;
        Put(infinity, infinityAt);
        Put(infinityAdded, infinityAt);
        numbers = Numbers(pics).Texts.Select(t => new Number { Layer = NewLayer(stat), Text = t }).ToArray();
        ep = NewLayer(stat);
        epAdded = NewLayer(stat, true);
        foreach (var l in new[] { ep, epAdded }) Put(l, pics.TransformOf(Stat, EpPart));
        epPictures = new NativePicture[NativeMainInfo.EpGauges][];
        for (int i = 0; i < epPictures.Length; i++) epPictures[i] = new NativePicture[pics.Timeline(Ep + i).Frames];

        // the name line, and the mount
        tagAt = Track(Body, TagPart);
        tag = NewLayer();
        tagText = TagField(pics).Texts.Find(t => t.Name == TagPart);
        MakeBar(bars[1], MountBarParts[1], places);
        MakeBar(bars[0], MountBarParts[0], places);
        mountAt = Track(Body, MountPart);
        mount = NewLayer();
        DrawPicture(NewLayer(mount), Unnamed(pics, Mount, "ground", MountGround), Vector2.Zero);
        face = NewLayer(mount);
        faceOutline = pics.MaskOf(Mount);
        DrawPicture(NewLayer(mount), Unnamed(pics, Mount, "frame", MountFrame), Vector2.Zero);
        leave = NewLayer(mount);
        leaveAt = pics.TransformOf(Mount, LeavePart) ?? Transform2D.Identity;
        Put(leave, leaveAt);
        mountNameAt = Track(Body, MountNamePart);
        mountName = NewLayer();
        if (pics.Get(Body + "/" + MountNamePart, 0) is { Texts.Count: > 0 } named) mountNameText = named.Texts[0];

        // the news
        newsText = pics.Get(News + "/" + Steps[0], 0).Texts.Find(t => t.Name == NewsText)?.Inside;
        for (int i = 0; i < news.Length; i++)
            (news[i].Layer, news[i].At, news[i].Icon) = (NewLayer(), Track(News, Steps[i]), $"{News}/{Steps[i]}/{IconPart}");
        newsAt = pics.PlaceOf("playerinfo_dialog_body", "m_message") - pics.PlaceOf("playerinfo_dialog_body", "m_playerInfo") ?? Vector2.Zero;
    }

    Vector2 newsAt;

    void MakeHalf(Half h, string part)
    {
        string path = Stat + "/" + part;
        h.Place = NewLayer(stat);
        Put(h.Place, pics.TransformOf(Stat, part));
        var fill = NewLayer(h.Place);
        var picture = Unnamed(pics, path, "fill", HalfFill);
        h.Cut = fill.Cut(default);
        picture.Draw(h.Cut, Vector2.Zero);
        Keep(fill, picture);
        h.Wide = picture.Bounds.End.X;
        h.LinePicture = pics.Get(path + "/" + EdgeLine, 0);
        h.LineX = pics.PlaceOf(path, EdgeLine)?.X ?? 0;
        h.Line = NewLayer(h.Place);
        if (pics.MaskOf(path) is { } outline) h.Outline = new OutlineRows(Array.ConvertAll(outline, p => (double)p.X), Array.ConvertAll(outline, p => (double)p.Y));
        if (part != SpPart) return;
        h.Endless = NewLayer(h.Place);
        DrawPicture(h.Endless, Only(pics, path, Endless), Vector2.Zero);
    }

    void MakeBar(MountBar b, string part, PicturePlaces places)
    {
        b.Path = Body + "/" + part;
        string gage = b.Path + "/" + Gage;
        b.At = PartTrack.Of(places, Body, part);
        b.Place = NewLayer();
        var back = BarBack(pics, b.Path);
        DrawPicture(NewLayer(b.Place), back, Vector2.Zero);
        var place = NewLayer(b.Place);
        Put(place, pics.TransformOf(b.Path, Gage));
        (b.TrailMask, b.FrontMask) = (pics.BoundsOf(gage, TrailMask) ?? default, pics.BoundsOf(gage, FrontMask) ?? default);
        b.TrailCut = CutLayer(place);
        DrawPicture(NewLayer(b.TrailCut), Only(pics, gage, Trail), Vector2.Zero);
        b.FrontCut = CutLayer(place);
        var front = NewLayer(b.FrontCut);
        // the file has a black shape of the front's size under it, so that the trail does not shine through
        if (pics.BoundsOf(gage, Front) is { } under) RenderingServer.CanvasItemAddRect(front.Id, under, Colors.Black, false);
        DrawPicture(front, Only(pics, gage, Front), Vector2.Zero);
        b.Light = NewLayer(b.FrontCut, true);
        b.LightAt = pics.TransformOf(gage, FrontLight) ?? Transform2D.Identity;
        DrawPicture(b.Light, pics.Get(gage + "/" + FrontLight, 0), Vector2.Zero);
        var words = NewLayer(b.Place);
        foreach (var t in back.Texts)
            if (t.Name == BarNumbers) b.Text = t;
            else DrawText(words, t, t.Initial is { } key && key.StartsWith('$') ? assets.Str(key) : t.Initial, Vector2.Zero);
        b.Numbers = NewLayer(b.Place);
    }

    /// <summary>An item that shows of the items under it only what lies in its box, which moves.</summary>
    DrawLayer CutLayer(DrawLayer under)
    {
        var l = NewLayer(under);
        RenderingServer.CanvasItemSetCustomRect(l.Id, true, default);
        RenderingServer.CanvasItemSetClip(l.Id, true);
        return l;
    }

    static void Keep(DrawLayer l, NativePicture p)
    {
        foreach (var q in p.Quads) if (q.Tex != null && !l.Pages.Contains(q.Tex)) l.Pages.Add(q.Tex);
    }

    // ---- drawing

    protected override void Fill()
    {
        var what = state.TakeMarks();
        if (what == Marks.All) ForgetTexts();                                   // another size of the screen or of the text
        if ((what & (Marks.Info | Marks.Tag | Marks.Mount)) != 0) PlaceInfo();
        if ((what & Marks.Shake) != 0) { Put(hit, hitAt[state.StatFrame]); Put(job, jobAt[state.StatFrame]); }
        if ((what & Marks.Hp) != 0) PlaceFill(hp, state.Hp.Height);
        if ((what & Marks.Sp) != 0) PlaceFill(sp, state.Sp.Height);
        if ((what & Marks.Warning) != 0) PlaceWarning();
        if ((what & Marks.Ep) != 0) DrawEp();
        if ((what & (Marks.Numbers | Marks.Infinity)) != 0) DrawNumbers();
        if ((what & Marks.Job) != 0) DrawJob();
        if ((what & Marks.Battle) != 0) Put(battle, battleAt[state.BattleFrame]);
        if ((what & Marks.Infinity) != 0) DrawInfinity();
        if ((what & Marks.Tag) != 0) DrawTag();
        if ((what & Marks.Mount) != 0) DrawMountName();
        if ((what & Marks.MountHp) != 0) PlaceBar(bars[0], state.MountHp, state.MountHpText);
        if ((what & Marks.MountSp) != 0) PlaceBar(bars[1], state.MountSp, state.MountSpText);
        if ((what & Marks.Leave) != 0) DrawLeave();
        if ((what & Marks.Picture) != 0) DrawFace();
        if ((what & Marks.Lines) != 0) { DrawNews(news[0], state.Message.Coming); DrawNews(news[1], state.Message.Going); }
        if ((what & (Marks.Message | Marks.Lines)) != 0) PlaceNews();
        state.Drawn();
    }

    void PlaceInfo()
    {
        int f = state.InfoFrame;
        Put(stat, statAt[f]);
        // the text is drawn where the line stands when all is in
        var (here, home) = (tagAt[f], tagAt[Entered]);
        Put(tag, here with { X = here.X - home.X, Y = here.Y - home.Y }, state.TagShown);
        foreach (var b in bars) Put(b.Place, b.At[f], state.OnMount);
        Put(mount, mountAt[f], state.OnMount);
        Put(mountName, mountNameAt[f], state.NameShown);
    }

    /// <summary>A half's fill, and the line on its edge. The movie cuts the line with the hexagon's outline, which is no box: it is drawn
    /// row by row, each as wide as the outline is there.</summary>
    static void PlaceFill(Half h, double height)
    {
        RenderingServer.CanvasItemSetCustomRect(h.Cut, true, new Rect2(0, FillTop, h.Wide, (float)height));
        int at = (int)Math.Floor(height);
        if (at == h.LineAt) return;
        h.LineAt = at;
        float edge = at + LineOver;
        Put(h.Line, new Transform2D(new Vector2(-1, 0), new Vector2(0, -1), new Vector2(h.LineX, edge)));
        h.Line.Clear();
        foreach (var q in h.LinePicture.Quads)
        {
            if (q.Tex == null) continue;
            h.Line.Pages.Add(q.Tex);
            float share = q.Src.Size.Y / q.Dst.Size.Y, across = q.Src.Size.X / q.Dst.Size.X;
            for (int row = 0; row < q.Dst.Size.Y; row++)
            {
                float y = q.Dst.Position.Y + row;
                if (h.Outline == null || h.Outline.At(edge - y - .5) is not var (left, right)) continue;
                float x0 = Math.Max(q.Dst.Position.X, h.LineX - (float)right), x1 = Math.Min(q.Dst.End.X, h.LineX - (float)left);
                if (x1 <= x0) continue;
                q.Tex.DrawRectRegion(h.Line.Id, new Rect2(x0, y, x1 - x0, 1),
                    new Rect2(q.Src.Position + new Vector2((x0 - q.Dst.Position.X) * across, row * share), (x1 - x0) * across, share), q.Mul, clipUV: false);
            }
        }
    }

    void PlaceWarning()
    {
        float light = state.WarningShown && state.WarningFrame < warningLight.Length ? warningLight[state.WarningFrame] : 0;
        RenderingServer.CanvasItemSetVisible(warning.Id, light > 0);
        if (light > 0) RenderingServer.CanvasItemSetModulate(warning.Id, new Color(1, 1, 1, light));
    }

    void DrawEp()
    {
        ep.Clear();
        epAdded.Clear();
        for (int i = 0; i < NativeMainInfo.EpGauges; i++)
        {
            int f = state.EpFrame(i);
            var p = epPictures[i][f] ??= EpPicture(pics, i, f);
            DrawPicture(ep, p, Vector2.Zero);
            if (p.HasAdd) DrawPicture(epAdded, p, Vector2.Zero, true);
        }
    }

    void ForgetTexts()
    {
        foreach (var n in numbers) n.Shown = null;
        foreach (var b in bars) b.Shown = null;
    }

    /// <summary>How many of the middle's numbers and words were drawn so far.</summary>
    internal int TextsDrawn { get; private set; }

    void DrawNumbers()
    {
        foreach (var n in numbers)
        {
            string shown = n.Text.Name switch
            {
                "m_curHp" => state.HpText, "m_maxHp" => state.MaxHpText, "m_curSp" => state.SpText, "m_maxSp" => state.MaxSpText,
                _ => n.Text.Initial is { } key && key.StartsWith('$') ? assets.Str(key) : n.Text.Initial,
            };
            bool white = n.Text.Name == SpName && state.InfinityShown;          // the movie's word turns white while SP is endless
            if (shown == n.Shown && white == n.White) continue;
            (n.Shown, n.White) = (shown, white);
            n.Layer.Clear();
            DrawText(n.Layer, n.Text, shown, Vector2.Zero, white ? Colors.White : null);
            TextsDrawn++;
        }
    }

    void DrawJob()
    {
        jobIcon.Clear();
        battle.Clear();
        if (JobMark(JobIcon) is { } icon) DrawPicture(jobIcon, icon, Vector2.Zero);
        if (JobMark(Battle + "/" + IconPart) is { } big) DrawPicture(battle, big, Vector2.Zero);
    }

    void DrawInfinity()
    {
        int f = state.InfinityFrame;
        RenderingServer.CanvasItemSetVisible(sp.Endless.Id, state.InfinityShown);
        if (f == infinityDrawn) return;
        infinityDrawn = f;
        infinity.Clear();
        infinityAdded.Clear();
        if (f <= 0) return;
        var p = Infinity(pics, f);                 // its light starts additive and goes on as a plain picture
        DrawPicture(infinity, p, Vector2.Zero);
        if (p.HasAdd) DrawPicture(infinityAdded, p, Vector2.Zero, true);
    }

    void DrawTag()
    {
        tag.Clear();
        if (tagText == null) return;
        DrawText(tag, tagText, state.Tag, Vector2.Zero);
        float wide = DrawnWidth(tagText, state.Tag);
        state.TagLetters = new(tagText.Rect.GetCenter().X - wide / 2, tagText.Rect.Position.Y, wide, tagText.Rect.Size.Y);
    }

    void DrawMountName()
    {
        mountName.Clear();
        if (mountNameText != null) DrawText(mountName, mountNameText, state.MountName, Vector2.Zero);
    }

    void PlaceBar(MountBar b, BarFill fill, string numbers)
    {
        RenderingServer.CanvasItemSetCustomRect(b.TrailCut.Id, true, new Rect2(b.TrailMask.Position, (float)fill.Trail, b.TrailMask.Size.Y));
        RenderingServer.CanvasItemSetCustomRect(b.FrontCut.Id, true, new Rect2(b.FrontMask.Position, (float)fill.Front, b.FrontMask.Size.Y));
        bool lit = fill.Light > 0;
        RenderingServer.CanvasItemSetVisible(b.Light.Id, lit);
        if (lit)
        {
            Put(b.Light, new Transform2D(b.LightAt.X, b.LightAt.Y, new Vector2(b.FrontMask.Position.X + (float)fill.Front, b.LightAt.Origin.Y)));
            RenderingServer.CanvasItemSetModulate(b.Light.Id, new Color(1, 1, 1, (float)fill.Light));
        }
        if (numbers == b.Shown) return;
        b.Shown = numbers;
        b.Numbers.Clear();
        if (b.Text == null) return;
        DrawText(b.Numbers, b.Text, numbers, Vector2.Zero);
        TextsDrawn++;
    }

    void DrawLeave()
    {
        if (state.LeaveFrame == leaveDrawn) return;
        leaveDrawn = state.LeaveFrame;
        leave.Clear();
        DrawPicture(leave, pics.Get(Mount + "/" + LeavePart, state.LeaveFrame), Vector2.Zero);
    }

    /// <summary>For the harness: the mount's face is drawn, with this picture.</summary>
    public bool ShowsFace(Rid picture) => IsVisibleInTree() && state.PictureShown && face?.Pages.Exists(p => p.GetRid() == picture) == true;

    /// <summary>The mount's face, inside the outline the movie cuts it with.</summary>
    void DrawFace()
    {
        face.Clear();
        if (!state.PictureShown || faceOutline == null || image(state.FaceImage) is not { } picture) return;
        face.Pages.Add(picture);
        var (at, size) = (pics.PlaceOf(Mount, FacePart) ?? Vector2.Zero, picture.GetSize());
        RenderingServer.CanvasItemAddPolygon(face.Id, faceOutline, new[] { Colors.White }, Array.ConvertAll(faceOutline, p => (p - at) / size), picture.GetRid());
    }

    void DrawNews(NewsLine l, MessageLine.Line line)
    {
        l.Layer.Clear();
        if (pics.Timeline(l.Icon).Labels.TryGetValue(line.Kind ?? "", out int mark)) l.Mark = mark;     // an unknown kind keeps the last mark
        if (line.Empty || newsText == null) return;
        float wide = DrawText(l.Layer, newsText, line.Text, Vector2.Zero, middle: true);
        DrawPicture(l.Layer, pics.Get(l.Icon, l.Mark), new Vector2(NewsMiddle - wide / 2 - MarkRoom, pics.PlaceOf(News + "/" + Steps[0], IconPart)?.Y ?? 0));
    }

    void PlaceNews()
    {
        int f = state.Message.Running ? state.Message.Frame : 0;
        foreach (var l in news)
        {
            var at = l.At[f];
            Put(l.Layer, at with { X = at.X + newsAt.X, Y = at.Y + newsAt.Y - (float)state.MessageLift }, f > 0);
        }
    }
}
