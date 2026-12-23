using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

namespace Ms2.Ui.Tests;

/// <summary>
/// One pack set per data folder for the whole run, as the game keeps them (PackSet.Shared), so the per-pack-set caches (archive
/// indexes, tables keyed by pack set) are built once. Movies: one source per pack set for the whole run keeps the shared library
/// movies (the ones others import) with their code and layouts, and each fixture gets a source of its own over it
/// (<see cref="MovieSource.Scoped"/>) that keeps the movies the fixture opens and goes when the fixture ends. With a whole
/// source per fixture the suite held ~90 copies of the library layouts and fonts and peaked near 12 GB; with one run-long
/// source for everything it kept every movie the suite opened (~1.5 GB per data set by the middle of the run) and ran into
/// the heap limit. For fixtures that keep their pack set for the run; a test that disposes its pack set or needs fresh caches
/// opens its own.
/// </summary>
static class TestData
{
    static readonly ConcurrentDictionary<string, Lazy<PackSet>> packs = new(StringComparer.Ordinal);
    // by pack set, weakly: a pack set a test opened for itself goes with its movies once the test drops it
    static readonly ConditionalWeakTable<PackSet, Sources> movies = new();
    static readonly ConcurrentDictionary<(ITest Fixture, Type Owner), Lazy<object>> own = new();

    /// <summary>What is read of one pack set: the libraries, kept as long as the pack set, and each running fixture's source over them.</summary>
    sealed class Sources(MovieSource libraries)
    {
        public readonly MovieSource Libraries = libraries;
        public readonly ConcurrentDictionary<ITest, MovieSource> ByFixture = new();
    }

    static TestData() => DataFixtureAttribute.Ended += f =>   // parallel-ok: subscribed once by the static constructor; the handler only touches concurrent collections
    {
        foreach (var (_, s) in movies) s.ByFixture.TryRemove(f, out _);
        foreach (var k in own.Keys)
            if (k.Fixture == f) own.TryRemove(k, out _);
    };

    public static PackSet Packs(string dataDir) => packs.GetOrAdd(dataDir, d => new Lazy<PackSet>(() => new PackSet(d))).Value;

    /// <summary>The calling fixture's movie source over <paramref name="p"/>: the same one for every call from that fixture,
    /// gone when it ends; the libraries come from the run-long source of the pack set.</summary>
    public static MovieSource Movies(PackSet p)
    {
        var s = Run(p);
        return Fixture() is { } f ? s.ByFixture.GetOrAdd(f, _ => s.Libraries.Scoped()) : s.Libraries.Scoped();
    }

    static Sources Run(PackSet p) => movies.GetValue(p,
        k => new Sources(new MovieSource(n => k.FindByFileName("Resource/Gfx", n + ".gfx") is { } e ? k.Read("Resource/Gfx", e) : null)));

    /// <summary>What <paramref name="owner"/>'s helpers keep for the calling fixture, made once per fixture and gone when it ends. For a
    /// class whose helpers other fixtures use: a static it fills for them after its own tests have ended stays for the rest of the run.</summary>
    public static T PerFixture<T>(Type owner, Func<T> make) =>
        Fixture() is { } f ? (T)own.GetOrAdd((f, owner), _ => new Lazy<object>(() => make())).Value : make();

    // the fixture of the running test or setup; null outside one (a test case source being built)
    static ITest Fixture()
    {
        for (ITest t = TestExecutionContext.CurrentContext?.CurrentTest; t != null; t = t.Parent)
            if (t is TestFixture) return t;
        return null;
    }

    /// <summary>
    /// A source for one movie of a sweep over every movie: the movie itself, its code and layouts go with the source; the movies it
    /// imports (the shared libraries) come from the pack set's run-long source.
    /// </summary>
    public static MovieSource SweepSource(PackSet p, string movie) => Run(p).Libraries.Scoped();
}
