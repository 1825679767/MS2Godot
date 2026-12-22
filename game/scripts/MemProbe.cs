using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace Ms2Godot;

/// <summary>
/// Diagnostic, off unless MS2_MEMPROBE=&lt;tsv path&gt; is set (then FrameRateClock adds it at start-up; when off nothing is
/// created). Every MS2_MEMPROBE_S seconds (default 60) it writes one row that splits the process memory into its buckets, to
/// tell which one grows over a long session:
/// <list type="bullet">
/// <item>the process: VmRSS, RssAnon, RssFile, VmSwap (/proc/self/status);</item>
/// <item>the managed heap: GC.GetGCMemoryInfo (heap size, committed, fragmented, each generation's size and fragmentation after
///   the last collection), GC.GetTotalMemory, the collection counts;</item>
/// <item>native malloc (glibc mallinfo2): arena bytes, mmapped bytes, in use, free inside the arenas;</item>
/// <item>Godot: Performance MemoryStatic, ObjectCount, ObjectResourceCount, ObjectNodeCount, ObjectOrphanNodeCount,
///   RenderVideoMemUsed / RenderTextureMemUsed / RenderBufferMemUsed, and the wrappers GodotSharp's DisposablesTracker holds.</item>
/// </list>
/// Next to it, &lt;path&gt;.caches.tsv gets, per row, the element count of every static collection in our assemblies (and of the
/// collections one object deep inside a static), found by reflection once and re-counted each row. Reading a static the first
/// time runs its type's initializer, so the first census happens one interval after start-up, not at it.
/// </summary>
public sealed partial class MemProbe : Node
{
    public static string OutPath => TestHooks.Env(Hook.MEMPROBE);
    public static bool Enabled => !string.IsNullOrEmpty(OutPath);

    ulong next, intervalMs;
    StreamWriter rows, caches;
    List<(string name, FieldInfo outer, FieldInfo inner)> sites;
    long t0;

    public MemProbe() { ProcessMode = ProcessModeEnum.Always; }

