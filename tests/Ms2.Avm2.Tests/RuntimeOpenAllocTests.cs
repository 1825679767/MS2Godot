using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// Every dialog open makes a new runtime: the flash classes are bound into it and the movie's and its imports' ABC blocks
/// are loaded. These count what that costs on its own, after the per-process caches are warm: the bytes and time of a new
/// runtime with the flash classes, and of a second open of a dialog movie (the first one fills the caches).
/// </summary>
[DataFixture]
public class RuntimeOpenAllocTests
{
    [Test]
    public void NewRuntimeWithFlashClasses()
    {
        static void New() { var rt = new Runtime(); Player.InstallFlash(rt); }
        New();
        long bytes = Alloc.Least(New);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) New();
        double ms = sw.Elapsed.TotalMilliseconds / 20;
        TestContext.WriteLine($"new runtime + flash classes: {bytes} B, {ms:F3} ms");
        Assert.That(bytes, Is.LessThan(960_000));   // 920096 B (Release); 1052608 B while each subclass copied its base's binding arrays, more while each native global and constant copied every slot
    }

    [Test]
    [GameData]
    public void SecondOpenOfADialog()
    {
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        var src = new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        void Open() => src.Open("uiquestdialog", r => r.Budget = 20_000_000);
        Open();
        long bytes = Alloc.Least(Open);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++) Open();
        double ms = sw.Elapsed.TotalMilliseconds / 10;
        TestContext.WriteLine($"second open of uiquestdialog: {bytes} B, {ms:F3} ms");
        Assert.That(bytes, Is.LessThan(1_850_000));   // 1747648 B (Release); 2589464 B while every loaded script's traits were bound at load
    }

    /// <summary>A dialog's movie and its imports load hundreds of scripts and run a few dozen: a script's traits are bound
    /// when it is first used (its definition looked up, or run as the entry script), never at load.</summary>
    [Test]
    [GameData]
    public void OnlyUsedScriptsBindTheirTraits()
    {
        var packs = new PackSet(DataSets.Dir());
        var src = new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        var (rt, player) = src.Open("uiquestdialog", r => r.Budget = 20_000_000);
        player.External = (n, a) => null;
        player.Start();
        int loaded = 0, bound = 0, started = 0;
        foreach (var ctx in rt.Abcs)
            foreach (var so in ctx.Scripts)
            {
                loaded++;
                if (so.Traits != null) bound++;
                if (so.Started) started++;
                Assert.That(so.Traits != null, Is.EqualTo(so.Started), $"{ctx.Label} script {ctx.Scripts.IndexOf(so)}");
            }
        TestContext.WriteLine($"uiquestdialog: {loaded} scripts loaded, {bound} bound, {started} started");
        Assert.That(started, Is.GreaterThan(0));
        Assert.That(bound, Is.LessThan(loaded / 4), "the scripts' traits were bound at load");
    }

    /// <summary>A dialog that opens on its own in play (the revival dialog) is warmed on a worker thread while the field
    /// loads: its first open then reads no movie and costs what a second open costs (no parse, no ABC parse, no layout).</summary>
    [Test]
    [GameData]
    public void AWarmedDialogsFirstOpenCostsASecondOpen()
    {
        var packs = new PackSet(DataSets.Dir());
        int reads = 0;
        byte[] Read(string k) { Interlocked.Increment(ref reads); return packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null; }
        const string movie = "uirevivaldialog";
        if (Read(movie) == null) Assert.Ignore("no " + movie);
        var src = new MovieSource(Read);
        System.Threading.Tasks.Task.Run(() => src.Warm(movie)).Wait();
        int warmed = reads;
        long first = GC.GetAllocatedBytesForCurrentThread();
        src.Open(movie, r => r.Budget = 20_000_000);
        first = GC.GetAllocatedBytesForCurrentThread() - first;
        int afterOpen = reads;
        long second = Alloc.Least(() => src.Open(movie, r => r.Budget = 20_000_000));
        TestContext.WriteLine($"{movie}: {warmed - 1} movies read by the warm, first open {first} B, second open {second} B");
        Assert.That(afterOpen, Is.EqualTo(warmed), "the first open read a movie the warm left out");
        Assert.That(first, Is.LessThan(second * 5 / 4), "the first open parsed what the warm should have");
    }

    /// <summary>The libraries a dialog imports (the name tags, the shared components) are read on a worker thread while the
    /// field loads, as an import reads them: the first open of a dialog that imports only those then reads its own movie
    /// and builds no library layout on the opening thread.</summary>
    [Test]
    [GameData]
    public void AWarmedLibraryIsNotReadOrBuiltByTheFirstOpen()
    {
        var packs = new PackSet(DataSets.Dir());
        int reads = 0;
        byte[] Read(string k) { Interlocked.Increment(ref reads); return packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null; }
        const string movie = "uimyinfodialog";
        var m = Read(movie) is { } b ? Ms2.Swf.SwfMovie.ParseLight(b) : null;
        if (m == null) Assert.Ignore("no " + movie);
        var libs = m.Imports.Select(g => System.IO.Path.GetFileNameWithoutExtension(g.Url)).ToList();
        var src = new MovieSource(Read);
        System.Threading.Tasks.Task.Run(() => { foreach (var k in libs) src.WarmLibrary(k); }).Wait();
        int warmed = reads;
        long layouts = GC.GetAllocatedBytesForCurrentThread();
        foreach (var k in libs) src.Layout(k);
        layouts = GC.GetAllocatedBytesForCurrentThread() - layouts;
        src.Open(movie, r => r.Budget = 20_000_000);
        TestContext.WriteLine($"{movie}: imports {string.Join(",", libs)}, {warmed - 1} movies read by the warm, library layouts after it {layouts} B, open read {reads - warmed}");
        Assert.That(layouts, Is.LessThan(16 * 1024), "a library layout was built after the warm");
        Assert.That(reads - warmed, Is.EqualTo(1), "the open read a library the warm left out");
    }

    [Test]
    public void ABlockLoadedTwiceIntoOneRuntimeHasItsOwnPrivateNamespaces()
    {
        // the namespaces are kept per block for the process; a second load into the same runtime must not share the first
        // load's private namespace (each load's private members are its own), while a load into another runtime may
        var abc = new Ms2.Swf.Abc.AbcFile
        {
            Ints = new int[1], Uints = new uint[1], Doubles = new double[1], Strings = new[] { "", "p", "pkg" },
            Namespaces = new[] { new Ms2.Swf.Abc.Namespace { Name = "*" }, new Ms2.Swf.Abc.Namespace { Kind = 0x05, Name = "p" },
                                 new Ms2.Swf.Abc.Namespace { Kind = 0x16, Name = "pkg" } },
            NsSets = new[] { System.Array.Empty<int>() }, Multinames = new[] { new Ms2.Swf.Abc.Multiname { Kind = 0, Name = "*" } },
            Methods = new Ms2.Swf.Abc.MethodInfo[0], Instances = new Ms2.Swf.Abc.InstanceInfo[0],
            Classes = new Ms2.Swf.Abc.ClassInfo[0], Scripts = new Ms2.Swf.Abc.ScriptInfo[0], Hash = "load-twice-test",
        };
        var rt = new Runtime();
        var first = rt.Load(abc, "m:a");
        var second = rt.Load(abc, "m:b");
        Assert.That(first.NsAt(1).Kind, Is.EqualTo(NsKind.Private));
        Assert.That(second.NsAt(1), Is.Not.SameAs(first.NsAt(1)));
        Assert.That(second.NsAt(2), Is.SameAs(first.NsAt(2)));
        var other = new Runtime().Load(abc, "m:a");
        Assert.That(other.NsAt(1).Kind, Is.EqualTo(NsKind.Private));
    }
}
