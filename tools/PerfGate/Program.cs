using System.Text.Json;
using System.Text.Json.Nodes;

// PerfGate: the perf regression gate's summary, baseline and compare (tools/perfgate/run.sh makes the session files).
//   PerfGate summarize OUT.json SESSION.json...   one run's metrics: every value per metric, over the sessions
//   PerfGate baseline OUT.json RUN.json...        a baseline with limits from one or more summarized runs
//   PerfGate baseline-add BASELINE.json PREFIX RUN...   the baseline's rows whose names start with PREFIX made anew
//                                                 from these runs (the rest kept as they are), e.g. new rows' limits
//   PerfGate compare BASELINE.json RUN.json       exit 1 when any count is past its limit (or missing), else 0
//   PerfGate images DIR                           the game build's libraries in DIR whose r2r/ image is of the same
//                                                 build (MVID): prints their count, exit 2 when any has none or another's
// Every command exits 2 on an error: a missing or bad file, a session without the inputs' fingerprint, runs whose
// inputs differ, or (compare) a run whose inputs are not the baseline's ("inputs differ, rebuild the baseline").
// A metric whose name ends in "ms" is a time: recorded and printed (median and worst against the baseline's), never a
// failure, as machine load moves it several times over (IsTime lists the other recorded-only metrics). Every other
// metric is a count (bytes, objects, nodes, collections, main-thread JIT-compiled methods): its worst value is held
// to a limit. The "gpu" session (run.sh's windowed one) adds only its render rows, gpu.<window>.* (see GpuRows).
var opt = new JsonSerializerOptions { WriteIndented = true };
if (args.Length < 3 && !(args.Length == 2 && args[0] == "images")) return Usage();
try
{
    switch (args[0])
    {
        case "summarize": Write(args[1], Summarize(args.Skip(2).Select(Load).ToList())); return 0;
        case "baseline": Write(args[1], Baseline(args.Skip(2).Select(Load).ToList())); return 0;
        case "baseline-add" when args.Length >= 4: Write(args[1], BaselineAdd(Load(args[1]), args[2], args.Skip(3).Select(Load).ToList())); return 0;
        case "compare": return Compare(Load(args[1]), Load(args[2]));
        case "images": Console.WriteLine(Images(args[1])); return 0;
        default: return Usage();
    }
}
catch (GateError e) { Console.Error.WriteLine("perfgate: " + e.Message); return 2; }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
    or FormatException or NullReferenceException or KeyNotFoundException)
{
    Console.Error.WriteLine($"perfgate: {e.GetType().Name}: {e.Message}");
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("PerfGate summarize OUT SESSION... | baseline OUT RUN... | baseline-add BASELINE PREFIX RUN... | compare BASELINE RUN | images DIR");
    return 2;
}

// The libraries the game loads precompiled (game/scripts/Precompiled.cs): every DIR/*.dll but the game's own and Godot's,
// each with an r2r/ image of the same build. The game runs a library whose image is missing or of another build under
// the JIT without failing, so its first-call costs would move every count; this names them before the sessions run.
static int Images(string dir)
{
    if (!Directory.Exists(dir)) throw new GateError($"{dir}: no game build");
    var bad = new List<string>();
    int n = 0;
    foreach (var il in Directory.GetFiles(dir, "*.dll").Order(StringComparer.Ordinal))
    {
        var name = Path.GetFileName(il);
        if (name == "MS2Godot.dll" || name.StartsWith("Godot", StringComparison.Ordinal)) continue;
        var image = Path.Combine(dir, "r2r", name);
        var a = Mvid(il);
        if (a == null) continue;
        var b = File.Exists(image) ? Mvid(image) : null;
        if (b == null) bad.Add($"{name} (no image)");
        else if (a != b) bad.Add($"{name} (image of another build)");
        else n++;
    }
    if (bad.Count > 0)
        throw new GateError($"{bad.Count} of the libraries in {dir} would run under the JIT: {string.Join(", ", bad)}; delete those files and their r2r/ images, then build again");
    if (n == 0) throw new GateError($"{dir}: no precompiled library");
    return n;
}

static Guid? Mvid(string path)
{
    try
    {
        using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
        if (!pe.HasMetadata) return null;
        var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        return md.GetGuid(md.GetModuleDefinition().Mvid);
    }
    catch (BadImageFormatException) { return null; }
}

static JsonObject Load(string path) => JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new GateError($"{path}: not a JSON object");

