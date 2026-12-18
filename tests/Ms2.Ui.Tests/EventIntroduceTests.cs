using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIEventIntroduce (uieventintroduce.cpp, 0x4f06) on its movie on each data set: each intro puts its own clip on the
/// entity (the result frames, the round digits). Also the rank duel's Pvp 0x1a-0x1f (pvprankduelcomponent.cpp:304-370) through
/// <see cref="PvpFieldDialogs.OnRankDuel"/> with their sounds, and MassiveEvent kind 7 (uimassiveevent.cpp:228-243).</summary>
[DataFixture]
public class EventIntroduceTests
{
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    sealed class Env
    {
        public EventIntroduceController C = new();
        public Runtime Run;
        public UiHost H => C.Host;
        public int Children => (int)Rt.ToNumber(H.Get(H.Entity, "numChildren"));
        public object Clip => H.Invoke(H.Entity, "getChildAt", 0.0);
        public object Part(object o, string name) => H.Child(name, o);
        public string Label(object o) => ((AsMovieClip)o).currentLabel;
        public int Frame(object o) => ((AsMovieClip)o).currentFrame;
    }

    static Env Open()
    {
        if (src == null)
        {
            var packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var e = new Env();
        var (rt, p) = src.Open(e.C.Movie, r => r.Budget = 20_000_000, e.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.Run = rt;
        var h = new UiHost(p, e.C, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, e.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return e;
    }

    /// <summary>Each result intro is one result clip with the result and its effect on the intro's frame (setResult); the next intro
    /// takes the place of the last (addMovie removes the children first). The GMS2 movie places the result clip's two parts without
    /// instance names (PlaceObject3 with no name), so there setResult's l3.result is null: the movie throws before addMovie and no
    /// intro shows, as Scaleform does with that movie.</summary>
    [Test, GameData]
    public void EachResultIntroShowsItsFrameAndReplacesTheLast()
    {
        var e = Open();
        Assert.That(e.Children, Is.EqualTo(0));
        bool named = ResultNamed(e);
        foreach (var (call, frame) in new (Action<int>, string)[] { (e.C.OnWin, "win"), (e.C.OnLose, "lose"), (e.C.OnDraw, "draw"), (e.C.OnPerfect, "perfect") })
        {
            call(3000);
            if (!named)
            {
                Assert.That(e.Run.Errors, Has.Count.EqualTo(1).And.Some.Contains("TypeError"), frame);
                Assert.That(e.Children, Is.EqualTo(0), frame);
                e.Run.Errors.Clear();
                continue;
            }
            Assert.That(e.Run.Errors, Is.Empty, frame);
            Assert.That(e.Children, Is.EqualTo(1), frame);
            Assert.That((e.Label(e.Part(e.Clip, "result")), e.Label(e.Part(e.Clip, "resultEff"))), Is.EqualTo((frame, frame)));
        }
        Assert.That(named, Is.EqualTo(DataSets.HoldsKmsData), "only the GMS2 movie leaves the result parts unnamed");
    }

    /// <summary>onRound: below 10 the round's digit goes to digit10 (frame 10 - round) and digit1 hides; from 10 on the ones digit goes
    /// to digit1, the tens to digit10, both shown, and the clip moves 60 left.</summary>
    [Test, GameData]
    public void TheRoundIntroDrawsTheRoundNumber()
    {
        var e = Open();
        e.C.OnRound(3, 2500);
        Assert.That(e.Run.Errors, Is.Empty);
        var one = e.Clip;
        Assert.That(e.Frame(e.Part(e.Part(one, "digit10"), "m_number")), Is.EqualTo(7));
        Assert.That(e.Frame(e.Part(e.Part(one, "digit10"), "m_numberOutline")), Is.EqualTo(7));
        Assert.That(Rt.ToBoolean(e.H.Get(e.Part(one, "digit1"), "visible")), Is.False);
        double x = Rt.ToNumber(e.H.Get(one, "x"));

        e.C.OnRound(12, 2500);
        var two = e.Clip;
        Assert.That(e.Children, Is.EqualTo(1));
        Assert.That(e.Frame(e.Part(e.Part(two, "digit1"), "m_number")), Is.EqualTo(8));
        Assert.That(e.Frame(e.Part(e.Part(two, "digit10"), "m_number")), Is.EqualTo(9));
        Assert.That(Rt.ToBoolean(e.H.Get(e.Part(two, "digit1"), "visible")), Is.True);
        Assert.That(Rt.ToNumber(e.H.Get(two, "x")), Is.EqualTo(x - 60));
    }

    /// <summary>onFight and onFinalRound each put their own clip up, a different one from the round's.</summary>
    [Test, GameData]
    public void FightAndFinalRoundShowTheirClips()
    {
        var e = Open();
        e.C.OnRound(1, 1000);
        var round = e.Clip;
        e.C.OnFight(1500);
        var fight = e.Clip;
        e.C.OnFinalRound(2000);
        var final = e.Clip;
        Assert.That(e.Run.Errors, Is.Empty);
        Assert.That(e.Children, Is.EqualTo(1));
        Assert.That(new[] { round, fight, final }.Select(o => e.Run.ClassOf(o).Name),
            Is.EqualTo(new[] { "UIEventIntroduce_movie_round", "UIEventIntroduce_movie_fight", "UIEventIntroduce_movie_final_round" }));
    }

    /// <summary>Before the load (m_30 empty) a call does nothing.</summary>
    [Test]
    public void ACallBeforeTheLoadDoesNothing()
    {
        var c = new EventIntroduceController();
        c.OnWin(1000);
        c.OnRound(1, 1000);
        Assert.That(c.LastCall, Is.Null);
    }

    static (PvpFieldDialogs D, List<string> Sounds) Dialogs(Func<EventIntroduceController> intro)
    {
        var sounds = new List<string>();
        var d = new PvpFieldDialogs(new PvpManager(new PvpRankingList())) { EventIntroduce = intro, Sound = sounds.Add };
        return (d, sounds);
    }

    /// <summary>Pvp 0x1b gives the round number and the time to OnRound (read time first, round second) and plays GetReady; 0x1a,
    /// 0x1c-0x1f call OnFight, OnWin, OnLose, OnDraw, OnPerfect with the time and play their system and voice sounds.</summary>
    [Test, GameData]
    public void PvpIntrosCallTheIntroAndPlayItsTwoSounds()
    {
        var e = Open();
        var (d, sounds) = Dialogs(() => e.C);
        d.OnRankDuel(PvpMessage.Read(Packet(w => { w.WriteByte(0x1b); w.WriteInt(2500); w.WriteInt(4); })));
        Assert.That((e.C.LastCall, e.Frame(e.Part(e.Part(e.Clip, "digit10"), "m_number"))), Is.EqualTo(("onRound", 6)));
        Assert.That(sounds, Is.EqualTo(new[] { "System_GetReady_01", "Voice_GetReady_01" }));
        var cases = new (byte Mode, string Call, string Sound)[]
        {
            (0x1a, "onFight", "Fight_01"), (0x1c, "onWin", "YouWin_01"), (0x1d, "onLose", "YouLose_01"),
            (0x1e, "onDraw", "Draw_01"), (0x1f, "onPerfect", "Pefect_01"),
        };
        foreach (var (mode, call, sound) in cases)
        {
            sounds.Clear();
            d.OnRankDuel(new PvpRankDuelBanner(mode, 3000));
            Assert.That(e.C.LastCall, Is.EqualTo(call), $"0x{mode:x}");
            Assert.That(sounds, Is.EqualTo(new[] { "System_" + sound, "Voice_" + sound }), $"0x{mode:x}");
        }
        // the four results throw in setResult on the GMS2 movie (see EachResultIntroShowsItsFrameAndReplacesTheLast)
        Assert.That(e.Run.Errors, ResultNamed(e) ? Is.Empty : Has.Count.EqualTo(4).And.All.Contains("setResult"));
    }

    /// <summary>Without the intro (Unk_RankDialog null) the intros play no sound.</summary>
    [Test]
    public void WithoutTheIntroNothingPlays()
    {
        var (d, sounds) = Dialogs(() => null);
        d.OnRankDuel(new PvpRankDuelRound(2500, 1));
        foreach (byte mode in new byte[] { 0x1a, 0x1c, 0x1d, 0x1e, 0x1f }) d.OnRankDuel(new PvpRankDuelBanner(mode, 3000));
        Assert.That(sounds, Is.Empty);
    }

    /// <summary>MassiveEvent kind 7 with a goal: the final round shows the final round intro, any other the round intro of the round
    /// number with the goal as the time; a goal of 0 shows nothing.</summary>
    [Test, GameData]
    public void MassiveEventRoundsCallTheIntro()
    {
        var e = Open();
        var m = new MassiveEventController { EventIntroduce = () => e.C };
        m.Apply(new MassiveEventMessage(MassiveEventMessage.Round) { RoundNumber = 5, Goal = 0 });
        Assert.That((e.C.LastCall, e.Children), Is.EqualTo(((string)null, 0)));
        m.Apply(new MassiveEventMessage(MassiveEventMessage.Round) { RoundNumber = 5, Goal = 3000 });
        Assert.That((e.C.LastCall, e.Frame(e.Part(e.Part(e.Clip, "digit10"), "m_number"))), Is.EqualTo(("onRound", 5)));
        m.Apply(new MassiveEventMessage(MassiveEventMessage.Round) { RoundNumber = 5, Final = true, Goal = 3000 });
        Assert.That(e.C.LastCall, Is.EqualTo("onFinalRound"));
        Assert.That(e.Run.Errors, Is.Empty);
    }

    /// <summary>Whether the movie's result clip names its result part (all but the GMS2 movie).</summary>
    static bool ResultNamed(Env e) => !Rt.IsNullish(e.H.Get(e.Run.GetClass("UIEventIntroduce_movie_result").Construct(), "result"));

    static ByteReader Packet(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }
}
