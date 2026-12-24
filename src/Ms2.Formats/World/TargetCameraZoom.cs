using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>The shown camera of <see cref="TargetCameraZoom"/>: it eases to the placed camera and tells whether its near plane is
/// blocked (CTargetCameraMode::vfunc_39 @0x14183da00 with vfunc_38 @0x14183cec0).</summary>
public interface ITargetCameraView
{
    /// <summary>One pass's shown camera: ease it toward the placed eye looking at <paramref name="look"/> by
    /// <paramref name="dt"/> seconds; <paramref name="offset"/> is the placed eye's offset from the look point. Returns whether
    /// its near plane is blocked.</summary>
    bool Show(Vector3 eye, Vector3 look, Vector3 offset, float dt);

    /// <summary>The camera mode's own turn of the yaw (radians) and of <see cref="TargetCameraZoom.Pitch"/>, once a pass, after the
    /// zoom's step and before the pass is shown. True when either changed and the eye has to be placed again. The follow and home
    /// cameras take their yaw for the whole frame and turn nothing here.</summary>
    bool Turn(ref float yaw, float dt) => false;
}

/// <summary>
/// The follow camera's distance (CTargetCameraMode, targetcameramode.cpp), in Godot axes (y up): the passes of vfunc_8
/// (@0x14183a560, :186-306), the zoom coast, the wheel impulse and FUN_14183bfd0 (@0x14183bfd0, :498-531). With
/// t = (distance - nearest) / (farthest - nearest), the angle from the up axis goes from 90 (level) at the nearest zoom to
/// vangle at the farthest, and the target height from zoomInHeightOffset to zoomOutHeightOffset. Eye = target +
/// (d sin yaw, d cos yaw, d cos pitch) in MS2 axes, yaw = hangle + 180.
/// </summary>
public sealed class TargetCameraZoom
{
    /// <summary>CCameraMode's default nearest zoom (m_58).</summary>
    public const float Nearest = 400f;
    /// <summary>Client::Constants CameraExtraDistance (+0x1b88): 200 in the KMS and GMS2 constants.</summary>
    public const float DefaultExtraDistance = 200f;
    /// <summary>m_b4 (targetcameramode.cpp:128, :373), added to the farthest zoom: WorldService::GetPlayerHeight
    /// (<see cref="ExtraDistanceOf"/>) as the mode is made or re-targeted, then what <see cref="SetExtra"/> gives each frame.</summary>
    public float ExtraDistance { get => pull.Extra; set => pull.Extra = value; }
    CameraPull pull = new(DefaultExtraDistance);
    /// <summary>The distance the camera glides to for a changed <see cref="ExtraDistance"/> (m_98), null for none.</summary>
    public float? GlideTo => pull.To;
    /// <summary>vfunc_8's pass cap (nMaxLoop).</summary>
    public const int MaxPasses = 100;
    /// <summary>The client's frame rate, on which the coast counts its frames.</summary>
    public const float FrameRate = 60f;

    /// <summary>The field's camera (its Distance is the farthest zoom the mode starts with).</summary>
    public FieldCamera Setting = new();
    /// <summary>m_54: the farthest zoom, the field camera's distance until <see cref="SetMaxZoom"/> moves it. The angle and the
    /// height run from the nearest zoom to it, a coast that crosses it stops on it, and the clamp allows it + ExtraDistance.</summary>
    public float MaxZoom;
    /// <summary>m_50: the eye's distance from the target in the ground plane, Nearest .. farthest + ExtraDistance.</summary>
    public float Distance;
    /// <summary>m_50 while it differs from the shown distance: a follow entry without the hand-over (<see cref="Enter"/>) sets
    /// it to the farthest but keeps the eye's offset (m_8c), so only the target height (vfunc_27) reads it. The next zoom
    /// coast, blocked push, rotation or angle change measures the distance from the eye again and drops it; null otherwise.
    /// The retail first coast step's angle glitch after an entry is not kept, see <see cref="Update"/>.</summary>
    public float? HeightDistance;
    /// <summary>m_84: the zoom velocity, + toward the target.</summary>
    public float Velocity;
    /// <summary>m_88: the eye moves by the velocity (and keeps its place between frames) instead of following the target.</summary>
    public bool VelocityActive;
    /// <summary>m_f4: the shown camera's near plane was blocked on the last pass.</summary>
    public bool Blocked;
    /// <summary>Ctrl + up/down set the angle from the up axis in radians (0.15..1.57); a distance change goes back to the distance's own.</summary>
    public float? Pitch;
    /// <summary>m_6c: the angle from the up axis in radians, as last placed.</summary>
    public float PlacedPitch = MathF.PI / 2;
    /// <summary>m_d8's position: the placed eye.</summary>
    public Vector3? PlacedEye;
    /// <summary>m_78: the look point of the last pass.</summary>
    public Vector3? Look;

