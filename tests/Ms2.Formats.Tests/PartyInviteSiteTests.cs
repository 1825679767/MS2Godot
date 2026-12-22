using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every party invite by name goes through PartyBook.SendInvite (CPartyManager::SendPartyMode1, partymanager.cpp:758): the invite, then the
/// sound. The chat link, the party search and mentoring made the packet themselves and were silent.
/// </summary>
public class PartyInviteSiteTests
{
    [Test]
    public void OnlyTheBookMakesAnInvitePacket()
    {
        string root = Root();
        var made = new[] { "src", "game" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && Regex.IsMatch(File.ReadAllText(f), @"\bnew\s+(?:[\w.]+\.)?PartyInviteRequest\s*\("))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal);
        // LiveSession.CallRuns.cs: the scripted run's own line, no player's click
        Assert.That(made, Is.EqualTo(new[] { "LiveSession.CallRuns.cs", "PartySearch.cs" }));
    }

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return d.FullName;
        Assert.Ignore("source tree not found");
        return null!;
    }
}
