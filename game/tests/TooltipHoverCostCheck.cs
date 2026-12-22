using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Measured scene (res://tests/tooltip_hover_cost.tscn, needs the game data): a fast pointer sweep over a bag of gear, each
/// hover a compare tooltip pair, made and destroyed as a hover over a bag cell does (by the client, or by the tooltip movie
/// with --window-ui=classic). Prints, per frame of the sweep, the time in the tooltip movie's calls (the script side), the process time of the
/// frame (the calls plus the view build), the bytes allocated on the main thread and the collections, against frames of no
/// hover. Quits with 0.
/// </summary>
public partial class TooltipHoverCostCheck : Node
{
    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"tooltip hover cost: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    async System.Threading.Tasks.Task Run()
    {
        var layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("tooltip hover cost: no data"); GetTree().Quit(1); return; }
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var model = new UiModel(GameTables.Shared(assets.Packs, assets.Language));
        var rect = new Dictionary<string, object> { ["x"] = 400.0, ["y"] = 200.0, ["width"] = 40.0, ["height"] = 40.0 };

        var ids = new List<int>();
        foreach (int b in new[] { 11200001, 11300001, 11400001, 11500001, 11600001, 11700001, 11800001, 11900001, 12000001, 12100001, 13000001, 13100001 })
            for (int k = 0, n = 0; k < 40 && n < 2; k++)
                if (model.Tables.Items.Get(b + k) != null) { ids.Add(b + k); n++; }
        var items = ids.Select(id => Item.Create(model.Tables.Items, id, 4)).Where(i => i != null).ToList();
        object Data(int i)
        {
            var tip = new ItemTooltip(model, 0x80) { Localize = k => k };
            return tip.FillCompare(items[(i + 1) % items.Count], items[i]) ? tip.Data : null;
        }
        for (int i = 0; i < 600; i++)
        {
            await Frame();
            UiHost.Tooltips.Call("createTooltip", new object[] { 1, Data(0), rect });
            bool up = layer.Controller.Open.Count > 0 || layer.Items.Tips.Shown.Count > 0;
            UiHost.Tooltips.Call("destroyTooltip", new object[] { 1 });
            if (up) break;
        }
        for (int i = 0; i < 10; i++) await Frame();

        // MS2_HOVER_SHOTS=<dir>: instead of the measure, saves the screen with three gear tooltips (gear_<id>.png) and one
        // compare pair (compare_<id>_<id>.png), each shown as a hover does, at the same place (a same-camera before/after)
        if (System.Environment.GetEnvironmentVariable("MS2_HOVER_SHOTS") is { Length: > 0 } shots)
        {
            async System.Threading.Tasks.Task Shot(object data, string name)
            {
                UiHost.Tooltips.Call("createTooltip", new object[] { 50, data, rect });
                for (int i = 0; i < 8; i++) await Frame();
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng($"{shots}/{name}.png");
                UiHost.Tooltips.Call("destroyTooltip", new object[] { 50 });
                for (int i = 0; i < 4; i++) await Frame();
            }
            foreach (int i in new[] { 0, items.Count / 3, 2 * items.Count / 3 })
            {
                var tip = new ItemTooltip(model, 0x80) { Localize = k => k };
                if (tip.Fill(items[i])) await Shot(tip.Data, $"gear_{items[i].ItemId}");
            }
            // the pair Data(i) builds: items[(i + 1) % Count] against items[i]
            if (items.Count >= 2)
            {
                int c = 4 % items.Count;
                await Shot(Data(c), $"compare_{items[(c + 1) % items.Count].ItemId}_{items[c].ItemId}");
            }
            GD.Print($"tooltip hover cost: shots in {shots}");
            GetTree().Quit(0);
            return;
        }

        int nextId = 100;
        double f = 1000.0 / Stopwatch.Frequency;
        // every frame: the last frame's process time (read at the start of the next one), bytes and the call time
        async System.Threading.Tasks.Task<string> Window(string name, int rounds, int framesPerHover, bool hover)
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            for (int i = 0; i < 15; i++) await Frame();
            var pause0 = GC.GetTotalPauseDuration(); long cc0 = Ms2.Avm2.Interp.CompiledCalls, ic0 = Ms2.Avm2.Interp.InterpretedCalls; int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            var proc = new List<double>(); var wall = new List<double>(); var sync = new List<double>();
            double spent0 = As3View.SpentMs, sync0 = As3View.SyncMs, tick0 = As3View.TickMs, mouse0 = As3View.MouseMs, hit0 = As3View.HitMs, retest0 = As3View.RetestMs, lastSync = As3View.SyncMs;
            long callTicks = 0, bytes = 0; int frames = 0, hovers = 0, shown = -1;
            ulong last = Time.GetTicksUsec();
            for (int r = 0; r < rounds; r++)
                for (int i = 0; i < items.Count; i++)
                    for (int s = 0; s < framesPerHover; s++)
                    {
                        long a0 = GC.GetAllocatedBytesForCurrentThread();
                        await Frame();
                        ulong now = Time.GetTicksUsec();
                        wall.Add((now - last) / 1000.0); last = now;
                        proc.Add(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0);
                        sync.Add(As3View.SyncMs - lastSync); lastSync = As3View.SyncMs;
                        if (hover && s == 0)
                        {
                            var data = Data(i);
                            long t0 = Stopwatch.GetTimestamp();
                            if (shown >= 0) UiHost.Tooltips.Call("destroyTooltip", new object[] { shown });
                            shown = ++nextId;
                            UiHost.Tooltips.Call("createTooltip", new object[] { shown, data, rect });
                            callTicks += Stopwatch.GetTimestamp() - t0;
                            hovers++;
                        }
                        bytes += GC.GetAllocatedBytesForCurrentThread() - a0;
                        frames++;
                    }
            if (shown >= 0) UiHost.Tooltips.Call("destroyTooltip", new object[] { shown });
            proc.RemoveAt(0); wall.RemoveAt(0); sync.RemoveAt(0);
            proc.Sort(); wall.Sort(); sync.Sort();
            double viewMs = (As3View.SpentMs - spent0) / frames, syncMs = (As3View.SyncMs - sync0) / frames, tickMs = (As3View.TickMs - tick0) / frames, mouseMs = (As3View.MouseMs - mouse0) / frames, hitMs = (As3View.HitMs - hit0) / frames, retestMs = (As3View.RetestMs - retest0) / frames;
            static double Pct(List<double> l, double p) => l[Math.Min(l.Count - 1, (int)(l.Count * p))];
            return $"tooltip hover cost: {name}: frames {frames} hovers {hovers}; calls {callTicks * f / Math.Max(1, hovers):F2} ms/hover (as3 calls/hover compiled {(Ms2.Avm2.Interp.CompiledCalls - cc0) / Math.Max(1, hovers)} interpreted {(Ms2.Avm2.Interp.InterpretedCalls - ic0) / Math.Max(1, hovers)}); " +
                   $"process avg {proc.Average():F2} p50 {Pct(proc, 0.5):F2} p95 {Pct(proc, 0.95):F2} max {proc[^1]:F2} ms; " +
                   $"view {viewMs:F2} ms/frame (sync {syncMs:F2} p95 {Pct(sync, 0.95):F2} max {sync[^1]:F2}, ticks {tickMs:F2}, mouse {mouseMs:F2} = hit {hitMs:F2} + retest {retestMs:F2}); " +
                   $"frame avg {wall.Average():F2} p95 {Pct(wall, 0.95):F2} max {wall[^1]:F2} ms; " +
                   $"{bytes / frames / 1024.0:F0} KB/frame; gen0 {GC.CollectionCount(0) - g0} gen1 {GC.CollectionCount(1) - g1} gen2 {GC.CollectionCount(2) - g2}, paused {(GC.GetTotalPauseDuration() - pause0).TotalMilliseconds:F1} ms";
        }

        int rounds = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_HOVER_ROUNDS"), out var rr) ? rr : 6;
        await Window("warm", 2, 1, true);
        var lines = new List<string>
        {
            await Window("idle", rounds, 1, false),
            await Window("hover every frame", rounds, 1, true),
            await Window("hover every 3 frames", rounds, 3, true),
            await Window("idle again", rounds, 1, false),
        };
        GD.Print($"tooltip hover cost: {items.Count} gear items, compare pairs");
        foreach (var l in lines) GD.Print(l);
        GetTree().Quit(0);
    }
}
