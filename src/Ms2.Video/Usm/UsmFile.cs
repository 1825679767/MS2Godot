using System.Buffers.Binary;

namespace Ms2.Video.Usm;

/// <summary>
/// A CRI USM movie container, demuxed: the CRID directory table and, per stream, its header table and its data
/// payloads joined in order (@SFV: an MPEG-1 video elementary stream; @SFA: audio, kept raw).
/// <para>
/// Every chunk is a 4-byte signature, a big-endian u32 size of the rest, then a 24-byte header: [1] payload offset
/// (from byte 8), [2..3] padding at the end, [4] channel, [7] &amp; 3 data type (0 data, 1 header table, 2 section
/// end, 3 seek table), [8..11] frame time, [12..15] frame rate base.
/// </para>
/// <para>
/// A subtitle chunk (@SBT) holds one cue per data chunk: i32 channel, i32 time unit (ticks per second), i32 start, i32 duration
/// (both in ticks), i32 byte length, then the text, a key of the client's usm subtitle table, NUL padded (CriMvSubtitleInfo as
/// analyzeSubtitleInfo @0x140036f40 reads it; the player picks a channel's cues by that first field, FUN_140036b80, not by the
/// chunk header's channel). The client's player takes the channel's cues one after another in file order and shows each from
/// its start to its end (CriMvEasyPlayer::GetSubtitleOnTime @0x140022610), handing the text to the movie's onSubtitle; the
/// movie's string table turns the key into the caption.
/// </para>
/// </summary>
public sealed class UsmFile
{
    public const uint SigCrid = 0x43524944, SigVideo = 0x40534656, SigAudio = 0x40534641, SigSubtitle = 0x40534254;   // CRID, @SFV, @SFA, @SBT

    public enum ChunkType { Data = 0, Header = 1, SectionEnd = 2, Seek = 3 }

    /// <summary>One elementary stream of one channel.</summary>
    public sealed class Stream
    {
        public uint Signature;
        public int Channel;
        /// <summary>The stream's header table (VIDEO_HDRINFO / AUDIO_HDRINFO), if it had one.</summary>
        public UtfTable Header;
        /// <summary>The data payloads joined; empty for the pictures of a movie that reads its file as it plays
        /// (<see cref="Length"/> and <see cref="DataChunks"/> then count what its opening came across).</summary>
        public byte[] Data = Array.Empty<byte>();
        public int Length;
        public int DataChunks;
    }

    /// <summary>One subtitle cue: the text (a key of the usm subtitle table) from <see cref="Start"/> to <see cref="End"/> seconds, on a channel.</summary>
    public readonly record struct Cue(int Channel, double Start, double End, string Text);

    /// <summary>CRIUSF_DIR_STREAM: row 0 is the whole file, then one row per stream (filename, filesize, stmid, chno, ...).</summary>
    public UtfTable Directory { get; private set; }
    public List<Stream> Video { get; } = new();
    public List<Stream> Audio { get; } = new();
    /// <summary>The subtitle cues, in file order (empty for a movie without an @SBT stream).</summary>
    public List<Cue> Subtitles { get; } = new();
    /// <summary>Chunks of unknown signatures (skipped).</summary>
    public int UnknownChunks { get; private set; }

    public bool HasAudio => Audio.Count > 0;

    /// <summary>Demuxes a whole .usm file.</summary>
    public static UsmFile Read(byte[] data)
    {
        var usm = new UsmFile();
        // each stream's payloads go into one array of their joined size, counted first (no growing buffer: a growing
        // MemoryStream copied a movie's video data about twice over and handed out a buffer longer than the stream)
        var sizes = new Dictionary<(uint, int), int>();
        Chunks(data, (sig, channel, type, start, length) =>
        {
            if ((sig == SigVideo || sig == SigAudio) && type == ChunkType.Data) sizes[(sig, channel)] = sizes.GetValueOrDefault((sig, channel)) + length;
        });
        var builders = new Dictionary<(uint, int), Stream>();
        Chunks(data, (sig, channel, type, start, length) =>
        {
            if (sig == SigCrid)
            {
                if (type == ChunkType.Header && usm.Directory == null) usm.Directory = TryTable(data.AsSpan(start, length));
                return;
            }
            if (sig == SigSubtitle)
            {
                if (type == ChunkType.Data && TryCue(data.AsSpan(start, length)) is { } cue) usm.Subtitles.Add(cue);
                return;
            }
            if (sig != SigVideo && sig != SigAudio) { usm.UnknownChunks++; return; }

            if (!builders.TryGetValue((sig, channel), out var s))
            {
                s = new Stream { Signature = sig, Channel = channel };
                int size = sizes.GetValueOrDefault((sig, channel));
                if (size > 0) s.Data = new byte[size];
                builders[(sig, channel)] = s;
                (sig == SigVideo ? usm.Video : usm.Audio).Add(s);
            }
            switch (type)
            {
                case ChunkType.Header:
                    s.Header ??= TryTable(data.AsSpan(start, length));
                    break;
                case ChunkType.Data:
                    data.AsSpan(start, length).CopyTo(s.Data.AsSpan(s.Length));
                    s.Length += length;
                    s.DataChunks++;
                    break;
            }
        });
        return usm;
    }

