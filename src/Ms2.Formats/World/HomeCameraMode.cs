using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>
/// The home camera (CHomeCameraMode, camera mode 0x11, homecameramode.cpp), in Godot axes (y up; MS2 (x, y, z) is (x, z, -y)). It
/// follows the player like the follow camera does, but its eye sits on a fixed side of the target: the home option's camera row gives
/// the offset (<c>m_100</c>, @0x140b64ea0 reads CameraMgr +0xc8) and the up axis (<c>m_10c</c>, +0xd4). Only the zoom moves it.
/// <para>With t = (distance - nearest) / (farthest - nearest) (FUN_140b66b10 @0x140b66b10, :472-482) the angle from the up axis goes
/// from 90 (level) at the nearest zoom to acos(offset.z) at the farthest, and the offset's up component is its cosine
/// (FUN_140b66730 @0x140b66730, :431-470). The look point is the player's position plus the height <see cref="HeightAt"/>
/// (vfunc_27 @0x140b66690, :420-428). The eye is the look point plus distance * offset (FUN_140b66570 @0x140b66570, :403-410).</para>
/// <para>The zoom coast is the follow camera's: a velocity (+ toward the target) decays by 0.9 each client frame (:238-239) and moves
/// the eye along the line to the look point (:240-244) until it is under 5 (:261-265); a step is clamped to the nearest ..
/// farthest + player height (:245-259) and a step that crosses the farthest zoom stops on it. The zoom action adds
/// x * min(dt, 1/15) * 2000 within +-150 (:270-283). While the shown camera's near plane is blocked the velocity is -10 (:547-549) and the body
/// repeats (:207, :310-311).</para>
/// <para>STILL-OPEN: the turn and pitch of the camera action (:284-306) are fed by no input the home camera has (vfunc_9 @0x140b65e70
/// only sets the zoom axis), so they are not ported; the scripted zoom target (m_5c / m_98) is never set (CCameraMode keeps -1,
/// cameramode.cpp:298), so the :224-234 branch never runs; the saved distance (m_ac / g_143abb090) is never set (m_ac stays 0).</para>
/// </summary>
public sealed class HomeCameraMode
{
    /// <summary>The camera mode id: CameraMgr::SetMode(0x11, 1) (ugchomebgdata.cpp:171).</summary>
    public const int ModeId = 0x11;
    /// <summary>CCameraMode's default nearest zoom (m_58, cameramode.cpp:299).</summary>
    public const float Nearest = TargetCameraZoom.Nearest;
    /// <summary>m_9c (:128, :383): WorldService::GetPlayerHeight as the mode is made or re-targeted, added to the farthest zoom
    /// (<see cref="TargetCameraZoom.ExtraDistanceOf"/>).</summary>
    public float ExtraDistance = TargetCameraZoom.DefaultExtraDistance;
    /// <summary>vfunc_8's pass cap (nLoop = 100, :207).</summary>
    public const int MaxPasses = 100;
    /// <summary>The client's frame rate, on which the coast counts its frames.</summary>
    public const float FrameRate = 60f;

    /// <summary>The field's camera: Distance is the farthest zoom the mode starts with, the height offsets are m_60 (zoomed out) and
    /// m_64 (zoomed in); the mode takes them from the previous mode (cameramode.cpp:285-291).</summary>
    public FieldCamera Setting = new();
    /// <summary>m_54: the farthest zoom, the field camera's distance until <see cref="SetMaxZoom"/> moves it. The angle and the
    /// height run from the nearest zoom to it, a coast that crosses it stops on it, and the clamp allows it + ExtraDistance.</summary>
    public float MaxZoom;
    /// <summary>m_50: the eye's distance from the look point (in the ground plane for a Z up axis), Nearest .. farthest + ExtraDistance.</summary>
    public float Distance;
    /// <summary>m_94: the zoom velocity, + toward the look point.</summary>
    public float Velocity;
    /// <summary>m_bc: the shown camera's near plane was blocked on the last pass.</summary>
    public bool Blocked;
    /// <summary>m_78: the eye is moved by the velocity (and keeps its place) instead of following the player.</summary>
    public bool Coasting;
    /// <summary>m_c4's position: the placed eye.</summary>
    public Vector3 PlacedEye { get; private set; }
    /// <summary>m_88: the look point of the last pass.</summary>
    public Vector3 Look { get; private set; }
    /// <summary>m_10c in Godot axes: the up vector of the shown camera's rotation (FUN_140afdd40, :300, :392, :466), so a Y up
    /// axis (the top view, straight above the look point) shows the MS2 y axis as the screen's up.</summary>
    public Vector3 Up { get; private set; } = Vector3.UnitY;

