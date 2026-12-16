using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The camera option block's effect on the field camera (<see cref="CameraOptions"/>): the fov of the fov step
/// (WorldService::FUN_141bcfc50 @0x141bcfc50, worldservice_1.cpp:5815-5827; GetCameraFovStep @0x14125b6e0), the loose
/// scale of the camera speed step (gameoption.cpp:513, camera.cpp:1838) and the transparency user flags
/// (gameoption.cpp:534, mypc.cpp:1001-1002).
/// </summary>
public class CameraOptionsTests
{
    [TestCase(100, 40f)]
    [TestCase(70, 28f)]
    [TestCase(130, 52f)]
    [TestCase(85, 34f)]
    [TestCase(20, 28f)]    // held to 0.7
    [TestCase(200, 52f)]   // held to 1.3
    public void FovIsTheFieldFovTimesTheHeldStep(int step, float want)
    {
        var c = new GameOption.Camera { CameraFovStep = step };
        Assert.That(CameraOptions.Fov(40f, c, mouseMode: false), Is.EqualTo(want).Within(1e-4f));
    }

    [Test]
    public void MouseModeTakesItsOwnStep()
    {
        var c = new GameOption.Camera { CameraFovStep = 70, CameraFovStepMouseMode = 120 };
        Assert.That(CameraOptions.FovStep(c, mouseMode: false), Is.EqualTo(70));
        Assert.That(CameraOptions.FovStep(c, mouseMode: true), Is.EqualTo(120));
        Assert.That(CameraOptions.Fov(50f, c, mouseMode: true), Is.EqualTo(60f).Within(1e-4f));
        Assert.That(CameraOptions.Fov(50f, new GameOption.Camera(), mouseMode: true), Is.EqualTo(65f).Within(1e-4f), "default mouse step 0x82");
    }

    [Test]
    public void NoFieldFovIsForty() => Assert.That(CameraOptions.NoFieldFov, Is.EqualTo(40f));

    /// <summary>FUN_141bcfc50 scales only a loaded field's fov: with no field data it returns 40 as it is (:5826).</summary>
    [Test]
    public void FieldFovScalesTheFieldsFovAndNotTheNoFieldOne()
    {
        var c = new GameOption.Camera { CameraFovStep = 70 };
        var field = new Ms2.Formats.World.FieldData();
        field.Camera.FovDeg = 50f;
        Assert.That(CameraOptions.FieldFov(field, c, mouseMode: false), Is.EqualTo(35f).Within(1e-4f));
        Assert.That(CameraOptions.FieldFov(null, c, mouseMode: false), Is.EqualTo(40f));
        Assert.That(CameraOptions.FieldFov(null, new GameOption.Camera { CameraFovStep = 130 }, mouseMode: false), Is.EqualTo(40f));
    }

    [TestCase(100, 1f)]
    [TestCase(20, 0.2f)]
    [TestCase(120, 1.2f)]
    public void LooseScaleIsTheSpeedStepOverAHundred(int step, float want) =>
        Assert.That(CameraOptions.LooseScale(new GameOption.Camera { CameraLooseStep = step }), Is.EqualTo(want).Within(1e-6f));

    [Test]
    public void TransparencyUserFlagsFollowTheSwitch()
    {
        Assert.That(CameraOptions.TransparencyUserFlags(new GameOption.Camera { BgTransparency = true }), Is.EqualTo(1));
        Assert.That(CameraOptions.TransparencyUserFlags(new GameOption.Camera { BgTransparency = false }), Is.EqualTo(0));
    }

