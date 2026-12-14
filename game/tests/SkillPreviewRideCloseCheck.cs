using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/skill_preview_ride_close.tscn): the ride on closes the skill preview (0x4ec3) only for a mount
/// with hidePCInfo above 1 (MyPC::vfunc_120, mypc.cpp:3306-3314). The HUD opens the preview as the dynamic action dialog's
/// shift + right click does (PreviewAction), rides a hidePCInfo 0 mount (the preview stays), rides off, opens it again and
/// rides a hidePCInfo 2 mount (the preview closes). Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class SkillPreviewRideCloseCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SkillPreviewRideCloseDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class SkillPreviewRideCloseDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const uint Emotion = 90200001;               // a dynamic action (main type 0xe)
    const int PlainMount = 50600171, HidingMount = 99910320;   // hidePCInfo 0 and 2
    HudScene hud;
    Ms2.Ui.RideeRow plain, hiding;
    int stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { GD.Print($"skill_preview_ride_close {(ok ? "ok" : "FAIL")}: {what}"); if (!ok) fails.Add(what); }

    void Finish()
    {
        GD.Print(fails.Count == 0 ? "skill_preview_ride_close OK" : $"skill_preview_ride_close {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    bool PreviewOpen => (bool)typeof(HudScene).GetProperty("SkillPreviewOpen", Private)!.GetValue(hud)!;
    void Preview() => typeof(HudScene).GetMethod("PreviewSkillAction", Private)!.Invoke(hud, new object[] { Emotion });
    void Ride(Ms2.Ui.RideeRow row) => typeof(HudScene).GetMethod("OnOwnRide", Private)!.Invoke(hud, new object[] { row });

    public override void _Ready()
    {
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            plain = RideData.Load(packs, PlainMount)?.UiRow;
            hiding = RideData.Load(packs, HidingMount)?.UiRow;
            if (plain == null || hiding == null) { fails.Add("mount rows missing"); Finish(); return; }
            Check(plain.HidePCInfo == 0 && hiding.HidePCInfo == 2, $"hidePCInfo {plain.HidePCInfo} / {hiding.HidePCInfo}");
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e) { fails.Add("setup threw " + e); Finish(); }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            switch (stage)
            {
                case 0:
                    if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                    if (++wait < 30) return;
                    hud = h;
                    Check(!PreviewOpen, "the preview starts closed");
                    Preview();
                    wait = 0; stage = 1;
                    return;
                case 1:
                    if (++wait < 20) return;
                    Check(PreviewOpen, "PreviewAction opens the preview");
                    Ride(plain);
                    Check(PreviewOpen, $"riding {PlainMount} (hidePCInfo 0) keeps it");
                    Ride(null);
                    Check(PreviewOpen, "the ride off keeps it");
                    Ride(hiding);
                    Check(!PreviewOpen, $"riding {HidingMount} (hidePCInfo 2) closes it");
                    Ride(null);
                    Finish();
                    return;
            }
        }
        catch (Exception e) { fails.Add($"stage {stage} threw " + e); Finish(); }
    }
}
