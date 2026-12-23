using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The file calls in game/ that take a name from outside (UgcFileService's Custom paths, ProfileImageService's downloads).
/// The paths go through Ms2.Ui.UgcPaths (unit tested in Ms2.Ui.Tests); these checks keep the game side on it: the shell
/// opens only a path under the Custom root, and a refused path ("") reaches no file call.
/// </summary>
public class UgcFileSiteTests
{
    [Test]
    public void TheShellOpensOnlyCustomPathsFixedAddressesOrWebPages()
    {
        var game = GameDir();
        var bad = new List<string>();
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            var lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("ShellOpen(", StringComparison.Ordinal)) continue;
                string site = $"{rel}:{i + 1}";
                bool ok = rel switch
                {
                    // the folder made under the root two lines up, the file checked on the same line
                    "net/UgcFileService.cs" => Window(lines, i, 4).Contains("= GlobalUnderRoot("),
                    // WebPage.Target: http and https only
                    "ui/WebBrowser.cs" => File.ReadAllText(path).Contains("WebPage.Target(url)"),
                    // the founders' page and the refusal box's two fixed nexon addresses
                    "flow/FrontEndBoxes.cs" => lines[i].Contains("LoginRefusalBox.FoundersUrl"),
                    "flow/GameFlow.cs" => lines[i].Contains("onExternalBlock"),
                    // the crash box's Log Folder button: the replaceable opener, called only with the engine's own log folder
                    "scripts/CrashReport.cs" => lines[i].Contains("OpenFolder = path => RuntimeStderr.ForChild(() => OS.ShellOpen(path));")
                        && Regex.Matches(File.ReadAllText(path), @"\bOpenFolder\(").Count == 1
                        && File.ReadAllText(path).Contains("OpenFolder(LogFolder);"),
                    _ => false,
                };
                if (!ok) bad.Add(site);
            }
        }
        Assert.That(bad, Is.Empty, "ShellOpen with a path not checked: " + string.Join(", ", bad));
    }

    [Test]
    public void CustomPathsAreTheCheckedOnes()
    {
        var ugc = File.ReadAllText(Path.Combine(GameDir(), "net", "UgcFileService.cs")).Replace("\r\n", "\n");
        Assert.That(ugc, Does.Contain("public static string Local(string path, bool folder = false) => Ms2.Ui.UgcPaths.Local(path, folder);"));
        Assert.That(Regex.IsMatch(ugc, @"public static string Global\(string path, bool folder = false\)\n    \{\n        var l = Local\(path, folder\);\n        if \(l\.Length == 0\) return """";"),
            "Global keeps a refused path empty");
        Assert.That(Regex.Matches(ugc, @"System\.IO\.\w+\.\w+\(Global\(").Count, Is.EqualTo(0), "a file call on an unchecked Global(...)");
        Assert.That(Regex.Matches(ugc, @"new System\.IO\.\w+Info\(Global\(").Count, Is.EqualTo(0), "a file info on an unchecked Global(...)");
        Assert.That(Regex.Matches(ugc, @"Image\.LoadFromFile\(Global\(").Count, Is.EqualTo(0), "an image load on an unchecked Global(...)");
    }

    /// <summary>
    /// The shell, the writes and the deletes take only a Custom path through GlobalUnderRoot, which checks it with
    /// UgcPaths.ResolveUnder (no link inside the folder leads elsewhere); the editor gets image files only. Before, a
    /// "user://ugc/.." path passed their StartsWith(Root) check and a link inside the folder was followed.
    /// </summary>
    [Test]
    public void TheShellWritesAndDeletesStayUnderTheCustomRoot()
    {
        var game = GameDir();
        var ugc = File.ReadAllText(Path.Combine(game, "net", "UgcFileService.cs")).Replace("\r\n", "\n");
        Assert.That(Block(ugc, "public static string GlobalUnderRoot("), Does.Contain("StartsWith(Ms2.Ui.UgcPaths.Root, StringComparison.Ordinal) ? InRoot(l) : \"\""));
        Assert.That(Block(ugc, "public static string Global("), Does.Contain("return InRoot(l);"), "Custom reads are checked for links too");
        Assert.That(ugc, Does.Contain("Ms2.Ui.UgcPaths.ResolveUnder(ProjectSettings.GlobalizePath(Ms2.Ui.UgcPaths.Root), ProjectSettings.GlobalizePath(local))"));
        Assert.That(Block(ugc, "public void OpenFolder("), Does.Contain("string g = GlobalUnderRoot(folder, true);").And.Contain("if (g.Length == 0) return;"));
        Assert.That(Block(ugc, "public void OpenInEditor("), Does.Contain("string g = GlobalUnderRoot(path);").And.Contain("!EditorImage(g)"));
        Assert.That(Regex.Match(ugc, @"public static bool EditorImage\(string path\) =>\s*\n\s*(.*);").Groups[1].Value,
            Is.EqualTo(@"System.IO.Path.GetExtension(path).ToLowerInvariant() is "".png"" or "".jpg"" or "".jpeg"" or "".dds"" or "".bmp"""));
        Assert.That(Block(ugc, "public static Texture2D TextureOfPath("), Does.Contain("string g = GlobalUnderRoot(path);"));
        Assert.That(Block(ugc, "public void DeleteFiles("), Does.Contain("GlobalUnderRoot(folder, true)"));
        Assert.That(Block(ugc, "public void Delete("), Does.Contain("GlobalUnderRoot(path)"));
        Assert.That(Block(ugc, "public bool Copy("), Does.Contain("to = GlobalUnderRoot(dst)"));
        Assert.That(Block(ugc, "public int MakeThumbnail("), Does.Contain("to = GlobalUnderRoot(dst)"));
        Assert.That(Block(ugc, "public int ConvertTexture("), Does.Contain("UgcUploadFormat.EncodeDxt5Dds("));
        var hud = File.ReadAllText(Path.Combine(game, "ui", "HudScene.cs"));
        Assert.That(hud, Does.Contain("PrepareUploadAsync = Ms2Godot.Net.ProfileImageService.PrepareUgcUploadAsync"));
        var cam = File.ReadAllText(Path.Combine(game, "ui", "HudScene.UgcCamera.cs"));
        Assert.That(Block(cam, "bool SaveBackBuffer("), Does.Contain("Net.UgcFileService.GlobalUnderRoot(path)"));
        var svc = File.ReadAllText(Path.Combine(game, "net", "ProfileImageService.cs"));
        Assert.That(Block(svc, "static Texture2D Load("), Does.Contain("string g = UnderUgc(dir + name);").And.Contain("if (g == null) return null;"));
        Assert.That(Block(svc, "void Fetch("), Does.Contain("string targetGlobal = UnderUgc(dir + name);")
            .And.Contain("if (part == null || targetGlobal == null || UnderUgc(part) == null) { done(false); return; }"));
        Assert.That(Block(svc, "public static void PrepareUgcUploadAsync("), Does.Contain("UgcFileService.GlobalUnderRoot(")
            .And.Contain("Volatile.Read(ref svc.uploadGen)"));
        Assert.That(Block(svc, "void CancelAllUploads("), Does.Contain("uploadPrepares.Clear();")
            .And.Contain("uploadPrepares.Count == 0")
            .And.Contain("Interlocked.Increment(ref uploadGen)"));
        Assert.That(svc, Does.Contain("UgcUploadFormat.WriteStagedBytes(uploadWriteGate, () => UploadCancelled(gen)"));
        Assert.That(svc, Does.Contain("UgcUploadFormat.ReadValidatedImage(srcGlobal, UgcFileService.MaxImageSide, out bytes, out kind);"));
    }

    [Test]
    public void DownloadsWriteOnlyPlainNames()
    {
        var svc = File.ReadAllText(Path.Combine(GameDir(), "net", "ProfileImageService.cs"));
        Assert.That(svc, Does.Contain("if (!Ms2.Ui.UgcPaths.SafeFileName(name)) return null;"));
        Assert.That(svc, Does.Contain("Ms2.Ui.UgcPaths.FileUnder(dir, name) == null"));
    }

    /// <summary>
    /// Godot's BC/S3TC/BPTC/ETC/ASTC image compressors (CVTT, <c>_image_compress_bc_func</c>) are editor-only modules
    /// and are absent from export templates (<c>template_release</c>), so runtime calls to <c>Image.Compress</c> or
    /// <c>Image.CompressFromChannels</c> fail in exported builds (GitHub issue #137: UGC upload returned error 73).
    /// No runtime source in game/ or src/ may call Godot's image compressor; DXT5 encoding uses <c>Dxt5Encoder</c>.
    /// </summary>
    [Test]
    public void NoRuntimeCodeCallsGodotImageCompressors()
    {
        var root = Path.GetDirectoryName(GameDir())!;
        var bad = new List<string>();
        var callPattern = new Regex(@"\.(Compress|CompressFromChannels)\s*\(|Image\.CompressMode\b");
        foreach (var dir in new[] { Path.Combine(root, "game"), Path.Combine(root, "src") })
        {
            foreach (var path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                if (rel.StartsWith("game/.godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
                var lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    var code = lines[i];
                    int slash = code.IndexOf("//", StringComparison.Ordinal);
                    if (slash >= 0) code = code[..slash];
                    if (callPattern.IsMatch(code))
                        bad.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }
        Assert.That(bad, Is.Empty, "Godot Image.Compress/CompressFromChannels fails in exported builds: " + string.Join("; ", bad));
    }

    /// <summary>The text from <paramref name="header"/> to the end of its brace block.</summary>
    static string Block(string text, string header)
    {
        int start = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), header);
        int open = text.IndexOf('{', start), depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[start..(i + 1)];
        }
        return text[start..];
    }

    static string Window(string[] lines, int i, int back) => string.Join("\n", lines[Math.Max(0, i - back)..(i + 1)]);

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Net")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        throw new DirectoryNotFoundException("game/ not found above " + AppContext.BaseDirectory);
    }
}
