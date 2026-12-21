using System.Collections.Generic;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pad dead zone and rumble strength options (<see cref="PadOptions"/>): the defaults are the values before the options,
/// a wider dead zone reads a small stick push as centred, and the rumble strength scales both motors with 0 starting none.
/// </summary>
[NonParallelizable]   // sets PadInput.DeadZone, which every pad read uses
public class PadOptionsTests
{
    [Test]
    public void TheDefaultsAreTheValuesBeforeTheOptions()
    {
        Assert.That(PadOptions.DeadZoneOf(PadOptions.DeadZoneDefaultPercent), Is.EqualTo(0.2f));
        Assert.That(PadInput.DefaultDeadZone, Is.EqualTo(0.2f));
        Assert.That(PadOptions.RumbleOf(PadOptions.RumbleDefaultPercent), Is.EqualTo(1f));
        Assert.That(new PadRumble().Strength, Is.EqualTo(1f));
        Assert.That(PadOptions.DeadZoneOf(1), Is.EqualTo(0.05f), "clamped to 5 %");
        Assert.That(PadOptions.DeadZoneOf(90), Is.EqualTo(0.5f), "clamped to 50 %");
        Assert.That(PadOptions.RumbleOf(-5), Is.EqualTo(0f));
        Assert.That(PadOptions.RumbleOf(50), Is.EqualTo(0.5f));
    }

    [Test]
    public void TheStoredPercentParsesWithinItsRange()
    {
        Assert.That(PadOptions.ParsePercent("35", 5, 50, 20, out bool k1), Is.EqualTo(35)); Assert.That(k1, Is.True);
        Assert.That(PadOptions.ParsePercent(" 40 %", 5, 50, 20, out bool k2), Is.EqualTo(40)); Assert.That(k2, Is.True);
        Assert.That(PadOptions.ParsePercent("", 5, 50, 20, out bool k3), Is.EqualTo(20)); Assert.That(k3, Is.True);
        Assert.That(PadOptions.ParsePercent("60", 5, 50, 20, out bool k4), Is.EqualTo(20)); Assert.That(k4, Is.False);
        Assert.That(PadOptions.ParsePercent("half", 0, 100, 100, out bool k5), Is.EqualTo(100)); Assert.That(k5, Is.False);
    }

    [Test]
    public void AWiderDeadZoneReadsASmallPushAsCentred()
    {
        try
        {
            Assert.That(PadInput.AxisValue(0.25f), Is.Not.EqualTo(0), "past the default 20 %");
            PadInput.DeadZone = PadOptions.DeadZoneOf(30);
            Assert.That(PadInput.AxisValue(0.25f), Is.EqualTo(0), "inside a 30 % dead zone");
            Assert.That(PadInput.AxisValue(0.35f), Is.EqualTo((int)System.MathF.Round(0.35f * 127f)));
            var p = new PadInput();
            p.SetLeftStickRound(0.2f, 0.15f);   // radius 0.25
            Assert.That(p.LeftStickMoveDir(true, out _, out _), Is.False, "the round move read uses it too");
            PadInput.DeadZone = PadOptions.DeadZoneOf(10);
            Assert.That(PadInput.AxisValue(0.15f), Is.Not.EqualTo(0), "past a 10 % dead zone");
        }
        finally { PadInput.DeadZone = PadInput.DefaultDeadZone; }
    }

    [Test]
    public void TheRumbleStrengthScalesBothMotorsAndZeroStartsNone()
    {
        var starts = new List<(int Dev, float Weak, float Strong, float Dur)>();
        var r = new PadRumble
        {
            FeatureEnabled = true, PadEnabled = true, VibrationEnabled = true, AppActive = true,
            ActiveDevice = () => 0, Clock = () => 1.0,
            StartSink = (d, w, s, dur) => starts.Add((d, w, s, dur)), StopSink = _ => { },
        };
        Assert.That(r.StartRumbleFor(0.5), Is.True);
        Assert.That(starts[^1], Is.EqualTo((0, 1f, 1f, 0.5f)), "full strength: the client's 1.0f, 1.0f");
        r.StopRumble();
        r.Strength = PadOptions.RumbleOf(40);
        Assert.That(r.StartRumbleFor(0.5), Is.True);
        Assert.That(starts[^1], Is.EqualTo((0, 0.4f, 0.4f, 0.5f)));
        r.StopRumble();
        r.Strength = PadOptions.RumbleOf(0);
        Assert.That(r.StartRumbleFor(0.5), Is.False, "0 % is off");
        Assert.That(r.Active || r.Rumbling, Is.False);
        Assert.That(starts, Has.Count.EqualTo(2));
        r.Strength = 1f;
        Assert.That(r.StartRumbleFor(5.0), Is.True);
        r.Strength = 0f;   // the option set to 0 while a rumble runs stops it on the next update
        r.Update(1.1);
        Assert.That(r.Rumbling, Is.False);
    }
}
