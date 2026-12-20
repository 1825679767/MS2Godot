using System.Collections.Generic;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Steam on-screen keyboard check (res://tests/steam_osk.tscn, game data on Xvnc + x11, run with SteamDeck=1 and
/// MS2_SHELL_OPEN_LOG set): pad-only Launcher -> Login. On the focused id field the steam://open/keyboard link must be
/// logged once; an outside typer (real X key presses, as Steam's floating keyboard sends them) types the id, South on the
/// still-focused field logs the open link once more (no login, the focus stays), the West
/// button tabs to the password field (a second open link), the typer types the password and presses Return, and the login
/// must go through to Character Select with the steam://close/keyboard link logged. The pad side only injects
/// InputEventJoypadButton events; no key event is made inside the game. Quits 0 on PASS, 1 on FAIL.
/// <para>MS2_OSK_SCREEN=WxH first sets a full screen drawn at W x H (on a larger window): the open link's rectangle must be
/// the field's in window pixels.</para>
/// <para>Expected text: MS2_OSK_EXPECT="&lt;id&gt;,&lt;password&gt;" (default "deckid,deckpw").</para>
/// </summary>
public partial class SteamOskCheck : Node
{
    public override void _Ready()
    {
        var tempDir = System.IO.Path.Combine(OS.GetUserDataDir(), $"ms2-steam-osk-{System.Environment.ProcessId}");
        System.IO.Directory.CreateDirectory(tempDir);
        GameOptions.FilePathOverride = System.IO.Path.Combine(tempDir, "GameOption.xml");
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SteamOskDriver { TempOptionsDir = tempDir });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://flow/flow.tscn");
    }
}

