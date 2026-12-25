using System;
using System.Collections.Generic;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/setup_cover_load.tscn) that a field loaded behind setup's cover (Field.SetupCover, the
/// pipeline warm-up's) gives frames back while it is built and tells how much of it is done, so the cover's bar moves.
/// Before, the start field was built in one frame and the setup looked frozen. It opens field.tscn and counts the frames in
/// which the told part grew. Quits with 0 when it holds, 1 when not, 2 when the load does not end in time.
/// </summary>
public partial class SetupCoverLoadCheck : Node
{
    const double LoadSeconds = 280;
    const int LeastSteps = 10;
    readonly List<double> told = new();
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(), gap = new();
    int frames, steps, seen;
    double longest;
    bool grows = true, hidden = true;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        CallDeferred(MethodName.Move);   // stay on the root across the scene change
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        Field.SetupCover = part =>
        {
            grows &= told.Count == 0 || part > told[^1];
            told.Add(part);
        };
        GetTree().ChangeSceneToFile("res://field.tscn");
        gap.Start();
    }

    public override void _Process(double delta)
    {
        if (!gap.IsRunning) return;
        if (clock.Elapsed.TotalSeconds > LoadSeconds) { GD.Print("setup cover load: FAIL the load did not end"); Quit(2); return; }
        double ms = gap.Elapsed.TotalMilliseconds;
        if (ms > 1000) GD.Print($"setup cover load: a frame of {ms:0} ms at {(told.Count > 0 ? told[^1] : 0):P0}, {clock.Elapsed.TotalSeconds:0.0} s");
        longest = Math.Max(longest, ms);
        gap.Restart();
        if (told.Count > seen) { steps++; seen = told.Count; }
        if (GetTree().CurrentScene is not Field field) return;
        if (!Field.LoadComplete) { frames++; hidden &= !field.Visible; return; }
        SetProcess(false);
        double last = told.Count > 0 ? told[^1] : 0;
        GD.Print($"setup cover load: {frames} frames, the bar moved in {steps} of them to {last:P0}, longest frame {longest:0} ms, {clock.Elapsed.TotalSeconds:0.0} s");
        bool ok = steps >= LeastSteps && grows && last > 0.9 && last <= 1 && hidden && field.Visible;
        if (!ok) GD.Print($"setup cover load: wanted at least {LeastSteps} steps, a part that only grows ({grows}) to over 90 %, a field hidden until it is whole ({hidden}) and shown then ({field.Visible})");
        GD.Print(ok ? "setup cover load: ok" : "setup cover load: FAIL");
        Quit(ok ? 0 : 1);
    }

    void Quit(int code)
    {
        Field.SetupCover = null;
        GetTree().Quit(code);
    }
}
