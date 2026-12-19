using System.Xml.Linq;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using QuestRecord = Ms2.Quest.QuestRecord;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The level up package (UILevelUpPackageDialog, uileveluppackagedialog.cpp, UI id 0x4f2f): the game event's package in
/// <see cref="LevelUpPackageRule"/> (CGameRule::SetLevelUpPackage / ClearLevelUpPackage, gamerule.cpp:2123-2155), the open check
/// and the game menu's count over the package's quests, the callbacks, and the older adventure level dialog
/// (<see cref="AdventureLevelOldController"/>, UI id 0x4f87).
/// </summary>
[DataFixture]
public class LevelUpPackageTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiModel Model(int level = 30)
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var m = new UiModel(tables) { HasLocalPlayer = true };
        UiFixture.Apply(m);
        m.Player.Level = level;
        return m;
    }

    static GameEventMessage Event(byte kind, params (int Id, int Package, string Quests)[] events) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        { LevelUpPackageEvents = events.Select(e => new LevelUpPackageEvent(e.Id, e.Package, e.Quests)).ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    sealed class State : IQuestState
    {
        readonly Dictionary<int, QuestRecord> map = new();
        public State(params QuestRecord[] records) { foreach (var r in records) map[r.Id] = r; }
        public IReadOnlyList<QuestRecord> Records => map.Values.ToList();
        public QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 0;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static QuestRecord Active(int id) => new(id, 1, 0, 0, 0, false, false);
    static QuestRecord Done(int id) => new(id, 1, 0, 0, 0, true, false);
    static QuestRecord Rewarded(int id) => new(id, 2, 0, 0, 0, true, false);

    /// <summary>Three package quests (event mission levelup_package) at the levels 10, 20 and 30; type 5 as every such quest of
    /// the data.</summary>
    static QuestTable PackageQuests(int questType = 5)
    {
        var t = new QuestTable("NA", _ => true);
        string Q(int id, int level) =>
            $@"<quest id=""{id}""><basic questType=""{questType}""/><eventMission event=""levelup_package""/><condition type=""level"" value=""{level}""/></quest>";
        t.AddQuests(XDocument.Parse("<ms2>" + Q(91, 10) + Q(92, 20) + Q(93, 30) + "</ms2>"));
        return t;
    }

    static LevelUpPackageRule Rule(string quests = "91,92,93")
    {
        var r = new LevelUpPackageRule();
        r.Apply(Event(0, (5, 7, quests)));
        return r;
    }

    [Test]
    public void TheEventSetsThePackageAndSplitsItsQuestIds()
    {
        var r = new LevelUpPackageRule();
        int changes = 0;
        r.Changed += () => changes++;
        r.Apply(Event(0, (5, 7, "91, 92,x,,93")));
        Assert.That((r.Package, r.Ids), Is.EqualTo((7, new uint[] { 91, 92, 0, 93 })),
            "each non-empty piece is _wtoi'd, a non-number as 0 (FUN_140274fc0, commonstruct_wc.cpp:188-196)");
        Assert.That(changes, Is.EqualTo(1));
        r.Apply(Event(1, (5, 8, "1")));
        Assert.That(r.Package, Is.EqualTo(7), "an id already held is not added again (Add, gameeventmanagercli.cpp:211-220)");
        r.Apply(Event(3, (5, 8, "94,95")));
        Assert.That((r.Package, r.Ids), Is.EqualTo((8, new uint[] { 94, 95 })), "Update clears the held event, then starts it again");
        r.Apply(Removed(99));
        Assert.That(r.Package, Is.EqualTo(8), "an id that is not held removes nothing");
        r.Apply(Removed(5));
        Assert.That((r.Package, r.Ids), Is.EqualTo((0, Array.Empty<uint>())));
        Assert.That(changes, Is.EqualTo(3));
    }

    [Test]
    public void ASecondStartAppendsItsQuestIdsToTheHeldOnes()
    {
        var r = new LevelUpPackageRule();
        r.Apply(Event(0, (5, 7, "91,92"), (6, 8, "93")));
        Assert.That((r.Package, r.Ids), Is.EqualTo((8, new uint[] { 91, 92, 93 })),
            "SetLevelUpPackage adds to m_b48 without clearing it (gamerule.cpp:2123-2128)");
        r.Apply(Event(3, (9, 10, "94")));
        Assert.That((r.Package, r.Ids), Is.EqualTo((10, new uint[] { 91, 92, 93, 94 })),
            "an Update of an id not held has no previous event to clear (Update, gameeventmanagercli.cpp:236-242)");
        r.Apply(Event(3, (5, 11, "95")));
        Assert.That((r.Package, r.Ids), Is.EqualTo((11, new uint[] { 95 })),
            "an Update of a held id runs its vfunc_6 first, which clears every id");
    }

    [Test]
    public void TheQuestIdsAreReadAsWToiReadsThem()
    {
        Assert.That(new[] { " 12x", "\t-3", "+4", "x", "", "99999999999" }.Select(LevelUpPackageRule.WToi),
            Is.EqualTo(new[] { 12, -3, 4, 0, 0, int.MaxValue }));
    }

    [Test]
    public void AFieldChangeKeepsTheRuleAndALogoutClearsIt()
    {
        var r = Rule();
        r.Clear();
        Assert.That((r.Package, r.Ids.Count), Is.EqualTo((0, 0)), "GameEventManagerCli::Clear runs every event's vfunc_6");
        r.Apply(Event(0, (5, 7, "91")));
        Assert.That(r.Package, Is.EqualTo(7), "the held ids were cleared too, so the event starts again");
    }

    [Test]
    public void TheMenuEntryIsOpenOnlyWhileAPackageQuestIsInProgress()
    {
        // HasOpenPackageQuest (@0x140ea4b70)
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(null, null), Is.False);
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(new LevelUpPackageRule(), new State()), Is.False, "no package");
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(Rule(), new State(Active(91), Active(92), Active(93))), Is.True);
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(Rule(), new State(Rewarded(91), Active(92), Done(93))), Is.True);
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(Rule(), new State(Active(91), Active(92))), Is.False, "a quest the character does not know");
        Assert.That(LevelUpPackageController.HasOpenPackageQuest(Rule(), new State(Rewarded(91), Rewarded(92), Rewarded(93))), Is.False, "all rewarded");
    }

    [Test]
    public void TheMenuCountsTheCompleteQuests()
    {
        Assert.That(LevelUpPackageController.CompleteCount(Rule(), new State(Done(91), Done(92), Active(93))), Is.EqualTo(2));
        Assert.That(LevelUpPackageController.CompleteCount(Rule(), new State(Rewarded(91), Active(92))), Is.EqualTo(1), "a rewarded quest is complete too");
        Assert.That(LevelUpPackageController.CompleteCount(null, new State(Done(91))), Is.Zero);
        Assert.That(LevelUpPackageController.CompleteCount(Rule(), null), Is.Zero);
    }

    sealed class Opened
    {
        public LevelUpPackageController C;
        public UiHost H;
        public UiModel Model;
        public readonly List<int> Sent = new();
        public int MenuDirty;
        public Ms2.Avm2.Flash.Player Player;
    }

    static Opened Open(State state, LevelUpPackageRule rule, int level = 30, int questType = 5)
    {
        var o = new Opened { Model = Model(level) };
        o.C = new LevelUpPackageController { Table = PackageQuests(questType), State = state, Rule = rule };
        o.C.SendQuest += o.Sent.Add;
        o.C.MarkMenuDirty += () => o.MenuDirty++;
        var (rt, player) = src.Open(o.C.Movie, x => x.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        o.Player = player;
        o.H = new UiHost(player, o.C, o.Model);
        Assert.That(o.H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) player.Tick();
        return o;
    }

    [Test]
    [GameData]
    public void TheMovieLoadsAndTheRewardButtonSendsOnlyACompleteQuest()
    {
        var o = Open(new State(Done(91), Active(92), Rewarded(93)), Rule());
        Assert.That(o.C.OnCallback("onReceiveItem", new object[] { 92u }), Is.True);
        Assert.That(o.Sent, Is.Empty, "a quest still in progress");
        o.C.OnCallback("onReceiveItem", new object[] { 90u });
        Assert.That(o.Sent, Is.Empty, "a quest the character does not know");
        o.C.OnCallback("onReceiveItem", new object[] { 91u });
        Assert.That(o.Sent, Is.EqualTo(new[] { 91 }), "the complete quest: Quest mode 0x1b");
        Assert.That(o.C.OnCallback("onLevelSelect", new object[] { 20 }), Is.True);
        Assert.That(o.C.OnCallback("onNotACallback", Array.Empty<object>()), Is.False);
    }

    [Test]
    [GameData]
    public void TheDialogClosesWhenTheLastOpenQuestIsRewarded()
    {
        var state = new State(Done(91), Active(92), Active(93));
        var o = Open(state, Rule());
        o.C.OnQuestUpdated(999);
        Assert.That((o.C.IsClosed, o.MenuDirty), Is.EqualTo((false, 0)), "a quest outside the package");
        o.C.OnQuestUpdated(92);
        Assert.That(o.C.IsClosed, Is.False, "quests are still in progress");

        var closing = Open(new State(Rewarded(91), Rewarded(92), Rewarded(93)), Rule());
        closing.C.OnQuestUpdated(93);
        for (int i = 0; i < 90 && !closing.C.IsClosed; i++) closing.Player.Tick();      // the close plays its frames
        Assert.That((closing.C.IsClosed, closing.MenuDirty), Is.EqualTo((true, 1)), "no open package quest left: closed, the game menu marked dirty");
    }

    /// <summary>
    /// The dialog's quest slot is o178_10, which the quest event dispatcher calls only for a quest of type 5 (vfunc_1 / _2 / _3,
    /// @0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70): an update of a package quest of another type does not close it.
    /// </summary>
    [Test]
    [GameData]
    public void OnlyATypeFivePackageQuestUpdateReachesTheDialog()
    {
        var other = Open(new State(Rewarded(91), Rewarded(92), Rewarded(93)), Rule(), questType: 3);
        other.C.OnQuestUpdated(93);
        for (int i = 0; i < 90 && !other.C.IsClosed; i++) other.Player.Tick();
        Assert.That((other.C.IsClosed, other.MenuDirty), Is.EqualTo((false, 0)), "a type 3 quest goes to slot 8");
    }

    [Test]
    [GameData]
    public void TheOlderAdventureLevelDialogIsTheSameWithoutMissions()
    {
        var oldC = new AdventureLevelOldController();
        var newC = new AdventureLevelController();
        Assert.That((oldC.TypeName, oldC.Movie), Is.EqualTo(("AdventureLevelOldDialog", "uiadventurelevelolddialog")));
        Assert.That((newC.TypeName, newC.Movie), Is.EqualTo(("AdventureLevelDialog", "uiadventureleveldialog")));
        Assert.That(oldC.OnCallback("onReceiveMissionReward", new object[] { 1u }), Is.False, "UIAdventureLevelOldDialog::vfunc_28 answers onReceiveItem alone");
        Assert.That(oldC.OnCallback("onReceiveItem", Array.Empty<object>()), Is.True);

        var m = Model();
        var (rt, player) = src.Open(oldC.Movie, x => x.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        var h = new UiHost(player, oldC, m);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) player.Tick();
        Assert.That(oldC.IsClosed, Is.False);
    }

    [Test]
    public void TheMenuEntryAndItsDialogAreBound()
    {
        var def = GameMenuTable.Defs.First(d => d.Id == 35);
        Assert.That((def.Action, def.EnabledBy), Is.EqualTo((GameMenuActions.LevelUpPackage, "UILevelUpPackageDialog::HasOpenPackageQuest")));
        Assert.That(GameMenuBindings.StateOf(def), Is.EqualTo(GameMenuBindings.State.Bound));
        Assert.That(GameMenuBindings.NotPorted.ContainsKey(35), Is.False);
        Assert.That(GameMenuBindings.BoundUiIds, Does.Contain(0x4f2f));
        Assert.That(GameMenuBindings.BoundUiIds, Does.Contain(0x4f87));
    }
}
