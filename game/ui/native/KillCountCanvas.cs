using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The kill counter, drawn from <see cref="NativeKillCount"/>. The plates, words and lights of all three grades are drawn once; a
/// kill draws its digits, and while the counter arrives or leaves each part's place and colour are set for the frame. A new grade
/// shows other items and makes nothing. The pictures, how the parts move and the digits come from the player's own movie files.
/// </summary>
public sealed partial class KillCountCanvas : NativeWindowCanvas
{
    public const string Movie = "uikillcount";
    static readonly string[] Grades = { "killcount_ani_grade01", "killcount_ani_grade02", "killcount_ani_grade03" };
    /// <summary>The sparks, by their place in a grade: the shared movies hold another clip of the same class name.</summary>
    const string ParticleClip = "killcount_ani_grade01/" + Particle1;
    const string Digits = "killcount_imgfont_", ExpClip = "killcount_mc_exp";
    const string Number = "m_number", NumberLight = "m_numberadd", Particle1 = "m_particle01", Particle2 = "m_particle02";
    static readonly string[] Fonts = { "yellow", "blue", "green" };
    const int Yellow = 0, Blue = 1, Green = 2, Dot = 10;
    // measured on the running movie, in the number's own clip: where the last digit ends, how far apart they stand; and where the
    // bonus starts and how much its digits overlap
    const float NumberEnd = 55, DigitStep = 40, ExpOverlap = 6;
    static readonly Vector2 ExpAt = new(82, 5);
    static readonly StringName NodeName = "KillCount";

    sealed class Grade
    {
        public DrawLayer Layer;
        public readonly List<LayerTrack> Tracks = new();
        public readonly List<DrawLayer> Numbers = new(), Bonuses = new();
        public readonly List<Particle> Particles = new();
        public int Font, Count = -1;
        public string Exp;
    }

    /// <summary>A clip of sparks: it runs with its grade's timeline and stands at its last frame.</summary>
    sealed class Particle
    {
        public LayerTrack Track;
        public NativePicture Drawn;
    }

    readonly NativeKillCount counter;
    readonly Grade[] grades = new Grade[Grades.Length];
    readonly NativePicture[][] digits = new NativePicture[Fonts.Length][];
    readonly float[][] wide = new float[Fonts.Length][];
    NativePicture[] particles;
    Grade shown;

    public KillCountCanvas(NativeKillCount counter, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, counter, assets, art, image, missing)
    {
        this.counter = counter;
        Name = NodeName;
    }

    /// <summary>The pictures of all grades, flattened before the counter is made.</summary>
    public static void Ask(NativePictures pics)
    {
        foreach (string g in Grades) pics.Tracks(g);
        ExpWords(pics);
        for (int f = 0; f < Fonts.Length; f++) for (int d = 0; d <= Dot; d++) if (d < Dot || f == Green) Digit(pics, f, d);
        for (int f = pics.Timeline(ParticleClip).Frames - 1; f >= 0; f--) pics.Get(ParticleClip, f);
    }

    static NativePicture ExpWords(NativePictures pics) => pics.Part(ExpClip, "words", (name, _) => string.IsNullOrEmpty(name), 0, Transform2D.Identity);

    static NativePicture Digit(NativePictures pics, int font, int digit)
    {
        string symbol = Digits + Fonts[font];
        return pics.Get(symbol, pics.FrameOf(symbol, digit == Dot ? "_." : "_" + (char)('0' + digit)));
    }

