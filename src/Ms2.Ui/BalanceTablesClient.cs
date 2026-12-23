using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// The client's side of the server extension BalanceTables (docs/server-extensions.md): the hash a server sends at the entry picks the
/// numbers from a small cache, or asks for them. While nothing right came the tables show the data files' numbers. The game data is
/// never written; the cache holds the sets as the servers sent them, each under its hash.
/// </summary>
public sealed class BalanceTablesClient
{
    /// <summary>How many sets the cache keeps, the last used ones.</summary>
    public const int Kept = 16;
    const string Extension = ".balance";

    readonly BalanceOverlay overlay;
    readonly string folder;
    byte[] held;     // the hash of the set in the overlay
    byte[] asked;    // the hash whose set this client waits for

    /// <param name="overlay">Where the numbers go (<see cref="BalanceOverlay.Of"/>).</param>
    /// <param name="folder">The cache; null keeps nothing.</param>
    public BalanceTablesClient(BalanceOverlay overlay, string folder)
    {
        this.overlay = overlay;
        this.folder = folder;
    }

    /// <summary>The last write to the cache, done or not.</summary>
    public Task Stored { get; private set; } = Task.CompletedTask;

    /// <summary>The way back to the data files' numbers: a login starts, maybe to another server. True when there were others.</summary>
    public bool Reset()
    {
        asked = null;
        held = null;
        bool changed = !overlay.Current.IsEmpty;
        overlay.Clear();
        return changed;
    }

    /// <summary>A new game connection: one that did not agree on the extension has the data files' numbers. One that did keeps the numbers
    /// until its hash comes (a channel change on the same server), and an ask stays open: a resumed session still brings its answer.
    /// True when the numbers changed.</summary>
    public bool Connected(ExtensionSet agreed) => !agreed.Has(ServerExtension.BalanceTables) && Reset();

    /// <summary>
    /// Takes a message of the server: the packet to send, if any, and whether the numbers changed. Throws InvalidDataException for an
    /// answer that is not the set asked for; the data files' numbers stay then.
    /// </summary>
    public (IOutPacket Send, bool Changed) Take(BalanceTablesMessage message)
    {
        if (message.Hash is { } hash)
        {
            asked = null;
            if (held != null && hash.AsSpan().SequenceEqual(held)) return (null, false);
            bool changed = Reset();
            if (Cached(hash) is { } kept)
            {
                Use(hash, kept);
                return (null, true);
            }
            asked = hash;
            return (new BalanceTablesAsk(), changed);
        }
        if (asked is not { } name) return (null, false);      // nothing asked: not taken
        asked = null;
        byte[] raw = BalanceSet.Inflate(name, message.RawSize, message.Deflated);
        Use(name, BalanceSet.Read(raw));
        if (folder != null) Stored = Task.Run(() => Store(name, raw));
        return (null, true);
    }

    void Use(byte[] hash, BalanceSet set)
    {
        held = hash;
        overlay.Set(set);
    }

    string FileOf(byte[] hash) => Path.Combine(folder, Convert.ToHexString(hash).ToLowerInvariant() + Extension);

    /// <summary>The set of a hash from the cache; null without one, and for a file that is not that set any more.</summary>
    BalanceSet Cached(byte[] hash)
    {
        if (folder == null) return null;
        try
        {
            var file = new FileInfo(FileOf(hash));
            if (!file.Exists || file.Length > BalanceSet.MaxRaw) return null;
            byte[] raw = File.ReadAllBytes(file.FullName);
            if (!BalanceSet.IsNamed(hash, raw)) return null;
            var set = BalanceSet.Read(raw);
            Touch(file.FullName);
            return set;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    // the write time is the last use: Store drops the oldest
    static void Touch(string path)
    {
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // a cache that cannot be written only means that the set is asked for again
    void Store(byte[] hash, byte[] raw)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string path = FileOf(hash), part = path + "." + Guid.NewGuid().ToString("N") + ".tmp";      // two clients can write the same set
            File.WriteAllBytes(part, raw);
            File.Move(part, path, overwrite: true);
            foreach (var old in new DirectoryInfo(folder).GetFiles("*" + Extension).OrderByDescending(f => f.LastWriteTimeUtc).Skip(Kept)) old.Delete();
            // what a client that ended while it wrote left behind; a young one can be another client's
            foreach (var left in new DirectoryInfo(folder).GetFiles("*" + Extension + ".*.tmp"))
                if (left.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) left.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
