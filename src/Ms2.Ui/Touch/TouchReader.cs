using System;

namespace Ms2.Ui.Touch;

/// <summary>How a quick slot reads a finger. <see cref="Press"/>: no aim (a buff, an item). <see cref="Aim"/>: a drag gives the
/// cast its direction. <see cref="Held"/>: a charge or channel, the press starts it and the lift ends it. <see cref="Once"/>: one
/// press is one use, never a repeat (the chain place).</summary>
public enum TouchUse : byte { Empty, Press, Aim, Held, Once }

public enum TouchAct : byte
{
    /// <summary>A short tap on the free field: a click at (X, Y).</summary>
    FieldTap,
    /// <summary>A finger that stayed where it landed on the free field, still down: the right mouse button at (X, Y). Not where
    /// the stick rests, a thumb waits there, and not beside another finger on the controls: the menu it opens takes their keys.</summary>
    FieldHold,
    /// <summary>Use quick slot <see cref="TouchEvent.Slot"/> once, in the direction (X, Y) unless both are 0.</summary>
    SlotUse,
    /// <summary>The slot's key goes down and stays down until <see cref="SlotUp"/>.</summary>
    SlotDown,
    SlotUp,
    /// <summary>A finger landed on or left another button (jump, interact, dash).</summary>
    ButtonDown,
    ButtonUp,
    /// <summary>A button that acts as the finger lifts from it (items, next target).</summary>
    ButtonTap,
    /// <summary>The item button was held: the second item.</summary>
    ButtonLong,
    /// <summary>The slot's skill or item was dragged off its button and let go beside the buttons: the slot is emptied.</summary>
    SlotOff,
}

/// <summary>What the reader made of the fingers. X and Y: pixels for a tap or hold on the field, else a unit direction (x right, y up the screen).</summary>
public readonly record struct TouchEvent(TouchAct Act, TouchButton Button, int Slot, float X, float Y);

/// <summary>
/// Port extension, not in the client: reads fingers as the touch controls' gestures. Plain data without an engine: the host sends
/// every finger's down, move and up with a clock in milliseconds, calls <see cref="Tick"/> each frame, takes the events with
/// <see cref="Next"/>, and polls the stick, the camera drag and the pinch. A finger keeps the control it began on until it lifts.
/// <para>A slot press stays undecided for a moment: a lift is a tap, a still finger holds the key, a fast drag that lifts is a
/// flick (outward the same place on the second page, inward on the third, along the arc a page turn), and a drag that stays
/// down aims. A lift short of <see cref="FlickMm"/> is always a tap.</para>
/// <para>The compact layout has four pages, so there an outward flick uses the same place on the next page and an inward one on the
/// previous; a flick on the attack button is the next target, and the item button held is the second item. While a window with things
/// for the slots is open (<see cref="Arranging"/>) a held or dragged skill is taken out of its slot in place of a hold and an aim.</para>
/// </summary>
public sealed class TouchReader
{
    public const int MaxFingers = 10;
    /// <summary>A still finger holds the slot's key after this long, on a slot that aims after <see cref="AimHoldMs"/> (time to
    /// start the drag); a drag still down after <see cref="FlickMs"/> aims.</summary>
    public const double HoldMs = 150, AimHoldMs = 250, FlickMs = 220, FieldTapMs = 300, PageMs = 3000, CompactPageMs = 5000,
        LongMs = 350, FieldHoldMs = 500;
    /// <summary>None of these times is over before the finger has been down for this many frames: when the game runs slowly or stalls,
    /// a finger's whole flick arrives within a few frames, and the clock alone would read it as a hold.</summary>
    public const int DecideFrames = 4;
    /// <summary>Millimetres: a finger that moved less is still, a flick is at least this long, an aim nearer than this has no direction.</summary>
    public const float SlipMm = 2.5f, FlickMm = 5f, AimMm = 4f;
    /// <summary>The part of the stick's radius that reads as centred.</summary>
    public const float StickDead = 0.15f;
    /// <summary>A slot is emptied only by a finger let go this far from where it landed: not by one that slips off the rim or by a
    /// flick that took too long.</summary>
    public const float TakeOffMm = 12f;

