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
/// Headless check (res://tests/dialog_reopen.tscn): every window the HUD toggles (<see cref="GameMenuBindings.BoundUiIds"/>,
/// the ids HudScene.GameMenuToggle answers) opens, closes, opens again and closes again on the offline HUD. The client unloads
/// a dialog's movie on close (UIDialog OnEndClose, uidialog.cpp:893: UISwfEntity::Unload) and loads a fresh one on the next
/// open (vfunc_65, uidialog.cpp:563), so the HUD must too:
/// <list type="bullet">
/// <item>each open makes one new movie per window (a fresh player, never the closed one) and the reopen makes the same
/// movies as the first open; a reopen whose node count differs from the first open's is listed, not failed (the controller
/// keeps its C++ side state across opens, as the UIDialog object stays in m_mapDlg, and some windows fill on a timer: the
/// engine's free shows the same differences);</item>
/// <item>each close runs the controller's unload once (its Unloaded event fires once), and at once the closed dialog leaves
/// the live list (CUIService's m_mapDlg), the views' list the input walks read, and the shown views, while its nodes are
/// freed over the next frames (<see cref="SpreadFree"/>);</item>
/// <item>when every window is closed, the release queue is empty and no released dialog is left in the tree;</item>
/// <item>the release queue paces every tree in it: with the world map, the bag, the character and the quest log open, a
/// close all frees no more nodes in a frame than its share of their total over <see cref="SpreadFree.MaxFrames"/> frames
/// (the deadline's share alone, <see cref="SpreadFree.FrameShareMs"/> 0) and is done in those frames; the per-frame nodes
/// and ms of that close all and of the world map alone are then printed at the real share;</item>
/// <item>the bag opened twice in one frame, and in two frames running: one bag left, shown, its controller once in the
/// live list, the released copies hidden and below it;</item>
/// <item>a close all while the tree is paused: the queue still drains in its frames;</item>
/// <item>a release with draws pending: the world map and the bag closed with a redraw queued on each of their nodes in
/// every frame up to the release and after it; at the release what the queue frees first under a drawing node goes (each
/// label's children, each text field's face, a few text nodes' clips) and the dialogs move (a text node's transform
/// change), and their layer is hidden and shown again while the queue frees them: no script exception, each view ran its
/// hide once (at the release, not at the layer's hide) and none counts as drawn again;</item>
/// <item>a scene change while trees are queued: the queue lets them go;</item>
/// <item>no script exception is logged meanwhile (a node of a released dialog drawn or called after the queue freed one it
/// reads).</item>
/// </list>
/// An id whose toggle opens no movie offline is listed, not failed. Quits with 0 when all hold, else 1.
/// </summary>
public partial class DialogReopenCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogReopenDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class DialogReopenDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int OpenFrames = 30, CloseFrames = 90;
    static readonly HashSet<As3View> InTree =
        (HashSet<As3View>)typeof(As3View).GetField("inTree", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);

    HudScene hud;
    int[] ids;
    int at = -1, round, stage, wait, failures;
    long nodesAtStart, freedAtStart;
    HashSet<MovieDialog> before;
    List<MovieDialog> opened = new();
    readonly Dictionary<UiController, int> unloads = new();
    readonly Dictionary<string, int> firstNodes = new();
    readonly HashSet<object> players = new(ReferenceEqualityComparer.Instance);
    readonly List<string> noWindow = new(), closedByClose = new(), nodeDiffs = new();
    int windows;
    readonly ulong startMs = Time.GetTicksMsec();

    void Fail(string what) { failures++; GD.Print("dialog reopen: FAIL " + what); }

    /// <summary>The script exceptions the engine logs (it catches those of signal and notification callbacks).</summary>
    sealed partial class Exceptions : Logger
    {
        readonly object sync = new();
        readonly List<string> seen = new();
        public List<string> Seen { get { lock (sync) return seen.ToList(); } }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            var text = (!string.IsNullOrWhiteSpace(rationale) ? rationale : code) ?? "";
            if (text.Contains("Exception")) lock (sync) seen.Add(text.Trim().Split('\n')[0]);
        }
    }

    Exceptions exceptions;

    public override void _Ready() => ProcessMode = ProcessModeEnum.Always;    // it runs the paused case too

    void Call(string method)
    {
        try { typeof(HudScene).GetMethod(method, Private, Type.EmptyTypes)!.Invoke(hud, null); }
        catch (Exception e) { Fail($"{method} threw {e.GetBaseException().Message}"); }
    }

    static void CollectAll(Node n, List<MovieDialog> into)
    {
        if (n is MovieDialog m) into.Add(m);
        for (int i = 0, c = n.GetChildCount(); i < c; i++) CollectAll(n.GetChild(i), into);
    }

    List<MovieDialog> Dialogs(string movie)
    {
        var all = new List<MovieDialog>();
        CollectAll(GetTree().Root, all);
        return all.Where(m => m.Host?.Controller?.Movie == movie).ToList();
    }

    // the release queue over the frames of one close: the nodes freed and the ms spent in each
    long traceFreed;
    double traceMs;
    int traceFrames, traceTotal, traceWait;
    long pausedAt = -1;
    readonly List<(long Nodes, double Ms)> trace = new();

    /// <summary>Starts a trace, at the close (the queue empty).</summary>
    void TraceStart()
    {
        traceFreed = SpreadFree.Freed; traceMs = SpreadFree.SpentMs; traceFrames = traceWait = lastRelease = 0; trace.Clear();
    }

    // the dialogs a traced close all releases, and the trace frame the last of them was released in: the closes' tweens can
    // end in different frames, and the queue's deadline runs from each tree's own release
    readonly List<MovieDialog> closing = new();
    int lastRelease;

    /// <summary>The next frame of the trace; true once the queue is empty (or it never empties: a fail). A close runs its
    /// tween first: the trace's first frame is the first the queue frees in.</summary>
    bool TraceStep(string what)
    {
        long f = SpreadFree.Freed; double ms = SpreadFree.SpentMs;
        if (traceFrames == 0 && f == traceFreed)
        {
            if (++traceWait > 300) { Fail($"{what}: nothing was freed in 300 frames"); return true; }
            return false;
        }
        traceFrames++;
        if (closing.Any(m => IsInstanceValid(m) && !m.Released)) lastRelease = traceFrames;
        trace.Add((f - traceFreed, ms - traceMs));
        traceFreed = f; traceMs = ms;
        if (SpreadFree.Pending == 0) return true;
        if (traceFrames > 600) { Fail($"{what}: the release queue still holds {SpreadFree.Pending} trees after 600 frames"); return true; }
        return false;
    }

    string TraceLine() =>
        $"{trace.Count} frames, {trace.Sum(x => x.Nodes)} nodes, {trace.Sum(x => x.Ms):0.0} ms; most in a frame {trace.Max(x => x.Nodes)} nodes, "
        + $"{trace.Max(x => x.Ms):0.00} ms; per frame (nodes/ms) {string.Join(" ", trace.Select(x => $"{x.Nodes}/{x.Ms:0.0}"))}";

    /// <summary>The nodes of each dialog the opens since <see cref="before"/> made, counted and as its view gives them to
    /// the queue.</summary>
    string Sizes()
    {
        var parts = new List<string>();
        traceTotal = 0;
        closing.Clear();
        foreach (var m in Shown().Where(m => !before.Contains(m)))
        {
            closing.Add(m);
            int real = Count(m), given = 1 + m.View.NodeCount();
            traceTotal += real;
            parts.Add($"{m.Host.Controller.Movie} {real} (view count {given})");
        }
        return string.Join(", ", parts);
    }

    /// <summary>The bag after a quick reopen: one left, shown, once in the live list, the released ones hidden and below it.</summary>
    void CheckOneBag(string at)
    {
        var bags = Dialogs("uiinventorydialog");
        var live = bags.Where(m => !m.Released).ToList();
        if (live.Count != 1) { Fail($"{at}: {live.Count} bags not released"); return; }
        var bag = live[0];
        if (!MovieDialog.IsViewShown(bag)) Fail($"{at}: the bag is not shown");
        int inLive = MovieDialog.Live.Count(c => c == bag.Host.Controller);
        if (inLive != 1) Fail($"{at}: the bag's controller is {inLive} times in the live list");
        foreach (var r in bags.Where(m => m.Released))
        {
            if (Drawn(r)) Fail($"{at}: a released bag's view counts as drawn");
            if (r.GetParent() == bag.GetParent() && r.GetIndex() > bag.GetIndex()) Fail($"{at}: a released bag is above the bag");
        }
    }

    // the release with draws pending
    readonly List<MovieDialog> drawCase = new();
    readonly Dictionary<As3View, int> hiddenRuns = new();
    readonly Dictionary<As3View, bool> shownAtRelease = new();
    readonly HashSet<MovieDialog> drawFreed = new();
    int drawLabels, drawFields, drawClips;
    Node drawLayer;
    static readonly MethodInfo ViewShown = typeof(As3View).GetMethod("ViewShown", Private)!;

    /// <summary>The view counts itself as drawn (the hit tests, the mouse and the input walks read it).</summary>
    static bool Drawn(MovieDialog m) => IsInstanceValid(m) && IsInstanceValid(m.View) && (bool)ViewShown.Invoke(m.View, null)!;

    static readonly FieldInfo FieldFace = typeof(FieldNode).GetField("face", Private)!;

    static void Walk(Node n, List<Node> into)
    {
        into.Add(n);
        for (int i = 0, c = n.GetChildCount(); i < c; i++) Walk(n.GetChild(i), into);
    }

    /// <summary>A redraw queued on every canvas item of the dialog.</summary>
    static void Redraw(MovieDialog m)
    {
        var all = new List<Node>();
        Walk(m, all);
        foreach (var n in all) if (n is CanvasItem ci) ci.QueueRedraw();
    }

    /// <summary>
    /// Frees in a released dialog what the release queue frees before the nodes that draw or move it (a node's children go
    /// before it): every label's children (its line face, selection and shadow), every text field's face, and the clip of a
    /// few readable text nodes (with the node they snap to the pixel). Returns the nodes freed.
    /// </summary>
    int FreeDrawnChildren(MovieDialog m)
    {
        var all = new List<Node>();
        Walk(m, all);
        int freed = 0, clips = 0;
        void Free(Node n)
        {
            if (!IsInstanceValid(n)) return;
            freed += Count(n);
            n.GetParent()?.RemoveChild(n);
            n.Free();
        }
        foreach (var n in all)
        {
            if (!IsInstanceValid(n)) continue;
            if (n is Label l) { foreach (var c in l.GetChildren()) Free(c); drawLabels++; }
            else if (n is FieldNode f && FieldFace.GetValue(f) is Node face) { Free(face); drawFields++; }
            else if (n is TextNode { Readable: true } t && clips < 3 && t.GetChildren().OfType<TextClip>().FirstOrDefault() is { } clip) { Free(clip); clips++; drawClips++; }
        }
        return freed;
    }

    static void SetShown(Node n, bool shown)
    {
        if (n is CanvasLayer cl) cl.Visible = shown;
        else if (n is CanvasItem ci) ci.Visible = shown;
    }

    void Finish(string what)
    {
        if (exceptions != null)
        {
            var seen = exceptions.Seen;
            if (seen.Count > 0) Fail($"{seen.Count} script exceptions: {string.Join("; ", seen.Distinct().Take(4))}");
            OS.RemoveLogger(exceptions);
            exceptions = null;
        }
        GD.Print("dialog reopen: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    void Toggle(int id)
    {
        try { typeof(HudScene).GetMethod("GameMenuToggle", Private)!.Invoke(hud, new object[] { id }); }
        catch (Exception e) { Fail($"0x{id:x}: the toggle threw {e.GetBaseException().Message}"); }
    }

    static void Collect(Node n, HashSet<MovieDialog> into)
    {
        if (n is MovieDialog m) { if (!m.Released) into.Add(m); return; }
        foreach (var c in n.GetChildren()) Collect(c, into);
    }

    HashSet<MovieDialog> Shown()
    {
        var s = new HashSet<MovieDialog>();
        Collect(GetTree().Root, s);
        return s;
    }

    static int Count(Node n)
    {
        int k = 1;
        foreach (var c in n.GetChildren()) k += Count(c);
        return k;
    }

    static bool Gone(MovieDialog m) => !IsInstanceValid(m) || m.Released;

    void CheckClosed(int id, MovieDialog m, string movie)
    {
        var c = m.Host.Controller;
        string at = $"0x{id:x} {movie} (round {round + 1})";
        if (IsInstanceValid(m) && !m.Released) { Fail($"{at}: the dialog is not released after its close"); return; }
        if (MovieDialog.Live.Contains(c)) Fail($"{at}: the closed dialog's controller is still in the live list");
        if (IsInstanceValid(m) && IsInstanceValid(m.View) && InTree.Contains(m.View)) Fail($"{at}: the closed view is still in the views' list");
        if (IsInstanceValid(m) && MovieDialog.IsViewShown(m)) Fail($"{at}: the closed dialog still counts as shown");
        if (IsInstanceValid(m) && IsInstanceValid(m.View) && m.View.IsProcessing()) Fail($"{at}: the closed view still processes");
        unloads.TryGetValue(c, out int u);
        if (u != 1) Fail($"{at}: the controller's unload ran {u} times, not once");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 900_000) { Finish($"timed out at id {at} stage {stage}"); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                ids = GameMenuBindings.BoundUiIds.OrderBy(i => i).ToArray();
                nodesAtStart = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
                freedAtStart = SpreadFree.Freed;
                exceptions = new Exceptions();
                OS.AddLogger(exceptions);
                stage = 1;
                return;
            case 1:   // the next id (or the next round of this one): open
                if (round == 0 && ++at >= ids.Length) { wait = 0; stage = 4; return; }
                before = Shown();
                Toggle(ids[at]);
                wait = 0; stage = 2;
                return;
            case 2:   // opened: the new movies
            {
                if (++wait < OpenFrames) return;
                int id = ids[at];
                opened = Shown().Where(m => !before.Contains(m)).ToList();
                if (opened.Count == 0)
                {
                    if (round == 0) noWindow.Add($"0x{id:x}");
                    else Fail($"0x{id:x}: the reopen made no movie");
                    round = 0; stage = 1;
                    return;
                }
                foreach (var m in opened)
                {
                    string movie = m.Host.Controller.Movie;
                    if (!players.Add(m.Player)) Fail($"0x{id:x} {movie}: the open reuses a closed movie's player");
                    var c = m.Host.Controller;
                    if (!unloads.ContainsKey(c)) { unloads[c] = 0; c.Unloaded += () => unloads[c]++; }
                    else unloads[c] = 0;    // a controller kept across opens: its count restarts per open
                    int nodes = Count(m);
                    string k = $"0x{id:x} {movie}";
                    if (round == 0) { firstNodes[k] = nodes; windows++; }
                    else if (firstNodes.TryGetValue(k, out int first) && first != nodes) nodeDiffs.Add($"{k} {first}->{nodes}");
                    else if (!firstNodes.ContainsKey(k)) Fail($"{k}: the reopen makes a movie the first open did not");
                }
                if (round == 0)
                {
                    var kinds = opened.GroupBy(m => m.Host.Controller.Movie).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                    if (kinds.Count > 0) Fail($"0x{id:x}: one open made {string.Join(", ", kinds)} more than once");
                }
                Toggle(id);
                wait = 0; stage = 3;
                return;
            }
            case 3:   // closed: released at once, freed over the next frames
            {
                int id = ids[at];
                bool allGone = opened.All(Gone);
                if (!allGone && ++wait < CloseFrames) return;
                if (!allGone && wait == CloseFrames)
                {
                    // a toggle that only opens (an entry's action): close it as its own close button does
                    foreach (var m in opened.Where(m => !Gone(m))) m.Host.Controller.Close();
                    if (round == 0) closedByClose.Add($"0x{id:x}");
                    return;
                }
                if (!allGone && wait < 2 * CloseFrames) return;
                foreach (var m in opened) CheckClosed(id, m, IsInstanceValid(m) ? m.Host.Controller.Movie : "?");
                round = round == 0 ? 1 : 0;   // the reopen of this id, then the next id
                stage = 1;
                return;
            }
            case 4:   // every window closed: the queue drains and leaves no released dialog
            {
                if (SpreadFree.Pending > 0 && ++wait < 1200) return;
                if (SpreadFree.Pending > 0) Fail($"the release queue still holds {SpreadFree.Pending} trees after {wait} frames");
                var left = new List<string>();
                void Walk(Node n)
                {
                    if (n is MovieDialog { Released: true } m) left.Add(m.Name);
                    foreach (var c in n.GetChildren()) Walk(c);
                }
                Walk(GetTree().Root);
                if (left.Count > 0) Fail($"{left.Count} released dialogs are still in the tree: {string.Join(", ", left.Take(8))}");
                long nodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
                GD.Print($"dialog reopen: no movie offline for {noWindow.Count} ids [{string.Join(" ", noWindow)}]");
                GD.Print($"dialog reopen: reopens whose node count differs from the first open {nodeDiffs.Count} [{string.Join(", ", nodeDiffs)}]");
                GD.Print($"dialog reopen: closed by the controller's Close (the toggle only opens) {closedByClose.Count} [{string.Join(" ", closedByClose)}]");
                GD.Print($"dialog reopen: {windows} windows from {ids.Length} ids opened, closed and reopened twice; nodes {nodesAtStart} at the start, "
                         + $"{nodes} at the end; the release queue freed {SpreadFree.Freed - freedAtStart} nodes");
                wait = 0; stage = 10;
                return;
            }
            // the pacing, at the deadline's share alone, then measured at the real share: a close all of the world map, the
            // bag, the character and the quest log (twice), then the world map alone
            case 10: case 20:
                before = Shown();
                Call("ToggleWorldMap"); wait = 0; stage++;
                return;
            case 11: case 21:
                if (++wait < 40) return;
                Call("ToggleInventory"); Call("ToggleMyInfo"); Call("ToggleQuestLog"); wait = 0; stage++;
                return;
            case 12: case 22:
            {
                if (++wait < 60) return;
                string sizes = Sizes();
                bool paced = stage == 12;
                GD.Print($"dialog reopen: close all {(paced ? "at the deadline's share alone" : "at the real share")}: {sizes}");
                if (paced) SpreadFree.FrameShareMs = 0;
                Call("CloseAllDialogs");
                TraceStart(); stage++;
                return;
            }
            case 13: case 23:
            {
                bool paced = stage == 13;
                if (!TraceStep("close all")) return;
                SpreadFree.FrameShareMs = 1.0;
                GD.Print($"dialog reopen: close all {(paced ? "paced" : "measured")}: {TraceLine()}");
                if (paced)
                {
                    int share = (traceTotal + SpreadFree.MaxFrames - 1) / SpreadFree.MaxFrames;
                    // the views give their trees' counts, so the share is flat: a frame takes the share and a few more
                    int most = share + 16;
                    if (trace.Max(x => x.Nodes) > most)
                        Fail($"close all: a frame freed {trace.Max(x => x.Nodes)} nodes, more than {most} ({traceTotal} nodes over {SpreadFree.MaxFrames} frames)");
                    if (trace.Count > lastRelease + SpreadFree.MaxFrames + 1)
                        Fail($"close all: the queue took {trace.Count} frames, more than {lastRelease + SpreadFree.MaxFrames + 1} (the last release in frame {lastRelease})");
                }
                GD.Print($"dialog reopen: counts made good while freeing {SpreadFree.Recounts}");
                wait = 0; stage = paced ? 20 : 30;
                return;
            }
            case 30:
                before = Shown();
                Call("ToggleWorldMap"); wait = 0; stage = 31;
                return;
            case 31:
                if (++wait < 60) return;
                GD.Print($"dialog reopen: world map alone: {Sizes()}");
                Call("ToggleWorldMap"); TraceStart(); stage = 32;
                return;
            case 32:
                if (!TraceStep("world map")) return;
                GD.Print($"dialog reopen: world map measured: {TraceLine()}");
                wait = 0; stage = 40;
                return;
            // the bag twice in one frame, then in two frames running
            case 40:
                Call("OpenInventory"); wait = 0; stage = 41;
                return;
            case 41:
                if (++wait < 40) return;
                Call("OpenInventory"); Call("OpenInventory");
                CheckOneBag("two opens in one frame");
                wait = 0; stage = 42;
                return;
            case 42:
                ++wait;
                if (wait == 1) CheckOneBag("two opens in one frame, the next frame");
                else if (wait == 3) Call("OpenInventory");
                else if (wait == 4) { CheckOneBag("an open in one frame"); Call("OpenInventory"); CheckOneBag("an open in the next frame"); }
                else if (wait == 5) CheckOneBag("opens in two frames running, the next frame");
                if (wait < 40) return;
                CheckOneBag("quick opens, settled");
                Call("CloseAllDialogs"); wait = 0; stage = 50;
                return;
            // paused: the queue still drains. From here on the original windows: the client's own have few nodes, which are
            // freed in the frame of the release, so nothing would wait in the queue
            case 50:
                if (++wait < 40 || SpreadFree.Pending > 0) return;
                Settings.OriginalInventory = true;
                Call("ToggleWorldMap"); wait = 0; stage = 51;
                return;
            // the world map, whose nodes take the queue many frames (a window with few nodes is freed in the frame it is
            // released, before a pause can start). The close runs a tween first, which a pause holds: the game pauses once
            // the map is released
            case 51:
                if (++wait < 40) return;
                Call("CloseAllDialogs"); TraceStart(); stage = 52;
                return;
            case 52:
                if (SpreadFree.Pending > 0 && !GetTree().Paused) { GetTree().Paused = true; pausedAt = SpreadFree.Freed; }
                if (!TraceStep("paused")) return;
                if (pausedAt < 0 || SpreadFree.Freed == pausedAt) Fail("paused: the queue freed nothing while paused");
                GetTree().Paused = false;
                GD.Print($"dialog reopen: close all while paused: {TraceLine()}");
                if (trace.Count > SpreadFree.MaxFrames + 1) Fail($"paused: the queue took {trace.Count} frames");
                wait = 0; stage = 53;
                return;
            // a release with draws pending: the dialog's nodes stay visible in the tree after it (only its canvas item is
            // hidden), so a redraw queued before it, or by its layer shown again, runs while the queue frees them
            case 53:
                if (++wait < 20) return;
                before = Shown();
                Call("ToggleWorldMap"); Call("ToggleInventory"); wait = 0; stage = 54;
                return;
            case 54:
                if (++wait < 60) return;
                drawCase.Clear(); hiddenRuns.Clear(); shownAtRelease.Clear(); drawFreed.Clear(); drawLabels = drawFields = drawClips = 0;
                foreach (var m in Shown().Where(m => !before.Contains(m)))
                {
                    var v = m.View;
                    drawCase.Add(m); hiddenRuns[v] = 0; shownAtRelease[v] = MovieDialog.IsViewShown(m);
                    v.Hidden += () => hiddenRuns[v]++;
                }
                if (drawCase.Count < 2) Fail($"pending draws: {drawCase.Count} dialogs opened, not 2");
                Call("CloseAllDialogs"); wait = 0; stage = 56;
                return;
            // the close runs its tween first: until the release, every node has a redraw queued in every frame; in the
            // frame a dialog is seen released, what the queue frees first under a drawing node goes, and it moves
            case 56:
            {
                ++wait;
                int freed = 0;
                foreach (var m in drawCase)
                {
                    if (!IsInstanceValid(m) || drawFreed.Contains(m)) continue;
                    if (m.Released)
                    {
                        drawFreed.Add(m);
                        if (Drawn(m)) Fail($"pending draws: {m.Host.Controller.Movie}'s view counts as drawn after its release");
                        freed += FreeDrawnChildren(m);
                        m.Position += new Vector2(1, 0);
                    }
                    Redraw(m);
                }
                if (freed > 0)
                    GD.Print($"dialog reopen: pending draws: {freed} nodes freed under drawing nodes first at frame {wait} "
                             + $"(the children of {drawLabels} labels, the faces of {drawFields} text fields, the clips of {drawClips} text nodes)");
                if (drawFreed.Count < drawCase.Count && wait < 300) return;
                if (drawFreed.Count < drawCase.Count) Fail($"pending draws: {drawCase.Count - drawFreed.Count} dialogs not released 300 frames after the close all");
                drawLayer = drawCase.Count > 0 && IsInstanceValid(drawCase[0]) ? drawCase[0].GetParent() : null;
                wait = 0; stage = 55;
                return;
            }
            case 55:
                ++wait;
                foreach (var m in drawCase) if (IsInstanceValid(m)) Redraw(m);   // a draw pending in every frame the queue frees in
                if (wait == 2 || wait == 3) SetShown(drawLayer, wait == 3);      // the layer hidden, then shown again
                if (wait == 4)
                    foreach (var m in drawCase)
                        if (IsInstanceValid(m) && Drawn(m)) Fail($"pending draws: a released view counts as drawn after its layer showed again");
                if (SpreadFree.Pending > 0 && wait < 600) return;
                if (SpreadFree.Pending > 0) Fail($"pending draws: the release queue still holds {SpreadFree.Pending} trees after {wait} frames");
                foreach (var (v, runs) in hiddenRuns)
                {
                    int want = shownAtRelease[v] ? 1 : 0;
                    if (runs != want) Fail($"pending draws: a view ran its hide {runs} times, not {want}");
                }
                GD.Print($"dialog reopen: pending draws: freed in {wait} frames, the hides {string.Join(" ", hiddenRuns.Values)}");
                wait = 0; stage = 60;
                return;
            // a scene change while trees are queued
            case 60:
                Call("ToggleWorldMap"); Call("ToggleInventory"); wait = 0; stage = 61;
                return;
            case 61:
                if (++wait < 60) return;
                Call("CloseAllDialogs"); wait = 0; stage = 62;
                return;
            case 62:
                if (SpreadFree.Pending == 0 && ++wait < 300) return;   // the closes' tweens first
                if (SpreadFree.Pending == 0) Fail("scene change: nothing queued in 300 frames");
                GD.Print($"dialog reopen: {SpreadFree.Pending} trees queued at the scene change");
                GetTree().ChangeSceneToFile("res://ui/hud.tscn");
                wait = 0; stage = 63;
                return;
            case 63:
                if (SpreadFree.Pending > 0 && ++wait < 60) return;
                if (SpreadFree.Pending > 0) Fail($"scene change: {SpreadFree.Pending} trees still queued 60 frames after it");
                Finish("every window reopened; the release queue paced, the quick reopens, the paused close and the scene change held");
                return;
        }
    }
}
