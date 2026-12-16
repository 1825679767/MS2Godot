using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[TestFixture]
public sealed class FlashLimiterTests
{
    static EffectScreenMaskParam WhiteFlashParam() => new()
    {
        Texture = "fade_white.tga",
        BlendingMin = 0f,
        BlendingMax = 1f,
        UseFade = true,
        FadeStart = 0.05f,
        Hold = 0.10f,
        FadeEnd = 0.10f,
        FadeStartInterpolator = 0,
        FadeEndInterpolator = 0,
    };

    static EffectChaosLightParam BlinkChaosParam() => new()
    {
        Blink = true,
        BlinkBoostStart = 1,
        Layer = 1,
        Values = new ChaosLightValues { Boost = 26.09f, Exponent = 5.36f, Dimmer = 0f, R = 0.95f, G = 0.57f, B = 0.22f },
    };

    [Test]
    public void DefaultOffPassesThroughUnchanged()
    {
        var sm = new FlashLimiter.ScreenMaskLimiter();
        Assert.That(sm.Step(1f, 1f, 1f / 60f, reduceFlashing: false), Is.EqualTo(1f));
        Assert.That(sm.Step(0f, 1f, 1f / 60f, reduceFlashing: false), Is.EqualTo(0f));

        var cl = new FlashLimiter.ChaosLightLimiter();
        var raw = new ChaosLightValues { Boost = 26.09f, Exponent = 5.36f, Dimmer = 0f, R = 1f, G = 1f, B = 1f };
        Assert.That(cl.Step(raw, raw, blinking: true, 0.5, 1f / 60f, reduceFlashing: false), Is.EqualTo(raw));

        Assert.That(FlashLimiter.ClampCinematicScreenEffect("mask_white", "fadeout", 10, reduceFlashing: false, out var mv, out var act, out var val), Is.True);
        Assert.That((mv, act, val), Is.EqualTo(("mask_white", "fadeout", 10)));

        Assert.That(FlashLimiter.EffectLightDimmer(0f, 4f, 1f / 60f, reduceFlashing: false), Is.EqualTo(4f));
    }

    [Test]
    public void BrightWhiteFlashLuminanceCurveIsCappedAndRateLimited()
    {
        const float dt = 1f / 60f;
        const float bgLum = 0.15f;
        const float maskLum = 1.0f;

        static (float PeakLum, float MaxStep, List<float> Curve) Run(bool reduce)
        {
            var fx = new ScreenMaskEffect(WhiteFlashParam());
            fx.Start(0.0);
            var lim = new FlashLimiter.ScreenMaskLimiter();
            var curve = new List<float>();
            float prev = bgLum, peak = bgLum, maxStep = 0f;
            for (int frame = 1; frame <= 90; frame++)
            {
                bool alive = fx.Tick(frame * dt);
                float raw = alive ? fx.Blend : 0f;
                float b = lim.Step(raw, maskLum, dt, reduce);
                float lum = FlashLimiter.CompositeLuminance(bgLum, maskLum, b);
                curve.Add(lum);
                peak = MathF.Max(peak, lum);
                maxStep = MathF.Max(maxStep, MathF.Abs(lum - prev));
                prev = lum;
                if (!alive && (!reduce || !lim.Active)) break;
            }
            return (peak, maxStep, curve);
        }

        var before = Run(reduce: false);
        var after = Run(reduce: true);

        Assert.That(before.PeakLum, Is.GreaterThanOrEqualTo(0.99f), "unclamped flash reaches full whiteout");
        Assert.That(before.MaxStep, Is.GreaterThan(0.20f), "unclamped flash jumps sharply per frame");

        Assert.That(after.PeakLum, Is.LessThanOrEqualTo(0.46f), "clamped flash caps full-screen peak luminance");
        Assert.That(after.MaxStep, Is.LessThanOrEqualTo(0.008f), "clamped flash caps luminance delta per 60fps frame (<= 0.45/s)");
        Assert.That(after.Curve[^1], Is.EqualTo(bgLum).Within(0.002f), "clamped flash decays smoothly back to scene luminance");
    }

