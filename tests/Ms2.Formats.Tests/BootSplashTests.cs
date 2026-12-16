using System.Buffers.Binary;
using System.Globalization;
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

    [Test]
    public void ExportPresetsDoNotExcludeCoverBranding()
    {
        string presets = File.ReadAllText(Path.Combine(GameDir(), "export_presets.cfg"));
        foreach (Match m in Regex.Matches(presets, @"^exclude_filter=""([^""]*)""", RegexOptions.Multiline))
        {
            string filter = m.Groups[1].Value;
            Assert.That(filter, Does.Not.Contain("branding"));
            Assert.That(filter, Does.Not.Contain("ms2-cover"));
            Assert.That(filter, Does.Not.Contain("*.png"));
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
