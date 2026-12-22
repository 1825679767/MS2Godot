using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Structural guard for the game's event wiring: one handler subscribed twice to one event runs twice, so a notice of the client's
/// one ShowSystemNotice (InvenSlot::TryAddToTrade, invenslot.cpp:1678) came up and went to the chat twice.
/// </summary>
public class EventSubscriptionSiteTests
{
    static readonly Regex Token = new(@"[{}]|(?<![\w.])(?<ev>[A-Za-z_][\w.?!]*)\s*\+=\s*(?<handler>[A-Z]\w*(?:\.\w+)*)\s*;", RegexOptions.Compiled);
    static readonly Regex Noise = new("\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])'|//.*", RegexOptions.Compiled);

    static string GameDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return Path.Combine(dir!.FullName, "game");
    }

    /// <summary>The subscriptions written twice in one block, "line: event += handler".</summary>
    static List<string> Doubles(IEnumerable<string> lines)
    {
        var doubles = new List<string>();
        var blocks = new Stack<HashSet<string>>();
        blocks.Push(new HashSet<string>());
        int n = 0;
        foreach (string line in lines)
        {
            n++;
            foreach (Match m in Token.Matches(Noise.Replace(line, "")))
            {
                if (m.Value == "{") blocks.Push(new HashSet<string>());
                else if (m.Value == "}") { if (blocks.Count > 1) blocks.Pop(); }
                else if (!blocks.Peek().Add($"{m.Groups["ev"].Value} += {m.Groups["handler"].Value}"))
                    doubles.Add($"{n}: {m.Groups["ev"].Value} += {m.Groups["handler"].Value}");
            }
        }
        return doubles;
    }

    [Test]
    public void NoBlockSubscribesOneHandlerTwice()
    {
        string game = GameDir();
        var found = new List<string>();
        int files = 0;
        foreach (string dir in new[] { "ui", "net", "flow", "scripts", "audio" })
        {
            string path = Path.Combine(game, dir);
            if (!Directory.Exists(path)) continue;
            foreach (string file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                files++;
                found.AddRange(Doubles(File.ReadLines(file)).Select(d => $"{Path.GetRelativePath(game, file)}:{d}"));
            }
        }
        Assert.That(files, Is.GreaterThan(50));
        Assert.That(found, Is.Empty, "each handler runs once per event: " + string.Join("\n", found));
    }

    [Test]
    public void ADoubleSubscriptionIsFoundAndOneInAnotherBlockIsNot()
    {
        Assert.That(Doubles(new[] { "{", "c.A += B; // c.A += B;", "if (x) { c.A += B; }", "c.A += C;", "s = \"}\";", "c.A += B;", "}" }),
            Is.EqualTo(new[] { "6: c.A += B" }));
    }
}