    // 60 fps frames left in the zoom coast: the client moves while |m_84| >= 5 at the frame's start, so from v that is
    // floor(ln(5 / |v|) / ln 0.9) + 1 frames
    float coastLeft;
    float coastDist, coastPhase;   // the coast's distance at its last 1/60 s grid step, and the frames since it
    float? lastYaw, enterPitch;    // the last pass's yaw and the angle at the entry: a change measures m_50 again
    // the coast is the player's own zoom (wheel or zoom keys). With PassFarthest it glides through the farthest zoom
    // (m_54) to the farthest + ExtraDistance instead of stopping on it.
    bool playerCoast;

    /// <summary>Option, off by default (off = the client): the player's own zoom passes the farthest zoom (m_54) in one
    /// glide. The client stops every coast that crosses m_54 (FUN_14183bfd0), so a wheel-out halts there and only a
    /// second notch reaches the last 200 units. The reach is the same; a guide camera's Push and the blocked view's
    /// push still stop on m_54.</summary>
    public bool PassFarthest;

    /// <summary>Experimental wider zoom-out multiplier (1.0 = original default, up to 2.5).</summary>
    public float ZoomOutScale = 1f;

    float ScaledMaxZoom => ZoomOutScale > 1f ? MaxZoom * ZoomOutScale : MaxZoom;
    float Farthest => ScaledMaxZoom + ExtraDistance;
    /// <summary>The farthest distance the zoom reaches by hand now (the zoom-out option's and the extra distance included).</summary>
    public float FarthestZoom => Farthest;

    /// <summary>WorldService::GetPlayerHeight (@0x141bd4120, worldservice_1.cpp:7258-7267): the constants' CameraExtraDistance, plus
    /// the field's &lt;ui cameraExtraDistance&gt; only while the own pc is in cube mode (PC::IsInCubeMode, m_nCubeModeFFC != 0).
    /// The world update reads it every frame (:9690) as the least extra distance of the follow and look-center cameras
    /// (<see cref="SetExtra"/>); the home camera reads it only when made or re-targeted.</summary>
    public static float ExtraDistanceOf(float constant, FieldData field, bool inCubeMode) =>
        inCubeMode && field != null ? field.CameraExtraDistance + constant : constant;

    /// <summary>m_f8: the local camera mode handed the follow mode its cameras (<see cref="HandOver"/>), so the next
    /// <see cref="Enter"/> keeps the zoom.</summary>
    public bool HandedOver { get; private set; }

    /// <summary>Puts the zoom at the field's farthest distance with no motion (the field load). The map leave clears the
    /// hand-over (CameraMgr::FUN_140aeb600 into FUN_14183e040, camera.cpp:956-960, targetcameramode.cpp:887-891).</summary>
    public void Reset()
    {
        MaxZoom = Distance = coastDist = Setting.Distance;
        Velocity = 0;
        coastLeft = 0;
        coastPhase = 0;
        playerCoast = false;
        HandedOver = false;
        HeightDistance = null;
        pull.Stop();
    }

