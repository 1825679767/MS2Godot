using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The loads a Loader has waiting, as MovieRoot keeps them: unload, unloadAndStop and close cancel them
/// (MovieRoot::UnloadMovie @0x1425305f0), a load over content unloads that first (Loader::load @0x14244fe10), an "unload"
/// goes out with or without content, and a later image is the one on top.
/// </summary>
public class LoaderQueueTests
{
    static (Runtime, Player, AsLoader, List<string> Heard) Started()
    {
        var rt = new Runtime();
        var p = new Player(rt, new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        });
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        p.ImageSize = u => u.Contains("missing") ? null : (32, 32);
        var l = (AsLoader)rt.GetClass("flash.display.Loader").Construct();
        ((AsContainer)p.Root).addChild(l);
        var heard = new List<string>();
        foreach (var n in new[] { "init", "complete", "ioError", "unload" })
            l.contentLoaderInfo.addEventListener(n, new AsPlainFunction(rt, new NativeMethod(n, (s, a) => { heard.Add(n); return Rt.Undef; })));
        return (rt, p, l, heard);
    }

    static AsObject Request(Runtime rt, string url) => (AsObject)rt.GetClass("flash.net.URLRequest").Construct(url);
    static string Shown(AsLoader l) => string.Join("|", l.Children.OfType<AsBitmap>().Select(b => b.bitmapData?.Source));

    [TestCase("unload"), TestCase("unloadAndStop"), TestCase("close")]
    public void UnloadAndCloseCancelTheWaitingLoad(string how)
    {
        var (rt, p, l, heard) = Started();
        l.load(Request(rt, "img://a.png"));
        if (how == "unload") l.unload(); else if (how == "close") l.close(); else l.unloadAndStop();
        p.Tick(); p.Tick();
        Assert.That(Shown(l), Is.Empty);
        Assert.That(heard, Is.EqualTo(new[] { "unload" }), "no init or complete of a canceled load");
    }

    [TestCase("img://a.png", "img://b.png"), TestCase("a.png", "b.png")]
    public void ALoadAfterAnUnloadInTheSameFrameIsTheOneShown(string first, string second)
    {
        var (rt, p, l, heard) = Started();
        l.load(Request(rt, first)); l.unload(); l.load(Request(rt, second));
        p.Tick();
        Assert.That(Shown(l), Is.EqualTo(second));
        Assert.That(heard, Is.EqualTo(new[] { "unload", "init", "complete" }));
        Assert.That(l.content, Is.SameAs(l.contentLoaderInfo.content));
    }

    [Test]
    public void ALoadOverContentReplacesIt()
    {
        var (rt, p, l, heard) = Started();
        l.load(Request(rt, "img://a.png")); p.Tick();
        l.load(Request(rt, "img://b.png"));
        Assert.That(Shown(l), Is.Empty, "the content goes at load()");
        p.Tick();
        Assert.That(Shown(l), Is.EqualTo("img://b.png"));
        Assert.That(heard, Is.EqualTo(new[] { "init", "complete", "unload", "init", "complete" }));
        l.load(Request(rt, "simg://c.png"));
        Assert.That(Shown(l), Is.EqualTo("simg://c.png"), "a synchronous image loads inside load()");
    }

    /// <summary>Two waiting loads without an unload between them: "img://" loads both run and the later is drawn on top; of
    /// other urls the later one cancels the earlier (AddLoadQueueEntryMT @0x1424e8c20).</summary>
    [TestCase("img://a.png", "img://b.png", "img://a.png|img://b.png"), TestCase("a.png", "b.png", "b.png")]
    public void OfTwoWaitingLoadsTheLaterIsOnTop(string first, string second, string shown)
    {
        var (rt, p, l, _) = Started();
        l.load(Request(rt, first)); l.load(Request(rt, second));
        p.Tick();
        Assert.That(Shown(l), Is.EqualTo(shown));
        Assert.That((l.contentLoaderInfo.content as AsBitmap)?.bitmapData.Source, Is.EqualTo(second));
    }

    [Test]
    public void AnUnloadTouchesNoOtherLoader()
    {
        var (rt, p, l, _) = Started();
        var other = (AsLoader)rt.GetClass("flash.display.Loader").Construct();
        other.load(Request(rt, "img://o.png")); l.load(Request(rt, "img://a.png"));
        l.unload(); p.Tick();
        Assert.That((Shown(l), Shown(other)), Is.EqualTo(("", "img://o.png")));
    }

    [Test]
    public void AMissingImageOverContentIsAnError()
    {
        var (rt, p, l, heard) = Started();
        l.load(Request(rt, "img://a.png")); p.Tick(); heard.Clear();
        l.load(Request(rt, "img://missing.png")); p.Tick();
        Assert.That(Shown(l), Is.Empty);
        Assert.That(heard, Is.EqualTo(new[] { "unload", "ioError" }));
    }
}

/// <summary>The same rules through the game movies' own icon class.</summary>
[DataFixture]
public class IconLoadTests
{
    static object Call(Runtime rt, object o, string n, params object[] a) => ((AsFunction)rt.GetProperty(o, Name.Public(n))).Call(o, a);

    [Test, GameData]
    public void AnIconShowsItsLastImageOnly()
    {
        var packs = new PackSet(DataSets.Dir());
        var movies = new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        var (rt, p) = movies.Open("uiinventorydialog", r => r.Budget = 20_000_000);
        p.External = (n, a) => null; p.Start();
        for (int i = 0; i < 3; i++) p.Tick();
        var icon = (AsObject)rt.GetClass("com.scaleform.mmo.core.Icon").Construct();
        var loader = (AsLoader)rt.GetProperty(icon, Name.Public("imageLoader"));
        string Shown() => string.Join("|", loader.Children.OfType<AsBitmap>().Select(b => b.bitmapData?.Source));
        Call(rt, icon, "loadImage", "a.png"); Call(rt, icon, "loadImage", "b.png"); p.Tick();
        Assert.That(Shown(), Does.EndWith("b.png").And.Not.Contain("a.png"));
        Call(rt, icon, "loadImage", "c.png"); p.Tick();
        Assert.That(Shown(), Does.EndWith("c.png").And.Not.Contain("b.png"));
        Call(rt, icon, "loadImage", "d.png"); loader.unloadAndStop(); p.Tick();
        Assert.That(Shown(), Is.Empty, "unloaded before its load ran");
    }
}
