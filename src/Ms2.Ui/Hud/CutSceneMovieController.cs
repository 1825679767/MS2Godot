using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICutSceneMovie (ms2/client/ms2/uicutscenemovie.cpp, UI id 0x4e7e, movie "uicutscenemovie"): the C++ side of the movie's
/// CutSceneMovie entity, on the generated route, for a swf cut scene movie. UICutSceneMovie::PlaySwf (@0x141910110, :407-415)
/// only calls the movie's playSwfMovie(path); the movie's own Loader loads the second movie (Loader.load of the path), and
/// once it is loaded (onSwfLoadComplete) aligns it on the stage and listens to its ENTER_FRAME: at its last frame the movie
/// stops it and calls onSwfStop (onPlayEnterFrame), which UICutSceneMovie::vfunc_28 (@0x14190f840, :296-301) takes to Exit().
/// The stop (vfunc_53 @0x14190ed50, :107-129) calls the movie's hide (a tween out of the black backdrop and the content); the
/// movie's onHideComplete (unloadAndStop of the loaded movie, then the call below) ends the pane (:288-293).
/// The state (the path, the cut scene id, Exit's send) is <see cref="CutSceneMovie"/>.
/// The exit button's click (onExit) and Esc ask box 0x88c (<see cref="CutSceneMovie.AskExit"/>, <see cref="CutSceneMovie.AskExitOnEsc"/>);
/// the box's OK runs Exit, shows m_exit and plays its "hide". The movie's sound is the swf's stream sound, played by the HUD (the
/// volume is PlaySwf's, :411-413).
/// The pane's other virtuals need no code of their own here: vfunc_26 (@0x14190f070, unload: RemoveTween @0x14190f350 calls the
/// movie's removeTween, then m_pExit = NULL) ends with the pane, which drops the movie and the exit button reference together;
/// vfunc_17 (@0x14190fbe0, size the video player to its size) is the usm layer's per-frame fit (HudScene.CutSceneVideo); vfunc_30
/// (@0x14190f760, an error whose path is the playing one ends the pane through vfunc_53) and vfunc_31 (@0x14190f7d0, the cue point "end"
/// ends it too) are the movie's own player's calls, answered below (OnMovieStatus, onMovieCuePoint); a usm played by the HUD's player
/// has the same two ends there.
/// STILL-OPEN: the start offset, the "cut_scene_stop" log.
/// </summary>
public sealed class CutSceneMovieController : UiController
{
    public override string Movie => "uicutscenemovie";
    /// <summary>CutSceneMovie's own method (the movie's CutSceneMovie class).</summary>
    protected override string EntityMethod => "playSwfMovie";
    protected override bool IsDialog => false;                  // a UISwfEntity on layer 2
    public override int LoadLayer => CommonDepth.Cutscene;   // m_2c = 0x21 (uicutscenemovie.cpp:69)
    public override string TypeName => "CutSceneMovie";
    public override bool FullViewportOverlay => true;

    public readonly CutSceneMovie State;

    /// <summary>The path playSwfMovie got, or null when none plays (m_strPath).</summary>
    public string Playing { get; private set; }
    /// <summary>The movie's hide was called and its onHideComplete has not come.</summary>
    public bool Hiding { get; private set; }
    /// <summary>The movie's onHideComplete came: the pane is done (FUN_1422dc080, m_strPath emptied).</summary>
    public event Action HideComplete;
    /// <summary>The movie's swf ended (onSwfStop), after Exit ran.</summary>
    public int SwfStops { get; private set; }

    string pending;
    readonly Func<bool> gamepad;
    readonly Func<string> gamepadKeyName;