    /// <summary>
    /// The world update's last step for this mode (worldservice_1.cpp:9844-9870), each frame after <see cref="Update"/>:
    /// <paramref name="best"/> is the largest extra distance over the npcs and props in range
    /// (<see cref="CameraExtraSources"/>), <paramref name="playerHeight"/> without one, and <paramref name="scale"/> the
    /// glide's speed scale; see <see cref="CameraPull.Set"/>. Deviation: right after a cut the client's m_50 is the farthest
    /// zoom while the eye keeps its place (<see cref="HeightDistance"/>); ours asks the shown distance, so a player who had
    /// zoomed in is not pulled out. And a zoom by hand under way ends first: the client's glide takes it over, which pulls a
    /// player out who is just zooming in; a zoom-out held at the limit does not wait.
    /// </summary>
    public void SetExtra(float best, float playerHeight, float scale)
    {
        if (playerCoast && coastLeft > 0 && !(Velocity < 0 && Distance >= Farthest)) return;
        pull.Set(best, playerHeight, scale, Distance, MaxZoom, ScaledMaxZoom);
    }

    /// <summary>The farthest zoom with only the player height on it, for the mount and glide framing: it does not jump as a
    /// source comes in range, where <see cref="FarthestZoom"/> does.</summary>
    public float FramingFarthest(float playerHeight) => ScaledMaxZoom + MathF.Min(playerHeight, ExtraDistance);

    /// <summary>FUN_14183dfe0 (@0x14183dfe0, targetcameramode.cpp:878-884), from the local camera mode's vfunc_7 when it was
    /// entered from the follow mode (localtargetcameramode.cpp:147-155): m_f8 = 1, the next entry keeps the zoom.</summary>
    public void HandOver() => HandedOver = true;

    /// <summary>
    /// CTargetCameraMode::vfunc_6 (@0x14183a260, targetcameramode.cpp:136-171), which CameraMgr::SetMode runs on every entry
    /// into the follow mode (camera.cpp:2186). Without the local mode's hand-over (m_f8 == 0) m_50 becomes the farthest
    /// (FUN_140b67d10(), the running mode's m_54, here the follow mode's own), but vfunc_6 does not run vfunc_37, so the eye's
    /// offset from the look point (m_8c, FUN_14183c370) stays: the shown distance and angle are kept and only the target
    /// height (vfunc_27, read by vfunc_8 each pass) moves to the farthest's, see <see cref="HeightDistance"/>. With the
    /// hand-over nothing changes. m_f8 is cleared either way; m_84 (the zoom velocity) is left as it was. True when m_f8
    /// was 0: the caller then drops the near-settle blend (m_fc = 0, m_100 = 0), places the shown camera at once (m_f0 = 0)
    /// and restarts the loose.
    /// Checked on the running retail client (vfunc_6 @0x141120040 in its exe) at a trigger camera's CameraReset: m_f8 0,
    /// m_50 400 -> 1300 (m_54), and no later write of m_50 while the view stayed zoomed in.
    /// </summary>
    public bool Enter()
    {
        bool snap = !HandedOver;
        HandedOver = false;
        if (snap)
        {
            HeightDistance = MaxZoom;
            enterPitch = Pitch;
            lastYaw = null;   // m_68 is not touched by a mode switch: the first pass takes its yaw as the baseline
        }
        return snap;
    }

    /// <summary>Scripted runs: the zoom distance (clamped to Nearest .. farthest + ExtraDistance) and the angle in radians
    /// (null: the distance's own). Any zoom coast stops.</summary>
    public void SetView(float dist, float? pitch)
    {
        Velocity = 0;
        coastLeft = 0;
        coastPhase = 0;
        playerCoast = false;
        Distance = coastDist = Math.Clamp(dist, Nearest, Farthest);
        Pitch = pitch is float p ? Math.Clamp(p, 0.15f, 1.57f) : null;
        HeightDistance = null;
        pull.Stop();
    }

    /// <summary>
    /// CTargetCameraMode::vfunc_16 (@0x14183bb70, targetcameramode.cpp:420-424), as CameraMgr::FUN_140af9b40 runs it: the farthest
    /// zoom (m_54) becomes <paramref name="farthest"/> (m_b0 instead only in the scene FUN_140af01d0 names, which ours does not
    /// enter). The distance stays; a zoom velocity set with it (<see cref="Push"/>) coasts the camera there.
    /// A glide under way (m_98) runs to the new limit.
    /// </summary>
    public void SetMaxZoom(float farthest)
    {
        float before = Farthest;
        MaxZoom = farthest;
        pull.LimitMoved(before, Farthest);
    }

