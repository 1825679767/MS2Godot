using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The npc talk window (uitalkcinematic) run by its own ActionScript with UITalkCinematic's C++ side (needs MS2_DATA).</summary>
[DataFixture]
public partial class TalkCinematicTests
{
    // not kept here: other classes load the window too, beside this one, and each has its own movie source until it ends
    internal static PackSet Packs() => TestData.Packs(DataSets.Dir());
    static MovieSource src => TestData.Movies(Packs());

    internal const int Guard = 11000349;     // the Royal Guard by the Tria spawn plaza; the illust name is synthetic

    static TalkCinematicController.TalkContent Choices() => new()
    {
        Script = "Welcome to Tria. How may I help you?",
        Distractors = { ("Sell me on this Tria business.", true), ("What happened to the empress's celebration?", true), ("Hey there. I'm new in town.", true) },
    };

    internal static (UiHost, TalkCinematicController, Player, Runtime) Load(TalkCinematicController.TalkContent first, int buttons,
                                                                   Action<TalkCinematicController> setup = null, int jobGroup = 0,
                                                                   bool open = true, Func<IReadOnlyList<string>> pick = null)
    {
        Packs();
        var c = NewController(first, buttons, pick);
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        var h = NewHost(p, c, jobGroup);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60 && open && !c.IsLoaded; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, p, rt);
    }

    internal static TalkCinematicController NewController(TalkCinematicController.TalkContent first, int buttons, Func<IReadOnlyList<string>> pick = null) =>
        new()
        {
            Talking = true, TalkNpcId = Guard, Content = first, ButtonSet = buttons,
            NpcName = id => id == Guard ? "Royal Guard" : "?",
            NpcIllust = id => id == Guard ? "guard_normal" : "",
            FileExists = p => p.EndsWith("guard_normal.dds"),
            ClientWidth = 1280, ClientHeight = 720, MovieScale = 1.43, PickTalkChoices = pick,
        };

    internal static UiHost NewHost(Player p, TalkCinematicController c, int jobGroup = 0)
    {
        p.StageW = 1837; p.StageH = 1034;
        // the movie translator (GFxManager::Localize; the game's As3View reads korflash): the one key these pages format
        p.Translate = k => k == "$s_talk_script_reward_exp" ? "{0} Experience" : null;
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        model.Player.JobGroup = jobGroup;
        return new UiHost(p, c, model);
    }

    /// <summary>The talk type of a choice test's button set: the pick talk (set 5) lists the job and the talk choice (flags 1, 2, 8).</summary>
    static void TalkFlags(TalkCinematicController x, int set) { if (set == 5) x.Flags = 1 | 2 | 8; }

    /// <summary>The first word of a button: the English one, or the common string's own on the Chinese data.</summary>
    static string Label(string english, string key) =>
        DataSets.Name == "cms2" ? GameTables.Shared(Packs(), "en").Common(key).Split(new[] { "\\n", "\n", "|" }, StringSplitOptions.None)[0] : english;

    /// <summary>The TalkScript itself (TalkCinematic.script), which holds the choice list.</summary>
    static object Panel(UiHost h) => h.Get(h.Entity, "script");

    static object Script(UiHost h) => h.Invoke(h.Get(h.Entity, "m_container"), "getChildByName", "m_script");

    [Test]
    [GameData]
    public void TheChoicePageShowsNameTextChoicesAndBothButtons()
    {
        var (h, c, p, rt) = Load(Choices(), 9);
        Assert.That(c.IsLoaded, Is.True, "the movie calls OnLoadComplete when its script panel comes in (onShowScript, frame 30)");
        Assert.That(c.IsTalkComplete, Is.True, "the typing reports OnTalkComplete");
        var script = Script(h);
        // getUniformFontSize: the text size steps down only while a line (height + leading) is taller than 46
        var tf = h.Get(h.FindNamed("typingText"), "textField");
        var lm = h.Invoke(tf, "getLineMetrics", 0);
        double size = Rt.ToNumber(h.Get(h.Invoke(tf, "getTextFormat"), "size"));
        TestContext.WriteLine($"text size {size}, line {h.Get(lm, "height")} + {h.Get(lm, "leading")}");
        Assert.That(Rt.ToNumber(h.Get(lm, "height")) + Rt.ToNumber(h.Get(lm, "leading")), Is.LessThanOrEqualTo(46));
        Assert.That(size, Is.GreaterThan(20), "the line height excludes the leading (it is not counted twice)");
        var npc = h.Get(script, "m_npc");
        Assert.That(Rt.ToString(h.Get(h.Get(npc, "textField"), "text")), Is.EqualTo("Royal Guard"));
        // appendDistractor: talk_button_distractor "distractor0".. under the script's container, the first selected
        var labels = Enumerable.Range(0, 3).Select(i => h.FindNamed("distractor" + i)).ToList();
        Assert.That(labels, Has.None.Null);
        Assert.That(labels.Select(b => Rt.ToString(h.Get(b, "label"))), Is.EqualTo(Choices().Distractors.Select(d => d.Text)));
        Assert.That(h.FindNamed("distractor3"), Is.Null);
        Assert.That(Rt.ToBoolean(h.Get(labels[0], "selected")), Is.True, "the first choice is highlighted");
        Assert.That(Rt.ToBoolean(h.Get(labels[1], "selected")), Is.False);
        var buttons = h.Get(script, "m_buttons");
        var end = h.Get(buttons, "m_end"); var next = h.Get(buttons, "m_next");
        Assert.That(Rt.ToBoolean(h.Get(end, "visible")) && Rt.ToBoolean(h.Get(next, "visible")), Is.True);
        TestContext.WriteLine($"buttons: [{Rt.ToString(h.Get(next, "label"))}] [{Rt.ToString(h.Get(end, "label"))}]");
        Assert.That(Rt.ToString(h.Get(next, "label")), Does.StartWith(Label("Next", "s_quest_talk_progress")));
        Assert.That(Rt.ToString(h.Get(end, "label")), Does.StartWith(Label("Close", "s_quest_talk_end")));
        // the illust: lNpc is the talk npc's, speaking (setNpcMovie keeps it in the clip's illust)
        var left = h.FindNamed("m_lNpc");
        Assert.That(Rt.ToString(h.Get(left, "illust")), Is.EqualTo("./Data/Resource/Image/Quest/illust/guard_normal.dds"));
        Assert.That(Rt.ToBoolean(h.Get(left, "visible")), Is.True);
        Assert.That(Rt.ToString(h.Get(h.FindNamed("m_rNpc"), "illust")), Is.EqualTo(""), "no right illust: setNpcMovie(m_rNpc, \"\")");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The shown choice list follows the page: a distractor page lists its distractor texts, the next page without a
    /// list clears them (a stale list made a live walk pick from the previous page).</summary>
    [Test]
    [GameData]
    public void TheShownChoicesFollowTheDistractorPageAndClearOnAPlainPage()
    {
        var (_, c, _, rt) = Load(Choices(), 9);
        Assert.That(c.ShownChoices, Is.EqualTo(Choices().Distractors.Select(d => d.Text)));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.OnServerPage(new() { Script = "Page two." }, 3), Is.True);
        Assert.That(c.ShownChoices, Is.Empty, "a page without a choice list shows none");
        Assert.That(c.OnServerPage(new() { Script = "Page three.", Distractors = { ("Back.", true) } }, 9), Is.True);
        Assert.That(c.ShownChoices, Is.EqualTo(new[] { "Back." }), "a later distractor page lists its own texts");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Every page of every npc and quest script reaches the talk window with its speaker fields (GetCinematicContent, :890):
    /// the left / right / speaker illusts, speakerNpc, myTalk, otherNpcTalk and the image plate are as the data wrote them.</summary>
    [Test]
    [GameData]
    public void EveryScriptPageForwardsItsSpeakerFields()
    {
        var pk = Packs();
        int pages = 0, speakers = 0;
        var bad = new List<string>();
        foreach (var f in pk.List("Xml").Where(e => e.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            foreach (var x in Ms2.Formats.World.GameStrings.Parse(pk.Read("Xml", f)).Descendants("content"))
            {
                var ct = Ms2.Formats.World.NpcScriptTable.Content.Parse(x);
                var t = TalkCinematicController.TalkContent.Of(ct, s => s);
                pages++;
                if (t.SpeakerNpc != 0 || t.MyTalk != 0 || t.OtherNpcTalk != 0 || t.LeftIllust.Length != 0) speakers++;
                if (t.LeftIllust != (ct.LeftIllust ?? "") || t.RightIllust != (ct.RightIllust ?? "") || t.SpeakerIllust != (ct.SpeakerIllust ?? "")
                    || t.ImagePlate != (ct.ImagePlate ?? "") || t.SpeakerNpc != ct.SpeakerNpc || t.MyTalk != ct.MyTalk || t.OtherNpcTalk != ct.OtherNpcTalk)
                    bad.Add(f);
            }
        TestContext.WriteLine($"{DataSets.Var}: {pages} pages, {speakers} with a speaker");
        Assert.That(speakers, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty);
    }

    /// <summary>A two-speaker page (leftIllust / rightIllust / speakerIllust, speakerNpc): both portraits show, the speaker's is lit
    /// and the speaker npc's name heads the text (CCinematicComponent::vfunc_5, cinematiccomponent.cpp:307).</summary>
    [Test]
    [GameData]
    public void ATwoSpeakerPageShowsBothPortraitsAndTheSpeakersName()
    {
        var (h, c, _, rt) = Load(new()
        {
            Script = "Take this.", LeftIllust = "guard_normal", RightIllust = "other_normal", SpeakerIllust = "other_normal", SpeakerNpc = 11000999,
        }, 4, x =>
        {
            x.FileExists = p => p.EndsWith("guard_normal.dds") || p.EndsWith("other_normal.dds");
            x.NpcName = id => id == 11000999 ? "Other Npc" : "Royal Guard";
        });
        var left = h.FindNamed("m_lNpc"); var right = h.FindNamed("m_rNpc");
        Assert.That(Rt.ToString(h.Get(left, "illust")), Does.EndWith("guard_normal.dds"));
        Assert.That(Rt.ToString(h.Get(right, "illust")), Does.EndWith("other_normal.dds"));
        Assert.That(Rt.ToString(h.Get(h.Get(h.Get(Script(h), "m_npc"), "textField"), "text")), Is.EqualTo("Other Npc"), "speakerNpc names the speaker");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A myTalk page: the local player speaks, with the job illust ("{job group}_{f|m}", FUN_141b1c720) on the side myTalk names
    /// and the player's name as the speaker; with the illust option off the side is emptied but the name stays.</summary>
    [TestCase(2, true), TestCase(1, true), TestCase(2, false)]
    [GameData]
    public void AMyTalkPageShowsThePlayersIllustAndName(int myTalk, bool illustOn)
    {
        var (h, c, _, rt) = Load(new() { Script = "That is mine.", MyTalk = myTalk, LeftIllust = "guard_normal", RightIllust = "guard_normal" }, 4, x =>
        {
            x.FileExists = p => p.EndsWith("guard_normal.dds") || p.EndsWith("3_f.dds");
            x.PlayerName = () => "Hero";
            x.PlayerIllustName = () => illustOn ? "3_f" : "";
        });
        string side = myTalk == 2 ? "m_lNpc" : "m_rNpc", other = myTalk == 2 ? "m_rNpc" : "m_lNpc";
        string path = Rt.ToString(h.Get(h.FindNamed(side), "illust"));
        if (illustOn) Assert.That(path, Does.EndWith("3_f.dds"), "the player's illust takes the myTalk side");
        else Assert.That(path, Is.EqualTo(""), "no illust: the side is emptied");
        Assert.That(Rt.ToString(h.Get(h.FindNamed(other), "illust")), Does.EndWith("guard_normal.dds"), "the other side keeps the npc");
        Assert.That(Rt.ToString(h.Get(h.Get(h.Get(Script(h), "m_npc"), "textField"), "text")), Is.EqualTo("Hero"), "the speaker is the player");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void NextOnAChoicePicksTheFocusedChoice()
    {
        var (h, c, p, _) = Load(Choices(), 9);
        int picked = -1;
        c.SendNext += i => picked = i;
        c.Key(TalkCinematicController.TalkKey.Down);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picked, Is.EqualTo(1), "Down then Next: onSelect calls back OnSelect(1), SendNpcTalkMode2(1)");
    }

    /// <summary>The number keys pick the choice of that place (TalkCinematicController.ChoiceKey) on the choice list (set 9), the pick
    /// talk (set 5) and the custom pick (set 19), with the next key's sound, and focus it in the list; one pick per page.</summary>
    [GameData]
    [TestCase(9, 1)]
    [TestCase(9, 3)]
    [TestCase(5, 2)]
    [TestCase(19, 3)]
    public void ANumberKeyPicksTheChoiceOfThatPlace(int set, int number)
    {
        var (h, c, _, rt) = Load(Choices(), set, x => TalkFlags(x, set));
        var picks = new List<int>(); var sounds = new List<string>();
        c.SendNext += picks.Add;
        c.SendCustomSelect += picks.Add;
        c.PlaySystemSound += sounds.Add;
        Assert.That(c.IsTalkComplete, Is.True);
        Assert.That(c.ChoiceKey(number), Is.True, "a choice page takes the key");
        Assert.That(picks, Is.EqualTo(new[] { number - 1 }));
        Assert.That(sounds, Is.EqualTo(new[] { NextKey }));
        Assert.That(Rt.ToInt32(h.Get(h.GetSlot(Panel(h), "m_distGroup"), "selectedIndex")), Is.EqualTo(number - 1), "the picked choice is the focused one");
        Assert.That(c.ChoiceKey(1), Is.True);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picks, Is.EqualTo(new[] { number - 1 }), "one pick per page (m_nStarted)");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A number past the last choice, or 0, is taken but picks nothing; a page without choices does not take the key.</summary>
    [Test]
    [GameData]
    public void ANumberKeyPastTheChoicesOrOffAChoicePagePicksNothing()
    {
        var (_, c, _, _) = Load(Choices(), 9);
        var picks = new List<int>();
        c.SendNext += picks.Add;
        Assert.That(c.ChoiceKey(4), Is.True);
        Assert.That(c.ChoiceKey(0), Is.True);
        Assert.That(picks, Is.Empty);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picks, Is.EqualTo(new[] { 0 }), "the next key still picks the focused first choice");

        var (_, plain, _, _) = Load(new() { Script = "Welcome to Tria." }, 1);
        var sent = new List<int>();
        plain.SendNext += sent.Add;
        Assert.That(plain.ChoiceKey(1), Is.False, "a plain page leaves the key to the quick slots");
        Assert.That(sent, Is.Empty);
    }

    /// <summary>A number key after the talk's close (the end key, a talk ui's hide) or its movie's unload (a field change, a relog:
    /// the talk's teardown) is not taken: it goes to the quick slot of that key, and nothing is sent.</summary>
    [GameData]
    [TestCase("end")]
    [TestCase("talkui")]
    [TestCase("unload")]
    public void ANumberKeyAfterTheTalkClosedIsNotTaken(string how)
    {
        var (h, c, _, rt) = Load(Choices(), 9);
        var picks = new List<int>();
        c.SendNext += picks.Add;
        switch (how)
        {
            case "end": c.Key(TalkCinematicController.TalkKey.End); break;
            case "talkui": c.HideForTalkUi(); break;
            default: h.Unload(); break;
        }
        Assert.That(c.ChoiceKey(1), Is.False, how);
        Assert.That(picks, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    static void Click(UiHost h, int place, string type = "click") =>
        h.Invoke(h.Invoke(h.GetSlot(Panel(h), "m_distGroup"), "getButtonAt", place), "dispatchEvent",
                 h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { type }));

    /// <summary>The client's choices: one click only focuses a choice, a double click picks it (handleDistractorClick,
    /// handleDistractorDbClick); with the single-click option off this stays.</summary>
    [Test]
    [GameData]
    public void OneClickOnAChoiceOnlyFocusesItByDefault()
    {
        var (h, c, _, rt) = Load(Choices(), 9);
        var picks = new List<int>();
        c.SendNext += picks.Add;
        Click(h, 2);
        Assert.That(picks, Is.Empty, "one click picks nothing");
        Assert.That(Rt.ToInt32(h.GetSlot(Panel(h), "m_distractorIndex")), Is.EqualTo(2), "it focuses the choice");
        Click(h, 2, "doubleClick");
        Assert.That(picks, Is.EqualTo(new[] { 2 }), "the double click picks it");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>With the single-click option on (SingleClickChoices), one click on a typed choice page picks that choice with the
    /// next key's sound (sets 9, 5 and 19); the double click that a click can be part of sends nothing more.</summary>
    [GameData]
    [TestCase(9, 1)]
    [TestCase(5, 1)]
    [TestCase(19, 0)]
    public void OneClickPicksAChoiceWithTheSingleClickOption(int set, int place)
    {
        var (h, c, _, rt) = Load(Choices(), set, x => { TalkFlags(x, set); x.SingleClickChoices = () => true; });
        var picks = new List<int>(); var sounds = new List<string>();
        c.SendNext += picks.Add;
        c.SendCustomSelect += picks.Add;
        c.PlaySystemSound += sounds.Add;
        Click(h, place);
        Assert.That(picks, Is.EqualTo(new[] { place }));
        Assert.That(sounds, Is.EqualTo(new[] { NextKey }));
        Click(h, place);
        Click(h, place, "doubleClick");
        Assert.That(picks, Is.EqualTo(new[] { place }), "one pick per page");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A choice page in its screen fade (the entity's canNext false): a single click or a number key picks nothing (the
    /// key leaves the focus where it was); once the fade is over the next click or number key picks as usual.</summary>
    [GameData]
    [TestCase("click")]
    [TestCase("key")]
    public void APickInTheFadeIsDroppedAndTheNextPickWorks(string how)
    {
        var page = Choices();
        page.ScreenEffectMovie = "mask_black"; page.ScreenEffectAction = "fadeout"; page.ScreenEffectValue = 500;
        var (h, c, p, rt) = Load(page, 9, x => x.SingleClickChoices = () => true);
        var picks = new List<int>();
        c.SendNext += picks.Add;
        Assert.That(Rt.ToBoolean(h.Invoke("canNext")), Is.False, "the fade holds the next key");
        void Pick() { if (how == "click") Click(h, 2); else c.ChoiceKey(3); }
        Pick();
        Assert.That(picks, Is.Empty, "nothing picked in the fade");
        // a click focuses through the movie's own handleDistractorClick, as in the client; a number key moves nothing
        if (how == "key") Assert.That(Rt.ToInt32(h.GetSlot(Panel(h), "m_distractorIndex")), Is.EqualTo(0), "the focus did not move");
        for (int i = 0; i < 2000 && !Rt.ToBoolean(h.Invoke("canNext")); i++) p.Tick();
        Assert.That(Rt.ToBoolean(h.Invoke("canNext")), Is.True, "the fade ended");
        Pick();
        Assert.That(picks, Is.EqualTo(new[] { 2 }), "the pick after the fade goes");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The single-click option turned off on an open choice page (an options change, a settings reload or import):
    /// the next click only focuses again and the double click picks, as the client does.</summary>
    [Test]
    [GameData]
    public void SingleClickTurnedOffOnAnOpenPageGivesTheDoubleClickBack()
    {
        bool on = true;
        var (h, c, _, rt) = Load(Choices(), 9, x => x.SingleClickChoices = () => on);
        var picks = new List<int>();
        c.SendNext += picks.Add;
        on = false;
        Click(h, 2);
        Assert.That(picks, Is.Empty, "one click picks nothing once the option is off");
        Assert.That(Rt.ToInt32(h.GetSlot(Panel(h), "m_distractorIndex")), Is.EqualTo(2), "it focuses the choice");
        Click(h, 2, "doubleClick");
        Assert.That(picks, Is.EqualTo(new[] { 2 }), "the double click picks it");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void PagesAdvanceAndTheLastHasOnlyClose()
    {
        var (h, c, p, _) = Load(new() { Script = "Page one." }, 4);
        int requests = 0;
        c.SendNext += i => requests++;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(requests, Is.EqualTo(1), "one request until the answer comes (m_nStarted, m_nPending)");
        Assert.That(c.OnServerPage(new() { Script = "The last page." }, 3), Is.True);
        var buttons = h.Get(Script(h), "m_buttons");
        Assert.That(Rt.ToBoolean(h.Get(h.Get(buttons, "m_end"), "visible")), Is.False);
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")), Does.StartWith(Label("Close", "s_quest_talk_end")));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(requests, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void EscEndsTheTalkAndTheMovieClosesItself()
    {
        var (h, c, p, _) = Load(new() { Script = "Page one." }, 4);
        bool sent = false, reset = false, closed = false;
        c.SendEnd += () => sent = true;
        c.TalkReset += () => reset = true;
        c.CloseComplete += () => closed = true;
        c.Key(TalkCinematicController.TalkKey.End);
        Assert.That(sent && reset, Is.True);
        Assert.That(c.Talking, Is.False);
        for (int i = 0; i < 40 && !closed; i++) p.Tick();
        Assert.That(closed, Is.True, "the hide timeline ends with onCloseComplete (onHideScript, frame 56)");
    }

    /// <summary>
    /// Every screen effect the data's script pages name (screenEffectMovie / Action / Value, scriptcontent.cpp:268-270), shown
    /// on a page: vfunc_5 passes "screenEffect" { movie, action, value } (cinematiccomponent.cpp:323-328) and the movie's
    /// TalkCinematicScreenEffect.setData adds UITalkCinematic_screeneffect_&lt;movie&gt; to m_container.m_screenEffect,
    /// hides the buttons (onScreenEffectAdd) and tweens its alpha over the value in ms, then shows them again
    /// (onScreenEffectAddComplete).
    /// </summary>
    [Test]
    [GameData]
    public void EveryScreenEffectOfTheScriptsPlaysOnThePage()
    {
        var pk = Packs();
        var effects = new SortedSet<(string Movie, string Action, int Value)>();
        foreach (var f in pk.List("Xml").Where(e => e.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            foreach (var x in Ms2.Formats.World.GameStrings.Parse(pk.Read("Xml", f)).Descendants("content"))
            {
                var ct = Ms2.Formats.World.NpcScriptTable.Content.Parse(x);
                if (!string.IsNullOrEmpty(ct.ScreenEffectMovie)) effects.Add((ct.ScreenEffectMovie, ct.ScreenEffectAction ?? "", ct.ScreenEffectValue));
            }
        TestContext.WriteLine($"{effects.Count} screen effects: {string.Join(", ", effects)}");
        Assert.That(effects, Is.Not.Empty, "the data's scripts have screen effects");
        foreach (var (movie, action, value) in effects)
        {
            var (h, c, p, rt) = Load(new() { Script = "Page one.", ScreenEffectMovie = movie, ScreenEffectAction = action, ScreenEffectValue = value }, 4);
            var layer = h.Get(h.Get(h.Entity, "m_container"), "m_screenEffect");
            var buttons = h.Get(Script(h), "m_buttons");
            Assert.That(Rt.ToNumber(h.Get(layer, "numChildren")), Is.EqualTo(1), $"{movie} {action} {value}: the effect is added");
            Assert.That(Rt.ToBoolean(h.Get(buttons, "visible")), Is.False, $"{movie}: onScreenEffectAdd hides the buttons");
            for (int i = 0; i < 2000 && !Rt.ToBoolean(h.Get(buttons, "visible")); i++) p.Tick();
            Assert.That(Rt.ToBoolean(h.Get(buttons, "visible")), Is.True, $"{movie}: the tween ends and shows the buttons");
            Assert.That(rt.Errors, Is.Empty, $"{movie}: no script errors");
        }
    }

    [Test]
    [GameData]
    public void APageWithoutAScreenEffectPassesNone()
    {
        var (h, _, _, _) = Load(new() { Script = "Page one." }, 4);
        Assert.That(Rt.ToNumber(h.Get(h.Get(h.Get(h.Entity, "m_container"), "m_screenEffect"), "numChildren")), Is.EqualTo(0));
        Assert.That(Rt.ToBoolean(h.Get(h.Get(Script(h), "m_buttons"), "visible")), Is.True);
    }

    internal const int Quest = 90000000;     // "A New Path": exp 450, meso 1000, item 20000028 x10 (questdata.xml)

    internal static TalkCinematicController.QuestReward NewPathReward() => new() { Exp = 450, Meso = 1000, ChoiceRewards = { (20000028, 1, 10) } };

    [Test]
    [GameData]
    public void TheAcceptPageAcceptsTheQuestAndAsksForTheNextPage()
    {
        var (h, c, p, rt) = Load(new() { Script = "Will you help me?", QuestId = Quest }, 6);
        var accepted = new List<(int, int)>(); int next = -1;
        c.SendQuestAccept += (q, n) => accepted.Add((q, n));
        c.SendNext += i => next = i;
        var buttons = h.Get(Script(h), "m_buttons");
        TestContext.WriteLine($"buttons: [{Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label"))}] [{Rt.ToString(h.Get(h.Get(buttons, "m_end"), "label"))}]");
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")), Does.StartWith(Label("Accept", "s_quest_talk_accept")), "s_quest_talk_accept (0x5d3)");
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(accepted, Is.EqualTo(new[] { (Quest, Guard) }), "Quest mode 2 (quest, talk npc)");
        Assert.That(next, Is.EqualTo(0), "then NpcTalk mode 2 with 0");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ARedirectPagesAcceptGoesOnWithTheQuestInsteadOfTheNextPage()
    {
        var (h, c, p, rt) = Load(new() { Script = "Will you help me?", QuestId = Quest, Redirect = 1 }, 6, x => x.AcceptRedirects = q => q == Quest);
        var redirect = new List<(int, short)>(); int next = -1; bool accepted = false;
        c.SendQuestAccept += (q, n) => accepted = true;
        c.SendQuestRedirect += (q, k) => redirect.Add((q, k));
        c.SendNext += i => next = i;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(accepted, Is.True, "Quest mode 2 first");
        Assert.That(redirect, Is.EqualTo(new[] { (Quest, (short)2) }), "NpcTalk mode 7 (quest, 2)");
        Assert.That(next, Is.EqualTo(-1), "no mode 2");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AProgressPageOfASummonPortalQuestSendsQuestMode0x12()
    {
        var (h, c, p, rt) = Load(new() { Script = "Not done yet?", QuestId = Quest }, 8, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.HasSummonPortal = q => q == Quest;
        });
        var progress = new List<int>(); int next = -1;
        c.SendQuestProgress += progress.Add;
        c.SendNext += i => next = i;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);    // a second next before the server's answer (Space and the button)
        Assert.That(progress, Is.EqualTo(new[] { Quest }), "one Quest 0x12");
        Assert.That(next, Is.EqualTo(0));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Button set 14 is CTakeBoatCinematicComponent (uitalkcinematic.cpp:718): its button is 0x669 (:1170) and a next first
    /// leaves the talk scene for the field's (SetSubScene(0x620001d), cinematiccomponent.cpp:1157: the window unloads, not
    /// loaded any more), then sends NpcTalk mode 2 with 0 and TakeBoat with the talk npc (:1158-1161), once per page.
    /// </summary>
    [Test]
    [GameData]
    public void TheTakeBoatPageLeavesForTheFieldThenSendsTheNextPageAndTakeBoatOnce()
    {
        var (h, c, p, rt) = Load(new() { Script = "All aboard?" }, 14);
        var boats = new List<int>(); int next = -1; bool ended = false;
        var order = new List<string>();
        c.LeaveForField += () => order.Add(c.IsLoaded ? "field (loaded)" : "field");
        c.SendTakeBoat += boats.Add;
        c.SendTakeBoat += _ => order.Add("boat");
        c.SendNext += i => next = i;
        c.SendNext += _ => order.Add("next");
        c.SendEnd += () => ended = true;
        Assert.That(c.Talking, Is.True, "set 14 is a component, not the unknown-set end");
        string accept = GameTables.Shared(Packs(), "en").Common(0x669);
        Assert.That(accept, Is.Not.Empty, "0x669 has a text");
        var buttons = h.Get(Script(h), "m_buttons");
        var parts = accept.Split('|');                  // the movie splits "button" into its next and end labels
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")), Is.EqualTo(parts[0]), "s_take_boat_accept (0x669)");
        if (parts.Length > 1) Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_end"), "label")), Is.EqualTo(parts[1]));
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);    // a second next on the same page (m_nStarted)
        Assert.That(next, Is.EqualTo(0), "NpcTalk mode 2 with 0");
        Assert.That(boats, Is.EqualTo(new[] { Guard }), "one TakeBoat with the talk npc");
        Assert.That(order, Is.EqualTo(new[] { "field", "next", "boat" }), "the field's sub scene first, the window unloaded");
        Assert.That(ended, Is.False, "the talk goes on until the server's close");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// After the take-boat page unloaded the window (UITalkCinematic::vfunc_3, m_nLoaded = 0), the server's mode 2 reply is shown in
    /// that window (FUN_141b204d0, uitalkcinematic.cpp:1542-1560 -> ShowCurrentPage :1636): ShowPage returns 0 and the talk ends with
    /// NpcTalk 0. Only modes 8 and 9 (ReloadScript, :1570) open the window again.
    /// </summary>
    [Test]
    [GameData]
    public void AModeTwoReplyAfterTheTakeBoatPageEndsTheTalkInsteadOfShowingAPage()
    {
        var (h, c, p, rt) = Load(new() { Script = "All aboard?" }, 14);
        bool ended = false;
        c.SendEnd += () => ended = true;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.IsLoaded, Is.False, "the take-boat page unloaded the window");
        bool shown = c.OnServerPage(new() { Script = "Next page" }, 4);
        Assert.That(shown, Is.False, "ShowPage returns 0 with m_nLoaded 0");
        Assert.That(ended, Is.True, "NpcTalk mode 0");
        Assert.That(c.Talking, Is.False);
    }

    /// <summary>
    /// Every boat npc (environment kind 82, the Maple2 server's GetButton gives its job talk set 14) through the take-boat page:
    /// UITalkManager::FindTalkScript's job talk (flag 1, GetNpcPickTalk(npc, 1)) has a first page, which shows with the 0x669
    /// button and whose next leaves for the field's sub scene, then sends mode 2 and TakeBoat with that npc
    /// (cinematiccomponent.cpp:1157-1161). The npc kind is no talk ui (CNpc::GetTalkUiId 0), so the window is the talk.
    /// </summary>
    [Test]
    [GameData]
    public void EveryBoatNpcsJobPageLeavesForTheFieldAndTakesTheBoat()
    {
        var packs = Packs();
        var npcs = Ms2.Formats.World.NpcTable.For(packs);
        var tables = GameTables.Shared(packs, "en");
        var scripts = new Ms2.Formats.World.NpcScriptTable(packs, new Ms2.Formats.World.GameStrings(packs, "en"), e => Ms2.Ui.FeatureElements.IsAvailable(packs, e));
        string label = tables.Common(0x669).Split('|')[0];
        var boats = npcs.Rows.Where(r => r.Kind == 82).Select(r => r.Id).OrderBy(i => i).ToList();
        var bad = new List<string>();
        foreach (int id in boats)
        {
            if (NpcTalkUi.UiIdOf(npcs.Find(id).NpcType, tables.Fame.IsOfficerNpc) != 0) { bad.Add($"{id}: a talk ui"); continue; }
            var job = scripts.Find(id)?.Scripts.FirstOrDefault(x => x.Kind == "job");
            if (job == null || job.Contents.Count == 0) { bad.Add($"{id}: no job talk"); continue; }
            var page = TalkCinematicController.TalkContent.Of(job.Contents[0], t => scripts.Resolve(t, "Tester"));
            var (h, c, _, rt) = Load(page, 14, x => x.TalkNpcId = id);
            var order = new List<string>();
            c.LeaveForField += () => order.Add(c.IsLoaded ? "field (loaded)" : "field");
            c.SendNext += i => order.Add("next " + i);
            c.SendTakeBoat += n => order.Add("boat " + n);
            string shown = Rt.ToString(h.Get(h.Get(h.Get(Script(h), "m_buttons"), "m_next"), "label"));
            c.Key(TalkCinematicController.TalkKey.Next);
            c.Key(TalkCinematicController.TalkKey.Next);
            string got = string.Join(", ", order);
            TestContext.WriteLine($"{id}: {job.Contents.Count} page(s), [{got}]");
            if (string.IsNullOrEmpty(page.Script)) bad.Add($"{id}: an empty page");
            if (shown != label) bad.Add($"{id}: button '{shown}'");
            if (got != $"field, next 0, boat {id}") bad.Add($"{id}: {got}");
            if (rt.Errors.Count > 0) bad.Add($"{id}: {rt.Errors[0]}");
        }
        TestContext.WriteLine($"{boats.Count} boat npcs");
        // KMS 7 (11000611 and 11000612 are feature Develop rows there), GMS2 8
        Assert.That(boats.Count, Is.GreaterThanOrEqualTo(7), "the shipped boat npcs");
        Assert.That(bad, Is.Empty);
    }

    /// <summary>
    /// Button set 13 is CPaneltyResolveCinematicComponent (uitalkcinematic.cpp:716): its button is 0x66a (:1100). A next with a
    /// RevivalConfirm count and the meso for the price sends ResolvePenalty with the talk npc and the sound, then NpcTalk
    /// mode 2 with 0 (cinematiccomponent.cpp:1076-1090), once per page.
    /// </summary>
    [Test]
    [GameData]
    public void TheResolvePenaltyPageSendsResolvePenaltyWithTheMeso()
    {
        var (h, c, _, rt) = Load(new() { Script = "Lift the penalty?" }, 13);
        var sends = new List<int>(); var notices = new List<int>(); var sounds = new List<string>(); int next = -1;
        c.SendResolvePenalty += sends.Add;
        c.SystemNotice += notices.Add;
        c.PlaySystemSound += sounds.Add;
        c.SendNext += i => next = i;
        c.RevivalConfirmCount = () => 2;
        c.PlayerLevel = () => 30;
        c.Meso = () => TalkCinematicController.ResolvePenaltyPrice(30, 0);
        Assert.That(c.Talking, Is.True, "set 13 is a component, not the unknown-set end");
        string accept = GameTables.Shared(Packs(), "en").Common(0x66a);
        Assert.That(accept, Is.Not.Empty, "0x66a has a text");
        var buttons = h.Get(Script(h), "m_buttons");
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")), Is.EqualTo(accept.Split('|')[0]), "s_resolve_panelty_accept (0x66a)");
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sends, Is.EqualTo(new[] { Guard }), "one ResolvePenalty with the talk npc");
        Assert.That(sounds, Is.EqualTo(new[] { "PC_cure_deadPanelty" }));
        Assert.That(notices, Is.Empty);
        Assert.That(next, Is.EqualTo(0), "NpcTalk mode 2 with 0");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>cinematiccomponent.cpp:1076-1088: meso under the price shows 0x34, no RevivalConfirm count 0x79; neither sends
    /// ResolvePenalty, and both still request mode 2.</summary>
    [TestCase(2, 0x34)]
    [TestCase(0, 0x79)]
    [GameData]
    public void TheResolvePenaltyPageRefuses(int count, int notice)
    {
        var (_, c, _, rt) = Load(new() { Script = "Lift the penalty?" }, 13);
        var sends = new List<int>(); var notices = new List<int>(); int next = -1;
        c.SendResolvePenalty += sends.Add;
        c.SystemNotice += notices.Add;
        c.SendNext += i => next = i;
        c.RevivalConfirmCount = () => count;
        c.PlayerLevel = () => 30;
        c.Meso = () => TalkCinematicController.ResolvePenaltyPrice(30, 0) - 1;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sends, Is.Empty);
        Assert.That(notices, Is.EqualTo(new[] { notice }));
        Assert.That(next, Is.EqualTo(0));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Button set 0x12 is CHomeDoctorCinematicComponent (uitalkcinematic.cpp:717), the home doctor's page: the same 0x66a button
    /// (cinematiccomponent.cpp:1137). A next with a RevivalConfirm count and the meso for the price sends RequestHomeDoctor and plays
    /// the sound; short meso shows 0x34, no count 0x79, and neither sends. Every case resets the talk instead of turning the page
    /// (:1110-1131). The server takes the meso; the client only refuses.
    /// </summary>
    [GameData]
    [TestCase(2, 0, 0, true)]
    [TestCase(2, -1, 0x34, false)]
    [TestCase(0, 0, 0x79, false)]
    public void TheHomeDoctorPage(int count, int mesoOffset, int notice, bool sends)
    {
        var (h, c, _, rt) = Load(new() { Script = "Need a doctor?" }, 0x12);
        int sent = 0; var notices = new List<int>(); var sounds = new List<string>(); int next = -1, resets = 0;
        c.SendHomeDoctor += () => sent++;
        c.SendResolvePenalty += _ => Assert.Fail("not ResolvePenalty");
        c.SystemNotice += notices.Add;
        c.PlaySystemSound += sounds.Add;
        c.SendNext += i => next = i;
        c.TalkReset += () => resets++;
        c.RevivalConfirmCount = () => count;
        c.PlayerLevel = () => 30;
        c.Meso = () => TalkCinematicController.ResolvePenaltyPrice(30, 0) + mesoOffset;
        Assert.That(c.Talking, Is.True, "set 0x12 is a component");
        var buttons = h.Get(Script(h), "m_buttons");
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")),
            Is.EqualTo(GameTables.Shared(Packs(), "en").Common(0x66a).Split('|')[0]), "s_resolve_panelty_accept (0x66a)");
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Is.EqualTo(sends ? 1 : 0));
        Assert.That(sounds, Is.EqualTo(sends ? new[] { "PC_cure_deadPanelty" } : System.Array.Empty<string>()));
        Assert.That(notices, Is.EqualTo(notice == 0 ? System.Array.Empty<int>() : new[] { notice }));
        Assert.That(next, Is.EqualTo(-1), "no NpcTalk mode 2: the talk resets");
        Assert.That(resets, Is.EqualTo(1));
        Assert.That(c.Talking, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The lua calcResolvePaneltyPrice: floor(2.7296 lv^2 - 12.841 lv + 262.03 + 0.5), x1.1 on shadow 1, nothing (0)
    /// for another shadow value.</summary>
    [Test]
    public void TheResolvePenaltyPriceIsTheLuaFormula()
    {
        Assert.That(TalkCinematicController.ResolvePenaltyPrice(1, 0), Is.EqualTo(252));      // 251.9186
        Assert.That(TalkCinematicController.ResolvePenaltyPrice(50, 0), Is.EqualTo(6444));    // 6443.98
        Assert.That(TalkCinematicController.ResolvePenaltyPrice(50, 1), Is.EqualTo(7088));    // 7088.378
        Assert.That(TalkCinematicController.ResolvePenaltyPrice(50, 2), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void AnUnrequireGroupQuestAsksBeforeTheAccept()
    {
        foreach (int answer in new[] { 0, 1 })
        {
            MessageBoxData box = null;
            var (h, c, p, rt) = Load(new() { Script = "Will you help me?", QuestId = Quest }, 6, x =>
            {
                x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
                x.HasUnrequireGroup = q => q == Quest;
                x.ShowBox = d => box = d;
            });
            bool accepted = false, ended = false; int next = -1;
            c.SendQuestAccept += (q, n) => accepted = true;
            c.SendEnd += () => ended = true;
            c.SendNext += i => next = i;
            c.Key(TalkCinematicController.TalkKey.Next);
            Assert.That(box, Is.Not.Null, "s_alliance_quest_unreq_group_warn");
            Assert.That((box.Type, accepted, next), Is.EqualTo((1, false, -1)), "nothing is sent before the answer");
            box.InvokeCallback(answer, null);
            if (answer == 0) Assert.That((accepted, next, ended), Is.EqualTo((true, 0, false)), "OK: SendQuestAccept");
            else Assert.That((accepted, ended), Is.EqualTo((false, true)), "cancel: SendNpcTalkMode0");
            Assert.That(rt.Errors, Is.Empty);
        }
    }

    /// <summary>The box stays open when the talk ends behind it: its answer then accepts nothing and ends nothing.</summary>
    [Test]
    [GameData]
    public void AnAnswerAfterTheTalkEndedAcceptsNothing()
    {
        foreach (bool byServer in new[] { true, false })
            foreach (int answer in new[] { 0, 1 })
            {
                MessageBoxData box = null;
                var (h, c, p, rt) = Load(new() { Script = "Will you help me?", QuestId = Quest }, 6, x =>
                {
                    x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
                    x.HasUnrequireGroup = q => q == Quest;
                    x.ShowBox = d => box = d;
                });
                c.Key(TalkCinematicController.TalkKey.Next);
                if (byServer) c.OnServerEnd(); else c.EndTalk();
                var sent = new List<string>();
                c.SendQuestAccept += (q, n) => sent.Add("accept");
                c.SendEnd += () => sent.Add("end");
                c.SendNext += i => sent.Add("next");
                box.InvokeCallback(answer, null);
                Assert.That(sent, Is.Empty, $"by the server {byServer}, answer {answer}");
            }
    }

    [Test]
    [GameData]
    public void AnActiveQuestIsNotAcceptedAgain()
    {
        var (h, c, p, _) = Load(new() { Script = "Will you help me?", QuestId = Quest }, 6, x => x.IsQuestActive = q => q == Quest);
        bool sent = false;
        c.SendQuestAccept += (q, n) => sent = true;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Is.False, "IsQuestActive: the accept does nothing");
    }

    [Test]
    [GameData]
    public void TheQuestTalkReadsItsScriptsAndTheirText()
    {
        var qs = new Ms2.Formats.World.QuestScriptTable(Packs(), (e, c, k) => FeatureElements.Collect(Packs(), e, c, k));
        Assert.That(qs.ScriptIds(Quest), Is.EqualTo(new[] { 100, 200, 300 }), "script/quest/questscript*.xml");
        var complete = qs.Find(Quest, 300);
        Assert.That(complete.Contents, Has.Count.EqualTo(1));
        Assert.That(complete.Contents[0].QuestId, Is.EqualTo(Quest), "FUN_140859160 :595: the page carries the quest id");
        // $script:0831180104000004$ is in string/en/scriptquest_*.xml, the text of the capture's complete page
        var npcs = new Ms2.Formats.World.NpcScriptTable(Packs(), new Ms2.Formats.World.GameStrings(Packs(), "en"));
        Assert.That(npcs.Resolve(complete.Contents[0].Text, "Solo"),
                    DataSets.Name == "cms2" ? Does.Contain("Solo") : Does.StartWith("Solo, you completed your job advancement! Congratulations!"));
    }

    [Test]
    [GameData]
    public void TheCompleteRewardKeepsTheItemsOfThePlayersJobAndAddsTheGuildCoins()
    {
        // 20000767 is recommended for job group 10, 20000768 for 20 (itemdata/200.xml); the player is a 20
        var (h, c, p, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? new() { Exp = 1, GuildCoin = 3, ChoiceRewards = { (20000767, 1, 1), (20000768, 1, 2) } } : null;
        }, jobGroup: 20);
        Assert.That(c.Model.ItemSlots["TalkCinematic_0"].Item.ItemId, Is.EqualTo(20000768), "FUN_140748050: the job group's item only");
        Assert.That(c.Model.ItemSlots["TalkCinematic_0"].Item.Count, Is.EqualTo(2u));
        Assert.That(c.Model.ItemSlots["TalkCinematic_1"].Item.ItemId, Is.EqualTo(TalkCinematicController.GuildCoinItem), ":697 the guild coin item");
        Assert.That(c.Model.ItemSlots["TalkCinematic_1"].Item.Count, Is.EqualTo(3u));
        Assert.That(c.Model.ItemSlots.ContainsKey("TalkCinematic_2"), Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The first rows of a global quest are everybody's: only the job rows after them ask for the job (GMS2 @0x1408fc490).</summary>
    [Test]
    [GameData]
    public void TheCompleteRewardAsksForTheJobOnlyInTheJobRows()
    {
        var (h, c, p, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? new() { ForEveryone = 1, ChoiceRewards = { (20000767, 1, 1), (20000767, 1, 2), (20000768, 1, 3) } } : null;
        }, jobGroup: 20);
        Assert.That(c.Model.ItemSlots["TalkCinematic_0"].Item.ItemId, Is.EqualTo(20000767), "for job 10, given to everybody");
        Assert.That(c.Model.ItemSlots["TalkCinematic_1"].Item.ItemId, Is.EqualTo(20000768));
        Assert.That(c.Model.ItemSlots.ContainsKey("TalkCinematic_2"), Is.False);
    }

    /// <summary>A reward the files have no row for (two quests of the Chinese files) is on the page like any other.</summary>
    [Test]
    [GameData]
    public void TheCompletePageShowsARewardWithoutData()
    {
        const int NoRow = 20109999;
        var (h, c, p, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? new() { ChoiceRewards = { (NoRow, 1, 3) } } : null;
        });
        Assert.That(c.Model.ItemSlots.TryGetValue("TalkCinematic_0", out var slot), Is.True);
        Assert.That((slot.Item.ItemId, slot.Item.Count), Is.EqualTo((NoRow, 3u)));
    }

    [Test]
    [GameData]
    public void TheCompletePageShowsTheQuestRewardAndCompletes()
    {
        var (h, c, p, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? NewPathReward() : null;
        });
        var buttons = h.Get(Script(h), "m_buttons");
        Assert.That(Rt.ToString(h.Get(h.Get(buttons, "m_next"), "label")), Does.StartWith(Label("Complete", "s_quest_talk_complete")), "s_quest_talk_complete (0x5d4)");
        Assert.That(c.Model.ItemSlots.ContainsKey("TalkCinematic_0"), Is.True, "FillRewardItems: slot <type name>_0 for the first item");
        Assert.That(c.Model.ItemSlots["TalkCinematic_0"].Item.Count, Is.EqualTo(10u));
        var item1 = h.FindNamed("m_rewardItem1");
        Assert.That(item1, Is.Not.Null, "appendReward adds talk_movie_reward");
        Assert.That(Rt.ToBoolean(h.Get(item1, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(h.FindNamed("m_rewardItem2"), "visible")), Is.False);
        var exp = h.FindNamed("tfExp"); var meso = h.FindNamed("tfMeso");
        TestContext.WriteLine($"exp [{(exp == null ? "-" : Rt.ToString(h.Get(exp, "text")))}] meso [{(meso == null ? "-" : Rt.ToString(h.Get(meso, "text")))}]");
        if (exp != null) Assert.That(Rt.ToString(h.Get(exp, "text")), Does.Contain("450"));
        if (meso != null) Assert.That(Rt.ToString(h.Get(meso, "text")), Does.Contain("1,000"));
        var done = new List<(int, int, int)>();
        c.SendQuestComplete += (q, n, ch) => done.Add((q, n, ch));
        TestContext.WriteLine($"typed: {c.IsTalkComplete}");
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();      // the reward panel comes in after the typing
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(done, Is.EqualTo(new[] { (Quest, Guard, 0) }), "Quest mode 4 (quest, npc, choice 0)");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The next key during a reward page's reveal (talk_movie_reward plays about a second before playButton) runs the
    /// reveal to its end: every reward item is in, the talk is complete, and nothing is sent; the next press completes the
    /// quest.</summary>
    [Test]
    [GameData]
    public void TheNextKeySkipsTheRewardReveal()
    {
        var (h, c, p, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? NewPathReward() : null;
        });
        var done = new List<(int, int, int)>();
        c.SendQuestComplete += (q, n, ch) => done.Add((q, n, ch));
        var reward = (AsMovieClip)h.Get(h.FindNamed("m_rewardItem1"), "parent");
        Assert.That(c.IsTalkComplete, Is.False, "the reveal is playing");
        Assert.That(reward.isPlaying, Is.True);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.IsTalkComplete, Is.True, "the reveal ran to playButton");
        Assert.That(reward.currentFrame, Is.EqualTo(59), "it stops where the movie stops it");
        Assert.That(Rt.ToNumber(h.Get(h.FindNamed("m_rewardItem1"), "alpha")), Is.EqualTo(1), "frame 19's script ran");
        Assert.That(done, Is.Empty, "the skip press sends nothing");
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(done, Is.EqualTo(new[] { (Quest, Guard, 0) }), "the next press completes");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Flag 0x20: the pick talk's own choices stand first (cinematiccomponent.cpp:861-880), so the server's index counts them.</summary>
    [Test]
    [GameData]
    public void ThePickTalksChoicesStandBeforeTheQuestsAndTheTalk()
    {
        var (h, c, p, rt) = Load(new() { Script = "Hello there." }, 5, x =>
        {
            x.Flags = 2 | 4 | 8 | 0x20;
            x.QuestIds.Add(Quest);
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestStateString = q => 0x5d9;
        }, pick: () => new[] { "First pick", "Second pick" });
        Assert.That(c.ShownChoices, Has.Count.EqualTo(4));
        Assert.That(c.ShownChoices[0], Does.Contain("First pick"));
        Assert.That(c.ShownChoices[1], Does.Contain("Second pick"));
        Assert.That(c.ShownChoices[2], Does.Contain("A New Path"));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheSelectListsTheQuestsThenTheTalk()
    {
        var (h, c, p, rt) = Load(new() { Script = "Hello there." }, 5, x =>
        {
            x.Flags = 2 | 4 | 8;
            x.QuestIds.Add(Quest);
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestStateString = q => 0x5d9;
        });
        var d0 = h.FindNamed("distractor0"); var d1 = h.FindNamed("distractor1");
        Assert.That(d0, Is.Not.Null); Assert.That(d1, Is.Not.Null);
        string t0 = Rt.ToString(h.Get(d0, "label")), t1 = Rt.ToString(h.Get(d1, "label"));
        TestContext.WriteLine($"choices: [{t0}] [{t1}]");
        Assert.That(t0, Does.Contain("A New Path"), "s_quest_distactor_quest_name with the quest's name");
        Assert.That(t1, Is.Not.Empty, "the talk choice (s_action_talk_normal_cinematic)");
        int picked = -1;
        c.SendNext += i => picked = i;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picked, Is.EqualTo(0), "Next picks the focused choice: the quest");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheSelectListsTheJobChoiceBeforeTheTalk()
    {
        var (h, c, p, rt) = Load(new() { Script = "Hello there." }, 5, x => x.Flags = 1 | 2 | 8);
        var d0 = h.FindNamed("distractor0"); var d1 = h.FindNamed("distractor1");
        Assert.That(d0, Is.Not.Null, "the job choice is the first entry");
        Assert.That(d1, Is.Not.Null, "the talk choice follows it");
        string t0 = Rt.ToString(h.Get(d0, "label")), t1 = Rt.ToString(h.Get(d1, "label"));
        TestContext.WriteLine($"choices: [{t0}] [{t1}]");
        Assert.That(t0, Is.Not.Empty);
        // both texts are the same word in the Chinese string table
        if (DataSets.Name != "cms2") Assert.That(t0, Is.Not.EqualTo(t1), "the npc's action name or common 0x62d, not the talk text");
        int picked = -1;
        c.SendNext += i => picked = i;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picked, Is.EqualTo(0), "Next picks the focused choice: the job");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// ShowCurrentPage (uitalkcinematic.cpp:1636-1663) with no script: CNpc::OpenTalkUi, then FUN_141b1b8b0 (:477) only hides
    /// the window. No NpcTalk 0 goes out and ResetTalk does not run (no end sound): the talk ui's close ends the talk.
    /// </summary>
    [Test]
    [GameData]
    public void AHideForTheTalkUiSendsNoEndAndTheMovieStillCloses()
    {
        var (h, c, p, rt) = Load(new() { Script = "Hello there." }, 5, x => x.Flags = 1 | 2 | 8);
        bool sent = false, reset = false, closed = false;
        c.SendEnd += () => sent = true;
        c.TalkReset += () => reset = true;
        c.CloseComplete += () => closed = true;
        c.HideForTalkUi();
        Assert.That(c.Talking, Is.False);
        Assert.That(sent, Is.False, "the talk goes on until the talk ui closes");
        Assert.That(reset, Is.False, "ResetTalk (the end sound) waits for the talk's end");
        c.Key(TalkCinematicController.TalkKey.End);
        Assert.That(sent, Is.False, "Esc on the hiding window sends nothing");
        for (int i = 0; i < 40 && !closed; i++) p.Tick();
        Assert.That(closed, Is.True, "the hide timeline ends with onCloseComplete, which tears the window down");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ATalkRewardShowsOnAnOpenTalkRewardPageOnce()
    {
        var (h, c, p, rt) = Load(new() { Script = "Here you go.", OpenTalkReward = true }, 4, x => x.OnRewardMeso(500));
        Assert.That(h.FindNamed("m_rewardItem1"), Is.Not.Null, "FillTalkReward put a reward on the page");
        Assert.That(c.Reward.Meso, Is.EqualTo(0), "and cleared the reward data (FUN_141b1dbd0)");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The server's reward items (mode 3 sub 5, OnRewardItems :1250) reach the page's reward block with their amount and, but for
    /// a currency, the reward notify's toast; a meso item counts as meso.</summary>
    [Test]
    [GameData]
    public void TheRewardItemsOfAPacketShowInTheRewardBlockAndTheToast()
    {
        var toasts = new List<(int, int)>();
        var (h, c, p, rt) = Load(new() { Script = "Here you go.", OpenTalkReward = true }, 4, x =>
        {
            x.RewardItemNotify = (id, g) => toasts.Add((id, g));
            x.OnRewardItems(new[] { (20000451, 1, 2), (90000001, 1, 500), (90000004, 1, 7) }, GameTables.Shared(Packs(), "en").Items);
        });
        Assert.That(h.FindNamed("m_rewardItem1"), Is.Not.Null, "FillTalkReward put the item on the page");
        Assert.That(toasts.Select(t => t.Item1), Is.EqualTo(new[] { 20000451 }), "only the non-currency item gets a toast");
        Assert.That(c.Model.ItemSlots.Keys, Has.Some.StartsWith("TalkCinematic_"), "the item has its slot");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>FillTalkReward's affinity line (cinematiccomponent.cpp:382-399): the talking maid's gain, with the maid's level after a
    /// jackpot; an npc that is no maid has an empty line.</summary>
    [Test]
    [GameData]
    public void AMaidsRewardPageHasItsAffinityLine([Values(0, 1, 2)] int maidCase)
    {
        var maid = new Ms2.Net.Packets.MaidRecord(0, 0, 77, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, Array.Empty<int>(), Ms2.Net.Packets.MaidProfile.Empty);
        var (_, c, p, rt) = Load(new() { Script = "Here you go.", OpenTalkReward = true }, 4, x =>
        {
            if (maidCase != 0) x.TalkMaid = () => maid;
            x.Rewards.OnRewardAffinity(35, maidCase == 2);
        });
        var t = GameTables.Shared(Packs(), "en");
        string gain = Ms2.Quest.ClientFormat.Format(t.Common("s_manufacture_cinematic_affinity"), 35);
        string level = Ms2.Quest.ClientFormat.Format(t.Common("s_manufacture_cinematic_affinity_grade_up"), 6);
        Assert.That((gain, level), Is.Not.EqualTo(("", "")));
        Assert.That(c.AffinityLine(35, maidCase == 2), Is.EqualTo(maidCase switch { 0 => "", 1 => gain, _ => gain + " " + level }));
        Assert.That(TooltipTests.TextFields(p.Stage).Any(f => f.Text?.Contains(gain) == true), Is.EqualTo(maidCase != 0), "the page shows it");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheRewardItemsOfAPacketKeepAmountMesoAndOrder()
    {
        var toasts = new List<int>();
        var (_, c, _, _) = Load(new() { Script = "Page one." }, 4, x => x.RewardItemNotify = (id, g) => toasts.Add(id));
        c.OnRewardItems(new[] { (20000451, 1, 2), (90000001, 1, 500), (90000004, 1, 7), (20000451, 1, 3) }, GameTables.Shared(Packs(), "en").Items);
        Assert.That(c.Reward.Items.Select(i => (i.ItemId, (int)i.Count)), Is.EqualTo(new[] { (20000451, 2), (90000004, 7), (20000451, 3) }));
        Assert.That(c.Reward.Meso, Is.EqualTo(500), "a meso item adds to the meso");
        Assert.That(toasts, Is.EqualTo(new[] { 20000451, 20000451 }));
    }

    /// <summary>A server page past the script's end shows nothing, but the request is answered (FUN_141b204d0 :1561 clears m_nPending):
    /// the progress page's Next (which has no once-per-page flag) sends again instead of staying dead.</summary>
    [Test]
    [GameData]
    public void APagePastTheScriptEndClearsThePendingRequest()
    {
        var (_, c, _, rt) = Load(new() { Script = "Not done yet?", QuestId = Quest }, 8, x => x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null);
        int sends = 0;
        c.SendNext += _ => sends++;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sends, Is.EqualTo(1), "one request until the answer");
        c.OnServerPagePastEnd();
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sends, Is.EqualTo(2), "the answer cleared the pending request");
        Assert.That(rt.Errors, Is.Empty);
    }

    // ---- the remaining page components (uitalkcinematic.cpp:700-722, cinematiccomponent.cpp) ----

    static string ButtonLabel(UiHost h, string slot) => Rt.ToString(h.Get(h.Get(h.Get(Script(h), "m_buttons"), slot), "label"));

    /// <summary>Button set 1 is CEmptyCinematicComponent (:722): every message is swallowed (cinematiccomponent.cpp:1253), so neither the next
    /// key nor Esc sends anything and the talk stays open; the page has no button.</summary>
    [Test]
    [GameData]
    public void AnEmptyPageSwallowsEveryKey()
    {
        var (_, c, _, rt) = Load(new() { Script = "..." }, 1);
        int sends = 0; bool ended = false;
        c.SendNext += _ => sends++;
        c.SendEnd += () => ended = true;
        Assert.That(c.Talking, Is.True, "set 1 is a component, not the unknown-set end");
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.End);
        Assert.That(sends, Is.EqualTo(0));
        Assert.That(ended, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 10 is CSelectableBeautyCinematicComponent (:714), which forwards its list and its pick to the distractor class
    /// (cinematiccomponent.cpp:769-773): the three choices show and the focused one is sent with mode 2.</summary>
    [Test]
    [GameData]
    public void ASelectableBeautyPageListsAndPicksLikeTheDistractorPage()
    {
        var (h, c, _, rt) = Load(Choices(), 10);
        int picked = -1;
        c.SendNext += i => picked = i;
        Assert.That(c.Talking, Is.True);
        Assert.That(Rt.ToString(h.Get(h.FindNamed("distractor2"), "label")), Is.EqualTo("Hey there. I'm new in town."));
        c.Key(TalkCinematicController.TalkKey.Down);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picked, Is.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 19 is CCustomSelectableDistractorCinematicComponent (:711): the list of the distractor page, but a pick sends
    /// NpcTalk mode 0xB with the talk npc and the choice (cinematiccomponent.cpp:752-759) and no mode 2.</summary>
    [Test]
    [GameData]
    public void ACustomSelectablePageSendsTheCustomPick()
    {
        var (h, c, _, rt) = Load(Choices(), 19);
        var picks = new List<int>(); int next = -1;
        c.SendCustomSelect += picks.Add;
        c.SendNext += i => next = i;
        Assert.That(Rt.ToString(h.Get(h.FindNamed("distractor1"), "label")), Is.EqualTo("What happened to the empress's celebration?"));
        c.Key(TalkCinematicController.TalkKey.Down);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(picks, Is.EqualTo(new[] { 1 }));
        Assert.That(next, Is.EqualTo(-1), "no mode 2");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 17 is CRouletteSkipCinematicComponent (:721): CClose with the 0x66d button (cinematiccomponent.cpp:1241-1245).</summary>
    [Test]
    [GameData]
    public void ARouletteSkipPageClosesLikeAClosePageWithItsOwnButton()
    {
        var (h, c, _, rt) = Load(new() { Script = "Skip the spin?" }, 17);
        int next = -1;
        c.SendNext += i => next = i;
        Assert.That(c.Talking, Is.True);
        string skip = GameTables.Shared(Packs(), "en").Common("s_roulette_talk_skip");
        Assert.That(skip, Is.Not.Empty);
        Assert.That(ButtonLabel(h, "m_next"), Is.EqualTo(skip.Split('|')[0]));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(next, Is.EqualTo(0), "CClose::vfunc_2: mode 2 with 0");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 16 is CRouletteCinematicComponent (:720): the 0x66c button; a next with the roulette dialog up sends the spin request and
    /// then mode 2, once per page; without the dialog nothing goes (cinematiccomponent.cpp:1210-1220).</summary>
    [Test]
    [GameData]
    public void ARoulettePageSendsTheSpinRequestOnceWhileTheDialogIsUp()
    {
        bool open = false;
        var (h, c, _, rt) = Load(new() { Script = "Spin the wheel?" }, 16, x => x.RouletteDialogOpen = () => open);
        int next = -1, spins = 0; bool ended = false;
        c.SendNext += i => next = i;
        c.SendBonusSpin += () => spins++;
        c.SendEnd += () => ended = true;
        Assert.That(c.Talking, Is.True, "set 16 is a component, not the unknown-set end");
        string accept = GameTables.Shared(Packs(), "en").Common("s_roulette_accept");
        Assert.That(accept, Is.Not.Empty);
        Assert.That(ButtonLabel(h, "m_next"), Is.EqualTo(accept.Split('|')[0]));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That((spins, next), Is.EqualTo((0, -1)), "no dialog, nothing sent");
        open = true;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(spins, Is.EqualTo(1), "BonusGame 2 once (m_nSent)");
        Assert.That(next, Is.EqualTo(0), "then NpcTalk mode 2 with 0");
        Assert.That(ended, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 15 is CSellUGCMapCinematicComponent (:719): the 0x66b button; a next with a home toggles the sell dialog, without
    /// one shows the 0x6bf notice, and mode 2 follows in both cases (cinematiccomponent.cpp:1180-1195).</summary>
    [Test]
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void ASellUgcMapPageOpensTheDialogOrNoticesNoHome(bool noHome)
    {
        var (h, c, _, rt) = Load(new() { Script = "Selling a map?" }, 15, x => x.HasNoHome = () => noHome);
        int next = -1, dialogs = 0; var notices = new List<int>();
        c.SendNext += i => next = i;
        c.ToggleSellUgcMapDialog += () => dialogs++;
        c.SystemNotice += notices.Add;
        Assert.That(c.Talking, Is.True);
        string accept = GameTables.Shared(Packs(), "en").Common("s_sell_ugc_map_accept");
        Assert.That(accept, Is.Not.Empty);
        Assert.That(ButtonLabel(h, "m_next"), Is.EqualTo(accept.Split('|')[0]));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(dialogs, Is.EqualTo(noHome ? 0 : 1));
        Assert.That(notices, Is.EqualTo(noHome ? new[] { 0x6bf } : System.Array.Empty<int>()));
        Assert.That(next, Is.EqualTo(0));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 2 is CStopCinematicComponent (uitalkcinematic.cpp:709): the page stays up with the 0x958 button, and the next
    /// does what the base does and nothing more (cinematiccomponent.cpp:1265-1270). Before, an unported set ended the talk.</summary>
    [GameData]
    [Test]
    public void AStopPageStaysUpWithItsButtonAndSendsNothingOnNext()
    {
        var (h, c, _, rt) = Load(new() { Script = "Hold on." }, 2);
        var sent = new List<int>();
        c.SendNext += sent.Add;
        Assert.That(c.Talking, Is.True, "the unported set ended the talk at once");
        string label = GameTables.Shared(Packs(), "en").Common("s_itemenchant_cinematic_btn");
        Assert.That(label, Is.Not.Empty);
        // the movie puts the 0x958 text ("Quit:ESC", an end button) in its m_end slot
        Assert.That(ButtonLabel(h, "m_end"), Is.EqualTo(label.Split('|')[0]));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Is.Empty);
        Assert.That(c.Talking, Is.True);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Button set 12 is CUgcSignCinematicComponent (:715, :1017-1052): the 0x5d3 button; a next sends mode 2 and then, with
    /// the plot known to the field, RequestCube 5 for the plot's owner, else 2 (a player with no home adds a random 0 to 2).</summary>
    [GameData]
    [TestCase(false, 7L, false, "5/7/0")]
    [TestCase(false, 9L, false, "2/7/0")]
    [TestCase(false, 9L, true, "2/7/2")]
    [TestCase(true, 9L, false, "")]
    [TestCase(false, 7L, null, "5/7/0")]
    public void AnUgcSignNextSendsModeTwoThenTheOwnerOrPurchaseRequest(bool unknownPlot, long owner, bool? noHome, string expect)
    {
        var (h, c, _, rt) = Load(new() { Script = "A plot." }, 12, x =>
        {
            x.UgcSignPlot = () => 7;
            x.UgcSignPlotKnown = plot => !unknownPlot && plot == 7;
            x.UgcSignPlotOwner = _ => owner;
            x.OwnAccount = () => 7;
            x.HasNoHome = () => noHome == true;
            x.UgcSignRandom = () => 2;
        });
        var sent = new List<int>(); var cube = new List<string>();
        c.SendNext += sent.Add;
        c.SendUgcSign += (sub, plot, value) => cube.Add($"{sub}/{plot}/{value}");
        Assert.That(c.Talking, Is.True);
        string accept = GameTables.Shared(Packs(), "en").Common("s_quest_talk_accept");
        Assert.That(ButtonLabel(h, "m_next"), Is.EqualTo(accept.Split('|')[0]));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Is.EqualTo(new[] { 0 }), "SendNpcTalkMode2(0) first");
        Assert.That(string.Join(",", cube), Is.EqualTo(expect));
        Assert.That(rt.Errors, Is.Empty);
    }

    // ---- the dialog's UI sounds (cinematiccomponent.cpp:45-47, uitalkcinematic.cpp:504) ----

    const string NextKey = "cinematic_nextkey", GetItem = "cinematic_getItem";

    /// <summary>CNextCinematicComponent::vfunc_2 (:437-448): a next plays s_nextKey, once per page.</summary>
    [GameData]
    [Test]
    public void ANextOnAPlainPagePlaysTheNextKeySound()
    {
        var (_, c, _, rt) = Load(new() { Script = "Page one." }, 4);
        var sounds = new List<string>();
        c.PlaySystemSound += sounds.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, Is.EqualTo(new[] { NextKey }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>:443-444: with a talk reward on the page, s_getItem follows s_nextKey.</summary>
    [GameData]
    [Test]
    public void ANextOnARewardPagePlaysTheGetItemSoundAfterTheNextKey()
    {
        var (_, c, p, rt) = Load(new() { Script = "Here you go.", OpenTalkReward = true }, 4, x => x.OnRewardMeso(500));
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();      // the reward panel comes in after the typing
        var sounds = new List<string>();
        c.PlaySystemSound += sounds.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, Is.EqualTo(new[] { NextKey, GetItem }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>CCloseCinematicComponent::vfunc_2 (:466-478): Close plays s_getItem only with a reward, never s_nextKey.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void CloseOnTheLastPagePlaysOnlyTheGetItemSoundAndOnlyWithAReward(bool withReward)
    {
        var (_, c, p, rt) = Load(new() { Script = "The last page.", OpenTalkReward = withReward }, 3, x => { if (withReward) x.OnRewardMeso(500); });
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();
        var sounds = new List<string>();
        c.PlaySystemSound += sounds.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, withReward ? Is.EqualTo(new[] { GetItem }) : Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>CDistractorCinematicComponent::vfunc_2 (:497-507): choosing a choice plays s_nextKey, for the choice list (set 9)
    /// and the pick talk (set 5).</summary>
    [GameData]
    [TestCase(9)]
    [TestCase(5)]
    public void ChoosingAChoicePlaysTheNextKeySound(int set)
    {
        var (_, c, _, rt) = Load(Choices(), set);
        var sounds = new List<string>();
        c.PlaySystemSound += sounds.Add;
        c.Key(TalkCinematicController.TalkKey.Down);
        Assert.That(sounds, Is.Empty, "moving the focus is silent (CCinematicComponent::vfunc_2 :275-290)");
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, Is.EqualTo(new[] { NextKey }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>UITalkCinematic::SkipTalk (uitalkcinematic.cpp:497-506): a next while the page still types skips the typing and plays
    /// s_nextKey; the page is not advanced.</summary>
    [GameData]
    [Test]
    public void SkippingTheTypingPlaysTheNextKeySoundWithoutAdvancing()
    {
        // the complete page's reward panel comes in after the typing, so the page is still typing right after the load
        var (_, c, _, rt) = Load(new() { Script = "Well done.", QuestId = Quest }, 7, x =>
        {
            x.QuestOf = q => q == Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == Quest ? NewPathReward() : null;
        });
        Assert.That(c.IsTalkComplete, Is.False);
        var sounds = new List<string>(); int done = 0;
        c.PlaySystemSound += sounds.Add;
        c.SendQuestComplete += (_, _, _) => done++;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, Is.EqualTo(new[] { NextKey }));
        Assert.That(done, Is.EqualTo(0), "the skip does not complete the quest");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The quest components (:533, :604, :630) and the focus keys play nothing of their own.</summary>
    [GameData]
    [Test]
    public void TheQuestPagesPlayNoSoundOfTheirOwn()
    {
        var (_, c, _, rt) = Load(new() { Script = "Will you help me?", QuestId = Quest }, 6);
        var sounds = new List<string>();
        c.PlaySystemSound += sounds.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sounds, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    // ---- the talk voice: one page's voice at a time (TalkVoice; a deliberate departure from uitalkcinematic.cpp:356, which never stops it) ----

    /// <summary>A recording voice sink: "start N voice" / "stop N", in order.</summary>
    sealed class VoiceLog
    {
        public readonly List<string> Events = new();
        int next;
        public int Start(string voice) { Events.Add($"start {++next} {voice}"); return next; }
        public void Stop(int id) => Events.Add($"stop {id}");
    }

    static (UiHost, TalkCinematicController, Player, Runtime, VoiceLog) LoadVoiced(string voice, int buttons)
    {
        var log = new VoiceLog();
        TalkVoice tv = null;
        var (h, c, p, rt) = Load(new() { Script = "Page one.", Voice = voice }, buttons, x => tv = new TalkVoice(x, log.Start, log.Stop));
        GC.KeepAlive(tv);
        return (h, c, p, rt, log);
    }

    [GameData]
    [Test]
    public void TheTalkVoiceStartsWithItsPageAndStopsWhenTheNextPageStartsItsOwn()
    {
        var (_, c, p, rt, log) = LoadVoiced("voice_one", 4);
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one" }));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.OnServerPage(new() { Script = "Page two.", Voice = "voice_two" }, 4), Is.True);
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1", "start 2 voice_two" }),
            "the old voice stops before the new page's voice starts: one voice at a time");
        Assert.That(rt.Errors, Is.Empty);
    }

    [GameData]
    [Test]
    public void AServerPageWithItsOwnVoiceStopsTheOldVoiceFirstWithoutAPress()
    {
        var (_, c, _, rt, log) = LoadVoiced("voice_one", 4);
        Assert.That(c.OnServerPage(new() { Script = "Page two.", Voice = "voice_two" }, 4), Is.True);
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1", "start 2 voice_two" }),
            "the page start stops the old voice before the page's own voice starts, and leaves the new one playing");
        Assert.That(rt.Errors, Is.Empty);
    }

    [GameData]
    [Test]
    public void ThePressStopsTheVoiceAtOnceNotWhenTheAnswerComes()
    {
        var (_, c, _, _, log) = LoadVoiced("voice_one", 4);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1" }));
    }

    [GameData]
    [Test]
    public void APageWithoutAVoiceStillStopsThePreviousVoice()
    {
        var (_, c, _, _, log) = LoadVoiced("voice_one", 4);
        Assert.That(c.OnServerPage(new() { Script = "Page two." }, 3), Is.True);
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1" }));
    }

    [GameData]
    [Test]
    public void TheTalkEndStopsTheVoice()
    {
        var (_, c, p, _, log) = LoadVoiced("voice_one", 3);
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();
        c.OnServerEnd();
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1" }), "the server's close (mode 0)");
    }

    [GameData]
    [Test]
    public void ClosingTheTalkStopsTheVoice()
    {
        var (_, c, p, _, log) = LoadVoiced("voice_one", 3);
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();
        c.EndTalk();
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_one", "stop 1" }), "the player's close (SendNpcTalkMode0)");
    }

    [GameData]
    [Test]
    public void ThePageAndAContentVoiceOfOnePageDoNotCutEachOther()
    {
        var (_, c, _, _, log) = LoadVoiced("voice_page", 4);
        // the client plays a content voice (uitalkcinematic.cpp:461/:467) on the same page, after the page's voice
        var play = (Action<string>)typeof(TalkCinematicController).GetField("PlayVoice", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(c);
        play("voice_content");
        Assert.That(log.Events, Is.EqualTo(new[] { "start 1 voice_page", "start 2 voice_content" }));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(log.Events.Skip(2), Is.EqualTo(new[] { "stop 1", "stop 2" }), "both stop together when the player moves on");
    }

    [Test]
    public void AVoiceThatDoesNotPlayIsNotStopped()
    {
        var c = new TalkCinematicController();
        var stopped = new List<int>();
        var tv = new TalkVoice(c, _ => 0, stopped.Add);
        var play = (Action<string>)typeof(TalkCinematicController).GetField("PlayVoice", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(c);
        play("voice_one");
        tv.StopAll();
        Assert.That(tv.Count, Is.EqualTo(0));
        Assert.That(stopped, Is.Empty);
    }

    /// <summary>The server's NpcTalk mode 4 (ModifyScript, uitalkcinematic.cpp:326-362): the packet's illust name replaces the page's
    /// illust, on the left and speaking.</summary>
    [Test]
    [GameData]
    public void ModifyScriptWithAnIllustNameReplacesThePageIllust()
    {
        var (h, c, p, rt) = Load(Choices(), 9, setup: x => x.FileExists = f => f.EndsWith("guard_normal.dds") || f.EndsWith("maid_smile.dds"));
        Assert.That(c.ModifyScript("Another line.", null, "maid_smile"), Is.True);
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(Rt.ToString(h.Get(h.FindNamed("m_lNpc"), "illust")), Does.EndWith("maid_smile.dds"));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// UITalkManager::ReloadScript (uitalkcinematic.cpp:983-1002, :1570-1575): tearing down a hidden/pending-teardown talk
    /// window before reopening must keep the newly found script and special npc override (unloading the dialog via vfunc_3
    /// does not clear UITalkManager::m_spScript or m_nSpecialNpc).
    /// </summary>
    [Test]
    public void ReloadScriptOverHiddenWindowPreservesScriptAndSpecialNpcAcrossTeardown()
    {
        string script = "reloaded_script";
        int specialNpc = 11000042;
        bool toreDown = false;
        string openedScript = null;
        int openedSpecial = 0;

        var action = TalkReload.Apply(
            ref script, ref specialNpc, page: 0, pageCount: 1,
            hasWindow: true, loaded: true, talking: false,
            updateInPlace: () => Assert.Fail("hidden window must teardown and reopen"),
            teardown: () => { toreDown = true; script = null; specialNpc = 0; },
            open: () => { openedScript = script.ToUpperInvariant(); openedSpecial = specialNpc; });

        Assert.That(action, Is.EqualTo(TalkReloadAction.TeardownAndOpen));
        Assert.That(toreDown, Is.True);
        Assert.That(openedScript, Is.EqualTo("RELOADED_SCRIPT"));
        Assert.That(openedSpecial, Is.EqualTo(11000042));
        Assert.That(script, Is.EqualTo("reloaded_script"));
        Assert.That(specialNpc, Is.EqualTo(11000042));
    }

    /// <summary>
    /// UITalkManager::ReloadScript (@0x141b20700, uitalkcinematic.cpp:983-1002, :1570-1575; gfxsceneservice.cpp:125-143):
    /// covers all five reload transitions (null script -> Ignore with no end sent, page past end -> Ignore, open+loaded+talking
    /// -> UpdateInPlace, hidden/unloaded window -> TeardownAndOpen, no window -> Open).
    /// </summary>
    [Test]
    public void ReloadScriptDecidesEveryWindowState()
    {
        // 1. Null script: Ignore (never opens, never tears down, never sends NpcTalk 0)
        string missing = null;
        int special = 5;
        int updates = 0, teardowns = 0, opens = 0;
        var aNull = TalkReload.Apply(ref missing, ref special, 0, 1, hasWindow: true, loaded: true, talking: true,
            () => updates++, () => teardowns++, () => opens++);
        Assert.That(aNull, Is.EqualTo(TalkReloadAction.Ignore));
        Assert.That((updates, teardowns, opens), Is.EqualTo((0, 0, 0)), "missing script does nothing and never closes talk");

        // 2. Page past script end (or negative): Ignore
        string s = "script";
        Assert.That(TalkReload.Apply(ref s, ref special, 2, 2, hasWindow: false, loaded: false, talking: false,
            () => updates++, () => teardowns++, () => opens++), Is.EqualTo(TalkReloadAction.Ignore));
        Assert.That(TalkReload.Decide(hasScript: true, page: -1, pageCount: 2, hasWindow: false, loaded: false, talking: false),
            Is.EqualTo(TalkReloadAction.Ignore));
        Assert.That((updates, teardowns, opens), Is.EqualTo((0, 0, 0)));

        // 3. Open, loaded, talking: SetSubScene(0x6200031) is a no-op -> UpdateInPlace
        Assert.That(TalkReload.Apply(ref s, ref special, 0, 1, hasWindow: true, loaded: true, talking: true,
            () => updates++, () => teardowns++, () => opens++), Is.EqualTo(TalkReloadAction.UpdateInPlace));
        Assert.That((updates, teardowns, opens), Is.EqualTo((1, 0, 0)));

        // 4. Hidden or unloaded window: TeardownAndOpen
        Assert.That(TalkReload.Decide(hasScript: true, page: 0, pageCount: 1, hasWindow: true, loaded: false, talking: true),
            Is.EqualTo(TalkReloadAction.TeardownAndOpen));
        Assert.That(TalkReload.Decide(hasScript: true, page: 0, pageCount: 1, hasWindow: true, loaded: true, talking: false),
            Is.EqualTo(TalkReloadAction.TeardownAndOpen));
        Assert.That(TalkReload.Decide(hasScript: true, page: 0, pageCount: 1, hasWindow: true, loaded: false, talking: false),
            Is.EqualTo(TalkReloadAction.TeardownAndOpen));

        // 5. No window: Open directly
        Assert.That(TalkReload.Apply(ref s, ref special, 0, 1, hasWindow: false, loaded: false, talking: false,
            () => updates++, () => teardowns++, () => opens++), Is.EqualTo(TalkReloadAction.Open));
        Assert.That((updates, teardowns, opens), Is.EqualTo((1, 0, 1)));
    }
}
