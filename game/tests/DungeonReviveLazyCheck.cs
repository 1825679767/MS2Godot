using System;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/dungeon_revive_lazy.tscn): a non-dungeon field entry creates no
/// <c>DungeonReviveCounter</c> node; entering a room with a revive limit &gt; 0 builds and shows the badge (plain outlined
/// text, no box, takes the mouse to be dragged, placed inside the stage), respects <see cref="MovieLayerHost.Layers"/> visibility, updates exhausted state, and hides when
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

        // Entering a room with revive limit > 0 creates and shows the badge (timed: the badge's open cost)
        long openBytes = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        hud.ApplyDungeonReviveCount(3, 0);
        sw.Stop();
        openBytes = GC.GetAllocatedBytesForCurrentThread() - openBytes;
        GD.Print($"dungeon revive lazy: perf open {sw.Elapsed.TotalMilliseconds:F3} ms {openBytes} B");
        var node = hud.FindChild("DungeonReviveCounter", true, false);
        var panel = node as Control;
        var label = node as Label;
        Check(label != null && label.Visible, $"revive-limit room builds and shows the DungeonReviveCounter text ({node?.GetType().Name})");
        Check(label != null && label.Text == "Revives 3/3", $"initial badge text matches ({label?.Text})");
        Check(label != null && label.GetParent() is not PanelContainer && label.GetChildCount() == 0 && !label.HasThemeStyleboxOverride("normal"),
            "the badge is plain text with no box behind it");
        Check(label?.LabelSettings is { OutlineSize: > 0 }, "the text keeps an outline");
        Check(label != null && label.MouseFilter == Control.MouseFilterEnum.Stop, "the badge takes the mouse (draggable)");
        var normal = label?.LabelSettings?.FontColor ?? default;
        var stage = GetViewport().GetVisibleRect().Size;
        var p = hud.DungeonRevivePosition;
        Check(p.X >= 0f && p.Y >= 0f && p.X < stage.X && p.Y < stage.Y, $"the badge sits inside the stage ({p})");

        // Depth layer hides and restores the lazily built panel
        MovieLayerHost.Layers.EnterCutScene();
        Check(panel != null && !panel.Visible, "cutscene layer hides lazily created DungeonReviveCounter pane");
        MovieLayerHost.Layers.LeaveCutScene();
        Check(panel != null && panel.Visible, "leaving cutscene restores DungeonReviveCounter pane");

        // Steady frames (counts unchanged) allocate nothing; a count change is timed
        for (int i = 0; i < 100; i++) hud.ApplyDungeonReviveCount(3, 0);
        long steady = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) hud.ApplyDungeonReviveCount(3, 0);
        steady = GC.GetAllocatedBytesForCurrentThread() - steady;
        Check(steady == 0, $"10000 unchanged updates allocate nothing ({steady} B)");
        sw.Restart();
        for (int i = 0; i < 200; i++) hud.ApplyDungeonReviveCount(3, 1 + (i & 1));
        sw.Stop();
        GD.Print($"dungeon revive lazy: perf change {sw.Elapsed.TotalMilliseconds * 1000.0 / 200:F2} us/update, steady {steady} B/10000");
        hud.ApplyDungeonReviveCount(3, 0);

        // Updating revives used updates text and hides cleanly on limit 0
        hud.ApplyDungeonReviveCount(3, 3);
        Check(label != null && label.Text == "Revives 0/3" && hud.DungeonReviveCounter.Exhausted,
            $"exhausted badge updates text ({label?.Text})");
        Check(label?.LabelSettings != null && label.LabelSettings.FontColor != normal, "exhausted differs by its colour");
        hud.ApplyDungeonReviveCount(0, 0);
        Check(panel != null && !panel.Visible, "leaving revive-limit room hides DungeonReviveCounter pane");

        hud.QueueFree();
    }
}
