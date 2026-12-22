using NUnit.Framework;
namespace Ms2.Net.Tests;

public class CameraMathTests {
    static void Is3(float x, float y, float z, (float, float, float) e) {
        Assert.That(x, Is.EqualTo(e.Item1).Within(0.01)); Assert.That(y, Is.EqualTo(e.Item2).Within(0.01)); Assert.That(z, Is.EqualTo(e.Item3).Within(0.01));
    }

    [Test] public void DefaultFieldCameraGivesSniffedView() {
        // map 2000001 has no <camera> in fielddata, so hangle 45 / vangle 30 apply: the placed eye relative to the look point (MS2 axes, z up) is (-777.8, -777.8, 952.6)
        // (live run); the sniffs carry (90, 45, -40) on that map and on ~40 others, the int16 field truncating -40.89
        var (x, y, z) = CameraMath.Euler(-777.8, -777.8, 952.6, 0, 0, 0);
        Is3(x, y, z, (90f, 45f, -40.89f));
        Assert.That((short) z, Is.EqualTo((short) -40));
    }

    [Test] public void HangleZeroCameraGivesSniffedView() {
        // maps with <camera hangle="0" vangle="50"> carry (57, 90, 0) in the sniffs (2000290); the Field places the eye at (d sin yaw, d cos yaw, d cos pitch), yaw 180, pitch 50
        var (x, y, z) = CameraMath.Euler(0, -1, Math.Cos(50 * Math.PI / 180), 0, 0, 0);
        Is3(x, y, z, (57.27f, 90f, 0f));
        // vangle 90 (map 61000004): (90, 90, 0)
        (x, y, z) = CameraMath.Euler(0, -1, 0, 0, 0, 0);
        Is3(x, y, z, (90f, 90f, 0f));
    }
    [Test] public void Float32PerturbedHangleZeroEyeStaysAtPole() {
        var (x, y, z) = CameraMath.Euler(1e-7, -1, Math.Cos(50 * Math.PI / 180), 0, 0, 0);
        Is3(x, y, z, (57.27f, 90f, 0f));
    }
    [Test] public void NegativePoleGivesPositiveX() {
        var (x, y, z) = CameraMath.Euler(0, 1, Math.Cos(50 * Math.PI / 180), 0, 0, 0);
        Is3(x, y, z, (122.73f, -90f, 0f));
    }

    [Test] public void TopViewWithAYUpAxisGivesAQuarterTurn() {
        // the home top view: the eye straight over the look point (offset (0, 0, 1)) with the option row's up axis UNIT_Y (cameramode.cpp:316-331).
        // right = dir x up = (1, 0, 0), up' = (0, 1, 0): the matrix has m02 = 1, the +90 pole of ToEulerAnglesXYZ, so (0, 90, 0), not the (0, 0, 0) of a Z up axis.
        var (x, y, z) = CameraMath.Euler(0, 0, 1000, 0, 0, 0, 0, 1, 0);
        Is3(x, y, z, (0f, 90f, 0f));
        Is3(CameraMath.Euler(0, 0, 1000, 0, 0, 0).X, CameraMath.Euler(0, 0, 1000, 0, 0, 0).Y, CameraMath.Euler(0, 0, 1000, 0, 0, 0).Z, (0f, 0f, 0f));
        // a Z up axis through the long form is the short form
        Is3(CameraMath.Euler(-777.8, -777.8, 952.6, 0, 0, 0, 0, 0, 1).X, CameraMath.Euler(-777.8, -777.8, 952.6, 0, 0, 0, 0, 0, 1).Y,
            CameraMath.Euler(-777.8, -777.8, 952.6, 0, 0, 0, 0, 0, 1).Z, (90f, 45f, -40.89f));
        // the view along the up axis has no right vector
        Assert.That(CameraMath.Euler(0, 0, 1000, 0, 0, 0, 0, 0, 1), Is.EqualTo((0f, 0f, 0f)));
    }

    [Test] public void RotationEaseIsRotationLerpWithTheHorizonKept() {
        // over every pair of upright views (pitch -80..80, 30 degrees of yaw apart): the same step as RotationLerp, or that
        // step rolled half a turn where RotationLerp's picture is upside down; never upside down itself
        Span<double> l = stackalloc double[9], e = stackalloc double[9];
        int same = 0, turned = 0;
        for (int p0 = -80; p0 <= 80; p0 += 20) for (int p1 = -80; p1 <= 80; p1 += 20) for (int yaw = 0; yaw < 360; yaw += 30) for (float t = 0.05f; t < 1f; t += 0.15f) {
            var a = View(20, p0); var b = View(20 + yaw, p1);
            var lerp = CameraMath.RotationLerp(t, a, b); var ease = CameraMath.RotationEase(t, a, b);
            CameraMath.FromEuler(lerp.X, lerp.Y, lerp.Z, l); CameraMath.FromEuler(ease.X, ease.Y, ease.Z, e);
            Assert.That(e[7], Is.GreaterThan(-1e-4), $"{p0} {p1} {yaw} {t}");
            if (l[7] < -1e-4) { turned++; for (int r = 0; r < 9; r += 3) { Assert.That(e[r], Is.EqualTo(l[r]).Within(1e-4)); Assert.That(e[r + 1], Is.EqualTo(-l[r + 1]).Within(1e-4)); } }
            else if (l[7] > 1e-4) { same++; Assert.That(ease, Is.EqualTo(lerp)); }
        }
        Assert.That(turned, Is.GreaterThan(0)); Assert.That(same, Is.GreaterThan(turned));
        // a camera that is upside down itself is left alone
        var rolled = (135.000183f, 90f, 0f);
        Assert.That(CameraMath.RotationEase(0.3f, rolled, rolled), Is.EqualTo(CameraMath.RotationLerp(0.3f, rolled, rolled)));

        static (float X, float Y, float Z) View(double yaw, double pitch) {
            double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
            return CameraMath.Euler(-Math.Sin(y) * Math.Cos(p), -Math.Cos(y) * Math.Cos(p), -Math.Sin(p), 0, 0, 0);
        }
    }