    [Test]
    public void ConsecutiveReplacedScreenMasksCarryOverWithoutSnapAndStayUnderWcag3FlashesPerSec()
    {
        Assert.That(FlashLimiter.MaxLuminanceDeltaPerSec, Is.LessThanOrEqualTo(0.50f), "strictly below WCAG 3 flashes/s boundary");
        const float dt = 1f / 60f;
        const float bgLum = 0.15f;
        const float maskLum = 1.0f;

        var lim = new FlashLimiter.ScreenMaskLimiter();
        float prevLum = bgLum, maxStep = 0f;
        var window = new Queue<(float Time, float Delta)>();
        float windowSum = 0f, maxWindowExcursion = 0f;

        // Spawn a fresh bright mask every 10 frames (6 Hz) for 3 seconds, handing off limiter state across replacements.
        for (int f = 1; f <= 180; f++)
        {
            if (f > 1 && f % 10 == 1)
            {
                var next = new FlashLimiter.ScreenMaskLimiter();
                next.CarryFrom(lim, maskLum);
                lim = next;
            }
            float raw = (f % 10) is >= 1 and <= 5 ? 1f : 0f;
            float b = lim.Step(raw, maskLum, dt, reduceFlashing: true);
            float lum = FlashLimiter.CompositeLuminance(bgLum, maskLum, b);
            float d = MathF.Abs(lum - prevLum);
            maxStep = MathF.Max(maxStep, d);
            prevLum = lum;

            float t = f * dt;
            window.Enqueue((t, d));
            windowSum += d;
            while (window.Count > 0 && t - window.Peek().Time > 1.0f) windowSum -= window.Dequeue().Delta;
            maxWindowExcursion = MathF.Max(maxWindowExcursion, windowSum);
        }

        Assert.That(maxStep, Is.LessThanOrEqualTo(0.008f), "replaced consecutive masks must never hard-cut to 0 in 1 frame");
        // WCAG 2.3.1 general flash = opposing 0.10 luminance pair (0.20 excursion); 3 flashes/s = 0.60/s
        Assert.That(maxWindowExcursion, Is.LessThan(0.50f), "cumulative 1s luminance excursion stays strictly below 3 general flashes/s");
    }

    [Test]
    public void CarryFromResetsBlendOnDarkToBrightAndBrightToDarkWhileKeepingDebt()
    {
        const float dt = 1f / 60f;

        // Build up some excursion debt on a bright mask first
        var bright = new FlashLimiter.ScreenMaskLimiter();
        for (int f = 0; f < 30; f++) bright.Step(1f, 1.0f, dt, reduceFlashing: true);
        Assert.That(bright.Current, Is.GreaterThan(0.15f));
        float debtBefore = bright.ExcursionDebt;
        Assert.That(debtBefore, Is.GreaterThan(0.05f));

        // Bright -> Dark: resets blend to 0 (no inverted black pop) while preserving excursion debt
        var brightToDark = new FlashLimiter.ScreenMaskLimiter();
        brightToDark.CarryFrom(bright, nextMaskLuminance: 0.0f);
        Assert.That(brightToDark.Current, Is.EqualTo(0f), "bright->dark must not apply bright blend to dark mask");
        Assert.That(brightToDark.ExcursionDebt, Is.EqualTo(debtBefore).Within(1e-5f), "bright->dark preserves excursion debt");

        // Dark (blend=1.0, active, holding debt) -> Bright: resets blend to 0 (no +0.10 white frame-0 pop) while preserving debt
        brightToDark.Step(1f, 0.0f, dt, reduceFlashing: true);
        Assert.That(brightToDark.Current, Is.EqualTo(1f));
        var darkToBright = new FlashLimiter.ScreenMaskLimiter();
        darkToBright.CarryFrom(brightToDark, nextMaskLuminance: 1.0f);
        Assert.That(darkToBright.Current, Is.EqualTo(0f), "dark->bright must reset blend to 0 instead of popping white");
        Assert.That(darkToBright.ExcursionDebt, Is.EqualTo(debtBefore).Within(1e-5f), "dark->bright preserves excursion debt");
    }

    [Test]
    public void SustainedRepeatedFlashesBindExcursionDebtAndThrottleRisingRate()
    {
        const float dt = 1f / 60f;
        var lim = new FlashLimiter.ScreenMaskLimiter();
        float firstRiseStep = 0f, throttledRiseStep = float.MaxValue;

        // Oscillate bright mask 1 -> 0 -> 1 repeatedly for 4 seconds so excursionDebt saturates FlashBudgetCap
        for (int f = 1; f <= 240; f++)
        {
            float raw = (f % 20) is >= 1 and <= 10 ? 1f : 0f;
            float before = lim.Current;
            float after = lim.Step(raw, 1.0f, dt, reduceFlashing: true);
            float rise = after - before;
            if (f == 1) firstRiseStep = rise;
            if (f >= 140 && raw > 0.5f && after < FlashLimiter.MaxBrightMaskAlpha - 1e-4f && rise > 0f)
                throttledRiseStep = MathF.Min(throttledRiseStep, rise);
        }

        // Initially rises at MaxLuminanceDeltaPerSec (0.45/60 = 0.0075/frame); once debt binds, throttles to FlashBudgetDecayPerSec (0.25/60 = 0.00417/frame)
        Assert.That(firstRiseStep, Is.EqualTo(FlashLimiter.MaxLuminanceDeltaPerSec * dt).Within(1e-4f));
        Assert.That(throttledRiseStep, Is.LessThan(firstRiseStep * 0.65f), "excursionDebt binds and throttles sustained rising flashes");
        Assert.That(throttledRiseStep, Is.EqualTo(FlashLimiter.FlashBudgetDecayPerSec * dt).Within(5e-4f));
        Assert.That(lim.ExcursionDebt, Is.GreaterThan(FlashLimiter.FlashBudgetCap * 0.9f));

        // Verify downward decay is never blocked even while debt is at cap
        for (int f = 0; f < 60; f++) lim.Step(0f, 1.0f, dt, reduceFlashing: true);
        Assert.That(lim.Current, Is.EqualTo(0f).Within(1e-4f), "downward fade to 0 is never blocked by debt");
    }

