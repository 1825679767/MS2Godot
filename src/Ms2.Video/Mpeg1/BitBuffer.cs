/*
PL_MPEG - MPEG1 Video decoder, MP2 Audio decoder, MPEG-PS demuxer
SPDX-License-Identifier: MIT

Dominic Szablewski - https://phoboslab.org
*/
// C# port of pl_mpeg's plm_buffer bit reader, over an elementary stream in memory or one that comes in pieces.

using System.Buffers;

namespace Ms2.Video.Mpeg1;

/// <summary>The pieces of an elementary stream, in order.</summary>
internal interface IStreamPieces
{
    /// <summary>The next piece's size, 0 at the end.</summary>
    int Next();
    /// <summary>The piece <see cref="Next"/> gave the size of, into exactly that much room.</summary>
    void Read(Span<byte> to);
    /// <summary>Back to the first piece.</summary>
    void Restart();
}

/// <summary>A big-endian bit reader over the whole stream (plm_buffer with the source already ended), or over one that comes in
/// pieces: then it holds only what is not read yet of the pieces so far, and takes the next when a read wants more
/// (plm_buffer's load callback). It answers the same either way.</summary>
internal sealed class BitBuffer
{
    // the windows of the streams that come in pieces: a few of a film picture's size, reused by the films after
    static readonly ArrayPool<byte> Windows = ArrayPool<byte>.Create(1 << 20, 4);
    const int MinWindow = 64 << 10;

    byte[] bytes;
    long length;
    IStreamPieces pieces;       // null: the whole stream is here
    long keep = -1;             // a place before BitIndex the window still has to hold
    public long BitIndex;

    public BitBuffer(byte[] bytes) : this(bytes, bytes.Length) { }
    public BitBuffer(byte[] bytes, int length) { this.bytes = bytes; this.length = length; }

    public BitBuffer(IStreamPieces pieces) { this.pieces = pieces; bytes = Array.Empty<byte>(); }

    public bool Has(long count) => (length << 3) - BitIndex >= count || pieces != null && Fill(count);

    /// <summary>Takes pieces until <paramref name="count"/> bits are there; false when the stream ends before.</summary>
    bool Fill(long count)
    {
        while ((length << 3) - BitIndex < count)
        {
            int next = pieces.Next();
            if (next <= 0) return false;
            int from = (int)((keep >= 0 ? keep : BitIndex) >> 3), held = (int)length - from;
            var to = bytes;
            if (held + next > bytes.Length) to = Windows.Rent(Math.Max(MinWindow, held + next));
            Buffer.BlockCopy(bytes, from, to, 0, held);
            if (to != bytes) { GiveBack(); bytes = to; }
            length = held;
            BitIndex -= (long)from << 3;
            if (keep >= 0) keep -= (long)from << 3;
            pieces.Read(bytes.AsSpan(held, next));
            length += next;
        }
        return true;
    }

    void GiveBack() { if (bytes.Length > 0) Windows.Return(bytes); }

    /// <summary>Back to the stream's start.</summary>
    public void Rewind()
    {
        BitIndex = 0;
        if (pieces == null) return;
        length = 0;
        pieces.Restart();
    }

    /// <summary>Lets go of the window of a stream that comes in pieces; the stream reads as ended from then on.</summary>
    public void Close()
    {
        if (pieces == null) return;
        pieces = null;
        GiveBack();
        bytes = Array.Empty<byte>();
        length = BitIndex = 0;
    }

    public int Read(int count)
    {
        if (!Has(count)) return 0;
        int value = 0;
        while (count > 0)
        {
            int current = bytes[BitIndex >> 3];
            int remaining = 8 - (int)(BitIndex & 7);
            int read = remaining < count ? remaining : count;
            int shift = remaining - read;
            int mask = 0xff >> (8 - read);
            value = (value << read) | ((current & (mask << shift)) >> shift);
            BitIndex += read;
            count -= read;
        }
        return value;
    }

    public void Align() => BitIndex = ((BitIndex + 7) >> 3) << 3;

    public void Skip(int count) { if (Has(count)) BitIndex += count; }

    /// <summary>The next start code's value (the byte after 00 00 01), positioned after it; -1 at the end.</summary>
    public int NextStartCode()
    {
        Align();
        while (Has(5 << 3))
        {
            long i = BitIndex >> 3;
            if (bytes[i] == 0 && bytes[i + 1] == 0 && bytes[i + 2] == 1)
            {
                BitIndex = (i + 4) << 3;
                return bytes[i + 3];
            }
            BitIndex += 8;
        }
        return -1;
    }

    public int FindStartCode(int code)
    {
        while (true)
        {
            int current = NextStartCode();
            if (current == code || current == -1) return current;
        }
    }

    public int HasStartCode(int code)
    {
        keep = BitIndex;
        int current = FindStartCode(code);
        BitIndex = keep;
        keep = -1;
        return current;
    }

    /// <summary>The bytes from here (a byte boundary) up to the next start code, or to the stream's last two; the position stays.</summary>
    public ReadOnlySpan<byte> UpToStartCode()
    {
        int n = 0;
        for (; Has((n + 3L) << 3); n++)
        {
            long i = (BitIndex >> 3) + n;
            if (bytes[i] == 0 && bytes[i + 1] == 0 && bytes[i + 2] == 1) break;
        }
        return bytes.AsSpan((int)(BitIndex >> 3), n);
    }

    public bool PeekNonZero(int count)
    {
        if (!Has(count)) return false;
        int value = Read(count);
        BitIndex -= count;
        return value != 0;
    }

    /// <summary>Walks a VLC table of (index, value) pairs one bit at a time.</summary>
    public int ReadVlc(int[] table)
    {
        int index = 0, value;
        do
        {
            int e = (index + Read(1)) << 1;
            index = table[e];
            value = table[e + 1];
        } while (index > 0);
        return value;
    }
}
