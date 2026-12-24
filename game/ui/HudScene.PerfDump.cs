using System.Diagnostics.Tracing;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// MS2_PERF_GATE_DUMP=1 (a diagnostic, not part of the gate's counts; it adds work outside the marks, so not for a baseline
/// run): what a window's counts are made of. Each idle, live, move and remotes window gets a "dump" object (an object, so
/// PerfGate's metrics skip it), each dialog's open one with the first part only:
/// - jit: the methods the main thread JIT-compiled inside the window, by name (the runtime's MethodJittingStarted events,
///   IL stubs included, which is what <see cref="System.Runtime.JitInfo.GetCompiledMethodCount"/> counts);
/// - nodes: the tree's nodes by class (and C# type) that grew between the window's start and its end read;
/// - orphans: the nodes outside the tree at the end read, by class and name, and the object, resource and orphan monitors at
///   both reads (objects = nodes + resources + other objects).
/// The JIT events arrive on the runtime's dispatch thread with a delay, so the file is completed at the session's end.
/// </summary>
public partial class HudScene
{
    static readonly bool GateDumpOn = TestHooks.Env(Hook.PERF_GATE_DUMP) == "1";
    static GateJitListener gateJit;
    Dictionary<string, int> gateDumpNodes;
    double gateDumpRes, gateDumpOrphans;
    DateTime gateDumpFrom;
    long[] gateDumpBakes;
    List<(string Name, DateTime From, DateTime To, JsonObject Dump)> gateDumps;   // made by the first dump: no list compiled without one

    [DllImport("libc", EntryPoint = "gettid")] static extern int GateTid();

    /// <summary>Starts the JIT listener (at the session's start, so its own first compiles are outside every window).</summary>
    static void GateDumpInit()
    {
        if (!GateDumpOn || gateJit != null) return;
        gateJit = new GateJitListener(GateTid());
    }

    void GateDumpStart()
    {
        if (!GateDumpOn) return;
        gateDumpNodes = GateNodeCensus(GetTree().Root);
        gateDumpRes = Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
        gateDumpOrphans = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        gateDumpBakes = GateBakeCounters();
        gateDumpFrom = DateTime.UtcNow;
    }

    /// <summary>The other players' pose bake counters (swaps on and off the bake, swap tries that waited, items converted):
    /// a swap inside a window adds and frees body nodes there.</summary>
    static long[] GateBakeCounters() => new long[]
    {
        Net.RemoteBakes.SwapsIn, Net.RemoteBakes.SwapsOut, Net.RemoteBakes.Retries, Net.RemoteBakes.ItemsConverted,
        Net.RemoteBakes.ItemsWaited, Net.RemoteBakes.BodiesBaked,
    };

    /// <summary>A dialog's open gets the JIT names only.</summary>
    void GateDumpOpen() { if (GateDumpOn) gateDumpFrom = DateTime.UtcNow; }

    void GateDumpOpened(JsonObject o, string dialog)
    {
        if (!GateDumpOn) return;
        var d = new JsonObject();
        o["dump"] = d;
        (gateDumps ??= new()).Add((dialog, gateDumpFrom, DateTime.UtcNow, d));
    }

    /// <summary>At the window's end mark: the time the JIT names are cut at.</summary>
    DateTime GateDumpMark() => GateDumpOn ? DateTime.UtcNow : default;

