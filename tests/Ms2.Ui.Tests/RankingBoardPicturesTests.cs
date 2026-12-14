using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A board picture on disk but not in the texture cache is decoded off the main thread: the board draws nothing until
/// the decode ends, then draws the cached texture.</summary>
public class RankingBoardPicturesTests
{
    sealed class Tex { }

    [Test]
    public void APictureOnlyOnDiskIsDrawnAfterItsDecode()
    {
        var cache = new Dictionary<string, Tex>();
        var decodes = new List<(bool Mark, string File, Action<bool> Done)>();
        var p = new RankingBoardPictures<Tex>
        {
            Cached = (mark, file) => cache.GetValueOrDefault((mark ? "m:" : "p:") + file),
            Warm = (mark, file, done) => decodes.Add((mark, file, done)),
        };
        string profile = ProfileImages.Folder + "/a1_2_3";
        int redraws = 0;

        Assert.That(p.Picture(profile, () => redraws++), Is.Null, "not cached: nothing drawn, no decode on this thread");
        Assert.That(p.Picture(profile, () => redraws++), Is.Null, "a second board on the same file waits for the same decode");
        Assert.That(decodes, Has.Count.EqualTo(1));
        Assert.That(decodes[0].Mark, Is.False);
        Assert.That(decodes[0].File, Is.EqualTo("a1_2_3"));
        Assert.That(redraws, Is.Zero);

        var tex = new Tex();
        cache["p:a1_2_3"] = tex;
        decodes[0].Done(true);
        Assert.That(redraws, Is.EqualTo(2), "both boards draw once it is cached");
        Assert.That(p.Picture(profile, () => redraws++), Is.SameAs(tex));
        Assert.That(p.Waiting, Is.Zero);
    }

    [Test]
    public void AGuildMarkIsDecodedFromTheGuildFolder()
    {
        var decodes = new List<(bool Mark, string File)>();
        var p = new RankingBoardPictures<Tex> { Warm = (mark, file, _) => decodes.Add((mark, file)) };
        Assert.That(p.Picture(GuildMarks.Folder + "/g1_2_3", null), Is.Null);
        Assert.That(decodes, Is.EqualTo(new[] { (true, "g1_2_3") }));
    }

    [Test]
    public void AGuildPosterIsDecodedFromThePosterFolderAndDrawsAfterItsDecode()
    {
        var cache = new Dictionary<string, Tex>();
        var decodes = new List<(string File, Action<bool> Done)>();
        var marks = new List<string>();
        var p = new RankingBoardPictures<Tex>
        {
            Warm = (_, file, _) => marks.Add(file),
            CachedPoster = file => cache.GetValueOrDefault(file),
            WarmPoster = (file, done) => decodes.Add((file, done)),
        };
        string path = GuildPosterObjects.Folder + "/ab_1_2";
        int redraws = 0;
        Assert.That(p.Picture(path, () => redraws++), Is.Null, "not cached: nothing drawn");
        Assert.That(p.Picture(path, () => redraws++), Is.Null);
        Assert.That(decodes.Select(d => d.File), Is.EqualTo(new[] { "ab_1_2" }), "one decode for two posters of the same file");
        Assert.That(marks, Is.Empty, "not the mark or profile folder");
        var tex = new Tex();
        cache["ab_1_2"] = tex;
        decodes[0].Done(true);
        Assert.That(redraws, Is.EqualTo(2));
        Assert.That(p.Picture(path, null), Is.SameAs(tex));
        Assert.That(p.Waiting, Is.Zero);
    }

    [Test]
    public void AFailedDecodeOrAFieldLeftDrawsNothing()
    {
        var decodes = new List<Action<bool>>();
        var p = new RankingBoardPictures<Tex> { Warm = (_, _, done) => decodes.Add(done) };
        int redraws = 0;
        p.Picture(ProfileImages.Folder + "/x1_2_3", () => redraws++);
        decodes[0](false);
        Assert.That(redraws, Is.Zero, "no file or not a picture: the mesh keeps its own decal");
        Assert.That(p.Waiting, Is.Zero, "a later rank row asks again");

        p.Picture(ProfileImages.Folder + "/y1_2_3", () => redraws++);
        p.Clear();
        decodes[1](true);
        Assert.That(redraws, Is.Zero, "the field left before the decode ended");
    }

    [Test]
    public void ADefaultPictureIsNoFile()
    {
        int warms = 0;
        var p = new RankingBoardPictures<Tex> { Warm = (_, _, done) => { warms++; done(false); } };
        Assert.That(p.Picture("./Data/Resource/Image/Common/noprofile.dds", () => { }), Is.Null);
        Assert.That(p.Picture("", () => { }), Is.Null);
        Assert.That(warms, Is.Zero);
    }
}
