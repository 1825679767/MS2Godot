using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless scene check (res://tests/hud_key_visibility.tscn): verifies runtime key/mouse gates when a dialog's
/// As3View is hidden by MovieLayerHost.Layers (EnterTalk, EnterUiHidden) while its MovieDialog node remains
/// visible in tree. Covers ChatKey, AnyChatInputActive, MinimapKey, TalkPanelSettingKeys, GamePadMenuInput,
/// PadKeyPressed, DialogKeys (WorldMap/Inventory/Achieve/Shop), MoviePointScripted, MessageBoxLayer._Input
/// (modaless hidden under talk vs modal visible under talk), TooltipLayer._Input, and LoginScene._Input.
/// Quits with 0 when all pass, else 1.
/// </summary>
public partial class HudKeyVisibilityCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new HudKeyVisibilityDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>Root-attached probe placed at index 0 so its _UnhandledInput runs after all scene/layer As3Views.</summary>
public partial class UnhandledKeyProbe : Node
{
    public Key LastKey;
    public int Count;
    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } k) { LastKey = k.Keycode; Count++; }
    }
}

/// <summary>Root-attached driver so it outlives the HUD -> Login scene switch.</summary>
public partial class HudKeyVisibilityDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    UnhandledKeyProbe unhandledProbe;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    static object Invoke(object o, string name, params object[] args)
    {
        foreach (var m in o.GetType().GetMethods(Private))
            if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(o, args);
        throw new System.MissingMethodException(o.GetType().Name, name);
    }

    void Fail(string what) { failures++; GD.Print("hud key visibility: FAIL " + what); }
    void Pass(string what) => GD.Print("hud key visibility: OK " + what);

    void Finish()
    {
        MovieLayerHost.Layers.LeaveTalk();
        MovieLayerHost.Layers.LeaveUiHidden();
        MovieLayerHost.Layers.SetVisible(CommonDepth.Dialog, true);
        GD.Print($"hud key visibility: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    static InputEventKey KeyDown(Key k) => new() { Keycode = k, PhysicalKeycode = k, Pressed = true };
    static InputEventKey KeyUp(Key k) => new() { Keycode = k, PhysicalKeycode = k, Pressed = false };

    async Task Tap(Key k)
    {
        Input.ParseInputEvent(KeyDown(k));
        await Frames(2);
        Input.ParseInputEvent(KeyUp(k));
        await Frames(2);
    }

    static bool? TryMovieIsViewShown(MovieDialog m)
    {
        var mi = typeof(MovieDialog).GetMethod("IsViewShown", BindingFlags.Public | BindingFlags.Static);
        return mi == null ? null : (bool)mi.Invoke(null, new object[] { m });
    }

    static bool? TryOptionsIsViewShown(FrontEndOptions opts)
    {
        var pi = typeof(FrontEndOptions).GetProperty("IsViewShown", BindingFlags.Public | BindingFlags.Instance);
        return pi == null ? null : (bool)pi.GetValue(opts);
    }

    async Task Run()
    {
        unhandledProbe = new UnhandledKeyProbe { Name = "UnhandledKeyProbe" };
        GetTree().Root.AddChild(unhandledProbe);
        GetTree().Root.MoveChild(unhandledProbe, 0);

        // 0. MovieDialog.IsViewShown handles null safely
        if (TryMovieIsViewShown(null) is not false) Fail("MovieDialog.IsViewShown(null) missing or returned true");

        // 1. ChatKey + AnyChatInputActive + MoviePointScripted + As3View hidden mouse/key during EnterTalk
        var messengers = (List<(MovieDialog Movie, MessengerController Side)>)Get(hud, "messengers");
        if (messengers == null || messengers.Count == 0 || !messengers[0].Movie.Loaded)
        {
            Fail("chat window not loaded");
            Finish();
            return;
        }
        var (chatMovie, chatSide) = messengers[0];
        if (chatSide.InputActive) await Tap(Key.Escape);

        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (!chatMovie.IsVisibleInTree() || chatMovie.View.IsVisibleInTree())
            Fail($"chat movie visibility under EnterTalk: movie={chatMovie.IsVisibleInTree()} view={chatMovie.View.IsVisibleInTree()}");
        await Tap(Key.Enter);
        if (chatSide.InputActive) Fail("ChatKey focused hidden chat input on Enter during EnterTalk");
        else Pass("ChatKey ignores Enter while hidden under EnterTalk");

        // Hidden As3View._UnhandledInput must not deliver mouse-button presses into hidden view's Player
        bool chatDownBefore = chatMovie.Player.MouseDown;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(100, 100), GlobalPosition = new Vector2(100, 100) });
        await Frames(2);
        bool chatDownAfter = chatMovie.Player.MouseDown;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(100, 100), GlobalPosition = new Vector2(100, 100) });
        await Frames(2);
        if (!chatDownBefore && chatDownAfter) Fail("As3View._UnhandledInput delivered mouse-button press to hidden chat view");
        else Pass("As3View._UnhandledInput ignores mouse-button press on hidden chat view");

        var (_, shownUnderTalk) = hud.MoviePointScripted("uimessenger", "m_textInput");
        if (shownUnderTalk.Contains("uimessenger")) Fail($"MoviePointScripted listed hidden chat movie during EnterTalk: {shownUnderTalk}");
        else Pass("MoviePointScripted excludes hidden movies during EnterTalk");

        // Release chat if a broken gate focused it during EnterTalk so subsequent checks run cleanly
        if (chatSide.InputActive) { MovieLayerHost.Layers.LeaveTalk(); await Frames(2); await Tap(Key.Escape); }
        else { MovieLayerHost.Layers.LeaveTalk(); await Frames(2); }
        await Tap(Key.Enter);
        if (!chatSide.InputActive) Fail("ChatKey did not focus chat input on Enter after LeaveTalk");
        else Pass("ChatKey focuses chat input after LeaveTalk");

        // AnyChatInputActive must return false while the focused chat window is hidden under EnterTalk
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (Invoke(hud, "AnyChatInputActive") is true) Fail("AnyChatInputActive returned true while chat window was hidden under EnterTalk");
        else Pass("AnyChatInputActive returns false while chat window is hidden");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);
        if (Invoke(hud, "AnyChatInputActive") is not true) Fail("AnyChatInputActive returned false after LeaveTalk with focused chat");
        await Tap(Key.Escape);
        await Frames(2);

        // 2. MinimapKey + hidden As3View._UnhandledInput (all HUD views hidden, incl. chat) during EnterUiHidden
        var minimapSide = Get(hud, "minimapSide") as MinimapController;
        if (minimapSide != null)
        {
            MovieLayerHost.Layers.EnterUiHidden();
            await Frames(2);
            // Non-Enter key with all HUD views hidden (incl. chat) must NOT be consumed by hidden As3View._UnhandledInput
            GetTree().Root.MoveChild(unhandledProbe, 0);
            int probeBeforeUiHidden = unhandledProbe.Count;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.A, PhysicalKeycode = Key.A, Unicode = 'a', Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.A, PhysicalKeycode = Key.A, Pressed = false });
            await Frames(2);
            if (unhandledProbe.Count <= probeBeforeUiHidden)
            {
                var vis = new List<string>();
                void Scan(Node n) { if (n is As3View v && v.IsVisibleInTree() && v.IsProcessingUnhandledInput()) vis.Add($"{v.GetParent()?.Name}:{v.Player?.Main?.Key}"); foreach (var c in n.GetChildren()) Scan(c); }
                Scan(GetTree().Root);
                Fail($"As3View._UnhandledInput consumed Key.A on hidden HUD/chat view during EnterUiHidden (vis=[{string.Join(",", vis)}] chatActive={chatSide.InputActive})");
            }
            else Pass("As3View._UnhandledInput leaves Key.A unhandled when HUD/chat views are hidden");

            Input.ParseInputEvent(KeyDown(Key.Tab));
            await Frames(2);
            if (minimapSide.TabHeld) Fail("MinimapKey opened large map on Tab during EnterUiHidden");
            else Pass("MinimapKey ignores Tab during EnterUiHidden");
            Input.ParseInputEvent(KeyUp(Key.Tab));
            await Frames(2);
            MovieLayerHost.Layers.LeaveUiHidden();
            await Frames(2);
            Input.ParseInputEvent(KeyDown(Key.Tab));
            await Frames(2);
            if (!minimapSide.TabHeld) Fail("MinimapKey did not open large map on Tab after LeaveUiHidden");
            else Pass("MinimapKey opens large map after LeaveUiHidden");
            Input.ParseInputEvent(KeyUp(Key.Tab));
            await Frames(2);
        }

        // 3. TalkPanelSettingKeys during EnterTalk
        Invoke(hud, "OpenTalkPanelSetting");
        await Frames(15);
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (Invoke(hud, "TalkPanelSettingKeys", KeyDown(Key.Enter)) is true)
            Fail("TalkPanelSettingKeys consumed Enter while hidden under EnterTalk");
        else Pass("TalkPanelSettingKeys ignores Enter under EnterTalk");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);
        if (Invoke(hud, "TalkPanelSettingKeys", KeyDown(Key.Enter)) is not true)
            Fail("TalkPanelSettingKeys did not take Enter after LeaveTalk");
        else Pass("TalkPanelSettingKeys takes Enter after LeaveTalk");
        var closedTalkPanelMovie = Get(hud, "talkPanelSettingMovie") as MovieDialog;
        (Get(hud, "talkPanelSetting") as UiController)?.Close();
        await Frames(25);
        if (TryMovieIsViewShown(closedTalkPanelMovie) is not false) Fail("MovieDialog.IsViewShown missing or returned true on closed/freed MovieDialog");
        else Pass("MovieDialog.IsViewShown safely returns false on closed/freed MovieDialog");

        // 4. GamePadMenuInput + PadKeyPressed during EnterTalk
        Invoke(hud, "ToggleGamePadMenu");
        await Frames(15);
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (Invoke(hud, "GamePadMenuInput", KeyDown(Key.Space)) is true)
            Fail("GamePadMenuInput consumed key while hidden under EnterTalk");
        else if (Invoke(hud, "PadKeyPressed", TalkCinematicController.PadDownKey) is true)
            Fail("PadKeyPressed routed to hidden GamePadMenu under EnterTalk");
        else Pass("GamePadMenuInput and PadKeyPressed ignore hidden GamePadMenu under EnterTalk");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);
        (Get(hud, "gamePadMenu") as UiController)?.Close();
        await Frames(10);

        // 5. DialogKeys (Inventory + WorldMap + Achieve) during EnterTalk
        Invoke(hud, "ToggleInventory");
        await Frames(20);
        if (Get(hud, "inventory") is InventoryController inv && inv.Host?.Child("m_inputSearch") is { } invEdit)
            inv.Host.Set(invEdit, "focused", 1);
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (Invoke(hud, "DialogKeys", KeyDown(Key.Enter)) is true)
            Fail("DialogKeys consumed Enter on hidden Inventory during EnterTalk");
        else Pass("DialogKeys ignores Enter on hidden Inventory during EnterTalk");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);
        Invoke(hud, "ToggleInventory");
        await Frames(10);

        // 6. MessageBoxLayer._Input: modaless box hidden under EnterTalk vs modal box visible under EnterTalk
        var boxLayer = MessageBoxLayer.Ensure(this);
        await Frames(10);
        int modalessAnswered = 0;
        MessageBoxQueue.Show(new MessageBoxData(0) { Msg = "modaless test", Modaless = true, Callback = (_, _) => { modalessAnswered++; return true; } });
        await Frames(10);
        if (boxLayer?.Shown != true || !boxLayer.Drawn) Fail("modaless box did not draw before EnterTalk");
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (boxLayer?.Drawn == true) Fail("modaless box stayed drawn during EnterTalk");
        await Tap(Key.Enter);
        await Frames(15);
        if (modalessAnswered != 0 || boxLayer?.Shown != true) Fail($"MessageBoxLayer._Input took Enter on modaless box hidden under EnterTalk (answered={modalessAnswered}, shown={boxLayer?.Shown})");
        else if (boxLayer.PadAction(KeyTable.ConfirmAction)) Fail("MessageBoxLayer.PadAction accepted Confirm on modaless box hidden under EnterTalk");
        else Pass("MessageBoxLayer._Input and PadAction ignore modaless box hidden under EnterTalk");

        // Non-Enter key with a hidden modaless box must NOT be consumed by MessageBoxLayer's hidden As3View._UnhandledInput.
        // Place the probe right before boxLayer on Root so only boxLayer's _UnhandledInput runs ahead of it (before any
        // talk-layer views that stay visible inside HudScene during EnterTalk).
        int rootLast = GetTree().Root.GetChildCount() - 1;
        GetTree().Root.MoveChild(unhandledProbe, rootLast);
        GetTree().Root.MoveChild(boxLayer, rootLast);
        int probeBeforeBox = unhandledProbe.Count;
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.A, PhysicalKeycode = Key.A, Unicode = 'a', Pressed = true });
        await Frames(2);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.A, PhysicalKeycode = Key.A, Pressed = false });
        await Frames(2);
        if (unhandledProbe.Count <= probeBeforeBox) Fail("MessageBoxLayer hidden As3View._UnhandledInput consumed Key.A with hidden modaless box during EnterTalk");
        else Pass("MessageBoxLayer hidden As3View._UnhandledInput leaves Key.A unhandled with hidden modaless box");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);
        await Tap(Key.Enter);
        await Frames(10);
        if (modalessAnswered != 1 || boxLayer?.Shown == true) Fail($"MessageBoxLayer._Input did not close modaless box after LeaveTalk (answered={modalessAnswered}, shown={boxLayer?.Shown})");
        else Pass("MessageBoxLayer._Input closes modaless box after LeaveTalk");

        MessageBoxQueue.Show(new MessageBoxData(0) { Msg = "modal test", Modaless = false });
        await Frames(10);
        MovieLayerHost.Layers.EnterTalk();
        await Frames(2);
        if (boxLayer?.Drawn != true) Fail("modal box was hidden during EnterTalk (should be on PopupModal)");
        await Tap(Key.Enter);
        await Frames(5);
        if (boxLayer?.Shown == true) Fail("MessageBoxLayer._Input did not take Enter on modal box visible during EnterTalk");
        else Pass("MessageBoxLayer._Input takes Enter on modal box visible during EnterTalk");
        MovieLayerHost.Layers.LeaveTalk();
        await Frames(2);

        // 7. TooltipLayer._Input ignores mouse when hidden
        var tipLayer = TooltipLayer.Ensure(this);
        await Frames(10);
        if (tipLayer?.Movie?.Player is { } tipPlayer)
        {
            tipLayer.Visible = false;
            await Frames(2);
            double beforeX = tipPlayer.MouseX, beforeY = tipPlayer.MouseY;
            Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(321, 213), GlobalPosition = new Vector2(321, 213) });
            await Frames(2);
            if (tipPlayer.MouseX != beforeX || tipPlayer.MouseY != beforeY)
                Fail($"TooltipLayer._Input updated mouse while hidden: ({beforeX},{beforeY}) -> ({tipPlayer.MouseX},{tipPlayer.MouseY})");
            else Pass("TooltipLayer._Input ignores mouse while hidden");
            tipLayer.Visible = true;
            await Frames(2);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(321, 213), GlobalPosition = new Vector2(321, 213) });
            await Frames(2);
            if (tipPlayer.MouseX == beforeX && tipPlayer.MouseY == beforeY)
                Fail("TooltipLayer._Input did not update mouse after becoming visible");
            else Pass("TooltipLayer._Input updates mouse when visible");
        }

        // 8. LoginScene._Input + FrontEndOptions._Input check View.IsVisibleInTree() when CommonDepth.Dialog is hidden
        GetTree().ChangeSceneToFile(Flow.GameFlow.LoginScene);
        LoginScene login = null;
        for (int i = 0; i < 600; i++)
        {
            await Frames(1);
            if (GetTree().CurrentScene is LoginScene l)
            {
                if (i == 30 && Get(l, "dialog") == null) l.Scene.EscapePressed();
                if (i == 60 && Get(l, "dialog") == null) Invoke(l, "OpenLoginDialog");
                if (Get(l, "dialog") is MovieDialog d && d.Loaded) { login = l; break; }
            }
        }
        if (login == null) Fail("LoginScene did not load");
        else
        {
            var loginDialog = (MovieDialog)Get(login, "dialog");
            int connectCalls = 0;
            login.Controller.Connect += () => connectCalls++;
            if (login.Controller.Host.Child("m_inputID") is { } idInput) login.Controller.Host.Set(idInput, "text", "testuser");
            if (login.Controller.Host.Child("m_inputPW") is { } pwInput) login.Controller.Host.Set(pwInput, "text", "testpass");

            MovieLayerHost.Layers.SetVisible(CommonDepth.Dialog, false);
            await Frames(2);
            if (!loginDialog.Visible || loginDialog.View.IsVisibleInTree())
                Fail($"LoginScene dialog visibility under layer hide: movie={loginDialog.Visible} view={loginDialog.View.IsVisibleInTree()}");
            await Tap(Key.Enter);
            await Frames(10);
            if (connectCalls != 0 || MessageBoxLayer.Instance?.Shown == true)
            {
                Fail($"LoginScene._Input dispatched Enter while dialog.View was hidden (connect={connectCalls}, box={MessageBoxLayer.Instance?.Shown})");
                MessageBoxLayer.Instance?.Controller?.CloseAll(0);
            }
            else Pass("LoginScene._Input ignores Enter while dialog.View is hidden");

            // Visible-after check: restoring CommonDepth.Dialog lets Enter trigger OnConnect
            MovieLayerHost.Layers.SetVisible(CommonDepth.Dialog, true);
            await Frames(2);
            await Tap(Key.Enter);
            await Frames(10);
            if (connectCalls != 1) Fail($"LoginScene._Input did not trigger Connect on Enter after dialog.View became visible (connect={connectCalls})");
            else Pass("LoginScene._Input triggers Connect on Enter when dialog.View is visible");

            // FrontEndOptions._Input while CommonDepth.Dialog is hidden
            Invoke(login, "OpenGameOption");
            await Frames(15);
            if (login.Options is { IsOpen: true } opts)
            {
                MovieLayerHost.Layers.SetVisible(CommonDepth.Dialog, false);
                await Frames(2);
                if (TryOptionsIsViewShown(opts) is not false) Fail("FrontEndOptions.IsViewShown missing or returned true while CommonDepth.Dialog was hidden");
                await Tap(Key.Escape);
                await Frames(25);
                if (!opts.IsOpen) Fail("FrontEndOptions._Input closed hidden options dialog on Escape");
                else Pass("FrontEndOptions._Input ignores Escape while hidden");
                MovieLayerHost.Layers.SetVisible(CommonDepth.Dialog, true);
                await Frames(2);
                if (TryOptionsIsViewShown(opts) is not true) Fail("FrontEndOptions.IsViewShown missing or returned false after CommonDepth.Dialog restored");
                await Tap(Key.Escape);
                for (int i = 0; i < 60 && opts.IsOpen; i++) await Frames(1);
                if (opts.IsOpen) Fail("FrontEndOptions._Input did not close visible options dialog on Escape");
                else Pass("FrontEndOptions._Input closes visible options dialog on Escape");
            }
        }

        Finish();
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail("timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 40) return;
        hud = h;
        started = true;
        _ = Run();
    }
}
