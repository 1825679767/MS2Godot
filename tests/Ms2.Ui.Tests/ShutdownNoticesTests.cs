using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The server's closing (CClientPlatformNexonKorea @0x140c78260 and @0x140c77e80): the packet's forms, the goodbye with
/// its box, and the notices 30, 15 and 5 minutes before the time.</summary>
public class ShutdownNoticesTests
{
    static readonly long T = new DateTimeOffset(2026, 1, 2, 7, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    sealed class Rig
    {
        public readonly ShutdownNotices Shutdown;
        public readonly List<(string Text, int Type)> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public int Quits;
        public long Now;
        uint tick = 5000;

        public Rig(bool hud = true)
        {
            Shutdown = new ShutdownNotices { ServerNow = () => Now, Common = id => id == 0x9a5 ? "closes at {0}" : "s" + id.ToString("x"), ShowBox = Boxes.Add, SendQuit = () => Quits++ };
            if (hud) Attach();
        }

        public void Attach() => Shutdown.Notice = (t, k) => Notices.Add((t, k));
        public void Second(long now) { Now = now; Shutdown.Tick(tick += 1000); }
        /// <summary>A second at a time over a stretch before the closing.</summary>
        public void Run(int from, int to) { for (int left = from; left >= to; left--) Second(T - left); }
    }

    static ShutdownNoticePacket Packet(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return ShutdownNoticePacket.Read(new ByteReader(w.ToArray()));
    }

    [Test]
    public void ThePacketsForms()
    {
        Assert.That(Packet(w => { w.WriteByte(0); w.WriteByte(0); w.WriteLong(T); }), Is.EqualTo(new ShutdownNoticePacket.ClosingTime(T)));
        Assert.That(Packet(w => { w.WriteByte(0); w.WriteByte(1); w.WriteUnicodeString("bye"); }), Is.EqualTo(new ShutdownNoticePacket.Quit("bye", 0x219)));
        Assert.That(Packet(w => { w.WriteByte(1); w.WriteByte(1); w.WriteUnicodeString("bye"); }), Is.EqualTo(new ShutdownNoticePacket.Quit("bye", 0x8c6)));
        Assert.That(Packet(w => { w.WriteByte(1); w.WriteByte(0); w.WriteUnicodeString("soon"); }), Is.EqualTo(new ShutdownNoticePacket.Notice("soon")));
        Assert.That(Packet(w => { w.WriteByte(0); w.WriteByte(2); }), Is.EqualTo(new ShutdownNoticePacket.Other(0, 2)));
        Assert.That(Packet(w => w.WriteByte(2)), Is.EqualTo(new ShutdownNoticePacket.Other(2, 0)));
        var quit = new ByteWriter();
        new ShutdownQuit().Write(quit);
        Assert.That(quit.ToArray(), Is.EqualTo(new byte[] { 2, 2 }));
        Assert.That(ProtocolProfile.Kms2525.Is(0xAF, Inbound.ShutdownNotice), Is.True);
    }

    [Test]
    public void ANoticeAtThirtyFifteenAndFiveMinutesEachOnce()
    {
        var r = new Rig();
        r.Shutdown.Apply(new ShutdownNoticePacket.ClosingTime(T));
        r.Run(1810, 1801); Assert.That(r.Notices, Is.Empty);
        r.Run(1800, 901); Assert.That(r.Notices, Is.EqualTo(new[] { ("closes at 7", 1) }));
        r.Run(900, 301); Assert.That(r.Notices, Has.Count.EqualTo(2));
        r.Run(300, -10); Assert.That(r.Notices, Has.Count.EqualTo(3));
        r.Shutdown.Apply(new ShutdownNoticePacket.ClosingTime(T));
        r.Run(1800, 1700); Assert.That(r.Notices, Has.Count.EqualTo(3), "once in a client run");
    }

    [Test]
    public void NoNoticeBetweenTheWindowsOrWithoutATime()
    {
        var r = new Rig();
        r.Run(1800, 1700);
        r.Shutdown.Apply(new ShutdownNoticePacket.ClosingTime(T));
        r.Run(1740, 901); r.Run(840, 301); r.Run(240, 0);
        r.Shutdown.Apply(new ShutdownNoticePacket.ClosingTime(0));   // the closing is called off
        r.Run(300, 250);
        Assert.That(r.Notices, Is.Empty);
    }

    [Test]
    public void TheGoodbyeQuitsAndShowsTheExitBoxAgainAfterALoad()
    {
        var r = new Rig();
        r.Shutdown.FieldLoaded();
        Assert.That(r.Boxes, Is.Empty);
        r.Shutdown.Apply(new ShutdownNoticePacket.Quit("bye", 0x8c6));
        Assert.That((r.Quits, r.Shutdown.Closing, r.Boxes.Count), Is.EqualTo((1, true, 1)));
        Assert.That((r.Boxes[0].Msg, r.Boxes[0].Title, r.Boxes[0].Extra, r.Boxes[0].Type), Is.EqualTo(("bye", "s8c6", "maintenanceExit", 0)));
        r.Shutdown.FieldLoaded();
        Assert.That((r.Quits, r.Boxes.Count, r.Boxes[1].Msg, r.Boxes[1].Title), Is.EqualTo((1, 2, "bye", "s219")));
        r.Shutdown.LeaveGame();
        r.Shutdown.FieldLoaded();
        Assert.That((r.Shutdown.Closing, r.Boxes.Count), Is.EqualTo((false, 2)));
    }

    [Test]
    public void ANoticeBeforeTheHudWaitsForIt()
    {
        var r = new Rig(hud: false);
        r.Shutdown.Apply(new ShutdownNoticePacket.Notice("soon"));
        r.Shutdown.ShowHeld();
        r.Attach();
        r.Shutdown.ShowHeld();
        r.Shutdown.ShowHeld();
        r.Shutdown.Apply(new ShutdownNoticePacket.Notice("now"));
        Assert.That(r.Notices, Is.EqualTo(new[] { ("soon", 3), ("now", 3) }));
    }
}