    /// <summary>CTargetCameraMode::SetZoomVelocity (@0x14183c3b0, :549-552): m_84 = <paramref name="velocity"/> (+ toward the
    /// target); the coast runs from the current distance. A glide sets the velocity itself on every pass (:206-217).</summary>
    public void Push(float velocity)
    {
        if (pull.To != null) return;
        pull.Stop();   // the guide moves the distance: the one from before a source is no longer the player's
        Velocity = velocity;
        coastLeft = CoastFrames(Velocity);
        coastDist = Distance;
        coastPhase = 0;
        playerCoast = false;
    }

    /// <summary>The angle from the up axis in radians the distance gives (FUN_14183ce10 @0x14183ce10, with 90 at the nearest).</summary>
    public float PitchOf(float dist)
    {
        float range = MaxZoom - Nearest;
        float t = range > 0 ? MathF.Min((dist - Nearest) / range, 1f) : 1f;
        return (90f + (Setting.VAngleDeg - 90f) * t) * (MathF.PI / 180f);
    }

    /// <summary>The eye and look point for distance <paramref name="dist"/> about <paramref name="target"/> (the player's position).</summary>
    public void Place(Vector3 target, float dist, float yaw, out Vector3 eye, out Vector3 look, out Vector3 offset)
    {
        float range = MaxZoom - Nearest;
        float pitch = Pitch ?? PitchOf(dist);
        PlacedPitch = pitch;
        // vfunc_27: the height follows m_50 past the farthest zoom too (only the angle is capped);
        // when experimental wider zoom-out is active (> 1x), clamp th at 1 so the look height stays on the character.
        float th = range > 0 ? ((HeightDistance ?? dist) - Nearest) / range : 1f;
        if (ZoomOutScale > 1f && th > 1f) th = 1f;
        float height = Setting.ZoomInHeightOffset + (Setting.ZoomOutHeightOffset - Setting.ZoomInHeightOffset) * th;
        // MS2 (d sin yaw, d cos yaw, d cos pitch) in Godot axes (x, z, -y)
        offset = new Vector3((float)(dist * Math.Sin(yaw)), (float)(dist * Math.Cos(pitch)), (float)-(dist * Math.Cos(yaw)));
        look = target + new Vector3(0, height, 0);
        eye = look + offset;
    }

    /// <summary>
    /// One frame of vfunc_8: one pass, plus another while the target outruns the eye's step or while the shown view is
    /// blocked, at most <see cref="MaxPasses"/>; every pass shows the camera again with the frame's time. <paramref name="zoom"/>
    /// is the frame's zoom axis (+1 in, -1 out, 0 none) as a held zoom key gives it; <paramref name="wheel"/> the frame's wheel
    /// notches (+ in, - out), which take the place of the axis when not 0 (<see cref="HomeCameraMode.WheelImpulse"/>).
    /// Returns the number of passes.
    /// </summary>
    /// <summary>The camera sensitivity options' zoom push scales (<see cref="CameraZoomInput.Push"/>): the wheel's, and the
    /// held zoom keys'. 1 is the plain push.</summary>
    public float WheelScale = 1f, HeldScale = 1f;

