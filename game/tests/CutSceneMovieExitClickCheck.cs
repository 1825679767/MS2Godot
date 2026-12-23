using System.Linq;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cut_scene_movie_exit_click.tscn, with game data), GitHub issue #65: the skip window of a usm cut scene
/// movie takes the window's mouse. In the client the click on m_exit is the pane's onExit (UICutSceneMovie vfunc_28 @0x14190f840,
/// uicutscenemovie.cpp:296-298), which asks box 0x88c; its OK runs Exit (@0x141910220), the Trigger request with the cut scene id.
/// It opens the HUD offline, enters the cut scene sub scene as the first entry's trigger does before its movie (the key mode on, which
/// hides the field's layers with the box's own layer 25), and starts the first entry's movie (common\Common_Opening.usm, cut scene id 1; or a swf path, <c>-- --movie=&lt;path&gt;</c>) on the HUD's own movie state.
/// The inventory is open under the movie: Esc shows box 0x88c and closes no window, and Esc again closes the box alone.
/// Once m_exit shows, a press off the button asks nothing; a real press and release on m_exit (through Input, so it meets the usm's
/// full-screen backdrop first) shows box 0x88c, drawn over the movie, with nothing sent and the movie still playing; Enter answers it and sends one request;
/// the server's stop (StopIfCutScene) takes the movie down. Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class CutSceneMovieExitClickCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64; the press needs the real layout
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CutSceneMovieExitClickDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class CutSceneMovieExitClickDriver : Node
{
    /// <summary>The movie: the first entry's usm, or <c>--movie=&lt;path&gt;</c> after <c>--</c> (a swf path plays in the pane's own movie).</summary>
    static readonly string Path = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--movie="))?["--movie=".Length..] ?? "common\\Common_Opening.usm";
    static readonly bool Usm = CutSceneMovie.IsUsm(Path);
    HudScene hud;
    CutSceneMovie movie;
    int stage, wait, sends;
    bool inventory;         // it was open when the movie started
    readonly ulong startMs = Time.GetTicksMsec();

    static void Click(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
        Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = false });
    }

    string State() => $"playing {movie?.IsPlaying}, sends {sends}, usm layer {hud?.CutSceneVideoShown}, box {(hud?.ShownBoxScripted() is { } b ? $"\"{b.Msg}\"" : "-")} drawn {MessageBoxLayer.Instance?.Drawn}, {hud?.CutSceneSwfPaneScripted()}";

    void Finish(bool ok, string what)
    {
        GD.Print("cut scene movie exit click: " + (ok ? "OK " : "FAIL ") + what + " (" + State() + ")");
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Finish(false, $"timed out at stage {stage}"); return; }
        switch (stage)
        {
            case 0:
            {
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h; wait = 0;
                typeof(HudScene).GetMethod("ToggleInventory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(hud, null);
                inventory = hud.InventoryOpen;
                MovieLayerHost.Layers.EnterCutScene();   // the trigger's cinematic UI 1 before the movie (key mode on)
                hud.OfflineCutSceneMovie = movie = new CutSceneMovie(_ => sends++) { Layers = MovieLayerHost.Layers };
                movie.Start(Path, 1);
                stage = 1;
                return;
            }
            case 1:     // the usm plays and the pane shows m_exit over it
            {
                if (!movie.IsPlaying) { Finish(false, "the movie stopped before m_exit showed (the usm could not be read?)"); return; }
                if (Usm && !hud.CutSceneVideoShown || hud.CutSceneSwfExitPointScripted() == null) { if (++wait > 1200) Finish(false, "m_exit never showed"); return; }
                if (++wait < 60) return;
                if (!inventory) { Finish(false, "the inventory did not open under the movie"); return; }
                if (!hud.EscScripted() || hud.ShownBoxScripted() is not { } asked || asked.Msg != MessageBoxData.Common(0x88c)) { Finish(false, "Esc over an open window did not ask the skip confirm"); return; }
                if (!hud.InventoryOpen) { Finish(false, "Esc closed the window under the movie"); return; }
                hud.EscScripted();              // the box's own Esc: no
                if (!MessageBoxQueue.IsIdle || sends != 0 || !movie.IsPlaying || !hud.InventoryOpen) { Finish(false, "Esc at the skip confirm did not just close it"); return; }
                Click(new Vector2(60, 60));     // off the button: the backdrop keeps it, no box
                wait = 0; stage = 2;
                return;
            }
            case 2:
            {
                if (++wait < 15) return;
                if (!MessageBoxQueue.IsIdle) { Finish(false, "a press off m_exit asked a box"); return; }
                Click(hud.CutSceneSwfExitPointScripted() ?? Vector2.Zero);
                wait = 0; stage = 3;
                return;
            }
            case 3:     // onExit: box 0x88c, nothing sent yet
            {
                if (hud.ShownBoxScripted() is not { } box || box.Msg != MessageBoxData.Common(0x88c)) { if (++wait > 120) Finish(false, "a press on m_exit did not show the skip confirm (box 0x88c)"); return; }
                if (sends != 0 || !movie.IsPlaying) { Finish(false, "the press sent or stopped before the answer"); return; }
                if (MessageBoxLayer.Instance?.Drawn != true) { Finish(false, "the skip confirm is up but not drawn (its layer is hidden)"); return; }
                if (++wait < 15) return;
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
                wait = 0; stage = 4;
                return;
            }
            case 4:     // the OK ran Exit: one Trigger request; the movie plays on until the server's stop
            {
                if (sends == 0) { if (++wait > 120) Finish(false, "the skip confirm's OK sent nothing"); return; }
                if (sends != 1) { Finish(false, "the OK sent more than one request"); return; }
                movie.StopIfCutScene(1);
                wait = 0; stage = 5;
                return;
            }
            case 5:
            {
                bool up = Usm ? hud.CutSceneVideoShown : !hud.CutSceneSwfPaneScripted().StartsWith("no pane") && !hud.CutSceneSwfPaneScripted().Contains("hiding True");
                if (up) { if (++wait > 120) Finish(false, "the server's stop left the movie up"); return; }
                if (!MovieLayerHost.Layers.IsVisible(Ms2.Ui.CommonDepth.GuideEvent)) { Finish(false, "the stop left the guide layer hidden"); return; }
                MovieLayerHost.Layers.LeaveCutScene();
                Finish(true, $"{Path}: m_exit's press asked box 0x88c drawn over the movie, its OK sent one request, the stop took the movie down");
                return;
            }
        }
    }
}