    /// <summary>After the window's closing collection, where its objects and nodes are read.</summary>
    void GateDumpEnd(JsonObject o, string name, DateTime to)
    {
        if (!GateDumpOn) return;
        var d = new JsonObject
        {
            ["resources"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectResourceCount) - gateDumpRes),
            ["orphan_nodes"] = (long)(Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount) - gateDumpOrphans),
        };
        var now = GateNodeCensus(GetTree().Root);
        var grew = new JsonObject();
        foreach (var (k, n) in now.Select(kv => (kv.Key, kv.Value - gateDumpNodes.GetValueOrDefault(kv.Key))).Where(x => x.Item2 != 0).OrderByDescending(x => Math.Abs(x.Item2)))
            grew[k] = n;
        d["nodes"] = grew;
        var orphans = new JsonObject();
        foreach (long id in Node.GetOrphanNodeIds())
            if (GodotObject.InstanceFromId((ulong)id) is Node n)
            {
                string k = $"{n.GetClass()}:{n.GetType().Name}:{n.Name}";
                orphans[k] = (orphans[k]?.GetValue<int>() ?? 0) + 1;
            }
        d["orphans"] = orphans;
        var bakes = GateBakeCounters();
        string[] bakeNames = { "swaps_in", "swaps_out", "retries", "items", "items_waited", "bodies" };
        var b = new JsonObject();
        for (int i = 0; i < bakes.Length; i++) b[bakeNames[i]] = bakes[i] - gateDumpBakes[i];
        d["bakes"] = b;
        o["dump"] = d;
        (gateDumps ??= new()).Add((name, gateDumpFrom, to, d));
    }

    /// <summary>At the session's end, before the result is written: each window's JIT names (the events are in by then).</summary>
    void GateDumpFinish()
    {
        if (!GateDumpOn || gateJit == null) return;
        System.Threading.Thread.Sleep(2000);   // the dispatch thread's delay
        var all = gateJit.Take();
        if (gateDumps != null) foreach (var (name, from, to, d) in gateDumps)
        {
            var jit = new JsonArray();
            foreach (var (at, m) in all) if (at >= from && at <= to) jit.Add(m);
            d["jit"] = jit;
            d["jit_count"] = jit.Count;
        }
    }

    static Dictionary<string, int> GateNodeCensus(Node root)
    {
        var r = new Dictionary<string, int>();
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            string k = n.GetType() == typeof(Node) || n.GetType().Namespace == "Godot" ? n.GetClass() : $"{n.GetClass()}:{n.GetType().Name}";
            r[k] = r.GetValueOrDefault(k) + 1;
            // an effect's own key too: where it hangs (its parent) and its first part's name
            if (n is Net.EffectInstance fx)
            {
                string first = fx.GetChildCount() > 0 && fx.GetChild(0).GetChildCount() > 0 ? fx.GetChild(0).GetChild(0).Name : fx.GetChildCount() > 0 ? fx.GetChild(0).Name : "-";
                string fk = $"effect@{fx.GetParent()?.Name}/{first}";
                r[fk] = r.GetValueOrDefault(fk) + 1;
            }
            else if (n is MultiMeshInstance3D mm && mm.GetParent() is { } mp)
            {
                string fk = $"multimesh@{mp.GetParent()?.GetParent()?.Name}/{mp.Name}/{mm.Name}";
                r[fk] = r.GetValueOrDefault(fk) + 1;
            }
            for (int i = 0, c = n.GetChildCount(true); i < c; i++) stack.Push(n.GetChild(i, true));
        }
        return r;
    }

    /// <summary>The runtime's MethodJittingStarted events of one thread (the main one), with their times.</summary>
    sealed class GateJitListener : EventListener
    {
        readonly long tid;
        readonly List<(DateTime, string)> got = new();
        readonly object gate = new();
        public GateJitListener(int tid) { this.tid = tid; }

        protected override void OnEventSourceCreated(EventSource src)
        {
            if (src.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(src, EventLevel.Verbose, (EventKeywords)0x10);   // JitKeyword
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName == null || !e.EventName.StartsWith("MethodJittingStarted", StringComparison.Ordinal) || e.OSThreadId != tid) return;
            string ns = "", name = "", sig = "";
            for (int i = 0; i < e.PayloadNames.Count; i++)
            {
                if (e.PayloadNames[i] == "MethodNamespace") ns = e.Payload[i]?.ToString();
                else if (e.PayloadNames[i] == "MethodName") name = e.Payload[i]?.ToString();
                else if (e.PayloadNames[i] == "MethodSignature") sig = e.Payload[i]?.ToString();
            }
            lock (gate) got.Add((e.TimeStamp.ToUniversalTime(), $"{ns}::{name} {sig}"));
        }

        public List<(DateTime, string)> Take() { lock (gate) return new(got); }
    }
}
