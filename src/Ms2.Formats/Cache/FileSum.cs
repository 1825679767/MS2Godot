using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Ms2.Formats.Cache;

/// <summary>
/// The sum of a per-install file that has a format of its own (an assembly), kept in a small file next to it
/// (Ms2.UiCode.dll.sum: its length and checksum). An assembly with a page of zeros in it still opens and still names its
/// module, and fails in the middle of play when that page's code is first run; the sum tells before it is loaded.
/// (<see cref="CacheFile"/> carries its checksum in its own header.)
/// </summary>
public static class FileSum
{
    /// <summary>What the sum's file has after the name of the file it is of.</summary>
    public const string Suffix = ".sum";

    /// <summary>What <see cref="Check"/> found: no such file; a file with no readable sum (written by an earlier version);
    /// one that does not match its sum; one that does.</summary>
    public enum State { Missing, Unknown, Damaged, Whole }

    const int Part = 1 << 20;

    // the files found whole in this process, by the length and time they had: the setup step checks, the load does not again
    static readonly ConcurrentDictionary<string, (long len, DateTime time)> whole = new();

    /// <summary>
    /// Puts the finished <paramref name="tmp"/> in place as <paramref name="path"/>: its bytes are on the disk before it has
    /// the name (after a power cut a renamed file could else be there with nothing in it), and its sum is there before it is,
    /// so a stop in between leaves a file that reads as damaged, never one that reads as whole and is not. When it throws, no
    /// temporary file is left.
    /// </summary>
    public static void Publish(string tmp, string path)
    {
        var sum = path + Suffix;
        var sumTmp = sum + CacheFile.TmpMark + Environment.ProcessId;
        try
        {
            uint crc;
            long len;
            using (var fs = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1, FileOptions.SequentialScan))
            {
                fs.Flush(true);
                (len, crc) = Sum(fs);
            }
            using (var fs = new FileStream(sumTmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(System.Text.Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{len} {crc:x8}\n")));
                fs.Flush(true);
            }
            File.Move(sumTmp, sum, true);
            // a file a running game holds (Windows refuses the rename) stays as it was, so it must not have the new one's sum
            try { File.Move(tmp, path, true); }
            catch { Delete(sum); throw; }
        }
        catch { Delete(sumTmp); Delete(tmp); throw; }
    }

    /// <summary>Whether the file at <paramref name="path"/> is the one its sum was written for (read whole, once per process
    /// while it stays the same). It never throws: a file that cannot be read is damaged.</summary>
    public static State Check(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return State.Missing;
            var now = (info.Length, info.LastWriteTimeUtc);
            var key = info.FullName;
            if (Read(path + Suffix) is not { } want) return State.Unknown;
            if (whole.TryGetValue(key, out var was) && was == now) return State.Whole;
            if (want.len != info.Length) return State.Damaged;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (Sum(fs) != want) return State.Damaged;
            whole[key] = now;
            return State.Whole;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return State.Damaged; }
    }

    /// <summary>Takes the sum of <paramref name="path"/> away: the setup step then makes the file again.</summary>
    public static void Drop(string path) => Delete(path + Suffix);

    static (long len, uint crc)? Read(string sum)
    {
        try
        {
            if (!File.Exists(sum)) return null;
            var p = File.ReadAllText(sum).Split(' ', '\n');
            return p.Length == 3 && long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var len)
                && p[1].Length == 8 && uint.TryParse(p[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var crc) ? (len, crc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The bytes of the file and the checksum of its parts' checksums (so it is read part by part, not into one
    /// array of the file's size).</summary>
    static (long len, uint crc) Sum(FileStream fs)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(Part);
        try
        {
            var crcs = new List<uint>();
            long len = 0;
            for (int n; (n = fs.ReadAtLeast(buffer.AsSpan(0, Part), Part, throwOnEndOfStream: false)) > 0; len += n)
                crcs.Add(CacheFile.Crc32C(buffer.AsSpan(0, n)));
            return (len, CacheFile.Crc32C(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(crcs))));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static void Delete(string f)
    {
        try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
