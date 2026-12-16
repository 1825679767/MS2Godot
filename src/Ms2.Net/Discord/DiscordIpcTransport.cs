using System.IO.Pipes;
using System.Net.Sockets;

namespace Ms2.Net.Discord;

/// <summary>An open local IPC connection to the Discord desktop client (or a fake IPC server in tests).</summary>
public interface IDiscordIpcTransport : IDisposable
{
    Stream Stream { get; }
    void SetTimeouts(int readTimeoutMs, int writeTimeoutMs);
    /// <summary>Non-blocking check: true when bytes or peer EOF are waiting on the transport.</summary>
    bool PollReadable();
}

/// <summary>Standard local socket and named pipe candidate paths for Discord desktop IPC (discord-ipc-0..9).</summary>
public static class DiscordIpcEndpoints
{
    public const int SlotCount = 10;

    static readonly string[] LinuxEnvVars = { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" };

    // Native, Flatpak and Snap runtime directories for Discord (stable, Canary, PTB)
    static readonly string[] LinuxSubDirs =
    {
        "",
        "app/com.discordapp.Discord",
        "snap.discord",
        "app/com.discordapp.DiscordCanary",
        "snap.discord-canary",
        "app/com.discordapp.DiscordPTB",
        "snap.discord-ptb",
    };

    /// <summary>Candidate Unix domain socket paths on Linux/macOS in discovery order.</summary>
    public static IReadOnlyList<string> LinuxCandidatePaths(Func<string, string> getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var roots = new List<string>(LinuxEnvVars.Length + 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string v in LinuxEnvVars)
        {
            string dir = getEnv(v);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                dir = dir.TrimEnd('/');
                if (dir.Length == 0) dir = "/";
                if (seen.Add(dir)) roots.Add(dir);
            }
        }
        if (seen.Add("/tmp")) roots.Add("/tmp");

        var paths = new List<string>(roots.Count * LinuxSubDirs.Length * SlotCount);
        foreach (string root in roots)
        {
            foreach (string sub in LinuxSubDirs)
            {
                string folder = sub.Length == 0 ? root : Path.Combine(root, sub);
                for (int i = 0; i < SlotCount; i++)
                    paths.Add(Path.Combine(folder, $"discord-ipc-{i}"));
            }
        }
        return paths;
    }

    /// <summary>Candidate Windows named pipe names (<c>\\.\pipe\discord-ipc-0..9</c>).</summary>
    public static IReadOnlyList<string> WindowsPipeNames()
    {
        var names = new string[SlotCount];
        for (int i = 0; i < SlotCount; i++)
            names[i] = $"discord-ipc-{i}";
        return names;
    }
}

/// <summary>Connects to the local Discord IPC socket (Unix socket on Linux/macOS, named pipe on Windows).</summary>
public static class LocalDiscordIpcTransport
{
    const string WindowsPipePrefix = @"\\.\pipe\";

