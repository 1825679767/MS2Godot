using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The massive event pane (UIMassiveEvent, uimassiveevent.cpp) run by its movie: each MassiveEvent kind's panel members,
/// the step countdown's digits and end, the stage, the sounds and the chat line of message type 6 (needs MS2_DATA).
/// </summary>
[DataFixture]
public class MassiveEventTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    sealed class Rig
    {
        public MassiveEventController C;
        public UiHost H;
        public Runtime RT;
        public Player P;
        public uint Now = 100_000;
        public readonly List<string> Sounds = new();
        public readonly List<(string Text, int Kind)> Chat = new();
    }

    static Rig Load()
    {
        var d = DataSets.Dir();
        if (packs == null)
        {
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var g = new Rig();
        g.C = new MassiveEventController
        {
            NowMs = () => g.Now,
            SystemSound = g.Sounds.Add,
            ChatLine = (t, k) => g.Chat.Add((t, k)),
            Text = t => t.Text,
        };
        var (rt, p) = src.Open(g.C.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        g.RT = rt; g.P = p;
        g.H = new UiHost(p, g.C, new UiModel(tables));
        Assert.That(g.H.Load(), Is.True, g.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        g.C.Layout(1920, 1080);
        return g;
    }

    static int Int(Rig g, object o, string m) => (int)Rt.ToNumber(g.H.Get(o, m));
    static object Number(Rig g) => g.H.Child("m_number", g.H.Child("time", g.H.Child("m_counter")));

    /// <summary>
    /// The idle pane's digit clips (m_counter/time and m_round's numbers with their outlines) loop their ten frames, one
    /// shape a frame, while the pane waits on the stage: a frame that swaps those shapes allocates nothing once each
    /// placement's shape has been made, and the shown digits and the children stay what they were.
    /// </summary>
    [Test]
    [GameData]
    public void AnIdlePaneFrameAllocatesNothing()
    {
        var g = Load();
        // the pane's one-time first-show work (clip and shape caches) finishes inside the first ~70 ticks (measured: ticks
        // 30-70 still allocate once, then every later window reads 0), so warm past it and measure steady frames
        for (int i = 0; i < 100; i++) g.P.Tick();
        long bytes = Alloc.Least(() => { for (int i = 0; i < 20; i++) g.P.Tick(); });
        TestContext.WriteLine($"20 idle frames: {bytes} B");
        Assert.That(g.RT.Errors, Is.Empty);
        Assert.That(bytes, Is.Zero);
    }

    [Test]
    [GameData]
    public void TheMovieLoadsWithItsCounter()
    {
        var g = Load();
        Assert.That(g.C.Loaded, Is.True);
        Assert.That(g.H.Child("m_counter"), Is.Not.Null, "OnLoadComplete finds m_counter");
        Assert.That(Number(g), Is.Not.Null, "and its time clip's m_number");
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ATypedMessageSetsThePanelAndPlaysItsSounds()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.TypedKey) { MessageType = 2, Key = "plain", Duration = 5000 });
        Assert.That((Int(g, g.H.Entity, "m_subType"), Int(g, g.H.Entity, "m_duration")), Is.EqualTo((2, 5000)));
        Assert.That(g.Sounds, Is.EqualTo(new[] { MassiveEventController.PcWinSound, MassiveEventController.SuccessSound, MassiveEventController.BattleWinSound }));
        Assert.That(g.Chat, Is.Empty, "only type 6 writes the chat line");

        g.Sounds.Clear();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.Lose) { Message = new StringIdText(false, 0, 0, Array.Empty<string>(), "x"), Duration = 3000 });
        Assert.That(Int(g, g.H.Entity, "m_subType"), Is.EqualTo(1));
        Assert.That(g.Sounds, Is.EqualTo(new[] { MassiveEventController.FailSound }));
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TypeSixAlsoWritesTheSystemEventChatLine()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.Text) { Message = new StringIdText(false, 0, 0, Array.Empty<string>(), "a\\nb"), Duration = 3000 });
        Assert.That(Int(g, g.H.Entity, "m_subType"), Is.EqualTo(6));
        Assert.That(g.Chat, Is.EqualTo(new[] { ("a\nb", TalkKind.SystemEvent) }), "the \\n made a line break, kind 0x13");
        Assert.That(g.Sounds, Is.Empty);
    }

    /// <summary>GetString replaces the value words of the text it finds (@0x14087ede0): the own name and gender.</summary>
    [Test]
    [GameData]
    public void AServerStringShowsTheOwnNameAndGenderForm()
    {
        var g = Load();
        var model = g.H.Model;
        model.HasLocalPlayer = true;
        model.Player.Name = "Fixture";
        var words = model.Tables.ReservedWords;
        var before = words.LocalPlayerGender;
        try
        {
            words.LocalPlayerGender = () => 1;
            model.Tables.TriggerStrings.SetString("words", "$MyPCName$: $male:his,female:her$ turn");
            g.C.Apply(new MassiveEventMessage(MassiveEventMessage.TypedKey) { MessageType = 6, Key = "$words$", Duration = 3000 });
            Assert.That(g.Chat, Is.EqualTo(new[] { ("Fixture: her turn", TalkKind.SystemEvent) }));
        }
        finally { words.LocalPlayerGender = before; model.Tables.TriggerStrings.RemoveString("words"); }
    }

    [Test]
    [GameData]
    public void AStepMessageCountsDownItsDigitsAndEnds()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.StepKey) { Key = "plain", Step = 2, Duration = 3, SoundType = 1 });
        Assert.That((Int(g, g.H.Entity, "m_subType"), Int(g, g.H.Entity, "m_stepNum")), Is.EqualTo((8, 2)));
        Assert.That(g.C.Remaining, Is.EqualTo(3));
        Assert.That(Int(g, Number(g), "currentFrame"), Is.EqualTo(7), "second 3 shows frame 10 - 3");
        Assert.That(g.Sounds, Is.EqualTo(new[] { "Count03", MassiveEventController.CountEffectSound }));

        g.Sounds.Clear();
        g.Now += 1500; g.C.Tick();    // 1.5 s left: second 2
        Assert.That(g.C.Remaining, Is.EqualTo(2));
        Assert.That(Int(g, Number(g), "currentFrame"), Is.EqualTo(8));
        Assert.That(g.Sounds, Is.EqualTo(new[] { "Count02", MassiveEventController.CountEffectSound }));

        g.Sounds.Clear();
        g.Now += 100; g.C.Tick();     // the same second: nothing new
        Assert.That(g.Sounds, Is.Empty);

        g.Now += 1400; g.C.Tick();    // the deadline: endCount
        Assert.That(g.C.Remaining, Is.Zero);
        g.Now += 5000; g.C.Tick();
        Assert.That(g.Sounds, Is.Empty, "no digit after the end");
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ThePvpCountdownUsesOnlyTheEffectSound()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.PvpCountdown) { Duration = 2 });
        Assert.That((Int(g, g.H.Entity, "m_subType"), g.C.Remaining), Is.EqualTo((8, 2)));
        Assert.That(g.Sounds, Is.EqualTo(new[] { MassiveEventController.CountEffectSound }));
    }

    [Test]
    [GameData]
    public void TheStageFollowsItsSecondValueAndTheSceneExitClearsIt()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(MassiveEventMessage.Stage) { StageNumber = 1, A = 5, B = 1, C = 0 });
        Assert.That(g.C.StageShown, Is.True);
        g.C.ClearStage();
        Assert.That(g.C.StageShown, Is.False);
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OtherKindsDoNothing()
    {
        var g = Load();
        g.C.Apply(new MassiveEventMessage(9));
        Assert.That((g.Sounds.Count, g.Chat.Count, g.C.Remaining), Is.EqualTo((0, 0, 0)));
    }
}
