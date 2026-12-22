using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2Godot.Flow;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// End-to-end pad-only flow check (res://tests/pad_ui_flow.tscn, game data on Xvnc + x11): drives the full path
/// Launcher -> Login (with OSK focus/switch/blur) -> Character Select (D-pad row step + Confirm) -> Field -> Open Bag
/// (D-pad Right) -> Cursor Mode (Select) -> R1 fast / L1 precise cursor speed -> steer cursor onto the bag with Left Stick ->
/// Right Stick Y scrolls the bag down and up without zooming the 3D field camera -> exit Cursor Mode -> Right Stick Y zooms
/// the 3D camera again. Only InputEventJoypadButton / InputEventJoypadMotion events are injected by the driver.
/// `--bag-ui=classic|native` picks the bag window; without it the player's default.
/// Run with `-- --options-file &lt;file&gt;` or standalone (when omitted, redirects <see cref="GameOptions.FilePathOverride"/>
/// to a fresh per-process temp folder so nothing touches the shared user folder). Quits 0 on PASS, 1 on FAIL.
/// </summary>
public partial class PadUiFlowCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        string tempDir = null;
        if (!optionsFile)
        {
            tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ms2-pad-ui-flow-{System.Environment.ProcessId}");
            System.IO.Directory.CreateDirectory(tempDir);
            GameOptions.FilePathOverride = System.IO.Path.Combine(tempDir, "GameOption.xml");
        }
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadUiFlowDriver { TempOptionsDir = tempDir });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://flow/flow.tscn");
    }
}

public partial class PadUiFlowDriver : Node
{
    public string TempOptionsDir;
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    int phase, wait, ticks;
    int rowBefore = -1;
    int oskShowsAtId, oskHidesBeforeLobby;
    int dxNormal, dxFast, dxSlow;
    double dtNormal, dtFast, dtSlow;
    int speedPhaseFrames;
    Vector2I speedStart;
    double speedSeconds;   // the frame times the cursor moved by, not the clock: a frame that takes long counts in both the same
    ulong bagWaitStart, scrollStart;
    bool settled;
    int scrollBefore, scrollDown, scrollBack;
    float camBeforeScroll, camAfterScroll, camAfterZoom;
    bool prevUse;