    Vector3 dir;           // m_100 in Godot axes: (x, up component, z); x and z are the option's, the up component follows the distance
    Vector3 eyeOffset;     // m_7c: the eye's offset from the look point while it follows the player
    float farAngle;        // m_4c: acos(offset.z), the angle from the up axis at the farthest zoom, radians
    bool upIsMs2Y, upIsMs2Z;   // m_10c against efd::Point3::UNIT_Y / UNIT_Z
    float frameAcc;        // 60 fps client frames not yet run
    bool playerCoast;      // the coast is the player's own zoom: with PassFarthest it passes the farthest zoom

    /// <summary>Option, off by default (off = the client): the player's own zoom passes the farthest zoom (m_54) in one
    /// glide (see <see cref="TargetCameraZoom.PassFarthest"/>).</summary>
    public bool PassFarthest;

    /// <summary>Experimental wider zoom-out multiplier (1.0 = original default, up to 2.5).</summary>
    public float ZoomOutScale = 1f;

    float ScaledMaxZoom => ZoomOutScale > 1f ? MaxZoom * ZoomOutScale : MaxZoom;
    float Farthest => ScaledMaxZoom + ExtraDistance;

    /// <summary>
    /// CHomeCameraMode::vfunc_6 (@0x140b64ea0, :138-177) and vfunc_24 (@0x140b661e0, :374-400) as ApplyCamera's SetMode(0x11, 1) and
    /// vfunc_10 (@0x140b652c0, re-target) run them: the offset and the up axis are the option row's (MS2 axes), the zoom is at the farthest
    /// distance, and the eye is placed at once. The caller's shown camera takes the placed one (m_c0 is 0, :166, :379; :551-555).
    /// The mode is made from the current one (camera.cpp:2157), so <paramref name="farthest"/> is that mode's farthest zoom
    /// (the guide distance while the camera is on the own construction guide); null = the field camera's.
    /// </summary>
    public void Enter(Vector3 ms2Offset, Vector3 ms2Up, Vector3 target, float? farthest = null)
    {
        dir = new Vector3(ms2Offset.X, 0, -ms2Offset.Y);
        farAngle = MathF.Acos(Math.Clamp(ms2Offset.Z, -1f, 1f));          // CCapRotationController::SafeAcos
        upIsMs2Y = ms2Up == new Vector3(0, 1, 0);
        upIsMs2Z = ms2Up == new Vector3(0, 0, 1);
        Up = ms2Up.LengthSquared() > 0 ? Vector3.Normalize(new Vector3(ms2Up.X, ms2Up.Z, -ms2Up.Y)) : Vector3.UnitY;
        Velocity = 0;
        Coasting = false;
        Blocked = false;
        frameAcc = 0;
        playerCoast = false;
        MaxZoom = farthest ?? Setting.Distance;                          // the ctor copies m_54 from the mode left (cameramode.cpp:84-88, :285)
        Retarget(target);
    }

    /// <summary>
    /// CHomeCameraMode::vfunc_24 (@0x140b661e0, :374-400) with a target and snap, as CameraMgr::SetTarget(target, 1) runs it on a
    /// new camera target: the zoom at the farthest distance (m_50 = m_54, m_ac is 0), the angle for it, the look point on the
    /// target and the eye placed at once (FUN_140b66570). The option's offset, the up axis, the zoom velocity (m_94) and the
    /// coast (m_78) are kept; the caller's shown camera takes the placed one (m_c0, m_b0 and m_b8 back to 0).
    /// </summary>
    public void Retarget(Vector3 target)
    {
        Distance = MaxZoom;                                                // :380-382 m_50 = m_54 (m_ac is 0)
        dir.Y = MathF.Cos(AngleAt(Distance));                              // :386-387
        Look = target + new Vector3(0, HeightAt(Distance), 0);
        eyeOffset = dir * Distance;
        PlacedEye = Look + eyeOffset;
    }

