using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// The cut scene movie pane's usm player (UICutSceneMovie::PlayUsm @0x14190ffc0, uicutscenemovie.cpp:392-404: the movie's
/// VideoPlayer plays the path under the movie folder). The picture covers the screen on black, over the HUD (the pane is on
/// UI layer 2, vfunc_52 :88). The usm's end (vfunc_31 "end", :279-284) and a load error (vfunc_30 "error", :271-275) stop
/// the pane (vfunc_53; the intro story's npc talk follows either) with nothing sent, so the server's trigger goes on at its own fallback unless the player skips (Esc asks box 0x88c,
/// <see cref="Ms2.Ui.Hud.CutSceneMovie.AskExitOnEsc"/>, and a click on m_exit asks it too, <see cref="CutSceneBackMouse"/>; its OK runs Exit).
/// The movie's sound is the usm's ADX stream, played at <c>MuteAll ? 0 : GetMovieVolume()</c> (:397, <see cref="Ms2.Formats.Options.GameOption.Sound.EffectiveMovieVolume"/>),
/// set before Play as the client does (see <see cref="VideoPlayerNode"/>).
/// The start offset (Seek(m_68), :399) is <see cref="Ms2.Ui.Hud.CutSceneMovie.StartSeconds"/>: every client caller passes 0.0f, so playing from the start is the seek.
/// The pane's own movie (<see cref="HudScene.TickCutSceneSwf"/>) draws m_exit, the skip window, over the picture.
/// STILL-OPEN: a start time above 0 (the player has no seek; no caller sends one).
/// </summary>
public partial class HudScene
{
    CanvasLayer cutSceneLayer;
    ColorRect cutSceneBack;
    VideoPlayerNode cutSceneVideo;
    string cutScenePath;
    int cutScenePlay;       // CutSceneMovie.Plays of the movie the player has
    string cutSceneSubtitle = "";

    /// <summary>Harness: the usm layer is up.</summary>
    public bool CutSceneVideoShown => cutSceneLayer?.Visible == true;

    /// <summary>Harness: the usm player's clock in seconds, -1 without a player.</summary>
    public double CutSceneVideoTimeScripted => cutSceneVideo?.Time ?? -1;

    /// <summary>Plays the pane's usm while it plays: true when a usm shows (or ended this frame), false for a swf or no movie.
    /// Called every frame, with a movie or not, so the layer goes when the movie stops or the session ends.</summary>
    bool TickCutSceneVideo(Ms2.Ui.Hud.CutSceneMovie movie)
    {
        string path = movie?.IsPlaying == true ? movie.Path : null;
        int play = path != null ? movie.Plays : 0;
        if (path != cutScenePath || play != cutScenePlay)
        {
            cutScenePath = path;
            cutScenePlay = play;
            cutSceneSubtitle = "";
            cutSceneVideo?.Stop();
            if (cutSceneLayer != null) cutSceneLayer.Visible = false;
            if (Ms2.Ui.Hud.CutSceneMovie.IsUsm(path))
            {
                EnsureCutSceneLayer();
                cutSceneVideo.SoundVolume = GameOptions.Current.SoundOption.EffectiveMovieVolume;      // SetVolume before Play (:397)
                if (movie.StartSeconds != 0f) GD.Print($"cut scene movie {movie.CutSceneId}: start at {movie.StartSeconds}s is not supported, plays from the start");      // Seek(m_68) (:399)
                if (cutSceneVideo.Play(assets.Packs, path, false)) { cutSceneLayer.Visible = true; GD.Print($"cut scene movie {movie.CutSceneId}: {path} plays"); }
                else { GD.Print($"cut scene movie {movie.CutSceneId}: {path} cannot be read, stopped"); movie.Stop(); cutScenePath = null; return true; }   // vfunc_30
            }
        }
        if (cutSceneVideo == null || path == null || !Ms2.Ui.Hud.CutSceneMovie.IsUsm(path)) return false;
        var size = GetViewport().GetVisibleRect().Size;
        cutSceneBack.Size = size;
        var v = cutSceneVideo.Video;
        float scale = v == null || v.Width <= 0 || v.Height <= 0 ? 1 : Mathf.Min(size.X / v.Width, size.Y / v.Height);
        var fit = v == null ? size : new Vector2(v.Width * scale, v.Height * scale);   // the whole picture, centred on black
        cutSceneVideo.Size = fit;
        cutSceneVideo.Position = (size - fit) / 2;
        // the player's subtitle goes to the pane's VideoPlayer on a change (SendSubtitle @0x140025990), once the pane's movie has loaded
        string subtitle = cutSceneVideo.Subtitle;
        if (subtitle != cutSceneSubtitle && cutSceneSwfPane?.Subtitle(subtitle) == true)
        {
            cutSceneSubtitle = subtitle;
            if (Ms2Godot.Net.LiveSession.LiveCheck && CutSceneSubtitleScripted() is { } s) GD.Print($"live: cut scene subtitle {s.Cue} text=\"{s.Text}\" drawn=\"{s.Drawn}\" at {s.Bounds}");
        }
        return true;
    }

