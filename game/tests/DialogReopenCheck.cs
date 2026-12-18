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
                Finish($"{windows} windows from {ids.Length} ids opened, closed and reopened twice; nodes {nodesAtStart} at the start, "
                       + $"{nodes} at the end; the release queue freed {SpreadFree.Freed - freedAtStart} nodes");
                return;
            }
        }
    }
}
