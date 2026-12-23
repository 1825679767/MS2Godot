using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Wedding proposal, divorce, ceremony mutual-agreement steps (modes 0x02/0x03/0x06/0x08/0x1E/0x1F/0x27),
/// <see cref="WeddingFlowController.SendPropose"/>, <see cref="PopupMenuController.Propose"/>,
/// <see cref="WeddingEmotionTable"/> (weddingemotiondata.cpp:68), and <see cref="WeddingEmotionPlayback"/>
/// (stateweddingemotiondata.cpp).
/// </summary>
[NonParallelizable]   // a test sets MessageBoxQueue.Layer
[DataFixture]
public sealed class WeddingFlowTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    static byte[] Encode(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.ToArray();
    }

    static WeddingProxyState SampleProxy(byte state, long n28 = 0) =>
        new(100, state, n28, 1_700_000_000L, new WeddingPartner(10, 100, "Groom", true), new WeddingPartner(20, 200, "Bride", true),
            0, "", "", "", "", Array.Empty<WeddingLogEntry>());

    [Test]
    [GameData]
    public void WeddingEmotionTableLoadsFromGameData()
    {
        // WeddingEmotionTable::Load (@0x140903250, weddingemotiondata.cpp:68-107)
        var t = WeddingEmotionTable.Load(Packs());
        if (!Packs().Exists("Xml", "table/weddingemotion.xml"))
        {
            Assert.That(t.All.Count, Is.EqualTo(0));
            return;
        }
        Assert.That(t.All.Count, Is.GreaterThan(0), "table/weddingemotion.xml should load rows");
        foreach (var (code, anims) in t.All)
        {
            Assert.That(code, Is.GreaterThan(0u));
            Assert.That(anims.Count, Is.GreaterThan(0));
            Assert.That(t.FindByCode(code), Is.SameAs(anims));
        }
        Assert.That(t.FindByCode(0), Is.Null);
        Assert.That(t.FindByCode(999999), Is.Null);
    }

    [Test]
    public void WeddingEmotionTableParseHandlesValidSkipsAndDuplicateRejection()
    {
        var doc = XDocument.Parse("""
            <ms2>
              <weddingEmotion code="0" anim="Ignored_A" />
              <weddingEmotion code="1" anim="" />
              <weddingEmotion code="2" anim="Wedding_A, Wedding_B" />
            </ms2>
            """);
        var t = WeddingEmotionTable.Parse(doc);
        Assert.That(t.All.Count, Is.EqualTo(1));
        Assert.That(t.FindByCode(2), Is.EqualTo(new[] { "Wedding_A", "Wedding_B" }));

        var dup = XDocument.Parse("""
            <ms2>
              <weddingEmotion code="2" anim="A" />
              <weddingEmotion code="2" anim="B" />
            </ms2>
            """);
        Assert.That(WeddingEmotionTable.Parse(dup).All.Count, Is.EqualTo(0), "duplicate code returns empty table");
    }

    [Test]
    public void OutboundWeddingPacketsMatchClientAndServerLayouts()
    {
        // Propose (mode 3): u8 3 + unicode name (weddingmanager.cpp:984, WeddingHandler.cs:141)
        var p3 = new ByteReader(Encode(WeddingAction.ProposeTo("Alice")));
        Assert.That(p3.ReadByte(), Is.EqualTo(0x03));
        Assert.That(p3.ReadUnicodeString(), Is.EqualTo("Alice"));
        Assert.That(p3.Available, Is.EqualTo(0));

        // ProposeAnswer (mode 4): u8 4 + i16 answer + i64 proposerId (weddingmanager.cpp:741, WeddingHandler.cs:164)
        var p4 = new ByteReader(Encode(WeddingAction.ReplyPropose(1, 123456789L)));
        Assert.That(p4.ReadByte(), Is.EqualTo(0x04));
        Assert.That(p4.ReadShort(), Is.EqualTo((short)1));
        Assert.That(p4.ReadLong(), Is.EqualTo(123456789L));
        Assert.That(p4.Available, Is.EqualTo(0));

        // ProposeCancel (mode 5): u8 5 + i64 targetId (weddingmanager.cpp:727, WeddingHandler.cs:199)
        var p5 = new ByteReader(Encode(WeddingAction.CancelPropose(987654321L)));
        Assert.That(p5.ReadByte(), Is.EqualTo(0x05));
        Assert.That(p5.ReadLong(), Is.EqualTo(987654321L));
        Assert.That(p5.Available, Is.EqualTo(0));

        // DivorceAnswer (mode 9): u8 9 + i16 (0xd yes, 0xe no) (weddingmanager.cpp:480, WeddingHandler.cs:100)
        var p9Yes = new ByteReader(Encode(WeddingAction.ReplyDivorce(true)));
        Assert.That(p9Yes.ReadByte(), Is.EqualTo(0x09));
        Assert.That(p9Yes.ReadShort(), Is.EqualTo((short)0x0d));
        Assert.That(p9Yes.Available, Is.EqualTo(0));
        var p9No = new ByteReader(Encode(WeddingAction.ReplyDivorce(false)));
        Assert.That(p9No.ReadByte(), Is.EqualTo(0x09));
        Assert.That(p9No.ReadShort(), Is.EqualTo((short)0x0e));
        Assert.That(p9No.Available, Is.EqualTo(0));

        // MutualAgree (mode 0x1E): u8 0x1e + u8 type + bool accept (weddingmanager.cpp:791,829, WeddingHandler.cs:355)
        var p1e = new ByteReader(Encode(WeddingAction.ReplyMutualAgree(3, true)));
        Assert.That(p1e.ReadByte(), Is.EqualTo(0x1E));
        Assert.That(p1e.ReadByte(), Is.EqualTo(3));
        Assert.That(p1e.ReadBool(), Is.True);
        Assert.That(p1e.Available, Is.EqualTo(0));
    }

    /// <summary>WeddingManager::OnResult 0xF / 0x10 / 0x11 (weddingmanager.cpp:584-586, FUN_140d73ff0): an OK box, not a passing notice.</summary>
    [TestCase(0x0f, "s_wedding_result_send_wedding_hall_reservation")]
    [TestCase(0x10, "s_wedding_result_send_wedding_hall_reservation_change")]
    [TestCase(0x11, "s_wedding_result_send_wedding_hall_reservation_cancel")]
    public void ASentReservationRequestShowsAnOkBox(int result, string key)
    {
        var boxes = new List<MessageBoxData>();
        var notices = new List<string>();
        var flow = new WeddingFlowController { Manager = new WeddingManagerState(), Str = k => k, ShowBox = boxes.Add, SystemNotice = notices.Add };
        Assert.That(flow.HandlePacket(new WeddingPacket(0x02) { Result = (byte)result }), Is.True);
        Assert.That(boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, key) }));
        Assert.That(notices, Is.Empty);
    }

    /// <summary>A manager's answer takes back the manager's own box, also from the queue; a box of another window that is up stays.</summary>
    [GameData]
    [TestCase("proposal")]
    [TestCase("step")]
    [TestCase("waiting")]
    public void AnAnswerTakesBackOnlyTheManagersOwnBox(string which)
    {
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            var flow = new WeddingFlowController { Manager = new WeddingManagerState(), Str = k => k, StrById = _ => "{0}" };
            void Ask() => flow.HandlePacket(which switch
            {
                "proposal" => new WeddingPacket(0x03) { Id = 5, Name = "Groom" },
                "step" => new WeddingPacket(0x1E) { Result = 1 },
                _ => new WeddingPacket(0x02) { Result = 0x11 },
            });
            void Answer()
            {
                if (which == "proposal") flow.HandlePacket(new WeddingPacket(0x02) { Result = 5 });
                else if (which == "step") flow.HandlePacket(new WeddingPacket(0x1F) { Result = 3 });
                else flow.CloseWaitingBox();
            }
            Ask();
            Assert.That(MessageBoxQueue.Current(), Is.Not.Null, "the manager's box is up");
            Answer();
            Assert.That(MessageBoxQueue.Current(), Is.Null, "and is taken back");

            Ask();
            var own = MessageBoxQueue.Current();
            var other = MessageBoxQueue.Create(1, "another window's question", null, "");
            MessageBoxQueue.Show(other);
            Assert.That((MessageBoxQueue.Current(), MessageBoxQueue.Contains(own)), Is.EqualTo((other, true)));
            Answer();
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(other), "the other window's box stays");
            Assert.That(MessageBoxQueue.Contains(own), Is.False, "the waiting one is gone");
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    [Test]
    public void SendProposeEnforcesAllClientPreconditionsAndSendsNothingOnError()
    {
        var state = new WeddingManagerState();
        var errors = new List<int>();
        var sent = new List<IOutPacket>();
        bool enabled = true, blockSameGender = true, hasRing = true, isFriend = true;
        byte selfGender = 0, targetGender = 1;
        bool inField = true;
        long now = 1_700_000_000L;

        state.IsEnabled = () => enabled;
        var flow = new WeddingFlowController
        {
            Manager = state,
            LocalGender = () => selfGender,
            BlockSameGender = () => blockSameGender,
            FindFieldUserByName = n => inField && n == "Bride" ? (20L, targetGender) : null,
            FindFieldUserGender = id => inField && id == 20L ? targetGender : null,
            UsableItemCount = _ => hasRing ? 1 : 0,
            IsBuddyFriend = id => isFriend && id == 20L,
            Now = () => now,
            ShowError = errors.Add,
            Send = sent.Add,
        };

        // Disabled -> 0x12
        enabled = false;
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x12));
        enabled = true;

        // Not in field -> 0x22
        inField = false;
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x22));
        inField = true;

        // Same gender blocked when feature 0x105 on -> 0x15
        targetGender = 0;
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x15));
        targetGender = 1;

        // Missing ring -> 0x1f
        hasRing = false;
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x1f));
        hasRing = true;

        // Not buddy -> 0x16
        isFriend = false;
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x16));
        isFriend = true;

        // Proxy states: 1->0x17, 2->0x18, 3->0x19, 5 within cooldown->0x1a
        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(1) });
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x17));

        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(2) });
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x18));

        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(3) });
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x19));

        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(5, n28: now - 3600) });
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x1a));
        // Exact equality boundary (IsOlderThanDays, timeutil.cpp:543: time + days * 86400 < now) is still on cooldown -> 0x1a
        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(5, n28: now - 2 * 86400) });
        Assert.That(flow.SendPropose("Bride"), Is.False);
        Assert.That(errors.Last(), Is.EqualTo(0x1a));
        Assert.That(sent, Is.Empty, "no error path may send a packet");

        // One second past the cooldown boundary -> allowed, sends mode 3
        state.OnPacket(new WeddingPacket(0) { Proxy = SampleProxy(5, n28: now - 2 * 86400 - 1) });
        Assert.That(flow.SendPropose("Bride"), Is.True);
        Assert.That(sent.Count, Is.EqualTo(1));
        var act = (WeddingAction)sent[0];
        Assert.That(act.Mode, Is.EqualTo(WeddingAction.Propose));
        Assert.That(act.Name, Is.EqualTo("Bride"));
    }

    [Test]
    public void WeddingEmotionRecordDiffersMatchesStateVfunc22()
    {
        // StateWeddingEmotion::vfunc_22 (@0x140ac7090, stateweddingemotiondata.cpp:233-253)
        var tablePlay = new WeddingEmotionPlayback(
            new WeddingEmotionPayload(UseTable: true, Code: 7, Anim: "", KeepHeldItem: false, Loop: false, DurationMs: 0, Force: true),
            null, 0);
        Assert.That(tablePlay.RecordDiffers(syncedUseTable: true, syncedCode: 7, syncedAnim: null), Is.False, "same table code");
        Assert.That(tablePlay.RecordDiffers(syncedUseTable: true, syncedCode: 8, syncedAnim: null), Is.True, "different table code forces UserSync");
        Assert.That(tablePlay.RecordDiffers(syncedUseTable: false, syncedCode: 7, syncedAnim: "Emotion_HandKiss_A"), Is.True, "useTable changed");

        var directPlay = new WeddingEmotionPlayback(
            new WeddingEmotionPayload(UseTable: false, Code: 0, Anim: "Emotion_HandKiss_A", KeepHeldItem: false, Loop: true, DurationMs: 20000, Force: true),
            null, 0);
        Assert.That(directPlay.RecordDiffers(syncedUseTable: false, syncedCode: 0, syncedAnim: "Emotion_HandKiss_A"), Is.False, "same direct anim");
        Assert.That(directPlay.RecordDiffers(syncedUseTable: false, syncedCode: 0, syncedAnim: "Emotion_Bow_A"), Is.True, "different direct anim forces UserSync");
        Assert.That(directPlay.RecordDiffers(syncedUseTable: true, syncedCode: 0, syncedAnim: "Emotion_HandKiss_A"), Is.True, "useTable changed");
    }

    [Test]
    public void ProposeReceiveAcceptDeclineTimeoutCancelAndDivorceBoxesWork()
    {
        var state = new WeddingManagerState();
        var boxes = new List<MessageBoxData>();
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var entered = new List<WeddingEmotionPayload>();
        int exits = 0, curState = 1;
        var taken = new List<MessageBoxData>();
        string faced = null;

        var flow = new WeddingFlowController
        {
            Manager = state,
            CharacterId = () => 10L,
            FindFieldUserByName = n => n == "Bride" ? (20L, (byte)1) : null,
            CurrentStateId = () => curState,
            ShowBox = boxes.Add,
            CloseBox = taken.Add,
            Send = sent.Add,
            SystemNotice = notices.Add,
            ChatNotice = (t, _) => notices.Add(t),
            FacePartner = n => faced = n,
            EnterEmotionState = p => { entered.Add(p); curState = WeddingFlowController.WeddingEmotionStateId; },
            ExitEmotionState = () => { exits++; curState = 1; },
        };
        state.Applied += m => flow.HandlePacket(m);

        // OnResult 0xf / 0x10 / 0x11 (weddingmanager.cpp:587-595): an OK box each, no notice
        foreach (byte result in new byte[] { 0x0f, 0x10, 0x11 }) state.OnPacket(new WeddingPacket(0x02) { Result = result });
        Assert.That(boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[]
        {
            (0, "s_wedding_result_send_wedding_hall_reservation"), (0, "s_wedding_result_send_wedding_hall_reservation_change"),
            (0, "s_wedding_result_send_wedding_hall_reservation_cancel"),
        }));
        Assert.That(notices, Is.Empty);
        boxes.Clear();

        // Mode 3: incoming proposal -> timed box, accept (1), decline (2), timeout (6)
        Assert.That(state.OnPacket(new WeddingPacket(0x03) { Id = 20L, Name = "Bride" }), Is.True);
        Assert.That(state.Target, Is.EqualTo("Bride"));
        Assert.That(boxes.Count, Is.EqualTo(1));
        var recvBox = boxes[0];
        Assert.That(recvBox.Type, Is.EqualTo(1));
        Assert.That(recvBox.EnterAllowed, Is.False);
        Assert.That(recvBox.Timer.Sec, Is.EqualTo(20));

        recvBox.Callback(0, recvBox);
        Assert.That(((WeddingAction)sent.Last()).Answer, Is.EqualTo((short)1));
        Assert.That(((WeddingAction)sent.Last()).CharacterId, Is.EqualTo(20L));

        recvBox.Callback(1, recvBox);
        Assert.That(((WeddingAction)sent.Last()).Answer, Is.EqualTo((short)2));

        recvBox.Timer.Button = 1;
        recvBox.Callback(1, recvBox);
        Assert.That(((WeddingAction)sent.Last()).Answer, Is.EqualTo((short)6));

        // Mode 2 result 3: proposer gets cancel box + plays Emotion_HandKiss_A facing partner
        sent.Clear();
        boxes.Clear();
        Assert.That(state.OnPacket(new WeddingPacket(0x02) { Result = 3 }), Is.True);
        Assert.That(faced, Is.EqualTo("Bride"));
        Assert.That(entered.Last().Anim, Is.EqualTo("Emotion_HandKiss_A"));
        Assert.That(boxes.Count, Is.EqualTo(1));
        var sentBox = boxes[0];
        // Timer expire sends nothing
        sentBox.Timer.Button = 1;
        sentBox.Callback(0, sentBox);
        Assert.That(sent, Is.Empty, "timer expiry on sent proposal box must not send cancel");
        Assert.That(exits, Is.EqualTo(1));

        // Manual cancel sends mode 5
        curState = WeddingFlowController.WeddingEmotionStateId;
        sentBox.Timer.Button = 0;
        sentBox.Callback(0, sentBox);
        Assert.That(((WeddingAction)sent.Single()).Mode, Is.EqualTo(WeddingAction.ProposeCancel));
        Assert.That(((WeddingAction)sent.Single()).CharacterId, Is.EqualTo(20L));

        // Mode 6: proposal accepted updates proxy, pops box, stops emotion, notices
        curState = WeddingFlowController.WeddingEmotionStateId;
        Assert.That(state.OnPacket(new WeddingPacket(0x06) { Proxy = SampleProxy(1) }), Is.True);
        Assert.That(state.ProxyState, Is.EqualTo(1));
        Assert.That(taken.Last(), Is.SameAs(sentBox));
        Assert.That(curState, Is.EqualTo(1));

        // Mode 8: divorce request -> Yes sends 0x0d, No sends 0x0e
        sent.Clear();
        boxes.Clear();
        Assert.That(state.OnPacket(new WeddingPacket(0x08)), Is.True);
        Assert.That(boxes.Count, Is.EqualTo(1));
        boxes[0].Callback(0, boxes[0]);
        Assert.That(((WeddingAction)sent.Last()).Mode, Is.EqualTo(WeddingAction.DivorceAnswer));
        Assert.That(((WeddingAction)sent.Last()).Answer, Is.EqualTo((short)0x0d));
        boxes[0].Callback(1, boxes[0]);
        Assert.That(((WeddingAction)sent.Last()).Answer, Is.EqualTo((short)0x0e));
    }

    [Test]
    public void CeremonySteps1E1FAndEmotion27MatchClientFlow()
    {
        var state = new WeddingManagerState();
        var boxes = new List<MessageBoxData>();
        var sent = new List<IOutPacket>();
        var entered = new List<WeddingEmotionPayload>();
        string typed = "";
        int exits = 0, curState = 1;
        var taken = new List<MessageBoxData>();

        var flow = new WeddingFlowController
        {
            Manager = state,
            CharacterId = () => 10L,
            CurrentStateId = () => curState,
            ShowBox = boxes.Add,
            CloseBox = taken.Add,
            ReadBoxInput = _ => typed,
            Send = sent.Add,
            EnterEmotionState = p => { entered.Add(p); curState = WeddingFlowController.WeddingEmotionStateId; },
            ExitEmotionState = () => { exits++; curState = 1; },
        };
        state.Applied += m => flow.HandlePacket(m);

        // Mode 0x1E result 1 & 2: acting start/end
        Assert.That(state.OnPacket(new WeddingPacket(0x1E) { Result = 1 }), Is.True);
        boxes.Last().Callback(0, boxes.Last());
        Assert.That(((WeddingAction)sent.Last()).Mode, Is.EqualTo(WeddingAction.MutualAgree));
        Assert.That(((WeddingAction)sent.Last()).AgreeType, Is.EqualTo(1));
        Assert.That(((WeddingAction)sent.Last()).AgreeAccept, Is.True);

        Assert.That(state.OnPacket(new WeddingPacket(0x1E) { Result = 2 }), Is.True);
        boxes.Last().Callback(1, boxes.Last());
        Assert.That(((WeddingAction)sent.Last()).AgreeType, Is.EqualTo(2));
        Assert.That(((WeddingAction)sent.Last()).AgreeAccept, Is.False);

        // Mode 0x1E result 3: vow nickname retries 3 times then ShowLastStep
        sent.Clear();
        boxes.Clear();
        Assert.That(state.OnPacket(new WeddingPacket(0x1E) { Result = 3, Name = "Bride" }), Is.True);
        Assert.That(state.Step, Is.EqualTo(0));
        typed = "Wrong";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var inputBox = boxes.Last();
            Assert.That(inputBox.Type, Is.EqualTo(0x0e));
            inputBox.Callback(0, inputBox);      // wrong -> shows retry error box
            var retryBox = boxes.Last();
            Assert.That(retryBox.Type, Is.EqualTo(0));
            retryBox.Callback(0, retryBox);      // increments step -> ShowStep or ShowLastStep
        }
        Assert.That(state.Step, Is.EqualTo(3));
        Assert.That(sent, Is.Empty, "wrong nickname attempts must not send");
        var finalBox = boxes.Last();
        Assert.That(finalBox.Type, Is.EqualTo(0));
        finalBox.Callback(0, finalBox);
        Assert.That(((WeddingAction)sent.Single()).AgreeType, Is.EqualTo(3));
        Assert.That(((WeddingAction)sent.Single()).AgreeAccept, Is.True);

        // Exact match with surrounding commas trimmed sends immediately
        sent.Clear();
        boxes.Clear();
        state.OnPacket(new WeddingPacket(0x1E) { Result = 3, Name = "Bride" });
        typed = ",Bride,";
        boxes.Last().Callback(0, boxes.Last());
        Assert.That(((WeddingAction)sent.Single()).AgreeType, Is.EqualTo(3));
        Assert.That(((WeddingAction)sent.Single()).AgreeAccept, Is.True);

        // Mode 0x1F result 3 ends step sequence and pops box
        Assert.That(state.OnPacket(new WeddingPacket(0x1F) { Result = 3 }), Is.True);
        Assert.That(state.Step, Is.EqualTo(WeddingManagerState.StepMax + 1));
        Assert.That(taken.Single(), Is.SameAs(boxes.Last()));

        // Mode 0x27 result 2 plays table emotion; result 3 stops it
        Assert.That(state.OnPacket(new WeddingPacket(0x27) { Result = 2, EmotionId = 5, EmotionFlagB2D = true, EmotionFlagB2C = true, EmotionValue = 4000 }), Is.True);
        Assert.That(entered.Last().UseTable, Is.True);
        Assert.That(entered.Last().Code, Is.EqualTo(5u));
        Assert.That(entered.Last().KeepHeldItem, Is.True);
        Assert.That(entered.Last().Loop, Is.True);
        Assert.That(entered.Last().DurationMs, Is.EqualTo(4000));

        // Playback sequence stepping & timeout
        var table = WeddingEmotionTable.Parse(XDocument.Parse("<ms2><weddingEmotion code=\"5\" anim=\"A,B\"/></ms2>"));
        var playback = new WeddingEmotionPlayback(entered.Last(), table, 1000);
        Assert.That(playback.StartAnimation(), Is.EqualTo("A"));
        Assert.That(playback.NextAnimation(2000), Is.EqualTo(("B", true)));
        Assert.That(playback.NextAnimation(3000), Is.EqualTo(("A", true)));
        Assert.That(playback.NextAnimation(6000), Is.Null, "stops once duration elapses");

        Assert.That(state.OnPacket(new WeddingPacket(0x27) { Result = 3 }), Is.True);
        Assert.That(exits, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void PopupMenuProposeShowsConfirmBoxAndSendsNothingOnCancel()
    {
        var p = Packs();
        var src = TestData.Movies(p);
        var model = new UiModel(GameTables.Shared(p, "en")) { HasLocalPlayer = true };
        var boxes = new List<MessageBoxData>();
        var proposed = new List<string>();
        bool weddingOn = true;
        var c = new PopupMenuController
        {
            SelfCharacterId = 1001,
            WeddingEnabled = () => weddingOn,
            ShowBox = boxes.Add,
            WorldToMovie = _ => (200f, 300f),
        };
        c.ProposeTarget += proposed.Add;
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 20_000_000, c.Libraries);
        player.StageW = 1920; player.StageH = 1080;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));

        c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "Bride", CharacterId = 4002, Alive = true });
        Assert.That(c.Items, Does.Contain(PopupMenuController.Propose), "Propose 0x321 listed when wedding enabled");

        c.ItemClick(PopupMenuController.Propose);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(1));
        Assert.That(proposed, Is.Empty, "confirm box shown first; nothing sent yet");

        // Cancel (button 1) sends nothing
        boxes[0].Callback(1, boxes[0]);
        Assert.That(proposed, Is.Empty, "cancel must not propose");

        // Confirm (button 0) proposes to Bride
        boxes[0].Callback(0, boxes[0]);
        Assert.That(proposed, Is.EqualTo(new[] { "Bride" }));

        // Wedding disabled omits Propose item
        c.ClosePopup();
        weddingOn = false;
        c.OpenOnFieldPc(100, 2, new PopupMenuTarget { Name = "Bride", CharacterId = 4002, Alive = true });
        Assert.That(c.Items, Does.Not.Contain(PopupMenuController.Propose));
    }

    [Test]
    [GameData]
    public void WeddingProposeItemIdPreservesFullIntegerPrecision()
    {
        var tables = GameTables.Shared(Packs(), "KR");
        if (tables.WeddingHalls.Count == 0) return;  // GMS2 has no wedding constants
        Assert.That(tables.WeddingProposeItemId, Is.EqualTo(20001697),
            "WeddingProposeItemID (20001697) exceeds float 24-bit mantissa and must be read via Int");
    }
}
