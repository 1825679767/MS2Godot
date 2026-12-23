using Ms2.Formats.Model;
using Ms2.Formats.Pack;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemPreviewCommon::CLimitCharRotate (uiugcitemeditdialog.cpp:2551): the range a preview avatar's y angle may turn in.
/// The range [start, end] is normalized; a span over 359.9 degrees (end before start counts around 360) sets no limit.
/// </summary>
public sealed class AvatarRotateLimit
{
    readonly float first, second;          // m_range
    readonly float limitFirst, limitSecond; // m_limit: (range.second, range.first)

    public bool Limited { get; }

    /// <summary>The constructor (@0x141b49c00).</summary>
    public AvatarRotateLimit(float start, float end)
    {
        first = AvatarControl.NormalizeAngle(start);
        second = AvatarControl.NormalizeAngle(end);
        float span = start <= end ? end - start : end + 360f - start;
        if (span > 359.9f) return;
        Limited = true;
        limitFirst = second;
        limitSecond = first;
    }

    /// <summary>
    /// UgcshopCharRotateStartDegreeY and UgcshopCharRotateEndDegreeY (UIAvatarPC::vfunc_1 @0x1418ba9f0), the &lt;v&gt; rows
    /// of Xml table/constants.xml FUN_14028faa0 keeps (one per key, by locale and feature). STILL-OPEN: the defaults
    /// compiled into the client for a missing row are not read; a missing row here gives 0 and 360 (no limit).
    /// </summary>
    public static AvatarRotateLimit FromConstants(PackSet packs)
    {
        float start = 0, end = 360;
        if (packs != null && packs.Exists("Xml", "table/constants.xml")
            && Formats.World.GameStrings.Parse(packs.Read("Xml", "table/constants.xml")).Root is { } root)
        {
            foreach (var v in FeatureElements.Collect(packs, root, "v", "key"))
            {
                var key = (string)v.Attribute("key");
                if (!float.TryParse((string)v.Attribute("value"), System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out float f)) continue;
                if (string.Equals(key, "UgcshopCharRotateStartDegreeY", StringComparison.OrdinalIgnoreCase)) start = f;
                else if (string.Equals(key, "UgcshopCharRotateEndDegreeY", StringComparison.OrdinalIgnoreCase)) end = (int)f;
            }
        }
        return new AvatarRotateLimit(start, end);
    }

    /// <summary>
    /// FUN_141b49d40: <paramref name="angle"/> (the turned angle) kept in the range. Out of the range: <paramref name="fallback"/>.
    /// A <paramref name="delta"/> larger than the room left from <paramref name="current"/> to the range's edge in its
    /// direction gives that edge.
    /// </summary>
    public float Apply(float angle, float delta, float current, float fallback)
    {
        if (!Limited) return angle;
        float a = AvatarControl.NormalizeAngle(angle);
        if (!InRange(a)) return fallback;
        float abs = Math.Abs(delta);
        bool over = abs >= 360f;
        if (!over)
        {
            float room = delta > 0
                ? (current <= limitFirst ? limitFirst - current : 360f - current + limitFirst)
                : (current >= limitSecond ? current - limitSecond : 360f - limitSecond + current);
            over = room < abs;
        }
        if (over) a = delta > 0 ? second : first;
        return a;
    }

    /// <summary>FUN_141b49f30: inside the range, both edges excluded (a range that wraps past 360 too).</summary>
    bool InRange(float a) => first <= second ? a > first && a < second : a < second || a > first;
}

/// <summary>
/// UIAvatarBase's mouse handling (uiavatarbase.cpp): the OnAvatarMouse* calls the window movie's AvatarController makes,
/// as UIAvatarBase::vfunc_27 (@0x1418b9390) takes them, and the avatar angles they turn (vfunc_14 @0x1418b8560,
/// vfunc_13 @0x1418b8750, vfunc_12 @0x1418b84c0). Angles are degrees about the client's x, y, z axes, in
/// FromEulerAnglesXYZ order. The left button (mode 2) moves a <see cref="Locked"/> avatar in the view's plane and does
/// nothing on the others. STILL-OPEN: the wheel camera mode (m_bWheelCamera), which no window here sets, is not ported.
/// </summary>
public sealed class AvatarControl
{
    /// <summary>m_fMoveStep: degrees per pixel dragged.</summary>
    public const float MoveStep = 0.35f;

