using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every place in src/Ms2.Ui and game/ that hands a name to a text template, a chat line, a notice or a movie is in the reviewed
/// table StreamerNameSites.tsv (file, argument, number of places, reason), unless the argument itself is the shown name
/// (ShownName and the other streamer mode helpers). A new place fails here until it goes through the shown name or is added with
/// its reason; the places that hold a player's name also fail when their number changes. A name from the game data (an item, a
/// map, a control) has no number, so that more of them in the same file pass.
/// The scan reads names of variables: a player's name in a variable called otherwise is not seen here, the packet sweep
/// (StreamerModeLineTests) and the windows' own tests are for that.
/// </summary>
public class StreamerNameSiteTests
{
    static readonly Regex Call = new(@"\b(?:ClientFormat\.\w+|\w*(?:Fmt|Format|KeyF|CommonF|StrF|TextF|Line|Notice|Message)\w*|[hH]ost\??\.(?:Invoke|Set|SetChildText|Obj)|SetText|SetChildText|Text|Invoke|setData|SetVar)\(");
    static readonly Regex Index = new(@"\[""\w+""\]\s*=(?!=)\s*([^;,}]+)");
    static readonly Regex Pair = new(@"\(""\w+"",\s*");
    static readonly Regex Name = new(@"(?<![\w""])\w*(?:[nN]ame|[wW]ho|[sS]ender|[lL]eader|[oO]wner|[gG]room|[bB]ride|[nN]ick|[wW]riter|[aA]uthor|[tT]arget|[pP]artner|[kK]iller|[vV]ictim|[aA]ttacker)\b(?!\s*(?:\(|:|\??\.|\?\[|\[|,?\s*[<>!=]=))");
    static readonly Regex DataName = new(@"^\w*(?:[iI]tem|[nN]pc|[mM]ap|[sS]kill|[qQ]uest|[dD]ungeon|[eE]motion|[tT]itle|[gG]rade|[jJ]ob|[gG]ems|[cC]olor|[cC]ategory|[rR]ecipe|[aA]chieve|[eE]quip\w*|[tT]ype|[cC]lass|[sS]lot|[tT]ab|[cC]ube|[eE]ffect|[sS]tat|[fF]ile|[mM]ovie|[fF]unction|[pP]ackage|[mM]enu|[kK]ey|[eE]vent|[dD]etail|[sS]ource|[sS]earch\w*|[aA]ction|[sS]eason|[bB]ag|[fF]ield|[sS]ound|[iI]mage|[iI]nstance|[rR]esource|[sS]tring|[lL]abel|[cC]ontrol|[bB]ox|[iI]nput|[cC]urrency|[wW]eekday|[dD]ay|[sS]tate|[sS]ocket|[gG]uide|[iI]llust|[dD]ecal|[iI]nstall|[bB]utton|render)Name$|^renderTarget$");
    static readonly Regex Declaration = new(@"^(?:(?:out|ref|in|params)\s+)?(?!new\b|return\b|out\b|ref\b)[\w.<>\[\]]+\??\s+\w+(?:\s*=.*)?$|^out ");
    static readonly Regex Masked = new(@"Shown|shown|Drawn|drawn|=>|MemberLabel|StreamerMode|StreamerNames");
    static readonly Regex Comment = StreamerModeModelTests.Comment, Literal = new(@"""(\\.|[^""])*"""), Space = new(@"\s+");
    static readonly Regex FirstPair = new(@"^\s*\("""), NewObject = new(@"^\s*new\s+object");
    const string Data = "game data";