    [Test]
    public void DarkFadeMaskIsPreservedWhenReduceFlashingIsOn()
    {
        var lim = new FlashLimiter.ScreenMaskLimiter();
        Assert.That(FlashLimiter.IsBrightMask(0.05f), Is.False);
        Assert.That(lim.Step(1f, 0.05f, 1f / 60f, reduceFlashing: true), Is.EqualTo(1f));
        Assert.That(FlashLimiter.ClampCinematicScreenEffect("mask_black", "fadeout", 1000, reduceFlashing: true, out var mv, out _, out var val), Is.True);
        Assert.That((mv, val), Is.EqualTo(("mask_black", 1000)));
    }

    [Test]
    public void ChaosLightBlinkStrobeBecomesGentleSmoothPulseKeepingTelegraphVisible()
    {
        const float dt = 1f / 60f;
        var p = BlinkChaosParam();

        static (float MinLumAfterWarmup, float MaxStep, float MaxBoost) Run(EffectChaosLightParam param, bool reduce)
        {
            var run = new ChaosLightRun();
            run.Begin(param, 0f, 3f, false, 0.0);
            var lim = new FlashLimiter.ChaosLightLimiter();
            float prevLum = 0f, minLum = float.MaxValue, maxStep = 0f, maxBoost = 0f;
            for (int f = 1; f <= 180; f++)
            {
                double t = f * dt;
                run.Tick(t, out _);
                var v = lim.Step(run.Layer, run.Current, param.Blink, t, dt, reduce);
                float lum = FlashLimiter.Luminance(v.R, v.G, v.B);
                if (f > 1) maxStep = MathF.Max(maxStep, MathF.Abs(lum - prevLum));
                if (f >= 60) minLum = MathF.Min(minLum, lum);
                maxBoost = MathF.Max(maxBoost, v.Boost);
                prevLum = lum;
            }
            return (minLum, maxStep, maxBoost);
        }

        var before = Run(p, reduce: false);
        var after = Run(p, reduce: true);

        Assert.That(before.MinLumAfterWarmup, Is.EqualTo(0f), "original ChaosLight blink drops to 0 RGB");
        Assert.That(before.MaxStep, Is.GreaterThan(0.5f), "original ChaosLight blink strobes abruptly");
        Assert.That(before.MaxBoost, Is.EqualTo(26.09f).Within(0.01f));

        Assert.That(after.MinLumAfterWarmup, Is.GreaterThan(0.25f), "telegraph rim light remains visible throughout");
        Assert.That(after.MaxStep, Is.LessThanOrEqualTo(0.012f), "luminance change per 60fps frame stays gentle");
        Assert.That(after.MaxBoost, Is.LessThanOrEqualTo(FlashLimiter.MaxChaosBoost));
    }

    [Test]
    public void EffectLightDimmerRampsGentlyWhenEnabled()
    {
        const float dt = 1f / 60f;
        float cur = 0f;
        for (int f = 0; f < 10; f++)
        {
            float next = FlashLimiter.EffectLightDimmer(cur, 5f, dt, reduceFlashing: true);
            Assert.That(next - cur, Is.LessThanOrEqualTo(FlashLimiter.EffectLightRampPerSec * dt + 1e-5f));
            cur = next;
        }
        Assert.That(cur, Is.GreaterThan(0.2f).And.LessThanOrEqualTo(FlashLimiter.MaxEffectLightDimmer));
        for (int f = 0; f < 120; f++)
            cur = FlashLimiter.EffectLightDimmer(cur, 5f, dt, reduceFlashing: true);
        Assert.That(cur, Is.EqualTo(FlashLimiter.MaxEffectLightDimmer).Within(0.001f));
    }

    [Test]
    public void MeanMaskLuminanceDistinguishesWhiteFromBlackMasks()
    {
        byte[] white = { 255, 255, 255, 255, 250, 250, 250, 255 };
        byte[] black = { 0, 0, 0, 255, 10, 10, 10, 255 };
        Assert.That(FlashLimiter.IsBrightMask(FlashLimiter.MeanMaskLuminance(white)), Is.True);
        Assert.That(FlashLimiter.IsBrightMask(FlashLimiter.MeanMaskLuminance(black)), Is.False);
    }

