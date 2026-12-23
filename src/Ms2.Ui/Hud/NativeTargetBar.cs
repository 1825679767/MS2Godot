using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>What a native target bar is told with a hit (the values UIUpperHpBar's setHP call carries).</summary>
public struct TargetBarValues
{
    public int Id;
    /// <summary>The filled share of the bar, 0 to 1; <see cref="Empty"/>: no HP is left.</summary>
    public double Share;
    /// <summary>The share before the last change: a target that is new and already empty empties from there.</summary>
    public double Before;
    public bool Empty;
    public string Name, Type, Hp;
    public int Level;
    /// <summary>The bar goes by itself a while after the last hit.</summary>
    public bool Timer;
    /// <summary>The boss or elite mark before the name (not for a player), and the accumulated-damage bar's text there.</summary>
    public bool Mark;
    public string Title;
    /// <summary>A player's job, 0 for none; the stage of an accumulated-damage bar.</summary>
    public int Job, Stage;
}

/// <summary>
/// One of the target bar's four forms (accumulated damage, boss or player, elite, normal) without its movie clip (ours):
/// <see cref="UpperHpBarController"/> says what it shows, a canvas draws it. The bar keeps the movie bar's behaviour in time: a
/// new target pops up and is set at once, a further hit on it moves the fill, the bar fades <see cref="StayMs"/> after the last
/// hit, and one without HP empties, turns its name grey and fades. All times, places and sizes are measured on the running bar of
/// both data sets, frame by frame. Popping up and fading only place the gauge's object, nothing is drawn again for them; a bar
/// that stands still does nothing.
/// </summary>
public sealed class NativeTargetBar : NativeHudPart
{
    /// <summary>The bar stays this long after the last hit.</summary>
    public const double StayMs = 3000;
    /// <summary>How long it fades, and how long an emptied bar stands before it does.</summary>
    public const double FadeMs = 300, EmptyMs = 500;
    const double FrameMs = 1000.0 / 60;
    /// <summary>The name's colour once the target has no HP left.</summary>
    public const uint DeadName = 0x707070;

    // the frames of the pop-up: the gauge's size and alpha, and its top in the low and the high forms
    static readonly double[] PopScale = { .875, .95, 1.025, 1.1, 1.075, 1 }, PopAlpha = { .625, .75, .875, 1, 1, 1 },
        PopLow = { 3.4, 1.35, -.65, -2.7, -2, 0 }, PopHigh = { 5.95, 2.3, -1.35, -5, -3.75, 0 };

    /// <summary>A form's place under the bar's root, half its width, the room it takes in the gauge and its fill's width.</summary>
    public sealed record Form(int Kind, double Top, double Half, RectD Room, double Full)
    {
        public bool High => Kind < 2;
        /// <summary>Where the pictures of the gauge stand, no two over each other; the step icon of the accumulated-damage form is
        /// higher than its bar.</summary>
        public RectD[] Hits { get; } = Kind switch
        {
            0 => new[] { new RectD(0, 0, 82, 103), new RectD(82, 10, 685, 77) },
            1 => new[] { Room with { X = -4 } },
            2 => new[] { Room with { X = -10 } },
            _ => new[] { Room },
        };
    }

    /// <summary>The size of the bar's movie, and the room its root says it takes, whatever bar it shows: the system texts and the
    /// lapenshard shield bar stand below that.</summary>
    const double StageW = 1920, StageH = 1080, RoomW = 1.2, RoomH = 90;

    /// <summary>What <paramref name="bar"/> is loaded with in place of its movie.</summary>
    public static NativePartHost NewHost(UpperHpBarController bar)
    {
        var host = new NativePartHost(bar, StageW, StageH);
        host.SetArea(new RectD(0, 0, RoomW, RoomH));
        return host;
    }

    /// <summary>What an emptied bar says in every number format.</summary>
    const string NoHp = "0";

    /// <summary>By UpperHpBarEntity kind.</summary>
    public static readonly Form[] Forms =
    {
        new(0, 45, 383.5, new RectD(0, 0, 767, 103), 672), new(1, 45, 368, new RectD(0, -4, 744, 100), 673),
        new(2, 50, 247, new RectD(0, -9, 514, 71), 448), new(3, 55, 179, new RectD(0, 0, 358, 54), 303),
    };

    /// <summary>What has to be drawn again.</summary>
    [Flags]
    public enum Marks { None = 0, Fill = 1, Hp = 2, Texts = 4, Stage = 8, All = 15 }

    enum Phase { Gone, Shown, Fading }

    public Form Is { get; }
    /// <summary>The form's clip under the bar's root, and the gauge in it that pops up and fades.</summary>
    public AsMovieClip Clip { get; }
    public AsSprite Gauge { get; }
    /// <summary>The shown target's buffs, over the bar.</summary>
    public BuffStrip Strip { get; }
    public BarFill Fill { get; }
    public Marks Marked { get; private set; } = Marks.All;

    TargetBarValues now;
    Phase phase;
    int id, popFrame = PopScale.Length;
    double popAt, fadeAt, stay, emptyAt;
    bool timed, emptying, hpShown = true;

    public string Name => now.Name ?? "";
    public string Type => now.Type ?? "";
    public string Hp => now.Hp ?? "";
    public string Title => now.Title ?? "";
    public int Level => now.Level;
    public int Job => now.Job;
    public int Stage => now.Stage;
    public bool HasMark => now.Mark;
    /// <summary>The target has no HP left and the fill has run out: no fill, a grey name.</summary>
    public bool Dead { get; private set; }
    /// <summary>The fill is drawn: an emptied bar shows its groove only.</summary>
    public bool Filled { get; private set; } = true;
    public bool HpShown => hpShown;
    /// <summary>The bar fades unless the timer finds this set, which clears it (UpdateHp's m_delayHide).</summary>
    public bool Delayed { get; set; }
    /// <summary>The bar came up (a hit), or has gone by itself.</summary>
    public Action<bool> Showing;
    /// <summary>The HP text is written as the original does, which is never shortened.</summary>
    public Func<bool> PlainHp;
    /// <summary>Shorter forms of the HP text for a bar without room for the whole one: 1, 2, ..., null when there is no other.</summary>
    public Func<int, string> ShorterHp;

    protected override int TooltipId => -3;

    NativeTargetBar(UiHost host, Form form, AsMovieClip clip, AsSprite gauge) : base(host, gauge)
    {
        (Is, Clip, Gauge) = (form, clip, gauge);
        Fill = new BarFill(form.Full);
        Strip = new BuffStrip(host, gauge, -4);
        var room = New<AsSprite>(host, "flash.display.Sprite");
        room.visible = false;
        var g = room.graphics;
        g.beginFill(0, 0);
        g.drawRect(form.Room.X, form.Room.Y, form.Room.W, form.Room.H);
        g.endFill();
        host.Invoke(gauge, "addChild", room);
        HitsChanged();
    }

    /// <summary>The bar of <paramref name="kind"/>, hidden, as the last child of <paramref name="root"/>.</summary>
    public static NativeTargetBar Make(UiHost host, object root, int kind)
    {
        var form = Forms[kind];
        var clip = New<AsMovieClip>(host, "flash.display.MovieClip");
        var gauge = New<AsSprite>(host, "flash.display.Sprite");
        clip.y = form.Top;
        gauge.x = -form.Half;
        clip.visible = false;
        host.Invoke(clip, "addChild", gauge);
        host.Invoke(root, "addChild", clip);
        return new NativeTargetBar(host, form, clip, gauge);
    }

    static T New<T>(UiHost host, string type) where T : AsObject => (T)host.RT.Construct(host.RT.GetClass(type), Array.Empty<object>());

    void Mark(Marks what) { Marked |= what; Mark(); }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What is to be drawn again, once.</summary>
    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }

    /// <summary>A hit on <paramref name="v"/>'s target: another target, or one whose bar has gone, pops up as it is; the shown one's
    /// fill moves.</summary>
    public void Hit(TargetBarValues v)
    {
        bool same = v.Id == id && !Dead;
        bool pops = !same || phase != Phase.Shown, corpse = v.Empty && (same ? Fill.Empty : v.Before <= 0);
        if (!same || v.Empty) Delayed = false;
        if (v.Timer) { timed = true; stay = StayMs; }   // a target without a timer leaves a running one alone
        // a bar that is emptying shows its end first
        if (emptying && !Dead) return;
        if (!same) emptying = false;
        if (v.Empty && !corpse) v.Hp = NoHp;
        var what = Marks.Fill;
        if (v.Name != now.Name || v.Type != now.Type || v.Level != now.Level || v.Mark != now.Mark || v.Title != now.Title || v.Job != now.Job)
            what |= Marks.Texts;
        if (v.Hp != now.Hp) what |= Marks.Hp;
        if (v.Stage != now.Stage) what |= Marks.Stage;
        now = v;
        id = v.Id;
        if (Dead) what |= Marks.Texts;
        Dead = false;
        Filled = true;
        phase = Phase.Shown;
        Clip.visible = true;
        if (pops) { popAt = -FrameMs; popFrame = -1; Pop(0); }
        if (!same && v.Empty) Fill.Set(v.Before);
        SetShare(v.Share, v.Empty, same || v.Empty);
        Mark(what);
        if (corpse) { emptying = false; Fade(); }   // it was empty before the hit too
        Showing?.Invoke(true);
    }

    /// <summary>The shown target's HP changed without a hit.</summary>
    public void Update(double share, bool empty, string hp, int stage, string title)
    {
        if (empty) Delayed = false;
        if (emptying || Dead) return;
        if (empty) hp = NoHp;
        if (hp != now.Hp) { now.Hp = hp; Mark(Marks.Hp); }
        if (stage != now.Stage) { now.Stage = stage; Mark(Marks.Stage); }
        if (title != now.Title) { now.Title = title; Mark(Marks.Texts); }
        SetShare(share, empty, true);
    }

    void SetShare(double share, bool empty, bool moves)
    {
        (now.Share, now.Empty) = (share, empty);
        if (moves) Fill.Go(share); else Fill.Set(share);
        if (empty && !emptying) { emptyAt = Fill.Moving ? 0 : BarFill.MoveMs + 2 * FrameMs; timed = false; }   // from now on it goes when it is empty
        emptying = empty;
    }

    /// <summary>The target left the field.</summary>
    public void Destroy(int target)
    {
        if (target != id || phase == Phase.Gone || Dead || phase == Phase.Fading && fadeAt > FadeMs - 1) return;
        Fade();
    }

    /// <summary>The name again (streamer mode).</summary>
    public void Rename(string name)
    {
        if (name == now.Name) return;
        now.Name = name;
        Mark(Marks.Texts);
    }

    public void ShowHp(bool on)
    {
        if (on == hpShown) return;
        hpShown = on;
        Mark(Marks.Hp);
    }

    void Fade()
    {
        phase = Phase.Fading;
        fadeAt = 0;
        timed = false;
        if (Dead) emptying = false;   // a hit from now on counts again
        Pop(PopScale.Length - 1);   // a bar still popping up fades at its full size
    }

    /// <summary>Lets <paramref name="ms"/> pass.</summary>
    public void Step(double ms)
    {
        if (phase == Phase.Gone) return;
        if (Fill.Step(ms)) Mark(Marks.Fill);
        if (Popping && Clip.visible)
        {
            popAt += ms;
            Pop(Math.Clamp((int)(popAt / FrameMs + .1), 0, PopScale.Length - 1));
        }
        if (emptying)
        {
            emptyAt += ms;
            if (!Dead && emptyAt > BarFill.MoveMs + FrameMs + 1) { (Dead, Filled) = (true, false); Mark(Marks.Fill | Marks.Texts); }
            if (emptyAt > BarFill.MoveMs + EmptyMs + 2 * FrameMs + 1) { emptyAt = double.NegativeInfinity; Leave(); }
        }
        if (timed && phase == Phase.Shown && (stay -= ms) <= 1e-6) Leave();
        if (phase == Phase.Fading)
        {
            fadeAt += ms;
            Gauge.alpha = Math.Max(0, 1 - fadeAt / FadeMs);
            if (fadeAt > FadeMs + 1) Go();
        }
    }

    /// <summary>Its time is over: a target that is held on screen gets the same time once more.</summary>
    void Leave()
    {
        timed = Delayed;
        if (Delayed) { Delayed = false; stay = StayMs; }
        else Fade();
    }

    void Go()
    {
        phase = Phase.Gone;
        emptying = false;
        // a bar put away for another target's meanwhile still knows its own: the next hit goes on from its last fill
        if (!Clip.visible) return;
        id = 0;
        Clip.visible = false;
        Showing?.Invoke(false);
    }

    /// <summary>It is still growing to its size; nothing is to be drawn again for the sizes in between.</summary>
    public bool Popping => popFrame < PopScale.Length - 1;

    void Pop(int frame)
    {
        if (frame == popFrame) return;
        popFrame = frame;
        double k = PopScale[frame];
        Gauge.scaleX = Gauge.scaleY = k;
        Gauge.x = -Is.Half * k;
        Gauge.y = (Is.High ? PopHigh : PopLow)[frame];
        Gauge.alpha = PopAlpha[frame];
    }

    // ---- the mouse: the bar has nothing to press and no tooltip of its own

    /// <summary>The mouse meets the bar where the movie's pictures are, so a click there does not reach the field.</summary>
    protected override void AddHits(AsGraphics g)
    {
        foreach (var r in Is.Hits) g.drawRect(r.X, r.Y, r.W, r.H);
    }
    public override object At(double x, double y) => null;
    public override AsTooltip TooltipOf(object hit) => null;
    public override RectD PlaceOf(object hit) => default;

    // ---- the HP text's room

    /// <summary>The space kept between the end of what stands left of the HP text and its start.</summary>
    const double HpGap = 6;
    /// <summary>The room a long type text leaves the HP text.</summary>
    const double LeastHpRoom = 48;

    /// <summary>The widest the HP text's field grows, by kind.</summary>
    static double WidestHp(int kind) => kind switch { 0 => 520, 1 => 460, 2 => 280, _ => 240 };

    /// <summary>How much of a type text that starts at <paramref name="x"/> is shown when the HP field ends at
    /// <paramref name="hpEnd"/>: all of its field, less when it would reach the HP text.</summary>
    public static double TypeRoom(double x, double field, double text, double hpEnd)
    {
        double limit = hpEnd - 2 - HpGap - LeastHpRoom;
        return x + 2 + Math.Min(text, Math.Max(0, field - 4)) > limit ? Math.Max(4, limit - x + 2) : field;
    }

    /// <summary>The HP text that fits, and its field's width (its right end stays): the whole text while it has room between
    /// <paramref name="leftEnd"/> (0 for nothing there) and the field's end, else a shorter form, else the last one in a field
    /// so narrow that it is drawn smaller. The rules of <see cref="UpperHpBarController"/>'s FitHpField.</summary>
    public (string Text, double Width) FitHp(double x, double width, double leftEnd, bool raw, Func<string, double> measure)
    {
        double widest = Math.Max(width, WidestHp(Is.Kind)), room = widest - 4;
        if (leftEnd > 0) room = Math.Min(room, x + width - 2 - HpGap - leftEnd);
        string s = Hp;
        double w = measure(s);
        if (raw) return (s, Math.Min(w, width - 4) <= room ? width : Math.Max(room + 4, 8));
        for (int i = 1; w > room && ShorterHp?.Invoke(i) is { } less; i++) w = measure(s = less);
        if (w > room) return (s, Math.Max(room + 4, 8));
        return (s, w > width - 6 ? Math.Min(widest, Math.Ceiling(w) + 12) : width);
    }
}
