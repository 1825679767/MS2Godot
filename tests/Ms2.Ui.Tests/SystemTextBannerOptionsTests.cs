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
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes 1/8"),
            Is.EqualTo(SystemTextController.QuestObjectiveKey("Slay Slimes 4/8")));
        Assert.That(SystemTextController.QuestObjectiveKey("Slay Slimes (1/8)"),
            Is.Not.EqualTo(SystemTextController.QuestObjectiveKey("Collect Herbs (1/8)")));
        Assert.That(SystemTextController.QuestObjectiveKey("Quest accepted."), Is.Null);
    }

    [Test]
    public void FormatRepeatWarningAddsCountOnlyAboveOne()
    {
        Assert.That(SystemTextController.FormatRepeatWarning("No SP", 1), Is.EqualTo("No SP"));
        Assert.That(SystemTextController.FormatRepeatWarning("No SP", 3), Is.EqualTo("No SP x3"));
    }
}
