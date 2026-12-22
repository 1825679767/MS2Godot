using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The HUD's wiring of the limited offers (UIAdPushDialog 0x4f34, UIAdPushLimitedDialog 0x4f35), which has no data to test.
/// </summary>
public class AdPushHudSiteTests
{
    /// <summary>AdPushEntityLimitedBundle::vfunc_1 (@0x140e42d40, unit_140e3efd0_uiadpushdialog.cpp:983): the window belongs to the
    /// bundle, so making one closes no other and the HUD keeps no single window.</summary>
    [Test]
    public void AnOffersWindowIsItsBundlesOwn()
    {
        var text = Text("ui/HudScene.AdPush.cs");
        Assert.That(Regex.IsMatch(text, @"^\s*AdPushLimitedDialogController\s+\w+;", RegexOptions.Multiline), Is.False, "one window for every bundle");
        Assert.That(Body(text, "OpenAdPushLimited(AdPushEntityLimitedBundle bundle)"), Does.Not.Contain("CloseAdPushLimited()"));
        Assert.That(Body(text, "AdPushDialogController EnsureAdPush()"), Does.Contain(".Follow(c)"));
        Assert.That(Body(text, "void CleanupAdPush()"), Does.Contain("adPushOffers?.CloseAll()"));
    }

    static string Text(string rel) => File.ReadAllText(Path.Combine(GameDir(), rel)).Replace("\r\n", "\n");

    static string Body(string text, string signature)
    {
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), signature);
        int open = text.IndexOf('{', at), depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[open..(i + 1)];
        }
        return text[open..];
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
