using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The field backdrop asks the minimap camera for a point's screen column every frame: the camera axes are built
/// on the stack, with no matrix made per ask.</summary>
public class MinimapInfoAllocTests
{
    const string Xml = """
        <ms2><minimap>
          <image name="./Data/Resource/Image/Map/Minimap/00000001.dds" left="455.75" right="1479.75" top="50" bottom="1074" />
          <frustum left="-16013" right="16013" top="10008.1" bottom="-10008.1" near="10" far="100000" ortho="true" />
          <screen left="0" right="1920" top="0" bottom="1200" />
          <camera position="-13474.386719, -13366.070313, 19641.191406" rotation="90.000000, 45.000000, -45.000000" />
        </minimap></ms2>
        """;

    static double sink;

    [Test]
    public void TheScreenColumnOfAPointMakesNoObject()
    {
        var m = MinimapInfo.Parse(XDocument.Parse(Xml));
        void Run()
        {
            for (int i = 0; i < 200; i++)
                if (m.ToScreenX(new Vec3(-900 + i, -900, 3150), out var x)) sink += x;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
        Assert.That(m.ToScreenX(new Vec3(-900, -900, 3150), out var col), Is.True);
        Assert.That(col, Is.EqualTo(509).Within(2), "the same column as before");
    }
}
