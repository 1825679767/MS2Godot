namespace Ms2.Net;

/// <summary>CCameraMode::FUN_140afdd40 (cameramode.cpp:316-331): the camera mode's Euler rotation in degrees, which the sync record carries as its camera field
/// (m_setting.m_18 = m_posBF4). The view direction is (at - eye) in MS2 axes (z up), the up vector is NiPoint3::UNIT_Z.
/// right = dir x up (normalised), up' = right x dir; the three vectors are the matrix's columns (NiMatrix3(dir, up, right)); ToEulerAnglesXYZ (Wild Magic / Gamebryo), converted to degrees with the exe's -57.2957764 (the angles come out negated, so +57.2957764 here). Checked against kms2-sniffs: a camera with hangle 0 gives (vangle + ~7, 90, 0) and a default camera (hangle 45, vangle 30) gives (90, 45, -40.89), which the int16 field truncates to the captured -40.</summary>
public static class CameraMath
{
    public static (float X, float Y, float Z) Euler(double eyeX, double eyeY, double eyeZ, double atX, double atY, double atZ)
        => Euler(eyeX, eyeY, eyeZ, atX, atY, atZ, 0, 0, 1);

    /// <summary>
    /// <see cref="Euler(double, double, double, double, double, double)"/> with the mode's own up axis (CCameraMode::FUN_140afdd40 takes
    /// m_10c, cameramode.cpp:316-331): the home camera's up axis is the option row's (UNIT_Y for the top view, homecameramode.cpp:166).
    /// 0 when the view runs along the up axis.
    /// </summary>
    public static (float X, float Y, float Z) Euler(double eyeX, double eyeY, double eyeZ, double atX, double atY, double atZ,
        double upX, double upY, double upZ)
    {
        double dx = atX - eyeX, dy = atY - eyeY, dz = atZ - eyeZ;
        double n = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (n < 1e-9) return (0, 0, 0);
        dx /= n; dy /= n; dz /= n;
        // right = dir x up
        double rx = dy * upZ - dz * upY, ry = dz * upX - dx * upZ, rz = dx * upY - dy * upX;
        n = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        if (n < 1e-9) return (0, 0, 0);          // looking straight along the up axis
        rx /= n; ry /= n; rz /= n;
        double ux = ry * dz - rz * dy, uy = rz * dx - rx * dz, uz = rx * dy - ry * dx;   // right x dir
        // NiMatrix3(dir, up, right) takes columns: row 0 is (dx, ux, rx), row 1 (dy, uy, ry), row 2 (dz, uz, rz); the camera runs this every frame, so no array
        return ToEuler(dx, ux, rx, dy, uy, ry, rz);
    }

    /// <summary>
    /// The camera rotation in degrees a matrix gives: Matrix3::ToEulerAnglesXYZ times the exe's -57.2957764
    /// (cameramode.cpp:326-330, :356-360). The matrix's columns are the view direction, the up vector and the right
    /// vector in MS2 axes.
    /// </summary>
    public static (float X, float Y, float Z) ToEuler(double[,] m) =>
        ToEuler(m[0, 0], m[0, 1], m[0, 2], m[1, 0], m[1, 1], m[1, 2], m[2, 2]);

    /// <summary><see cref="ToEuler(double[,])"/> of a row-major 3x3 in a flat array.</summary>
    public static (float X, float Y, float Z) ToEuler(ReadOnlySpan<double> m) => ToEuler(m[0], m[1], m[2], m[3], m[4], m[5], m[8]);

    static (float X, float Y, float Z) ToEuler(double m00, double m01, double m02, double m10, double m11, double m12, double m22)
    {
        double ax, ay, az;
        // ToEulerAnglesXYZ (Matrix3_Win32.cpp:938-971): the pole cases start within EE_RIGHT_ANGLE_EPSILON (1e-3 rad) of +-90 deg, not only at exactly +-1.
        const double eps = 1e-3;
        double y = Math.Asin(Math.Clamp(m02, -1, 1));
        if (y < Math.PI / 2 - eps)
        {
            if (y > -(Math.PI / 2 - eps)) { ax = Math.Atan2(-m12, m22); ay = y; az = Math.Atan2(-m01, m00); }
            else { ax = -Math.Atan2(m10, m11); ay = -Math.PI / 2; az = 0; }
        }
        else { ax = Math.Atan2(m10, m11); ay = Math.PI / 2; az = 0; }
        const double k = 57.2957764;
        return ((float)(ax * k), (float)(ay * k), (float)(az * k));
    }

