using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/closed_retention.tscn): a closed window's movie can be collected. The client unloads a dialog's
/// movie on close (UIDialog OnEndClose, uidialog.cpp:893: UISwfEntity::Unload, uiswfentity.cpp:241, unloads the swf through the
/// loader manager) and loads a fresh one on the next open (vfunc_65, uidialog.cpp:563); the UIDialog object itself stays in
/// CUIService's m_mapDlg, so a controller may outlive the close, but nothing of the closed movie may. Every window the HUD
/// toggles (<see cref="GameMenuBindings.BoundUiIds"/>) is opened and closed once on the offline HUD; once the release queue
/// has freed the closed trees, a full collection runs and each closed movie's player, runtime and view must be gone. A host
/// may stay as the host of a controller kept across the close (the UISwfEntity the client keeps, with m_30 = 0) and a freed
/// dialog's wrapper as the handle a handler holds; both hold no part of the movie, so they are counted, not failed.
/// Last, the first window that opened is opened again and freed by the engine while shown (a caller holding the dialog as a
/// Node): its predelete runs before it leaves the tree, and its controller must be out of MovieDialog.Live after it. That
/// window was never closed (the HUD still has it as open), so its movie is printed, not failed.
/// Prints the managed heap after a full collection before the opens and after the closes, and the windows' controllers still
/// alive (kept on purpose: not failed). MS2_RETENTION_HOLD=1 holds the game after the count (the pid is printed) until
/// MS2_RETENTION_HOLD_FILE exists or 600 s pass, for a heap dump from outside. Quits with 0 when every closed movie is gone.
/// </summary>
public partial class ClosedRetentionCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ClosedRetentionDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD. It holds the closed movies weakly
/// only.</summary>
public partial class ClosedRetentionDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int OpenFrames = 30, CloseFrames = 90;

    sealed class Closed
    {
        public string Id, Movie;
        public WeakReference Player, Runtime, Host, View, Dialog, Controller;
    }

    HudScene hud;
    int[] ids;
    int at = -1, stage, wait, failures, engineFreeId = -1;
    UiController engineFreed;
    Closed engineEntry;
    HashSet<ulong> before;
    readonly List<WeakReference> opened = new();
    readonly List<Closed> closed = new();
    readonly List<string> noWindow = new();
    long heapBefore;
    readonly ulong startMs = Time.GetTicksMsec();
    ulong holdUntil;

    void Fail(string what) { failures++; GD.Print("closed retention: FAIL " + what); }

    void Toggle(int id)
    {
        try { typeof(HudScene).GetMethod("GameMenuToggle", Private)!.Invoke(hud, new object[] { id }); }
        catch (Exception e) { Fail($"0x{id:x}: the toggle threw {e.GetBaseException().Message}"); }
    }

    static void Collect(Node n, List<MovieDialog> into)
    {
        if (n is MovieDialog m) { if (!m.Released) into.Add(m); return; }
        for (int i = 0, c = n.GetChildCount(); i < c; i++) Collect(n.GetChild(i), into);
    }

    List<MovieDialog> Shown()
    {
        var s = new List<MovieDialog>();
        Collect(GetTree().Root, s);
        return s;
    }

    static bool Gone(WeakReference w) => w.Target is not MovieDialog m || !IsInstanceValid(m) || m.Released;

    static long FullCollect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(true);
    }

    void Count()
    {
        long heapAfter = FullCollect();
        int players = 0, runtimes = 0, hosts = 0, views = 0, dialogs = 0, controllers = 0;
        var kept = new List<string>();
        foreach (var c in closed)
        {
            bool p = c.Player.IsAlive, r = c.Runtime.IsAlive, h = c.Host.IsAlive, v = c.View.IsAlive, d = c.Dialog.IsAlive;
            if (p) players++;
            if (r) runtimes++;
            if (h) hosts++;
            if (v) views++;
            if (d) dialogs++;
            if (c.Controller.IsAlive) controllers++;
            if (p || r || v)
                kept.Add($"{c.Id} {c.Movie}[{(p ? "P" : "")}{(r ? "R" : "")}{(h ? "H" : "")}{(v ? "V" : "")}{(d ? "D" : "")}]");
        }
        GD.Print($"closed retention: no movie offline for {noWindow.Count} ids [{string.Join(" ", noWindow)}]");
        GD.Print($"closed retention: {closed.Count} closed movies from {ids.Length} ids; alive after a full collection: players {players}, "
                 + $"runtimes {runtimes}, views {views}; hosts {hosts}, dialogs {dialogs}, controllers {controllers} (no movie in them: not failed)");
        bool currentClosed = closed.Any(c => c.Runtime.Target is Ms2.Avm2.Runtime rt && ReferenceEquals(rt, Ms2.Avm2.Runtime.Current));
        GD.Print($"closed retention: this thread's current runtime is {(Ms2.Avm2.Runtime.Current == null ? "none" : currentClosed ? "a closed movie's" : "a live movie's")}");
        if (currentClosed) Fail("the thread's current runtime is a closed movie's");
        GD.Print($"closed retention: managed heap after a full collection {heapBefore / 1048576.0:0.0} MB before the opens, "
                 + $"{heapAfter / 1048576.0:0.0} MB after the closes");
        if (engineEntry is { } e)   // not closed: the HUD still has it as its open window, so it is shown, not failed
            GD.Print($"closed retention: the window freed by the engine while shown (never closed): player {(e.Player.IsAlive ? "alive" : "gone")}, "
                     + $"runtime {(e.Runtime.IsAlive ? "alive" : "gone")}, view {(e.View.IsAlive ? "alive" : "gone")} (not failed)");
        if (kept.Count > 0) Fail($"{kept.Count} closed movies are still reachable: {string.Join(", ", kept)}");
    }

    void Finish()
    {
        GD.Print("closed retention: " + (failures == 0 ? "OK every closed movie was collected" : "FAIL"));
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 900_000 && stage != 5) { Fail($"timed out at id {at} stage {stage}"); Finish(); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                ids = GameMenuBindings.BoundUiIds.OrderBy(i => i).ToArray();
                heapBefore = FullCollect();
                stage = 1;
                return;
            case 1:   // the next id: open
                if (++at >= ids.Length) { wait = 0; stage = 4; return; }
                before = Shown().Select(m => m.GetInstanceId()).ToHashSet();
                Toggle(ids[at]);
                wait = 0; stage = 2;
                return;
            case 2:   // opened: the new movies, held weakly
            {
                if (++wait < OpenFrames) return;
                int id = ids[at];
                opened.Clear();
                foreach (var m in Shown().Where(m => !before.Contains(m.GetInstanceId())))
                {
                    opened.Add(new WeakReference(m));
                    closed.Add(new Closed
                    {
                        Id = $"0x{id:x}", Movie = m.Host.Controller.Movie,
                        Player = new(m.Player), Runtime = new(m.Player.RT), Host = new(m.Host), View = new(m.View),
                        Dialog = new(m), Controller = new(m.Host.Controller),
                    });
                }
                if (opened.Count == 0) { noWindow.Add($"0x{id:x}"); stage = 1; return; }
                if (engineFreeId < 0) engineFreeId = id;
                Toggle(id);
                wait = 0; stage = 3;
                return;
            }
            case 3:   // closed: released, then freed over the next frames
            {
                bool allGone = opened.All(Gone);
                if (!allGone && ++wait < CloseFrames) return;
                if (!allGone && wait == CloseFrames)
                {
                    // a toggle that only opens (an entry's action): close it as its own close button does
                    foreach (var w in opened.Where(w => !Gone(w))) ((MovieDialog)w.Target).Host.Controller.Close();
                    return;
                }
                if (!allGone && wait < 2 * CloseFrames) return;
                if (!allGone) Fail($"0x{ids[at]:x}: not closed in {2 * CloseFrames} frames");
                opened.Clear();
                stage = 1;
                return;
            }
            case 4:   // every window closed: the queue drains, the engine frees the trees at a frame's end
                if (SpreadFree.Pending > 0 && ++wait < 1200) return;
                if (SpreadFree.Pending > 0) Fail($"the release queue still holds {SpreadFree.Pending} trees");
                if (++wait < 10) return;
                if (engineFreeId < 0) { Fail("no window to free while shown"); stage = 8; return; }
                before = Shown().Select(m => m.GetInstanceId()).ToHashSet();
                Toggle(engineFreeId);
                wait = 0; stage = 6;
                return;
            case 6:   // a shown window freed by the engine (a caller holding the dialog as a Node): its predelete runs in the tree
            {
                if (++wait < OpenFrames) return;
                var m = Shown().FirstOrDefault(m => !before.Contains(m.GetInstanceId()));
                if (m == null) { Fail($"0x{engineFreeId:x}: no window on the second open"); stage = 8; return; }
                engineFreed = m.Host.Controller;
                engineEntry = new Closed
                {
                    Id = $"0x{engineFreeId:x} engine-freed", Movie = engineFreed.Movie,
                    Player = new(m.Player), Runtime = new(m.Player.RT), Host = new(m.Host), View = new(m.View),
                    Dialog = new(m), Controller = new(engineFreed),
                };
                ((Node)m).QueueFree();
                wait = 0; stage = 7;
                return;
            }
            case 7:
                if (++wait < 10) return;
                bool inLive = MovieDialog.Live.Contains(engineFreed);
                GD.Print($"closed retention: a window freed by the engine while shown: its controller {(inLive ? "is still" : "is not")} in the live registry");
                if (inLive) Fail("a window freed by the engine while shown left its controller in the live registry");
                engineFreed = null;
                stage = 8;
                return;
            case 8:
                Count();
                if (System.Environment.GetEnvironmentVariable("MS2_RETENTION_HOLD") == "1")
                {
                    GD.Print($"closed retention: hold, pid {System.Environment.ProcessId}");
                    holdUntil = Time.GetTicksMsec() + 600_000;
                    stage = 5;
                    return;
                }
                Finish();
                return;
            case 5:
                var file = System.Environment.GetEnvironmentVariable("MS2_RETENTION_HOLD_FILE");
                if (Time.GetTicksMsec() < holdUntil && (file == null || !System.IO.File.Exists(file))) return;
                Finish();
                return;
        }
    }
}