    [Test]
    public void VibrateStrengthResolvesXmlCompatibilityAndRestoresLastNonZero()
    {
        Assert.That(CameraOptions.ParseVibrateStrength(null, out bool k0), Is.EqualTo(100));
        Assert.That(k0, Is.True);
        Assert.That(CameraOptions.ParseVibrateStrength("0", out bool k1), Is.EqualTo(0));
        Assert.That(k1, Is.True);
        Assert.That(CameraOptions.ParseVibrateStrength("150%", out bool k2), Is.EqualTo(150));
        Assert.That(k2, Is.True);
        Assert.That(CameraOptions.ParseVibrateStrength("200", out bool k3), Is.EqualTo(100));
        Assert.That(k3, Is.False);

        // Off in GameOption.xml -> 0% shown and 0f scale regardless of remembered non-zero strength
        Assert.That(CameraOptions.EffectiveVibrateStrength(false, 100), Is.EqualTo(0));
        Assert.That(CameraOptions.EffectiveVibrateStrength(false, 70), Is.EqualTo(0));
        Assert.That(CameraOptions.VibrateScale(false, 70), Is.EqualTo(0f));

        // On in GameOption.xml -> restores remembered non-zero strength (default 100%)
        Assert.That(CameraOptions.EffectiveVibrateStrength(true, 70), Is.EqualTo(70));
        Assert.That(CameraOptions.VibrateScale(true, 70), Is.EqualTo(0.7f).Within(1e-6f));
        Assert.That(CameraOptions.VibrateScale(true, 100), Is.EqualTo(1f).Within(1e-6f));
        Assert.That(CameraOptions.VibrateScale(true, 150), Is.EqualTo(1.5f).Within(1e-6f));
        Assert.That(CameraOptions.VibrateScale(true, 0), Is.EqualTo(0f));
        Assert.That(CameraOptions.RememberedNonZeroStrength(0), Is.EqualTo(100));
        Assert.That(CameraOptions.RememberedNonZeroStrength(70), Is.EqualTo(70));

        // GameOption.xml keeps only the original vibrateEffect bool attribute (0% -> false, >0% -> true)
        var doc = System.Xml.Linq.XDocument.Parse("<ms2/>");
        new GameOption.Camera { VibrateEffect = false }.Save(doc);
        Assert.That((string)doc.Root.Element("camera")?.Attribute("vibrateEffect"), Is.EqualTo("false"));
        Assert.That(doc.Root.Element("camera")?.Attribute("vibrateStrength"), Is.Null, "strength lives in user://settings.cfg, not GameOption.xml");
    }

    /// <summary>CameraShakeStrength is read on every field load via CameraShakes.SyncOption(): keep an int = -1 sentinel
    /// (no Nullable&lt;int&gt;) and return the compile-time default directly when unset so default field load does not
    /// eagerly JIT ParseCameraShakeStrength / CameraOptions.ParseVibrateStrength.</summary>
    [Test]
    public void CameraShakeStrengthUsesSentinelAndUnsetFastPath()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");
        var src = File.ReadAllText(Path.Combine(dir.FullName, "game", "scripts", "Settings.cs"));
        Assert.That(src, Does.Contain("static int cameraShakeStrength = -1;"), "int -1 sentinel, no Nullable<int>");
        Assert.That(src, Does.Not.Contain("static int? cameraShakeStrength;"));
        int start = src.IndexOf("public static int CameraShakeStrength", StringComparison.Ordinal);
        int end = src.IndexOf("static int ParseCameraShakeStrength", start, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(-1));
        Assert.That(end, Is.GreaterThan(start));
        string body = src.Substring(start, end - start);
        Assert.That(body, Does.Contain("is { Length: > 0 }"), "unset fast path skips ParseCameraShakeStrength on default field load");
        Assert.That(body, Does.Contain("DefaultVibrateStrength"));

        int srcStart = src.IndexOf("public static Source SourceOfCameraShakeStrength()", StringComparison.Ordinal);
        int srcEnd = src.IndexOf("static bool CfgBool", srcStart, StringComparison.Ordinal);
        Assert.That(srcStart, Is.GreaterThan(-1));
        Assert.That(srcEnd, Is.GreaterThan(srcStart));
        string srcBody = src.Substring(srcStart, srcEnd - srcStart);
        int existsIdx = srcBody.IndexOf("System.IO.File.Exists(", StringComparison.Ordinal);
        int cfgIdx = srcBody.IndexOf("new ConfigFile()", StringComparison.Ordinal);
        Assert.That(existsIdx, Is.GreaterThan(-1), "SourceOfCameraShakeStrength skips ConfigFile when res://local.cfg does not exist");
        Assert.That(existsIdx, Is.LessThan(cfgIdx), "File.Exists guard must precede new ConfigFile()");
        Assert.That(srcBody, Does.Not.Contain("FileAccess.FileExists"), "avoid Godot.FileAccess static ctor StringName wrappers on first Options open");
    }
}
