using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

[NonParallelizable]
public class SnapshotTests
{
    public enum Kind : byte { None, Quest = 3, Epic = 200 }

    public struct Point { public int X; public float Y; public string Tag; }

    public interface IShape { int Area { get; } }
    public sealed class Square : IShape { public int Side; public int Area => Side * Side; }

    public sealed class Node
    {
        public readonly int Id;
        public Node Next;                      // may point back: a cycle
        public Node(int id) => Id = id;
    }

    public sealed class Root
    {
        public bool B; public sbyte Sb = -5; public short S = -300; public ushort Us = 60000; public uint U = 4000000000;
        public long L = long.MinValue; public ulong Ul = ulong.MaxValue; public char C = 'あ'; public double D = -0.0; public float NaN = float.NaN;
        public Kind K = Kind.Epic; public int? None; public int? Some = 7; public Kind? NullableEnum = Kind.Quest;
        public string Text = "text"; public string Same; public string Null;
        public int[] Ints = { 1, -2, int.MaxValue }; public byte[] Empty = Array.Empty<byte>(); public string[] Strings = { "a", null, "b" };
        public int[,] Grid = { { 1, 2, 3 }, { 4, 5, 6 } };
        public Point P = new() { X = 3, Y = 1.5f, Tag = "p" };
        public Point[] Points = { new() { X = 1 }, new() { Tag = "t" } };
        public List<Node> Nodes = new();
        public Dictionary<string, int> Ignore = new(StringComparer.OrdinalIgnoreCase) { ["Key"] = 1 };
        public Dictionary<int, List<string>> Lists = new() { [5] = new() { "x" }, [-1] = new() };
        public SortedDictionary<string, int> Sorted = new(StringComparer.Ordinal) { ["b"] = 2, ["a"] = 1 };
        public HashSet<int> Set = new() { 9, 1, 5 };
        public IShape Shape = new Square { Side = 4 };
        public object Boxed = 12L;
        public readonly List<int> ReadOnlyList = new() { 1 };
        public Func<int, int> Twice = x => x * 2;     // not stored: the constructor's default is kept
    }

    static Root Sample()
    {
        var r = new Root();
        r.Same = r.Text;
        var a = new Node(1); var b = new Node(2);
        a.Next = b; b.Next = a;
        r.Nodes.Add(a); r.Nodes.Add(b); r.Nodes.Add(a);
        return r;
    }

    public sealed class Linked
    {
        public int Own;
        [NonSerialized] public System.Collections.Concurrent.ConcurrentDictionary<int, int> Link = new();   // a type the snapshot does not know
    }

    [Test]
    public void AFieldMarkedNonSerializedIsLeftOut()
    {
        var a = new Linked { Own = 4 };
        a.Link[1] = 2;
        var b = Snapshot.Read<Linked>(Snapshot.Write(a));
        Assert.That((b.Own, b.Link), Is.EqualTo((4, (System.Collections.Concurrent.ConcurrentDictionary<int, int>)null)));
        Assert.That(Snapshot.Diff(a, b), Is.Null);
    }

