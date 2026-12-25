using System.IO;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// CSoundEventMgr's volume fades (StartFadeOut @0x14177dea0, StartFadeIn @0x14177ddf0, UpdateFades @0x14177bbc0,
/// FadeInEnvironmentSounds @0x14177b900, FadeOutEnvironmentSounds @0x14177b940,
/// soundeventmgr.cpp:1004-1025, 1063-1097, 1744-1764): the cut scene pane fades the bgm (2) and environment (1)
/// categories for 1000 ms (UICutSceneMovie::SetSoundFade @0x14190f270, uicutscenemovie.cpp:197-213), and field entry /
/// leave fade environment sounds smoothly with zero per-frame allocations.
/// </summary>
[DataFixture]
public class SoundFadeTests
{
    long now;
    SoundMix mix;
    SoundFades fades;

    [SetUp]
    public void SetUp()
    {
        now = 5000;
        mix = new SoundMix();
        mix.SetCategoryVolume(2, 0.8f);
        mix.SetCategoryVolume(1, 0.4f);
        fades = new SoundFades(mix, () => now);
    }

    [Test]
    public void AFadeOutLowersTheCategoryToZeroOverItsTime()
    {
        fades.StartFadeOut(2, 1000);
        fades.StartFadeOut(1, 1000);
        now += 250;
        Assert.That(fades.Update(), Is.True);
        Assert.That(mix.Volume(2), Is.EqualTo(0.6f).Within(1e-5f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.3f).Within(1e-5f));
        Assert.That(mix.MusicVolume, Is.EqualTo(mix.Volume(2)), "slot 2 is the music volume");
        now += 749;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f * (1f - 0.999f)).Within(1e-5f));
        Assert.That(fades.Running, Is.True);
        now += 1;
        fades.Update();
        Assert.That(mix.Volume(2), Is.Zero);
        Assert.That(mix.Volume(1), Is.Zero);
        Assert.That(fades.Running, Is.False, "the fade is over and dropped");
        Assert.That(fades.Update(), Is.False, "nothing left to update");
    }

    [Test]
    public void AFadeInRaisesItToTheVolumeItHadAtTheStart()
    {
        mix.SetCategoryVolume(2, 0.8f);
        fades.StartFadeIn(2, 1000);
        mix.SetCategoryVolume(2, 0f);
        now += 500;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.4f).Within(1e-5f));
        now += 600;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f), "the end sets the stored volume");
        Assert.That(fades.Running, Is.False);
    }

    [Test]
    public void ANewFadeOfACategoryReplacesTheRunningOneAndTakesItsNowVolume()
    {
        fades.StartFadeOut(2, 1000);
        now += 500;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.4f).Within(1e-5f));
        fades.StartFadeIn(2, 1000);
        now += 500;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.2f).Within(1e-5f), "half of the 0.4 it had when the fade in started");
    }

    [Test]
    public void AFadeInStartedAgainOnTheSameFrameKeepsItsGoal()
    {
        fades.StartFadeIn(2, 5000);
        fades.StartFadeIn(2, 1000);
        Assert.That(mix.Volume(2), Is.Zero);
        now += 1000;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f), "not the 0 the first start wrote");
    }

    [Test]
    public void AFadeLeavesTheOtherCategoriesAndTheMuteAlone()
    {
        mix.SetCategoryVolume(0, 0.7f);
        mix.SetCategoryMute(1, true);
        fades.StartFadeOut(2, 1000);
        now += 1000;
        fades.Update();
        Assert.That(mix.Volume(0), Is.EqualTo(0.7f));
        Assert.That(mix.Muted(1), Is.True);
        Assert.That(mix.MusicMuted, Is.False);
    }

    [Test]
    public void AChangeOfTheMixCountsAsANewVersionSoThePlayersReapply()
    {
        int v = mix.Version;
        fades.StartFadeOut(1, 1000);
        Assert.That(mix.Version, Is.EqualTo(v), "starting changes nothing yet");
        now += 100;
        fades.Update();
        Assert.That(mix.Version, Is.GreaterThan(v));
    }

    [Test]
    public void CancelDropsActiveFadeSoSubsequentUpdatesDoNotOverwriteRestoredVolume()
    {
        fades.StartFadeOut(2, 300);
        now += 100;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.LessThan(0.8f));

        // Simulate map leave mid-fade: Cancel(2) + restore option volume
        fades.Cancel(2);
        mix.SetCategoryVolume(2, 0.8f);
        now += 500;
        Assert.That(fades.Update(), Is.False);
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
    }

    static SoundVolumes Saved(float bgm = 0.8f, float environment = 0.4f, bool allMute = false)
    {
        var c = new float[SoundMix.CategoryCount];
        for (int i = 0; i < c.Length; i++) c[i] = 0.5f;
        c[SoundFades.BgmCategory] = bgm;
        c[SoundFades.EnvironmentCategory] = environment;
        return new SoundVolumes(c, allMute, false, 1f);
    }

    // A field build during the movie (a trigger move while the cut scene plays): the field audio's open applies the saved
    // volumes to the mix directly, then reasserts the holds. Bgm and environment stay out; the movie's end brings them back.
    [Test]
    public void AFieldBuildDuringTheMovieKeepsTheHold()
    {
        fades.CutSceneFade(true, Saved());
        now += 1000;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.Zero);
        mix.Apply(Saved());        // FieldAudio.Open's apply
        fades.ReassertHolds();
        Assert.That(mix.MusicVolume, Is.Zero, "the new field's bgm cue reads 0");
        Assert.That(mix.Volume(1), Is.Zero);
        Assert.That(mix.Volume(0), Is.EqualTo(0.5f), "the other categories take the apply");
        fades.FadeInEnvironment(0.4f);   // the load complete's environment fade in
        now += 1000;
        fades.Update();
        Assert.That(mix.Volume(1), Is.Zero, "the environment fade in waits for the movie's end");

        fades.CutSceneFade(false, Saved());
        now += 1000;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
    }

    [Test]
    public void WithoutAHoldReassertHoldsLeavesTheApplyAlone()
    {
        mix.Apply(Saved());
        fades.ReassertHolds();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
    }

    // A field enter movie fades bgm and environment out; about 150 ms later the field answer reapplies the sound options
    // (the instrument manager's map left), then the field's bgm cue reads the music volume. The bgm must stay out for the
    // whole movie and come back with the movie's end.
    [Test]
    public void ACutSceneFadeOutHoldsAgainstAReapplyAndALaterBgmCue()
    {
        fades.CutSceneFade(true, Saved());
        now += 150;
        fades.Update();
        fades.Reapply(Saved());   // the volume reapply that came during the movie
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f * 0.85f).Within(1e-5f), "the fade goes on from where it was");
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f * 0.85f).Within(1e-5f));
        now += 850;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.Zero, "the fade out ends at 0");
        fades.Reapply(Saved());   // an options save or an instrument player leaving during the movie
        Assert.That(mix.MusicVolume, Is.Zero, "a bgm cue that starts now reads 0");
        Assert.That(mix.Volume(1), Is.Zero);
        Assert.That(mix.Volume(0), Is.EqualTo(0.5f), "the other categories take the reapply");
        fades.StartFadeIn(2, 5000);   // the instrument duck's release
        now += 2500;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.Zero, "a fade in waits for the movie's end");
        fades.FadeInEnvironment(0.4f, 0);
        Assert.That(mix.Volume(1), Is.Zero, "the environment fade in waits too");

        fades.CutSceneFade(false, Saved());   // vfunc_53: the movie ends
        Assert.That(fades.HeldOut(2) || fades.HeldOut(1), Is.False);
        now += 500;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.4f).Within(1e-5f), "the fade in runs from 0 to the saved volume");
        now += 500;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
        fades.Reapply(Saved());
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f), "no hold after the end");
    }

    [Test]
    public void WithoutAMovieAReapplyStillDropsAFadeSoAMidDuckMapLeaveRestoresBgm()
    {
        fades.StartFadeOut(2, 300);   // the instrument duck
        now += 100;
        fades.Update();
        fades.Reapply(Saved());
        now += 500;
        Assert.That(fades.Update(), Is.False);
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
    }

    // reset path: focus loss and regain during the movie mute and unmute the categories, the held volume stays 0
    [Test]
    public void AFocusLossDuringTheMovieKeepsTheHold()
    {
        var options = new Ms2.Formats.Options.GameOption.Sound { PlayAll = false };
        fades.CutSceneFade(true, Saved());
        now += 1000;
        fades.Update();
        mix.AppDeactivated(options);
        fades.Reapply(Saved(allMute: true));
        Assert.That(mix.Muted(2), Is.True);
        mix.AppActivated(options);
        fades.Reapply(Saved());
        Assert.That(mix.Muted(2), Is.False);
        Assert.That(mix.MusicVolume, Is.Zero, "focus back during the movie: the bgm stays out");
        fades.CutSceneFade(false, Saved());
        now += 1000;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
    }

    // reset path: the session leaves while the movie's fade is out (no movie end ran): the volumes come back at once
    [Test]
    public void ASessionLeaveDuringTheMovieEndsTheHoldAtOnce()
    {
        Assert.That(fades.EndCutSceneHold(Saved()), Is.False, "nothing held");
        fades.CutSceneFade(true, Saved());
        now += 1000;
        fades.Update();
        Assert.That(fades.EndCutSceneHold(Saved()), Is.True);
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
        Assert.That(fades.Running, Is.False);
    }

    // reset path: a second movie (or a field move) while the first one's fade is held: the end of the last movie
    // brings the sound back, and a fade start twice does not stack holds
    [Test]
    public void TheHoldEndsWithTheMovieEndWhateverCameBetween()
    {
        fades.CutSceneFade(true, Saved());
        now += 400;
        fades.Update();
        fades.StartFadeOut(2, 300);   // the instrument duck during the movie
        now += 300;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.Zero);
        fades.Reapply(Saved());   // the map left of a field move during the movie
        now += 300;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.Zero);
        fades.CutSceneFade(false, Saved());
        now += 1000;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
    }

    [Test]
    public void ReapplyAndAHeldUpdateAllocateZeroBytes()
    {
        var saved = Saved();
        fades.CutSceneFade(true, saved);
        fades.Reapply(saved);
        now += 100;
        fades.Update();
        // the clock runs on, so the 100 updates are cut into 5 parts, not run again
        long bytes = Alloc.LeastOfParts(5, _ =>
        {
            for (int i = 0; i < 20; i++)
            {
                now += 5;
                fades.Update();
                fades.Reapply(saved);
                fades.ReassertHolds();
            }
        });
        Assert.That(bytes, Is.Zero);
    }

    [Test]
    public void FadeInEnvironmentStartsAtZeroAndRampsMonotonicallyOverOneSecond()
    {
        mix.SetCategoryVolume(SoundFades.EnvironmentCategory, 0.48f);
        fades.FadeInEnvironment(0.48f, SoundFades.EnvironmentFadeInMs);
        Assert.That(mix.Volume(SoundFades.EnvironmentCategory), Is.Zero,
            "environment category must start at 0 on frame 0 so ambient loops never pop at full volume");
        Assert.That(fades.Running, Is.True);

        float prev = 0f;
        for (int step = 1; step <= 10; step++)
        {
            now += 100;
            Assert.That(fades.Update(), Is.True);
            float cur = mix.Volume(SoundFades.EnvironmentCategory);
            Assert.That(cur, Is.GreaterThan(prev), $"step {step}: gain must rise monotonically");
            Assert.That(cur, Is.EqualTo(0.48f * step / 10f).Within(1e-5f));
            prev = cur;
        }
        Assert.That(mix.Volume(SoundFades.EnvironmentCategory), Is.EqualTo(0.48f).Within(1e-5f));
        Assert.That(fades.Running, Is.False);
    }

    [Test]
    public void StepExitRampDecaysMonotonicallyToSilenceAndStopsWhenMuted()
    {
        float start = 0.48f, prev = start;
        for (int i = 1; i <= 4; i++)
        {
            bool alive = SoundFades.StepExitRamp(start, i * 0.08f, SoundFades.EnvironmentFadeOutSeconds, muted: false, out float lin);
            Assert.That(alive, Is.True);
            Assert.That(lin, Is.LessThan(prev));
            prev = lin;
        }
        Assert.That(SoundFades.StepExitRamp(start, SoundFades.EnvironmentFadeOutSeconds, SoundFades.EnvironmentFadeOutSeconds, muted: false, out float end), Is.False);
        Assert.That(end, Is.Zero);
        Assert.That(SoundFades.StepExitRamp(start, 0.05f, SoundFades.EnvironmentFadeOutSeconds, muted: true, out float mutedOut), Is.False);
        Assert.That(mutedOut, Is.Zero);
    }

    [Test]
    public void UpdateAllocatesZeroBytesPerFrame()
    {
        fades.StartFadeIn(SoundFades.EnvironmentCategory, 10000);
        fades.StartFadeOut(2, 10000);
        for (int i = 0; i < 10; i++) { now += 1; fades.Update(); }

        long bytes = AllocatedBytes.LeastOf(5, () =>
        {
            for (int i = 0; i < 1000; i++) { now += 1; fades.Update(); }
        });
        Assert.That(bytes, Is.EqualTo(0), "SoundFades.Update must allocate zero bytes per frame while fading");
    }

    [Test]
    [GameData]
    public void AmbientEventSweepCoversZeroFadeAuthoredEvents()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var fev = SoundLibrary.Shared(dir).Fev;
        int totalAmb = 0, zeroFadeIn = 0, zeroFadeOut = 0;
        foreach (var ev in fev.AllEvents)
        {
            if (!ev.FullPath.StartsWith("MS2Sound/Sound/AMB/", StringComparison.OrdinalIgnoreCase)) continue;
            totalAmb++;
            if (ev.FadeIn == 0) zeroFadeIn++;
            if (ev.FadeOut == 0) zeroFadeOut++;
        }
        Assert.That(totalAmb, Is.GreaterThan(0));
        // Even for AMB events authored with FadeIn == 0 / FadeOut == 0, category fade-in and exit ramp smooth both edges
        fades.FadeInEnvironment(0.48f);
        Assert.That(mix.Volume(SoundFades.EnvironmentCategory), Is.Zero);
        now += 500;
        fades.Update();
        Assert.That(mix.Volume(SoundFades.EnvironmentCategory), Is.EqualTo(0.24f).Within(1e-5f));
        Assert.That(SoundFades.StepExitRamp(0.48f, 0.2f, SoundFades.EnvironmentFadeOutSeconds, false, out float midOut), Is.True);
        Assert.That(midOut, Is.EqualTo(0.24f).Within(1e-5f));
        TestContext.Out.WriteLine($"AMB sweep: {totalAmb} events ({zeroFadeIn} with FadeIn==0, {zeroFadeOut} with FadeOut==0)");
    }

    // a fade in starts at 0 on the frame of the call: the reapply that comes before it (cut scene, instrument release) has
    // written the full volume, and nothing may read it before the first Update
    [Test]
    public void TheCutSceneFadeInIsAtZeroOnTheFrameOfTheCallAndRisesWithoutAStep()
    {
        fades.CutSceneFade(true, Saved());
        now += 1000;
        fades.Update();
        Assert.That(mix.Volume(2) + mix.Volume(1), Is.Zero, "the movie's fade out is over");
        fades.CutSceneFade(false, Saved());   // reapply (full volume), then the fade in
        Assert.That(mix.Volume(2), Is.Zero, "bgm on the frame of the call");
        Assert.That(mix.Volume(1), Is.Zero, "environment on the frame of the call");
        Assert.That(mix.MusicVolume, Is.Zero);
        float lastBgm = 0f, lastEnv = 0f;
        for (int step = 1; step <= 10; step++)
        {
            now += 100;
            fades.Update();
            Assert.That(mix.Volume(2), Is.GreaterThanOrEqualTo(lastBgm).And.LessThanOrEqualTo(0.8f), "bgm step " + step);
            Assert.That(mix.Volume(1), Is.GreaterThanOrEqualTo(lastEnv).And.LessThanOrEqualTo(0.4f), "environment step " + step);
            lastBgm = mix.Volume(2); lastEnv = mix.Volume(1);
        }
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f));
        Assert.That(mix.Volume(1), Is.EqualTo(0.4f));
    }

    [Test]
    public void TheInstrumentReleaseFadeInIsAtZeroOnTheFrameOfTheCall()
    {
        fades.StartFadeOut(2, 300);   // the duck
        now += 300;
        fades.Update();
        fades.Reapply(Saved());       // CInstrumentManager::Release: the volumes first
        Assert.That(mix.MusicVolume, Is.EqualTo(0.8f), "the reapply puts the saved volume back");
        fades.StartFadeIn(2, 5000);   // then the fade in
        Assert.That(mix.MusicVolume, Is.Zero, "no frame at the saved volume");
        now += 2500;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.4f).Within(1e-5f), "half way after 2.5 s of 5 s");
    }

    [Test]
    public void AVolumeChangeDuringTheFadeInTakesTheNewVolumeAndAMuteKeepsTheFadeRunning()
    {
        fades.StartFadeIn(2, 1000);
        now += 400;
        fades.Update();
        Assert.That(mix.Volume(2), Is.EqualTo(0.32f).Within(1e-5f));
        fades.Reapply(Saved(bgm: 0.5f));   // the player moved the slider: the saved volume, as the client's reapply does
        Assert.That(mix.Volume(2), Is.EqualTo(0.5f), "the new saved volume, never above it");
        Assert.That(fades.Running, Is.False);

        fades.StartFadeIn(2, 1000);
        Assert.That(mix.Volume(2), Is.Zero);
        now += 400;
        fades.Update();
        fades.Reapply(Saved(bgm: 0.5f, allMute: true));   // a mute: volume is untouched by it, the mute flag silences
        Assert.That(mix.Muted(2), Is.True);
        Assert.That(mix.Gain(2), Is.Zero, "muted during the fade: silent");
        mix.SetAllMute(false);
        Assert.That(mix.Gain(2), Is.LessThanOrEqualTo(0.5f), "unmuted again: never above the saved volume");
    }

    [Test]
    public void AFadeInThatIsHeldOutOrHasNoLengthLeavesTheVolumeAlone()
    {
        fades.CutSceneFade(true, Saved());
        now += 1000;
        fades.Update();
        fades.StartFadeIn(2, 5000);
        Assert.That(mix.Volume(2), Is.Zero, "held out by the movie: still 0, not started");
        Assert.That(fades.Running, Is.False);
        fades.EndCutSceneHold(Saved());
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f));
        fades.StartFadeIn(2, 0);
        Assert.That(mix.Volume(2), Is.EqualTo(0.8f), "no length: nothing to ramp");
    }
}
