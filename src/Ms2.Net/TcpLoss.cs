using System.Buffers.Binary;
using System.Net.Sockets;

namespace Ms2.Net;

/// <summary>
/// Share of retransmitted traffic over a sliding window, from the cumulative counters the OS keeps per TCP connection
/// (ours, not the original client's: TCP hides loss from the application, so it is read from the socket's own statistics).
/// A fixed ring of samples, no allocation. <see cref="Add"/> takes one reading of (all sent, retransmitted) and the time;
/// <see cref="Tenths"/> is the retransmitted share of what was sent between the oldest and the newest sample kept, in tenths
/// of a percent, or -1 while there is nothing to say yet (fewer than two samples since the start or a new connection). A window
/// in which nothing was sent keeps the last share shown until a later sample has sent something (an idle link does not flicker
/// between the line with and without the loss).
/// A counter that went backwards by more than half its range is a new connection, not a wrap: the window starts again.
/// </summary>
public sealed class LossWindow
{
    /// <summary>The span the percentage covers: samples older than this (but the one just beyond, the baseline) are dropped.</summary>
    public const long WindowMs = 10_000;
    const int Capacity = 16;

    readonly long[] time = new long[Capacity];
    readonly ulong[] total = new ulong[Capacity], retrans = new ulong[Capacity];
    readonly ulong totalMask, retransMask;
    int first, count;
    int shown = -1;

    /// <param name="totalBits">Width of the "all sent" counter (32 for a Linux segment count, 64 for a Windows byte count).</param>
    /// <param name="retransBits">Width of the "retransmitted" counter.</param>
    public LossWindow(int totalBits = 32, int retransBits = 32)
    {
        totalMask = Mask(totalBits); retransMask = Mask(retransBits);
    }

    static ulong Mask(int bits) => bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;

    /// <summary>Counter widths this window was made for.</summary>
    public int TotalBitsOf => totalMask == ulong.MaxValue ? 64 : System.Numerics.BitOperations.PopCount(totalMask);
    public int RetransBitsOf => retransMask == ulong.MaxValue ? 64 : System.Numerics.BitOperations.PopCount(retransMask);

    /// <summary>Samples now in the window.</summary>
    public int Count => count;

    /// <summary>Forgets every sample (a new connection).</summary>
    public void Clear() { first = 0; count = 0; shown = -1; }

    int At(int i) => (first + i) % Capacity;

    /// <summary>Adds one reading taken at <paramref name="nowMs"/> (a monotonic clock, milliseconds).</summary>
    public void Add(long nowMs, ulong totalSent, ulong retransmitted)
    {
        totalSent &= totalMask; retransmitted &= retransMask;
        if (count > 0)
        {
            int n = At(count - 1);
            if (nowMs < time[n]) { Clear(); }                                   // the clock went back: start again
            else if (Delta(totalSent, total[n], totalMask) > totalMask / 2
                  || Delta(retransmitted, retrans[n], retransMask) > retransMask / 2) Clear();   // counters went back: another connection
        }
        if (count == Capacity) { first = (first + 1) % Capacity; count--; }
        int at = At(count++);
        time[at] = nowMs; total[at] = totalSent; retrans[at] = retransmitted;
        // keep one baseline at or beyond the window: drop the oldest while the next one is already old enough
        while (count > 2 && nowMs - time[At(1)] >= WindowMs) { first = (first + 1) % Capacity; count--; }
        int share = Share();
        if (share >= 0 || count < 2) shown = share;                      // nothing sent in the window: the last share stays
    }

    static ulong Delta(ulong now, ulong before, ulong mask) => (now - before) & mask;

    /// <summary>The retransmitted share in tenths of a percent (0..1000), or -1 for no value. While nothing was sent in the window
    /// it is the last share shown since the window started.</summary>
    public int Tenths => shown;

    int Share()
    {
        if (count < 2) return -1;
        int o = At(0), n = At(count - 1);
        ulong sent = Delta(total[n], total[o], totalMask);
        if (sent == 0) return -1;
        ulong lost = Delta(retrans[n], retrans[o], retransMask);
        if (lost >= sent) return 1000;
        return (int)((lost * 1000 + sent / 2) / sent);
    }
}