    enum Role : byte { Free, Dead, Stick, Look, Arc, Slot, Button }
    enum Phase : byte { Wait, Drag, Hold, Aim, Take }

    struct Finger
    {
        public int Id;
        public Role Role;
        public Phase Phase;
        public TouchButton Button;
        public int Slot;
        public bool Moved, KeyDown, Long, Arrange;
        public float X0, Y0, X, Y;
        public double Down;
        public int Frames;
    }

    readonly Finger[] fingers = new Finger[MaxFingers];
    readonly TouchEvent[] queue = new TouchEvent[64];
    int head, count;
    double pageSince;

    public TouchLayout Layout { get; }
    /// <summary>How each quick slot reads a finger; the host fills it when the slots change.</summary>
    public readonly TouchUse[] Uses = new TouchUse[TouchLayout.Slots];
    /// <summary>The first page's arc place whose press runs the chain, -1 for none (a use of that slot is the chain's). It reads as
    /// <see cref="TouchUse.Once"/>; the other pages show their own slots there.</summary>
    public int ChainPlace = -1;
    /// <summary>Keep the page shown instead of going back to the first after a cast or <see cref="PageMs"/>.</summary>
    public bool KeepPage;
    /// <summary>The compact layout: the page goes back to the first <see cref="CompactPageMs"/> after the last skill. Else it stays.</summary>
    public bool PageReturns;
    /// <summary>The compact layout: the page stays for now, whatever the option says.</summary>
    public bool HoldPage;
    public bool CameraDrag = true;
    /// <summary>The compact layout, while the skill window or the bag is open: a slot's finger that lands now casts by a tap or a flick
    /// only. Held or dragged on, it has the slot's content under it (<see cref="TakenSlot"/>).</summary>
    public bool Arranging;
    float keepLeft, keepTop, keepRight, keepBottom;
    /// <summary>The original bar of slots where it shows beside the buttons: a skill let go on it stays in its slot.</summary>
    public void KeepOn(float left, float top, float width, float height) => (keepLeft, keepTop, keepRight, keepBottom) = (left, top, left + width, top + height);

    public int Page { get; private set; }
    /// <summary>The stick: a unit direction (x right, y up the screen) with its lean in 0..1; all 0 while centred.</summary>
    public float StickX { get; private set; }
    public float StickY { get; private set; }
    public float StickLean { get; private set; }
    public bool StickHeld { get; private set; }
    public float StickBaseX { get; private set; }
    public float StickBaseY { get; private set; }
    /// <summary>The slot being aimed or held (-1 for none) and its direction, 0 while the finger gives none.</summary>
    public int AimSlot { get; private set; } = -1;
    public TouchButton AimButton { get; private set; } = TouchButton.None;
    public float AimX { get; private set; }
    public float AimY { get; private set; }
    /// <summary>The aim is still undecided (a lift casts), so the cancel mark shows; and the finger is on that mark.</summary>
    public bool CanCancel { get; private set; }
    public bool OnCancel { get; private set; }
    /// <summary>The slot whose content a finger carries (-1 for none), where the finger is, and whether a lift there empties the slot.</summary>
    public int TakenSlot { get; private set; } = -1;
    public float TakenX { get; private set; }
    public float TakenY { get; private set; }
    public bool TakenOff { get; private set; }
    /// <summary>Changes with everything a picture of the buttons shows; <see cref="StickVersion"/> with the stick alone.</summary>
    public int Version { get; private set; }
    public int StickVersion { get; private set; }

    float lookX, lookY, pinch, pinchLast;

    public TouchReader(TouchLayout layout) => Layout = layout;

    /// <summary>A finger that began on a control or the free field is down.</summary>
    public bool AnyFinger
    {
        get { for (int i = 0; i < MaxFingers; i++) if (fingers[i].Role > Role.Dead) return true; return false; }
    }

