using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class LiveInteractNpcTests
{
    internal sealed class Host : IInteractNpcHost
    {
        public bool HasPlayer { get; set; } = true;
        public float InteractionDistance { get; set; } = 200f;
        public Vec3 PlayerForward { get; set; } = new(1, 0, 0);
        public int? PvPPoint { get; set; }
        int state = 1;
        /// <summary>When set, the state id is read from it (the session's <see cref="InteractKey.StateId"/>).</summary>
        public Func<int> StateFn;
        public int PlayerStateId { get => StateFn != null ? StateFn() : state; set => state = value; }
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Anims = new();
        public readonly List<bool> AnimHolds = new();
        public int Casts, Cancels, AnimStops, LastDuration;
        public bool LastShowBar;
        public ICastingEventListener Listener;

        public Action OnSend;
        public void Send(IOutPacket packet) { OnSend?.Invoke(); Sent.Add(packet); }
        public bool NoBar;
        public long NowMs { get; set; } = 1000;
        public bool StartCasting(ICastingEventListener listener, int durationMs, bool showBar)
        { Casts++; Listener = listener; LastDuration = durationMs; LastShowBar = showBar; return !NoBar; }
        public void CancelCasting() => Cancels++;
        public void PlayPlayerAnim(string animName, bool loop) { Anims.Add(animName); AnimHolds.Add(loop); }
        public void StopPlayerInteractAnim() => AnimStops++;
    }

    internal static NpcRow Row(int friendly = 2, string function = "Fn", string anim = "", int castMs = 1500, bool showBar = true, params string[] tags) =>
        new() { Id = 11000001, Friendly = friendly, InteractFunction = function, InteractCastingAnimation = anim,
                InteractCastingTime = castMs, InteractShowCastingBar = showBar, PropertyTags = tags };

    static readonly Vec3 Origin = new(0, 0, 0);

    [Test]
    public void TalkableFlagFromAddAndInteractNpcGatesThePick()
    {
        // FindInteractNpc rejects a non-talkable npc (actionkeyobject.cpp:1677); 0x59 sets the flag (scenestategame.cpp:3634)
        var live = new LiveInteractNpc(new Host());
        live.Add(5, Row(), talkable: false, new Vec3(100, 0, 0));
        Assert.That(live.Poll(Origin), Is.False);

        Assert.That(live.Apply(new InteractNpcMessage(5, true, true)), Is.True);
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Current.ObjectId, Is.EqualTo(5));

        live.Apply(new InteractNpcMessage(5, true, false));
        Assert.That(live.Poll(Origin), Is.False);
    }

    [Test]
    public void InteractNpcForMissingNpcIsIgnored()
    {
        var live = new LiveInteractNpc(new Host());
        live.Add(5, Row(), talkable: false, new Vec3(100, 0, 0));
        Assert.That(live.Apply(new InteractNpcMessage(6, true, true)), Is.False);
        Assert.That(live.Apply(new InteractNpcMessage(5, false, false)), Is.False);
        Assert.That(live.Find(5).Talkable, Is.False);
    }

    [Test]
    public void NearestIsCheckedWithoutFallingBackToAFartherNpc()
    {
        // FindNearestNpc picks the nearest friendly npc, then FindInteractNpc checks only that one (:1672-1679)
        var live = new LiveInteractNpc(new Host());
        live.Add(1, Row(function: ""), talkable: true, new Vec3(50, 0, 0));    // nearest, no interact function
        live.Add(2, Row(), talkable: true, new Vec3(150, 0, 0));
        Assert.That(live.Poll(Origin), Is.False);

        live.Remove(1);
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Current.ObjectId, Is.EqualTo(2));
    }

    [Test]
    public void DeadOrOutOfRangeIsNotPicked()
    {
        var live = new LiveInteractNpc(new Host { InteractionDistance = 120f });
        live.Add(3, Row(), talkable: true, new Vec3(150, 0, 0));
        Assert.That(live.Poll(Origin), Is.False);
        live.Move(3, new Vec3(0, 0, 100));     // 3D distance
        Assert.That(live.Poll(Origin), Is.True);
        live.SetDead(3, true);
        Assert.That(live.Poll(Origin), Is.False);
    }

    [Test]
    public void FriendlyTwoIsTriedBeforeKindOneOrThePvPPoint()
    {
        var host = new Host();
        var live = new LiveInteractNpc(host);
        live.Add(1, Row(friendly: 1), talkable: true, new Vec3(30, 0, 0));
        live.Add(2, Row(friendly: 2), talkable: true, new Vec3(150, 0, 0));
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Current.ObjectId, Is.EqualTo(2));
        live.Remove(2);
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Current.ObjectId, Is.EqualTo(1));
        host.PvPPoint = 3;
        Assert.That(live.Poll(Origin), Is.False);
    }

    [Test]
    public void NpcBehindThePlayerIsSkippedUnlessDummyNpc()
    {
        // worldservice_1.cpp:6467: the front plane, property tag 8 "dummy_npc" exempt (npcdata.cpp:1345)
        var live = new LiveInteractNpc(new Host { PlayerForward = new Vec3(1, 0, 0) });
        live.Add(4, Row(), talkable: true, new Vec3(-60, 0, 0));
        Assert.That(live.Poll(Origin), Is.False);
        live.Add(4, Row(tags: "dummy_npc"), talkable: true, new Vec3(-60, 0, 0));
        Assert.That(live.Poll(Origin), Is.True);
    }

    [Test]
    public void EqualDistanceGoesToTheLowerObjectId()
    {
        var live = new LiveInteractNpc(new Host { PlayerForward = new Vec3(0, 1, 0) });
        live.Add(9, Row(), talkable: true, new Vec3(-50, 50, 0));
        live.Add(8, Row(), talkable: true, new Vec3(50, 50, 0));
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Current.ObjectId, Is.EqualTo(8));
    }

    [Test]
    public void UseCastsWithRowTimeAndAnimationThenSendsOnFinish()
    {
        // StateInteractionNpc::vfunc_4 (stateinteractdata.cpp:575-608) and vfunc_8 (:616-650)
        var host = new Host();
        var live = new LiveInteractNpc(host);
        live.Add(7, Row(anim: "Interaction_Hold_A", castMs: 2500, showBar: false), talkable: true, new Vec3(100, 0, 0));
        Assert.That(live.Poll(Origin), Is.True);
        Assert.That(live.Use(), Is.True);
        Assert.That(host.AnimHolds, Is.EqualTo(new[] { true }), "the anim holds until the bar ends (GitHub issue #76)");
        Assert.That(host.Anims, Is.EqualTo(new[] { "Interaction_Hold_A" }));
        Assert.That(host.LastDuration, Is.EqualTo(2500));
        Assert.That(host.LastShowBar, Is.False);

        live.Tick(Origin, false);
        Assert.That(host.Sent, Is.Empty);
        host.Listener.OnCastingFinished();
        live.Tick(Origin, false);
        Assert.That(host.Sent.Count, Is.EqualTo(1));
        Assert.That(host.Sent[0], Is.EqualTo(new InteractNpcRequest(7)));
        Assert.That(live.IsCasting, Is.False);
        live.Tick(Origin, false);
        Assert.That(host.Sent.Count, Is.EqualTo(1));
    }

    [Test]
    public void WithoutACastingBarTheCastingTimeStillRuns()
    {
        // vfunc_8 sends only after OnCastingFinished (stateinteractdata.cpp:625-661); with no bar the cast time runs on the clock
        var host = new Host { NoBar = true };
        var live = new LiveInteractNpc(host);
        live.Add(7, Row(castMs: 2500), talkable: true, new Vec3(100, 0, 0));
        live.Poll(Origin);
        Assert.That(live.Use(), Is.True);
        host.NowMs += 2499;
        live.Tick(Origin, false);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(live.IsCasting, Is.True);
        host.NowMs += 1;
        live.Tick(Origin, false);
        Assert.That(host.Sent, Is.EqualTo(new[] { new InteractNpcRequest(7) }));
        Assert.That(live.IsCasting, Is.False);
    }

    [Test]
    public void EmptyCastingAnimationFallsBackToObjectReactA()
    {
        var host = new Host();
        var live = new LiveInteractNpc(host);
        live.Add(7, Row(anim: ""), talkable: true, new Vec3(100, 0, 0));
        live.Poll(Origin);
        live.Use();
        Assert.That(host.Anims, Is.EqualTo(new[] { "Object_React_A" }));
        Assert.That(host.AnimHolds, Is.EqualTo(new[] { true }));
        Assert.That(host.LastShowBar, Is.True);
    }

    [Test]
    public void MovingOrLeavingRangeCancelsWithoutSending()
    {
        var host = new Host();
        var live = new LiveInteractNpc(host);
        live.Add(7, Row(), talkable: true, new Vec3(100, 0, 0));
        live.Poll(Origin); live.Use();
        live.Tick(Origin, playerMoved: true);
        Assert.That(live.IsCasting, Is.False);
        Assert.That(host.Cancels, Is.EqualTo(1));

        live.Poll(Origin); live.Use();
        live.Tick(new Vec3(-300, 0, 0), playerMoved: false);
        Assert.That(live.IsCasting, Is.False);
        Assert.That(host.Cancels, Is.EqualTo(2));
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void FinishedCastWithNpcGoneSendsNothing()
    {
        var host = new Host();
        var live = new LiveInteractNpc(host);
        live.Add(7, Row(), talkable: true, new Vec3(100, 0, 0));
        live.Poll(Origin); live.Use();
        live.Remove(7);
        host.Listener.OnCastingFinished();
        live.Tick(Origin, false);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(live.IsCasting, Is.False);
    }

    [Test]
    public void StateGateBlocksUse()
    {
        // InteractNpcAction::vfunc_2 (actionkeyobject.cpp:1644): FUN_141527160(0x1a) allows only states 1, 0xb, 0xf, 0x21
        // and 0x3a (mypc.cpp:1873-1882); jumping, walking or another interaction's cast (0x19 / 0x1a) refuse it
        foreach (int st in new[] { -1, 2, 0x10, 0x19, 0x1a })
        {
            var host = new Host { PlayerStateId = st };
            var live = new LiveInteractNpc(host);
            live.Add(7, Row(), talkable: true, new Vec3(100, 0, 0));
            live.Poll(Origin);
            Assert.That(live.Use(), Is.False, $"state {st:x}");
            Assert.That(host.Casts, Is.EqualTo(0));
        }
        foreach (int st in new[] { 1, 0xb, 0xf, 0x21, 0x3a })
        {
            var host = new Host { PlayerStateId = st };
            var live = new LiveInteractNpc(host);
            live.Add(7, Row(), talkable: true, new Vec3(100, 0, 0));
            live.Poll(Origin);
            Assert.That(live.Use(), Is.True, $"state {st:x}");
        }
    }

    [Test]
    public void NpcRowParsesInteractElement()
    {
        // CNpcData::LoadXml <interact> (npcdata.cpp:1595-1602); defaults npcdata.cpp:593 (bar shown)
        var x = XElement.Parse("<npc id=\"11000001\"><environment friendly=\"2\"><interact interactFunction=\"Mailbox\" " +
            "interactCastingAnimation=\"Emotion_Hello_A\" interactCastingTime=\"1200\" interactCoolTime=\"5\" interactIsShowCastingBar=\"0\"/></environment></npc>");
        var row = NpcTable.ParseRow(x, Array.Empty<EffectDummy>());
        Assert.That(row.InteractFunction, Is.EqualTo("Mailbox"));
        Assert.That(row.InteractCastingAnimation, Is.EqualTo("Emotion_Hello_A"));
        Assert.That(row.InteractCastingTime, Is.EqualTo(1200));
        Assert.That(row.InteractCoolTime, Is.EqualTo(5));
        Assert.That(row.InteractShowCastingBar, Is.False);

        var bare = NpcTable.ParseRow(XElement.Parse("<npc id=\"2\"><environment friendly=\"2\"/></npc>"), Array.Empty<EffectDummy>());
        Assert.That(bare.InteractFunction, Is.EqualTo(""));
        Assert.That(bare.InteractShowCastingBar, Is.True);
    }

    [Test]
    public void PollAndTickAllocateNothing()
    {
        var host = new Host();
        var live = new LiveInteractNpc(host);
        for (int i = 0; i < 40; i++) live.Add(100 + i, Row(), talkable: i % 2 == 0, new Vec3(10 * i, 5, 0));
        var pos = new Vec3(0, 0, 0);
        live.Poll(pos); live.Use();
        for (int i = 0; i < 20; i++) { live.Poll(pos); live.Tick(pos, false); }
        long allocated = Alloc.Least(() => { for (int i = 0; i < 600; i++) { live.Poll(pos); live.Tick(pos, false); } });
        Assert.That(allocated, Is.EqualTo(0), $"Poll+Tick allocated {allocated} B over 600 frames");
    }

    /// <summary>
    /// UISceneGame::vfunc_13 (@0x141aca870, uiscenegame.cpp:1429-1436) + Unk_ActionKeyManager::TryActivateCurrentAction
    /// (@0x140953410, actionkeyobject.cpp:628-645): sweeps all 25 registered action codes; only InteractNpcAction (0x11,
    /// vfunc_11 @0x140967a50) repeats while the action key is held. Holding across two casts completes both without
    /// releasing the key, does not restart mid-cast, and allocates 0 B/frame while held.
    /// </summary>
    [Test]
    public void HoldingActionKeyRepeatsInteractNpcOnlyAndAllocatesNothing()
    {
        int[] allRegistered =
        {
            0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09,
            0x0c, 0x0d, 0x0e, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16,
            0x18, 0x19, 0x1a, 0x1b, 0x1c,
        };
        var poll = new ActionKeyPoll { Current = ActionKeyTarget.Interact };
        int holdEnabled = 0;
        foreach (int code in allRegistered)
        {
            bool expected = code == 0x11;
            Assert.That(ActionKeyPoll.HoldEnabled(code), Is.EqualTo(expected), $"action code 0x{code:x}");
            var heldTarget = poll.OnKey(down: true, pressed: false, actionCode: code, heldItem: false, cubeMode: false);
            Assert.That(heldTarget, Is.EqualTo(expected ? ActionKeyTarget.Interact : ActionKeyTarget.None),
                $"held action 0x{code:x}");
            var pressTarget = poll.OnKey(down: true, pressed: true, actionCode: code, heldItem: false, cubeMode: false);
            Assert.That(pressTarget, Is.EqualTo(ActionKeyTarget.Interact), $"fresh press 0x{code:x}");
            if (expected) holdEnabled++;
        }
        Assert.That(holdEnabled, Is.EqualTo(1), "only InteractNpcAction (0x11) overrides vfunc_11");

        // Hold action key continuously across two sequential InteractNpcAction casts
        var host = new Host();
        var live = new LiveInteractNpc(host);
        host.StateFn = () => InteractKey.StateId(null, live, 1);
        live.Add(9, Row(castMs: 500), talkable: true, new Vec3(80, 0, 0));
        Assert.That(live.Poll(Origin), Is.True);

        // Rising edge starts cast 1
        Assert.That(poll.OnKey(down: true, pressed: true, actionCode: 0x11, heldItem: false, cubeMode: false),
            Is.EqualTo(ActionKeyTarget.Interact));
        Assert.That(live.Use(), Is.True);
        Assert.That(host.Casts, Is.EqualTo(1));

        // While casting (state 0x1a), holding does not restart cast and allocates 0 B
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 300; i++)
            {
                if (poll.OnKey(down: true, pressed: false, actionCode: 0x11, heldItem: false, cubeMode: false) == ActionKeyTarget.Interact)
                    live.Use();
                live.Tick(Origin, false);
            }
        });
        Assert.That(alloc, Is.EqualTo(0), $"held mid-cast allocated {alloc} B over 300 frames");
        Assert.That(host.Casts, Is.EqualTo(1), "mid-cast hold does not restart cast");
        Assert.That(host.Sent, Is.Empty);

        // Cast 1 finishes -> sends packet 1 and returns to state 1
        live.OnCastingFinished();
        live.Tick(Origin, false);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        Assert.That(live.IsCasting, Is.False);

        // Next frame with key still held (pressed: false) immediately starts cast 2
        Assert.That(poll.OnKey(down: true, pressed: false, actionCode: 0x11, heldItem: false, cubeMode: false),
            Is.EqualTo(ActionKeyTarget.Interact));
        Assert.That(live.Use(), Is.True, "held key starts second InteractNpc cast without releasing");
        Assert.That(host.Casts, Is.EqualTo(2));
        live.OnCastingFinished();
        live.Tick(Origin, false);
        Assert.That(host.Sent, Has.Count.EqualTo(2));
    }

    /// <summary>
    /// UISwfEntityManager::FUN_1422d1c20 (layer 0 before UISceneGamePlay) + WasKeyPressedGated:
    /// 1) confirming a modal or modaless message box with Interact (Space / pad button) suppresses field actions and
    ///    NPC talk until the key is released;
    /// 2) holding Interact across a loading screen (ActionKeys false) or a new field start never synthesizes a false
    ///    rising edge;
    /// 3) steady-state polling allocates 0 B.
    /// </summary>
    [Test]
    public void ActionKeyGateSuppressesBoxConsumedInteractAndHeldKeyAcrossFieldMove()
    {
        var gate = new ActionKeyGate();
        bool consumed = false;

        // 1. Modal box open over NPC/portal/talk: Space closes box in _Input (consumed=true, ActionKeys flips false->true).
        // On the physics tick while Space is still physically down, neither Active nor Pressed may fire until release.
        Assert.That(gate.Step(rawDown: false, actionKeysAllowed: false, boxShown: true, ref consumed), Is.EqualTo((false, false)));
        consumed = true;
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)),
            "same-frame confirm of modal box must not leak into field actions or NPC talk");
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)),
            "holding Space after confirming box stays suppressed until release");
        Assert.That(gate.Step(rawDown: false, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)));
        Assert.That(consumed, Is.False, "releasing Space clears box-consumed latch");
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, true)),
            "fresh press after release activates normally");
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, false)),
            "continued hold keeps Active without re-firing Pressed");
        Assert.That(gate.Step(rawDown: false, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)));

        // 2. Modaless box open over field (ActionKeys stays true): boxShown suppresses field actions, and confirming latches until release.
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: true, ref consumed), Is.EqualTo((false, false)),
            "open modaless box suppresses field action key");
        Assert.That(gate.Step(rawDown: false, actionKeysAllowed: true, boxShown: true, ref consumed), Is.EqualTo((false, false)));
        consumed = true;
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)),
            "confirming modaless box does not leak into field on same tick");
        Assert.That(gate.Step(rawDown: false, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)));

        // 3. Held Space across loading screen (FieldMoveCover.Up -> actionKeysAllowed false): dropping cover must not synthesize Pressed.
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, true)));
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: false, boxShown: false, ref consumed), Is.EqualTo((false, false)));
        Assert.That(gate.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, false)),
            "held Space across loading cover drop must not synthesize rising edge");

        // 4. New field start while Space is already physically held: Reset(true) prevents a rising edge on the first tick.
        var nextField = new ActionKeyGate();
        nextField.Reset(rawDown: true);
        Assert.That(nextField.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, false)),
            "new field with Space already held must not synthesize rising edge");
        Assert.That(nextField.Step(rawDown: false, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((false, false)));
        Assert.That(nextField.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed), Is.EqualTo((true, true)));

        // 5. Steady-state polling allocates 0 B
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 300; i++)
                nextField.Step(rawDown: true, actionKeysAllowed: true, boxShown: false, ref consumed);
        });
        Assert.That(alloc, Is.EqualTo(0), $"ActionKeyGate.Step allocated {alloc} B over 300 frames");
    }
}
