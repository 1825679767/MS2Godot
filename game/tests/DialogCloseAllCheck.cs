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
/// Headless check (res://tests/dialog_close_all.tscn), the whole list: every dialog window the offline HUD can open closes,
/// and opens again after each close.
/// <list type="number">
/// <item>The HUD's own routes: every open or toggle of the HUD that takes no argument (its buttons, hotkeys and menu rows
/// call these) is run; each dialog it opens is closed in turn by its X (the movie's close button clicked as the player clicks
/// it: UIDialog::BindCloseButton binds m_close, m_btnClose or m_closeBtn), by Escape as the key goes (the message box layer,
/// the dialog key walk, UIDialog::vfunc_13, then the field's Escape, uichatballoon.cpp:520-547), by its toggle again (a Toggle
/// route: CUIService::ToggleDialog) and by a field move (CUIService::CloseClosableDialogs, uiservice.cpp:1496), and the route
/// opens it again after each close.</item>
/// <item>Every other dialog controller (the windows packets, items, npcs and other windows open with their own data), made
/// with empty arguments and its movie put under the HUD's dialog root as the hosts put it, closed the same ways but the
/// toggle.</item>
/// </list>
/// After each close: the controller is closed, its movie released (UIDialog::vfunc_67 / OnEndClose, uidialog.cpp:607, 893),
/// out of the live list and not shown; with only the open's other windows closed (the HUD's close-all runs after this), the
/// HUD counts no closable dialog (FUN_141274ff0) and the next Escape is not taken by a dead window, so it opens the game menu
/// (the menu is then closed by Escape); no script exception is logged by the close, and a close that throws fails. An always
/// on window (flag 0, opened by a route or made) is passed by the X and Escape ways and closed by the field move. A made
/// controller that is no dialog (IsDialog false) is listed; one that is closed after its open without a close seen fails.
/// While a closable window is up, Escape never opens the game menu. A window whose vfunc_13 lets Escape pass (the enchant,
/// the gamble, ...) closes by the field's Escape with the close-all option on and stays with it off. A not closable window
/// (flag 1, uiservice.cpp:1001) is passed by Escape and by the close-all, and closed by the field move. A window the field
/// move keeps (flag 2, or reopened at the next entry: uiservice.cpp:714-790, 1503) is listed for that case. A window whose
/// movie does not load offline, whose open throws without its data, or a route that opens nothing offline (it needs a server
/// answer or a field) is listed with the reason, not failed.
/// Quits with 0 when all hold, else 1. MS2_DIALOG_CLOSE_ONLY (comma list of route or controller names) limits the run; a
/// controller name also takes the routes named after its window (<see cref="RouteStem"/>).
/// MS2_DIALOG_CLOSE_SIZE (WxH, default 1280x720) runs it at another window size; MS2_DIALOG_BOUNDS_OUT appends one row per
/// window and HUD movie (shown bounds in window pixels, the window, the edges it crosses); MS2_DIALOG_SHOT_DIR saves the screen
/// once per window when the run has a display.
/// MS2_DIALOG_TOUCH opens every window once in a form for fingers and measures it, with no closes (DialogTouchCensus.cs).
/// Its waits count frames, so the list runs it with --fixed-fps 60 and no display (scenes.tsv): every frame is a 60th of a
/// second to the game and none waits for a screen (38 minutes a data set on a 60 Hz display). The movies' getTimer follows
/// those frames too (<see cref="Ms2.Avm2.Flash.Player.TestClock"/>), or a close tween would need more frames the faster they go.
/// </summary>
public partial class DialogCloseAllCheck : Node
{
    public override void _Ready()
    {
        Ms2.Avm2.Flash.Player.TestClock = p => () => p.RT.TimerMs;
        // a headless window is 64x64; MS2_DIALOG_CLOSE_SIZE (WxH) runs the sweep at another window size
        var size = new Vector2I(1280, 720);
        if (System.Environment.GetEnvironmentVariable("MS2_DIALOG_CLOSE_SIZE") is { } wh && wh.Split('x') is [var sw, var sh]
            && int.TryParse(sw, out int w) && int.TryParse(sh, out int hh)) size = new Vector2I(w, hh);
        GetTree().Root.Size = size;
        if (System.Environment.GetEnvironmentVariable("MS2_DIALOG_CLOSE_SESSION") == "1")
        {
            // a session with no connection (its sends return): the windows whose opens need the session's books open over
            // empty ones, as the wiring checks do (CashPremiumHudWiringCheck)
            var session = new Ms2Godot.Net.LiveSession();
            typeof(Ms2Godot.Net.LiveSession).GetField("selfObject", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, 1);
            typeof(Ms2Godot.Net.LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().Root.CallDeferred(Node.MethodName.AddChild, session);
        }
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogCloseAllDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class DialogCloseAllDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int OpenFrames = 24, CloseFrames = 120, MenuFrames = 30;
    /// <summary>With MS2_DIALOG_BOUNDS_OUT: the frames past <see cref="OpenFrames"/> a first open may take to stop moving.</summary>
    const int SettleFrames = 120;

    /// <summary>The HUD's no-argument opens that are no dialog window (a mode, an overlay switch, a harness shot) or that
    /// leave the HUD (the photo mode hides it).</summary>
    static readonly HashSet<string> NotWindows = new()
    {
        "ToggleCursorVisible", "TogglePhotoMode", "TogglePhotoModeAction", "ToggleUgcCamera", "ToggleNametagSymbol",
        "OpenSystemMenu",        // the Escape target itself: checked after every close
        "ToggleCommunityFromMinimap",   // the same window as ToggleCommunity
    };

    enum Close { X, Escape, Toggle, FieldMove }

    sealed class Case
    {
        public string Name;              // the route (HUD method) or the controller type
        public MethodInfo Route;         // null: a controller made directly
        public Type Controller;          // the window's controller type (from the first open)
        public UiController Bare;        // the touch census: the window's movie alone, as this controller loads it
        public bool Counts;              // the touch census: a window on a touch screen, listed also with nothing to press
        public readonly List<Close> Closes = new();
    }

    HudScene hud;
    UiAssets assets;
    UiModel model;
    Control uiRoot;
    readonly List<Case> cases = new();
    int ci, ki, stage, wait, failures, closesDone, reopens;
    UiController c;
    MovieDialog m;
    HashSet<UiController> before;
    int exceptionsAtClose;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly HashSet<Type> seenTypes = new();
    readonly List<string> passed = new();
    readonly SortedDictionary<string, string> listed = new();        // window -> why it is not (fully) checked
    readonly SortedDictionary<string, string> routeOf = new();       // controller type -> the routes that open it
    readonly List<string> noX = new(), escPasses = new(), notClosable = new(), keptByMove = new(), alwaysOn = new(), onCloseUnwired = new();
    string only;

    void Fail(string what) { failures++; if (c != null) failedTypes.Add(c.GetType().Name); GD.Print("dialog close all: FAIL " + what); }
    readonly HashSet<string> failedTypes = new();
    void Note(string what) => GD.Print("dialog close all: " + what);

    /// <summary>The script exceptions the engine logs (it catches those of signal and notification callbacks).</summary>
    sealed partial class Exceptions : Logger
    {
        readonly object sync = new();
        readonly List<string> seen = new();
        public int Count { get { lock (sync) return seen.Count; } }
        public List<string> Since(int n) { lock (sync) return seen.Skip(n).ToList(); }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            var text = (!string.IsNullOrWhiteSpace(rationale) ? rationale : code) ?? "";
            if (text.Contains("Exception")) lock (sync) seen.Add(text.Trim().Split('\n')[0]);
        }
    }

    Exceptions exceptions;

    T Get<T>(string field) => (T)typeof(HudScene).GetField(field, Private)!.GetValue(hud);
    object Call(string method, params object[] args) => typeof(HudScene).GetMethod(method, Private)!.Invoke(hud, args);
    bool AnyClosableDialogOpen() => (bool)Call("AnyClosableDialogOpen");
    static bool IsDialogEntity(UiController d) => d.IsDialogEntity;
    /// <summary>A field move keeps the window: flag 2, or it is opened again at the next entry (DialogGates.CloseClosable).</summary>
    bool KeptByMove(UiController d) => d.KeptAtSceneLeave || d.IsReopenedAtFieldEnter((FieldEnterReopenContext)Call("CurrentFieldEnterReopenContext"));
    bool MenuOpen => Get<SystemMenuController>("systemMenu") is { IsClosed: false };

    /// <summary>Escape as the key goes: a shown message box first, then the dialog key walk, then the field's Escape.</summary>
    void PressEscape()
    {
        if (hud.EscScripted()) return;
        hud.Escape();
    }

    /// <summary>The movies under the tree (the HUD puts its dialogs under its dialog root or a depth slot of it).</summary>
    MovieDialog MovieOf(UiController d)
    {
        MovieDialog found = null;
        void Walk(Node n)
        {
            if (found != null) return;
            if (n is MovieDialog md && md.Host?.Controller == d && !md.Released) { found = md; return; }
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
        }
        Walk(GetTree().Root);
        return found;
    }

    /// <summary>The open dialogs that count: a dialog entity, not closed, not always on (or always on too, for a route's opens).</summary>
    static List<UiController> OpenDialogs(bool alwaysOnToo = false) =>
        MovieDialog.Live.Where(d => IsDialogEntity(d) && !d.IsClosed && (alwaysOnToo || !d.AlwaysOn)).ToList();

    /// <summary>The window's X: the close button BindCloseButton binds (m_close, m_btnClose, m_closeBtn), else the first shown
    /// display object of the movie named like a close button (a movie whose own script answers its X).</summary>
    static object FindX(MovieDialog md)
    {
        var host = md.Host;
        foreach (var n in new[] { "m_close", "m_btnClose", "m_closeBtn" })
            if (host.Child(n) is { } bound && Ms2.Avm2.Rt.ToBoolean(host.Get(bound, "visible"))) return bound;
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

    /// <summary>The windows whose OnCallback closes on "OnClose" (no BindCloseButton name): a shown button named like a close
    /// is pressed as their X. In both data sets the movie wires no button to it, so they are listed apart from the no-X ones.</summary>
    static readonly Dictionary<string, string> OnCloseX = new()
    {
        ["MaidDialogController"] = "uimaiddialog.cpp:209; MaidDialog.onClose calls it, but no listener is ever added (m_cancel runs onCancel)",
        ["ManufactureDialogController"] = "uimanufacturedialog.cpp:283; ManufactureDialog.onClose calls it, but no listener is ever added",
        ["PvPRankingDialogController"] = "uipvprankingdialog.cpp:191; the movie never calls OnClose",
    };

    /// <summary>The windows with no X whose movie has a cancel button instead (a cancel, not a close: it is no X way).</summary>
    static readonly Dictionary<string, string> CancelNotX = new()
    {
        ["ItemMultiOpenBoxDialogController"] = "OnCancel, uiitemmultiopenboxdialog.cpp:118",
        ["QuizOxCreateDialogController"] = "OnCancel, uiquizoxcreatedialog.cpp:130",
        ["NametagSymbolSettingDialogController"] = "onCancel, uinametagsymbolsettingdialog.cpp:181",
    };

    /// <summary>The movie's first shown display object whose name holds "close" (the X of a movie that calls OnClose itself),
    /// and the names of all such objects, shown or not.</summary>
    static object FindNamedClose(MovieDialog md, List<string> names)
    {
        var host = md.Host;
        var queue = new Queue<(object o, bool shown)>();
        queue.Enqueue((host.Entity, true));
        object found = null;
        int seen = 0;
        while (queue.Count > 0 && seen++ < 4000)
        {
            var (o, shown) = queue.Dequeue();
            if (o == null || Ms2.Avm2.Rt.IsNullish(o)) continue;
            bool vis = shown && (o == host.Entity || Ms2.Avm2.Rt.ToBoolean(host.Get(o, "visible")));
            string name = host.Get(o, "name") as string ?? "";
            if (o != host.Entity && name.Contains("close", StringComparison.OrdinalIgnoreCase))
            {
                names.Add(name + (vis ? "" : "(hidden)"));
                if (vis && found == null) found = o;
            }
            int n = (int)Ms2.Avm2.Rt.ToNumber(host.Get(o, "numChildren"));
            for (int i = 0; i < n; i++) queue.Enqueue((host.Invoke(o, "getChildAt", (double)i), vis));
        }
        return found;
    }

    static void Click(MovieDialog md, object button)
    {
        var host = md.Host;
        host.Invoke(button, "dispatchEvent", host.RT.Construct(host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        host.Invoke(button, "dispatchEvent", host.RT.Construct(host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
    }

    /// <summary>The native bag has no movie button: its X is pressed with the mouse, in the window's own pixels.</summary>
    void ClickNativeX(BagWindow bag)
    {
        xName = "the native bag's X";
        const double X = BagWindow.CloseX + BagWindow.CloseWidth / 2.0, Y = BagWindow.CloseY + BagWindow.CloseHeight / 2.0;
        bag.MouseMove(X, Y);
        bag.MouseDown(X, Y);
        bag.MouseUp(X, Y, shift: false);
    }

    void ClickNativeX(SkillWindow book)
    {
        xName = "the native skill window's X";
        const double X = SkillWindow.CloseX + SkillWindow.CloseWidth / 2.0, Y = SkillWindow.CloseY + SkillWindow.CloseHeight / 2.0;
        book.MouseMove(X, Y);
        book.MouseDown(X, Y);
        book.MouseUp(X, Y);
    }

    void ClickNativeX(WorldMapWindow map)
    {
        xName = "the native world map's X";
        var (left, top, width, height) = map.Box(new WorldMapHit(WorldMapSpot.Close));
        map.MouseMove(left + width / 2, top + height / 2);
        map.MouseDown(left + width / 2, top + height / 2);
        map.MouseUp(left + width / 2, top + height / 2, shift: false);
    }

    void ClickNativeX(CharacterWindow window)
    {
        xName = "the native character window's X";
        var b = window.Box(CharacterSpot.Close);
        double x = b.X + b.Width / 2, y = b.Y + b.Height / 2;
        window.MouseMove(x, y);
        window.MouseDown(x, y);
        window.MouseUp(x, y, shift: false);
    }

    void BuildList()
    {
        only = System.Environment.GetEnvironmentVariable("MS2_DIALOG_CLOSE_ONLY");
        var keep = string.IsNullOrEmpty(only) ? null : new HashSet<string>(only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var methods = typeof(HudScene).GetMethods(Any)
            .Where(x => x.DeclaringType == typeof(HudScene) && x.GetParameters().Length == 0 && !x.IsSpecialName
                        && (x.ReturnType == typeof(void) || x.ReturnType == typeof(bool))
                        && (x.Name.StartsWith("Open", StringComparison.Ordinal) || x.Name.StartsWith("Toggle", StringComparison.Ordinal))
                        && !x.Name.EndsWith("Shot", StringComparison.Ordinal) && !NotWindows.Contains(x.Name))
            .ToList();
        var names = methods.Select(x => x.Name).ToHashSet();
        foreach (var x in methods.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            // a harness entry beside the player's own route is the same window
            if (x.Name.EndsWith("Scripted", StringComparison.Ordinal) && names.Contains(x.Name[..^"Scripted".Length])) continue;
            if (keep != null && !keep.Contains(x.Name) && !keep.Contains(RouteStem(x.Name) + "Controller")
                && !keep.Contains(RouteStem(x.Name) + "DialogController")) continue;
            cases.Add(new Case { Name = x.Name, Route = x });
        }
        // the routes that take an argument, with the argument a player's use gives them
        foreach (var x in typeof(DialogCloseAllDriver).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                     .Where(x => (x.Name.StartsWith("Toggle", StringComparison.Ordinal) || x.Name.StartsWith("Open", StringComparison.Ordinal)) && x.GetParameters().Length == 0)
                     .OrderBy(x => x.Name, StringComparer.Ordinal))
            if (keep == null || keep.Contains(x.Name)) cases.Add(new Case { Name = x.Name, Route = x });
        Note($"{cases.Count} HUD routes");
    }

    static HudScene routeHud;

    /// <summary>The friend list's ask (its QueryRequested: the query's OnMessage with result 0 and a mode, here 1, a friend request),
    /// which opens UICommunityQueryDialog (OpenDialog 0x4e4e) through the HUD's own query.</summary>
    static void OpenCommunityQueryAsked() =>
        ((CommunityQueryController)typeof(HudScene).GetMethod("CommunityQuery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(routeHud, null)).OnQuery(0, 1);

    /// <summary>A doll's use (UIFittingDollDialog, OpenDialog 0x4e77 with the doll id; using the doll again closes it): a doll of
    /// an item both data sets have.</summary>
    static void ToggleFittingDoll() => routeHud.OpenFittingDoll(1, id => id == 1 ? new FittingDollView(11000001, false, 1) : null);

    /// <summary>The system menu's options entry (UIGameOptionDialog on its first page, HudScene's own open with page 0).</summary>
    static void OpenGameOptionPage() =>
        typeof(HudScene).GetMethod("OpenGameOption", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(int) })!.Invoke(routeHud, new object[] { 0 });

    /// <summary>
    /// A route's window name: ToggleWorldMap and OpenWorldMapScripted give WorldMap. A limited run naming a controller
    /// (WorldMapController, PvPRankingDialogController) also takes the routes of that name, so the window opens the way the full
    /// sweep opens it; a controller made with empty arguments while a route opens it (a world map with no tables and none of the
    /// HUD's close wiring) is a state no player reaches, and the full sweep never makes one.
    /// </summary>
    static string RouteStem(string route)
    {
        var s = route.StartsWith("Toggle", StringComparison.Ordinal) ? route["Toggle".Length..]
            : route.StartsWith("Open", StringComparison.Ordinal) ? route["Open".Length..] : route;
        return s.EndsWith("Scripted", StringComparison.Ordinal) ? s[..^"Scripted".Length] : s;
    }

    /// <summary>The controllers no route opened: each one made with empty arguments.</summary>
    void AddControllerCases()
    {
        var keep = string.IsNullOrEmpty(only) ? null : new HashSet<string>(only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var types = typeof(UiController).Assembly.GetTypes().Concat(typeof(HudScene).Assembly.GetTypes())
            .Where(t => !t.IsAbstract && typeof(UiController).IsAssignableFrom(t) && !t.ContainsGenericParameters)
            .Distinct().OrderBy(t => t.Name, StringComparer.Ordinal);
        int n = 0;
        foreach (var t in types)
        {
            if (t == typeof(BareWindow) || seenTypes.Contains(t)) continue;
            if (keep != null && !keep.Contains(t.Name)) continue;
            if (OutsideGame.TryGetValue(t.Name, out var why)) { listed[t.Name] = why; continue; }
            cases.Add(new Case { Name = t.Name, Controller = t });
            n++;
        }
        Note($"{n} controllers no route opened offline");
    }

    /// <summary>Controllers the game scene never opens: their windows belong to another scene, which closes them its own way.</summary>
    static readonly Dictionary<string, string> OutsideGame = new()
    {
        ["GuideMovieDialogController"] = "opened only by the character creation (OpenDialog(0x4ea7), uicameraeditdialog.cpp:1290, :1413; closed by :1591 and the movie's own onEscapeKey), not in the game",
    };

    static UiController Make(Type t)
    {
        var ctor = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .OrderBy(k => k.GetParameters().Length).FirstOrDefault();
        if (ctor == null) return null;
        var args = ctor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue
            : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
        return (UiController)ctor.Invoke(args);
    }

    /// <summary>A controller made for its case: the upload window gets the HUD's own UGC manager (its close reports to it,
    /// UgcItemEditDialogController.Close, vfunc_67 @0x141b3cea0), every other one empty arguments.</summary>
    UiController MakeForCase(Type t) =>
        t == typeof(UgcItemEditDialogController) ? new UgcItemEditDialogController((UgcManager)Call("Ugc")) : Make(t);

    /// <summary>The made controllers the open never opens as a dialog, with the way the game opens them.</summary>
    static readonly Dictionary<string, string> NotOpenedAsDialog = new()
    {
        ["BannerAdvertisingDialogController"] = "its OnLoadComplete never calls the dialog's open (uiattendgiftdialog.cpp:658-662); "
            + "the message box layer shows it (MessageBoxLayer.OpenBannerAdvertising, AddRefShow, :673-680), not the dialog walk",
    };

    bool madeUnloaded, openFailed;

    /// <summary>Open the case's window: run its route, or make its controller and put its movie under the dialog root.</summary>
    bool Open(Case k, out string why)
    {
        why = null;
        c = null; m = null;
        madeUnloaded = false; openFailed = false;
        before = OpenDialogs(true).ToHashSet();
        try
        {
            if (k.Route != null) k.Route.Invoke(hud, null);
            else
            {
                var made = k.Bare ?? MakeForCase(k.Controller);
                if (made == null) { why = "no constructor"; return false; }
                if (string.IsNullOrEmpty(made.Movie)) { why = "no movie (not a window)"; return false; }
                c = made;
                made.Unloaded += () => madeUnloaded = true;   // a close seen (0/1 -> 2), not the made state (2)
                m = new MovieDialog(assets, made, model, ScreenMode.PixelSize(GetWindow()));
                uiRoot.AddChild(m);
            }
        }
        catch (Exception e) { why = "the open threw without its data: " + e.GetBaseException().GetType().Name + " " + e.GetBaseException().Message; return false; }
        return true;
    }

    /// <summary>After the open frames: the window the open showed (the route's first new shown dialog of the case's type).</summary>
    bool Opened(Case k, out string why)
    {
        why = null;
        if (k.Route == null)
        {
            if (!m.Loaded) { why = "no movie offline"; return false; }
            if (k.Bare != null) return true;
            if (!IsDialogEntity(c)) { why = "not a dialog (IsDialog false: no open state, no close)"; return false; }
            if (c.IsClosed && madeUnloaded) { why = "closed itself right after its open (it waits for its data)"; return false; }
            if (c.IsClosed && NotOpenedAsDialog.TryGetValue(c.GetType().Name, out var how)) { why = "not opened as a dialog: " + how; return false; }
            if (c.IsClosed) { Fail($"{CaseName}: the open never opened it (closed with no close seen)"); openFailed = true; return false; }
            return true;
        }
        // a route's opens: the always-on ones too (after the others: a route's own window comes first)
        var fresh = OpenDialogs(true).Where(d => !before.Contains(d) && d.EntityShown).OrderBy(d => d.AlwaysOn).ToList();
        if (k.Controller != null) fresh = fresh.Where(d => d.GetType() == k.Controller).ToList();
        else if (fresh.Count > 1)
        {
            // the route's own window (ToggleFittingDoll: the doll) before the windows its open side-opens: the doll's
            // OnLoadComplete opens the inventory (uifittingdolldialog.cpp:271-285) and its close (vfunc_67, :206-213) leaves
            // it open, so a companion read as the case's window would fail the route's Toggle close, which closes the doll
            // only; a route whose own window is not among its opens keeps the first one, as before
            var stem = RouteStem(k.Name);
            int own = fresh.FindIndex(d => d.GetType().Name == stem + "Controller" || d.GetType().Name == stem + "DialogController");
            if (own > 0)
            {
                var w = fresh[own];
                Note($"{k.Name}: the route's own window {w.GetType().Name} checked before {fresh[0].GetType().Name}, which its open showed first");
                fresh.RemoveAt(own); fresh.Insert(0, w);
            }
        }
        if (fresh.Count == 0) { why = k.Controller == null ? "opened no dialog offline" : "did not open " + k.Controller.Name + " again"; return false; }
        c = fresh[0];
        m = MovieOf(c);
        if (m == null) { why = $"{c.GetType().Name}: no movie node found"; return false; }
        return true;
    }

    void PlanCloses(Case k)
    {
        k.Closes.Clear();
        if (c.AlwaysOn)
        {
            // flag 0: no X and no Escape (the dialog walk and the close-all pass it, DialogGates), but the field move's
            // CloseClosableDialogs closes every dialog it does not keep (uiservice.cpp:1496-1510)
            k.Closes.Add(Close.FieldMove);
            return;
        }
        k.Closes.Add(Close.X);
        k.Closes.Add(Close.Escape);
        if (k.Route != null && k.Route.Name.StartsWith("Toggle", StringComparison.Ordinal)) k.Closes.Add(Close.Toggle);
        k.Closes.Add(Close.FieldMove);
    }

    string CaseName => $"{cases[ci].Name}{(cases[ci].Route != null && c != null ? " -> " + c.GetType().Name : "")} ({(ki >= 0 && ki < cases[ci].Closes.Count ? cases[ci].Closes[ki].ToString() : "open")})";

    void DropWindow()
    {
        if (c != null && !c.IsClosed) { try { c.CloseAtOnce(); } catch (Exception) { } }
        if (m != null && IsInstanceValid(m) && !m.Released) { m.Host.Unload(); m.QueueFree(); }
    }

    /// <summary>Everything closed between the cases (the HUD's close-all and the game menu), so each case starts clean.</summary>
    void Clean()
    {
        foreach (var d in OpenDialogs()) { try { d.CloseAtOnce(); } catch (Exception) { } }
        Call("CloseAllDialogs");
        if (Get<SystemMenuController>("systemMenu") is { IsClosed: false } menu) menu.Close();
    }

    /// <summary>One close of the open window, by its way. False when the way does not apply (no X).</summary>
    bool DoClose(Close how)
    {
        switch (how)
        {
            case Close.X:
                if (c is InventoryController { Native: BagWindow bag }) { ClickNativeX(bag); return true; }
                if (c is SkillBookTreeController { Native: SkillWindow book }) { ClickNativeX(book); return true; }
                if (c is MyInfoController { Native: CharacterWindow own }) { ClickNativeX(own); return true; }
                if (c is WorldMapController { Native: WorldMapWindow map }) { ClickNativeX(map); return true; }
                var x = FindX(m);
                if (x == null && OnCloseX.TryGetValue(c.GetType().Name, out var cite))
                {
                    var names = new List<string>();
                    x = FindNamedClose(m, names);
                    if (x == null) { onCloseUnwired.Add($"{c.GetType().Name} ({cite}; named close: [{string.Join(", ", names)}])"); return false; }
                }
                if (x == null) return false;
                xName = m.Host.Get(x, "name") as string;
                Click(m, x);
                return true;
            case Close.Escape:
                // the option's default (off): the walk's vfunc_13 closes the window, or lets the key pass to the field's
                // Escape, which then only returns (uichatballoon.cpp:537-541); stage 3 presses again with the option on
                PressEscapeWith(false);
                return true;
            case Close.Toggle:
                cases[ci].Route.Invoke(hud, null);
                return true;
            case Close.FieldMove:
                Call("CloseClosableDialogs");
                return true;
        }
        return false;
    }

    /// <summary>DoClose; a close that throws fails the case (the window is dropped and the next case runs).</summary>
    bool TryClose(Close how, out bool threw)
    {
        threw = false;
        try { return DoClose(how); }
        catch (Exception e)
        {
            var b = e.GetBaseException();
            Fail($"{CaseName}: the {how} close threw: {b.GetType().Name} {b.Message}");
            threw = true;
            DropWindow();
            NextCase();
            return false;
        }
    }

    /// <summary>Escape with the close-all option (InterfaceOption.EnableCloseAllDlg) set as given for the press. While a closable
    /// window is up the game menu must not open; a window the HUD does not count as closable lets the field open it.</summary>
    void PressEscapeWith(bool closeAll)
    {
        var options = GameOptions.Current.InterfaceOption;
        bool closable = AnyClosableDialogOpen();
        bool was = options.EnableCloseAllDlg;
        options.EnableCloseAllDlg = closeAll;
        try { PressEscape(); }
        finally { options.EnableCloseAllDlg = was; }
        if (closable && MenuOpen) Fail($"{CaseName}: Escape opened the game menu while a closable dialog was up");
        if (!closable && !c.NotClosable) Fail($"{CaseName}: the HUD counts no closable dialog with the window up (the field's Escape opens the game menu)");
    }

    bool escRetried, asked;
    string xName;
    readonly List<string> askBoxes = new();

    /// <summary>Whether the close should close the window, by the client's rules for that way.</summary>
    bool Closes(Close how) => how switch
    {
        Close.Escape => !c.NotClosable,                                   // the walk's vfunc_13, else the field's close-all
        Close.FieldMove => !KeptByMove(c),
        _ => true,
    };

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 1_400_000) { Finish($"timed out at {(ci < cases.Count ? CaseName : "the end")} stage {stage}"); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                routeHud = h;
                assets = Get<UiAssets>("assets");
                model = Get<UiModel>("hudModel");
                uiRoot = Get<Control>("uiRoot");
                if (assets == null || model == null || uiRoot == null) { Fail("the HUD has no assets, model or dialog root"); Finish("no HUD"); return; }
                exceptions = new Exceptions();
                OS.AddLogger(exceptions);
                BuildList();
                StartTouchCensus();
                Shot("hud");
                foreach (var hm in h.FindChildren("*", "", true, false).OfType<MovieDialog>())
                    if (hm.Visible && hm.Host?.Controller is { } hc) Bounds("hud", hc, hm);
                Clean();
                ci = 0; ki = -1; wait = 0; stage = 1;
                return;
            case 1:   // open (ki == -1: the first open; else the reopen before close ki)
            {
                if (ci >= cases.Count)
                {
                    if (!addedControllers) { addedControllers = true; AddControllerCases(); stage = 1; return; }
                    if (OpenOnly && !addedBare) { addedBare = true; AddBareCases(); stage = 1; return; }
                    Finish($"{closesDone} closes, {reopens} reopens over {passedWindows.Count} windows");
                    return;
                }
                if (++wait < 4) return;
                var k = cases[ci];
                exceptionsAtClose = exceptions.Count;
                if (!Open(k, out var why))
                {
                    if (ki < 0) { listed[k.Name] = why; NextCase(); }
                    else { Fail($"{CaseName}: the reopen failed: {why}"); NextCase(); }
                    return;
                }
                wait = 0; stage = 2;
                return;
            }
            case 2:   // opened
            {
                if (++wait < OpenFrames) return;
                var k = cases[ci];
                if (!Opened(k, out var why))
                {
                    if (MessageBoxLayer.Instance?.Controller is { IsIdle: false } boxLayer)
                    {
                        // the route showed a box and no window (the UGC terms box before an upload): the box is answered by
                        // its Escape here, or it stays up into the next window's case and reads as that window's close ask
                        string text = MessageBoxQueue.Current()?.Msg ?? "";
                        why += $" (it showed a box: {(text.Length > 30 ? text[..30] : text)}, closed by its Escape)";
                        boxLayer.InputGraceMs = 0;
                        if (!boxLayer.ProcessKey("escape")) Fail($"{CaseName}: the box the route showed did not take Escape");
                    }
                    if (openFailed) { DropWindow(); NextCase(); return; }
                    if (ki < 0) listed[k.Name] = why;
                    // a controller made with empty arguments (no route opens it offline) whose reopen closes itself (a close
                    // seen) without its data: its first open is checked, its reopen is listed
                    else if (k.Route == null && why.StartsWith("closed itself", StringComparison.Ordinal))
                        listed[k.Name] = $"made without its data: the reopen after the {k.Closes[ki - 1]} close {why}";
                    else Fail($"{CaseName}: the reopen after the {k.Closes[ki - 1]} close failed: {why}");
                    DropWindow();
                    NextCase();
                    return;
                }
                if (ki < 0)
                {
                    if (!BoxSettled(m) && wait < OpenFrames + SettleFrames) return;
                    if (OpenOnly && wait < TouchFrames) return;
                    var newExc = exceptions.Since(exceptionsAtClose);
                    if (newExc.Count > 0 && k.Route == null && !OpenOnly) { listed[k.Name] = "the open threw without its data: " + newExc[0]; DropWindow(); NextCase(); return; }
                    if (newExc.Count > 0 && !OpenOnly) Fail($"{k.Name}: {newExc.Count} script exceptions at the open: {string.Join("; ", newExc.Distinct().Take(3))}");
                    k.Controller ??= c.GetType();
                    // the shot waits some process frames: the last drawn frame can still be the one before the window's
                    // first draw (the skill book tree showed only the HUD)
                    string shown = k.Bare != null ? k.Name : c.GetType().Name;
                    if (ShotWanted(shown) && ++shotWait <= ShotFrames) return;
                    shotWait = 0;
                    Bounds("open", c, m);
                    Shot(shown);
                    if (OpenOnly)
                    {
                        TouchRow(c, m);
                        FieldRows(c, m);
                        seenTypes.Add(k.Bare != null ? k.Controller : c.GetType());
                        passedWindows.Add(k.Name);
                        DropWindow();
                        Clean();
                        NextCase();
                        return;
                    }
                    seenTypes.Add(c.GetType());
                    if (k.Route != null) routeOf[c.GetType().Name] = routeOf.TryGetValue(c.GetType().Name, out var r) ? r + ", " + k.Name : k.Name;
                    if (c.NotClosable) notClosable.Add(c.GetType().Name);
                    if (KeptByMove(c)) keptByMove.Add(c.GetType().Name);
                    if (c.AlwaysOn) alwaysOn.Add(c.GetType().Name);
                    PlanCloses(k);
                    ki = 0;
                }
                else reopens++;
                if (!MovieDialog.Live.Contains(c)) Fail($"{CaseName}: not in the live list after its open");
                if (!MovieDialog.IsViewShown(m)) Fail($"{CaseName}: not shown after its open");
                exceptionsAtClose = exceptions.Count;
                escRetried = false;
                asked = false;
                if (!TryClose(k.Closes[ki], out bool threw))
                {
                    if (threw) return;
                    // no X: the next way runs on this same open (dropping the window here would unload a movie whose close
                    // is still running, e.g. the roulette's hide, uirewardnotify.cpp:882-893, closed by its onHideComplete)
                    if (!OnCloseX.ContainsKey(c.GetType().Name)) noX.Add(c.GetType().Name);
                    if (++ki >= k.Closes.Count) { DropWindow(); NextCase(); return; }
                    if (!TryClose(k.Closes[ki], out threw))
                    {
                        if (!threw) { Fail($"{CaseName}: no close way applies"); DropWindow(); NextCase(); }
                        return;
                    }
                }
                closesDone++;
                wait = 0; stage = 3;
                return;
            }
            case 3:   // closed (or kept, by the way's rule)
            {
                var k = cases[ci];
                var how = k.Closes[ki];
                bool want = Closes(how);
                bool gone = c.IsClosed && (!IsInstanceValid(m) || m.Released);
                if (!asked && !gone && wait >= 6 && MessageBoxLayer.Instance?.Controller is { IsIdle: false } layer)
                {
                    // the window's close asks first (a type 1 box: UIStoreDialog's vfunc_71, uistatuseventlistener.cpp:578-588;
                    // UITriggerEditorDialog's vfunc_13, uitriggereditordialog.cpp:382-386; the observer's exit ask): OK (Enter)
                    // answers 0, which closes the window; a way that keeps the window is answered by the box's Escape (cancel)
                    asked = true;
                    var box = MessageBoxQueue.Current();
                    string text = box?.Msg ?? "";
                    askBoxes.Add($"{c.GetType().Name} ({how}, box type {box?.Type}: {(text.Length > 30 ? text[..30] : text)})");
                    layer.InputGraceMs = 0;
                    if (!layer.ProcessKey(want ? "enter" : "escape")) Fail($"{CaseName}: the close's ask box did not take {(want ? "Enter" : "Escape")}");
                    wait = 0;
                    return;
                }
                if (want && !gone && ++wait < (how == Close.Escape && !escRetried && !asked ? 30 : CloseFrames)) return;
                if (!want && ++wait < 10) return;
                if (how == Close.Escape && want && !gone && !escRetried && !asked)
                {
                    // vfunc_13 let Escape pass (the window stayed with the option off, and the menu did not open): the
                    // field's close-all closes it with the option on
                    escRetried = true;
                    escPasses.Add(c.GetType().Name);
                    PressEscapeWith(true);
                    wait = 0;
                    return;
                }
                escRetried = false;
                if (MessageBoxLayer.Instance?.Controller is { IsIdle: false }) Fail($"{CaseName}: a message box is still up after the close{(asked ? " and its answer" : "")}");
                asked = false;
                int failed = failures;
                if (want)
                {
                    if (!c.IsClosed) Fail($"{CaseName}: the controller is not closed {wait} frames after the close{(how == Close.X ? $" (the X pressed: {xName})" : "")}");
                    if (IsInstanceValid(m) && !m.Released) Fail($"{CaseName}: the closed window is not released (it stays on screen)");
                    if (MovieDialog.Live.Contains(c)) Fail($"{CaseName}: the closed window's controller is still in the live list");
                    if (IsInstanceValid(m) && MovieDialog.IsViewShown(m)) Fail($"{CaseName}: the closed window still counts as shown");
                    var left = OpenDialogs().Where(d => d.GetType() == c.GetType()).ToList();
                    if (left.Count > 0) Fail($"{CaseName}: {left.Count} dialog(s) of the window still open after its close");
                }
                else if (c.IsClosed) Fail($"{CaseName}: closed, though the client keeps it for this way");
                var exc = exceptions.Since(exceptionsAtClose);
                if (exc.Count > 0) Fail($"{CaseName}: {exc.Count} script exceptions at the close: {string.Join("; ", exc.Distinct().Take(3))}");
                if (failures == failed) passed.Add(CaseName);
                passedWindows.Add(k.Name);
                DropWindow();
                // only the route's companion windows (the other dialogs its open showed) are closed here: the HUD's
                // close-all runs after the Escape check, so a dead window or a stale HUD flag shows in stage 4
                foreach (var d in OpenDialogs().Where(d => d != c && !before.Contains(d))) { try { d.CloseAtOnce(); } catch (Exception) { } }
                wait = 0; stage = 4;
                return;
            }
            case 4:   // the next Escape with nothing open opens the game menu (no dead window takes it); Escape closes it
            {
                if (++wait < 6) return;
                var open = OpenDialogs().Where(d => !d.NotClosable).ToList();
                if (open.Count > 0 || AnyClosableDialogOpen())
                {
                    Note($"{CaseName}: still open before the menu Escape: {string.Join(", ", open.Select(d => d.GetType().Name))}{(open.Count == 0 ? " (a HUD flag)" : "")}");
                    Fail($"{CaseName}: a closable dialog is still counted open after the close (only the open's other windows closed)");
                    Clean();
                    AdvanceClose();
                    return;
                }
                bool box = MessageBoxLayer.Instance?.Controller is { IsIdle: false };
                bool took = hud.EscScripted();
                if (!took) hud.Escape();
                if (!MenuOpen)
                {
                    var shown = MovieDialog.Live.Where(d => d.EntityShown && !d.IsClosed).Select(d => d.GetType().Name + (d.AlwaysOn ? "(on)" : d.NotClosable ? "(1)" : ""));
                    Fail($"{CaseName}: the next Escape with no dialog open did not open the game menu ({(box ? "a message box is up" : took ? "the dialog key walk took it" : "the field's Escape returned")}; shown: {string.Join(", ", shown)})");
                }
                wait = 0; stage = 5;
                return;
            }
            case 5:
            {
                if (++wait < MenuFrames) return;
                if (MenuOpen)
                {
                    PressEscape();
                    if (MenuOpen && wait < MenuFrames * 3) return;
                    if (MenuOpen) Fail($"{CaseName}: Escape did not close the game menu");
                }
                Clean();
                AdvanceClose();
                return;
            }
        }
    }

    bool addedControllers;
    readonly HashSet<string> passedWindows = new();

    void AdvanceClose()
    {
        ki++;
        wait = 0; stage = 1;
        if (ki >= cases[ci].Closes.Count) NextCase();
    }

    void NextCase()
    {
        ci++; ki = -1; wait = 0; stage = 1;
        c = null; m = null;
        Clean();
    }

    readonly string boundsOut = System.Environment.GetEnvironmentVariable("MS2_DIALOG_BOUNDS_OUT");
    readonly HashSet<string> boundsSeen = new();

    /// <summary>
    /// MS2_DIALOG_BOUNDS_OUT: one TSV row per opened window and per HUD movie at the start: the movie entity's bounds in
    /// window pixels and the window edges it passes by more than 2 pixels (the inside-the-screen census at a window size).
    /// </summary>
    void Bounds(string kind, UiController dc, MovieDialog md)
    {
        if (boundsOut == null || md?.Host?.Entity is not Ms2.Avm2.Flash.AsDisplayObject e || md.View == null) return;
        string name = dc.GetType().Name;
        if (!boundsSeen.Add(kind + name)) return;
        // the shown content only: GetBounds also holds hidden children (closed tabs, tooltips, popups not raised)
        var b = Shown(e, e.Parent?.ToGlobalMatrix() ?? Ms2.Avm2.Flash.Mat.Identity);
        if (b.IsEmpty) return;
        var xf = md.View.GetGlobalTransformWithCanvas();
        var tl = xf * new Vector2((float)b.X, (float)b.Y);
        var br = xf * new Vector2((float)(b.X + b.W), (float)(b.Y + b.H));
        var win = ScreenMode.PixelSize(GetWindow());
        string edges = (tl.X < -2 ? "L" : "") + (tl.Y < -2 ? "T" : "") + (br.X > win.X + 2 ? "R" : "") + (br.Y > win.Y + 2 ? "B" : "");
        System.IO.File.AppendAllText(boundsOut,
            $"{kind}\t{name}\t{tl.X:F0}\t{tl.Y:F0}\t{br.X - tl.X:F0}\t{br.Y - tl.Y:F0}\t{win.X}x{win.Y}\t{(edges.Length == 0 ? "in" : edges)}\n");
    }

    object settleOf;
    Ms2.Avm2.Flash.RectD settleBox;
    int settleSame;

    /// <summary>
    /// With MS2_DIALOG_BOUNDS_OUT: whether the window's shown box held still over the last 3 frames, so the census reads the
    /// window where it rests, not a frame of its open tween (a time-based tween is still running 24 frames in on a fast
    /// headless run). Without a census every open counts as settled.
    /// </summary>
    bool BoxSettled(MovieDialog md)
    {
        if (boundsOut == null || md?.Host?.Entity is not Ms2.Avm2.Flash.AsDisplayObject e) return true;
        var b = Shown(e, e.Parent?.ToGlobalMatrix() ?? Ms2.Avm2.Flash.Mat.Identity);
        if (!ReferenceEquals(settleOf, e)) { settleOf = e; settleBox = b; settleSame = 0; return false; }
        bool same = b.IsEmpty == settleBox.IsEmpty && Math.Abs(b.X - settleBox.X) < 0.5 && Math.Abs(b.Y - settleBox.Y) < 0.5
                    && Math.Abs(b.W - settleBox.W) < 0.5 && Math.Abs(b.H - settleBox.H) < 0.5;
        settleBox = b;
        settleSame = same ? settleSame + 1 : 0;
        return settleSame >= 3;
    }

    readonly string shotDir = System.Environment.GetEnvironmentVariable("MS2_DIALOG_SHOT_DIR");

    const int ShotFrames = 40;
    int shotWait;

    bool ShotWanted(string name) => shotDir != null && DisplayServer.GetName() != "headless" && !boundsSeen.Contains("shot" + name);

    /// <summary>MS2_DIALOG_SHOT_DIR (with a window): the screen as drawn, once per name (the HUD, each window at its first open).</summary>
    void Shot(string name)
    {
        if (!ShotWanted(name) || !boundsSeen.Add("shot" + name)) return;
        GetViewport().GetTexture().GetImage()?.SavePng(System.IO.Path.Combine(shotDir, name + ".png"));
    }

    /// <summary>
    /// The stage bounds of what is shown under <paramref name="o"/>: visible leaves only (a hidden branch adds nothing),
    /// clipped as drawn: by a timeline mask layer (the siblings up to its clip depth), a script mask and a scroll rect
    /// (its children shifted by its x,y, then clipped to 0,0 to its size in the object's own space). A leaf with NaN or
    /// far-off bounds (a stale tween or an unset position, e.g. -1498244224) adds nothing.
    /// </summary>
    static Ms2.Avm2.Flash.RectD Shown(Ms2.Avm2.Flash.AsDisplayObject o, Ms2.Avm2.Flash.Mat parent)
    {
        if (!o.IsVisible || o.ClipDepth != null || o.MaskOwner != null) return Ms2.Avm2.Flash.RectD.None;   // masks are not drawn
        var m = o.Matrix.Then(parent);
        Ms2.Avm2.Flash.RectD r;
        if (o is not Ms2.Avm2.Flash.AsContainer c || c.Children.Count == 0)
        {
            var lb = o.LocalBounds();
            r = lb.IsEmpty ? lb : Sane(m.Apply(lb));
        }
        else
        {
            r = Ms2.Avm2.Flash.RectD.None;
            // a scroll rect shows its children shifted by (-x,-y), then clipped to its size (below)
            var cm = o.ScrollRect is { } so ? new Ms2.Avm2.Flash.Mat(1, 0, 0, 1, -so.X, -so.Y).Then(m) : m;
            var kids = c.Children;
            for (int i = 0; i < kids.Count; i++)
            {
                var ch = kids[i];
                if (ch.ClipDepth is not { } clip || clip <= 0) { r = r.Union(Shown(ch, cm)); continue; }
                // a mask layer: the siblings above it up to its clip depth show only inside it
                var mask = Sane(cm.Apply(ch.Matrix.Apply(ch.LocalBounds())));
                var under = Ms2.Avm2.Flash.RectD.None;
                int k = i + 1;
                for (; k < kids.Count && kids[k].Depth <= clip; k++) under = under.Union(Shown(kids[k], cm));
                r = r.Union(Clip(under, mask));
                i = k - 1;
            }
        }
        if (o.ScrollRect is { } sr) r = Clip(r, Sane(m.Apply(new Ms2.Avm2.Flash.RectD(0, 0, sr.W, sr.H))));
        if (o.MaskObject is { } mo && mo.MaskOwner == o) r = Clip(r, Sane(mo.ToGlobalMatrix().Apply(mo.LocalBounds())));
        return r;
    }

    static Ms2.Avm2.Flash.RectD Sane(Ms2.Avm2.Flash.RectD b) =>
        b.IsEmpty || !(Math.Abs(b.X) < 1e6 && Math.Abs(b.Y) < 1e6 && b.W < 1e6 && b.H < 1e6) ? Ms2.Avm2.Flash.RectD.None : b;

    static Ms2.Avm2.Flash.RectD Clip(Ms2.Avm2.Flash.RectD a, Ms2.Avm2.Flash.RectD b)
    {
        if (a.IsEmpty || b.IsEmpty) return Ms2.Avm2.Flash.RectD.None;
        double x0 = Math.Max(a.X, b.X), y0 = Math.Max(a.Y, b.Y), x1 = Math.Min(a.X + a.W, b.X + b.W), y1 = Math.Min(a.Y + a.H, b.Y + b.H);
        return x1 <= x0 || y1 <= y0 ? Ms2.Avm2.Flash.RectD.None : new Ms2.Avm2.Flash.RectD(x0, y0, x1 - x0, y1 - y0);
    }

    void Finish(string what)
    {
        if (exceptions != null) { OS.RemoveLogger(exceptions); exceptions = null; }
        Note($"routes: {string.Join("; ", routeOf.Select(kv => kv.Key + " <- " + kv.Value))}");
        Note($"no X in the movie {noX.Distinct().Count()} [{string.Join(", ", noX.Distinct().Select(n => CancelNotX.TryGetValue(n, out var cn) ? $"{n} (a cancel button only: {cn})" : n))}]");
        Note($"OnClose handled, no movie button wired to it (closed by the other ways) {onCloseUnwired.Distinct().Count()} [{string.Join("; ", onCloseUnwired.Distinct())}]");
        Note($"Escape passed by its vfunc_13 (closed by the field's close-all) {escPasses.Distinct().Count()} [{string.Join(", ", escPasses.Distinct())}]");
        Note($"closes that ask first (answered by the box) {askBoxes.Distinct().Count()} [{string.Join(", ", askBoxes.Distinct())}]");
        Note($"not closable (flag 1) {notClosable.Distinct().Count()} [{string.Join(", ", notClosable.Distinct())}]");
        Note($"kept by a field move {keptByMove.Distinct().Count()} [{string.Join(", ", keptByMove.Distinct())}]");
        Note($"always on (flag 0): Escape passes it; the field move closes it (checked by the move only) {alwaysOn.Distinct().Count()} [{string.Join(", ", alwaysOn.Distinct())}]");
        Note($"listed, not checked {listed.Count}:");
        foreach (var kv in listed) Note($"  listed {kv.Key}: {kv.Value}");
        // the census: every controller with its client type name (the client's class is "UI" + the name) and what the sweep did with it
        foreach (var t in typeof(UiController).Assembly.GetTypes().Concat(typeof(HudScene).Assembly.GetTypes())
                     .Where(t => !t.IsAbstract && typeof(UiController).IsAssignableFrom(t) && !t.ContainsGenericParameters)
                     .Distinct().OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            string type;
            try { type = Make(t)?.TypeName ?? "?"; } catch (Exception) { type = "?"; }
            string state = failedTypes.Contains(t.Name) ? "failed" : seenTypes.Contains(t) ? "closes"
                : listed.TryGetValue(t.Name, out var why) ? "listed: " + why : "not reached";
            Note($"census {t.Name} {type} {state}");
        }
        Note((failures == 0 ? "OK " : $"FAIL ({failures}) ") + what);
        if (Ms2Godot.Net.LiveSession.Instance != null) typeof(Ms2Godot.Net.LiveSession).GetProperty("Instance")!.SetValue(null, null);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }
}