    /// <summary>m_fRotStep (0.2 from the constructor): units per pixel a locked avatar is dragged.</summary>
    public const float DragStep = 0.2f;

    readonly AvatarRotateLimit limit;
    float ax, ay, az;           // m_kAngle: the angle when the drag started
    float bx, by, bz;           // m_kAngleBase: the avatar's angle
    float sx, sy, sz;           // the angles the control started from (or was last faced to)
    float ox, oy, oz;           // the avatar's place without its turn, from where it stood (m_kPivotBase + the drag - m_kPos)
    float dx0, dy0, dz0;        // that place when the drag started (m_kPivotBase - m_kPos)
    readonly float hx, hy, hz;  // the angles the control was created with (Face leaves them): the preview kind's preset

    /// <summary>The avatar's angles to start from (the facing the copy of the player is created with).</summary>
    public AvatarControl(AvatarRotateLimit limit, float x, float y, float z)
    {
        this.limit = limit;
        bx = x; by = y; bz = z;
        ax = x; ay = y; az = z;
        sx = x; sy = y; sz = z;
        hx = x; hy = y; hz = z;
    }

    /// <summary>Raised by <see cref="ResetCamera"/>: the view puts its zoom back to the start.</summary>
    public event Action CameraReset;

    /// <summary>
    /// ItemPreview::ResetCamera (@0x140d3e130): the avatar's angle set (vfunc_19(FUN_141b48480(1, 0)), 270 =
    /// <see cref="PlayerStartZ"/>, the angle a player copy's control starts from) and the camera back to its start
    /// (ApplyCharCamera's distance, the range m_fMinDistance 1000 and m_nSteps 5 again).
    /// </summary>
    public void ResetCamera()
    {
        bx = ax = sx; by = ay = sy; bz = az = sz;
        Mode = 0;
        Turned?.Invoke();
        CameraReset?.Invoke();
    }

    /// <summary>
    /// ItemPreview::SetupCameraForItem's end (itempreview.cpp:364-447): the avatar turned to <paramref name="angle"/> when one of the
    /// item branches gave it (vfunc_19(angle, 0): the angle set, the start <see cref="ResetCamera"/> goes back to kept), then the
    /// view's camera set again (vfunc_13), which puts the zoom back to its start.
    /// </summary>
    public void SetupCamera(float? angle)
    {
        if (angle is { } z)
        {
            bx = ax = 0f; by = ay = 0f;
            bz = az = NormalizeAngle(z);
            Mode = 0;
            Turned?.Invoke();
        }
        CameraReset?.Invoke();
    }

    /// <summary>vfunc_19(angle, 1): the avatar turned back to the angle the control started from, the zoom kept.</summary>
    public void ResetAngle()
    {
        bx = ax = sx; by = ay = sy; bz = az = sz;
        Mode = 0;
        Turned?.Invoke();
    }

    /// <summary>
    /// vfunc_19 (@0x1418b8e20) with (0, 0, <paramref name="z"/>): m_kAngle and m_kAngleBase set to the normalized angle. The
    /// item design preview's SetAvatarAngle (@0x141b3e780) faces each model this way when it loads; the angle is also the one
    /// <see cref="ResetAngle"/> and <see cref="ResetCamera"/> turn back to.
    /// </summary>
    public void Face(float z)
    {
        sx = sy = 0f; sz = NormalizeAngle(z);
        bx = ax = sx; by = ay = sy; bz = az = sz;
        Mode = 0;
        Turned?.Invoke();
    }

    /// <summary>m_nLocked (SetLocked): the left button drags the avatar instead of doing nothing.</summary>
    public bool Locked { get; init; }

    /// <summary>The z of m_kPivot, the point the avatar turns about above its feet: also how far a drag may take it from where
    /// it stood. The view sets it from the loaded model.</summary>
    public float PivotHeight { get; set; }

    /// <summary>How far the avatar was dragged from where it stood, in the client's axes, its turn not counted.</summary>
    public (float X, float Y, float Z) Offset => (ox, oy, oz);

    /// <summary>Raised when <see cref="Offset"/> changes.</summary>
    public event Action Moved;

