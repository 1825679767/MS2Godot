using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DotRecast.Recast;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>
/// The Recast build is kept from the DotRecast release but changed to allocate less (struct spans on a free list, compact spans
/// written in place). These tests pin its output: the saved navmesh of a set of fields is byte-equal to what the unchanged release
/// built, on every data set (the fields' geometry is the same on all of them), and the build stays within an allocation bound the
/// release's per-span objects broke.
/// </summary>
[DataFixture]
public class NavMeshOutputTests
{
    /// <summary>Field, SHA-256 of its navigation geometry (vertices, triangles, areas), SHA-256 of the saved navmesh the
    /// DotRecast 2024.2.3 release built from that geometry, given the triangles and areas NavMeshBuilder.Build gives Recast
    /// (sorted bottom up). The release also built 80000010_bonus to the same bytes as this build (87 s against 7).</summary>
    static readonly (string Field, string Geometry, string Navmesh)[] Fields =
    {
        ("02000062_tw_lith",
            "3574f1235ef152c660bc40eda8196c158657f713c08621d5c6e15e93c071daf6",
            "42dde8c7cb0fec577f71aa2b78bb00e393e0f35b2d27eeb0989df8dfc5b21f2f"),
        ("02000076_tw_henesysvillage",
            "0bd3b2e948770a879f180a09fc210a84cca013b192c5a4c986235c9989eeb457",
            "66cef3190f830f5f800c8a8ed3e0fdb8ca4a402fd92715abe0eac4fd53706960"),
        ("02000292_bf",
            "856d84c6b2d99d22159daed8562856c6ca65c3800a655c83a8632970884890ce",
            "2e7aaa7ed1a72750b5779f0e253faa746463d1531f9bcff4342edd4cca6b288e"),
        ("02000432_bf",
            "c1e90f28a2c7ebd034224493ea50f7781f9b41baedca7385437b6564c7ca7b6d",
            "5efc4f4670782b09929138d72999a9a12e9790638fc3ddd64b512ad694852482"),
    };

    static (PackSet packs, NifSpec spec) Data()
    {
        var data = DataSets.Dir();
        var xml = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(data)) Assert.Ignore("MS2_DATA is not set");
        if (string.IsNullOrEmpty(xml) || !File.Exists(xml)) Assert.Ignore("MS2_NIFXML is not set");
        return (new PackSet(data), new NifSpec(xml));
    }

    static NavGeometry Geometry(PackSet packs, NifSpec spec, string field)
    {
        var flats = new FlatLibrary(packs);
        return NavGeometry.Build(packs, AssetIndex.For(packs), spec, FieldMap.Load(packs, flats, field));
    }

    static string Sha(NavGeometry g)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(g.Verts)));
        h.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(g.Tris)));
        h.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(g.Areas)));
        return Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
    }

    [Test]
    public void SpansAreValues()
    {
        Assert.That(typeof(RcSpan).IsValueType, Is.True, "a class span is one heap object per span (millions per field)");
        Assert.That(typeof(RcCompactSpan).IsValueType, Is.True);
        Assert.That(typeof(RcSpan).Assembly.GetType("DotRecast.Recast.RcCompactSpanBuilder"), Is.Null,
            "compact spans are written in place, not built through a builder object each");
    }

    [Test]
    [GameData]
    public void SavedNavmeshIsTheReleasesBytes()
    {
        var (packs, spec) = Data();
        var dir = Path.Combine(Path.GetTempPath(), "ms2nav-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Multiple(() =>
            {
                foreach (var (field, geometry, navmesh) in Fields)
                {
                    var g = Geometry(packs, spec, field);
                    var gsha = Sha(g);
                    var file = Path.Combine(dir, field + ".navmesh");
                    NavMeshBuilder.Save(NavMeshBuilder.Build(g), file);
                    var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
                    TestContext.Out.WriteLine($"{field} geometry {gsha} navmesh {sha}");
                    Assert.That(gsha, Is.EqualTo(geometry),
                        $"{field}: the navigation geometry differs from the one the pinned navmesh was built from (a geometry change, not a Recast one): rebuild the pin with the unchanged release");
                    Assert.That(sha, Is.EqualTo(navmesh), $"{field}: same geometry, different navmesh: the Recast build's output changed");
                }
            });
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>The release allocated 531 MB building 02000292_bf (a class object per span, a builder per compact span); the struct
    /// spans take 212 MB. Run with -c Release.</summary>
    [Test]
    [GameData]
    public void BuildAllocationStaysBounded()
    {
        var (packs, spec) = Data();
        var g = Geometry(packs, spec, "02000292_bf");
        NavMeshBuilder.Build(g);   // warm
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var mesh = NavMeshBuilder.Build(g);
        long mb = (GC.GetAllocatedBytesForCurrentThread() - a0) >> 20;
        TestContext.Out.WriteLine($"02000292_bf build allocated {mb} MB");
        Assert.That(mesh, Is.Not.Null);
        Assert.That(mb, Is.LessThan(320));
    }
}
