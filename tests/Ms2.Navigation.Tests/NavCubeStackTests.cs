using Ms2.Formats.Model;
using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>
/// Generated cubes (GeneratePhysX, 150 units) stacked into a solid block: only the block's top is walkable. A cube's top
/// with another cube on it has the upper cube's half-height face 0.75 m above it, below the agent height, as in the server's
/// navmesh mapper. A pocket realm built of floor cubes stacked over 100 high had a walkable layer per cube; past Recast's 62
/// layers in a cell its build failed after 20-45 s on the loading screen and the field had no navmesh.
/// </summary>
public class NavCubeStackTests
{
    [Test]
    public void AStackOfCubesIsWalkableOnTopOnly()
    {
        const int Side = 3, Height = 70;   // more cubes in a column than Recast's 62 layers
        var g = new NavGeometry();
        var r = Xform.Identity.R;
        for (int x = 0; x < Side; x++)
            for (int y = 0; y < Side; y++)
                for (int z = 0; z < Height; z++)
                    g.AddBox(new Xform(new Vec3(x * 150, y * 150, z * 150), r, 1), 150, 150, 150, 0, 0);

        var mesh = NavMeshBuilder.Build(g);
        Assert.That(mesh, Is.Not.Null);
        float top = NavConfig.ToNav(0, 0, Height * 150).Y, lowest = float.MaxValue;
        int polys = 0;
        for (int t = 0; t < mesh.GetMaxTiles(); t++)
        {
            var data = mesh.GetTile(t)?.data;
            if (data?.header == null) continue;
            polys += data.header.polyCount;
            for (int v = 0; v < data.header.vertCount; v++) lowest = Math.Min(lowest, data.verts[v * 3 + 1]);
        }
        TestContext.Out.WriteLine($"{polys} polygons, lowest vertex {lowest:0.00} m, block top {top:0.00} m");
        Assert.That(polys, Is.GreaterThan(0), "the block's top is walkable");
        Assert.That(lowest, Is.GreaterThan(top - 0.5f), "no polygon on a buried cube's top");
    }
}
