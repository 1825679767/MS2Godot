using System;
using Godot;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Field check (res://tests/field_steady.tscn) that a loaded field standing still creates no Godot objects and no tracked
/// wrappers per frame. It needs the real renderer (the render callbacks are part of the frame; --headless runs the dummy
/// one), so run it on a display with --fixed-fps 60:
///   godot-mono --display-driver x11 --fixed-fps 60 --path . res://tests/field_steady.tscn -- --field 02020120_bf --no-npcs
/// It opens field.tscn, waits for the load and the warm-up, then samples the engine's ObjectCount and the two tables of
/// GodotSharp's DisposablesTracker every 30 frames for 600 frames. The peak over the start must stay within the budget for
/// each: a GC can collect garbage mid-run, so the peak and not the end value is what shows a per-frame leak (the bloom pass's
/// undisposed uniform Variants were ~9 objects and ~9 Variant wrappers a frame, ~5400 in 600 frames).
/// The warm-up is 5 s and 60 frames, and on a field with npcs also the idle monologues' first lines: each npc's chat balloon clip is
/// made by its first line (CNpc::UpdateMonologue asks CNpc::vfunc_85, which makes the entity on first use and keeps it until
/// the npc goes), and its display nodes are built when it first shows, MonologueInterval to MonologueInterval +
/// MonologueRandom after the npc's spawn, then closed MonologueShowTime later; on the default field that is ~30 nodes for
/// each of 9 npcs between 15 and 25 s. So with npcs the check waits Interval + Random + ShowTime + 1 s (31 s with the
/// table's 15/10/5) before the first sample. Those clips are kept and reused, so after that a standing field adds none.
/// Options (after --, besides the field's own --field / --no-npcs): --slack N, the peak's budget for all three (default
/// 60: a wrapper of a freed node stays in the table until a GC finalizes it; the field with npcs takes 150: each emoticon
/// timeline swap leaves ~11 wrappers of freed nodes for the GC, several swaps a second across the field, and the 600
/// frames last longer on a slow display); --object-growth N, the objects kept: the
/// fewest objects over the last 150 frames against the fewest over the first 150, read every frame (default no limit).
/// Floors and not single samples, as a standing field's count goes up and down a little: the npcs' emoticon clips, for
/// one, play timelines whose frames add and remove display objects, and their nodes come and go with them. On the
/// default field with npcs the count stays in a band (3 objects wide over 6000 frames at 60 fps, with no step up and
/// one step down of 6 at a GC; 6 wide over a dozen runs), and a 150-frame floor can land anywhere in it, so that
/// field's budget is 6; a field with no npcs keeps 0. A leak of one object a frame is ~+450 (one every 10 frames ~+45);
/// slower than about one per 70 frames passes the npc field's 6.
/// --mobs id[xN],... adds server npcs that walk and cast their skills (FieldSteadyCheck.Mobs: --cast-every N frames, default
/// 120; --mob-mode walk|cast|both). Their casts play effects that live a few seconds, so the peak holds those; with npcs the
/// casts stop for the last 300 frames and the end, not the peak, is held to the budget, beside the floor. --run N samples N
/// frames (default 600); --census 1 prints the growth of the tree's nodes (class, script, parent) and of the tracked wrappers by
/// type, --census 2 the wrappers only (both are slow and add wrappers of their own: for finding a leak, not for the verdict).
/// Quits with 0 when all three stay within, else 1; 2 when the field does not load in time.
/// </summary>
public partial class FieldSteadyCheck : Node
{
    const int Settle = 60, Every = 30, LoadFrames = 60 * 300;
    int Run = 600;
    const int Tail = 150;
    /// <summary>The fewest seconds after the load before the first sample: a field adds a few objects in its first second
    /// (+4 on 02020120_bf), and without --fixed-fps the 60 settle frames can pass in a fraction of that.</summary>
    const double MinWarm = 5;
    int frames, loadedAt = -1, slack = 60;
    long objectGrowth = -1;
    bool census, censusLight;
    System.Collections.Generic.Dictionary<string, int> startCensus;
    double warm;   // seconds of the warm-up still to wait (frame time, so it holds without --fixed-fps too)
    long[] start, peak;
    long headFloor = long.MaxValue, floor = long.MaxValue;   // the fewest objects over the first and the last Tail frames

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--object-growth") objectGrowth = long.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--run") Run = int.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--census") { census = args[i + 1] != "0"; censusLight = args[i + 1] == "2"; }
            if (args[i] == "--mobs") mobsArg = args[i + 1];
            if (args[i] == "--mob-mode") mobMode = args[i + 1];
            if (args[i] == "--cast-every") castEvery = int.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--slack") slack = int.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        }
        // stay on the root across the scene change
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    public override void _Process(double delta)
    {
        frames++;
        if (loadedAt < 0)
        {
            if (Field.LoadComplete && GetTree().CurrentScene is Field f) { loadedAt = frames; warm = WarmUp(f); if (!string.IsNullOrEmpty(mobsArg)) SpawnMobs(f); }
            else if (frames > LoadFrames) { GD.Print("field steady: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        if (mobLayer != null) StepMobs();

        if (warm > 0)
        {
            warm -= delta;
            if (MobsWarming()) warm = Math.Max(warm, MobDrain);
            if (warm <= 0) loadedAt = frames;
            return;
        }
        int n = frames - loadedAt - Settle;
        if (n < 0) return;
        mobsQuiet = n > Run - MobQuiet;
        bool draining = MobsDraining(delta);
        long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);   // every frame: a floor sees each phase of a cycle
        if (n < Tail) headFloor = Math.Min(headFloor, objects);
        if (n > Run - Tail) floor = Math.Min(floor, objects);
        if (n % Every != 0) return;
        var now = Counts();
        if (start == null) { start = now; peak = (long[])now.Clone(); if (census) startCensus = Census(); return; }
        for (int i = 0; i < now.Length; i++) peak[i] = Math.Max(peak[i], now[i]);
        if (n < Run || draining) return;
        string[] names = { "objects", "object wrappers", "other wrappers" };
        bool ok = true;
        for (int i = 0; i < names.Length; i++)
        {
            // with server npcs the end, after their casts stopped (MobQuiet), not the peak, which holds the live effects
            long grew = (mobList.Count > 0 ? now[i] : peak[i]) - start[i];
            GD.Print($"field steady: {names[i]} start {start[i]} peak {peak[i]} end {now[i]} (+{grew} in {n} frames)");
            if (grew > slack) ok = false;
        }
        if (census) PrintCensusGrowth(startCensus, Census());
        PrintMobCasts();
        long kept = floor - headFloor;
        GD.Print($"field steady: objects floor over the first {Tail} frames {headFloor}, over the last {floor} ({kept:+0;-0;+0})");
        if (objectGrowth >= 0 && kept > objectGrowth) ok = false;
        GD.Print(ok ? "field steady: ok" : "field steady: FAIL");
        GetTree().Quit(ok ? 0 : 1);
    }

    /// <summary>The seconds to wait after the load before the <see cref="Settle"/> frames: <see cref="MinWarm"/>, or the idle
    /// monologues' first-line window when the field has npcs with balloons on the monologue timers.</summary>
    static double WarmUp(Field f)
    {
        WarmBores(f);
        if (f.FindChild("NpcEmoticons", true, false) is not NpcEmoticons e || e.Monologue is not { } m || e.MonologueNpcs == 0) return MinWarm;
        double s = Math.Max(MinWarm, ((double)m.IntervalMs + m.RandomMs + m.ShowTimeMs) / 1000 + 1);
        GD.Print($"field steady: {e.MonologueNpcs} npcs with balloons, monologue warm-up {s:0.#} s");
        return s;
    }

    /// <summary>
    /// The own pc's bore clips are built at their first play (ActionAnims.Played, cached per weapon prefix and name) when the
    /// bore timer (20 s) picks one at random: the run's floor would count each one the first time it plays. Every entry of the
    /// BORE list is built here, so the run counts only what grows again (a 14000 frame run with no warm-up built bore_a, bore_b
    /// and bore_c once each, +3 objects, and nothing more).
    /// </summary>
    static void WarmBores(Field f)
    {
        if (FindPlayer(f) is not Player p || p.Anims == null) return;
        int n = p.Anims.Count(Ms2Godot.Movement.ActionAnims.Act.Bore), built = 0;
        for (int i = 0; i < n; i++)
            if (p.Anims.Played(p.Anims.EntryName(Ms2Godot.Movement.ActionAnims.Act.Bore, i), p.WeaponPrefix) != null) built++;
        GD.Print($"field steady: {built} of {n} bore clips built before the run");
    }

    /// <summary>Nodes in the tree by class, script and parent name, and the live tracked wrappers by type.</summary>
    System.Collections.Generic.Dictionary<string, int> Census()
    {
        var d = new System.Collections.Generic.Dictionary<string, int>();
        void Walk(Node n, int depth)
        {
            string parent = n.GetParent()?.Name.ToString() ?? "";
            parent = System.Text.RegularExpressions.Regex.Replace(parent, "[0-9@]+", "#");
            string key = "node " + n.GetClass() + "/" + (n.GetScript().Obj as Script)?.ResourcePath + " under " + parent;
            d.TryGetValue(key, out int c); d[key] = c + 1;
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i), depth + 1);
        }
        if (!censusLight) Walk(GetTree().Root, 0);
        var tracker = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (var prop in new[] { "GodotObjectInstances", "OtherInstances" })
        {
            if (tracker?.GetProperty(prop, F)?.GetValue(null) is not System.Collections.IDictionary dict) continue;
            foreach (System.Collections.DictionaryEntry e in dict)
            {
                var wr = e.Key; var args = new object[1];
                var m = wr.GetType().GetMethod("TryGetTarget");
                string key = prop + " ";
                if (m != null && (bool)m.Invoke(wr, args) && args[0] != null)
                {
                    key += args[0].GetType().Name;
                    if (args[0] is GodotObject g && !IsInstanceValid(g)) key += " (freed)";
                }
                else key += "(collected)";
                d.TryGetValue(key, out int c); d[key] = c + 1;
            }
        }
        return d;
    }

    static void PrintCensusGrowth(System.Collections.Generic.Dictionary<string, int> a, System.Collections.Generic.Dictionary<string, int> b)
    {
        var keys = new System.Collections.Generic.HashSet<string>(a.Keys); keys.UnionWith(b.Keys);
        var rows = new System.Collections.Generic.List<(int, string)>();
        foreach (var k in keys) { a.TryGetValue(k, out int x); b.TryGetValue(k, out int y); if (x != y) rows.Add((y - x, $"{k}: {x} -> {y}")); }
        rows.Sort((p, q) => Math.Abs(q.Item1).CompareTo(Math.Abs(p.Item1)));
        for (int i = 0; i < Math.Min(40, rows.Count); i++) GD.Print($"field steady: census {rows[i].Item2}");
    }

    /// <summary>ObjectCount and the entry counts of DisposablesTracker's GodotObjectInstances and OtherInstances (internal, read by
    /// reflection: only the dictionaries' Count, nothing enumerated).</summary>
    static long[] Counts()
    {
        var r = new long[] { (long)Performance.GetMonitor(Performance.Monitor.ObjectCount), -1, -1 };
        var tracker = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        if (tracker?.GetProperty("GodotObjectInstances", F)?.GetValue(null) is System.Collections.ICollection a) r[1] = a.Count;
        if (tracker?.GetProperty("OtherInstances", F)?.GetValue(null) is System.Collections.ICollection b) r[2] = b.Count;
        return r;
    }
}
