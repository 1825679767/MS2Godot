using System;
using System.IO;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Staged loading progress and smooth reveal fade-out (EntityWorldManager::LoadMap, worldservice_1.cpp:3320-3383;
/// UILoadingProgress::SetProgress / StopProgress, uiloadingprogress.cpp:115-146).
/// </summary>
public class LoadingProgressTests
{
    static string GameDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return Path.Combine(dir!.FullName, "game");
    }

    [Test]
    public void ProgressScaleAdvancesMonotonicallyAcrossStaticAndContentsPhases()
    {
        int prev = -1;
        for (int i = 0; i <= 100; i += 10)
        {
            int s = LoadingProgressController.StaticProgress(i, 100);
            Assert.That(s, Is.GreaterThanOrEqualTo(prev));
            prev = s;
        }
        Assert.That(prev, Is.EqualTo(LoadingProgressController.StaticProgressWeight));

        for (int i = 0; i <= 65; i += 5)
        {
            int c = LoadingProgressController.ContentsProgress(i, 65);
            Assert.That(c, Is.GreaterThanOrEqualTo(prev));
            prev = c;
        }
        Assert.That(prev, Is.EqualTo(LoadingProgressController.StaticProgressWeight + LoadingProgressController.ContentsProgressWeight));
        Assert.That(LoadingProgressController.ProgressScaleTotal, Is.GreaterThan(prev));
    }

    [Test]
    public void ClampRevealDeltaPreventsFirstFrameFadeSnap()
    {
        // A 300 ms final load/settle frame must not advance a 500 ms fade by 60% in one frame
        double clamped = LoadingProgressController.ClampRevealDelta(0.300);
        Assert.That(clamped, Is.EqualTo(LoadingProgressController.MaxRevealStepSeconds).Within(1e-9));
        Assert.That(clamped / 0.500, Is.LessThan(0.10), "single reveal frame must advance less than 10% of the 500 ms fade");

        // Normal 60 fps frame passes through unchanged
        Assert.That(LoadingProgressController.ClampRevealDelta(0.016), Is.EqualTo(0.016).Within(1e-9));
        Assert.That(LoadingProgressController.ClampRevealDelta(0.0), Is.EqualTo(0.0));
        Assert.That(LoadingProgressController.ClampRevealDelta(-0.1), Is.EqualTo(0.0));
    }

    [Test]
    public void FieldLoadOffloadsXBlockSlicesContentsAndClampsRevealFade()
    {
        var game = GameDir();
        var field = File.ReadAllText(Path.Combine(game, "scripts", "Field.cs"));
        Assert.That(field, Does.Contain("FieldMap.Load(packs, f, fieldName)"),
            "staged load must parse XBlock off the main thread");
        Assert.That(field, Does.Contain("while (!loadTask.IsCompleted) await NextFrame();"),
            "main thread must pump frames while XBlock parses");
        Assert.That(field, Does.Contain("await contents.PrepareAsync("),
            "FieldContents heavy setup must be time-sliced behind Budget()");
        Assert.That(field, Does.Contain("contents.FinishStart("),
            "cover adoption and arrival run after Restore()");

        var movie = File.ReadAllText(Path.Combine(game, "ui", "LoadingMovie.cs"));
        Assert.That(movie, Does.Contain("DrawnFrame.Next(GetTree())"),
            "LoadingMovie.Stop(true) must wait for a clean drawn frame before firing stopProgress(1)");
        Assert.That(movie, Does.Contain("MaxRevealStepSeconds"),
            "LoadingMovie must clamp As3View advance delta during the reveal fade-out");
    }

    static string Block(string text, string header)
    {
        int i = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"header not found: {header}");
        int open = text.IndexOf('{', i);
        Assert.That(open, Is.GreaterThanOrEqualTo(0));
        int depth = 0;
        for (int k = open; k < text.Length; k++)
        {
            if (text[k] == '{') depth++;
            else if (text[k] == '}' && --depth == 0) return text[i..(k + 1)];
        }
        Assert.Fail($"unclosed block: {header}");
        return "";
    }

    [Test]
    public void MidLoadPublishStopCancelAndTaskGuardsHold()
    {
        var game = GameDir();

        // HIGH 1: FieldContents stays unpublished until FinishStart; ServerMove & LeaveForLogin require started.
        var contents = File.ReadAllText(Path.Combine(game, "scripts", "world", "FieldContents.cs"));
        Assert.That(contents, Does.Contain("internal bool SettleDone => started && settleFrames < 0;"),
            "SettleDone must be false until FinishStart completes");
        Assert.That(Block(contents, "public FieldContents(PackSet packs, ModelBuilder builder, AssetIndex assets)"),
            Does.Not.Contain("AddToGroup(Group)"),
            "FieldContents must not join Group in constructor before FinishStart");
        Assert.That(contents, Does.Not.Contain("public override void _EnterTree() => Current = this;"),
            "FieldContents must not publish Current in _EnterTree before FinishStart");
        var prepare = Block(contents, "public async System.Threading.Tasks.Task PrepareAsync(");
        Assert.That(prepare, Does.Not.Contain("this.map =").And.Not.Contain("this.player =").And.Not.Contain("this.offline ="),
            "PrepareAsync must not publish map/player/offline before FinishStart");
        Assert.That(prepare, Does.Contain("catch (OperationCanceledException) { throw; }"),
            "PrepareAsync must propagate OperationCanceledException when canceled mid-load");
        var finish = Block(contents, "public void FinishStart(");
        Assert.That(finish, Does.Contain("started = true;").And.Contain("AddToGroup(Group);").And.Contain("Current = this;"),
            "FinishStart must publish started, Group, and Current");
        Assert.That(Block(contents, "public static void LeaveForLogin("), Does.Contain("here.started"),
            "LeaveForLogin must ignore unfinished FieldContents");
        Assert.That(Block(contents, "public static void ServerMove("), Does.Contain("here.started"),
            "ServerMove must ignore unfinished FieldContents");

        // MED 2: LoadingMovie.Stop(false) overrides an in-flight Stop(true) and clears MaxAdvanceDelta.
        var movie = File.ReadAllText(Path.Combine(game, "ui", "LoadingMovie.cs"));
        var stop = Block(movie, "public void Stop(bool fade)");
        Assert.That(stop, Does.Contain("if (!Active || (Stopping && fade)) return;"),
            "LoadingMovie.Stop(false) must still run while Stopping");
        Assert.That(stop, Does.Contain("int gen = ++stopGen;"),
            "LoadingMovie.Stop must bump stopGen before branching on fade");
        Assert.That(stop, Does.Contain("view.MaxAdvanceDelta = 0;"),
            "LoadingMovie.Stop(false) must clear MaxAdvanceDelta");

        // LOW 3: Field.LoadField initializes UiCode.RootPath on main thread and observes abandoned task faults.
        var field = File.ReadAllText(Path.Combine(game, "scripts", "Field.cs"));
        Assert.That(field, Does.Contain("_ = UiCode.RootPath;"),
            "Field.LoadField must touch UiCode.RootPath on the main thread before Task.Run");
        Assert.That(field, Does.Contain("TaskContinuationOptions.OnlyOnFaulted"),
            "Field.LoadField must observe exceptions on an abandoned loadTask");

        // LOW 4: FieldAudio.AdoptMusic preserves active SoundMusicEffect fade volume.
        var audio = File.ReadAllText(Path.Combine(game, "audio", "FieldAudio.cs"));
        Assert.That(Block(audio, "void AdoptMusic()"),
            Does.Contain("if (soundMusicFade.IsFading) MusicVolume = c.MusicVolume;"),
            "AdoptMusic must restore carried MusicVolume during an active SoundMusicEffect fade");
    }
}
