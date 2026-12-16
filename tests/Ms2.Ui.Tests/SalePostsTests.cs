using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A field's sale posts by plot (ff8, FUN_1410cf160 / FUN_1410bbf20, cubemapinformationservice_3.cpp:4026-4032, 3189-3192)
/// and where a plot owner change plays the sale effect (FUN_1410c4240 :2544-2550, FUN_1410c44b0 :2578-2584).
/// </summary>
public class SalePostsTests
{
    static readonly FlatModel Post = new() { Name = "ugc_fi_prop_forsaleA_01_", Mixins = { "MS2SalePost", "MS2CubeProp" } };
    static readonly FlatModel Prop = new() { Name = "MS2CubeProp" };

    static FieldEntity Entity(FlatModel flat, string name, string group, Vec3 pos = default)
    {
        var raw = new XEntity { Id = name, ModelName = flat.Name, Name = name };
        raw.Props["Position"] = $"{pos.X}, {pos.Y}, {pos.Z}";
        if (group != null) raw.Props["CubeSalableGroup"] = group;
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    [Test]
    public void OnlySalePostsAreKeptByTheirGroupAndALaterOneTakesThePlace()
    {
        var a = Entity(Post, "A", "3");
        var b = Entity(Post, "B", "3");
        var c = Entity(Post, "C", null);
        var posts = new SalePosts(new List<FieldEntity> { Entity(Prop, "Cube", "4"), a, b, c });
        Assert.That(posts.Count, Is.EqualTo(2));
        Assert.That(posts.Of(3), Is.SameAs(b), "FUN_1410bbf20 assigns ff8[group]");
        Assert.That(posts.Of(0), Is.SameAs(c), "no CubeSalableGroup reads as 0");
        Assert.That(posts.Of(4), Is.Null, "not a sale post");
    }

    [Test]
    public void TheEffectPlaysOnlyWhenTheOwnerChangedAndThePlotHasAPostWithAModel()
    {
        var a = Entity(Post, "A", "3");
        a.Raw.Props["NifAsset"] = "urn:gamebryo-scenegraph:ugc_fi_prop_forsaleA_01";
        var bare = Entity(Post, "B", "4");
        var posts = new SalePosts(new List<FieldEntity> { a, bare });
        Assert.That(posts.EffectAt(3, true), Is.SameAs(a));
        Assert.That(posts.EffectAt(3, false), Is.Null, "an owned pair returns before the effect, and so does a release without an owner");
        Assert.That(posts.EffectAt(5, true), Is.Null, "no post (ff8.find fails)");
        // AttachToOwnerNode (nifeffectparam.cpp:1044-1069) takes no transform without the post's scene root: the client's
        // effect goes to the world origin, not to the plot
        Assert.That(posts.Of(4), Is.SameAs(bare));
        Assert.That(posts.EffectAt(4, true), Is.Null, "a post with an empty NifAsset has no scene root");
    }

    [TestCase(150f, 255f)]   // KMS & GMS2 ConstructUgcDistance = 150: 150 * (3 * 0.003921569) >= 1.0 -> clamped to 255
    [TestCase(0f, 0f)]
    [TestCase(-10f, 0f)]
    [TestCase(10f, 30f)]     // 10 * 3 * 0.003921569 * 255 + 0.5 -> 30
    public void ConstructSearchRadiusMatchesMs2ColorScaling(float distance, float expected) =>
        Assert.That(SalePosts.ConstructSearchRadius(distance), Is.EqualTo(expected));

    [Test]
    public void NearestGroupFindsClosestSalePostStrictlyWithinRadiusWithZeroAllocation()
    {
        var far = Entity(Post, "A", "3", new Vec3(300, 0, 0));
        var edge = Entity(Post, "B", "4", new Vec3(255, 0, 0));
        var near = Entity(Post, "C", "13", new Vec3(200, 0, 0));
        var closer = Entity(Post, "D", "14", new Vec3(100, 0, 0));
        var posts = new SalePosts(new List<FieldEntity> { far, edge, near, closer });

        float radius = SalePosts.ConstructSearchRadius(150f);
        Assert.That(radius, Is.EqualTo(255f));
        Assert.That(posts.NearestGroup(Vector3.Zero, radius), Is.EqualTo(14), "picks closest post within radius");
        Assert.That(posts.NearestGroup(new Vector3(170, 0, 0), radius), Is.EqualTo(13), "picks group 13 when closer than 14");
        Assert.That(posts.NearestGroup(new Vector3(1000, 0, 0), radius), Is.EqualTo(0), "returns 0 when no post is in range");
        // Strictly less than radius (cubemapinformationservice_3.cpp:3317: fD < fDist)
        var onlyEdge = new SalePosts(new List<FieldEntity> { edge });
        Assert.That(onlyEdge.NearestGroup(Vector3.Zero, 255f), Is.EqualTo(0), "exact boundary distance is excluded");
        Assert.That(onlyEdge.NearestGroup(new Vector3(0.1f, 0, 0), 255f), Is.EqualTo(4), "strictly inside boundary is included");

        // Exact-distance tie keeps the lower group id (std::map ff8 ascending order + Unk_DkNearer)
        var tieHigh = Entity(Post, "TH", "14", new Vec3(100, 0, 0));
        var tieLow = Entity(Post, "TL", "3", new Vec3(-100, 0, 0));
        var tied = new SalePosts(new List<FieldEntity> { tieHigh, tieLow });
        Assert.That(tied.NearestGroup(Vector3.Zero, radius), Is.EqualTo(3), "exact distance tie prefers smaller group id");

        // Closest post with missing CubeSalableGroup (group 0) wins over farther non-zero groups
        var zeroClosest = Entity(Post, "Z", null, new Vec3(50, 0, 0));
        var withZero = new SalePosts(new List<FieldEntity> { closer, zeroClosest });
        Assert.That(withZero.NearestGroup(Vector3.Zero, radius), Is.EqualTo(0), "closest post with group 0 is not overridden by farther group");

        // Zero-allocation check across tiered-compilation windows (tests/Shared/Alloc.cs)
        int g = 0;
        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++) g = posts.NearestGroup(Vector3.Zero, radius);
        });
        Assert.That(g, Is.EqualTo(14));
        Assert.That(bytes, Is.Zero, "NearestGroup must not allocate");
    }

    [Test]
    public void ReadConstructUgcDistanceDoesNotLatchZeroWhenConstantsAreNull()
    {
        float? cached = null;
        int calls = 0;
        Assert.That(SalePosts.ReadConstructUgcDistance(ref cached, () => { calls++; return null; }), Is.EqualTo(0f));
        Assert.That(cached, Is.Null, "null constants must not latch 0");
        Assert.That(calls, Is.EqualTo(1));

        var loaded = new ClientConstants(new Dictionary<string, string> { ["ConstructUgcDistance"] = "150" });
        Assert.That(SalePosts.ReadConstructUgcDistance(ref cached, () => { calls++; return loaded; }), Is.EqualTo(150f));
        Assert.That(cached, Is.EqualTo(150f));
        Assert.That(calls, Is.EqualTo(2));

        // Subsequent calls return the cached value without re-reading constants
        Assert.That(SalePosts.ReadConstructUgcDistance(ref cached, () => { calls++; return null; }), Is.EqualTo(150f));
        Assert.That(calls, Is.EqualTo(2));
    }
}

/// <summary>The sale effect (<see cref="SalePosts.EffectKey"/>): the common resource row the client's m_strSaleEffect loads.</summary>
[DataFixture]
public class SalePostEffectDataTests
{
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheSaleEffectIsInTheCommonResource(string env)
    {
        string fx = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").CommonResource(SalePosts.EffectKey);
        TestContext.Out.WriteLine($"{env}: {SalePosts.EffectKey} = {fx}");
        Assert.That(fx, Is.Not.Empty);
    }
}