    public int Update(Vector3 target, float yaw, float dt, int zoom, ITargetCameraView view, int wheel = 0)
    {
        Vector3? prevLook = Look, prevEye = PlacedEye;
        // rotating (targetcameramode.cpp:262-292) puts m_50 at the eye's distance again
        if (HeightDistance != null && ((lastYaw is float ly && ly != yaw) || Pitch != enterPitch)) HeightDistance = null;
        lastYaw = yaw;
        // a zoom-in by hand that left a glide back and ended beyond the limit: the glide goes on
        if (pull.To == null && coastLeft <= 0 && Distance > Farthest) pull.To = Farthest;
        int passes = 1;
        for (int i = 0; i < passes && i < MaxPasses; i++)
        {
            Place(target, Distance, yaw, out var eye, out var look, out var offset);
            if (!VelocityActive || PlacedEye == null) PlacedEye = eye;
            if (pull.To != null)
            {
                // the glide to a changed extra distance; the angle the player set by hand stays (deviation: the client goes
                // back to the distance's own at once, targetcameramode.cpp:499)
                HeightDistance = null;
                Velocity = coastLeft = coastPhase = 0;
                playerCoast = VelocityActive = false;
                Distance = coastDist = pull.Step(Distance, MaxZoom, PlacedPitch, dt, Blocked);
                Place(target, Distance, yaw, out eye, out look, out offset);
                PlacedEye = eye;
            }
            else if (MathF.Abs(Velocity) >= 5f)
            {
                VelocityActive = true;
                // FUN_14183bfd0 measures m_50 from the moved eye: the height follows the shown distance again.
                // Deviation (retail glitch): the client's first pass after a follow entry still takes the entry's m_50
                // (= m_54) for the angle (targetcameramode.cpp:499) and as the previous distance of the farthest stop
                // (:502-517), so the eye jumps to the far angle for one step (about 20 deg shown through the loose) and
                // that step cannot stop at the farthest; ours takes the shown distance for both.
                HeightDistance = null;
                // the client's pass (targetcameramode.cpp:219-228) decays m_84 by 0.9 and then moves the eye by m_84 along
                // the eye-to-target line, once a frame at its 60 fps, until |m_84| < 5. The pitch follows the distance, so
                // the path depends on the step size: the coast runs on its own 1/60 s grid with the client's step
                // (CoastStep), and a drawn frame shows the distance between two grid steps at its phase. The path at the
                // grid times and the settled distance are the 60 fps ones at any frame rate.
                float frames = dt > 0 ? dt * FrameRate : 1f;
                var start = PlacedEye.Value;
                // ptPos (:224-228): the pass's eye moved along the line to the target before FUN_14183bfd0 clamps and
                // places it; the target outruns the eye when it moved farther than that ptPos since the frame began (:229-233)
                float moved;
                if (Blocked)
                {
                    // the blocked view's -10 (no decay) moves by m_84 each 60 fps frame
                    moved = Velocity * frames;
                    var pos = start + Unit(look - start) * moved;
                    float maxDist = Farthest;
                    bool outside = Distance < Nearest || Distance > maxDist;
                    SetDistance(pos, look, !(outside && ((Velocity > 0 && Distance > maxDist) || (Velocity < 0 && Distance < Nearest))));
                    coastDist = Distance;
                    coastPhase = 0;
                }
                else
                {
                    moved = 0;
                    coastPhase += frames;
                    while (coastPhase >= 1f - 1e-4f && coastLeft > 0)
                    {
                        moved += Velocity * 0.9f;
                        coastDist = CoastStep(target, coastDist, yaw, ref Velocity);
                        Pitch = null;
                        coastPhase -= 1f;
                        if (--coastLeft <= 0 || Velocity == 0) { coastLeft = 0; break; }
                    }
                    if (coastLeft <= 0) { Distance = coastDist; Velocity = 0; coastPhase = 0; }   // |m_84| is under 5 now
                    else
                    {
                        float v = Velocity, ph = Math.Clamp(coastPhase, 0f, 1f);
                        float next = CoastStep(target, coastDist, yaw, ref v);
                        Distance = coastDist + (next - coastDist) * ph;
                        moved += Velocity * 0.9f * ph;
                    }
                }
                var stepped = start + Unit(look - start) * moved;
                if (Planar(prevLook ?? look, look) > Planar(prevEye ?? stepped, stepped)) passes++;
                Place(target, Distance, yaw, out eye, out look, out offset);
                PlacedEye = eye;
            }
            else if (VelocityActive)
            {
                Velocity = 0;
                VelocityActive = false;
                PlacedEye = eye;                               // vfunc_37
            }
            if (view.Turn(ref yaw, dt))
            {
                Place(target, Distance, yaw, out eye, out look, out offset);
                PlacedEye = eye;
            }
            // the zoom action (targetcameramode.cpp:257-271): m_84 += x * |x| * clamp(fTime, 0, 1/15) * 2000, within +-150, the
            // same push as the home camera's (HomeCameraMode.ZoomImpulse): the frame's own time, so a held key zooms as far
            // a second at any frame rate (the coast above counts 60 fps frames). A wheel notch pushes as a 60 fps frame
            // does (HomeCameraMode.WheelImpulse), so one notch zooms as far at any frame rate.
            if (i == 0 && (wheel != 0 || zoom != 0))
            {
                float push = CameraZoomInput.Push(zoom, wheel, dt, WheelScale, HeldScale);
                // the client's glide takes no zoom input (it sets m_84 again on every pass). Deviation: the player's zoom-in ends
                // it; a zoom-out runs into the limit the glide goes to, so it changes nothing
                if (push > 0 || (pull.To == null && Distance <= Farthest))
                {
                    pull.Stop();
                    Velocity = Math.Clamp(Velocity + push, -150f, 150f);
                    coastLeft = CoastFrames(Velocity);
                    coastDist = Distance;
                    coastPhase = 0;
                    playerCoast = true;
                }
            }
            // vfunc_39: the near plane of the SHOWN camera; while blocked the next pass pushes the eye out by 10
            Blocked = view.Show(PlacedEye.Value, look, offset, dt);
            if (Blocked)
            {
                passes++;
                if (pull.To == null)   // a glide moves the eye itself, by the blocked view's full step
                {
                    if (Distance > Farthest) pull.To = Farthest;   // never clamped in from beyond the limit at once
                    else { Velocity = -10f; coastLeft = CoastFrames(Velocity); coastDist = Distance; coastPhase = 0; playerCoast = false; }
                }
            }
            Look = look;
        }
        return passes;
    }