    /// <summary>
    /// The black backdrop stops the mouse so the field under the picture takes no click. As a Godot Control it sees the mouse in the
    /// GUI stage, before the pane's movie (<see cref="TickCutSceneSwf"/>), which reads the mouse in its unhandled stage, so on its own
    /// it would keep every click from m_exit, the skip window drawn over the picture. In the client the picture is the pane's own
    /// m_videoPlayer (PlayUsm @0x14190ffc0, uicutscenemovie.cpp:392-404) and the pane sits on UI layer 2 (vfunc_52, :88), over the
    /// HUD: GFxManager::HandleWindowMessage (@0x1422b0a70, gfxmanager.cpp:953-957) hands the mouse to the movies top first, the hit
    /// test finds m_exit and the click is onExit (vfunc_28 @0x14190f840, :296-298), the skip confirm, box 0x88c. Here every mouse event on the backdrop goes on to the
    /// pane's movie in viewport coordinates; a point off m_exit stays with the backdrop.
    /// </summary>
    void CutSceneBackMouse(InputEvent e)
    {
        if (e is not InputEventMouse || cutSceneSwfMovie?.View is not { } view || !IsInstanceValid(view) || !view.IsVisibleInTree()) return;
        view._UnhandledInput(e.XformedBy(cutSceneBack.GetGlobalTransformWithCanvas()));
    }

    void EnsureCutSceneLayer()
    {
        if (cutSceneLayer != null) return;
        AddChild(cutSceneLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs, Visible = false });   // Cutscene (33): over the talk, under the message box (the exit box 0x88c shows over the movie)
        cutSceneLayer.AddChild(cutSceneBack = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Stop });
        cutSceneBack.GuiInput += CutSceneBackMouse;
        cutSceneLayer.AddChild(cutSceneVideo = new VideoPlayerNode());
        cutSceneVideo.SoundStarted += note =>
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cut scene movie {Ms2Godot.Net.LiveSession.Instance?.Movie?.CutSceneId}: {cutScenePath} sound: {note}, player {(cutSceneVideo.SoundPlaying ? "playing" : "idle")} {cutSceneVideo.SoundVolumeDb?.ToString("F1") ?? "-"} dB");
        };
        cutSceneVideo.Finished += () =>
        {
            var movie = Ms2Godot.Net.LiveSession.Instance?.Movie ?? OfflineCutSceneMovie;     // offline (headless checks): the HUD's own movie state
            GD.Print($"cut scene movie {movie?.CutSceneId}: {cutScenePath} ended, stopped");
            if (movie?.IsPlaying == true && movie.Plays == cutScenePlay) movie.Stop();      // vfunc_31 "end" -> vfunc_53
        };
    }
}
