using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The guide event pane (UIGuideEvent, uiguideeventarrow.cpp) run by its movie: the guide strings it reads, the
/// tutorial balloon, the summary panel and the text tips with their [[name:value]] tags (needs MS2_DATA).
/// </summary>
[DataFixture]
public class GuideEventTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static KeyTable keys { get => keysBySet.Value; set => keysBySet.Value = value; }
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

    static UiHost Load(GuideEventController c)
    {
        var m = Model();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        TestContext.WriteLine($"{c.Movie}: calls [{string.Join(", ", h.Calls)}] unhandled [{string.Join(", ", h.Unhandled)}]");
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return h;
    }

    /// <summary>The movie's child of the entity (the guideTutorial / guideSummary script).</summary>
    static object Child(UiHost h, string name) => h.Child(name);

    /// <summary>The text container's children (clearContents empties m_container; every add appends to it).</summary>
    static object[] Contents(UiHost h, object child)
    {
        var container = h.Get(h.Get(h.Get(child, "m_text"), "container"), "instance");
        int n = (int)Rt.ToNumber(h.Get(container, "numChildren"));
        var r = new object[n];
        for (int i = 0; i < n; i++) r[i] = h.Invoke(container, "getChildAt", i);
        return r;
    }

    /// <summary>The plain text of a text part child (htmlText gives the movie's canonicalised html back).</summary>
    static string TextOf(UiHost h, object child) => Rt.ToString(h.Get(h.Get(child, "textField"), "text"));

    [Test]
    [GameData]
    public void TheStringsLoadWithTheirVoicesAndObjectWords()
    {
        Model();
        var s = GuideStrings.Parse(packs, "en");
        Assert.That(s.Text(5), Is.Not.Empty, "a plain text loads");
        Assert.That(s.Text(10591), Does.Contain("\n"), "the \\n of the xml is a line break");
        Assert.That(s.Text(10591), Does.Contain("<font"), "the html tags are kept as loaded");
        // CStringTable's load replaces the object words ("$item:30000598$"), the [[..]] tags are kept for the pane
        Assert.That(s.Text(10720), Does.Not.Contain("$"));
        Assert.That(s.Text(10720), Does.Contain("[[keyAction:get]]"));
        // the voices are kept apart from the texts
        Assert.That(s.Voice(1030), Is.Not.Empty);
        Assert.That(s.Voice(5), Is.Empty);
        // key 420 has feature="SurvivalTutorial": off in the KMS data, so the key is skipped; on in the GMS2 data
        bool survival = Ms2.Ui.FeatureElements.IsAvailable(packs, "", "SurvivalTutorial");
        Assert.That(s.Text(420), survival ? Is.Not.Empty : Is.Empty, "a key of an off feature is skipped");
        // the shared table is built once per language
        Assert.That(GuideStrings.Shared(packs, "en"), Is.SameAs(GuideStrings.Shared(packs, "en")));
    }

    [Test]
    public void TheStringsCacheKeepsATextTheObjectWordsLeftEmpty()
    {
        // LoadGuideStrings stores the name after ReplaceObjectWords even when that leaves it empty (an object word of an
        // id the data does not name): the id is still a row, and the cache gives it back as one
        var s = new GuideStrings();
        s.TextMap[7] = "";
        s.TextMap[8] = "text";
        s.VoiceMap[8] = "voice";
        s.VoiceMap[9] = "voice only";
        var cached = GuideCache.ReadStringsBody(GuideCache.WriteStringsBody(s));
        Assert.That(cached, Is.Not.Null);
        Assert.That(GuideCache.FirstStringsDifference(s, cached), Is.Null);
        Assert.That(cached.Ids, Is.EqualTo(new uint[] { 7, 8 }));
        Assert.That(cached.Voice(9), Is.EqualTo("voice only"));
    }

    [Test]
    [GameData]
    public void TheStringsCacheGivesTheLoadedTable()
    {
        Model();
        using (var shared = new PackSet(packs.DataDir))
        {
            var sw = Stopwatch.StartNew();
            var body = GuideCache.WriteStringsBody(GuideStrings.Parse(shared, "en"));
            TestContext.Progress.WriteLine($"guide strings: built in {sw.Elapsed.TotalMilliseconds:F0} ms, {body.Length / 1024} KB");

            sw.Restart();
            var parsed = GuideStrings.Parse(shared, "en");
            double parseMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var cached = GuideCache.ReadStringsBody(body);
            TestContext.Progress.WriteLine($"guide strings: parse {parseMs:F1} ms, cache read {sw.Elapsed.TotalMilliseconds:F1} ms");

            Assert.That(cached, Is.Not.Null);
            Assert.That(GuideCache.FirstStringsDifference(parsed, cached), Is.Null);
        }

        // a corrupted body reads as null: cut short, a trailing byte, another version, a bad end mark
        var bytes = GuideCache.WriteStringsBody(GuideStrings.Parse(packs, "en"));
        Assert.That(GuideCache.ReadStringsBody(bytes[..^6]), Is.Null);
        Assert.That(GuideCache.ReadStringsBody(bytes.Concat(new byte[] { 0 }).ToArray()), Is.Null);
        var v = (byte[])bytes.Clone(); v[4]++;
        Assert.That(GuideCache.ReadStringsBody(v), Is.Null);
        var m = (byte[])bytes.Clone(); m[^1] ^= 0xFF;
        Assert.That(GuideCache.ReadStringsBody(m), Is.Null);
    }

    /// <summary>
    /// GitHub issue #162. vfunc_3 (@0x1419599a0, uiguideeventarrow.cpp:104) unloads the movie at the field leave
    /// (FUN_1422dc080), so a summary or tutorial still up goes with it. Their isShowing (GuideTutorial.isShowing, the
    /// summary inherits it) is only the "show" label of the opening frames: a panel left up reads not showing, and a leave
    /// that asked it first kept a trigger summary with no duration (a dungeon's lever hint) on the next field.
    /// </summary>
    [Test]
    [GameData]
    public void TheLeaveHidesASummaryOrTutorialLeftUpAfterItsOpening()
    {
        Model();
        uint now = 10_000;
        var c = new GuideEventController { NowMs = () => now, Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        foreach (var (name, show) in new (string, System.Action)[]
                 {
                     ("guideSummary", () => c.ShowSummary(7, 110, 0)),
                     ("guideTutorial", () => c.ShowTutorial(7, 110, true)),
                 })
        {
            var panel = Child(h, name);
            show();
            for (int i = 0; i < 300 && Rt.ToBoolean(h.Invoke(panel, "isShowing")); i++) { h.Player.Tick(); now += 16; c.Process(); }
            Assert.That((Rt.ToBoolean(h.Invoke(panel, "isShowing")), Rt.ToBoolean(h.Get(panel, "visible"))), Is.EqualTo((false, true)),
                name + ": past its opening the panel is up and reads not showing");
            c.Hide();
            for (int i = 0; i < 60; i++) { h.Player.Tick(); now += 16; c.Process(); }
            Assert.That(Rt.ToBoolean(h.Get(panel, "visible")), Is.False, name + ": the leave hides it");
            Assert.That(Contents(h, panel), Is.Empty, name + ": and empties it");
        }
    }

    [Test]
    [GameData]
    public void ASummaryShowsItsTextKeyButtonAndIconAndExpires()
    {
        // ShowSummary (@0x14195ab40): the panel's contents from the text's parts — 110 is
        // "Move using the [[keyAction:moveRight]] directional keys", so a text, the key of moveRight (the Right arrow
        // key's icon) and a text; 2220's [[icon:portal]] is the portal icon
        Model();
        uint now = 10_000;
        var sounds = new List<string>();
        var c = new GuideEventController
        {
            NowMs = () => now,
            Strings = GuideStrings.Parse(packs, "en"),
            SystemSound = sounds.Add,
        };
        var h = Load(c);
        Assert.That(c.Loaded, Is.True);
        var summary = Child(h, "guideSummary");
        Assert.That(Rt.ToBoolean(h.Get(summary, "visible")), Is.False);

        c.ShowSummary(1, 110, 20000);
        Assert.That(c.SummaryShowing, Is.True);
        Assert.That(Rt.ToBoolean(h.Get(summary, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(h.Invoke(summary, "isShowing")), Is.True);
        var contents = Contents(h, summary);
        // 110's parts: a text, the moveRight key button, a text (no exact text asserted: the data's words are not ours)
        Assert.That(contents.Length, Is.EqualTo(3));
        Assert.That(TextOf(h, contents[0]), Is.Not.Empty);
        Assert.That(TextOf(h, contents[2]), Is.Not.Empty);
        // the key button: the default binding of moveRight is a direction key, so it shows its icon (GuideKey.setButtonText)
        Assert.That((contents[1] as AsObject)?.Class?.LocalName, Is.EqualTo("guide_key"));
        Assert.That(Rt.ToBoolean(h.Get(h.Get(contents[1], "arrow"), "visible")), Is.True, "the moveRight key's icon");
        Assert.That(Rt.ToBoolean(h.Get(h.Get(contents[1], "textField"), "visible")), Is.False);

        c.ShowSummary(1, 2220, 0);
        contents = Contents(h, summary);
        // 2220's parts: a text, the portal icon, a text
        Assert.That(contents.Length, Is.EqualTo(3));
        Assert.That(TextOf(h, contents[0]), Is.Not.Empty);
        Assert.That(TextOf(h, contents[2]), Is.Not.Empty);
        Assert.That((contents[1] as AsObject)?.Class?.LocalName, Is.EqualTo("guide_summary_icon"));
        Assert.That(c.SummaryShowing, Is.True);
        now += 1;
        c.Process();
        Assert.That(c.SummaryShowing, Is.True, "no duration, no expiry");
        Assert.That(sounds, Is.Empty, "a summary plays no system sound");

        // the duration (the server's trigger packets pass one): the panel hides when it is up
        c.ShowSummary(7, 110, 100);
        now += 101;
        c.Process();
        Assert.That(c.SummaryShowing, Is.False);
        // HideSummary of another guide id is ignored; of its own it hides
        c.ShowSummary(7, 110, 0);
        c.HideSummary(9);
        Assert.That(c.SummaryShowing, Is.True);
        c.HideSummary(0);
        Assert.That(c.SummaryShowing, Is.False);
    }

    [Test]
    [GameData]
    public void ATutorialBalloonShowsItsStepsAndDirectionKeys()
    {
        // ShowTutorial (@0x14195a520): 1030's "[[keyDirection:1]]" is the four direction keys, then its text
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        var tutorial = Child(h, "guideTutorial");

        c.ShowTutorial(4, 1030, true);
        Assert.That(c.TutorialShowing, Is.True);
        Assert.That(Rt.ToBoolean(h.Get(tutorial, "visible")), Is.True);
        var contents = Contents(h, tutorial);
        // 1030's parts: the four direction keys of its [[keyDirection:1]] tag, then its text
        Assert.That(contents.Length, Is.EqualTo(5));
        for (int i = 0; i < 4; i++)
        {
            Assert.That((contents[i] as AsObject)?.Class?.LocalName, Is.EqualTo("guide_key"), $"direction key {i}");
            Assert.That(Rt.ToBoolean(h.Get(h.Get(contents[i], "arrow"), "visible")), Is.True, $"the direction key {i} icon");
        }
        Assert.That(TextOf(h, contents[4]), Is.Not.Empty);

        // a later step does not run the show again (the alignment with gotoAndPlayText)
        c.ShowTutorial(4, 1030, false);
        Assert.That(Rt.ToString(h.Get(h.Get(tutorial, "m_text"), "container") is { } box ? h.Get(box, "currentLabel") : null),
            Is.EqualTo("show"), "gotoAndPlayText went to the show label without showing again");

        c.HideTutorial(9);
        Assert.That(c.TutorialShowing, Is.True, "the tutorial of another guide id is left");
        c.HideTutorial(4);
        Assert.That(c.TutorialShowing, Is.False, "hideTutorial went to the hide label");
    }

    [Test]
    [GameData]
    public void TextTipsShowQueueAdvanceAndClose()
    {
        // QueueOrShowTextTip (@0x14195b330) and AdvanceTextTip (@0x14195b600): a tip while one shows is queued; the
        // close (the tip's button, onTextTipClose) advances to it; the last close empties the pane's tip
        Model();
        var sounds = new List<string>();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en"), SystemSound = sounds.Add };
        var h = Load(c);

        Assert.That(c.IsTextTipShowing, Is.False);
        c.QueueOrShowTextTip(1, 5);
        Assert.That(c.IsTextTipShowing, Is.True);
        Assert.That(sounds, Is.EqualTo(new[] { "system_guide_tooltip" }));
        var tip = h.Get(h.Entity, "guideTextTip") as Ms2.Avm2.Flash.AsDisplayObject;
        Assert.That(Rt.ToString(h.Get(h.FindNamed("textField", tip), "text")), Is.Not.Empty, "the tip's text");

        c.QueueOrShowTextTip(2, 10591);     // queued while 1 shows
        c.QueueOrShowTextTip(3, 5);         // queued behind it
        Assert.That(sounds.Count, Is.EqualTo(1), "no sound for a queued tip");

        // a close of another id is ignored
        c.AdvanceTextTip(2);
        Assert.That(c.IsTextTipShowing, Is.True);
        Assert.That(c.LastClosedTip, Is.EqualTo(0));

        // the movie's close button: remove the shown tip and show the next
        Assert.That(c.OnCallback("onTextTipClose", Array.Empty<object>()), Is.True);
        Assert.That(c.IsTextTipShowing, Is.True);
        Assert.That(c.LastClosedTip, Is.EqualTo(2), "the tip that followed the closed one");
        Assert.That(sounds.Count, Is.EqualTo(2), "the next tip's sound");
        c.AdvanceTextTip(2);
        Assert.That(c.LastClosedTip, Is.EqualTo(3));
        c.AdvanceTextTip(3);
        Assert.That(c.IsTextTipShowing, Is.False);
        Assert.That(c.LastClosedTip, Is.EqualTo(0), "no tip followed the last close");

        // Esc closes a showing tip (FUN_1418fcb70)
        c.QueueOrShowTextTip(9, 5);
        Assert.That(c.SkipTextTip(), Is.True);
        Assert.That(c.IsTextTipShowing, Is.False);
        Assert.That(c.SkipTextTip(), Is.False);

        // vfunc_3 (leaving the scene): the pane forgets its tip and its queue, so the next one shows instead of queueing
        c.QueueOrShowTextTip(1, 5);
        c.QueueOrShowTextTip(2, 5);         // queued behind it
        c.Hide();
        c.AdvanceTextTip(0);                // the queue was dropped with the scene: no tip follows
        Assert.That(c.LastClosedTip, Is.EqualTo(0));
        c.QueueOrShowTextTip(4, 5);
        Assert.That(sounds.Count, Is.EqualTo(6), "the tip after the scene shows at once");
    }

    /// <summary>The page for fingers: a tip waits while the page stands, the one of the page itself (guide event 10081 at the taxi's map)
    /// ends with it, and the others show after it.</summary>
    [Test]
    [GameData]
    public void TextTipsWaitWhileAPageForFingersStands()
    {
        Model();
        uint now = 1000;
        bool page = false;
        var sounds = new List<string>();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en"), SystemSound = sounds.Add, NowMs = () => now, TipsWait = () => page };
        Load(c);
        void After(uint ms) { now += ms; c.Process(); }

        c.QueueOrShowTextTip(10080, 10080);
        After(16);
        Assert.That(c.IsTextTipShowing, Is.True, "no page: the tip shows at once");

        page = true;
        c.QueueOrShowTextTip(10081, 10081);
        After(16);
        Assert.That((c.IsTextTipShowing, c.SkipTextTip()), Is.EqualTo((false, false)), "the page has the screen, and the back button, to itself");
        After(5000);
        Assert.That((c.IsTextTipShowing, sounds.Count), Is.EqualTo((false, 1)));

        page = false;
        After(16);
        Assert.That(c.IsTextTipShowing, Is.False, "the guide has not stepped since the page went");
        c.AdvanceTextTip(10081);            // the event's close action: the map is closed
        After(GuideEventController.TipsWaitMs);
        Assert.That((c.IsTextTipShowing, sounds.Count), Is.EqualTo((true, 2)), "the tip that was put away is back");
        c.AdvanceTextTip(10080);
        Assert.That(c.IsTextTipShowing, Is.False, "and the page's own does not follow it");

        // an event that ends while the page stands takes its tip along
        page = true;
        c.QueueOrShowTextTip(5, 5);
        c.AdvanceTextTip(5);
        After(16);
        page = false;
        After(GuideEventController.TipsWaitMs);
        Assert.That(c.IsTextTipShowing, Is.False);

        // and so does the scene
        page = true;
        c.QueueOrShowTextTip(5, 5);
        After(16);
        c.Hide();
        page = false;
        c.QueueOrShowTextTip(6, 5);
        Assert.That(c.IsTextTipShowing, Is.True, "a tip after the scene shows at once");
    }

    /// <summary>A text tip sits at the movie's own place, GuideTextTip.alignment: bottom centre of the stage, its bottom edge a fifth of
    /// the stage height above the bottom (the "Join a guild." tip over the guild dialog is that tip), whatever dialog is open.</summary>
    [Test]
    [GameData]
    public void ATextTipSitsAtTheBottomCentreAFifthUp()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.QueueOrShowTextTip(10591, 10591);
        var tip = h.Get(h.Entity, "guideTextTip") as Ms2.Avm2.Flash.AsDisplayObject;
        Assert.That(tip, Is.Not.Null);
        double x = Rt.ToNumber(h.Get(tip, "x")), y = Rt.ToNumber(h.Get(tip, "y")), w = Rt.ToNumber(h.Get(tip, "width")), ht = Rt.ToNumber(h.Get(tip, "height"));
        double sw = h.ClientStageW, sh = h.ClientStageH;
        TestContext.WriteLine($"tip x {x} y {y} w {w} h {ht} stage {sw}x{sh}");
        // GuideTextTip.alignment: Align.alignment(this, ALIGN_BOTTOMCENTER, -21, -stage.stageHeight * 0.2, stage), whose offsets are
        // int parameters; Align.computePosition's bottom centre is x = (stageWidth - width) * 0.5 + dx, y = stageHeight - height + dy
        Assert.That(x, Is.EqualTo((sw - w) * 0.5 - 21).Within(0.05), "centred across the stage (its offset -21)");
        Assert.That(y, Is.EqualTo(sh - ht + (int)(-sh * 0.2)).Within(0.05), "the bottom edge a fifth of the stage height above the bottom");
    }

    [Test]
    [GameData]
    public void InventoryAndSkillArrowsResolveTheirKinds()
    {
        // UIGuideEventArrowDialog::vfunc_2's kind resolvers (uiguideeventarrow.cpp:569-581): the skill slot's grid
        // math (GetSkillSlotPosition :677-700), the inventory item's first-match walk with the scroll page's window
        // (GetInventoryItemPosition :717-752, IsItemMatchingKind :703-714) and the tab bar's button place
        // (GetInventoryTabPosition :755-778) — over fake roots, so the client's own formulas are the assert.
        Model();
        var c = new GuideEventController
        {
            Strings = GuideStrings.Parse(packs, "en"),
            DialogOfName = n => n switch
            {
                "MainPlayerInfo" => new FakeDialog(new FakeNode(100, 200)),
                "InventoryDialog" => new FakeDialog(new FakeNode(300, 400)),
                _ => null,
            },
            // the kinds 2-6 ask the inventory by its id (Unk_BreakDialog<UIInventoryDialog>(0x4e2d))
            DialogOfId = id => id == 0x4e2d ? new FakeDialog(new FakeNode(300, 400)) : null,
            // CKeyTable::FindQuickSlotBySkillAndItemUid: the lesson's skill sits in slot 5, another skill in none
            SkillQuickSlot = skill => skill == 10900031 ? 5 : -1,
            InventoryOf = () => new GuideInventory
            {
                // the equip tab's items by slot: an expired match first, then the weapon (kind 5's), a type-2 item,
                // a UGC cube item, and an item of the type the kind 3 arrow asks
                Items = new[]
                {
                    new GuideInventoryItem(0, 15400274, 1, 40, false, false, false),
                    new GuideInventoryItem(6, 15000224, 1, 40, false, false, true),
                    new GuideInventoryItem(12, 11200005, 2, 51, true, false, true),
                    new GuideInventoryItem(18, 11300006, 3, 52, true, true, true),
                    new GuideInventoryItem(24, 11400007, 3, 53, false, false, true),
                },
                ScrollPage = 0,
            },
            InventoryTabOf = name => name == "equip" ? ((double)14, 64, 0, 31) : null,
        };
        var h = Load(c);
        Ms2.Avm2.Flash.AsContainer Panel()
        {
            var root = (Ms2.Avm2.Flash.AsContainer)h.Entity;
            return root.Children.FirstOrDefault(k => string.IsNullOrEmpty(k.InstanceName)) as Ms2.Avm2.Flash.AsContainer;
        }
        static void Place(GuideEventController c, int id, double x, double y, string because)
        {
            var p = c.ArrowPosition(id);
            Assert.That(p, Is.Not.Null, because);
            Assert.That(p.Value.X, Is.EqualTo(x).Within(0.5), because);
            Assert.That(p.Value.Y, Is.EqualTo(y).Within(0.5), because);
        }

        // the skill lesson's row (guide_tutorial_10012000.xml, event 10012052): the arrow at the quick slot of the
        // skill 10900031 — slot 5 of the 4-7 range, slot % 4 = 1: baseX = -68 + 0x44 + 0x20
        c.AddArrow(new GuideDialogArrow(10012052, new(-4, 0, 0), 2, 2, 10012053, 0, "MainPlayerInfo", -1,
            Array.Empty<string>(), Array.Empty<string>(), "myInfoSkillID", 10900031));
        c.Process();
        Place(c, 10012052, 100 - 68 + 0x44 + 0x20 + 57 - 4, 200 + 103, "the grid place of slot 5 plus the row's offset");
        Assert.That(Rt.ToBoolean(h.Get(Panel().Children.Single(), "visible")), Is.True, "the movie draws it");

        // ours: with the touch controls up the arrow is at the slot's round button, and back at the bar without them
        c.TouchSlotPos = slot => slot == 5 ? (700, 500) : null;
        c.Process();
        Place(c, 10012052, 700 - 4, 500, "the touch button of slot 5 plus the row's offset");
        c.TouchSlotPos = _ => null;
        c.Process();
        Place(c, 10012052, 100 - 68 + 0x44 + 0x20 + 57 - 4, 200 + 103, "the touch controls down: the bar's slot again");

        // a skill no quick slot holds hides it (FindQuickSlotBySkillAndItemUid's -1)
        c.ReleaseArrow(10012052);
        c.AddArrow(new GuideDialogArrow(1, new(0, 0, 0), 2, 2, 10012053, 0, "MainPlayerInfo", -1,
            Array.Empty<string>(), Array.Empty<string>(), "myInfoSkillID", 10200001));
        c.Process();
        Assert.That(c.ArrowPosition(1), Is.Null, "no slot: hidden");
        c.ReleaseArrow(1);

        // the equip lesson's row (guide_tutorial_100.xml, event 210): the arrow at the first valid item of the kind —
        // the expired one is skipped, the weapon's slot 6 is col 1, row 1 of page 0's window
        c.AddArrow(new GuideDialogArrow(214, new(110, 50, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            Array.Empty<string>(), new[] { "InventoryDialog", "MyInfoDialog" }, "inventoryItemID", 15000224));
        // its focusDialogName list (FUN_141960510): the top dialog of layer 4 must be one of them
        c.TopDialogName = () => "QuestDialog";
        c.Process();
        Assert.That(c.ArrowPosition(214), Is.Null, "another dialog on top: hidden");
        c.TopDialogName = () => null;
        Assert.That(c.ArrowPosition(214), Is.Null, "no dialog on top: hidden");
        c.TopDialogName = () => "MyInfoDialog";
        c.Process();
        Place(c, 214, 300 + 0x3f + 17 + 110, 400 + 0x3e + 99 + 50, "col 1 of the page, plus the row's offset");
        Assert.That(Rt.ToBoolean(h.Get(Panel().Children.Single(), "visible")), Is.True, "the movie draws it");
        c.ReleaseArrow(214);

        // kind 3 matches the data's type: the first valid item of type 3 is the UGC cube one (slot 18, col 1 row 3)
        c.AddArrow(new GuideDialogArrow(215, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            Array.Empty<string>(), Array.Empty<string>(), "inventoryItemType", 3));
        c.Process();
        Place(c, 215, 300 + 0x3f + 17, 400 + 3 * 0x3e + 99, "the first valid item of the type");
        c.ReleaseArrow(215);

        // kind 4 matches the icon code; kind 2 a cube mesh item without a UGC id (the UGC one fails, the slot 12 one matches)
        c.AddArrow(new GuideDialogArrow(216, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            Array.Empty<string>(), Array.Empty<string>(), "inventoryIconType", 51));
        c.Process();
        Place(c, 216, 300 + 0x3f + 17, 400 + 2 * 0x3e + 99, "the icon's item is row 2");
        c.ReleaseArrow(216);
        c.AddArrow(new GuideDialogArrow(217, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            Array.Empty<string>(), Array.Empty<string>(), "inventoryDesignItem", 0));
        c.Process();
        Place(c, 217, 300 + 0x3f + 17, 400 + 2 * 0x3e + 99, "the UGC cube item does not match kind 2");
        c.ReleaseArrow(217);

        // an item outside the scroll page's window fails the lookup — the client does not look past the first match
        c.InventoryOf = () => new GuideInventory { Items = new[] { new GuideInventoryItem(40, 15000224, 1, 40, false, false, true) }, ScrollPage = 0 };
        c.AddArrow(new GuideDialogArrow(218, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            Array.Empty<string>(), Array.Empty<string>(), "inventoryItemID", 15000224));
        c.Process();
        Assert.That(c.ArrowPosition(218), Is.Null, "the first match is off the page");
        c.ReleaseArrow(218);

        // the gates hide a resolved kind too (vfunc_2's, before the switch)
        c.InventoryOf = null;
        c.DialogArrowBlocked = () => true;
        c.AddArrow(new GuideDialogArrow(219, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            new[] { "equip" }, Array.Empty<string>(), "inventoryTab", 0));
        c.Process();
        Assert.That(c.ArrowPosition(219), Is.Null, "the cinematic gate");
        c.ReleaseArrow(219);
        c.DialogArrowBlocked = () => false;

        // the tab arrow (event 210's lesson row shape): the tab bar's and the equip button's places sum from the root
        c.AddArrow(new GuideDialogArrow(220, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            new[] { "equip" }, Array.Empty<string>(), "inventoryTab", 0));
        c.Process();
        Place(c, 220, 300 + 14 + 0, 400 + 64 + 31, "the tab's button resolves");
        Assert.That(Rt.ToBoolean(h.Get(Panel().Children.Single(), "visible")), Is.True, "the movie draws it");
        c.ReleaseArrow(220);

        // a name no tab of the inventory holds, and the inventory not there at all, hide the arrow
        c.AddArrow(new GuideDialogArrow(221, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            new[] { "nosuchtab" }, Array.Empty<string>(), "inventoryTab", 0));
        c.Process();
        Assert.That(c.ArrowPosition(221), Is.Null, "no such tab");
        c.ReleaseArrow(221);
        c.DialogOfId = null;
        c.AddArrow(new GuideDialogArrow(222, new(0, 0, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1,
            new[] { "equip" }, Array.Empty<string>(), "inventoryTab", 0));
        c.Process();
        Assert.That(c.ArrowPosition(222), Is.Null, "no inventory: hidden");
        c.ReleaseArrow(222);
    }

    [Test]
    [GameData]
    public void EscClosesTheTooltipsBeforeTheGuidesTextTip()
    {
        // FUN_1418fcb70's order (uichatballoon.cpp:524-532): with a tooltip open and a guide text tip showing, the
        // first Esc closes only the tooltips (GFxManager::CloseTooltips) and the second skips the tip
        // (UIGuideEvent::SkipTextTip); the option dialog is not there, so the tooltips take it first.
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.QueueOrShowTextTip(1, 5);
        Assert.That(c.IsTextTipShowing, Is.True);

        var tc = new TooltipController();
        var (rt, p) = src.Open(tc.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var th = new UiHost(p, tc, Model());
        Assert.That(th.Load(), Is.True, "the tooltip movie: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        tc.Call("createTooltip", new object[] { 1, new Dictionary<string, object> { ["text"] = "a tooltip" },
            new Dictionary<string, object> { ["x"] = 600, ["y"] = 300, ["width"] = 40, ["height"] = 20 } });
        Assert.That(tc.Open, Has.Count.EqualTo(1), "a tooltip is shown");

        Assert.That(FieldEsc.Run(() => false, tc.DestroyTooltips, c.SkipTextTip), Is.True, "the first Esc is consumed");
        Assert.That(tc.Open, Is.Empty, "CloseTooltips destroyed it");
        Assert.That(c.IsTextTipShowing, Is.True, "the guide's tip stays for the next Esc");
        Assert.That(FieldEsc.Run(() => false, tc.DestroyTooltips, c.SkipTextTip), Is.True, "the second Esc is consumed");
        Assert.That(c.IsTextTipShowing, Is.False, "SkipTextTip closed the tip");
    }

    [Test]
    [GameData]
    public void ArrowsAreKeptWithUseCountsAndStayHiddenWithoutTheirPositions()
    {
        // AddArrow (@0x141959a60) / ReleaseArrow (@0x14195a0c0): a second add bumps the use count, a release drops it,
        // and only at zero does the movie remove the arrow. The positions are not ported, so every arrow is hidden
        // (its info's hide flag, GuideArrow.setData).
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        var arrow = new GuideArrow(50, new System.Numerics.Vector3(100, 200, 0), 2, 1, 5);

        // the movie's arrow panel: the entity's unnamed child (GuideEvent's ctor builds it; its fields are protected,
        // so this walks the display tree the movie builds)
        Ms2.Avm2.Flash.AsContainer Panel()
        {
            var root = (Ms2.Avm2.Flash.AsContainer)h.Entity;
            return root.Children.FirstOrDefault(k => string.IsNullOrEmpty(k.InstanceName)) as Ms2.Avm2.Flash.AsContainer;
        }
        Assert.That(Panel(), Is.Not.Null);

        c.AddArrow(arrow);
        c.AddArrow(arrow);
        var entity = Panel().Children.Single();
        Assert.That(Rt.ToBoolean(h.Get(entity, "visible")), Is.False, "an arrow without a position stays hidden");
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "hasGuideArrow")), Is.False);

        c.Process();        // vfunc_15: every arrow's position is pushed (hideArrow while the lookup fails)
        Assert.That(Panel().Children.Count, Is.EqualTo(1), "the update leaves the arrow in place");

        c.ReleaseArrow(50);
        Assert.That(Panel().Children, Has.Count.EqualTo(1), "the second holder keeps the arrow");
        c.ReleaseArrow(50);
        Assert.That(Panel().Children, Is.Empty, "at zero the movie removes it");
        c.ReleaseArrow(50);     // gone: no call, no throw
        Assert.That(Panel().Children, Is.Empty);

        // a text arrow plays its voice and carries its text (addTextArrow, GuideTextArrow.setData)
        var voices = new List<string>();
        c.PlayVoiceAt = voices.Add;
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(0, 0, 0), 0, 1, 5));
        Assert.That(Panel().Children, Has.Count.EqualTo(1));
        Assert.That(voices, Is.Empty, "text 5 has no voiceID");
        c.AddArrow(new GuideArrow(61, new System.Numerics.Vector3(0, 0, 0), 0, 1, 1030));
        Assert.That(voices, Has.Count.EqualTo(1), "PlayVoice of the arrow's text");
        c.ReleaseArrow(60);
        c.ReleaseArrow(61);
        Assert.That(Panel().Children, Is.Empty);
    }

    /// <summary>
    /// UpdateArrowSound (@0x14195be30): every 300 ms the loop effect (CommonResource tutorial_Sound_arrow) starts when the
    /// movie reports an arrow and stops when none is left; leaving the scene stops it too.
    /// </summary>
    [Test]
    [GameData]
    public void TheArrowLoopEffectPlaysWhileAnArrowShowsAndStopsWithIt()
    {
        Model();
        uint now = 1000;
        var played = new List<string>();
        var stopped = new List<int>();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en"), NowMs = () => now };
        c.PlayLoopEffect = n => { played.Add(n); return 40 + played.Count; };
        c.StopLoopEffect = stopped.Add;
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);

        c.Process();
        Assert.That(played, Is.Empty, "no arrow, no sound");
        c.AddArrow(new GuideArrow(50, new System.Numerics.Vector3(100, 200, 0), 2, 1, 5));
        now += 300;
        c.Process();
        Assert.That(played, Has.Count.EqualTo(1));
        Assert.That(played[0], Is.Not.Empty, "the common resource's tutorial_Sound_arrow value");
        now += 300;
        c.Process();
        Assert.That(played, Has.Count.EqualTo(1), "it keeps playing, no second start");

        c.ReleaseArrow(50);
        now += 100;
        c.Process();
        Assert.That(stopped, Is.Empty, "the check runs every 300 ms");
        now += 300;
        c.Process();
        Assert.That(stopped, Is.EqualTo(new[] { 41 }));

        c.AddArrow(new GuideArrow(51, new System.Numerics.Vector3(100, 200, 0), 2, 1, 5));
        now += 300;
        c.Process();
        Assert.That(played, Has.Count.EqualTo(2));
        c.Hide();
        Assert.That(stopped, Is.EqualTo(new[] { 41, 42 }), "leaving the scene stops the loop");
    }

    /// <summary>
    /// UpdateArrowSound (@0x14195be30) asks the scene service first (FUN_1422b9ea0, gfxsceneservice.cpp:91): while the cut
    /// scene's sub scene is up the loop effect is not wanted, so none starts and a playing one stops, arrow or not.
    /// </summary>
    [Test]
    [GameData]
    public void TheArrowLoopEffectHoldsWhileTheSceneServiceIsBusy()
    {
        Model();
        uint now = 1000;
        bool busy = true;
        var played = new List<string>();
        var stopped = new List<int>();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en"), NowMs = () => now, SceneBusy = () => busy };
        c.PlayLoopEffect = n => { played.Add(n); return 40 + played.Count; };
        c.StopLoopEffect = stopped.Add;
        Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        c.AddArrow(new GuideArrow(50, new System.Numerics.Vector3(100, 200, 0), 2, 1, 5));

        now += 300;
        c.Process();
        Assert.That(played, Is.Empty, "an arrow shows but the cut scene holds the loop");

        busy = false;
        now += 300;
        c.Process();
        Assert.That(played, Has.Count.EqualTo(1), "the scene ends, the loop starts");

        busy = true;
        now += 300;
        c.Process();
        Assert.That(stopped, Is.EqualTo(new[] { 41 }), "the next cut scene stops it while the arrow stays");
    }

    /// <summary>
    /// vfunc_26 (@0x1419596e0, uiguideeventarrow.cpp:84) resets the sound timer (m_timer.Init) when the movie unloads: the
    /// reloaded movie checks the arrow sound on its first frame instead of waiting out the 300 ms of the old timer.
    /// </summary>
    [Test]
    [GameData]
    public void UnloadingTheMovieResetsTheArrowSoundTimer()
    {
        Model();
        uint now = 1000;
        var played = new List<string>();
        var stopped = new List<int>();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en"), NowMs = () => now };
        c.PlayLoopEffect = n => { played.Add(n); return 40 + played.Count; };
        c.StopLoopEffect = stopped.Add;
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        c.AddArrow(new GuideArrow(50, new System.Numerics.Vector3(100, 200, 0), 2, 1, 5));
        now += 300;
        c.Process();
        Assert.That(played, Has.Count.EqualTo(1));
        c.ReleaseArrow(50);
        now += 100;
        c.Process();
        Assert.That(stopped, Is.Empty, "the timer holds the check for 300 ms");

        h.Unload();
        Assert.That(c.Loaded, Is.False);
        Load(c);
        c.Process();
        Assert.That(stopped, Is.EqualTo(new[] { 41 }), "the reset timer checks on the first frame");
    }

    /// <summary>
    /// DEVIATION from the client (no screen clamp: uiguideeventarrow.cpp:519-600, guideentity_1b.cpp:350-440): the
    /// menu buttons' "mouse over" balloons (events 10553, 10740, 70000: text 5, arrow down, centered) all open for a
    /// character with an empty guide record. The screen's right edge cut the rightmost one; now each one is kept on the
    /// screen. They lay over each other in the client and still do: every one of them shows.
    /// </summary>
    [Test]
    [GameData]
    public void TextBalloonsStayOnTheScreenAndOverlappingOnesAllShow()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        double sw = h.ClientStageW, sh = h.ClientStageH;
        object Clip(int id) => ((AsContainer)((AsContainer)h.Entity).Children.First(k => string.IsNullOrEmpty(k.InstanceName))).Children.First(k => Rt.ToNumber(h.Get(k, "id")) == id);
        bool Shown(int id) => Rt.ToBoolean(h.Get(Clip(id), "visible"));
        (double X, double Y, double W, double H) Box(int id) => (Rt.ToNumber(h.Get(Clip(id), "x")), Rt.ToNumber(h.Get(Clip(id), "y")),
            Rt.ToNumber(h.Get(Clip(id), "width")), Rt.ToNumber(h.Get(Clip(id), "height")));

        // the three buttons at the screen's right edge, 60 px apart
        c.AddArrow(new GuideArrow(10553, new System.Numerics.Vector3((float)sw - 30, (float)sh - 80, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(70000, new System.Numerics.Vector3((float)sw - 90, (float)sh - 80, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(10740, new System.Numerics.Vector3((float)sw - 150, (float)sh - 80, 0), 2, 1, 5));
        c.Process();
        foreach (int id in new[] { 10553, 10740, 70000 })
        {
            var b = Box(id);
            TestContext.WriteLine($"{id}: visible {Shown(id)} x {b.X:0.#} y {b.Y:0.#} w {b.W:0.#} h {b.H:0.#} (screen {sw}x{sh})");
        }
        Assert.That(Box(10553).W, Is.GreaterThan(100), "the balloon is wide enough to overlap its neighbours");
        Assert.That(Shown(10553) && Shown(10740) && Shown(70000), Is.True, "overlapping balloons all show, as the client draws them");
        Assert.That(Box(10553).X, Is.LessThan(Box(10740).X + Box(10740).W).And.GreaterThan(Box(10740).X), "and they do overlap");
        var first = Box(10553);
        Assert.That(first.X, Is.GreaterThanOrEqualTo(0));
        var firstArrow = (AsDisplayObject)h.Get(Clip(10553), "m_arrow");
        Assert.That(first.X + first.W - sw, Is.LessThanOrEqualTo(firstArrow.width / 2 + 0.01),
            "kept on the screen as far as its arrow can still point at the button (the arrow at the body's end)");
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "hasGuideArrow")), Is.True);

        // the arrow still points at the button: its place in the balloon moved back by the shift
        double tipOff = TipPoint(h, (AsDisplayObject)Clip(10553), 2).X - (sw - 30);

        // one closes (its event's condition): the others stay
        c.ReleaseArrow(10553);
        c.Process();
        Assert.That(Shown(10740) && Shown(70000), Is.True);

        // a balloon that fits and overlaps nothing is left where the movie put it
        c.ReleaseArrow(10740);
        c.ReleaseArrow(70000);
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(400, 300, 0), 2, 1, 5));
        c.Process();
        var lone = Box(60);
        Assert.That(Shown(60), Is.True);
        Assert.That(lone.X + lone.W / 2, Is.EqualTo(400).Within(4), "centered over its target (the movie's own 3 px)");
        Assert.That(tipOff, Is.EqualTo(TipPoint(h, (AsDisplayObject)Clip(60), 2).X - 400).Within(0.5),
            "the arrow at the edge pointed at its button as the movie's own place does");
    }

    /// <summary>The text balloon's clip in the movie (the child of the arrow panel whose id it is), null once removed.</summary>
    static AsDisplayObject BalloonClip(UiHost h, int id) =>
        ((AsContainer)((AsContainer)h.Entity).Children.First(k => string.IsNullOrEmpty(k.InstanceName))).Children.FirstOrDefault(k => Rt.ToNumber(h.Get(k, "id")) == id);

    [Test]
    [GameData]
    public void AnOverlappingBalloonClosingLeavesTheOthersAlone()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        double sw = h.ClientStageW, sh = h.ClientStageH;
        foreach (int id in new[] { 10553, 70000, 10740 })
            c.AddArrow(new GuideArrow(id, new System.Numerics.Vector3((float)sw - 30 - (id == 70000 ? 60 : id == 10740 ? 120 : 0), (float)sh - 80, 0), 2, 1, 5));
        c.Process();
        var shown = BalloonClip(h, 10553);
        double x = shown.x, ax = Rt.ToNumber(h.Get(h.Get(shown, "m_arrow"), "x"));
        Assert.That(shown.visible, Is.True);

        c.ReleaseArrow(10740);      // an event closes on its own condition
        c.Process();
        Assert.That(BalloonClip(h, 10740), Is.Null, "the movie removed it");
        Assert.That(shown.visible, Is.True, "the shown balloon keeps showing");
        Assert.That(shown.x, Is.EqualTo(x), "and keeps its place");
        Assert.That(Rt.ToNumber(h.Get(h.Get(shown, "m_arrow"), "x")), Is.EqualTo(ax), "and its arrow's place");
        Assert.That(BalloonClip(h, 70000).visible, Is.True, "the other one still shows");
    }

    [Test]
    [GameData]
    public void ABalloonFollowsTheScreenSizeAndDoesNotDrift()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        double sw = h.ClientStageW, sh = h.ClientStageH;
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(1700, (float)sh - 80, 0), 2, 1, 5));
        c.Process();
        var b = BalloonClip(h, 60);
        var arrow = (AsDisplayObject)h.Get(b, "m_arrow");
        double x0 = b.x, a0 = arrow.x, w = b.width;
        Assert.That(x0 + w, Is.LessThan(sw), "it fits at the full width: the movie's own place");
        double Tip() => b.x + arrow.x + arrow.width / 2;
        double tip0 = Tip();

        // a narrower window: the balloon is kept on it and its arrow still at the target, the same every frame
        h.ClientStageW = 1750;
        for (int i = 0; i < 5; i++) c.Process();
        Assert.That(b.x + b.width, Is.LessThanOrEqualTo(1750 + 0.01), "kept on the narrower screen");
        Assert.That(Tip(), Is.EqualTo(tip0).Within(0.01), "the arrow stays at the target");
        double x1 = b.x;
        c.Process();
        Assert.That(b.x, Is.EqualTo(x1), "no drift");

        // the window back at full width: the movie's own place again, arrow included
        h.ClientStageW = sw;
        c.Process();
        Assert.That(b.x, Is.EqualTo(x0));
        Assert.That(arrow.x, Is.EqualTo(a0));
    }

    [Test]
    [GameData]
    public void ABalloonWhoseTargetIsOffTheScreenIsLeftToTheMovieAndHidesNoOther()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        c.AddArrow(new GuideArrow(5, new System.Numerics.Vector3(-300, 500, 0), 2, 1, 5));     // a world target behind the screen's left edge
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(200, 500, 0), 2, 1, 5));
        c.Process();
        var off = BalloonClip(h, 5);
        Assert.That(off.x + off.width / 2, Is.EqualTo(-300).Within(4), "not pulled onto the screen pointing at nothing");
        Assert.That(BalloonClip(h, 60).visible, Is.True, "and it does not hide the balloon of an on-screen target");
    }

    [Test]
    [GameData]
    public void ArrangingTheBalloonsAllocatesNothingPerFrame()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        double sw = h.ClientStageW, sh = h.ClientStageH;
        foreach (int id in new[] { 10553, 70000, 10740 })
            c.AddArrow(new GuideArrow(id, new System.Numerics.Vector3((float)sw - 30 - (id == 70000 ? 60 : id == 10740 ? 120 : 0), (float)sh - 80, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(400, 300, 0), 2, 1, 5));
        c.Process();                // the movie places them; the balloons are found once
        long Window()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) c.ArrangeBalloons();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.LessThan(512), "1000 frames of four balloons, one shifted and two waiting");
    }

    /// <summary>Where a text balloon's arrow points, in the panel's space (the point of its arrow's bounds on the
    /// pointing side: an up arrow's top middle, a right arrow's right middle, a down arrow's bottom middle, a left
    /// arrow's left middle).</summary>
    static (double X, double Y) TipPoint(UiHost h, AsDisplayObject clip, int direction)
    {
        var r = ((AsDisplayObject)h.Get(clip, "m_arrow")).GetBounds(clip.Parent);
        return direction switch
        {
            0 => (r.X + r.W / 2, r.Y),
            1 => (r.X + r.W, r.Y + r.H / 2),
            2 => (r.X + r.W / 2, r.Y + r.H),
            _ => (r.X, r.Y + r.H / 2),
        };
    }

    /// <summary>A balloon at a target next to the screen's edge on its own side goes to the target's other side (the
    /// movie builds it with the mirrored direction): it fits there, and its arrow points at the target exactly as a
    /// balloon built with that direction does (a reference one at the screen's middle).</summary>
    [TestCase(2, 900, 20, TestName = "ABalloonAboveATargetAtTheTopGoesBelowIt")]
    [TestCase(0, 900, -20, TestName = "ABalloonBelowATargetAtTheBottomGoesAboveIt")]
    [TestCase(1, 20, 500, TestName = "ABalloonLeftOfATargetAtTheLeftGoesRightOfIt")]
    [TestCase(3, -20, 500, TestName = "ABalloonRightOfATargetAtTheRightGoesLeftOfIt")]
    [GameData]
    public void ABalloonWithNoRoomOnItsSideGoesToTheTargetsOtherSide(int direction, double x, double y)
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        double sw = h.ClientStageW, sh = h.ClientStageH;
        if (x < 0) x += sw;      // negative: from the right or bottom edge
        if (y < 0) y += sh;
        int mirrored = GuideBalloonLayout.Mirror(direction);
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3((float)x, (float)y, 0), direction, 1, 5));
        c.AddArrow(new GuideArrow(61, new System.Numerics.Vector3(960, 540, 0), mirrored, 1, 5));     // the reference
        for (int i = 0; i < 3; i++) c.Process();
        var b = BalloonClip(h, 60);
        var r = BalloonClip(h, 61);
        Assert.That(b.visible && r.visible, Is.True);
        var box = b.GetBounds(b.Parent);
        TestContext.WriteLine($"balloon x {box.X:0.#} y {box.Y:0.#} w {box.W:0.#} h {box.H:0.#} (screen {sw}x{sh})");
        Assert.That(box.X, Is.GreaterThanOrEqualTo(-0.01), "on the screen");
        Assert.That(box.Y, Is.GreaterThanOrEqualTo(-0.01), "on the screen");
        Assert.That(box.X + box.W, Is.LessThanOrEqualTo(sw + 0.01), "on the screen");
        Assert.That(box.Y + box.H, Is.LessThanOrEqualTo(sh + 0.01), "on the screen");
        var tip = TipPoint(h, b, mirrored);
        var refTip = TipPoint(h, r, mirrored);
        Assert.That(tip.X - x, Is.EqualTo(refTip.X - 960).Within(0.5), "the arrow points at the target from the other side");
        Assert.That(tip.Y - y, Is.EqualTo(refTip.Y - 540).Within(0.5), "the arrow points at the target from the other side");
    }

    [Test]
    [GameData]
    public void AFlippedBalloonGoesBackWhenItsOwnSideHasRoomAndDoesNotFlipEveryFrame()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        double dy = 0;
        c.ProjectWorld = o => (o.X, o.Y + dy);
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(900, 20, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(61, new System.Numerics.Vector3(400, 300, 0), 2, 1, 5));     // the reference, own side
        c.Process();
        var b = BalloonClip(h, 60);
        Assert.That(b.GetBounds(b.Parent).Y, Is.GreaterThanOrEqualTo(20 - 0.5), "below its target at the top");
        for (int i = 0; i < 5; i++) c.Process();
        Assert.That(BalloonClip(h, 60), Is.SameAs(b), "built once, not again every frame");

        double ownOff = BalloonClip(h, 61).GetBounds(BalloonClip(h, 61).Parent).Y - 300;     // the own side's top, from the target (the reference's)
        dy = 2 - 20 - ownOff;           // own side's top at y 2: inside the screen but not by the margin -> stays below
        c.Process();
        Assert.That(BalloonClip(h, 60), Is.SameAs(b), "stays on the other side near the edge");
        dy = 400;                       // room above: back to its own side
        c.Process();
        var back = BalloonClip(h, 60);
        var r = BalloonClip(h, 61);
        Assert.That(back, Is.Not.SameAs(b), "built again with its own direction");
        var tip = TipPoint(h, back, 2);
        var refTip = TipPoint(h, r, 2);
        Assert.That(tip.X - 900, Is.EqualTo(refTip.X - 400).Within(0.5));
        Assert.That(tip.Y - 420, Is.EqualTo(refTip.Y - 700).Within(0.5), "above its target, as the movie places it");
    }

    [Test]
    [GameData]
    public void ABalloonAtACornerKeepsItsArrowOnTheTarget()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(5, 20, 0), 2, 1, 5));         // top left corner
        c.AddArrow(new GuideArrow(61, new System.Numerics.Vector3(960, 540, 0), 0, 1, 5));      // the reference
        c.Process();
        var b = BalloonClip(h, 60);
        var r = BalloonClip(h, 61);
        TestContext.WriteLine($"balloon x {b.x:0.#} y {b.y:0.#} w {b.width:0.#} h {b.height:0.#}");
        Assert.That(b.GetBounds(b.Parent).Y, Is.GreaterThanOrEqualTo(20 - 0.5), "below the target");
        Assert.That(b.x, Is.GreaterThan(r.x - 960 + 5 + 1), "slid right from the movie's place");
        var tip = TipPoint(h, b, 0);
        var refTip = TipPoint(h, r, 0);
        Assert.That(tip.Y - 20, Is.EqualTo(refTip.Y - 540).Within(0.5), "the arrow's tip is at the target");
        Assert.That(tip.X - 5, Is.EqualTo(refTip.X - 960).Within(0.5), "the arrow's tip is at the target");
    }

    [Test]
    [GameData]
    public void AFrameOfTheArrowsAllocatesNothing()
    {
        Model();
        var c = new GuideEventController { Strings = GuideStrings.Parse(packs, "en") };
        var h = Load(c);
        c.ProjectWorld = o => (o.X, o.Y);
        uint now = 1000;
        c.NowMs = () => now;
        double sw = h.ClientStageW, sh = h.ClientStageH;
        foreach (int id in new[] { 10553, 70000, 10740 })
            c.AddArrow(new GuideArrow(id, new System.Numerics.Vector3((float)sw - 30 - (id == 70000 ? 60 : id == 10740 ? 120 : 0), (float)sh - 80, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(60, new System.Numerics.Vector3(400, 300, 0), 2, 1, 5));
        c.AddArrow(new GuideArrow(61, new System.Numerics.Vector3(900, 20, 0), 2, 1, 5));     // flipped below its target
        c.AddArrow(new GuideArrow(62, new System.Numerics.Vector3(1200, 600, 0), 2, 1, 0));   // an arrow without text
        c.Process();                // the movie builds and places them; the clips are found once
        c.Process();
        long Window()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { now += 16; c.Process(); }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.LessThan(512), "1000 frames of six arrows: pushed, arranged, the arrow sound checked");
    }

    [Test]
    [GameData]
    public void AGameMenuArrowPointsAtTheMovedInventoryButton()
    {
        // Event 170 of guide_tutorial_100.xml: the arrow at the game menu's inventory button. The menu table moves the
        // inventory into the character group, so the path's "inven" resolves through the movie's getChildObjectPos
        // (GetGameMenuPathPosition @0x14195fc40) — the same wiring the HUD's game menu gives the pane.
        Model();
        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, Model().IsFeatureEnabled) };
        var (rt, menuPlayer) = src.Open(menu.Movie, r => r.Budget = 20_000_000);
        menuPlayer.StageW = 1280; menuPlayer.StageH = 720;
        var strs = new Dictionary<string, string>();
        using (var xr = System.Xml.XmlReader.Create(new MemoryStream(packs.Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(packs, "en")}/korflash.xml"))))
            while (xr.Read())
                if (xr.NodeType == System.Xml.XmlNodeType.Element && xr.Name == "key" && xr.GetAttribute("id") is { } id && xr.GetAttribute("value") is { } v)
                    strs[id] = v.Replace("\\n", "\n");
        menuPlayer.Translate = k => strs.TryGetValue(k, out var t) ? t : k;
        var menuHost = new UiHost(menuPlayer, menu, Model());
        Assert.That(menuHost.Load(), Is.True, "game menu load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) menuPlayer.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("menu error: " + e);

        // the menu table's remap of a moved entry — the game menu's own step, as the HUD wires it
        var c = new GuideEventController
        {
            Strings = GuideStrings.Parse(packs, "en"),
            DialogOfName = n => string.Equals(n, "GameMenuDialog", StringComparison.OrdinalIgnoreCase)
                ? new GuideControllerDialog(menu) : null,
            GameMenuChildPos = (element, clip) => GameMenuController.MenuChildPos(menu.Table, element, clip),
        };
        var h = Load(c);

        // the dialog the pane found is the game menu, open at its movie
        var d = c.DialogOfName("GameMenuDialog");
        Assert.That(d, Is.Not.Null);
        Assert.That(d.Hidden, Is.False);
        Assert.That(d.Root, Is.Not.Null);
        Assert.That(d.Root.Child("m_menus"), Is.Not.Null, "the menu bar child");

        // the tutorial's scene: the pointer over the character group's button opens its dropdown (the mouse-over
        // lesson), and the arrow of the event 170 row points at the moved inventory button in it — the position
        // resolves through the movie's getChildObjectPos over the open list
        var charGroup = ((Ms2.Avm2.Flash.AsContainer)menuHost.Entity).Children
            .SelectMany(k => k is Ms2.Avm2.Flash.AsContainer mc ? mc.Children : Enumerable.Empty<Ms2.Avm2.Flash.AsDisplayObject>())
            .FirstOrDefault(k => k.InstanceName == "charactergroup");
        Assert.That(charGroup, Is.Not.Null, "the character group entry");
        var groupButton = ((Ms2.Avm2.Flash.AsContainer)charGroup).Children.FirstOrDefault(k => k.InstanceName == "m_button");
        Assert.That(groupButton, Is.Not.Null, "the group's button");
        var gb = charGroup.GetBounds(null);
        bool hitGroup = false; double gx = 0, gy = 0;
        for (double y = gb.Y; !hitGroup && y < gb.Y + gb.H; y += 2)
            for (double x = gb.X; !hitGroup && x < gb.X + gb.W; x += 2)
                for (var t = menuPlayer.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == groupButton) { gx = x; gy = y; hitGroup = true; break; }
        Assert.That(hitGroup, Is.True, "the group button takes the pointer");
        menuPlayer.MouseMove(gx + 1, gy + 1);
        for (int i = 0; i < 10; i++) menuPlayer.Tick();

        c.AddArrow(new GuideDialogArrow(170, new(-80, 23, 0), 2, 1, 2, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0));
        var panel = ((Ms2.Avm2.Flash.AsContainer)h.Entity).Children
            .FirstOrDefault(k => string.IsNullOrEmpty(k.InstanceName)) as Ms2.Avm2.Flash.AsContainer;
        var arrow = panel.Children.Single();
        c.Process();
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.True, "the arrow points at the moved button");
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "hasGuideArrow")), Is.True);

        // the exact place, GetGameMenuPathPosition's own sum (:905-943): the root's and m_menus' places, the moved
        // entry's place and half width (:926-928), and after the break still the last plain element's half width
        // (:941-942) — the walk ends at the moved entry, it does not return early
        var (rx, ry, _) = c.DialogOfName("GameMenuDialog").Root.Position;
        var menus = c.DialogOfName("GameMenuDialog").Root.Child("m_menus");
        var (mx, my, _) = menus.Position;
        var moved = GameMenuController.MenuChildPos(menu.Table, "inven", menus).Value;
        Assert.That(moved.Fail, Is.False, "the open dropdown answers the moved entry");
        var p170 = c.ArrowPosition(170).Value;
        Assert.That(p170.X, Is.EqualTo(rx + mx + moved.X + moved.HalfWidth + menus.WidthCeil / 2 - 80).Within(0.5),
            "the last plain element's half width is part of the place");
        Assert.That(p170.Y, Is.EqualTo(ry + my + moved.Y + 23).Within(0.5));

        // ours: the touch controls draw the group's icon larger and move the list, which keeps its size. The arrow stays at
        // the same point of the same row.
        var list = menuHost.GetSlot(groupButton, "_dropdownRef") as Ms2.Avm2.Flash.AsContainer;
        Assert.That(list, Is.Not.Null, "the open list");
        var (iconHome, listHome) = (charGroup.Matrix, list.Matrix);
        var (icon, moves) = (iconHome, listHome);
        (icon.A, icon.D) = (1.5, 1.5);
        (moves.Tx, moves.Ty) = (listHome.Tx + 30, listHome.Ty - 40);
        charGroup.Matrix = icon;
        var beside = c.ArrowPosition(170).Value;
        Assert.That(beside.X, Is.EqualTo(p170.X).Within(0.01), "a larger icon: the row is where it was");
        Assert.That(beside.Y, Is.EqualTo(p170.Y).Within(0.01));
        list.Matrix = moves;
        beside = c.ArrowPosition(170).Value;
        Assert.That(beside.X, Is.EqualTo(p170.X + 30).Within(0.01), "and it goes with the list");
        Assert.That(beside.Y, Is.EqualTo(p170.Y - 40).Within(0.01));
        (charGroup.Matrix, list.Matrix) = (iconHome, listHome);
        Assert.That(c.ArrowPosition(170), Is.EqualTo(p170), "back at its own size");

        // the place is asked every frame the arrow is up (PaneArrow.Push): the walk's member reads and the menu table's
        // lookups take no closure or label each (0.9 GB over a 20 min play went there); what is left is the movie's
        // own getChildObjectPos call and its answer object
        long perAsk = Alloc.Least(() => { for (int i = 0; i < 100; i++) c.ArrowPosition(170); }) / 100;
        TestContext.WriteLine($"bytes per arrow place: {perAsk}");
        // the walk's own part: a name that answers the same object gives the same node back (in game, with the movie's
        // code compiled, a new node per element and frame was 31 MB of the guide's garbage over a 20 min play)
        var menuRoot = c.DialogOfName("GameMenuDialog").Root;
        Assert.That(menuRoot.Child("m_menus"), Is.SameAs(menuRoot.Child("m_menus")), "the child node is kept");
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) menuRoot.Child("m_menus"); }), Is.EqualTo(0),
            "a repeated child lookup allocates nothing");
        Assert.That(perAsk, Is.LessThan(5000), "bytes per arrow place (7.5-7.7 KB with a closure and label per read)");

        // a moved entry whose movie answer is no object fails the whole lookup — no plain-walk fallback
        c.ReleaseArrow(170);
        c.GameMenuChildPos = (element, clip) => element == "inven" ? new GuideMenuMoved(Fail: true, 0, 0, 0) : null;
        c.AddArrow(new GuideDialogArrow(170, new(-80, 23, 0), 2, 1, 2, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0));
        c.Process();
        Assert.That(c.ArrowPosition(170), Is.Null, "getChildObjectPos not an object: hidden (:920-921)");
        c.FoldedMenuPos = () => (900, 650);
        Assert.That(c.ArrowPosition(170), Is.EqualTo((900.0, 650.0)),
            "folded into one icon: the arrow points at that, without the offset that is meant for the entry");
        c.FoldedMenuPos = null;
        c.GameMenuChildPos = (element, clip) => GameMenuController.MenuChildPos(menu.Table, element, clip);
        c.ReleaseArrow(170);

        // the gates hide it: a popup or the message box (FUN_141274f80), the cinematic sub scene for the dialog kinds
        c.AddArrow(new GuideDialogArrow(170, new(-80, 23, 0), 2, 1, 2, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0));
        c.Process();
        arrow = panel.Children.Single();
        bool blocked = true;
        c.DialogArrowBlocked = () => blocked;
        c.Process();
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.False, "the gate hides the arrow");
        blocked = false;
        c.Process();
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.True, "and it shows again when the gate opens");

        // a path element that is no moved entry (the menu group itself, event 60540's) takes the plain walk
        c.ReleaseArrow(170);
        c.AddArrow(new GuideDialogArrow(60540, new(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "charactergroup" }, Array.Empty<string>(), "", 0));
        c.Process();
        var group = panel.Children.Single();
        Assert.That(Rt.ToBoolean(h.Get(group, "visible")), Is.True, "the arrow at the menu group");
        Assert.That(Rt.ToNumber(h.Get(group, "x")), Is.GreaterThan(0));
    }

    sealed class MenuWorld(Func<string, GuideDialog> open, GameMenuController menu) : GuideWorld
    {
        public override GuideDialog FindDialog(string name) => GuideDialogLookup.Resolve(name, open);
        public override bool? MenuExpanded(string name) => menu.IsMenuExpanded(name);
    }

    [Test]
    [GameData]
    public void BuildModeClosesTheGameMenuForTheGuide()
    {
        // FUN_140ef4330 (uiugccubepalettedialog.cpp:2510): the build palette's open closes the game menu (CloseDialog(0x4e28),
        // its script unloaded), so GetGameMenuPathPosition (uiguideeventarrow.cpp:902-906) finds no root and the menu's
        // arrows hide (here one at the character group, as the "Mouse over and open the menu" lessons), the dialog condition reads it
        // closed (vfunc_55) and IsMenuExpanded finds no entry; the palette's close opens it again (:2500)
        Model();
        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, Model().IsFeatureEnabled) };
        var (rt, menuPlayer) = src.Open(menu.Movie, r => r.Budget = 20_000_000);
        menuPlayer.StageW = 1280; menuPlayer.StageH = 720;
        var menuHost = new UiHost(menuPlayer, menu, Model());
        Assert.That(menuHost.Load(), Is.True, "game menu load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) menuPlayer.Tick();
        UiController[] registry = { menu };
        GuideDialog Open(string n) => GuideControllerDialog.Of(DialogGates.FindOpen(registry, n));
        var c = new GuideEventController
        {
            Strings = GuideStrings.Parse(packs, "en"),
            DialogOfName = Open,
            GameMenuChildPos = (element, clip) => GameMenuController.MenuChildPos(menu.Table, element, clip),
        };
        var h = Load(c);
        var g = new GuideManager(new MenuWorld(Open, menu));
        var isOpen = new DialogCondition { DialogName = "GameMenuDialog", IsOpen = 1 };
        var isClosed = new DialogCondition { DialogName = "GameMenuDialog", IsOpen = 0 };

        // the pointer over the character group opens its dropdown: the menu reads expanded
        var charGroup = ((Ms2.Avm2.Flash.AsContainer)menuHost.Entity).Children
            .SelectMany(k => k is Ms2.Avm2.Flash.AsContainer mc ? mc.Children : Enumerable.Empty<Ms2.Avm2.Flash.AsDisplayObject>())
            .First(k => k.InstanceName == "charactergroup");
        var groupButton = ((Ms2.Avm2.Flash.AsContainer)charGroup).Children.First(k => k.InstanceName == "m_button");
        var gb = charGroup.GetBounds(null);
        bool hit = false; double gx = 0, gy = 0;
        for (double y = gb.Y; !hit && y < gb.Y + gb.H; y += 2)
            for (double x = gb.X; !hit && x < gb.X + gb.W; x += 2)
                for (var t = menuPlayer.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == groupButton) { gx = x; gy = y; hit = true; break; }
        Assert.That(hit, Is.True, "the group button takes the pointer");
        menuPlayer.MouseMove(gx + 1, gy + 1);
        for (int i = 0; i < 10; i++) menuPlayer.Tick();

        c.AddArrow(new GuideDialogArrow(10012, new(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "charactergroup" }, Array.Empty<string>(), "", 0));
        var panel = ((Ms2.Avm2.Flash.AsContainer)h.Entity).Children
            .FirstOrDefault(k => string.IsNullOrEmpty(k.InstanceName)) as Ms2.Avm2.Flash.AsContainer;
        c.Process();
        var arrow = panel.Children.Single();
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.True, "outside build mode the arrow shows at the menu");
        Assert.That(isOpen.Check(g), Is.EqualTo(1));
        Assert.That(menu.IsMenuExpanded("charactergroup"), Is.True, "the hovered group is expanded");
        Assert.That(new MenuExpandCondition { MenuName = "charactergroup" }.Check(g), Is.EqualTo(1));

        // build mode: the palette swaps the menu closed
        menu.SwappedClosed = true;
        c.Process();
        Assert.That(DialogGates.FindOpen(registry, "GameMenuDialog"), Is.Null, "the arrows' lookup finds no game menu");
        Assert.That(GuideControllerDialog.Of(menu).Hidden, Is.True);
        Assert.That(GuideDialogLookup.Resolve("GameMenuDialog", Open), Is.Not.Null.And.Property("Hidden").True,
            "the closed stand-in");
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.False, "the arrow hides in build mode");
        Assert.That(c.ArrowPosition(10012), Is.Null);
        Assert.That(isOpen.Check(g), Is.EqualTo(0), "isOpen=1 answers closed");
        Assert.That(isClosed.Check(g), Is.EqualTo(1), "isOpen=0 answers closed");
        Assert.That(menu.IsMenuExpanded("charactergroup"), Is.False, "no entry while closed");
        Assert.That(new MenuExpandCondition { MenuName = "charactergroup" }.Check(g), Is.EqualTo(0));

        // the palette's close opens it again
        menu.SwappedClosed = false;
        c.Process();
        Assert.That(DialogGates.FindOpen(registry, "GameMenuDialog"), Is.SameAs(menu));
        Assert.That(Rt.ToBoolean(h.Get(arrow, "visible")), Is.True, "the arrow shows again after build mode");
        Assert.That(isOpen.Check(g), Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void TheGameMenuWalkAddsTheLastPlainElementsHalfWidth()
    {
        // GetGameMenuPathPosition's end (uiguideeventarrow.cpp:929-942): the walk breaks at the moved entry and still
        // adds the last plain element's half width — the movie's m_menus answers width zero here, so the place is
        // pinned over a fake root that has one.
        Model();
        var button = new FakeNode(0, 0, 40);
        var inven = new FakeNode(30, 40, 60);
        inven.With("m_button", button);
        var menus = new FakeNode(10, 20, 100);
        menus.With("inven", inven);
        var root = new FakeNode(100, 200);
        root.With("m_menus", menus);
        var c = new GuideEventController
        {
            Strings = GuideStrings.Parse(packs, "en"),
            DialogOfName = n => string.Equals(n, "GameMenuDialog", StringComparison.OrdinalIgnoreCase) ? new FakeMenuDialog(root) : null,
            GameMenuChildPos = (element, clip) => element == "inven" ? new GuideMenuMoved(Fail: false, 5, 6, 30) : null,
        };
        var h = Load(c);
        c.AddArrow(new GuideDialogArrow(170, new(0, 0, 0), 2, 1, 2, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0));
        c.Process();
        var p = c.ArrowPosition(170).Value;
        Assert.That(p.X, Is.EqualTo(100 + 10 + 5 + 30 + 100 / 2.0).Within(0.5), "root + m_menus + the moved entry + m_menus' half width");
        Assert.That(p.Y, Is.EqualTo(200 + 20 + 6).Within(0.5));

        // the moved entry's fail value ends the lookup — the plain walk does not take over even where it would
        // resolve (the movie's answer was no object, :920-921)
        c.ReleaseArrow(170);
        c.GameMenuChildPos = (element, clip) => element == "inven" ? new GuideMenuMoved(Fail: true, 0, 0, 0) : null;
        c.AddArrow(new GuideDialogArrow(171, new(0, 0, 0), 2, 1, 2, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0));
        c.Process();
        Assert.That(c.ArrowPosition(171), Is.Null, "the fail hides the arrow, no fallback walk");
    }

    [Test]
    [GameData]
    public void TheWorldArrowIsBlockedOnlyByAWindowDialog()
    {
        // FUN_141274f80's first gate (unit_141274d10_uihelpers.cpp:183): CUIService::FUN_141adcbb0's walk over the
        // registry — every HUD-resident movie at field entry is shown and none blocks, because the client's
        // always-on flag (vfunc_56) covers the built-ins and the chat, the quest tracker, the notice banner, the
        // group messenger bar, the party window and the event widget; one open window (the inventory) blocks.
        Model();
        var shown = new List<Ms2.Ui.UiController>();
        T Open<T>(T c) where T : Ms2.Ui.UiController
        {
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var host = new UiHost(p, c, Model());
            Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            shown.Add(c);
            return c;
        }

        // the HUD's own movies at field entry: the built-ins and the head-up strips
        var menu = Open(new GameMenuController { Table = GameMenuTable.Load(packs, Model().IsFeatureEnabled) });
        Open(new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false) });
        Open(new MainPlayerInfoController());
        Open(new UpperHudController());
        Open(new ExpBarController());
        Open(new AdventureLevelExpBarController());
        Open(new ScreenMaskController(""));
        Open(new TooltipController());
        // the flag-0 dialog windows that live on the HUD: the chat, the quest tracker, the notice banner, the group
        // messenger bar, the party window, the event widget
        Open(new MessengerController(Model().Tables.DefaultMessengers[0], "messengerdialog0.xml", true));
        Open(new NoticeDialogController());
        var quests = new Ms2.Quest.QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        quests.AddQuests(System.Xml.Linq.XDocument.Parse("""
            <ms2><quest id="1"><basic questType="0" standardLevel="3" /><condition type="npc" code="7" value="1" /></quest></ms2>
            """));
        quests.BuildIndexes();
        quests.AddDescriptions(System.Xml.Linq.XDocument.Parse("""<ms2><quest questID="1" name="First" /></ms2>"""));
        Open(new QuestGuideController { Table = quests, State = new Ms2.Quest.QuestShotState(quests, 10, new[] { 1 }, tracking: 1) });
        Open(new GroupMessengerBrowserController());
        var partyBook = Ms2.Ui.Hud.PartyFixture.Book(2000062, Model().Player);
        var party = Open(new PartyController { Party = partyBook, SelfCharacterId = Ms2.Ui.Hud.PartyFixture.SelfCharacterId, MapName = _ => "Field" });
        partyBook.MemberAdded += party.AddMember;
        Open(new Ms2.Ui.Hud.BurningEventWidgetController(Model()));

        foreach (var c in shown)
            if (c.IsDialogEntity && c is not Ms2.Ui.Hud.EventWidgetController)
                Assert.That(c.IsClosed, Is.False, c.Movie + " is shown");
        // the event widget opens only while its event runs (ShouldOpen), so with none it reads closed as the
        // client's no-event one does — its flag-0 is what keeps it from ever blocking
        Assert.That(shown.OfType<Ms2.Ui.Hud.EventWidgetController>().Single().AlwaysOn, Is.True);
        Assert.That(Ms2.Ui.Hud.DialogGates.AnyDialogShown(shown), Is.False,
            "the always-on HUD never blocks the world arrow");

        // the pane over the HUD's registry, and a world arrow through it
        Ms2.Ui.UiController[] registry = shown.ToArray();
        var pane = new GuideEventController
        {
            Strings = GuideStrings.Parse(packs, "en"),
            ProjectWorld = _ => (400, 300),
            ArrowBlocked = () => Ms2.Ui.Hud.DialogGates.AnyDialogShown(registry),
        };
        var h = Load(pane);
        pane.AddArrow(new GuideArrow(50, new(0, 0, 0), 2, 1, 0));
        pane.Process();
        var p = pane.ArrowPosition(50).Value;
        Assert.That(p.X, Is.EqualTo(400).Within(0.5), "the arrow shows over the whole HUD");
        Assert.That(p.Y, Is.EqualTo(300).Within(0.5));

        // one open window among them blocks
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        var (irt, ip) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        ip.StageW = 1280; ip.StageH = 720;
        var ih = new UiHost(ip, inv, Model());
        Assert.That(ih.Load(), Is.True, "inventory load: " + string.Join("; ", irt.Errors));
        for (int i = 0; i < 10; i++) { ip.Tick(); inv.Process(); }
        Assert.That(inv.AlwaysOn, Is.False, "a window dialog");
        registry = shown.Append(inv).ToArray();
        Assert.That(Ms2.Ui.Hud.DialogGates.AnyDialogShown(registry), Is.True, "the open window blocks");
        pane.Process();
        Assert.That(pane.ArrowPosition(50), Is.Null, "the world arrow hides");

        inv.Close();
        for (int i = 0; i < 30 && !inv.IsClosed; i++) { ip.Tick(); inv.Process(); }
        registry = shown.ToArray();
        pane.Process();
        Assert.That(pane.ArrowPosition(50), Is.Not.Null, "closed again: the arrow shows");
    }

    [Test]
    [GameData]
    public void TheGuidesDialogLookupReadsTheRegistryWithoutAllocating()
    {
        // the open-dialog lookup the guide's arrows use (GuideUIById / GuideUIByName, which ask every frame one shows):
        // the registry's loaded, open controller by type name, with no allocation, open or not
        Model();
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var notLoaded = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        var (irt, ip) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        ip.StageW = 1280; ip.StageH = 720;
        var ih = new UiHost(ip, inv, Model());
        Assert.That(ih.Load(), Is.True, "inventory load: " + string.Join("; ", irt.Errors));
        for (int i = 0; i < 10; i++) { ip.Tick(); inv.Process(); }
        UiController[] registry = { notLoaded, inv };

        Assert.That(DialogGates.FindOpen(registry, "InventoryDialog"), Is.SameAs(inv), "the loaded one, not the unloaded one before it");
        Assert.That(DialogGates.FindOpen(registry, "inventorydialog"), Is.SameAs(inv), "case blind");
        Assert.That(DialogGates.FindOpen(registry, "QuestDialog"), Is.Null);
        Assert.That(DialogGates.FindOpen(registry, null), Is.Null);
        Assert.That(DialogGates.FindOpen(new UiController[] { notLoaded }, "InventoryDialog"), Is.Null, "a movie that did not load");

        long Bytes(string name)
        {
            for (int i = 0; i < 100; i++) DialogGates.FindOpen(registry, name);
            return Alloc.Least(() => { for (int i = 0; i < 10_000; i++) DialogGates.FindOpen(registry, name); });
        }
        Assert.That(Bytes("InventoryDialog"), Is.EqualTo(0), "found: no allocation");

        // an arrow at the open inventory asks its wrapper and the movie root every frame: one of each, kept
        var g = Ms2.Ui.Guide.GuideControllerDialog.Of(inv);
        Assert.That(Ms2.Ui.Guide.GuideControllerDialog.Of(inv), Is.SameAs(g), "one wrapper per controller");
        Assert.That(g.Root, Is.Not.Null.And.SameAs(g.Root), "one root node while the entity stays");
        Assert.That(Ms2.Ui.Guide.GuideControllerDialog.Of(null), Is.Null);
        // the least of up to 5 windows (Alloc.Least): the JIT's pass through a loop may allocate once
        long open = Alloc.Least(() => { for (int i = 0; i < 10_000; i++) _ = Ms2.Ui.Guide.GuideControllerDialog.Of(DialogGates.FindOpen(registry, "InventoryDialog"))?.Root; });
        Assert.That(open, Is.EqualTo(0), "open: the wrapper and its root allocate nothing per lookup");

        inv.Close();
        for (int i = 0; i < 30 && !inv.IsClosed; i++) { ip.Tick(); inv.Process(); }
        Assert.That(inv.IsClosed, Is.True);
        Assert.That(DialogGates.FindOpen(registry, "InventoryDialog"), Is.Null, "closed");
        Assert.That(Bytes("InventoryDialog"), Is.EqualTo(0), "closed: no allocation, as an arrow left up asks every frame");
        ih.Unload();
        Assert.That(DialogGates.FindOpen(registry, "InventoryDialog"), Is.Null, "unloaded");
    }

    sealed class OpenHomeMenu : HomeMenuDialogController { public OpenHomeMenu() : base(null) { MarkOpen(); } }

    [Test, GameData]
    public void TheHomeMenuNameReachesThePhotoStudioMenuNotTheHomeMenu()
    {
        // uiservice.cpp:2655/:2670 + :1769: both classes register under "HomeMenuDialog", the later (photo studio) wins,
        // so the furnish arrow at HomeMenuDialog.m_craftMode never finds the home menu's movie
        var home = new OpenHomeMenu();
        Assert.That(home.IsClosed, Is.False);
        Assert.That(DialogGates.Answers(home, "HomeMenuDialog"), Is.False, "an open home menu is not the one the arrows find");
        Assert.That(DialogGates.Answers(home, "homemenudialog"), Is.False);
        Assert.That(DialogGates.Answers(new PhotoStudioMenuDialogController(), "HomeMenuDialog"), Is.False, "the photo studio's menu answers only while it is open (closed here)");

        // loaded and open, the photo studio's menu is the one the arrows find
        var studio = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = () => false, FreeCameraChanged = _ => { }, CallMovie = (_, _) => { },
            ChildButton = _ => null, SetMember = (_, _, _) => { },
        };
        var m = Model();
        var (rt, p) = src.Open(studio.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        Assert.That(new UiHost(p, studio, m).Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        Assert.That(studio.IsClosed, Is.False);
        Assert.That(DialogGates.Answers(studio, "HomeMenuDialog"), Is.True, "the open photo studio menu is the one the arrows find");
        Assert.That(DialogGates.FindOpen(new UiController[] { home, studio }, "HomeMenuDialog"), Is.SameAs(studio));
    }

    [Test]
    public void AHeadUpStripAnswersByNameWhateverItsClosedFlag()
    {
        // UIUpperHudDialog is a UIObject: RegisterObject only, found by FindObjectByName with no dialog closed state
        var upper = new UpperHudController();
        Assert.That(upper.IsClosed, Is.True, "the closed flag a UIObject never opens");
        Assert.That(DialogGates.Answers(upper, "UpperHudDialog"), Is.True, "found although never opened as a dialog");
        Assert.That(DialogGates.Answers(upper, "upperhuddialog"), Is.True);
        Assert.That(DialogGates.Answers(upper, "InventoryDialog"), Is.False);
        Assert.That(Ms2.Ui.Guide.GuideControllerDialog.Of(upper).Hidden, Is.False, "its children are visible to the arrow's path walk");
    }

    [Test]
    public void TheFocusSceneGateFollowsTheTopDialogOfLayerFour()
    {
        // FUN_141960510 (uiguideeventarrow.cpp:947-959)
        var scenes = new[] { "InventoryDialog", "MyInfoDialog" };
        Assert.That(DialogGates.FocusSceneAllows(null, () => null), Is.True, "no list passes");
        Assert.That(DialogGates.FocusSceneAllows(Array.Empty<string>(), () => null), Is.True);
        Assert.That(DialogGates.FocusSceneAllows(scenes, () => null), Is.False, "an empty layer fails");
        Assert.That(DialogGates.FocusSceneAllows(scenes, null), Is.False);
        Assert.That(DialogGates.FocusSceneAllows(scenes, () => "MyInfoDialog"), Is.True);
        Assert.That(DialogGates.FocusSceneAllows(scenes, () => "QuestDialog"), Is.False);
        int asked = 0;
        DialogGates.FocusSceneAllows(Array.Empty<string>(), () => { asked++; return null; });
        Assert.That(asked, Is.EqualTo(0), "an arrow without a list never reads the layer");
    }

    sealed class FakeNode : GuideNode
    {
        readonly double x, y, width;
        readonly Dictionary<string, GuideNode> children = new();
        public FakeNode(double x, double y, double width = 0) { this.x = x; this.y = y; this.width = width; }
        public void With(string name, GuideNode child) => children[name] = child;
        public override bool Visible => true;
        public override (double X, double Y, double Z) Position => (x, y, 0);
        public override double WidthCeil => width;
        public override GuideNode Child(string name) => children.TryGetValue(name, out var c) ? c : null;
    }

    sealed class FakeMenuDialog : GuideDialog
    {
        readonly GuideNode root;
        public FakeMenuDialog(GuideNode root) => this.root = root;
        public override string TypeName => "GameMenuDialog";
        public override bool Hidden => false;
        public override GuideNode Root => root;
    }

    sealed class FakeDialog : GuideDialog
    {
        readonly GuideNode root;
        public FakeDialog(GuideNode root) => this.root = root;
        public override bool Hidden => false;
        public override GuideNode Root => root;
    }

    [Test]
    [GameData]
    public void TheOpenRevivalDialogLeavesTheWorldArrowAndTheCountdownBlocksIt()
    {
        // UIRevivalDialog's ctor sets flag 0, always on (uirevivaldialog.cpp:163), so FUN_141adcbb0's walk skips it;
        // UIAutoReviveCountDownDialog's sets only flag 1 (not closable), so it counts as a shown dialog
        Model();
        UiController Open(UiController c)
        {
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var host = new UiHost(p, c, Model());
            Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            Assert.That(c.IsClosed, Is.False, c.Movie + " is shown");
            return c;
        }
        var revival = new Ms2.Ui.Hud.RevivalDialogController { CommonById = id => $"#{id:x}", CommonByKey = k => k + "|{0}" };
        var e = revival.Env;
        e.Field = () => new Ms2.Ui.Hud.RevivalField(0, 1, false, false);
        e.FieldId = () => 100;
        e.Send = _ => { };
        e.NoticeById = _ => { };
        e.Notice = _ => { };
        e.ShowBox = _ => { };
        e.ReplaceBox = _ => { };
        e.Level = () => 30;
        e.Meso = () => 0;
        Open(revival);
        Assert.That(Ms2.Ui.Hud.DialogGates.AnyDialogShown(new UiController[] { revival }), Is.False, "the revival dialog does not block");
        var countdown = new Ms2.Ui.Hud.AutoReviveCountDownController();
        Open(countdown);
        Assert.That(Ms2.Ui.Hud.DialogGates.AnyDialogShown(new UiController[] { revival, countdown }), Is.True, "the countdown blocks");
    }
    [Test]
    [GameData]
    public void TheGameWiredRevivalDialogShowsTheOneButtonFrame()
    {
        // FUN_141abcb90 with the paid inputs not wired: mode 0, so UpdateButtons (@0x141abb420) goes to the movie's "btn1"
        // frame, the client's own no-paid-button state (uirevivaldialog.cpp:385, :646-649), not "btn2" with a dead button
        Model();
        var c = new RevivalDialogController { CommonById = id => $"#{id:x}", CommonByKey = k => k + "|{0}" };
        RevivalWiring.Connect(c.Env, RevivalDialogTests.DeadPlayer(), () => 100,
            id => new Ms2.Formats.World.FieldData { Id = id, RevivalReturnId = id }, _ => { }, _ => { }, id => "", id => $"map {id}");
        c.Env.MeratRateCap = () => 1f; c.Env.MesoRateCap = () => 1f;
        c.Env.MesoRevivalRemaining = () => 2; c.Env.Meso = () => 1_000_000;
        c.Env.ShowBox = _ => { }; c.Env.ReplaceBox = _ => { };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, Model());
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        c.Refresh();
        for (int i = 0; i < 2; i++) p.Tick();
        Assert.That(c.PaidMode, Is.EqualTo(0));
        Assert.That(((AsMovieClip)host.Entity).currentLabel, Is.EqualTo("btn1"));
    }
}
