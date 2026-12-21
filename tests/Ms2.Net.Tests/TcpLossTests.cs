using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The packet loss the frame rate dialog shows (ours): the OS's retransmit counters over a 10 s window.</summary>
public class TcpLossTests {
    [Test] public void NoSampleOrOneSampleGivesNoValue() {
        var w = new LossWindow();
        Assert.That(w.Tenths, Is.EqualTo(-1));
        w.Add(0, 100, 0);
        Assert.That(w.Tenths, Is.EqualTo(-1), "a share needs two readings");
    }

    [Test] public void NothingSentGivesNoValueNotZero() {
        var w = new LossWindow();
        w.Add(0, 500, 5); w.Add(1000, 500, 5);
        Assert.That(w.Tenths, Is.EqualTo(-1), "an idle link has no loss share to show");
    }

    [Test] public void TheShareIsResentOverSentInTenthsOfAPercent() {
        var w = new LossWindow();
        w.Add(0, 1000, 0);
        w.Add(1000, 2000, 3);                   // 3 of 1000 sent again
        Assert.That(w.Tenths, Is.EqualTo(3));
        w.Add(2000, 3000, 3);                   // the window now holds 3 of 2000
        Assert.That(w.Tenths, Is.EqualTo(2), "1.5 rounds to 2");
        var clean = new LossWindow();
        clean.Add(0, 10, 0); clean.Add(1000, 900, 0);
        Assert.That(clean.Tenths, Is.EqualTo(0), "clean is 0, which shows 0.0%");
    }

    [Test] public void OldSamplesLeaveTheWindowButOneBaselineStays() {
        var w = new LossWindow();
        w.Add(0, 0, 0);
        w.Add(1000, 1000, 100);                 // a bad second: 10%
        Assert.That(w.Tenths, Is.EqualTo(100));
        for (int s = 2; s <= 15; s++) w.Add(s * 1000L, (ulong)s * 1000UL, 100);   // clean after that
        Assert.That(w.Tenths, Is.EqualTo(0), "the bad second is more than 10 s old");
        Assert.That(w.Count, Is.LessThanOrEqualTo(12));
    }

    [Test] public void AnIdleWindowKeepsTheLastShareUntilSomethingIsSent() {
        var w = new LossWindow();
        w.Add(0, 0, 0);
        w.Add(1000, 1000, 10);                  // 1%
        Assert.That(w.Tenths, Is.EqualTo(10));
        for (int s = 2; s <= 15; s++) w.Add(s * 1000L, 1000, 10);   // idle: the sending second leaves the window
        Assert.That(w.Tenths, Is.EqualTo(10), "nothing sent since: the last share stays (no flicker back to the client's line)");
        w.Add(16_000, 2000, 10);                // sending again, clean
        Assert.That(w.Tenths, Is.EqualTo(0));
        w.Add(17_000, 100, 0);                  // a new connection still clears it
        Assert.That(w.Tenths, Is.EqualTo(-1));
    }

    /// <summary>A Windows without SIO_TCP_INFO answers once with "not supported" or "invalid argument": that is kept, the system
    /// counts as unsupported (no timer, the option row locked), while an error of one socket (a reset) changes nothing.</summary>
    [Test] public void AMissingWindowsCallIsKeptAndTurnsTheSystemUnsupported() {
        TcpInfoReader.ClearWindowsCheck();
        try {
            Assert.That(TcpInfoReader.SupportedOn(linux: false, windows: true), Is.True);
            Assert.That(TcpInfoReader.NoteWindowsError(SocketError.ConnectionReset), Is.False, "one socket's error");
            Assert.That(TcpInfoReader.SupportedOn(linux: false, windows: true), Is.True);
            Assert.That(TcpInfoReader.NoteWindowsError(SocketError.OperationNotSupported), Is.True);
            Assert.That(TcpInfoReader.SupportedOn(linux: false, windows: true), Is.False, "no SIO_TCP_INFO: nothing to read, stop asking");
            Assert.That(TcpInfoReader.NoteWindowsError(SocketError.ConnectionReset), Is.True, "kept");
            Assert.That(TcpInfoReader.SupportedOn(linux: true, windows: false), Is.True, "Linux reads TCP_INFO either way");
            Assert.That(TcpInfoReader.SupportedOn(linux: false, windows: false), Is.False, "macOS, Android");
            TcpInfoReader.ClearWindowsCheck();
            Assert.That(TcpInfoReader.NoteWindowsError(SocketError.InvalidArgument), Is.True, "an old Windows answers WSAEINVAL");
        } finally { TcpInfoReader.ClearWindowsCheck(); }
    }

