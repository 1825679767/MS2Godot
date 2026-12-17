using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIChapterBook (0x4f37, uichapterbook.cpp) and CChapterBookTable (Table/chapterBook.xml), opened by the story quest's
/// DecodeStart (a chapter's prologue quest) and Complete (a chapter's epilogue quest whose prologue is rewarded)
/// (stringtable.cpp:174-240), over MS2_DATA (KMS2_DEV or KMS2) and MS2_GMS2_DATA (GMS2).
/// </summary>
[NonParallelizable]
[DataFixture]
public class ChapterBookTests
{
    static List<string> AllTexts(AsDisplayObject o)
    {
        var l = new List<string>();
        void Walk(AsDisplayObject d)
        {
            if (d is AsTextField t && !string.IsNullOrEmpty(t.Text)) l.Add($"{t.InstanceName}={t.Text}");
            if (d is AsContainer c) foreach (var k in c.Children) Walk(k);
        }
        Walk(o);
        return l;
    }

    sealed class State : IQuestState
    {
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => new List<Ms2.Quest.QuestRecord>();
        public Ms2.Quest.QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class Rig
    {
        public readonly QuestBook Book = new();
        public readonly QuestNotices Notices;
        public readonly List<string> Log = new();
        public Rig(QuestTable table, ChapterBookTable books, bool feature = true)
        {
            var state = new State();
            Notices = new QuestNotices(table, Book, () => state)
            {
                Banner = (t, s, ms) => Log.Add("banner"),
                ChapterBooks = books,
                ChapterBookEnabled = () => feature,
                OpenChapterBook = (id, epilogue) => Log.Add((epilogue ? "epilogue " : "prologue ") + id),
                ShowExpToast = (e, b) => Log.Add("exp"),
                ShowMoneyToast = (m, b) => Log.Add("money"),
                ShowItemToast = (i, c) => Log.Add("item"),
                PlayerLevel = () => 50,
            };
            // as HudScene.QuestEvents: Started and Rewarded run the story quest's texts, then the base class's ShowRewards
            Book.Started += Notices.Started;
            Book.Rewarded += Notices.Rewarded;
        }
        public void Start(int id, int goals = 0) => Book.Apply(new QuestMessage.Start(id, 1, false, new long[goals]));
        public void Complete(int id) => Book.Apply(new QuestMessage.Complete(id, 1, 2));
    }

    /// <summary>The rows with quests: the data's test row 14 ("Test Job Rank Points") has prologue 0 and epilogue 0, no quest opens it.</summary>
    static IEnumerable<ChapterBookTable.Book> WithQuests(ChapterBookTable t) => t.Books.Where(b => b.Prologue != 0 && b.Epilogue != 0);

    static QuestTable Quests(PackSet packs, string region) => QuestTable.Load(packs, new[] { "en" }, region, _ => true);

    /// <summary>CChapterBookTable::Load over every row: unique ids and prologues (FindIdByPrologue walks a hash map, so a repeated
    /// prologue would make the page depend on its order), the chapter's name and closing text, rewards the page can show, and
    /// the prologue and epilogue quests in the client's quest table as story quests.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryChapterBookRowIsCompleteAndItsQuestsAreStoryQuests(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = Quests(packs, region);
        var books = tables.ChapterBooks;
        Assert.That(books.Count, Is.GreaterThan(20), "the table is read");
        var problems = new List<string>();
        int skill = 0, stat = 0, item = 0;
        Assert.That(books.Books.Count(b => b.Prologue == 0 && b.Epilogue == 0), Is.LessThanOrEqualTo(1), "only the test row has no quests");
        Assert.That(books.Books.Count(b => (b.Prologue == 0) != (b.Epilogue == 0)), Is.EqualTo(0), "a row has both quests or neither");
        foreach (var b in WithQuests(books))
        {
            if (books.FindIdByPrologue(b.Prologue) != b.Id) problems.Add($"{b.Id}: prologue {b.Prologue} is also another row's");
            if (tables.ChapterBookName(b.Id).Length == 0) problems.Add($"{b.Id}: no name");
            if (tables.ChapterBookDesc(b.Id).Length == 0) problems.Add($"{b.Id}: no closing text");
            if (tables.ChapterBookName(b.Id).Contains('$') || tables.ChapterBookDesc(b.Id).Contains("$npc:")) problems.Add($"{b.Id}: object words left in the text");
            foreach (var q in new[] { b.Prologue, b.Epilogue })
                if (quests.Quest(q) is not { } d) problems.Add($"{b.Id}: quest {q} is not in the quest table");
                else if (!QuestNotices.IsStoryQuest(d.Type)) problems.Add($"{b.Id}: quest {q} is type {d.Type}, not a story quest");
            foreach (var r in b.Rewards)
            {
                if (r.Type == 1) { item++; if (tables.Items.Get(r.ItemId) == null) problems.Add($"{b.Id}: item {r.ItemId} has no data"); if (r.Count <= 0) problems.Add($"{b.Id}: item count {r.Count}"); }
                else if (r.Type == 3) { skill++; if (r.Value <= 0) problems.Add($"{b.Id}: skill points {r.Value}"); }
                else if (r.Type == 2) { stat++; if (r.Value <= 0) problems.Add($"{b.Id}: stat points {r.Value}"); }
            }
        }
        TestContext.Out.WriteLine($"{region}: {books.Count} books, {skill} skill point, {stat} stat point and {item} item rewards");
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
        Assert.That(skill + stat + item, Is.GreaterThan(0));
    }

