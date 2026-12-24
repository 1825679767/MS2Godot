using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The quest postbox (UIQuestPostBoxDialog 0x4f56, movie uiquestpostboxdialog) and the game menu's quest button
/// (UIGameMenuDialog::UpdateQuestMenu @0x14193b360, setQuest). The old code never called setQuest, so the button the movie
/// starts hidden stayed hidden, and 0x4f56 had no dialog: a postbox quest could not be taken.
/// </summary>
[DataFixture]
public class QuestPostBoxTests
{
    // types: 1 world, 0 epic, 2 event, 0 epic, 4 world
    static readonly Dictionary<int, int> Types = new() { [1] = 1, [2] = 0, [3] = 2, [4] = 0, [5] = 4 };

    /// <summary>CompareQuestKind through the CRT qsort: epic, event, then the rest; with no 0 answer, the qsort's short
    /// sort (fewer than 9 items) puts the later quest of one kind first.</summary>
    [Test]
    public void TheListIsSortedByKindAsTheCrtQsortDoes()
    {
        Assert.That(QuestPostBoxDialogController.Sorted(new[] { 1, 2, 3, 4, 5 }, q => Types[q]), Is.EqualTo(new[] { 4, 2, 3, 1, 5 }));
        Assert.That(new[] { 0, 2, 1, 3, 11 }.Select(QuestPostBoxDialogController.Icon), Is.EqualTo(new[] { "epic", "event", "world", "world", "world" }));
    }

    static readonly PerDataSet<(PackSet, MovieSource)?> loaded = new();

    static (PackSet, MovieSource) Data(string variable)
    {
        if (loaded.Value is { } l) return l;
        var d = DataSets.DirOf(variable);
        if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) Assert.Ignore($"{variable} is not set");
        var packs = TestData.Packs(d);
        var both = (packs, TestData.Movies(packs));
        loaded.Value = both;
        return both;
    }

    static (UiHost, QuestPostBoxDialogController, Ms2.Avm2.Flash.Player) Open(string variable, List<int> quests)
    {
        var (packs, src) = Data(variable);
        var tables = GameTables.Shared(packs, "en");
        var c = new QuestPostBoxDialogController
        {
            PostboxQuests = () => quests,
            QuestType = q => Types.GetValueOrDefault(q, 11),
            QuestTitle = q => "quest " + q,
            QuestLevel = q => 10 * q,
            UsesPostbox = q => Types.ContainsKey(q),
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (h, c, p);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheMovieListsThePostboxQuestsAndAPickStartsTheTalk(string variable)
    {
        var (h, c, p) = Open(variable, new List<int> { 1, 2, 3, 4, 5 });
        Assert.That(c.Listed, Is.EqualTo(new[] { 4, 2, 3, 1, 5 }));
        var dp = (AsObject)h.Get(h.Child("m_list"), "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(5), "one row each");
        var first = (AsObject)h.Invoke(dp, "requestItemAt", 0);
        Assert.That((h.Get(first, "label"), Rt.ToUint32(h.Get(first, "id")), h.Get(first, "icon")), Is.EqualTo(("quest 4", 4u, "epic")));
        Assert.That(Rt.ToString(h.Get(first, "level")), Does.Contain("40"), "s_quest_standard_level with the level");

        int picked = 0;
        c.PostSelected += q => picked = q;
        Assert.That(c.OnCallback("onSelectPost", new object[] { 2u }), Is.True);
        Assert.That(picked, Is.EqualTo(2), "FUN_140e7f920 with the row's quest");

        c.OnQuestStarted(99);
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(c.IsClosed, Is.False, "not a postbox quest");
        c.OnQuestStarted(2);
        for (int i = 0; i < 120; i++) p.Tick();
        Assert.That(c.IsClosed, Is.True, "a started postbox quest closes it (vfunc_o178_1)");
    }

    static (UiHost, GameMenuController) Menu(string variable, bool feature, List<int> quests)
    {
        var (packs, src) = Data(variable);
        var model = new UiModel(GameTables.Shared(packs, "en"))
        {
            FeatureEnabledByName = f => f == "QuestPostbox" ? feature : LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true,
        };
        var c = new GameMenuController
        {
            Table = GameMenuTable.Load(packs, model.IsFeatureEnabled),
            PostboxQuests = () => quests,
            QuestType = q => Types.GetValueOrDefault(q, 11),
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return (h, c);
    }

    static (bool Button, bool Effect) QuestButton(UiHost h)
    {
        var quest = h.Child("m_quest");
        var effect = h.Invoke(quest, "getChildByName", "effect");
        return (Rt.ToBoolean(h.Get(quest, "visible")), Rt.ToBoolean(h.Get(effect, "visible")));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheQuestButtonShowsWhileAPostboxQuestMayBeTaken(string variable)
    {
        var quests = new List<int> { 1 };
        var (h, c) = Menu(variable, true, quests);
        Assert.That(QuestButton(h).Button, Is.True, "RefreshMenu's UpdateQuestMenu: a quest to take");
        Assert.That(QuestButton(h).Effect, Is.False, "no epic quest: no effect");
        quests.Add(2);
        c.OnQuestRemoved(7);
        Assert.That(QuestButton(h), Is.EqualTo((true, true)), "an epic quest lights the effect");
        quests.Clear();
        c.OnQuestStarted(2);
        Assert.That(QuestButton(h).Button, Is.False, "nothing left to take");
        quests.Add(4);
        c.OnChangeMyLevel();
        Assert.That(QuestButton(h), Is.EqualTo((true, true)), "the level notify updates it");
    }

    /// <summary>The menu's other UpdateQuestMenu callers: item event slot 22 (a moved worn item), the 0x10b handler
    /// FUN_14193b2f0 and OnNotifyGameEventChanged's "QuestTag" branch (uigamemenudialog.cpp:1036, :1747, :1571).</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AMovedWornItemTheDailyResetAndAQuestTagEventUpdateTheButton(string variable)
    {
        var quests = new List<int>();
        var (h, c) = Menu(variable, true, quests);
        Assert.That(QuestButton(h).Button, Is.False);
        quests.Add(1);
        c.OnWornItemMoved();
        Assert.That(QuestButton(h).Button, Is.True, "vfunc_22");
        quests.Clear();
        c.OnDailyReset();
        Assert.That(QuestButton(h).Button, Is.False, "the 0x10b handler");
        quests.Add(2);
        Assert.That(c.OnGameEventChanged(0, "BlueMarble"), Is.False);
        Assert.That(QuestButton(h).Button, Is.False, "another game event leaves the button");
        Assert.That(c.OnGameEventChanged(0, "QuestTag"), Is.True);
        Assert.That(QuestButton(h), Is.EqualTo((true, true)), "a QuestTag event updates it");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void WithTheFeatureOffTheButtonStaysHidden(string variable)
    {
        var (h, _) = Menu(variable, false, new List<int> { 2 });
        Assert.That(QuestButton(h).Button, Is.False, "feature 0xa8 (QuestPostbox) off: UpdateQuestMenu returns");
    }
}
