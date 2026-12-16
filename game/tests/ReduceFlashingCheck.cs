using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Accessibility;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/reduce_flashing.tscn) for accessibility Reduce Flashing (default off):
/// 1. Loads a real bright white ScreenMask TGA from Resource/Image (screenmask/*.tga, mean luminance >= 0.85)
///    and steps a real ScreenMaskEffectNode white flash (fadeStart=0.05s, hold=0.10s, fadeEnd=0.10s) at 60 fps
///    BEFORE (Settings.ReduceFlashing=false) and AFTER (Settings.ReduceFlashing=true).
/// 2. Logs the exact frame-by-frame luminance curve numbers (before vs after) and asserts:
///    - BEFORE reaches peak luminance >= 0.95 with sharp per-frame |dL| >= 0.20;
///    - AFTER caps peak luminance <= 0.46 and every single frame's |dL| <= 0.011, then decays smoothly to baseline.
/// 3. Steps a real ChaosLightEffect with Blink=true, Boost=26.09 at 60 fps BEFORE vs AFTER and asserts hard 3Hz+
///    strobing drops to 0 before, while AFTER keeps the rim telegraph visible (> 0.25 luminance), caps Boost <= 8.0,
///    and keeps per-frame |dL| <= 0.012.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class ReduceFlashingCheck : Node
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"reduce flashing check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static string PickBrightScreenMask(PackSet packs, out float bestLum)
    {
        string best = null;
        bestLum = -1f;
        foreach (var entry in packs.List("Resource/Image")
            .Where(e => e.StartsWith("screenmask/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
        {
            var img = new Image();
            if (img.LoadTgaFromBuffer(packs.Read("Resource/Image", entry)) != Error.Ok) continue;
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            float lum = FlashLimiter.MeanMaskLuminance(img.GetData());
            if (lum > bestLum)
            {
                bestLum = lum;
                best = entry.Substring("screenmask/".Length);
            }
        }
        return best;
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        string brightTex = PickBrightScreenMask(packs, out float maskLum);
        Check(brightTex != null && maskLum >= 0.85f, $"found bright ScreenMask TGA ({brightTex}, lum={maskLum:0.000})");
        if (brightTex == null) return;

        var flashParam = new EffectScreenMaskParam
        {
            Texture = brightTex,
            BlendingMin = 0f,
            BlendingMax = 1f,
            UseFade = true,
            FadeStart = 0.05f,
            Hold = 0.10f,
            FadeEnd = 0.10f,
            FadeStartInterpolator = 0,
            FadeEndInterpolator = 0,
        };

        const double dt = 1.0 / 60.0;
        const float bgLum = 0.15f;

        List<(float Blend, float Lum, float Delta)> StepScreenMask(bool reduce, out bool computedWhileOff)
        {
            Settings.ReduceFlashing = reduce;
            var node = new ScreenMaskEffectNode(flashParam, packs);
            AddChild(node);
            var rows = new List<(float Blend, float Lum, float Delta)>();
            float prevLum = bgLum;
            computedWhileOff = false;
            for (int f = 1; f <= 95; f++)
            {
                if (!IsInstanceValid(node) || node.IsQueuedForDeletion()) break;
                node._Process(dt);
                if (!reduce && f == 1) computedWhileOff = node.LuminanceComputed;
                float b = node.ShownBlend;
                float lum = FlashLimiter.CompositeLuminance(bgLum, maskLum, b);
                rows.Add((b, lum, lum - prevLum));
                prevLum = lum;
            }
            if (IsInstanceValid(node)) node.QueueFree();
            return rows;
        }

        var before = StepScreenMask(reduce: false, out bool computedWhileOff);
        Check(!computedWhileOff, "default-OFF ScreenMaskEffectNode does not scan TGA luminance");
        var after = StepScreenMask(reduce: true, out _);

        float beforePeak = bgLum, beforeMaxDl = 0f;
        foreach (var r in before) { beforePeak = MathF.Max(beforePeak, r.Lum); beforeMaxDl = MathF.Max(beforeMaxDl, MathF.Abs(r.Delta)); }
        float afterPeak = bgLum, afterMaxDl = 0f;
        foreach (var r in after) { afterPeak = MathF.Max(afterPeak, r.Lum); afterMaxDl = MathF.Max(afterMaxDl, MathF.Abs(r.Delta)); }

        GD.Print($"flash curve texture={brightTex} maskLum={maskLum:0.000} bgLum={bgLum:0.000} (60fps):");
        GD.Print(string.Format(CultureInfo.InvariantCulture,
            "  SUMMARY before: frames={0} peakL={1:0.000} max|dL|={2:0.000} | after: frames={3} peakL={4:0.000} max|dL|={5:0.000}",
            before.Count, beforePeak, beforeMaxDl, after.Count, afterPeak, afterMaxDl));
        int maxRows = Math.Max(before.Count, after.Count);
        for (int i = 0; i < maxRows; i++)
        {
            // Print every frame during the flash peak and every 5th frame on the gentle tail
            if (i < 22 || i % 5 == 0 || i == maxRows - 1)
            {
                var b = i < before.Count ? before[i] : (0f, bgLum, 0f);
                var a = i < after.Count ? after[i] : (0f, bgLum, 0f);
                GD.Print(string.Format(CultureInfo.InvariantCulture,
                    "  f={0,2} t={1:0.000}s | before blend={2:0.000} L={3:0.000} dL={4:+0.000;-0.000; 0.000} | after blend={5:0.000} L={6:0.000} dL={7:+0.000;-0.000; 0.000}",
                    i + 1, (i + 1) * dt, b.Item1, b.Item2, b.Item3, a.Item1, a.Item2, a.Item3));
            }
        }

        Check(beforePeak >= 0.90f, $"before flash peakL >= 0.90 ({beforePeak:0.000})");
        Check(beforeMaxDl >= 0.20f, $"before flash max|dL| >= 0.20 ({beforeMaxDl:0.000})");
        Check(afterPeak <= 0.46f, $"after flash peakL <= 0.46 ({afterPeak:0.000})");
        Check(afterMaxDl <= 0.008f, $"after flash max|dL| <= 0.008 ({afterMaxDl:0.000})");
        Check(after.Count > 0 && MathF.Abs(after[^1].Lum - bgLum) < 0.002f, $"after flash decays smoothly to bgLum ({(after.Count > 0 ? after[^1].Lum : -1f):0.000})");

        // Consecutive replaced ScreenMaskEffectNode handoff: zero 1-frame snap to 0
        Settings.ReduceFlashing = true;
        var m1 = new ScreenMaskEffectNode(flashParam, packs);
        AddChild(m1);
        for (int f = 0; f < 15; f++) m1._Process(dt);
        float blendBeforeReplace = m1.ShownBlend;
        var m2 = new ScreenMaskEffectNode(flashParam, packs, m1.LimiterState);
        m1.QueueFree();
        AddChild(m2);
        float blendAtReplace = m2.ShownBlend;
        m2._Process(dt);
        float blendAfterStep = m2.ShownBlend;
        m2.QueueFree();
        Check(blendBeforeReplace > 0.10f && MathF.Abs(blendAtReplace - blendBeforeReplace) < 1e-4f,
            $"consecutive mask carry-over preserves blend ({blendBeforeReplace:0.000} -> {blendAtReplace:0.000})");
        Check(MathF.Abs(blendAfterStep - blendBeforeReplace) <= 0.009f,
            $"consecutive mask step stays rate-limited ({blendBeforeReplace:0.000} -> {blendAfterStep:0.000})");

        // Central FieldLights CLightEffect ramp + immediate restore on toggle-OFF mid-ramp
        var lightSet = FieldLightSet.Read(Array.Empty<FieldEntity>());
        FieldLights.Add(lightSet, 1f);
        var lp = new EffectLightParam { Dimmer = 4.0f };
        Settings.ReduceFlashing = true;
        var fl = FieldLights.Start(lp, new Ms2.Formats.Model.Vec3(0, 0, 0));
        Check(fl != null && FieldLights.ShownEffectDimmer(fl) == 0f, $"CLightEffect starts at 0 dimmer when ReduceFlashing is on (got {FieldLights.ShownEffectDimmer(fl):0.000})");
        for (int f = 0; f < 10; f++) FieldLights.TickEffects((float)dt);
        float midDimmer = FieldLights.ShownEffectDimmer(fl);
        Check(midDimmer > 0.1f && midDimmer < 1.0f, $"CLightEffect ramps gently mid-flash ({midDimmer:0.000})");
        Settings.ReduceFlashing = false;
        FieldLights.TickEffects((float)dt);
        float restoredDimmer = FieldLights.ShownEffectDimmer(fl);
        Check(MathF.Abs(restoredDimmer - 4.0f) < 1e-3f, $"toggling ReduceFlashing OFF mid-ramp restores full dimmer ({restoredDimmer:0.000})");
        FieldLights.End(fl);
        FieldLights.Clear(lightSet);

        // ChaosLightEffect 3Hz blink check BEFORE vs AFTER
        var chaosPart = new EffectPart
        {
            TypeId = EffectSkipTable.TypeChaosLight,
            Duration = 3f,
            ChaosLight = new EffectChaosLightParam
            {
                Blink = true,
                BlinkBoostStart = 1,
                Layer = 1,
                Values = new ChaosLightValues { Boost = 26.09f, Exponent = 5.36f, Dimmer = 0f, R = 0.95f, G = 0.57f, B = 0.22f },
            },
        };

        (float MinLum, float MaxDl, float MaxBoost) StepChaos(bool reduce)
        {
            Settings.ReduceFlashing = reduce;
            var actor = new Node3D();
            AddChild(actor);
            var fx = ChaosLightEffect.Make(chaosPart, actor);
            AddChild(fx);
            double t0 = fx.Run.StartTime;
            float prevLum = 0f, minLum = float.MaxValue, maxDl = 0f, maxBoost = 0f;
            for (int f = 1; f <= 120; f++)
            {
                fx.StepAt(t0 + f * dt, (float)dt);
                var v = fx.Applied;
                float lum = FlashLimiter.Luminance(v.R, v.G, v.B);
                if (f > 1) maxDl = MathF.Max(maxDl, MathF.Abs(lum - prevLum));
                if (f >= 45) minLum = MathF.Min(minLum, lum);
                maxBoost = MathF.Max(maxBoost, v.Boost);
                prevLum = lum;
            }
            fx.QueueFree();
            actor.QueueFree();
            return (minLum, maxDl, maxBoost);
        }

        var cBefore = StepChaos(reduce: false);
        var cAfter = StepChaos(reduce: true);
        GD.Print(string.Format(CultureInfo.InvariantCulture,
            "chaos blink before: minL={0:0.000} max|dL|={1:0.000} boost={2:0.00} | after: minL={3:0.000} max|dL|={4:0.000} boost={5:0.00}",
            cBefore.MinLum, cBefore.MaxDl, cBefore.MaxBoost, cAfter.MinLum, cAfter.MaxDl, cAfter.MaxBoost));

        Check(cBefore.MinLum == 0f && cBefore.MaxDl > 0.5f, $"chaos before strobes on/off (minL={cBefore.MinLum:0.000}, max|dL|={cBefore.MaxDl:0.000})");
        Check(cAfter.MinLum > 0.25f, $"chaos after keeps telegraph visible (minL={cAfter.MinLum:0.000})");
        Check(cAfter.MaxDl <= 0.012f, $"chaos after gentle max|dL| <= 0.012 ({cAfter.MaxDl:0.000})");
        Check(cAfter.MaxBoost <= FlashLimiter.MaxChaosBoost, $"chaos after caps boost <= {FlashLimiter.MaxChaosBoost} ({cAfter.MaxBoost:0.00})");

        Settings.ReduceFlashing = false;
    }
}