// The inputs' fingerprint (run.sh: nif.xml, Xml.m2d, the pack indexes) every one of the files must carry, the same in all.
static JsonNode Inputs(IEnumerable<(string What, JsonObject O)> files)
{
    string first = null, firstWhat = null;
    foreach (var (what, o) in files)
    {
        var s = (o["inputs"] as JsonObject)?.ToJsonString() ?? throw new GateError($"{what} has no inputs fingerprint (run tools/perfgate/run.sh)");
        if (first == null) { first = s; firstWhat = what; }
        else if (s != first) throw new GateError($"inputs differ between {firstWhat} ({first}) and {what} ({s})");
    }
    return first == null ? throw new GateError("no input files") : JsonNode.Parse(first);
}
void Write(string path, JsonNode n) => File.WriteAllText(path, n.ToJsonString(opt) + "\n");

// recorded only, never checked:
// - times;
// - the JIT methods of every thread (the tiering thread's recompiles land in a window or not);
// - an open's or idle window's bytes on every thread: the install session's background cache build lands in whichever
//   window it overlaps (inventory's first open saw 36 to 371 MB);
// - for the same reason, the collections (process-wide) of the install session's windows.
// The field load keeps its all-thread counts checked: they are the only ones it has, and their spread is in the baseline.
static bool IsTime(string name) => name.EndsWith("ms") || name.EndsWith("jit_all_methods")
    || !name.StartsWith("field.") && (name.EndsWith(".total_bytes") || name.EndsWith(".total_bytes_per_frame")
        || name.Contains(".install.") && System.Text.RegularExpressions.Regex.IsMatch(name, @"\.gc\d$"));

