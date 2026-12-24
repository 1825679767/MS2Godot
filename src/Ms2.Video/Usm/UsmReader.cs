using System.Buffers.Binary;
using Ms2.Video.Mpeg1;

namespace Ms2.Video.Usm;

/// <summary>
/// Goes through a .usm file from chunk to chunk (<see cref="UsmFile"/> has their form), reading the 32 bytes that head each and
/// only the payloads it is asked for. As <see cref="IStreamPieces"/> it gives one video channel's payloads, each read straight
/// into the decoder's window.
/// </summary>
internal sealed class UsmReader : IStreamPieces, IDisposable
{
    public readonly record struct Chunk(uint Signature, int Channel, UsmFile.ChunkType Type, long Start, int Length);

    readonly Stream file;
    readonly long length;
    readonly byte[] head = new byte[32];
    long at;
    int channel;
    Chunk piece;

    public UsmReader(Stream file)
    {
        this.file = file;
        length = file.Length;
    }

    /// <summary>The next whole chunk; false at the end, or where the file is no chunk any more.</summary>
    public bool NextChunk(out Chunk chunk)
    {
        while (at + head.Length <= length)
        {
            ReadAt(at, head);
            long i = at;
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(4));
            if (size < 24 || i + 8 + size > length) break;
            at += 8 + size;
            int payloadOffset = head[9], padding = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(10));
            chunk = new Chunk(BinaryPrimitives.ReadUInt32BigEndian(head), head[12], (UsmFile.ChunkType)(head[15] & 3),
                i + 8 + payloadOffset, size - payloadOffset - padding);
            if (chunk.Length >= 0 && chunk.Start + chunk.Length <= length) return true;
        }
        chunk = default;
        return false;
    }

    public byte[] Payload(in Chunk chunk)
    {
        var b = new byte[chunk.Length];
        ReadAt(chunk.Start, b);
        return b;
    }

    public void ReadAt(long start, Span<byte> to)
    {
        file.Position = start;
        file.ReadExactly(to);
    }

    /// <summary>From here on the pieces are this video channel's payloads, from the first.</summary>
    public void Follow(int channel)
    {
        this.channel = channel;
        Restart();
    }

    public void Restart() => at = 0;

    public int Next()
    {
        while (NextChunk(out piece))
            if (piece.Signature == UsmFile.SigVideo && piece.Type == UsmFile.ChunkType.Data && piece.Channel == channel && piece.Length > 0) return piece.Length;
        return 0;
    }

    public void Read(Span<byte> to) => ReadAt(piece.Start, to);

    public void Dispose() => file.Dispose();
}
