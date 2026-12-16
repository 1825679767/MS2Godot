using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Boot splash configuration in game/project.godot and the shipped cover PNG under game/branding/.
/// </summary>
public class BootSplashTests
{
    const string CoverRelPath = "branding/ms2-cover.png";
    const string CoverResPath = "res://" + CoverRelPath;

    [Test]
    public void ProjectSetsCoverImageAndCoverStretchModeAsBootSplash()
    {
        var app = Section(File.ReadAllLines(Path.Combine(GameDir(), "project.godot")), "application");
        Assert.That(app.TryGetValue("boot_splash/image", out var image) ? image : null, Is.EqualTo($"\"{CoverResPath}\""));
        Assert.That(app.TryGetValue("boot_splash/stretch_mode", out var stretch) ? stretch : null, Is.EqualTo("4"),
            "Godot 4.8 boot_splash/stretch_mode 4 = Cover (fills the window keeping aspect)");
        Assert.That(app.TryGetValue("boot_splash/show_image", out var show) ? show : "true", Is.Not.EqualTo("false"));

        Assert.That(app.TryGetValue("boot_splash/bg_color", out var bg), Is.True, "boot_splash/bg_color must match the cover orange");
        var m = Regex.Match(bg!, @"^Color\(\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*([0-9.]+)\s*\)$");
        Assert.That(m.Success, Is.True, $"unexpected boot_splash/bg_color format: {bg}");
        double r = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        double g = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        double b = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        double a = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        // warm cover orange (~#C24D19..#EF9933), not Godot's default dark grey
        Assert.That(r, Is.InRange(0.70, 0.96), "red channel of cover orange");
        Assert.That(g, Is.InRange(0.28, 0.65), "green channel of cover orange");
        Assert.That(b, Is.InRange(0.08, 0.28), "blue channel of cover orange");
        Assert.That(a, Is.EqualTo(1.0));
    }

    [Test]
    public void CoverPngExistsAndIsValid1080pPng()
    {
        AssertValidPng(CoverRelPath, 1920, 1080);
    }

    [Test]
    public void LogoCubeAndNoCubeAssetsAreValidPngs()
    {
        AssertValidPng("branding/ms2-cover-nocube.png", 1920, 1080);
        AssertValidPng("branding/ms2-cube-left-m.png", 512, 512);
        AssertValidPng("branding/ms2-cube-right-s.png", 512, 512);
        AssertValidPng("branding/ms2-cube-top-2.png", 512, 512);
    }

    [Test]
    public void CoverAndNoCubeLockupStayInside4By3SafeArea()
    {
        // Under Cover / KeepAspectCovered on a 4:3 window (1024x768), a 1920x1080 source crops 240 px off each side,
        // leaving x in [240, 1680] visible. Both the cube and the "MS2Godot" wordmark must sit inside [280, 1640]
        // and y in [140, 820] so 4:3 never crops the lockup and the cube clears the bottom loading scrim.
        var (w1, h1, cov) = DecodeRgbPng(Path.Combine(GameDir(), CoverRelPath));
        var (w2, h2, noc) = DecodeRgbPng(Path.Combine(GameDir(), "branding/ms2-cover-nocube.png"));
        Assert.That((w1, h1), Is.EqualTo((1920, 1080)));
        Assert.That((w2, h2), Is.EqualTo((1920, 1080)));

        int cubeMinX = w1, cubeMaxX = -1, cubeMinY = h1, cubeMaxY = -1;
        int wmMinX = w1, wmMaxX = -1, wmMinY = h1, wmMaxY = -1;

        for (int y = 0; y < h1; y++)
        {
            int row = y * w1 * 3;
            for (int x = 0; x < w1; x++)
            {
                int i = row + x * 3;
                int d = Math.Max(Math.Abs(cov[i] - noc[i]), Math.Max(Math.Abs(cov[i + 1] - noc[i + 1]), Math.Abs(cov[i + 2] - noc[i + 2])));
                if (d > 20)
                {
                    if (x < cubeMinX) cubeMinX = x;
                    if (x > cubeMaxX) cubeMaxX = x;
                    if (y < cubeMinY) cubeMinY = y;
                    if (y > cubeMaxY) cubeMaxY = y;
                }
                if (noc[i] > 240 && noc[i + 1] > 240 && noc[i + 2] > 240)
                {
                    if (x < wmMinX) wmMinX = x;
                    if (x > wmMaxX) wmMaxX = x;
                    if (y < wmMinY) wmMinY = y;
                    if (y > wmMaxY) wmMaxY = y;
                }
            }
        }

        Assert.That(cubeMaxX, Is.GreaterThan(cubeMinX), "cover and nocube must differ on the cube");
        Assert.That(wmMaxX, Is.GreaterThan(wmMinX), "nocube must contain the white MS2Godot wordmark");
        Assert.That(cubeMinX, Is.GreaterThanOrEqualTo(280), $"cube left {cubeMinX} cropped at 4:3");
        Assert.That(cubeMaxX, Is.LessThanOrEqualTo(1640), $"cube right {cubeMaxX} cropped at 4:3");
        Assert.That(cubeMinY, Is.GreaterThanOrEqualTo(140), $"cube top {cubeMinY} too high");
        Assert.That(cubeMaxY, Is.LessThanOrEqualTo(820), $"cube bottom {cubeMaxY} overlaps bottom scrim");
        Assert.That(wmMinX, Is.GreaterThanOrEqualTo(280), $"wordmark left {wmMinX} cropped at 4:3");
        Assert.That(wmMaxX, Is.LessThanOrEqualTo(1640), $"wordmark right {wmMaxX} cropped at 4:3");
        Assert.That(wmMinY, Is.GreaterThanOrEqualTo(140));
        Assert.That(wmMaxY, Is.LessThanOrEqualTo(820));
    }

