using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Every model made in the client follows the streamer mode setting, and with the mode off a shown name is the name itself.</summary>
public class StreamerModeModelTests
{
    internal static readonly Regex Comment = new(@"//[^\n]*");

    /// <summary>The tree's folder; the test is skipped where the sources are not beside the build.</summary>
    internal static string Tree()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot"))) return d.FullName;
        Assert.Ignore("the sources are not here");
        return null;
    }

    /// <summary>The client's sources; the scene checks, the development endpoint and the scripted test runs are left out.</summary>
    internal static IEnumerable<(string File, string Text)> Sources(string tree, params string[] folders)
    {
        foreach (string folder in folders)
            foreach (string path in Directory.EnumerateFiles(Path.Combine(tree, folder), "*.cs", SearchOption.AllDirectories))
            {
                string file = Path.GetRelativePath(tree, path).Replace('\\', '/');
                if (Regex.IsMatch(file, @"/(obj|bin|\.godot)/|^game/(tests|devtools)/|LiveSession\.\w*Runs\.cs$")) continue;
                yield return (file, Comment.Replace(File.ReadAllText(path), c => new string(' ', c.Length)));
            }
    }

    [Test]
    public void EveryModelMadeInTheClientHasTheSetting()
    {
        var bare = new List<string>();
        int models = 0;
        foreach (var (file, text) in Sources(Tree(), "game").Where(s => !s.Text.TrimStart('\ufeff').StartsWith("#if MS2_TESTHOOKS", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(text, @"new (?:Ms2\.Ui\.)?UiModel\(|\bFieldModel\("))
            {
                models++;
                if (!Regex.IsMatch(text[..m.Index], @"StreamerView\.Model\(\s*(?:[\w.]+\.)?$")) bare.Add($"{file}: {text.Substring(m.Index, Math.Min(60, text.Length - m.Index))}");
            }
        Assert.That(models, Is.GreaterThan(20));
        Assert.That(bare, Is.Empty, "a movie of this model draws real names in streamer mode");
    }

    [Test]
    public void WithTheModeOffAShownNameIsTheNameItself()
    {
        var model = new UiModel(null) { StreamerMode = () => false };
        string name = "Zephyrine", shown = null, group = null, guild = null;
        model.ShownName(name);
        model.ShownGroup(name);
        model.ShownGuild(name);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) (shown, group, guild) = (model.ShownName(name), model.ShownGroup(name), model.ShownGuild(name));
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(new[] { shown, group, guild }, Is.All.SameAs(name));
        Assert.That(bytes, Is.Zero);
    }
}
