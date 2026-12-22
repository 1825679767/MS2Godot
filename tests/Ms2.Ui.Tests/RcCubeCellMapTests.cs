using System.Numerics;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// ResponseCube 0x0C clears a cell through CubeMapInformationService's FUN_1410c4b50: <see cref="CubeCellMap.RemoveCube"/>.
/// </summary>
public class RcCubeCellMapTests
{
    [Test]
    public void RemoveCubeDropsTheCellAndItsEntity()
    {
        var map = new CubeCellMap();
        int key = CubeCell.Key(4, 5, 6);
        Assert.That(map.AddMapCube((4, 5, 6), new Vector3(600, 750, 900)), Is.True);
        Assert.That((map.Count, map.EntityCount), Is.EqualTo((1, 1)));
        Assert.That(map.RemoveCube(key), Is.True, "RemoveCube reports whether a cube was there");
        Assert.That(map.HasCubeAtKey(key), Is.False);
        Assert.That((map.Count, map.EntityCount), Is.EqualTo((0, 0)));
        Assert.That(map.RemoveCube(key), Is.False, "a second removal finds none");
    }
}
