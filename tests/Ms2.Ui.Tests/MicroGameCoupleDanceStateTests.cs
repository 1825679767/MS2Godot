using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>StateMicroGameCoupleDance (state 0x45, client/ms2/statemicrogame.cpp:707-1215) and CoupleDanceSyncTail (state.cpp:2217-2248).</summary>
public class MicroGameCoupleDanceStateTests
{
    static CoupleDanceEvent MakeEvent(int maxRound = 2, int goodEndCount = 1) => new(
        Id: 10,
        EventId: 100,
        Begin: 0,
        End: 9999999999,
        DailyItems: Array.Empty<(int, int, int)>(),
        GoodEndCount: goodEndCount,
        MaxRound: maxRound,
        Dances: new[] { "Dance_A", "Dance_B", "Dance_C" },
        Steps: new[]
        {
            ("Act_Start", "msg_start"),        // 0: Start
            ("Act_Intro", "msg_intro"),        // 1: Stage intro
            ("Act_WaitPick", "msg_pick"),      // 2: PlayStage
            ("Act_Answer", "msg_answer"),      // 3: Answer
            ("Act_Good", "msg_good"),          // 4: EndStage good
            ("Act_Miss", "msg_miss"),          // 5: EndStage miss
            ("Act_BadEnd", "msg_bad_end"),     // 6: FinishDance bad
            ("Act_GoodEnd", "msg_good_end"),   // 7: FinishDance good
        },
        FieldId: 0);

