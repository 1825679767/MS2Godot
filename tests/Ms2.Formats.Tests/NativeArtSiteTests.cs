using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Where the native windows' pictures are made (game/ui/native/README.md, "The pictures of a window"). The perf gate's
/// field.*.window_arts counts the windows whose pictures are made in the field load, but not what is started as a part of the HUD
/// (NativeWindowArt.StartPart) nor what is flattened without NativeWindowArt. So the parts are listed here with the reason why the
/// first frame can show them, and nothing else flattens pictures.
/// </summary>
public class NativeArtSiteTests
{
    /// <summary>The parts of the HUD: what its canvas asks for, and how the first frame of a field can show it.</summary>
    static readonly Dictionary<string, string> Parts = new(StringComparer.Ordinal)
    {
        ["BuffStripCanvas.Ask"] = "the buffs a character enters the field with",
        ["TargetBarCanvas.Ask"] = "a monster beside the place the character enters at is its target at once",
        ["KillCountCanvas.Ask"] = "its dialog is made with the HUD, and the first kill shows it at once",
        ["CastBarCanvas.Ask"] = "its dialog is made with the HUD, and the first cast shows it at once",
        ["MinimapCanvas.Ask"] = "always shown",
        ["MainBarCanvas.AskBar"] = "always shown: values, slots and buttons",
        ["ExpBarCanvas.AskExp"] = "always shown",
        ["ExpBarCanvas.AskPrestige"] = "always shown for a character with prestige",
        ["ChatCanvas.Ask"] = "always shown",
        ["GroupChatBarCanvas.Ask"] = "always shown beside the chat",
        ["GroupChatCanvas.Ask"] = "a player who is in a group chat already has its window open (else it is started as a window)",
        ["QuestGuideCanvas.Ask"] = "the tracker is made with the HUD and shows the character's quests",
        ["PartyCanvas.Ask"] = "a player who is in a party already has its frames open (else it is started as a window)",
        ["PhoneChatCanvas.Ask"] = "the phone's chat, always shown in place of the chat windows",
        ["PhoneChatCanvas.AskButton"] = "its button, always shown",
    };

    /// <summary>The files that may flatten pictures: each makes them on a worker and counts them.</summary>
    static readonly string[] Makers = { "ui/native/NativeWindowArt.cs", "ui/native/PhoneArt.cs" };

    /// <summary>An Ask that is no window's or part's own: it is called by another one, or a check scene's only.</summary>
    static readonly string[] Shared = { "RewardPainter.Ask", "TalkScenery.Ask", "MainInfoCanvas.Ask", "SlotRow.Ask", "MainBarCanvas.Ask", "PadCanvas.Ask", "MapPainter.Ask" };

    [Test]
    public void EveryPartOfTheHudIsListed()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (file, text) in Sources())
            foreach (Match m in Regex.Matches(text, @"\bStartPart\((?!UiAssets )([^;]*)\)"))
            {
                if (file == "ui/native/NativeWindowArt.cs") continue;       // Start's own call
                var ask = Regex.Match(m.Groups[1].Value, @"(\w+)\.(Ask\w*)\s*$");
                found.TryAdd(ask.Success ? $"{ask.Groups[1].Value}.{ask.Groups[2].Value}" : m.Value, file);
            }
        Assert.That(found.Keys.Except(Parts.Keys).Select(k => $"game/{found[k]}: {k}"), Is.Empty,
            "started in the field load, not listed: use NativeWindowArt.Start in PrepareWindowArts, or list it with the reason why the first frame shows it");
        Assert.That(Parts.Keys.Except(found.Keys), Is.Empty, "listed, started nowhere");
    }

    [Test]
    public void OnlyTheCountedMakersFlattenPictures()
    {
        var bad = new List<string>();
        foreach (var (file, text) in Sources())
            if (!Makers.Contains(file))
                foreach (Match m in Regex.Matches(text, @"\bnew (Native\.)?(NativePictures|NativeWindowArt|PhoneArt)\("))
                    bad.Add($"game/{file}: {m.Value}");
        Assert.That(bad, Is.Empty, "pictures flattened where the perf gate does not count them: use NativeWindowArt.Start");
        var phone = Sources().Single(f => f.File == "ui/native/PhoneArt.cs").Text;
        Assert.That(phone, Does.Contain("NativeWindowArt.Start(").And.Contain("NativeWindowArt.CountWindow()"), "a phone window's pictures are counted with and without slots");
    }

    /// <summary>Every window's and part's pictures have a cap in the cost check and are looked through by the census.</summary>
    [TestCase("NativeArtCostCheck.cs")]
    [TestCase("NativePictureCensusCheck.cs")]
    public void EveryAskHasARowInTheCheck(string check)
    {
        var asks = Sources().Where(s => s.File.StartsWith("ui/native/", StringComparison.Ordinal))
            .SelectMany(s => Regex.Matches(s.Text, @"public static void (Ask\w*)\(NativePictures ").Select(m => $"{Path.GetFileName(s.File).Split('.')[0]}.{m.Groups[1].Value}"))
            .Except(Shared).ToList();
        Assert.That(asks, Has.Count.GreaterThanOrEqualTo(19));
        var text = File.ReadAllText(Path.Combine(GameDir(), "tests", check));
        Assert.That(asks.Where(a => !Regex.IsMatch(text, $@"\b{Regex.Escape(a)}\b")), Is.Empty, $"no row in game/tests/{check}");
    }

    static IEnumerable<(string File, string Text)> Sources()
    {
        var game = GameDir();
        foreach (var dir in new[] { "ui", "scripts", "flow", "net", "audio" })
            foreach (var path in Directory.EnumerateFiles(Path.Combine(game, dir), "*.cs", SearchOption.AllDirectories))
                yield return (Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/'), Regex.Replace(File.ReadAllText(path), @"//[^\n]*", ""));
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