    /// <summary>
    /// The matrix of a camera rotation in degrees: Matrix3::FromEulerAnglesXYZ of the angles times -0.0174532924
    /// (cameramode.cpp:339, :344). Gamebryo's axis rotations turn the other way, so with the angles negated this is the
    /// right-handed Rx(x) Ry(y) Rz(z); its columns are the view direction, the up vector and the right vector in MS2 axes
    /// (rotation (90, 0, 0) looks along +x with +z up). <see cref="ToEuler"/> takes it back.
    /// </summary>
    public static double[,] FromEuler(float x, float y, float z)
    {
        Span<double> f = stackalloc double[9];
        FromEuler(x, y, z, f);
        return new double[,] { { f[0], f[1], f[2] }, { f[3], f[4], f[5] }, { f[6], f[7], f[8] } };
    }

    /// <summary><see cref="FromEuler(float, float, float)"/> into a row-major 3x3 flat span (no allocation).</summary>
    public static void FromEuler(float x, float y, float z, Span<double> m)
    {
        const double k = 0.0174532924;
        double a = x * k, b = y * k, c = z * k;
        double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b), cc = Math.Cos(c), sc = Math.Sin(c);
        m[0] = cb * cc; m[1] = -cb * sc; m[2] = sb;
        m[3] = sa * sb * cc + ca * sc; m[4] = -sa * sb * sc + ca * cc; m[5] = -sa * cb;
        m[6] = -ca * sb * cc + sa * sc; m[7] = ca * sb * sc + sa * cc; m[8] = ca * cb;
    }

    /// <summary>
    /// CCameraMode::FUN_140afdec0 (@0x140afdec0, cameramode.cpp:335-363): the rotation a fraction t of the way from a to b.
    /// The view directions and the up vectors of the two matrices are each moved linearly and normalised; right = dir x up,
    /// up = right x dir, both normalised, and the new matrix (dir, up, right) goes back to degrees.
    /// </summary>
    public static (float X, float Y, float Z) RotationLerp(float t, (float X, float Y, float Z) a, (float X, float Y, float Z) b) =>
        Lerp(t, a, b, false);

    /// <summary>
    /// <see cref="RotationLerp"/> for the eases that feed the shown camera back in every frame (CTargetCameraMode::vfunc_39 and
    /// the modes after it), with the horizon kept. Not in the original: between two cameras that look opposite ways the view
    /// passes straight down, and from there the original's up vector points down; each next step normalises it back, so the
    /// picture stays upside down for as long as the target moves. When neither camera is upside down the result is not either:
    /// it is rolled half a turn about its view direction. Every other step is the original's.
    /// </summary>
    public static (float X, float Y, float Z) RotationEase(float t, (float X, float Y, float Z) a, (float X, float Y, float Z) b) =>
        Lerp(t, a, b, true);

    /// <summary>Whether a step from up vector heights <paramref name="fromUp"/> to <paramref name="toUp"/> turned the picture
    /// upside down (<see cref="RotationEase"/>): both ends upright, the result not.</summary>
    public static bool LostHorizon(double fromUp, double toUp, double up) => up < 0 && fromUp >= -1e-6 && toUp >= -1e-6;

    static (float X, float Y, float Z) Lerp(float t, (float X, float Y, float Z) a, (float X, float Y, float Z) b, bool keepHorizon)
    {
        // the trigger, local-target and boss cameras run this every frame, so the matrices stay on the stack
        Span<double> ma = stackalloc double[9];
        Span<double> mb = stackalloc double[9];
        FromEuler(a.X, a.Y, a.Z, ma);
        FromEuler(b.X, b.Y, b.Z, mb);
        double d0 = ma[0] + t * (mb[0] - ma[0]), d1 = ma[3] + t * (mb[3] - ma[3]), d2 = ma[6] + t * (mb[6] - ma[6]);
        double u0 = ma[1] + t * (mb[1] - ma[1]), u1 = ma[4] + t * (mb[4] - ma[4]), u2 = ma[7] + t * (mb[7] - ma[7]);
        Unitize(ref d0, ref d1, ref d2);
        Unitize(ref u0, ref u1, ref u2);
        // right = dir x up
        double r0 = d1 * u2 - d2 * u1, r1 = d2 * u0 - d0 * u2, r2 = d0 * u1 - d1 * u0;
        Unitize(ref r0, ref r1, ref r2);
        // up = right x dir
        u0 = r1 * d2 - r2 * d1; u1 = r2 * d0 - r0 * d2; u2 = r0 * d1 - r1 * d0;
        Unitize(ref u0, ref u1, ref u2);
        if (keepHorizon && LostHorizon(ma[7], mb[7], u2)) { u0 = -u0; u1 = -u1; r0 = -r0; r1 = -r1; r2 = -r2; }
        return ToEuler(d0, u0, r0, d1, u1, r1, r2);
    }

    /// <summary>NiPoint3::Unitize: a vector shorter than 1e-6 becomes zero.</summary>
    static void Unitize(ref double x, ref double y, ref double z)
    {
        double n = Math.Sqrt(x * x + y * y + z * z);
        if (n > 1e-6) { x /= n; y /= n; z /= n; }
        else { x = y = z = 0; }
    }

    /// <summary>
    /// PCBase::vfunc_67 (@0x14166cf40, pcbase.cpp:1326-1333): the camera-relative movement yaw in Godot radians
    /// (where forward is (-sin(yaw), 0, -cos(yaw))) from the active camera's horizontal view direction (fx, fz) in Godot axes.
    /// Components smaller than 0.001 are snapped to 0 as the client does; returns false when both are 0 (straight-up/down view).
    /// </summary>
    public static bool TryMoveYaw(float fx, float fz, out float yawRad)
    {
        if (MathF.Abs(fx) < 0.001f) fx = 0f;
        if (MathF.Abs(fz) < 0.001f) fz = 0f;
        if (fx == 0f && fz == 0f) { yawRad = 0f; return false; }
        yawRad = MathF.Atan2(-fx, -fz);
        return true;
    }

    /// <summary>
    /// Extracts the Godot movement yaw from a camera mode's Euler rotation (<c>m_setting.m_18</c>, degrees) on the stack
    /// using <see cref="FromEuler"/> (the rendered camera basis from <c>cameramode.cpp:339</c>, column 0 = view direction).
    /// For every unrolled camera (<c>right.z == 0</c>, so <c>cos(x) * sin(z) == 0</c>), this is identical to
    /// <c>MyPC::vfunc_67</c> (@0x141522CE0, mypc.cpp:1254-1258) -> <c>PCBase::vfunc_67</c> (@0x14166cf40, pcbase.cpp:1321-1335).
    /// Note: <c>PCBase::vfunc_67</c> passes unnegated angles to Gamebryo's <c>FromEulerAnglesXYZ</c> (which flips the
    /// <c>cos(x) * sin(z)</c> term on rolled cutscene cameras; <c>RemotePcStates.MoveDirection</c> preserves that sign for
    /// sync replay), whereas using the rendered camera basis here keeps keys aligned with the drawn view.
    /// Returns false when the view direction has no horizontal component (e.g. straight-down view).
    /// </summary>
    public static bool TryMoveYawFromEuler(float x, float y, float z, out float yawRad)
    {
        Span<double> m = stackalloc double[9];
        FromEuler(x, y, z, m);
        // column 0 in MS2 axes is (m[0], m[3], m[6]); Godot axes (x, z, -y) give flat forward (m[0], -m[3])
        return TryMoveYaw((float)m[0], (float)-m[3], out yawRad);
    }

    /// <summary>
    /// Whether a trigger camera mode id drives movement yaw (every mode other than follow mode 2: FlyBy 3, Lock 4, Action 5,
    /// LocalTarget 0x10, BossTarget 0x12, LookCenter 0x13), matching MyPC::vfunc_67 (@0x141522CE0, mypc.cpp:1254-1258) ->
    /// CameraMgr::FUN_140af8290 (camera.h:262) -> CCameraMode::FUN_140af8260 (cameramode.h:191).
    /// </summary>
    public static bool UsesTriggerCameraYaw(int modeType) => modeType != 2;

    /// <summary>
    /// PCBase::CalcMoveDirection (@0x141674a10, pcbase.cpp:2828-2840): maps camera-relative move input (inputX = right,
    /// inputY = forward) to a unit horizontal world direction (x, 0, z) in Godot axes for the given camera movement yaw.
    /// </summary>
    public static (float X, float Z) MoveWorldDir(float yawRad, float inputX, float inputY)
    {
        if (inputX == 0f && inputY == 0f) return (0f, 0f);
        float fx = -MathF.Sin(yawRad), fz = -MathF.Cos(yawRad);
        float rx = -fz, rz = fx;
        float wx = rx * inputX + fx * inputY;
        float wz = rz * inputX + fz * inputY;
        float len = MathF.Sqrt(wx * wx + wz * wz);
        return len > 1e-6f ? (wx / len, wz / len) : (0f, 0f);
    }
}
