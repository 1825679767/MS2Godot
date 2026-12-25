using System;
using System.Collections.Generic;

namespace Ms2.Ui.Touch;

/// <summary>What a press at a point does: nothing of its own, a button, slot or row, or one of those that spends, sells or
/// destroys something (<see cref="WindowTargets.IsRiskyName"/>).</summary>
public enum FingerHit : byte { None, Target, Risky }

/// <summary>How a finger that moves is read. <see cref="Raw"/>: no window there, the finger is the mouse. <see cref="Plain"/>: a
/// drag is the mouse's (a map, a text). <see cref="Slot"/>: its item is dragged after a long press only. <see cref="Handle"/>: a
/// scroll bar, a slider, an arrow that repeats while it is held. <see cref="Turn"/>: a figure, which the mouse turns with its right button.
/// <see cref="TurnMove"/>: one that the left button moves; that takes a long press.</summary>
public enum FingerSpot : byte { Raw, Plain, Slot, Handle, Turn, TurnMove }

/// <summary>What is at a point. <see cref="Row"/>: pixels of one wheel step of what scrolls there, 0 when nothing does.
/// <see cref="Unit"/>: pixels of one unit of the movie. <see cref="Double"/>, <see cref="Right"/>: a double click and the right
/// button do something there. <see cref="Off"/>: a disabled button, which takes the finger from what is beside it and does nothing.</summary>
public readonly record struct FingerPlace(FingerHit Hit, FingerSpot Spot, float Row = 0f, float Unit = 1f, bool Double = false, bool Right = false, bool Off = false);

public enum FingerAct : byte
{
    /// <summary>The mouse goes to (X, Y), its button as it is.</summary>
    Move,
    Press,
    Release,
    /// <summary>The button goes up and nothing is clicked: the finger was lost.</summary>
    Cancel,
    RightPress,
    RightRelease,
    /// <summary>The right button goes up and nothing is clicked.</summary>
    RightCancel,
    /// <summary><see cref="FingerEvent.N"/> wheel steps at (X, Y), above 0 up.</summary>
    Wheel,
    /// <summary>The mouse leaves the windows: nothing stays lit and no tooltip stays.</summary>
    Away,
    /// <summary>A long press ended on something with a second function: the small menu opens at (X, Y).</summary>
    Menu,
    /// <summary>What follows waits for the next frame.</summary>
    Frame,
}

public readonly record struct FingerEvent(FingerAct Act, float X, float Y, int N = 0);

/// <summary>
/// Port extension, not in the client: reads the fingers on a window as mouse input. Plain data without an engine: the host sends each
/// finger's down, move and up with a clock in milliseconds, calls <see cref="Tick"/> each frame and then takes that frame's events
/// with <see cref="Next"/>.
/// <para>A tap is a click where the finger lifts, on the nearest target within <see cref="SnapMm"/>. A finger that moves scrolls what
/// is under it. A long press shows the tooltip; a slot's item can then be dragged, and a lift opens the menu of its other
/// functions. A drag on a figure turns it. Two fingers scroll too, or zoom where nothing scrolls. Two quick taps are never a double click.</para>
/// </summary>
public sealed class WindowFinger
{
    public const float SnapMm = 3f, SlipMm = 2f, PinchMm = 5f;
    public const double LongMs = 500, HandleMs = 150;
    /// <summary>As <see cref="TouchReader.DecideFrames"/>: a stalled game does not turn a tap into a long press.</summary>
    public const int DecideFrames = TouchReader.DecideFrames;
    /// <summary>Taps nearer in time than this at one place are kept apart (the movies count a double click within 300 ms).</summary>
    public const double AgainMs = 450;
    const double StillMs = 80, GlideSeconds = 0.325;
    const float GlideStopMm = 12f, GlideMostMm = 900f;

    enum Phase : byte { Idle, Wait, Dead, Scroll, Held, Mouse, Turn, Two }

    readonly Func<float, float, FingerPlace> at;
    readonly List<FingerEvent> queue = new();
    int head;

    Phase phase;
    int first = -1, second = -1, frames;
    bool noTap;             // the finger only stopped a list that was moving
    double downAt, movedAt, clock;
    float x0, y0, x, y;     // the first finger: where it landed and where it is
    float x2, y2;
    float px, py;           // the point it stands for
    FingerPlace place;
    float rest, speed, pending, wheelX, wheelY, row;
    float spread, middle;
    double tapAt = double.NegativeInfinity;
    float tapX, tapY;

