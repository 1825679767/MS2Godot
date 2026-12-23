using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The hud scene's source, for the wiring a test without Godot cannot run.</summary>
static class HudSource
{
    public static string File(string name) => System.IO.File.ReadAllText(Path.Combine(Folder(), name));

    /// <summary>The folder of the hud scene's files.</summary>
    public static string Folder()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the source tree");
        return Path.Combine(dir.FullName, "game", "ui");
    }

    /// <summary>The body of the method whose declaration line holds <paramref name="declaration"/> (a member of the class, so its
    /// closing brace is the first one at the class's own indent).</summary>
    public static string Body(string file, string declaration)
    {
        string text = File(file).Replace("\r\n", "\n");
        int at = -1;
        for (int i = text.IndexOf(declaration, StringComparison.Ordinal); i >= 0; i = text.IndexOf(declaration, i + 1, StringComparison.Ordinal))
        {
            int eol = text.IndexOf('\n', i);
            if (eol > 0 && text.AsSpan(eol + 1).StartsWith("    {")) { at = eol; break; }
        }
        Assert.That(at, Is.GreaterThan(0), declaration);
        int end = text.IndexOf("\n    }", at, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(at), declaration);
        return text[at..end];
    }
}
