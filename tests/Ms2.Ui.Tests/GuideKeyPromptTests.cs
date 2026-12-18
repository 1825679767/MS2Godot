using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #27: a guide / tutorial text's key tokens ([[keyAction:..]], [[keyActionSub:..]], [[keyText:..]],
/// [[keyDirection:..]], uiguideeventarrow.cpp:389-460) each draw their key (an arrow clip or the key's name) on the cap.
/// Needs MS2_DATA; the restore data and the GMS2 data both run it.
/// </summary>
[DataFixture]
public class GuideKeyPromptTests
{
    static readonly Regex KeyTag = new(@"\[\[(keyText|keyAction|keyActionSub|keyDirection):([^\]]*)\]\]", RegexOptions.Compiled);

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static KeyTable keys { get => keysBySet.Value; set => keysBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static readonly PerDataSet<KeyTable> keysBySet = new();

    static UiModel Model()
    {
        var d = DataSets.Dir();
        if (packs == null)
        {
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
            keys = new KeyTable(packs, "en");
        }
        return new UiModel(tables) { Keys = keys };
    }

    static (GuideEventController c, UiHost h, object tutorial) Open()
    {
        var model = Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, h, h.Child("guideTutorial"));
    }

    static List<object> KeyCaps(UiHost h, object tutorial)
    {
        var container = h.Get(h.Get(h.Get(tutorial, "m_text"), "container"), "instance");
        int n = (int)Rt.ToNumber(h.Get(container, "numChildren"));
        var caps = new List<object>();
        for (int i = 0; i < n; i++)
        {
            var kid = h.Invoke(container, "getChildAt", i);
            if ((kid as AsObject)?.Class?.LocalName == "guide_key") caps.Add(kid);
        }
        return caps;
    }

    /// <summary>What the cap shows: the arrow clip's frame label for an arrow key, else the key's name; "" when it draws nothing.</summary>
    static string Drawn(UiHost h, object cap)
    {
        if (Rt.ToBoolean(h.Get(h.Get(cap, "arrow"), "visible"))) return "arrow:" + Rt.ToString(h.Get(h.Get(cap, "arrow"), "currentLabel"));
        var tf = h.Get(cap, "textField");
        return Rt.ToBoolean(h.Get(tf, "visible")) ? Rt.ToString(h.Get(tf, "text")) : "";
    }

    /// <summary>The first text id of each distinct token (name and value) of the guide table.</summary>
    static SortedDictionary<string, uint> Tokens()
    {
        Model();
        var strings = GuideStrings.Shared(packs, "en");
        var first = new SortedDictionary<string, uint>(StringComparer.Ordinal);
        foreach (uint id in strings.Ids)
            foreach (Match m in KeyTag.Matches(strings.Text(id)))
                first.TryAdd(m.Groups[1].Value + ":" + m.Groups[2].Value, id);
        return first;
    }

    [Test]
    [GameData]
    public void EveryKeyTokenOfTheGuideTableDrawsItsKeyOnTheCap()
    {
        var tokens = Tokens();
        Assert.That(tokens.Count, Is.GreaterThan(5), "the guide table has key tokens");
        var (c, h, tutorial) = Open();
        var blank = new List<string>();
        int guide = 100;
        foreach (var (token, textId) in tokens)
        {
            c.ShowTutorial(guide, (int)textId, true);
            var caps = KeyCaps(h, tutorial);
            int want = 0;
            var parts = new List<(string name, string value)>();
            foreach (Match m in KeyTag.Matches(GuideStrings.Shared(packs, "en").Text(textId)))
            {
                string name = m.Groups[1].Value;
                if (name == "keyDirection") { want += 4; parts.Add((name, m.Groups[2].Value)); continue; }
                want++; parts.Add((name, m.Groups[2].Value));
            }
            Assert.That(caps.Count, Is.EqualTo(want), $"{token} (text {textId}): a cap for each key tag");
            int cap = 0;
            foreach (var (name, value) in parts)
            {
                if (name == "keyDirection") { for (int i = 0; i < 4; i++) Assert.That(Drawn(h, caps[cap++]), Does.StartWith("arrow:"), $"{token}: direction key {i}"); continue; }
                string drawn = Drawn(h, caps[cap++]);
                int priority = name == "keyActionSub" ? 1 : 0;
                string expect = name == "keyText" ? value
                    : keys.GetKeyName(keys.FindKeyByActionAndPriority(GuideNames.ActionId(value), priority));
                // the arrow keys (Up, Down, Left, Right) draw as an arrow clip frame, every other key as its name
                string want1 = expect is "Up" or "Down" or "Left" or "Right" ? "arrow:" + expect : expect;
                Assert.That(drawn, Is.EqualTo(want1), $"{token} (text {textId}) draws the key the table names");
                if (drawn == "") blank.Add(token);
            }
            c.HideTutorial(guide);
        }
        TestContext.WriteLine($"{tokens.Count} distinct key tokens; drawn blank (no binding): [{string.Join(", ", blank.Distinct())}]");
    }

