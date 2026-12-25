using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ui_sound.tscn) of the UI's system sounds (GitHub issue #25) as the game plays them: a request
/// through <see cref="UiSound"/> (the movies' playSound, the dialogs' open and close) reaches the open audio's
/// PlaySystemSound (CEffectService::PlaySystemSound @0x1411a5a60) and plays on a UI player on the UISound category's bus
/// (table/systemsound.xml's category 3), so the sound options reach it:
/// - button_click, dialog_open and dialog_close play, together on their own players (a click does not cut the dialog
///   sound it opens off);
/// - the UI volume step scales the bus as the option store gives it (SoundMix gain of category 3), step 0 and mute all
///   silence it, and the restored option brings it back;
/// - a click burst decodes nothing after the first click and keeps to the UI players made at open; its bytes per click
///   are printed beside the old path's (resolve, decode and a new stream per click);
/// - a long row (a 10 s jingle) plays from its frames, decoded as it is heard (half a second ahead, never the whole wave), and
///   gives its event instance back when it is stopped, while the click's decoded stream is kept;
/// - no UI sound is decoded whole on the main thread: a first play, by key, by path or by handle, starts once a pool thread has
///   its wave (a handle stopped before that stays silent);
/// - a field's sound asked ahead (the sale sign popup's) and played before its pool decode has landed takes that decode: the
///   wave is decoded once, not again at the play;
/// - the same long row asked as a HUD key (the low health voice's waves are over the kept-stream limit for some jobs) is
///   decoded ahead at its full length and its play takes that stream;
/// - a field move: the dialog_close asked while the old field is freed (HudScene.SwapField: CloseClosableDialogs, then the
///   field scene's RemoveChild and QueueFree) keeps playing after the field is gone, and a sound between two fields plays,
///   since the UI players live on the session's node (<see cref="UiAudio"/>; this check stands in for the flow).
/// The option is set in memory only and put back. Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class UiSoundCheck : Node
{
    readonly List<string> fails = new();
    int frames;
    double waited;
    ulong objectsAtBurst;
    const int Burst = 200;
    /// <summary>A systemsound row of a long sound (MS2Sound/Sound/system/02100167, 10.2 s) on KMS and GMS2.</summary>
    const string LongRow = "System_Quiz_Start_01";
    Node field;
    AudioStreamPlayer closePlayer;
    MusicVoice longPlayer;

    public override void _Ready()
    {
        var sound = GameOptions.Current.SoundOption;
        int ui = sound.UiSoundStep, main = sound.MainSoundStep;
        bool mute = sound.MuteAll;
        try { Run(sound); }
        catch (Exception e) { fails.Add(e.ToString()); }
        finally
        {
            sound.UiSoundStep = ui;
            sound.MainSoundStep = main;
            sound.MuteAll = mute;
            Apply(sound);
        }
    }

    static void Apply(GameOption.Sound sound) => FieldAudio.ApplyVolumes(SoundVolumes.From(sound, false, true));

    void Run(GameOption.Sound sound)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        UiAudio.Ensure(this);   // as the flow does at its start
        field = new Node { Name = "Field" };   // the field scene the field's audio lives in (Field.cs: FieldAudio.Start(this, ...))
        AddChild(field);
        var audio = new FieldAudio();
        field.AddChild(audio);
        if (!audio.Open(Settings.DataDir, packs)) { fails.Add("no sound bank"); return; }
        if (UiSound.Player == null) { fails.Add("open did not set the UI's sound player"); return; }
        var bus = SoundBuses.Of(Ms2.Audio.SoundCategories.UiSound);

        int mainDecodes = PlayDecodes.Count;
        foreach (var name in new[] { "button_click", UiController.OpenSound, UiController.CloseSound })
            if (!UiSound.Play(name)) fails.Add($"{name}: nothing played");
        UiAudio.Instance.LandPlays();
        int playing = 0;
        for (int i = 0; i < FieldAudio.UiPlayerCount; i++)
            if (audio.UiPlayer(i) is { Playing: true } p)
            {
                playing++;
                if (p.Bus != bus) fails.Add($"ui player {i} plays on bus {p.Bus}, not {bus}");
            }
        GD.Print($"ui sound: {playing} UI players playing on {bus}");
        if (playing != 3) fails.Add($"click, open and close: {playing} players playing, not 3");
        if (UiSound.Play("")) fails.Add("an empty name played");

        sound.MuteAll = false;
        sound.MainSoundStep = 10;
        foreach (int step in new[] { 10, 5, 1, 0 })
        {
            sound.UiSoundStep = step;
            Apply(sound);
            float want = SoundMix.Shared.Gain(Ms2.Audio.SoundCategories.UiSound), got = SoundBuses.BusGain(bus);
            GD.Print($"ui sound: ui step {step}: category gain {want:F3} bus gain {got:F3}");
            if (Math.Abs(want - got) > 0.01f) fails.Add($"ui step {step}: bus gain {got:F3}, the option gives {want:F3}");
            if (step == 0 ? got > 0.001f : got <= 0.001f) fails.Add($"ui step {step}: bus gain {got:F3}");
        }
        sound.UiSoundStep = 10;
        sound.MuteAll = true;
        Apply(sound);
        GD.Print($"ui sound: mute all: bus gain {SoundBuses.BusGain(bus):F3}");
        if (SoundBuses.BusGain(bus) > 0.001f) fails.Add("mute all: the UI bus still sounds");
        sound.MuteAll = false;
        Apply(sound);
        if (SoundBuses.BusGain(bus) < 0.99f) fails.Add($"unmuted at step 10: bus gain {SoundBuses.BusGain(bus):F3}");

        int decodedBefore = audio.DecodedStreams;
        var players = UiAudio.Instance;
        int nodesBefore = audio.GetChildCount() + players.GetChildCount();
        ulong objectsBefore = (ulong)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        // the play path: a click takes an instance of its event (button_click: 5 at once, then a click fails until one ends), so
        // up to 5 single clicks play, the least of their bytes is a play's
        long playBytes = CheckAlloc.Least(() => UiSound.Play("button_click"));
        GD.Print($"ui sound: one click that plays (least of up to 5): {playBytes} B");
        if (playBytes > 256) fails.Add($"a click that plays: {playBytes} B");
        // the burst after them fails at the event's limit (the 5 are still sounding): the failing path is what a click spam costs
        int failedBefore = players.EventLimits.Failed;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long bytes = CheckAlloc.Least(() => { for (int i = 0; i < Burst; i++) UiSound.Play("button_click"); });
        if (players.EventLimits.Failed - failedBefore < Burst) fails.Add($"burst: the event's limit dropped {players.EventLimits.Failed - failedBefore} of {Burst} clicks");
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        ulong objectsAfter = (ulong)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        GD.Print($"ui sound: burst of {Burst} clicks at the event's limit (least of up to 5): {bytes} B, {bytes / Burst} B per click; " +
                 $"{ms:F1} ms for up to {5 * Burst} clicks; decoded {audio.DecodedStreams - decodedBefore}, " +
                 $"nodes {audio.GetChildCount() + players.GetChildCount() - nodesBefore}, engine objects {(long)objectsAfter - (long)objectsBefore}");
        if (audio.DecodedStreams != decodedBefore) fails.Add($"burst decoded {audio.DecodedStreams - decodedBefore} waves");
        if (audio.GetChildCount() + players.GetChildCount() != nodesBefore) fails.Add($"burst made {audio.GetChildCount() + players.GetChildCount() - nodesBefore} nodes");
        objectsAtBurst = objectsBefore;
        // the request keeps to the row's event path string per click (the event is resolved once, the stream decoded once)
        if (bytes / Burst > 256) fails.Add($"burst: {bytes / Burst} B per click");

        // a long row (a 10 s jingle, 1.7 MB of PCM) plays but its stream is not kept for the session; the click's is
        int keptBefore = players.DecodedStreams;
        long longStart = System.Diagnostics.Stopwatch.GetTimestamp();
        bool longPlayed = UiSound.Play(LongRow);
        GD.Print($"ui sound: the long row's play took {System.Diagnostics.Stopwatch.GetElapsedTime(longStart).TotalMilliseconds:F2} ms of its frame");
        players.LandPlays();
        GD.Print($"ui sound: long row {LongRow} played {longPlayed}, streams kept {keptBefore} -> {players.DecodedStreams}");
        if (!longPlayed) fails.Add($"{LongRow}: nothing played");
        if (players.KeptStream(LongRow) != null) fails.Add($"{LongRow}: its stream kept for the session");
        longPlayer = null;
        for (int i = 0; i < FieldAudio.UiPlayerCount; i++)
            if (audio.UiPlayer(i) is { Playing: true, Streamed: true } streamed) longPlayer = streamed;
        GD.Print($"ui sound: long row streamed {longPlayer != null}, {longPlayer?.Length ?? 0:F1} s, voices fed {StreamFeeder.Count}");
        if (longPlayer == null || longPlayer.Length < 9) fails.Add($"{LongRow}: not played from its frames");
        if (keptBefore == 0) fails.Add("button_click's stream was not kept");

        // a field's sound asked ahead (the sale sign popup's, on a field with a sale post) and played at once, before its pool
        // decode has landed (the results land on the main thread): the play takes that decode, the wave is decoded once
        int atPlayBefore = players.StreamsDecodedForPlay, takenBefore = players.StreamsTaken;
        players.PredecodeSounds(new[] { Ms2.Ui.Hud.HouseMarkController.PopupSound });
        bool popupPlayed = UiSound.Play(Ms2.Ui.Hud.HouseMarkController.PopupSound);
        players.LandPlays();
        int popupKept = players.DecodedStreams;
        UiSound.Play(Ms2.Ui.Hud.HouseMarkController.PopupSound);
        GD.Print($"ui sound: sale sign popup predecoded and played at once: played {popupPlayed}, took the pool's decode " +
                 $"{players.StreamsTaken - takenBefore}, decoded for the play {players.StreamsDecodedForPlay - atPlayBefore}");
        if (!popupPlayed) fails.Add("sale sign popup: nothing played");
        if (players.StreamsTaken - takenBefore != 1) fails.Add($"sale sign popup: the play took {players.StreamsTaken - takenBefore} pool decodes, not 1");
        if (players.StreamsDecodedForPlay != atPlayBefore) fails.Add($"sale sign popup: {players.StreamsDecodedForPlay - atPlayBefore} wave(s) decoded again for the play");
        if (players.DecodedStreams != popupKept) fails.Add("sale sign popup: the second play decoded");

        // by path and by handle: the first starts, the second is stopped on its way
        long handle = audio.PlayUiHandle(LongRow), cut = audio.PlayUiHandle(LongRow);
        audio.StopUi(cut);
        players.LandPlays();
        int byHandle = 0;
        foreach (var n in audio.GetChildren()) if (n is MusicVoice { Playing: true, Streamed: true }) byHandle++;
        GD.Print($"ui sound: handles {handle} and {cut} (stopped at once): {byHandle} playing, {audio.UiHandlesPlaying} held; " +
                 $"decoded on the main thread since the open {PlayDecodes.Count - mainDecodes}");
        if (handle == 0 || byHandle != 1 || audio.UiHandlesPlaying != 1) fails.Add($"handle sounds: {byHandle} playing and {audio.UiHandlesPlaying} held, not 1");
        int fed = StreamFeeder.Count;
        audio.StopUi(handle);
        if (StreamFeeder.Count != fed - 1) fails.Add($"a stopped handle: {StreamFeeder.Count} voices still fed, not {fed - 1}");
        if (audio.SystemSoundPath(UiController.OpenSound) is not { } openPath || !audio.PlayEvent(openPath)) fails.Add("dialog_open by its path: nothing played");
        players.LandPlays();
        if (PlayDecodes.Count != mainDecodes) fails.Add($"{PlayDecodes.Count - mainDecodes} UI wave(s) decoded on the main thread");

        // the old path for the numbers: every click resolved, decoded and made a new stream
        var library = audio.Library;
        var path = audio.SystemSoundPath("button_click");
        long oldBytes = 0;
        if (library != null && path != null)
        {
            const int OldBurst = 20;
            long o0 = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < OldBurst; i++)
            {
                var clip = library.ResolveEvent(path);
                var pcm = clip == null ? null : SafeDecode.Decode(clip);
                if (pcm != null) FieldAudio.EventStream(pcm, clip).Dispose();
            }
            oldBytes = (System.GC.GetAllocatedBytesForCurrentThread() - o0) / OldBurst;
        }
        GD.Print($"ui sound: old path (resolve, decode, new stream): {oldBytes} B per click");

        // a field move: the dialogs close (dialog_close) and the old field is taken out and freed in the same frame
        for (int i = 0; i < FieldAudio.UiPlayerCount; i++) audio.UiPlayer(i).StopVoice();
        if (StreamFeeder.Count != 0) fails.Add($"every UI player stopped: {StreamFeeder.Count} voices still fed");
        if (!UiSound.Play(UiController.CloseSound)) fails.Add("field move: dialog_close: nothing played");
        for (int i = 0; i < FieldAudio.UiPlayerCount; i++)
            if (audio.UiPlayer(i) is { Playing: true } p) closePlayer = p;
        RemoveChild(field);
        field.QueueFree();
        if (FieldAudio.Instance != null) fails.Add("field move: the old field's audio is still the open one");
        bool between = UiSound.Play(UiController.OpenSound);   // an event no earlier step filled to its limit
        GD.Print($"ui sound: field move: dialog_close on {closePlayer?.Name}, a sound between fields played {between}");
        if (!between) fails.Add("field move: a sound between two fields played nothing");

        // a long HUD key: its pool decode lands on the main thread's frames, so the end of the check looks at it
        if (players.KeptStream(LongRow) != null) fails.Add($"{LongRow}: kept before it was asked ahead");
        players.PredecodeHud(new[] { LongRow });
    }

    public override void _Process(double delta)
    {
        // each play's engine playback (AudioStreamPlayer.play makes one) is freed by the audio server once it is replaced
        waited += delta;
        if (frames == 2 && field != null)
        {
            // the old field was freed at the end of its frame (QueueFree)
            bool gone = !IsInstanceValid(field);
            bool playing = closePlayer != null && IsInstanceValid(closePlayer) && closePlayer.IsInsideTree() && closePlayer.Playing;
            GD.Print($"ui sound: field move: old field freed {gone}, dialog_close still playing {playing}" +
                     (playing ? $" at {closePlayer.GetPlaybackPosition():F2} of {closePlayer.Stream.GetLength():F2} s" : ""));
            if (!gone) fails.Add("field move: the old field was not freed");
            if (!playing) fails.Add("field move: dialog_close was cut with the old field");
        }
        if (++frames < 3 || waited < 1.0) return;
        if (UiAudio.Instance.KeptStream(LongRow) == null && waited < 20) return;   // the pool decode of the long key
        if (objectsAtBurst != 0)
        {
            long left = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - (long)objectsAtBurst;
            GD.Print($"ui sound: engine objects left from the burst after {waited:F1} s: {left}");
            if (left > FieldAudio.UiPlayerCount) fails.Add($"burst left {left} engine objects");
        }
        var kept = UiAudio.Instance.KeptStream(LongRow);
        bool longPlayed = UiSound.Play(LongRow), tookKept = false;
        for (int i = 0; kept != null && i < FieldAudio.UiPlayerCount; i++)
            if (UiAudio.Instance.Player(i) is { Playing: true } p && p.Stream == kept) tookKept = true;
        GD.Print($"ui sound: {LongRow} as a HUD key: kept {kept != null}, played {longPlayed} from the kept stream {tookKept}");
        if (kept == null) fails.Add($"{LongRow}: asked as a HUD key and not kept");
        if (!longPlayed || !tookKept) fails.Add($"{LongRow}: the play did not take the stream decoded ahead");
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "ui sound: PASS" : $"ui sound: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