    /// <summary>No other finger steers, aims, presses a button or turns the camera.</summary>
    bool OnlyFinger(int finger)
    {
        for (int i = 0; i < MaxFingers; i++) if (i != finger && fingers[i].Role > Role.Dead) return false;
        return true;
    }

    public bool Pressed(TouchButton b)
    {
        for (int i = 0; i < MaxFingers; i++)
            if (fingers[i].Role is Role.Slot or Role.Button && fingers[i].Button == b) return true;
        return false;
    }

    public bool Next(out TouchEvent e)
    {
        if (count == 0) { e = default; return false; }
        e = queue[head];
        head = (head + 1) % queue.Length;
        count--;
        return true;
    }

    /// <summary>The button a quick slot is behind now: its place on the page shown, else the page button (the first step to it);
    /// None for no slot, and for another page's in the compact layout, which has a dot for each page instead (<see cref="TouchLayout.Dot"/>).</summary>
    public TouchButton ButtonOf(int slot)
    {
        if (slot < 0 || slot >= TouchLayout.Slots) return TouchButton.None;
        for (int place = 0; place < Layout.PagePlaces; place++)
            if (Layout.SlotOf(place, Page) == slot) return (TouchButton)place;
        return Layout.IsCompact ? TouchButton.None : TouchButton.Page;
    }

    /// <summary>The upper edge's middle of what stands for a quick slot now, in pixels: its round button, else the page button or, in
    /// the compact layout, its page's dot. Null when none shows.</summary>
    public (float X, float Y)? TopOf(int slot)
    {
        var b = ButtonOf(slot);
        if (Layout.Shown(b)) return (Layout.X(b), Layout.Y(b) - Layout.Radius(b));
        if (b != TouchButton.None || !Layout.IsCompact || slot < 0 || slot >= TouchLayout.Slots) return null;
        var (x, y, r) = Layout.Dot(slot / Layout.PagePlaces);
        return (x, y - r);
    }

    void Send(TouchAct act, TouchButton b, int slot = -1, float x = 0f, float y = 0f)
    {
        if (count == queue.Length) return;
        queue[(head + count++) % queue.Length] = new TouchEvent(act, b, slot, x, y);
    }

    /// <summary>The camera drag since the last call, in pixels.</summary>
    public void TakeLook(out float dx, out float dy) { dx = lookX; dy = lookY; lookX = lookY = 0f; }

    /// <summary>How far two fingers moved apart since the last call, in millimetres.</summary>
    public float TakePinch() { float p = pinch; pinch = 0f; return p; }

    int Find(int id)
    {
        for (int i = 0; i < MaxFingers; i++) if (fingers[i].Role != Role.Free && fingers[i].Id == id) return i;
        return -1;
    }

    TouchUse UseOf(int slot, TouchButton b) =>
        slot < 0 ? TouchUse.Empty : slot == ChainPlace ? TouchUse.Once : Uses[slot];

    static bool ActsOnLift(TouchButton b) => b is TouchButton.Item1 or TouchButton.Item2 or TouchButton.NextTarget or TouchButton.Page;

    /// <summary>A finger lands. False when it is not the controls' (no room for another finger).</summary>
    public bool Down(int id, float x, float y, double now)
    {
        int at = Find(id);
        if (at >= 0) Drop(at);          // its lift never came
        else for (int i = 0; i < MaxFingers && at < 0; i++) if (fingers[i].Role == Role.Free) at = i;
        if (at < 0) return false;
        ref var f = ref fingers[at];
        f = new Finger { Id = id, X0 = x, Y0 = y, X = x, Y = y, Down = now, Slot = -1, Button = Layout.Hit(x, y) };
        if (f.Button is >= TouchButton.Slot1 and <= TouchButton.Slot8)
        {
            f.Role = Role.Slot;
            f.Slot = Layout.SlotOf((int)f.Button, Page);
            f.Arrange = Arranging && Layout.IsCompact && UseOf(f.Slot, f.Button) is not (TouchUse.Empty or TouchUse.Once);
            if (Page != 0) pageSince = now;
        }
        else if (f.Button != TouchButton.None)
        {
            f.Role = Role.Button;
            if (!ActsOnLift(f.Button)) Send(TouchAct.ButtonDown, f.Button);
        }
        else if (Layout.InArc(x, y)) f.Role = Role.Arc;
        else if (!StickHeld && Layout.InStickZone(x))
        {
            f.Role = Role.Stick;
            StickHeld = true;
            StickBaseX = x;
            StickBaseY = y;
            StickVersion++;
            return true;
        }
        else
        {
            f.Role = Role.Look;
            StartPinch();
        }
        Version++;
        return true;
    }