    [Test]
    public void ZeroPerFrameAllocationInHotLoop()
    {
        var sm = new FlashLimiter.ScreenMaskLimiter();
        var cl = new FlashLimiter.ChaosLightLimiter();
        var v = new ChaosLightValues { Boost = 26.09f, Exponent = 5.36f, Dimmer = 0f, R = 0.95f, G = 0.57f, B = 0.22f };
        float acc = 0f;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 600; i++)
            {
                acc += sm.Step(i < 300 ? 1f : 0f, 1f, 1f / 60f, true);
                var cv = cl.Step(v, v, true, i / 60.0, 1f / 60f, true);
                acc += cv.R + FlashLimiter.EffectLightDimmer(0.5f, 3f, 1f / 60f, true);
            }
        });
        Assert.That(acc, Is.GreaterThan(0f));
        Assert.That(bytes, Is.EqualTo(0L), "flash limiters must allocate 0 bytes per frame");
    }
}

[DataFixture]
public sealed class FlashLimiterDataTests
{
    static PackSet Packs() => TestData.Packs(DataSets.Dir());

    [Test]
    [GameData]
    public void TalkCinematicSuppressesMaskWhiteFlashWhenReduceFlashingIsEnabled()
    {
        var pk = Packs();
        var src = TestData.Movies(pk);
        var tables = GameTables.Shared(pk, pk.Exists("Xml", "string/en/korflash.xml") ? "en" : "kr");

        (int Children, bool ButtonsVisible) Run(bool reduce)
        {
            var ctrl = new TalkCinematicController
            {
                Talking = true,
                TalkNpcId = 11000001,
                Content = new TalkCinematicController.TalkContent
                {
                    Script = "Flash test page.",
                    ScreenEffectMovie = "mask_white",
                    ScreenEffectAction = "fadeout",
                    ScreenEffectValue = 10,
                },
                ButtonSet = 4,
                NpcName = _ => "Test NPC",
                NpcIllust = _ => "",
                FileExists = _ => false,
                ReduceFlashing = () => reduce,
                ClientWidth = 1280,
                ClientHeight = 720,
                MovieScale = 1.43,
            };
            var (rt, p) = src.Open(ctrl.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1837; p.StageH = 1034;
            var h = new UiHost(p, ctrl, new UiModel(tables));
            Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 60 && !ctrl.IsLoaded; i++) p.Tick();
            var layer = h.Get(h.Get(h.Entity, "m_container"), "m_screenEffect");
            var script = h.Invoke(h.Get(h.Entity, "m_container"), "getChildByName", "m_script");
            var buttons = h.Get(script, "m_buttons");
            Assert.That(rt.Errors, Is.Empty);
            return ((int)Rt.ToNumber(h.Get(layer, "numChildren")), Rt.ToBoolean(h.Get(buttons, "visible")));
        }

        var before = Run(reduce: false);
        var after = Run(reduce: true);
        Assert.That(before.Children, Is.EqualTo(1), "default off keeps mask_white screen effect");
        Assert.That(after.Children, Is.EqualTo(0), "ReduceFlashing suppresses blinding mask_white flash");
        Assert.That(after.ButtonsVisible, Is.True, "dialogue buttons stay interactive when white flash is suppressed");
    }

    [Test]
    [GameData]
    public void GameDataScreenMaskAndScriptFlashCensus()
    {
        var pk = Packs();
        var masks = pk.List("Resource/Image")
            .Where(e => e.StartsWith("screenmask/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var scriptFx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in pk.List("Xml").Where(e => e.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var x in GameStrings.Parse(pk.Read("Xml", f)).Descendants("content"))
            {
                var ct = NpcScriptTable.Content.Parse(x);
                if (string.IsNullOrEmpty(ct.ScreenEffectMovie)) continue;
                string k = $"{ct.ScreenEffectMovie} {ct.ScreenEffectAction} {ct.ScreenEffectValue}";
                scriptFx[k] = scriptFx.TryGetValue(k, out int n) ? n + 1 : 1;
            }
        }
        TestContext.WriteLine($"Dataset {DataSets.Dir()}: {masks.Count} screenmask TGAs, {scriptFx.Count} distinct script screenEffect combos");
        foreach (var kv in scriptFx.OrderBy(k => k.Key)) TestContext.WriteLine($"  script fx: {kv.Key} x{kv.Value}");
        Assert.That(masks.Count, Is.GreaterThan(0), "dataset contains ScreenMask TGA textures");
        Assert.That(scriptFx.Keys.Any(k => k.StartsWith("mask_white", StringComparison.OrdinalIgnoreCase)), Is.True, "dataset contains mask_white cutscene flashes");
    }
}
