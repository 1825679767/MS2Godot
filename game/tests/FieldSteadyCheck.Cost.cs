using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// field_steady's --cost 1: what the sampled frames cost, for a comparison of two builds on the same field and server npcs
/// (run with --fixed-fps 60 --disable-vsync, so both draw the same frames). Prints the median and 95th percentile of the
/// frame's wall time, the viewport's render CPU and GPU time, the median of the effects' own process time, the effects per
/// frame, their bytes per effect frame, and the draw calls.
/// </summary>
public partial class FieldSteadyCheck
{
    bool costOn;
    Rid costVp;
    long costLast, costTicks, costBytes, costInstances;
    readonly List<double> costWall = new(8192), costCpu = new(8192), costGpu = new(8192), costFx = new(8192), costDraws = new(8192);

    void StepCost(int n)
    {
        if (n > Run) return;
        long now = Stopwatch.GetTimestamp();
        if (n == 0)
        {
            costVp = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(costVp, true);
            EffectInstance.Count = true;
            EffectInstance.CountBytes = EffectInstance.CountTicks = EffectInstance.CountInstances = 0;
        }
        else if (n > 3)   // the first measured frames' times are read back a few frames late
        {
            costWall.Add((now - costLast) * 1000.0 / Stopwatch.Frequency);
            costCpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(costVp));
            costGpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(costVp));
            costFx.Add((EffectInstance.CountTicks - costTicks) * 1000.0 / Stopwatch.Frequency);
            costDraws.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
        }
        costTicks = EffectInstance.CountTicks; costBytes = EffectInstance.CountBytes; costInstances = EffectInstance.CountInstances;
        costLast = Stopwatch.GetTimestamp();
    }

    void PrintCost()
    {
        if (!costOn || costWall.Count == 0) return;
        static string P(List<double> v) { v.Sort(); return $"{v[v.Count / 2]:0.000} / {v[v.Count * 95 / 100]:0.000}"; }
        GD.Print($"field steady: cost over {costWall.Count} frames, median / p95: wall {P(costWall)} ms, render CPU {P(costCpu)} ms, GPU {P(costGpu)} ms, "
            + $"effects {P(costFx)} ms, draws {P(costDraws)}; {(double)costInstances / costWall.Count:0.0} effects per frame, {(double)costBytes / Math.Max(costInstances, 1):0.0} B per effect frame");
    }
}
