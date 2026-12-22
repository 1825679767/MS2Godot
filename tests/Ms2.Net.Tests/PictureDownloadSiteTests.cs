using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The downloads and decodes of other players' pictures in game/ (ProfileImageService) and the movies' Custom images
/// (UgcFileService): the limits themselves are unit tested in Ms2.Ui.Tests (PictureLimitsTests); these checks keep the
/// game side on them.
/// </summary>
public class PictureDownloadSiteTests
{
    static string Read(string file) => File.ReadAllText(Path.Combine(GameDir(), "net", file)).Replace("\r\n", "\n");

    [Test]
    public void EveryRequestHasABodyLimitAndItsOwnThread()
    {
        var svc = Read("ProfileImageService.cs");
        var requests = Regex.Matches(svc, @"new HttpRequest \{[^}]*\}");
        Assert.That(requests, Has.Count.EqualTo(3), "the picture download, the upload answer and the ranking answer");
        foreach (Match r in requests)
        {
            Assert.That(r.Value, Does.Contain("BodySizeLimit = "), r.Value);
            Assert.That(r.Value, Does.Contain("UseThreads = true"), r.Value);
        }
        Assert.That(svc, Does.Contain("BodySizeLimit = ProfileImages.MaxDownloadSize"));
        Assert.That(svc, Does.Contain("BodySizeLimit = MaxRankingReplySize"));
    }

    [Test]
    public void ADownloadIsDecodedOffTheMainThreadUnderTheCap()
    {
        var svc = Read("ProfileImageService.cs");
        Assert.That(svc, Does.Not.Contain("Image.LoadFromFile"), "a download is decoded by its header's kind, not its name");
        Assert.That(svc, Does.Contain("Task.Run(() => DecodeOffThread(g, into))"));
        var worker = Block(svc, "void DecodeOffThread(string path, Decoded into)");
        var gated = Block(worker, "lock (EngineCalls.Gate)");
        Assert.That(gated, Does.Contain("if (dropped || EngineCalls.Closed) return;"),
            "the worker builds the image only under the engine gate, before the quit closes it or the service leaves");
        Assert.That(gated, Does.Contain("into.Image = Decode(bytes, kind);"), "the image is handed over under the gate");
        Assert.That(gated, Does.Not.Contain("ReadPicture").And.Not.Contain("PictureKind"),
            "the file read and the header check stay outside the gate");
        Assert.That(svc, Does.Not.Contain("ContinueWith"), "the main thread takes the image in _Process, no deferred call from a worker");
        Assert.That(svc, Does.Contain("UgcImageInfo.Decodable(bytes, ProfileImages.MaxPictureSide)"));
        Assert.That(svc, Does.Contain("ProfileImages.ReadPicture(path, out into.Refused)"), "the capped read (its cap: PictureLimitsTests)");
    }

    /// <summary>A cube look (downloaded, or already in the folder) is decoded on one worker entry: the read and the look's DDS
    /// cut outside the gate, the load through the DDS header fix and the handover under it.</summary>
    [Test]
    public void ALookIsDecodedOffTheMainThreadThroughTheHeaderFix()
    {
        var svc = Read("ProfileImageService.cs");
        Assert.That(Regex.Matches(svc, @"Task\.Run\(\(\) => DecodeLookOffThread\(g, into\)\)").Count, Is.EqualTo(1),
            "one worker entry for a downloaded look and one in the folder");
        Assert.That(Regex.Matches(svc, @"DecodeLook\(g, into\)").Count, Is.EqualTo(3),
            "the download, the folder load and a registered field banner picture all go through it");
        var worker = Block(svc, "void DecodeLookOffThread(string path, Decoded into)");
        var gated = Block(worker, "lock (EngineCalls.Gate)");
        Assert.That(gated, Does.Contain("if (dropped || EngineCalls.Closed) return;"));
        Assert.That(gated, Does.Contain("LoadDdsFromBuffer(Ms2.Formats.Pixels.DdsPixels.ForGodotReader(dds))"));
        Assert.That(gated, Does.Contain("into.Image = img;"), "the image is handed over under the gate");
        Assert.That(gated, Does.Not.Contain("ReadPicture").And.Not.Contain("LookDds"), "the file read and the look's cut stay outside the gate");
    }

    [Test]
    public void TheTextureCachesAreBounded()
    {
        foreach (var file in new[] { "ProfileImageService.cs", "UgcFileService.cs" })
        {
            var text = Read(file);
            Assert.That(Regex.IsMatch(text, @"static readonly Dictionary<string, [^>]*ImageTexture"), Is.False, file);
            Assert.That(text, Does.Contain("LruCache<string,"), file);
        }
    }

    [Test]
    public void ATextureTheCacheLetsGoIsDisposed()
    {
        var svc = Read("ProfileImageService.cs");
        foreach (var name in new[] { "textures", "markTextures" })
            Assert.That(svc, Does.Contain($"LruCache<string, ImageTexture> {name} = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());"), name);
        Assert.That(Read("UgcFileService.cs"), Does.Contain("textures = new(64, StringComparer.Ordinal, c => c.Texture?.Dispose());"));
    }

    [Test]
    public void TheServiceLeavingDropsItsDecodes()
    {
        var svc = Read("ProfileImageService.cs");
        Assert.That(svc, Does.Contain("public override void _Ready() => SetProcess(false);"), "no idle _Process before the first download");
        var exit = Block(svc, "public override void _ExitTree()");
        var gated = Block(exit, "lock (EngineCalls.Gate)");
        Assert.That(gated, Does.Contain("dropped = true;"));
        Assert.That(gated, Does.Contain("d.Into.Image?.Dispose();"), "an image decoded and not yet taken is disposed");
        Assert.That(exit, Does.Contain("decoding.Clear();"));
    }

    /// <summary>The braced block following the first <paramref name="header"/> in <paramref name="text"/>.</summary>
    static string Block(string text, string header)
    {
        int at = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), header);
        int open = text.IndexOf('{', at), depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
        }
        return text.Substring(open);
    }

    [Test]
    public void DecodedImagesAreDisposed()
    {
        foreach (var file in new[] { "ProfileImageService.cs", "UgcFileService.cs" })
        {
            var text = Read(file);
            foreach (Match m in Regex.Matches(text, @"(?<lhs>[^\n]*)Image\.LoadFromFile\("))
                Assert.That(m.Groups["lhs"].Value, Does.Contain("using var"), file + ": " + m.Value.Trim());
            Assert.That(Regex.Matches(text, @"\bDecodable\(").Count, Is.GreaterThan(0), file + ": no header check before the decode");
        }
    }

    [Test]
    public void TheUploadRetryChecksTheServiceIsStillThere()
    {
        var svc = Read("ProfileImageService.cs");
        int timer = svc.IndexOf("TreeTimers.After(GetTree(), 0.5", StringComparison.Ordinal);
        Assert.That(timer, Is.GreaterThan(0));
        int retry = svc.IndexOf("Post(url, sendBody, tries - 1", timer, StringComparison.Ordinal);
        Assert.That(retry, Is.GreaterThan(timer));
        Assert.That(svc[timer..retry], Does.Contain("IsInstanceValid(this)"), "the next try on a freed service");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Net")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        throw new DirectoryNotFoundException("game/ not found above " + AppContext.BaseDirectory);
    }
}
