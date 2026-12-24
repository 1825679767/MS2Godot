using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The map of the world map's windows, the desktop's and the one for fingers: the fields' pictures, what stands on them and what flies
/// over them, in one layer that is moved and scaled as a whole. Dragging and zooming draw nothing again; the names are drawn again,
/// sharp, when the map rests at another scale. A field is drawn when it first comes near the view. The pictures of fields are read and
/// decoded on a worker, those in the middle of the view first.
/// </summary>
public sealed class MapPainter
{
    const string Icon = "worldmapicon_", Star = "UIWorldMapDialog_fla.icon_achivementstar_46", Tag = "UIWorldMapDialog_nametag_", EventTag = "UIWorldMapDialog_eventtag_",
        Rank = "worldMapIcon_Ranking", Progress = "worldMapIcon_questProgress", ProgressLight = "worldMapIcon_questProgress_effect", Found = "worldMapIncon_field_search",
        Fortress = "UIWorldmapDialog_SkyFortress", Hunter = "UIWorldmapDialog_CrimsonBalog";
    static readonly string[] Lights = { "UIWorldMapDialog_fla.map1OverEffect02_187", "UIWorldMapDialog_fla.map2OverEffect02_193", "UIWorldMapDialog_fla.mapOverEffect02_199", "UIWorldMapDialog_fla.map4OverEffect02_206" };
    static readonly string[] Shadows = { "Shadow_tile_1x1", "Shadow_tile_2x2", "Shadow_tile_3x3", "Shadow_tile_4x4" };
    static readonly string[] Grounds = { "IconTile1x1", "IconTile2x2", "IconTile3x3", "IconTile3x3Town", "IconTile4x4" };
    static readonly string[] Tags = { "collection", "diamond_blue", "gear_brown", "prison_black", "ribbon_red", "ribbonband_yellow", "shield_blue", "square_brown" };
    /// <summary>The frame the quest sign of each kind rests at.</summary>
    static readonly int[] QuestFrames = { 9, 58, 29, 49, 68, 39, 89, 9, 78, 100, 19 };
    const int Turns = 32, StarOff = 5, FoundFrame = 13, TagSealed = 9, TagOpen = 4, PortalFrame = 79;
    /// <summary>The light of a sign of progress, from the sign: on the smallest fields it lies a little lower.</summary>
    static Vector2 LightFrom(MapField f) => new(0, f.Size == 1 ? 3 : 0);
    /// <summary>How far around the view fields are drawn ahead, in the window's units, and how many names are drawn anew in a frame.</summary>
    const double Ahead = 160;
    const int NamesAFrame = 40;
    /// <summary>The files that are read at once.</summary>
    const int Reads = 3;

    /// <summary>A field's layers, and what they show.</summary>
    sealed class Spot
    {
        public DrawLayer Ground, Marks, Light, Glow;
        public string Image;
        public bool Waiting, Drawn, Cloud;
        public float At;            // the map's scale its texts were drawn for
        public UiAssets.ImageLoad Load;
    }

    readonly NativeWindowCanvas canvas;
    readonly NativePictures pics;
    readonly TextPainter text;
    readonly WorldMapState map;
    readonly UiAssets assets;
    readonly List<Spot> spots = new();
    /// <summary>The fields that are drawn: a picture that arrives finds its own one while the map already has another world's.</summary>
    readonly List<MapField> shown = new();
    readonly List<(DrawLayer Body, DrawLayer Marks)> flying = new();
    readonly DrawLayer all, grounds, shadows, pulse, pulseGlow, leftGlow, overGlow, marks, above, flights, clouds;
    readonly NativeWindowCanvas.Part over, left, taxi;
    readonly PictureText[] names = new PictureText[Grounds.Length];
    MapField overField, leftField, taxiField;
    readonly DrawLayer[] pulses, pulseBody;
    int count, reading;
    double cloudFrame;
    bool stale, dropped, cloudy;