    public override void _Ready()
    {
        intervalMs = (ulong)(1000 * (double.TryParse(TestHooks.Env(Hook.MEMPROBE_S), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 60));
        rows = new StreamWriter(OutPath, false) { AutoFlush = true };
        caches = new StreamWriter(OutPath + ".caches.tsv", false) { AutoFlush = true };
        rows.WriteLine("unix\tsec\tstep\trss_mb\trss_anon_mb\trss_file_mb\tswap_mb\tgc_heap_mb\tgc_committed_mb\tgc_frag_mb\tgc_total_mb"
            + "\tg0_mb\tg1_mb\tg2_mb\tloh_mb\tpoh_mb\tg2_frag_mb\tloh_frag_mb\tgc_index\tgc_compacted\tgc0\tgc1\tgc2"
            + "\tmalloc_arena_mb\tmalloc_mmap_mb\tmalloc_used_mb\tmalloc_free_mb"
            + "\tgd_static_mb\tgd_objects\tgd_resources\tgd_nodes\tgd_orphans\tgd_video_mb\tgd_texture_mb\tgd_buffer_mb\twrappers_obj\twrappers_other");
        caches.WriteLine("unix\tsec\tsite\tcount");
        t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        next = Time.GetTicksMsec() + intervalMs;
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksMsec();
        if (now < next) return;
        next = now + intervalMs;
        long unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        double sec = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
        var sb = new StringBuilder(512);
        sb.Append(unix).Append('\t').Append(sec.ToString("F0", CultureInfo.InvariantCulture)).Append('\t').Append(StallRecorder.Step.Replace('\t', ' '));
        var status = ReadStatus();
        foreach (var k in new[] { "VmRSS:", "RssAnon:", "RssFile:", "VmSwap:" }) Mb(sb, status.TryGetValue(k, out var kb) ? kb << 10 : 0);
        var info = GcInfo();
        Mb(sb, info.HeapSizeBytes); Mb(sb, info.TotalCommittedBytes); Mb(sb, info.FragmentedBytes); Mb(sb, GC.GetTotalMemory(false));
        var gens = info.GenerationInfo;
        for (int g = 0; g < 5; g++) Mb(sb, g < gens.Length ? gens[g].SizeAfterBytes : 0);
        Mb(sb, gens.Length > 2 ? gens[2].FragmentationAfterBytes : 0); Mb(sb, gens.Length > 3 ? gens[3].FragmentationAfterBytes : 0);
        sb.Append('\t').Append(info.Index).Append('\t').Append(info.Compacted ? 1 : 0);
        for (int g = 0; g < 3; g++) sb.Append('\t').Append(GC.CollectionCount(g));
        var m = MallInfo();
        Mb(sb, m.arena); Mb(sb, m.hblkhd); Mb(sb, m.uordblks + m.hblkhd); Mb(sb, m.fordblks);
        Mb(sb, (long)Performance.GetMonitor(Performance.Monitor.MemoryStatic));
        foreach (var mon in new[] { Performance.Monitor.ObjectCount, Performance.Monitor.ObjectResourceCount, Performance.Monitor.ObjectNodeCount, Performance.Monitor.ObjectOrphanNodeCount })
            sb.Append('\t').Append((long)Performance.GetMonitor(mon));
        foreach (var mon in new[] { Performance.Monitor.RenderVideoMemUsed, Performance.Monitor.RenderTextureMemUsed, Performance.Monitor.RenderBufferMemUsed })
            Mb(sb, (long)Performance.GetMonitor(mon));
        var (wo, wx) = Wrappers();
        sb.Append('\t').Append(wo).Append('\t').Append(wx);
        rows.WriteLine(sb.ToString());
        CacheCensus(unix, sec);
    }

    public override void _ExitTree() { rows?.Dispose(); caches?.Dispose(); rows = caches = null; }

    static void Mb(StringBuilder sb, long bytes) => sb.Append('\t').Append((bytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture));

    /// <summary>The last collection of any kind. Mono (Android) knows only the parameterless form, and no generations.</summary>
    static GCMemoryInfo GcInfo()
    {
        try { return GC.GetGCMemoryInfo(GCKind.Any); }
        catch (PlatformNotSupportedException) { return GC.GetGCMemoryInfo(); }
    }

    static Dictionary<string, long> ReadStatus()
    {
        var d = new Dictionary<string, long>();
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2 && long.TryParse(p[1], out var v)) d[p[0]] = v;
            }
        }
        catch (IOException) { }
        return d;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MallInfo2 { public nint arena, ordblks, smblks, hblks, hblkhd, usmblks, fsmblks, uordblks, fordblks, keepcost; }

    [DllImport("libc", EntryPoint = "mallinfo2")] static extern MallInfo2 mallinfo2();

    static (long arena, long hblkhd, long uordblks, long fordblks) MallInfo()
    {
        if (!OperatingSystem.IsLinux()) return default;
        try { var m = mallinfo2(); return (m.arena, m.hblkhd, m.uordblks, m.fordblks); }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return default; }
    }

    /// <summary>The entry counts of GodotSharp's DisposablesTracker (every live managed wrapper of an engine object, and of the
    /// other disposables: StringName, NodePath, Variant collections), read by reflection.</summary>
    static (int, int) Wrappers()
    {
        var tracker = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        int Count(string p) => tracker?.GetProperty(p, F)?.GetValue(null) is ICollection c ? c.Count : -1;
        return (Count("GodotObjectInstances"), Count("OtherInstances"));
    }

    static bool Ours(Assembly a)
    {
        var n = a.GetName().Name ?? "";
        return n.StartsWith("Ms2", StringComparison.Ordinal) || n.StartsWith("MS2Godot", StringComparison.Ordinal)
            || n.StartsWith("Maple2", StringComparison.Ordinal) || n.StartsWith("DotRecast", StringComparison.Ordinal);
    }

    static bool MaybeCollection(Type t) => !t.IsValueType && t != typeof(string) && !t.IsArray
        && (typeof(IEnumerable).IsAssignableFrom(t) || t == typeof(object) || t.IsInterface);

    static bool OursClass(Type t) => t.IsClass && t != typeof(string) && !t.IsArray && !typeof(Delegate).IsAssignableFrom(t) && Ours(t.Assembly);

    /// <summary>Static fields that can hold a collection, and collection fields of an object of ours held by a static (a
    /// singleton's or a PerDataSet's tables).</summary>
    static List<(string, FieldInfo, FieldInfo)> FindSites()
    {
        var list = new List<(string, FieldInfo, FieldInfo)>();
        const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!Ours(a)) continue;
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = Array.FindAll(e.Types, t => t != null); }
            foreach (var t in types)
            {
                if (t.ContainsGenericParameters) continue;
                foreach (var f in t.GetFields(S))
                {
                    if (f.IsLiteral) continue;
                    string name = t.FullName + "." + f.Name;
                    if (MaybeCollection(f.FieldType)) list.Add((name, f, null));
                    else if (OursClass(f.FieldType))
                        for (var it = f.FieldType; it != null && it != typeof(object) && Ours(it.Assembly); it = it.BaseType)
                            foreach (var g in it.GetFields(I | BindingFlags.DeclaredOnly))
                                if (MaybeCollection(g.FieldType)) list.Add((name + "." + g.Name, f, g));
                }
            }
        }
        return list;
    }

    static long CountOf(object o)
    {
        switch (o)
        {
            case null: return -1;
            case ICollection c: return c.Count;
        }
        var p = o.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
        if (p != null && p.GetIndexParameters().Length == 0 && (p.PropertyType == typeof(int) || p.PropertyType == typeof(long)))
            return Convert.ToInt64(p.GetValue(o), CultureInfo.InvariantCulture);
        return -1;
    }

    void CacheCensus(long unix, double sec)
    {
        sites ??= FindSites();
        string s = sec.ToString("F0", CultureInfo.InvariantCulture);
        foreach (var (name, outer, inner) in sites)
        {
            long n;
            try
            {
                var o = outer.GetValue(null);
                if (inner != null) o = o == null ? null : inner.GetValue(o);
                n = CountOf(o);
            }
            catch (Exception) { n = -2; }   // a type initializer that throws, or a Count that does
            if (n > 0) caches.WriteLine($"{unix}\t{s}\t{name}\t{n}");
        }
    }
}