    /// <summary>ApplyPosition (@0x1418ba280, uiavatarbase.cpp:811): the avatar back where it stood.</summary>
    public void ResetPosition()
    {
        if (ox == 0f && oy == 0f && oz == 0f) return;
        ox = oy = oz = 0f;
        Moved?.Invoke();
    }

    /// <summary>m_nMode: 0 none, 1 turning (the right button), 2 the left button's (moving, locked views only).</summary>
    public int Mode { get; private set; }

    /// <summary>m_kAngleBase, the avatar's current angles.</summary>
    public (float X, float Y, float Z) Angle => (bx, by, bz);

    /// <summary>
    /// The start angle of a copy of the player: FUN_1418b9e40 (uiavatarbase.cpp:728-758) reads m_kAngle back from the
    /// copy's node with ToEulerAnglesXYZ (radians times 180 / 3.1415927f). The copy faces 90 as the field turns it,
    /// MakeZRotation(z * -EE_DEGREES_TO_RADIANS) (scenegraphservice.cpp:795), so the angle read back is -90, normalized 270.
    /// </summary>
    public const float PlayerStartZ = 270f;

    /// <summary>
    /// vfunc_13 (@0x1418b8750): efd::Matrix3::FromEulerAnglesXYZ of m_kAngleBase (degrees * 3.1415927f / 180), the
    /// rotation about the pivot, row-major about the client's axes. Gamebryo's rotations turn clockwise
    /// (Foundation/efd/Win32/Matrix3_Win32.cpp:76-90) and FromEulerAnglesXYZ is X(Y Z) (:1146-1154), as
    /// <see cref="DummyWorld.EulerXyz"/> builds it.
    /// </summary>
    public double[] Rotation() => DummyWorld.EulerXyz(bx, by, bz);

    /// <summary>The node's place for <see cref="Offset"/> in Godot's axes: the client's (x, y, z) is Godot's (x, z, -y).</summary>
    public (float X, float Y, float Z) GodotOffset => (ox, oz, -oy);

    /// <summary>
    /// <see cref="Rotation"/> in Godot's axes, row-major: the client's (x, y, z) is Godot's (x, z, -y), so the rotation
    /// is C R C^T with C taking the client's x, z, -y to Godot's x, y, z.
    /// </summary>
    public double[] GodotRotation()
    {
        var m = Rotation();
        var g = new double[9];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                g[i * 3 + j] = AxisSign[i] * AxisSign[j] * m[ClientAxis[i] * 3 + ClientAxis[j]];
        return g;
    }

    static readonly int[] ClientAxis = { 0, 2, 1 };
    static readonly double[] AxisSign = { 1, 1, -1 };

    /// <summary>Raised with true for vfunc_5 (zoom in: a wheel turned forward), false for vfunc_6.</summary>
    public event Action<bool> Zoom;

    /// <summary>Raised when the angle changes (vfunc_13).</summary>
    public event Action Turned;

    /// <summary>GetModeForButton (@0x1418ba1a0): left 2, right 1, others 0.</summary>
    static int ModeForButton(int button) => button == 0 ? 2 : button == 1 ? 1 : 0;

    /// <summary>NormalizeAngle (@0x1418bf270): one turn added below 0 or taken above 360.</summary>
    public static float NormalizeAngle(float a) => a < 0f ? a + 360f : 360f < a ? a - 360f : a;

