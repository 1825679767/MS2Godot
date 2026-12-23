using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/screen_mask.tscn) of the black fade a trigger sets with a one-time effect (SetOnetimeEffect,
/// the OneTimeEffect packet 0xF1), on the wizard tutorial's cut scene: Eff_CameraMasking_FastFadeIn (a screenMasking effect:
/// fade start 0.1 s, hold 1 s, fade end 3 s, looping) added with id 1, removed by the same id later.
/// What the player should see: the picture goes black within 0.1 s of the add and stays black while the effect is on (a loop
/// holds), then the remove fades the black out over its 3 s fade end (CScreenEffectBase::vfunc_3, posteffectparam.cpp:300) and
/// the screen is clear and the effect gone after it. The mask is a full-screen picture on a canvas layer over the 3D view
/// and under every 2D movie (1 and up).
/// Frames are stepped by hand at 60 per second. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ScreenMaskCheck : Node
{
    const string Fade = "BG/Common/ScreenMask/Eff_CameraMasking_FastFadeIn.xml";
    const double Frame = 1.0 / 60;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"screen mask check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static TextureRect Rect(Node mask) => mask?.FindChild("ScreenMaskLayer", false, false)?.GetChild(0) as TextureRect;

    void Check()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var service = new RegionSkills(packs, builder);
        AddChild(service);
        if (!service.Has(Fade)) { fails.Add("no effect " + Fade); return; }

        service.OneTime.Apply(1, true, Fade, service);
        var mask = service.FindChild("ScreenMask", false, false);
        if (mask == null) { fails.Add("the add made no screen mask: the black fade is never drawn"); return; }
        var rect = Rect(mask);
        if (rect == null) { fails.Add("the mask has no picture"); return; }
        if (mask.FindChild("ScreenMaskLayer", false, false) is CanvasLayer l && l.Layer is <= -10 or >= 1) fails.Add($"canvas layer {l.Layer} is not over the 3D view and its backdrop (-10) and under the 2D movies (1 and up)");
        if (rect.Visible) fails.Add("the mask shows before its first frame");

        double t = 0;
        void Step(double to) { while (t < to - 1e-9) { t += Frame; mask._Process(Frame); } }
        Step(0.05);
        if (!rect.Visible || rect.SelfModulate.A is <= 0.2f or >= 0.95f) fails.Add($"halfway into the fade start: visible {rect.Visible}, alpha {rect.SelfModulate.A}");
        Step(0.2);
        if (!rect.Visible || rect.SelfModulate.A < 0.99f) fails.Add($"after the fade start: alpha {rect.SelfModulate.A}, not black");
        foreach (double at in new[] { 1.0, 3.0, 8.0 })
        {
            Step(at);
            if (!IsInstanceValid(mask) || mask.IsQueuedForDeletion()) { fails.Add($"the mask is gone at {at} s while the effect is on"); return; }
            if (!rect.Visible || rect.SelfModulate.A < 0.99f) fails.Add($"at {at} s alpha {rect.SelfModulate.A}: a looping fade holds black");
        }

        // the trigger's remove of the same id: a fade out over the fade end, not an instant clear and not a stuck black
        service.OneTime.Apply(1, false, "", service);
        if (!IsInstanceValid(mask) || mask.IsQueuedForDeletion()) { fails.Add("the remove took the mask away at once, without its fade out"); return; }
        double removed = t;
        Step(removed + 0.1);
        if (rect.SelfModulate.A < 0.99f) fails.Add($"0.1 s into the fade out the alpha is already {rect.SelfModulate.A}");
        Step(removed + 1.5);
        float expected = 1f - (MathF.Exp(2.5f) - 1f) / 147.41316f;
        if (MathF.Abs(rect.SelfModulate.A - expected) > 0.02f) fails.Add($"halfway through the fade out alpha {rect.SelfModulate.A}, not {expected}");
        Step(removed + 2.97);   // the exp curve is slow, then fast: 0.05 left at 99 % of the fade end
        if (rect.SelfModulate.A > 0.1f) fails.Add($"near the fade end alpha {rect.SelfModulate.A}, not clear");
        Step(removed + 3.1);
        if (rect.Visible) fails.Add("black still shows after the fade out");
        if (IsInstanceValid(mask) && !mask.IsQueuedForDeletion()) fails.Add("the mask stays after its fade out");

        // a remove of an id that was never added does nothing
        service.OneTime.Apply(7, false, "", service);

        OneSlot(service);
    }

    /// <summary>The masks still on: not freed, not queued for it and not replaced (a replaced one is a still picture until the next
    /// one starts).</summary>
    static List<ScreenMaskEffectNode> Live(Node service)
    {
        var list = new List<ScreenMaskEffectNode>();
        foreach (var c in service.GetChildren())
            if (c is ScreenMaskEffectNode { Replaced: false } m && IsInstanceValid(m) && !m.IsQueuedForDeletion()) list.Add(m);
        return list;
    }

    /// <summary>
    /// One mask at a time: ApplyEffect::AddEffect (applyeffect.cpp:237) keys its map by the post type, 0x12 for every mask, so
    /// a trigger that leaves a looping mask on (id 3) and adds another (id 4) loses the first at once, and the screen is clear
    /// once id 4 is removed and has faded out. The later remove of id 3 finds another effect in the slot and does nothing
    /// (FUN_1409a3f80's type test, :297).
    /// </summary>
    void OneSlot(RegionSkills service)
    {
        const string Slow = "BG/Common/ScreenMask/Eff_CameraMasking_SlowFade.xml";   // fade start 3 s (log), fade end 3 s
        if (!service.Has(Slow)) { fails.Add("no effect " + Slow); return; }
        double t = 0;
        void Step(double to) { while (t < to - 1e-9) { t += Frame; foreach (var m in Live(service)) m._Process(Frame); } }

        service.OneTime.Apply(3, true, Fade, service);
        var live = Live(service);
        if (live.Count != 1) { fails.Add($"one add, {live.Count} masks on"); return; }
        var first = live[0];
        Step(1.0);
        if (Rect(first).SelfModulate.A < 0.99f) fails.Add($"the first mask is not black at 1 s: {Rect(first).SelfModulate.A}");

        service.OneTime.Apply(4, true, Slow, service);
        live = Live(service);
        if (live.Contains(first)) fails.Add("the first mask stays on beside the second: the client keeps one mask");
        if (live.Count != 1) { fails.Add($"after the second add {live.Count} masks are on, not 1"); return; }
        var second = live[0];
        double added = t;
        if (!IsInstanceValid(first) || first.IsQueuedForDeletion() || !Rect(first).Visible || Rect(first).SelfModulate.A < 0.99f)
            fails.Add("the first mask's black goes before the second has started: the picture flashes up between them");
        Step(added + Frame);
        if (IsInstanceValid(first) && !first.IsQueuedForDeletion()) fails.Add("the first mask is still drawn once the second has started");
        Step(added + 0.5);
        float fadeIn = MathF.Log(10f * (0.5f / 3f) + 1f) / 2.397895f;   // FUN_141b6fe40 interpolator 2 at a sixth of the fade start
        if (MathF.Abs(Rect(second).SelfModulate.A - fadeIn) > 0.02f) fails.Add($"0.5 s into the second mask alpha {Rect(second).SelfModulate.A}, not {fadeIn}");

        Step(added + 4.5);   // past the fade start, held
        service.OneTime.Apply(4, false, "", service);
        Step(added + 7.7);   // the 3 s fade end and a little more
        foreach (var m in Live(service))
            if (Rect(m).Visible) fails.Add($"a mask still shows (alpha {Rect(m).SelfModulate.A}) after the last one on was removed");
        service.OneTime.Apply(3, false, "", service);
        if (Live(service).Count != 0) fails.Add($"{Live(service).Count} masks left after both removes");
    }
}
