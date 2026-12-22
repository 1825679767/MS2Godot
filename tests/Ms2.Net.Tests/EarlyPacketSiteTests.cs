using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The packets a server sends between the field's load and the own FieldAddUser. The client's handlers of these ask only the
/// field's services (OnHomeAction kind 12 sub 0, scenestategame.cpp:8360-8373; FUN_1410c4850 / FUN_1410c4e20 / FUN_1410c4b50,
/// cubemapinformationservice_3.cpp:2717-2772), never the local player, so ours must not wait for one.
/// </summary>
public class EarlyPacketSiteTests
{
    [Test]
    public void TheHomesNoticeTextsNeedNoLocalPlayer()
    {
        var body = Block(Source("LiveSession.HomeNotices.cs"), "if (packet is HomeActionPacket.CubeNotice n)");
        Assert.That(body, Does.Contain("FieldCubeCells()?.SetNotice("));
        Assert.That(body, Does.Not.Match(@"\bplayer\b"));
    }

    [Test]
    public void AnotherBuildersCubesNeedNoLocalPlayer()
    {
        var text = Source("LiveSession.Interact.cs");
        foreach (var call in new[] { "MarksDesignChanged(placed,", "Apply(placed,", "MarksDesignChanged(removed,", "Apply(removed)" })
            Assert.That(Regex.Matches(text, @"(?<on>[\w.]+)\??\." + Regex.Escape(call)).Select(m => m.Groups["on"].Value),
                Is.EqualTo(new[] { "fieldCells" }), call);
        Assert.That(Regex.Matches(text, @"var fieldCells = FieldCubeCells\(\);"), Has.Count.EqualTo(2));
    }

    static string Source(string name) => File.ReadAllText(Path.Combine(GameDir(), "net", name)).Replace("\r\n", "\n");

    /// <summary>The braces' text after a statement head, without its line comments.</summary>
    static string Block(string text, string head)
    {
        int at = text.IndexOf(head, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), head);
        int open = text.IndexOf('{', at), depth = 0, end = open;
        for (; end < text.Length; end++)
            if (text[end] == '{') depth++;
            else if (text[end] == '}' && --depth == 0) break;
        return Regex.Replace(text[open..end], @"//.*", "");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Net")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        throw new DirectoryNotFoundException("game/ not found above " + AppContext.BaseDirectory);
    }
}