    /// <param name="view">The layer that cuts the map to its view.</param>
    public MapPainter(NativeWindowCanvas canvas, NativePictures pics, TextPainter text, UiAssets assets, WorldMapState map, DrawLayer view)
    {
        (this.canvas, this.pics, this.text, this.assets, this.map) = (canvas, pics, text, assets, map);
        all = canvas.NewLayer(false, view);
        // the shadows of all fields lie under all fields: they reach over the neighbours
        shadows = canvas.NewLayer(false, all);
        grounds = canvas.NewLayer(false, all);
        pulse = canvas.NewLayer(false, all);
        pulseGlow = canvas.NewLayer(true, all);
        left = canvas.NewPart(Lights[0], 0, p => DrawLight(p, leftField, leftGlow), canvas.NewLayer(false, all));
        leftGlow = canvas.NewLayer(true, all);
        over = canvas.NewPart(Lights[0], 0, p => DrawLight(p, overField, overGlow), canvas.NewLayer(false, all));
        overGlow = canvas.NewLayer(true, all);
        marks = canvas.NewLayer(false, all);
        above = canvas.NewLayer(false, all);
        taxi = canvas.NewPart(Icon + "taxi", 0, DrawTaxi, above);
        flights = canvas.NewLayer(false, all);
        clouds = canvas.NewLayer(false, all);
        left.Of = over.Of = taxi.Of = pics;
        (pulseBody, pulses) = (new[] { pulse }, new[] { pulse, pulseGlow });
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Vector2 At((double X, double Y) p) => new((float)p.X, (float)p.Y);

    // ---- the pictures

    static readonly Func<string, string, bool> Body = static (n, c) => n is null;
    internal static NativePicture TagOf(NativePictures p, string tag, int frame) => p.Get(Tag + tag, frame);
    static NativePicture Flight(NativePictures p, int type, int frame) => p.Part(type == 1 ? Fortress : Hunter, "body", Body, frame, Transform2D.Identity);
    internal static string TagName(string tag) => Array.IndexOf(Tags, tag) >= 0 ? tag : "ribbonband_yellow";

    /// <summary>The marks that move for as long as they show, how many of their frames there are, and every which of them is drawn.
    /// <paramref name="From"/>: the frame of the clips inside that the first one is.</summary>
    readonly record struct Loop(string Symbol, int First, int Frames, int Step, bool Inside, int From = 1);
    static readonly Loop SelfLoop = new(Icon + "mypc", 0, 80, 2, true), GateLoop = new(Icon + "shadowgate", 0, 60, 2, true), PortalLoop = new(Icon + "potal", PortalFrame, 360, 3, true),
        ProgressLoop = new(Progress, 0, 49, 1, false), ProgressLightLoop = new(ProgressLight, 0, 49, 1, false);
    static readonly Loop[] Loops = { SelfLoop, GateLoop, PortalLoop, ProgressLoop, ProgressLightLoop };
    // the bars of the busiest fields stand at their full height after 17 frames, the light on them turns for as long as they show
    static readonly string[] Ranks = { "1st", "2nd", "3rd", "none" };
    static Loop RankLoop(NativePictures p, string rank) => new(Rank, p.State(Rank, rank).End, 55, 3, true, 40);
    // the frame 0 of the clips inside stands for one that does not move
    static NativePicture LoopFrame(NativePictures p, in Loop l, int f) =>
        l.Inside ? p.Get(l.Symbol, l.First, Transform2D.Identity, f + l.From) : p.Get(l.Symbol, l.First + f);

    public static void Ask(NativePictures p)
    {
        foreach (string s in Shadows) p.Get(s);
        foreach (string s in Lights) for (int f = p.FrameOf(s, "over_start"); f < p.Timeline(s).Frames; f++) p.Get(s, f);
        foreach (string s in Grounds) p.Part(s, "name", static (n, _) => n == "m_fieldName", 0, Transform2D.Identity);
        foreach (string s in Tags) { TagOf(p, s, TagOpen); TagOf(p, s, TagSealed); }
        foreach (string s in new[] { "party", "buddy", "myhome", "pvp" }) p.Get(Icon + s);
        foreach (string s in new[] { "taxi", "goodTaxi", "cashTaxi" }) foreach (string state in p.Timeline(Icon + s).Labels.Keys)
        {
            var (first, end) = p.State(Icon + s, state);
            for (int f = state is "over" or "press" ? first : end; f <= end; f++) p.Get(Icon + s, f);
        }
        foreach (string s in new[] { "dungeon", "functionNpc" }) foreach (string state in p.Timeline(Icon + s).Labels.Keys) p.Get(Icon + s, p.State(Icon + s, state).End);
        foreach (int f in p.Timeline(Icon + "dungeon_gate").Labels.Values) p.Get(Icon + "dungeon_gate", f);
        foreach (int f in QuestFrames) p.Get(Icon + "quest", f);
        foreach (int f in new[] { 0, StarOff }) p.Get(Star, f);
        foreach (string rank in Ranks) for (var l = (Loop: RankLoop(p, rank), F: 0); l.F < l.Loop.Frames; l.F += l.Loop.Step) LoopFrame(p, l.Loop, l.F);
        p.Get(Found, FoundFrame);
        foreach (string kind in WorldMapMarks.EventLooks.Keys) p.Get(EventTag + kind);
        foreach (var l in Loops) for (int f = 0; f < l.Frames; f += l.Step) LoopFrame(p, l, f);
        for (int f = 0; f < Turns; f++) { Flight(p, 1, f); Flight(p, 2, f); }
    }

    // ---- where the map is

    /// <summary>The map moved, or its scale changed.</summary>
    public void Place()
    {
        var v = map.View;
        RenderingServer.CanvasItemSetTransform(all.Id, new Transform2D(new Vector2((float)v.Scale, 0), new Vector2(0, (float)v.Scale), At(v.X, v.Y)));
        DrawNear(false);
    }

    bool Near(MapField f)
    {
        var v = map.View;
        var (x, y) = v.WindowPoint(f.X, f.Y);
        return x > v.Left - Ahead - f.Width * v.Scale && y > v.Top - Ahead - f.Height * v.Scale && x < v.Left + v.Width + Ahead && y < v.Top + v.Height + Ahead;
    }

    /// <summary>Draws the fields that came near and are not drawn, and when the map rests those whose names were drawn for another
    /// scale, some in each frame.</summary>
    void DrawNear(bool inFrame)
    {
        float scale = (float)map.View.Scale;
        bool rests = map.View.Rests;
        int again = NamesAFrame;
        stale = false;
        for (int i = 0; i < count; i++)
        {
            var s = spots[i];
            if (s.Drawn && s.At == scale) continue;
            var f = shown[i];
            if (!Near(f)) continue;
            if (s.Drawn && (!rests || !inFrame || again-- <= 0)) { stale = true; continue; }
            DrawMarks(s, f, rests ? scale : s.At > 0 ? s.At : scale);
        }
        Read();
    }

    /// <summary>Names wait for being drawn anew, or clouds float.</summary>
    public bool Moves => cloudy || stale && map.View.Rests;
    public void Move(double delta)
    {
        if (cloudy)
        {
            cloudFrame = (cloudFrame + delta * pics.Rate) % (WorldMapMarks.CloudDown + WorldMapMarks.CloudUp);
            RenderingServer.CanvasItemSetTransform(clouds.Id, new Transform2D(0, new Vector2(0, (float)WorldMapMarks.CloudY(cloudFrame))));
        }
        if (stale && map.View.Rests) { DrawNear(true); TextPainter.End(); }
    }

    // ---- the fields

    /// <summary>Other fields show.</summary>
    public void Fields()
    {
        shown.Clear();
        shown.AddRange(map.Fields);
        var fields = shown;
        shadows.Clear();
        cloudy = false;
        for (int i = 0; i < fields.Count; i++)
        {
            if (i == spots.Count) spots.Add(new Spot { Ground = canvas.NewLayer(false, grounds), Marks = canvas.NewLayer(false, marks) });
            var (s, f) = (spots[i], fields[i]);
            Drop(s);
            s.Ground.Clear();
            s.Marks.Clear();
            s.Light?.Clear();
            s.Glow?.Clear();
            s.Drawn = false;
            s.Image = f.Image;
            s.Waiting = f.Image.Length > 0;
            if (s.Cloud != f.Cloud) RenderingServer.CanvasItemSetParent(s.Ground.Id, ((s.Cloud = f.Cloud) ? clouds : grounds).Id);
            cloudy |= f.Cloud;
            if (f.Shadow) NativeWindowCanvas.DrawPicture(shadows, pics.Get(Shadows[Math.Min(f.Size, 4) - 1]), At(f.X, f.Y));
        }
        for (int i = fields.Count; i < count; i++)
        {
            var s = spots[i];
            Drop(s);
            s.Ground.Clear(); s.Marks.Clear(); s.Light?.Clear(); s.Glow?.Clear();
            (s.Drawn, s.Waiting) = (false, false);
        }
        count = fields.Count;
        (overField, leftField, taxiField) = (null, null, null);
        NativeWindowCanvas.Hide(over); NativeWindowCanvas.Hide(left); NativeWindowCanvas.Hide(taxi);
        leftGlow.Clear(); overGlow.Clear();
        above.Clear();
        DrawPulses();
        DrawNear(false);
    }

    /// <summary>Some fields have another picture now; the old one stands until it is read.</summary>
    void Pictures()
    {
        for (int i = 0; i < count; i++)
        {
            var s = spots[i];
            if (s.Image == shown[i].Image) continue;
            Drop(s);
            s.Image = shown[i].Image;
            s.Waiting = s.Image.Length > 0;
        }
        Read();
    }

    /// <summary>What stands on the fields changed.</summary>
    public void Marks()
    {
        for (int i = 0; i < count; i++) spots[i].Drawn = false;
        DrawPulses();
        DrawNear(false);
        Pictures();
    }

    void Drop(Spot s)
    {
        if (s.Load == null) return;
        UiAssets.DropImage(s.Load);
        s.Load = null;
        reading--;
    }

    /// <summary>Asks for the pictures that are missing: the nearest to the middle of the view first, a few at once.</summary>
    void Read()
    {
        while (!dropped && reading < Reads)
        {
            var v = map.View;
            var (mx, my) = v.MapPoint(v.Left + v.Width / 2, v.Top + v.Height / 2);
            int next = -1;
            double least = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (!spots[i].Waiting) continue;
                var f = shown[i];
                double dx = f.X + f.Width / 2 - mx, dy = f.Y + f.Height / 2 - my, far = dx * dx + dy * dy;
                if (far < least) (least, next) = (far, i);
            }
            if (next < 0) return;
            var s = spots[next];
            s.Waiting = false;
            string image = s.Image;
            var tex = assets.ImageSoon(ChatEmoticonTable.ResourceImageEntry(image), t => Arrived(s, image, t), out var load);
            if (load != null) { s.Load = load; reading++; }
            else ShowGround(s, shown[next], tex);
        }
    }

