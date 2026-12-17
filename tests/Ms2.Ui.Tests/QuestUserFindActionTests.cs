using System.Numerics;
using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// QuestUserFindAction (action key 7, actionkeyobject.cpp:3006-3063), CQuestManager::FindNearestQuestTarget
/// (@0x1416d1e90, questmanager_2.cpp:2010-2065), CQuest::CheckUserFind (@0x1416c67e0, questmanager_1.cpp:168-200)
/// and CQuestConditionCheckerUserFind (@0x1402a9100, conditionutil.cpp:875-1038).
/// </summary>
[DataFixture]
public class QuestUserFindActionTests
{
    sealed class State : IQuestState
    {
        public readonly List<Ms2.Quest.QuestRecord> List = new();
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => List;
        public Ms2.Quest.QuestRecord Get(int questId) => List.FirstOrDefault(r => r.Id == questId);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1001;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static QuestTable MakeTable(string xml)
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(XDocument.Parse(xml));
        t.BuildIndexes();
        return t;
    }

    [Test]
    public void UserFindConditionChecksAllNineClientHandlers()
    {
        var ctx = new UserFindContext
        {
            JobGroup = 30,
            Level = 45,
            MyGender = 0,
            TargetGender = 1,
            TitleId = 10000123,
            RideeId = 50600001,
            ShownEquipItemIds = new[] { 11400001, 11500002, 13200003 },
        };

        // jobId
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{jobId:30}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{jobId:10}"), in ctx), Is.False);

        // level (inclusive min max)
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{level:40 50}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{level:45 45}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{level:50 60}"), in ctx), Is.False);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{level:45}"), in ctx), Is.False);

        // gender (2 matches any)
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{gender:1}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{gender:2}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{gender:0}"), in ctx), Is.False);

        // equipItemIds / equipItemIdsAnd
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{equipItemIds:11400001 11500002}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{equipItemIdsAnd:11400001 99999999}"), in ctx), Is.False);

        // equipItemIdsOr
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{equipItemIdsOr:99999999 13200003}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{equipItemIdsOr:99999998 99999999}"), in ctx), Is.False);

        // titleId & rideeId
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{titleId:10000123}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{titleId:10000999}"), in ctx), Is.False);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{rideeId:50600001}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{rideeId:50600002}"), in ctx), Is.False);

        // oppositeGender (FUN_140718390: "1", "true", "on" -> true; "0", "false" -> false)
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{oppositeGender:true}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{oppositeGender:1}"), in ctx), Is.True);
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{oppositeGender:false}"), in ctx), Is.False);

        // Combined dictionary (case-insensitive keys)
        Assert.That(UserFindCondition.Check(UserFindCondition.ParseDict("dict:{JobId:30, level:40 50, oppositeGender:true}"), in ctx), Is.True);
        Assert.That(UserFindCondition.ValidateTarget("dict:{jobId:30, level:1 99}"), Is.True);
        Assert.That(UserFindCondition.ValidateTarget("dict:{bogusKey:1}"), Is.False);
        Assert.That(UserFindCondition.ValidateTarget("12345"), Is.False);
    }

    [Test]
    public void PollEnforcesRangeSurvivalDeadHiddenCompleteAndSendsMode1c()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30, level:20 60}"" value=""1"" />
            </quest>
            <quest id=""70002"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{rideeId:50600001}"" value=""1"" />
            </quest>
        </ms2>");

        var state = new State();
        state.List.Add(new Ms2.Quest.QuestRecord(70001, 1, 0, 0, 0, Complete: false, Expired: false));
        state.List.Add(new Ms2.Quest.QuestRecord(70002, 1, 0, 0, 0, Complete: true, Expired: false));   // already complete -> skipped

        var mePos = new Vector3(0, 0, 0);
        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 1001, Name = "Self", Position = new Vector3(10, 0, 0), Hp = 100, JobGroup = 30, Level = 50 },
            new() { CharacterId = 2001, Name = "DeadPc", Position = new Vector3(20, 0, 0), Hp = 0, JobGroup = 30, Level = 50 },
            new() { CharacterId = 2002, Name = "HiddenPc", Position = new Vector3(25, 0, 0), Hp = 100, BuffHidden = true, JobGroup = 30, Level = 50 },
            new() { CharacterId = 2003, Name = "MountedComplete", Position = new Vector3(30, 0, 0), Hp = 100, JobGroup = 10, Level = 50, RideeId = 50600001 },
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(150, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
            new() { CharacterId = 2005, Name = "FartherWiz", Position = new Vector3(180, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
        };

        var action = new QuestUserFindAction();

        // Survival field (mapType 9) is blocked (CFieldData::FUN_1403744a0)
        Assert.That(action.Poll(QuestUserFindAction.SurvivalMapType, 1001, 0, mePos, 200f, table, state, candidates), Is.False);

        // Strictly outside InteractionDistance fails (no reach slack)
        Assert.That(action.Poll(0, 1001, 0, mePos, 149.9f, table, state, candidates), Is.False);

        // Exact InteractionDistance succeeds and picks nearest valid alive non-hidden target (2004)
        Assert.That(action.Poll(0, 1001, 0, mePos, 150f, table, state, candidates), Is.True);
        Assert.That(action.QuestId, Is.EqualTo(70001));
        Assert.That(action.TargetCharacterId, Is.EqualTo(2004L));

        // Activation encodes SendOp::Quest (0x29) mode 0x1c, i32 questId, i64 targetCharacterId
        var req = action.Use(id => id == 2004L);
        Assert.That(req, Is.Not.Null);
        Assert.That(req.Op, Is.EqualTo(Outbound.Quest));
        var w = new ByteWriter();
        req.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x1c));
        Assert.That(r.ReadInt(), Is.EqualTo(70001));
        Assert.That(r.ReadLong(), Is.EqualTo(2004L));
        Assert.That(r.Available, Is.EqualTo(0));

        // Target left field -> Use returns null
        Assert.That(action.Use(_ => false), Is.Null);

        // Live QuestBook overload matches active incomplete 0x11f quest and skips complete one
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70001, 0, true, new long[] { 0 }));
        book.Apply(new QuestMessage.Start(70002, 0, true, new long[] { 1 }));   // goal 1 met -> complete
        Assert.That(QuestUserFindAction.HasActiveUserFindQuest(table, book), Is.True);
        var liveAction = new QuestUserFindAction();
        Assert.That(liveAction.Poll(0, 1001, 0, mePos, 150f, table, book, candidates), Is.True);
        Assert.That(liveAction.QuestId, Is.EqualTo(70001));
        Assert.That(liveAction.TargetCharacterId, Is.EqualTo(2004L));
    }

    [Test]
    public void CaptionPrefersQuestSpecificKeyThenFallback()
    {
        string Common(string key) => key switch
        {
            "s_action_questUserFind_70001" => "Greet {0}!",
            "s_action_questUserFind" => "Find {0}",
            _ => "",
        };
        Assert.That(QuestUserFindAction.Caption(70001, "Alice", Common), Is.EqualTo("Greet Alice!"));
        Assert.That(QuestUserFindAction.Caption(70002, "Alice", Common), Is.EqualTo("Find Alice"));
        Assert.That(QuestUserFindAction.Caption(70001, "", Common), Is.EqualTo(""));
    }

    [Test]
    public void ActionKeyOrderPlacesQuestUserFindBetweenHoldAndTaxi()
    {
        bool holdCalled = false, ufCalled = false, taxiCalled = false;

        // Hold (6) wins ahead of QuestUserFind (7)
        Assert.That(InteractKey.Poll(null, null, default, default,
            hold: () => { holdCalled = true; return true; },
            userFind: () => { ufCalled = true; return true; },
            taxi: () => { taxiCalled = true; return true; },
            pull: null, out _, out bool onHold, out bool onUf, out bool onTaxi, out _), Is.True);
        Assert.That((holdCalled, ufCalled, taxiCalled, onHold, onUf, onTaxi), Is.EqualTo((true, false, false, true, false, false)));

        // QuestUserFind (7) wins ahead of Taxi (8)
        holdCalled = ufCalled = taxiCalled = false;
        Assert.That(InteractKey.Poll(null, null, default, default,
            hold: () => { holdCalled = true; return false; },
            userFind: () => { ufCalled = true; return true; },
            taxi: () => { taxiCalled = true; return true; },
            pull: null, out _, out onHold, out onUf, out onTaxi, out _), Is.True);
        Assert.That((holdCalled, ufCalled, taxiCalled, onHold, onUf, onTaxi), Is.EqualTo((true, true, false, false, true, false)));

        // RegistUgc (0x10) does not override QuestUserFind (7)
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.QuestUserFind, QuestUserFindAction.ActionKey), Is.False);
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Interact, QuestUserFindAction.ActionKey), Is.False);

        // Only in normal map (not cube mode or fishing map)
        var poll = new ActionKeyPoll { Current = ActionKeyTarget.QuestUserFind };
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: false), Is.True);
        Assert.That(poll.InActiveMap(cubeMode: true, fishingMap: false), Is.False);
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: true), Is.False);
    }

    [Test]
    public void PollingAllocatesZeroBytesAfterWarmup()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30, level:20 60}"" value=""1"" />
            </quest>
        </ms2>");
        var state = new State();
        state.List.Add(new Ms2.Quest.QuestRecord(70001, 1, 0, 0, 0, false, false));
        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(100, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
        };
        var action = new QuestUserFindAction();

        // Warm up dict cache and internal list capacity
        for (int i = 0; i < 5; i++)
            Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, state, candidates), Is.True);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, state, candidates);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.EqualTo(0L), $"Expected 0 B allocated across 100 polls, got {allocated} B");
    }

    [Test]
    [GameData]
    public void AllDatasetUserFindQuestsParseAndValidateCleanly()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var quests = QuestTable.Load(packs, new[] { "en", "kr" }, LobbyFeatures.LocaleOf(packs),
            f => LobbyFeatures.IsEnabled(packs, f));

        int questCount = 0, condCount = 0;
        foreach (var q in quests.Quests)
        {
            bool has = false;
            foreach (var c in q.Conditions)
            {
                if (c.Type != UserFindCondition.ConditionType) continue;
                has = true;
                condCount++;
                Assert.That(UserFindCondition.ValidateTarget(c.Target.Text), Is.True,
                    $"quest {q.Id} user_find target '{c.Target.Text}' failed validation");
            }
            if (has) questCount++;
        }
        string baseCaption = tables.Common(QuestUserFindAction.CaptionKeyPrefix);
        TestContext.WriteLine($"Dataset {DataSets.Name}: user_find quests={questCount}, conditions={condCount}, baseCaptionPresent={!string.IsNullOrEmpty(baseCaption)}");
    }
}
