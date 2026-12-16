using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Formats.Pack;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Gamepad vibration path and option gating (MS2InputService::StartRumbleFor/StartRumble/StopRumble/UpdateRumble
/// @0x140d8b3e0..@0x140d8c230, ms2inputservice.cpp:460-494, :764-782; Unk_SkillPauseEvent::StartPause
/// stateskill.cpp:258-266, feature 0xc3, GamePadRumbleMultiple).
/// </summary>
[DataFixture]
public class PadRumbleTests
{
    static (PadRumble r, List<(int Dev, float Weak, float Strong, float Dur)> starts, List<int> stops, double[] now, int[] dev) MakeRig()
    {
        var starts = new List<(int, float, float, float)>();
        var stops = new List<int>();
        var now = new[] { 10.0 };
        var dev = new[] { 1 };
        var r = new PadRumble
        {
            FeatureEnabled = true,
            PadEnabled = true,
            VibrationEnabled = true,
            AppActive = true,
            ActiveDevice = () => dev[0],
            Clock = () => now[0],
            StartSink = (d, w, s, dur) => starts.Add((d, w, s, dur)),
            StopSink = d => stops.Add(d),
        };
        return (r, starts, stops, now, dev);
    }

    [Test]
    [GameData]
    public void ReadsGamePadRumbleMultipleFromConstants()
    {
        var packs = TestData.Packs(DataSets.Dir());
        float mult = PadRumble.ReadRumbleMultiple(packs);
        Assert.That(mult, Is.GreaterThan(0f));
        var (r, starts, _, _, _) = MakeRig();
        r.RumbleMultiple = mult;
        Assert.That(r.StartForSkillShake(0.15f), Is.True);
        Assert.That(starts, Has.Count.EqualTo(1));
        Assert.That(starts[0].Dev, Is.EqualTo(1));
        Assert.That(starts[0].Weak, Is.EqualTo(1.0f));
        Assert.That(starts[0].Strong, Is.EqualTo(1.0f));
        Assert.That(starts[0].Dur, Is.EqualTo(0.15f * mult).Within(1e-5f));
    }

    [TestCase(false, true, true, true, 1, 0.2f)]   // feature 0xc3 off
    [TestCase(true, false, true, true, 1, 0.2f)]   // pad off
    [TestCase(true, true, false, true, 1, 0.2f)]   // vibration option off
    [TestCase(true, true, true, false, 1, 0.2f)]   // app unfocused
    [TestCase(true, true, true, true, -1, 0.2f)]   // no connected device
    [TestCase(true, true, true, true, 1, 0f)]      // non-positive shake duration
    public void GatesSuppressRumbleWhenInactive(bool feature, bool pad, bool vib, bool active, int device, float shake)
    {
        var (r, starts, stops, _, dev) = MakeRig();
        r.FeatureEnabled = feature;
        r.PadEnabled = pad;
        r.VibrationEnabled = vib;
        r.AppActive = active;
        dev[0] = device;
        Assert.That(r.StartForSkillShake(shake), Is.False);
        Assert.That(r.Active, Is.False);
        Assert.That(r.Rumbling, Is.False);
        Assert.That(starts, Is.Empty);
        Assert.That(stops, Is.Empty);
    }

    [Test]
    public void StopsOnExpiryFocusLossDisableAndDisconnect()
    {
        // Expiry
        var (r, starts, stops, now, dev) = MakeRig();
        Assert.That(r.StartRumbleFor(0.5), Is.True);
        Assert.That(r.Active && r.Rumbling, Is.True);
        r.Update(10.2);
        Assert.That(stops, Is.Empty, "still within duration");
        r.Update(10.5);
        Assert.That(stops, Is.EqualTo(new[] { 1 }));
        Assert.That(r.Active || r.Rumbling, Is.False);

        // Focus loss
        Assert.That(r.StartRumbleFor(1.0), Is.True);
        r.AppActive = false;
        r.Update(10.6);
        Assert.That(stops, Is.EqualTo(new[] { 1, 1 }));
        Assert.That(r.Rumbling, Is.False);

        // Option turned off
        r.AppActive = true;
        Assert.That(r.StartRumbleFor(1.0), Is.True);
        r.VibrationEnabled = false;
        r.Update(10.7);
        Assert.That(stops, Is.EqualTo(new[] { 1, 1, 1 }));

        // Disconnect
        r.VibrationEnabled = true;
        Assert.That(r.StartRumbleFor(1.0), Is.True);
        dev[0] = -1;
        r.Update(10.8);
        Assert.That(stops, Is.EqualTo(new[] { 1, 1, 1, 1 }));
    }

    [Test]
    public void SwitchingDeviceStopsOldDeviceBeforeStartingNewOne()
    {
        var (r, starts, stops, _, dev) = MakeRig();
        Assert.That(r.StartRumbleFor(1.0), Is.True);
        dev[0] = 2;
        Assert.That(r.StartRumbleFor(0.5), Is.True);
        Assert.That(stops, Is.EqualTo(new[] { 1 }));
        Assert.That(starts.Count, Is.EqualTo(2));
        Assert.That(starts[1].Dev, Is.EqualTo(2));
        Assert.That(r.RumblingDevice, Is.EqualTo(2));
    }

    [Test]
    public void IdleUpdateAndDisabledTriggerAllocateNothing()
    {
        var (r, _, _, _, _) = MakeRig();
        r.Update(10.0);
        r.VibrationEnabled = false;
        r.StartForSkillShake(0.2f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            r.Update(10.0 + i * 0.016);
            r.StartForSkillShake(0.2f);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(bytes, Is.EqualTo(0), $"idle rumble path allocated {bytes} B");
    }

    [Test]
    public void DoubleMaxValueDurationStartsIndefiniteFiniteRumbleUntilStopped()
    {
        var (r, starts, stops, now, _) = MakeRig();
        // UIFishingFloatDialog::OnLoadComplete passes DBL_MAX (uifishingfloatdialog.cpp:136):
        // Godot Input.StartJoyVibration uses 0f for indefinite, never float.PositiveInfinity.
        Assert.That(r.StartRumbleFor(double.MaxValue), Is.True);
        Assert.That(starts, Has.Count.EqualTo(1));
        Assert.That(float.IsFinite(starts[0].Dur), Is.True, "duration passed to StartJoyVibration must be finite");
        Assert.That(starts[0].Dur, Is.EqualTo(0f), "DBL_MAX maps to Godot's 0f indefinite sentinel");

        r.Update(now[0] + 3600.0);
        Assert.That(r.Active && r.Rumbling, Is.True, "indefinite rumble stays active until StopRumble");
        Assert.That(stops, Is.Empty);

        r.StopRumble();
        Assert.That(stops, Is.EqualTo(new[] { 1 }));
        Assert.That(r.Active || r.Rumbling, Is.False);
    }

    [Test]
    [GameData]
    public void FishingFloatDialogStartsAndStopsRumbleOnLoadAndClose()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var src = TestData.Movies(packs);
        var started = new List<double>();
        int stopped = 0;
        var c = new Ms2.Ui.Hud.FishingFloatDialogController
        {
            ActionKeyName = (_, _) => "Space",
            StartRumble = s => started.Add(s),
            StopRumble = () => stopped++,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var host = new UiHost(p, c, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(started, Is.EqualTo(new[] { double.MaxValue }), "UIFishingFloatDialog::OnLoadComplete calls StartRumbleFor(DBL_MAX)");
        c.Close();
        Assert.That(stopped, Is.EqualTo(1), "UIFishingFloatDialog::vfunc_67 calls StopRumble");
    }

    [Test]
    public void PadPollAndCallSitesWireGodotJoyVibrationApi()
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var poll = File.ReadAllText(Path.Combine(root, "game", "scripts", "movement", "PadPoll.cs"));
        Assert.That(poll, Does.Contain("Input.StartJoyVibration"));
        Assert.That(poll, Does.Contain("Input.StopJoyVibration"));
        Assert.That(poll, Does.Contain("picker.HasRealPad"), "activeDeviceFn must not rumble synthetic fallback device 0");
        var shakes = File.ReadAllText(Path.Combine(root, "game", "net", "CameraShakes.cs"));
        Assert.That(shakes, Does.Contain("StartSkillShakeRumble"), "CVibrateEffect::vfunc_3 starts rumble for part duration");
        Assert.That(shakes, Does.Not.Contain("STILL-OPEN"), "rumble STILL-OPEN note removed once wired");
        var fishing = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Fishing.cs"));
        Assert.That(fishing, Does.Contain("StartRumbleFor"));
        Assert.That(fishing, Does.Contain("StopRumble"));
    }
}
