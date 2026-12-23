using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field enter's movie (UICutSceneMovie::PlayCurrentScene @0x14190f180, uicutscenemovie.cpp:175-181, from
/// CUIService::PlayCurrentCutScene at the end of the field's load): the transition movie of the field (PlayDefaultScene :442-454),
/// which pauses the taxi auto-find until the movie stops and plays with no cut scene id, so the skip stops it at once and sends
/// nothing (Exit @0x141910220).
/// </summary>
[NonParallelizable]
public class CutSceneMovieFieldEnterTests
{
    sealed class Rig
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> AutoFind = new();
        public readonly CutSceneMovie Movie;

        public Rig()
        {
            Movie = new CutSceneMovie(Sent.Add)
            {
                AutoFindPause = () => AutoFind.Add("pause"),
                AutoFindResume = () => AutoFind.Add("resume"),
            };
        }
    }

    [Test]
    public void TheFieldsTransitionMoviePlaysWithNoCutSceneIdAndPausesTheAutoFind()
    {
        var r = new Rig();
        r.Movie.PlayCurrentScene(2000146, () => "Common/shadow_to_normal.usm");
        Assert.That(r.Movie.IsPlaying, Is.True);
        Assert.That(r.Movie.Path, Is.EqualTo("Common/shadow_to_normal.usm"));
        Assert.That(r.Movie.CutSceneId, Is.Zero);
        Assert.That(r.Movie.StartSeconds, Is.Zero);
        Assert.That(r.Movie.ExitShown, Is.True, "the skip button shows (not the intro story)");
        Assert.That(r.AutoFind, Is.EqualTo(new[] { "pause" }));
    }

    [Test]
    public void TheSkipStopsItAtOnceSendsNothingAndResumesTheAutoFind()
    {
        var r = new Rig();
        r.Movie.PlayCurrentScene(2000158, () => "Common/GoldusElevatorUP.usm");
        r.Movie.Exit();
        Assert.That(r.Movie.IsPlaying, Is.False);
        Assert.That(r.Sent, Is.Empty, "no Trigger request: the movie has no cut scene id");
        Assert.That(r.Movie.Sends, Is.Zero);
        Assert.That(r.AutoFind, Is.EqualTo(new[] { "pause", "resume" }));
    }

    [Test]
    public void AFieldWithoutAMoviePlaysNothingAndLeavesTheAutoFind()
    {
        var r = new Rig();
        r.Movie.PlayCurrentScene(2000062, () => "");
        r.Movie.PlayCurrentScene(2000062, () => null);
        Assert.That(r.Movie.IsPlaying, Is.False);
        Assert.That(r.AutoFind, Is.Empty);
    }

    [Test]
    public void TheTransitionMovieLeavesATriggersMovieIdAlone()
    {
        // vfunc_52 neither stops the movie that plays nor sets the id: a trigger's movie keeps its id under the field's own
        var r = new Rig();
        r.Movie.Start("Common/a.usm", 7);
        r.AutoFind.Clear();
        r.Movie.PlayDefaultScene("Common/b.usm");
        Assert.That(r.Movie.Path, Is.EqualTo("Common/b.usm"));
        Assert.That(r.Movie.CutSceneId, Is.EqualTo(7));
        Assert.That(r.AutoFind, Is.EqualTo(new[] { "pause" }));
    }

    const string IntroStory = "Common/MS2IntroStory.usm";

    /// <summary>vfunc_53 (:118-119): after the intro story the talk with the nearest talkable npc starts (MyPC::FUN_141529a50(0)), once,
    /// whichever way the movie stops.</summary>
    [TestCase("end")]
    [TestCase("skip")]
    public void TheIntroStorysStopStartsTheNearestNpcsTalkOnce(string how)
    {
        var r = new Rig();
        int talks = 0;
        r.Movie.TalkToNearestNpc = () => { talks++; r.AutoFind.Add("talk"); };
        r.Movie.PlayCurrentScene(52000056, () => IntroStory);
        Assert.That(r.Movie.ExitShown, Is.False, "its button waits for the video's time");
        Assert.That(talks, Is.Zero);
        if (how == "skip") r.Movie.Exit(); else r.Movie.Stop();
        Assert.That(r.Movie.IsPlaying, Is.False);
        Assert.That(talks, Is.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.AutoFind, Is.EqualTo(new[] { "pause", "talk", "resume" }), "the order of vfunc_53");
        r.Movie.Stop();         // a stop with no movie (a late answer, the session's end)
        Assert.That(talks, Is.EqualTo(1));
    }

    /// <summary>The intro story played by a trigger has a cut scene id: the skip asks the server, whose stop starts the talk.</summary>
    [Test]
    public void ATriggersIntroStoryStartsTheTalkAtTheServersStop()
    {
        var r = new Rig();
        int talks = 0;
        r.Movie.TalkToNearestNpc = () => talks++;
        r.Movie.Start(IntroStory, 4);
        r.Movie.Exit();
        Assert.That((talks, r.Sent.Count, r.Movie.IsPlaying), Is.EqualTo((0, 1, true)));
        r.Movie.StopIfCutScene(4);
        Assert.That((talks, r.Movie.IsPlaying), Is.EqualTo((1, false)));
    }

    [Test]
    public void OtherMoviesAndALeavingCharacterStartNoTalk()
    {
        var r = new Rig();
        int talks = 0;
        r.Movie.TalkToNearestNpc = () => talks++;
        r.Movie.PlayDefaultScene("Common/Common_Opening.usm");
        r.Movie.Stop();
        r.Movie.PlayDefaultScene(IntroStory);
        r.Movie.Stop(hasLocalPlayer: false);
        Assert.That(talks, Is.Zero);
    }

    [Test]
    public void TheLoadingScreenAsksForTheTransitionMovie()
    {
        var r = new Rig();
        Assert.That(r.Movie.HasSceneVideo(() => true), Is.True);
        Assert.That(r.Movie.HasSceneVideo(() => false), Is.False);
    }
}