    protected override void Make()
    {
        for (int f = 0; f < Fonts.Length; f++)
        {
            (digits[f], wide[f]) = (new NativePicture[Dot + 1], new float[Dot + 1]);
            for (int d = 0; d <= Dot; d++)
            {
                if (d == Dot && f != Green) continue;
                digits[f][d] = Digit(pics, f, d);
                foreach (var q in digits[f][d].Quads) wide[f][d] = Math.Max(wide[f][d], (q.Turned ? q.Xf * q.Dst : q.Dst).End.X);
            }
        }
        particles = new NativePicture[pics.Timeline(ParticleClip).Frames];
        for (int f = 0; f < particles.Length; f++)
        {
            // a picture stands for several frames
            var p = pics.Get(ParticleClip, f);
            particles[f] = f > 0 && Same(particles[f - 1], p) ? particles[f - 1] : p;
        }

        for (int i = 0; i < Grades.Length; i++)
        {
            var g = grades[i] = new Grade { Layer = NewLayer(), Font = i == 2 ? Blue : Yellow };
            RenderingServer.CanvasItemSetVisible(g.Layer.Id, false);
            foreach (var p in pics.Tracks(Grades[i]).Parts)
            {
                var l = NewLayer(g.Layer, p.Add);
                var track = new LayerTrack(l, p);
                g.Tracks.Add(track);
                if (p.Pictures != null) DrawPicture(l, p.Pictures[0], Vector2.Zero);
                else if (p.Name is Number or NumberLight) g.Numbers.Add(l);
                else if (p.Name is Particle1 or Particle2) g.Particles.Add(new Particle { Track = track });
                else
                {
                    DrawPicture(l, ExpWords(pics), Vector2.Zero);
                    g.Bonuses.Add(NewLayer(l, p.Add));
                }
            }
        }
    }

    protected override void Fill()
    {
        counter.TakeMarks();        // each grade knows what it shows
        var g = grades[counter.Grade];
        if (g != shown)
        {
            if (shown != null) RenderingServer.CanvasItemSetVisible(shown.Layer.Id, false);
            RenderingServer.CanvasItemSetVisible(g.Layer.Id, true);
            shown = g;
        }
        foreach (var t in g.Tracks) t.Show(counter.Frame);
        DrawParticles(g);
        if (g.Count != counter.Count)
        {
            g.Count = counter.Count;
            foreach (var l in g.Numbers) DrawNumber(l, g.Font, g.Count);
        }
        if (g.Bonuses.Count > 0 && g.Exp != counter.Exp)
        {
            g.Exp = counter.Exp;
            foreach (var l in g.Bonuses) DrawExp(l, g.Exp);
        }
        counter.Drawn();
    }

    static bool Same(NativePicture a, NativePicture b)
    {
        if (a.Quads.Count != b.Quads.Count) return false;
        for (int i = 0; i < a.Quads.Count; i++)
            if (a.Quads[i].Tex != b.Quads[i].Tex || a.Quads[i].Src != b.Quads[i].Src || a.Quads[i].Dst != b.Quads[i].Dst) return false;
        return true;
    }

    void DrawParticles(Grade g)
    {
        foreach (var p in g.Particles)
        {
            if (!p.Track.Seen(counter.Frame)) continue;
            var now = particles[Math.Min(counter.Frame, particles.Length - 1)];
            if (now == p.Drawn) continue;
            p.Drawn = now;
            p.Track.Layer.Clear();
            DrawPicture(p.Track.Layer, now, Vector2.Zero);
        }
    }

    /// <summary>The number, its last digit over the one before.</summary>
    void DrawNumber(DrawLayer l, int font, int n)
    {
        l.Clear();
        int unit = 1, places = 1;
        for (; n / unit >= 10; unit *= 10) places++;
        for (; unit > 0; unit /= 10)
        {
            int d = n / unit % 10;
            DrawPicture(l, digits[font][d], new Vector2(NumberEnd - wide[font][n % 10] - DigitStep * --places, 0));
        }
    }

    void DrawExp(DrawLayer l, string s)
    {
        l.Clear();
        var at = ExpAt;
        foreach (char c in s)
        {
            int d = c == '.' ? Dot : c - '0';
            DrawPicture(l, digits[Green][d], at);
            at.X += wide[Green][d] - ExpOverlap;
        }
    }
}
