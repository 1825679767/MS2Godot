using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The cut scene movie pane's swf player (UICutSceneMovie::PlaySwf @0x141910110, uicutscenemovie.cpp:407-415): the pane's movie
/// (uicutscenemovie, <see cref="CutSceneMovieController"/> on the generated route) loads the swf cut scene movie itself
/// (playSwfMovie), plays it on its black backdrop and calls onSwfStop at its last frame. The pane is on UI layer 2 (vfunc_52
/// :87), so it covers the HUD: it has its own canvas layer above the HUD's. The stop (vfunc_53) hides the movie and the pane goes
/// when its onHideComplete comes.
/// The movie's sound is the swf's own stream sound (SoundStreamHead + one SoundStreamBlock per frame, ADPCM or MP3: every shipped
/// cut scene swf has exactly this and no event sounds, no DefineSound, no Sound in its script): the client hands it to its GFx
/// sound renderer, whose master volume PlaySwf sets first to <c>MuteAll ? 0 : GetMovieVolume()</c> (GFxManager::SetMasterVolume
/// @0x1422afdd0, uicutscenemovie.cpp:411-413); here <see cref="Ms2.Formats.Options.GameOption.Sound.EffectiveMovieVolume"/> is that
/// value and the stream plays in one player, from where the movie is when it has decoded, until the pane is unloaded.
/// The player keeps its own gain and is not on <see cref="SoundBuses.Movie"/>: that bus is the hud video's (UIVideoContents::SetVideoMuted
/// @0x14135afa0, uiupperhuddialog.cpp:1144-1158, which only CSoundEventMgr::SetAllMute reaches, soundeventmgr.cpp:1711-1723 through
/// CUIService::FUN_141adbf70, uiservice.cpp:1241-1246), and the window's focus loss mutes it without the focus gain unmuting it
/// (windowservice.cpp:801-831). The cut scene movie never reads that mute: its volume is set once, when it plays (:397, :413), so a
/// cut scene after an alt-tab is audible in the client and here.
/// Sound fade during cut scenes (SetSoundFade @0x14190f270, uicutscenemovie.cpp:197-213) is driven by
/// <see cref="Ms2.Ui.Hud.CutSceneMovie.SoundFade"/> (<see cref="FieldAudio.CutSceneSoundFade"/>).
/// Deviation from the client: the swf plays at its own frame rate on the real clock, following its stream sound
/// (<see cref="CutSceneMovieController.StepSwf"/>). The client runs it at the root movie's 60 fps, at most one movie frame per
/// game frame.
/// STILL-OPEN: a non-zero start offset (no client caller passes one).
/// </summary>
public partial class HudScene
{
    CanvasLayer cutSceneSwfLayer;
    CutSceneMovieController cutSceneSwfPane;
    MovieDialog cutSceneSwfMovie;
    string cutSceneSwfPath;
    int cutSceneSwfPlay;                 // CutSceneMovie.Plays of the movie the pane has
    AudioStreamPlayer cutSceneSwfSound;
    int cutSceneSwfSoundGeneration;
    bool cutSceneSwfSoundWaits;          // built before the movie's first frame: it plays with that frame
    float cutSceneSwfSoundSeconds, cutSceneSwfSoundLatency;
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> cutSceneSwfSoundReady = new();

    /// <summary>Harness: the cut scene swf's stream sound plays now.</summary>
    public bool CutSceneSwfSoundPlaying => cutSceneSwfSound != null && GodotObject.IsInstanceValid(cutSceneSwfSound) && cutSceneSwfSound.Playing;

