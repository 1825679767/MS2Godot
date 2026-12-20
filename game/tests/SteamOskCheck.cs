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