// one run's metrics: name -> every value (one per session, or per open)
static JsonObject Summarize(List<JsonObject> sessions)
{
    var inputs = Inputs(sessions.Select((o, i) => ($"session {i + 1}", o)));
    var m = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
    void Add(string name, JsonNode v) { if (!m.TryGetValue(name, out var l)) m[name] = l = new(); l.Add(v.GetValue<double>()); }
    void AddAll(string prefix, JsonObject o, params string[] skip)
    {
        foreach (var (k, v) in o)
            if (v is JsonValue jv && jv.TryGetValue<double>(out _) && !skip.Contains(k)) Add(prefix + "." + k, v);
    }
    int n = 0, gpuN = 0;
    string device = null;
    foreach (var s in sessions)
    {
        n++;
        string c = (string)s["case"];
        // the remotes window waits for the other players' spawn to settle (HudScene.PerfGateRemotes.cs) and starts anyway
        // at its cap: then it measured a spawn still running (a stuck bake, a preload that never drains), so none of the
        // session's remotes rows can count, in limits or not
        if (s["remotes"]?["settle"]?["capped"] is JsonValue capped && capped.GetValue<bool>())
            throw new GateError($"session {n} ({c}): the remotes window started at the settle cap, the other players' spawn never settled");
        if (c == "gpu")
        {
            gpuN++;
            device = (string)s["device"] ?? throw new GateError("the gpu session has no device");
            GpuRows(s, Add);
            continue;
        }
        AddAll("field." + c, s["field"].AsObject());
        // remotes_spawn: the other players' spawn (HudScene.PerfGateRemotes.cs), counts as the field load's; absent from
        // sessions recorded before it, as the remotes window is
        if (s["remotes_spawn"] is JsonObject rs) AddAll("remotes_spawn." + c, rs);
        // hover_first and hover: the item tooltips (HudScene.PerfGateHover.cs), absent from sessions recorded before them
        if (s["hover_first"] is JsonObject hf) AddAll("hover_first." + c, hf);
        foreach (var idleKey in new[] { "idle", "idle_3_open", "idle_live", "move", "remotes", "hover", "skill_raise", "skill_rank", "char_tab", "char_stats", "buffs", "target", "killcast" })
        {
            if (idleKey is "remotes" or "hover" or "skill_raise" or "skill_rank" or "char_tab" or "char_stats" or "buffs" or "target" or "killcast" && s[idleKey] == null) continue;
            // per case: the install session's background work (the per-install cache) still runs in its idle
            var o = s[idleKey].AsObject();
            string idle = idleKey + "." + c;
            double frames = o["frames"].GetValue<double>(), fx = o["fx_effect_frames"].GetValue<double>();
            Add(idle + ".main_bytes_per_frame", Math.Round(o["main_bytes"].GetValue<double>() / frames, 1));
            Add(idle + ".total_bytes_per_frame", Math.Round(o["total_bytes"].GetValue<double>() / frames, 1));
            // the DisposablesTracker's wrappers: left registered at the window's end, and finalized by its closing collection
            Add(idle + ".wrappers_per_frame", Math.Round(o["wrappers"].GetValue<double>() / frames, 2));
            Add(idle + ".finalized_godot_per_frame", Math.Round(o["finalized_godot"].GetValue<double>() / frames, 2));
            Add(idle + ".finalized_other_per_frame", Math.Round(o["finalized_other"].GetValue<double>() / frames, 2));
            Add(idle + ".fx_bytes_per_effect_frame", fx == 0 ? 0 : Math.Round(o["fx_bytes"].GetValue<double>() / fx, 2));
            foreach (var k in new[] { "gc0", "gc1", "gc2", "objects", "nodes", "jit_methods", "jit_all_methods", "jit_ms" }) Add(idle + "." + k, o[k]);
            Add(idle + ".frame_median_ms", o["frame_ms_median"]);   // times: their names end in ms
            Add(idle + ".frame_worst_ms", o["frame_ms_worst"]);
            if (o["frame_ms_p99"] is { } p99) Add(idle + ".frame_p99_ms", p99);   // absent in runs made before it
            Add(idle + ".fx_us_per_effect_ms", o["fx_us_per_effect"]);   // a time (its name ends in ms for the rule above)
        }
        double firstMs = 0, repeatMs = 0;
        var repeats = new Dictionary<string, int>();
        foreach (var e in s["opens"].AsArray())
        {
            var o = e.AsObject();
            bool first = (string)o["kind"] == "first";
            string d = (string)o["dialog"], prefix = $"open.{d}.{(first ? c : "repeat")}";
            int rep = first ? 0 : repeats[d] = repeats.GetValueOrDefault(d) + 1;
            // the first repeat's kept objects are their own metric: they move by hundreds (skill: -4 to 506, a field
            // balloon that falls in its window), the later repeats' are tight, so a small per-open leak fails there
            // wrappers, finalized_godot and finalized_other of an open split the same garbage by when a collection ran (in the
            // window: already gone from the end mark, so in neither; at its closing collection: finalized), so each moves by
            // hundreds between runs (a worldmap first open: finalized_other 10 or 207). Their difference does not: the
            // wrappers the open left registered after a full collection (the tracker's count after minus before the window)
            var skip = new List<string> { "wrappers", "finalized_godot", "finalized_other" };
            if (rep == 1) skip.Add("kept_objects");
            AddAll(prefix, o, skip.ToArray());
            Add(prefix + ".wrappers_kept", o["wrappers"].GetValue<double>() - o["finalized_godot"].GetValue<double>() - o["finalized_other"].GetValue<double>());
            if (rep == 1 && o["kept_objects"] is { } kept) Add($"open.{d}.repeat1.kept_objects", kept);
            if (first) firstMs += o["ms"].GetValue<double>(); else repeatMs += o["ms"].GetValue<double>();
        }
        // every dialog's open time summed, per session: one first open each is a single, noisy sample; the sum is not
        Add($"opens.{c}.sum_ms", Math.Round(firstMs, 3));
        Add("opens.repeat.sum_ms", Math.Round(repeatMs, 3));
    }
    var metrics = new JsonObject();
    foreach (var (k, l) in m) metrics[k] = new JsonArray(l.Select(x => (JsonNode)x).ToArray());
    var res = new JsonObject { ["sessions"] = n, ["gpu_sessions"] = gpuN, ["inputs"] = inputs };
    if (device != null) res["gpu_device"] = device;
    res["metrics"] = metrics;
    return res;
}

// The gpu session's render rows (HudScene.PerfGate.cs GateGpu): per window gpu.<idle|idle_3_open|idle_live|move|remotes|hover>.*
// and per dialog's first open gpu.open.<dialog>.*. Its CPU-side numbers are not taken: a windowed session's differ from
// the headless ones the other rows hold (the renderer's own objects, the window's frames).
static void GpuRows(JsonObject s, Action<string, JsonNode> add)
{
    void Rows(string prefix, JsonObject g)
    {
        foreach (var (k, v) in g)
            if (k != "frames" && v is JsonValue jv && jv.TryGetValue<double>(out _)) add(prefix + "." + k, v);
    }
    foreach (var w in new[] { "idle", "idle_3_open", "idle_live", "move", "remotes", "hover", "skill_raise", "skill_rank", "char_tab", "char_stats", "buffs", "target", "killcast" })
        if (s[w]?["gpu"] is JsonObject g) Rows("gpu." + w, g);
    foreach (var e in s["opens"].AsArray())
        if ((string)e["kind"] == "first" && e["gpu"] is JsonObject g) Rows($"gpu.open.{(string)e["dialog"]}", g);
}

