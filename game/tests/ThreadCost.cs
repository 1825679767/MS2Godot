using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// What a run of frames costs by thread (Linux): the CPU time of the main thread, the render thread and all others from the
/// scheduler own counters (/proc/self/task/N/schedstat, nanoseconds on a core), which a wait, a full machine or a frame cap
/// does not change as it changes a wall time; the GPU time of the measured viewport and the managed bytes beside it.
/// </summary>
sealed class ThreadCost
{
    static int renderTid;
    [DllImport("libc")] static extern int gettid();

    /// <summary>Asks the render thread for its id (it is known some frames later; 0 when the renderer runs on the main thread).</summary>
    public static void FindRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(() => renderTid = gettid()));

    readonly Dictionary<int, long> at = new();
    long bytes0, started;
    int frames;
    double gpu;
    int gpuReads;
    readonly List<double> walls = new();
    long lastFrame;

    static Dictionary<int, long> Read(Dictionary<int, long> to)
    {
        to.Clear();
        foreach (var d in Directory.EnumerateDirectories("/proc/self/task"))
        {
            try
            {
                string s = File.ReadAllText(d + "/schedstat");
                to[int.Parse(Path.GetFileName(d), CultureInfo.InvariantCulture)] = long.Parse(s.AsSpan(0, s.IndexOf((char)32)), CultureInfo.InvariantCulture);
            }
            catch (IOException) { }   // a thread that ended meanwhile
        }
        return to;
    }

    public void Begin()
    {
        frames = gpuReads = 0; gpu = 0; walls.Clear();
        Read(at);
        bytes0 = GC.GetAllocatedBytesForCurrentThread();
        started = lastFrame = Stopwatch.GetTimestamp();
    }

    /// <summary>Once a frame.</summary>
    public void Frame(Rid viewport)
    {
        frames++;
        long now = Stopwatch.GetTimestamp();
        walls.Add((now - lastFrame) * 1000.0 / Stopwatch.Frequency);
        lastFrame = now;
        // the read waits for the render thread, and one in many frames in a row writes a warning with its stack: now and then only
        if (frames % 32 != 1) return;
        gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        gpuReads++;
    }

    public double Elapsed => Stopwatch.GetElapsedTime(started).TotalSeconds;
    public int Frames => frames;
    public double MainMs, RenderMs, OtherMs, GpuMs, WallMs, Bytes, MainTotal, OtherTotal, WorstWall;

    public ThreadCost End()
    {
        var end = Read(new Dictionary<int, long>());
        long b = GC.GetAllocatedBytesForCurrentThread() - bytes0;
        double main = 0, render = 0, other = 0;
        foreach (var (tid, ns) in end)
        {
            double ms = (ns - at.GetValueOrDefault(tid)) / 1e6;
            if (tid == System.Environment.ProcessId) main += ms;
            else if (tid == renderTid) render += ms;
            else other += ms;
        }
        int n = Math.Max(1, frames);
        MainTotal = main; OtherTotal = other;
        MainMs = main / n; RenderMs = render / n; OtherMs = other / n; GpuMs = gpu / Math.Max(1, gpuReads); Bytes = (double)b / n;
        walls.Sort();
        WallMs = walls.Count > 0 ? walls[walls.Count / 2] : 0;
        WorstWall = walls.Count > 0 ? walls[^1] : 0;
        return this;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"main {MainMs:F3} render {RenderMs:F3} other {OtherMs:F3} gpu {GpuMs:F3} ms/frame, wall median {WallMs:F2}, {Bytes:F0} B/frame, {frames} frames");

    public static string Memory()
    {
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        static double M(Performance.Monitor m) => Performance.GetMonitor(m) / 1048576.0;
        return string.Create(CultureInfo.InvariantCulture,
            $"textures {M(Performance.Monitor.RenderTextureMemUsed):F1} buffers {M(Performance.Monitor.RenderBufferMemUsed):F1} native {M(Performance.Monitor.MemoryStatic):F1} managed {GC.GetTotalMemory(true) / 1048576.0:F1} MB, " +
            $"objects {Performance.GetMonitor(Performance.Monitor.ObjectCount):F0} nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0}");
    }
}
