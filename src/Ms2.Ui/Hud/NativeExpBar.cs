using System.Globalization;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The exp bar, or the prestige bar over it, without its movie (ours): <see cref="ExpBarController"/> and
/// <see cref="AdventureLevelExpBarController"/> say what it shows, a canvas draws it. All places, widths and times are measured on
/// the running bars of both data sets. A new value is shown at once: the fill does not slide, only the light on its edge plays,
/// and the part still to come (rest exp, or the prestige exp of a filled level) goes bright and dark for as long as
/// it is shown. All else stands still and costs nothing. The prestige movie also has a bubble for the points gained; the client always
/// sends it "0" (<see cref="AdventureLevelExpBarController"/>), with which it never shows, so it is left out here.
/// </summary>
public sealed class NativeExpBar : NativeHudPart
{
    /// <summary>The bar's height, and that of the place its tooltip keeps clear of.</summary>
    public const int Height = 21, TooltipRoom = 57;
    /// <summary>The fill stops this far before the bar's right end when it is full. The prestige bar's is drawn a little longer until
    /// the stage is another width than the movie's.</summary>
    const double Margin = 6.15, MovieWidth = 1920, PrestigeFull = 1914;
    /// <summary>The frames of the edge's light, and those of the part to come, which begins again at its end.</summary>
    const int EdgeFirst = 1, EdgeLast = 59, PulseLast = 119;
    /// <summary>The marks that part the bar in ten.</summary>
    public const int Splits = 9;

    /// <summary>What has to be drawn again.</summary>
    [Flags]
    public enum Marks { None = 0, Width = 1, Fill = 2, Rest = 4, Text = 8, Edge = 16, Pulse = 32, All = 63 }

    static readonly object Bar = new();

    readonly UiController controller;
    readonly Reel edge = new(), pulse = new();
    double cur, until;

    /// <summary>The prestige bar, with its own pictures and no rest exp.</summary>
    public bool Prestige { get; }
    public Marks Marked { get; private set; } = Marks.All;
    /// <summary>The bar's width: the player's stage.</summary>
    public double Width { get; private set; } = MovieWidth;
    public string Text { get; private set; } = "";
    public bool TextShown { get; private set; } = true;
    /// <summary>The frame of the light on the fill's edge, and that of the part to come.</summary>
    public int EdgeFrame => edge.Frame;
    public int PulseFrame => pulse.Frame;

    double full;
    /// <summary>The fill's width, from the bar's own left end.</summary>
    public double Fill => Math.Max(1, full * cur / 100);
    /// <summary>Where the line on the fill's edge stands, and the light around it.</summary>
    public double SplitX => Math.Floor(Fill) + 2;
    public double EdgeX => SplitX - 82;
    /// <summary>The part to come: whether there is one, its place and width, and the pin at its end.</summary>
    public bool HasRest => until > cur;
    public double RestX => Math.Floor(Fill) + 4;
    public double RestWidth => Math.Max(0, PinX + 2 - RestX);
    public double PinX => full * until / 100;
    /// <summary>How far the ground under the part to come is stretched from its size in the movie.</summary>
    public double GroundScale => Width / MovieWidth;
    /// <summary>The mark <paramref name="i"/> of <see cref="Splits"/>, from 1.</summary>
    public double SplitMarkX(int i) => full * i / (Splits + 1);
    public double TextX => Width / 2 - 105;

    protected override int TooltipId => Prestige ? -11 : -10;

    /// <summary>The bar of <paramref name="controller"/> on the root its host made for it.</summary>
    public NativeExpBar(UiController controller, bool prestige) : base(controller.Host, controller.Host.Entity)
    {
        (this.controller, Prestige) = (controller, prestige);
        full = prestige ? PrestigeFull : MovieWidth - Margin;
        pulse.Play(0, PulseLast, true);
        HitsChanged();
    }

    /// <summary>What <paramref name="controller"/> is loaded with in place of its movie.</summary>
    public static NativePartHost NewHost(UiController controller)
    {
        var host = new NativePartHost(controller, 1920, 1080);
        host.SetArea(new RectD(0, 0, 1920, Height));
        return host;
    }

    /// <summary>The exp bar's values in percent.</summary>
    public void SetExp(double cur, double rest, string text) => SetValues(cur, cur + Math.Max(0, rest), text);

    /// <summary>The prestige bar's values in percent; <paramref name="next"/>: how far the filled level goes.</summary>
    public void SetPoint(double cur, double next) =>
        SetValues(cur, next, Finite(cur).ToString("0.00", CultureInfo.InvariantCulture) + " %");

    /// <summary>More than a full bar is a full bar: a character can hold far more exp than its level needs. Each call plays the edge's
    /// light, also one that changes nothing.</summary>
    void SetValues(double cur, double until, string text)
    {
        cur = Math.Clamp(Finite(cur), 0, 100);
        until = Math.Clamp(Finite(until), cur, 100);
        if (this.cur != cur) Mark(Marks.Fill | Marks.Rest);
        if (this.until != until) Mark(Marks.Rest);
        (this.cur, this.until) = (cur, until);
        edge.Play(EdgeFirst, EdgeLast);
        Mark(Marks.Edge);
        if (Text == text) return;
        Text = text;
        Mark(Marks.Text);
    }

    static double Finite(double percent) => double.IsFinite(percent) ? percent : 0;

    /// <summary>The option that writes the percent on the bar.</summary>
    public void ShowText(bool shown)
    {
        if (TextShown == shown) return;
        TextShown = shown;
        Mark(Marks.Text);
    }

    public void SetWidth(double width)
    {
        if (Width == width) return;
        Width = width;
        full = Math.Max(0, width - Margin);
        HitsChanged();
        Mark(Marks.All);
    }

    /// <summary>Something on the bar runs.</summary>
    public bool Moving => edge.Moving || HasRest;

    /// <summary>Lets <paramref name="ms"/> milliseconds pass.</summary>
    public void Step(double ms)
    {
        if (edge.Step(ms)) Mark(Marks.Edge);
        if (HasRest && pulse.Step(ms)) Mark(Marks.Pulse);
    }

    void Mark(Marks what)
    {
        Marked |= what;
        Mark();
    }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What has to be drawn again since the last call.</summary>
    public Marks TakeMarks()
    {
        var what = Marked;
        Marked = Marks.None;
        return what;
    }

    protected override void AddHits(AsGraphics g)
    {
        if (Width > 0) g.drawRect(0, 0, Width, Height);
    }

    public override object At(double x, double y) => x >= 0 && x < Width && y >= 0 && y < Height ? Bar : null;

    public override void Press(object hit) => controller.OnCallback("OnClickBar", Array.Empty<object>());

    public override AsTooltip TooltipOf(object hit) =>
        controller.GetUserData("getExp", Array.Empty<object>()) is { } data ? AsTooltip.Text(data["text"] as string) : null;

    public override RectD PlaceOf(object hit) => new(0, 0, Width, Height);
    protected override RectD TooltipPlaceOf(object hit) => new(0, 0, Width, TooltipRoom);
}
