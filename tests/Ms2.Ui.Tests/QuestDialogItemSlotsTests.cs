using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIQuestDialog::AddConditions (@0x141a9fab0, uiquestdialog.cpp:1397), AddRewardInfo (@0x141a9f3c0, :1338),
/// RewardIconName (@0x141a9cad0, :980) and ClearOpened (@0x141a9e7f0, :1220): type-2 item condition slots
/// ("QuestDialog_summary{i}"), job-filtered choice reward slots and guild coin slots ("QuestDialog_reward{n}"),
/// hosted in <see cref="UiModel.ItemSlots"/> and cleared on re-select, RefreshDetail and Close.
/// </summary>
[DataFixture]
public class QuestDialogItemSlotsTests
{
    sealed class State : IQuestState
    {
        public readonly SortedDictionary<int, QuestRecord> ById = new();
        public IReadOnlyList<QuestRecord> Records => ById.Values.ToList();
        public QuestRecord Get(int questId) => ById.TryGetValue(questId, out var q) ? q : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 7;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class Folder : ICharacterFolder
    {
        public string Read(string file) => null;
        public void Write(string file, string text) { }
    }

    static (UiHost Host, QuestDialogController Controller, UiModel Model) OpenDialog(QuestTable table, State state, int jobGroup, int subTab = 1)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        model.Player.JobGroup = jobGroup;
        var c = new QuestDialogController { Log = new QuestLog(table, state), OpenTab = 0, OpenSubTab = subTab };
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, model) { Folder = new Folder(), ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (h, c, model);
    }

    [Test]
    [GameData]
    public void SelectingQuestHostsType2ConditionChoiceRewardAndGuildCoinSlotsAndClearsOnClose()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = QuestTable.Load(packs, new[] { "en", "kr" }, LobbyFeatures.LocaleOf(packs),
            f => LobbyFeatures.IsEnabled(packs, f));

        // Find real quests in this dataset with:
        // 1) a type-2 (item_pickup) condition whose first code exists in the item table
        // 2) choice rewards with at least one valid item matching job 10 (Knight)
        // 3) a guild coin reward (guildCoin > 0)
        QuestData type2Quest = null;
        QuestData jobRewardQuest = null;
        QuestData guildCoinQuest = null;
        int type2Total = 0, choiceRewardTotal = 0, guildCoinTotal = 0;

