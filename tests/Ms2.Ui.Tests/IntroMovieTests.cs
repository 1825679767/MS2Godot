using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIIntroMovie (uiintromovie.cpp, UI id 0x4e33) as <see cref="IntroMovie"/> and <see cref="IntroMovieController"/>: the playlist of
/// table/introMovie.xml (both data sets carry the same row), Esc's seek, the per-frame advance, the stream status that ends the intro, and the
/// movie's own two player calls. The cut scene pane's two player calls (OnMovieStatus, onMovieCuePoint) are checked here too.
/// </summary>
[DataFixture]
public class IntroMovieTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    static IntroMovie.Entry Row(string url, float end, params float[] seeks)
    {
        var e = new IntroMovie.Entry { Url = url, EndTime = end };
        e.SeekTimes.AddRange(seeks);
        return e;
    }

    // ---- the playlist

    [Test]
    [GameData]
    public void TheTableHasTheIntroRow()
    {
        var m = IntroMovie.Load(Packs());
        Assert.That(m.Playlist, Has.Count.EqualTo(1));
        var row = m.Playlist[0];
        Assert.That(row.Url, Is.EqualTo("Common/MS2Intro.usm"));
        Assert.That(row.EndTime, Is.EqualTo(10.7f), "endTime=\"10.7f\" reads as 10.7");
        Assert.That(row.SeekTimes, Is.EqualTo(new[] { 3.5f, 7.25f }));
        Assert.That(m.Start(), Is.EqualTo("Common/MS2Intro.usm"));
    }

    [Test]
    [GameData]
    public void TheIntroUsmIsInTheMoviePack()
    {
        // the client plays Common/MS2Intro.usm (the uiscenelogo play call); the pack names it in lower case
        var name = MovieFiles.Find(Packs(), "MS2Intro.usm").Entry;
        Assert.That(name, Is.Not.Null, "MS2Intro.usm is in the movie pack of " + DataSets.Name);
    }

    [Test]
    public void TheNextSceneIsTheLoginSceneUnlessFeature0xd8()
    {
        var m = new IntroMovie();
        Assert.That(m.NextSceneId, Is.EqualTo(0x6200009));
        m.IsFeatureEnabled = id => id == 0xd8;
        Assert.That(m.NextSceneId, Is.EqualTo(0x6200085));
        int went = 0;
        m.GoToScene = id => went = id;
        m.GoToNextScene();
        Assert.That(went, Is.EqualTo(0x6200085));
    }

    // ---- Esc and the per-frame step

    [Test]
    public void EscSeeksToTheFirstSeekTimeAheadAndDropsOnesBehind()
    {
        var m = IntroMovie.Of(Row("a.usm", 10.7f, 3.5f, 7.25f));
        Assert.That(m.Escape(1f), Is.EqualTo(3.5f), "ahead: the player seeks there");
        Assert.That(m.Escape(3.5f), Is.EqualTo(3.5f), "the seek time equal to the time still counts (fSeek >= fTime)");
        Assert.That(m.Escape(4f), Is.Null, "behind: dropped, no seek that press");
        Assert.That(m.Playlist[0].SeekTimes, Is.EqualTo(new[] { 7.25f }));
        Assert.That(m.Escape(4.1f), Is.EqualTo(7.25f));
        Assert.That(m.Escape(8f), Is.Null);
        Assert.That(m.Escape(8f), Is.Null, "no seek time left: nothing happens");
        Assert.That(m.NextSceneCalls, Is.Zero);
    }

    [Test]
    public void EscWithAnEmptyPlaylistLeavesForTheNextScene()
    {
        var m = new IntroMovie();
        int went = 0;
        m.GoToScene = id => went = id;
        Assert.That(m.Escape(0f), Is.Null);
        Assert.That(went, Is.EqualTo(0x6200009));
    }

    [Test]
    public void TheFrameStepAdvancesPastAnEndedMovie()
    {
        var m = IntroMovie.Of(Row("a.usm", 5f), Row("b.usm", 9f));
        m.Start();
        Assert.That(m.Tick(4.9f), Is.Null);
        Assert.That(m.Tick(5f), Is.EqualTo("b.usm"), "the head's end time came: the next movie plays");
        Assert.That(m.Path, Is.EqualTo("b.usm"));
        Assert.That(m.Tick(9f), Is.Null, "the last one ends: nothing to play");
        Assert.That(m.NextSceneCalls, Is.Zero, "the next frame sees the empty playlist");
        Assert.That(m.Tick(9.1f), Is.Null);
        Assert.That(m.NextSceneCalls, Is.EqualTo(1));
    }

    [Test]
    public void TheStreamStatusEndsTheIntro()
    {
        var m = IntroMovie.Of(Row("a.usm", 5f));
        m.Start();
        Assert.That(m.Status("other.usm", "NetStream.Play.Failed", "error"), Is.False);
        Assert.That(m.NextSceneCalls, Is.Zero, "an error of another url does nothing");
        Assert.That(m.Status("a.usm", "NetStream.Play.Failed", "error"), Is.True);
        Assert.That(m.NextSceneCalls, Is.EqualTo(1));
        Assert.That(m.Status("a.usm", "NetStream.Play.Stop", "status"), Is.False);
        Assert.That(m.NextSceneCalls, Is.EqualTo(2), "the stream's stop leaves too");
        Assert.That(m.Status("a.usm", "NetStream.Play.Start", "status"), Is.False);
        Assert.That(m.NextSceneCalls, Is.EqualTo(2));
    }

    // ---- the movie

    static (IntroMovieController c, Ms2.Avm2.Flash.Player p, Runtime rt) Open(IntroMovie state)
    {
        var c = new IntroMovieController(state);
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        var (rt, p) = TestData.Movies(Packs()).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, p, rt);
    }

    [Test]
    [GameData]
    public void TheMovieLoadsAndSizesItsPlayer()
    {
        int shown = 0;
        var state = IntroMovie.Load(Packs());
        var c = new IntroMovieController(state) { ShowGameWindow = () => shown++ };
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        var (rt, p) = TestData.Movies(Packs()).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        Assert.That(new UiHost(p, c, model).Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(shown, Is.GreaterThan(0), "OnLoadComplete shows the game window");
        Assert.That(c.PlayerSize, Is.Not.Null, "m_videoPlayer was found and sized");
        Assert.That(c.TypeName, Is.EqualTo("IntroMovie"));
    }

    [Test]
    [GameData]
    public void ThePlayerCallsAreAnswered()
    {
        var state = IntroMovie.Of(Row("Common/MS2Intro.usm", 10.7f, 3.5f));
        state.Start();
        int shown = 0, went = 0;
        state.GoToScene = id => went = id;
        var (c, _, _) = Open(state);
        c.ShowGameWindow = () => shown++;
        Assert.That(c.OnCallback("onMovieCuePoint", new object[] { "end", 3.0 }), Is.True, "the cue point is taken and does nothing");
        Assert.That(state.NextSceneCalls, Is.Zero);
        Assert.That(c.OnCallback("OnMovieStatus", new object[] { "Common/MS2Intro.usm", "NetStream.Play.Stop", "status" }), Is.True);
        Assert.That(went, Is.EqualTo(0x6200009));
        Assert.That(shown, Is.Zero);
        Assert.That(c.OnCallback("OnMovieStatus", new object[] { "Common/MS2Intro.usm", "NetStream.Play.StreamNotFound", "error" }), Is.True);
        Assert.That(shown, Is.EqualTo(1), "an error shows the game window first");
        Assert.That(state.NextSceneCalls, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void EscSeeksOnlyInTheLogoScene()
    {
        var state = IntroMovie.Of(Row("a.usm", 10.7f, 3.5f));
        var (c, _, _) = Open(state);
        float time = 1f, sought = -1;
        c.PlayerTime = () => time;
        c.Seek = t => sought = t;
        c.InLogoScene = () => false;
        Assert.That(c.EscapeKey(), Is.False, "another scene: the key is not taken");
        Assert.That(sought, Is.EqualTo(-1f));
        c.InLogoScene = () => true;
        Assert.That(c.EscapeKey(), Is.True);
        Assert.That(sought, Is.EqualTo(3.5f));
        string played = null;
        c.PlayNext = u => played = u;
        time = 11f;
        c.Tick();
        Assert.That(played, Is.Null, "the only movie ended: nothing follows");
        c.Tick();
        Assert.That(state.NextSceneCalls, Is.EqualTo(1));
    }

    // ---- the cut scene pane's player calls

    [Test]
    [GameData]
    public void TheCutScenePaneStopsOnItsPlayersEndAndError()
    {
        var (packs0, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs0);
        c.Play("Common/Some.usm");
        Assert.That(c.Playing, Is.EqualTo("Common/Some.usm"));
        Assert.That(c.OnCallback("onMovieCuePoint", new object[] { "mid", 1.0 }), Is.True);
        Assert.That(c.Hiding, Is.False, "only the cue point \"end\" stops");
        Assert.That(c.OnCallback("OnMovieStatus", new object[] { "Common/Other.usm", "NetStream.Play.StreamNotFound", "error" }), Is.True);
        Assert.That(c.Hiding, Is.False, "an error of another path does not");
        Assert.That(c.OnCallback("OnMovieStatus", new object[] { "Common/Some.usm", "NetStream.Play.StreamNotFound", "status" }), Is.True);
        Assert.That(c.Hiding, Is.False, "a status that is not an error does not");
        Assert.That(c.OnCallback("OnMovieStatus", new object[] { "Common/Some.usm", "NetStream.Play.StreamNotFound", "error" }), Is.True);
        Assert.That(c.Hiding, Is.True, "the playing path's error stops it (vfunc_30 -> vfunc_53)");
        c.OnCallback("onHideComplete", Array.Empty<object>());
        c.Play("Common/Some.usm");
        Assert.That(c.OnCallback("onMovieCuePoint", new object[] { "end", 9.0 }), Is.True);
        Assert.That(c.Hiding, Is.True, "the cue point end stops it (vfunc_31 -> vfunc_53)");
        Assert.That(sent, Is.Empty, "nothing is sent: an end is no skip");
    }
}