    static readonly Regex AnyTag = new(@"\[\[([A-Za-z]+):([^\]]*)\]\]", RegexOptions.Compiled);

    /// <summary>
    /// The whole list, on both panes: every text of the guide table with a tag, shown on the tutorial line (ShowTutorial
    /// @0x14195a520) and in the summary panel (ShowSummary @0x14195ab40), keyboard state. The summary draws keyText, keyAction and
    /// keyActionSub as a key cap and an icon tag as its icon; the tutorial also draws keyDirection's four arrow caps. Every cap
    /// must draw the key its tag names; a blank cap is only allowed for an action the key table binds to no key, and those are
    /// listed. On a game pad the summary writes a keyAction's pad key as plain text instead (FillText), not a cap.
    /// </summary>
    [Test]
    [GameData]
    public void EveryTagOfEveryGuideTextDrawsItsKeyOnTheTutorialLineAndTheSummary()
    {
        Model();
        var strings = GuideStrings.Shared(packs, "en");
        var (c, h, tutorial) = Open();
        var summaryPane = h.Child("guideSummary");
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var report = new List<string>();
        foreach (bool summary in new[] { false, true })
        {
            int texts = 0, caps = 0, blank = 0;
            var unbound = new SortedSet<string>(StringComparer.Ordinal);
            var wrong = new List<string>();
            foreach (uint id in strings.Ids)
            {
                var tags = AnyTag.Matches(strings.Text(id));
                if (tags.Count == 0) continue;
                texts++;
                if (summary) c.ShowSummary(300, (int)id); else c.ShowTutorial(300, (int)id, true);
                var drawn = KeyCaps(h, summary ? summaryPane : tutorial);
                var want = new List<(string token, string expect, bool bound)>();
                foreach (Match m in tags)
                {
                    string name = m.Groups[1].Value, value = m.Groups[2].Value;
                    if (!summary) kinds[name] = kinds.GetValueOrDefault(name) + 1;
                    if (name == "keyText") want.Add((name + ":" + value, value is "Up" or "Down" or "Left" or "Right" ? "arrow:" + value : value, true));
                    else if (name == "keyDirection" && !summary) for (int i = 0; i < 4; i++) want.Add((name, "arrow:", true));
                    else if (name is "keyAction" or "keyActionSub")
                    {
                        int key = keys.FindKeyByActionAndPriority(GuideNames.ActionId(value), name == "keyActionSub" ? 1 : 0);
                        string n = keys.GetKeyName(key);
                        want.Add((name + ":" + value, n is "Up" or "Down" or "Left" or "Right" ? "arrow:" + n : n, key != 0));
                    }
                }
                if (drawn.Count != want.Count) { wrong.Add($"{id}: {drawn.Count} caps for {want.Count} key tags"); goto next; }
                for (int i = 0; i < want.Count; i++)
                {
                    string got = Drawn(h, drawn[i]);
                    caps++;
                    if (got.Length == 0) { blank++; if (!want[i].bound) unbound.Add(want[i].token); }
                    bool ok = want[i].expect == "arrow:" ? got.StartsWith("arrow:") : got == want[i].expect;
                    if (!ok || got.Length == 0 && want[i].bound) wrong.Add($"{id} {want[i].token}: drew '{got}', the table names '{want[i].expect}'");
                }
            next:
                if (summary) c.HideSummary(300); else c.HideTutorial(300);
            }
            string pane = summary ? "summary" : "tutorial";
            TestContext.WriteLine($"{(DataSets.Dir().Contains("GMS2") ? "GMS2" : "KMS")} {pane}: {texts} texts with a tag, {caps} key caps, {blank} blank"
                + $" (actions bound to no key: [{string.Join(", ", unbound)}])");
            Assert.That(texts, Is.GreaterThan(5), $"{pane}: the guide table has tagged texts");
            report.AddRange(wrong.Select(w => pane + " " + w));
        }
        TestContext.WriteLine("tag kinds (count): " + string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
        Assert.That(report, Is.Empty, "every cap draws the key its tag names; a blank cap only for an action bound to no key");
    }

    [Test]
    [GameData]
    public void TheMoveInventoryAndActionKeysAreBoundAndDrawn()
    {
        // the tutorial prompts of the report: the arrow keys of a diagonal move and the inventory key
        var (c, h, tutorial) = Open();
        var strings = GuideStrings.Shared(packs, "en");
        foreach (string token in new[] { "keyAction:moveUp", "keyAction:moveLeft", "keyAction:moveRight", "keyAction:moveDown", "keyAction:dialogInventory", "keyAction:totalAction", "keyAction:jump", "keyAction:attack", "keyText:Tab" })
        {
            uint id = strings.Ids.FirstOrDefault(i => strings.Text(i).Contains("[[" + token + "]]"));
            if (id == 0) continue;      // a data set whose guide table never names it
            c.ShowTutorial(200, (int)id, true);
            var caps = KeyCaps(h, tutorial);
            Assert.That(caps, Is.Not.Empty, token);
            Assert.That(caps.Select(k => Drawn(h, k)), Has.All.Not.Empty, $"{token} (text {id}): every cap draws its key");
            c.HideTutorial(200);
        }
    }

    /// <summary>
    /// A stored table of one key (the server keeps a single mode 1 bind of a default-keys character and loads only that
    /// on the next mode 0): KeyTable.Apply clears the rest, actionSlot6 is bound to no key and its cap draws blank, as the
    /// client's GetActionKeyName would. The pane's log names the action and the table's size, so a game log shows it.
    /// </summary>
    [Test]
    [GameData]
    public void ABlankCapFromAShortStoredKeyTableIsLogged()
    {
        Model();
        var strings = GuideStrings.Shared(packs, "en");
        uint id = strings.Ids.FirstOrDefault(i => strings.Text(i).Contains("[[keyAction:actionSlot6]]"));
        if (id == 0) Assert.Ignore("this data set's guide table never names actionSlot6");
        int slot6 = GuideNames.ActionId("actionSlot6");
        var defaults = new KeyTable(packs, "en");
        int slotKey = defaults.FindKeyByActionAndPriority(slot6, 0);
        Assert.That(defaults.GetKeyName(slotKey), Is.Not.Empty, "the default table binds actionSlot6");
        var one = defaults.SnapshotBindings().First(b => b.Code != 0 && b.Key != slotKey);
        var stored = new Ms2.Net.Packets.ServerKeyTable();
        stored.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, false, new[] { one }, 0,
            Array.Empty<IReadOnlyList<(int, Ms2.Net.Packets.QuickSlotEntry)>>())));
        var shortTable = new KeyTable(packs, "en");
        shortTable.Apply(stored);
        Assert.That(shortTable.BindingCount, Is.InRange(1, 2), "the stored key (and its left/right pair)");

        var log = new List<string>();
        var c = new GuideEventController { Strings = strings, Log = log.Add };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables) { Keys = shortTable });
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        c.ShowSummary(300, (int)id);
        var caps = KeyCaps(h, h.Child("guideSummary"));
        Assert.That(caps.Select(k => Drawn(h, k)), Has.Some.Empty, "actionSlot6 has no key: its cap is blank");
        Assert.That(log, Has.Some.StartsWith("guide: blank key cap keyAction:actionSlot6 action " + slot6 + " priority 0 key 0 ("),
            "the log names the action and the table's size");

        // the default table draws the key and logs nothing for it
        var (dc, dh, _) = Open();
        var quiet = new List<string>();
        dc.Log = quiet.Add;
        dc.ShowSummary(300, (int)id);
        Assert.That(quiet.Where(l => l.Contains("actionSlot6")), Is.Empty, "a bound action logs no blank cap");
    }

    [Test]
    [GameData]
    public void TheGuidePaneRunsOnTheHudModelWithTheKeyTable()
    {
        // the pane reads the bindings from its model (CKeyTable::GetActionKeyName): the field's HUD gives it the HUD model, whose
        // key table holds the bindings; a model of its own has the empty table and every keyAction key drew a blank cap
        string path = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && path == null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "game/ui/HudScene.cs"))) path = Path.Combine(d.FullName, "game/ui/HudScene.cs");
        Assert.That(path, Is.Not.Null, "HudScene.cs above the test directory");
        string s = Regex.Replace(File.ReadAllText(path), @"\s+", " ");
        Assert.That(s.Contains("guideEvent = new MovieDialog(assets, GuideEvent, hudModel,"), Is.True, "the guide pane takes the HUD model");
        Assert.That(s.Contains("guideEvent = new MovieDialog(assets, GuideEvent, NewModel(),"), Is.False, "and not a model of its own");
    }
}