    public WindowFinger(Func<float, float, FingerPlace> at) => this.at = at;

    /// <summary>Pixels of a millimetre.</summary>
    public float PxPerMm = 1f;

    public bool AnyFinger => first >= 0;
    /// <summary>The mouse button is down for a finger.</summary>
    public bool Pressed => phase is Phase.Mouse or Phase.Turn;
    /// <summary>A finger is down or a list still moves.</summary>
    public bool Moving => first >= 0 || speed != 0f;
    /// <summary>A finger is down, a list still moves or events wait.</summary>
    public bool Busy => first >= 0 || speed != 0f || head < queue.Count;

    /// <summary>The next event of this frame.</summary>
    public bool Next(out FingerEvent e)
    {
        if (head < queue.Count)
        {
            e = queue[head++];
            if (head == queue.Count) { queue.Clear(); head = 0; }
            if (e.Act != FingerAct.Frame) return true;
        }
        e = default;
        return false;
    }

    void Send(FingerAct act, float ex = 0f, float ey = 0f, int n = 0)
    {
        if (head < queue.Count && act is FingerAct.Move or FingerAct.Wheel && queue[^1] is var last && last.Act == act
            && (act == FingerAct.Move || (last.X == ex && last.Y == ey)))
        {
            queue[^1] = new FingerEvent(act, ex, ey, last.N + n);
            return;
        }
        queue.Add(new FingerEvent(act, ex, ey, n));
    }

    /// <summary>The point a finger at (<paramref name="fx"/>, <paramref name="fy"/>) stands for: itself when it hits something, a disabled button too, else
    /// the nearest target within <see cref="SnapMm"/>. Something risky is only ever hit itself, and where it is the nearest the
    /// finger hits nothing rather than what lies behind it.</summary>
    public static (float X, float Y, FingerPlace Place) Nearest(Func<float, float, FingerPlace> at, float fx, float fy, float pxPerMm)
    {
        var here = at(fx, fy);
        if (here.Hit != FingerHit.None || here.Off || here.Spot == FingerSpot.Raw) return (fx, fy, here);
        for (int ring = 1; ring <= (int)SnapMm; ring++)
        {
            int around = ring == 1 ? 8 : 12;
            (float X, float Y, FingerPlace Place) found = default;
            for (int i = 0; i < around; i++)
            {
                var (s, c) = MathF.SinCos(i * MathF.Tau / around);
                float tx = fx + c * ring * pxPerMm, ty = fy + s * ring * pxPerMm;
                var p = at(tx, ty);
                if (p.Hit == FingerHit.Risky) return (fx, fy, here);
                if (p.Hit == FingerHit.Target && found.Place.Hit == FingerHit.None) found = (tx, ty, p);
            }
            if (found.Place.Hit == FingerHit.None) continue;
            // a point on the target's very edge is beside it again once the mouse has rounded it: one pixel further in, where that is still a target
            float ox = found.X - fx, oy = found.Y - fy, far = (MathF.Sqrt(ox * ox + oy * oy) + 1f) / (ring * pxPerMm);
            var (ix, iy) = (fx + ox * far, fy + oy * far);
            return at(ix, iy) is { Hit: FingerHit.Target } inside ? (ix, iy, inside) : found;
        }
        return (fx, fy, here);
    }

    public void Down(int id, float fx, float fy, double now)
    {
        clock = now;
        if (first >= 0)
        {
            if (second >= 0 || id == first || phase is Phase.Mouse or Phase.Idle) return;
            (second, x2, y2) = (id, fx, fy);
            if (phase == Phase.Turn) Send(FingerAct.RightCancel, x, y);   // the second finger of a zoom came a little later
            StartTwo();
            return;
        }
        noTap = speed != 0f;
        speed = rest = pending = 0f;
        Send(FingerAct.Away);
        (first, second, frames, downAt, movedAt) = (id, -1, 0, now, now);
        (x0, y0, x, y) = (fx, fy, fx, fy);
        var here = at(fx, fy);
        (px, py, place) = Nearest(at, fx, fy, PxPerMm);
        // what lies under the finger itself decides how it moves, unless that is only the window's own ground
        if (here.Spot != FingerSpot.Plain || here.Row > 0f) place = place with { Spot = here.Spot };
        if (here.Row > 0f) place = place with { Row = here.Row };
        if (place.Spot == FingerSpot.Raw) StartMouse(fx, fy);
        else phase = Phase.Wait;
    }

