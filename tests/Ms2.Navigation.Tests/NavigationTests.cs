using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

[DataFixture]
public class NavigationTests
{
    const string Tria = "02000001_tw_tria";

    static (PackSet packs, NifSpec spec) Data()
    {
        var data = DataSets.Dir();
        var xml = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(xml)) xml = SubmoduleNifXml();
        if (string.IsNullOrEmpty(data)) Assert.Ignore("MS2_DATA is not set");
        if (string.IsNullOrEmpty(xml) || !File.Exists(xml)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return (new PackSet(data), new NifSpec(xml));
    }

    /// <summary>external/nifxml/nif.xml of the repo holding the test assembly (git submodule), or null.</summary>
    static string SubmoduleNifXml()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln")))
            {
                var f = Path.Combine(d.FullName, "external", "nifxml", "nif.xml");
                return File.Exists(f) ? f : null;
            }
        return null;
    }

    [Test]
    public void ConfigRoundTrip()
    {
        var p = NavConfig.ToNav(150, 300, 75);
        Assert.That(p.X, Is.EqualTo(1.5f).Within(1e-6));
        Assert.That(p.Y, Is.EqualTo(0.75f).Within(1e-6));
        Assert.That(p.Z, Is.EqualTo(-3f).Within(1e-6));
        var (x, y, z) = NavConfig.FromNav(p);
        Assert.That((x, y, z), Is.EqualTo((150.0, 300.0, 75.0)).Within(1e-3));
    }

    [Test]
    public void FlatFloorGivesPath()
    {
        // a 20 m x 20 m slab, 1 m thick: a path across it is a straight line and its closest point sits on the top
        var g = new NavGeometry();
        float[] c = { -10, 0, -10, 10, 0, -10, 10, 0, 10, -10, 0, 10, -10, -1, -10, 10, -1, -10, 10, -1, 10, -10, -1, 10 };
        g.Verts.AddRange(c);
        g.Tris.AddRange(new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7 });
        g.Areas.AddRange(new[] { 0, 0, 0, 0 });
        var mesh = NavMeshBuilder.Build(g);
        Assert.That(mesh, Is.Not.Null);
        var nav = FieldNavigation.FromMesh("slab", mesh);
        var path = nav.FindPath(-500, -500, 0, 500, 500, 0);
        Assert.That(path, Is.Not.Null);
        Assert.That(path.Count, Is.GreaterThanOrEqualTo(2));
        var cp = nav.ClosestPoint(0, 0, 300);   // 3 m above: on the floor
        Assert.That(cp, Is.Not.Null);
    }

    [Test]
    [GameData]
    public void TriaBuildsAndFindsPath()
    {
        var (packs, spec) = Data();
        var flats = new FlatLibrary(packs);
        var nav = FieldNavigation.Build(packs, AssetIndex.For(packs), spec, flats, Tria);
        Assert.That(nav, Is.Not.Null, "Tria has navigation geometry");

        // spawn point of the field: the first PC spawn entity, snapped to the mesh
        var map = FieldMap.Load(packs, flats, Tria);
        var spawn = map.Entities.FirstOrDefault(e => e.ModelName == "SpawnPointPC");
        Assert.That(spawn, Is.Not.Null);
        var p = spawn.Position;
        var on = nav.ClosestPoint(p.X, p.Y, p.Z);
        Assert.That(on, Is.Not.Null, "spawn point lies on the navmesh");
        TestContext.Out.WriteLine($"spawn {p.X:F0},{p.Y:F0},{p.Z:F0} -> {on.Value.x:F0},{on.Value.y:F0},{on.Value.z:F0}");

        // some portal of the field is reachable from the spawn point over the mesh
        int found = 0, tried = 0;
        foreach (var portal in map.Entities.Where(e => e.HasMixin("Portal")).Take(20))
        {
            var q = portal.Position;
            var to = nav.ClosestPoint(q.X, q.Y, q.Z);
            if (to == null) continue;
            tried++;
            var path = nav.FindPath(on.Value.x, on.Value.y, on.Value.z, to.Value.x, to.Value.y, to.Value.z);
            if (path != null && path.Count >= 2) found++;
        }
        TestContext.Out.WriteLine($"portals on the mesh {tried}, reachable {found}");
        Assert.That(found, Is.GreaterThan(0));
    }

    /// <summary>
    /// A navmesh build is seconds of CPU and hundreds of MB of allocations. Nothing in the game needs one but the debug
    /// view, so only switching that on builds one: no field load, no setup step and no loading screen does.
    /// </summary>
    [Test]
    public void OnlyTheDebugViewBuildsANavmesh()
    {
        var game = GameDir();
        var users = Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}tests{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("FieldNavigation", StringComparison.Ordinal)).Select(Path.GetFileName);
        Assert.That(users, Is.EqualTo(new[] { "NavDebug.cs" }));
        var text = File.ReadAllText(Path.Combine(game, "scripts", "NavDebug.cs"));
        int toggle = text.IndexOf("public void Toggle()", StringComparison.Ordinal);
        Assert.That(text.LastIndexOf("FieldNavigation.Build(", StringComparison.Ordinal), Is.GreaterThan(toggle));
        Assert.That(text.IndexOf("FieldNavigation.Build(", StringComparison.Ordinal), Is.GreaterThan(toggle), "the build starts when the view is switched on");
        Assert.That(File.ReadAllText(Path.Combine(game, "scripts", "Field.cs")), Does.Not.Contain("nav.Loaded"), "the loading screen waits for no navmesh");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Navigation")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null;
    }
}
