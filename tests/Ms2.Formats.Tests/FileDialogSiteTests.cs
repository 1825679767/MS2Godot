using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every file chooser of the game (GitHub issue #125). The client's file boxes are the OS's own (CFileDialog::DoModal, the
/// upload's open file, the Lua script and music pickers), so each Godot FileDialog the game opens asks for the platform's native
/// dialog (UseNativeDialog); where the platform has none Godot shows its own, under the cursor layer that keeps the system
/// cursor visible over a Godot window (res://tests/mouse_cursor_popup.tscn). A new chooser fails here until it is reviewed and
/// added to the table, and one that does not ask for the native dialog fails always. The scene checks under game/tests/ are
/// not scanned.
/// </summary>
public class FileDialogSiteTests
{
    /// <summary>The reviewed choosers: the file under game/ and how many FileDialog nodes it makes.</summary>
    static readonly (string File, int Count)[] Reviewed =
    {
        ("net/UgcFileService.cs", 1),       // PickFile: the display reservation's image picker, the music score's open and save
        ("scripts/Settings.cs", 1),         // DataFolderDialog: the client data folder, for the setup screen and a server's own files; not native on Android, whose choice gives no path
        ("scripts/SetupScreen.cs", 1),      // nif.xml
        ("ui/HouseLayoutFiles.cs", 1),      // house layout export/import (NewDialog: one chooser for both)
        ("ui/HudScene.Minigames.cs", 1),    // the Game Maker "Lua Script" open
        ("ui/SettingsBackupDialog.cs", 1),  // settings export/import zip picker
    };

    static readonly Regex Make = new(@"new\s+(?:Godot\.)?FileDialog\b", RegexOptions.Compiled);

    static IEnumerable<string> Sources(string game) =>
        Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Replace('\\', '/').Contains("/tests/") && !f.Replace('\\', '/').Contains("/obj/") && !f.Replace('\\', '/').Contains("/.godot/"));

    /// <summary>The text of an object initializer that follows <paramref name="at"/>, braces balanced.</summary>
    static string Initializer(string text, int at)
    {
        int open = text.IndexOf('{', at);
        if (open < 0) return "";
        int depth = 0, i = open;
        for (; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) break;
        }
        return text[open..Math.Min(i + 1, text.Length)];
    }

    [Test]
    public void EveryFileDialogIsReviewedAndAsksForTheNativeDialog()
    {
        var game = GameDir();
        var found = new Dictionary<string, int>();
        var failures = new List<string>();
        foreach (var path in Sources(game))
        {
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            var rel = Path.GetRelativePath(game, path).Replace('\\', '/');
            foreach (Match m in Make.Matches(text))
            {
                found[rel] = found.GetValueOrDefault(rel) + 1;
                var line = text[..m.Index].Count(c => c == '\n') + 1;
                // the node is made with an initializer that holds the option (a later assignment would hide a site from this test)
                var rest = text[(m.Index + m.Length)..];
                var head = rest.TrimStart();
                if (!head.StartsWith("{") || !Regex.IsMatch(Initializer(text, m.Index), @"UseNativeDialog\s*=\s*true"))
                    failures.Add($"game/{rel}:{line}: a FileDialog without UseNativeDialog = true in its initializer");
            }
        }
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
        foreach (var (file, count) in Reviewed)
            Assert.That(found.GetValueOrDefault(file), Is.EqualTo(count), $"game/{file}: FileDialog count changed; review the chooser and update the table");
        Assert.That(found.Keys.Except(Reviewed.Select(r => r.File)), Is.Empty, "a file chooser outside the reviewed table");
    }

    /// <summary>The OS-level calls that open a file box without Godot's FileDialog node would escape the test above.</summary>
    [Test]
    public void NoFileBoxIsOpenedAnyOtherWay()
    {
        var game = GameDir();
        var other = new Regex(@"FileDialogShow|FileDialogWithOptionsShow|EditorFileDialog|FileDialog\s*\(", RegexOptions.Compiled);
        var hits = new List<string>();
        foreach (var path in Sources(game))
            foreach (var (line, i) in File.ReadAllLines(path).Select((l, i) => (l, i + 1)))
            {
                var code = line.Split("//")[0];
                if (other.IsMatch(code) && !Make.IsMatch(code))
                    hits.Add($"game/{Path.GetRelativePath(game, path).Replace('\\', '/')}:{i}: {line.Trim()}");
            }
        Assert.That(hits, Is.Empty, string.Join("\n", hits));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
