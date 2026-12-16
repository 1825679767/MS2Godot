using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Ms2.Net.Discord;

/// <summary>Discord local IPC opcodes (8-byte little-endian header: uint32 op, uint32 length).</summary>
public enum DiscordIpcOp : uint
{
    Handshake = 0,
    Frame = 1,
    Close = 2,
    Ping = 3,
    Pong = 4,
}

/// <summary>One framed Discord local IPC message.</summary>
public readonly record struct DiscordIpcFrame(DiscordIpcOp Op, string Json);

/// <summary>
/// Binary framing and JSON encoding for the local Discord desktop IPC socket (no proprietary SDK).
/// Each frame is an 8-byte little-endian header (opcode, byte length) followed by UTF-8 JSON.
/// </summary>
public static class DiscordIpcCodec
{
    public const int HeaderBytes = 8;
    public const int DefaultMaxFrameBytes = 65536;
    public const int MaxAppIdLength = 32;

    /// <summary>Discord application IDs are numeric snowflakes (ASCII digits only).</summary>
    public static bool IsValidAppId(string appId) => NormalizeAppId(appId) != null;

    /// <summary>Returns the trimmed application ID when valid (non-empty ASCII digits), else null.</summary>
    public static string NormalizeAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        string s = appId.Trim();
        if (s.Length == 0 || s.Length > MaxAppIdLength) return null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '0' || c > '9') return null;
        }
        return s;
    }

    public static byte[] BuildHandshake(string clientId)
    {
        var buf = new ArrayBufferWriter<byte>(64);
        using (var w = new Utf8JsonWriter(buf))
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1);
            w.WriteString("client_id", clientId);
            w.WriteEndObject();
        }
        return buf.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Builds a <c>SET_ACTIVITY</c> JSON payload. A null <paramref name="activity"/> clears the presence.
    /// Never writes character name, guild name, or server address.
    /// </summary>
    public static byte[] BuildSetActivity(int pid, DiscordActivity activity, string nonce)
    {
        var buf = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(buf))
        {
            w.WriteStartObject();
            w.WriteString("cmd", "SET_ACTIVITY");
            w.WriteStartObject("args");
            w.WriteNumber("pid", pid);
            if (activity == null)
            {
                w.WriteNull("activity");
            }
            else
            {
                w.WriteStartObject("activity");
                if (!string.IsNullOrEmpty(activity.Details))
                    w.WriteString("details", activity.Details);
                if (!string.IsNullOrEmpty(activity.State))
                    w.WriteString("state", activity.State);
                if (activity.StartUnixSeconds > 0)
                {
                    w.WriteStartObject("timestamps");
                    w.WriteNumber("start", activity.StartUnixSeconds);
                    w.WriteEndObject();
                }
                if (activity.PartySize > 0 && activity.PartyMax >= activity.PartySize && !string.IsNullOrEmpty(activity.PartyId))
                {
                    w.WriteStartObject("party");
                    w.WriteString("id", activity.PartyId);
                    w.WriteStartArray("size");
                    w.WriteNumberValue(activity.PartySize);
                    w.WriteNumberValue(activity.PartyMax);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                if (!string.IsNullOrEmpty(activity.LargeImage))
                {
                    w.WriteStartObject("assets");
                    w.WriteString("large_image", activity.LargeImage);
                    if (!string.IsNullOrEmpty(activity.LargeText))
                        w.WriteString("large_text", activity.LargeText);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteString("nonce", nonce);
            w.WriteEndObject();
        }
        return buf.WrittenSpan.ToArray();
    }

    public static byte[] BuildClose() => "{}"u8.ToArray();

    /// <summary>Writes one framed IPC message in a single buffer write and flushes.</summary>
    public static void WriteFrame(Stream stream, DiscordIpcOp op, ReadOnlySpan<byte> payload)
    {
        int total = HeaderBytes + payload.Length;
        byte[] packet = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), (uint)op);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), (uint)payload.Length);
            payload.CopyTo(packet.AsSpan(HeaderBytes));
            stream.Write(packet, 0, total);
            stream.Flush();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(packet);
        }
    }

    /// <summary>
    /// Writes one framed IPC message with an enforced async timeout and cancellation token so streams with
    /// <c>CanTimeout == false</c> (such as Windows <c>NamedPipeClientStream</c>) never block indefinitely.
    /// </summary>
    public static void WriteFrame(Stream stream, DiscordIpcOp op, ReadOnlySpan<byte> payload, int timeoutMs, CancellationToken ct)
    {
        int total = HeaderBytes + payload.Length;
        byte[] packet = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), (uint)op);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), (uint)payload.Length);
            payload.CopyTo(packet.AsSpan(HeaderBytes));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(Math.Max(1, timeoutMs));
            stream.WriteAsync(packet.AsMemory(0, total), linked.Token).AsTask().GetAwaiter().GetResult();
            stream.FlushAsync(linked.Token).GetAwaiter().GetResult();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(packet);
        }
    }

    /// <summary>Reads one framed IPC message. Returns false on clean EOF or invalid frame length.</summary>
    public static bool TryReadFrame(Stream stream, out DiscordIpcFrame frame, int maxBytes = DefaultMaxFrameBytes)
    {
        frame = default;
        if (maxBytes < 0) return false;
        byte[] header = new byte[HeaderBytes];
        if (!ReadExact(stream, header, HeaderBytes)) return false;
        uint op = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
        uint len = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (len > (uint)maxBytes) return false;
        if (len == 0)
        {
            frame = new DiscordIpcFrame((DiscordIpcOp)op, "");
            return true;
        }
        byte[] payload = ArrayPool<byte>.Shared.Rent((int)len);
        try
        {
            if (!ReadExact(stream, payload, (int)len)) return false;
            frame = new DiscordIpcFrame((DiscordIpcOp)op, Encoding.UTF8.GetString(payload, 0, (int)len));
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }

    /// <summary>
    /// Reads one framed IPC message with an enforced async timeout and cancellation token so hung pipes/sockets
    /// abort cleanly on both Windows and Linux.
    /// </summary>
    public static bool TryReadFrame(Stream stream, out DiscordIpcFrame frame, int timeoutMs, CancellationToken ct, int maxBytes = DefaultMaxFrameBytes)
    {
        frame = default;
        if (maxBytes < 0) return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(Math.Max(1, timeoutMs));
        byte[] header = new byte[HeaderBytes];
        if (!ReadExactAsync(stream, header, HeaderBytes, linked.Token)) return false;
        uint op = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
        uint len = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (len > (uint)maxBytes) return false;
        if (len == 0)
        {
            frame = new DiscordIpcFrame((DiscordIpcOp)op, "");
            return true;
        }
        byte[] payload = ArrayPool<byte>.Shared.Rent((int)len);
        try
        {
            if (!ReadExactAsync(stream, payload, (int)len, linked.Token)) return false;
            frame = new DiscordIpcFrame((DiscordIpcOp)op, Encoding.UTF8.GetString(payload, 0, (int)len));
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }

    static bool ReadExact(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = stream.Read(buffer, offset, count - offset);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    static bool ReadExactAsync(Stream stream, byte[] buffer, int count, CancellationToken ct)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).AsTask().GetAwaiter().GetResult();
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }
}
