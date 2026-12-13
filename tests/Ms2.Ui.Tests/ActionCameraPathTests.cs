using System.Numerics;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Mode-5 action camera path evaluation (<see cref="ActionCameraPath"/>, camera.cpp:2384-2440, actioncameramode.cpp:60-97)
/// and non-target LocalCamera construction (<see cref="LocalCameraModes.FromNonTarget"/>, localtargetcameramode.cpp:119-129).
/// </summary>
public class ActionCameraPathTests
{
    static NifStruct Vec3Struct(float x, float y, float z) => new() { ["x"] = x, ["y"] = y, ["z"] = z };

    // a NiMatrix3 as the file holds it: m_pEntry row by row (NiMatrix3.cpp:23-30) under nif.xml's names m11 m21 m31 m12 ...
    static NifStruct Mat3Struct(double[] m) => new()
    {
        ["m11"] = (float)m[0], ["m21"] = (float)m[1], ["m31"] = (float)m[2],
        ["m12"] = (float)m[3], ["m22"] = (float)m[4], ["m32"] = (float)m[5],
        ["m13"] = (float)m[6], ["m23"] = (float)m[7], ["m33"] = (float)m[8],
    };

    static NifFile BuildTestCameraNif(float camYawDeg, double[] camNodeRot = null, double[] niCamRot = null)
    {
        var nif = new NifFile();
        nif.Strings.AddRange(new[] { "Scene Root", "Camera01", "Camera01_Cam" });

        double[] eye = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        double[] camRot = new double[9];
        CameraMath.FromEuler(0f, 0f, camYawDeg, camRot);

        var root = new NifStruct
        {
            Type = "NiNode",
            ["Name"] = 0L,
            ["Translation"] = Vec3Struct(10f, 0f, 0f),
            ["Rotation"] = Mat3Struct(eye),
            ["Scale"] = 1f,
            ["Children"] = new long[] { 1L },
        };
        var camNode = new NifStruct
        {
            Type = "NiNode",
            ["Name"] = 1L,
            ["Translation"] = Vec3Struct(100f, 200f, 300f),
            ["Rotation"] = Mat3Struct(camNodeRot ?? eye),
            ["Scale"] = 1f,
            ["Children"] = new long[] { 2L },
        };
        var niCam = new NifStruct
        {
            Type = "NiCamera",
            ["Name"] = 2L,
            ["Translation"] = Vec3Struct(5f, 0f, 0f),
            ["Rotation"] = Mat3Struct(niCamRot ?? camRot),
            ["Scale"] = 1f,
        };
        nif.Blocks.Add(root);
        nif.Blocks.Add(camNode);
        nif.Blocks.Add(niCam);
        nif.Roots.Add(0);
        return nif;
    }

    [Test]
    public void FromNifUsesCamera01PositionAndNiCameraWorldRotation()
    {
        var nif = BuildTestCameraNif(30f);
        var data = new ActionCameraData("test", "test.nif", StayLocked: true, InterpolationTime: 0.5f);
        var path = ActionCameraPath.FromNif(nif, data);
        Assert.That(path, Is.Not.Null);
        Assert.That(path.HasCamera, Is.True);

        var (pos, rotDeg, _) = path.Sample(0f);
        // Position comes from Camera01 (Scene Root 10 + Camera01 100 = 110; NOT NiCamera's +5 offset)
        Assert.That(pos.X, Is.EqualTo(110f).Within(1e-3f));
        Assert.That(pos.Y, Is.EqualTo(200f).Within(1e-3f));
        Assert.That(pos.Z, Is.EqualTo(300f).Within(1e-3f));
        // Rotation comes from NiCamera (Z = +30 deg, NOT Camera01's 0 deg)
        Assert.That(rotDeg.Z, Is.EqualTo(30f).Within(1e-2f));
    }

    [Test]
    public void StaticParentRotationIsReadInFileOrder()
    {
        // Camera01 turned (0, 0, 90), its NiCamera (30, 0, 0): the client's world rotation is the product of the two
        // m_pEntry matrices, angles (0, 30, 90) (eff_beginner_camera_cast_left/right/rear hold such static rotations).
        // Read transposed, the product turns the other way about y: (0, -30, 90).
        double[] node = new double[9], cam = new double[9];
        CameraMath.FromEuler(0f, 0f, 90f, node);
        CameraMath.FromEuler(30f, 0f, 0f, cam);
        var path = ActionCameraPath.FromNif(BuildTestCameraNif(0f, node, cam), new ActionCameraData("test", "test.nif", false, 0f));
        var rot = path.Sample(0f).RotationDeg;
        Assert.That(rot.X, Is.EqualTo(0f).Within(1e-2f));
        Assert.That(rot.Y, Is.EqualTo(30f).Within(1e-2f));
        Assert.That(rot.Z, Is.EqualTo(90f).Within(1e-2f));
    }