    public PadUiFlowDriver() => ProcessPriority = 1000;   // after the pad has moved the cursor in the same frame

    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.PrintErr("pad ui flow: FAIL " + what); } }
    static void Log(string msg) => GD.Print("pad ui flow: " + msg);

    static void Axis(JoyAxis a, float v) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = a, AxisValue = v });

    static void Button(JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down });

    /// <summary>Simulates characters committed by the OS virtual keyboard while VirtualKeyboardShown is true.</summary>
    static void OskType(string text)
    {
        foreach (char ch in text)
        {
            var key = char.IsAsciiLetter(ch) ? (Key)char.ToUpperInvariant(ch) : char.IsAsciiDigit(ch) ? (Key)ch : Key.None;
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        }
    }

    static Vector2I MousePos() => DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition();

    static (MovieDialog Movie, object List, Rect2 ScreenRect, Vector2 SlotPoint)? InventoryBag(HudScene hud)
    {
        var movie = (MovieDialog)typeof(HudScene).GetField("inventoryMovie", Private)?.GetValue(hud);
        if (movie?.Host?.Entity == null) return null;
        var h = movie.Host;
        if (h.Controller is Ms2.Ui.Hud.InventoryController { Native: Ms2.Ui.Hud.BagWindow win })
        {
            const double size = Ms2.Ui.Hud.BagWindow.SlotSize;
            var (x, y) = win.SlotPlace(0);
            var (x7, y7) = win.SlotPlace(7);
            var (right, bottom) = win.SlotPlace(Ms2.Ui.Hud.BagWindow.ShownSlots - 1);
            var from = Screen(hud, (AsDisplayObject)h.Entity, x, y);
            return (movie, null, new Rect2(from, Screen(hud, (AsDisplayObject)h.Entity, right + size, bottom + size) - from), hud.GetTree().Root.GetFinalTransform() * Screen(hud, (AsDisplayObject)h.Entity, x7 + size / 2, y7 + size / 2));
        }
        var list = h.Child("m_itemBagEx") ?? h.Child("m_itemBag");
        if (list is not AsDisplayObject d) return null;
        var b = d.GetBounds(null);
        float s = UiScale.For(hud.GetViewport().GetVisibleRect().Size);
        var tl = UiScale.MovieOrigin + new Vector2((float)b.X, (float)b.Y) * s;
        var sz = new Vector2((float)b.W, (float)b.H) * s;
        var rect = new Rect2(tl, sz);
        // Target an interior slot tile (row 1, col 1) rather than rect.GetCenter() (4-way gap between columns 2 & 3)
        // or the top edge (which can sit under top-right HUD chrome).
        Vector2 slotPoint = rect.Position + new Vector2(sz.X * 0.25f, sz.Y * 0.25f);
        if (h.Invoke(list, "getRendererAt", 7) is AsDisplayObject r)
        {
            var rb = r.GetBounds(null);
            if (rb.W > 2 && rb.H > 2)
                slotPoint = UiScale.MovieOrigin + new Vector2((float)(rb.X + rb.W * 0.5), (float)(rb.Y + rb.H * 0.5)) * s;
        }
        // the scene may draw larger than the window (content 1920x1080 in a 1280x720 window); the cursor counts window pixels
        slotPoint = hud.GetTree().Root.GetFinalTransform() * slotPoint;
        return (movie, list, rect, slotPoint);
    }

    static Vector2 Screen(HudScene hud, AsDisplayObject window, double x, double y)
    {
        var (sx, sy) = window.LocalToGlobal(x, y);
        return UiScale.MovieOrigin + new Vector2((float)sx, (float)sy) * UiScale.For(hud.GetViewport().GetVisibleRect().Size);
    }

    static int BagScroll(HudScene hud)
    {
        if (InventoryBag(hud) is not { } bag) return -1;
        if (bag.Movie.Host.Controller is Ms2.Ui.Hud.InventoryController { Native: Ms2.Ui.Hud.BagWindow win }) return win.FirstRow;
        return (int)Rt.ToNumber(bag.Movie.Host.Get(bag.List, "scrollPosition"));
    }

    int quick;

    /// <summary>The scene's first, slow frames are over: a press held for some frames is no hold that repeats.</summary>
    bool Settled(double delta) => (quick = delta < 0.1 ? quick + 1 : 0) >= 10;

    public override void _Process(double delta)
    {
        if (++ticks > 6000) { Check(false, $"timed out in phase {phase} (scene {GetTree().CurrentScene?.GetType().Name})"); Done(); return; }
        if (wait > 0) { wait--; return; }

        var scene = GetTree().CurrentScene;
        switch (phase)
        {
            case 0: // Wait for LauncherScene
                if (scene is not LauncherScene) return;
                if (!PadPoll.Enabled && !PadPoll.HasConnectedPad)
                    Check(FrontEndPadLayer.Instance == null, "front-end pad layer created eagerly before any joypad event");
                Check(!FrontEndPadLayer.PadSeenInFrontEnd, "front-end pad activated before any joypad event");
                Log("at LauncherScene; pressing South (A) to start Single player");
                Button(JoyButton.A, true);
                wait = 3;
                phase = 1;
                break;

            case 1:
                Button(JoyButton.A, false);
                phase = 2;
                break;

            case 2: // Wait for LoginScene with login dialog open
                if (scene is not LoginScene { DialogOpen: true }) return;
                wait = 20;
                phase = 3;
                break;

            case 3: // Verify OSK shown on focused ID field, commit ID via OSK, then press West (X) to Tab to password field
                Check(FrontEndPadLayer.PadSeenInFrontEnd, "front-end pad did not activate after joypad press");
                oskShowsAtId = FrontEndPadLayer.Instance?.VirtualKeyboardShowCount ?? 0;
                Check(FrontEndPadLayer.VirtualKeyboardShown && oskShowsAtId >= 1,
                    $"OSK not shown on Login ID focus (shown={FrontEndPadLayer.VirtualKeyboardShown}, count={oskShowsAtId})");
                OskType("player");
                Log($"at LoginScene (OSK shown={FrontEndPadLayer.VirtualKeyboardShown}, shows={oskShowsAtId}); pressing West (X) for Tab");
                Button(JoyButton.X, true);
                wait = 3;
                phase = 4;
                break;

            case 4:
                Button(JoyButton.X, false);
                wait = 10;
                phase = 5;
                break;

            case 5: // Verify OSK re-shown for password field, commit password via OSK, then press South (A) to log in
                int oskShowsAtPw = FrontEndPadLayer.Instance?.VirtualKeyboardShowCount ?? 0;
                Check(FrontEndPadLayer.VirtualKeyboardShown && oskShowsAtPw > oskShowsAtId,
                    $"OSK did not update on Tab to password field (shows {oskShowsAtId} -> {oskShowsAtPw})");
                OskType("secret");
                Log($"Tab focused Password (OSK shows={oskShowsAtPw})");
                wait = 3;
                phase = 55;
                break;

            case 55: // the keyboard's characters reached the masked password field (only the length is logged)
            {
                var pw = As3View.FocusedInputField(out _);
                Check(pw is { displayAsPassword: true }, "the login dialog masks the password field");
                Check(pw?.text == "secret", $"the OSK text did not reach the password field ({pw?.text?.Length ?? -1} chars)");
                Log($"password field masked={pw?.displayAsPassword}, {pw?.text?.Length ?? -1} chars; pressing South (A) to log in");
                oskHidesBeforeLobby = FrontEndPadLayer.Instance?.VirtualKeyboardHideCount ?? 0;
                Button(JoyButton.A, true);
                wait = 3;
                phase = 6;
                break;
            }

            case 6:
                Button(JoyButton.A, false);
                phase = 7;
                break;

            case 7: // Wait for CharacterListScene ready
                if (scene is not CharacterListScene { ListReady: true } list || !Settled(delta)) return;
                int oskHidesAtLobby = FrontEndPadLayer.Instance?.VirtualKeyboardHideCount ?? 0;
                Check(!FrontEndPadLayer.VirtualKeyboardShown && oskHidesAtLobby > oskHidesBeforeLobby,
                    $"OSK did not hide after leaving Login (shown={FrontEndPadLayer.VirtualKeyboardShown}, hides {oskHidesBeforeLobby} -> {oskHidesAtLobby})");
                rowBefore = list.ListIndex;
                Log($"at CharacterListScene row {rowBefore} (OSK hid cleanly); pressing D-pad Down");
                Button(JoyButton.DpadDown, true);   // a tap of one frame: the step loads the other field, and a button still down after that long frame repeats
                phase = 8;
                break;

            case 8:
                Button(JoyButton.DpadDown, false);
                wait = 15;
                phase = 9;
                break;

            case 9: // Wait for row step & map crossfade to settle, then step back up and press South (A) to enter field
                if (scene is not CharacterListScene { ListReady: true } list2) return;
                Check(list2.ListIndex == rowBefore + 1, $"D-pad Down did not step character row ({rowBefore} -> {list2.ListIndex})");
                Log($"character row stepped {rowBefore} -> {list2.ListIndex}; pressing D-pad Up");
                Button(JoyButton.DpadUp, true);
                phase = 10;
                break;

            case 10:
                Button(JoyButton.DpadUp, false);
                wait = 15;
                phase = 11;
                break;

            case 11:
                if (scene is not CharacterListScene { ListReady: true } list3) return;
                Check(list3.ListIndex == rowBefore, $"D-pad Up did not return to row {rowBefore} (at {list3.ListIndex})");
                Log($"back at row {list3.ListIndex}; pressing South (A) to enter field");
                Button(JoyButton.A, true);
                wait = 3;
                phase = 12;
                break;

            case 12:
                Button(JoyButton.A, false);
                phase = 13;
                break;

            case 13: // Wait for HudScene + Field loaded and its loading screen gone (the field takes no key under it)
                if (scene is not HudScene hud || !hud.IsInsideTree() || !Field.LoadComplete || Ms2.Ui.FieldMoveCover.Up || Ms2Godot.World.FieldContents.CoverUp || !Settled(delta)) return;
                wait = 30;
                phase = 14;
                break;

            case 14: // Enable pad option in field (as a character with bGamePadUse=1), expand offline bag so it has scrollable rows, open bag via D-pad Right
                if (scene is not HudScene hud1) return;
                prevUse = GameOptions.GamePad.Use;
                MoveInput.GamePad = false;
                GameOptions.GamePad.Use = true;
                typeof(HudScene).GetMethod("EnterScenePad", Private)?.Invoke(hud1, null);
                typeof(HudScene).GetMethod("OfflineInventory", Private)?.Invoke(hud1, null);
                if (typeof(HudScene).GetField("offlineBook", Private)?.GetValue(hud1) is Ms2.Net.Packets.ItemBook book)
                    book.Apply(new Ms2.Net.Packets.ItemMessage.ExpandCount(0, 36));   // 48 + 36 = 84 slots (14 rows -> scrollable)
                if (hud1.InventoryOpen) typeof(HudScene).GetMethod("ToggleInventory", Private)?.Invoke(hud1, null);
                Log("in field (HudScene); pressing D-pad Right to open Inventory bag");
                Button(JoyButton.DpadRight, true);
                wait = 3;
                phase = 15;
                break;

            case 15:
                Button(JoyButton.DpadRight, false);
                bagWaitStart = Time.GetTicksMsec();
                wait = 3;
                phase = 16;
                break;

            case 16: // Verify bag opened, toggle virtual cursor mode via Select (Back)
                if (scene is not HudScene hud2) return;
                if (!hud2.InventoryOpen && Time.GetTicksMsec() - bagWaitStart < 10000) return;   // the first open builds the window: no fixed frame count
                Check(hud2.InventoryOpen, "D-pad Right did not open Inventory bag in field");
                Log("Inventory bag open; pressing Select (Back) to enter virtual cursor mode");
                Button(JoyButton.Back, true);
                wait = 3;
                phase = 17;
                break;

            case 17:
                Button(JoyButton.Back, false);
                wait = 3;
                phase = 18;
                break;

            case 18: // Verify cursor mode on, warp near left edge, measure normal/fast/precise speeds in px/s without hitting window bounds
                Check(PadInput.Shared.CursorMode, "Select did not enter virtual cursor mode");
                Input.WarpMouse(new Vector2(80, 360));
                wait = 3;
                phase = 19;
                break;

            case 19:
                speedStart = MousePos();
                speedSeconds = 0;
                speedPhaseFrames = 10;
                Axis(JoyAxis.LeftX, 0.5f);
                phase = 20;
                break;

            case 20:
                speedSeconds += delta;
                if (--speedPhaseFrames > 0 && Math.Abs(MousePos().X - speedStart.X) < 600) return;
                dxNormal = Math.Abs(MousePos().X - speedStart.X);
                dtNormal = Math.Max(0.001, speedSeconds);
                Axis(JoyAxis.LeftX, 0f);
                // Fast speed (R1 held): LeftX = +0.5 for 10 frames
                Input.WarpMouse(new Vector2(80, 360));
                wait = 3;
                phase = 21;
                break;

            case 21:
                speedStart = MousePos();
                speedSeconds = 0;
                speedPhaseFrames = 10;
                Button(JoyButton.RightShoulder, true);
                Axis(JoyAxis.LeftX, 0.5f);
                phase = 22;
                break;

            case 22:
                speedSeconds += delta;
                if (--speedPhaseFrames > 0 && Math.Abs(MousePos().X - speedStart.X) < 600) return;
                dxFast = Math.Abs(MousePos().X - speedStart.X);
                dtFast = Math.Max(0.001, speedSeconds);
                Axis(JoyAxis.LeftX, 0f);
                Button(JoyButton.RightShoulder, false);
                // Precise speed (L1 held): LeftX = +0.5 for 10 frames
                Input.WarpMouse(new Vector2(80, 360));
                wait = 3;
                phase = 23;
                break;

            case 23:
                speedStart = MousePos();
                speedSeconds = 0;
                speedPhaseFrames = 10;
                Button(JoyButton.LeftShoulder, true);
                Axis(JoyAxis.LeftX, 0.5f);
                phase = 24;
                break;

            case 24:
                speedSeconds += delta;
                if (--speedPhaseFrames > 0 && Math.Abs(MousePos().X - speedStart.X) < 600) return;
                dxSlow = Math.Abs(MousePos().X - speedStart.X);
                dtSlow = Math.Max(0.001, speedSeconds);
                Axis(JoyAxis.LeftX, 0f);
                Button(JoyButton.LeftShoulder, false);
                double rateNormal = dxNormal / dtNormal, rateFast = dxFast / dtFast, rateSlow = dxSlow / dtSlow;
                Log($"cursor speed: normal={dxNormal} px ({rateNormal:F0} px/s), R1 fast={dxFast} px ({rateFast:F0} px/s), L1 precise={dxSlow} px ({rateSlow:F0} px/s)");
                Check(dxNormal > 10, $"normal cursor did not move ({dxNormal} px)");
                Check(rateFast > rateNormal * 1.7, $"R1 fast cursor ({rateFast:F0} px/s) not significantly faster than normal ({rateNormal:F0} px/s)");
                Check(dxSlow > 0 && rateSlow < rateNormal * 0.55, $"L1 precise cursor ({rateSlow:F0} px/s) not significantly slower than normal ({rateNormal:F0} px/s)");
                // Verify Right Stick Y in cursor mode over open 3D field (not over any UI) never zooms the 3D camera
                Input.WarpMouse(new Vector2(200, 360));
                wait = 3;
                phase = 240;
                break;

            case 240:
                camBeforeScroll = Field.Active?.CameraDistance ?? 0f;
                Axis(JoyAxis.RightY, 1f);
                wait = 20;
                phase = 241;
                break;

            case 241:
                Axis(JoyAxis.RightY, 0f);
                camAfterScroll = Field.Active?.CameraDistance ?? 0f;
                Log($"cursor mode over open 3D field Right Stick Down: cam {camBeforeScroll:F1} -> {camAfterScroll:F1}");
                Check(Mathf.Abs(camAfterScroll - camBeforeScroll) < 2f,
                    $"right stick Y in cursor mode over 3D field zoomed camera ({camBeforeScroll:F1} -> {camAfterScroll:F1})");
                phase = 25;
                break;

            case 25: // Steer the cursor to an inventory slot tile with the left stick, then put it on the slot
                if (scene is not HudScene hud3 || InventoryBag(hud3) is not { } bag)
                {
                    Check(false, "inventory bag list not found");
                    Done();
                    return;
                }
                var target = hud3.GetViewport().GetFinalTransform() * bag.SlotPoint;   // the mouse is in window pixels, the slot in the content's
                const float near = 60f;   // a slow frame moves the cursor further than a slot is wide: the stick only brings it close
                var cur = (Vector2)MousePos();
                var diff = target - cur;
                if (!settled && (Mathf.Abs(diff.X) > near || Mathf.Abs(diff.Y) > near))
                {
                    Button(JoyButton.LeftShoulder, diff.Length() < 40f);
                    Axis(JoyAxis.LeftX, Mathf.Abs(diff.X) > near ? Mathf.Sign(diff.X) * Mathf.Clamp(Mathf.Abs(diff.X) / 80f, 0.28f, 1f) : 0f);
                    Axis(JoyAxis.LeftY, Mathf.Abs(diff.Y) > near ? Mathf.Sign(diff.Y) * Mathf.Clamp(Mathf.Abs(diff.Y) / 80f, 0.28f, 1f) : 0f);
                    return;
                }
                Button(JoyButton.LeftShoulder, false);
                Axis(JoyAxis.LeftX, 0f);
                Axis(JoyAxis.LeftY, 0f);
                if (!settled) { settled = true; wait = 10; return; }   // the stick's last frame has passed
                Input.WarpMouse(target);
                scrollBefore = BagScroll(hud3);
                camBeforeScroll = Field.Active?.CameraDistance ?? 0f;
                Log($"{(bag.List == null ? "native" : "original")} window: cursor steered near bag slot 7 {cur} (target {target}, bag rect {bag.ScreenRect}), scrollBefore={scrollBefore}, cam={camBeforeScroll:F1}; pushing Right Stick Down");
                Axis(JoyAxis.RightY, 1f);
                scrollStart = Time.GetTicksMsec();
                wait = 35;
                phase = 26;
                break;

            case 26: // Check bag scrolled down and 3D camera stayed still, then scroll back up
                if (scene is not HudScene hud4) return;
                if (BagScroll(hud4) <= scrollBefore && Time.GetTicksMsec() - scrollStart < 5000) return;
                Axis(JoyAxis.RightY, 0f);
                scrollDown = BagScroll(hud4);
                camAfterScroll = Field.Active?.CameraDistance ?? 0f;
                Log($"after Right Stick Down: bag scroll {scrollBefore} -> {scrollDown}, cam {camBeforeScroll:F1} -> {camAfterScroll:F1}");
                Check(scrollDown > scrollBefore, $"right stick Y down did not scroll inventory bag ({scrollBefore} -> {scrollDown})");
                Check(Mathf.Abs(camAfterScroll - camBeforeScroll) < 2f,
                    $"right stick Y in cursor mode zoomed 3D camera behind bag ({camBeforeScroll:F1} -> {camAfterScroll:F1})");
                Axis(JoyAxis.RightY, -1f);
                scrollStart = Time.GetTicksMsec();
                wait = 35;
                phase = 27;
                break;

            case 27: // Verify bag scrolled back up, exit cursor mode via Select
                if (scene is not HudScene hud5) return;
                if (BagScroll(hud5) >= scrollDown && Time.GetTicksMsec() - scrollStart < 5000) return;
                Axis(JoyAxis.RightY, 0f);
                scrollBack = BagScroll(hud5);
                Log($"after Right Stick Up: bag scroll {scrollDown} -> {scrollBack}; exiting cursor mode");
                Check(scrollBack < scrollDown, $"right stick Y up did not scroll inventory bag back ({scrollDown} -> {scrollBack})");
                Button(JoyButton.Back, true);
                wait = 3;
                phase = 28;
                break;

            case 28:
                Button(JoyButton.Back, false);
                wait = 3;
                phase = 29;
                break;

            case 29: // Verify outside cursor mode, right stick Y zooms the 3D camera as before
                Check(!PadInput.Shared.CursorMode, "Select did not exit virtual cursor mode");
                camBeforeScroll = Field.Active?.CameraDistance ?? 0f;
                Axis(JoyAxis.RightY, -1f);
                wait = 25;
                phase = 30;
                break;

            case 30:
                Axis(JoyAxis.RightY, 0f);
                camAfterZoom = Field.Active?.CameraDistance ?? 0f;
                Log($"outside cursor mode Right Stick Up zoomed camera {camBeforeScroll:F1} -> {camAfterZoom:F1}");
                Check(camAfterZoom < camBeforeScroll - 10f,
                    $"right stick Y outside cursor mode did not zoom camera in ({camBeforeScroll:F1} -> {camAfterZoom:F1})");
                Done();
                break;
        }
    }

    void Done()
    {
        Axis(JoyAxis.LeftX, 0f); Axis(JoyAxis.LeftY, 0f); Axis(JoyAxis.RightY, 0f);
        Button(JoyButton.LeftShoulder, false); Button(JoyButton.RightShoulder, false);
        GameOptions.GamePad.Use = prevUse;
        if (TempOptionsDir != null)
        {
            GameOptions.FilePathOverride = null;
            try { System.IO.Directory.Delete(TempOptionsDir, true); } catch { }
        }
        GD.Print(fails.Count == 0 ? "pad ui flow: PASS" : $"pad ui flow: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
