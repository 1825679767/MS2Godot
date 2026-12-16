using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A release export writes its log line by line, as a debug run does. Godot 4.7 sets application/run/flush_stdout_on_print
/// false with a ".debug" override of true (main.cpp:1084-1085), and the logger flushes the log file and stdout per line only
/// while it is set (core/io/logger.cpp:216, :233). Without it a release build holds its last few KB of log until a buffer
/// fills or the game ends: a scripted run that reads the log while the game runs misses its last steps (a field entry's
/// lines after a warp, the final step) and waits until its timeout, and a crash loses the tail of the log.
/// </summary>
public class ProjectLogFlushTests
{
    const string Key = "run/flush_stdout_on_print";

    [Test]
    public void ReleaseBuildsFlushTheLogPerLine()
    {
        var application = Section(File.ReadAllLines(Path.Combine(GameDir(), "project.godot")), "application");
        Assert.That(application.TryGetValue(Key, out var value) ? value : null, Is.EqualTo("true"),
            $"[application] {Key} must be true: a release build's log stays in its buffer otherwise");
        var overrides = application.Where(kv => kv.Key.StartsWith(Key + ".", StringComparison.Ordinal) && kv.Value != "true")
            .Select(kv => $"{kv.Key}={kv.Value}").ToList();
        Assert.That(overrides, Is.Empty, "a feature-tag override turns the per-line flush off again");
    }

    [Test]
    public void FileLoggerEnablesLineTimestampsAndKeepsBuiltInLogging()
    {
        var debug = Section(File.ReadAllLines(Path.Combine(GameDir(), "project.godot")), "debug");
        Assert.That(debug.TryGetValue("file_logging/timestamp_lines", out var ts) ? ts : null, Is.EqualTo("true"),
            "[debug] file_logging/timestamp_lines must be true so RotatedFileLogger prefixes written log lines with timestamps");
        Assert.That(debug.TryGetValue("file_logging/enable_file_logging", out var en) ? en : null, Is.Not.EqualTo("false"),
            "built-in file logging must stay at its default so startup, error and crash lines are logged");
        Assert.That(debug.TryGetValue("file_logging/enable_file_logging.pc", out var enPc) ? enPc : null, Is.Not.EqualTo("false"),
            "built-in desktop file logging must stay at its default");
    }

    /// <summary>The key=value lines of one [section] of an engine config file.</summary>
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
