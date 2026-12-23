using System;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/damage_pool.tscn): the damage text's pools leave nothing behind when the HUD goes. The
/// pooled nodes are outside the tree, so the tree's free does not reach them, but for the released clips kept hidden on
/// the stage, which go with it. It runs the same cycle twice: makes a DamageText (its load fills the pools with one clip of
/// each common look), warms it twice more and frees it with its parent as hud.tscn's change of scene does. The engine's
/// objects are counted after each cycle and a full GC. The first cycle is not judged: it makes what stays for good, such as
/// the movies' shared caches and the objects the engine keeps for each shader it loads. Fails when the pools were empty
/// after the warm-up or when the second cycle left more objects than the first. Quits with 0 when all hold, else 1.
/// </summary>
public partial class DamagePoolCheck : Node
{
    int frame, failures;
    long before = -1;   // the count after the first cycle
    Node holder;

    static long Objects()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
    }

    void Fail(string what) { failures++; GD.Print("damage pool: FAIL " + what); }

    public override void _Process(double delta)
    {
        frame++;
        if (frame == 2)
        {
            var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
            var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
            holder = new Node();
            AddChild(holder);
            var d = new DamageText(assets, constants, new Vector2(1280, 720));
            holder.AddChild(d);
            d.Warm();
            d.Warm();
            GD.Print($"damage pool: {d.PooledNodes} pooled nodes");
            if (d.PooledNodes == 0) Fail("nothing was pooled");
        }
        else if (frame == 3)
        {
            holder.QueueFree();
        }
        else if (frame == 5)
        {
            long now = Objects();
            if (before < 0) { before = now; frame = 1; return; }
            GD.Print($"damage pool: objects {before} after the first cycle, {now} after the second");
            if (now > before) Fail($"{now - before} objects left after the HUD went");
            GD.Print($"damage pool: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
            GetTree().Quit(failures == 0 ? 0 : 1);
        }
    }
}
