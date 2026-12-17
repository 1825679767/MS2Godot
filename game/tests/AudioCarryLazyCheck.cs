using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/audio_carry_lazy.tscn): initial field audio load creates neither
/// <c>MusicVoices</c> (<c>FieldAudio.MusicCarrier</c>) nor <c>AmbientFadeOut</c> (<c>AmbientSounds.FadeOutHost</c>).
/// Leaving a field with active BGM and ambient voices lazily creates both root hosts, carries the music voice into the
/// next field's <see cref="FieldAudio"/> without cutting playback, and ramps the leaving ambient voices to silence. The cue
/// a next load's music read ahead counts as playing (<see cref="FieldAudio.PlayingCue"/>) is the playing or carried one, and
/// none once the music stopped.
/// Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class AudioCarryLazyCheck : Node
{
    int failures;

    void Check(bool ok, string what)
    {
        if (ok) { GD.Print("audio carry lazy: ok - " + what); return; }
        failures++;
        GD.PrintErr("audio carry lazy: FAIL - " + what);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { failures++; GD.PrintErr("audio carry lazy: FAIL exception: " + ex); }
        GD.Print($"audio carry lazy: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var flats = new FlatLibrary(packs);
        string xblock = FieldData.XBlockOf(packs, 2000001) ?? "02000001_in";
        var map = FieldMap.Load(packs, flats, xblock);
        var bgm = FieldAudio.FieldBgm(packs, xblock);

        var root = GetTree().Root;
        FieldAudio.DropCarriedMusic();
        AmbientSounds.DropFading();

        var audio1 = new FieldAudio();
        AddChild(audio1);
        Check(audio1.Open(Settings.DataDir, packs), "first FieldAudio opened");
        audio1.PlayFieldBgm(bgm);

        var amb1 = new AmbientSounds(audio1.Library);
        audio1.Ambient = amb1;
        audio1.AddChild(amb1);
        amb1.Build(map);

        // Wait until BGM and at least one ambient voice are playing
        bool bgmPlaying = false, ambPlaying = false;
        for (int i = 0; i < 600; i++)
        {
            bgmPlaying = audio1.MusicPlaying;
            ambPlaying = HasPlayingAmbient(amb1);
            if (bgmPlaying && ambPlaying) break;
            await Frames(1);
        }
        Check(bgmPlaying, "first field BGM is playing");
        Check(ambPlaying, "first field has at least one playing ambient voice");

        // Neither persistent root carrier should exist before the first leave/park
        Check(root.GetNodeOrNull("MusicVoices") == null, "initial field load creates no MusicVoices root node");
        Check(root.GetNodeOrNull("AmbientFadeOut") == null, "initial field load creates no AmbientFadeOut root node");

        var playingIds = new HashSet<ulong>();
        foreach (var child in audio1.GetChildren())
            if (child is MusicVoice { Playing: true } mv) playingIds.Add(mv.GetInstanceId());
        int cue = audio1.BgmCue;
        // the next field's load start reads its cue ahead unless this one plays on (FieldAudio.ReadAheadFieldBgm)
        Check(FieldAudio.PlayingCue() == cue, $"the playing cue is field 1's ({FieldAudio.PlayingCue()} vs {cue})");

        // Leave field 1: both carriers must be created lazily and adopt the active voices
        RemoveChild(audio1);
        audio1.QueueFree();
        await Frames(3);

        var musicVoices = root.GetNodeOrNull("MusicVoices");
        var fadeHost = root.GetNodeOrNull("AmbientFadeOut");
        Check(musicVoices != null && musicVoices.IsInsideTree(), "leaving field lazily creates MusicVoices under root");
        Check(fadeHost != null && fadeHost.IsInsideTree(), "leaving field lazily creates AmbientFadeOut under root");
        Check(fadeHost != null && fadeHost.GetChildCount() > 0, $"AmbientFadeOut adopted playing ambient voices ({fadeHost?.GetChildCount()})");
        Check(FieldAudio.PlayingCue() == cue, $"between the fields the carried cue plays on ({FieldAudio.PlayingCue()} vs {cue})");

        // Open field 2 on the same cue: must adopt the carried MusicVoice seamlessly
        var audio2 = new FieldAudio();
        AddChild(audio2);
        Check(audio2.Open(Settings.DataDir, packs), "second FieldAudio opened");
        audio2.PlayFieldBgm(bgm);
        await Frames(5);

        bool adoptedSame = false;
        foreach (var child in audio2.GetChildren())
            if (child is MusicVoice { Playing: true } mv && playingIds.Contains(mv.GetInstanceId())) adoptedSame = true;
        Check(audio2.BgmCue == cue && adoptedSame, $"second field adopted the same playing MusicVoice on cue {cue}");

        // Wait for AmbientFadeOut ramp to finish and free its dying voices
        bool fadedOut = false;
        ulong t0 = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - t0 < 3000)
        {
            if (fadeHost != null && fadeHost.GetChildCount() == 0) { fadedOut = true; break; }
            await Frames(1);
        }
        Check(fadedOut, "AmbientFadeOut finished ramping and freed carried ambient voices");

        // stopped music (the launcher's StopLoginAudio, a field's StopMusic) plays no cue: the next load reads its cue ahead,
        // though the session's music controller still names it
        audio2.StopMusic();
        await Frames(2);
        Check(!audio2.MusicPlaying && FieldAudio.PlayingCue() == 0, $"stopped music leaves no playing cue ({FieldAudio.PlayingCue()})");
        audio2.QueueFree();
        await Frames(2);
        FieldAudio.DropCarriedMusic();
        Check(FieldAudio.PlayingCue() == 0, $"no field audio and no carried music: no playing cue ({FieldAudio.PlayingCue()})");
        AmbientSounds.DropFading();

        // Lowercased Data tree (Linux case-sensitive FS): ReadAheadFieldBgm must resolve sound/ms2sound.fev and return a token.
        var lowerRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ms2-bgm-readahead-ci-" + Guid.NewGuid().ToString("N"));
        long lowerToken = 0;
        try
        {
            var realSound = PackSet.ResolveDirectory(Settings.DataDir, "Sound");
            var realFev = realSound != null ? PackSet.ResolveFile(realSound, "MS2Sound.fev") : null;
            if (realSound != null && realFev != null && !OperatingSystem.IsWindows())
            {
                var lowerSound = System.IO.Path.Combine(lowerRoot, "sound");
                System.IO.Directory.CreateDirectory(lowerSound);
                System.IO.File.CreateSymbolicLink(System.IO.Path.Combine(lowerSound, "ms2sound.fev"), realFev);
                foreach (var fsb in System.IO.Directory.GetFiles(realSound, "*.fsb", new System.IO.EnumerationOptions { MatchCasing = System.IO.MatchCasing.CaseInsensitive }))
                    System.IO.File.CreateSymbolicLink(System.IO.Path.Combine(lowerSound, System.IO.Path.GetFileName(fsb).ToLowerInvariant()), fsb);
                lowerToken = FieldAudio.ReadAheadFieldBgm(lowerRoot, packs, xblock);
                Check(lowerToken != 0, $"ReadAheadFieldBgm hit lowercased sound/ms2sound.fev (token {lowerToken})");
                await Frames(10);
            }
        }
        finally
        {
            if (lowerToken != 0) FieldAudio.DropReadAhead(lowerToken);
            if (System.IO.Directory.Exists(lowerRoot)) System.IO.Directory.Delete(lowerRoot, recursive: true);
        }
    }

    static bool HasPlayingAmbient(AmbientSounds amb)
    {
        for (int i = 0; i < amb.GetChildCount(); i++)
            if (amb.GetChild(i) is AmbientVoice { Playing: true }) return true;
        return false;
    }
}