    static (int Width, int Height, byte[] Rgb) DecodeRgbPng(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        int w = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4));
        int h = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4));
        byte bitDepth = data[24], colorType = data[25];
        Assert.That((bitDepth, colorType), Is.EqualTo((8, 2)), $"expected 8-bit RGB PNG: {path}");

        using var idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos, 4));
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            if (type == "IDAT") idat.Write(data, pos + 8, len);
            pos += 12 + len;
            if (type == "IEND") break;
        }
        idat.Position = 0;

        int stride = w * 3;
        byte[] raw = new byte[h * (stride + 1)];
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int got = 0;
            while (got < raw.Length)
            {
                int n = z.Read(raw, got, raw.Length - got);
                if (n == 0) break;
                got += n;
            }
            Assert.That(got, Is.EqualTo(raw.Length));
        }

        byte[] rgb = new byte[h * stride];
        for (int y = 0; y < h; y++)
        {
            int src = y * (stride + 1);
            byte filter = raw[src++];
            int dst = y * stride;
            int prev = (y - 1) * stride;
            for (int x = 0; x < stride; x++)
            {
                byte a = x >= 3 ? rgb[dst + x - 3] : (byte)0;
                byte b = y > 0 ? rgb[prev + x] : (byte)0;
                byte c = (x >= 3 && y > 0) ? rgb[prev + x - 3] : (byte)0;
                byte v = raw[src + x];
                rgb[dst + x] = filter switch
                {
                    0 => v,
                    1 => (byte)(v + a),
                    2 => (byte)(v + b),
                    3 => (byte)(v + ((a + b) >> 1)),
                    4 => (byte)(v + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"unsupported PNG filter {filter}"),
                };
            }
        }
        return (w, h, rgb);
    }

    static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return (pa <= pb && pa <= pc) ? a : (pb <= pc ? b : c);
    }

    static void AssertValidPng(string relPath, int wantW, int wantH)
    {
        string path = Path.Combine(GameDir(), relPath);
        Assert.That(File.Exists(path), Is.True, $"missing {path}");
        byte[] head = new byte[24];
        using (var fs = File.OpenRead(path))
            Assert.That(fs.Read(head, 0, head.Length), Is.EqualTo(24));
        byte[] pngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Assert.That(head[..8], Is.EqualTo(pngSig), $"valid PNG signature: {relPath}");
        Assert.That(System.Text.Encoding.ASCII.GetString(head, 12, 4), Is.EqualTo("IHDR"));
        int width = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(20, 4));
        Assert.That((width, height), Is.EqualTo((wantW, wantH)), relPath);
    }

    static readonly string[] ShippedBrandingPaths =
    {
        "branding/ms2-cover.png",
        "branding/ms2-cover-nocube.png",
        "branding/ms2-cube-left-m.png",
        "branding/ms2-cube-right-s.png",
        "branding/ms2-cube-top-2.png",
    };

    [Test]
    public void ExportPresetsDoNotExcludeCoverBranding()
    {
        string presets = File.ReadAllText(Path.Combine(GameDir(), "export_presets.cfg"));
        var matches = Regex.Matches(presets, @"^exclude_filter=""([^""]*)""", RegexOptions.Multiline);
        Assert.That(matches.Count, Is.GreaterThanOrEqualTo(2), "expected Linux and Windows export presets");
        foreach (Match m in matches)
        {
            var patterns = m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.That(patterns, Does.Contain("branding/src/*"), "source SVGs must be excluded from export");
            foreach (string pat in patterns)
            {
                string rx = "^" + Regex.Escape(pat).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
                foreach (string png in ShippedBrandingPaths)
                    Assert.That(Regex.IsMatch(png, rx), Is.False, $"exclude_filter pattern '{pat}' must not exclude '{png}'");
            }
        }
    }

    [Test]
    public void BrandingSvgSourcesExistAndAreIgnoredByGodot()
    {
        string srcDir = Path.Combine(GameDir(), "branding", "src");
        Assert.That(File.Exists(Path.Combine(srcDir, ".gdignore")), Is.True, "game/branding/src/.gdignore keeps Godot from importing source SVGs");
        Assert.That(File.Exists(Path.Combine(srcDir, "README.md")), Is.True, "game/branding/src/README.md documents the render command");
        foreach (string png in ShippedBrandingPaths)
        {
            string svgName = Path.GetFileNameWithoutExtension(png) + ".svg";
            string svgPath = Path.Combine(srcDir, svgName);
            Assert.That(File.Exists(svgPath), Is.True, $"missing SVG source {svgPath}");
            Assert.That(File.ReadAllText(svgPath), Does.StartWith("<svg "), $"expected SVG markup in {svgName}");
        }
    }

    static Dictionary<string, string> Section(string[] lines, string name)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        bool inside = false;
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { inside = line == "[" + name + "]"; continue; }
            int eq = line.IndexOf('=');
            if (inside && eq > 0) keys[line[..eq]] = line[(eq + 1)..];
        }
        return keys;
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Fail("source tree not found");
        return null!;
    }
}