    public void Move(int id, float x, float y, double now)
    {
        int at = Find(id);
        if (at < 0) return;
        ref var f = ref fingers[at];
        float dx = x - f.X, dy = y - f.Y;
        f.X = x;
        f.Y = y;
        bool wasMoved = f.Moved;
        if (!f.Moved && Travel(f) > SlipMm * Layout.PxPerMm) f.Moved = true;
        switch (f.Role)
        {
            case Role.Stick: MoveStick(x, y); break;
            case Role.Look:
                if (LookPair(out int a, out int b))
                {
                    if (at != a && at != b) break;      // a third finger turns and zooms nothing
                    float d = Distance(fingers[a], fingers[b]);
                    pinch += (d - pinchLast) / Layout.PxPerMm;
                    pinchLast = d;
                }
                else if (f.Moved && wasMoved && CameraDrag) { lookX += dx; lookY += dy; }
                break;
            case Role.Slot: MoveSlot(ref f, now); break;
        }
    }

    /// <summary>A finger lifts. <paramref name="lost"/>: the system took it, so nothing it was about to do happens.</summary>
    public void Up(int id, float x, float y, double now, bool lost = false)
    {
        int at = Find(id);
        if (at < 0) return;
        if (lost) { Drop(at); return; }
        Move(id, x, y, now);
        ref var f = ref fingers[at];
        switch (f.Role)
        {
            case Role.Stick:
                bool tap = !f.Moved && !Over(f, now, FieldTapMs);
                EndStick();
                if (tap) Send(TouchAct.FieldTap, TouchButton.None, -1, x, y);
                break;
            case Role.Look:
                if (!f.Moved && !Over(f, now, FieldTapMs)) Send(TouchAct.FieldTap, TouchButton.None, -1, x, y);
                break;
            case Role.Arc:
                if (!Over(f, now, FlickMs) && Travel(f) >= FlickMm * Layout.PxPerMm && FlickOf(f) is 2 or -2) TurnPage(FlickOf(f) / 2, now);
                break;
            case Role.Button: LiftButton(f, now); break;
            case Role.Slot: LiftSlot(ref f, now); break;
        }
        bool look = f.Role == Role.Look;
        f = default;
        if (look) StartPinch();
        Version++;
    }

    void LiftButton(in Finger f, double now)
    {
        if (!ActsOnLift(f.Button))
        {
            Send(TouchAct.ButtonUp, f.Button);
            if (Layout.IsCompact && f.Button == TouchButton.Attack && !Over(f, now, FlickMs) && Travel(f) >= FlickMm * Layout.PxPerMm)
                Send(TouchAct.ButtonTap, TouchButton.NextTarget);
            return;
        }
        if (f.Long) return;
        if (!Layout.Over(f.Button, f.X, f.Y, 1.3f)) return;
        if (f.Button == TouchButton.Page) TurnPage(1, now);
        else Send(TouchAct.ButtonTap, f.Button);
    }

    // ---- the slots ----

    void MoveSlot(ref Finger f, double now)
    {
        if (f.Phase == Phase.Wait && f.Moved) f.Phase = Phase.Drag;
        Decide(ref f, now);
        if (f.Phase is Phase.Hold or Phase.Aim) SetAim(f);
        else if (f.Phase == Phase.Take) Carry(f);
    }

    void Carry(in Finger f)
    {
        (TakenSlot, TakenX, TakenY) = (f.Slot, f.X, f.Y);
        bool kept = f.X >= keepLeft && f.X < keepRight && f.Y >= keepTop && f.Y < keepBottom;
        TakenOff = Arranging && !kept && Travel(f) >= TakeOffMm * Layout.PxPerMm && Layout.Hit(f.X, f.Y) == TouchButton.None && !Layout.InArc(f.X, f.Y);
        StickVersion++;     // drawn with what follows the fingers
    }