public partial class SteamOskDriver : Node
{
    public string TempOptionsDir;
    readonly List<string> fails = new();
    int phase, wait, ticks, showsAtId, hidesBeforeLobby;
    string expectId = "deckid", expectPw = "deckpw";
    Vector2I? screen;
    bool screenSet;
    bool prevUse;

    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.PrintErr("steam osk: FAIL " + what); } }
    static void Log(string msg) => GD.Print("steam osk: " + msg);

    static void Button(JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down });

    static AsTextField Focused() => As3View.FocusedInputField(out _);

    /// <summary>A field for the log: a masked field by its length only, the password never goes into a log.</summary>
    static string FieldForLog(AsTextField f) => f == null ? "none" : f.displayAsPassword ? $"masked, {f.text?.Length ?? 0} chars" : $"'{f.text}'";

    public override void _Ready()
    {
        var e = System.Environment.GetEnvironmentVariable("MS2_OSK_EXPECT");
        if (!string.IsNullOrEmpty(e) && e.Split(',') is { Length: 2 } p) { expectId = p[0]; expectPw = p[1]; }
        // MS2_OSK_SCREEN=WxH: a full screen drawn at W x H (on a larger window) before the login
        var sc = System.Environment.GetEnvironmentVariable("MS2_OSK_SCREEN");
        if (!string.IsNullOrEmpty(sc) && sc.Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int sw) && int.TryParse(wh[1], out int sh))
            screen = new Vector2I(sw, sh);
        Log($"path {FrontEndPadLayer.Osk}");
    }

    public override void _Process(double delta)
    {
        if (++ticks > 9000) { Check(false, $"timed out in phase {phase} (scene {GetTree().CurrentScene?.GetType().Name}, field {FieldForLog(Focused())})"); Done(); return; }
        if (wait > 0) { wait--; return; }
        var scene = GetTree().CurrentScene;
        var layer = FrontEndPadLayer.Instance;
        switch (phase)
        {
            case 0:
                if (scene is not LauncherScene) return;
                Check(FrontEndPadLayer.Osk == OskPath.Steam, $"keyboard path {FrontEndPadLayer.Osk}, expected Steam (SteamDeck=1 on Linux)");
                prevUse = GameOptions.GamePad.Use;
                GameOptions.GamePad.Use = true;
                if (screen is { } sz && !screenSet)
                {
                    // a full screen drawn at w x h on a larger window: the field's rect must reach Steam in window pixels
                    screenSet = true;
                    ScreenMode.ApplyRequest(new Ms2.Formats.Options.WindowRequest(true, false, sz.X, sz.Y));
                    Log($"full screen {sz.X}x{sz.Y} on a {DisplayServer.WindowGetSize()} window (content {ScreenMode.Emulated})");
                    wait = 30; return;
                }
                Log("launcher; South (A) for single player");
                Button(JoyButton.A, true); wait = 3; phase = 1; break;
            case 1:
                Button(JoyButton.A, false); phase = 2; break;
            case 2:
                if (scene is not LoginScene { DialogOpen: true }) return;
                wait = 20; phase = 3; break;
            case 3:
                showsAtId = layer?.VirtualKeyboardShowCount ?? 0;
                Check(FrontEndPadLayer.VirtualKeyboardShown && showsAtId == 1, $"one open on the id field (shown={FrontEndPadLayer.VirtualKeyboardShown}, shows={showsAtId})");
                Log($"id field focused (shows={showsAtId}); waiting for typed '{expectId}'");
                phase = 4; break;
            case 4:
                if (Focused() is not { } idf || idf.text != expectId) return;
                Check(!idf.displayAsPassword, "id field is not a password field");
                Log($"id field took X key presses: '{idf.text}'; South (A) to reopen the keyboard");
                Button(JoyButton.A, true); wait = 3; phase = 41; break;
            case 41:
                Button(JoyButton.A, false); wait = 10; phase = 42; break;
            case 42:
                // Steam's keyboard closes itself on its Enter / close button with the field still focused: South on that
                // field sends its open link once more and is not Enter (no login, the focus stays)
                int reShows = layer?.VirtualKeyboardShowCount ?? 0;
                Check(reShows == showsAtId + 1 && (layer?.VirtualKeyboardHideCount ?? 0) == 0,
                    $"South on the focused field: one more open, no close (shows {showsAtId} -> {reShows})");
                Check(scene is LoginScene && Focused() is { displayAsPassword: false } stay && stay.text == expectId,
                    $"South on the field neither logged in nor moved the focus (scene {scene?.GetType().Name}, field {FieldForLog(Focused())})");
                CheckLinkRect();
                showsAtId = reShows;
                Log($"South reopened the keyboard on the id field (shows={reShows}); West (X) to tab");
                Button(JoyButton.X, true); wait = 3; phase = 5; break;
            case 5:
                Button(JoyButton.X, false); wait = 10; phase = 6; break;
            case 6:
                int shows = layer?.VirtualKeyboardShowCount ?? 0;
                hidesBeforeLobby = layer?.VirtualKeyboardHideCount ?? 0;
                Check(FrontEndPadLayer.VirtualKeyboardShown && shows == showsAtId + 1 && hidesBeforeLobby == 0,
                    $"one more open on the password field and no close on the Tab (shows {showsAtId} -> {shows}, hides {hidesBeforeLobby})");
                // the login dialog masks m_inputPW itself (LoginDialogController.OnLoadComplete): the run proves the masked
                // field takes the keyboard's key presses and keeps its mask
                Check(Focused() is { displayAsPassword: true }, "the login dialog masks the password field");
                Log($"password field focused (shows={shows}); waiting for typed password + Return");
                phase = 7; break;
            case 7:
                if (Focused() is { } pwf && pwf.text == expectPw)
                {
                    Check(pwf.displayAsPassword, "the masked field kept its mask");
                    Log($"masked field took X key presses ({pwf.text.Length} chars, displayAsPassword={pwf.displayAsPassword})");
                    phase = 8;
                }
                return;
            case 8:
                if (scene is not CharacterListScene { ListReady: true }) return;
                int hides = layer?.VirtualKeyboardHideCount ?? 0;
                Check(!FrontEndPadLayer.VirtualKeyboardShown && hides == hidesBeforeLobby + 1, $"one close after Return logged in (shown={FrontEndPadLayer.VirtualKeyboardShown}, hides {hidesBeforeLobby} -> {hides})");
                Log($"Return logged in; character select (shows={layer?.VirtualKeyboardShowCount}, hides={hides})");
                Done(); break;
        }
    }

    /// <summary>The last open link's rectangle against the focused field's, in window pixels (the content's stretch to the
    /// window applied when the screen mode draws at another size).</summary>
    void CheckLinkRect()
    {
        var log = System.Environment.GetEnvironmentVariable("MS2_SHELL_OPEN_LOG");
        if (string.IsNullOrEmpty(log) || As3View.FocusedInputField(out var view) is not { } tf) return;
        string last = null;
        foreach (var l in System.IO.File.ReadAllLines(log)) if (l.StartsWith("steam://open/keyboard", System.StringComparison.Ordinal)) last = l;
        if (last == null) { Check(false, "no open link logged"); return; }
        var q = System.Web.HttpUtility.ParseQueryString(last[(last.IndexOf('?') + 1)..]);
        int lx = int.Parse(q["XPosition"]), ly = int.Parse(q["YPosition"]), lw = int.Parse(q["Width"]), lh = int.Parse(q["Height"]);
        var r = view.FieldScreenRect(tf);
        var win = DisplayServer.WindowGetSize();
        var e = ScreenMode.Emulated ?? win;
        // the content scaled by one factor to fit the window, centred, bars on the long side (the root's stretch, aspect kept)
        double k = System.Math.Min((double)win.X / e.X, (double)win.Y / e.Y);
        double ex = r.Position.X * k + (win.X - e.X * k) * 0.5, ey = r.Position.Y * k + (win.Y - e.Y * k) * 0.5;
        double ew = r.Size.X * k, eh = r.Size.Y * k;
        bool near = System.Math.Abs(lx - ex) <= 2 && System.Math.Abs(ly - ey) <= 2 && System.Math.Abs(lw - ew) <= 2 && System.Math.Abs(lh - eh) <= 2;
        Check(near, $"link rect {lx},{ly} {lw}x{lh} is the field in window pixels {ex:0},{ey:0} {ew:0}x{eh:0} (content {e}, window {win})");
        Log($"link rect {lx},{ly} {lw}x{lh}; field {r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0} in content {e.X}x{e.Y}, window {win.X}x{win.Y}");
    }

    void Done()
    {
        GameOptions.GamePad.Use = prevUse;
        GameOptions.FilePathOverride = null;
        try { System.IO.Directory.Delete(TempOptionsDir, true); } catch { }
        GD.Print(fails.Count == 0 ? "steam osk: PASS" : $"steam osk: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
