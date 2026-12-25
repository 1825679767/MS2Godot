using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The event widgets' C++ side (UIEventWidgetDialog, uileveluppackagewidgetdialog.cpp): when each opens at field entry
/// (vfunc_84) and the data it sends (vfunc_85). The level-up package cases read the data of MS2_DATA: the KR rows on KMS data, the
/// rows of the data's own locale elsewhere.
/// </summary>
[DataFixture]
public class EventWidgetTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static QuestTable quests { get => questsBySet.Value; set => questsBySet.Value = value; }
    static readonly PerDataSet<QuestTable> questsBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
        }
        return packs;
    }

    static QuestTable Quests() => quests ??= QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));

    static bool Kr => LobbyFeatures.LocaleOf(Packs()) == "KR";

    /// <summary>The Chinese data has one level guide quest before the others: 70000015 at level 5 (the QuestCN feature).</summary>
    static int[] Before => LobbyFeatures.LocaleOf(Packs()) == "CN" ? new[] { 70000015 } : Array.Empty<int>();

    /// <summary>Data of another locale (GMS2, per quest file): the reward rows of the quest's environment the client takes, the one
    /// of its locale before the one without (IsElementAvailable). Those files give every job group the one row.</summary>
    static List<(int Item, uint Count)> LocaleRows(int questId)
    {
        var file = Ms2.Formats.World.GameStrings.Parse(Packs().Read("Xml", $"quest/{questId}.xml")).Root!;
        var envs = file.Elements("environment").Where(e => FeatureElements.IsAvailable(Packs(), e)).ToList();
        var env = envs.FirstOrDefault(e => !string.IsNullOrEmpty((string)e.Attribute("locale"))) ?? envs.Single();
        return env.Descendants("essentialJobItem").Select(e => ((int)e.Attribute("code"), (uint)e.Attribute("count"))).ToList();
    }

    static UiModel NewModel() => new(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    sealed class Rewarded : IQuestState
    {
        readonly Dictionary<int, QuestRecord> map = new();
        public Rewarded(params int[] rewarded) { foreach (var id in rewarded) map[id] = new QuestRecord(id, 2, 0, 0, 0, true, false); }
        public IReadOnlyList<QuestRecord> Records => map.Values.ToList();
        public QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 0;
        public long CharacterId => 0;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static LevelUpPackageWidgetController LevelUp(UiModel model, int level, int jobGroup, params int[] rewarded)
    {
        model.HasLocalPlayer = true;
        model.Player.Level = level;
        model.Player.JobGroup = jobGroup;
        return new LevelUpPackageWidgetController(model) { Table = Quests(), State = new Rewarded(rewarded) };
    }

    /// <summary><see cref="LevelUp"/> with the quest of the Chinese data rewarded too.</summary>
    static LevelUpPackageWidgetController LevelUpAfter(UiModel model, int level, int jobGroup, params int[] rewarded) =>
        LevelUp(model, level, jobGroup, Before.Concat(rewarded).ToArray());

    [Test]
    public void BurningWidgetStaysClosedWithNoEventContexts()
    {
        var model = new UiModel(null) { HasLocalPlayer = true };
        var w = new BurningEventWidgetController(model);
        Assert.That(w.ShouldOpen(), Is.False);
        Assert.That(w.Data(), Is.Null);
        Assert.That((w.Movie, w.TypeName), Is.EqualTo(("uieventwidgetdialog", "BurningEventWidget")));
    }

    [Test]
    [GameData]
    public void LevelUpWidgetStaysClosedWithoutALocalPlayer()
    {
        var model = NewModel();
        var w = LevelUp(model, 1, 10);
        model.HasLocalPlayer = false;
        Assert.That(w.ShouldOpen(), Is.False);
        Assert.That(w.Data(), Is.Null);
        Assert.That(model.ItemSlots, Is.Empty);
    }

    [Test]
    [GameData]
    public void LevelUpQuestIsTheFirstLevelNotReachedOrNotRewarded()
    {
        // KR: the level guide quests 70000001 (level 10), 70000002 (15), 70000003 (20) ...; 70000015 (level 5) is a
        // QuestCN quest, which the KR features leave out and the Chinese ones have
        var model = NewModel();
        int first = Before.Length > 0 ? 5 : 0;
        var w = LevelUpAfter(model, first + 1, 10);
        Assert.That((w.FindQuest(out int low, out int high), low, high), Is.EqualTo((70000001, first, 10)));
        // reached and not rewarded: still the first
        w = LevelUpAfter(model, 17, 10);
        Assert.That((w.FindQuest(out low, out high), low, high), Is.EqualTo((70000001, first, 10)));
        if (Before.Length > 0) Assert.That((LevelUp(model, 17, 10).FindQuest(out low, out high), low, high), Is.EqualTo((70000015, 0, 5)));
        // the rewarded ones are passed over up to the first not reached
        w = LevelUpAfter(model, 17, 10, 70000001, 70000002);
        Assert.That((w.FindQuest(out low, out high), low, high), Is.EqualTo((70000003, 15, 20)));
        Assert.That(w.ShouldOpen(), Is.True);
    }

    [Test]
    [GameData]
    public void LevelUpWidgetClosesWhenEveryPackageIsRewarded()
    {
        var model = NewModel();
        var all = Quests().CollectType3QuestsByGuideType(1).Select(q => q.Id).ToArray();
        Assert.That(all.Length, Is.EqualTo(23 + Before.Length));       // 24 in QuestData.xml, less the QuestCN one
        var w = LevelUp(model, 99, 10, all);
        Assert.That(w.ShouldOpen(), Is.False);
        Assert.That(w.Data(), Is.Null);
    }

    [Test]
    [GameData]
    public void LevelUpDataIsTheJobsRewardAndTheLevelProgress()
    {
        var model = NewModel();
        var w = LevelUpAfter(model, 12, 10, 70000001);
        var d = w.Data();
        Assert.That(d, Is.Not.Null);
        Assert.That(w.QuestId, Is.EqualTo(70000002));
        Assert.That(d["title"], Is.EqualTo("$s_levelup_package_widget"));
        Assert.That((d["max"], d["current"], d["text"]), Is.EqualTo((5, 2, "12/15")));
        // 70000002's last row with an item a knight (10) is recommended: its KR row, 12200297 rank 4 count 1; on GMS2 (no NA
        // environment) the one row of the environment without a locale; on CN the one ItemCN row of every job
        var slot = model.ItemSlots[(string)d["binding"]];
        Assert.That(d["binding"], Is.EqualTo("LevelUpPackageWidget_1"));
        var want = Before.Length > 0 ? (20301179, 1u) : Kr ? (12200297, 1u) : LocaleRows(70000002).Single();
        Assert.That((slot.Item.ItemId, slot.Item.Count), Is.EqualTo(want));
        // a second build rebinds: the binder is cleared first
        d = w.Data();
        Assert.That(d["binding"], Is.EqualTo("LevelUpPackageWidget_2"));
        Assert.That(model.ItemSlots.Keys, Is.EqualTo(new[] { "LevelUpPackageWidget_2" }));
    }

    /// <summary>A package quest whose reward rows suit no job (here an item id with no item data), and one with no condition:
    /// the client read a null reward / m_conditions[0] and crashed (vfunc_85 @0x140c59830, FUN_140c59bd0 @0x140c59bd0). The
    /// widget gives no data and closes; the quest without a condition is skipped.</summary>
    [Test]
    [GameData]
    public void LevelUpWidgetWithoutAUsableRewardClosesInsteadOfThrowing()
    {
        var t = new QuestTable("", null);
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""3"" /><guide guideType=""level"" /></quest>
            <quest id=""2""><basic questType=""3"" /><guide guideType=""level"" /><condition type=""level"" target=""10"" />
              <completeReward><v code=""99999901"" rank=""1"" count=""1"" /></completeReward></quest>
            </ms2>"));
        t.BuildIndexes();
        var model = NewModel();
        model.HasLocalPlayer = true;
        model.Player.Level = 5;
        model.Player.JobGroup = 10;
        var w = new LevelUpPackageWidgetController(model) { Table = t, State = new Rewarded() };
        Assert.That(w.FindQuest(out int low, out int high), Is.EqualTo(2));
        Assert.That((low, high), Is.EqualTo((0, 10)));
        Assert.That(w.Data(), Is.Null);
        Assert.That(model.ItemSlots.Keys.Where(k => k.StartsWith("LevelUpPackageWidget", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    [GameData]
    public void LevelUpWidgetClickSendsTheClaimOfItsPackageQuest()
    {
        // GitHub issue #34: the mini navigator's claim did nothing. onClickReward (vfunc_86 @0x140c59b30) sends Quest 0x18 with
        // the quest the widget shows, the request the level-up guide window sends for the same quest.
        var model = NewModel();
        var w = LevelUpAfter(model, 17, 10);
        var sent = new List<int>();
        w.SendGuideReward += sent.Add;
        Assert.That(w.Data(), Is.Not.Null);
        Assert.That(w.OnCallback("onClickReward", Array.Empty<object>()), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { 70000001 }));
        // with the earlier quests rewarded, the data the widget builds (vfunc_85) moves m_198 on and the click claims that
        w = LevelUpAfter(model, 17, 10, 70000001, 70000002);
        w.SendGuideReward += sent.Add;
        w.Data();
        w.OnCallback("onClickReward", Array.Empty<object>());
        Assert.That(sent, Is.EqualTo(new[] { 70000001, 70000003 }));
    }

    [Test]
    [GameData]
    public void EveryLevelPackageQuestCanBeClaimedFromTheWidget()
    {
        // the whole list: each level guide quest, as the widget's package quest in turn, is the id the click sends
        var model = NewModel();
        var all = Quests().CollectType3QuestsByGuideType(1).OrderBy(q => q.Conditions[0].Target.FirstValue).Select(q => (int)q.Id).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            var w = LevelUp(model, 99, 10, all.Take(i).ToArray());
            var sent = new List<int>();
            w.SendGuideReward += sent.Add;
            Assert.That(w.Data(), Is.Not.Null, $"quest {all[i]}");
            w.OnCallback("onClickReward", Array.Empty<object>());
            Assert.That(sent, Is.EqualTo(new[] { all[i] }), $"quest {all[i]}");
        }
    }

    [Test]
    [GameData]
    public void LevelUpWidgetOpenUiRaisesTheGuideOpen()
    {
        var w = LevelUp(NewModel(), 1, 10);
        int opened = 0;
        w.OpenUi += () => opened++;
        Assert.That(w.OnCallback("onOpenUI", Array.Empty<object>()), Is.True);
        Assert.That(opened, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void LevelUpRewardIsTheRowForThePlayersJobGroup()
    {
        // 70000001's KR rows: one per job group; 13200167 (recommended for 1 and 10, rank 4, count 1) is a knight's and a
        // beginner's, 13100171 (70, count 2, clamped to its slot maximum 1) an assassin's, 15100163 (a bow) an archer's. On GMS2
        // the environment without a locale (it has no NA one) has one row, the same for every job group.
        var cases = Before.Length > 0 ? new[] { (10, 20301178, 1u), (1, 20301178, 1u), (70, 20301178, 1u), (50, 20301178, 1u) }   // the ItemCN row
            : Kr ? new[] { (10, 13200167, 1u), (1, 13200167, 1u), (70, 13100171, 1u), (50, 15100163, 1u) }
            : new[] { 10, 1, 70, 50 }.Select(j => (j, LocaleRows(70000001).Single().Item, LocaleRows(70000001).Single().Count)).ToArray();
        int first = Before.Length > 0 ? 5 : 0;
        foreach (var (job, item, count) in cases)
        {
            var model = NewModel();
            var d = LevelUpAfter(model, 6, job).Data();
            var slot = model.ItemSlots[(string)d["binding"]];
            Assert.That((slot.Item.ItemId, slot.Item.Count), Is.EqualTo((item, count)), $"job group {job}");
            Assert.That((d["max"], d["current"], d["text"]), Is.EqualTo((10 - first, 6 - first, "6/10")));
        }
    }

    /// <summary>
    /// The widget's quest slot is o178_8, which the quest event dispatcher calls only for a quest of type 3 (vfunc_1 / _2 / _3,
    /// @0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70): a level guide quest of another type does not update it.
    /// </summary>
    [Test]
    [GameData]
    public void OnlyATypeThreeGuideQuestUpdateReachesTheWidget()
    {
        const int OtherType = 999_000_001;
        var table = QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));
        table.AddQuests(XDocument.Parse($@"<ms2><quest id=""{OtherType}""><basic questType=""5""/><guide guideType=""level""/><condition type=""level"" value=""10""/></quest></ms2>"));
        var guide = table.CollectType3QuestsByGuideType(1).Select(q => (int)q.Id).ToArray();
        var model = NewModel();
        var w = LevelUpAfter(model, 12, 10, 70000001);
        w.Table = table;
        var (rt, player) = TestData.Movies(Packs()).Open(w.Movie, x => x.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        Assert.That(new UiHost(player, w, model).Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) player.Tick();
        Assert.That(w.IsClosed, Is.False, "open with a package quest");
        // every guide quest now rewarded: an update that reaches the widget finds none and closes it
        model.Player.Level = 99;
        w.State = new Rewarded(guide);
        void Update(int id) { w.OnQuestUpdated(id); for (int i = 0; i < 30 && !w.IsClosed; i++) player.Tick(); }
        Update(OtherType);
        Assert.That(w.IsClosed, Is.False, "a type 5 quest goes to slot 10");
        Update(guide[0]);
        Assert.That(w.IsClosed, Is.True, "a type 3 guide quest reaches slot 8");
    }
}
