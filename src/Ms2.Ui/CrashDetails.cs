using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Ms2.Ui.DebugInfo;

namespace Ms2.Ui;

/// <summary>
/// Port extension, for the crash report: what the system knows about how a run ended, added to its kept log
/// (<see cref="CrashMarker.LastCrashLogName"/>) by the next start. A run that dies has no time to write it itself: most ends
/// leave nothing in the engine's log. Read are the runtime's last words (<see cref="RuntimeStderr"/>), the record a release
/// engine writes of a crash in native code (engine patch 0051), on Linux systemd's
/// crash record and the kernel's log, on Windows the event log.
/// <para>It stays on the machine. Those sources also hold the command line, the user, the computer's name and other programs, so
/// nothing is copied whole: a line gets in only when it has a known form, and with its paths cut to their last name.</para>
/// </summary>
public static class CrashDetails
{
    /// <summary>The run that ended, and what this start knows.</summary>
    public sealed class Input
    {
        public int Pid;
        /// <summary>When the run started (UTC); the minimum value when its marker could not be read.</summary>
        public DateTime Started = DateTime.MinValue;
        /// <summary>When this start reads (UTC).</summary>
        public DateTime Now = DateTime.UtcNow;
        /// <summary>When the computer was started (UTC), or null.</summary>
        public DateTime? Booted;
        /// <summary>The game's program file, without its folder.</summary>
        public string Program = "";
        /// <summary>The kept log, and the text of the run's standard error (null: it went elsewhere).</summary>
        public string Log = "", Stderr;
        /// <summary>The engine's own record of the crash (<see cref="EngineRecordPath"/>), or null: another kind of end, or an engine without patch 0051.</summary>
        public string Record;
        /// <summary>This start's lines on the build, the engine and the GPU.</summary>
        public IReadOnlyList<string> Build = Array.Empty<string>();
        public bool Windows;
        /// <summary>Runs a system tool and returns its output, or null when it is missing, fails or takes too long.</summary>
        public Func<string, string[], string> Tool = RunTool;
    }

    const int MaxFrames = 40, MaxRuntimeLines = 200, MaxSystemLines = 20, MaxRecordLines = 400;

    const string RecordPrefix = "crash-", RecordExtension = ".txt";

    /// <summary>The file the engine writes from inside a crash: in the log folder (patch 0051, <c>CrashRecord::set_folder</c>).</summary>
    public static string EngineRecordPath(string logFolder, int pid) =>
        Path.Combine(logFolder, RecordPrefix + pid.ToString(CultureInfo.InvariantCulture) + RecordExtension);

    /// <summary>Removes the files of runs that are over, the engine's records and the runs' standard error: every one but those
    /// <paramref name="keep"/> is true for.</summary>
    public static void RemoveOthers(string logFolder, Func<int, bool> keep)
    {
        RuntimeStderr.RemoveOthers(logFolder, keep);
        RuntimeStderr.RemoveOthers(logFolder, RecordPrefix, RecordExtension, keep);
    }

