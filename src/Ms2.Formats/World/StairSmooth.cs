using System;

namespace Ms2.Formats.World;

/// <summary>
/// Ours, not the client's (the "smooth stair steps" option): a visual-only height offset for the own pc's model and the
/// follow camera's target, so a walk over stairs moves the model along the stairs' slope instead of jumping a step's height
/// in one frame. The body, its collision and the position sent to the server never move by it.
///
/// The shown height v follows the body's height y through a critically damped filter that tracks a constant slope with no
/// lag: v'' = w^2 (y - v) + 2w (y' - v'), w = 1 / <see cref="Tau"/>. With e = v - y (the offset) and the body's height taken
/// as straight within each frame, e moves freely inside a frame (e'' = -w^2 e - 2w e') and e' takes the change of the body's
/// slope at each frame boundary; both are stepped exactly, so the curve does not depend on the frame rate beyond where the
/// frames sample the body. A ramp's steady slope leaves no offset; a step's height is spread over about 4 <see cref="Tau"/>
/// and, as with any filter that follows a slope with no lag, passed by about an eighth for a moment.
/// Only frames on the ground at both ends feed it (<c>follow</c>); in the air the offset left only decays toward 0, so a jump or a
/// fall shows the body's own curve. A change larger than <see cref="MaxStep"/> (a teleport, a respawn) clears it.
/// </summary>
public struct StairSmooth
{
    /// <summary>The time constant, seconds.</summary>
    public const float Tau = 0.05f;

    /// <summary>The largest per-frame height change smoothed: the controller's step offset (30) and a skin.</summary>
    public const float MaxStep = 31f;

    float e, de, slope;

    /// <summary>The shown height minus the body's height.</summary>
    public readonly float Offset => e;

    public void Reset() => this = default;

    /// <summary>One frame: the body rose by <paramref name="dy"/> over <paramref name="dt"/> seconds; <paramref name="follow"/>
    /// when it stood on the ground before and after the frame (walking or idle, its own move).</summary>
    public void Step(float dy, float dt, bool follow)
    {
        if (!(dt > 0) || float.IsNaN(dy)) return;
        if (MathF.Abs(dy) > MaxStep) { Reset(); return; }
        float w = 1f / Tau, x = MathF.Exp(-w * dt);
        if (!follow)
        {
            // off the ground the offset left only dies away (never through 0 to the other side) and the slope counts as 0,
            // so a step on the first frame back is smoothed like any other and a fall's speed never carries into it
            e *= x;
            de = -w * e;
            slope = 0;
            return;
        }
        // v' runs on and the body's slope changes at the frame boundary
        float s = dy / dt;
        de -= s - slope;
        slope = s;
        // the free critically damped motion over dt: e = (A + B t) exp(-w t), A = e0, B = e0' + w e0
        float b = de + w * e, a = e + b * dt;
        e = a * x;
        de = (b - w * a) * x;
        if (MathF.Abs(e) > MaxStep) { e = MathF.CopySign(MaxStep, e); de = 0; }
    }
}