    void EndCarry()
    {
        (TakenSlot, TakenOff) = (-1, false);
        StickVersion++;
    }

    static bool Over(in Finger f, double now, double ms) => f.Frames >= DecideFrames && now - f.Down >= ms;

    /// <summary>Ends the undecided moment of a slot press when its time is over.</summary>
    void Decide(ref Finger f, double now)
    {
        if (f.Arrange)
        {
            if (f.Long || !(f.Phase == Phase.Wait && Over(f, now, AimHoldMs) || f.Phase == Phase.Drag && Over(f, now, FlickMs))) return;
            f.Long = true;
            if (TakenSlot >= 0) return;     // another finger carries one: this one does nothing more, after the other's lift too
            f.Phase = Phase.Take;
            Carry(f);
            return;
        }
        if (f.Phase == Phase.Wait && Over(f, now, UseOf(f.Slot, f.Button) == TouchUse.Aim ? AimHoldMs : HoldMs)) StartHold(ref f);
        else if (f.Phase == Phase.Drag && Over(f, now, FlickMs))
        {
            var use = UseOf(f.Slot, f.Button);
            if (use == TouchUse.Held) { StartHold(ref f); return; }
            f.Phase = Phase.Aim;
            SetAim(f);
            Version++;
        }
    }

    void StartHold(ref Finger f)
    {
        f.Phase = Phase.Hold;
        SetAim(f);
        switch (UseOf(f.Slot, f.Button))
        {
            case TouchUse.Empty: break;
            case TouchUse.Once: Send(TouchAct.SlotUse, f.Button, f.Slot); break;
            default:
                f.KeyDown = true;
                Send(TouchAct.SlotDown, f.Button, f.Slot, AimX, AimY);
                break;
        }
        Version++;
    }

    void SetAim(in Finger f)
    {
        var use = UseOf(f.Slot, f.Button);
        if (use == TouchUse.Empty) return;
        float ax = 0f, ay = 0f;
        float dx = f.X - f.X0, dy = f.Y0 - f.Y, d = MathF.Sqrt(dx * dx + dy * dy);
        if (use != TouchUse.Press && d >= AimMm * Layout.PxPerMm) { ax = dx / d; ay = dy / d; }
        bool can = f.Phase == Phase.Aim, on = can && Layout.Over(TouchButton.Cancel, f.X, f.Y, 1.2f);
        if (AimSlot == f.Slot && AimButton == f.Button && ax == AimX && ay == AimY && can == CanCancel && on == OnCancel) return;
        (AimSlot, AimButton, AimX, AimY, CanCancel, OnCancel) = (f.Slot, f.Button, ax, ay, can, on);
        Version++;
    }

    /// <summary>The finger's aim ends; another slot's finger still down shows its own again.</summary>
    void EndAim(ref Finger f)
    {
        if (AimSlot != f.Slot || AimButton != f.Button) return;
        f.Phase = Phase.Wait;       // no longer one that aims
        (AimSlot, AimButton, AimX, AimY, CanCancel, OnCancel) = (-1, TouchButton.None, 0f, 0f, false, false);
        Version++;
        for (int i = 0; i < MaxFingers; i++)
            if (fingers[i].Role == Role.Slot && fingers[i].Phase is Phase.Hold or Phase.Aim) { SetAim(fingers[i]); return; }
    }

