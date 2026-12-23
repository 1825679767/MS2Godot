using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>A timeline places an image by the name a movie exports it under: AvmSprite::AddDisplayObject (@0x1424e7140, sfr_as3_16z.cpp:1553).</summary>
public class ExportedImagePlacementTests
{
    static JsonObject Placed(string cls, string name, int depth) => new()
    {
        ["depth"] = depth, ["id"] = null, ["name"] = name, ["class"] = cls, ["first"] = 0, ["kind"] = "class",
        ["matrix"] = new JsonObject { ["x"] = 5.0, ["y"] = 7.0 }, ["moves"] = new JsonArray(),
    };

    static (Player P, AsContainer Root) Open(Func<string, string, (double, double)?> size, params JsonObject[] children)
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject
            {
                ["3"] = new JsonObject { ["kind"] = "sprite", ["class"] = "badge", ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray() } },
            },
            ["root"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(children) },
        };
        var p = new Player(rt, layout) { ExportedImageSize = size };
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        return (p, (AsContainer)p.Root);
    }

    [TestCase("icon_new.png")]
    [TestCase("Spark_F_16")]
    public void AnExportedImageIsABitmapOfItsOwnSize(string name)
    {
        var asked = new List<(string, string)>();
        var (p, root) = Open((movie, n) => { asked.Add((movie, n)); return n == name ? (24, 13) : null; }, Placed(name, "m_new", 1));
        Assert.That(root.numChildren, Is.EqualTo(1));
        Assert.That(root.getChildAt(0), Is.TypeOf<AsBitmap>());
        var b = (AsBitmap)root.getChildAt(0);
        Assert.That((b.bitmapData.width, b.bitmapData.height), Is.EqualTo((24, 13)));
        Assert.That(b.bitmapData.ImageScope, Is.SameAs(p.Main), "the movie the name is looked up from");
        Assert.That(b.bitmapData.ImageName, Is.EqualTo(name));
        Assert.That((b.x, b.y, b.name), Is.EqualTo((5.0, 7.0, "m_new")));
        Assert.That(asked, Is.All.EqualTo((p.Main.Key, name)));
        var copy = b.bitmapData.clone();
        Assert.That((copy.ImageScope, copy.ImageName), Is.EqualTo((p.Main, name)), "a copy shows the same image");
    }

    /// <summary>The library part of a movie's layout names the images the movie uses beside its symbols, with no symbol under their id.</summary>
    [Test]
    public void AnImageOfALibraryIsABitmapToo()
    {
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(),
            ["library"] = new JsonObject
            {
                ["images"] = new JsonObject { ["classes"] = new JsonObject { ["Spark_F_16"] = 9 }, ["symbols"] = new JsonObject() },
            },
            ["root"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(Placed("Spark_F_16", "m_new", 1)) },
        };
        var p = new Player(new Runtime(), layout) { ExportedImageSize = (_, _) => (24, 13) };
        Runtime.Current = p.RT;
        Assert.That(p.Start(), Is.True);
        Assert.That(((AsContainer)p.Root).getChildAt(0), Is.TypeOf<AsBitmap>());
    }

    [Test]
    public void ASymbolOfTheNameComesFirst()
    {
        var (_, root) = Open((_, _) => (24, 13), Placed("badge", "m_badge", 1));
        Assert.That(root.getChildAt(0), Is.Not.InstanceOf<AsBitmap>());
    }

    [Test]
    public void AFileNameNoMovieExportsStaysAFilePicture()
    {
        var (_, root) = Open((_, _) => null, Placed("other.png", "m_other", 1));
        var b = (AsBitmap)root.getChildAt(0);
        Assert.That((b.bitmapData.Source, b.bitmapData.ImageScope), Is.EqualTo(("other.png", (SymbolScope)null)));
    }
}