        foreach (var q in quests.Quests)
        {
            bool hasType2 = false;
            foreach (var cond in q.Conditions)
            {
                if (cond.Type == 2 && tables.Items.Get((int)cond.Code.FirstValue) != null)
                {
                    hasType2 = true;
                    break;
                }
            }
            if (hasType2) { type2Total++; type2Quest ??= q; }

            if (q.Complete.ChoiceRewards.Count > 0)
            {
                choiceRewardTotal++;
                if (jobRewardQuest == null)
                {
                    var for10 = q.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(10)).ToList();
                    var for30 = q.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(30)).ToList();
                    if (for10.Count > 0 && for30.Count > 0 && !for10.SequenceEqual(for30)) jobRewardQuest = q;
                }
            }

            if (q.Complete.GuildCoin > 0) { guildCoinTotal++; guildCoinQuest ??= q; }
        }

        TestContext.WriteLine($"Dataset {DataSets.Name}: type2={type2Total}, choiceReward={choiceRewardTotal}, guildCoin={guildCoinTotal}");
        Assert.That(type2Quest, Is.Not.Null, "dataset must have at least one quest with a type-2 item condition");
        Assert.That(jobRewardQuest, Is.Not.Null, "dataset must have at least one quest with job-specific choice rewards");
        Assert.That(guildCoinQuest, Is.Not.Null, "dataset must have at least one quest with a guild coin reward");

        var state = new State();
        foreach (var q in new[] { type2Quest, jobRewardQuest, guildCoinQuest })
            state.ById[q.Id] = new QuestRecord(q.Id, 1, 0, 0, 0, false, false);

        var (h, c, model) = OpenDialog(quests, state, jobGroup: 10);

        // 1. Type-2 item condition quest: summary{i} slots created with iconType 0x11, flags 0x800, count 1
        c.SelectQuest(type2Quest.Id);
        int expectedType2 = 0;
        for (int i = 0; i < type2Quest.Conditions.Count; i++)
        {
            if (type2Quest.Conditions[i].Type != 2) continue;
            int itemId = (int)type2Quest.Conditions[i].Code.FirstValue;
            if (tables.Items.Get(itemId) == null) continue;
            expectedType2++;
            string bind = $"QuestDialog_summary{i}";
            Assert.That(model.ItemSlots.TryGetValue(bind, out var slot), Is.True, $"missing condition slot {bind} for quest {type2Quest.Id}");
            Assert.That(slot.Item.ItemId, Is.EqualTo(itemId));
            Assert.That(slot.Item.Count, Is.EqualTo(1u));
            Assert.That(slot.IconType, Is.EqualTo(0x11));
            Assert.That(slot.Flags, Is.EqualTo(0x800));
            // Verify UiController.GetBinding resolves the slot for Flash movie consumption
            Assert.That(c.GetBinding(bind), Is.Not.Null, $"GetBinding({bind}) returned null");
        }
        Assert.That(expectedType2, Is.GreaterThan(0));
        var prevSlots = model.ItemSlots.Keys.Where(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)).ToList();

        // 2. Job-specific choice reward quest: old slots cleared, only job 10 items bound
        c.SelectQuest(jobRewardQuest.Id);
        foreach (var old in prevSlots)
            Assert.That(model.ItemSlots.ContainsKey(old), Is.False, $"ClearOpened should remove previous slot {old}");
        var expected10 = jobRewardQuest.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(10)).ToList();
        for (int i = 0; i < expected10.Count; i++)
        {
            string bind = $"QuestDialog_reward{i}";
            Assert.That(model.ItemSlots.TryGetValue(bind, out var slot), Is.True, $"missing reward slot {bind} for quest {jobRewardQuest.Id}");
            Assert.That(slot.Item.ItemId, Is.EqualTo(expected10[i].ItemId));
            Assert.That(slot.IconType, Is.EqualTo(0x11));
            Assert.That(slot.Flags, Is.EqualTo(0x800));
        }
        var job10Ids = expected10.Select(r => r.ItemId).ToList();

        // Switch player job to 30 (Wizard) and re-select: bound items change to job 30's recommended set
        model.Player.JobGroup = 30;
        c.SelectQuest(jobRewardQuest.Id);
        var expected30 = jobRewardQuest.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(30)).ToList();
        var job30Ids = new List<int>();
        for (int i = 0; i < expected30.Count; i++)
        {
            string bind = $"QuestDialog_reward{i}";
            Assert.That(model.ItemSlots.TryGetValue(bind, out var slot), Is.True);
            job30Ids.Add(slot.Item.ItemId);
        }
        Assert.That(job30Ids, Is.Not.EqualTo(job10Ids), "choice rewards must filter by player job group (FUN_140748050)");

        // 3. Guild coin quest: coin item 0x1c9c6dd hosted after any choice rewards with guild coin count
        c.SelectQuest(guildCoinQuest.Id);
        int coinIndex = guildCoinQuest.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(30)).Count();
        string coinBind = $"QuestDialog_reward{coinIndex}";
        Assert.That(model.ItemSlots.TryGetValue(coinBind, out var coinSlot), Is.True, $"missing guild coin slot {coinBind} for quest {guildCoinQuest.Id}");
        Assert.That(coinSlot.Item.ItemId, Is.EqualTo(QuestDetail.GuildCoinItemId));
        Assert.That(coinSlot.Item.Count, Is.EqualTo((uint)quests.Rewards.GuildCoin(guildCoinQuest, new QuestRewards.Context(state.PlayerLevel, 0))));

        // 4. RefreshDetail clears all opened slots
        c.RefreshDetail();
        Assert.That(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)), Is.False,
            "RefreshDetail must call ClearOpened");

        // 5. Re-select then Close clears all opened slots
        c.SelectQuest(guildCoinQuest.Id);
        Assert.That(model.ItemSlots.ContainsKey(coinBind), Is.True);
        c.Close();
        Assert.That(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)), Is.False,
            "Close must call ClearOpened");
    }

    [Test]
    [GameData]
    public void UnloadingHostWithoutCloseClearsOpenedSlots()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = QuestTable.Load(packs, new[] { "en", "kr" }, LobbyFeatures.LocaleOf(packs),
            f => LobbyFeatures.IsEnabled(packs, f));

        QuestData picked = quests.Quests.FirstOrDefault(q =>
            q.Complete.GuildCoin > 0
            || q.Conditions.Any(c => c.Type == 2 && tables.Items.Get((int)c.Code.FirstValue) != null));
        Assert.That(picked, Is.Not.Null);

        var state = new State();
        state.ById[picked.Id] = new QuestRecord(picked.Id, 1, 0, 0, 0, false, false);

        var (h, c, model) = OpenDialog(quests, state, jobGroup: 10);
        c.SelectQuest(picked.Id);
        Assert.That(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)), Is.True,
            "selecting quest should host at least one QuestDialog_ slot");

        // Direct UiHost.Unload() without calling c.Close() must still release openedSlots via OnUnload()
        h.Unload();
        Assert.That(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)), Is.False,
            "UiHost.Unload() without Close() must clear QuestDialog_ item slots");
    }

    [Test]
    public void QuestDetailBindsType2SummaryAndRewardsInOrder()
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""90001"">
                <basic chapterID=""1"" questType=""1"" standardLevel=""10"" />
                <condition type=""npc"" code=""11000001"" value=""1"" />
                <condition type=""item_pickup"" code=""20000001"" value=""3"" />
                <completeReward guildCoin=""5"">
                    <v code=""13100001"" rank=""2"" count=""1"" />
                    <v code=""13200001"" rank=""1"" count=""2"" />
                </completeReward>
            </quest>
        </ms2>"));
        t.BuildIndexes();
        var state = new State();
        state.ById[90001] = new QuestRecord(90001, 1, 0, 0, 0, false, false);
        var log = new QuestLog(t, state);

        var bound = new List<(int Id, int Rarity, int Count, string Tag)>();
        var ctx = new QuestDetailContext
        {
            JobGroup = 10,
            ItemMatchesJob = (id, job) => id == 13100001 && job == 10,
            ItemRank = id => id == 20000001 ? 3 : 4,
            BindRewardIcon = (id, rarity, count, tag) => { bound.Add((id, rarity, count, tag)); return "QuestDialog_" + tag; },
        };

        var info = QuestDetail.Select(log, 90001, subTabFilter: 1, ctx);
        Assert.That(info, Is.Not.Null);

        var summary = (IReadOnlyList<object>)info["summary"];
        Assert.That(summary.Count, Is.EqualTo(2));
        Assert.That(((QuestInfoObject)summary[0])["binding"], Is.EqualTo(""));
        Assert.That(((QuestInfoObject)summary[1])["binding"], Is.EqualTo("QuestDialog_summary1"));

        var reward = (QuestInfoObject)info["reward"];
        var items = (IReadOnlyList<object>)reward["items"];
        Assert.That(items, Is.EqualTo(new object[] { "QuestDialog_reward0", "QuestDialog_reward1" }));
        Assert.That(bound, Is.EqualTo(new[]
        {
            (20000001, 3, 1, "summary1"),
            (13100001, 2, 1, "reward0"),
            (QuestDetail.GuildCoinItemId, 4, 5, "reward1"),
        }));
    }

    /// <summary>
    /// The setter lists of the dropped reward names over 5 quest switches (riyukuro/MS2Godot#221): ClearOpened drops each
    /// slot (DestroyItemInfoSlot -> Unk_NotifyContext::UnregisterBinding, notifycontext.cpp:190-197), which calls the
    /// setters with null and removes the BindData with its list (RemoveKey, :197); the movie then throws the old slot clips
    /// away without an unbind and binds the new ones. Every setter left under a QuestDialog_ name is an attached clip
    /// bound to that name, and each name holds one setter per such clip; the lists kept the thrown-away clips before (about
    /// 24 more per switch), and every unregister called them all again.
    /// </summary>
    /// <summary>A sword for beginners that the quest gives to every job: the journal shows it to a wizard too (GMS2 @0x140e1d720 lists the
    /// first reward list without a job test).</summary>
    [Test]
    [GameData("gms2")]
    public void ARewardForEverybodyIsShownToAJobItIsNotRecommendedFor()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = QuestTable.Load(packs, new[] { "en" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
        const int Quest = 10001700, Sword = 13000013;
        Assert.That(tables.Items.Get(Sword).IsJobRecommended(30), Is.False);
        var state = new State();
        state.ById[Quest] = new QuestRecord(Quest, 1, 0, 0, 0, false, false);
        var (_, c, model) = OpenDialog(quests, state, jobGroup: 30);
        c.SelectQuest(Quest);
        Assert.That(model.ItemSlots["QuestDialog_reward0"].Item.ItemId, Is.EqualTo(Sword));
        Assert.That(model.ItemSlots.Keys.Count(k => k.StartsWith("QuestDialog_reward", StringComparison.Ordinal)), Is.EqualTo(4));
    }

    [Test]
    [GameData]
    public void QuestSwitchesKeepOneSetterPerAttachedSlotClip()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = QuestTable.Load(packs, new[] { "en", "kr" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
        int Rewards(QuestData q) => q.Complete.Given(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(10)).Count();
        var picks = new List<QuestData>();
        picks.AddRange(quests.Quests.Where(q => Rewards(q) > 0).OrderByDescending(Rewards).Take(1));
        picks.AddRange(quests.Quests.Where(q => Rewards(q) == 1).Take(1));
        picks.AddRange(quests.Quests.Where(q => q.Conditions.Any(cd => cd.Type == 2 && tables.Items.Get((int)cd.Code.FirstValue) != null)).Take(1));
        Assert.That(picks, Has.Count.EqualTo(3));
        var state = new State();
        foreach (var q in picks) state.ById[q.Id] = new QuestRecord(q.Id, 1, 0, 0, 0, false, false);
        var (h, c, model) = OpenDialog(quests, state, jobGroup: 10);
        var bindings = (System.Collections.IDictionary)typeof(UiHost)
            .GetField("bindings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(h)!;
        int bound = 0, firstTotal = -1;
        var bad = new List<string>();
        foreach (var id in new[] { picks[0].Id, picks[1].Id, picks[2].Id, picks[0].Id, picks[1].Id })
        {
            c.SelectQuest(id);
            for (int i = 0; i < 5; i++) h.Player.Tick();
            int total = 0;
            foreach (System.Collections.DictionaryEntry e in bindings)
            {
                var name = (string)e.Key;
                if (!name.StartsWith("QuestDialog_", StringComparison.Ordinal)) continue;
                int setters = 0, attached = 0;
                foreach (var b in (System.Collections.IEnumerable)e.Value!)
                {
                    setters++;
                    var clip = ((ValueTuple<object, object>)b).Item2;
                    if (Ms2.Avm2.Rt.IsNullish(clip) || h.Get(clip, "binding")?.ToString() != name || Ms2.Avm2.Rt.IsNullish(h.Get(clip, "parent"))) continue;
                    attached++;
                    if (model.ItemSlots.ContainsKey(name) && Ms2.Avm2.Rt.IsNullish(h.Get(clip, "data"))) bad.Add($"quest {id}: {name} is registered but its clip holds no item");
                }
                total += setters;
                bound += attached;
                if (setters != attached) bad.Add($"quest {id}: {name} has {setters} setters for {attached} attached clips");
            }
            if (id == picks[0].Id && firstTotal < 0) firstTotal = total;
            else if (id == picks[0].Id) Assert.That(total, Is.EqualTo(firstTotal), $"quest {id} again: the QuestDialog_ setters grew");
            TestContext.Out.WriteLine($"quest {id}: {total} QuestDialog_ setters");
        }
        Assert.That(bound, Is.GreaterThan(0), "no slot clip was bound");
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>A reward the files have no row for (two quests of the Chinese files) is shown under its number, not left out.</summary>
    [Test]
    [GameData]
    public void ARewardWithoutDataIsShown()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var quests = QuestTable.Load(packs, new[] { "en", "kr" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
        var quest = quests.Quests.First(q => q.Conditions.Count > 0 && q.Complete.ChoiceRewards.Count == 0 && q.Complete.GuildCoin == 0);
        int id = Enumerable.Range(20100900, 1000).First(x => GameTables.Shared(packs, "en").Items.Get(x) == null);
        quest.Complete.ChoiceRewards.Add(new QuestRewardItem(id, 1, 5));
        var state = new State();
        state.ById[quest.Id] = new QuestRecord(quest.Id, 1, 0, 0, 0, false, false);
        var (_, c, model) = OpenDialog(quests, state, jobGroup: 10);
        c.SelectQuest(quest.Id);
        Assert.That(model.ItemSlots.TryGetValue("QuestDialog_reward0", out var slot), Is.True);
        Assert.That((slot.Item.ItemId, slot.Item.Count, model.Tables.ItemName(id)), Is.EqualTo((id, 5u, id.ToString())));
    }
}
