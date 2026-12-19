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
/// Headless check (res://tests/dialog_close.tscn): every NPC-service and item-upgrade window (the enchant choice the bag's
/// enchant button opens, the windows an npc's talk opens, the scroll windows an item's use opens) closes by its X and by
/// Escape, with the Classic and the Instant window animation, on the offline HUD. A window the talk shows beside it with no X
/// in its movie (the enchant, the gamble, the job change; the talk's close closes it) is listed and closed by Escape only. Each window is made as its host makes it
/// (its controller, its movie under the HUD's dialog root; the enchant choice also in the HUD's own fields), and closed:
/// <list type="bullet">
/// <item>by X: the movie's close button (m_close, m_btnClose or m_closeBtn: UIDialog::BindCloseButton; else the X the movie's
/// own script answers, m_close or m_exit) clicked as the player clicks it (ButtonEvent buttonClick, MouseEvent click);</item>
/// <item>by Escape: the HUD's dialog key walk (UIDialog::vfunc_13 through DialogGates.EscapeKey) takes the key; a window
/// whose own vfunc_13 lets Esc pass (the enchant, uiitemenchantdialog.cpp:550; the merge option outside its roll; the
/// treasure map, the gamble, the job change) is not taken by the walk, the HUD still counts it as a closable dialog (so the
/// field's Esc does not open the game menu) and the field's Esc closes it with CloseAllDialogs.</item>
/// </list>
/// After the close (its tween, if any, done) the controller is closed, and the dialog is released (UIDialog::vfunc_67 unloads
/// the movie at once with the tween off or Instant, else at OnEndClose, uidialog.cpp:893: UISwfEntity::Unload): out of the
/// live list, no longer shown, so the next Escape is not taken by a closed window that stays on screen (GitHub issue #209:
/// the enchant choice window stayed with X and Escape dead, Escape opening the game menu). No script exception is logged.
/// A window whose movie does not load offline is listed, not failed. Every rendering server item a closed window's view made
/// is freed with it (As3View.RsLeftAtFree stays 0), and the count of live items is back where it was before the first
/// open once the last window is closed. Quits with 0 when all hold, else 1.
/// </summary>
public partial class DialogCloseCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogCloseDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class DialogCloseDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int OpenFrames = 20, CloseFrames = 120;

    /// <summary>The windows: the bag's enchant button route, the npc talk route and the item use route.</summary>
    static readonly (string Name, Func<UiController> Make)[] Windows =
    {
        ("enchant choice", () => new EnchantSelectDialogController()),
        ("enchant", () => new ItemEnchantDialogController()),
        ("enchant transform", () => new ItemEnchantTransformDialogController()),
        ("unlimited enchant", () => new UnlimitedEnchantDialogController()),
        ("remake option", () => new ItemRemakeOptionDialogController()),
        ("merge option", () => new ItemMergeOptionDialogController()),
        ("merge revert", () => new ItemMergeRevertDialogController()),
        ("option create", () => new ItemOptionCreateDialogController()),
        ("socket system", () => new ItemSocketSystemDialogController()),
        ("socket scroll", () => new ItemSocketScrollDialogController()),
        ("repacking scroll", () => new ItemRepackingScrollDialogController()),
        ("enchant scroll", () => new EnchantScrollDialogController()),
        ("exchange scroll", () => new ItemExchangeScrollDialogController()),
        ("extraction scroll", () => new ItemExtractionScrollDialogController()),
        ("remake scroll", () => new ItemRemakeScrollDialogController()),
        ("item break", () => new ItemBreakDialogController()),
        ("item lock", () => new ItemLockDialogController()),
        ("treasure map", () => new ItemTreasureMapDialogController()),
        ("gamble", () => new GambleDialogController()),
        ("job change", () => new JobChangeDialogController()),
        ("maid", () => new MaidDialogController()),
        ("manufacture", () => new ManufactureDialogController()),
    };

    static readonly Ms2.Formats.Options.WindowAnimationMode[] Modes =
        { Ms2.Formats.Options.WindowAnimationMode.Classic, Ms2.Formats.Options.WindowAnimationMode.Instant };

    HudScene hud;
    UiAssets assets;
    UiModel model;
    Control uiRoot;
    int at, stage, wait, failures, closes;
    UiController c;
    MovieDialog m;
    readonly List<string> noMovie = new(), passed = new(), noX = new();
    readonly ulong startMs = Time.GetTicksMsec();
    int rsLive0, rsLeft0, rsBefore;
    readonly HashSet<string> windowMovies = new();   // the movies of the windows opened
    readonly List<string> rsKept = new();     // cases whose close left the live item count changed
    Dictionary<string, (int Items, int Entries, int Parked)> rsOwned0;         // the live items per movie before the first open

    void Fail(string what) { failures++; GD.Print("dialog close: FAIL " + what); }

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

    // the case: a window, a window animation and a close (X or Escape)
    int Window => at / 4;
    Ms2.Formats.Options.WindowAnimationMode Mode => Modes[at / 2 % 2];
    bool ByEscape => at % 2 == 1;
    string Case => $"{Windows[Window].Name} ({Mode}, {(ByEscape ? "Escape" : "X")})";
    bool EnchantChoice => Window == 0;

    T Get<T>(string field) => (T)typeof(HudScene).GetField(field, Private)!.GetValue(hud);
    void Set(string field, object value) => typeof(HudScene).GetField(field, Private)!.SetValue(hud, value);

    /// <summary>The windows whose vfunc_13 lets Esc pass to the field's Esc (their controllers' EscapeKey, by the client).</summary>
    static readonly HashSet<string> EscPasses = new() { "enchant", "merge option", "treasure map", "gamble", "job change" };

    bool AnyClosableDialogOpen() => (bool)typeof(HudScene).GetMethod("AnyClosableDialogOpen", Private)!.Invoke(hud, null)!;
    void CloseAllDialogs() => typeof(HudScene).GetMethod("CloseAllDialogs", Private)!.Invoke(hud, null);

    bool EscapeKey() =>
        (bool)typeof(HudScene).GetMethod("DialogKeys", Private)!.Invoke(hud,
            new object[] { new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true, Echo = false } })!;

    /// <summary>The window's X: the close button the client's BindCloseButton binds (m_close, m_btnClose, m_closeBtn), else
    /// the first shown display object of the movie whose instance name is one of those or ends in "close" or "closeBtn" (a
    /// movie whose own script answers its X with OnCloseDialog).</summary>
    object FindX()
    {
        var host = m.Host;
        if ((host.Child("m_close") ?? host.Child("m_btnClose") ?? host.Child("m_closeBtn")) is { } bound) return bound;
        var queue = new Queue<object>();
        queue.Enqueue(host.Entity);
        int seen = 0;
        while (queue.Count > 0 && seen++ < 4000)
        {
            var o = queue.Dequeue();
            if (o == null || Ms2.Avm2.Rt.IsNullish(o)) continue;
            if (o != host.Entity && !Ms2.Avm2.Rt.ToBoolean(host.Get(o, "visible"))) continue;
            string name = (host.Get(o, "name") as string ?? "").ToLowerInvariant();
            if (o != host.Entity && (name is "m_close" or "m_btnclose" or "m_closebtn" or "closebtn" or "btnclose" or "m_closebutton" or "m_exit"
                                     || name.EndsWith("_close") || name.EndsWith("closebtn"))) return o;
            int n = (int)Ms2.Avm2.Rt.ToNumber(host.Get(o, "numChildren"));
            for (int i = 0; i < n; i++) queue.Enqueue(host.Invoke(o, "getChildAt", (double)i));
        }
        return null;
    }

    /// <summary>The window's X clicked as the player clicks it.</summary>
    bool ClickX()
    {
        var host = m.Host;
        var button = FindX();
        if (button == null) return false;
        GD.Print($"dialog close: {Case}: X is {host.Get(button, "name")}");
        host.Invoke(button, "dispatchEvent", host.RT.Construct(host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        host.Invoke(button, "dispatchEvent", host.RT.Construct(host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }

    static bool Gone(MovieDialog d) => !IsInstanceValid(d) || d.Released;

    void Finish(string what)
    {
        if (exceptions != null)
        {
            var seen = exceptions.Seen;
            if (seen.Count > 0) Fail($"{seen.Count} script exceptions: {string.Join("; ", seen.Distinct().Take(4))}");
            OS.RemoveLogger(exceptions);
            exceptions = null;
        }
        if (model != null) model.WindowAnimation = null;
        GD.Print($"dialog close: no movie offline for {noMovie.Count} [{string.Join(", ", noMovie.Distinct())}]");
        GD.Print($"dialog close: no X in the movie (closed by Escape or the npc talk) {noX.Distinct().Count()} [{string.Join(", ", noX.Distinct())}]");
        GD.Print("dialog close: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 600_000) { Finish($"timed out at {(at < Windows.Length * 4 ? Case : "the end")} stage {stage}"); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                assets = Get<UiAssets>("assets");
                model = Get<UiModel>("hudModel");
                uiRoot = Get<Control>("uiRoot");
                if (assets == null || model == null || uiRoot == null) { Fail("the HUD has no assets, model or dialog root"); Finish("no HUD"); return; }
                exceptions = new Exceptions();
                OS.AddLogger(exceptions);
                rsLive0 = rsBefore = As3View.RsLive;
                rsLeft0 = As3View.RsLeftAtFree;
                rsOwned0 = As3View.RsOwnedByMovie();
                at = 0; stage = 1;
                return;
            case 1:   // open the case's window as its host does
            {
                if (at > 0)
                {
                    if (As3View.RsLive != rsBefore) rsKept.Add($"{Windows[(at - 1) / 4].Name} {As3View.RsLive - rsBefore:+0;-0}");
                    rsBefore = As3View.RsLive;
                }
                if (at >= Windows.Length * 4)
                {
                    int left = As3View.RsLeftAtFree - rsLeft0;
                    GD.Print($"dialog close: rendering server items {rsLive0} before the first open, {As3View.RsLive} after the last close, {left} left by freed views; closes that changed the count {rsKept.Count} [{string.Join(", ", rsKept.Take(12))}]");
                    if (left != 0) Fail($"the freed windows' views left {left} rendering server items");
                    // a closed window's movie keeps no items; a HUD movie's items move with its display list (a balloon shown,
                    // an exp bar's tick), so one that holds more items with no more entries is what fails
                    var owned = As3View.RsOwnedByMovie();
                    var moved = new List<string>();
                    foreach (var k in owned.Keys.Union(rsOwned0.Keys))
                    {
                        var a = rsOwned0.GetValueOrDefault(k);
                        var b = owned.GetValueOrDefault(k);
                        if (a == b) continue;
                        moved.Add($"{k} items {a.Items} -> {b.Items}, entries {a.Entries} -> {b.Entries}, parked {a.Parked} -> {b.Parked}");
                        if (windowMovies.Contains(k) && !rsOwned0.ContainsKey(k)) Fail($"{k}: the closed window keeps {b.Items} rendering server items");
                        else if (b.Items > a.Items && b.Entries <= a.Entries) Fail($"{k}: {b.Items - a.Items} more rendering server items with no more entries");
                    }
                    GD.Print($"dialog close: live items changed per movie [{string.Join("; ", moved)}]");
                    Finish($"{closes} closes of {Windows.Length} windows by X and Escape, Classic and Instant: {passed.Count} held");
                    return;
                }
                var mode = Mode;
                model.WindowAnimation = () => mode;
                try
                {
                    c = Windows[Window].Make();
                    m = new MovieDialog(assets, c, model, ScreenMode.PixelSize(GetWindow()));
                    windowMovies.Add(c.Movie);
                }
                catch (Exception e) { Fail($"{Case}: the open threw {e.GetBaseException().Message}"); at++; return; }
                if (EnchantChoice) { Set("enchantSelect", c); Set("enchantSelectMovie", m); }
                uiRoot.AddChild(m);
                wait = 0; stage = 2;
                return;
            }
            case 2:   // opened: shown and live, then the close
            {
                if (++wait < OpenFrames) return;
                if (!m.Loaded)
                {
                    noMovie.Add(Windows[Window].Name);
                    m.Host.Unload(); m.QueueFree();
                    if (EnchantChoice) { Set("enchantSelect", null); Set("enchantSelectMovie", null); }
                    at++; stage = 1;
                    return;
                }
                if (c.IsClosed) { Fail($"{Case}: closed right after its open"); at++; stage = 1; return; }
                if (!MovieDialog.Live.Contains(c)) Fail($"{Case}: not in the live list after its open");
                if (!MovieDialog.IsViewShown(m)) Fail($"{Case}: not shown after its open");
                if (ByEscape)
                {
                    if (EscPasses.Contains(Windows[Window].Name))
                    {
                        if (EscapeKey()) Fail($"{Case}: Escape was taken by the dialog key walk (its vfunc_13 lets it pass)");
                        else if (!AnyClosableDialogOpen()) Fail($"{Case}: the HUD counts no closable dialog open (the field's Escape would open the game menu)");
                        else CloseAllDialogs();   // the field's Escape: CUIService::CloseAllDialogs
                    }
                    else if (!EscapeKey()) Fail($"{Case}: Escape on the open window was not taken by it (the game menu would open)");
                }
                else if (!ClickX())
                {
                    // a window the npc talk shows beside it has no X of its own: the talk's close closes it
                    noX.Add(Windows[Window].Name);
                    m.Host.Unload(); m.QueueFree();
                    if (EnchantChoice) { Set("enchantSelect", null); Set("enchantSelectMovie", null); }
                    at++; wait = 0; stage = 4;
                    return;
                }
                closes++;
                wait = 0; stage = 3;
                return;
            }
            case 3:   // closed: released, out of the live list, not shown
            {
                bool done = c.IsClosed && Gone(m);
                if (!done && ++wait < CloseFrames) return;
                int failed = failures;
                if (!c.IsClosed) Fail($"{Case}: the controller is not closed {wait} frames after the close");
                if (!Gone(m)) Fail($"{Case}: the closed window is not released (it stays on screen) {wait} frames after the close");
                if (MovieDialog.Live.Contains(c)) Fail($"{Case}: the closed window's controller is still in the live list");
                if (IsInstanceValid(m) && MovieDialog.IsViewShown(m)) Fail($"{Case}: the closed window still counts as shown");
                if (EnchantChoice && (bool)typeof(HudScene).GetProperty("EnchantSelectOpen", Private)!.GetValue(hud)!)
                    Fail($"{Case}: the HUD still holds the enchant choice open");
                if (failures == failed) passed.Add(Case);
                // a window left on screen goes now, so the next case starts clean
                if (IsInstanceValid(m) && !m.Released) { m.Host.Unload(); m.QueueFree(); }
                if (EnchantChoice) { Set("enchantSelect", null); Set("enchantSelectMovie", null); }
                at++; wait = 0; stage = 4;
                return;
            }
            case 4:   // a few frames between the cases
                if (++wait < 4) return;
                stage = 1;
                return;
        }
    }
}