    /// <summary>
    /// One client coast frame from distance d (targetcameramode.cpp:219-247): m_84 *= 0.9, the eye moves by m_84 toward
    /// the target, and the distance is clamped and snapped as <see cref="SetDistance"/> does (the player's own zoom passes
    /// the farthest zoom with <see cref="PassFarthest"/> on).
    /// </summary>
    float CoastStep(Vector3 target, float d, float yaw, ref float v)
    {
        v *= 0.9f;
        Place(target, d, yaw, out var eye, out var look, out _);
        var pos = eye + Unit(look - eye) * v;
        float maxDist = Farthest, stop = ScaledMaxZoom, nd = Planar(look, pos);
        bool outside = d < Nearest || d > maxDist;
        if (!(outside && ((v > 0 && d > maxDist) || (v < 0 && d < Nearest)))) nd = Math.Clamp(nd, Nearest, maxDist);
        if (!(playerCoast && PassFarthest) && ((v < 0 && nd > stop && d < stop) || (v > 0 && d > stop && nd < stop))) { nd = stop; v = 0; }
        return nd;
    }

    static float CoastFrames(float v) => MathF.Abs(v) < 5f ? 0f : MathF.Floor(MathF.Log(5f / MathF.Abs(v)) / MathF.Log(0.9f) + 1e-4f) + 1f;

    /// <summary>FUN_14183bfd0: the distance becomes the eye's ground-plane distance from the target, within nearest ..
    /// farthest + player height when clamped. A step that crosses the farthest zoom (m_54) stops on it and ends the motion;
    /// the angle and height then follow the distance.</summary>
    void SetDistance(Vector3 pos, Vector3 look, bool clamp)
    {
        float prev = Distance;
        Distance = Planar(look, pos);
        if (clamp) Distance = Math.Clamp(Distance, Nearest, Farthest);
        float stop = ScaledMaxZoom;
        if ((Velocity < 0 && Distance > stop && prev < stop) || (Velocity > 0 && prev > stop && Distance < stop))
        {
            Distance = stop;
            Velocity = 0;
        }
        Pitch = null;
    }

    /// <summary>GetPlanarDistance: the distance in the ground plane (Godot x and z).</summary>
    public static float Planar(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    static Vector3 Unit(Vector3 v)
    {
        float l = v.Length();
        return l == 0 ? Vector3.Zero : v / l;
    }
}
