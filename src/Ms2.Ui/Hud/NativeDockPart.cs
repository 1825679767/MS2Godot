using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// A part of the main display that stands at a side of the screen and is moved up and down along it (ours): the party's frames and
/// the quest tracker. It knows what the mouse is over and what it holds down, tells a click from a drag, and moves the movie's clip
/// as the movies do: with the mouse vertically, at its own side from the first move on, and never past the lower edge.
/// </summary>
public abstract class NativeDockPart : NativeHudPart
{
    readonly AsObject clip;
    AsPlainFunction move, up;
    double grabbedX, grabbedY, clipY;
    /// <summary>A finger that rests this long on something means more than a tap.</summary>
    const double LongMs = 500;
    /// <summary>One slow frame counts for no more than this: its length says nothing about the finger, whose lift waits behind it.</summary>
    protected const double LongStepMs = 100;
    bool pressed, moved, wasMoved, rested, swiped;
    double heldMs;
    object let;

    /// <summary>What the mouse is over, and what the left button went down on; null for nothing.</summary>
    public object Hover { get; private set; }
    public object Held { get; private set; }
    public bool Dragging => pressed && moved;

    protected NativeDockPart(UiHost host) : base(host, host.Entity)
    {
        clip = host.Entity;
        Listen("mouseDown", Down);
        Listen("rightClick", () => { if (UnderMouse() is { } hit) RightClick(hit); });
    }

    /// <summary>The room that stays on the screen while the part is moved, and the clip's x at the part's side.</summary>
    protected abstract double KeptHeight { get; }
    protected abstract double SideX { get; }

    /// <summary>A press on <paramref name="hit"/> may move the part; a button's does not.</summary>
    protected abstract bool Drags(object hit);

    /// <summary>For this hit the movie tells of the drag before it tells of the press.</summary>
    protected virtual bool DragFirst(object hit) => false;

    protected virtual void RightClick(object hit) { }

    /// <summary>The finger rests on <paramref name="hit"/>; true when that means something: letting go is no tap then.</summary>
    protected virtual bool LongPress(object hit) => false;

    /// <summary>The finger was let go this far from where it went down, in the part's own scale; true when that means something:
    /// it is no tap then.</summary>
    protected virtual bool Swiped(double dx, double dy) => false;

    /// <summary>What was held is let go.</summary>
    protected virtual void LetGo() { }

    /// <summary>Time passes while something is held.</summary>
    protected void Hold(double ms)
    {
        if (Held == null || heldMs >= LongMs || (heldMs += Math.Min(ms, LongStepMs)) < LongMs || !LongPress(Held)) return;
        rested = true;
        TipAgain();
    }

    /// <summary><see cref="Hover"/> or <see cref="Held"/> was <paramref name="hit"/> or is it now.</summary>
    protected abstract void LooksChanged(object hit);

    protected sealed override void HoverChanged(object hit)
    {
        var old = Hover;
        if (ReferenceEquals(old, hit)) return;
        Hover = hit;
        if (old != null) LooksChanged(old);
        if (hit != null) LooksChanged(hit);
    }

    /// <summary>How a button looks: 0 up, 1 under the mouse, 2 held down.</summary>
    public int LookOf(object hit) => !ReferenceEquals(Hover, hit) ? 0 : ReferenceEquals(Held, hit) ? 2 : 1;

    /// <summary>Tells the client, as the movie does.</summary>
    protected void Tell(string call, params object[] args) => Host.Player.External?.Invoke(Host.Id, args.Prepend(call).ToArray());

    void Down()
    {
        Release(false);
        let = null;
        if (UnderMouse() is not { } hit) return;
        (Held, wasMoved, rested, swiped, heldMs) = (hit, false, false, false, 0);
        (grabbedX, grabbedY) = (Host.Player.MouseX, Host.Player.MouseY);
        LooksChanged(hit);
        bool drags = Drags(hit), first = drags && DragFirst(hit);
        if (!first) Tell("OnTopMostLayer");
        var stage = Host.Player.Stage;
        move ??= Function("part drag", Move);
        up ??= Function("part release", LetUp);
        stage.addEventListener("mouseUp", up);
        if (!drags) return;
        pressed = true;
        clipY = Rt.ToNumber(Host.Get(clip, "y"));
        stage.addEventListener("mouseMove", move);
        Tell("OnStartDrag");
        if (first) Tell("OnTopMostLayer");
    }

    AsPlainFunction Function(string name, Action then) => new(Host.RT, new NativeMethod(name, (_, _) => { then(); return Rt.Undef; }));

    void Move()
    {
        // places given by the touch layout are not the player's to move
        if (!pressed || Host.Player.HostLoader is { } shift && (shift.Matrix.Tx != 0.0 || shift.Matrix.Ty != 0.0)) return;
        if (!moved && Host.Player.MouseY == grabbedY && Host.Player.MouseX == grabbedX) return;
        moved = true;
        double last = Math.Max(0, Host.Player.Stage.stageHeight - KeptHeight);
        Host.Set(clip, "x", SideX);
        Host.Set(clip, "y", Math.Clamp(clipY + Host.Player.MouseY - grabbedY, 0, last));
    }

    void LetUp()
    {
        bool held = Held != null;
        Release(true);
        if (!held || rested || wasMoved) return;
        double scale = Host.Player.HostLoader is { } at && at.Matrix.A > 0 ? at.Matrix.A : 1;
        swiped = Swiped((Host.Player.MouseX - grabbedX) / scale, (Host.Player.MouseY - grabbedY) / scale);
    }

    void Release(bool tell)
    {
        if (Held == null) return;
        var stage = Host.Player.Stage;
        stage.removeEventListener("mouseUp", up);
        stage.removeEventListener("mouseMove", move);
        var held = Held;
        bool drag = pressed;
        (Held, let, wasMoved, pressed, moved) = (null, held, moved, false, false);
        LooksChanged(held);
        LetGo();
        if (tell && drag) Tell("OnStopDrag");
    }

    /// <summary>The end of a drag is no click, nor is a button let go over something else than it went down on.</summary>
    protected sealed override void Click()
    {
        if (let == null || wasMoved || rested || swiped) return;
        if (ReferenceEquals(let, UnderMouse())) base.Click();
    }

    /// <summary><paramref name="hit"/> leaves the part: nothing is over it or holds it any more.</summary>
    protected void Forget(object hit)
    {
        HideTip(hit);
        if (ReferenceEquals(Hover, hit)) Hover = null;
        if (ReferenceEquals(Held, hit)) Release(true);
    }

    public override void Remove()
    {
        Release(true);
        base.Remove();
    }
}
