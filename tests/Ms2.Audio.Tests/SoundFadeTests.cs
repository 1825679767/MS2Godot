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
}