    /// <summary>CStoryQuest::DecodeStart for every quest of the table: a story quest that is a chapter's prologue opens its page
    /// (before ShowRewards(0)), any other opens nothing; with feature 100 off nothing opens.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestStartOpensTheChapterBookOnlyForAPrologue(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = Quests(packs, region);
        int opened = 0;
        var bad = new List<string>();
        foreach (var d in quests.Quests)
        {
            var rig = new Rig(quests, tables.ChapterBooks);
            rig.Start(d.Id, d.Conditions.Count);
            int book = QuestNotices.IsStoryQuest(d.Type) ? tables.ChapterBooks.Books.Where(b => b.Prologue == d.Id).Select(b => b.Id).FirstOrDefault() : 0;
            var want = book != 0 ? new[] { "prologue " + book } : Array.Empty<string>();
            var got = rig.Log.Where(l => l.StartsWith("prologue") || l.StartsWith("epilogue")).ToArray();
            if (!got.SequenceEqual(want)) bad.Add($"{d.Id}: {string.Join(",", got)} want {string.Join(",", want)}");
            if (book != 0) opened++;
            var off = new Rig(quests, tables.ChapterBooks, feature: false);
            off.Start(d.Id, d.Conditions.Count);
            if (off.Log.Any(l => l.StartsWith("prologue"))) bad.Add($"{d.Id}: opens with feature 100 off");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(opened, Is.EqualTo(WithQuests(tables.ChapterBooks).Count()), "every chapter's prologue quest opens its page");
    }

    /// <summary>CStoryQuest::Complete for every chapter: with its prologue rewarded the epilogue quest opens the page, after the
    /// banner and before ShowRewards(1); without it nothing opens (GetChapterBookIdByEpilogue).</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryEpilogueCompleteOpensTheChapterBookOnlyWithItsPrologueRewarded(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = Quests(packs, region);
        var bad = new List<string>();
        int withRewards = 0;
        foreach (var b in WithQuests(tables.ChapterBooks))
        {
            var d = quests.Quest(b.Epilogue);
            var alone = new Rig(quests, tables.ChapterBooks);
            alone.Start(b.Epilogue, d.Conditions.Count); alone.Log.Clear();
            alone.Complete(b.Epilogue);
            if (alone.Log.Any(l => l.StartsWith("epilogue"))) bad.Add($"{b.Id}: epilogue {b.Epilogue} opens without its prologue rewarded");
            var rig = new Rig(quests, tables.ChapterBooks);
            rig.Start(b.Prologue, quests.Quest(b.Prologue).Conditions.Count);
            rig.Complete(b.Prologue);
            rig.Start(b.Epilogue, d.Conditions.Count); rig.Log.Clear();
            rig.Complete(b.Epilogue);
            int first = tables.ChapterBooks.Books.Where(o => o.Epilogue == b.Epilogue && o.Prologue == b.Prologue).Min(o => o.Id);
            int at = rig.Log.IndexOf("epilogue " + first);
            if (at < 0) { bad.Add($"{b.Id}: no page, log {string.Join(",", rig.Log)}"); continue; }
            int banner = rig.Log.IndexOf("banner");
            if (d.CompleteUiEffect != -1 && banner > at) bad.Add($"{b.Id}: the banner comes after the page");
            int rewardAt = rig.Log.FindIndex(l => l is "exp" or "money" or "item");
            if (rewardAt >= 0) { withRewards++; if (rewardAt < at) bad.Add($"{b.Id}: ShowRewards(1) before the page"); }
            var off = new Rig(quests, tables.ChapterBooks, feature: false);
            off.Start(b.Prologue, 0); off.Complete(b.Prologue); off.Start(b.Epilogue, d.Conditions.Count); off.Log.Clear(); off.Complete(b.Epilogue);
            if (off.Log.Any(l => l.StartsWith("epilogue"))) bad.Add($"{b.Id}: opens with feature 100 off");
        }
        TestContext.Out.WriteLine($"{region}: {withRewards} epilogue quests with toasts after the page");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    static (UiHost H, ChapterBookController C, Ms2.Avm2.Flash.Player P, Runtime Rt) Open(PackSet packs, UiModel model, int prologue, int epilogue, Func<RewardNotifyController> notify = null)
    {
        var c = new ChapterBookController { Prologue = prologue, Epilogue = epilogue };
        if (notify != null) c.RewardNotify = notify;
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (h, c, p, rt);
    }

