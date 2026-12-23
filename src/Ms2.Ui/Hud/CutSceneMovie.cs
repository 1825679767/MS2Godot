using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The cut scene movie pane's state (UICutSceneMovie, ui id 0x4e7e, uicutscenemovie.cpp). The trigger UI's start (type 9
/// sub 4, CTriggerService::FUN_141863b70 @0x141863b70, triggerservice.cpp:962) stops a movie that still plays
/// (vfunc_53), stores the cut scene id (SetCutSceneId @0x14190f0b0) and starts the path (vfunc_52). Sub 5
/// (StopCutScene @0x141863c50) calls StopIfCutScene (@0x14190f0d0): stop when the id is the playing one. The player's skip
/// calls <see cref="Exit"/> (UICutSceneMovie::Exit @0x141910220): with a cut scene id it sends the Trigger request
/// (type 9, sub 5, the id) and waits for the server's sub 5 to stop it; without one it stops at once.
/// The skip is the only send: a usm that plays to its end stops itself with nothing sent (vfunc_31 @0x14190f7d0 takes the
/// player's "end" to vfunc_53, uicutscenemovie.cpp:279-284), and so does a load error (vfunc_30, :271-275); only a swf
/// movie's own stop (onSwfStop, :300-301) goes through Exit. A server that waits for the movie's stop therefore waits
/// its own time when the player does not skip. In the client the skip is the movie's exit button: onExit (:296-298) asks
/// box 0x88c, whose OK (:312-322) runs Exit, hides the button and logs "cut_scene_stop". The pane's own key handler
/// (vfunc_13 @0x14190f510, :246-254) takes Esc to the same box while the button shows and no box is up
/// (<see cref="AskExitOnEsc"/>); the field's Esc does not skip (FUN_1418fcb70 returns at the playing movie,
/// uichatballoon.cpp:528-530, <see cref="TakesEsc"/>). Nothing in the client stops the pane on a field change: a usm plays
/// to its end, a load error, the server's stop or a confirmed skip. Here too, but its skip and end no longer wait for the left
/// field's trigger (<see cref="FieldLeft"/>).
/// The HUD plays a usm path (<see cref="IsUsm"/>, UICutSceneMovie::Play @0x14190fef0 picks the player by the extension) and
/// stops the pane at its end or on a load error (<see cref="Stop"/>). A swf path plays in the pane's own movie
/// (<see cref="CutSceneMovieController"/>, PlaySwf), whose onSwfStop calls <see cref="Exit"/>.
/// A usm's pane is loaded as a swf movie's is (<see cref="CutSceneMovieController.Play"/> picks PlayUsm by the extension): m_exit is its skip
/// window, shown at OnLoadComplete except for the intro story, whose button waits for the video time (vfunc_15 @0x14190f600).
/// The intro story's button comes with the video's time (<see cref="IntroSkipTimeKey"/>, <see cref="CutSceneMovieController.VideoTime"/>).
/// STILL-OPEN: the "cut_scene_stop" log (CBigDataLogSystem) the box's OK writes.
/// </summary>
public sealed class CutSceneMovie
{
    readonly Action<IOutPacket> send;

    public CutSceneMovie(Action<IOutPacket> send) { this.send = send; }

    /// <summary>The movie path of the playing cut scene, or null.</summary>
    public string Path { get; private set; }
    public int CutSceneId { get; private set; }
    public bool IsPlaying => Path != null;

    /// <summary>Counts the plays: the host starts its player at each one, also when the same path plays again before the host saw the
    /// stop between them (every play is a new vfunc_52, which starts the movie from its beginning).</summary>
    public int Plays { get; private set; }

    /// <summary>The Trigger requests <see cref="Exit"/> sent (a live check counts them).</summary>
    public int Sends { get; private set; }

    /// <summary>m_exit shows (ShowSkipButton @0x14190fcb0, from OnLoadComplete @0x14190ee90 unless the intro story: that one
    /// shows it later, vfunc_15) and is hidden by the box's OK.</summary>
    public bool ExitShown { get; private set; }

    /// <summary>vfunc_52 (@0x14190ec00, :80): m_bIntroStory is the path "Common/MS2IntroStory.usm".</summary>
    public static bool IsIntroStory(string path) => path == "Common/MS2IntroStory.usm";

    /// <summary>Client::Constants +0x3c00 (clientconstants.h:320), the seconds of the intro story's video before its skip button shows
    /// (vfunc_15 @0x14190f600, uicutscenemovie.cpp:256-267); the default is the one compiled in
    /// (unit_1402ab440_constantsblocks.cpp:904).</summary>
    public const string IntroSkipTimeKey = "TutorialIntroSkipTime";
    public const float DefaultIntroSkipTime = 10f;

    /// <summary>The pane showed the intro story's skip button (ShowSkipButton from vfunc_15).</summary>
    internal void IntroSkipShown() => ExitShown = IsPlaying;

    /// <summary>The sound fade the host runs (CSoundEventMgr's fade of the environment and bgm categories, 1000 ms): true fades
    /// them out, false back in. Called only when the state changes (<see cref="SoundFaded"/>).</summary>
    public Action<bool> SoundFade { get; set; }

    /// <summary>m_bSoundFaded (uicutscenemovie.cpp:197-213): the pane has faded the sound out and not yet back in.</summary>
    public bool SoundFaded { get; private set; }

    /// <summary>UICutSceneMovie::SetSoundFade @0x14190f270 (uicutscenemovie.cpp:197-213): returns when m_bSoundFaded already
    /// has the value; else the host reapplies the sound options and starts the 1000 ms fade of categories 2 and 1.</summary>
    void SetSoundFade(bool fade)
    {
        if (SoundFaded == fade) return;
        SoundFade?.Invoke(fade);
        SoundFaded = fade;
    }

    /// <summary>The shell movie's layers the pane hides and shows: <see cref="SetPlayLayers"/> runs on them. Null: the host has none.</summary>
    public MovieLayers Layers { get; set; }

    /// <summary>CUIService::FUN_141adb7b0 (@0x141adb7b0, uiservice.cpp:1789-1794): SetMovieLayerVisible on layers 0x23 (<see cref="CommonDepth.GuideEvent"/>:
    /// the guide's key prompts and tutorial balloons) and 0x24 (<see cref="CommonDepth.SystemText"/>), which sit over the cut scene layer (0x21,
    /// the pane's m_2c, uicutscenemovie.cpp:75) and would draw over the movie. Play (@0x14190fef0, :386) hides them once the movie plays
    /// and vfunc_53 (@0x14190ed50, :109) shows them again, whether or not a movie played.</summary>
    void SetPlayLayers(bool on)
    {
        if (Layers == null) return;
        Layers.SetVisible(CommonDepth.GuideEvent, on);
        Layers.SetVisible(CommonDepth.SystemText, on);
    }

    /// <summary>GitHub issue #65: while the movie plays a box is drawn in the pane's own layer (<see cref="CommonDepth.Cutscene"/>,
    /// never hidden by the cut scene sub scene), so the skip box the pane asks shows over the movie; back in its own layer
    /// (<see cref="MessageBoxController.LoadLayer"/>) once the movie stops. See <see cref="MessageBoxController.DrawOverCutScene"/>.</summary>
    void BoxOverMovie(bool on)
    {
        MessageBoxQueue.Layer?.DrawOverCutScene(this, on);
    }

    /// <summary>m_68: vfunc_52's second argument (uicutscenemovie.cpp:78-81, named fVolume there), the time PlayUsm seeks to after Play
    /// (:399, ASVideoPlayer::Seek @0x1422E9690, an Invoke("seek", fTime)). The three callers, FUN_141863b70 (triggerservice.cpp:973),
    /// PlayDefaultScene (:452) and PlayPendingScene (:462), all pass 0.0f, so the seek is to the start of a movie that has just begun.</summary>
    public float StartSeconds { get; private set; }

    /// <summary>FUN_141863b70: a movie that plays is stopped first, then the id is stored and the path starts (<see cref="Play"/>).
    /// STILL-OPEN: no client caller passes a start time other than 0, and the host's player has no seek, so the host plays from the start.</summary>
    public void Start(string path, int cutSceneId, float startSeconds = 0f)
    {
        if (IsPlaying) Stop();
        CutSceneId = cutSceneId;
        Play(path, startSeconds);
    }

    /// <summary>vfunc_52 (@0x14190ec00, :80-86): stores the path and the seek time (m_68) and returns at an empty path, else
    /// SetSoundFade(true) and the play. It neither stops a movie that plays nor touches the cut scene id: the field enter's
    /// movies (<see cref="PlayDefaultScene"/>, <see cref="PlayPendingScene"/>) call it alone, so their movie has the id 0 that
    /// vfunc_53 left and the skip stops it at once (<see cref="Exit"/>).</summary>
    void Play(string path, float startSeconds)
    {
        Path = path;
        exitAsked = false;
        Plays++;
        introTalk = IsIntroStory(path);
        StartSeconds = startSeconds;
        ExitShown = !IsIntroStory(path);
        if (!string.IsNullOrEmpty(path))
        {
            SetSoundFade(true);
            KeyInput.Move(false, KeyLayer);
            SetPlayLayers(false);      // Play's FUN_141adb7b0(0) (:386); hidden from the start, the pane's movie loads within a frame
            BoxOverMovie(true);
        }
    }

    /// <summary>m_nSceneId: the field the talk's scene movie waits for (<see cref="PlayScene"/>).</summary>
    public int SceneId { get; private set; }

    /// <summary>m_strScenePath: the talk's scene movie, kept until it plays in its field; empty when none waits.</summary>
    public string ScenePath { get; private set; } = "";

    /// <summary>CAutoFindTaxiStation::Pause (@0x1409f1e20), which <see cref="PlayDefaultScene"/> calls before its movie.</summary>
    public Action AutoFindPause { get; set; }

    /// <summary>CAutoFindTaxiStation::Resume (@0x1409f1e40), which vfunc_53 calls whichever way the movie stops (:122).</summary>
    public Action AutoFindResume { get; set; }

    /// <summary>
    /// UICutSceneMovie::PlayScene (@0x14190f110, uicutscenemovie.cpp:166-172), from the talk's movie page (UITalkManager::PlayCutSceneMovie
    /// @0x141b1f840, NpcTalk mode 3 sub 10, uitalkcinematic.cpp:1317-1324): the scene's field id and path are kept and
    /// <see cref="PlayPendingScene"/> runs, which plays it at once only when the player is in that field already; otherwise it waits
    /// for that field's entry (<see cref="PlayCurrentScene"/>) and meanwhile the loading screen shows no picture
    /// (<see cref="HasSceneVideo"/>).
    /// </summary>
    public void PlayScene(int sceneId, string path, int fieldId)
    {
        SceneId = sceneId;
        ScenePath = path ?? "";
        PlayPendingScene(fieldId);
    }

    /// <summary>UICutSceneMovie::PlayPendingScene (@0x1419103b0, :458-466): in the scene's field, vfunc_52(path, 0) and the path is
    /// forgotten; in another field nothing happens. True when it played.</summary>
    public bool PlayPendingScene(int fieldId)
    {
        if (SceneId != fieldId) return false;
        Play(ScenePath, 0f);
        ScenePath = "";
        return true;
    }

    /// <summary>
    /// UICutSceneMovie::PlayCurrentScene (@0x14190f180, :175-181), from CUIService::PlayCurrentCutScene (uiservice.cpp:1232-1237) at
    /// the end of a field's load (WorldService, worldservice_1.cpp:6942): a talk's scene that waits (<see cref="ScenePath"/>) gets
    /// <see cref="PlayPendingScene"/>, else <see cref="PlayDefaultScene"/> with the field's transition movie, which
    /// <paramref name="defaultMovie"/> gives (CLoadingImageTable::GetMovieFile of the field and the loading screen's map); it is
    /// asked only then.
    /// </summary>
    public void PlayCurrentScene(int fieldId, Func<string> defaultMovie)
    {
        if (!string.IsNullOrEmpty(ScenePath)) PlayPendingScene(fieldId);
        else PlayDefaultScene(defaultMovie?.Invoke());
    }

    /// <summary>UICutSceneMovie::PlayDefaultScene (@0x1419102e0, :442-454): a field with a transition movie pauses the taxi
    /// auto-find (<see cref="AutoFindPause"/>) and plays it, vfunc_52(path, 0); none does nothing.</summary>
    public void PlayDefaultScene(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        AutoFindPause?.Invoke();
        Play(path, 0f);
    }

    /// <summary>UICutSceneMovie::HasSceneVideo (@0x14190f1d0, :184-193): a talk's scene waits, or <paramref name="hasDefaultMovie"/>
    /// (GetMovieFile of the world's field id and the given map is not empty); the loading screen's FUN_1419dfe70 asks it.</summary>
    public bool HasSceneVideo(Func<bool> hasDefaultMovie) => !string.IsNullOrEmpty(ScenePath) || hasDefaultMovie?.Invoke() == true;

    /// <summary>The pane's key layer (UICutSceneMovie::vfunc_48, 0x4e7e): vfunc_11 (@0x14190fb40, uicutscenemovie.cpp:330-345) takes
    /// the move channel for it, FUN_141901390(0, 0x4e7e), once the pane's movie is loaded and the local player is there; vfunc_53
    /// (@0x14190ed50, :100-125) gives it back, FUN_141901390(1, 0x4e7e), whichever way the movie stops (its end, a load error, the
    /// server's stop, a confirmed skip). The channel is held from the start here.</summary>
    public const int KeyLayer = 0x4e7e;

    /// <summary>UICutSceneMovie::Play (@0x14190fef0, uicutscenemovie.cpp:377-389): PathFindExtension ".usm" plays in the
    /// VideoPlayer (PlayUsm), ".swf" in the pane's movie (PlaySwf).</summary>
    public static bool IsUsm(string path) => path != null && path.EndsWith(".usm", StringComparison.OrdinalIgnoreCase);

    /// <summary>MyPC::FUN_141529a50(0) (@0x141529a50, mypc.cpp:3013-3025): the talk starts with the nearest talkable npc, when the talk
    /// start allows it. <see cref="Stop"/> calls it after the intro story.</summary>
    public Action TalkToNearestNpc { get; set; }

    /// <summary>A field cut scene has the cinematic key group on (<see cref="CutSceneCinematic.KeyMode"/>): the intro story's stop starts no talk.</summary>
    public Func<bool> CutSceneHoldsKeys { get; set; }

    bool introTalk;     // the intro story plays in the field it started in

    /// <summary>vfunc_53 (@0x14190ed50): stops the movie, SetSoundFade(false) (:113), shows the next queued box or closes the shown one
    /// (FUN_14151f200, :114), resumes the taxi auto-find (CAutoFindTaxiStation::Resume, :122, <see cref="AutoFindResume"/>: the
    /// pause of <see cref="PlayDefaultScene"/>) and clears the cut scene id (m_nCutSceneId = 0, uicutscenemovie.cpp:124).
    /// STILL-OPEN: FUN_1422ae920(0) sets the GFxManager flag (m_184, read by FUN_1422ae940) that StateIdle's bore timer
    /// (stateidle.cpp:~649) and the Scaleform movie advance catch-up (GFxMovie::vfunc_8 @0x1422bda00) consult; neither is ported (no
    /// generic idle bore, no Scaleform Advance).
    /// After the intro story, and with a local player (<paramref name="hasLocalPlayer"/>), the talk with the nearest talkable npc starts
    /// (:118-119, <see cref="TalkToNearestNpc"/>), whichever way it stops: its end, the skip, or a file that is missing or cannot be
    /// played. The client asks m_bIntroStory alone, which stays set after the stop; here a stop without a movie starts no talk.
    /// Two more deviations: no talk once the player has left the field the intro played in (<see cref="FieldLeft"/>), whose npc the talk
    /// is with, and none while a cut scene holds the keys (<see cref="CutSceneHoldsKeys"/>), which the talk's scene would end.</summary>
    public void Stop(bool hasLocalPlayer = true)
    {
        bool talk = IsPlaying && introTalk && hasLocalPlayer && CutSceneHoldsKeys?.Invoke() != true;
        SetSoundFade(false);
        // vfunc_53's FUN_14151f200 (:114): the next queued box, else the shown one closes, so a skip box still open when the movie
        // ends or the server stops it does not stay up in the box's own layer, which the cut scene sub scene hides (GitHub issue #65).
        // Only a movie that played (every client caller of vfunc_53 has one): the character's leave also stops this state, with no movie.
        if (IsPlaying) MessageBoxQueue.Next();
        KeyInput.Move(true, KeyLayer);
        SetPlayLayers(true);      // FUN_141adb7b0(1) (:109)
        BoxOverMovie(false);
        if (talk) TalkToNearestNpc?.Invoke();
        AutoFindResume?.Invoke();
        Path = null;
        CutSceneId = 0;
        exitAsked = false;
        ExitShown = false;
    }

    bool exitAsked;     // Exit sent its request and the server's stop has not come

    /// <summary>
    /// The player leaves the field (a field move or a server move). Deviation from the client, which keeps the cut scene id: the stop a
    /// movie with an id waits for comes from the left field's trigger, so after the move no answer came to the skip or to a swf's
    /// last frame (<see cref="Exit"/>), and that frame, a black one, covered the new field until a relog. The movie plays on over the
    /// new field as in the client, but without its id: its skip and its end stop it at once. One that already waits for the stop
    /// stops here. An intro story that plays on starts no talk at its end: its npc is in the left field.
    /// </summary>
    public void FieldLeft()
    {
        introTalk = false;
        if (exitAsked) Stop(hasLocalPlayer: false);
        else CutSceneId = 0;
    }

    /// <summary>UICutSceneMovie::StopIfCutScene (@0x14190f0d0): the id has to be the stored one.</summary>
    public void StopIfCutScene(int cutSceneId)
    {
        if (CutSceneId == cutSceneId) Stop();
    }

    /// <summary>UICutSceneMovie::Exit (@0x141910220): without a cut scene id the movie stops; otherwise the Trigger request is sent and the movie plays on until the server's stop.</summary>
    public void Exit()
    {
        if (CutSceneId == 0) Stop();
        else { Sends++; exitAsked = true; send(new CutSceneExitTrigger(CutSceneId)); }
    }

    /// <summary>The pane's own m_exit widget when the pane has one (true while it is visible, false while the movie has no m_exit yet),
    /// null without a pane (a host that does not draw it), which uses <see cref="ExitShown"/> in its place.</summary>
    public Func<bool> ExitButtonVisible { get; set; }

    bool ExitVisible => ExitButtonVisible?.Invoke() ?? ExitShown;

    /// <summary>The pane's key handler (vfunc_13 @0x14190f510, uicutscenemovie.cpp:246-254): Esc with the exit button visible and
    /// no message box up asks box 0x88c (FUN_140d73bc0(0x88c, 1, this, "")) and takes the key. Nothing is sent before the answer.</summary>
    public bool AskExitOnEsc()
    {
        if (!IsPlaying || !ExitVisible || !MessageBoxQueue.IsIdle) return false;
        AskExit();
        return true;
    }

    /// <summary>onExit from the movie (the exit button's click, vfunc_28 @0x14190f840, :296-298): the same box, asked without the
    /// key handler's idle check.</summary>
    public void AskExit()
    {
        BoxOverMovie(IsPlaying);       // the layer may have been made after the movie started
        MessageBoxQueue.ShowCommon(0x88c, 1, answer ??= new Answer(this), "");
    }

    /// <summary>The box's yes ran Exit: the pane shows its exit button and plays its "hide" (:315-318).</summary>
    public event Action ExitAnswered;

    /// <summary>The field's Esc at a playing movie (FUN_1419102c0, FUN_1418fcb70 :528-530): it returns without skipping.</summary>
    public bool TakesEsc() => IsPlaying;

    Answer answer;

    /// <summary>OnMessage (@0x14190f980, :312-322): the box's first button runs Exit, then m_exit->vfunc_3(1) (SetVisible(true))
    /// and vfunc_13("hide") (gotoAndPlay "hide"), and shows the next queued box (FUN_14151f200); the answer is handled (1). The
    /// button stays visible, so a later Esc asks the box again until the server's stop comes. Any other button leaves the box to
    /// close itself. The "cut_scene_stop" log (CBigDataLogSystem) is STILL-OPEN.</summary>
    sealed class Answer(CutSceneMovie m) : IMessageBoxListener
    {
        public bool OnMessageBox(MessageBoxController sender, int button, string tag)
        {
            if (button != 0) return false;
            m.Exit();
            m.ExitShown = m.IsPlaying;      // a movie without an id has stopped, its button is gone with it
            m.ExitAnswered?.Invoke();
            MessageBoxQueue.Next();
            return true;
        }
    }
}
