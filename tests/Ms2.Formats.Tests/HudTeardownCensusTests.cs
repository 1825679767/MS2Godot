using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The HUD scene's session watches: every <c>Action unwatch…</c> field of the HudScene partials is invoked by a method that the
/// scene's _ExitTree reaches (directly, or through the teardown helpers it calls), so the live session, which outlives every HUD
/// scene, never keeps a freed scene's handlers. A field that is released only by its own reopen path (the minimap portals' rebuild)
/// is not enough: a logout to character select leaves it.
/// </summary>
public class HudTeardownCensusTests
{
    static readonly Regex Field = new(@"^\s*(?:System\.)?Action\s+((?:unwatch\w+\s*,?\s*)+);", RegexOptions.Multiline);
    static readonly Regex Head = new(@"^    (?:(?:public|private|internal|protected|static|override|async)\s+)*[\w<>\[\]\.?,]+\s+(\w+)\s*\([^;{]*\)\s*(?:\{|=>)?\s*$", RegexOptions.Multiline);

    [Test]
    public void EveryUnwatchFieldIsInvokedByAMethodThatTheExitTreeReaches()
    {
        var ui = UiDir();
        var texts = Directory.GetFiles(ui, "HudScene*.cs").Select(File.ReadAllText).ToList();
        var fields = texts.SelectMany(t => Field.Matches(t)).SelectMany(m => Regex.Matches(m.Groups[1].Value, @"unwatch\w+").Select(x => x.Value)).Distinct().ToList();
        Assert.That(fields.Count, Is.GreaterThan(50), "the census found the fields");

        // method name -> its bodies (a method can be declared in several partials with different overloads)
        var bodies = new Dictionary<string, List<string>>();
        foreach (var t in texts)
        {
            var heads = Head.Matches(t).ToList();
            for (int i = 0; i < heads.Count; i++)
            {
                int end = i + 1 < heads.Count ? heads[i + 1].Index : t.Length;
                (bodies.TryGetValue(heads[i].Groups[1].Value, out var l) ? l : bodies[heads[i].Groups[1].Value] = new()).Add(t[heads[i].Index..end]);
            }
        }
        Assert.That(bodies.ContainsKey("_ExitTree"), Is.True);

        var reached = new HashSet<string>();
        var queue = new Queue<string>(new[] { "_ExitTree" });
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!reached.Add(name) || !bodies.TryGetValue(name, out var list)) continue;
            foreach (var body in list)
                foreach (Match c in Regex.Matches(body, @"\b(\w+)\s*\("))
                    if (bodies.ContainsKey(c.Groups[1].Value)) queue.Enqueue(c.Groups[1].Value);
        }
        var text = string.Join("\n", reached.Where(bodies.ContainsKey).SelectMany(n => bodies[n]));
        // a watch can also release itself when the scene leaves the tree: TreeExiting += () => unwatchX?.Invoke();
        text += "\n" + string.Join("\n", texts.SelectMany(t => t.Split('\n')).Where(l => l.Contains("TreeExiting +=")));
        var missing = fields.Where(f => !Regex.IsMatch(text, @"\b" + f + @"\s*(\?\.Invoke\(\)|\()")).ToList();
        Assert.That(missing, Is.Empty, "unwatch fields no teardown reaches");
    }

    [Test]
    public void OwnNameTagSkinSubscriptionIsAReleasedNamedHandler()
    {
        // the session outlives every HUD scene: a lambda subscription could never be removed and kept each freed scene alive
        var text = string.Join("\n", Directory.GetFiles(UiDir(), "HudScene*.cs").Select(File.ReadAllText));
        var adds = Regex.Matches(text, @"OwnNameTagSkinChanged\s*\+=\s*(.+?);").Select(m => m.Groups[1].Value.Trim()).ToList();
        Assert.That(adds, Is.Not.Empty, "the HUD tag follows the own name tag gem");
        foreach (var a in adds)
        {
            Assert.That(a, Does.Match(@"^\w+$"), "a named handler, so the unwatch can remove it");
            Assert.That(Regex.IsMatch(text, @"OwnNameTagSkinChanged\s*-=\s*" + a + @"\b"), Is.True, "unsubscribed with the live player watch");
        }
        Assert.That(Regex.IsMatch(text, @"unwatchLivePlayer\s*\+=\s*\(\)\s*=>\s*live\.OwnNameTagSkinChanged\s*-="), Is.True,
            "the removal is registered on unwatchLivePlayer, which _ExitTree invokes");
    }

    [Test]
    public void EveryOwnCharacterSubscriptionOfTheBuffWatchIsRemovedByItsUnwatch()
    {
        // live.Me outlives every HUD scene: a "+=" of the buff / worn-equipment watch without its "-=" in unwatchBuffs keeps the freed
        // scene alive and calls its handler on a field change or after the logout (the own pet change leaked this way)
        string text = File.ReadAllText(Path.Combine(UiDir(), "HudScene.cs"));
        int from = text.IndexOf("Action onEquip = RefreshOwnWorn;", StringComparison.Ordinal);
        int head = text.IndexOf("unwatchBuffs = () =>", from, StringComparison.Ordinal);
        int end = text.IndexOf("buffs.ClearAll();", head, StringComparison.Ordinal);
        Assert.That(from, Is.GreaterThanOrEqualTo(0));
        Assert.That(head, Is.GreaterThan(from));
        Assert.That(end, Is.GreaterThan(head));
        string subscribed = text[from..head], released = text[head..end];
        var adds = Regex.Matches(subscribed, @"live\.Me\.(\w+)\s*\+=\s*(\w+);").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.That(adds.Select(a => a.Item1), Does.Contain("PetChanged"), "the census found the own pet watch");
        Assert.That(adds.Count, Is.GreaterThanOrEqualTo(5));
        foreach (var (ev, handler) in adds)
            Assert.That(Regex.IsMatch(released, @"live\.Me\." + ev + @"\s*-=\s*" + handler + @"\s*;"), Is.True, $"live.Me.{ev} -= {handler} in unwatchBuffs");
    }

    [Test]
    public void PetEvolvedAndRemadeTakeTheNewItemIntoTheOwnPet()
    {
        // the remade or evolved summoned pet item replaces the own PC's pet item (PC::SetPetItem), so the worn pet term follows it
        string text = File.ReadAllText(Path.Combine(UiDir(), "HudScene.PetSystem.cs"));
        var m = Regex.Match(text, @"c\.PetEvolved\s*=.*?(?=\r?\n\s*(?:var table|c\.\w+\s*=))", RegexOptions.Singleline);
        Assert.That(m.Success, Is.True);
        Assert.That(m.Value, Does.Contain("live.Me.ReplacePetItem("));
        Assert.That(m.Value, Does.Contain("RefreshItemSlot(uid)"));
    }

    [Test]
    public void ItemPreviewHudCursorExitsOnEscapeAndHudTeardown()
    {
        var ui = UiDir();
        var texts = Directory.GetFiles(ui, "HudScene*.cs").Select(File.ReadAllText).ToList();
        var bodies = new Dictionary<string, List<string>>();
        foreach (var t in texts)
        {
            var heads = Head.Matches(t).ToList();
            for (int i = 0; i < heads.Count; i++)
            {
                int end = i + 1 < heads.Count ? heads[i + 1].Index : t.Length;
                (bodies.TryGetValue(heads[i].Groups[1].Value, out var l) ? l : bodies[heads[i].Groups[1].Value] = new()).Add(t[heads[i].Index..end]);
            }
        }
        var reached = new HashSet<string>();
        var queue = new Queue<string>(new[] { "_ExitTree" });
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!reached.Add(name) || !bodies.TryGetValue(name, out var list)) continue;
            foreach (var body in list)
                foreach (Match c in Regex.Matches(body, @"\b(\w+)\s*\("))
                    if (bodies.ContainsKey(c.Groups[1].Value)) queue.Enqueue(c.Groups[1].Value);
        }
        string exitText = string.Join("\n", reached.Where(bodies.ContainsKey).SelectMany(n => bodies[n]));
        string escapeText = string.Join("\n", bodies.GetValueOrDefault("Escape") ?? new List<string>());
        string previewText = File.ReadAllText(Path.Combine(ui, "HudScene.ItemPreview.cs"));

        Assert.That(exitText, Does.Contain("ExitItemPreviewHud("), "_ExitTree must unlock ItemPreview cursor on field change / logout / teardown");
        Assert.That(escapeText, Does.Contain("ExitItemPreviewHud("), "Escape must unlock ItemPreview cursor");
        Assert.That(previewText, Does.Not.Contain("itemPreviewHudOn = now;"), "cursor null check must run before mutating HUD mode state");
    }

    [Test]
    public void MyInfoCodiClosetAndItemPreviewTeardownAreGuarded()
    {
        var ui = UiDir();
        string teardownText = File.ReadAllText(Path.Combine(ui, "HudScene.Teardown.cs"));
        string previewText = File.ReadAllText(Path.Combine(ui, "HudScene.ItemPreview.cs"));
        string closetText = File.ReadAllText(Path.Combine(ui, "HudScene.Closet.cs"));

        Assert.That(teardownText, Does.Contain("unwatchMyInfo?.Invoke()"), "MyInfo session subscriptions must unwatch on HUD teardown");
        Assert.That(teardownText, Does.Contain("ClosetTabName = null"), "ClosetTabName must be cleared on HUD teardown");
        Assert.That(closetText, Does.Contain("unwatchCloset"), "Closet live subscriptions must unwatch on HUD teardown");
        Assert.That(previewText, Does.Contain("if (itemPreview == c)"), "ItemPreview Unloaded must guard against stale controller");
        Assert.That(previewText, Does.Contain("if (itemPreviewMovie == m)"), "ItemPreview Unloaded must guard against stale movie");
    }

    [Test]
    public void MyInfoRecordAndSessionHandlersAreReleasedByTheTornDownWatch()
    {
        // the character window open with the scene leaving (a logout to character select): the record hooks (WatchRecord) and
        // the session handlers must be in the release the scene's teardown runs, not only in the window's own unload
        string text = File.ReadAllText(Path.Combine(UiDir(), "HudScene.cs"));
        var m = Regex.Match(text, @"Action (\w+) = \(\) =>\s*\{(?<body>[^}]*)\};\s*unwatchMyInfo = \1;");
        Assert.That(m.Success, Is.True, "OpenMyInfo keeps its release in unwatchMyInfo");
        string body = m.Groups["body"].Value;
        foreach (string release in new[] { "unwatchRecord()", "AchievesChanged -=", "OwnMottoChanged -=", "OwnCodiTabActivated -=", "OwnCodiTabActiveChanged -=" })
            Assert.That(body, Does.Contain(release), "unwatchMyInfo must run " + release);
    }

    [Test]
    public void CubeAvatarViewResetZoomPreservesFramedDistances()
    {
        string cubeText = File.ReadAllText(Path.Combine(UiDir(), "CubeAvatarView.cs"));
        Assert.That(cubeText, Does.Not.Contain("new AvatarZoom(DefaultEye"), "ResetZoom must not discard computed framing distances");
        Assert.That(cubeText, Does.Contain("zoom.Reset()"));
    }

    [Test]
    public void CashShopUnwatchDropsSessionDelegateClosures()
    {
        string text = File.ReadAllText(Path.Combine(UiDir(), "HudScene.CashShop.cs"));
        int start = text.IndexOf("unwatchCashShop = () =>", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "unwatchCashShop teardown handler must exist");
        int end = text.IndexOf("unwatchCashShop = null;", start, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(start), "unwatchCashShop must clear its own field");
        string body = text[start..end];
        Assert.That(body, Does.Contain("state.ItemHasStringTag0x13 ="), "unwatchCashShop must reset ItemHasStringTag0x13 so LiveSession drops the HudScene closure");
        Assert.That(body, Does.Contain("state.FigureAddressPageUrl ="), "unwatchCashShop must reset FigureAddressPageUrl to its default");
    }

    /// <summary>ChatLog is static and outlives every HudScene: the wedding hooks WireUserChat sets (Wedding, WeddingFacts and
    /// EnterWeddingHall capture the scene and the session) must go with the other chat hooks in unwatchChat.</summary>
    [Test]
    public void ChatUnwatchDropsTheWeddingHooks()
    {
        string text = File.ReadAllText(Path.Combine(UiDir(), "HudScene.cs"));
        int start = text.IndexOf("unwatchChat = () =>", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "unwatchChat teardown handler must exist");
        int end = text.IndexOf('\n', start);
        string body = text[start..end];
        foreach (string hook in new[] { "ChatLog.Wedding = null", "ChatLog.WeddingFacts = null", "ChatLog.EnterWeddingHall = null" })
            Assert.That(body, Does.Contain(hook), "unwatchChat must clear " + hook);
        foreach (string hook in new[] { "ChatLog.Wedding = ", "ChatLog.WeddingFacts = ", "ChatLog.EnterWeddingHall = " })
            Assert.That(text, Does.Contain(hook), "WireUserChat sets " + hook);
    }

    static string UiDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game", "ui");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