    /// <summary>OnLoadComplete for every chapter: the prologue page gets the chapter's name (setPrologue(name, 5000)); the
    /// epilogue page the name, the closing text with the value words replaced and each reward's name (setEpilogue).</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryChapterShowsItsNameAndItsEpilogueRewards(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.Name = "Tester";
        var bad = new List<string>();
        foreach (var b in tables.ChapterBooks.Books)
        {
            var (h, c, p, rt) = Open(packs, model, b.Id, 0);
            var texts = AllTexts(p.Stage);
            if (!texts.Contains("textField=" + tables.ChapterBookName(b.Id))) bad.Add($"{b.Id}: the prologue page lacks the name: {string.Join(" | ", texts.Select(t => t.Length > 40 ? t[..40] : t))}");
            if (rt.Errors.Count > 0) bad.Add($"{b.Id}: prologue errors {string.Join("; ", rt.Errors)}");
            (h, c, p, rt) = Open(packs, model, 0, b.Id);
            texts = AllTexts(p.Stage);
            string story = tables.ReservedWords.ReplaceValueWords(tables.ChapterBookDesc(b.Id), "Tester");
            if (!texts.Contains("story=" + story)) bad.Add($"{b.Id}: the epilogue page lacks its text");
            if (!texts.Contains("textField=" + tables.ChapterBookName(b.Id))) bad.Add($"{b.Id}: the epilogue page lacks the name");
            foreach (var r in b.Rewards)
            {
                string name = r.Type switch
                {
                    1 => tables.ItemName(r.ItemId),
                    3 => ClientFormat.Format(tables.Common(r.Kind == 2 ? "s_achieve_reward_skill_point_sub_1" : "s_chapterbook_skill_point"), r.Value),
                    _ => ClientFormat.Format(tables.Common("s_chapterbook_stat_point"), r.Value),
                };
                if (!texts.Contains("rewardName=" + name)) bad.Add($"{b.Id}: reward {r.Type} \"{name}\" is not on the page");
            }
            if (rt.Errors.Count > 0) bad.Add($"{b.Id}: epilogue errors {string.Join("; ", rt.Errors)}");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    /// <summary>The prologue page closes itself: setPrologue(name, 5000) (uichapterbook.cpp OnLoadComplete) leaves the page up for
    /// its time, then the movie calls onHide, which hides it and lets the reward notify's toasts through (vfunc_28). Without that
    /// call the toasts that BlockToasts held back would never show.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheProloguePageHidesItselfAfterItsTime(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var nc = new RewardNotifyController { ItemOf = tables.Items.Get, Block = true };
        var book = WithQuests(tables.ChapterBooks).First();
        var (h, c, p, rt) = Open(packs, model, book.Id, 0, () => nc);
        int hidden = 0;
        c.Hidden += () => hidden++;
        double ms = 10 * 1000.0 / p.FrameRate;                  // the ticks Open ran
        while (hidden == 0 && ms < 30_000) { p.Tick(); ms += 1000.0 / p.FrameRate; }
        Assert.That(hidden, Is.EqualTo(1), $"onHide by 30 s; errors: {string.Join("; ", rt.Errors)}");
        Assert.That(ms, Is.GreaterThanOrEqualTo(ChapterBookController.PrologueMilliseconds), "not before the page's time");
        Assert.That(nc.Block, Is.False, "the toasts are let through");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The page's keys (vfunc_2 / vfunc_3, uichapterbook.cpp:195-203): taken as the host shows it, given back by the movie's own
    /// onHide, for a prologue and an epilogue page of every chapter. A cut scene's layer (0x4e58) taken meanwhile stays held through the
    /// book's onHide, in either order of the two, and the move channel is free only after both have let go.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryChapterBookHoldsTheOwnPcUntilItsOnHide(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var bad = new List<string>();
        uint flags = 0;
        KeyInput.Shared.LocalPcFlag = block => { if (block) flags |= KeyInputLayers.MoveStateFlag; else flags &= ~KeyInputLayers.MoveStateFlag; };
        string State() => $"move {KeyInput.Shared.MoveHeld} attack {KeyInput.Shared.AttackHeld} mode {KeyInput.ActionKeyMode} flags {flags:x}";
        foreach (var b in tables.ChapterBooks.Books)
        {
            foreach (bool epilogue in new[] { false, true })
            {
                var (h, c, p, rt) = Open(packs, model, epilogue ? 0 : b.Id, epilogue ? b.Id : 0, () => null);
                string what = $"{b.Id} {(epilogue ? "epilogue" : "prologue")}";
                c.Show();
                if (State() != $"move True attack True mode 0 flags {KeyInputLayers.MoveStateFlag:x}") bad.Add($"{what}: shown: {State()}");
                // a cut scene over the book (its layer), the book's own close: the cut scene keeps the pc
                KeyInput.Channels(false, KeyLayerHold.Move, 0x4e58);
                c.OnCallback("onHide", System.Array.Empty<object>());
                if (!KeyInput.Shared.MoveHeld || flags != KeyInputLayers.MoveStateFlag || KeyInput.Shared.AttackHeld) bad.Add($"{what}: book closed over a cut scene: {State()}");
                KeyInput.Channels(true, KeyLayerHold.Move, 0x4e58);
                if (State() != "move False attack False mode 1 flags 0") bad.Add($"{what}: both gone: {State()}");
                // the page that is closed once more (the movie's onHide runs twice, or a hide after it) takes nothing and gives nothing
                c.OnCallback("onHide", System.Array.Empty<object>());
                c.Hide();
                if (State() != "move False attack False mode 1 flags 0") bad.Add($"{what}: closed twice: {State()}");
                // the cut scene first, the book inside it
                KeyInput.Channels(false, KeyLayerHold.Move, 0x4e58);
                c.Show();
                KeyInput.Channels(true, KeyLayerHold.Move, 0x4e58);
                if (!KeyInput.Shared.MoveHeld || !KeyInput.Shared.AttackHeld) bad.Add($"{what}: cut scene ended inside the book: {State()}");
                c.OnCallback("onHide", System.Array.Empty<object>());
                if (State() != "move False attack False mode 1 flags 0") bad.Add($"{what}: cut scene then book, both gone: {State()}");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    /// <summary>The movie's onHide: the epilogue's rewards go to the reward notify and the chat (kind 0x14), both ids reset, the
    /// page hides and the reward notify's toasts are let through. A prologue hands out nothing.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void HidingTheEpilogueHandsItsRewardsToTheNotifyAndTheChat(string variable, string region)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var nc = new RewardNotifyController { ItemOf = tables.Items.Get, OriginalToasts = true };
        // the client's one-toast-per-reward queue: with our counted toasts a repeat of an item already waiting (from an
        // earlier book here) joins that toast as xN instead of adding one, so the per-book count would read short
        var (nrt, np) = TestData.Movies(packs).Open(nc.Movie, r => r.Budget = 20_000_000);
        np.StageW = 1280; np.StageH = 720;
        var nh = new UiHost(np, nc, model);
        Assert.That(nh.Load(), Is.True, "notify load");
        var bad = new List<string>();
        int toasts = 0;
        foreach (var b in tables.ChapterBooks.Books)
        {
            nc.Block = true;
            int before = nc.Pending;
            var lines = new List<string>();
            var (h, c, p, rt) = Open(packs, model, 0, b.Id, () => nc);
            c.Line = (t, k) => lines.Add($"{k} {t}");
            int hidden = 0;
            c.Hidden += () => hidden++;
            Assert.That(c.OnCallback("onHide", System.Array.Empty<object>()), Is.True);
            int want = b.Rewards.Count;
            toasts += want;
            if (nc.Pending - before != want) bad.Add($"{b.Id}: {nc.Pending - before} toasts, want {want}");
            var wantLines = b.Rewards.Where(r => r.Type is 2 or 3).Select(r => r.Type == 3
                ? $"20 {ClientFormat.Format(tables.Common(r.Kind == 2 ? "s_reward_notify_skill_point_sub_1" : "s_reward_notify_skill_point"), r.Value)}"
                : $"20 {ClientFormat.Format(tables.Common("s_reward_notify_stat_point"), r.Value)}").ToList();
            if (!lines.SequenceEqual(wantLines)) bad.Add($"{b.Id}: chat lines {string.Join(" / ", lines)} want {string.Join(" / ", wantLines)}");
            if (hidden != 1 || c.Epilogue != 0 || c.Prologue != 0) bad.Add($"{b.Id}: hidden {hidden}, ids {c.Prologue}/{c.Epilogue}");
            if (nc.Block) bad.Add($"{b.Id}: the toasts stay blocked");
        }
        // a prologue hands nothing out
        nc.Block = true;
        int pending = nc.Pending;
        var (h2, c2, p2, rt2) = Open(packs, model, tables.ChapterBooks.Books.First().Id, 0, () => nc);
        c2.OnCallback("onHide", System.Array.Empty<object>());
        if (nc.Pending != pending) bad.Add("a prologue's hide queued toasts");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(toasts, Is.GreaterThan(0));
    }
}