    /// <summary>
    /// vfunc_27 (@0x1418b9390) for one call of the window movie; false for a name it does not take ("OnAvatarMouseUp"
    /// among them).
    /// </summary>
    public bool OnCallback(string name, IReadOnlyList<object> args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onavatarmousedown":
                if (args.Count > 0) MouseDown(Int(args[0]));
                return true;
            case "onavatarmousewheel":
                if (args.Count > 0) Zoom?.Invoke(Int(args[0]) > 0);
                return true;
            case "onavatarmousemove":
                if (args.Count > 0) MouseMove(Int(args[0]), args.Count > 1 ? Int(args[1]) : 0, args.Count > 2 ? Int(args[2]) : 0);
                return true;
        }
        return false;
    }

    /// <summary>m_nPose: the pose the movie's pose list last picked (SetPose keeps a negative one too).</summary>
    public int Pose { get; private set; }

    /// <summary>Raised by <see cref="SetPose"/> with a pose of 0 or more (SetPoseIndex @0x1418bcd20 returns on a
    /// negative one): the view plays it (ApplyPose @0x1418bcd80).</summary>
    public event Action<int> PoseChanged;

    /// <summary>Raised by OnAvatarSkinColor with the two packed colours (FUN_1418bca10 @0x1418bca10).</summary>
    public event Action<uint, uint> SkinColorChanged;

    /// <summary>
    /// UIAvatarPC::vfunc_27 (@0x1418bac20, uiavatarbase.cpp:986-1012): the base's <see cref="OnCallback"/> first, then
    /// OnAvatarSkinColor (two PopUInt colours to FUN_1418bca10) and OnAvatarClickPose (PopInt to <see cref="SetPose"/>),
    /// both handled even without arguments; false for any other name.
    /// </summary>
    public bool OnPcCallback(string name, IReadOnlyList<object> args)
    {
        if (OnCallback(name, args)) return true;
        if (name.Equals("OnAvatarSkinColor", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Count > 0) SkinColorChanged?.Invoke(UInt(args[0]), args.Count > 1 ? UInt(args[1]) : 0u);
            return true;
        }
        if (name.Equals("OnAvatarClickPose", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Count > 0) SetPose(Int(args[0]));
            return true;
        }
        return false;
    }

    /// <summary>
    /// UIAvatarPC::SetPose (@0x1418bd860, uiavatarbase.cpp:1683): FUN_1418ba340(0) (:825) turns the avatar back to its
    /// preview kind's start angle (vfunc_19(FUN_141b48480(GetPreviewKind(kind), 0)), the zoom kept), SetPoseIndex plays a
    /// pose of 0 or more, m_nPose is kept; the listener's vfunc_o178_3 is not overridden by the windows that take it.
    /// </summary>
    public void SetPose(int pose)
    {
        bx = ax = hx; by = ay = hy; bz = az = hz;   // the PC preset FUN_141b48480(1, 0) = 270, the angle PC controls are created with
        Mode = 0;
        Turned?.Invoke();
        Pose = pose;
        if (pose >= 0) PoseChanged?.Invoke(pose);
    }

    static uint UInt(object o) => o switch
    {
        uint u => u, int i => (uint)i, double d => (uint)(long)d, float f => (uint)(long)f, long l => (uint)l,
        string s when uint.TryParse(s, out uint n) => n, _ => 0u,
    };

    static int Int(object o) => o switch
    {
        int i => i, uint u => (int)u, double d => (int)d, float f => (int)f, long l => (int)l, bool b => b ? 1 : 0,
        string s when int.TryParse(s, out int n) => n, _ => 0,
    };

    /// <summary>OnAvatarMouseDown: SetModeFromButton; a left press (mode 2) on an unlocked view clears the mode, any
    /// other mode starts a drag at the current angle and place (FUN_1418b9c10).</summary>
    public void MouseDown(int button)
    {
        Mode = ModeForButton(button);
        if (Mode == 0) return;
        if (Mode == 2 && !Locked) { Mode = 0; return; }
        ax = bx; ay = by; az = bz;
        dx0 = ox; dy0 = oy; dz0 = oz;
    }

    /// <summary>OnAvatarMouseMove: the drag since the press, in pixels; turns the avatar in mode 1 once it is more than 2
    /// pixels on either axis (vfunc_14(0, dy, dx)) and moves a locked one in mode 2 (vfunc_10(dx, 0, dy, 0)).</summary>
    public void MouseMove(int dx, int dy, int button)
    {
        if (ModeForButton(button) != Mode) return;
        if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2) return;
        if (Mode == 1) Turn(0, dy, dx);
        else if (Mode == 2 && Locked) Drag(dx, dy);
    }

    /// <summary>vfunc_10 (@0x1418b7f00, uiavatarbase.cpp:216-255): the drag times <see cref="DragStep"/> along the client's y and
    /// down its z, from the place the drag started at. Farther than <see cref="PivotHeight"/> from where the avatar stood,
    /// each axis is kept within that height (a box, not a sphere).</summary>
    void Drag(int dx, int dy)
    {
        float x = dx0, y = dy0 + dx * DragStep, z = dz0 - dy * DragStep, max = PivotHeight;
        if (MathF.Sqrt(x * x + y * y + z * z) > max)
        {
            x = Math.Clamp(x, -max, max); y = Math.Clamp(y, -max, max); z = Math.Clamp(z, -max, max);
        }
        ox = x; oy = y; oz = z;
        Moved?.Invoke();
    }

    /// <summary>vfunc_14: the drag times -<see cref="MoveStep"/> added to the start angle (the z turn reversed while the
    /// start angle's y is between 90 and 270), y limited (vfunc_12), then set (vfunc_13).</summary>
    void Turn(int dx, int dy, int dz)
    {
        float fx = -(dx * MoveStep), fy = -(dy * MoveStep), fz = -(dz * MoveStep);
        if (90f < ay && ay < 270f) fz = -fz;
        float rx = fx + ax, ry = fy + ay, rz = fz + az;
        if (ry != 0f) ry = limit.Apply(ry, fy, ay, by);
        bx = NormalizeAngle(rx); by = NormalizeAngle(ry); bz = NormalizeAngle(rz);
        Turned?.Invoke();
    }
}