// The runs' gpu device (their gpu sessions'), null when none has one; runs on two devices make no baseline.
static string GpuDevice(List<JsonObject> runFiles)
{
    var devices = runFiles.Select(r => (string)r["gpu_device"]).Where(d => d != null).Distinct().ToList();
    return devices.Count switch
    {
        0 => null,
        1 => devices[0],
        _ => throw new GateError($"the runs are on {devices.Count} gpu devices: {string.Join(", ", devices)}"),
    };
}

// A gpu device line (RenderProbe.Device: "ADAPTER (VENDOR, TYPE) DRIVER APIVERSION METHOD") without its API version.
static string DeviceSansApiVersion(string device)
{
    int i = device?.LastIndexOf(") ", StringComparison.Ordinal) ?? -1;
    if (i < 0) return device;
    var tail = device[(i + 2)..].Split(' ');
    return tail.Length == 3 ? $"{device[..(i + 2)]}{tail[0]} {tail[2]}" : device;
}

static Dictionary<string, double[]> Metrics(JsonObject run) =>
    (run["metrics"] as JsonObject ?? throw new GateError("a run file has no metrics"))
    .ToDictionary(kv => kv.Key, kv => kv.Value.AsArray().Select(x => x.GetValue<double>()).ToArray());

static double Median(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2; }

// The slack a count gets over the worst value the baseline runs saw: the spread they showed plus a floor per kind, so
// a limit is never closer to the max than its floor. tools/perfgate/README.md has the run-to-run noise the floors come from.
static bool IsWrapperCount(string name) => name.EndsWith("wrappers_per_frame") || name.Contains("finalized_") && name.EndsWith("_per_frame") || name.EndsWith(".wrappers_kept");

static (double Rel, double Abs) CountTolerance(string name) =>
    name.EndsWith("bytes_per_frame") ? (0.05, 8192)   // the idle windows: ±10 KB a frame run to run
    : name.EndsWith("wrappers_per_frame") || name.Contains("finalized_") && name.EndsWith("_per_frame") ? (0.05, 0.1)   // wrappers a frame: one more a frame on top of the rest must fail (a leak per call is that size)
    : name.EndsWith(".wrappers_kept") ? (0.05, 16)   // an open's
    : name.EndsWith("bytes") ? (0.02, 16384)
    : name.EndsWith("bytes_per_effect_frame") ? (0.05, 8)
    // a repeat's kept objects (after the first repeat, its own metric): a leak of a few dozen per open fails
    : name.EndsWith(".repeat.kept_objects") ? (0.03, 16)
    : name.EndsWith("kept_objects") ? (0.03, 64)   // first opens and the first repeat: options moves by ~100 between runs
    // the other players' spawn: the wrappers it left registered, a one-shot count as its objects are (15,799 in every run)
    : name.EndsWith(".objects") || name.EndsWith(".nodes") || name.EndsWith(".wrappers") ? (0.03, 16)
    : name.EndsWith("jit_methods") ? (0.02, 8)
    : name.EndsWith(".window_arts") ? (0, 0)   // native windows whose pictures were started in the field load: one more must fail
    // the gpu session's render counts (gpu.*): a frame's draw calls, primitives and objects drawn, the video memory
    : name.EndsWith(".draw_calls") || name.EndsWith(".objects_drawn") ? (0.01, 8)   // exact in the 10 baseline runs
    : name.EndsWith(".primitives") ? (0.01, 4096)
    : name.EndsWith("_mem_mb") ? (0.02, 4)
    : name.EndsWith(".cache_parses") ? (0, 0)
    : (0, 2);   // collections