    /// <summary>Each frame: a swf path that starts makes the pane and plays it; the path that stops (Esc, the movie's own end, the
    /// server's stop) hides it; the pane goes with its onHideComplete. A usm path makes the pane too, over the HUD's video player: the pane
    /// draws the skip window (m_exit) over the picture (PlayUsm :392-404 plays in the pane's m_videoPlayer, the pane's own backdrop stays hidden).</summary>
    void TickCutSceneSwf(Ms2.Ui.Hud.CutSceneMovie movie, double realDelta)
    {
        while (cutSceneSwfSoundReady.TryDequeue(out var start)) start();
        string path = movie?.IsPlaying == true ? movie.Path : null;
        int play = path != null ? movie.Plays : 0;
        if (path != cutSceneSwfPath || play != cutSceneSwfPlay)
        {
            if (cutSceneSwfPane != null && !cutSceneSwfPane.Hiding) cutSceneSwfPane.Stop();      // vfunc_53 -> the movie's hide
            if (path != null) { FreeCutSceneSwf(); OpenCutSceneSwf(movie, path); }               // a new movie replaces the old at once
            cutSceneSwfPath = path;
            cutSceneSwfPlay = play;
        }
        // the loaded swf at its own rate on the real clock (the UI's), synced to its stream sound: the picture catches up when the
        // sound leads (StepSwf), the sound moves to the picture when the picture leads (SetPosition, sfr_gfx_08e.cpp:430-433)
        if (cutSceneSwfPane == null) return;
        if (cutSceneVideo != null && Ms2.Ui.Hud.CutSceneMovie.IsUsm(path)) cutSceneSwfPane.VideoTime(cutSceneVideo.Time);     // vfunc_15: the intro story's skip button
        bool playing = CutSceneSwfSoundPlaying;
        double heard = playing ? Math.Max(0, cutSceneSwfSound.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - cutSceneSwfSoundLatency) : -1;
        cutSceneSwfPane.StepSwf(realDelta, heard);
        if (cutSceneSwfSoundWaits) { if (cutSceneSwfPane.SwfContentUp) PlayCutSceneSwfSound(); }
        else if (playing && cutSceneSwfPane.SwfDriven && cutSceneSwfPane.SwfClock - heard > 0.1 && cutSceneSwfPane.SwfClock + cutSceneSwfSoundLatency < cutSceneSwfSoundSeconds)
            cutSceneSwfSound.Seek((float)(cutSceneSwfPane.SwfClock + cutSceneSwfSoundLatency));     // heard = the picture's clock again
    }

