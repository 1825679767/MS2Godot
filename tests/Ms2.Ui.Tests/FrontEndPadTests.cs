using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Front-end gamepad state machine (<see cref="FrontEndPad"/>) and <see cref="ServerListDialogController"/> pad stepping:
/// Xbox and PlayStation Confirm/Cancel/Tab mapping, D-pad &amp; left-stick navigation repeat, cursor mode with South/L3
/// clicks, right-stick wheel, shoulder speed, held-click release on pad pull or mode exit, and 0 B/frame allocation.
/// </summary>
public class FrontEndPadTests
{
    static uint Bits(params int[] keys)
    {
        uint b = 0;
        foreach (int k in keys) b |= PadInput.ButtonBit(k);
        return b;
    }

    [TestCase(PadKinds.XInput)]
    [TestCase(PadKinds.Dual)]
    public void ConfirmCancelAndTabMapToPhysicalSouthEastWestOnBothLayouts(int kind)
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int south = GamePadKeys.KeyOfButton(0, kind);
        int east = GamePadKeys.KeyOfButton(1, kind);
        int west = GamePadKeys.KeyOfButton(2, kind);

        pad.Update(true, Bits(south), 0, 0, 0, 0);
        var s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((true, false, false)), "South confirms");

        pad.Update(true, Bits(east), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((false, true, false)), "East cancels");

        pad.Update(true, Bits(west), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((false, false, true)), "West tabs");

        pad.Update(true, Bits(GamePadKeys.Start), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That(s.Confirm, Is.True, "Start also confirms");
    }

    [Test]
    public void DpadAndLeftStickRepeatNavigationOutsideCursorMode()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();

        // Immediate step on first press
        pad.Update(true, Bits(GamePadKeys.DpadDown), 0, 0, 0, 0);
        var s = fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
        Assert.That((s.NavX, s.NavY), Is.EqualTo((0, 1)));

        // Held through initial delay: no repeat before 0.30 s, then repeats every 0.12 s
        int repeats = 0;
        for (int i = 0; i < 60; i++)
        {
            pad.Update(true, Bits(GamePadKeys.DpadDown), 0, 0, 0, 0);
            repeats += fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY;
        }
        Assert.That(repeats, Is.InRange(5, 7), "1 s held at 60 fps repeats ~6 times after 0.30 s delay");

        // Release and push left stick left: immediate -1 NavX
        pad.Update(true, 0, 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY, Is.EqualTo(0));
        pad.Update(true, 0, -100, 0, 0, 0);
        Assert.That(fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavX, Is.EqualTo(-1));
    }

    [TestCase(PadKinds.XInput)]
    [TestCase(PadKinds.Dual)]
    public void CursorModeMovesScrollsClicksWithSouthAndReleasesOnExitOrPull(int kind)
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int south = GamePadKeys.KeyOfButton(0, kind);
        int east = GamePadKeys.KeyOfButton(1, kind);

        // Select enters cursor mode
        pad.Update(true, Bits(GamePadKeys.Select), 0, 0, 0, 0);
        var s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That(s.Cursor.Toggled && pad.CursorMode, Is.True);

        // Left stick moves cursor (no NavX/NavY), right stick Y scrolls, South presses left mouse, East still cancels
        pad.Update(true, Bits(south, east), 100, -40, 0, -127);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Cursor.Dx, s.Cursor.Dy), Is.EqualTo((25, -10)));
        Assert.That(s.Cursor.Wheel, Is.EqualTo(1));
        Assert.That(s.Cursor.LeftDown, Is.True, "South clicks left mouse in front-end cursor mode");
        Assert.That((s.NavX, s.NavY, s.Confirm, s.Cancel), Is.EqualTo((0, 0, false, true)));
        Assert.That(fe.HasHeldClick, Is.True);

        // Toggling cursor mode off while South is still held emits LeftUp cleanly
        pad.Update(true, Bits(south, GamePadKeys.Select), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That(!pad.CursorMode && s.Cursor.LeftUp && !fe.HasHeldClick, Is.True);

        // Re-enter cursor mode, hold South, pull pad: LeftUp emitted cleanly
        pad.Update(true, 0, 0, 0, 0, 0);
        fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        pad.Update(true, Bits(GamePadKeys.Select), 0, 0, 0, 0);
        fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        pad.Update(true, Bits(south), 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, kind, 0.25f, 0.25f, 1f).Cursor.LeftDown, Is.True);
        pad.Update(false, 0, 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, kind, 0.25f, 0.25f, 1f).Cursor.LeftUp, Is.True, "pulled pad releases South click");
    }

    [Test]
    public void ServerListStepsServersChannelsAndBacksToLogin()
    {
        var list = new ServerList("Live", new List<ServerListChannelEntry>
        {
            new(1, "WorldA", 0, new[] { ("192.0.2.1", (ushort)1000) }, 10, new ushort[] { 1, 2, 3 }),
            new(2, "WorldB", 1, new[] { ("192.0.2.2", (ushort)1000) }, 20, new ushort[] { 1, 4 }),
        });
        int savedCh = 0;
        var ctrl = new ServerListDialogController
        {
            ServerName = "WorldA",
            SavedChannel = 1,
            TableOverride = ServerListTable.Empty,
            SaveChannel = ch => savedCh = ch,
        };
        ctrl.ReceiveServerList(list);
        ctrl.OnLoadComplete();
        ctrl.OnSelectServer("WorldA");

        Assert.That(ctrl.StepChannel(1), Is.True);
        Assert.That((ctrl.Channel, savedCh), Is.EqualTo((2, 2)));
        Assert.That(ctrl.StepChannel(1), Is.True);
        Assert.That(ctrl.Channel, Is.EqualTo(3));
        Assert.That(ctrl.StepChannel(1), Is.False, "clamped at last channel");

        Assert.That(ctrl.StepServer(1), Is.True);
        Assert.That((ctrl.ServerName, ctrl.Channel), Is.EqualTo(("WorldB", 1)));
        Assert.That(ctrl.StepChannel(1), Is.True);
        Assert.That(ctrl.Channel, Is.EqualTo(4));
        Assert.That(ctrl.StepServer(-1), Is.True);
        Assert.That((ctrl.ServerName, ctrl.Channel), Is.EqualTo(("WorldA", 1)));

        Assert.That(ctrl.BackToLogin(), Is.True);
        Assert.That(ctrl.SceneId, Is.EqualTo(ServerListDialogController.SceneLoginId));
    }

    [Test]
    public void FrontEndPadTickAllocatesNothing()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        uint down = Bits(GamePadKeys.DpadDown);
        pad.Update(true, down, 60, -40, 0, -100);
        fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1000; i++)
        {
            pad.Update(true, down, 60, -40, 0, -100);
            var s = fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
            sum += s.NavX + s.NavY + s.Cursor.Dx + s.Cursor.Wheel;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(sum, Is.Not.EqualTo(0));
        Assert.That(bytes, Is.EqualTo(0), "FrontEndPad.Tick must allocate 0 B/frame");
    }
}