/// <summary>
/// UIModelView's zoom (uimodelview.cpp): the camera moves along its line to the target between the camera's far
/// distance (the closest) and its min distance (the farthest). vfunc_13 (@0x140e67710) sets the range from the camera
/// numbers and the step (the range over the steps); vfunc_5 / vfunc_6 start a zoom in / out when none runs, and
/// UpdateZoomAnimation (uimodelview.cpp:331, run each frame from vfunc_2 @0x140e66a30) moves the camera until a range end or one step.
/// </summary>
public sealed class AvatarZoom
{
    readonly float initial, near, far, speed, step;  // m_fMinDistance (farthest), m_fMaxDistance (closest)
    int state;                              // m_nZoomState: 0 none, 1 in, 2 out
    float start;                            // m_kZoomStart, as a distance

    /// <summary>The camera's distance from the target.</summary>
    public float Distance { get; private set; }

    /// <summary>vfunc_13 @0x140e67710 (uimodelview.cpp:231-266) with the camera at <paramref name="distance"/>: the farthest
    /// the greater of <paramref name="minDistance"/> and it, the closest the smaller of <paramref name="maxDistance"/> and
    /// it. With <paramref name="stepsDone"/> (m_nStepsDone, at most the steps) the camera then starts that many steps out
    /// from <paramref name="distance"/>; the range stays the one from <paramref name="distance"/>.</summary>
    public AvatarZoom(float distance, float minDistance, float maxDistance, float speed, int steps, int stepsDone = 0)
    {
        initial = distance;
        Distance = distance;
        near = Math.Max(minDistance, distance);
        far = Math.Min(maxDistance, distance);
        this.speed = speed;
        steps = Math.Max(steps, 1);
        step = (near - far) / steps;
        int done = Math.Min(stepsDone, steps);
        if (done > 0) Distance = distance + step * done;
    }

    /// <summary>vfunc_5 (true) / vfunc_6 (false).</summary>
    public void Start(bool zoomIn)
    {
        if (state != 0) return;
        state = zoomIn ? 1 : 2;
        start = Distance;
    }

    /// <summary>UpdateZoomAnimation for a frame of <paramref name="dt"/> seconds; true when the distance changed.</summary>
    public bool Update(float dt)
    {
        if (state == 0) return false;
        float d = Distance;
        if (state == 1)
        {
            if (d > far)
            {
                d -= MathF.Ceiling(Math.Min(d, speed) * dt);
                if (d <= far) { d = far; state = 0; }
            }
            else { d = far; state = 0; }
        }
        else
        {
            if (d < near)
            {
                d += MathF.Ceiling(Math.Min(d, speed) * dt);
                if (d >= near) { d = near; state = 0; }
            }
            else { d = near; state = 0; }
        }
        if (state != 0 && Math.Abs(start - d) >= step) state = 0;
        bool moved = d != Distance;
        Distance = d;
        return moved;
    }

    /// <summary>Resets camera distance to its initial framed eye distance and cancels any in-flight zoom (zero alloc).</summary>
    public void Reset()
    {
        Distance = initial;
        state = 0;
    }
}