    /// <summary>Adds the section to the kept log, with the run's standard error and the engine's record read from their files beside the log, and
    /// removes those files. No engine call: it runs on a worker thread.</summary>
    public static void AddTo(string keptLog, Input run)
    {
        try
        {
            string folder = Path.GetDirectoryName(keptLog), words = RuntimeStderr.PathOf(folder, run.Pid), record = EngineRecordPath(folder, run.Pid);
            run.Log = ReadEnd(keptLog);
            run.Stderr = File.Exists(words) ? ReadEnd(words) : null;
            run.Record = File.Exists(record) ? ReadEnd(record) : null;
            run.Booted ??= BootTime();
            File.AppendAllText(keptLog, Build(run));
            File.Delete(words);
            File.Delete(record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the kept log stays as it was
    }

    const int EndBytes = 1024 * 1024;

    /// <summary>The file's last megabyte: a stack overflow's stack or a flood of errors does not fill the memory.</summary>
    static string ReadEnd(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length > EndBytes) fs.Seek(-EndBytes, SeekOrigin.End);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The section for the kept log.</summary>
    public static string Build(Input run)
    {
        var words = RuntimeWords(run.Stderr, out int other);
        var record = run.Windows ? new SystemRecord() : Systemd(run);
        var engine = EngineRecord(run, record);
        var system = run.Windows ? WindowsEvents(run, record) : KernelLines(run, record);

        var sb = new StringBuilder();
        sb.Append("\n==== How this run ended, as far as the system knows (added by the next start, ").Append(Time(run.Now)).Append(") ====\n");
        sb.Append("End: ").Append(Reason(run, words, record)).Append('\n');
        if (record.Signal != null) sb.Append("Signal: ").Append(record.Signal).Append('\n');
        if (record.Time != null) sb.Append("Time: ").Append(record.Time).Append('\n');
        sb.Append("Run: process ").Append(run.Pid).Append(run.Started == DateTime.MinValue ? "" : ", started " + Time(run.Started)).Append('\n');
        foreach (var line in run.Build) sb.Append(line).Append('\n');

        Section(sb, "What the .NET runtime or the C library wrote last", words, run.Stderr == null
            ? "not kept (standard error went to a terminal or a file, or this system has none)"
            : "nothing" + (other > 0 ? $" ({other} lines of other output left out)" : ""));
        Section(sb, "The engine's record of the crash", engine, "none (it writes one for a crash in native code, since engine patch 0051)");
        if (!run.Windows) Section(sb, "The thread that crashed (systemd's crash record)", record.Frames,
            record.Found ? "the record holds no stack" : "no crash record of this run");
        Section(sb, run.Windows ? "Windows event log" : "Kernel log", system, "nothing on this run");
        return sb.ToString();
    }

    static void Section(StringBuilder sb, string title, List<string> lines, string none)
    {
        sb.Append("-- ").Append(title).Append(": ").Append(lines.Count == 0 ? none : "").Append('\n');
        foreach (var l in lines) sb.Append("   ").Append(l).Append('\n');
    }

    static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>What a system source said of the run's end.</summary>
    sealed class SystemRecord
    {
        public bool Found, OutOfMemory, GpuReset, Unsure, Aborted;
        public string Signal, Time, WindowsCode, Thread;
        public string EarlyCode;   // of an engine record written before any handler ran: the run may have gone on after it
        public List<string> Frames = new();
    }

    // ---- the reason in words ----

    static string Reason(Input run, List<string> words, SystemRecord record)
    {
        if (record.OutOfMemory) return "out of memory (the system ended the game)";
        if (run.Log.Contains("device was lost", StringComparison.OrdinalIgnoreCase)) return "the graphics device was lost";
        foreach (var w in words)
        {
            if (w.StartsWith("Unhandled exception.", StringComparison.OrdinalIgnoreCase)) return "an unhandled C# exception";
            if (w.StartsWith("Stack overflow", StringComparison.OrdinalIgnoreCase)) return "a stack overflow in C#";
            if (w.StartsWith("Fatal error.", StringComparison.Ordinal))
                return record.EarlyCode != null && words.Contains("0x" + record.EarlyCode, StringComparer.OrdinalIgnoreCase)
                    ? WindowsReason(record.EarlyCode) : "a fatal error of the .NET runtime";
            if (w.StartsWith("Process terminated.", StringComparison.Ordinal)) return "the C# code or the .NET runtime ended the process";
            if (Runtime.IsMatch(w)) return "the C or C++ library ended the process (heap corruption or an uncaught error)";
        }
        if (record.Aborted) return "the C or C++ library ended the process (abort)";
        if (record.WindowsCode != null) return WindowsReason(record.WindowsCode);
        if (record.Signal != null) return record.Unsure
            ? "probably a crash in native code (the kernel names a thread of a program called " + run.Program + ", which can be another copy's)"
            : "a crash in native code (engine, driver or system library)";
        if (record.EarlyCode != null) return "probably " + WindowsReason(record.EarlyCode);
        if (record.GpuReset) return "not known; the graphics driver reported an error during the run (below)";
        if (run.Booted is { } boot && run.Started != DateTime.MinValue && boot > run.Started + TimeSpan.FromMinutes(1))
            return "not known; the computer was started again after the run (" + Time(boot) + ")";
        return "not known; no record of a crash, so it may have been ended from outside";
    }

    static string WindowsReason(string code) => code switch
    {
        "c0000005" => "an access violation in native code (c0000005)",
        "c00000fd" => "a stack overflow (c00000fd)",
        "c0000374" => "heap corruption (c0000374)",
        "c0000409" => "a fail-fast or a stack buffer overrun (c0000409)",
        "c0000094" => "a division by zero in native code (c0000094)",
        "20474343" => "an uncaught C++ exception (20474343)",
        "c000001d" => "an illegal instruction (c000001d)",
        "c0000017" => "out of memory (c0000017)",
        "e0434352" => "an unhandled C# exception (e0434352)",
        _ => "a crash with code " + code,
    };

    // ---- the runtime's last words ----

    // how the .NET runtime, glibc, libstdc++ and the C assert start what they write before they end the process
    static readonly Regex Runtime = new(
        @"^(?:Unhandled exception|Fatal error\.|Stack overflow|Process terminated\.|free\(\):|malloc\(|malloc[_:]|realloc\(|munmap_chunk|double free|corrupted |terminate called|\*\*\* |.*: Assertion .* failed)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // "   at Type.Method(...)": names of code, which the credential filter would take for secrets ("CancellationToken")
    static readonly Regex Frame = new(@"^\s*(?:at |---> |--- End of )", RegexOptions.CultureInvariant);

    /// <summary>The runtime's message, from its first known line on; what the engine and the game write there is in the log already.</summary>
    internal static List<string> RuntimeWords(string text, out int other)
    {
        var kept = new List<string>();
        other = 0;
        if (string.IsNullOrEmpty(text)) return kept;
        bool on = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Length == 0) continue;
            on |= Runtime.IsMatch(line);
            if (!on || kept.Count >= MaxRuntimeLines) { other++; continue; }
            string safe = Frame.IsMatch(line) ? Safe(line) : DebugInfoText.FilterLog(new[] { line }).FirstOrDefault();
            if (safe != null) kept.Add(safe); else other++;
        }
        return kept;
    }

    static string Safe(string line) => DebugInfoText.MaskPrivate(line);

    // ---- the engine's record ----

    // its lines have a fixed form with no path in it; a file by that name that says something else gets nothing in
    static readonly Regex RecordLine = new(
        @"^(?:Engine: [\w .+-]{1,120}|Time: [\d :-]+ UTC|Process: \d+, thread \d+(?: ""[^""]{0,16}"")?|Signal: \d+ \(\w+\), code -?\d+|Exception: [\w +()]{1,80}|Written: [\w ,.#]{1,140}|Fault address: [\w ()+.,:-]{1,200}|" +
        @"Registers:|Stack trace of the thread:|Possible return addresses above it \([a-z ,]+\):|Modules named above \([a-z ,]+\):|Other libraries:[^/\\]*|End of the record|" +
        @"   (?:[a-z]\w\w? {1,2}(?:0x[0-9a-f]+(?: [^/\\]{1,130})?|\(left out: may be text\))|(?:#\d+|\+0x[0-9a-f]+) +0x[0-9a-f]+ n/a \([^/\\]{1,130}\)|\(more\)|\(not complete\)|[^/\\ ]{1,96} 0x[0-9a-f]+ [\w -]{1,100}))$",
        RegexOptions.CultureInvariant);
    static readonly Regex RecordSignal = new(@"^Signal: (\d+ \(\w+\))", RegexOptions.CultureInvariant);
    static readonly Regex RecordThread = new(@"^Process: \d+, thread (\d+)", RegexOptions.CultureInvariant);
    static readonly Regex RecordException = new(@"^Exception: ([0-9a-f]{8}) \(", RegexOptions.CultureInvariant);

    static List<string> EngineRecord(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        if (run.Record == null || !run.Record.StartsWith("Crash record ", StringComparison.Ordinal)) return kept;
        bool early = run.Record.Contains("\nWritten: before ", StringComparison.Ordinal);
        foreach (var raw in run.Record.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (kept.Count >= MaxRecordLines || !RecordLine.IsMatch(line)) continue;
            kept.Add(line.StartsWith("Other libraries:", StringComparison.Ordinal) ? line : Cut(line));
            if (RecordSignal.Match(line) is { Success: true } s && (record.Signal == null || record.Unsure))
            {
                record.Signal = s.Groups[1].Value;
                record.Unsure = false;
            }
            else if (RecordThread.Match(line) is { Success: true } t) record.Thread = t.Groups[1].Value;
            else if (RecordException.Match(line) is { Success: true } x)
            {
                if (early) record.EarlyCode = x.Groups[1].Value;
                else record.WindowsCode ??= x.Groups[1].Value;
            }
            else if (line.StartsWith("Exception: abort()", StringComparison.Ordinal)) record.Aborted = true;
            else if (!early && line.StartsWith("Time: ", StringComparison.Ordinal)) record.Time ??= line["Time: ".Length..];
        }
        return kept;
    }

    // ---- systemd ----

    static readonly Regex SignalLine = new(@"^\s*Signal: (\d+ \(\w+\))", RegexOptions.CultureInvariant);
    static readonly Regex TimeLine = new(@"^\s*Timestamp: (?:\w+ )?(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)", RegexOptions.CultureInvariant);
    static readonly Regex StackFrame = new(@"^\s*(#\d+ +0x[0-9a-f]+ .+ \(.+ \+ 0x[0-9a-f]+\))\s*$", RegexOptions.CultureInvariant);

    static SystemRecord Systemd(Input run)
    {
        var record = new SystemRecord();
        string text = run.Tool("coredumpctl", new[] { "info", run.Pid.ToString(CultureInfo.InvariantCulture), "--no-pager", "-1", "--since", "@" + Since(run) });
        if (text == null) return record;
        bool stack = false;
        foreach (var line in text.Split('\n'))
        {
            if (SignalLine.Match(line) is { Success: true } s) { record.Found = true; record.Signal = s.Groups[1].Value; }
            else if (TimeLine.Match(line) is { Success: true } t) record.Time = t.Groups[1].Value + " (local time)";
            else if (line.Contains("Stack trace of thread", StringComparison.Ordinal))
            {
                if (stack) break;   // the crashed thread comes first; the others are left out
                stack = true;
            }
            else if (stack && record.Frames.Count < MaxFrames && StackFrame.Match(line) is { Success: true } f) record.Frames.Add(Safe(f.Groups[1].Value));
        }
        return record;
    }

    /// <summary>The run's start in seconds since 1970, a little earlier; a day back when it is not known.</summary>
    static string Since(Input run)
    {
        var from = run.Started == DateTime.MinValue ? run.Now.AddDays(-1) : run.Started.AddSeconds(-2);
        return new DateTimeOffset(from, TimeSpan.Zero).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }

    // ---- the kernel ----

    static readonly Regex KernelLine = new(@"^(\d+)\.\d+ \S+ (?:kernel|systemd-oomd(?:\[\d+\])?): (.*)$", RegexOptions.CultureInvariant);
    static readonly Regex Fault = new(@"^(.+)\[(\d+)\]: (?:segfault at|trap |general protection)", RegexOptions.CultureInvariant);
    static readonly Regex Killed = new(@"Killed process (\d+) \(", RegexOptions.CultureInvariant);
    // NVIDIA, AMD and Intel: the messages their drivers write when the GPU stops or is reset
    static readonly Regex Gpu = new(@"^(?:NVRM: Xid|amdgpu .*(?:ring .* timeout|GPU reset|reset)|\[drm.*(?:ring .* timeout|GPU HANG|GPU reset)|i915 .*GPU HANG|xe .*(?:GPU reset|Timedout job))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static List<string> KernelLines(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        // all boots since the run's start: a machine that froze was started again
        string text = run.Tool("journalctl", new[] { "_TRANSPORT=kernel", "+", "_SYSTEMD_UNIT=systemd-oomd.service", "--no-pager", "-q", "-o", "short-unix", "--since", "@" + Since(run) });
        if (text == null) return kept;
        string pid = run.Pid.ToString(CultureInfo.InvariantCulture), comm = run.Program.Length > 15 ? run.Program[..15] : run.Program;
        foreach (var raw in text.Split('\n'))
        {
            if (KernelLine.Match(raw.TrimEnd()) is not { Success: true } m) continue;
            string what = m.Groups[2].Value;
            if (Fault.Match(what) is { Success: true } f)
            {
                if (record.Thread != null && f.Groups[2].Value != record.Thread) continue;   // the engine's record says which one it was
                // the kernel names the thread; one of the game's own has the program's name, or the fault is in the program
                if (f.Groups[2].Value != pid && (comm.Length == 0 || (f.Groups[1].Value != comm && !what.Contains(" in " + run.Program + "[", StringComparison.Ordinal)))) continue;
                if (record.Signal == null && what.Contains("segfault", StringComparison.Ordinal))
                {
                    record.Signal = "11 (SEGV), from the kernel log";
                    record.Unsure = true;
                }
                if (f.Groups[2].Value == pid) record.Unsure = false;   // the run's own main thread
            }
            else if (Killed.Match(what) is { Success: true } k)
            {
                if (k.Groups[1].Value != pid) continue;
                record.OutOfMemory = true;
            }
            else if (what.StartsWith("Killed /", StringComparison.Ordinal)) what = "systemd-oomd ended a group of programs because memory ran short";   // it names a group, not the game
            else if (Gpu.IsMatch(what)) record.GpuReset = true;
            else continue;
            if (kept.Count >= MaxSystemLines) kept.RemoveAt(0);
            kept.Add(Time(DateTimeOffset.FromUnixTimeSeconds(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).UtcDateTime) + " " + Cut(Safe(what)));
        }
        return kept;
    }

    static string Cut(string line) => line.Length > DebugInfoText.MaxLineLength ? line[..DebugInfoText.MaxLineLength] + "..." : line;

    // ---- Windows ----

    static List<string> WindowsEvents(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        string since = "TimeCreated[@SystemTime>='" + (run.Started == DateTime.MinValue ? run.Now.AddDays(-1) : run.Started).ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture) + "']";
        foreach (var e in Events(run, "Application", $"*[System[(EventID=1000 or EventID=1026) and {since}]]"))
        {
            if (e.Id == 1000 && FaultOf(e) is { } fault && fault.Pid == run.Pid)
            {
                record.Found = true;
                record.WindowsCode = fault.Code;
                kept.Add($"{e.Time} the program faulted: code {fault.Code}, in {Safe(fault.Module)} + 0x{fault.Offset}");
            }
            else if (e.Id == 1026 && run.Program.Length > 0 && e.Data.Count > 0 && e.Data[0].Value.Contains(run.Program, StringComparison.OrdinalIgnoreCase))
            {
                // Application, versions, description, then the exception with its stack
                kept.Add($"{e.Time} the .NET runtime:");
                foreach (var raw in e.Data[0].Value.Split('\n').Take(MaxFrames + 6))
                {
                    string line = raw.TrimEnd();
                    if (line.Length == 0) continue;
                    line = Frame.IsMatch(line) ? Safe(line) : DebugInfoText.FilterLog(new[] { line }).FirstOrDefault();
                    if (line != null) kept.Add("  " + line);
                }
            }
        }
        foreach (var e in Events(run, "System", $"*[System[(EventID=4101 or EventID=2004 or EventID=153 or EventID=13 or EventID=14) and {since}]]"))
        {
            if (e.Provider == "Display" || e.Provider == "nvlddmkm")
            {
                record.GpuReset = true;
                kept.Add($"{e.Time} the graphics driver stopped or reported an error (event {e.Id}, {e.Provider})");
            }
            else if (e.Id == 2004 && e.Provider.Contains("Resource-Exhaustion", StringComparison.Ordinal)) kept.Add($"{e.Time} Windows ran short of memory");
        }
        return kept;
    }

