using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The cast bar without its movie (ours): <see cref="CastingBarController"/> says what is cast, a canvas draws it. The bar comes in
/// one of three ways (fading in, or at once with a blue or a red flash), fills over the cast's time from its start value, and flashes
/// and fades when the cast ends or is broken off. All times, places and curves are measured on the running bar of both data sets,
/// frame by frame. A frame of a cast costs the fill's new width; the texts are drawn again only when they change.
/// </summary>
public sealed class NativeCastBar : NativeHudPart
{
    public const double StageW = 1920, StageH = 1080;
    /// <summary>The bar in the clip's own space: its middle lies on the clip's point.</summary>
    public static readonly RectD Room = new(-194, -18, 388, 36);
    public const double FrameMs = 1000.0 / 60;
    /// <summary>The frames of the bar's timeline where its end starts and where it is gone.</summary>
    public const int HideFrame = 50, GoneFrame = 89;
    /// <summary>The share a cast fills from that follows one which was not stopped.</summary>
    const double Rim = 2.0 / 377;
    /// <summary>The longest time between two pictures the bar's timeline catches up, in ms.</summary>
    const long CatchUp = (long)(4 * FrameMs);

    /// <summary>The ways the bar comes: the frame each starts on and the one it rests at.</summary>
    static readonly (string Name, int First, int Last)[] Ways = { ("show", 1, 21), ("showBlue", 90, 149), ("showchargingred_start", 150, 199) };
    static readonly string[] Colors = { "yellow", "blue", "green", "red", "red2" };

    [Flags]
    public enum Marks { None = 0, Fill = 1, Texts = 2, Color = 4, Frame = 8, Time = 16, All = 31 }

    readonly AsDisplayObject clip;
    readonly Func<long> now;
    double from, scale = 1;
    long began, turned, stepped;
    int duration, first, rest, tenths = -1;
    bool eased, running, used, timed, stopped = true;

    /// <summary>The frame of the bar's timeline that is shown.</summary>
    public int Frame { get; private set; }
    public bool Showing { get; private set; }
    /// <summary>The filled share of the bar, 0 to 1.</summary>
    public double Share { get; private set; }
    /// <summary>The light at the fill's edge; a full bar has none.</summary>
    public bool Edge => Share < 1;
    /// <summary>The fill's colour, one of the movie's names.</summary>
    public string Color { get; private set; } = Colors[0];
    public string Caption { get; private set; } = "";
    /// <summary>The seconds the cast has run, shown when the caster asks for them.</summary>
    public string Time { get; private set; } = "1.0";
    public bool TimeShown { get; private set; }
    public Marks Marked { get; private set; } = Marks.All;

    /// <summary>The bar has run full by itself.</summary>
    public Action Completed;

    protected override int TooltipId => -5;

    /// <summary>The bar in <paramref name="clip"/>, which it shows and hides; <paramref name="now"/>: the clock casts run on, in ms.</summary>
    public NativeCastBar(UiHost host, AsDisplayObject clip, Func<long> now) : base(host, clip) => (this.clip, this.now, stepped) = (clip, now, now());

    public static NativePartHost NewHost(CastingBarController c)
    {
        var host = new NativePartHost(c, StageW, StageH);
        host.SetArea(Room);
        return host;
    }