    void StartMouse(float fx, float fy)
    {
        phase = Phase.Mouse;
        Send(FingerAct.Move, fx, fy);
        Send(FingerAct.Press, fx, fy);
        Send(FingerAct.Frame);
    }

    void StartTurn()
    {
        phase = Phase.Turn;
        Send(FingerAct.Move, x0, y0);
        Send(FingerAct.RightPress, x0, y0);
        Send(FingerAct.Frame);
        Send(FingerAct.Move, x, y);
    }

    void StartScroll()
    {
        phase = Phase.Scroll;
        (wheelX, wheelY, row) = (x0, y0, place.Row);
        rest = pending = speed = 0f;
    }

    void StartTwo()
    {
        if (phase == Phase.Held) Send(FingerAct.Away);
        phase = Phase.Two;
        speed = rest = pending = 0f;
        row = place.Row > 0f ? place.Row : at(x2, y2).Row;
        (wheelX, wheelY) = place.Row > 0f ? (x0, y0) : row > 0f ? (x2, y2) : ((x + x2) / 2f, (y + y2) / 2f);
        (spread, middle) = (Spread(), (y + y2) / 2f);
    }

    float Spread() => MathF.Sqrt((x - x2) * (x - x2) + (y - y2) * (y - y2));

    public void Move(int id, float fx, float fy, double now)
    {
        clock = now;
        if (id == second) (x2, y2) = (fx, fy);
        else if (id != first) return;
        float by = fy - y;
        if (id == first) (x, y) = (fx, fy);
        switch (phase)
        {
            case Phase.Wait:
                if (Slipped()) Slip();
                break;
            case Phase.Held:
                if (!Slipped()) break;
                if (place.Hit == FingerHit.Risky && place.Spot != FingerSpot.Slot) { phase = Phase.Dead; Send(FingerAct.Away); break; }
                if (place.Spot == FingerSpot.Turn) { StartTurn(); break; }
                StartMouse(px, py);
                Send(FingerAct.Move, x, y);
                break;
            case Phase.Mouse or Phase.Turn:
                Send(FingerAct.Move, x, y);
                break;
            case Phase.Scroll:
                Scroll(by, now);
                break;
            case Phase.Two:
                Two();
                break;
        }
    }

    bool Slipped()
    {
        float d = SlipMm * PxPerMm;
        return (x - x0) * (x - x0) + (y - y0) * (y - y0) > d * d;
    }

    void Slip()
    {
        if (place.Spot == FingerSpot.Handle) { StartMouse(px, py); Send(FingerAct.Move, x, y); }
        else if (place.Spot is FingerSpot.Turn or FingerSpot.TurnMove) StartTurn();
        else if (place.Row > 0f) { StartScroll(); Scroll(y - y0, clock); speed = 0f; }
        else if (place.Spot == FingerSpot.Slot || place.Hit == FingerHit.Risky) phase = Phase.Dead;
        else { StartMouse(x0, y0); Send(FingerAct.Move, x, y); }
    }

    void Scroll(float by, double now)
    {
        rest += by;
        pending += by;
        double dt = now - movedAt;
        if (dt > 0)
        {
            float v = (float)(pending / dt * 1000), part = (float)Math.Min(1, dt / 50);
            speed += (v - speed) * part;
            pending = 0f;
            movedAt = now;
        }
        Steps();
    }

    void Steps()
    {
        if (row <= 0f) return;
        int n = (int)(rest / row);
        if (n == 0) return;
        rest -= n * row;
        Send(FingerAct.Wheel, wheelX, wheelY, n);
    }

    void Two()
    {
        if (row > 0f)
        {
            float m = (y + y2) / 2f;
            rest += m - middle;
            middle = m;
            Steps();
            return;
        }
        float step = PinchMm * PxPerMm;
        int n = (int)((Spread() - spread) / step);
        if (n == 0) return;
        spread += n * step;
        Send(FingerAct.Wheel, wheelX, wheelY, n);
    }

