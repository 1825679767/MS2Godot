using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Full-list verification of every UISystemText notice style (uisystemtext.cpp:233-304, @0x141b15ec0 / @0x141b16270)
/// on the real uisystemtext.gfx movie (both KMS restore and GMS2 data), NoticeController (0x71) on-screen flags,
/// QuestNotices routing into UISystemText (CStoryQuest::DecodeStart / Complete, stringtable.cpp:194, :238), and the
/// HudScene notice wiring census so no HUD caller drops a client notice type into the red Warning default.
/// </summary>
[DataFixture]
public class SystemTextStyleTests
{
    static readonly string[] AllClips =
    {
        "m_gameWarnMessage", "m_gameWarnMessage2", "m_gameInfoMessage", "m_gameInfoMessage2",
        "m_questMessage", "m_gmMessage", "m_fieldMessage", "m_letterMessage",
        "m_emergency", "m_interactMessage", "m_guildMegaphoneMessage", "m_aiWarningMessage",
    };

    static (UiHost Host, SystemTextController Controller) LoadMovie(Func<uint> tickMs = null)
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        var c = new SystemTextController { TickMs = tickMs ?? (() => 0u) };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (host, c);
    }

    static string FindText(AsDisplayObject root, string fieldName)
    {
        if (root == null) return "";
        if (root is AsTextField tf && tf.InstanceName == fieldName) return tf.Text ?? "";
        if (root is AsContainer c)
            foreach (var ch in c.Children)
                if (FindText(ch, fieldName) is { Length: > 0 } found) return found;
        return "";
    }

    static void AssertOnlyClipActive(UiHost h, string activeClip, string fieldName, string expectedText)
    {
        Assert.That(h.RT.Errors, Is.Empty, "AVM2 errors: " + string.Join("; ", h.RT.Errors));
        foreach (var clipName in AllClips)
        {
            var clip = h.Child(clipName) as AsDisplayObject;
            Assert.That(clip, Is.Not.Null, $"missing clip {clipName}");
            double frame = Rt.ToNumber(h.Get(clip, "currentFrame"));
            if (clipName == activeClip)
            {
                Assert.That(frame, Is.GreaterThan(1), $"{clipName} should play (frame > 1)");
                Assert.That(FindText(clip, fieldName), Is.EqualTo(expectedText), $"{clipName}.{fieldName}");
            }
            else
            {
                Assert.That(frame, Is.EqualTo(1), $"unexpected active clip {clipName} while expecting {activeClip ?? "none"}");
            }
        }
    }

    [Test]
    [GameData]
    public void Type0ShowsNoOnScreenClip()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("chat only line", 0, 0);
        AssertOnlyClipActive(h, null, "", "");
    }

    [Test]
    [GameData]
    public void Type1WarningUsesGameWarnMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("warning line", SystemTextController.Warning, 0);
        AssertOnlyClipActive(h, "m_gameWarnMessage", "textField", "warning line");
    }

    [Test]
    [GameData]
    public void Type2Warning2UsesGameWarnMessage2()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("warning2 line", SystemTextController.Warning2, 0);
        AssertOnlyClipActive(h, "m_gameWarnMessage2", "textField", "warning2 line");
    }

    [Test]
    [GameData]
    public void Type3InfoUsesGameInfoMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("Quest \"Example\" completed.", SystemTextController.Info, 0);
        AssertOnlyClipActive(h, "m_gameInfoMessage", "textField", "Quest \"Example\" completed.");
    }

    [Test]
    [GameData]
    public void Type4Info2UsesGameInfoMessage2()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("info2 line", SystemTextController.Info2, 0);
        AssertOnlyClipActive(h, "m_gameInfoMessage2", "textField", "info2 line");
    }

    [Test]
    [GameData]
    public void Type5QuestUsesQuestMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("quest line", SystemTextController.Quest, 0);
        AssertOnlyClipActive(h, "m_questMessage", "textField", "quest line");
    }

    [Test]
    [GameData]
    public void Type6GmUsesGmMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("gm notice", SystemTextController.Gm, 0);
        AssertOnlyClipActive(h, "m_gmMessage", "Message", "gm notice");
    }

    [Test]
    [GameData]
    public void Type7FieldNameUsesFieldMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("Tria", SystemTextController.FieldName, 0);
        AssertOnlyClipActive(h, "m_fieldMessage", "fieldName", "Tria");
    }

    [Test]
    [GameData]
    public void Type8LetterUsesLetterMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("You have mail.", SystemTextController.Letter, 0);
        AssertOnlyClipActive(h, "m_letterMessage", "textField", "You have mail.");
    }

    [Test]
    [GameData]
    public void Type9EmergencyUsesEmergencyClipAndSound()
    {
        var (h, c) = LoadMovie();
        var sounds = new List<string>();
        c.SystemSound += sounds.Add;
        c.ShowMessage("emergency notice", SystemTextController.Emergency, 3000);
        AssertOnlyClipActive(h, "m_emergency", "textField", "emergency notice");
        Assert.That(sounds, Is.EqualTo(new[] { "emergency_notice" }));
    }

    [Test]
    [GameData]
    public void Type10InteractUsesInteractMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("interact notice", SystemTextController.Interact, 0);
        AssertOnlyClipActive(h, "m_interactMessage", "textField", "interact notice");
    }

    [Test]
    [GameData]
    public void Type11GuildMegaphoneUsesGuildMegaphoneMessage()
    {
        var (h, c) = LoadMovie();
        c.ShowMessage("guild megaphone", SystemTextController.GuildMegaphone, 0);
        AssertOnlyClipActive(h, "m_guildMegaphoneMessage", "textField", "guild megaphone");
    }

    [Test]
    [GameData]
    public void Type12AiWarningUsesAiWarningMessageAndExpires()
    {
        uint now = 1000;
        var (h, c) = LoadMovie(() => now);
        c.ShowTimedMessage("watch out", SystemTextController.AiWarning, 500);
        AssertOnlyClipActive(h, "m_aiWarningMessage", "textField", "watch out");
        now = 1500;
        c.Process();
        AssertOnlyClipActive(h, null, "", "");
    }

    /// <summary>OnNotice (0x71, scenestategame.cpp:9216) on-screen flags drive their exact UISystemText clips.</summary>
    [Test]
    [GameData]
    public void NoticePacketFlagsDriveExactSystemTextClips()
    {
        foreach (var (flags, clip, field) in new[]
                 {
                     ((ushort)0x004, "m_gmMessage", "Message"),
                     ((ushort)0x010, "m_emergency", "textField"),
                     ((ushort)0x400, "m_gameWarnMessage2", "textField"),
                 })
        {
            var (h, st) = LoadMovie();
            var nc = new NoticeController { ShowMessage = st.ShowMessage };
            var msg = new NoticeMessage(4, flags, new StringIdText(false, 0, 0, Array.Empty<string>(), "flag text"), 3000, 0);
            nc.OnNotice(msg);
            AssertOnlyClipActive(h, clip, field, "flag text");
        }
    }

    sealed class DummyQuestState : IQuestState
    {
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => Array.Empty<Ms2.Quest.QuestRecord>();
        public Ms2.Quest.QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    /// <summary>
    /// End-to-end QuestNotices -> SystemTextController on uisystemtext.gfx: CStoryQuest::DecodeStart / Complete
    /// (stringtable.cpp:194, :238) play m_gameInfoMessage (type 3, bLog 0), CEventMission::ShowProgress plays
    /// m_gameInfoMessage (type 3, bLog 1), and CQuest::ShowExpired / ShowQuestErrorMessage play m_gameWarnMessage
    /// (type 1, bLog 1).
    /// </summary>
    [Test]
    [GameData]
    public void QuestNoticesRouteEachKindToItsExactSystemTextClip()
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string region = UiDataRows.IsKr(packs) ? "KR" : "NA";
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);

        var redirectComplete = table.Quests.First(d =>
            QuestNotices.IsStoryQuest(d.Type) && d.Following.Count == 1
            && table.Quest((int)d.Following[0]) is { } next && next.StartNpc == d.CompleteNpc);
        var redirectAccept = table.Quests.First(d =>
            QuestNotices.IsStoryQuest(d.Type) && d.Conditions.Count == 0 && d.StartNpc == d.CompleteNpc);

        // Redirect complete: m_gameInfoMessage (type 3), no chat log (bLog = 0)
        {
            var (h, st) = LoadMovie();
            var book = new QuestBook();
            var chat = new List<string>();
            var qn = new QuestNotices(table, book, () => new DummyQuestState())
            {
                ChapterBookEnabled = () => false,
                QuestProgressEnabled = () => true,
                SubScene = () => SubSceneId.Talk,
                ShowNotice = (text, kind, log) => { st.ShowMessage(text, kind, 0); if (log) chat.Add(text); },
            };
            book.Apply(new QuestMessage.Start(redirectComplete.Id, 1, false, new long[redirectComplete.Conditions.Count]));
            qn.Rewarded(redirectComplete.Id);
            string expected = ClientFormat.Format(table.Common("s_quest_redirect_complete"), table.QuestName(redirectComplete.Id));
            AssertOnlyClipActive(h, "m_gameInfoMessage", "textField", expected);
            Assert.That(chat, Is.Empty, "CStoryQuest::Complete passes bLog = 0");
        }

        // Redirect accept: m_gameInfoMessage (type 3), no chat log (bLog = 0)
        {
            var (h, st) = LoadMovie();
            var book = new QuestBook();
            var chat = new List<string>();
            var qn = new QuestNotices(table, book, () => new DummyQuestState())
            {
                ChapterBookEnabled = () => false,
                QuestProgressEnabled = () => true,
                SubScene = () => SubSceneId.Talk,
                ShowNotice = (text, kind, log) => { st.ShowMessage(text, kind, 0); if (log) chat.Add(text); },
            };
            qn.Started(redirectAccept.Id);
            string expected = ClientFormat.Format(table.Common("s_quest_redirect_accept"), table.QuestName(redirectAccept.Id));
            AssertOnlyClipActive(h, "m_gameInfoMessage", "textField", expected);
            Assert.That(chat, Is.Empty, "CStoryQuest::DecodeStart passes bLog = 0");
        }

        // Expired & error 7: m_gameWarnMessage (type 1), logged to chat (bLog = 1)
        {
            var (h, st) = LoadMovie();
            var book = new QuestBook();
            var chat = new List<string>();
            var qn = new QuestNotices(table, book, () => new DummyQuestState())
            {
                ShowNotice = (text, kind, log) => { st.ShowMessage(text, kind, 0); if (log) chat.Add(text); },
            };
            qn.Expired(redirectComplete.Id);
            string expected = ClientFormat.Format(table.Common("s_quest_expired_auto_giveup"), table.QuestName(redirectComplete.Id));
            AssertOnlyClipActive(h, "m_gameWarnMessage", "textField", expected);
            Assert.That(chat, Is.EqualTo(new[] { expected }), "CQuest::ShowExpired passes bLog = 1");
        }

        // Event mission level package complete: m_gameInfoMessage (type 3), logged to chat (bLog = 1)
        var levelPkg = table.Quests.FirstOrDefault(d => d.Type == 5 && d.EventMission == 1);
        if (levelPkg != null)
        {
            var (h, st) = LoadMovie();
            var book = new QuestBook();
            var chat = new List<string>();
            var qn = new QuestNotices(table, book, () => new DummyQuestState())
            {
                ShowNotice = (text, kind, log) => { st.ShowMessage(text, kind, 0); if (log) chat.Add(text); },
            };
            long[] goals = levelPkg.Conditions.Select(c => (long)c.Goal).ToArray();
            book.Apply(new QuestMessage.Start(levelPkg.Id, 1, false, goals));
            qn.Recounted(levelPkg.Id, 0);
            string expected = table.Common("s_event_mission_levelpackage_complete");
            AssertOnlyClipActive(h, "m_gameInfoMessage", "textField", expected);
            Assert.That(chat, Is.EqualTo(new[] { expected }), "CEventMission::ShowProgress passes bLog = 1");
        }
    }

    /// <summary>
    /// CStore::OnError (@0x140de4360, store.cpp:885-920): case 0xc (string 0xf1) passes bLog = 0 while every other
    /// storage notice string passes (1, 1).
    /// </summary>
    [Test]
    public void StoreDispatchErrorNoticeLogFlagMatchesClient()
    {
        var notices = new List<(string Text, bool Log)>();
        var boxes = new List<string>();
        int lackMerat = 0;

        StoreDialogController.DispatchError(
            new StorageErrorText(StorageErrorKind.Notice, 0xf1, null),
            id => $"#{id:x}",
            (msg, log) => notices.Add((msg, log)),
            boxes.Add,
            () => lackMerat++);
        Assert.That(notices, Is.EqualTo(new[] { ("#f1", false) }), "0xf1 suppresses chat log (store.cpp:885)");

        notices.Clear();
        StoreDialogController.DispatchError(
            StorageBook.ErrorText(0xc),
            id => $"#{id:x}",
            (msg, log) => notices.Add((msg, log)),
            boxes.Add,
            () => lackMerat++);
        Assert.That(notices, Is.EqualTo(new[] { ("#f1", false) }), "CStore::OnError case 0xc maps to 0xf1 with log=false");

        foreach (int code in new[] { 0xd, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x99 })
        {
            notices.Clear();
            var err = StorageBook.ErrorText(code);
            StoreDialogController.DispatchError(
                err,
                id => $"#{id:x}",
                (msg, log) => notices.Add((msg, log)),
                boxes.Add,
                () => lackMerat++);
            Assert.That(notices.Count, Is.EqualTo(1), $"code 0x{code:x} should emit one notice");
            Assert.That(notices[0].Log, Is.True, $"code 0x{code:x} (string 0x{err.StringId:x}) passes bLog=1 (store.cpp:888-920)");
        }

        notices.Clear();
        StoreDialogController.DispatchError(
            new StorageErrorText(StorageErrorKind.Notice, 0x2b6, null),
            id => $"#{id:x}",
            (msg, log) => notices.Add((msg, log)),
            boxes.Add,
            () => lackMerat++);
        Assert.That(notices, Is.EqualTo(new[] { ("#2b6", true) }), "other storage notice ids log to chat");
        Assert.That(boxes, Is.Empty);
        Assert.That(lackMerat, Is.EqualTo(0));
    }

    /// <summary>DepositMesos / WithdrawMesos (uistatuseventlistener.cpp:1036-1045, :1070): the largest amount grouped in 0xee and
    /// 0x2b3; an error code (0x2af) and a slot count (0x2b0) as they are.</summary>
    [Test]
    public void TheBanksMesoNoticesGroupTheirAmounts()
    {
        string Shown(StorageErrorKind kind, int id, string format)
        {
            string shown = null;
            StoreDialogController.DispatchError(new StorageErrorText(kind, id, 2000000000), _ => format, (t, _) => shown = t, t => shown = t, () => { });
            return shown;
        }
        Assert.That(Shown(StorageErrorKind.Notice, 0xee, "{0}~{1}"), Is.EqualTo("1~2,000,000,000"));
        Assert.That(Shown(StorageErrorKind.Notice, 0x2b3, "{0}"), Is.EqualTo("2,000,000,000"));
        Assert.That(Shown(StorageErrorKind.Notice, 0x2af, "{0}"), Is.EqualTo("2000000000"));
        Assert.That(Shown(StorageErrorKind.BoxWithNumber, 0x2b0, "{0}"), Is.EqualTo("2000000000"));
    }

    /// <summary>
    /// Source census over game/ui/, game/net/, and game/scripts/: verifies that no notice wiring discards a notice
    /// style/type/kind parameter into 1-arg Warning SystemNoticeText(text) or SystemNoticeSink, and that every audited
    /// non-Warning / typed / bLog notice site matches its client ShowSystemNotice call.
    /// </summary>
    [Test]
    public void HudSceneNoticeWiringMatchesClientTypes()
    {
        var repoDir = RepoDir();
        var gameDir = Path.Combine(repoDir, "game");
        var uiDir = Path.Combine(gameDir, "ui");
        var netDir = Path.Combine(gameDir, "net");
        var problems = new List<string>();

        // 1. No lambda in game/ui, game/net, or game/scripts may take (text, type/kind) and discard the second parameter into 1-arg SystemNoticeText(text) or SystemNoticeSink.
        var dropLambdaRx = new Regex(@"\(\s*(\w+)\s*,\s*\w+\s*\)\s*=>\s*\{?[^{};]*\b(?:SystemNoticeText|SystemNoticeSink\??\.Invoke)\s*\(\s*\1\s*\)", RegexOptions.Singleline);
        // Nor a SystemNotice(string text, int style...) method body that ignores style and calls 1-arg SystemNoticeSink?.Invoke(text) without forwarding to SystemNoticeTypedSink.
        var dropMethodRx = new Regex(@"void\s+\w*Notice\w*\s*\(\s*string\s+(\w+)\s*,\s*int\s+(\w+)[^)]*\)\s*\{[^}]*\bSystemNoticeSink\??\.Invoke\s*\(\s*\1\s*\)[^}]*\}", RegexOptions.Singleline);
        foreach (var dir in new[] { uiDir, netDir, Path.Combine(gameDir, "scripts") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).OrderBy(f => f))
            {
                var rel = Path.GetRelativePath(gameDir, file).Replace('\\', '/');
                var src = File.ReadAllText(file);
                foreach (Match m in dropLambdaRx.Matches(src))
                    problems.Add($"{rel}: drops notice type into 1-arg sink: {m.Value}");
                foreach (Match m in dropMethodRx.Matches(src))
                    if (!m.Value.Contains("SystemNoticeTypedSink", StringComparison.Ordinal))
                        problems.Add($"{rel}: method drops notice style into 1-arg SystemNoticeSink: {m.Value}");
            }
        }

        // 2. Every audited non-Warning / typed / bLog site in game/ui, game/net, and controller helpers matches its client ShowSystemNotice call.
        var required = new (string RelPath, string Snippet, int MinCount, string Why)[]
        {
            ("ui/HudScene.QuestNotices.cs", "ShowNotice = (text, kind, log) =>", 1, "CStoryQuest::DecodeStart / Complete (stringtable.cpp:194, :238) pass (3, 0)"),
            ("ui/HudScene.QuestNotices.cs", "SystemNoticeText(text, kind, log);", 1, "QuestNotices must forward kind and log"),
            ("ui/HudScene.ItemMergeRevert.cs", "DoneNotice = text => SystemNoticeText(text, SystemTextController.Info)", 1, "UIItemMergeRevertDialog (uiitemmergerevertdialog.cpp:216) passes type 3"),
            ("ui/HudScene.Bingo.cs", "c.SystemNotice = text => SystemNoticeText(text, SystemTextController.Info);", 1, "UIBingoEventDialog (uibingoeventdialog.cpp:1169, :1180) passes type 3"),
            ("ui/HudScene.Quiz.cs", "SystemNoticeText(UgcOxTexts.Created(QuizCommon(UgcOxTexts.CreateCompleteKey), c.Fee), SystemTextController.Info);", 1, "UgcOxEvent (unit_140dfef30_ugcoxevent.cpp:484) passes type 3"),
            ("ui/HudScene.WeddingInvitation.cs", "SystemNoticeText(hudModel.Tables.Common(\"s_wedding_invitation_ok\") ?? \"\", SystemTextController.Letter);", 1, "WeddingManager::OnInvitationOk (weddingmanager.cpp:298) passes type 8"),
            ("ui/HudScene.Storage.cs", "c.ItemSound = item => PlayItemSound(item?.Data);", 1, "StoreSlot::vfunc_20 / vfunc_21 (storeslot.cpp:391-411) play the item's material sound"),
            ("ui/HudScene.cs", "if (StoreEnterKey(e))", 1, "the bank's Enter is asked before the chat's (uistatuseventlistener.cpp:774)"),
            ("ui/HudScene.Storage.cs", "c.CursorOverUi = () => As3View.AnyMouseOverUi(GetViewport());", 1, "a stored item dropped on the world (StoreSlot::vfunc_17, storeslot.cpp:293)"),
            ("ui/HudScene.Storage.cs", "StoreDialogController.DispatchError(t,", 1, "HudScene.Storage routes CStore::OnError (store.cpp:876-923) through StoreDialogController.DispatchError"),
            ("ui/HudScene.Storage.cs", "(msg, log) => SystemNoticeText(msg, SystemTextController.Warning, log),", 1, "HudScene.Storage forwards DispatchError's bLog flag into SystemNoticeText Warning (store.cpp:885)"),
            ("src/Ms2.Ui/Hud/StoreDialogController.cs", "showNotice?.Invoke(text, t.StringId != 0xf1);", 1, "CStore::OnError (store.cpp:885) passes bLog 0 for 0xf1 and (1, 1) for the rest"),
            ("ui/HudScene.Shop.cs", "NoticeWithType = (text, kind) => ChatLog.AddSystemLine(text, kind),", 1, "UIShopDialog::ReadPurchaseResult (uishopdialog.cpp:1850) calls FUN_1412751b0 chat only"),
            ("ui/HudScene.HomeAccess.cs", "void SystemNoticeTyped(string text, int type) => SystemNoticeText(text, type);", 1, "SystemNoticeTyped must forward any UISystemText type"),
            ("ui/HudScene.Beauty.cs", "c.ShowNotice += SystemNoticeText;", 2, "BeautyShop & BeautyStyle forward (text, type, bLog) so 0x270 cap preview passes bLog 0"),
            ("ui/HudScene.Achieve.cs", "c.SystemNotice += id => SystemNoticeText(achieveTexts.Common(id));", 1, "UIAchieveDialog (uiachievedialog.cpp:251) passes (1, 1)"),
            ("ui/HudScene.MeratMarkets.cs", "Notice = SystemNotice,", 1, "UIBlueprintMarketDialog (uiblueprintmarketdialog.cpp:565, :571) calls FUN_1412752d0(key, 1)"),
            ("ui/HudScene.TreasureMap.cs", "CommonNotice = id => SystemNoticeText(MessageBoxData.Common(id)),", 1, "UIItemTreasureMapDialog (uiitemtreasuremapdialog.cpp:323) passes (1, 1)"),
            ("ui/HudScene.cs", "livePortals.SystemNoticeTypedSink = SystemNoticeText;", 1, "HudScene wires typed sink for LiveSession interact/cube notices"),
            ("ui/HudScene.cs", "if (livePortals.SystemNoticeTypedSink == (Action<string, int>)SystemNoticeText) livePortals.SystemNoticeTypedSink = null;", 1, "HudScene clears typed sink on exit"),
            ("ui/HudScene.cs", "text => SystemNoticeText(text, 0, true)", 1, "CSceneStateGame::FUN_141736240 (scenestategame.cpp:9340) passes type 0"),
            ("ui/HudScene.cs", "MasteryNotice = text => SystemNoticeText(text, Ms2.Ui.Hud.SystemTextController.Info),", 1, "CSmartPushAutoInteraction::vfunc_4 (smartpush.cpp:1101) passes type 3"),
            ("ui/HudScene.cs", "CommonNotice = id => SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.Common(id), Ms2.Ui.Hud.SystemTextController.Warning, id != 0x2e6),", 1, "ugcmanager_4.cpp:697 passes (1, 0) for 0x2e6 and (1, 1) for the rest"),
            ("ui/HudScene.cs", "Notice = SystemNoticeText,", 1, "UgcManager.Notice passes (1, 1)"),
            ("ui/HudScene.cs", "case 1: SystemNoticeText(MessageBoxData.Common(0x34)); break;", 1, "ShowLackCurrencyMessage (uicommon.cpp:1074) passes (1, 1)"),
            ("ui/HudScene.cs", "case 9: SystemNotice(\"s_err_lack_redmerat\"); break;", 1, "ShowLackCurrencyMessage (uicommon.cpp:1106) passes (1, 1)"),
            ("net/LiveSession.Portals.cs", "public Action<string, int> SystemNoticeTypedSink;", 1, "LiveSession exposes typed notice sink"),
            ("net/LiveSession.Interact.cs", "s.EmitSystemNotice(text, style);", 1, "InteractHost.SystemNotice forwards telescope (3) and SSG_INTERACT_NOTICE (10) styles"),
            ("net/LiveSession.Interact.cs", "EmitSystemNotice(MessageBoxData.Common(ResponseCubeContract.Notice), Ms2.Ui.Hud.SystemTextController.Info);", 1, "ResponseCube mode 4 contract (scenestategame.cpp:9942) passes type 3 Info"),
            ("net/LiveSession.Interact.cs", "EmitSystemNotice(MessageBoxData.Common(given.Notice), Ms2.Ui.Hud.SystemTextController.Info);", 1, "ResponseCube mode 7 forfeit (scenestategame.cpp:9966, :9968) passes type 3 Info"),
        };
        foreach (var (relPath, snippet, minCount, why) in required)
        {
            var baseDir = relPath.StartsWith("src/", StringComparison.Ordinal) ? repoDir : gameDir;
            var src = File.ReadAllText(Path.Combine(baseDir, relPath));
            int count = 0, pos = 0;
            while ((pos = src.IndexOf(snippet, pos, StringComparison.Ordinal)) >= 0) { count++; pos += snippet.Length; }
            if (count < minCount)
                problems.Add($"{relPath}: expected >= {minCount} occurrences of `{snippet}`, found {count} ({why})");
        }

        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    /// <summary>Unk_Inventory::RequestEquipItem plays the item's material sound and the refusals' warnings (inventory.cpp:1270-1274,
    /// :1633-1643) whoever asks: every equip request the game makes has both hooks.</summary>
    [Test]
    public void EveryEquipRequestOfTheGameHasItsSounds()
    {
        var made = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(RepoDir(), "game", "ui"), "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"new InventoryEquip\s*\{.*?\n\s*\};", RegexOptions.Singleline))
            {
                made.Add(Path.GetFileName(file));
                Assert.That(m.Value, Does.Match(@"\bItemSound = ").And.Match(@"\bWarningSound = "), Path.GetFileName(file));
            }
        Assert.That(made, Is.Not.Empty);
    }

    static string RepoDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return d.FullName;
        Assert.Ignore("source tree not found");
        return null!;
    }
}
