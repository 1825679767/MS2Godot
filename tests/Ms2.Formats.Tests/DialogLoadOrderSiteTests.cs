using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A MovieDialog loads its movie in its constructor, OnLoadComplete included. What the load reads has to be set before the
/// constructor runs; set after it, the dialog opens with the values of an empty one.
/// </summary>
public class DialogLoadOrderSiteTests
{
    /// <summary>CInstrumentManager::SetInstrument (@0x140d07130) stores the instrument, then opens the dialog, whose OnLoadComplete
    /// (@0x14100a470) reads the slot count from it. The bag it asks for is made after the window is in the tree.</summary>
    [Test]
    public void TheInstrumentIsSetBeforeItsWindowLoads()
    {
        var body = Method("HudScene.Instrument.cs", "OpenInstrumentItem");
        int load = At(body, "new MovieDialog("), added = At(body, "uiRoot.AddChild(instrumentMovie)");
        Assert.That(At(body, "mgr.SetInstrument("), Is.LessThan(load));
        Assert.That(At(body, "OpenInstrumentBag(bagTab)"), Is.GreaterThan(added));
        Assert.That(body, Does.Contain("Kept = instrumentKept"), "the octave is kept over a close");
    }

    /// <summary>The invite window is placed beside the mentoring window at the end of its load (@0x140c2e2c0).</summary>
    [Test]
    public void TheInviteWindowKnowsItsNeighbourBeforeItLoads()
    {
        var body = Method("HudScene.Mentoring.cs", "OpenInviteMentoring");
        Assert.That(At(body, "c.Beside = mentoring;"), Is.LessThan(At(body, "new MovieDialog(")));
    }

    /// <summary>The sale's chat line (itemugcmesh.cpp:1106) goes to the chat log.</summary>
    [Test]
    public void TheShopWritesTheSoldLine() =>
        Assert.That(File.ReadAllText(Path.Combine(GameDir(), "ui", "HudScene.Shop.cs")), Does.Match(@"SoldLine = .*AddSoldItemLine\("));

    static int At(string text, string part)
    {
        int at = text.IndexOf(part, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{part} not found");
        return at;
    }

    static string Method(string file, string name)
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "ui", file)).Replace("\r\n", "\n");
        var m = Regex.Match(text, @"void " + name + @"\([^)]*\)\s*\{.*?\n    \}\n", RegexOptions.Singleline);
        Assert.That(m.Success, $"{name} not found");
        return m.Value;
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