    void Arrived(Spot s, string image, Texture2D tex)
    {
        if (dropped || s.Load == null || s.Image != image) return;
        s.Load = null;
        reading--;
        int i = spots.IndexOf(s);
        if (i >= 0 && i < count) ShowGround(s, shown[i], tex);
        Read();
    }

    static void ShowGround(Spot s, MapField f, Texture2D tex)
    {
        s.Ground.Clear();
        if (tex == null) return;
        s.Ground.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(s.Ground.Id, new Rect2(At(f.X, f.Y), tex.GetSize()), tex.GetRid());
    }

    /// <summary>The pictures of all fields are there, for a check.</summary>
    public bool Complete { get { for (int i = 0; i < count; i++) if (spots[i].Waiting) return false; return reading == 0; } }

    /// <summary>The window is gone: what is still read is not wanted.</summary>
    public void Release()
    {
        dropped = true;
        foreach (var s in spots) Drop(s);
    }

    // ---- what stands on a field

    void DrawMarks(Spot s, MapField f, float scale)
    {
        s.Marks.Clear();
        s.Light?.Clear();
        s.Glow?.Clear();
        (s.Drawn, s.At) = (true, scale);
        text.Zoom = scale;
        try
        {
            if (f.Town && f.Tag.Length > 0) DrawTag(s.Marks, f);
            if (f.ShowName) DrawName(s.Marks, f);
            DrawSigns(s, f);
        }
        finally { text.Zoom = 1; }
    }