    /// <summary>The arguments of the call whose text starts at the index, cut at the commas outside brackets and strings.</summary>
    static List<string> Arguments(string s, int i)
    {
        var found = new List<string>();
        int depth = 0, start = i;
        char quote = '\0';
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != 0)
            {
                if (c == '\\') i++;
                else if (c == quote) quote = '\0';
            }
            else if (c is '"' or '\'') quote = c;
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth-- == 0) { found.Add(s[start..i]); return found; }
            }
            else if (c == ',' && depth == 0) { found.Add(s[start..i]); start = i + 1; }
        }
        return found;
    }

    static Dictionary<(string File, string Argument), int> Scan(string file, string text)
    {
        var values = Call.Matches(text).SelectMany(m => Arguments(text, m.Index + m.Length)).Where(a => !FirstPair.IsMatch(a))
            .Concat(Index.Matches(text).Select(m => m.Groups[1].Value))
            .Concat(Pair.Matches(text).Select(m => Arguments(text, m.Index + m.Length).FirstOrDefault() ?? ""));
        var sites = new Dictionary<(string, string), int>();
        foreach (string value in values)
        {
            string argument = Space.Replace(value, " ").Trim(), bare = Literal.Replace(argument, "\"\"");
            if (Masked.IsMatch(bare) || Declaration.IsMatch(bare) || Call.IsMatch(bare) || NewObject.IsMatch(bare)) continue;
            if (Name.Matches(bare).All(n => DataName.IsMatch(n.Value))) continue;
            sites[(file, argument)] = sites.GetValueOrDefault((file, argument)) + 1;
        }
        return sites;
    }

    [Test]
    public void EveryPlaceThatPrintsANameIsReviewed()
    {
        string tree = StreamerModeModelTests.Tree();
        var sites = StreamerModeModelTests.Sources(tree, "src/Ms2.Ui", "game").SelectMany(s => Scan(s.File, s.Text)).ToDictionary(p => p.Key, p => p.Value);
        var reviewed = File.ReadLines(Path.Combine(tree, "tests", "Ms2.Ui.Tests", "StreamerNameSites.tsv")).Where(l => l.Length > 0)
            .Select(l => l.Split('\t')).ToDictionary(r => (r[0], r[1]), r => (Count: r[2], Reason: r[3]));
        var wrong = new List<string>();
        foreach (var ((file, argument), count) in sites)
            if (!reviewed.TryGetValue((file, argument), out var row)) wrong.Add($"not reviewed ({count}): {file}\t{argument}");
            else if (row.Count != "-" && row.Count != count.ToString()) wrong.Add($"{count} places, {row.Count} reviewed: {file}\t{argument}");
        // a row of a player's name without its place could cover a later one; a stale row of a data name does no harm
        foreach (var ((file, argument), row) in reviewed)
        {
            Assert.That(row.Reason, Is.Not.Empty, file);
            Assert.That(row.Reason == Data, Is.EqualTo(row.Count == "-"), $"{file} {argument}: only a name from the game data has no number");
            if (row.Count != "-" && !sites.ContainsKey((file, argument))) wrong.Add($"no such place any more: {file}\t{argument}");
        }
        TestContext.Out.WriteLine($"{sites.Count} arguments at {sites.Values.Sum()} places, {reviewed.Values.Count(r => r.Count != "-")} of them can hold a player's name");
        Assert.That(wrong, Is.Empty, "a player's name goes through ShownName, or its place into StreamerNameSites.tsv with the reason");
    }

    [TestCase("Notice(ClientFormat.Format(text, member.Name));", 1)]
    [TestCase("rows.Add(Host.Obj((\"name\", m.Name), (\"level\", m.Level)));", 1)]
    [TestCase("row[\"sender\"] = mail.Sender;", 1)]
    [TestCase("ChatLine(ClientFormat.Format(text, ShownName(member.Name)));", 0)]
    [TestCase("ChatLine(ClientFormat.Format(text, itemName));", 0)]
    [TestCase("void Notice(string name) { }", 0)]
    [TestCase("// Notice(member.Name)", 0)]
    public void TheScanSeesABareName(string code, int found) => Assert.That(Scan("a", Comment.Replace(code, "")).Values.Sum(), Is.EqualTo(found));

    /// <summary>The HUD sets hooks before it makes its model, and a method taken from a model that is not there throws, which
    /// leaves the HUD unbuilt. A hook for a shown name asks the model when it is called.</summary>
    [Test]
    public void NoHookTakesTheShownNameFromAModelThatMayNotBeThere()
    {
        var group = new Regex(@"\bhudModel\??\.(?:Shown(?:Name|Guild|Group)|IsStreamerMode)\s*(?=[,;)}\]?:])");
        var bad = StreamerModeModelTests.Sources(StreamerModeModelTests.Tree(), "game").SelectMany(f => group.Matches(f.Text).Select(m => f.File + ": " + m.Value)).ToList();
        Assert.That(bad, Is.Empty, "write name => hudModel.ShownName(name)");
    }

    /// <summary>The invite boxes draw the plain name when they get no shown name, so the game has to give it.</summary>
    [Test]
    public void EveryInviteBoxOfTheGameIsGivenTheShownName()
    {
        string game = Path.Combine(StreamerModeModelTests.Tree(), "game");
        var calls = new[] { "ui", "net" }.SelectMany(d => Directory.GetFiles(Path.Combine(game, d), "*.cs", SearchOption.AllDirectories)).SelectMany(File.ReadLines)
            .Where(l => Regex.IsMatch(l, @"\b(Guild|Party|CoupleEmotion)InviteBox\.(Show|OnInvite)\(")).ToList();
        Assert.That(calls, Has.Count.EqualTo(3));
        Assert.That(calls.Where(l => !l.Contains("ShownName")), Is.Empty, "give the box StreamerView.ShownName");
    }

    /// <summary>The classes with a hook for the shown name, and the file that sets it.</summary>
    static readonly Dictionary<string, string> Wired = new()
    {
        ["AchieveNotices"] = "ui/HudScene.Achieve.cs", ["BuddyBook"] = "ui/HudScene.Community.cs", ["ClubBook"] = "ui/HudScene.Club.cs",
        ["DungeonClosingPhotoWindow"] = "ui/HudScene.DungeonClosingPhoto.cs", ["GroupChatBook"] = "ui/HudScene.cs", ["GuildBook"] = "ui/HudScene.Guild.cs",
        ["HomeBlockBook"] = "ui/HudScene.Community.cs", ["HomeNotices"] = "ui/HudScene.HomeAccess.cs", ["MailBook"] = "net/LiveSession.cs",
        ["MentoringBook"] = "ui/HudScene.Mentoring.cs", ["PartyLinks"] = "ui/HudScene.Party.cs", ["PartyNotices"] = "ui/HudScene.Party.cs",
        ["PartyVoteUi"] = "ui/HudScene.Party.cs", ["PvpTeamDialogs"] = "ui/HudScene.PvpTeam.cs", ["RecallUserBox"] = "net/LiveSession.Recall.cs",
        ["SurveyState"] = "ui/HudScene.Survey.cs",
        ["TradeBook"] = "ui/HudScene.Trade.cs", ["WeddingFlowController"] = "ui/HudScene.WeddingHallList.cs",
        ["WeddingReservationRequests"] = "ui/HudScene.WeddingReservation.cs",
    };

    [Test]
    public void EveryHookForTheShownNameIsSet()
    {
        string tree = StreamerModeModelTests.Tree();
        var hooks = typeof(UiModel).Assembly.GetTypes().SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(Func<string, string>) && f.Name.StartsWith("Shown", StringComparison.Ordinal)).ToList();
        Assert.That(hooks.Where(f => f.Name == "ShownName").Select(f => f.DeclaringType.Name), Is.EquivalentTo(Wired.Keys));
        foreach (var file in hooks.GroupBy(f => (File: Wired[f.DeclaringType.Name], f.Name)))
        {
            string text = File.ReadAllText(Path.Combine(tree, "game", file.Key.File));
            Assert.That(Regex.Matches(text, $@"\b{file.Key.Name}\s*=\s*[^;]*\.?Shown").Count, Is.GreaterThanOrEqualTo(file.Count()),
                $"{file.Key.File} sets {file.Key.Name} of {string.Join(", ", file.Select(f => f.DeclaringType.Name))}");
        }
    }
}
