using System.Text;

namespace Ms2.Formats.Options;

/// <summary>
/// The one way a player's own file is written: to a temporary file beside it that is renamed over it, so the file on disk is
/// always the old one or the new one, whole. A write in place that is cut off (a crash, a full disk, the power) leaves a file
/// that no longer reads, and the next save then starts from nothing.
/// </summary>
public static class AtomicFile
{
    /// <summary>The temporary file's mark after the file's name, before the writing process's id and a running number.</summary>
    public const string TmpMark = ".tmp";

    /// <summary>The mark after the file's name of a copy <see cref="KeepDamaged"/> made.</summary>
    public const string DamagedMark = ".damaged";

    /// <summary>The waits between the tries of the rename on Windows, in ms (<see cref="Replace"/>).</summary>
    static readonly int[] RenameWaits = { 10, 20, 40 };

    static int writes;

    /// <summary>
    /// Writes <paramref name="path"/> through <paramref name="write"/>, whole or not at all. The directory is made when it is
    /// missing. A link is written through: its target is replaced, the link stays. A file marked read-only is refused with an
    /// <see cref="UnauthorizedAccessException"/> on every platform (the rename alone would replace it on Linux). On Unix the new
    /// file keeps the old one's mode. A failed write leaves the old file and no temporary one, and throws.
    /// </summary>
    /// <param name="flush">Waits until the bytes are on the disk before the rename, so a power cut cannot leave the new name on
    /// an empty file. False only for files that are written often and cost little to lose.</param>
    public static void Write(string path, Action<Stream> write, bool flush = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(write);
        string target = Path.GetFullPath(path);
        if (new FileInfo(target) is { LinkTarget: not null } link) target = link.ResolveLinkTarget(returnFinalTarget: true).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        bool had = File.Exists(target);
        if (had && (File.GetAttributes(target) & FileAttributes.ReadOnly) != 0)
            throw new UnauthorizedAccessException($"The file is read-only: {target}");

        string tmp = target + TmpMark + Environment.ProcessId + "-" + Interlocked.Increment(ref writes);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(flush);
            }
            if (had && !OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, File.GetUnixFileMode(target));
            Replace(tmp, target);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary><see cref="Write(string, Action{Stream}, bool)"/> of the given bytes.</summary>
    public static void Write(string path, byte[] bytes, bool flush = true) => Write(path, s => s.Write(bytes), flush);

    /// <summary><see cref="Write(string, Action{Stream}, bool)"/> of a text, as UTF-8 without a byte order mark.</summary>
    public static void Write(string path, string text, bool flush = true) => Write(path, new UTF8Encoding(false).GetBytes(text), flush);

    /// <summary>The rename. Windows refuses it while any other program has the old file open (a virus scanner, a backup, a second
    /// client reading it), which passes in a moment, so it is tried again there; on Unix an open file is no hindrance.</summary>
    static void Replace(string tmp, string target)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                File.Move(tmp, target, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                      && OperatingSystem.IsWindows() && i < RenameWaits.Length)
            {
                Thread.Sleep(RenameWaits[i]);
            }
        }
    }

    /// <summary>
    /// Copies a file that does not read whole to a free name beside it (<c>name.damaged</c>, <c>name.damaged-2</c>, ...), before
    /// the caller writes what it could save over it. A copy with the same bytes is used again, so a save that keeps failing does
    /// not fill the folder. Returns the copy's path; throws when it cannot be made (the caller then leaves the file alone).
    /// </summary>
    public static string KeepDamaged(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        for (int i = 1; ; i++)
        {
            string copy = path + DamagedMark + (i == 1 ? "" : "-" + i);
            if (Directory.Exists(copy)) continue;
            if (File.Exists(copy))
            {
                if (new FileInfo(copy).Length == bytes.Length && File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes)) return copy;
                continue;
            }
            Write(copy, bytes);
            return copy;
        }
    }
}
