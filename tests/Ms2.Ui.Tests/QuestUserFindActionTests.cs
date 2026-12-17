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
    public void FailedPollAndTeleportOutOfRangeClearStaleTarget()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30}"" value=""1"" />
            </quest>
        </ms2>");
        var state = new State();
        state.List.Add(new Ms2.Quest.QuestRecord(70001, 1, 0, 0, 0, false, false));
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70001, 0, false, new long[] { 0 }));
        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(100, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
        };

        // IQuestState overload: poll succeeds, then player teleports beyond interactionDistance -> target clears
        var action = new QuestUserFindAction();
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, state, candidates), Is.True);
        Assert.That(action.TargetCharacterId, Is.EqualTo(2004));
        Assert.That(action.Poll(0, 1001, 0, new Vector3(600, 0, 0), 150f, table, state, candidates), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.QuestId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);

        // Survival map (mapType 9) clears any previously polled target
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, state, candidates), Is.True);
        Assert.That(action.Poll(QuestUserFindAction.SurvivalMapType, 1001, 0, Vector3.Zero, 150f, table, state, candidates), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);

        // QuestBook overload: poll succeeds, then teleport out of range clears target
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates), Is.True);
        Assert.That(action.TargetCharacterId, Is.EqualTo(2004));
        Assert.That(action.Poll(0, 1001, 0, new Vector3(600, 0, 0), 150f, table, book, candidates), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.QuestId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);

        // Empty candidates list clears target
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates), Is.True);
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, Array.Empty<UserFindCandidate>()), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);
    }

    [Test]
    public void DeathClearsPolledTarget()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30}"" value=""1"" />
            </quest>
        </ms2>");
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70001, 0, false, new long[] { 0 }));
        var alive = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(50, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
        };
        var deadTarget = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(50, 0, 0), Hp = 0, JobGroup = 30, Level = 40 },
        };

        var action = new QuestUserFindAction();

        // Target death clears stale target
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, alive), Is.True);
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, deadTarget), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.QuestId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);

        // Local player death clears stale target
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, alive), Is.True);
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, alive, localPlayerDead: true), Is.False);
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.QuestId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);
    }

    static string GameNetDir()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "game", "net");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("Could not locate game/net directory");
    }

    [Test]
    public void FieldLeaveAndSessionResetClearPolledTarget()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30}"" value=""1"" />
            </quest>
        </ms2>");
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70001, 0, false, new long[] { 0 }));
        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(50, 0, 0), Hp = 500, JobGroup = 30, Level = 40 },
        };

        var action = new QuestUserFindAction();
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates), Is.True);
        Assert.That(action.TargetCharacterId, Is.EqualTo(2004));
        action.Clear();
        Assert.That(action.TargetCharacterId, Is.EqualTo(0));
        Assert.That(action.QuestId, Is.EqualTo(0));
        Assert.That(action.Use(id => id == 2004), Is.Null);

        // Verify LiveSession clears questUserFind on field leave, same-field teleport, own death, and session reset
        string netDir = GameNetDir();
        string liveSrc = File.ReadAllText(Path.Combine(netDir, "LiveSession.cs"));
        string resetSrc = File.ReadAllText(Path.Combine(netDir, "LiveSession.SessionReset.cs"));
        string interactSrc = File.ReadAllText(Path.Combine(netDir, "LiveSession.Interact.cs"));

        Assert.That(resetSrc, Does.Contain("r.Register(nameof(questUserFind)"), "LiveSession.SessionReset.cs must register questUserFind");
        Assert.That(resetSrc, Does.Contain("ClearQuestUserFind(clearSession: true)"), "session reset must clear userFindRange too");
        Assert.That(liveSrc, Does.Contain("ClearQuestUserFind()"), "LiveSession.cs must clear questUserFind on field leave, teleport, and death");
        Assert.That(interactSrc, Does.Contain("ClearQuestUserFind()"), "LiveSession.Interact.cs must clear questUserFind on field change and poll failure");
    }

    [Test]
    public void CollectShownEquipIdsIncludesAllGearAndOutfit2Items()
    {
        // CQuest::CheckUserFind (questmanager_1.cpp:181-189) -> CEquipment::CollectShownItemsInLayer (equipment.cpp:866-876):
        // transparency badges (GemHidden) and expired layer-2 outfits only add render tags (equipment.cpp:1395-1400) and
        // never clear m_bShown[nLayer], so all gear and outfit-2 items remain matchable.
        var gear = new List<EquipItem>
        {
            new() { Id = 11500001, Slot = EquipSlot.CL },
            new() { Id = 11400002, Slot = EquipSlot.CP },
        };
        var outfit2 = new List<EquipItem>
        {
            new() { Id = 12000003, Slot = EquipSlot.CL },
        };
        var dst = new List<int> { 999999 };
        QuestUserFindAction.CollectShownEquipIds(dst, gear, outfit2);
        Assert.That(dst, Is.EqualTo(new[] { 11500001, 11400002, 12000003 }));

        var table = MakeTable(@"<ms2>
            <quest id=""70020"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{equipItemIdsAnd:11500001 12000003}"" value=""1"" />
            </quest>
        </ms2>");
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70020, 0, false, new long[] { 0 }));
        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 3001, Name = "BadgeHidden", Position = new Vector3(40, 0, 0), Hp = 100, ShownEquipItemIds = dst },
        };
        var action = new QuestUserFindAction();
        Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates), Is.True);
        Assert.That(action.TargetCharacterId, Is.EqualTo(3001));

        // Guard RemoteLayer.FillUserFindCandidates against re-introducing GemHidden / CodiShown filtering
        string remoteSrc = File.ReadAllText(Path.Combine(GameNetDir(), "RemoteLayer.cs"));
        int start = remoteSrc.IndexOf("public void FillUserFindCandidates(", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0));
        int end = remoteSrc.IndexOf("outList.Add(", start, StringComparison.Ordinal);
        string body = remoteSrc.Substring(start, end - start);
        Assert.That(body, Does.Contain("CollectShownEquipIds"), "RemoteLayer.FillUserFindCandidates must use CollectShownEquipIds");
        Assert.That(body, Does.Not.Contain("GemHidden"), "FillUserFindCandidates must not exclude GemHidden slots");
        Assert.That(body, Does.Not.Contain("CodiShown"), "FillUserFindCandidates must not exclude !CodiShown outfit-2 items");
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

        _ = GC.GetAllocatedBytesForCurrentThread();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, state, candidates);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.EqualTo(0L), $"Expected 0 B allocated across 100 polls, got {allocated} B");
    }

    [Test]
    public void QuestBookPollingAllocatesZeroBytesAfterWarmup()
    {
        var table = MakeTable(@"<ms2>
            <quest id=""70001"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""user_find"" target=""dict:{jobId:30, level:20 60, equipItemIds:11500001}"" value=""1"" />
            </quest>
            <quest id=""70002"">
                <basic chapterID=""1"" questType=""2"" standardLevel=""10"" />
                <condition type=""npc"" code=""11000001"" value=""1"" />
            </quest>
        </ms2>");
        var book = new QuestBook();
        book.Apply(new QuestMessage.Start(70001, 0, false, new long[] { 0 }));
        book.Apply(new QuestMessage.Start(70002, 0, false, new long[] { 0 }));
        var emptyUserFindBook = new QuestBook();
        emptyUserFindBook.Apply(new QuestMessage.Start(70002, 0, false, new long[] { 0 }));

        var equips = new List<EquipItem> { new() { Id = 11500001, Slot = EquipSlot.CL } };
        var outfit2 = new List<EquipItem> { new() { Id = 12000003, Slot = EquipSlot.CP } };
        var equipScratch = new List<int>(4);
        QuestUserFindAction.CollectShownEquipIds(equipScratch, equips, outfit2);

        var candidates = new List<UserFindCandidate>
        {
            new() { CharacterId = 2004, Name = "TargetWiz", Position = new Vector3(100, 0, 0), Hp = 500, JobGroup = 30, Level = 40, ShownEquipItemIds = equipScratch },
        };
        var action = new QuestUserFindAction();

        // Warm up dict cache, internal list capacity, and JIT
        for (int i = 0; i < 10; i++)
        {
            QuestUserFindAction.CollectShownEquipIds(equipScratch, equips, outfit2);
            Assert.That(QuestUserFindAction.HasActiveUserFindQuest(table, emptyUserFindBook), Is.False);
            Assert.That(QuestUserFindAction.HasActiveUserFindQuest(table, book), Is.True);
            Assert.That(action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates), Is.True);
        }

        _ = GC.GetAllocatedBytesForCurrentThread();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            QuestUserFindAction.CollectShownEquipIds(equipScratch, equips, outfit2);
            _ = QuestUserFindAction.HasActiveUserFindQuest(table, emptyUserFindBook);
            if (QuestUserFindAction.HasActiveUserFindQuest(table, book))
                action.Poll(0, 1001, 0, Vector3.Zero, 150f, table, book, candidates);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.EqualTo(0L), $"Expected 0 B allocated across 100 live QuestBook polls, got {allocated} B");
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
