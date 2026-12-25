using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Images a movie places by the name they are exported under ("icon_new.png", "exp.png", "Spark_F_16"): AvmSprite::AddDisplayObject
/// (@0x1424e7140, sfr_as3_16z.cpp:1553) looks the name up from the sprite's own movie, then in the movies it imports, and an image
/// resource becomes a Bitmap of its own size. Over every movie of the data.
/// </summary>
[DataFixture]
public class ExportedImagePlacementTests
{
    static PackSet Packs() => TestData.Packs(DataSets.Dir());

    static readonly PerDataSet<Dictionary<string, SwfMovie>> movies = new();

    static SwfMovie Movie(string key)
    {
        var all = movies.Value ??= new(StringComparer.OrdinalIgnoreCase);
        if (all.TryGetValue(key, out var hit)) return hit;
        return all[key] = Packs().FindByFileName("Resource/Gfx", key + ".gfx") is { } e ? SwfMovie.Parse(Packs().Read("Resource/Gfx", e)) : null;
    }

    enum Found { Nothing, Symbol, Image }

    /// <summary>What a name is for a movie: its own export first, then its imports'. The size of an image.</summary>
    static (Found Kind, double W, double H, string In) Find(string movie, string name, HashSet<string> seen = null)
    {
        seen ??= new(StringComparer.OrdinalIgnoreCase);
        if (!seen.Add(movie) || Movie(movie) is not { } m) return default;
        foreach (var (id, n) in m.Exports.Concat(m.SymbolClasses))
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) && m.Characters.TryGetValue(id, out var c))
                return c.Kind == CharKind.SubImage ? (Found.Image, c.AtlasRect.W, c.AtlasRect.H, movie) : c.Kind == CharKind.Image ? (Found.Image, c.ImageWidth, c.ImageHeight, movie) : (Found.Symbol, 0, 0, movie);
        foreach (var g in m.Imports)
            if (Find(Path.GetFileNameWithoutExtension(g.Url), name, seen) is { Kind: not Found.Nothing } r) return r;
        return default;
    }

    static IEnumerable<(string Name, string Clip, string Child)> ClassPlacements(SwfMovie m)
    {
        foreach (var (who, tl) in m.Characters.Values.Where(c => c.Kind == CharKind.Sprite).Select(c => (c.ClassName ?? "#" + c.Id, c.Timeline)).Append(("root", m.Root)))
            foreach (var op in tl.Frames.SelectMany(f => f))
                if (op.Place is { CharacterId: null, ClassName: not null } p) yield return (p.ClassName, who, p.Name);
    }

    [Test]
    [GameData]
    public void EveryPlacementByNameIsASymbolOrAnImage()
    {
        var lines = new List<string>();
        var nothing = new List<string>();
        int read = 0, images = 0;
        foreach (var e in Packs().List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            string key = Path.GetFileNameWithoutExtension(e);
            if (Movie(key) is not { } m) continue;
            read++;
            foreach (var g in ClassPlacements(m).GroupBy(p => p.Name))
            {
                var f = Find(key, g.Key);
                if (f.Kind == Found.Symbol) continue;
                string where = string.Join(" ", g.Select(p => p.Clip + (p.Child is { Length: > 0 } c ? "." + c : "")).Distinct());
                if (f.Kind == Found.Nothing) nothing.Add($"{key}: {g.Key} in {where}");
                else { images++; lines.Add($"{key}: {g.Key} {f.W}x{f.H} of {f.In} in {where}"); }
            }
        }
        foreach (var l in lines) TestContext.Out.WriteLine("IMAGE " + l);
        foreach (var l in nothing) TestContext.Out.WriteLine("NOTHING " + l);
        TestContext.Out.WriteLine($"{read} movies, {images} names of images, {nothing.Count} names of nothing");
        Assert.That(read, Is.GreaterThan(100));
        // the badge every list and tab uses, and images whose names have no file ending
        Assert.That(lines, Has.Some.StartsWith(DataSets.Name == "cms2" ? "component_v1: icon_new" : "component_v1: icon_new.png 35x14 "));
        Assert.That(lines, Has.Some.StartsWith("uipetsystemdialog: export_common_peticon_rare 30x30 "));
        Assert.That(images, Is.GreaterThan(50));
        // the one name no movie of the data exports: the original adds nothing for it either
        Assert.That(nothing, Has.All.StartsWith("uidungeonrewarddialog: newrecord_02 "));
    }

    /// <summary>The upper HUD's own movie, opened as the game does: every image name on its timelines is a bitmap of the image's size.</summary>
    [Test]
    [GameData]
    public void TheUpperHudsImagesAreBitmaps()
    {
        const string movie = "uiupperhuddialog";
        var named = ClassPlacements(Movie(movie)).Select(p => p.Name).Distinct().Where(n => Find(movie, n).Kind == Found.Image).ToHashSet();
        Assert.That(named, Has.Count.GreaterThan(20));
        var (_, p) = TestData.SweepSource(Packs(), movie).Open(movie, r => r.Budget = 20_000_000);
        p.ExportedImageSize = (m, n) => Find(m, n) is { Kind: Found.Image } f ? (f.W, f.H) : null;
        p.Start();
        var seen = new Dictionary<string, (int W, int H)>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsBitmap { bitmapData: { ImageName: { } n } d }) seen[n] = (d.width, d.height);
            if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
        }
        for (int i = 0; i < 5; i++) { p.Tick(); Walk(p.Root); }
        // the hot time's sparks: their clip is hidden and stopped on its first frame until the hot time starts
        AsMovieClip Clip(AsDisplayObject o, string name) => o is AsMovieClip m && m.name == name ? m
            : (o as AsContainer)?.Children.Select(k => Clip(k, name)).FirstOrDefault(k => k != null);
        var hot = Clip(p.Root, "m_effectHotTime");
        hot.visible = true;
        Clip(hot, "eff").gotoAndPlay(1);
        for (int i = 0; i < 100; i++) { p.Tick(); Walk(p.Root); }
        foreach (var (n, size) in seen) TestContext.Out.WriteLine($"{n} {size}");
        Assert.That(seen.Keys.Count(n => n.StartsWith("Spark_F_")), Is.EqualTo(named.Count(n => n.StartsWith("Spark_F_"))));
        foreach (var (n, size) in seen)
        {
            var f = Find(movie, n);
            Assert.That(named, Does.Contain(n));
            Assert.That((size.W, size.H), Is.EqualTo(((int)Math.Round(f.W), (int)Math.Round(f.H))), n);
        }
    }

    /// <summary>
    /// The minimap's strings that are a picture: a quest's guide shows its icon as an IMG tag (s_minimap_icon_quest_*, the keys of
    /// NpcQuestMarks.GuideKeys). Each such row of each language is one picture and no letter, and the minimap has the picture.
    /// </summary>
    [Test]
    [GameData]
    public void EveryMinimapStringWithAPictureNamesOneTheMinimapHas()
    {
        var wrong = new List<string>();
        var kinds = new[] { "epic", "world", "repeat", "event" };
        var asked = kinds.SelectMany(k => new[] { "completable_" + k, "ablenow_" + k }).Append("progress").Append("ableupper").Select(k => "s_minimap_icon_quest_" + k).ToHashSet();
        int languages = 0;
        foreach (var entry in Packs().List("Xml").Where(e => e.StartsWith("string/") && e.EndsWith("/stringcommon.xml")))
        {
            languages++;
            var missing = new HashSet<string>(asked);
            foreach (var k in Ms2.Formats.Text.XmlRows.Elements(Packs().Read("Xml", entry), "key"))
            {
                string id = k.GetAttribute("id"), value = k.GetAttribute("value");
                if (id?.StartsWith("s_minimap_") != true || value?.Contains("<img", StringComparison.OrdinalIgnoreCase) != true) continue;
                missing.Remove(id);
                var (text, formats) = HtmlText.Parse(value);
                var images = formats.Where(f => f.Image != null).Select(f => f.Image.Src).ToList();
                if (images.Count != 1 || text.Length != 1) wrong.Add($"{entry} {id}: {images.Count} pictures in {text.Length} characters");
                foreach (var src in images)
                    if (Find("uiminimapdialog", src).Kind == Found.Nothing) wrong.Add($"{entry} {id}: no picture {src}");
            }
            wrong.AddRange(missing.Select(id => $"{entry}: {id} is no picture"));
        }
        Assert.That(languages, Is.GreaterThan(0));
        Assert.That(wrong, Is.Empty);
    }
}
