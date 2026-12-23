using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_load_error.tscn) that a field load failing after the model prep started lets go of
/// the pixels the prep staged in the load's ModelBuilder (Field._Ready's load-error path calls FieldBuilder.DropPrep, as
/// the load's end and a stopped load do). It opens field.tscn; the test seam Field.AfterPrepStart stages one image the way
/// the prep's drain does (ModelBuilder.Stage plus the FieldBuilder's list of its keys) and throws, so the load ends on its
/// error path. Once the field reports the load complete, the builder must hold no staged pixels, and the input the move held
/// (FieldMoveCover) must be given back: no loading screen is left to stop.
/// Quits with 0 when both hold, 1 when not, 2 when the load does not reach the seam or end in time.
/// </summary>
public partial class FieldLoadErrorCheck : Node
{
    const int LoadFrames = 60 * 300;
    const string Key = "field-load-error-check";
    ModelBuilder builder;
    int stagedAtThrow = -1, frames;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Field.AfterPrepStart = (fb, b) =>
        {
            builder = b;
            b.Stage(Key, Image.CreateEmpty(1, 1, false, Image.Format.Rgba8));
            var keys = (List<string>)typeof(FieldBuilder).GetField("prepStaged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fb)!;
            keys.Add(Key);
            stagedAtThrow = b.StagedCount;
            throw new InvalidOperationException("field load error check: the load fails after the model prep started");
        };
        Ms2.Ui.FieldMoveCover.Raise();   // as a field move does before its field loads
        CallDeferred(MethodName.Move);   // stay on the root across the scene change
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    public override void _Process(double delta)
    {
        if (++frames > LoadFrames) { GD.Print("field load error: FAIL the load did not end"); GetTree().Quit(2); return; }
        if (!Field.LoadComplete || GetTree().CurrentScene is not Field) return;
        SetProcess(false);
        if (builder == null) { GD.Print("field load error: FAIL the load did not reach the model prep seam"); GetTree().Quit(2); return; }
        int left = builder.StagedCount;
        GD.Print($"field load error: {stagedAtThrow} pixels staged when the load failed, {left} left after it");
        bool ok = stagedAtThrow > 0 && left == 0;
        if (Ms2.Ui.FieldMoveCover.Up) { ok = false; GD.Print("field load error: FAIL the failed load left the player without input"); }
        GD.Print(ok ? "field load error: ok" : "field load error: FAIL");
        GetTree().Quit(ok ? 0 : 1);
    }
}