static JsonObject Baseline(List<JsonObject> runFiles)
{
    var inputs = Inputs(runFiles.Select((o, i) => ($"run {i + 1}", o)));
    var runs = runFiles.Select(Metrics).ToList();
    var outM = new JsonObject();
    foreach (var name in runs.SelectMany(r => r.Keys).Distinct().OrderBy(x => x, StringComparer.Ordinal))
    {
        var per = runs.Where(r => r.ContainsKey(name)).Select(r => r[name]).ToList();
        var all = per.SelectMany(x => x).ToArray();
        if (IsTime(name))
        {
            double med = Median(per.Select(Median)), medHi = per.Max(Median), worst = per.Max(x => x.Max());
            outM[name] = new JsonObject
            {
                ["median"] = Math.Round(med, 3), ["median_max"] = Math.Round(medHi, 3), ["worst"] = Math.Round(worst, 3),
            };
        }
        else
        {
            double lo = all.Min(), hi = all.Max();
            var (rel, abs) = CountTolerance(name);
            double slack = hi - lo + Math.Max(Math.Abs(hi) * rel, abs);   // the floor on top of the spread, never inside it
            // An install session's idle window counts a fraction of what a later session's does (0.2 to 4.4 wrappers a frame
            // from run to run, every wrapper type in the same proportion: the activity covers part of the 300 frames). Its limit
            // is the later session's worst, not the spread of that fraction.
            string twin = name.Replace(".install.", ".session.");
            if (twin != name && name.StartsWith("idle") && IsWrapperCount(name) && runs.Where(r => r.ContainsKey(twin)).SelectMany(r => r[twin]).ToArray() is { Length: > 0 } ses)
            {
                hi = Math.Max(hi, ses.Max());
                slack = Math.Max(Math.Abs(hi) * rel, abs);
            }
            outM[name] = new JsonObject { ["min"] = lo, ["max"] = hi, ["limit"] = Math.Ceiling(hi + slack) };
        }
    }
    var o = new JsonObject
    {
        ["note"] = "tools/perfgate: limits from PerfGate baseline over the runs below; change only with a Perf-baseline: trailer",
        ["runs"] = runs.Count,
        ["inputs"] = inputs,
    };
    if (GpuDevice(runFiles) is string device) o["gpu_device"] = device;
    o["metrics"] = outM;
    return o;
}

// The baseline's PREFIX rows from these runs (their own inputs must be the baseline's); every other row stays as it is,
// so new rows get limits without moving the old ones. "added" records the prefix and its run count.
static JsonObject BaselineAdd(JsonObject baseline, string prefix, List<JsonObject> runFiles)
{
    var made = Baseline(runFiles);
    if (made["inputs"].ToJsonString() != (baseline["inputs"] as JsonObject)?.ToJsonString())
        throw new GateError($"inputs differ between the baseline ({baseline["inputs"]?.ToJsonString()}) and the runs ({made["inputs"].ToJsonString()})");
    var bm = baseline["metrics"] as JsonObject ?? throw new GateError("the baseline has no metrics");
    var rows = made["metrics"].AsObject().Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    if (rows.Count == 0) throw new GateError($"no run metric starts with {prefix}");
    foreach (var k in bm.Select(kv => kv.Key).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) bm.Remove(k);
    var sorted = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
    foreach (var (k, v) in bm) sorted[k] = v?.DeepClone();
    foreach (var (k, v) in rows) sorted[k] = v.DeepClone();
    var outM = new JsonObject();
    foreach (var (k, v) in sorted) outM[k] = v;
    var added = baseline["added"] as JsonObject ?? new JsonObject();
    added[prefix] = runFiles.Count;
    var o = new JsonObject();
    foreach (var (k, v) in baseline) if (k != "metrics" && k != "added") o[k] = v?.DeepClone();
    o["added"] = added.DeepClone();
    // gpu rows made anew are the runs' device's
    if (prefix.StartsWith("gpu.", StringComparison.Ordinal))
    {
        o.Remove("gpu_device");
        if ((string)made["gpu_device"] is string d) o["gpu_device"] = d;
    }
    o["metrics"] = outM;
    Console.WriteLine($"perfgate: {rows.Count} {prefix}* rows from {runFiles.Count} runs");
    return o;
}

