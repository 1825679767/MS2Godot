using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/repeating_sound.tscn) of the event sounds that start again by themselves and of the voices that
/// may say nothing, on the field's 3D voices:
/// - the Rune Blader's lasting field (Skill/RuneBlader/04500093: a sound of 1.13 s each 0.68 s, two at once) goes on until it is
///   stopped or faded out, and starts nothing after that; the same with the node it follows, and with its slot taken by another sound;
/// - a map's sparks (AMB/11100076, each 4 s) start again too, a short sound (a cat's, whose event plays once) does not;
/// - a trigger's sparks stay as they are at a second on, and start again at one after their voice was taken;
/// - a map's sound that plays once starts again when the field stays for another channel, and only when it is over; its sparks
///   go on through the change, and a trigger's that is off stays off;
/// - of a voice with a silence (Female/91000069) some plays take no voice, and those that speak take one.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class RepeatingSoundCheck : Node
{
    const string Root = "MS2Sound/Sound/", Blade = Root + "Skill/RuneBlader/04500093", Sparks = Root + "AMB/11100076",
        Once = Root + "Npc/00000004", MaySaySo = Root + "Voice/ko/Normal/Female/91000069";

    readonly List<string> fails = new(), notes = new();
    FieldAudio audio;
    Node3D owner;
    double clock, next = -1, began;
    int step, voice, followed, before;

    public override void _Ready()
    {
        try
        {
            audio = new FieldAudio();
            AddChild(audio);
            if (!audio.Open(Settings.DataDir, PackSet.Shared(Settings.DataDir))) { fails.Add("no sound bank"); return; }
            audio.Viewer = () => Vector3.Zero;
        }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    int Play(string path, Node3D follow = null) => audio.PlayEventVoice(path, Vector3.Zero, 0, 1, follow);

    /// <summary>The most sounds after the first since <see cref="began"/>: a long frame may run past the step's end.</summary>
    int Most(string path) => (int)((clock - began) * 1000 / audio.Library.RepeatsOf(path).SpawnMin);

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        clock += GameClock.Real(delta);
        if (fails.Count > 0) { Done(); return; }
        if (clock < next) return;
        try { Step(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Step()
    {
        switch (step++)
        {
            case 0: next = clock + 0.3; break;   // the first frames of the engine are long
            case 1:
                voice = Play(Blade);
                Expect(voice != 0 && audio.Repeating3d == 1, $"the lasting field's sound: voice {voice}, {audio.Repeating3d} repeating");
                began = clock;
                next = clock + 3.6;
                break;
            case 2:
                notes.Add($"{audio.RepeatsPlayed} more in {clock - began:F1} s");
                Expect(audio.RepeatsPlayed >= 4 && audio.RepeatsPlayed <= Most(Blade), $"{clock - began:F1} s of a sound each 0.68 s: {audio.RepeatsPlayed} after the first, not {Most(Blade)}");
                Expect(audio.VoicePlaying(voice), "the lasting field's sound does not play after 3.6 s");
                audio.StopEffectSound(voice, false);
                Expect(audio.Repeating3d == 0 && !audio.VoicePlaying(voice), "stopped, and still repeating");
                before = audio.RepeatsPlayed;
                next = clock + 1.6;
                break;
            case 3:
                Expect(audio.RepeatsPlayed == before && audio.Playing3d == 0, $"{audio.RepeatsPlayed - before} sounds after the stop, {audio.Playing3d} playing");
                AddChild(owner = new Node3D());
                followed = Play(Blade, owner);
                next = clock + 1.0;
                break;
            case 4:
                Expect(audio.RepeatsPlayed > before, "a followed sound does not repeat");
                RemoveChild(owner);
                owner.QueueFree();
                next = clock + 0.2;
                break;
            case 5:
                Expect(audio.Repeating3d == 0 && !audio.VoicePlaying(followed), "its owner left, and it goes on");
                before = audio.RepeatsPlayed;
                voice = Play(Sparks);
                Play(Once);
                Expect(audio.Repeating3d == 1, $"{audio.Repeating3d} repeating with the sparks and a sheep's one call");
                began = clock;
                next = clock + 4.4;
                break;
            case 6:
                Expect(audio.RepeatsPlayed > before && audio.RepeatsPlayed - before <= Most(Sparks), $"{audio.RepeatsPlayed - before} sparks in {clock - began:F1} s after the first, not {Most(Sparks)}");
                audio.StopEffectSound(voice, false);
                audio.Ambient = new AmbientSounds(audio.Library);
                audio.AddChild(audio.Ambient);
                audio.Ambient.SetTriggerSound(lamp, true);
                next = clock + 1.0;
                break;
            case 7:
                voice = audio.Ambient.VoiceOf(lamp);
                Expect(audio.HoldsVoice(voice), "a trigger's sparks did not start");
                audio.Ambient.SetTriggerSound(lamp, true);
                next = clock + 0.3;
                break;
            case 8:
                Expect(audio.Ambient.VoiceOf(lamp) == voice && audio.HoldsVoice(voice), "a second on started the sparks anew");
                audio.StopEffectSound(voice, false);   // as a newer sound that takes the voice does
                audio.Ambient.SetTriggerSound(lamp, true);
                next = clock + 0.3;
                break;
            case 9:
                Expect(audio.Ambient.VoiceOf(lamp) != voice && audio.HoldsVoice(audio.Ambient.VoiceOf(lamp)), "an on after the sparks lost their voice started nothing");
                audio.Ambient.SetTriggerSound(lamp, false);
                Expect(audio.Repeating3d == 0, "the sparks go on after their off");
                voice = Play(Blade);
                next = clock + 0.3;
                break;
            case 10:
                Expect(audio.VoicePlaying(voice) && audio.Repeating3d == 1, "the lasting field's sound does not play before its fade");
                before = audio.RepeatsPlayed;
                audio.FadeOutEffectSound(voice);
                Expect(audio.Repeating3d == 0, "fading out, and still repeating");
                next = clock + 1.6;
                break;
            case 11:
                Expect(audio.RepeatsPlayed == before && !audio.HoldsVoice(voice) && audio.Playing3d == 0, $"{audio.RepeatsPlayed - before} sounds after the fade began, {audio.Playing3d} playing");
                map.Entities.AddRange(new[] { call, sparks });
                audio.Ambient.Build(map);
                Expect(audio.Ambient.NotLooping == 3, $"{audio.Ambient.NotLooping} sounds that do not loop, not the trigger's and the map's two");
                next = clock + 0.1;
                break;
            case 12:   // its wave decodes first
                called = audio.Ambient.VoiceOf(call);
                voice = audio.Ambient.VoiceOf(sparks);
                if ((called == 0 || voice == 0) && clock - next < 5) { step--; break; }
                Expect(audio.VoicePlaying(called) && audio.HoldsVoice(voice), "the map's sounds did not start");
                audio.Ambient.ResetForChannel();
                next = clock + 0.1;
                break;
            case 13:
                Expect(audio.Ambient.VoiceOf(call) == called && audio.Ambient.VoiceOf(sparks) == voice, "the change started a sound anew that still went on");
                next = clock;
                break;
            case 14:
                if (audio.VoicePlaying(called) && clock - next < 10) { step--; break; }
                Expect(!audio.VoicePlaying(called), "the sheep's call does not end");
                next = clock + 0.3;
                break;
            case 15:
                Expect(audio.Ambient.VoiceOf(call) == called, "the sheep's call started again by itself");
                audio.Ambient.ResetForChannel();
                next = clock + 0.1;
                break;
            case 16:
                Expect(audio.Ambient.VoiceOf(call) != called && audio.VoicePlaying(audio.Ambient.VoiceOf(call)), "after the change the sheep's call does not start");
                Expect(audio.Ambient.VoiceOf(sparks) == voice && audio.HoldsVoice(voice) && audio.Repeating3d == 1, "the map's sparks did not go on through the change");
                Expect(audio.Ambient.SoundOn(lamp) == false && audio.Ambient.VoiceOf(lamp) == 0, "the change put a trigger's sparks on");
                audio.StopEffectSound(audio.Ambient.VoiceOf(call), false);
                audio.StopEffectSound(voice, false);
                Voices();
                Done();
                break;
        }
    }

    static FieldEntity Sound(string name, string path)
    {
        var raw = new XEntity { Id = name, ModelName = "MS2Sound", Name = name };
        raw.Props["soundEventID"] = path;
        return new FieldEntity { Raw = raw, Flat = new FlatModel { Name = "MS2Sound" } };
    }

    readonly FieldEntity lamp = Sound("lamp", Sparks), sparks = Sound("sparks", Sparks), call = Sound("call", Once);
    readonly FieldMap map = new() { XBlockName = "sounds" };
    int called;

    void Voices()
    {
        int silent = 0, spoke = 0, sounding = 0;
        for (int i = 0; i < 300; i++)
        {
            int v = Play(MaySaySo);
            if (v == 0) { silent++; if (audio.Playing3d != 0) sounding++; continue; }
            spoke++;
            audio.StopEffectSound(v, false);
        }
        notes.Add($"of 300 plays of a voice {silent} silent, {spoke} spoken");
        Expect(silent is > 140 and < 215, $"{silent} of 300 plays silent, FMOD's share is .56");
        Expect(sounding == 0, $"{sounding} silent plays with a voice playing");
        Expect(audio.EventSoundsFailed == 0, $"{audio.EventSoundsFailed} plays failed for their limit");
    }

    bool done;
    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"repeating sound check: {string.Join("; ", notes)}");
        GD.Print($"repeating sound check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
