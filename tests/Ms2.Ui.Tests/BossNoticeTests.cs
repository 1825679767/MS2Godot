using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world share info's boss notice (OnWorldShareInfo, scenestategame.cpp:9756-9784): its checks, the option check
/// (FUN_14125c5d0), UISidePopupTalk's 60 s throttle and BossRegen popup, and the whisper dialog's system whisper with its
/// chat line, swept over every scheduled field boss on the data (needs MS2_DATA).
/// </summary>
[DataFixture]
public class BossNoticeTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static NpcTable npcs { get => npcsBySet.Value; set => npcsBySet.Value = value; }
    static readonly PerDataSet<NpcTable> npcsBySet = new();
    static QuestTable quests { get => questsBySet.Value; set => questsBySet.Value = value; }
    static readonly PerDataSet<QuestTable> questsBySet = new();

    /// <summary>The field bosses the world boss schedule starts: the npcs of the server time event table's boss entries
    /// (timeEventData type boss). The client data has no list of them, so it is kept here.</summary>
    static readonly int[] ScheduledFieldBosses =
    {
        23000001, 23000009, 23000012, 23000013, 23000017, 23000018, 23000019, 23000020, 23000024, 23000026, 23000029,
        23000034, 23000035, 23000045, 23000047, 23000054, 23000057, 23000094, 23000099,
    };

    const int ArmoredChecky = 23000094;

    static void Data()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
        npcs = NpcTable.For(packs, "en");
        quests = QuestTable.Load(packs, new[] { "en" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
    }

    sealed class State : IQuestState
    {
        public readonly SortedDictionary<int, QuestRecord> ById = new();
        public IReadOnlyList<QuestRecord> Records => ById.Values.ToList();
        public QuestRecord Get(int questId) => ById.GetValueOrDefault(questId);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 1;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
        public void Add(int id, int state) => ById[id] = new QuestRecord(id, state, 0, 0, 0, false, false);
    }

    // ---- the option check (FUN_14125c5d0) ----------------------------------------------------------------------------

    static (bool, int, int) Check(int option, int quest, int? player, int? npc, int abs = 5)
    {
        bool ok = BossNotice.Check(option, 7, _ => quest, player, npc, abs, out int type, out int value);
        return (ok, type, value);
    }

    [Test]
    public void OptionOneAnnouncesOnlyAQuestTarget()
    {
        Assert.That(Check(1, 0, 60, 60), Is.EqualTo((false, 2, 0)), "no quest: never, whatever the levels");
        Assert.That(Check(1, 1234, null, null), Is.EqualTo((true, 1, 1234)), "the quest needs no player or npc data");
    }

    [Test]
    public void OptionTwoAndUnknownOptionsNeverAnnounce()
    {
        foreach (int option in new[] { 2, 3, -1 })
        {
            Assert.That(Check(option, 1234, 60, 60), Is.EqualTo((false, 2, 0)), $"option {option}");
            Assert.That(Check(option, 0, 60, 60), Is.EqualTo((false, 2, 0)), $"option {option}");
        }
    }

    [Test]
    public void OptionZeroAnnouncesAQuestTargetThenByLevel()
    {
        Assert.That(Check(0, 99, 1, 80), Is.EqualTo((true, 1, 99)), "a quest target passes first, as type 1");
        Assert.That(Check(0, 0, null, 30), Is.EqualTo((false, 2, 0)), "no local player");
        Assert.That(Check(0, 0, 30, null), Is.EqualTo((false, 2, 0)), "no npc data");
        // level 50 or more: the player must be 50 or more too, no gap check
        Assert.That(Check(0, 0, 50, 80), Is.EqualTo((true, 0, 0)));
        Assert.That(Check(0, 0, 49, 50), Is.EqualTo((false, 2, 0)));
        Assert.That(Check(0, 0, 90, 50), Is.EqualTo((true, 0, 0)));
        // under 50: within the abs level either way, inclusive
        Assert.That(Check(0, 0, 35, 30), Is.EqualTo((true, 0, 0)));
        Assert.That(Check(0, 0, 25, 30), Is.EqualTo((true, 0, 0)));
        Assert.That(Check(0, 0, 36, 30), Is.EqualTo((false, 2, 0)));
        Assert.That(Check(0, 0, 24, 30), Is.EqualTo((false, 2, 0)));
        Assert.That(Check(0, 0, 31, 30, abs: 1), Is.EqualTo((true, 0, 0)), "the data's BossNotifyAbsLevel 1");
        Assert.That(Check(0, 0, 32, 30, abs: 1), Is.EqualTo((false, 2, 0)));
        Assert.That(Check(0, 0, 60, 49), Is.EqualTo((false, 2, 0)), "a player over 50 is still gap-checked for a lower npc");
    }

    // ---- OnWorldShareInfo's checks -------------------------------------------------------------------------------------

    static BossNotice Passing() => new()
    {
        BossNotify = _ => true, TilePublic = _ => true, Visited = _ => true, SpecialField = () => false,
        DisplayOption = () => 0, PlayerLevel = () => 30, NpcLevel = _ => 30,
    };

    [Test]
    public void EveryCheckOfTheWorldShareInfoMustPass()
    {
        Assert.That(Passing().Accept(1, 2, out int type, out _), Is.True);
        Assert.That(type, Is.Zero);
        var cases = new (string, Action<BossNotice>)[]
        {
            ("no bossNotify", n => n.BossNotify = _ => false),
            ("the world map tile is not public", n => n.TilePublic = _ => false),
            ("the field is not visited", n => n.Visited = _ => false),
            ("the player is in a special field", n => n.SpecialField = () => true),
            ("the option is none", n => n.DisplayOption = () => 2),
        };
        foreach (var (why, change) in cases)
        {
            var n = Passing();
            change(n);
            Assert.That(n.Accept(1, 2, out _, out _), Is.False, why);
        }
        Assert.That(Passing().Accept(1, 2, out _, out _, out string passed), Is.True);
        Assert.That(passed, Is.Null, "a shown notice has no refusing check");
        var asked = new List<int>();
        var f = Passing();
        f.TilePublic = id => { asked.Add(id); return true; };
        f.Visited = id => { asked.Add(-id); return true; };
        f.Accept(1, 2000, out _, out _);
        Assert.That(asked, Is.EqualTo(new[] { 2000, -2000 }), "the tile and the visit are the notice's field");
    }

    [Test]
    public void ARefusedNoticeNamesTheFirstCheckThatRefusedIt()
    {
        var cases = new (string, Action<BossNotice>)[]
        {
            ("no bossNotify", n => { n.BossNotify = _ => false; n.TilePublic = _ => false; }),
            ("world map tile not public", n => { n.TilePublic = _ => false; n.Visited = _ => false; }),
            ("field not visited", n => { n.Visited = _ => false; n.SpecialField = () => true; }),
            ("player in a special field", n => { n.SpecialField = () => true; n.DisplayOption = () => 2; }),
            ("option 2 check", n => n.DisplayOption = () => 2),
            ("option 1 check", n => n.DisplayOption = () => 1),
            ("option 0 check", n => { n.PlayerLevel = () => 60; n.NpcLevel = _ => 15; }),
        };
        foreach (var (reason, change) in cases)
        {
            var n = Passing();
            change(n);
            Assert.That(n.Accept(1, 2, out _, out _, out string rejected), Is.False, reason);
            Assert.That(rejected, Is.EqualTo(reason));
        }
    }

    // ---- UISidePopupTalk::vfunc_1 and the whisper --------------------------------------------------------------------

    [Test]
    public void TheSidePopupThrottlesAnNpcForSixtySeconds()
    {
        long now = 1000;
        var whispers = new List<int>();
        var c = new SidePopupTalkController { Ticks = () => now, SystemWhisper = (npc, _, _, _) => whispers.Add(npc) };
        c.NotifyBoss(5, 0, 0, 0);
        c.NotifyBoss(5, 0, 0, 0);
        c.NotifyBoss(6, 0, 0, 0);
        Assert.That((whispers, c.LastNotify), Is.EqualTo((new List<int> { 5, 6 }, "system whisper")));
        now += 60000;
        c.NotifyBoss(5, 0, 0, 0);
        Assert.That(c.LastNotify, Is.EqualTo("throttled"), "60 s exactly is still inside");
        now += 1;
        c.NotifyBoss(5, 0, 0, 0);
        Assert.That(whispers, Is.EqualTo(new[] { 5, 6, 5 }));
    }

    [Test]
    public void TheSystemWhisperKeepsItsOwnCooldownAndNeedsNpcData()
    {
        long now = 0;
        var lines = new List<string>();
        var w = new SystemWhisperNotice
        {
            Ticks = () => now, NpcDisplayName = id => $"n{id}", Portrait = id => id == 9 ? null : "p",
            Common = id => id switch { 0x5eb => "{0} up", 0x5ec => "[{0:02d}:{1:02d}] {2} up", 0x5ed => " ({0})", _ => "" },
            QuestTitle = id => id == 77 ? "Hunt" : null, ChatLine = lines.Add,
        };
        w.Add(9, 0, 0, 0);
        Assert.That(lines, Is.Empty, "no npc data: nothing");
        w.Add(1, 0, 1, 77);
        Assert.That(w.LastWhisper, Is.EqualTo("n1 up (Hunt)"));
        var t = MsTime.LocalTm(0);
        Assert.That(lines[^1], Is.EqualTo($"[{t.Hour:D2}:{t.Minute:D2}] n1 up (Hunt)"));
        w.Add(1, 0, 0, 0);
        Assert.That(lines, Has.Count.EqualTo(1), "60 s cooldown per npc");
        w.Add(2, 0, 1, 78);
        Assert.That(w.LastWhisper, Is.EqualTo("n2 up"), "type 1 with a quest without data: no quest text");
        w.Add(3, 0, 0, 77);
        Assert.That(w.LastWhisper, Is.EqualTo("n3 up"), "type 0: no quest text");
        now = 60001;
        w.Add(1, 0, 0, 0);
        Assert.That(lines, Has.Count.EqualTo(4));
        w.Loaded = () => false;
        w.Add(4, 0, 0, 0);
        Assert.That(lines, Has.Count.EqualTo(4), "the dialog is not loaded");
    }

    // ---- every scheduled field boss on the data ----------------------------------------------------------------------

    [Test]
    [GameData]
    public void TheTableHasArmoredCheckysBossRegenPopup()
    {
        Data();
        var rows = tables.SidePopupTalk.Rows.Where(r => r.Kind == SidePopupTalkTable.BossRegen).ToList();
        Assert.That(rows.Select(r => r.Key), Is.EqualTo(new[] { (uint)ArmoredChecky }), "the data's one BossRegen row");
        var p = rows[0].Param;
        Assert.That((p.Kind, p.Icon, p.Duration, p.Sound, p.Scripts), Is.EqualTo((0, "Neirin_surprise", 10000, "ko/Npc/00002113", new[] { 93000158 })));
        // the client's string load replaces the object word with the npc's name
        var popup = tables.SidePopupScript(93000158);
        Assert.That(tables.NpcName(23000094), Is.Not.Empty);
        Assert.That(popup, Does.Contain(tables.NpcName(23000094)));
        Assert.That(popup, Does.Not.Contain("$npcName"));
        Assert.That(tables.BossNotifyAbsLevel, Is.EqualTo(1), "Constants BossNotifyAbsLevel");
    }

    [Test]
    [GameData]
    public void EveryScheduledFieldBossIsAnnounced()
    {
        Data();
        var (rt, player) = (default(Runtime), default(Player));
        var popups = new List<IDictionary<string, object>>();
        var lines = new List<string>();
        var whispers = new SystemWhisperNotice
        {
            NpcDisplayName = tables.ReservedWords.NpcDisplayName,
            Portrait = id => npcs.Find(id) is { } row ? row.Portrait ?? "" : null,
            QuestTitle = id => quests.Quest(id) != null ? quests.QuestName(id) : null,
            ReplaceValueWords = t => tables.ReservedWords.ReplaceValueWords(t, "Me"),
            Common = tables.Common,
            ChatLine = lines.Add,
        };
        var c = new SidePopupTalkController
        {
            ReplaceObjectAndValueWords = t => tables.ReservedWords.ReplaceValueWords(tables.ReservedWords.ReplaceObjectWords(t), "Me"),
            SoundState = () => (false, 1f),
            Table = tables.SidePopupTalk,
            FieldId = () => 2000062,
            ScriptText = tables.SidePopupScript,
            RandomIndex = _ => 0,
            SystemWhisper = whispers.Add,
        };
        (rt, player) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1920; player.StageH = 1080;
        var host = new UiHost(player, c, new UiModel(tables));
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) player.Tick();
        long time = 1_700_000_000;
        var t = MsTime.LocalTm(time);
        string chat = tables.Common(0x5ec);
        Assert.That(chat, Does.Contain("{2}"), "s_quest_boss_notify_chat");
        foreach (int boss in ScheduledFieldBosses)
        {
            var row = npcs.Find(boss);
            Assert.That(row, Is.Not.Null, $"{boss} has npc data");
            Assert.That(row.BossNotify, Is.True, $"{boss} is a boss notify npc");
            var notice = new BossNotice
            {
                BossNotify = id => npcs.Find(id) is { BossNotify: true },
                TilePublic = _ => true, Visited = _ => true,
                PlayerLevel = () => row.Level, NpcLevel = id => npcs.Find(id)?.Level,
                AbsLevel = tables.BossNotifyAbsLevel,
            };
            Assert.That(notice.Accept(boss, 2000062, out int type, out int value), Is.True, $"{boss} at its own level");
            Assert.That((type, value), Is.EqualTo((0, 0)));
            int before = lines.Count;
            c.NotifyBoss(boss, time, type, value);
            string name = tables.ReservedWords.NpcDisplayName(boss);
            Assert.That(name, Is.Not.Empty);
            if (boss == ArmoredChecky)
            {
                Assert.That(c.LastNotify, Is.EqualTo("popup"), "the table's BossRegen popup");
                Assert.That(lines, Has.Count.EqualTo(before), "no whisper beside the popup");
                var m = c.LastPopup;
                Assert.That(m["illust"], Is.EqualTo("Neirin_surprise"));
                Assert.That((string)m["msg"], Does.Contain(tables.ReservedWords.Lookup("npcname", boss)));
                Assert.That((string)m["msg"], Does.Not.Contain("$"), "script 93000158 with its words replaced");
            }
            else
            {
                Assert.That(c.LastNotify, Is.EqualTo("system whisper"), $"{boss}: no popup row");
                Assert.That(lines, Has.Count.EqualTo(before + 1), $"{boss} has a chat line");
                Assert.That(lines[^1], Does.StartWith($"[{t.Hour:D2}:{t.Minute:D2}] {name}"));
                Assert.That(lines[^1], Does.Not.Contain("{"));
                Assert.That(whispers.LastWhisper, Does.Contain(name));
            }
        }
        for (int i = 0; i < 10; i++) player.Tick();
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AStartedQuestOnAFieldBossAddsItsTitle()
    {
        Data();
        int found = 0;
        foreach (int boss in ScheduledFieldBosses)
        {
            var targets = quests.Quests.Where(q => (QuestCommon.InMainQuestMap(q) || q.Type == 3)
                && q.Conditions.Any(k => ConditionTypes.IsNpcKind(k.Type) && k.Code.Matches(boss))).Select(q => q.Id).ToList();
            if (targets.Count == 0) continue;
            found++;
            int quest = targets.Max();
            var state = new State();
            Assert.That(QuestCommon.NpcTargetQuest(quests, state, boss), Is.Zero, "no records");
            state.Add(quest, 2);
            Assert.That(QuestCommon.NpcTargetQuest(quests, state, boss), Is.Zero, $"{quest} done: not a target");
            state.Add(quest, 1);
            Assert.That(QuestCommon.NpcTargetQuest(quests, state, boss), Is.EqualTo(quest), $"{boss}: started {quest}");
            Assert.That(BossNotice.Check(1, boss, id => QuestCommon.NpcTargetQuest(quests, state, id), null, null, 1, out int type, out int value), Is.True);
            Assert.That((type, value), Is.EqualTo((1, quest)));
            var lines = new List<string>();
            var w = new SystemWhisperNotice
            {
                NpcDisplayName = tables.ReservedWords.NpcDisplayName,
                Portrait = id => npcs.Find(id) is { } row ? row.Portrait ?? "" : null,
                QuestTitle = id => quests.Quest(id) != null ? quests.QuestName(id) : null,
                Common = tables.Common, ChatLine = lines.Add,
            };
            w.Add(boss, 0, type, value);
            string extra = Ms2.Quest.ClientFormat.Format(tables.Common(0x5ed), quests.QuestName(quest));
            Assert.That(w.LastWhisper, Does.EndWith(extra), $"{boss}: s_quest_boss_notify_quest of {quest}");
            Assert.That(lines[^1], Does.EndWith(extra));
        }
        Assert.That(found, Is.EqualTo(ScheduledFieldBosses.Length), "every scheduled field boss is some quest's target");
    }

    [Test]
    public void OnlyNpcKindConditionsMakeATarget()
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(System.Xml.Linq.XDocument.Parse(@"<ms2>
            <quest id=""10""><basic questType=""1"" /><condition type=""item_pickup"" value=""1"" code=""500"" /></quest>
            <quest id=""20""><basic questType=""1"" /><condition type=""npc"" value=""1"" code=""500"" /></quest>
            <quest id=""30""><basic questType=""4"" /><condition type=""npc"" value=""1"" code=""600"" /></quest>
            <quest id=""40""><basic questType=""3"" /><condition type=""npc_field_boss"" value=""1"" code=""600"" /></quest>
            </ms2>"));
        var s = new State();
        s.Add(10, 1); s.Add(20, 1); s.Add(30, 1); s.Add(40, 1);
        Assert.That(QuestCommon.NpcTargetQuest(t, s, 500), Is.EqualTo(20), "the item pickup condition is not an npc kind");
        Assert.That(QuestCommon.NpcTargetQuest(t, s, 600), Is.EqualTo(40), "type 4 is not in either map; type 3 is the daily map");
    }
}
