using Godot;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

// Two fingers on the phone world map: they move and scale it together (PhoneMapWindow.Pinch). The first finger is the mouse for every
// window; while the second one lies on the map the window hears of both here, and the mouse says nothing it acts on.
public partial class HudScene
{
    readonly Vector2[] fingersAt = new Vector2[TouchMouse + 1];
    int pinchFirst = -1, pinchSecond = -1;
    Native.PhoneMapCanvas pinched;

    uint pinchDown;             // the fingers on the screen while there are no touch controls that count them

    bool PinchIs(int f) => pinched != null && (f == pinchFirst || f == pinchSecond);

    /// <summary>A finger's place in the window's own pixels.</summary>
    static (double X, double Y) PinchPoint(Native.PhoneMapCanvas map, Vector2 at)
    {
        var p = map.GetGlobalTransformWithCanvas().AffineInverse() * at;
        return (p.X, p.Y);
    }

    /// <summary>Without touch controls (switched off, or a pad plays) two fingers work on the map all the same; one is the mouse.</summary>
    bool PinchAlone(InputEvent e, Viewport vp)
    {
        if (pinchDown == 0 && PhoneMapPage == null) return false;
        bool taken = false;
        switch (e)
        {
            case InputEventScreenTouch { Pressed: true } t when (uint)t.Index < TouchMouse:
                taken = BeginPinch(t.Index, t.Position);
                pinchDown |= 1u << t.Index;
                break;
            case InputEventScreenTouch t when (uint)t.Index < TouchMouse:
                pinchDown &= ~(1u << t.Index);
                taken = PinchIs(t.Index);
                EndPinch(t.Index);
                break;
            case InputEventScreenDrag d when (uint)d.Index < TouchMouse:
                taken = MovePinch(d.Index, d.Position);
                break;
        }
        if (taken) vp.SetInputAsHandled();
        return taken;
    }

    /// <summary>A finger came down: true when it is the second one on the map, or one more beside the two.</summary>
    bool BeginPinch(int f, Vector2 at)
    {
        fingersAt[f] = at;
        if (f == TouchMouse) return false;
        if (pinched != null && !IsInstanceValid(pinched)) DropPinch();
        if (pinched != null) return true;
        if (PhoneMapPage is not { } map) return false;
        int first = -1;
        for (int i = 0; i < TouchMouse; i++)
            if (i != f && ((pinchDown & 1u << i) != 0 || (touchDown & 1u << i) != 0 && (i == touchUiFinger && !touchListTap || touchOwner[i] == TouchOwner.None))) first = i;
        if (first < 0) return false;
        var (a, b) = (PinchPoint(map, fingersAt[first]), PinchPoint(map, at));
        if (!map.Window.PinchBegin(a.X, a.Y, b.X, b.Y)) return false;
        (pinched, pinchFirst, pinchSecond) = (map, first, f);
        return true;
    }

    /// <summary>True when the finger is one of the two.</summary>
    bool MovePinch(int f, Vector2 at)
    {
        fingersAt[f] = at;
        if (!PinchIs(f) || !IsInstanceValid(pinched)) return false;
        var (a, b) = (PinchPoint(pinched, fingersAt[pinchFirst]), PinchPoint(pinched, fingersAt[pinchSecond]));
        pinched.Window.Pinch(a.X, a.Y, b.X, b.Y);
        return true;
    }

    /// <summary>One of the two is lifted; the other goes on as the finger that drags. True when the mouse stays down, for that one.</summary>
    bool EndPinch(int f)
    {
        if (!PinchIs(f)) return false;
        var (map, stays) = (pinched, f == pinchFirst ? pinchSecond : pinchFirst);
        // the engine's own mouse follows only the first finger, so the second one ends with it; the controls' mouse goes on with the other
        bool carries = f == pinchSecond || f == touchUiFinger;
        DropPinch();
        if (!IsInstanceValid(map)) return false;
        map.Window.PinchEnd(carries ? PinchPoint(map, fingersAt[stays]) : null);
        if (f != touchUiFinger) return false;
        touchUiFinger = stays;
        touchFrom[stays] = fingersAt[stays];
        return true;
    }

    void DropPinch() => (pinched, pinchFirst, pinchSecond) = (null, -1, -1);

    void ForgetPinch()
    {
        pinchDown = 0;
        if (pinched != null && IsInstanceValid(pinched)) pinched.Window.PinchEnd();
        DropPinch();
    }
}
