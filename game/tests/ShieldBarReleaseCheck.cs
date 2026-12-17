using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/shield_bar_release.tscn, needs the game data) of the live shield bar layer's teardown: a
/// player whose node goes releases its bar to the pool in that frame (PCBase::vfunc_16, pcbase.cpp:880-890), also while
/// the viewport has no camera (a field load, a cut scene's camera switch). Quits with 0 when all hold, else 1.
/// </summary>
public partial class ShieldBarReleaseCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add(what); }
        var packs = PackSet.Shared(Ms2Godot.Settings.DataDir);
        const int self = 5;
        var root = new Node3D();
        AddChild(root);
        var bars = new LiveShieldBars(packs) { SelfObjectId = () => self };
        bars.Resolve = id => id == self ? new LiveShieldBars.Target(root, null, 0, () => default, () => 0) : null;
        AddChild(bars);
        var c = bars.Controller;
        Is(c != null, "no shield bar movie");
        for (int i = 0; i < 300 && c?.Host?.Entity == null; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Is(c?.Host?.Entity != null, "the movie did not load");
        if (fails.Count == 0)
        {
            Is(GetViewport().GetCamera3D() == null, "the check needs a viewport without a camera");
            Is(bars.Of(self) != null, "no bar for the local player");
            Is(c.Entities.ContainsKey(self), "the bar's entity is not held");
            root.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Is(!c.Entities.ContainsKey(self), "a gone player's bar is still held without a camera");
            Is(bars.Of(self) == null, "a gone player still resolves a bar");
        }
        GD.Print($"shield bar release: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
