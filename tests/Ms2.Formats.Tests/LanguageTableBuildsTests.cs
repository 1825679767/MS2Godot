using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Ours: the table files of the languages picked in one session, built one language at a time.</summary>
public class LanguageTableBuildsTests
{
    /// <summary>A build under the test's control: it ends when the test says so.</summary>
    sealed class Step
    {
        public readonly TaskCompletionSource<bool> End = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Func<bool> Wanted = null!;
    }

    readonly List<(string Language, Step Step)> started = new();
    LanguageTableBuilds builds = null!;

    [SetUp]
    public void SetUp()
    {
        started.Clear();
        builds = new();
    }

    Task<bool> Pick(string language)
    {
        builds.Choose("data", language);
        return For(language);
    }

    Task<bool> For(string language) => builds.For("data", language, wanted =>
    {
        var step = new Step { Wanted = wanted };
        lock (started) started.Add((language, step));
        return step.End.Task;
    });

    string[] Started() { lock (started) return started.Select(s => s.Language).ToArray(); }

    static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Test]
    public void AskedForTwice_IsTheSameBuild()
    {
        var a = Pick("en");
        Assert.That(For("en"), Is.SameAs(a));
        Assert.That(Started(), Is.EqualTo(new[] { "en" }));
    }

    [Test]
    public async Task AnotherChoice_StopsTheBuildAndWaitsForItsEnd()
    {
        var en = Pick("en");
        Assert.That(started[0].Step.Wanted(), Is.True);
        var de = Pick("de");
        Assert.That(Started(), Is.EqualTo(new[] { "en" }), "two builds side by side");
        Assert.That(started[0].Step.Wanted(), Is.False, "the first goes on with nobody waiting for it");
        started[0].Step.End.SetResult(false);
        Assert.That(await en.WaitAsync(Limit), Is.False);
        await Until(() => Started().Length == 2);
        started[1].Step.End.SetResult(true);
        Assert.That(await de.WaitAsync(Limit), Is.True);
        Assert.That(Started(), Is.EqualTo(new[] { "en", "de" }));
    }

    [Test]
    public async Task BackToTheFirstAtOnce_GoesOnWithItsBuild()
    {
        var en = Pick("en");
        var de = Pick("de");
        var again = Pick("en");
        Assert.That(again, Is.SameAs(en), "a second build of the language beside its first");
        Assert.That(started[0].Step.Wanted(), Is.True);
        started[0].Step.End.SetResult(true);
        Assert.That(await again.WaitAsync(Limit), Is.True);
        Assert.That(await de.WaitAsync(Limit), Is.False, "the one in the middle was dropped before its turn");
        Assert.That(Started(), Is.EqualTo(new[] { "en" }));
    }

    [Test]
    public async Task BackToTheFirstAfterItStopped_BuildsItAgain()
    {
        var en = Pick("en");
        Pick("de");
        Assert.That(started[0].Step.Wanted(), Is.False);
        var again = Pick("en");
        Assert.That(again, Is.Not.SameAs(en), "the stopped build has not written every table");
        Assert.That(started[0].Step.Wanted(), Is.False, "a stopped build does not start again");
        started[0].Step.End.SetResult(false);
        await Until(() => Started().Length == 2);
        started[1].Step.End.SetResult(true);
        Assert.That(await again.WaitAsync(Limit), Is.True);
        Assert.That(Started(), Is.EqualTo(new[] { "en", "en" }));
    }

    [Test]
    public async Task AFailedBuild_IsTriedAgainByTheNextChoiceOnly()
    {
        var en = Pick("en");
        started[0].Step.End.SetResult(false);
        Assert.That(await en.WaitAsync(Limit), Is.False);
        Assert.That(For("en"), Is.SameAs(en), "a caller that asks until the tables are built would never end");
        Pick("en");
        await Until(() => Started().Length == 2);
    }

    [Test]
    public async Task ABuildThatThrows_DoesNotStopTheNext()
    {
        var en = Pick("en");
        var de = Pick("de");
        started[0].Step.End.SetException(new System.IO.IOException("full"));
        Assert.That(async () => await en.WaitAsync(Limit), Throws.InstanceOf<System.IO.IOException>());
        await Until(() => Started().Length == 2);
        started[1].Step.End.SetResult(true);
        Assert.That(await de.WaitAsync(Limit), Is.True);
    }

    [Test]
    public void NoLanguageWaiting_StopsTheBuild()
    {
        Pick("en");
        builds.Choose("data", null!);
        Assert.That(started[0].Step.Wanted(), Is.False);
    }

    static async Task Until(Func<bool> done)
    {
        var end = DateTime.UtcNow + Limit;
        while (!done())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(end), "the next build did not start");
            await Task.Delay(5);
        }
    }
}