    sealed record WindowsEvent(int Id, string Provider, string Time, List<(string Name, string Value)> Data);

    static List<WindowsEvent> Events(Input run, string log, string query)
    {
        var list = new List<WindowsEvent>();
        string text = run.Tool("wevtutil", new[] { "qe", log, "/q:" + query, "/f:xml", "/rd:true", "/c:20" });
        if (string.IsNullOrWhiteSpace(text)) return list;
        XElement root;
        // the tool writes one <Event> after another with no root; a message may hold characters XML does not allow
        try { root = XElement.Parse("<r>" + string.Concat(text.Where(System.Xml.XmlConvert.IsXmlChar)) + "</r>"); }
        catch (System.Xml.XmlException) { return list; }
        foreach (var e in root.Elements())
        {
            var system = Child(e, "System");
            if (system == null || !int.TryParse(Child(system, "EventID")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) continue;
            string time = Child(system, "TimeCreated")?.Attribute("SystemTime")?.Value ?? "";
            time = DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? Time(t) : "";
            var data = Child(e, "EventData")?.Elements().Where(d => d.Name.LocalName == "Data").Select(d => ((string)d.Attribute("Name") ?? "", d.Value)).ToList();
            list.Add(new WindowsEvent(id, (string)Child(system, "Provider")?.Attribute("Name") ?? "", time, data ?? new()));
        }
        return list;
    }

    static XElement Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);

