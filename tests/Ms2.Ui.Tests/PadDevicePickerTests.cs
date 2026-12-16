using System;
using System.Collections.Generic;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Active joypad selection and layout kind matching MS2InputService::DetectGamePad (@0x140d8be40,
/// ms2inputservice.cpp:669-712) and multi-device activity switching.</summary>
public class PadDevicePickerTests
{
    [Test]
    public void PicksDeviceOneWhenSlotZeroAbsent()
    {
        var list = new List<PadDevicePicker.DeviceInfo> { new(1, "PS5 Controller", true) };
        var p = new PadDevicePicker(() => list);
        Assert.That(p.ActiveDevice, Is.EqualTo(1));
        Assert.That(p.Connected, Is.True);
        Assert.That(p.HasRealPad, Is.True);
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.Dual));
        Assert.That(p.DetectedKind(true, true), Is.EqualTo(PadKinds.Dual));
    }

    [Test]
    public void PrefersKnownGamepadOverUnknownVirtualSlotZero()
    {
        var list = new List<PadDevicePicker.DeviceInfo>
        {
            new(0, "Virtual Accelerometer", false),
            new(1, "DualSense Wireless Controller", true),
        };
        var p = new PadDevicePicker(() => list);
        Assert.That(p.ActiveDevice, Is.EqualTo(1));
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.Dual));
    }

    [Test]
    public void PrefersXInputFirstAndFallsBackOnDisconnect()
    {
        var list = new List<PadDevicePicker.DeviceInfo>
        {
            new(0, "PS4 Controller", true),
            new(1, "Xbox Series X Controller", true),
        };
        var p = new PadDevicePicker(() => list);
        Assert.That(p.ActiveDevice, Is.EqualTo(1));
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.XInput));

        // Disconnect device 1 -> falls back to device 0 with Dual layout
        list.RemoveAt(1);
        p.OnConnection(1, false);
        Assert.That(p.ActiveDevice, Is.EqualTo(0));
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.Dual));
        Assert.That(p.DetectedKind(true, true), Is.EqualTo(PadKinds.Dual));

        // Disconnect last pad -> disconnected, DetectedKind returns None
        list.Clear();
        p.OnConnection(0, false);
        Assert.That(p.ActiveDevice, Is.EqualTo(-1));
        Assert.That(p.Connected, Is.False);
        Assert.That(p.HasRealPad, Is.False);
        Assert.That(p.DetectedKind(true, true), Is.EqualTo(PadKinds.None));
    }

    [Test]
    public void ActivitySwitchesActiveDeviceAndUpdatesKind()
    {
        var list = new List<PadDevicePicker.DeviceInfo>
        {
            new(0, "Xbox 360 Controller", true),
            new(2, "PS5 Controller", true),
        };
        var p = new PadDevicePicker(() => list);
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((0, PadKinds.XInput)));

        Assert.That(p.OnActivity(0), Is.False, "already active");
        Assert.That(p.OnActivity(2), Is.True, "switched from XInput to Dual");
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((2, PadKinds.Dual)));
        Assert.That(p.DetectedKind(true, true), Is.EqualTo(PadKinds.Dual));

        Assert.That(p.OnActivity(0), Is.True, "switched back to XInput");
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((0, PadKinds.XInput)));
    }

    [Test]
    public void UnknownVirtualDeviceCannotStealActiveKnownPad()
    {
        var list = new List<PadDevicePicker.DeviceInfo>
        {
            new(0, "Virtual Accelerometer", false),
            new(1, "DualSense Wireless Controller", true),
        };
        var p = new PadDevicePicker(() => list);
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((1, PadKinds.Dual)));

        // Axis noise from unknown slot 0 must not steal focus from the known pad
        Assert.That(p.OnActivity(0), Is.False);
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((1, PadKinds.Dual)));

        // Repeated noise from unknown slot 0 also allocates nothing
        long before = GC.GetAllocatedBytesForCurrentThread();
        int changed = 0;
        for (int i = 0; i < 10_000; i++)
            if (p.OnActivity(0)) changed++;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(changed, Is.EqualTo(0));
        Assert.That(bytes, Is.EqualTo(0), $"unknown device activity allocated {bytes} B");
    }

    [Test]
    public void HotPluggingKnownPadUpgradesFromUnknownVirtualSlotZero()
    {
        var list = new List<PadDevicePicker.DeviceInfo>
        {
            new(0, "Virtual Accelerometer", false),
        };
        var p = new PadDevicePicker(() => list);
        Assert.That(p.ActiveDevice, Is.EqualTo(0));

        list.Add(new(1, "DualSense Wireless Controller", true));
        p.OnConnection(1, true);
        Assert.That((p.ActiveDevice, p.LayoutKind), Is.EqualTo((1, PadKinds.Dual)));
    }

    [Test]
    public void RepeatedUnlistedActivityAllocatesNothing()
    {
        var list = new List<PadDevicePicker.DeviceInfo> { new(1, "Xbox Series X Controller", true) };
        int refreshes = 0;
        var p = new PadDevicePicker(() => { refreshes++; return list; });
        _ = p.ActiveDevice;
        int baseRefreshes = refreshes;
        p.OnActivity(99);
        Assert.That(refreshes, Is.EqualTo(baseRefreshes + 1), "first miss refreshes once");

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) p.OnActivity(99);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(refreshes, Is.EqualTo(baseRefreshes + 1), "cached miss must not re-enumerate");
        Assert.That(bytes, Is.EqualTo(0), $"repeated unlisted activity allocated {bytes} B");
    }

    [Test]
    public void SyntheticFallbackAllowsDeviceZeroAndSyntheticDeviceOneSignals()
    {
        var list = new List<PadDevicePicker.DeviceInfo>();
        var p = new PadDevicePicker(() => list);
        Assert.That(p.ActiveDevice, Is.EqualTo(0));
        Assert.That(p.Connected, Is.True);
        Assert.That(p.HasRealPad, Is.False);
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.XInput));
        Assert.That(p.DetectedKind(true, true), Is.EqualTo(PadKinds.None));

        p.OnConnection(0, false);
        Assert.That(p.ActiveDevice, Is.EqualTo(-1));
        Assert.That(p.Connected, Is.False);

        p.OnConnection(1, true);
        Assert.That(p.ActiveDevice, Is.EqualTo(1));
        Assert.That(p.Connected, Is.True);
        Assert.That(p.LayoutKind, Is.EqualTo(PadKinds.XInput));

        p.OnConnection(1, false);
        Assert.That(p.ActiveDevice, Is.EqualTo(-1));
        Assert.That(p.Connected, Is.False);
    }

    [Test]
    public void HotPathAllocatesNothing()
    {
        var list = new List<PadDevicePicker.DeviceInfo> { new(1, "Xbox Series X Controller", true) };
        var p = new PadDevicePicker(() => list);
        _ = p.ActiveDevice;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 10_000; i++)
        {
            p.OnActivity(1);
            sum += p.ActiveDevice + p.LayoutKind + p.DetectedKind(true, true);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(sum, Is.GreaterThan(0));
        Assert.That(bytes, Is.EqualTo(0), $"hot path allocated {bytes} B");
    }
}
