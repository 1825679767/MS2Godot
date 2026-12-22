using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/stall_recorder.tscn) of the stall recorder (StallRecorder). With MS2_STALL unset, FrameRateClock has made
/// no recorder. A recorder this check makes writes the rows its two forced long frames should give:
/// - a 150 ms sleep in _Process: a stall row of the step "sleep", its time in the proc phase, the main thread blocked (not on a
///   CPU), and the sampler's syscall column naming the wait (.NET's Thread.Sleep waits on a futex);
/// - a 150 ms busy loop: the step "spin", its time on a CPU or waiting for one (another process may hold it), not blocked;
/// - in every stall row the six phase columns are not negative and add up to the frame's time;
/// - no loading screen up (covered 0), and one step count row each, counting the stall over 100 ms;
/// - a step row for the step still open when the recorder leaves the tree ("after").
/// Needs a display (a headless run draws no frames, so FramePostDraw never comes). MS2_STALL_CHECK_OUT: the TSV path (default
/// user://stall-check.tsv). Linux only. Quits with 0 when every check holds, else 1.
/// </summary>
public partial class StallRecorderCheck : Node
{
    const int SleepFrame = 30, SpinFrame = 50, StopFrame = 70;
    const double StallMs = 150;

    readonly List<string> fails = new();
    string path;
    StallRecorder recorder;
    int frame;

    public override void _Ready()
    {
        var clock = GetNodeOrNull("/root/FrameRateClock");
        int made = clock?.GetChildren().Count(c => c is StallRecorder) ?? -1;
        GD.Print($"stall recorder check: MS2_STALL {(StallRecorder.Enabled ? "set" : "unset")}, FrameRateClock {(clock == null ? "missing" : "found")}, recorders made by it {made}");
        if (clock == null) fails.Add("no FrameRateClock autoload");
        else if (!StallRecorder.Enabled && made != 0) fails.Add($"{made} recorders with MS2_STALL unset");
        if (StallRecorder.Enabled) fails.Add("run the check with MS2_STALL unset (MS2_STALL_CHECK_OUT names its file)");

        path = System.Environment.GetEnvironmentVariable("MS2_STALL_CHECK_OUT");
        if (string.IsNullOrEmpty(path)) path = ProjectSettings.GlobalizePath("user://stall-check.tsv");
        System.Environment.SetEnvironmentVariable("MS2_STALL", path);
        System.Environment.SetEnvironmentVariable("MS2_STALL_MS", "50");
        AddChild(recorder = new StallRecorder());
    }

    public override void _Process(double delta)
    {
        frame++;
        if (frame == SleepFrame)
        {
            StallRecorder.Step = "sleep";
            Thread.Sleep((int)StallMs);
        }
        else if (frame == SleepFrame + 5) StallRecorder.Step = "between";
        else if (frame == SpinFrame)
        {
            StallRecorder.Step = "spin";
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalMilliseconds < StallMs) { }
        }
        else if (frame == SpinFrame + 5) StallRecorder.Step = "after";
        else if (frame == StopFrame)
        {
            RemoveChild(recorder);   // its _ExitTree stops the sampler, which writes the last rows and closes the file
            recorder.Free();
            System.Environment.SetEnvironmentVariable("MS2_STALL", null);
            Verify();
            GD.Print($"stall recorder check: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
    }

    void Verify()
    {
        if (!File.Exists(path)) { fails.Add($"no file {path}"); return; }
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) { fails.Add($"{path}: {lines.Length} lines"); return; }
        var head = lines[0].Split('\t');
        int Col(string name) { int i = Array.IndexOf(head, name); if (i < 0) fails.Add($"no column {name}"); return i; }
        int kind = Col("kind"), runq = Col("runq_ms"), step = Col("step"), ms = Col("frame_ms"), proc = Col("proc"), cpu = Col("cpu_ms"),
            blocked = Col("blocked_ms"), samples = Col("samples"), syscall = Col("syscall"), over100 = Col("gap"), covered = Col("covered");
        if (fails.Count > 0) return;
        var rows = lines.Skip(1).Select(l => l.Split('\t')).Where(r => r.Length == head.Length).ToList();
        if (rows.Count != lines.Length - 1) fails.Add($"{lines.Length - 1 - rows.Count} rows without {head.Length} columns");
        double D(string[] r, int c) => double.TryParse(r[c], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

        int[] phases = new[] { "input", "phys", "gap", "proc", "post", "draw" }.Select(Col).ToArray();
        foreach (var row in rows.Where(r => r[kind] == "stall"))
        {
            var parts = phases.Select(c => D(row, c)).ToArray();
            if (!(parts.Min() >= 0) || !(Math.Abs(parts.Sum() - D(row, ms)) <= 1))
                fails.Add($"{row[step]}: the phases {string.Join(" / ", phases.Select(c => row[c]))} do not add up to the frame's {row[ms]} ms");
        }

        foreach (var name in new[] { "sleep", "spin" })
        {
            var stall = rows.FirstOrDefault(r => r[kind] == "stall" && r[step] == name);
            if (stall == null) { fails.Add($"no stall row for {name}"); continue; }
            GD.Print($"stall recorder check: {name}: frame {D(stall, ms):F1} ms, proc {D(stall, proc):F1}, cpu {D(stall, cpu):F1}, blocked {D(stall, blocked):F1}, "
                + $"samples {stall[samples]}, syscall {stall[syscall]}");
            if (!(D(stall, ms) >= StallMs - 5)) fails.Add($"{name}: frame {stall[ms]} ms, the forced stall was {StallMs}");
            if (!(D(stall, proc) >= StallMs - 5)) fails.Add($"{name}: proc {stall[proc]} ms, the stall was in _Process");
            if (!(D(stall, samples) > 0)) fails.Add($"{name}: the sampler took no samples");
            if (stall[covered] != "0") fails.Add($"{name}: covered {stall[covered]}, no loading screen is up");
            if (name == "sleep")
            {
                if (!(D(stall, blocked) >= StallMs * 0.8)) fails.Add($"sleep: blocked {stall[blocked]} ms");
                if (!stall[syscall].Contains("futex") && !stall[syscall].Contains("sleep")) fails.Add($"sleep: syscall {stall[syscall]}");
            }
            else if (!(D(stall, cpu) + D(stall, runq) >= StallMs * 0.8)) fails.Add($"spin: on a CPU {stall[cpu]} ms, waiting for one {stall[runq]} ms");
            var count = rows.FirstOrDefault(r => r[kind] == "step" && r[step] == name);
            if (count == null) fails.Add($"no step row for {name}");
            else if (!(D(count, over100) >= 1)) fails.Add($"{name}: step row counts {count[over100]} frames over 100 ms");
        }
        // the step still open when the recorder left the tree: written at its exit
        if (!rows.Any(r => r[kind] == "step" && r[step] == "after")) fails.Add("no step row for the last step (after)");
    }
}