    /// <summary>CHomeCameraMode::vfunc_16 (@0x140b66120, homecameramode.cpp:365-370), as CameraMgr::FUN_140af9b40 runs it: the
    /// farthest zoom (m_54) becomes <paramref name="farthest"/> (m_a8 instead only in the scene FUN_140af01d0 names). The distance
    /// stays until a re-target (<see cref="Retarget"/>) puts it there. STILL-OPEN: m_98, clamped here while m_5c is set, is not
    /// read by ours.</summary>
    public void SetMaxZoom(float farthest) => MaxZoom = farthest;

    /// <summary>Clamps <see cref="Distance"/> into <see cref="Nearest"/>..<see cref="Farthest"/> after <see cref="ZoomOutScale"/> decreases.</summary>
    public void ClampDistance()
    {
        if (Distance <= Farthest) return;
        Distance = Farthest;
        dir.Y = MathF.Cos(AngleAt(Distance));
        if (upIsMs2Y) dir.Y = 1f;
        eyeOffset = dir * Distance;
        PlacedEye = Look + eyeOffset;
    }

    /// <summary>vfunc_27 (@0x140b66690, :420-428): the look point's height above the player at distance <paramref name="dist"/>.</summary>
    public float HeightAt(float dist)
    {
        float range = MaxZoom - Nearest;
        return range > 0
            ? Setting.ZoomInHeightOffset + (Setting.ZoomOutHeightOffset - Setting.ZoomInHeightOffset) * ((dist - Nearest) / range)
            : Setting.ZoomInHeightOffset;
    }

    /// <summary>FUN_140b66b10 (@0x140b66b10, :472-482) with (nearest, distance, farthest, angle at the farthest, 90): the angle from the up
    /// axis in radians, 90 degrees at the nearest zoom.</summary>
    public float AngleAt(float dist)
    {
        float range = MaxZoom - Nearest;
        float t = range > 0 ? MathF.Min((dist - Nearest) / range, 1f) : 1f;
        float deg = 90f + (farAngle * (180f / MathF.PI) - 90f) * t;
        return deg * (MathF.PI / 180f);
    }

    /// <summary>The placed eye's offset from the look point.</summary>
    public Vector3 Offset => PlacedEye - Look;

    /// <summary>
    /// One frame of vfunc_8 (@0x140b65310, :205-314): the look point, the zoom coast (once for each whole 60 fps client frame since the
    /// last call), the zoom action and the shown camera; the body repeats, at most <see cref="MaxPasses"/> times, while the shown
    /// camera is blocked. <paramref name="zoom"/> is the frame's zoom axis (+1 in, -1 out, 0 none) as a held zoom key gives it;
    /// <paramref name="wheel"/> the frame's wheel notches (+ in, - out), which take the place of the axis when not 0
    /// (<see cref="WheelImpulse"/>). Returns the passes.
    /// </summary>
    /// <summary>The camera sensitivity options' zoom push scales (<see cref="CameraZoomInput.Push"/>): the wheel's, and the
    /// held zoom keys'. 1 is the plain push.</summary>
    public float WheelScale = 1f, HeldScale = 1f;

