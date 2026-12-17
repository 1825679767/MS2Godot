using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Classic mode toggle and helper unit tests for P8 system banners (<see cref="SystemTextController.ClassicBanners"/>).
/// </summary>
[DataFixture]
public class SystemTextBannerOptionsTests
{
    static (UiHost Host, SystemTextController Controller) LoadMovie(bool classic)
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        var c = new SystemTextController { TickMs = () => 1000u, ClassicBanners = classic };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.Clock = () => 1000.0;
        p.StageW = 1280;
        p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (host, c);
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

    [Test]
    [GameData]
    public void ClassicModePreservesOriginalMovieBehavior()
    {
        var (h, c) = LoadMovie(classic: true);
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");

        c.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);
        c.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);

        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Skill is on cooldown."), "classic mode does not add xN");
        var movieQueue = PrivateQueue(h, "m_queueGameWarning");
        Assert.That(movieQueue?.Length ?? 0, Is.EqualTo(1), "classic mode re-queues active repeat in AS3");
    }

    [Test]
    public void QuestObjectiveKeyParsesProgressCounters()
    {
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes (1/8)"),
            Is.EqualTo(SystemTextController.QuestObjectiveKey("Slay Slimes (7/8)")));
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes (4/8)"),
            Is.EqualTo(SystemTextController.QuestObjectiveKey("Slay Slimes (2/8)")));
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes 1/8"),
            Is.EqualTo(SystemTextController.QuestObjectiveKey("Slay Slimes 4/8")));
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes (1/8)"),
            Is.Not.EqualTo(SystemTextController.QuestObjectiveKey("Slay Slimes (1/5)")),
            "same prefix with different denominators must stay distinct");
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes (1/8)"),
            Is.Not.EqualTo(SystemTextController.QuestObjectiveKey("Collect Herbs (1/8)")));
        Assert.That(SystemTextController.QuestObjectiveKey("Quest accepted."), Is.Null);
        Assert.That(SystemTextController.QuestObjectiveKey("Talk to Guard"), Is.Null);
    }

    [Test]
    public void FormatRepeatWarningAddsCountOnlyAboveOneAndInsideClosingTags()
    {
        Assert.That(SystemTextController.FormatRepeatWarning("No SP", 1), Is.EqualTo("No SP"));
        Assert.That(SystemTextController.FormatRepeatWarning("No SP", 3), Is.EqualTo("No SP x3"));
        Assert.That(SystemTextController.FormatRepeatWarning("<font color='#ff0000'>No SP</font>", 2),
            Is.EqualTo("<font color='#ff0000'>No SP x2</font>"));
        Assert.That(SystemTextController.FormatRepeatWarning("<font color='#ff0000'><b>No SP</b></font>", 4),
            Is.EqualTo("<font color='#ff0000'><b>No SP x4</b></font>"));
        Assert.That(SystemTextController.FormatRepeatWarning("A < B > C", 2), Is.EqualTo("A < B > C x2"));
    }

    [Test]
    [GameData]
    public void RuntimeToggleClassicBannersMidBannerLeavesNoStrandedOrGhostMessages()
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        uint now = 1000;
        bool classic = false;
        var c = new SystemTextController { TickMs = () => now, IsClassicBanners = () => classic };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.Clock = () => (double)now;
        p.StageW = 1280;
        p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        void Step(uint ms) { now += ms; p.Tick(); c.Process(); }

        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");

        // 1. Enhanced -> Classic while a warning + queued warning are active:
        // C# queues clear, AS3 m_timer resumes and finishes clearing the active warning without timer fights.
        c.ShowMessage("Enhanced First", SystemTextController.Warning, 0);
        c.ShowMessage("Enhanced Queued", SystemTextController.Warning, 0);
        Assert.That(c.PendingWarningCount, Is.EqualTo(1));

        classic = true;
        Step(17);
        Assert.That(c.PendingWarningCount, Is.EqualTo(0), "enhanced -> classic clears C# warning queue");

        // Let classic 800 ms timer drain the active warning cleanly to frame 1.
        for (int i = 0; i < 160; i++) Step(17);
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(warn.Frame + 1, Is.EqualTo(1), "classic m_timer finished clearing warning to idle frame 1");

        // 2. Classic -> Enhanced while a classic warning is active + a second classic warning sits in AS3 m_queueGameWarning:
        // Must seed activeWarningRaw from m_strWarningStep1, drain AS3 queue into C# warningQueue, and show no ghost duplicates.
        c.ShowMessage("Classic Active", SystemTextController.Warning, 0);
        c.ShowMessage("Classic Queued", SystemTextController.Warning, 0);
        Assert.That(PrivateQueue(h, "m_queueGameWarning")?.Length ?? 0, Is.EqualTo(1));

        classic = false;
        // Repeat the currently active warning right after switching to enhanced -> must pulse x2 in place, NOT strand in AS3 queue!
        c.ShowMessage("Classic Active", SystemTextController.Warning, 0);
        Assert.That(PrivateQueue(h, "m_queueGameWarning")?.Length ?? 0, Is.EqualTo(0), "AS3 queue drained on classic -> enhanced");
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Classic Active x2"));
        Assert.That(c.PendingWarningCount, Is.EqualTo(1), "queued classic warning preserved in C# queue");

        // Advance past hold -> "Classic Queued" shows once, then drains cleanly back to frame 1 with zero ghosts.
        Step(1500);
        Assert.That(TextIn(h, warn, "step1"), Is.EqualTo("Classic Queued"));
        Step(1500);
        Step(900);
        Assert.That(warn.Frame + 1, Is.EqualTo(1), "drains cleanly to idle frame 1 with no ghost duplicate");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ClassicModeUsesSharedTimerAndFullDrainFrames()
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        uint now = 1000;
        var c = new SystemTextController { TickMs = () => now, ClassicBanners = true };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.Clock = () => (double)now;
        p.StageW = 1280;
        p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        void Advance(int frames) { for (int i = 0; i < frames; i++) { now += 17; p.Tick(); c.Process(); } }

        // Classic shared 800 ms timer: a warning clears step1 at ~800 ms (unlike enhanced 1400 ms).
        var warn = (AsMovieClip)h.Child("m_gameWarnMessage");
        c.ShowMessage("Classic Warning", SystemTextController.Warning, 0);
        Advance(55);   // ~935 ms > 800 ms classic timer
        Assert.That(TextIn(h, warn, "step1"), Is.Empty, "classic mode shifts warning after 800 ms shared timer");

        // Classic 5 Info banners play full unaccelerated frames (> 600 frames vs < 600 in enhanced).
        var info = (AsMovieClip)h.Child("m_gameInfoMessage");
        for (int i = 1; i <= 5; i++)
            c.ShowMessage($"Classic info #{i}", SystemTextController.Info, 0);
        int infoFrames = 0;
        while (infoFrames < 1400 && info.Frame + 1 > 1) { Advance(1); infoFrames++; }
        Assert.That(info.Frame + 1, Is.EqualTo(1));
        Assert.That(infoFrames, Is.GreaterThan(750), "classic mode drains 5 info banners at full native hold duration");
        Assert.That(rt.Errors, Is.Empty);
    }
}