    [Test]
    public void MatrixToNegatedEulerDegIsCameraMathToEulerAtAndNearThePoles()
    {
        // the pole cases start 1e-3 rad short of +-90 degrees (Matrix3_Win32.cpp:938-971)
        foreach (float y in new[] { -90f, -89.99f, -89.95f, -89.9f, -45f, 0f, 30f, 89.9f, 89.95f, 89.99f, 90f })
            foreach (float x in new[] { -120f, -30f, 0f, 60f, 150f })
                foreach (float z in new[] { -100f, 0f, 20f, 170f })
                {
                    double[] m = new double[9];
                    CameraMath.FromEuler(x, y, z, m);
                    var got = ActionCameraPath.MatrixToNegatedEulerDeg(m);
                    var want = CameraMath.ToEuler(m);
                    Assert.That(got.X, Is.EqualTo(want.X).Within(1e-3f), $"x of ({x}, {y}, {z})");
                    Assert.That(got.Y, Is.EqualTo(want.Y).Within(1e-3f), $"y of ({x}, {y}, {z})");
                    Assert.That(got.Z, Is.EqualTo(want.Z).Within(1e-3f), $"z of ({x}, {y}, {z})");
                }
    }

    [Test]
    public void SampleAllocatesZeroBytesPerFrame()
    {
        var nif = BuildTestCameraNif(25f);
        var data = new ActionCameraData("test", "test.nif", StayLocked: false, InterpolationTime: 0f);
        var path = ActionCameraPath.FromNif(nif, data);
        // Warm up JIT
        for (int i = 0; i < 10; i++) _ = path.Sample(0f);

        long alloc = Alloc.Least(() => { for (int i = 0; i < 100; i++) _ = path.Sample(0f); });
        Assert.That(alloc, Is.EqualTo(0), $"ActionCameraPath.Sample allocated {alloc} B across 100 calls");
    }

    [Test]
    public void MatrixToNegatedEulerDegRoundTripsCameraMathFromEuler()
    {
        var angles = new Vector3(15f, -25f, 40f);
        double[] m = new double[9];
        // FromEuler is FromEulerAnglesXYZ of the negated angles (cameramode.cpp:339), the inverse of the negated ToEulerAnglesXYZ
        CameraMath.FromEuler(angles.X, angles.Y, angles.Z, m);
        var got = ActionCameraPath.MatrixToNegatedEulerDeg(m);
        Assert.That(got.X, Is.EqualTo(angles.X).Within(1e-3f));
        Assert.That(got.Y, Is.EqualTo(angles.Y).Within(1e-3f));
        Assert.That(got.Z, Is.EqualTo(angles.Z).Within(1e-3f));
    }

    [Test]
    public void SamplerClampsTimeAndKeepsStayLockedAndEndInterpolation()
    {
        var path = ActionCameraPath.FromSampler(2.0f, stayLocked: true, endInterpolation: 0.75f,
            t => (new Vector3(t * 100f, 0f, 50f), new Vector3(0f, 0f, t * 45f), 30f + t * 10f));

        Assert.That(path.HasCamera, Is.True);
        Assert.That(path.MaxTime, Is.EqualTo(2.0f));
        Assert.That(path.StayLocked, Is.True);
        Assert.That(path.EndInterpolation, Is.EqualTo(0.75f));

        var s0 = path.Sample(-1f);
        Assert.That(s0.Position, Is.EqualTo(new Vector3(0f, 0f, 50f)));
        Assert.That(s0.Fov, Is.EqualTo(30f));

        var sMid = path.Sample(1.0f);
        Assert.That(sMid.Position, Is.EqualTo(new Vector3(100f, 0f, 50f)));
        Assert.That(sMid.RotationDeg.Z, Is.EqualTo(45f));
        Assert.That(sMid.Fov, Is.EqualTo(40f));

        var sEnd = path.Sample(5.0f);
        Assert.That(sEnd.Position, Is.EqualTo(new Vector3(200f, 0f, 50f)));
        Assert.That(sEnd.Fov, Is.EqualTo(50f));
    }

    [Test]
    public void LocalCameraFromNonTargetPreservesPreviousModeAndLooseConstants()
    {
        var setting = new LocalCameraSetting(42f, 250f, 18000f, new Vector3(10f, 20f, 30f), new Vector3(5f, 10f, 90f));
        var prev = LocalCameraModes.FromNonTarget(4, setting, (2.5f, 3.0f, 1.5f), 150f, 1200f);

        Assert.That(prev.Type, Is.EqualTo(4));
        Assert.That(prev.Setting, Is.EqualTo(setting));
        Assert.That(prev.Shown.Position, Is.EqualTo(setting.Position));
        Assert.That(prev.Placed.Rotation, Is.EqualTo(setting.Rotation));
        Assert.That(prev.LooseFinal, Is.EqualTo(2.5f));
        Assert.That(prev.LooseNow, Is.EqualTo(3.0f));
        Assert.That(prev.LooseUpdate, Is.EqualTo(1.5f));

        var cam = new LocalTargetCamera(prev);
        Assert.That(cam.PreviousType, Is.EqualTo(4));
        Assert.That(cam.PreviousSetting, Is.EqualTo(setting));
    }
}