    /// <param name="gamepad">The game option's gamepad flag (ShowSkipButton :562): the skip key is the action key's name.</param>
    /// <param name="gamepadKeyName">GetActionKeyName(0x49409, 2) of the key table.</param>
    public CutSceneMovieController(CutSceneMovie state, Func<bool> gamepad = null, Func<string> gamepadKeyName = null)
    {
        State = state;
        this.gamepad = gamepad;
        this.gamepadKeyName = gamepadKeyName;
        state.ExitButtonVisible = ExitButtonVisible;         // Esc asks only while m_exit is there and visible (vfunc_13 :246-254)
        state.ExitAnswered += OnExitAnswered;
    }

    /// <summary>m_exit's visibility (ASDisplayObject::GetVisible): false until the movie is loaded and ShowSkipButton ran.</summary>
    bool ExitButtonVisible() => Host?.Entity != null && Host.Child("m_exit") is { } exit && Rt.ToBoolean(Host.Get(exit, "visible"));

    /// <summary>OnMessage's yes (@0x14190f980, :315-318): m_exit->vfunc_3(1) (SetVisible(true)) and vfunc_13("hide") (gotoAndPlay "hide").</summary>
    void OnExitAnswered()
    {
        if (Host?.Entity == null || Host.Child("m_exit") is not { } exit) return;
        Host.SetVisible(exit, true);
        Host.Invoke(exit, "gotoAndPlay", "hide");
    }

    public bool Loaded => Host?.Entity != null;

    /// <summary>The host frees this pane (its movie is unloaded): the cut scene state stops reading this pane's m_exit and running its
    /// box answer, so the next movie's Esc reads its own pane (or <see cref="CutSceneMovie.ExitShown"/> without one) and the freed
    /// movie is not kept alive by the state, which lives as long as the session.</summary>
    public void Detach()
    {
        State.ExitAnswered -= OnExitAnswered;
        if (State.ExitButtonVisible == (Func<bool>)ExitButtonVisible) State.ExitButtonVisible = null;
    }

    /// <summary>OnLoadInit (:232-238): the stage's size goes to setStageSize; OnLoadComplete (:229-238): m_exit is found
    /// and the skip button shows (ShowSkipButton, not for the intro story). A swf that was waiting for the load plays now
    /// (vfunc_11 :400-411: Play once the movie is loaded and the local player is there).</summary>
    public override void OnLoadComplete()
    {
        if (Host.Entity == null) return;
        // OnLoadInit (@0x14190f400, :232-238): setStageSize gets m_videoPlayer's FUN_1422c1500/FUN_1422c1530, which are the stage's size
        // (ASDisplayObject @0x1422c1500 / @0x1422c1530: vfunc_5()->GetStageWidth/GetStageHeight), not the player clip's own size; the
        // movie's setStageSize sizes the subtitle field to that width and puts it at 80% of that height.
        if (Host.Child("m_videoPlayer") is not null && Host.Player is { } stage)
            Host.Invoke("setStageSize", (object)(int)stage.StageW, (int)stage.StageH);
        if (!CutSceneMovie.IsIntroStory(State.Path)) ShowSkipButton();      // OnLoadComplete (:118-139): not for the intro story, whose button waits for vfunc_15
        if (pending != null) { var p = pending; pending = null; Play(p); }
    }

    /// <summary>ShowSkipButton (@0x14190fcb0, :540-557): m_exit shown and played from "show", then setSkipKey with the skip key
    /// text and the skip label (the gamepad's action key name when the gamepad is on).</summary>
    void ShowSkipButton()
    {
        if (Host.Child("m_exit") is not { } exit) return;
        Host.SetVisible(exit, true);
        Host.Invoke(exit, "gotoAndPlay", "show");
        string key = "$s_cutscene_skip_key";
        if (gamepad?.Invoke() == true && gamepadKeyName?.Invoke() is { } name) key = name;
        Host.Invoke("setSkipKey", (object)key, "$s_cutscene_skip");
    }