    PictureText NameField(MapField f)
    {
        ref var t = ref names[f.Look];
        if (t == null)
        {
            var p = pics.Part(Grounds[f.Look], "name", static (n, _) => n == "m_fieldName", 0, Transform2D.Identity);
            if (p.Texts.Count == 0) { pics.Fail("no name on " + Grounds[f.Look]); return t = new PictureText("", new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), ""); }
            var (x, y, width) = WorldMapMarks.Name[f.Look];
            t = p.Texts[0] with { Rect = new Rect2(At(x, y), new Vector2((float)width, p.Texts[0].Rect.Size.Y)) };
        }
        return t;
    }

    /// <summary>A name that would be written smaller than this share of the original's size takes two lines.</summary>
    const float OneLineShare = 0.75f;
    const float LineStep = 1.15f;

    /// <summary>The share of the original's letter size a name is written in, and where it goes on in a second line (-1: one line).</summary>
    internal (int Space, float Share) NameLines(PictureText t, string name)
    {
        float room = t.Rect.Size.X - 4, grown = canvas.Grown(t), share = Math.Min(grown, room / Math.Max(1, canvas.TextWidth(t, name)) * grown);
        if (share >= OneLineShare) return (-1, share);
        int at = -1;
        for (int i = 1; i < name.Length; i++)
        {
            if (name[i] != ' ' && !BreaksBefore(name, i)) continue;
            float longer = Math.Max(canvas.TextWidth(t, name[..i]), canvas.TextWidth(t, name[i..].TrimStart(' ')));
            float two = Math.Min(1, room / Math.Max(1, longer) * grown);
            if (two > share) (at, share) = (i, two);
        }
        return (at, share);
    }

    /// <summary>Whether a line may end between two letters without a space: Japanese and Chinese ones, but not before a small letter or a
    /// lengthening mark, which stay with the letter before them.</summary>
    static bool BreaksBefore(string s, int i)
    {
        static bool Letter(char c) => c is >= '\u3040' and <= '\u9fff';
        return Letter(s[i - 1]) && Letter(s[i]) && !"\u30fc\u30a1\u30a3\u30a5\u30a7\u30a9\u30c3\u30e3\u30e5\u30e7\u3041\u3043\u3045\u3047\u3049\u3063\u3083\u3085\u3087".Contains(s[i]);
    }

    void DrawName(DrawLayer l, MapField f)
    {
        var t = NameField(f);
        var at = At(f.X, f.Y);
        // the original writes the first letters of a name that has no room; here all of it, smaller, and a very long one on two lines
        float room = t.Rect.Size.X - 4, width = Math.Min(room, canvas.TextWidth(t, f.Name));
        var (space, share) = NameLines(t, f.Name);
        if (space < 0) canvas.DrawTextWithin(l, t, f.Name, at, room);
        else
        {
            string first = f.Name[..space], second = f.Name[space..].TrimStart(' ');
            float most = share / canvas.Grown(t);
            var half = new Vector2(0, t.Style.Size * share * LineStep / 2);
            canvas.DrawTextWithin(l, t, first, at - half, room, null, true, most);
            canvas.DrawTextWithin(l, t, second, at + half, room, null, true, most);
            width = most * Math.Max(canvas.TextWidth(t, first), canvas.TextWidth(t, second));
        }
        if (!f.Pvp) return;
        NativeWindowCanvas.DrawPicture(l, pics.Get(Icon + "pvp"), at + new Vector2(t.Rect.GetCenter().X - width / 2 - (float)WorldMapMarks.PvpGap, (float)WorldMapMarks.PvpY[f.Look]));
    }

    void DrawTag(DrawLayer l, MapField f)
    {
        string tag = TagName(f.Tag);
        var look = WorldMapMarks.LookOf(tag);
        int frame = f.Sealed ? TagSealed : TagOpen;
        var own = TagOf(pics, tag, frame);
        if (own.Texts.Count == 0) { pics.Fail("no name on " + tag); return; }
        var t = own.Texts[0];
        var (x, y, width) = WorldMapMarks.TagPlace(f, TextMeasure.Width(t.Style.FontClass, t.Style.Size, f.Name));
        var at = At(f.X + x, f.Y + y);
        NativeWindowCanvas.DrawPicture(l, width == WorldMapMarks.LeastTag ? own : pics.Stretch(Tag + tag, (float)width, own.Bounds.Size.Y, "", null, frame), at);
        var room = new Rect2(At(look.TextX, look.TextY), new Vector2((float)(width - look.Frame) + 4, t.Rect.Size.Y));
        canvas.DrawTextWithin(l, t with { Rect = room }, f.Name, at, room.Size.X - 4);
    }

    void DrawSigns(Spot s, MapField f)
    {
        for (var mark = MapMark.Party; mark <= MapMark.Event; mark++)
        {
            if (mark == MapMark.AirTaxi || !f.Has(mark)) continue;
            var at = At(f.X, f.Y) + At(WorldMapMarks.Place(f, mark));
            switch (mark)
            {
                case MapMark.Party: Draw(s, Icon + "party", 0, at); break;
                case MapMark.Buddy: Draw(s, Icon + "buddy", 0, at); break;
                case MapMark.Dungeon: Draw(s, Icon + "dungeon_gate", pics.FrameOf(Icon + "dungeon_gate", f.Dungeon), at); break;
                case MapMark.Quest: Draw(s, Icon + "quest", QuestFrames[(uint)f.QuestKind < (uint)QuestFrames.Length ? f.QuestKind : 0], at); break;
                case MapMark.Taxi: if (f != taxiField) Draw(s, TaxiSymbol(f), pics.State(TaxiSymbol(f), f.Taxi).End, at); break;
                case MapMark.Self: Play(s, SelfLoop, at); break;
                case MapMark.Gate: Play(s, GateLoop, at); break;
                case MapMark.House: Draw(s, Icon + "myhome", 0, at); break;
                case MapMark.Boss: Draw(s, Icon + "dungeon", pics.State(Icon + "dungeon", BossState(f)).End, at); break;
                case MapMark.Portal: Play(s, PortalLoop, at); DrawPortalText(Moving(s), at); break;
                case MapMark.Npc: Draw(s, Icon + "functionNpc", pics.State(Icon + "functionNpc", f.Npc).End, at); break;
                case MapMark.Stars: for (int i = 0; i < f.Stars; i++) Draw(s, Star, i < f.StarsDone ? 0 : StarOff, at + new Vector2((float)(i * WorldMapMarks.StarStep), 0)); break;
                case MapMark.Ranking: Play(s, RankLoop(pics, Ranks[f.Ranking switch { "1" => 0, "2" => 1, "3" => 2, _ => 3 }]), at); break;
                case MapMark.Found: Draw(s, Found, FoundFrame, at); break;
                case MapMark.Progress: Play(s, ProgressLoop, at); Play(s, ProgressLightLoop, at + LightFrom(f)); break;
                case MapMark.Event: DrawEvent(s, f, at); break;
            }
        }
    }

    string BossState(MapField f) => pics.Timeline(Icon + "dungeon").Labels.ContainsKey(f.Boss) ? f.Boss : "boss";
    static string TaxiSymbol(MapField f) => f.GoodTaxi ? Icon + "goodTaxi" : Icon + "taxi";
    void Draw(Spot s, string symbol, int frame, Vector2 at)
    {
        var pic = pics.Get(symbol, frame);
        NativeWindowCanvas.DrawPicture(s.Marks, pic, at);
        if (pic.HasAdd) NativeWindowCanvas.DrawPicture(Glowing(s), pic, at, true);
    }
    void Draw(DrawLayer l, string symbol, int frame, Vector2 at) => NativeWindowCanvas.DrawPicture(l, pics.Get(symbol, frame), at);

    /// <summary>The layer of what moves on a field, over what stands: an animation leaves the item to its last frame.</summary>
    DrawLayer Glowing(Spot s) => s.Glow ??= canvas.NewLayer(s.Marks, true);
    DrawLayer Moving(Spot s) => s.Light ??= canvas.NewLayer(s.Marks);

    /// <summary>The rendering server plays the frames; nothing is drawn again for them.</summary>
    void Play(Spot s, in Loop loop, Vector2 at)
    {
        Play(Moving(s), loop, at, false);
        for (int f = 0; f < loop.Frames; f += loop.Step)
            if (LoopFrame(pics, loop, f).HasAdd) { Play(Glowing(s), loop, at, true); return; }
    }

    void Play(DrawLayer l, in Loop loop, Vector2 at, bool add)
    {
        double fps = pics.Rate, length = loop.Frames / fps;
        for (int f = 0; f < loop.Frames; f += loop.Step)
        {
            RenderingServer.CanvasItemAddAnimationSlice(l.Id, length, f / fps, Math.Min(f + loop.Step, loop.Frames) / fps);
            NativeWindowCanvas.DrawPicture(l, LoopFrame(pics, loop, f), at, add);
        }
        // what follows shows all the time
        RenderingServer.CanvasItemAddAnimationSlice(l.Id, 1, 0, 1);
    }

    void DrawPortalText(DrawLayer l, Vector2 at)
    {
        foreach (var t in LoopFrame(pics, PortalLoop, 0).Texts) canvas.DrawRich(l, t with { Style = t.Style.Wrapped() }, assets.Str(t.Initial), at, null, false, true);
    }

    void DrawEvent(Spot s, MapField f, Vector2 at)
    {
        string symbol = EventTag + f.Event;
        var whole = pics.Get(symbol);
        if (whole.Texts.Count == 0 || pics.TransformAt(symbol, "instance", 0) is not { } rest) { pics.Fail("no words on " + symbol); return; }
        var t = whole.Texts[0];
        double words = canvas.TextWidth(t, f.EventText);
        var look = WorldMapMarks.EventLooks[f.Event];
        var (x, y, band) = WorldMapMarks.EventPlace(f, words);
        var ground = pics.Fitted(symbol, "bg", 0, new Vector2((float)band, (float)look.High), "instance");
        var icon = look.Icon > 0 ? pics.Part(symbol, "icon", static (n, _) => n == "icon", 0, Transform2D.Identity, "instance") : null;
        float beside = icon == null ? 0 : (rest * new Vector2((float)band / 2, 0)).X - icon.Bounds.GetCenter().X;
        t = t with { Rect = t.Rect with { Size = new Vector2((float)(words + WorldMapMarks.EventField) * t.Scale.X, t.Rect.Size.Y) } };
        var from = new Transform2D(0, new Vector2((float)f.EventScale, (float)f.EventScale), 0, at + At(x, y));
        var back = rest.AffineInverse();
        var l = Moving(s);
        int frames = pics.Timeline(symbol).Frames;
        double fps = pics.Rate;
        for (int i = 0, next; i < frames; i = next)
        {
            var now = pics.TransformAt(symbol, "instance", i) ?? rest;
            for (next = i + 1; next < frames && (pics.TransformAt(symbol, "instance", next) ?? rest) == now; next++) { }
            RenderingServer.CanvasItemAddAnimationSlice(l.Id, frames / fps, i / fps, next / fps);
            var place = from * now * back;
            RenderingServer.CanvasItemAddSetTransform(l.Id, place);
            NativeWindowCanvas.DrawPicture(l, ground, default);
            if (icon != null) NativeWindowCanvas.DrawPicture(l, icon, new Vector2(beside, 0));
            RenderingServer.CanvasItemAddSetTransform(l.Id, Transform2D.Identity);
            canvas.DrawText(l, t with { Rect = place * t.Rect, Scale = t.Scale * place.Scale }, f.EventText, default, whole: true);
        }
        RenderingServer.CanvasItemAddAnimationSlice(l.Id, 1, 0, 1);
    }

    // ---- the lights

    static string LightOf(MapField f) => Lights[Math.Min(f.Size, 4) - 1];

    void DrawLight(NativeWindowCanvas.Part p, MapField f, DrawLayer glow)
    {
        glow.Clear();
        if (f == null) return;
        var pic = pics.Get(p.Symbol, p.Frame);
        NativeWindowCanvas.DrawPicture(p.Layer, pic, At(f.X, f.Y));
        NativeWindowCanvas.DrawPicture(glow, pic, At(f.X, f.Y), true);
    }

    void DrawTaxi(NativeWindowCanvas.Part p)
    {
        if (taxiField is not { } f) return;
        NativeWindowCanvas.DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(f.X, f.Y) + At(WorldMapMarks.Place(f, MapMark.Taxi)));
    }

    void Light(NativeWindowCanvas.Part p, MapField f, string state)
    {
        if (f == null) { NativeWindowCanvas.Hide(p); (p == over ? overGlow : leftGlow).Clear(); return; }
        (p.Symbol, p.State) = (LightOf(f), "");
        canvas.Show(p, state);
    }

    /// <summary>The field under the mouse and its mark there, whether that is held down, and whether the field shows the sign of the air
    /// taxi meanwhile.</summary>
    public void Lit(MapField field, MapMark mark, bool pressed, bool airTaxi)
    {
        if (field != overField)
        {
            leftField = overField is { Flies: false } ? overField : null;
            overField = field is { Flies: false } ? field : null;
            Light(left, leftField, "over_end");
            Light(over, overField, "over");
        }
        // a station that takes a passenger answers the mouse; its sign is drawn over the others meanwhile
        var lit = field != null && mark == MapMark.Taxi && WorldMapState.TakesTaxi(field) ? field : null;
        if (lit != taxiField)
        {
            var was = taxiField;
            taxiField = lit;
            Again(was);
            Again(lit);
            NativeWindowCanvas.Hide(taxi);
        }
        if (lit != null) { taxi.Symbol = TaxiSymbol(lit); canvas.Show(taxi, pressed ? "press" : "over"); }
        else
        {
            above.Clear();
            if (airTaxi && overField is { } f) Draw(above, Icon + "cashTaxi", pics.State(Icon + "cashTaxi", "enabled").End, At(f.X, f.Y) + At(WorldMapMarks.Place(f, MapMark.AirTaxi)));
        }
    }

    void Again(MapField f)
    {
        for (int i = 0; f != null && i < count; i++) if (shown[i] == f && spots[i].Drawn) DrawMarks(spots[i], f, spots[i].At);
    }

    /// <summary>The fields whose own light goes on and off: those with an event.</summary>
    void DrawPulses()
    {
        pulse.Clear();
        pulseGlow.Clear();
        for (int i = 0; i < count; i++) if (shown[i].EventLit) DrawPulse(shown[i]);
    }

    void DrawPulse(MapField f)
    {
        string light = LightOf(f);
        int first = pics.FrameOf(light, "selected"), frames = pics.Timeline(light).Frames - first;
        double fps = pics.Rate;
        for (int i = 0; i < frames; i++)
        {
            var pic = pics.Get(light, first + i);
            foreach (var l in pic.HasAdd ? pulses : pulseBody)
            {
                RenderingServer.CanvasItemAddAnimationSlice(l.Id, frames / fps, i / fps, (i + 1) / fps);
                NativeWindowCanvas.DrawPicture(l, pic, At(f.X, f.Y), l == pulseGlow);
            }
        }
    }

    // ---- what flies

    public void PlaceFlying()
    {
        for (int i = 0; i < flying.Count && i < map.Flying.Count; i++)
        {
            var to = new Transform2D(0, At(map.Flying[i].X, map.Flying[i].Y));
            RenderingServer.CanvasItemSetTransform(flying[i].Body.Id, to);
        }
    }

    public void Flying()
    {
        var fields = map.Flying;
        while (flying.Count < fields.Count)
        {
            var body = canvas.NewLayer(false, flights);
            flying.Add((body, canvas.NewLayer(body)));
        }
        for (int i = 0; i < flying.Count; i++)
        {
            var (body, signs) = flying[i];
            body.Clear();
            signs.Clear();
            if (i >= fields.Count) continue;
            var f = fields[i];
            NativeWindowCanvas.DrawPicture(body, Flight(pics, f.Type, map.FlightFrame % Turns), Vector2.Zero);
            if (f.Has(MapMark.Boss)) Draw(signs, Icon + "dungeon", pics.State(Icon + "dungeon", BossState(f)).End, At(WorldMapMarks.Place(f, MapMark.Boss)));
            if (f.Has(MapMark.Quest)) Draw(signs, Icon + "quest", QuestFrames[(uint)f.QuestKind < (uint)QuestFrames.Length ? f.QuestKind : 0], At(WorldMapMarks.Place(f, MapMark.Quest)));
        }
        PlaceFlying();
    }
}