    [Test]
    public void FullTwoStageDanceRunsEverySubStateAnimationMessageAndOpensEventDialog()
    {
        var ev = MakeEvent(maxRound: 2, goodEndCount: 1);
        var st = new MicroGameCoupleDanceState();
        st.Enter(partner: 2002, sub: MicroGameCoupleDanceState.SubWaiting);
        Assert.That((st.Active, st.Partner, st.Sub), Is.EqualTo((true, 2002, MicroGameCoupleDanceState.SubWaiting)));

        // Start (FUN_140b89510): 0xaa, step 0 message + anim, 3000 ms deadline
        Assert.That(st.Start(new ushort[] { 1, 2 }, ev, 1000, out var ui), Is.True);
        Assert.That((st.Sub, st.Action, st.Stage, st.Score), Is.EqualTo((MicroGameCoupleDanceState.SubStart, "Act_Start", 0, 0)));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.ShowMessage, 0, "msg_start", 3000, 0)));

        // Before deadline: no advance
        Assert.That(st.Tick(3999, ev, out ui), Is.False);
        Assert.That((st.Sub, ui.Kind), Is.EqualTo((MicroGameCoupleDanceState.SubStart, DanceUiKind.None)));

        // 0xaa -> 0xab (FUN_140b8a290): stage 1 intro
        Assert.That(st.Tick(4000, ev, out ui), Is.False);
        Assert.That((st.Sub, st.Action), Is.EqualTo((MicroGameCoupleDanceState.SubIntro, "Act_Intro")));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.ShowStageMessage, 1, "msg_intro", 3000, 0)));

        // 0xab -> 0xac (PlayStage): shows picker with stages[0] = 1
        Assert.That(st.Tick(7000, ev, out ui), Is.False);
        Assert.That((st.Sub, st.Action), Is.EqualTo((MicroGameCoupleDanceState.SubPlay, "Act_WaitPick")));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.ShowPicker, 0, "", 0, 1)));

        // Answer (FUN_140b89880) stage 0 good: 0xad, Dance_B, score = 1
        Assert.That(st.Answer(0, good: true, dance: 1, partnerDance: 1, ev, 8000, out ui), Is.True);
        Assert.That((st.Sub, st.Action, st.Good, st.Score), Is.EqualTo((MicroGameCoupleDanceState.SubDance, "Dance_B", true, 1)));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.HidePickerAndShowMessage, 0, "msg_answer", 3000, 0)));

        // EndOfSequence does NOT clear m_str in sub 0xad (statemicrogame.cpp:784)
        st.OnSequenceEnded("Dance_B");
        Assert.That(st.Action, Is.EqualTo("Dance_B"));

        // 0xad -> 0xae -> 0xaf (EndStage good: step 4)
        Assert.That(st.Tick(11000, ev, out ui), Is.False);
        Assert.That(st.Sub, Is.EqualTo(MicroGameCoupleDanceState.SubEndWait));
        Assert.That(st.Tick(11000, ev, out ui), Is.False);
        Assert.That((st.Sub, st.Action), Is.EqualTo((MicroGameCoupleDanceState.SubEndStage, "Act_Good")));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.ShowMessage, 0, "msg_good", 3000, 0)));

        // EndOfSequence DOES clear m_str outside 0xad
        st.OnSequenceEnded("Act_Good");
        Assert.That(st.Action, Is.EqualTo(""));

        // 0xaf -> next stage (stage 1, 0xab)
        Assert.That(st.Tick(14000, ev, out ui), Is.False);
        Assert.That((st.Sub, st.Stage), Is.EqualTo((MicroGameCoupleDanceState.SubIntro, 1)));
        Assert.That(ui, Is.EqualTo(new DanceStepUi(DanceUiKind.ShowStageMessage, 2, "msg_intro", 3000, 0)));

        // Stage 2: 0xab -> 0xac -> Answer miss -> 0xad -> 0xae -> 0xaf (step 5 miss) -> 0xb0 (good end, step 7 since score 1 >= 1) -> 0xb1 leave + open event dialog
        Assert.That(st.Tick(17000, ev, out ui), Is.False);
        Assert.That(ui.PreviousDance, Is.EqualTo(2));
        Assert.That(st.Answer(1, good: false, dance: 0, partnerDance: 2, ev, 18000, out _), Is.True);
        Assert.That(st.Score, Is.EqualTo(1));
        Assert.That(st.Tick(21000, ev, out _), Is.False);   // 0xad -> 0xae
        Assert.That(st.Tick(21000, ev, out ui), Is.False);  // 0xae -> 0xaf (miss)
        Assert.That((st.Sub, st.Action, ui.MessageKey), Is.EqualTo((MicroGameCoupleDanceState.SubEndStage, "Act_Miss", "msg_miss")));
        Assert.That(st.Tick(24000, ev, out ui), Is.False);  // 0xaf -> 0xb0 (FinishDance good end)
        Assert.That((st.Sub, st.Action, ui.MessageKey), Is.EqualTo((MicroGameCoupleDanceState.SubFinish, "Act_GoodEnd", "msg_good_end")));
        Assert.That(st.Tick(27000, ev, out ui), Is.True, "0xb0 finishes and leaves to Idle");
        Assert.That((st.Sub, ui.Kind), Is.EqualTo((MicroGameCoupleDanceState.SubDone, DanceUiKind.OpenEventDialog)));
    }

    [Test]
    public void PartnerCheckValidationAndSyncTailRoundTrip()
    {
        var ev = MakeEvent(maxRound: 1, goodEndCount: 2);
        var st = new MicroGameCoupleDanceState();
        st.Enter(3003, MicroGameCoupleDanceState.SubWaiting);

        Assert.That(st.PartnerValid(MicroGameCoupleDanceState.StateId), Is.True);
        Assert.That(st.PartnerValid(MicrogameManager.StateBanner), Is.True);
        Assert.That(st.PartnerValid(1), Is.False, "partner returned to Idle");
        Assert.That(st.PartnerValid(null), Is.False, "partner left field");

        // Bad sub or out-of-range dance index fails Answer cleanly
        Assert.That(st.Answer(0, true, 0, 0, ev, 1000, out _), Is.False, "Answer rejected outside SubPlay");
        Assert.That(st.Start(new ushort[] { 0 }, ev, 1000, out _), Is.True);
        Assert.That(st.Tick(4000, ev, out _), Is.False);
        Assert.That(st.Tick(7000, ev, out _), Is.False);
        Assert.That(st.Answer(0, true, 99, 0, ev, 8000, out _), Is.False, "out of range dance index rejected");

        // CoupleDanceSyncTail round-trip and RecordDiffers (state.cpp:2217-2248)
        var tail = st.Tail;
        byte[] bytes = tail.ToBytes();
        Assert.That(CoupleDanceSyncTail.TryRead(bytes, out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(tail));
        Assert.That(st.RecordDiffers(st.Sub, parsed), Is.False);
        Assert.That(st.RecordDiffers(st.Sub + 1, parsed), Is.True);
        Assert.That(st.RecordDiffers(st.Sub, parsed with { Action = "Other" }), Is.True);

        // Exit clears cleanly
        st.Exit();
        Assert.That((st.Active, st.Partner, st.Sub, st.Action, st.Stage, st.Score, st.HasDeadline),
            Is.EqualTo((false, 0, 0, "", 0, 0, false)));
    }

    [Test]
    public void PerFrameTickAllocatesZeroBytes()
    {
        var ev = MakeEvent(maxRound: 2, goodEndCount: 1);
        var st = new MicroGameCoupleDanceState();
        st.Enter(2002, MicroGameCoupleDanceState.SubWaiting);
        st.Start(new ushort[] { 0, 1 }, ev, 1000, out _);

        st.Tick(1500, ev, out _);
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                st.PartnerValid(MicroGameCoupleDanceState.StateId);
                st.Tick(2000, ev, out _);
            }
        });
        Assert.That(bytes, Is.Zero, "per-frame couple dance state tick must not allocate");
    }
}