    void Mark(Marks what) { Marked |= what; Mark(); }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What is to be drawn again, once.</summary>
    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }

    /// <summary>A cast of <paramref name="ms"/> that began at <paramref name="at"/>: the fill goes from <paramref name="start"/> to
    /// <paramref name="scale"/>, evenly or, with <paramref name="ease"/>, slowly first. As in the movie, only the first cast and one
    /// after a <see cref="Stop"/> fill from their start value, the others from the bar's left rim; and all but the first count their
    /// time from the picture before them.</summary>
    public void Start(double start, double scale, string text, int ms, bool showTime, string show, string color, bool ease, long at)
    {
        this.scale = scale;
        double stands = scale == 0 ? 1 : start / scale;
        if (ms > 0)
        {
            (duration, eased) = (ms, ease);
            from = stopped ? stands : Rim;
            began = used ? Math.Max(Math.Min(at, stepped), at - CatchUp) : at;
            running = used = true;
            stopped = false;
            Fill(ShareAt(now() - began));
        }
        // a cast without a time stands at its start value; under it one that runs goes on filling, as in the movie
        else if (!running) Fill(stands);
        tenths = -1;
        int way = Array.FindIndex(Ways, w => w.Name == show);
        // a way the bar does not know leaves its timeline where it stands
        if (way >= 0) Turn(Ways[way].First, Ways[way].Last);
        else (first, rest) = (Frame, Frame);
        if (Array.IndexOf(Colors, color) >= 0 && color != Color) { Color = color; Mark(Marks.Color); }
        Caption = text ?? "";
        TimeShown = timed = showTime;
        Mark(Marks.Texts | Marks.Time);
        SetShowing(true);
        if (ms > 0) return;
        // it is over at once, with its own text
        Turn(HideFrame, GoneFrame);
        Completed?.Invoke();
    }

    /// <summary>The cast ended or was broken off: the bar flashes with <paramref name="text"/> on it, or with the cast's own
    /// text when there is none, and fades.</summary>
    public void Stop(string text)
    {
        running = TimeShown = false;
        stopped = true;
        if (!string.IsNullOrEmpty(text)) Caption = text;
        Mark(Marks.Texts | Marks.Time);
        Turn(HideFrame, GoneFrame);
    }

    /// <summary>The fill at a value of the cast's scale, with the time at zero when the cast shows one; a running cast goes on from its own with the next frame.</summary>
    public void Value(double value)
    {
        Fill(scale == 0 ? 1 : value / scale);
        if (!timed) return;
        TimeShown = true;
        tenths = -1;
        WriteTime(0);
    }

    public void SetText(string text)
    {
        if (Caption == (text ??= "")) return;
        Caption = text;
        Mark(Marks.Texts);
    }

    public void SetTime(string text)
    {
        tenths = -1;
        if (Time == (text ??= "")) return;
        Time = text;
        if (TimeShown) Mark(Marks.Time);
    }

    /// <summary>A frame of the display.</summary>
    public void Step()
    {
        long at = stepped = now();
        if (Showing) StepFrame(at);
        if (!running) return;
        long ms = at - began;
        Fill(ShareAt(ms));
        // the movie writes the time from the cast's second picture on
        if (TimeShown && ms > 0) WriteTime(ms);
        if (ms < duration) return;
        // full before the controller's timer has run out: the bar ends with the texts it shows, in this very picture
        running = false;
        if (Frame is < HideFrame or > GoneFrame)
        {
            (first, rest) = (HideFrame, GoneFrame);
            int gone = 1 + (int)Math.Min((ms - duration) / FrameMs, 3);
            turned = at - (long)(gone * FrameMs);
            Frame = HideFrame + gone;
            Mark(Marks.Frame);
        }
        Completed?.Invoke();
    }

    void WriteTime(long ms)
    {
        int t = (int)((Math.Clamp(ms, 0, Math.Max(duration, 0)) + 50) / 100);
        if (t == tenths) return;
        tenths = t;
        Time = FormattableString.Invariant($"{t / 10}.{t % 10}");
        if (TimeShown) Mark(Marks.Time);
    }

    void StepFrame(long at)
    {
        int frame = first == rest ? rest : Math.Min(rest, first + (int)((at - turned) / FrameMs + .1));
        if (frame != Frame) { Frame = frame; Mark(Marks.Frame); }
        if (Frame == GoneFrame && first != rest) SetShowing(false);
    }

    double ShareAt(long ms)
    {
        double t = duration <= 0 ? 0 : Math.Clamp((double)ms / duration, 0, 1);
        if (eased) t *= t;
        return from + t * (1 - from);
    }

    void Fill(double share)
    {
        share = Math.Clamp(share, 0, 1);
        if (share == Share) return;
        Share = share;
        Mark(Marks.Fill);
    }

    /// <summary>The timeline goes on at another frame. It has run since the last picture when the next one is drawn, as the movie's,
    /// though no longer than the movie catches up in one picture.</summary>
    void Turn(int from, int to)
    {
        long at = now();
        (first, rest, turned) = (from, to, at - Math.Min(at - stepped, CatchUp));
        Frame = from;
        Mark(Marks.Frame);
    }

    void SetShowing(bool on)
    {
        Showing = on;
        clip.visible = on;
    }

    // it takes no mouse
    protected override void AddHits(AsGraphics g) { }
    public override object At(double x, double y) => null;
    public override AsTooltip TooltipOf(object hit) => null;
    public override RectD PlaceOf(object hit) => default;
}
