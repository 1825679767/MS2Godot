using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UICutSceneCinematic (0x4e52, movie uicutscenecinematic, uicutscenecinematic.cpp): the pane of the Cinematic packet (0x68). The
/// model (<see cref="CutSceneCinematic"/>, the session's) holds the state and timed lists; the movie runs on the generated route
/// (<see cref="CutSceneCinematicController"/>), made on the first Cinematic packet. The environment is the HUD's: the trigger
/// strings, the npc names, the voice, the skip box, the sends, and the field's chat balloons for the balloon talks.
/// Key group gating hides the field sub-scene (<see cref="MovieLayerHost.Layers"/>), blocking field shortcut keys and
/// large-minimap Tab while in sub-scene 0x6200041 so only <see cref="CinematicEscape"/> runs.
/// </summary>
public partial class HudScene
{
    CutSceneCinematicController cinematicPane;
    MovieDialog cinematicMovie;
    Ms2Godot.Net.LiveSession cinematicLive;     // the session whose model is wired

    /// <summary>Each frame: wire the session's model once, make the pane on its first packet, run its timers.</summary>
    void CinematicTick()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != cinematicLive)
        {
            CinematicUnwire();
            if (live != null && assets != null && hudModel != null) { cinematicLive = live; CinematicWire(live, live.Cinematic); }
        }
        var cine = cinematicLive?.Cinematic;
        if (cine == null) return;
        // the cinematic sub scene, by a packet or without one (the telescope): CUIService FUN_141add040(0x4e52), the pane's LoadSwf
        if (cinematicPane == null && cine.Wanted && uiRoot != null) OpenCinematicPane(cine);
        if (cine.Packets > 0) cine.Update();
    }

    void OpenCinematicPane(CutSceneCinematic cine)
    {
        var c = new CutSceneCinematicController(cine);
        var size = ScreenMode.PixelSize(GetWindow());
        c.ClientWidth = (int)size.X; c.ClientHeight = (int)size.Y;
        c.MovieScale = UiScale.MovieScale(size);   // the movie's stage is the window times this (UiScale), as the talk pane passes it
        c.Unloaded += () =>
        {
            cinematicMovie?.Host.Unload(); cinematicMovie?.QueueFree(); cinematicMovie = null;
            if (cinematicPane == c) { cinematicPane = null; if (cine.Pane == c) cine.Pane = null; }
        };
        cinematicPane = c;
        cinematicMovie = new MovieDialog(assets, c, hudModel, size) { Visible = cine.KeyMode };
        uiRoot.AddChild(cinematicMovie);
    }

    /// <summary>The pane is a dialog of the cinematic sub scene 0x6200041: entering it loads the movie (UISceneGameCinematicCutScene
    /// vfunc_48 -> CUIService::FUN_141ada6f0, uiservice.cpp:846, the pane's vfunc_2 LoadSwf), leaving it unloads it (vfunc_49 ->
    /// FUN_141adad20, :904, the pane's vfunc_3 -> FUN_1422dc080). The key group's change (SetCinematicKeyMode, the KeyMode packet,
    /// an opening or intro, a field's unload) is that sub scene change. The next entry makes a new pane (<see cref="CinematicTick"/>),
    /// so nothing the movie drew (a fade background held at its last frame) is left over it.</summary>
    void CinematicSubScene(bool on)
    {
        if (cinematicMovie != null) cinematicMovie.Visible = on;
        if (!on) UnloadCinematicPane();
        // the client loads the pane as the sub scene is entered, so a caption or voice sent in the same frame as the key mode finds it
        else if (cinematicPane == null && cinematicLive?.Cinematic is { } cine && uiRoot != null) OpenCinematicPane(cine);
    }

    void UnloadCinematicPane()
    {
        if (cinematicMovie != null) { cinematicMovie.Host.Unload(); cinematicMovie.QueueFree(); cinematicMovie = null; }
        if (cinematicLive?.Cinematic is { } cine && ReferenceEquals(cine.Pane, cinematicPane)) cine.Pane = null;
        cinematicPane = null;
    }

    void CinematicWire(Ms2Godot.Net.LiveSession live, CutSceneCinematic cine)
    {
        var t = hudModel.Tables;
        cine.Translate = s =>
        {
            if (string.IsNullOrEmpty(s)) return "";
            var text = s.Contains('$') ? t.TriggerStrings.GetString(s) ?? s : s;
            text = text.Replace("\\n", "\n");
            return t.ReservedWords.ReplaceValueWords(t.ReservedWords.ReplaceObjectWords(text), hudModel.HasLocalPlayer ? hudModel.Player.Name : null);
        };
        cine.TextFilter = s => t.NpcAiStrings.GetString(s, text => t.ReservedWords.ReplaceValueWords(text, hudModel.HasLocalPlayer ? hudModel.Player.Name : null));
        cine.Clock = () => (long)Time.GetTicksMsec();
        // CEffectService::PlayTriggerVoice and FUN_141909880's length: the local player's gender and job group (PC::GetGender,
        // GetJobGroupId), both from VoiceSelf; no local player gives no length (the talk keeps its packet duration) and no voice
        cine.PlayVoice = key => VoiceSelf() is { } me ? Ms2Godot.FieldAudio.Instance?.PlayTriggerVoice(key, me.Gender, me.JobGroup) ?? 0 : 0;
        cine.StopVoice = play => Ms2Godot.FieldAudio.Instance?.StopTriggerVoice(play);
        cine.SoundLength = key => VoiceSelf() is { } me ? Ms2Godot.FieldAudio.Instance?.TriggerVoiceLength(key, me.Gender, me.JobGroup) ?? 0 : 0;
        cine.SpeakFrom(t);
        cine.PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null;
        cine.SendTrigger = live.SendCinematicSkipTrigger;
        cine.ShowSkipBox = (key, answer) =>
            MessageBoxQueue.ShowWithCallback(t.Common(key) ?? "", 1, (button, _) => { answer(button); return true; });
        cine.BalloonActorReady = id => Ms2Godot.World.NpcEmoticons.Live?.ObjectBalloonReady(id) == true;
        cine.ShowBalloon = (id, text) => Ms2Godot.World.NpcEmoticons.Live?.ShowObjectBalloon(id, text);
        cine.HideBalloon = id => Ms2Godot.World.NpcEmoticons.Live?.HideObjectBalloon(id);
        cine.KeyModeChanged += CinematicSubScene;
        cine.Layers = MovieLayerHost.Layers;   // the sub scene hides the field's layers
        if (cine.KeyMode) MovieLayerHost.Layers.EnterCutScene();   // the sub scene was entered before the wire
    }

    /// <summary>
    /// PC::GetGender and PC::GetJobGroupId of the local player, the one source of the trigger voice's play and length: live the
    /// session's user block (its gender and JobCode, the job group 10 ... 110), offline the HUD's player; null with no local player.
    /// The HUD model's player is not that source live: its gender and job group are the fixture's (UiModel.Player from
    /// StubHudData.Player, Job 1), so a job voice (Job10 ... Job110) would find no sound.
    /// </summary>
    (int Gender, int JobGroup)? VoiceSelf() => Ms2Godot.Net.LiveSession.Instance is { } live
        ? live.Me.User is { } u ? (u.Gender, u.JobCode) : null
        : hudModel.HasLocalPlayer ? (hudModel.Player.Gender, hudModel.Player.JobGroup) : null;

    void CinematicUnwire()
    {
        if (cinematicLive?.Cinematic is { } wired) { wired.KeyModeChanged -= CinematicSubScene; wired.Layers = null; }
        MovieLayerHost.Layers.LeaveCutScene();   // the session or the HUD goes away in the sub scene: the field's layers come back
        if (cinematicMovie != null) { cinematicMovie.Host.Unload(); cinematicMovie.QueueFree(); cinematicMovie = null; }
        cinematicPane = null;
        cinematicLive = null;
    }

    /// <summary>The pane's key handler (UICutSceneCinematic vfunc_13): with the Develop feature (2) Shift+Esc ends the cinematic
    /// (the trigger, the key group off, the pane closed), else Esc asks to skip (RequestSkip). True when the pane took the key;
    /// false when the pane is not shown.</summary>
    bool CinematicEscape(bool shift)
    {
        return cinematicLive?.Cinematic is { } cine && cine.KeyEscape(shift, shift && hudModel.IsFeatureEnabled(DevelopFeature));
    }

    /// <summary>CFeatureManager feature 2, "Develop" (the feature table's second name).</summary>
    const int DevelopFeature = 2;
}
