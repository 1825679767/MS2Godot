using System;
using System.IO;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The crash report's run marker (<see cref="CrashMarker"/>): a run that quits cleanly leaves nothing to report, a run whose
/// marker outlives its process is reported once on the next start, a second copy still running is not a crash, and the
/// crashed run's own log (the rotated copy of the engine log that holds its run token) is kept beside the normal one.
/// </summary>
[NonParallelizable]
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

    /// <summary>Android's own word on a run that left its marker: closed from the list of apps, or its window destroyed, while it was loading.</summary>
    [Test]
    public void ARunThatAndroidEndedIsNotReportedButACrashIs()
    {
        bool Reported(int reason, int status)
        {
            CrashMarker.Begin(dir, 100, 5000, None);
            Assert.That(CrashMarker.Begin(dir, 200, 9000, None, out var runs), Is.True);
            CrashMarker.End(dir, 200);
            bool left = CrashMarker.DropPlanned(runs, r => r == new CrashMarker.CrashedRun(100, 5000) ? (reason, status) : null);
            Assert.That(runs, Has.Count.EqualTo(left ? 1 : 0));
            return left;
        }
        foreach (int reason in new[] { 8, 10, 11, 15, 16 }) Assert.That(Reported(reason, 0), Is.False, $"reason {reason}: the player or the system ended it");
        Assert.That(Reported(2, 9), Is.False, "the engine's own end with its window");
        foreach (var (reason, status) in new[] { (4, 0), (5, 11), (5, 6), (6, 0), (2, 11), (1, 1), (3, 0), (0, 0) })
            Assert.That(Reported(reason, status), Is.True, $"reason {reason}, status {status}: no plan");
    }

    [Test]
    public void ARunAndroidKnowsNothingOfIsReported()
    {
        var runs = new System.Collections.Generic.List<CrashMarker.CrashedRun> { new(100, 5000), new(0, 0), new(300, 0) };
        Assert.That(CrashMarker.DropPlanned(runs, r => r.Pid == 100 ? null : (10, 0)), Is.True, "nothing known, or no run to ask for");
        Assert.That(runs, Has.Count.EqualTo(3));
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
    public void ARunEndedInTheBackgroundIsNoCrashButOneEndedAfterItsResumeIs()
    {
        CrashMarker.Begin(dir, 100, 5000, None);
        CrashMarker.Suspend(dir, 100);   // and the system ends the paused app
        Assert.That(File.Exists(CrashMarker.MarkerPath(dir, 100)), Is.False);
        Assert.That(CrashMarker.Begin(dir, 200, 9000, None), Is.False, "ended while in the background");
        CrashMarker.Suspend(dir, 200);
        CrashMarker.Resume(dir, 200, 9000);   // back in the foreground, and then it crashes
        Assert.That(File.ReadAllText(CrashMarker.MarkerPath(dir, 200)), Is.EqualTo("9000"));
        Assert.That(Directory.GetFiles(dir, "running-200.*"), Is.EqualTo(new[] { CrashMarker.MarkerPath(dir, 200) }), "no temp file left");
        Assert.That(CrashMarker.Begin(dir, 300, 9900, None, out var crashed), Is.True, "ended after its resume");
        Assert.That(crashed, Is.EqualTo(new[] { new CrashMarker.CrashedRun(200, 9000) }));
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
    public void ACopyStillRunsAfterTheClockWasSet()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux counts a start time from the boot");
        using var other = System.Diagnostics.Process.Start("sleep", "30");
        var real = CrashMarker.ProgramOf;
        try
        {
            // a process just started can still show its parent's program for a moment (2 of 3000 starts)
            Assert.That(() => real(other.Id), Is.Not.EqualTo(real(Environment.ProcessId)).After(10000, 1), "sleep runs");
            long moved = DateTime.UtcNow.Ticks - TimeSpan.TicksPerHour;
            Assert.That(CrashMarker.ProcessAlive(other.Id, moved), Is.False, "another program has the id");
            CrashMarker.ProgramOf = _ => "/opt/game";
            Assert.That(CrashMarker.ProcessAlive(other.Id, moved), Is.True, "the same program: a copy of the game, its start time moved with the clock");
        }
        finally { CrashMarker.ProgramOf = real; other.Kill(); }
    }

    [Test]
    public void ATempFileOfARunStillWritingIsNeitherACrashNorRemovedButAStaleOneGoes()
    {
        string fresh = Path.Combine(dir, "running-300.tmp"), stale = Path.Combine(dir, "running-301.tmp");
        File.WriteAllText(fresh, "");
        File.WriteAllText(stale, "6380");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow - TimeSpan.FromMinutes(5));
        Assert.That(CrashMarker.Begin(dir, 200, 9000, None), Is.False, "a temp file is no marker");
        Assert.That(File.Exists(fresh), Is.True, "a copy may be writing it right now");
        Assert.That(File.Exists(stale), Is.False, "a start that died while writing left it");
        Assert.That(Directory.GetFiles(dir, "running-200.*"), Is.EqualTo(new[] { CrashMarker.MarkerPath(dir, 200) }), "this run leaves no temp file");
        Assert.That(File.ReadAllText(CrashMarker.MarkerPath(dir, 200)), Is.EqualTo("9000"));
    }

    [Test]
    public void ACopyStartingWhileAnotherWritesItsMarkerSeesNoHalfFile()
    {
        // copy 100 is between writing its marker and committing it when copy 200 starts
        bool seen = false;
        CrashMarker.BeforeCommit = tmp =>
        {
            seen = true;
            string marker = CrashMarker.MarkerPath(dir, 100);
            Assert.That(File.Exists(marker), Is.False, "the marker name holds nothing until the marker is whole");
            Assert.That(File.ReadAllText(tmp), Is.EqualTo("5000"));
            CrashMarker.BeforeCommit = null;
            Assert.That(CrashMarker.Begin(dir, 200, 9000, (p, t) => p == 100 && t == 5000), Is.False, "a copy still starting is no crash");
        };
        try { CrashMarker.Begin(dir, 100, 5000, None); }
        finally { CrashMarker.BeforeCommit = null; }
        Assert.That(seen, Is.True);
        Assert.That(File.ReadAllText(CrashMarker.MarkerPath(dir, 100)), Is.EqualTo("5000"), "its marker is whole and kept");
        Assert.That(CrashMarker.Begin(dir, 300, 9900, (p, t) => p == 100 && t == 5000 || p == 200 && t == 9000), Is.False, "and a later start still sees copy 100 running");
    }

    [Test]
    public void ACommittedMarkerReplacesAnOlderOneOfTheSameId()
    {
        File.WriteAllText(CrashMarker.MarkerPath(dir, 100), "1000");
        Assert.That(CrashMarker.Begin(dir, 100, 2000, None), Is.True, "the older run with this id crashed");
        Assert.That(File.ReadAllText(CrashMarker.MarkerPath(dir, 100)), Is.EqualTo("2000"));
    }

    static void Log(string logs, string name, string text) => File.WriteAllText(Path.Combine(logs, name), text);

    [Test]
    public void TheCrashedRunsLogIsTheOneHoldingItsRunToken()
    {
        string logs = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logs);
        string log = Path.Combine(logs, "godot.log");
        var crashed = new[] { new CrashMarker.CrashedRun(100, 5000) };
        Assert.That(CrashMarker.PreviousLog(log, crashed), Is.Null, "no log yet");
        Log(logs, "godot.log", "this run");
        Log(logs, "godot2026-12-19T10.00.00.log", CrashMarker.RunToken(90, 4000) + "\nolder run");
        Log(logs, "godot2026-12-20T18.10.11.log", "start\n" + CrashMarker.RunToken(100, 5000) + "\ncrashed run");
        Log(logs, "godot-other.log", CrashMarker.RunToken(100, 5000));   // not a rotated copy
        Log(logs, "webview.log", CrashMarker.RunToken(100, 5000));       // another log
        Assert.That(Path.GetFileName(CrashMarker.PreviousLog(log, crashed)), Is.EqualTo("godot2026-12-20T18.10.11.log"));
        Assert.That(CrashMarker.PreviousLog(log, Array.Empty<CrashMarker.CrashedRun>()), Is.Null, "no crashed run, no log");
        Log(logs, CrashMarker.LastCrashLogName, "an older crash");
        string kept = CrashMarker.KeepLastCrashLog(log, crashed, out _, out string source);
        Assert.That(kept, Is.EqualTo(Path.Combine(logs, CrashMarker.LastCrashLogName)));
        Assert.That(File.ReadAllText(source), Does.EndWith("crashed run"));
        Assert.That(File.ReadAllText(kept), Is.Empty, "never the log as it is: CrashDetails.AddTo writes it without names and secrets");
        Assert.That(CrashMarker.LastCrashLogName.StartsWith("godot", StringComparison.Ordinal), Is.False,
            "the engine's rotation removes the oldest files named like its log; the kept copy is not one of them");
        Log(logs, "godot2026-12-21T09.00.00.log", CrashMarker.RunToken(100, 5000) + "\na later start of the same run id");
        CrashMarker.KeepLastCrashLog(log, crashed, out _, out source);
        Assert.That(File.ReadAllText(source), Does.EndWith("a later start of the same run id"), "the newest holding it");
        File.Delete(kept);
        Directory.CreateDirectory(kept);   // the file cannot be made
        Assert.That(CrashMarker.KeepLastCrashLog(log, crashed, out _, out _), Is.Null, "the box then names no file");
    }

    [Test]
    public void ACopyRunningBesideTheCrashedOneNeverHasItsLogTaken()
    {
        string logs = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logs);
        string log = Path.Combine(logs, "godot.log");
        // copy A (id 100) crashed. Copy B (id 200) started after it: its rotation made the A copy at 10:00; copy C (id 300) started
        // later still and rotated B's log at 11:00, so the newest rotated copy by name is B's
        Log(logs, "godot2026-12-20T10.00.00.log", CrashMarker.RunToken(100, 5000) + "\ncopy A");
        Log(logs, "godot2026-12-20T11.00.00.log", CrashMarker.RunToken(200, 6000) + "\ncopy B");
        File.WriteAllText(CrashMarker.MarkerPath(dir, 100), "5000");
        File.WriteAllText(CrashMarker.MarkerPath(dir, 200), "6000");
        Assert.That(CrashMarker.Begin(dir, 300, 7000, (p, t) => p == 200, out var crashed), Is.True, "copy A is the crash, copy B still runs");
        Assert.That(crashed, Is.EqualTo(new[] { new CrashMarker.CrashedRun(100, 5000) }));
        Assert.That(CrashMarker.KeepLastCrashLog(log, crashed, out var run, out string source), Is.Not.Null);
        Assert.That(File.ReadAllText(source), Does.EndWith("copy A"), "not the newer log of the copy that still runs");
        Assert.That(run, Is.EqualTo(new CrashMarker.CrashedRun(100, 5000)), "the run whose log it is");
    }

    [Test]
    public void AnUnreadableMarkerNamesItsRunByIdAlone()
    {
        string logs = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logs);
        string log = Path.Combine(logs, "godot.log");
        Log(logs, "godot2026-12-20T10.00.00.log", CrashMarker.RunToken(100, 5000) + "\nthe run");
        Log(logs, "godot2026-12-20T11.00.00.log", CrashMarker.RunToken(1000, 5000) + "\nid 1000 is not id 100");
        File.WriteAllText(CrashMarker.MarkerPath(dir, 100), "");
        Assert.That(CrashMarker.Begin(dir, 200, 9000, (_, _) => true, out var crashed), Is.True);
        Assert.That(crashed, Is.EqualTo(new[] { new CrashMarker.CrashedRun(100, 0) }));
        CrashMarker.KeepLastCrashLog(log, crashed, out _, out string source);
        Assert.That(File.ReadAllText(source), Does.EndWith("the run"));
    }
}
