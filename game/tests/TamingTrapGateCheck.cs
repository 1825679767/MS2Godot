using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/taming_trap_gate.tscn): the skill slot's 0x1d gate for a main type 0x11 skill
/// (skillslot.cpp:3305-3310) asks WorldService::FindPetByKind (worldservice_1.cpp:6555) with the local player's object id:
/// a field pet the local player tames (CPet m_nKind, set by SyncPetTamingPoint) within its PetTrapAreaDistance of the local
/// player. The HUD's slot worlds (HudScene.SlotWorldLive) read it from the live field's taming layer. Quits with 0 when all
/// checks pass, else 1.
/// </summary>
public partial class TamingTrapGateCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TamingTrapGateDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class TamingTrapGateDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Self = 42, Other = 43, Pet = 600;
    HudScene hud;
    int wait;
    bool done;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { GD.Print($"taming_trap_gate {(ok ? "ok" : "FAIL")}: {what}"); if (!ok) fails.Add(what); }

    void Finish()
    {
        done = true;
        GD.Print(fails.Count == 0 ? "taming_trap_gate OK" : $"taming_trap_gate {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready() => GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");

    /// <summary>The HUD's slot world as a cast check fills it (HudScene.SlotWorldLive), with a live session present.</summary>
    bool PetNearby(LiveSession live)
    {
        var world = new Ms2.Ui.Skills.SlotWorld();
        typeof(HudScene).GetMethod("SlotWorldLive", Private)!.Invoke(hud, new object[] { world, live });
        return world.PetNearby;
    }

    public override void _Process(double delta)
    {
        if (done) return;
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add("timed out"); Finish(); return; }
        if (GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete) return;
        if (++wait < 30) return;
        hud = h;
        try { Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        Finish();
    }

    void Run()
    {
        var live = new LiveSession();   // not in the tree: SlotWorldLive only needs a session
        Check(!PetNearby(live), "no taming layer: no pet");
        var viewer = new Node3D { Name = "TamingGateViewer" };
        var pet = new Node3D { Name = "TamingGatePet" };
        hud.AddChild(viewer);
        hud.AddChild(pet);
        int self = Self;
        var bars = new LiveTamingBars(PackSet.Shared(Settings.DataDir))
        {
            SelfObjectId = () => self,
            Viewer = () => viewer,
            Resolve = id => id == Pet ? new LiveTamingBars.Target(pet, null, () => false, () => 0f, 50, 0) : null,
        };
        hud.AddChild(bars);
        Check(LiveTamingBars.Live == bars && bars.Controller != null, "the field's taming layer is live with its movie");
        if (bars.Controller == null) return;
        float trap = bars.Controller.TrapAreaDistance(1);   // taming rank 50 -> grade 1 (easy)
        Check(trap == 150f, $"the easy trap distance is the data's 150 ({trap})");

        pet.GlobalPosition = new Vector3(100, 0, 0);
        Check(!PetNearby(live), "a field pet with no taming sync is not found");
        bars.Sync(Pet, Other, 10);
        Check(!PetNearby(live), "a pet another player tames does not refuse");
        bars.Sync(Pet, Self, 20);
        Check(PetNearby(live), "the pet the local player tames, 100 away, refuses the skill (0x1d)");
        Check(!PetNearby(null), "no live session: no refusal");
        pet.GlobalPosition = new Vector3(0, 0, 150);
        Check(PetNearby(live), "at exactly the trap distance it still refuses");
        pet.GlobalPosition = new Vector3(0, 0, 151);
        Check(!PetNearby(live), "past the trap distance it does not");
        viewer.GlobalPosition = new Vector3(0, 0, 60);
        Check(PetNearby(live), "the distance is from the local player, not the origin");
        self = 0;
        Check(!PetNearby(live), "without the local player's object id nothing is found");
        self = Self;
        bars.Remove(Pet);
        Check(!PetNearby(live), "a pet that left the field is gone");
        bars.Sync(Pet, Self, 30);
        Check(PetNearby(live), "synced again, it is found again");
        hud.RemoveChild(bars);
        Check(LiveTamingBars.Live == null && !PetNearby(live), "a left field (layer out of the tree) finds nothing");
        bars.QueueFree();
        pet.QueueFree();
        viewer.QueueFree();
    }
}
