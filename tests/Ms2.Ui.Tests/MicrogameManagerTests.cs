using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The micro game state machine (CMicroGameManagerCli::OnMicrogamePacket @0x140b73cc0 and the banner listeners
/// UIBannerEventListenerRpsGame @0x140bac2f0 / UIBannerEventListenerCoupleDance @0x140bac880): the checks, the sends and the boxes.</summary>
public class MicrogameManagerTests
{
    sealed class Env
    {
        public readonly List<MicrogameSend> Sent = new();
        public readonly List<string> Notices = new(), Closed = new();
        public readonly List<MicrogameBox> Boxes = new();
        public readonly HashSet<long> Blocked = new();
        public readonly HashSet<long> Absent = new();
        public int EventDialogCloses;
        public MicrogameManager M;

        public Env()
        {
            M = new MicrogameManager
            {
                Send = Sent.Add,
                Notice = Notices.Add,
                StringId = id => "id" + id.ToString("x"),
                StringKey = k => k,
                Format = (t, n) => t + "|" + n,
                NameOf = id => "p" + id,
                IsBlocked = Blocked.Contains,
                InField = id => !Absent.Contains(id),
                IsSelf = id => id == 1,
                ShowBox = Boxes.Add,
                CloseBox = Closed.Add,
                BoxSeconds = 20,
                DanceEventId = () => 77,
                CloseEventDialog = () => EventDialogCloses++,
            };
        }
    }

    [Test]
    public void ARockPaperScissorsBannerChallengeSendsOnlyAfterTheChecks()
    {
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner));
        Assert.That(e.M.RpsChallenge(1), Is.False, "the own banner shows the close box");
        Assert.That(e.Boxes.Single().Tag, Is.EqualTo(MicrogameManager.BannerCloseTag));
        e.Blocked.Add(5);
        Assert.That(e.M.RpsChallenge(5), Is.False);
        Assert.That(e.Notices, Is.EqualTo(new[] { "id" + 0xd08.ToString("x") }));
        Assert.That(e.Sent, Is.Empty);
        e.M.WithinDistance = () => false;
        Assert.That(e.M.RpsChallenge(6), Is.False);
        Assert.That(e.Notices.Last(), Is.EqualTo("id" + 0xd01.ToString("x")));
        e.M.WithinDistance = () => true;
        Assert.That(e.M.RpsChallenge(6), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { new RpsChallenge(6) }));
    }

    [Test]
    public void ARequestInTheBannerStateIsAcceptedThroughItsBox()
    {
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        e.M.OnPacket(new RpsRequestReceived(9));
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { new RpsRequestAccepted(9) }));
        Assert.That(e.Boxes.Single(), Is.EqualTo(new MicrogameBox(MicrogameManager.RpsRequestTag, "id" + 0xd0e.ToString("x") + "|p9", "p9", 0, 9, 20, 0)));
        Assert.That(e.M.RequestBoxOpen, Is.True);
        e.M.RequestBoxResult(0);
        Assert.That(e.Sent.Last(), Is.EqualTo(new RpsAccept(9)));
        Assert.That((e.M.State, e.M.Partner, e.M.SubState), Is.EqualTo((MicrogameManager.StateRps, 9L, MicrogameManager.SubRpsWaiting)));
        Assert.That(e.M.RequestBoxOpen, Is.False);
    }

    [Test]
    public void ADeclinedRequestSendsTheDecline()
    {
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        e.M.OnPacket(new RpsRequestReceived(9));
        e.M.RequestBoxResult(1);
        Assert.That(e.Sent.Last(), Is.EqualTo(new RpsDecline(9)));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner));
    }

    [TestCase(0)] [TestCase(1)]
    public void ARequestOfAPlayerWhoLeftTheFieldGetsNoAnswer(int button)
    {
        // uimessagebox.cpp:2312, :2362: without the requester's PC neither packet nor state
        foreach (bool dance in new[] { false, true })
        {
            var e = new Env();
            e.M.OnPacket(dance ? new DanceBannerMessage(77) : new RpsBannerMessage());
            e.M.OnPacket(dance ? new DanceRequestReceived(77, 9) : new RpsRequestReceived(9));
            e.Sent.Clear();
            e.Absent.Add(9);
            e.M.RequestBoxResult(button);
            Assert.That(e.Sent, Is.Empty, $"dance {dance}");
            Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner), $"dance {dance}");
            Assert.That(e.M.RequestBoxOpen, Is.False, $"dance {dance}");
        }
    }

    [Test]
    public void AStateThePlayerRefusesIsNotKept()
    {
        // dead, on a mount without the state, or without the partner's PC: GetCurStateId stays another, so later packets do nothing
        var e = new Env();
        e.M.PlayerIs = _ => false;
        int starts = 0, resets = 0;
        e.M.DanceStarted += _ => starts++;
        e.M.RpsRoundReset += () => resets++;
        e.M.OnPacket(new DanceRequestSentMessage(77, 9));
        Assert.That((e.M.State, e.M.Partner, e.M.SubState), Is.EqualTo((MicrogameManager.StateIdle, 0L, 0)));
        e.M.OnPacket(new DanceStartMessage(77, new ushort[] { 0 }));
        e.M.OnPacket(new RpsRequestSentMessage(9));
        e.M.OnPacket(new RpsResetMessage());
        Assert.That((starts, resets), Is.EqualTo((0, 0)));
        e.M.OnPacket(new RpsBannerMessage());
        Assert.That((e.M.State, e.M.BannerId), Is.EqualTo((MicrogameManager.StateIdle, 0)));
        e.M.OnPacket(new RpsRequestReceived(9));
        Assert.That(e.Sent.Last(), Is.EqualTo(new RpsRefuse(9)), "no banner is open");
    }

    [TestCase(false)] [TestCase(true)]
    public void AServerThatNeverAnswersDoesNotHoldTheRequester(bool dance)
    {
        var e = new Env();
        long now = 1000;
        e.M.Clock = () => now;
        e.M.OnPacket(dance ? new DanceRequestSentMessage(77, 9) : new RpsRequestSentMessage(9));
        int state = e.M.State;
        now += 20_000;
        e.M.WaitingBoxResult(MicrogameBox.TimedOut);
        e.M.Tick();
        Assert.That((e.M.State, e.Sent.Count), Is.EqualTo((state, 0)), "the box's time alone sends nothing");
        now += MicrogameManager.NoAnswerMs;
        e.M.Tick();
        e.M.Tick();
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateIdle));
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { dance ? new DanceCancelWaiting(77, 9) : new RpsCancelWaiting(9) }));
    }

    [TestCase(false)] [TestCase(true)]
    public void AStartThatNeverComesFreesThePlayerWhoAccepted(bool dance)
    {
        var e = new Env();
        long now = 1000;
        e.M.Clock = () => now;
        e.M.OnPacket(dance ? new DanceBannerMessage(77) : new RpsBannerMessage());
        e.M.OnPacket(dance ? new DanceRequestReceived(77, 9) : new RpsRequestReceived(9));
        e.M.RequestBoxResult(0);
        e.Sent.Clear();
        now += 20_000 + MicrogameManager.NoAnswerMs;
        e.M.Tick();
        Assert.That((e.M.State, e.Sent.Count), Is.EqualTo((MicrogameManager.StateIdle, 0)), "no request of ours to cancel");
    }

    [TestCase(false)] [TestCase(true)]
    public void AStartedGameIsNotEndedByTheWait(bool dance)
    {
        var e = new Env();
        long now = 1000;
        e.M.Clock = () => now;
        e.M.OnPacket(dance ? new DanceRequestSentMessage(77, 9) : new RpsRequestSentMessage(9));
        now += 19_000;
        e.M.OnPacket(dance ? new DanceAcceptedMessage(77, 9) : new RpsAcceptedMessage(9));
        now += 10_000;
        e.M.Tick();
        int state = dance ? MicrogameManager.StateDance : MicrogameManager.StateRps;
        Assert.That(e.M.State, Is.EqualTo(state), "the accepted wait starts over");
        e.M.OnPacket(dance ? new DanceStartMessage(77, new ushort[] { 0 }) : new RpsResetMessage());
        now += 600_000;
        e.M.Tick();
        Assert.That((e.M.State, e.Sent.Count), Is.EqualTo((state, 0)));
    }

    [Test]
    public void ARequestOutsideTheBannerStateIsRefused()
    {
        var e = new Env();
        e.M.OnPacket(new RpsRequestReceived(9));
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { new RpsRefuse(9) }));
        Assert.That(e.Boxes, Is.Empty);
    }

    [Test]
    public void TheRequestersWaitingBoxCancelsAndGoesBackToIdle()
    {
        var e = new Env();
        e.M.OnPacket(new RpsRequestSentMessage(4));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateRps));
        Assert.That(e.Boxes.Single().Tag, Is.EqualTo(MicrogameManager.RpsWaitingTag));
        e.M.WaitingBoxResult(0);
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { new RpsCancelWaiting(4) }));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateIdle));
    }

    [Test]
    public void ADeclineClosesTheWaitingBoxAndNamesThePlayer()
    {
        var e = new Env();
        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnPacket(new RpsDeclinedMessage(4));
        Assert.That(e.Closed, Is.EqualTo(new[] { MicrogameManager.RpsWaitingTag }));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateIdle));
        Assert.That(e.Notices.Single(), Does.EndWith("|p4"));
    }

    [Test]
    public void TheRoundResetRaisesItsEvent()
    {
        var e = new Env();
        int resets = 0;
        e.M.RpsRoundReset += () => resets++;
        e.M.OnPacket(new RpsResetMessage());
        Assert.That(resets, Is.EqualTo(0), "sub 4 only in the rock paper scissors state");
        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnPacket(new RpsResetMessage());
        Assert.That(resets, Is.EqualTo(1));
        Assert.That(e.M.SubState, Is.EqualTo(MicrogameManager.SubRpsReset));
    }

    [Test]
    public void TheCoupleDanceChallengeCarriesTheEventId()
    {
        var e = new Env();
        e.M.OnPacket(new DanceBannerMessage(0));
        Assert.That(e.M.BannerId, Is.EqualTo(MicrogameManager.BannerDance));
        e.M.DanceEventRunning = () => false;
        Assert.That(e.M.DanceChallenge(8), Is.False);
        Assert.That(e.Notices.Single(), Is.EqualTo("s_microgame_couple_dance_end_event"));
        e.M.DanceEventRunning = () => true;
        Assert.That(e.M.DanceChallenge(8), Is.True);
        Assert.That(e.Sent.Single(), Is.EqualTo(new DanceChallenge(77, 8)));
    }

    [Test]
    public void ACoupleDanceRequestNeedsTheDanceBanner()
    {
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        e.M.OnPacket(new DanceRequestReceived(3, 9));
        Assert.That(e.Sent.Single(), Is.EqualTo(new DanceRefuse(3, 9)));
        e.Sent.Clear();
        e.M.OnPacket(new DanceBannerMessage(0));
        e.M.OnPacket(new DanceRequestReceived(3, 9));
        Assert.That(e.Sent.Single(), Is.EqualTo(new DanceRequestAccepted(3, 9)));
        e.M.RequestBoxResult(0);
        Assert.That(e.Sent.Last(), Is.EqualTo(new DanceAccept(3, 9)));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateDance));
    }

    [Test]
    public void TheDanceStartOnlyReachesAPlayerInTheDanceState()
    {
        var e = new Env();
        int starts = 0;
        e.M.DanceStarted += _ => starts++;
        e.M.OnPacket(new DanceStartMessage(1, new ushort[] { 1, 2 }));
        Assert.That(starts, Is.EqualTo(0));
        e.M.OnPacket(new DanceRequestSentMessage(1, 4));
        e.M.OnPacket(new DanceStartMessage(1, new ushort[] { 1, 2 }));
        Assert.That(starts, Is.EqualTo(1));
        Assert.That(e.Closed, Is.EqualTo(new[] { MicrogameManager.DanceWaitingTag }));
    }

    [Test]
    public void TheWaitingBoxesCarryTheBoxTimer()
    {
        var e = new Env();
        e.M.OnPacket(new RpsRequestSentMessage(4));
        Assert.That(e.Boxes.Single().Seconds, Is.EqualTo(20));
        e.M.WaitingBoxResult(0);
        e.M.OnPacket(new DanceRequestSentMessage(1, 4));
        Assert.That(e.Boxes.Last().Seconds, Is.EqualTo(20));
    }

    [TestCase(MicrogameManager.RpsRequestTag, 20, 0)]
    [TestCase(MicrogameManager.RpsWaitingTag, 20, 0x20)]
    [TestCase(MicrogameManager.DanceRequestTag, 20, 0)]
    [TestCase(MicrogameManager.DanceWaitingTag, 20, 0x20)]
    [TestCase(MicrogameManager.BannerCloseTag, 0, 0)]
    public void NoMicrogameBoxIsAnsweredByEnter(string tag, int seconds, int label)
    {
        var got = new List<int>();
        var box = new MicrogameBox(tag, "text", "", 0, 4, seconds, label).Create(got.Add, "label");
        Assert.That(box.EnterAllowed, Is.False);
        bool waiting = label != 0, request = tag is MicrogameManager.RpsRequestTag or MicrogameManager.DanceRequestTag;
        Assert.That((box.Type, box.Msg, box.Extra, box.Modaless, box.NoInputBlock), Is.EqualTo((waiting ? 0 : 1, "text", tag, false, request)));
        Assert.That(box.Sound, Is.EqualTo(MessageBoxData.SoundName(waiting ? 2 : 3)));
        Assert.That(box.HasTimer, Is.EqualTo(seconds > 0));
        Assert.That(box.Btn0 == "label", Is.EqualTo(label != 0));
        Assert.That(box.InvokeCallback(1, null), Is.True);
        Assert.That(got, Is.EqualTo(new[] { 1 }), "the button goes to the owner");
    }

    /// <summary>The waiting box has the cancel alone (microgamemanagercli.cpp:253, :522), so neither a button nor Esc closes it without
    /// taking the challenge back; its time running out sends nothing (uibannereventlistener.cpp:216) and the state waits for the server.</summary>
    [Test]
    public void TheWaitingBoxHasTheCancelAloneAndATimeoutSendsNothing()
    {
        foreach (bool dance in new[] { false, true })
            foreach (bool timeout in new[] { false, true })
            {
                var e = new Env();
                if (dance) e.M.OnPacket(new DanceRequestSentMessage(1, 4)); else e.M.OnPacket(new RpsRequestSentMessage(4));
                int sent = e.Sent.Count, state = e.M.State;
                var box = e.Boxes.Single().Create(b => e.M.WaitingBoxResult(b), "Cancel");
                Assert.That((box.Btn0, box.Btn1, box.Btn2, box.EscapeButton), Is.EqualTo(("Cancel", "", "", 0)));
                if (timeout) box.OnPopupTimerComplete(true);
                box.InvokeCallback(box.EscapeButton, null);
                Assert.That(e.Sent.Count - sent, Is.EqualTo(timeout ? 0 : 1), $"dance {dance} timeout {timeout}");
                Assert.That(e.M.State, Is.EqualTo(timeout ? state : MicrogameManager.StateIdle));
            }
    }

    /// <summary>Sub 10 hands every item with its grade to the reward notify.</summary>
    [Test]
    public void TheRewardListReachesItsListener()
    {
        var e = new Env();
        var got = new List<(int, ushort)>();
        e.M.RpsRewardList += items => got.AddRange(items);
        e.M.OnPacket(new RpsRewardList(new[] { (30001533, (ushort)1), (20302430, (ushort)2) }));
        Assert.That(got, Is.EqualTo(new[] { (30001533, (ushort)1), (20302430, (ushort)2) }));
    }

    [Test]
    public void APlayerNotInTheFieldIsIgnored()
    {
        var e = new Env();
        e.Absent.Add(4);
        e.M.OnPacket(new RpsBannerMessage());
        e.M.OnPacket(new RpsRequestReceived(4));
        Assert.That(e.Sent, Is.Empty, "no refusal and no box for a requester the field does not have");
        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnPacket(new DanceRequestSentMessage(1, 4));
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner));
        Assert.That(e.Boxes, Is.Empty);
    }

    [Test]
    public void ADeclineFromAnotherPlayerKeepsTheGame()
    {
        var e = new Env();
        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnPacket(new RpsDeclinedMessage(5));
        Assert.That((e.M.State, e.M.Partner), Is.EqualTo((MicrogameManager.StateRps, 4L)));
        Assert.That(e.Notices, Is.Empty);
        Assert.That(e.Closed, Is.EqualTo(new[] { MicrogameManager.RpsWaitingTag }), "the waiting box closes before the partner check");
        var d = new Env();
        d.M.OnPacket(new DanceRequestSentMessage(1, 4));
        d.M.OnPacket(new DanceDeclinedMessage(1, 5));
        Assert.That(d.M.State, Is.EqualTo(MicrogameManager.StateDance));
        Assert.That(d.Notices, Is.Empty);
    }

    [Test]
    public void TheFailureNoticesNameThePlayer()
    {
        var e = new Env();
        e.M.OnPacket(new RpsFailedMessage(4, 1));
        e.M.OnPacket(new DanceFailedMessage(1, 6, 9));
        Assert.That(e.Notices, Is.EqualTo(new[] { "id" + 0xd07.ToString("x") + "|p4", "s_microgame_couple_dance_failed|p6" }));
    }

    [Test]
    public void TheBlockNoticeComesOnlyAfterTheStateChecks()
    {
        var e = new Env();
        e.Blocked.Add(9);
        e.M.OnPacket(new RpsRequestReceived(9));
        e.M.OnPacket(new DanceRequestReceived(3, 9));
        Assert.That(e.Notices, Is.Empty, "outside the banner state a blocked requester is refused without the notice");
        Assert.That(e.Sent, Is.EqualTo(new MicrogameSend[] { new RpsRefuse(9), new DanceRefuse(3, 9) }));
        e.M.OnPacket(new DanceBannerMessage(0));
        e.M.OnPacket(new DanceRequestReceived(3, 9));
        Assert.That(e.Notices, Is.EqualTo(new[] { "s_microgame_couple_dance_response_failed_blocked_user" }));
    }

    [Test]
    public void TheDanceChallengeChecksTheEventBeforeTheBlock()
    {
        var e = new Env();
        e.Blocked.Add(8);
        e.M.DanceEventRunning = () => false;
        Assert.That(e.M.DanceChallenge(8), Is.False);
        Assert.That(e.Notices, Is.EqualTo(new[] { "s_microgame_couple_dance_end_event" }));
    }

    [Test]
    public void TheCardAndTheAnswerNeedTheGameState()
    {
        var e = new Env();
        int cards = 0, answers = 0;
        e.M.RpsCardPlay += _ => cards++;
        e.M.DanceAnswered += _ => answers++;
        e.M.OnPacket(new RpsCardPlayed(0, 1, 2));
        e.M.OnPacket(new DanceAnswerMessage(1, 0, true, 1, 2));
        Assert.That((cards, answers), Is.EqualTo((0, 0)));
        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnPacket(new RpsCardPlayed(0, 1, 2));
        Assert.That(cards, Is.EqualTo(1));
    }

    [Test]
    public void TheDanceStageFollowsTheStartAndTheAnsweredStage()
    {
        var e = new Env();
        e.M.OnPacket(new DanceRequestSentMessage(1, 4));
        e.M.OnPacket(new DanceStartMessage(1, new ushort[] { 1, 2, 3 }));
        Assert.That(e.M.DanceRound, Is.EqualTo(0));
        e.M.OnPacket(new DanceAnswerMessage(1, 0, true, 1, 2));
        Assert.That(e.M.DanceRound, Is.EqualTo(1));
        e.M.OnPacket(new DanceAnswerMessage(1, 2, false, 1, 2));
        Assert.That(e.M.DanceRound, Is.EqualTo(3), "the answer's stage, not a count of answers");
        e.M.OnPacket(new DanceStartMessage(1, new ushort[] { 1, 2, 3 }));
        Assert.That(e.M.DanceRound, Is.EqualTo(0));
    }

    [Test]
    public void TheDanceStartClosesTheEventWindowAndNeedsTheEvent()
    {
        var e = new Env();
        int starts = 0;
        e.M.DanceStarted += _ => starts++;
        e.M.OnPacket(new DanceRequestSentMessage(1, 4));
        e.M.DanceEventRunning = () => false;
        e.M.OnPacket(new DanceStartMessage(1, new ushort[] { 1 }));
        Assert.That(starts, Is.EqualTo(0));
        Assert.That(e.EventDialogCloses, Is.EqualTo(1));
        Assert.That(e.Closed, Is.Empty, "without the event the waiting box stays");
    }

    [Test]
    public void ToIdleKeepsTheRequestBoxAndItsAnswer()
    {
        // StateMicroGameRps::vfunc_5 (@0x140b86810) and the dance's vfunc_5 close no box: a hit or an event end while a partner's
        // request box is open leaves it up, and its button still answers (UIMessageBox::HandleRpsGameRequestButton sends
        // Microgame 2 or 3 whatever the state is).
        var rps = new Env();
        rps.M.OnPacket(new RpsBannerMessage());
        rps.M.OnPacket(new RpsRequestReceived(9));
        Assert.That(rps.M.RequestBoxOpen, Is.True);
        rps.M.ToIdle();
        Assert.That(rps.M.State, Is.EqualTo(MicrogameManager.StateIdle));
        Assert.That(rps.M.RequestBoxOpen, Is.True);
        Assert.That(rps.Closed, Is.Empty);
        rps.M.RequestBoxResult(1);
        Assert.That(rps.Sent.Last(), Is.EqualTo(new RpsDecline(9)));

        var dance = new Env();
        dance.M.OnPacket(new DanceBannerMessage(9));
        dance.M.OnPacket(new DanceRequestReceived(9, 4));
        Assert.That(dance.M.RequestBoxOpen, Is.True);
        dance.M.ToIdle();
        Assert.That(dance.M.RequestBoxOpen, Is.True);
        Assert.That(dance.Closed, Is.Empty);
    }

    [Test]
    public void ToIdleLeavesTheWaitingBoxAndItsResultIsInertOutsideTheState()
    {
        // OnRpsWaitingBoxResult (uibannereventlistener.cpp:214) acts only in 0x3c: a waiting box left over after the state
        // went idle sends nothing when it is answered.
        var rps = new Env();
        rps.M.OnPacket(new RpsRequestSentMessage(4));
        Assert.That(rps.M.WaitingBoxOpen, Is.True);
        rps.M.ToIdle();
        Assert.That(rps.M.WaitingBoxOpen, Is.True);
        Assert.That(rps.Closed, Is.Empty);
        int sent = rps.Sent.Count;
        rps.M.WaitingBoxResult(0);
        Assert.That(rps.Sent.Count, Is.EqualTo(sent));

        var dance = new Env();
        dance.M.OnPacket(new DanceRequestSentMessage(9, 4));
        dance.M.ToIdle();
        Assert.That(dance.M.WaitingBoxOpen, Is.True);
        Assert.That(dance.Closed, Is.Empty);
    }

    [Test]
    public void ToIdleAfterTheBannerRefusesRpsRequestsLikeAFieldChange()
    {
        // A field change rebuilds the PC in a fresh state; the HUD resets the manager with ToIdle then, so a request that
        // arrives in the new field is refused (the PC is not in 0x3b) instead of opening a box.
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        int changes = 0;
        e.M.StateChanged += () => changes++;
        e.M.ToIdle();
        Assert.That((e.M.State, e.M.BannerId, changes), Is.EqualTo((MicrogameManager.StateIdle, 0, 1)));
        e.M.OnPacket(new RpsRequestReceived(9));
        Assert.That(e.M.RequestBoxOpen, Is.False);
        Assert.That(e.Sent.Last(), Is.EqualTo(new RpsRefuse(9)));
    }

    [Test]
    public void EventEndLeavesOnlyMatchingGameOrBannerState()
    {
        // GameEventRpsCli::vfunc_6 (@0x140ce5990): leaves 0x3c or 0x3b(banner 1), ignores 0x3b(banner 2) and 0x45.
        var e = new Env();
        e.M.OnPacket(new RpsBannerMessage());
        e.M.OnDanceEventEnded();
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner), "dance end does not leave RPS banner");
        e.M.OnRpsEventEnded();
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateIdle));

        e.M.OnPacket(new RpsRequestSentMessage(4));
        e.M.OnRpsEventEnded();
        Assert.That((e.M.State, e.M.WaitingBoxOpen), Is.EqualTo((MicrogameManager.StateIdle, true)), "the event end closes no box (gameeventcli.cpp:1000-1020)");

        // GameEventCoupleDanceCli::vfunc_6 (@0x140ce5ca0): leaves 0x45 or 0x3b(banner 2), ignores 0x3b(banner 1) and 0x3c.
        e.M.OnPacket(new DanceBannerMessage(9));
        e.M.OnRpsEventEnded();
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateBanner), "RPS end does not leave Dance banner");
        e.M.OnDanceEventEnded();
        Assert.That(e.M.State, Is.EqualTo(MicrogameManager.StateIdle));

        e.M.OnPacket(new DanceRequestSentMessage(9, 4));
        e.M.OnDanceEventEnded();
        Assert.That((e.M.State, e.M.WaitingBoxOpen), Is.EqualTo((MicrogameManager.StateIdle, true)), "the event end closes no box (gameeventcli.cpp:1000-1020)");
    }
}