    /// <summary>Everything of a movie but its pictures' data, which <paramref name="reader"/> gives as it plays. A movie whose
    /// directory names one video stream and nothing else is read up to its first picture; any other is gone through to its end
    /// from chunk to chunk, for its sound and its subtitles.</summary>
    internal static UsmFile Read(UsmReader reader)
    {
        var usm = new UsmFile();
        bool onlyPictures = false;
        List<(Stream Of, long Start, int Length)> sound = null;
        while (reader.NextChunk(out var c))
        {
            if (c.Signature == SigCrid)
            {
                if (c.Type == ChunkType.Header && usm.Directory == null && (usm.Directory = TryTable(reader.Payload(c))) is { } dir)
                    onlyPictures = OnlyPictures(dir);
                continue;
            }
            if (c.Signature == SigSubtitle)
            {
                if (c.Type == ChunkType.Data && TryCue(reader.Payload(c)) is { } cue) usm.Subtitles.Add(cue);
                continue;
            }
            if (c.Signature != SigVideo && c.Signature != SigAudio) { usm.UnknownChunks++; continue; }

            var list = c.Signature == SigVideo ? usm.Video : usm.Audio;
            Stream s = null;
            foreach (var known in list) if (known.Channel == c.Channel) s = known;
            if (s == null) list.Add(s = new Stream { Signature = c.Signature, Channel = c.Channel });
            if (c.Type == ChunkType.Header) s.Header ??= TryTable(reader.Payload(c));
            if (c.Type != ChunkType.Data) continue;
            s.Length += c.Length;
            s.DataChunks++;
            if (c.Signature == SigAudio) (sound ??= new()).Add((s, c.Start, c.Length));
            else if (onlyPictures && c.Length > 0) break;
        }
        foreach (var s in usm.Audio)
        {
            if (s.Length == 0) continue;
            s.Data = new byte[s.Length];
            int at = 0;
            foreach (var (of, start, length) in sound)
            {
                if (of != s) continue;
                reader.ReadAt(start, s.Data.AsSpan(at, length));
                at += length;
            }
        }
        return usm;
    }

    /// <summary>The directory's rows are the file itself and one video stream.</summary>
    static bool OnlyPictures(UtfTable directory)
    {
        for (int r = 1; r < directory.RowCount; r++)
            if (directory.Long(r, "stmid") != SigVideo) return false;
        return directory.RowCount == 2;
    }

    /// <summary>Every whole chunk in file order: signature, channel, type and its payload's place.</summary>
    static void Chunks(byte[] data, Action<uint, int, ChunkType, int, int> chunk)
    {
        int i = 0;
        while (i + 32 <= data.Length)
        {
            uint sig = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i));
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i + 4));
            if (size < 24 || i + 8 + size > data.Length) break;
            int payloadOffset = data[i + 9];
            int padding = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i + 10));
            int channel = data[i + 12];
            var type = (ChunkType)(data[i + 15] & 3);
            int start = i + 8 + payloadOffset, length = size - payloadOffset - padding;
            i += 8 + size;
            if (length < 0 || start + length > data.Length) continue;
            chunk(sig, channel, type, start, length);
        }
    }

    /// <summary>The text of the channel's cue at a time (seconds), "" when none shows. The client's player keeps one cue: it shows
    /// it while the time is in [start, end), and only once that cue is over does it take the channel's next cue in file order,
    /// as soon as the time has reached that cue's start (GetSubtitleOnTime @0x140022610). So a cue that starts while an earlier
    /// one still runs waits for it to end, and one whose end has passed by then is never shown (the client shows it for a single
    /// frame). The client's SendSubtitle sends the changed text to the movie, "" included, when a cue ends.</summary>
    public string SubtitleAt(int channel, double seconds)
    {
        double free = double.NegativeInfinity;   // when the cue before is over and the player takes the next one
        foreach (var c in Subtitles)
        {
            if (c.Channel != channel) continue;
            double from = Math.Max(c.Start, free);
            if (seconds < from) return "";
            if (seconds < c.End) return c.Text;
            free = Math.Max(from, c.End);
        }
        return "";
    }

    static Cue? TryCue(ReadOnlySpan<byte> p)
    {
        if (p.Length < 20) return null;
        int channel = BinaryPrimitives.ReadInt32LittleEndian(p);
        int unit = BinaryPrimitives.ReadInt32LittleEndian(p[4..]);
        int start = BinaryPrimitives.ReadInt32LittleEndian(p[8..]);
        int duration = BinaryPrimitives.ReadInt32LittleEndian(p[12..]);
        int len = BinaryPrimitives.ReadInt32LittleEndian(p[16..]);
        if (unit <= 0 || len < 0 || len > p.Length - 20) return null;
        var text = p.Slice(20, len);
        int nul = text.IndexOf((byte)0);
        if (nul >= 0) text = text[..nul];
        return new Cue(channel, (double)start / unit, (double)(start + duration) / unit, System.Text.Encoding.UTF8.GetString(text));
    }

    static UtfTable TryTable(ReadOnlySpan<byte> payload)
    {
        try { return UtfTable.Read(payload); }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException) { return null; }
    }
}