    /// <summary>
    /// Attempts to connect to a local Discord IPC endpoint. When <paramref name="overridePath"/> is non-empty (test hook),
    /// connects only to that endpoint and never touches the user's real Discord sockets.
    /// Returns false silently when Discord is not running or when <paramref name="ct"/> is cancelled.
    /// </summary>
    public static bool TryConnect(string overridePath, int connectTimeoutMs, out IDiscordIpcTransport transport, CancellationToken ct = default)
    {
        transport = null;
        if (ct.IsCancellationRequested) return false;
        if (!string.IsNullOrEmpty(overridePath))
        {
            if (OperatingSystem.IsWindows() && overridePath.StartsWith(WindowsPipePrefix, StringComparison.OrdinalIgnoreCase))
                return TryConnectPipe(overridePath[WindowsPipePrefix.Length..], connectTimeoutMs, ct, out transport);
            return TryConnectUnix(overridePath, connectTimeoutMs, ct, out transport);
        }

        if (OperatingSystem.IsWindows())
        {
            // Avoid 10 * 500 ms WaitNamedPipe polling when Discord is not running: enumerate existing pipes first,
            // or fall back to an instant Connect(0) probe if enumeration is unavailable.
            if (TryFindExistingWindowsPipes(out var existing))
            {
                foreach (string name in DiscordIpcEndpoints.WindowsPipeNames())
                {
                    if (ct.IsCancellationRequested) return false;
                    if (!existing.Contains(name)) continue;
                    if (TryConnectPipe(name, connectTimeoutMs, ct, out transport))
                        return true;
                }
                return false;
            }
            foreach (string name in DiscordIpcEndpoints.WindowsPipeNames())
            {
                if (ct.IsCancellationRequested) return false;
                if (TryConnectPipe(name, 0, ct, out transport))
                    return true;
            }
            return false;
        }

        foreach (string path in DiscordIpcEndpoints.LinuxCandidatePaths())
        {
            if (ct.IsCancellationRequested) return false;
            if (!File.Exists(path)) continue;
            if (TryConnectUnix(path, connectTimeoutMs, ct, out transport))
                return true;
        }
        return false;
    }

    static bool TryFindExistingWindowsPipes(out HashSet<string> names)
    {
        names = null;
        try
        {
            names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in Directory.EnumerateFiles(WindowsPipePrefix, "discord-ipc-*"))
                names.Add(Path.GetFileName(entry));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or ArgumentException)
        {
            names = null;
            return false;
        }
    }

    static bool TryConnectUnix(string path, int timeoutMs, CancellationToken ct, out IDiscordIpcTransport transport)
    {
        transport = null;
        Socket socket = null;
        try
        {
            socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(Math.Max(1, timeoutMs));
            socket.ConnectAsync(new UnixDomainSocketEndPoint(path), linked.Token).AsTask().GetAwaiter().GetResult();
            transport = new UnixSocketTransport(socket);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or ArgumentException or OperationCanceledException)
        {
            socket?.Dispose();
            return false;
        }
    }

    static bool TryConnectPipe(string pipeName, int timeoutMs, CancellationToken ct, out IDiscordIpcTransport transport)
    {
        transport = null;
        NamedPipeClientStream pipe = null;
        try
        {
            pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            if (timeoutMs <= 0)
                pipe.Connect(0);
            else
                pipe.ConnectAsync(timeoutMs, ct).GetAwaiter().GetResult();
            transport = new NamedPipeTransport(pipe);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or OperationCanceledException)
        {
            pipe?.Dispose();
            return false;
        }
    }

    sealed class UnixSocketTransport : IDiscordIpcTransport
    {
        readonly Socket socket;
        readonly NetworkStream stream;

        public UnixSocketTransport(Socket socket)
        {
            this.socket = socket;
            stream = new NetworkStream(socket, ownsSocket: true);
        }

        public Stream Stream => stream;

        public void SetTimeouts(int readTimeoutMs, int writeTimeoutMs)
        {
            stream.ReadTimeout = readTimeoutMs;
            stream.WriteTimeout = writeTimeoutMs;
        }

        public bool PollReadable()
        {
            try { return socket.Poll(0, SelectMode.SelectRead); }
            catch (ObjectDisposedException) { return true; }
            catch (SocketException) { return true; }
        }

        public void Dispose() => stream.Dispose();
    }

    sealed class NamedPipeTransport : IDiscordIpcTransport
    {
        readonly NamedPipeClientStream pipe;

        public NamedPipeTransport(NamedPipeClientStream pipe) => this.pipe = pipe;

        public Stream Stream => pipe;

        public void SetTimeouts(int readTimeoutMs, int writeTimeoutMs)
        {
            if (pipe.CanTimeout)
            {
                pipe.ReadTimeout = readTimeoutMs;
                pipe.WriteTimeout = writeTimeoutMs;
            }
        }

        public bool PollReadable() => !pipe.IsConnected;

        public void Dispose() => pipe.Dispose();
    }
}