    /// <summary>UICutSceneMovie::Play (@0x14190fef0, :377-389): the extension picks the player, ".usm" PlayUsm and the rest PlaySwf.
    /// Before the movie is loaded the path waits.</summary>
    public void Play(string path)
    {
        Playing = path;
        Hiding = false;
        if (!Loaded) { pending = path; return; }
        if (CutSceneMovie.IsUsm(path)) PlayUsm();
        else Host.Invoke(Host.Entity, "playSwfMovie", path);
    }

    /// <summary>PlayUsm (@0x14190ffc0, :392-404): the picture is the movie's m_videoPlayer, which the client draws over m_bg. The HUD
    /// draws a usm in its own video player under this pane, so the pane's black backdrop stays hidden: what the pane shows over the
    /// picture is m_exit (the skip window) and the subtitle.</summary>
    void PlayUsm()
    {
        if (Host.Child("m_bg") is { } bg) Host.SetVisible(bg, false);
    }

    /// <summary>The usm player's subtitle changed (VideoProviderNetStream::SendSubtitle @0x140025990 runs the NetStream's client onSubtitle with
    /// the cue's text, "" when it ends): the pane's VideoPlayer takes it into its m_subtitle field, through the movie's string table.
    /// False while the movie has not loaded (the caller sends it again).
    /// Deviation from the client: a cue whose key the loaded string tables lack clears the field. The client's translator leaves such a
    /// field with the key itself (FontTranslator::Translate @0x1422f9d10), so a data set missing a movie's captions (the GMS2 tables
    /// have no KiliansTruth_caption keys) showed the raw keys over the movie.</summary>
    public bool Subtitle(string text)
    {
        if (!Loaded || Host.Child("m_videoPlayer") is not { } player) return false;
        var client = Host.Get(Host.Invoke(player, "getNetStream"), "client");
        if (Rt.IsNullish(client)) return false;
        Host.Invoke(client, "onSubtitle", Translates(text) ? text : "");
        return true;
    }

    /// <summary>The cue text is a key of the loaded string tables (an empty text, a cue's end, passes as it is). The game's translator
    /// (UiAssets.Str) answers a missing key with the key itself, so a key that comes back unchanged is missing too.</summary>
    bool Translates(string key) => key.Length == 0 || Host.Player.Translate?.Invoke(key) is { } t && t != key;

    /// <summary>vfunc_53 (:112-114): hide on the movie, when it has loaded.</summary>
    public void Stop()
    {
        pending = null;
        if (Playing == null) return;
        Hiding = true;
        if (Loaded) Host.Invoke("hide"); else Finish();
    }

    void Finish()
    {
        Hiding = false;
        Playing = null;
        HideComplete?.Invoke();
    }

    /// <summary>vfunc_28 (@0x14190f840): onHideComplete empties the path; onExit (the exit button's click) asks box 0x88c (:296-298,
    /// <see cref="CutSceneMovie.AskExit"/>); onSwfStop is Exit (a cut scene id sends the Trigger request and the movie waits for the
    /// server's stop).</summary>
    static string Str(object v) => Rt.IsNullish(v) ? "" : Rt.ToString(v);

    public override bool OnCallback(string name, object[] args)
    {
        switch (name)
        {
            case "onHideComplete":
                Finish();
                return true;
            case "onExit":
                State.AskExit();
                return true;
            case "OnMovieStatus":       // vfunc_30 (@0x14190f760, :271-275): (url, code, level), an error of the playing path stops the pane
                if (args is { Length: > 2 } && Str(args[2]) == "error" && Str(args[0]) == Playing) Stop();
                return true;
            case "onMovieCuePoint":     // vfunc_31 (@0x14190f7d0, :279-284): UISwfEntity's first, then the cue point "end" stops the pane
                if (args is { Length: > 0 } && Str(args[0]) == "end") Stop();
                return true;
            case "onSwfStop":
                SwfStops++;
                State.Exit();
                return false;     // the client returns 0 after Exit (:301 falls out of the if chain)
        }
        return false;
    }
}
