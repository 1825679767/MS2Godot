using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The kill counter without its movie (ours): <see cref="KillCountController"/> says what it shows, a canvas draws it. Each kill
/// starts the counter's arrival again with the new number, in the clip of its grade; it then stands still until the combo ends and
/// it leaves. All times and places are measured on the running counter of both data sets, frame by frame. Between the arrival and the
/// end nothing runs.
/// </summary>
public sealed class NativeKillCount : NativeHudPart
{
    public const double StageW = 1920, StageH = 1080;
    /// <summary>The counter's plate in the clip's own space.</summary>
    public static readonly RectD Room = new(0, 0, 384, 114);
    public const double FrameMs = 1000.0 / 60;
    /// <summary>The frames of a grade's timeline: the arrival is over, the end starts, the counter is gone.</summary>
    public const int RestFrame = 60, HideFrame = 89, GoneFrame = 119;

    [Flags]
    public enum Marks { None = 0, Frame = 1, Texts = 2, All = 3 }

    readonly AsDisplayObject clip;
    readonly Func<uint> now;
    uint turned, stepped;
    bool hiding;

    /// <summary>The grade's clip: 0 to 20 kills, 1 to 50, 2 above.</summary>
    public int Grade { get; private set; }
    public int Count { get; private set; }
    /// <summary>The experience the combo gives, 1 and its bonus; the lowest grade does not show it.</summary>
    public string Exp { get; private set; } = "1.00";
    double rate;
    /// <summary>The frame of the grade's timeline that is shown.</summary>
    public int Frame { get; private set; }
    public bool Showing { get; private set; }
    public Marks Marked { get; private set; } = Marks.All;

    protected override int TooltipId => -6;

    /// <summary>The counter in <paramref name="clip"/>, which it shows and hides; <paramref name="now"/>: the clock, in ms.</summary>
    public NativeKillCount(UiHost host, AsDisplayObject clip, Func<uint> now) : base(host, clip) => (this.clip, this.now, stepped) = (clip, now, now());

    public static NativePartHost NewHost(KillCountController c)
    {
        var host = new NativePartHost(c, StageW, StageH);
        host.SetArea(Room);
        return host;
    }

    void Mark(Marks what) { Marked |= what; Mark(); }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What is to be drawn again, once.</summary>
    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }

    /// <summary>A count, from the start of the counter's arrival; <paramref name="arrived"/>: as it stands after it.</summary>
    public void Show(int grade, int count, double bonus, bool arrived = false)
    {
        if (grade != Grade || count != Count || bonus != rate) Mark(Marks.Texts);
        if (bonus != rate) Exp = (1 + bonus).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        (Grade, Count, rate) = (Math.Clamp(grade, 0, 2), count, bonus);
        hiding = false;
        turned = Shown();
        Frame = arrived ? RestFrame : 0;
        Mark(Marks.Frame);
        SetShowing(true);
    }

    /// <summary>The combo is over: the counter leaves from wherever it is.</summary>
    public void Hide()
    {
        if (!Showing || hiding) return;
        hiding = true;
        turned = Shown();
        Frame = HideFrame;
        Mark(Marks.Frame);
    }

    /// <summary>When the last picture was shown: what comes now has run since then when the next one is drawn, as in the movie,
    /// though no longer than the movie catches up in one picture.</summary>
    uint Shown()
    {
        uint at = now();
        return unchecked(at - Math.Min(at - stepped, (uint)(4 * FrameMs)));
    }

    /// <summary>A frame of the display.</summary>
    public void Step()
    {
        uint at = stepped = now();
        if (!Showing || Frame == RestFrame) return;
        int run = (int)(unchecked(at - turned) / FrameMs + .1);
        int frame = hiding ? Math.Min(GoneFrame, HideFrame + run) : Math.Min(RestFrame, run);
        if (frame == Frame) return;
        Frame = frame;
        Mark(Marks.Frame);
        if (frame == GoneFrame) SetShowing(false);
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
