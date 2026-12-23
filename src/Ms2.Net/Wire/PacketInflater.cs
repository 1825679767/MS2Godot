using System.IO.Compression;

namespace Ms2.Net.Wire;

/// <summary>
/// The reading side of the PacketCompression extension (docs/server-extensions.md, bit 6): the server's packets of one connection as one
/// deflate stream. The body of an extension packet with the command Compressed is a varint size of the plain bytes, then the deflated
/// bytes without the 00 00 FF FF a flush ends with; the plain bytes are, per packet, a varint length and the packet, its opcode first.
/// A frame that does not read breaks the stream for all that follow, so it throws and the connection ends.
/// </summary>
public sealed class PacketInflater : IDisposable {
    /// <summary>The most plain bytes one frame may claim; the server sends a longer packet plain. Checked before anything is unpacked.</summary>
    public const int MaxPlain = 1024 * 1024;
    const int KeptBuffer = 128 * 1024;

    readonly Input input = new();
    readonly DeflateStream inflate;
    byte[] plain = new byte[4096];

    public PacketInflater() => inflate = new DeflateStream(input, CompressionMode.Decompress);

    /// <summary>Unpacks one frame (<paramref name="data"/> is what follows the command byte) and adds its packets in order.</summary>
    public void Unpack(ReadOnlySpan<byte> data, Queue<RawPacket> to) {
        int at = 0;
        int size = ReadVarint(data, ref at);
        if (size is < 1 or > MaxPlain) throw new InvalidDataException($"a compressed frame of {size} bytes");
        // what does not get smaller grows by an eighth at most, and by a few bytes for its blocks
        if (data.Length - at > size + size / 4 + 64) throw new InvalidDataException($"a compressed frame of {size} bytes in {data.Length - at}");
        if (plain.Length < size) plain = new byte[Math.Max(size, plain.Length * 2)];
        input.Add(data[at..]);
        // never read past the size: the stream would take the end of this frame for its own end
        for (int have = 0; have < size;) {
            int n = inflate.Read(plain, have, size - have);
            if (n <= 0) throw new InvalidDataException($"a compressed frame with {have} of {size} bytes");
            have += n;
        }
        var rest = plain.AsSpan(0, size);
        while (rest.Length > 0) {
            int p = 0;
            int length = ReadVarint(rest, ref p);
            if (length < 2 || length > rest.Length - p) throw new InvalidDataException($"a packet of {length} bytes in a compressed frame");
            var packet = rest.Slice(p, length);
            to.Enqueue(new RawPacket(BitConverter.ToUInt16(packet), packet[2..].ToArray()));
            rest = rest[(p + length)..];
        }
        if (plain.Length > KeptBuffer) plain = new byte[4096];
    }

    public void Dispose() => inflate.Dispose();

    static int ReadVarint(ReadOnlySpan<byte> from, ref int at) {
        int value = 0;
        for (int shift = 0; shift < 28; shift += 7) {
            if (at >= from.Length) break;
            byte b = from[at++];
            value |= (b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("a length that does not end in a compressed frame");
    }

    /// <summary>
    /// The deflated bytes of the frames with the flush end each came without. The stream stops reading once a frame's plain bytes are
    /// out, which is before the last few deflated ones: those go in front of the next frame's.
    /// </summary>
    sealed class Input : Stream {
        // the end of a block, an empty stored block and its flush end; more is a frame with bytes behind its packets
        const int MostLeft = 16;
        byte[] bytes = new byte[4096];
        int start, end;

        public void Add(ReadOnlySpan<byte> frame) {
            int left = end - start;
            if (left > MostLeft) throw new InvalidDataException($"{left} bytes behind the packets of a compressed frame");
            int size = left + frame.Length + 4;
            var to = size > bytes.Length || bytes.Length > KeptBuffer ? new byte[Math.Max(size, 4096)] : bytes;
            bytes.AsSpan(start, left).CopyTo(to);
            frame.CopyTo(to.AsSpan(left));
            to[size - 4] = to[size - 3] = 0;
            to[size - 2] = to[size - 1] = 0xFF;
            (bytes, start, end) = (to, 0, size);
        }

        public override int Read(Span<byte> buffer) {
            int n = Math.Min(buffer.Length, end - start);
            bytes.AsSpan(start, n).CopyTo(buffer);
            start += n;
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
