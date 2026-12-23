using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hud_exit_retention.tscn): the main display of a HUD whose scene was left can be collected. The
/// offline HUD is loaded and left for an empty scene twice, with the native buffs and with the movie's own; after each leave
/// the release queue is drained and a full collection runs, and the HUD, the display's movie, its runtime, view, controller and
/// buff strip must be gone. MS2_RETENTION_HOLD=1 holds the game at the first one that stays (the pid is printed) until
/// MS2_RETENTION_HOLD_FILE exists or 600 s pass, for a heap dump from outside. Quits with 0 when all are gone.
/// </summary>
public partial class HudExitRetentionCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new HudExitRetentionDriver());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes. It holds what was left weakly only.</summary>
public partial class HudExitRetentionDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    readonly List<(string What, WeakReference Ref)> left = new();
    readonly ulong startMs = Time.GetTicksMsec();
    ulong holdUntil;
    int round, stage, wait, failures;
    bool original;

    void Fail(string what) { failures++; GD.Print("hud exit retention: FAIL " + what); }

    static void FullCollect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }
    }

    // on its own, so no local of the frame that asks keeps a part alive
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    bool Take()
    {
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return false;
        if (typeof(HudScene).GetField("playerInfoMovie", Private)!.GetValue(hud) is not MovieDialog movie) return false;
        var info = (MainPlayerInfoController)typeof(HudScene).GetField("playerInfo", Private)!.GetValue(hud)!;
        if (++wait < 60) return false;
        if (info.BuffStrip == null != Settings.OriginalInventory) Fail($"round {round}: the buffs are not drawn as asked");
        left.Clear();
        left.Add(("HUD", new(hud)));
        left.Add(("dialog", new(movie)));
        left.Add(("player", new(movie.Player)));
        left.Add(("runtime", new(movie.Player.RT)));
        left.Add(("view", new(movie.View)));
        left.Add(("host", new(movie.Host)));
        left.Add(("controller", new(info)));
        if (info.BuffStrip is { } strip) left.Add(("buff strip", new(strip)));
        return true;
    }

    // the static fields that hold the first one that stays; none named: a node, a native handle or the stack holds it
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void Name()
    {
        var (what, weak) = left.First(l => l.Ref.IsAlive);
        if (weak.Target is not { } target) return;
        var lines = StaticHolders.Of(target);
        GD.Print($"hud exit retention: {lines.Count} static field(s) reach the {what}");
        foreach (var line in lines) GD.Print("hud exit retention:   " + line);
    }

    void Finish()
    {
        Settings.OriginalInventory = original;
        GD.Print("hud exit retention: " + (failures == 0 ? "PASS" : "FAIL") + $" ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 600_000 && stage != 4) { Fail($"timed out in round {round} stage {stage}"); Finish(); return; }
        switch (stage)
        {
            case 0:
                if (round == 0) original = Settings.OriginalInventory;
                Settings.OriginalInventory = round % 2 == 1;
                GetTree().ChangeSceneToFile("res://ui/hud.tscn");
                wait = 0; stage = 1;
                return;
            case 1:
                if (!Take()) return;
                GetTree().ChangeSceneToPacked(Empty());
                wait = 0; stage = 2;
                return;
            case 2:
                if (SpreadFree.Pending > 0 && ++wait < 1200) return;
                if (SpreadFree.Pending > 0) Fail($"the release queue still holds {SpreadFree.Pending} trees");
                wait = 0; stage = 3;
                return;
            case 3:
                if (++wait < 30) return;
                FullCollect();
                var stay = left.Where(l => l.Ref.IsAlive).Select(l => l.What).ToArray();
                string drawn = round % 2 == 1 ? "the movie's buffs" : "the native buffs";
                GD.Print($"hud exit retention: {drawn}: " + (stay.Length == 0 ? "all gone" : "alive: " + string.Join(", ", stay)));
                if (stay.Length > 0) Fail($"left with {drawn}, still reachable: {string.Join(", ", stay)}");
                if (stay.Length > 0) Name();
                if (stay.Length > 0 && System.Environment.GetEnvironmentVariable("MS2_RETENTION_HOLD") == "1")
                {
                    GD.Print($"hud exit retention: hold, pid {System.Environment.ProcessId}");
                    holdUntil = Time.GetTicksMsec() + 600_000;
                    stage = 4;
                    return;
                }
                if (++round < 2) { stage = 0; return; }
                Finish();
                return;
            case 4:
                var file = System.Environment.GetEnvironmentVariable("MS2_RETENTION_HOLD_FILE");
                if (Time.GetTicksMsec() < holdUntil && (file == null || !System.IO.File.Exists(file))) return;
                Finish();
                return;
        }
    }

    static PackedScene Empty()
    {
        var node = new Node { Name = "Left" };
        var scene = new PackedScene();
        scene.Pack(node);
        node.Free();
        return scene;
    }
}
