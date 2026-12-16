using System;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/dungeon_revive_lazy.tscn): a non-dungeon field entry creates no
/// <c>DungeonReviveCounter</c> <see cref="PanelContainer"/> node; entering a room with a revive limit &gt; 0 builds and
/// shows the badge, respects <see cref="MovieLayerHost.Layers"/> visibility, updates exhausted state, and hides when
/// leaving the room. Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class DungeonReviveLazyCheck : Node
{
    int failures;

    void Check(bool ok, string what)
    {
        if (ok) { GD.Print("dungeon revive lazy: ok - " + what); return; }
        failures++;
        GD.PrintErr("dungeon revive lazy: FAIL - " + what);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { failures++; GD.PrintErr("dungeon revive lazy: FAIL exception: " + ex); }
        GD.Print($"dungeon revive lazy: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var hud = GD.Load<PackedScene>("res://ui/hud.tscn").Instantiate<HudScene>();
        AddChild(hud);
        for (int i = 0; i < 600 && !Field.LoadComplete; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        Check(Field.LoadComplete, "offline non-dungeon field finished loading");
        Check(hud.FindChild("DungeonReviveCounter", true, false) == null,
            "non-dungeon field entry creates no DungeonReviveCounter pane node");

        // Zero revive limit stays lazy and creates no node
        hud.ApplyDungeonReviveCount(0, 0);
        Check(hud.FindChild("DungeonReviveCounter", true, false) == null,
            "limit 0 room still creates no DungeonReviveCounter pane node");

        // Entering a room with revive limit > 0 creates and shows the badge
        hud.ApplyDungeonReviveCount(3, 0);
        var panel = hud.FindChild("DungeonReviveCounter", true, false) as PanelContainer;
        var label = panel?.FindChild("ReviveCountLabel", false, false) as Label;
        Check(panel != null && panel.Visible, "revive-limit room builds and shows DungeonReviveCounter pane");
        Check(label != null && label.Text == "Revives 3/3", $"initial badge text matches ({label?.Text})");

        // Depth layer hides and restores the lazily built panel
        MovieLayerHost.Layers.EnterCutScene();
        Check(panel != null && !panel.Visible, "cutscene layer hides lazily created DungeonReviveCounter pane");
        MovieLayerHost.Layers.LeaveCutScene();
        Check(panel != null && panel.Visible, "leaving cutscene restores DungeonReviveCounter pane");

        // Updating revives used updates text and hides cleanly on limit 0
        hud.ApplyDungeonReviveCount(3, 3);
        Check(label != null && label.Text == "Revives 0/3" && hud.DungeonReviveCounter.Exhausted,
            $"exhausted badge updates text ({label?.Text})");
        hud.ApplyDungeonReviveCount(0, 0);
        Check(panel != null && !panel.Visible, "leaving revive-limit room hides DungeonReviveCounter pane");

        hud.QueueFree();
    }
}