    void LiftSlot(ref Finger f, double now)
    {
        if (f.Phase == Phase.Take)
        {
            if (TakenOff) Send(TouchAct.SlotOff, f.Button, f.Slot);
            EndCarry();
            return;
        }
        if (f.Arrange && Over(f, now, AimHoldMs)) return;       // another finger carries a slot already
        var use = UseOf(f.Slot, f.Button);
        switch (f.Phase)
        {
            case Phase.Drag when Travel(f) >= FlickMm * Layout.PxPerMm:
                int flick = FlickOf(f);
                if (flick is 2 or -2) { TurnPage(flick / 2, now); break; }
                int slot = Layout.SlotOf((int)f.Button, Layout.IsCompact ? NextPage(flick) : flick > 0 ? 1 : 2);
                if (UseOf(slot, f.Button) != TouchUse.Empty) Use(f.Button, slot, 0f, 0f, now);
                break;
            case Phase.Wait or Phase.Drag:
                if (use != TouchUse.Empty) Use(f.Button, f.Slot, 0f, 0f, now);
                break;
            case Phase.Hold:
                if (f.KeyDown) Send(TouchAct.SlotUp, f.Button, f.Slot);
                if (use != TouchUse.Empty) Used(now);
                break;
            case Phase.Aim:
                SetAim(f);      // another slot's finger may have moved last
                if (use == TouchUse.Empty || OnCancel) break;
                // a slot without a direction is used only by a finger back on its button
                if (use == TouchUse.Press && !Layout.Over(f.Button, f.X, f.Y, 1.3f)) break;
                Use(f.Button, f.Slot, AimX, AimY, now);
                break;
        }
        EndAim(ref f);
    }

    void Use(TouchButton b, int slot, float x, float y, double now)
    {
        Send(TouchAct.SlotUse, b, slot, x, y);
        Used(now);
    }

    void Used(double now)
    {
        if (Layout.IsCompact) pageSince = now;
        else if (!KeepPage) SetPage(0);
    }

    /// <summary>Which way a drag went from its button: 1 outward and -1 inward (from the arc's pivot; for the pivot's own button
    /// from the screen's corner), 2 and -2 along the arc (up over the thumb is the next page).</summary>
    int FlickOf(in Finger f)
    {
        float ox = f.X0 - Layout.PivotPxX, oy = f.Y0 - Layout.PivotPxY;
        if (f.Button == Layout.Pivot || ox * ox + oy * oy < 1f) { ox = Layout.Mirrored ? 1f : -1f; oy = -1f; }
        float o = MathF.Sqrt(ox * ox + oy * oy);
        ox /= o;
        oy /= o;
        float dx = f.X - f.X0, dy = f.Y - f.Y0;
        float radial = dx * ox + dy * oy, along = dy * ox - dx * oy;   // along > 0: clockwise on the screen
        if (MathF.Abs(radial) >= MathF.Abs(along)) return radial > 0f ? 1 : -1;
        return along > 0f != Layout.Mirrored ? 2 : -2;
    }

    // ---- pages ----

    /// <summary>Turns to the next (1) or the previous (-1) page, round the ends.</summary>
    public void TurnPage(int step, double now)
    {
        SetPage(NextPage(step));
        pageSince = now;
    }

    int NextPage(int step) => (Page + step + Layout.PageCount) % Layout.PageCount;

    /// <summary>Back to the first page: another layout has other pages.</summary>
    public void FirstPage() => SetPage(0);

    /// <summary>A finger is on a skill, the dodge or the item button, or turns the pages.</summary>
    public bool OnSkills
    {
        get
        {
            for (int i = 0; i < MaxFingers; i++)
                if (fingers[i].Role is Role.Slot or Role.Arc || fingers[i].Role == Role.Button && fingers[i].Button is TouchButton.Dash or TouchButton.Item1 or TouchButton.Item2) return true;
            return false;
        }
    }

    void SetPage(int page)
    {
        if (page == Page) return;
        Page = page;
        Version++;
    }

    // ---- the frame ----

