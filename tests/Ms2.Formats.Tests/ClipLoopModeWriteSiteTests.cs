using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// No place in game/ writes an engine clip's loop mode but the one build of a clip from its kf (ModelBuilder.NewClip, which
/// takes it from the kf's cycle type through ClipCache.LoopMode; a body's sequence and a worn item's controllers start there): CAnimationManager::PlayAnimation
/// (animationmanager.cpp:238-290) plays a sequence without touching its cycle, and a clip is shared by every body that plays
/// it, so a write at a play would change it for all of them (and clear their players' track caches). A play that wants a
/// sequence once or held reads its first pass (SequencePass) instead. The scene checks under game/tests/ are not scanned;
/// an audio stream's loop mode is not a clip's.
/// </summary>
public class ClipLoopModeWriteSiteTests
{
    static readonly Regex Write = new(@"\bLoopMode\s*=(?!=)|SetLoopMode\s*\(|PropertyName\.LoopMode\b|""loop_mode""|\bset_loop_mode\b");

    /// <summary>The one reviewed write: the clip's build (NewClip) sets the mode of its kf's cycle.</summary>
    const string BuildFile = "scripts/ModelBuilder.cs";
    const string BuildText = "LoopMode = ClipCache.LoopMode(kf.Cycle)";

    [Test]
    public void OnlyTheClipBuildWritesALoopMode()
    {
        var game = GameDir();
        var found = new List<string>();
        bool build = false;
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.StartsWith("tests/", StringComparison.Ordinal)) continue;
            var lines = File.ReadAllLines(path);
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n];
                string code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || !Write.IsMatch(line) || line.Contains("AudioStream", StringComparison.Ordinal)) continue;
                if (rel == BuildFile && line.Contains(BuildText, StringComparison.Ordinal)) { build = true; continue; }
                found.Add($"{rel}:{n + 1}: {code}");
            }
        }
        Assert.That(build, Is.True, $"the clip build's write ({BuildText}) is not in {BuildFile}");
        Assert.That(found, Is.Empty, "loop mode writes outside the clip build:\n" + string.Join("\n", found));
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