    [Test] public void ACounterThatWrapsIsContinuous() {
        var w = new LossWindow(32, 32);
        w.Add(0, 0xFFFFFF00u, 0xFFFFFFFEu);
        w.Add(1000, 0x00000300u, 0x00000001u);   // both wrapped: 0x400 sent, 3 resent
        Assert.That(w.Tenths, Is.EqualTo(3), "3 of 1024 is 0.29%");
    }

    [Test] public void AReconnectStartsTheWindowAgain() {
        var w = new LossWindow();
        w.Add(0, 1_000_000, 50_000);
        w.Add(1000, 2_000_000, 100_000);
        Assert.That(w.Tenths, Is.EqualTo(50));
        w.Add(2000, 200, 0);                    // a new socket: its counters start near zero
        Assert.That(w.Tenths, Is.EqualTo(-1), "one sample after the reset: no value, and no huge wrapped delta");
        w.Add(3000, 1200, 1);
        Assert.That(w.Tenths, Is.EqualTo(1));
    }

    [Test] public void TheClockGoingBackStartsAgain() {
        var w = new LossWindow();
        w.Add(5000, 100, 0); w.Add(6000, 200, 1);
        w.Add(10, 300, 1);
        Assert.That(w.Tenths, Is.EqualTo(-1));
    }

    [Test] public void AllRetransmittedIsCappedAtAHundredPercent() {
        var w = new LossWindow();
        w.Add(0, 0, 0); w.Add(1000, 10, 40);
        Assert.That(w.Tenths, Is.EqualTo(1000));
    }

    [Test] public void WindowsBytesAre64BitAndRetransmitted32() {
        var w = new LossWindow(64, 32);
        w.Add(0, 10_000_000_000UL, 0);
        w.Add(1000, 10_000_100_000UL, 10);
        Assert.That(w.Tenths, Is.EqualTo(0), "10 of 100000 is 0.01%");
        w.Add(2000, 10_000_200_000UL, 210);
        Assert.That(w.Tenths, Is.EqualTo(1), "220 of 200000 is 0.11%");
    }

