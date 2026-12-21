using System;
using System.IO;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The crash report's run marker (<see cref="CrashMarker"/>): a run that quits cleanly leaves nothing to report, a run whose
/// marker outlives its process is reported once on the next start, a second copy still running is not a crash, and the
/// crashed run's log (the newest rotated copy of the engine log) is kept beside the normal one.
/// </summary>
public class CrashMarkerTests
{
    string dir;

    [SetUp]
    public void Make() => Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "ms2-crash-marker-" + Guid.NewGuid().ToString("N")));

    [TearDown]
    public void Remove() { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

    static bool None(int pid, long t) => false;

    [Test]
    public void ACleanQuitLeavesNothingToReport()
    {
        Assert.That(CrashMarker.Begin(dir, 100, 5000, None), Is.False, "a first start");
        Assert.That(File.Exists(CrashMarker.MarkerPath(dir, 100)), Is.True);
        Assert.That(CrashMarker.Begin(dir, 100, 5000, None), Is.False, "the same run marking again is not a crash");
        CrashMarker.End(dir, 100);
        Assert.That(File.Exists(CrashMarker.MarkerPath(dir, 100)), Is.False);
        Assert.That(CrashMarker.Begin(dir, 200, 9000, None), Is.False, "the next start after the clean quit");
    }

    [Test]
    public void ARunWithoutTheCleanQuitIsReportedOnce()
    {
        CrashMarker.Begin(dir, 100, 5000, None);   // and the process ends without End
        Assert.That(CrashMarker.Begin(dir, 200, 9000, None), Is.True);
        Assert.That(File.Exists(CrashMarker.MarkerPath(dir, 100)), Is.False, "the stale marker is gone");
        CrashMarker.End(dir, 200);
        Assert.That(CrashMarker.Begin(dir, 300, 9900, None), Is.False, "reported once");
    }

    [Test]
    public void AnotherCopyStillRunningIsNotACrashButAReusedIdIs()
    {
        CrashMarker.Begin(dir, 100, 5000, None);
        Assert.That(CrashMarker.Begin(dir, 200, 9000, (p, t) => p == 100 && t == 5000), Is.False, "copy 100 still runs");
        Assert.That(File.Exists(CrashMarker.MarkerPath(dir, 100)), Is.True, "its marker stays");
        CrashMarker.End(dir, 200);
        // id 100 now belongs to a process that started at another time: the run that wrote the marker is gone
        Assert.That(CrashMarker.Begin(dir, 300, 9900, (p, t) => p == 100 && t == 7000), Is.True);
        CrashMarker.End(dir, 300);
        // the same id as an earlier crashed run, with this run's own start time: the old one is reported
        CrashMarker.Begin(dir, 400, 1000, None);
        Assert.That(CrashMarker.Begin(dir, 400, 2000, None), Is.True);
    }

    [Test]
    public void AnUnreadableMarkerCountsAsACrash()
    {
        File.WriteAllText(CrashMarker.MarkerPath(dir, 100), "");   // the run died while writing it
        Assert.That(CrashMarker.Begin(dir, 200, 9000, (_, _) => true), Is.True);
    }

    [Test]
    public void ProcessAliveNeedsTheIdAndItsStartTime()
    {
        int own = Environment.ProcessId;
        long start = CrashMarker.OwnStartTicks();
        Assert.That(CrashMarker.ProcessAlive(own, start), Is.True);
        Assert.That(CrashMarker.ProcessAlive(own, start - TimeSpan.TicksPerHour), Is.False, "another start time: a reused id");
        Assert.That(CrashMarker.ProcessAlive(int.MaxValue - 7, start), Is.False, "no such process");
    }

    [Test]
    public void TheCrashedRunsLogIsTheNewestRotatedCopy()
    {
        string logs = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logs);
        string log = Path.Combine(logs, "godot.log");
        Assert.That(CrashMarker.PreviousLog(log), Is.Null, "no log yet");
        File.WriteAllText(log, "this run");
        File.WriteAllText(Path.Combine(logs, "godot2026-12-19T10.00.00.log"), "older run");
        File.WriteAllText(Path.Combine(logs, "godot2026-12-20T18.10.11.log"), "crashed run");
        File.WriteAllText(Path.Combine(logs, "godot-other.log"), "not a rotated copy");
        File.WriteAllText(Path.Combine(logs, "webview.log"), "another log");
        Assert.That(Path.GetFileName(CrashMarker.PreviousLog(log)), Is.EqualTo("godot2026-12-20T18.10.11.log"));
        string kept = CrashMarker.KeepLastCrashLog(log);
        Assert.That(kept, Is.EqualTo(Path.Combine(logs, CrashMarker.LastCrashLogName)));
        Assert.That(File.ReadAllText(kept), Is.EqualTo("crashed run"));
        Assert.That(CrashMarker.LastCrashLogName.StartsWith("godot", StringComparison.Ordinal), Is.False,
            "the engine's rotation removes the oldest files named like its log; the kept copy is not one of them");
        File.WriteAllText(Path.Combine(logs, "godot2026-12-21T09.00.00.log"), "a later crash");
        Assert.That(File.ReadAllText(CrashMarker.KeepLastCrashLog(log)), Is.EqualTo("a later crash"), "the last crash replaces it");
    }
}
