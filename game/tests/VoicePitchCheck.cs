using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/voice_pitch.tscn) that a PC's event voice is played at the rate of its sound pitch
/// (SoundPropertyMgr::FindPitch, soundeventmgr.cpp:476-480; Event::setPitch, FUN_14177b3d0): through the real
/// <see cref="FieldAudio.PlayEventVoice(int, int, int, bool, int, Vector3, Vector3?, int)"/> and the data's own pitchSound.xml and
/// eventsound.xml, the same voice at sound pitch 0 plays at rate 1, and at pitch ids 1, 2 and 3 at the data's octaves / semitones
/// rate (the player's PitchScale), where a pitch id the table lacks plays at 1. Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class VoicePitchCheck : Node
{
    readonly List<string> fails = new();
    int frames;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    /// <summary>A voice that speaks at every play, at its own pitch: one entry with no silence and no random pitch.</summary>
    static bool Steady(FieldAudio audio, string path)
    {
        var fev = audio.Library.Fev;
        var def = fev.Defs[audio.Library.FindEvent(path).Defs[0]];
        return def.Entries.All(e => !e.IsSilence) && def.Properties.Pitch == 0 && def.Properties.PitchRandom == 0;
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        FieldAudio.LogVoices = true;
        var audio = new FieldAudio();
        AddChild(audio);
        if (!audio.Open(Settings.DataDir, packs)) { fails.Add("no sound bank"); return; }
        // the session's one voice pool runs on the UI audio's clock: a long step there ends every earlier sound
        void Sound() { UiAudio.Instance._Process(100); audio._Process(100); }
        var table = PitchSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/pitchsound.xml")));
        // a voice the data has an event for: the first type, gender and job group with one that plays
        int type = 0, gender = 0, job = 0;
        string path = null;
        for (int t = 1; t <= 6 && path == null; t++)
            for (int g = 0; g <= 1 && path == null; g++)
                foreach (int j in new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
                {
                    Sound();
                    audio.LastPitchScale = -1;
                    var p = audio.PlayEventVoice(t, g, j, true, SoundMusicEffectState.CasterMyPc, Vector3.Zero, Vector3.Zero);
                    if (p != null && audio.LastPitchScale >= 0 && Steady(audio, p)) { type = t; gender = g; job = j; path = p; break; }
                }
        if (path == null) { fails.Add("no voice plays"); return; }
        GD.Print($"voice pitch: voice {type} gender {gender} job {job} -> {path}");
        foreach (int id in new[] { 0, 1, 2, 3, 99 })
        {
            Sound();   // the earlier play has sounded out: its voice slot is free
            audio.LastPitchScale = -1;
            audio.PlayEventVoice(type, gender, job, true, SoundMusicEffectState.CasterMyPc, Vector3.Zero, Vector3.Zero, id);
            float want = table.Find(id, out var row) ? PitchSoundTable.Factor(row) : 1f;
            bool ok = Math.Abs(audio.LastPitchScale - want) < 1e-4f;
            GD.Print($"voice pitch: id {id} row {(table.Find(id, out var r) ? $"{r.Value} unit {r.Units}" : "none")} rate {audio.LastPitchScale:F4} want {want:F4} {(ok ? "ok" : "WRONG")}");
            if (!ok) fails.Add($"pitch id {id}: rate {audio.LastPitchScale}, want {want}");
        }
    }

    public override void _Process(double delta)
    {
        if (++frames < 3) return;
        foreach (var f in fails) GD.PrintErr("voice pitch: FAIL " + f);
        GD.Print(fails.Count == 0 ? "voice pitch: ok" : "voice pitch: FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