static int Compare(JsonObject baseline, JsonObject runFile)
{
    string bi = (baseline["inputs"] as JsonObject)?.ToJsonString() ?? throw new GateError("the baseline has no inputs fingerprint");
    string ri = (runFile["inputs"] as JsonObject)?.ToJsonString() ?? throw new GateError("the run has no inputs fingerprint");
    if (bi != ri) throw new GateError($"inputs differ, rebuild the baseline (baseline {bi}, run {ri}; see tools/perfgate/README.md)");
    var run = Metrics(runFile);
    if (baseline["metrics"] is not JsonObject bm0) throw new GateError("the baseline has no metrics");
    // a run without the windowed gpu session (run.sh with PERFGATE_GPU=0): its gpu.* rows are noted, not failed
    // and one on another device than the baseline's (another GPU or driver draws and allocates differently); a new version
    // of the same driver (its Vulkan API version, which moves with every driver update) is still checked, with a note
    bool runGpu = runFile["gpu_sessions"] is JsonValue gs && gs.GetValue<int>() > 0;
    string bDev = (string)baseline["gpu_device"], rDev = (string)runFile["gpu_device"];
    string gpuWhy = !runGpu ? "the run has no gpu session (run.sh PERFGATE_GPU=0)"
        : bDev != null && DeviceSansApiVersion(rDev) != DeviceSansApiVersion(bDev) ? $"the run's gpu device ({rDev}) is not the baseline's ({bDev})" : null;
    int fails = 0, checkedN = 0, gpuSkipped = 0;
    var notes = new List<string>();
    if (runGpu && gpuWhy == null && bDev != null && rDev != bDev)
        notes.Add($"note: the run's gpu device ({rDev}) is the baseline's on another driver API version ({bDev}); gpu.* rows checked");
    var times = new List<string>();
    foreach (var (name, b) in bm0)
    {
        bool time = IsTime(name);
        if (b is not JsonObject || b[time ? "median" : "limit"] is not JsonValue)
            throw new GateError($"baseline entry {name} has no {(time ? "median" : "limit")}");
        if (gpuWhy != null && name.StartsWith("gpu.", StringComparison.Ordinal)) { gpuSkipped++; continue; }
        if (!run.TryGetValue(name, out var v) || v.Length == 0)
        {
            if (time) notes.Add($"note {name}: missing from the run");
            else { Console.WriteLine($"FAIL {name}: missing from the run"); fails++; checkedN++; }
            continue;
        }
        if (time)
        {
            double med = Median(v), worst = v.Max(), bm = b["median"].GetValue<double>();
            times.Add($"time {name}: median {med:0.###} (baseline {bm:0.###}, x{(bm > 0 ? med / bm : 0):0.00}), worst {worst:0.###} (baseline {b["worst"]})");
        }
        else
        {
            checkedN++;
            double worst = v.Max(), lim = b["limit"].GetValue<double>(), bmax = b["max"].GetValue<double>();
            if (worst > lim) { Console.WriteLine($"FAIL {name}: {worst:0.##} > limit {lim:0.##} (baseline max {bmax:0.##})"); fails++; }
            else if (bmax > 0 && worst < b["min"].GetValue<double>() * 0.9 - CountTolerance(name).Abs)
                notes.Add($"note {name}: {worst:0.##}, baseline {b["min"]}..{bmax:0.##} (lower: a baseline update may be due)");
        }
    }
    foreach (var name in run.Keys.Where(k => !bm0.ContainsKey(k)).OrderBy(x => x, StringComparer.Ordinal))
    {
        // the tables parsed and written on first use: run.sh runs the setup step first, which builds them all, so the limit
        // is 0 in every window whatever the baseline holds
        if (name.EndsWith(".cache_parses"))
        {
            checkedN++;
            if (run[name].Max() > 0) { Console.WriteLine($"FAIL {name}: {run[name].Max():0} tables parsed on first use, limit 0 (the session's log names them)"); fails++; }
            continue;
        }
        notes.Add($"note {name}: not in the baseline");
    }
    if (gpuSkipped > 0) notes.Add($"note: {gpuWhy}, {gpuSkipped} gpu.* rows not checked");
    foreach (var n in notes) Console.WriteLine(n);
    if (Environment.GetEnvironmentVariable("PERFGATE_TIMES") == "1") foreach (var t in times) Console.WriteLine(t);
    else Console.WriteLine($"perfgate: {times.Count} metrics recorded only, not checked (times and the rest IsTime lists; PERFGATE_TIMES=1 prints them)");
    Console.WriteLine(fails == 0 ? $"perfgate: OK, {checkedN} count metrics within their limits" : $"perfgate: FAIL, {fails} of {checkedN} count metrics past their limits");
    return fails == 0 ? 0 : 1;
}

sealed class GateError(string message) : Exception(message);
