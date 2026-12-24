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

    const string Passing = "a message box, a notice or a chat line, gone or answered on its own", Hover = "a hover text or a menu, built each time it is shown", Words = "the user's own name in a client text, built when the text is shown";

    /// <summary>The classes under src/Ms2.Ui that make a shown name and do not follow a switch while they are open, each with the reason.</summary>
    static readonly Dictionary<string, string> NotFollowing = new[]
    {
        (Passing, "AchieveNotices BuddyBook CashShopDialogController ClubBook DungeonClosingPhotoWindow FittingDollDialogController"),
        (Passing, "GroupChatBook GuildBook HomeBlockBook HomeNotices InventoryController InventoryEquip MailBook MentoringBook PartyLinks"),
        (Passing, "PartyNotices PartyVoteUi PvPKillLogController PvpTeamDialogs RecallScrollNotifyController RecallUserBox StoreDialogController"),
        (Passing, "SurveyState SurvivalKillLogDialogController TradeBook WeddingFlowController WeddingReservationRequests"),
        (Passing, "WhisperNotifyController"),
        (Hover, "ItemTooltip PopupMenuController"),
        (Words, "BingoEventDialogController ChapterBookController GuideEventController ItemEventOpenBoxController MassiveEventController RewardNotifyController"),
        (Words, "ShopController SystemTextController UgcItemEditDialogController"),
        ("the options cannot be opened in the character list", "CharacterListController"),
        ("DungeonRoomDialogController draws its panel again", "DungeonRoomInfoPanel"),
        ("the rows of the two markets, whose windows follow the switch where a seller is drawn", "MeratMarketRows"),
        ("not a window: a market product's hover text, built each time it opens", "MeratProductTooltip"),
        ("the lines are kept with the real names, and the chat window draws them again", "MessengerBrowser"),
        ("the movie does not draw the writer; the hover text is built each time", "PlayInstrumentDialogController"),
        ("a side popup, gone on its own", "SidePopupTalkController"),
        ("the names themselves", "UiController"),
        ("the names themselves", "UiModel"),
    }.SelectMany(r => r.Item2.Split(' ').Select(c => (Class: c, Reason: r.Item1))).ToDictionary(r => r.Class, r => r.Reason);

    /// <summary>A window that keeps a name on screen has to draw it again when the user switches the mode. The class is the file's name up to its
    /// first dot, so the parts of a partial class count as one.</summary>
    [Test]
    public void EveryWindowThatShowsANameFollowsTheSwitch()
    {
        var classes = Sources(Tree(), "src/Ms2.Ui").GroupBy(s => Path.GetFileName(s.File).Split('.')[0]).ToDictionary(g => g.Key, g => string.Concat(g.Select(s => s.Text)));
        var showing = classes.Where(c => Regex.IsMatch(c.Value, @"\bShown(Name|Guild|Address)\(|\bShownSelfName\b")).ToList();
        var follow = showing.Where(c => Regex.IsMatch(c.Value, @"override\s+void\s+OnStreamerModeChanged\(")).Select(c => c.Key).ToHashSet();
        Assert.That(follow, Has.Count.GreaterThan(45));
        Assert.Multiple(() =>
        {
            Assert.That(showing.Select(c => c.Key).Where(c => !follow.Contains(c) && !NotFollowing.ContainsKey(c)), Is.Empty,
                "shows a player's name: override OnStreamerModeChanged to draw it again when streamer mode is switched while the window is open, or, when no name stays on screen, name the class in NotFollowing with the reason");
            Assert.That(NotFollowing.Keys.Where(c => follow.Contains(c) || showing.All(s => s.Key != c)), Is.Empty, "no longer needed in NotFollowing: remove the row");
        });
    }
}