    [Test] public void LinuxTcpInfoIsReadAtItsOffsets() {
        var b = new byte[232];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(100), 7);          // tcpi_total_retrans
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(136), 900);        // tcpi_segs_out
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(156), 400);        // tcpi_data_segs_out
        Assert.That(TcpInfoReader.ParseLinux(b, out var total, out var retrans), Is.True);
        Assert.That((total, retrans), Is.EqualTo((400UL, 7UL)), "data segments are the denominator when the kernel has them");
        Assert.That(TcpInfoReader.ParseLinux(b.AsSpan(0, 140), out total, out retrans), Is.True, "a 4.2 kernel stops after segs_out");
        Assert.That((total, retrans), Is.EqualTo((900UL, 7UL)));
        Assert.That(TcpInfoReader.ParseLinux(b.AsSpan(0, 104), out _, out _), Is.False, "too short: no reading, no throw");
        Assert.That(TcpInfoReader.ParseLinux(ReadOnlySpan<byte>.Empty, out _, out _), Is.False);
    }

    [Test] public void WindowsTcpInfoIsReadAtItsOffsets() {
        var b = new byte[72];
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(48), 123_456_789_012UL);   // BytesOut
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(68), 4321);                // BytesRetrans
        Assert.That(TcpInfoReader.ParseWindows(b, out var total, out var retrans), Is.True);
        Assert.That((total, retrans), Is.EqualTo((123_456_789_012UL, 4321UL)));
        Assert.That(TcpInfoReader.ParseWindows(b.AsSpan(0, 60), out _, out _), Is.False, "an older TCP_INFO_v0 shorter than the offsets: nothing");
    }

    /// <summary>A real loopback connection: the kernel answers TCP_INFO, the counters grow with what is sent, and the monitor gives a clean 0 (loopback loses nothing).</summary>
    [Test] public void ALocalSocketIsReadWithoutThrowing() {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("TCP_INFO is Linux; Windows reads SIO_TCP_INFO (not tested here)");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient { NoDelay = true };
        client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var server = listener.AcceptTcpClient();
        var drain = Task.Run(() => { var b = new byte[4096]; try { while (server.GetStream().Read(b) > 0) { } } catch { } });   // an unread peer would hold the data in the send buffer

        var reader = new TcpInfoReader();
        Assert.That(reader.TryRead(client.Client, out var total0, out var retrans0), Is.True);
        var chunk = new byte[1000];
        for (int i = 0; i < 50; i++) client.GetStream().Write(chunk);
        Thread.Sleep(200);
        Assert.That(reader.TryRead(client.Client, out var total1, out var retrans1), Is.True);
        Assert.That(total1, Is.GreaterThan(total0), "what was sent shows in the denominator");
        Assert.That(retrans1, Is.EqualTo(retrans0), "nothing is lost on loopback");

        var monitor = new TcpLossMonitor(() => client.Client, useTimer: false) { Sampling = true };
        try {
            monitor.SampleNow(client.Client, 1000);
            for (int i = 0; i < 50; i++) client.GetStream().Write(chunk);
            Thread.Sleep(200);
            monitor.SampleNow(client.Client, 2000);
            Assert.That(monitor.Tenths, Is.EqualTo(0));
            monitor.Sampling = false;
            Assert.That(monitor.Tenths, Is.EqualTo(-1), "switched off: nothing to show");
        } finally { monitor.Dispose(); }
    }

    [Test] public void AClosedOrMissingSocketIsNoReadingNotAnError() {
        var reader = new TcpInfoReader();
        Assert.That(reader.TryRead(null, out _, out _), Is.False);
        using var never = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Assert.That(reader.TryRead(never, out _, out _), Is.False, "not connected");
        var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closed.Dispose();
        Assert.That(reader.TryRead(closed, out _, out _), Is.False, "disposed");

        var monitor = new TcpLossMonitor(() => null, useTimer: false) { Sampling = true };
        monitor.SampleNow(null, 1000);
        Assert.That(monitor.Tenths, Is.EqualTo(-1));
        monitor.Dispose();
    }

    [Test] public void AReconnectResetsTheMonitor() {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("TCP_INFO is Linux");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var a = new TcpClient(); a.Connect(IPAddress.Loopback, port);
        using var sa = listener.AcceptTcpClient();
        var m = new TcpLossMonitor(() => a.Client, useTimer: false) { Sampling = true };
        var chunk = new byte[1000];
        m.SampleNow(a.Client, 1000);
        for (int i = 0; i < 20; i++) a.GetStream().Write(chunk);
        m.SampleNow(a.Client, 2000);
        Assert.That(m.Tenths, Is.EqualTo(0));
        m.Reset();
        Assert.That(m.Tenths, Is.EqualTo(-1), "a new connection shows nothing until it has two readings");
        m.Dispose();
    }

    /// <summary>TcpTransport.Attach (every connect: login, world, game, a reconnect) starts the loss again: the last socket's share never shows for the new one.</summary>
    [Test] public async Task ConnectingTheTransportResetsTheLoss() {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("TCP_INFO is Linux");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var before = new TcpClient(); before.Connect(IPAddress.Loopback, port);
        using var sb = listener.AcceptTcpClient();
        using var t = new TcpTransport(lossTimer: false);
        t.Loss.Sampling = true;
        var chunk = new byte[1000];
        t.Loss.SampleNow(before.Client, 1000);
        for (int i = 0; i < 20; i++) before.GetStream().Write(chunk);
        t.Loss.SampleNow(before.Client, 2000);
        Assert.That(t.Loss.Tenths, Is.EqualTo(0), "the earlier socket's share shows");
        await t.ConnectAsync("127.0.0.1", port);
        using var sa = listener.AcceptTcpClient();
        Assert.That(t.Loss.Tenths, Is.EqualTo(-1), "a new socket shows nothing until it has two readings");
    }

    /// <summary>The real 1 s timer: on a loopback link that keeps sending, a value (0) shows after about two ticks, and stops with Sampling off.</summary>
    [Test] public void TheTimerFillsTheWindowOnItsOwn() {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("TCP_INFO is Linux");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient(); client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var server = listener.AcceptTcpClient();
        var drain = Task.Run(() => { var b = new byte[4096]; try { while (server.GetStream().Read(b) > 0) { } } catch { } });
        var m = new TcpLossMonitor(() => client.Client) { Sampling = true };
        var chunk = new byte[1000];
        var end = DateTime.UtcNow.AddSeconds(6);
        while (m.Tenths < 0 && DateTime.UtcNow < end) { client.GetStream().Write(chunk); Thread.Sleep(50); }
        Assert.That(m.Tenths, Is.EqualTo(0));
        m.Sampling = false;
        Assert.That(m.Tenths, Is.EqualTo(-1));
        m.Dispose();
    }
}