/// <summary>
/// Reads a TCP socket's cumulative sent and retransmitted counters from the OS. Linux: TCP_INFO (kernel 4.2+ for the segment
/// counts: <c>tcpi_total_retrans</c> at 100, <c>tcpi_segs_out</c> at 136, and with kernel 4.6+ <c>tcpi_data_segs_out</c> at 156,
/// which is used instead as it leaves the pure ACKs out). Windows 10 1703+: SIO_TCP_INFO, TCP_INFO_v0 (<c>BytesOut</c> at 48,
/// <c>BytesRetrans</c> at 68). Other systems and a failed call give no reading. Buffers are made once; a read allocates nothing.
/// A Windows that does not know SIO_TCP_INFO (before 10 1703, Server 2016, Wine) answers with an error once; that is kept, so
/// the call (and its exception) is not repeated each second and <see cref="Supported"/> turns false.
/// </summary>
public sealed class TcpInfoReader
{
    const int LinuxTotalRetransOffset = 100, LinuxSegsOutOffset = 136, LinuxDataSegsOutOffset = 156;
    const int WinBytesOutOffset = 48, WinBytesRetransOffset = 68, WinInfoSize = 72;
    const int SolTcp = 6, TcpInfoOption = 11;                          // IPPROTO_TCP, TCP_INFO
    const int SioTcpInfo = unchecked((int)0xD8000027);                 // _WSAIORW(IOC_VENDOR, 39)

    readonly byte[] buffer = new byte[256];
    readonly byte[] request = new byte[4];                             // TCP_INFO_v0: version 0

    static volatile bool windowsCallMissing;

    /// <summary>This system can be asked (Linux, Windows that knows SIO_TCP_INFO); false means no loss text at all.</summary>
    public static bool Supported => SupportedOn(OperatingSystem.IsLinux(), OperatingSystem.IsWindows());

    /// <summary><see cref="Supported"/> for the given system (tests).</summary>
    public static bool SupportedOn(bool linux, bool windows) => linux || (windows && !windowsCallMissing);

    /// <summary>A SIO_TCP_INFO call failed with <paramref name="code"/>: true when that means the system has no such call
    /// (kept from then on), false for an error of this one socket.</summary>
    public static bool NoteWindowsError(SocketError code)
    {
        if (code is SocketError.OperationNotSupported or SocketError.InvalidArgument or SocketError.ProtocolOption) windowsCallMissing = true;
        return windowsCallMissing;
    }

    /// <summary>Forgets a missing SIO_TCP_INFO (tests).</summary>
    public static void ClearWindowsCheck() => windowsCallMissing = false;

    /// <summary>Counter widths of the last successful read, for <see cref="LossWindow"/>.</summary>
    public int TotalBits { get; private set; } = 32;
    public int RetransBits { get; private set; } = 32;

    /// <summary>Reads the counters; false when the system gives none (an error is never thrown for a closed socket or an old kernel).</summary>
    public bool TryRead(Socket socket, out ulong total, out ulong retrans)
    {
        total = retrans = 0;
        if (socket == null || !socket.Connected) return false;
        try
        {
            if (OperatingSystem.IsLinux())
            {
                int len = socket.GetRawSocketOption(SolTcp, TcpInfoOption, buffer);
                if (!ParseLinux(buffer.AsSpan(0, len), out total, out retrans)) return false;
                TotalBits = 32; RetransBits = 32;
                return true;
            }
            if (OperatingSystem.IsWindows() && !windowsCallMissing)
            {
                int len = socket.IOControl(SioTcpInfo, request, buffer);
                if (!ParseWindows(buffer.AsSpan(0, len), out total, out retrans)) return false;
                TotalBits = 64; RetransBits = 32;
                return true;
            }
        }
        catch (ObjectDisposedException) { }
        catch (SocketException e) when (OperatingSystem.IsWindows()) { NoteWindowsError(e.SocketErrorCode); }
        catch (SocketException) { }
        catch (PlatformNotSupportedException) { }
        return false;
    }

