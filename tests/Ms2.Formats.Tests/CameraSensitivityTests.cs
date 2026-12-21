using Ms2.Formats.Options;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The Camera page's mouse and pad camera speed and invert rows (<see cref="CameraSensitivity"/>): the defaults leave
/// the camera as it was, a scale scales, the invert flips only what it names.</summary>
public class CameraSensitivityTests
{
    [Test]
    public void TheDefaultIsExactlyThePlainCamera()
    {
        Assert.That(CameraSensitivity.Scale(CameraSensitivity.DefaultPercent), Is.EqualTo(1f));
        foreach (float rel in new[] { 0f, 1f, -3f, 0.4f, 17.5f })
        {
            Assert.That(CameraSensitivity.MouseDelta(rel, CameraSensitivity.DefaultPercent, false), Is.EqualTo(rel));
            float counted = rel;
            Assert.That(CameraSensitivity.TakeMouse(ref counted, CameraSensitivity.DefaultPercent), Is.EqualTo((int)rel));
            Assert.That(counted, Is.EqualTo(0f), "the count starts over each frame, as before");
        }
        foreach (int wheel in new[] { -2, -1, 0, 1, 3 })
            foreach (int axis in new[] { -1, 0, 1 })
                Assert.That(CameraZoomInput.Push(axis, wheel, 1f / 60),
                    Is.EqualTo(wheel != 0 ? HomeCameraMode.WheelImpulse(wheel) : HomeCameraMode.ZoomImpulse(axis, 1f / 60)));
        Assert.That(CameraSensitivity.HeldZoomScale(true, CameraSensitivity.DefaultPercent), Is.EqualTo(1f));
        for (int id = 0; id < 0x100; id++) Assert.That(CameraSensitivity.PadKey(id, false), Is.EqualTo(id));
    }

    [Test]
    public void AScaleScalesAndALowScaleKeepsTheFraction()
    {
        Assert.That(CameraSensitivity.MouseDelta(10f, 150, false), Is.EqualTo(15f));
        Assert.That(CameraSensitivity.MouseDelta(10f, 50, true), Is.EqualTo(-5f));
        // at 25 % a slow move of 1 px a frame still turns the camera once every 4 frames
        float counted = 0f;
        int turned = 0;
        for (int f = 0; f < 8; f++)
        {
            counted += CameraSensitivity.MouseDelta(1f, 25, false);
            turned += CameraSensitivity.TakeMouse(ref counted, 25);
        }
        Assert.That(turned, Is.EqualTo(2));
        Assert.That(CameraZoomInput.Push(0, 1, 1f / 60, wheelScale: 2f), Is.EqualTo(2 * HomeCameraMode.WheelNotchImpulse).Within(1e-4f));
        Assert.That(CameraZoomInput.Push(1, 0, 1f / 60, wheelScale: 2f, heldScale: 0.5f), Is.EqualTo(0.5f * 2000f / 60).Within(1e-4f));
        Assert.That(CameraSensitivity.HeldZoomScale(true, 200), Is.EqualTo(2f));
        Assert.That(CameraSensitivity.HeldZoomScale(false, 200), Is.EqualTo(1f), "a keyboard zoom keeps its push");
    }

    [Test]
    public void PadInvertSwapsOnlyTheRightStickUpAndDown()
    {
        Assert.That(CameraSensitivity.PadKey(CameraSensitivity.RightStickUp, true), Is.EqualTo(CameraSensitivity.RightStickDown));
        Assert.That(CameraSensitivity.PadKey(CameraSensitivity.RightStickDown, true), Is.EqualTo(CameraSensitivity.RightStickUp));
        Assert.That(CameraSensitivity.PadKey(0xa7, true), Is.EqualTo(0xa7), "right stick left stays");
        Assert.That(CameraSensitivity.PadKey(0x92, true), Is.EqualTo(0x92));
    }

    [Test]
    public void TheStoredPercentParsesWithinItsRange()
    {
        Assert.That(CameraSensitivity.ParsePercent("150", out bool k1), Is.EqualTo(150)); Assert.That(k1);
        Assert.That(CameraSensitivity.ParsePercent("75%", out bool k2), Is.EqualTo(75)); Assert.That(k2);
        Assert.That(CameraSensitivity.ParsePercent("", out bool k3), Is.EqualTo(100)); Assert.That(k3);
        Assert.That(CameraSensitivity.ParsePercent("900", out bool k4), Is.EqualTo(100)); Assert.That(k4, Is.False);
        Assert.That(CameraSensitivity.ParsePercent("fast", out bool k5), Is.EqualTo(100)); Assert.That(k5, Is.False);
        Assert.That(CameraSensitivity.ClampPercent(0), Is.EqualTo(100));
        Assert.That(CameraSensitivity.ClampPercent(10), Is.EqualTo(25));
        Assert.That(CameraSensitivity.ClampPercent(1000), Is.EqualTo(300));
    }
}
