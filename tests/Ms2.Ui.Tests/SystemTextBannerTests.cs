using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// P8 system banner delivery on the real uisystemtext.gfx movie (KMS restore and GMS2 data):
/// separate warning/quest timers, repeat warnings shown as xN without re-spamming, queued quest updates
/// with same-objective coalescing, consecutive Warning2 deduplication, faster Info/Letter backlog drain,
/// and zero-allocation idle Process(). Uses only the pre-existing SystemTextController surface so these
/// tests compile and fail directly against origin/main's SystemTextController.
/// </summary>
[DataFixture]
public class SystemTextBannerTests
{
    static (UiHost Host, SystemTextController Controller, Action<int> AdvanceFrames, Action<uint> StepMs) LoadMovie()
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        uint now = 1000;
        var c = new SystemTextController { TickMs = () => now };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.Clock = () => (double)now;
        p.StageW = 1280;
        p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        void AdvanceFrames(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                now += 17;
                p.Tick();
                c.Process();
            }
        }
        void StepMs(uint ms)
        {
            now += ms;
            p.Tick();
            c.Process();
        }
        return (host, c, AdvanceFrames, StepMs);
    }

    /// <summary>A window over the screen takes a warning, and only that; the message still counts as shown.</summary>
    [Test]
    [GameData]
    public void AWindowThatSaysAWarningItselfKeepsItFromTheLine()
    {
        var (h, c, advance, _) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");
        var (said, shown, takes) = (new List<string>(), new List<string>(), true);
        c.SaidByWindow = s => { said.Add(s); return takes; };
        c.MessageShown += shown.Add;
        c.ShowMessage("full", SystemTextController.Warning, 0);
        Assert.That((string.Join(",", said), string.Join(",", shown)), Is.EqualTo(("full", "full")));
        advance(2);
        Assert.That(TextIn(h, warn, "step1"), Is.Empty);
        c.ShowMessage("news", SystemTextController.Info, 0);
        Assert.That(said, Has.Count.EqualTo(1));
        takes = false;
        c.ShowMessage("late", SystemTextController.Warning, 0);
        advance(2);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("late"));
    }

    static string TextIn(UiHost h, AsDisplayObject clip, string childStep)
    {
        var step = h.Child(childStep, clip) as AsDisplayObject;
        if (step == null) return "";
        var tf = h.Child("textField", step) as AsTextField;
        return tf?.Text ?? "";
    }

    static AsArray PrivateQueue(UiHost h, string slotName)
    {
        if (h.Entity is not AsObject ent || ent.Slots == null) return null;
        return ent.Traits?.FindAny(slotName) is { Kind: BindingKind.Slot } b && b.Slot < ent.Slots.Length
            ? ent.Slots[b.Slot] as AsArray : null;
    }

    static string MessageText(UiHost h, AsDisplayObject clip)
    {
        if (clip == null) return "";
        if (h.Child("textField", clip) is AsTextField direct) return direct.Text ?? "";
        if (h.Child("message", clip) is AsDisplayObject msg && h.Child("textField", msg) is AsTextField nested)
            return nested.Text ?? "";
        return "";
    }

    [Test]
    [GameData]
    public void AWindowOverTheWholeScreenHidesThePlayingFieldNameAndNoOtherNotice()
    {
        var (h, c, advance, _) = LoadMovie();
        var name = (AsMovieClip)h.Child("m_fieldMessage");
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");
        c.ShowMessage("Tria", SystemTextController.FieldName, 0);
        advance(20);
        Assert.That(name.Frame, Is.GreaterThan(0), "the field name plays");
        Assert.That(h.Get(name, "visible"), Is.EqualTo(true));

        c.HideFieldName(true);
        c.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);
        advance(2);
        Assert.That(h.Get(name, "visible"), Is.EqualTo(false), "the field name lies over the window");
        Assert.That(h.Get(warn, "visible"), Is.EqualTo(true), "a warning is still shown");

        c.HideFieldName(false);
        Assert.That(h.Get(name, "visible"), Is.EqualTo(true), "the field name is gone for good");

        // one that has played to its end shows nothing: a window opened and closed after it brings nothing back
        advance(1000);
        Assert.That((name.Frame, h.Get(name, "visible")), Is.EqualTo((0, (object)true)), "the banner rests on its empty first frame");
        c.HideFieldName(true);
        c.HideFieldName(false);
        Assert.That((name.Frame, h.Get(name, "visible")), Is.EqualTo((0, (object)true)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void RapidIdenticalWarningsPulseInPlaceWithCountAndNeverRespam()
    {
        var (h, c, advance, stepMs) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");
        var shown = new List<string>();
        c.MessageShown += shown.Add;

        for (int i = 0; i < 5; i++)
        {
            c.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);
            advance(2);
        }

        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Skill is on cooldown. x5"));
        Assert.That(TextIn(h, warn, "step2"), Is.Empty);
        Assert.That(shown.Count, Is.EqualTo(1), "in-place repeats should not re-trigger TTS/MessageShown spam");

        var movieQueue = PrivateQueue(h, "m_queueGameWarning");
        Assert.That(movieQueue?.Length ?? 0, Is.EqualTo(0), "movie warning queue must not accumulate duplicate repeats");

        // Still readable after classic 800 ms window (1.4 s hold).
        stepMs(900);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Skill is on cooldown. x5"), "warning stays readable past 800 ms");

        // After 1400 ms total hold, rolls to step2 and then clears back to idle frame 1.
        stepMs(600);
        Assert.That(TextIn(h, warn, "step1"), Is.Empty);
        Assert.That(TextIn(h, warn, "step2"), Is.EqualTo("Skill is on cooldown. x5"));
        stepMs(850);
        Assert.That(warn.Frame + 1, Is.EqualTo(1), "warning clip returns cleanly to idle frame 1");
    }

    [Test]
    [GameData]
    public void WarningAndQuestTimersAreIndependent()
    {
        var (h, c, advance, stepMs) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");
        var quest = (AsMovieClip)h.Child("m_questMessage");

        c.ShowMessage("Not enough SP.", SystemTextController.Warning, 0);
        // Let 700 ms pass, then fire a quest update: must NOT reset or shorten the warning's 1400 ms timer.
        stepMs(700);
        c.ShowMessage("Slay Slimes (1/5)", SystemTextController.Quest, 0);
        // Finish the 20-frame quest roll (~340 ms -> total 1040 ms since warning, 340 ms since quest).
        advance(22);

        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Not enough SP."), "warning still active at ~1.04 s");
        Assert.That(TextIn(h, quest, "step1"), Is.EqualTo("Slay Slimes (1/5)"), "quest active");

        // Advance another 400 ms (~1.44 s since warning, ~0.74 s since quest): warning expires to step2 while quest stays in step1.
        stepMs(400);
        Assert.That(TextIn(h, warn, "step1"), Is.Empty, "warning expired on its own timer");
        Assert.That(TextIn(h, quest, "step1"), Is.EqualTo("Slay Slimes (1/5)"), "quest timer was not disrupted by warning expiry");

        // Firing another warning now must NOT reset the quest timer either.
        c.ShowMessage("Target is too far.", SystemTextController.Warning, 0);
        stepMs(700);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Target is too far."), "new warning still active");
        Assert.That(TextIn(h, quest, "step1"), Is.Empty, "quest expired independently at ~1.44 s despite new warning");
    }

    [Test]
    [GameData]
    public void FourRapidDistinctQuestUpdatesAreQueuedWithoutDrops()
    {
        var (h, c, advance, _) = LoadMovie();
        var quest = (AsMovieClip)h.Child("m_questMessage");
        var delivered = new List<string>();
        c.MessageShown += delivered.Add;

        // Fire 4 distinct quest updates while the 20-frame roll animation is in flight.
        c.ShowMessage("Quest Alpha (1/3)", SystemTextController.Quest, 0);
        c.ShowMessage("Quest Beta (1/4)", SystemTextController.Quest, 0);
        c.ShowMessage("Quest Gamma (1/5)", SystemTextController.Quest, 0);
        c.ShowMessage("Quest Delta (1/2)", SystemTextController.Quest, 0);

        Assert.That(TextIn(h, quest, "step1"), Is.EqualTo("Quest Alpha (1/3)"));

        // Drain all 4 through their 20-frame roll animations.
        var seenOnClip = new List<string> { TextIn(h, quest, "step1") };
        for (int i = 0; i < 100; i++)
        {
            advance(1);
            string cur = TextIn(h, quest, "step1");
            if (cur.Length > 0 && cur != seenOnClip[^1]) seenOnClip.Add(cur);
        }

        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(seenOnClip, Is.EqualTo(new[]
        {
            "Quest Alpha (1/3)",
            "Quest Beta (1/4)",
            "Quest Gamma (1/5)",
            "Quest Delta (1/2)",
        }));
        Assert.That(delivered, Is.EqualTo(seenOnClip));
    }

    [Test]
    [GameData]
    public void RapidSameObjectiveQuestUpdatesCoalesceToNewestCount()
    {
        var (h, c, advance, _) = LoadMovie();
        var quest = (AsMovieClip)h.Child("m_questMessage");

        c.ShowMessage("Slay Slimes (1/8)", SystemTextController.Quest, 0);
        c.ShowMessage("Slay Slimes (2/8)", SystemTextController.Quest, 0);
        c.ShowMessage("Collect Herbs (1/4)", SystemTextController.Quest, 0);
        c.ShowMessage("Slay Slimes (3/8)", SystemTextController.Quest, 0);
        c.ShowMessage("Slay Slimes (4/8)", SystemTextController.Quest, 0);

        var seenOnClip = new List<string> { TextIn(h, quest, "step1") };
        for (int i = 0; i < 80; i++)
        {
            advance(1);
            string cur = TextIn(h, quest, "step1");
            if (cur.Length > 0 && cur != seenOnClip[^1]) seenOnClip.Add(cur);
        }

        Assert.That(seenOnClip, Is.EqualTo(new[]
        {
            "Slay Slimes (1/8)",
            "Slay Slimes (4/8)",
            "Collect Herbs (1/4)",
        }));
    }

    [Test]
    [GameData]
    public void Warning2DeduplicatesConsecutiveLinesWhileActive()
    {
        var (h, c, advance, _) = LoadMovie();
        var warn2 = (AsMovieClip)h.Child("m_gameWarnMessage2");
        var queue = PrivateQueue(h, "m_queueGameWarning2");

        c.ShowMessage("PvP zone active.", SystemTextController.Warning2, 0);
        c.ShowMessage("PvP zone active.", SystemTextController.Warning2, 0);
        c.ShowMessage("PvP zone active.", SystemTextController.Warning2, 0);

        Assert.That(MessageText(h, warn2), Is.EqualTo("PvP zone active."));
        Assert.That(queue?.Length ?? 0, Is.EqualTo(0), "consecutive Warning2 repeats are dropped");

        // A different Warning2 queues normally.
        c.ShowMessage("Boss enraged.", SystemTextController.Warning2, 0);
        c.ShowMessage("Boss enraged.", SystemTextController.Warning2, 0);
        Assert.That(queue?.Length ?? 0, Is.EqualTo(1), "different line queues once and consecutive repeat is dropped");

        // After draining back to idle frame 1, the same line can be shown again.
        advance(260);
        Assert.That(warn2.Frame + 1, Is.EqualTo(1));
        c.ShowMessage("Boss enraged.", SystemTextController.Warning2, 0);
        Assert.That(warn2.Frame + 1, Is.GreaterThan(1));
    }

    [Test]
    [GameData]
    public void FiveInfoBannersDrainInBoundedTime()
    {
        var (h, c, advance, _) = LoadMovie();
        var info = (AsMovieClip)h.Child("m_gameInfoMessage");
        for (int i = 1; i <= 5; i++)
            c.ShowMessage($"System info notice #{i}", SystemTextController.Info, 0);

        int frames = 0;
        while (frames < 1200 && info.Frame + 1 > 1)
        {
            advance(1);
            frames++;
        }
        TestContext.Out.WriteLine($"5 info banners drained in {frames} frames ({frames / 60.0:F2}s)");
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(info.Frame + 1, Is.EqualTo(1));
        Assert.That(frames, Is.LessThan(600), "5 info banners must drain in under 10s (vs ~15s classic)");
    }

    [Test]
    [GameData]
    public void FiveLetterBannersDrainInBoundedTime()
    {
        var (h, c, advance, _) = LoadMovie();
        var letter = (AsMovieClip)h.Child("m_letterMessage");
        for (int i = 1; i <= 5; i++)
            c.ShowMessage($"Mail notice #{i}", SystemTextController.Letter, 0);

        int frames = 0;
        while (frames < 1500 && letter.Frame + 1 > 1)
        {
            advance(1);
            frames++;
        }
        TestContext.Out.WriteLine($"5 letter banners drained in {frames} frames ({frames / 60.0:F2}s)");
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(letter.Frame + 1, Is.EqualTo(1));
        Assert.That(frames, Is.LessThan(750), "5 letter banners must drain in under 12.5s (vs ~20.6s classic)");
    }

    [Test]
    [GameData]
    public void IdleProcessAllocatesZeroBytesPerFrame()
    {
        var (_, c, _, _) = LoadMovie();
        for (int i = 0; i < 60; i++) c.Process();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) c.Process();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "idle Process() must allocate 0 bytes/frame");
    }

    [Test]
    [GameData]
    public void EmptyWarningDoesNotDoubleShiftNextWarning()
    {
        var (h, c, _, stepMs) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");

        c.ShowMessage("", SystemTextController.Warning, 0);
        c.ShowMessage("Second warning.", SystemTextController.Warning, 0);

        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Second warning."), "next distinct warning must land in step1");
        Assert.That(TextIn(h, warn, "step2"), Is.Empty, "must not be evicted immediately to step2");

        // Still in step1 during its hold window.
        stepMs(500);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Second warning."));
    }

    [Test]
    [GameData]
    public void HtmlRepeatWarningInsertsCountInsideClosingTagsAndStoresPlainTextInStep1Slot()
    {
        var (h, c, advance, _) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");

        const string html = "<font color='#ff3333'><b>Cooldown</b></font>";
        c.ShowMessage(html, SystemTextController.Warning, 0);
        advance(2);
        c.ShowMessage(html, SystemTextController.Warning, 0);
        advance(2);
        c.ShowMessage(html, SystemTextController.Warning, 0);
        advance(2);

        Assert.That(h.RT.Errors, Is.Empty);
        var step1 = h.Child("step1", warn) as AsDisplayObject;
        var tf1 = h.Child("textField", step1) as AsTextField;
        Assert.That(tf1?.Text, Is.EqualTo("Cooldown x3"));
        Assert.That(Rt.ToString(h.Get(tf1, "htmlText")), Does.Contain("Cooldown x3</b></font>").IgnoreCase);

        var ent = h.Entity as AsObject;
        var slotBinding = ent?.Traits?.FindAny("m_strWarningStep1");
        Assert.That(slotBinding, Is.Not.Null);
        string step1SlotVal = Rt.ToString(ent!.Slots[slotBinding!.Slot]);
        Assert.That(step1SlotVal, Is.EqualTo("Cooldown x3"), "m_strWarningStep1 must store plain text, not raw HTML");
    }

    [Test]
    [GameData]
    public void RepeatedActiveWarningDoesNotStarveQueuedDistinctWarning()
    {
        var (h, c, _, stepMs) = LoadMovie();
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");

        c.ShowMessage("Skill on cooldown.", SystemTextController.Warning, 0);
        c.ShowMessage("Inventory is full.", SystemTextController.Warning, 0);

        // Keep mashing the active warning every 300 ms for 1.5 s: must NOT starve "Inventory is full."
        for (int i = 0; i < 5; i++)
        {
            stepMs(300);
            c.ShowMessage("Skill on cooldown.", SystemTextController.Warning, 0);
        }

        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Inventory is full."),
            "queued distinct warning must advance even while the active warning keeps repeating");
    }

    [Test]
    [GameData]
    public void RapidQuestUpdatesWithDifferentDenominatorsAndDecreasingCountsStayAccurate()
    {
        var (h, c, advance, _) = LoadMovie();
        var quest = (AsMovieClip)h.Child("m_questMessage");

        c.ShowMessage("Slay Slimes (1/8)", SystemTextController.Quest, 0);
        c.ShowMessage("Slay Slimes (4/8)", SystemTextController.Quest, 0);
        c.ShowMessage("Slay Slimes (2/8)", SystemTextController.Quest, 0);   // decreasing count coalesces to latest (2/8)
        c.ShowMessage("Slay Slimes (1/5)", SystemTextController.Quest, 0);   // different denominator stays distinct
        c.ShowMessage("Talk to NPC Alpha", SystemTextController.Quest, 0);   // no counter -> distinct
        c.ShowMessage("Talk to NPC Beta", SystemTextController.Quest, 0);    // no counter -> distinct

        var seen = new List<string> { TextIn(h, quest, "step1") };
        for (int i = 0; i < 120; i++)
        {
            advance(1);
            string cur = TextIn(h, quest, "step1");
            if (cur.Length > 0 && cur != seen[^1]) seen.Add(cur);
        }

        Assert.That(seen, Is.EqualTo(new[]
        {
            "Slay Slimes (1/8)",
            "Slay Slimes (2/8)",
            "Slay Slimes (1/5)",
            "Talk to NPC Alpha",
            "Talk to NPC Beta",
        }));
    }
}