    [Test]
    public void RoundTripKeepsValuesSharingAndCycles()
    {
        var a = Sample();
        var bytes = Snapshot.Write(a);
        var b = Snapshot.Read<Root>(bytes);
        Assert.That(Snapshot.Diff(a, b), Is.Null);
        Assert.That(b.Nodes[0], Is.SameAs(b.Nodes[2]));
        Assert.That(b.Nodes[1].Next, Is.SameAs(b.Nodes[0]));
        Assert.That(b.Nodes[0].Id, Is.EqualTo(1));
        Assert.That(((IDictionary<string, int>)b.Ignore)["KEY"], Is.EqualTo(1), "the comparer is kept");
        Assert.That(b.Sorted.Keys, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(b.Grid[1, 2], Is.EqualTo(6));
        Assert.That(b.Shape.Area, Is.EqualTo(16));
        Assert.That(b.Boxed, Is.EqualTo(12L));
        Assert.That(float.IsNaN(b.NaN) && double.IsNegative(b.D), Is.True);
        Assert.That(b.Twice(4), Is.EqualTo(8));
        Assert.That(Snapshot.Write(b), Is.EqualTo(bytes), "a read graph writes the same bytes");
    }

    [Test]
    public void DiffNamesTheFirstDifference()
    {
        var a = Sample(); var b = Sample();
        Assert.That(Snapshot.Diff(a, b), Is.Null);
        b.Lists[5].Add("y");
        Assert.That(Snapshot.Diff(a, b), Does.Contain("Lists"));
        b = Sample();
        b.Nodes[2] = new Node(1) { Next = b.Nodes[1] };         // equal values, not the same object
        Assert.That(Snapshot.Diff(a, b), Does.Contain("shared differently"));
        b = Sample();
        b.P.Tag = "q";
        Assert.That(Snapshot.Diff(a, b), Does.Contain("P.Tag"));
    }

    [Test]
    public void DamagedOrTrailingBytesAreRefused()
    {
        var bytes = Snapshot.Write(Sample());
        Assert.That(() => Snapshot.Read<Root>(bytes.AsMemory(0, bytes.Length - 3)), Throws.InstanceOf<InvalidDataException>());
        Assert.That(() => Snapshot.Read<Root>(bytes.Append((byte)0).ToArray()), Throws.InstanceOf<InvalidDataException>());
    }

    public class Base { public int A; }
    public sealed class Derived : Base { public int B; }
    public sealed class HoldsBase { public Base Value = new Derived(); }

    [Test]
    public void ASubclassInADeclaredClassFieldIsRefused() =>
        Assert.That(() => Snapshot.Write(new HoldsBase()), Throws.InstanceOf<NotSupportedException>());

    [Test]
    public void CacheFileReadsOnlyAWholeFileOfItsKey()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachefile-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "t.bin");
            var body = Enumerable.Range(0, 1000).Select(i => (byte)(i * 7)).ToArray();
            CacheFile.Write(path, "k1", body);
            Assert.That(CacheFile.Read(path, "k1"), Is.EqualTo(body));
            Assert.That(CacheFile.KeyOf(path), Is.EqualTo("k1"));
            Assert.That(CacheFile.Read(path, "k2"), Is.Null);
            var all = File.ReadAllBytes(path);
            all[^10] ^= 1;
            File.WriteAllBytes(path, all);
            Assert.That(CacheFile.Read(path, "k1"), Is.Null, "a changed byte fails the checksum");
            File.WriteAllBytes(path, all[..^1]);
            Assert.That(CacheFile.Read(path, "k1"), Is.Null, "a short file");
            Assert.That(CacheFile.Read(Path.Combine(dir, "none.bin"), "k1"), Is.Null);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void StoreParsesOnAMissAndAnotherBuildRemovesTheOldFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachestore-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            int parses = 0;
            Root parse() { parses++; return Sample(); }
            var a = store.Get("root", "cfg", "b1", parse, _ => { }, out var o1);
            Assert.That((o1.Source, parses), Is.EqualTo(("parse", 1)));
            var b = store.Get("root", "cfg", "b1", parse, _ => { }, out var o2);
            Assert.That((o2.Source, parses), Is.EqualTo(("cache", 1)));
            Assert.That(Snapshot.Diff(a, b), Is.Null);
            store.Get("root", "other", "b1", parse, _ => { }, out var o3);
            Assert.That(o3.Source, Is.EqualTo("parse"));
            Assert.That(Directory.GetFiles(dir, "root-*.bin"), Has.Length.EqualTo(2), "another configuration keeps its file");
            store.Get("root", "cfg", "b2", parse, _ => { }, out var o4);
            Assert.That(o4.Source, Is.EqualTo("parse"));
            Assert.That(Directory.GetFiles(dir, "root-*.bin"), Has.Length.EqualTo(1), "the other build's files are gone");
            foreach (var f in Directory.GetFiles(dir)) { var x = File.ReadAllBytes(f); x[^1] ^= 1; File.WriteAllBytes(f, x); }
            store.Get("root", "cfg", "b2", parse, _ => { }, out var o5);
            Assert.That(o5.Source, Is.EqualTo("parse"), "a damaged file is parsed again, not half-read");
            Assert.That(store.Ensure("root", "cfg", "b2", parse), Is.False);
            Assert.That(store.Ensure("root", "cfg2", "b2", parse), Is.True);
            // a body damaged on disk (its header intact) is built again by the setup step, not left for a first open
            var path = store.PathOf("root", CacheStore.Key("root", "cfg2", "b2"));
            var y = File.ReadAllBytes(path); y[^1] ^= 1; File.WriteAllBytes(path, y);
            Assert.That(store.Has("root", CacheStore.Key("root", "cfg2", "b2")), Is.True, "the header still names the key");
            Assert.That(store.IsWhole("root", CacheStore.Key("root", "cfg2", "b2")), Is.False);
            Assert.That(store.Ensure("root", "cfg2", "b2", parse), Is.False, "a launch reads the header alone");
            CacheStore.CheckBodies = true;
            try
            {
                Assert.That(store.Ensure("root", "cfg2", "b2", parse), Is.True);
                Assert.That(store.Ensure("root", "cfg2", "b2", parse), Is.False);
            }
            finally { CacheStore.CheckBodies = false; }
            store.Get("root", "cfg2", "b2", parse, _ => { }, out var o6);
            Assert.That(o6.Source, Is.EqualTo("cache"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void AnUnfinishedWriteIsNeverReadAndItsFileIsRemoved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-leftover-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            var key = CacheStore.Key("atlas-a.dds", "cfg", "b1");
            var path = store.PathOf("atlas-a.dds", key);
            // a write stopped before its rename (a process killed in the setup step): a whole temporary file, no cache file
            CacheFile.Write(path + ".tmp", key, new byte[] { 1, 2, 3 });
            File.Move(path + ".tmp", path + ".tmp999999999");
            var mine = path + ".tmp" + Environment.ProcessId;
            File.WriteAllBytes(mine, new byte[] { 4 });
            Assert.That((store.Has("atlas-a.dds", key), store.Read("atlas-a.dds", key)), Is.EqualTo((false, (byte[])null)));
            Assert.That(store.RemoveLeftovers(), Is.EqualTo(1));
            Assert.That(File.Exists(path + ".tmp999999999"), Is.False);
            Assert.That(File.Exists(mine), Is.True, "a running process's write stays");
            Assert.That(store.Ensure("atlas-a.dds", "cfg", "b1", () => new byte[] { 5 }, b => b), Is.True, "the setup step builds it");
            Assert.That(store.Read("atlas-a.dds", key), Is.EqualTo(new byte[] { 5 }));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void StampsRehashAChangedFileAndForgetAGoneOne()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "a.m2d");
            File.WriteAllText(f, "one");
            var stamps = new Stamps(Path.Combine(dir, "stamps.tsv"));
            var h1 = stamps.Hash(f);
            Assert.That(h1, Is.EqualTo(Convert.ToHexString(System.Security.Cryptography.SHA1.HashData("one"u8)).ToLowerInvariant()));
            File.WriteAllText(f, "two!");
            var h2 = stamps.Hash(f);
            Assert.That(h2, Is.Not.EqualTo(h1));
            var link = Path.Combine(dir, "link.m2d");
            File.CreateSymbolicLink(link, f);
            Assert.That(stamps.Hash(link), Is.EqualTo(h2));
            Assert.That(File.ReadAllLines(Path.Combine(dir, "stamps.tsv")), Has.Length.EqualTo(1), "a link shares its target's line");
            Assert.That(stamps.Known(), Is.EquivalentTo(new[] { h2 }));
            File.Delete(f);
            Assert.That(stamps.Known(), Is.Empty);
        }
        finally { Directory.Delete(dir, true); }
    }
    static string Sha1(string s) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    [Test]
    public void StampsSeeAFileWrittenWithItsSizeAndWriteTimeKept()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "a.m2d");
            File.WriteAllText(f, "one");
            var stamps = new Stamps(Path.Combine(dir, "stamps.tsv"));
            Assert.That(stamps.Hash(f), Is.EqualTo(Sha1("one")));
            var when = File.GetLastWriteTimeUtc(f);
            System.Threading.Thread.Sleep(20);
            // written in place, the write time put back: the change time moved
            File.WriteAllText(f, "two");
            File.SetLastWriteTimeUtc(f, when);
            Assert.That(new FileInfo(f).Length, Is.EqualTo(3));
            Assert.That(stamps.Hash(f), Is.EqualTo(Sha1("two")));
            // replaced by another file of the same size and write time: a new inode
            var other = Path.Combine(dir, "b.tmp");
            File.WriteAllText(other, "six");
            File.SetLastWriteTimeUtc(other, when);
            File.Move(other, f, true);
            Assert.That(stamps.Hash(f), Is.EqualTo(Sha1("six")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void StampsRereadHashesTheBytesWhateverTheLineSays()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "a.m2d");
            File.WriteAllText(f, "one");
            var tsv = Path.Combine(dir, "stamps.tsv");
            var stamps = new Stamps(tsv);
            stamps.Hash(f);
            // a line whose stamp matches but whose hash is not the file's (a change no stamp sees)
            var wrong = Sha1("other");
            File.WriteAllLines(tsv, File.ReadAllLines(tsv).Select(l => l[..l.LastIndexOf('\t')] + "\t" + wrong));
            Assert.That(stamps.Hash(f), Is.EqualTo(wrong), "a matching stamp is trusted");
            Assert.That(stamps.Hash(f, reread: true), Is.EqualTo(Sha1("one")));
            Assert.That(stamps.Hash(f), Is.EqualTo(Sha1("one")), "the reread hash is the line's from then on");
            // an unchanged file reread leaves the file alone
            var before = File.GetLastWriteTimeUtc(tsv);
            System.Threading.Thread.Sleep(20);
            stamps.Hash(f, reread: true);
            Assert.That(File.GetLastWriteTimeUtc(tsv), Is.EqualTo(before));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Test]
    public void StampsWaitForAnotherProcessesSaveAndKeepItsLine()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.m2d");
            var b = Path.Combine(dir, "b.m2d");
            File.WriteAllText(a, "one");
            File.WriteAllText(b, "two");
            var tsv = Path.Combine(dir, "stamps.tsv");
            // the other process: holds the lock, saves its line for a, lets go
            var held = new FileStream(tsv + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var mine = System.Threading.Tasks.Task.Run(() => new Stamps(tsv).Hash(b));
            System.Threading.Thread.Sleep(300);
            Assert.That(mine.IsCompleted, Is.False, "the save waits for the lock");
            File.WriteAllLines(tsv, new[] { $"{Stamps.Resolve(a)}\t{Stamps.StampOf(Stamps.Resolve(a))}\t{Sha1("one")}" });
            held.Dispose();
            Assert.That(mine.Wait(TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(mine.Result, Is.EqualTo(Sha1("two")));
            var lines = File.ReadAllLines(tsv);
            Assert.That(lines, Has.Length.EqualTo(2), "the other process's line is kept");
            Assert.That(new Stamps(tsv).Known(), Is.EquivalentTo(new[] { Sha1("one"), Sha1("two") }));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void StampsGiveUpOnAHeldLockWithoutThrowing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var wait = Stamps.LockWait;
        try
        {
            var a = Path.Combine(dir, "a.m2d");
            File.WriteAllText(a, "one");
            var tsv = Path.Combine(dir, "stamps.tsv");
            File.WriteAllLines(tsv, new[] { $"{Stamps.Resolve(a)}\t{Stamps.StampOf(Stamps.Resolve(a))}\t{Sha1("one")}", $"{Path.Combine(dir, "gone")}\t1\t2\t3\t{Sha1("x")}" });
            Stamps.LockWait = TimeSpan.FromMilliseconds(100);
            using var held = new FileStream(tsv + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var b = Path.Combine(dir, "b.m2d");
            File.WriteAllText(b, "two");
            Assert.That(new Stamps(tsv).Hash(b), Is.EqualTo(Sha1("two")), "the hash is given, its line is not saved");
            Assert.That(File.ReadAllLines(tsv), Has.Length.EqualTo(2));
            Assert.That(new Stamps(tsv).Known(), Is.EquivalentTo(new[] { Sha1("one") }), "the gone file is not counted, its line is not dropped");
            Assert.That(File.ReadAllLines(tsv), Has.Length.EqualTo(2));
        }
        finally { Stamps.LockWait = wait; Directory.Delete(dir, true); }
    }

    [Test]
    public void StampsSweepTheTemporaryFileOfAStoppedSave()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-stamps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.m2d");
            File.WriteAllText(a, "one");
            var tsv = Path.Combine(dir, "stamps.tsv");
            var live = tsv + ".tmp" + Environment.ProcessId;   // this process: stays until its own save replaces it
            var dead = tsv + ".tmp2000000000";
            File.WriteAllText(dead, "x");
            new Stamps(tsv).Hash(a);
            Assert.That(File.Exists(dead), Is.False);
            Assert.That(File.Exists(tsv), Is.True);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void CacheStoreRemoveDropsTheFileAndRunningToleratesAnyPid()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            var key = CacheStore.Key("piece", "cfg", "b1");
            store.Write("piece", key, new byte[] { 1, 2, 3 });
            Assert.That(store.Has("piece", key), Is.True);
            store.Remove("piece", key);
            Assert.That(store.Has("piece", key), Is.False);
            store.Remove("piece", key);   // already gone: nothing happens
            Assert.That(CacheStore.Running(Environment.ProcessId), Is.True);
            Assert.That(CacheStore.Running(2000000000), Is.False);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void RecentlyTouchedSeesAFolderOrItsFilesWritten()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-touched-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "x.bin");
            File.WriteAllText(f, "x");
            var old = DateTime.UtcNow - TimeSpan.FromHours(1);
            File.SetLastWriteTimeUtc(f, old);
            Directory.SetLastWriteTimeUtc(dir, old);
            Assert.That(CacheStore.RecentlyTouched(dir, TimeSpan.FromMinutes(10)), Is.False);
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow);
            Assert.That(CacheStore.RecentlyTouched(dir, TimeSpan.FromMinutes(10)), Is.True, "a file written in place");
            File.SetLastWriteTimeUtc(f, old);
            File.WriteAllText(Path.Combine(dir, "y.bin"), "y");
            Assert.That(CacheStore.RecentlyTouched(dir, TimeSpan.FromMinutes(10)), Is.True, "a file added");
        }
        finally { Directory.Delete(dir, true); }
    }
    [Test]
    public void AFailedWriteLeavesNoFileAndAWriteSweepsDeadProcessesFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachefile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // the rename fails (a folder holds the name): the temporary file goes too
            var blocked = Path.Combine(dir, "blocked.bin");
            Directory.CreateDirectory(blocked);
            Directory.CreateDirectory(Path.Combine(blocked, "x"));
            Assert.Throws(Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>(), () => CacheFile.Write(blocked, "k", new byte[] { 1, 2, 3 }));
            Assert.That(Directory.GetFiles(dir), Is.Empty);
            // a stopped process's file of the piece is removed by the piece's next write; this process's and another piece's stay
            var store = new CacheStore(dir);
            var key = CacheStore.Key("root", "cfg", "b1");
            var dead = store.PathOf("root", key) + CacheFile.TmpMark + (int.MaxValue - 1);
            var mine = store.PathOf("root", "other key") + CacheFile.TmpMark + Environment.ProcessId;
            var otherPiece = store.PathOf("rootx", key) + CacheFile.TmpMark + (int.MaxValue - 1);
            foreach (var f in new[] { dead, mine, otherPiece }) File.WriteAllText(f, "partial");
            store.Write("root", key, new byte[] { 4, 5 });
            Assert.That(File.Exists(dead), Is.False);
            Assert.That(File.Exists(mine), Is.True);
            Assert.That(File.Exists(otherPiece), Is.True);
            Assert.That(store.Read("root", key), Is.EqualTo(new byte[] { 4, 5 }));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Test]
    public void AStoreListsItsFolderOnceForAllItsWrites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachelist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new CacheStore(dir);
            // another build's file of one piece, there before the first write
            var staleKey = CacheStore.Key("p7", "c", "b0");
            var stale = store.PathOf("p7", staleKey);
            CacheFile.Write(stale, staleKey, new byte[] { 1 });
            for (int i = 0; i < 200; i++) store.Write("p" + i, CacheStore.Key("p" + i, "c", "b1"), new byte[] { 2 });
            // another store of the folder: a piece whose configuration is the hash of its input keeps one file
            new CacheStore(dir).Write("p3", CacheStore.Key("p3", "c2", "b1"), new byte[] { 3 }, onlyConfig: true);
            Assert.That(CacheStore.Listings(dir), Is.EqualTo(1), "one listing of the folder, not one per write");
            Assert.That(File.Exists(stale), Is.False, "the other build's file went with its piece's write");
            Assert.That(File.Exists(store.PathOf("p3", CacheStore.Key("p3", "c", "b1"))), Is.False, "the piece's other configuration, written by this process, went");
            Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(200));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void FirstWritesFromManyThreadsListTheFolderOnce()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachelistmt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new CacheStore(dir);
            // a folder big enough that its listing outlasts the threads' start (a setup build's folder holds thousands)
            for (int i = 0; i < 4000; i++) File.WriteAllBytes(store.PathOf("q" + i, "k"), new byte[] { 1 });
            // the setup build's first writes come from Parallel.ForEach workers at once
            const int n = 16;
            using var start = new Barrier(n);
            var threads = new Thread[n];
            for (int t = 0; t < n; t++)
            {
                int me = t;
                threads[t] = new Thread(() => { start.SignalAndWait(); store.Write("w" + me, CacheStore.Key("w" + me, "c", "b1"), new byte[] { 2 }); });
                threads[t].Start();
            }
            foreach (var t in threads) t.Join();
            Assert.That(CacheStore.Listings(dir), Is.EqualTo(1), "one listing of the folder, not one per first writer");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void AFolderWithATrailingSeparatorSharesItsListing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachelistsep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = new CacheStore(dir);
            var b = new CacheStore(dir + Path.DirectorySeparatorChar);
            b.Write("x", CacheStore.Key("x", "c", "b1"), new byte[] { 0 });   // the second store's folder is listed first
            a.Write("p", CacheStore.Key("p", "c1", "b1"), new byte[] { 1 }, onlyConfig: true);
            // the second store's write of the piece sees the first store's file (one listing) and removes it
            b.Write("p", CacheStore.Key("p", "c2", "b1"), new byte[] { 2 }, onlyConfig: true);
            Assert.That(CacheStore.Listings(dir), Is.EqualTo(1));
            Assert.That(CacheStore.Listings(dir + Path.DirectorySeparatorChar), Is.EqualTo(1), "the same folder's listing");
            Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(2), "the other configuration's file of p went");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void StoresOfAFolderInTwoCasesKeepTheFileTheyWrote()
    {
        // a case-insensitive file system (Windows): the folders "Cx" and "cx" are one folder and share one listing; here they
        // are two folders, so the listed file of the first is the one the second one's write must recognise as its own
        var root = Path.Combine(Path.GetTempPath(), "ms2-cachecase-" + Guid.NewGuid().ToString("N"));
        var upper = Path.Combine(root, "Cx");
        var lower = Path.Combine(root, "cx");
        Directory.CreateDirectory(upper);
        Directory.CreateDirectory(lower);
        CacheStore.UseListedPathComparer(StringComparer.OrdinalIgnoreCase);
        try
        {
            var key = CacheStore.Key("p", "c1", "b1");
            var a = new CacheStore(upper);
            var b = new CacheStore(lower);
            a.Write("p", key, new byte[] { 1 }, onlyConfig: true);
            b.Write("p", key, new byte[] { 1 }, onlyConfig: true);
            Assert.That(File.Exists(a.PathOf("p", key)), Is.True, "the same file in another case is the file just written, not another configuration's");
        }
        finally
        {
            CacheStore.UseListedPathComparer(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void AStoreOfARelativeFolderKeepsTheFileItWrote()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cacherel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new CacheStore(Path.GetRelativePath(Environment.CurrentDirectory, dir));
            store.Write("p", CacheStore.Key("p", "c1", "b1"), new byte[] { 1 }, onlyConfig: true);
            store.Write("p", CacheStore.Key("p", "c2", "b1"), new byte[] { 2 }, onlyConfig: true);
            Assert.That(store.Read("p", CacheStore.Key("p", "c2", "b1")), Is.EqualTo(new byte[] { 2 }), "the write's own file stays");
            Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(1), "the other configuration's file went");
        }
        finally { Directory.Delete(dir, true); }
    }
    [Test]
    public void AnyCacheReadOrWriteFailureParsesTheTable()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-cachestore-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            string parse() => "parsed";
            // a writer that throws what no cache code expects: the parse is returned, the outcome says why nothing was written
            var a = store.Get("p", "c", "b", parse, _ => throw new NotSupportedException("writer"), b => "cached", (x, y) => null, out var o1);
            Assert.That((a, o1.Source), Is.EqualTo(("parsed", "parse")));
            Assert.That(o1.Diff, Does.StartWith("not written: NotSupportedException"));
            store.Get("p", "c", "b", parse, _ => new byte[] { 1 }, b => "cached", (x, y) => null, out _);
            // a reader that throws (a reader's bug on a whole file): parsed again
            var b = store.Get("p", "c", "b", parse, _ => new byte[] { 1 }, _ => throw new NullReferenceException(), (x, y) => null, out var o2);
            Assert.That((b, o2.Source), Is.EqualTo(("parsed", "parse")));
            Assert.That(o2.Diff, Does.StartWith("unreadable: NullReferenceException"));
            Assert.That(store.Get("p", "c", "b", parse, _ => new byte[] { 1 }, _ => "cached", (x, y) => null, out _), Is.EqualTo("cached"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
    public sealed class Holder { public object Boxed; }

    [Test]
    public void AValueNamedAsAnObjectIsRefusedNotRecursedInto()
    {
        Assert.Throws<NotSupportedException>(() => Snapshot.Write(new Holder { Boxed = new object() }));
        // a body naming a value's type as object (the same length as string's name): refused, not read as itself again
        var bytes = Snapshot.Write(new Holder { Boxed = "abc" });
        var from = System.Text.Encoding.UTF8.GetBytes("System.String, ");
        var to = System.Text.Encoding.UTF8.GetBytes("System.Object, ");
        int at = bytes.AsSpan().IndexOf(from);
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        to.CopyTo(bytes, at);
        Assert.Throws<InvalidDataException>(() => Snapshot.Read<Holder>(bytes));
    }

    public sealed class Sets
    {
        public readonly SortedSet<int> Jobs = new();
        public IReadOnlyList<int> Slots;
        public IReadOnlyList<int> Listed;
    }

    [Test]
    public void ASortedSetAndCollectionInterfaceFieldsReadBackAsWritten()
    {
        var a = new Sets { Slots = new[] { 3, 1, 2 }, Listed = new List<int> { 7 } };
        a.Jobs.Add(30); a.Jobs.Add(10);
        var b = Snapshot.Read<Sets>(Snapshot.Write(a));
        Assert.That(b.Jobs, Is.EqualTo(new[] { 10, 30 }));
        Assert.That(b.Slots, Is.TypeOf<int[]>().And.EqualTo(new[] { 3, 1, 2 }));
        Assert.That(b.Listed, Is.TypeOf<List<int>>().And.EqualTo(new[] { 7 }));
        Assert.That(Snapshot.Diff(a, b), Is.Null);
        b.Jobs.Add(20);
        Assert.That(Snapshot.Diff(a, b), Does.Contain("Jobs"));
        // an interface field holding a collection the snapshot does not write is refused at the write
        Assert.Throws<NotSupportedException>(() => Snapshot.Write(new Sets { Slots = System.Collections.Immutable.ImmutableList.Create(1) }));
    }
}