    public int Update(Vector3 target, float dt, int zoom, ITargetCameraView view, int wheel = 0)
    {
        frameAcc += dt > 0 ? dt * FrameRate : 1f;
        int passes = 0;
        for (int i = 0; i < MaxPasses; i++)
        {
            passes++;
            int steps = 1;
            if (i == 0)
            {
                steps = (int)MathF.Floor(frameAcc + 1e-4f);
                frameAcc = MathF.Max(frameAcc - steps, 0f);
                if (steps > 8) steps = 8;                      // a long stall catches up in a few frames, not hundreds
            }
            Look = target + new Vector3(0, HeightAt(Distance), 0);
            if (!Coasting) PlacedEye = Look + eyeOffset;       // :216-222
            for (int s = 0; s < steps; s++)
            {
                if (s > 0) Look = target + new Vector3(0, HeightAt(Distance), 0);
                CoastFrame();
            }
            if (i == 0 && (wheel != 0 || zoom != 0))           // :270-283
            {
                Velocity = Math.Clamp(Velocity + CameraZoomInput.Push(zoom, wheel, dt, WheelScale, HeldScale), -150f, 150f);
                playerCoast = true;
            }
            Blocked = view.Show(PlacedEye, Look, PlacedEye - Look, dt);   // vfunc_37 (@0x140b66bc0): m_bc = vfunc_38 (:547-549)
            if (Blocked) { Velocity = -10f; playerCoast = false; }
            else break;
        }
        return passes;
    }

    /// <summary>The zoom action's push on the velocity (:270-283): the axis times its own size times the frame's time clamped to
    /// 0..1/15 s (efd::Clamp(fTime, 0, 1 / 15), :271-272) times 2000. A frame of 1/60 s with one notch gives 33; a slow frame gives
    /// more, up to 133 at 1/15 s and beyond. dt of 0 or less (no time given) is no push.</summary>
    public static float ZoomImpulse(int zoom, float dt)
    {
        float step = Math.Clamp(dt, 0f, 1f / 15f);
        return zoom * MathF.Abs(zoom) * step * 2000f;
    }

    /// <summary>The push of one wheel notch: the client's push for a 60 fps frame (2000 / 60 = 33.3).</summary>
    public const float WheelNotchImpulse = 2000f / 60f;

    /// <summary>The push of <paramref name="notches"/> wheel notches (+ in, - out), each <see cref="WheelNotchImpulse"/>.
    /// Deviation: the client takes one notch a frame and scales it by the frame's time (<see cref="ZoomImpulse"/>), so a
    /// notch zooms about half as far at 144 fps as at 60 and twice as far at 30, and notches in one frame count once. Here
    /// every notch pushes as at 60 fps, the frame rate the client was tuned for; a held zoom key keeps the frame's time.</summary>
    public static float WheelImpulse(int notches) => notches * WheelNotchImpulse;

    /// <summary>:236-265: one client frame of the zoom coast.</summary>
    void CoastFrame()
    {
        if (MathF.Abs(Velocity) >= 5f)
        {
            Coasting = true;
            if (!Blocked) Velocity *= 0.9f;
            var toLook = Look - PlacedEye;
            float len = toLook.Length();
            var pos = len > 0 ? PlacedEye + toLook / len * Velocity : PlacedEye;
            float far = Farthest;
            if (Distance < Nearest || far < Distance)
                Place(pos, !((Velocity > 0 && far < Distance) || (Velocity < 0 && Distance < Nearest)));
            else Place(pos, true);
        }
        else if (Coasting)
        {
            Velocity = 0;
            Coasting = false;
            eyeOffset = dir * Distance;                        // FUN_140b66570 (:403-410)
            PlacedEye = Look + eyeOffset;
        }
    }

    /// <summary>FUN_140b66730 (@0x140b66730, :431-470): the distance becomes the eye's distance from the look point (in the ground plane
    /// for a Z up axis, with the up component of the offset 1 for a Y up axis), clamped when asked; a step that crosses the farthest
    /// zoom (m_54) stops on it, except for the player's own zoom with <see cref="PassFarthest"/> on. The eye is then placed at that distance.</summary>
    void Place(Vector3 pos, bool clamp)
    {
        dir.Y = MathF.Cos(AngleAt(Distance));
        if (upIsMs2Y) dir.Y = 1f;
        else if (upIsMs2Z) pos.Y = Look.Y;
        float prev = Distance;
        Distance = (Look - pos).Length();
        if (clamp) Distance = Math.Clamp(Distance, Nearest, Farthest);
        float stop = ScaledMaxZoom;
        if (!(playerCoast && PassFarthest) && (Velocity < 0 && Distance > stop && prev < stop
            || Velocity > 0 && prev > stop && Distance < stop))
        {
            Distance = stop;
            Velocity = 0;
        }
        PlacedEye = Look + dir * Distance;
    }
}