    void OpenCutSceneSwf(Ms2.Ui.Hud.CutSceneMovie movie, string path)
    {
        if (assets == null || hudModel == null)
        {
            // a swf with no pane to play in gets no onSwfStop, so no vfunc_53 would come: stop it as an unreadable movie stops
            // (vfunc_30), which also ends its sound fade's hold. A usm plays on in the HUD's video player and ends there.
            if (!Ms2.Ui.Hud.CutSceneMovie.IsUsm(path))
            {
                if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cut scene movie {movie.CutSceneId}: {path} has no pane, stopped");
                movie.Stop();
            }
            return;
        }
        // ShowSkipButton's key (uicutscenemovie.cpp:368): the pad's cancel key with the pad option on
        var c = new CutSceneMovieController(movie, static () => KeyTable.GamepadInUse, () => hudModel?.Keys?.SkipKeyCap(null))
        {
            IntroSkipTime = World.FieldContents.Constants(assets.Packs).Float(Ms2.Ui.Hud.CutSceneMovie.IntroSkipTimeKey, Ms2.Ui.Hud.CutSceneMovie.DefaultIntroSkipTime),
        };
        var size = ScreenMode.PixelSize(GetWindow());
        c.HideComplete += () => { if (cutSceneSwfPane == c) FreeCutSceneSwf(); };
        if (Ms2Godot.Net.LiveSession.LiveCheck)
        {
            ulong opened = Time.GetTicksMsec();
            int id = movie.CutSceneId;
            c.SwfStopped += () => GD.Print($"cut scene movie {id}: {path} reached its last frame {(Time.GetTicksMsec() - opened) / 1000.0:F2} s after the open, own clock {c.SwfClock:F2} s at {c.SwfFrameRate} fps{(movie.IsPlaying ? ", Trigger stop request sent" : "")}");
        }
        cutSceneSwfPane = c;
        if (cutSceneSwfLayer == null) AddChild(cutSceneSwfLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs });   // Cutscene (33): over the talk, under the message box
        cutSceneSwfMovie = new MovieDialog(assets, c, hudModel, size);
        cutSceneSwfLayer.AddChild(cutSceneSwfMovie);
        bool usm = Ms2.Ui.Hud.CutSceneMovie.IsUsm(path);
        if (usm) MoveChild(cutSceneSwfLayer, GetChildCount() - 1);      // over the usm's video layer, which has the same layer number
        c.Play(path);
        if (!usm) StartCutSceneSwfSound(movie.CutSceneId, path);        // a usm's sound is the video player's ADX stream
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cut scene movie {movie.CutSceneId}: {path} plays in the pane");
    }

    /// <summary>PlaySwf's volume (@0x141910110, :411-413) and the movie's own stream sound. The stream decodes on a pool thread
    /// (an MP3 stream takes a fraction of a second). It starts with the movie's first frame, or at the movie's own clock when it is
    /// ready later, so picture and sound stay together.</summary>
    void StartCutSceneSwfSound(int cutSceneId, string path)
    {
        StopCutSceneSwfSound();
        int generation = ++cutSceneSwfSoundGeneration;
        float volume = GameOptions.Current.SoundOption.EffectiveMovieVolume;
        var packs = assets.Packs;
        bool live = Ms2Godot.Net.LiveSession.LiveCheck;
        Task.Run(() =>
        {
            Ms2.Audio.Pcm16 pcm = null;
            string note = null;
            try
            {
                var entry = packs.FindByFileName("Resource/Gfx", System.IO.Path.GetFileNameWithoutExtension(path) + ".gfx");
                if (entry == null) note = "the movie is not shipped";
                else
                {
                    var movie = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
                    double rate = movie.FrameRate;
                    cutSceneSwfSoundReady.Enqueue(() => { if (generation == cutSceneSwfSoundGeneration && cutSceneSwfPane != null) cutSceneSwfPane.SwfFrameRate = rate; });
                    pcm = Ms2.Audio.SwfStreamDecoder.Decode(movie);
                    if (pcm == null) note = "the movie has no stream sound";
                    else note = $"{(movie.SoundStream.Codec == 1 ? "ADPCM" : movie.SoundStream.Codec == 2 ? "MP3" : "PCM")} {pcm.Rate} Hz x{pcm.Channels} {pcm.Seconds:F2}s";
                }
            }
            catch (Exception e) { note = $"cannot be decoded ({e.GetType().Name}: {e.Message})"; }
            cutSceneSwfSoundReady.Enqueue(() => FinishCutSceneSwfSound(generation, cutSceneId, path, pcm, note, volume, live));
        });
    }

    /// <summary>The main-thread end of <see cref="StartCutSceneSwfSound"/>: builds the player from the decoded PCM and starts it at the
    /// movie's own clock, or with the movie's first frame when that is not up yet (the client starts the stream with the content's
    /// first frame, sfr_gfx_08e.cpp:404-411). Volume 0 builds it without playing.</summary>
    void FinishCutSceneSwfSound(int generation, int cutSceneId, string path, Ms2.Audio.Pcm16 pcm, string note, float volume, bool live)
    {
        if (generation != cutSceneSwfSoundGeneration || cutSceneSwfPane == null) return;      // the movie stopped while it decoded
        if (pcm == null) { if (live) GD.Print($"cut scene movie {cutSceneId}: {path} sound: {note}"); return; }
        var player = new AudioStreamPlayer
        {
            Name = "CutSceneSwfSound",
            Stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = pcm.Channels == 2, MixRate = pcm.Rate, Data = pcm.ToBytes() },
            VolumeDb = volume <= 0f ? -80f : Mathf.LinearToDb(volume),
        };
        AddChild(player);
        cutSceneSwfSound = player;
        cutSceneSwfSoundSeconds = (float)pcm.Seconds;
        cutSceneSwfSoundLatency = (float)AudioServer.GetOutputLatency();     // once per open: the docs call it potentially costly
        cutSceneSwfSoundWaits = volume > 0f;
        string start = volume <= 0f ? "silent" : cutSceneSwfPane.SwfContentUp ? $"plays from {cutSceneSwfPane.SwfClock:F2}s" : "plays with the movie's first frame";
        if (cutSceneSwfPane.SwfContentUp) PlayCutSceneSwfSound();
        if (live) GD.Print($"cut scene movie {cutSceneId}: {path} sound: {note}, volume {volume:F2} ({start}), movie bus {SoundBuses.BusGain(SoundBuses.Movie):F2}, categories {(Ms2.Formats.Options.SoundMix.Shared.AppActive ? "on" : "muted")}");
    }

    /// <summary>The built stream sound starts at the picture's own clock (0 on the movie's first frame).</summary>
    void PlayCutSceneSwfSound()
    {
        if (!cutSceneSwfSoundWaits) return;
        cutSceneSwfSoundWaits = false;
        float offset = (float)cutSceneSwfPane.SwfClock;
        if (offset < cutSceneSwfSoundSeconds) cutSceneSwfSound.Play(offset);
        if (Ms2Godot.Net.LiveSession.LiveCheck && offset == 0f) GD.Print($"cut scene movie {Ms2Godot.Net.LiveSession.Instance?.Movie?.CutSceneId}: {cutSceneSwfPath} sound plays with the movie's first frame");
    }

    /// <summary>Harness: the 0-based frame of the loaded cut scene swf's main timeline, or -1 without one (a before/after shot at the same frame).</summary>
    public int CutSceneSwfFrame()
    {
        var host = cutSceneSwfPane?.Host;
        if (host == null) return -1;
        var content = host.Get(host.Get(host.Entity, "m_swfLoader"), "content");
        return content is Ms2.Avm2.Flash.AsMovieClip mc ? mc.Frame : -1;
    }

    /// <summary>Harness: the exit button of the swf pane clicked with the mouse on the movie's own m_exit (the click reaches the movie's
    /// onExit, which asks box 0x88c). False without a pane or a visible button.</summary>
    public bool CutSceneSwfExitClickScripted()
    {
        var host = cutSceneSwfPane?.Host;
        if (host?.Child("m_exit") is not Ms2.Avm2.Flash.AsDisplayObject exit || !exit.IsVisible) return false;
        var b = exit.GetBounds(null);
        host.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        return true;
    }

    /// <summary>Harness: the viewport point of the pane's visible m_exit (a real mouse click goes there through the window's input),
    /// null without a pane or a visible button.</summary>
    public Vector2? CutSceneSwfExitPointScripted()
    {
        var host = cutSceneSwfPane?.Host;
        if (cutSceneSwfMovie?.View == null || host?.Child("m_exit") is not Ms2.Avm2.Flash.AsDisplayObject exit || !exit.IsVisible) return null;
        var b = exit.GetBounds(null);
        return cutSceneSwfMovie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
    }

    /// <summary>Harness: the usm cue the pane was last given, the text of its VideoPlayer's m_subtitle field, the html the view
    /// draws for it (FieldTextSource, which a key left as the field's html shows raw while its text holds the caption), the
    /// field's stage bounds and whether the field spans the pane's stage; null without a loaded pane or field.</summary>
    public (string Cue, string Text, string Drawn, string Bounds, bool Spans)? CutSceneSubtitleScripted()
    {
        var host = cutSceneSwfPane?.Host;
        if (host?.Entity == null || host.Child("m_videoPlayer") is not { } player || host.Get(player, "m_subtitle") is not Ms2.Avm2.Flash.AsTextField field) return null;
        var b = field.GetBounds(null);
        double stageW = host.Player?.StageW ?? 0, stageH = host.Player?.StageH ?? 0;
        return (cutSceneSubtitle, field.text, FieldTextSource.Html(field) ?? field.text, $"{b.X:0},{b.Y:0} {b.W:0}x{b.H:0} on stage {stageW:0}x{stageH:0}", System.Math.Abs(b.W - stageW) <= 1);
    }

    /// <summary>Harness: the pane's state (made, loaded, hiding, m_exit visible and its alpha) for a live log line.</summary>
    public string CutSceneSwfPaneScripted()
    {
        var host = cutSceneSwfPane?.Host;
        if (cutSceneSwfPane == null) return $"no pane (path {cutSceneSwfPath ?? "-"})";
        var exit = host?.Entity != null ? host.Child("m_exit") as Ms2.Avm2.Flash.AsDisplayObject : null;
        return $"pane loaded {host?.Entity != null}, hiding {cutSceneSwfPane.Hiding}, m_exit {(exit == null ? "none" : $"visible {exit.IsVisible} alpha {exit.alpha:0.00}")}, layer {cutSceneSwfLayer?.Layer} index {cutSceneSwfLayer?.GetIndex()}";
    }

    void StopCutSceneSwfSound()
    {
        cutSceneSwfSoundGeneration++;
        cutSceneSwfSoundWaits = false;
        if (cutSceneSwfSound != null && GodotObject.IsInstanceValid(cutSceneSwfSound))
        {
            cutSceneSwfSound.Stop();
            cutSceneSwfSound.QueueFree();
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cut scene movie {Ms2Godot.Net.LiveSession.Instance?.Movie?.CutSceneId}: {cutSceneSwfPath} sound stopped");
        }
        cutSceneSwfSound = null;
    }

    void FreeCutSceneSwf()
    {
        StopCutSceneSwfSound();
        cutSceneSwfPane?.Detach();      // the state outlives the pane: its Esc and box answer go to the next pane
        if (cutSceneSwfMovie == null) { cutSceneSwfPane = null; return; }
        cutSceneSwfMovie.Host.Unload();
        cutSceneSwfMovie.QueueFree();
        cutSceneSwfMovie = null;
        cutSceneSwfPane = null;
    }
}