    /// <summary><paramref name="lost"/>: the system took the finger, it was not lifted.</summary>
    public void Up(int id, float fx, float fy, double now, bool lost = false)
    {
        clock = now;
        if (id == second)
        {
            second = -1;
            if (phase == Phase.Two) phase = Phase.Dead;
            return;
        }
        if (id != first) return;
        // a lift where the last move ended is no slower finger
        if (!lost && (fx != x || fy != y)) Move(id, fx, fy, now);
        if (second >= 0)
        {
            (first, x, y) = (second, x2, y2);
            second = -1;
            phase = Phase.Dead;
            return;
        }
        var was = phase;
        phase = Phase.Idle;
        first = -1;
        switch (was)
        {
            case Phase.Wait when !lost && !noTap:
                Tap(now);
                break;
            case Phase.Held when !lost && (place.Double || place.Right):
                Send(FingerAct.Menu, px, py);
                break;
            case Phase.Held when lost:
                Send(FingerAct.Away);
                break;
            case Phase.Mouse:
                Send(lost ? FingerAct.Cancel : FingerAct.Release, x, y);
                Send(FingerAct.Frame);
                Send(FingerAct.Away);
                break;
            case Phase.Turn:
                Send(lost ? FingerAct.RightCancel : FingerAct.RightRelease, x, y);
                Send(FingerAct.Frame);
                Send(FingerAct.Away);
                break;
            case Phase.Scroll:
                float most = GlideMostMm * PxPerMm;
                speed = lost || now - movedAt > StillMs ? 0f : Math.Clamp(speed, -most, most);
                if (MathF.Abs(speed) < GlideStopMm * PxPerMm) speed = 0f;
                break;
        }
    }

    void Tap(double now)
    {
        float tx = px, ty = py, unit = MathF.Max(place.Unit, 1f);
        if (now - tapAt < AgainMs && MathF.Abs(tx - tapX) < unit && MathF.Abs(ty - tapY) < unit) tx = tapX + unit * 1.05f;
        (tapAt, tapX, tapY) = (now, tx, ty);
        Send(FingerAct.Move, tx, ty);
        Send(FingerAct.Press, tx, ty);
        Send(FingerAct.Frame);
        Send(FingerAct.Release, tx, ty);
        Send(FingerAct.Frame);
        Send(FingerAct.Away);
    }

    /// <summary>The menu's first line: a double click at the point.</summary>
    public void DoubleClick(float fx, float fy, double now)
    {
        (tapAt, tapX, tapY) = (now, fx, fy);
        Send(FingerAct.Move, fx, fy);
        for (int i = 0; i < 2; i++)
        {
            Send(FingerAct.Press, fx, fy);
            Send(FingerAct.Release, fx, fy);
        }
        Send(FingerAct.Frame);
        Send(FingerAct.Away);
    }

    /// <summary>The menu's second line: the right button at the point.</summary>
    public void RightClick(float fx, float fy)
    {
        Send(FingerAct.Move, fx, fy);
        Send(FingerAct.RightPress, fx, fy);
        Send(FingerAct.Frame);
        Send(FingerAct.RightRelease, fx, fy);
        Send(FingerAct.Frame);
        Send(FingerAct.Away);
    }

    /// <summary>Each frame, before the events are taken.</summary>
    public void Tick(double now)
    {
        double dt = Math.Clamp((now - clock) / 1000, 0, 0.1);
        clock = now;
        if (first >= 0) frames++;
        if (phase == Phase.Wait && frames >= DecideFrames)
        {
            if (place.Spot == FingerSpot.Handle && now - downAt >= HandleMs) StartMouse(px, py);
            else if (now - downAt >= LongMs && !noTap)
            {
                phase = Phase.Held;
                Send(FingerAct.Move, px, py);
            }
        }
        if (first < 0 && speed != 0f)
        {
            rest += speed * (float)dt;
            speed *= (float)Math.Exp(-dt / GlideSeconds);
            Steps();
            if (MathF.Abs(speed) < GlideStopMm * PxPerMm) speed = rest = 0f;
        }
    }

    /// <summary>The window closed, the scene changed or the app lost the focus: every finger is let go of, and what it pressed is not
    /// clicked. The fingers still down do nothing until they are lifted.</summary>
    public void ReleaseAll()
    {
        bool pressed = phase == Phase.Mouse, right = phase == Phase.Turn, any = first >= 0 || speed != 0f;
        // a click that waits for its next frame is not finished either
        for (int i = head; i < queue.Count; i++)
        {
            if (queue[i].Act == FingerAct.Release) pressed = true;
            if (queue[i].Act == FingerAct.RightRelease) right = true;
            if (queue[i].Act != FingerAct.Frame) any = true;
        }
        queue.Clear();
        head = 0;
        (first, second, phase) = (-1, -1, Phase.Idle);
        speed = rest = pending = 0f;
        if (pressed) Send(FingerAct.Cancel, x, y);
        if (right) Send(FingerAct.RightCancel, x, y);
        if (any) Send(FingerAct.Away);
    }
}