    [Test] public void TheFramesCameraFieldAllocatesNothing() {
        // Field.Show computes this every frame (the sync record's camera field)
        double sink = 0;
        for (int i = 0; i < 100; i++) sink += CameraMath.Euler(-777.8, -777.8 + i, 952.6, 0, 0, 0, 0, 0, 1).X;   // warm up the JIT
        long least = long.MaxValue;
        for (int w = 0; w < 5; w++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) sink += CameraMath.Euler(-777.8, -777.8 + i, 952.6, 0, 0, 0, 0, 1, 0).Y;
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "the least of 5 windows of 1000 calls " + sink);
    }

    /// <summary>FUN_140afdec0 (cameramode.cpp:335-363) written with the matrices on the stack gives the same angles as the
    /// array form it replaced (kept here as the reference) over a sweep of rotations and fractions, and allocates nothing
    /// (the trigger, local-target and boss cameras call it every frame).</summary>
    [Test] public void RotationLerpMatchesTheMatrixFormAndAllocatesNothing() {
        var rnd = new Random(417);
        for (int n = 0; n < 2000; n++) {
            var a = ((float)(rnd.NextDouble() * 360 - 180), (float)(rnd.NextDouble() * 180 - 90), (float)(rnd.NextDouble() * 360 - 180));
            var b = ((float)(rnd.NextDouble() * 360 - 180), (float)(rnd.NextDouble() * 180 - 90), (float)(rnd.NextDouble() * 360 - 180));
            float t = (float)rnd.NextDouble();
            var got = CameraMath.RotationLerp(t, a, b);
            var want = ArrayForm(t, a, b);
            Assert.That(got, Is.EqualTo(want), $"{a} {b} {t}");
        }
        float sink = 0;
        CameraMath.RotationLerp(0.3f, (90, 0, -40), (80, 10, 170));
        long least = long.MaxValue;
        for (int w = 0; w < 5 && least > 0; w++) {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++) sink += CameraMath.RotationLerp(i / 500f, (90, 0, -40), (80, 10, 170)).X;
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "the least of 5 windows of 500 calls " + sink);
    }

    static (float X, float Y, float Z) ArrayForm(float t, (float X, float Y, float Z) a, (float X, float Y, float Z) b) {
        var ma = CameraMath.FromEuler(a.X, a.Y, a.Z);
        var mb = CameraMath.FromEuler(b.X, b.Y, b.Z);
        var c0 = new double[3];
        var c1 = new double[3];
        for (int i = 0; i < 3; i++) {
            c0[i] = ma[i, 0] + t * (mb[i, 0] - ma[i, 0]);
            c1[i] = ma[i, 1] + t * (mb[i, 1] - ma[i, 1]);
        }
        Unitize(c0);
        Unitize(c1);
        var c2 = Cross(c0, c1);
        Unitize(c2);
        c1 = Cross(c2, c0);
        Unitize(c1);
        return CameraMath.ToEuler(new double[,] { { c0[0], c1[0], c2[0] }, { c0[1], c1[1], c2[1] }, { c0[2], c1[2], c2[2] } });
    }

    [TestCase(0f)]
    [TestCase(45f)]
    [TestCase(90f)]
    [TestCase(135f)]
    [TestCase(180f)]
    [TestCase(225f)]
    [TestCase(270f)]
    [TestCase(315f)]
    public void MoveWorldDirMatchesCameraScreenDirectionsAcrossYaws(float hAngleDeg) {
        // CTargetCameraMode places the eye at (d sin(h+180), d cos(h+180), d cos(v)) in MS2 axes (z up)
        double ms2Yaw = (hAngleDeg + 180.0) * Math.PI / 180.0;
        double pitch = 30.0 * Math.PI / 180.0;
        double eyeX = Math.Sin(ms2Yaw), eyeY = Math.Cos(ms2Yaw), eyeZ = Math.Cos(pitch);
        var (ex, ey, ez) = CameraMath.Euler(eyeX, eyeY, eyeZ, 0, 0, 0);
        Assert.That(CameraMath.TryMoveYawFromEuler(ex, ey, ez, out float moveYaw), Is.True);

        // Build Godot camera basis (col 0 = dir, col 1 = up, col 2 = right, MS2 (x,y,z) -> Godot (x,z,-y))
        var m = CameraMath.FromEuler(ex, ey, ez);
        var camRight = (X: (float)m[0, 2], Y: (float)m[2, 2], Z: (float)-m[1, 2]);
        var camUp = (X: (float)m[0, 1], Y: (float)m[2, 1], Z: (float)-m[1, 1]);

        (float inX, float inY, float wantX, float wantY)[] keys = {
            (0f, 1f, 0f, 1f), (0f, -1f, 0f, -1f), (-1f, 0f, -1f, 0f), (1f, 0f, 1f, 0f),
        };
        foreach (var (inX, inY, wantX, wantY) in keys) {
            var (wx, wz) = CameraMath.MoveWorldDir(moveYaw, inX, inY);
            float sx = wx * camRight.X + wz * camRight.Z;
            float sy = wx * camUp.X + wz * camUp.Z;
            float len = MathF.Sqrt(sx * sx + sy * sy);
            Assert.That(len, Is.GreaterThan(0.1f));
            Assert.That(sx / len, Is.EqualTo(wantX).Within(1e-3f), $"hAngle={hAngleDeg} input=({inX},{inY}) sx");
            Assert.That(sy / len, Is.EqualTo(wantY).Within(1e-3f), $"hAngle={hAngleDeg} input=({inX},{inY}) sy");
        }
    }

    [Test] public void LockCameraEulerMovesRelativeToLockedViewNotFollowYaw() {
        // Map 2000393 MS2TriggerCamera_302: Rotation = (90, 0, 320), looking along +X (Godot +X, screen right = Godot +Z),
        // 45 deg off the map's default follow camera (hangle 45 -> ms2yaw 225, Godot moveYaw = -45 deg).
        Assert.That(CameraMath.TryMoveYawFromEuler(90f, 0f, 320f, out float lockYaw), Is.True);
        Assert.That(lockYaw, Is.EqualTo(-MathF.PI / 2f).Within(1e-4f));

        var up = CameraMath.MoveWorldDir(lockYaw, 0f, 1f);
        var down = CameraMath.MoveWorldDir(lockYaw, 0f, -1f);
        var left = CameraMath.MoveWorldDir(lockYaw, -1f, 0f);
        var right = CameraMath.MoveWorldDir(lockYaw, 1f, 0f);
        Assert.That(up.X, Is.EqualTo(1f).Within(1e-4f)); Assert.That(up.Z, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(down.X, Is.EqualTo(-1f).Within(1e-4f)); Assert.That(down.Z, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(left.X, Is.EqualTo(0f).Within(1e-4f)); Assert.That(left.Z, Is.EqualTo(-1f).Within(1e-4f));
        Assert.That(right.X, Is.EqualTo(0f).Within(1e-4f)); Assert.That(right.Z, Is.EqualTo(1f).Within(1e-4f));

        // Straight-down camera (rot 270, 0, 90) has no horizontal view direction; small noise under 0.001 snaps to 0
        Assert.That(CameraMath.TryMoveYawFromEuler(270f, 0f, 90f, out _), Is.False);
        Assert.That(CameraMath.TryMoveYaw(0.0005f, -0.0005f, out _), Is.False);
        Assert.That(CameraMath.TryMoveYaw(1f, 0.0005f, out float snapped), Is.True);
        Assert.That(snapped, Is.EqualTo(-MathF.PI / 2f).Within(1e-6f));

        // Every non-follow camera mode drives movement yaw (MyPC::vfunc_67 -> CameraMgr::FUN_140af8290)
        Assert.That(CameraMath.UsesTriggerCameraYaw(2), Is.False);
        foreach (int mode in new[] { 3, 4, 5, 0x10, 0x12, 0x13 })
            Assert.That(CameraMath.UsesTriggerCameraYaw(mode), Is.True, $"mode {mode}");
    }

    [Test] public void MoveYawHelpersAllocateNothing() {
        float sink = 0f;
        for (int i = 0; i < 100; i++) {
            CameraMath.TryMoveYawFromEuler(90f, i, 320f, out float y);
            var d = CameraMath.MoveWorldDir(y, 1f, 1f);
            sink += d.X + d.Z;
        }
        long least = long.MaxValue;
        for (int w = 0; w < 5 && least > 0; w++) {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) {
                CameraMath.TryMoveYawFromEuler(90f, i * 0.1f, 320f, out float y);
                var d = CameraMath.MoveWorldDir(y, 0f, 1f);
                sink += d.X + d.Z;
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "the least of 5 windows of 1000 calls " + sink);
    }

    static double[] Cross(double[] a, double[] b) =>
        new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

    static void Unitize(double[] v) {
        double n = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        if (n > 1e-6) { v[0] /= n; v[1] /= n; v[2] /= n; }
        else { v[0] = v[1] = v[2] = 0; }
    }
}