    /// <summary>The Linux struct tcp_info as <c>getsockopt</c> returned it (<paramref name="info"/> is the bytes written, which are
    /// fewer on an older kernel): false when it does not reach the counters.</summary>
    public static bool ParseLinux(ReadOnlySpan<byte> info, out ulong total, out ulong retrans)
    {
        total = retrans = 0;
        if (info.Length < LinuxSegsOutOffset + 4) return false;           // before kernel 4.2: no segment counter
        retrans = BinaryPrimitives.ReadUInt32LittleEndian(info.Slice(LinuxTotalRetransOffset));
        total = info.Length >= LinuxDataSegsOutOffset + 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(info.Slice(LinuxDataSegsOutOffset))
            : BinaryPrimitives.ReadUInt32LittleEndian(info.Slice(LinuxSegsOutOffset));
        return true;
    }

    /// <summary>The Windows TCP_INFO_v0 block SIO_TCP_INFO returned.</summary>
    public static bool ParseWindows(ReadOnlySpan<byte> info, out ulong total, out ulong retrans)
    {
        total = retrans = 0;
        if (info.Length < WinInfoSize) return false;
        total = BinaryPrimitives.ReadUInt64LittleEndian(info.Slice(WinBytesOutOffset));
        retrans = BinaryPrimitives.ReadUInt32LittleEndian(info.Slice(WinBytesRetransOffset));
        return true;
    }
}

/// <summary>
/// The packet loss the frame rate dialog shows: a 1 s timer (only while <see cref="Sampling"/> is on) reads the socket's counters
/// into a 10 s <see cref="LossWindow"/> on a pool thread, so the frame path only reads <see cref="Tenths"/>. Nothing is read
/// for an unsupported system or a failed call (the value stays -1), and no exception is thrown per tick.
/// </summary>
public sealed class TcpLossMonitor : IDisposable
{
    readonly Func<Socket> socketOf;
    readonly TcpInfoReader reader = new();
    readonly object gate = new();
    LossWindow window = new();
    Timer timer;
    volatile bool sampling;
    bool disposed;
    int tenths = -1;

    readonly bool useTimer;

    /// <param name="useTimer">false: no 1 s timer, the caller feeds <see cref="SampleNow"/> (tests).</param>
    public TcpLossMonitor(Func<Socket> socketOf, bool useTimer = true) { this.socketOf = socketOf; this.useTimer = useTimer; }

    /// <summary>The retransmitted share in tenths of a percent, or -1 for no value (not sampling, too soon, nothing sent, unsupported).</summary>
    public int Tenths => Volatile.Read(ref tenths);

    /// <summary>The timer runs and the window fills. Turning it off drops the window, so the next start begins fresh.</summary>
    public bool Sampling
    {
        get => sampling;
        set
        {
            if (sampling == value) return;   // the frame path sets it each frame: no lock when nothing changes
            lock (gate)
            {
                if (sampling == value || disposed) return;
                sampling = value;
                if (value && useTimer && TcpInfoReader.Supported)
                {
                    timer ??= new Timer(static s => ((TcpLossMonitor)s).Tick(), this, Timeout.Infinite, Timeout.Infinite);
                    timer.Change(0, 1000);
                }
                else
                {
                    timer?.Change(Timeout.Infinite, Timeout.Infinite);
                    ResetLocked();
                }
            }
        }
    }

    /// <summary>A new connection: the window starts again.</summary>
    public void Reset() { lock (gate) ResetLocked(); }

    void ResetLocked() { window.Clear(); Volatile.Write(ref tenths, -1); }

    void Tick() => SampleNow(socketOf?.Invoke(), Environment.TickCount64);

    /// <summary>One reading of <paramref name="socket"/> at <paramref name="nowMs"/> into the window (the timer's body, public for tests).</summary>
    public void SampleNow(Socket socket, long nowMs)
    {
        lock (gate)
        {
            if (!sampling || disposed) return;
            if (!reader.TryRead(socket, out ulong total, out ulong retrans))
            {
                ResetLocked();
                if (!TcpInfoReader.Supported) timer?.Change(Timeout.Infinite, Timeout.Infinite);   // the system has no such call: stop asking
                return;
            }
            if (window == null || reader.TotalBits != window.TotalBitsOf || reader.RetransBits != window.RetransBitsOf)
                window = new LossWindow(reader.TotalBits, reader.RetransBits);
            window.Add(nowMs, total, retrans);
            Volatile.Write(ref tenths, window.Tenths);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true; sampling = false;
            timer?.Dispose(); timer = null;
            Volatile.Write(ref tenths, -1);
        }
    }
}
