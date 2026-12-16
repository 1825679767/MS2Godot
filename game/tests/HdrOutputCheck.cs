using System;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Vulkan render check (res://tests/hdr_output.tscn, on a display):
/// 1. SDR fallback when the display reports no HDR (e.g. X11): requesting HDR keeps HdrOutput.Active false, MaxLinear 1, UseHdr2D false.
/// 2. SDR pixel diff = 0 when HDR is off (default path vs explicit 1.0 SDR path, plus optional --save-sdr / --compare-sdr).
/// 3. HDR RGBA16F linear luminance readout on a bright scene + 2D UI (paper-white 3D midtones &amp; UI unchanged, Flash ColorMap not
///    washed out under UseHdr2D, bloom/highlights extending smoothly into (1.0, peak/paperWhite], and responding to peak ceiling).
/// 4. Component frame cost on/off (Ms2Bloom CPU us/frame, Viewport GPU render ms/frame, and render-thread B/frame over 200 frames).
/// Quits with 0 when all assertions pass, else 1.
/// </summary>
public partial class HdrOutputCheck : Node3D
{
    const int Warm = 100, Measure = 200;
    const long AllocCap = 1024;

    sealed partial class TimedBloom : Ms2Bloom
    {
        public long Bytes;
        public long Ticks;
        public int Calls;

        public override void _RenderCallback(int effectCallbackType, RenderData renderData)
        {
            long t0 = Stopwatch.GetTimestamp();
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            base._RenderCallback(effectCallbackType, renderData);
            long b = GC.GetAllocatedBytesForCurrentThread() - b0;
            long dt = Stopwatch.GetTimestamp() - t0;
            if (effectCallbackType == (int)EffectCallbackTypeEnum.PostTransparent)
            {
                Calls++;
                if (Calls > Warm) { Bytes += b; Ticks += dt; }
            }
        }
    }

    SubViewport vpSdr, vpSdrRef, vpHdr, vpHdrNoBloom, vpSdrNoBloom, vpSdrNoBloomRef;
    TimedBloom bloomSdr, bloomSdrRef, bloomHdr, bloomHdrNoBloom, bloomSdrNoBloom, bloomSdrNoBloomRef;
    SubViewport vpPerfSdr, vpPerfHdr;
    TimedBloom perfBloomSdr, perfBloomHdr;
    int stage, stageFrames, failures;
    double gpuSdrSum, gpuHdrSum;
    int gpuSamples;
    float hdrPeak5Hi, hdrPeak5Mid;
    string saveSdrPath, compareSdrPath;

    void Fail(string msg) { failures++; GD.Print("hdr check: FAIL " + msg); }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--save-sdr") saveSdrPath = args[i + 1];
            if (args[i] == "--compare-sdr") compareSdrPath = args[i + 1];
        }

        // 1. Verify fallback to SDR on a display without HDR output (X11 / SDR monitor)
        bool supported = HdrOutput.IsSupported();
        Settings.HdrOutput = true;
        HdrOutput.Apply(GetTree().Root);
        if (!supported)
        {
            if (HdrOutput.Active) Fail("fallback: HdrOutput.Active is true on unsupported display");
            if (HdrOutput.MaxLinear != 1f) Fail($"fallback: MaxLinear is {HdrOutput.MaxLinear}, want 1.0");
            if (GetTree().Root.UseHdr2D) Fail("fallback: root UseHdr2D turned on without HDR display");
            GD.Print($"hdr check: SDR fallback OK (display={DisplayServer.GetName()}, supported={supported}, active={HdrOutput.Active}, maxLinear={HdrOutput.MaxLinear:F2})");
        }
        else
        {
            GD.Print($"hdr check: HDR display detected (active={HdrOutput.Active}, maxLinear={HdrOutput.MaxLinear:F2})");
        }
        Settings.HdrOutput = false;
        HdrOutput.Apply(GetTree().Root);
        if (HdrOutput.Active || HdrOutput.MaxLinear != 1f)
            Fail($"off: Active={HdrOutput.Active}, MaxLinear={HdrOutput.MaxLinear}");

        // 2. Build SDR + HDR luminance verification SubViewports (320x240) covering all combinations of
        //    original client displayHdr bloom (ConvertOnly false/true) x HDR monitor output (off/on):
        (vpSdr, bloomSdr) = BuildScene(new Vector2I(320, 240), useHdr2D: false, hdrOverride: 0f, convertOnly: false);
        (vpSdrRef, bloomSdrRef) = BuildScene(new Vector2I(320, 240), useHdr2D: false, hdrOverride: 1f, convertOnly: false);
        (vpSdrNoBloom, bloomSdrNoBloom) = BuildScene(new Vector2I(320, 240), useHdr2D: false, hdrOverride: 0f, convertOnly: true);
        (vpSdrNoBloomRef, bloomSdrNoBloomRef) = BuildScene(new Vector2I(320, 240), useHdr2D: false, hdrOverride: 1f, convertOnly: true);
        (vpHdr, bloomHdr) = BuildScene(new Vector2I(320, 240), useHdr2D: true, hdrOverride: 5f, convertOnly: false);
        (vpHdrNoBloom, bloomHdrNoBloom) = BuildScene(new Vector2I(320, 240), useHdr2D: true, hdrOverride: 5f, convertOnly: true);

        // 3. Build 1280x720 SDR vs HDR component timing SubViewports (exact GPU + CPU component ms, independent of Xvnc)
        (vpPerfSdr, perfBloomSdr) = BuildScene(new Vector2I(1280, 720), useHdr2D: false, hdrOverride: 1f, convertOnly: false);
        (vpPerfHdr, perfBloomHdr) = BuildScene(new Vector2I(1280, 720), useHdr2D: true, hdrOverride: 5f, convertOnly: false);
        RenderingServer.ViewportSetMeasureRenderTime(vpPerfSdr.GetViewportRid(), true);
        RenderingServer.ViewportSetMeasureRenderTime(vpPerfHdr.GetViewportRid(), true);
    }

    (SubViewport, TimedBloom) BuildScene(Vector2I size, bool useHdr2D, float hdrOverride, bool convertOnly)
    {
        var vp = new SubViewport
        {
            Size = size,
            UseHdr2D = useHdr2D,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa3D = Viewport.Msaa.Disabled,
        };
        var fx = new TimedBloom
        {
            Threshold = 0.27f,
            Offset = 30f,
            BloomScale = 2f,
            GlowScale = 0.1f,
            ConvertOnly = convertOnly,
            HdrMaxLinearOverride = hdrOverride,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
        };
        vp.AddChild(new WorldEnvironment { Environment = env });
        vp.AddChild(new Camera3D
        {
            Current = true,
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = 2f,
            Position = new Vector3(0, 0, 5),
            Compositor = new Compositor { CompositorEffects = new Godot.Collections.Array<CompositorEffect> { fx } },
        });

        // Three 3D vertical bands across the top half (y > 0 in world):
        // Left: mid-grey gamma 0.5; Centre: paper-white gamma 1.0; Right: bright highlight gamma 2.0 (extends into HDR)
        AddQuad(vp, new Vector3(-0.9f, 0.5f, 0), new Vector2(0.85f, 1.0f), new Vector3(0.5f, 0.5f, 0.5f));
        AddQuad(vp, new Vector3(0.0f, 0.5f, 0), new Vector2(0.85f, 1.0f), new Vector3(1.0f, 1.0f, 1.0f));
        AddQuad(vp, new Vector3(0.9f, 0.5f, 0), new Vector2(0.85f, 1.0f), new Vector3(2.0f, 1.6f, 0.8f));

        // 2D UI layer covering the bottom half: white UI, mid-grey UI, and Flash ColorMap (+0.2 sRGB offset on 0.1 grey -> 0.3 sRGB)
        var ui = new CanvasLayer { Layer = 10 };
        int h2 = size.Y / 2, w3 = size.X / 3;
        ui.AddChild(new ColorRect { Color = Colors.White, Position = new Vector2(0, h2), Size = new Vector2(w3, size.Y - h2) });
        ui.AddChild(new ColorRect { Color = new Color(0.5f, 0.5f, 0.5f, 1f), Position = new Vector2(w3, h2), Size = new Vector2(w3, size.Y - h2) });
        var cmRect = new ColorRect { Color = new Color(0.1f, 0.1f, 0.1f, 1f), Position = new Vector2(w3 * 2, h2), Size = new Vector2(size.X - w3 * 2, size.Y - h2) };
        var cmMat = new ShaderMaterial { Shader = ColorMap.ShaderOf(0) };
        ColorMap.Set(cmMat, new ColorMap(
            new Vector4(1, 0, 0, 0), new Vector4(0, 1, 0, 0), new Vector4(0, 0, 1, 0), new Vector4(0, 0, 0, 1),
            new Vector4(0.2f, 0.2f, 0.2f, 0f)));
        cmRect.Material = cmMat;
        ui.AddChild(cmRect);
        vp.AddChild(ui);

        AddChild(vp);
        return (vp, fx);
    }

    static void AddQuad(Node parent, Vector3 pos, Vector2 size, Vector3 gammaRgb)
    {
        var sh = new Shader
        {
            Code = $"shader_type spatial;\nrender_mode unshaded;\nvoid fragment() {{ ALBEDO = vec3({gammaRgb.X:0.###}, {gammaRgb.Y:0.###}, {gammaRgb.Z:0.###}); }}\n",
        };
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size },
            Position = pos,
            MaterialOverride = new ShaderMaterial { Shader = sh },
        });
    }

    public override void _Process(double delta)
    {
        stageFrames++;
        if (stage == 0)
        {
            // Stage 0: SDR check (ms2_hdr_2d = 0)
            if (stageFrames < 8) return;
            CheckSdr();
            // Switch ms2_hdr_2d = 1 for HDR 2D verification
            HdrOutput.SetHdr2DGlobal(true);
            stage = 1;
            stageFrames = 0;
            return;
        }
        if (stage == 1)
        {
            // Stage 1: HDR 5x headroom (1000 nits / 200 nits paper white), both displayHdr ON and displayHdr OFF (ConvertOnly)
            if (stageFrames < 8) return;
            CheckHdr(5f, out hdrPeak5Mid, out hdrPeak5Hi);
            CheckHdrNoBloom(5f);
            // Lower peak ceiling to 2x (400 nits / 200 nits) and verify highlight scales down while midtone/UI stay fixed
            bloomHdr.HdrMaxLinearOverride = 2f;
            stage = 2;
            stageFrames = 0;
            return;
        }
        if (stage == 2)
        {
            // Stage 2: HDR 2x headroom
            if (stageFrames < 8) return;
            CheckHdr(2f, out float mid2, out float hi2);
            if (MathF.Abs(mid2 - hdrPeak5Mid) > 0.005f)
                Fail($"hdr peak change shifted midtone: 5x={hdrPeak5Mid:F4} vs 2x={mid2:F4}");
            if (!(hi2 > 1.3f && hi2 < 2.0f && hi2 < hdrPeak5Hi - 0.5f))
                Fail($"hdr peak 2x highlight out of range: 2x={hi2:F4} vs 5x={hdrPeak5Hi:F4}");
            HdrOutput.SetHdr2DGlobal(false);
            stage = 3;
            stageFrames = 0;
            return;
        }
        // Stage 3: Component GPU + CPU perf measurement over Measure frames after Warm frames
        if (stage == 3)
        {
            if (perfBloomSdr.Calls > Warm && perfBloomHdr.Calls > Warm && (stageFrames % 10) == 0)
            {
                gpuSdrSum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vpPerfSdr.GetViewportRid());
                gpuHdrSum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vpPerfHdr.GetViewportRid());
                gpuSamples++;
            }
            if (perfBloomSdr.Calls < Warm + Measure || perfBloomHdr.Calls < Warm + Measure)
            {
                if (stageFrames < 4 * (Warm + Measure)) return;
                Fail($"perf: too few callbacks (sdr={perfBloomSdr.Calls}, hdr={perfBloomHdr.Calls})");
            }
            else
            {
                int nSdr = perfBloomSdr.Calls - Warm, nHdr = perfBloomHdr.Calls - Warm;
                double usPerTick = 1_000_000.0 / Stopwatch.Frequency;
                double sdrCpuUs = perfBloomSdr.Ticks * usPerTick / nSdr;
                double hdrCpuUs = perfBloomHdr.Ticks * usPerTick / nHdr;
                double sdrBytes = perfBloomSdr.Bytes / (double)nSdr;
                double hdrBytes = perfBloomHdr.Bytes / (double)nHdr;
                double sdrGpuMs = gpuSamples > 0 ? gpuSdrSum / gpuSamples : 0;
                double hdrGpuMs = gpuSamples > 0 ? gpuHdrSum / gpuSamples : 0;
                GD.Print($"hdr perf (1280x720, {nSdr}/{nHdr} frames, {gpuSamples} gpu samples): " +
                         $"SDR bloom_cpu={sdrCpuUs:F1}us vp_gpu={sdrGpuMs:F3}ms alloc={sdrBytes:F0}B/f | " +
                         $"HDR bloom_cpu={hdrCpuUs:F1}us vp_gpu={hdrGpuMs:F3}ms alloc={hdrBytes:F0}B/f | " +
                         $"delta_gpu={(hdrGpuMs - sdrGpuMs):+0.000;-0.000;0.000}ms");
                if (sdrBytes >= AllocCap || hdrBytes >= AllocCap)
                    Fail($"alloc cap exceeded: sdr={sdrBytes:F0} hdr={hdrBytes:F0} cap={AllocCap}");
            }
            foreach (var b in new[] { bloomSdr, bloomSdrRef, bloomSdrNoBloom, bloomSdrNoBloomRef, bloomHdr, bloomHdrNoBloom, perfBloomSdr, perfBloomHdr }) b?.Release();
            GD.Print(failures == 0 ? "hdr check: PASS" : $"hdr check: FAIL ({failures})");
            GetTree().Quit(failures == 0 ? 0 : 1);
            SetProcess(false);
        }
    }

    float sdrMidLin;

    void CheckSdr()
    {
        using var a = vpSdr.GetTexture().GetImage();
        using var b = vpSdrRef.GetTexture().GetImage();
        int diff = MaxChannelDiff(a, b);
        var sdrMidPx = a.GetPixel(a.GetWidth() / 6, a.GetHeight() / 4);
        sdrMidLin = HdrDisplay.GammaToLinear(sdrMidPx.R);
        using var aNb = vpSdrNoBloom.GetTexture().GetImage();
        using var bNb = vpSdrNoBloomRef.GetTexture().GetImage();
        int diffNb = MaxChannelDiff(aNb, bNb);
        GD.Print($"hdr check: SDR (bloom on) max diff={diff}, SDR (bloom off) max diff={diffNb}, SDR 3D mid sRGB={sdrMidPx.R:F3} (lin={sdrMidLin:F3})");
        if (diff != 0) Fail($"SDR (bloom on) pixel diff = {diff}, expected 0");
        if (diffNb != 0) Fail($"SDR (bloom off) pixel diff = {diffNb}, expected 0");
        if (!string.IsNullOrEmpty(saveSdrPath))
        {
            a.SavePng(saveSdrPath);
            GD.Print("hdr check: saved SDR PNG to " + saveSdrPath);
        }
        if (!string.IsNullOrEmpty(compareSdrPath))
        {
            using var refImg = new Image();
            if (refImg.Load(compareSdrPath) != Error.Ok) Fail("could not load compare SDR image: " + compareSdrPath);
            else
            {
                int extDiff = MaxChannelDiff(a, refImg);
                GD.Print($"hdr check: SDR vs saved baseline max pixel diff = {extDiff}");
                if (extDiff != 0) Fail($"SDR vs baseline pixel diff = {extDiff}, expected 0");
            }
        }
    }

    void CheckHdr(float peakMul, out float midLin, out float hiLin)
    {
        using var img = vpHdr.GetTexture().GetImage();
        int w = img.GetWidth(), h = img.GetHeight();
        // Sample 3D bands (top quarter y = h/4)
        var pMid = img.GetPixel(w / 6, h / 4);
        var pWhite = img.GetPixel(w / 2, h / 4);
        var pHi = img.GetPixel(w * 5 / 6, h / 4);
        // Sample 2D UI bands (bottom quarter y = 3h/4)
        var uiWhite = img.GetPixel(w / 6, h * 3 / 4);
        var uiMid = img.GetPixel(w / 2, h * 3 / 4);
        var uiCm = img.GetPixel(w * 5 / 6, h * 3 / 4);
        midLin = pMid.R;
        hiLin = pHi.R;
        GD.Print($"hdr readout ({peakMul:F1}x, fmt={img.GetFormat()}): " +
                 $"3D mid=({pMid.R:F3},{pMid.G:F3},{pMid.B:F3}) white=({pWhite.R:F3},{pWhite.G:F3},{pWhite.B:F3}) hi=({pHi.R:F3},{pHi.G:F3},{pHi.B:F3}) | " +
                 $"UI white=({uiWhite.R:F3},{uiWhite.G:F3},{uiWhite.B:F3}) mid=({uiMid.R:F3},{uiMid.G:F3},{uiMid.B:F3}) colorMap=({uiCm.R:F3},{uiCm.G:F3},{uiCm.B:F3})");

        var fmt = img.GetFormat();
        if (fmt != Image.Format.Rgbh && fmt != Image.Format.Rgbah) Fail($"HDR viewport format is {fmt}, expected Rgbh or Rgbah");
        // 3D mid-grey (with Ms2Bloom's ambient bloom) must match SDR at paper white identically (below 1.0)
        if (MathF.Abs(pMid.R - sdrMidLin) > 0.01f) Fail($"3D midtone {pMid.R:F3} drifted from paper-white SDR {sdrMidLin:F3}");
        // UI white must be exact paper white 1.0 (not clipped, not washed out, not lifted above 1.0)
        if (MathF.Abs(uiWhite.R - 1f) > 0.01f || MathF.Abs(uiWhite.G - 1f) > 0.01f || MathF.Abs(uiWhite.B - 1f) > 0.01f)
            Fail($"UI white is ({uiWhite.R:F3},{uiWhite.G:F3},{uiWhite.B:F3}), expected (1,1,1)");
        // UI mid-grey must be linear(0.5) = 0.214
        float expectUiMid = HdrDisplay.GammaToLinear(0.5f);
        if (MathF.Abs(uiMid.R - expectUiMid) > 0.015f)
            Fail($"UI mid-grey is {uiMid.R:F3}, expected {expectUiMid:F3}");
        // Flash ColorMap (+0.2 sRGB offset on 0.1 sRGB -> 0.3 sRGB -> linear 0.073; without ms2_hdr_2d fix it washes out to ~0.21)
        float expectCm = HdrDisplay.GammaToLinear(0.3f);
        if (MathF.Abs(uiCm.R - expectCm) > 0.015f)
            Fail($"UI ColorMap is {uiCm.R:F3}, expected {expectCm:F3} (washed out in HDR 2D?)");
        // Bright 3D highlight + bloom must extend above paper white 1.0 and stay bounded by peakMul
        float minHi = peakMul > 3f ? 2.5f : 1.3f;
        if (!(pHi.R > minHi && pHi.R <= peakMul + 0.01f))
            Fail($"3D bright highlight R={pHi.R:F3} not in ({minHi:F1}, {peakMul:F1}]");
    }

    /// <summary>Combination check: original client displayHdr OFF (ConvertOnly=true, no bloom) + HDR monitor output ON.</summary>
    void CheckHdrNoBloom(float peakMul)
    {
        using var img = vpHdrNoBloom.GetTexture().GetImage();
        int w = img.GetWidth(), h = img.GetHeight();
        var pMid = img.GetPixel(w / 6, h / 4);
        var pWhite = img.GetPixel(w / 2, h / 4);
        var pHi = img.GetPixel(w * 5 / 6, h / 4);
        var uiWhite = img.GetPixel(w / 6, h * 3 / 4);
        var uiCm = img.GetPixel(w * 5 / 6, h * 3 / 4);
        GD.Print($"hdr readout no-bloom ({peakMul:F1}x, fmt={img.GetFormat()}): " +
                 $"3D mid=({pMid.R:F3},{pMid.G:F3},{pMid.B:F3}) white=({pWhite.R:F3},{pWhite.G:F3},{pWhite.B:F3}) hi=({pHi.R:F3},{pHi.G:F3},{pHi.B:F3}) | " +
                 $"UI white=({uiWhite.R:F3},{uiWhite.G:F3},{uiWhite.B:F3}) colorMap=({uiCm.R:F3},{uiCm.G:F3},{uiCm.B:F3})");
        float expectMid = HdrDisplay.GammaToLinear(0.5f);
        if (MathF.Abs(pMid.R - expectMid) > 0.015f) Fail($"no-bloom HDR 3D mid={pMid.R:F3}, expected {expectMid:F3}");
        if (MathF.Abs(pWhite.R - 1f) > 0.015f) Fail($"no-bloom HDR 3D white={pWhite.R:F3}, expected 1.000");
        if (!(pHi.R > 2.5f && pHi.R <= peakMul + 0.01f)) Fail($"no-bloom HDR 3D hi R={pHi.R:F3} not in (2.5, {peakMul:F1}]");
        if (MathF.Abs(uiWhite.R - 1f) > 0.01f) Fail($"no-bloom HDR UI white={uiWhite.R:F3}, expected 1.000");
        float expectCm = HdrDisplay.GammaToLinear(0.3f);
        if (MathF.Abs(uiCm.R - expectCm) > 0.015f) Fail($"no-bloom HDR UI ColorMap={uiCm.R:F3}, expected {expectCm:F3}");
    }

    static int MaxChannelDiff(Image a, Image b)
    {
        if (a.GetWidth() != b.GetWidth() || a.GetHeight() != b.GetHeight()) return 255;
        var da = a.GetData();
        var db = b.GetData();
        if (da.Length != db.Length) return 255;
        int max = 0;
        for (int i = 0; i < da.Length; i++)
        {
            int d = Math.Abs(da[i] - db[i]);
            if (d > max) max = d;
        }
        return max;
    }
}