    /// <summary>Application Error 1000: newer systems name its values, older ones give them in the same fixed order.</summary>
    static (int Pid, string Code, string Module, string Offset)? FaultOf(WindowsEvent e)
    {
        string Value(string name, int index)
        {
            foreach (var d in e.Data) if (d.Name == name) return d.Value.Trim();
            return index < e.Data.Count && e.Data[index].Name.Length == 0 ? e.Data[index].Value.Trim() : "";
        }
        static string Hex(string s) => (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s).ToLowerInvariant();
        string code = Hex(Value("ExceptionCode", 6)), offset = Hex(Value("FaultingOffset", 7)), pid = Hex(Value("ProcessId", 8));
        if (!int.TryParse(pid, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int id) || !code.All(char.IsAsciiHexDigit) || !offset.All(char.IsAsciiHexDigit)) return null;
        return (id, code, Path.GetFileName(Value("ModuleName", 3).Replace('\\', '/')), offset);
    }

    // ---- the system tools ----

    static readonly TimeSpan ToolTime = TimeSpan.FromSeconds(10);

    /// <summary>Runs a tool of the system and returns what it wrote, or null.</summary>
    public static string RunTool(string name, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["LC_ALL"] = "C";   // the words the parsers know
            psi.Environment.Remove("LD_LIBRARY_PATH");   // a launcher's libraries are not for a system tool
            psi.Environment.Remove("LD_PRELOAD");
            using var p = Process.Start(psi);
            if (p == null) return null;
            Task<string> output = p.StandardOutput.ReadToEndAsync(), errors = p.StandardError.ReadToEndAsync();
            if (!Task.WaitAll(new Task[] { output, errors }, ToolTime))
            {
                p.Kill();
                return null;
            }
            return output.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return null; }
    }

    /// <summary>When the computer was started (UTC), or null.</summary>
    public static DateTime? BootTime()
    {
        if (OperatingSystem.IsWindows()) return DateTime.UtcNow - TimeSpan.FromMilliseconds(System.Environment.TickCount64);
        try
        {
            foreach (var line in File.ReadLines("/proc/stat"))
                if (line.StartsWith("btime ", StringComparison.Ordinal) && long.TryParse(line.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out long s))
                    return DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