    public void Tick(double now)
    {
        bool onArc = false;
        for (int i = 0; i < MaxFingers; i++)
        {
            ref var f = ref fingers[i];
            if (f.Role != Role.Free && f.Frames < DecideFrames) f.Frames++;
            if (f.Role is Role.Slot or Role.Arc) onArc = true;
            if (f.Role == Role.Slot) Decide(ref f, now);
            if (f.Role is Role.Look or Role.Stick && !f.Long && !f.Moved && Over(f, now, FieldHoldMs)
                && !(f.Role == Role.Stick && Layout.OnStick(f.X0, f.Y0)))
            {
                f.Long = true;
                if (OnlyFinger(i)) Send(TouchAct.FieldHold, TouchButton.None, -1, f.X, f.Y);
            }
            if (f.Role == Role.Button && !f.Long && f.Button == TouchButton.Item1 && Layout.IsCompact && Over(f, now, LongMs) && Layout.Over(f.Button, f.X, f.Y, 1.3f))
            {
                f.Long = true;
                Send(TouchAct.ButtonLong, f.Button);
            }
        }
        if (onArc || HoldPage && Layout.IsCompact) pageSince = now;
        else if (Page != 0 && (Layout.IsCompact ? PageReturns && now - pageSince >= CompactPageMs : !KeepPage && now - pageSince >= PageMs)) SetPage(0);
    }

    // ---- the stick, the camera ----

    void MoveStick(float x, float y)
    {
        float dx = x - StickBaseX, dy = StickBaseY - y, d = MathF.Sqrt(dx * dx + dy * dy), r = MathF.Max(1f, Layout.StickRadius);
        if (d > r * 1.5f)
        {
            // the base follows a thumb that slid far, so turning back answers at once
            float k = (d - r * 1.5f) / d;
            StickBaseX += dx * k;
            StickBaseY -= dy * k;
        }
        float lean = MathF.Min(1f, d / r);
        (StickX, StickY, StickLean) = lean < StickDead ? (0f, 0f, 0f) : (dx / d, dy / d, lean);
        StickVersion++;
    }

    void EndStick()
    {
        StickHeld = false;
        StickX = StickY = StickLean = 0f;
        StickVersion++;
    }

    /// <summary>The first two camera fingers, the pinch's; false with fewer.</summary>
    bool LookPair(out int a, out int b)
    {
        a = b = -1;
        for (int i = 0; i < MaxFingers; i++)
        {
            if (fingers[i].Role != Role.Look) continue;
            if (a >= 0) { b = i; return true; }
            a = i;
        }
        return false;
    }

    /// <summary>With two camera fingers down the pinch starts from where they are, and none of them is a tap any more.</summary>
    void StartPinch()
    {
        if (!LookPair(out int a, out int b)) return;
        for (int i = 0; i < MaxFingers; i++) if (fingers[i].Role == Role.Look) fingers[i].Moved = true;
        pinchLast = Distance(fingers[a], fingers[b]);
    }

    static float Travel(in Finger f) => MathF.Sqrt((f.X - f.X0) * (f.X - f.X0) + (f.Y - f.Y0) * (f.Y - f.Y0));
    static float Distance(in Finger a, in Finger b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ---- letting go ----

    /// <summary>Ends one finger without its use: a key it holds goes up, an aim is dropped.</summary>
    void Drop(int at)
    {
        ref var f = ref fingers[at];
        switch (f.Role)
        {
            case Role.Stick: EndStick(); break;
            case Role.Button: if (!ActsOnLift(f.Button)) Send(TouchAct.ButtonUp, f.Button); break;
            case Role.Slot:
                if (f.KeyDown) Send(TouchAct.SlotUp, f.Button, f.Slot);
                if (f.Phase == Phase.Take) EndCarry();
                EndAim(ref f);
                break;
        }
        bool look = f.Role == Role.Look;
        f = default;
        if (look) StartPinch();
        Version++;
    }

    /// <summary>Something else took over (a window, the chat, a map change, a lost focus): every held key goes up, nothing is cast,
    /// and a finger still down does nothing until it lifts and lands again.</summary>
    public void ReleaseAll()
    {
        for (int i = 0; i < MaxFingers; i++)
        {
            if (fingers[i].Role is Role.Free or Role.Dead) continue;
            int id = fingers[i].Id;
            Drop(i);
            fingers[i] = new Finger { Id = id, Role = Role.Dead, Slot = -1, Button = TouchButton.None };
        }
        lookX = lookY = pinch = 0f;
        if (!Layout.IsCompact) SetPage(0);
    }
}
