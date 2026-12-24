using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui.Create;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/create_job_sound.tscn) of the job page's music and spoken lines (UICharacterCreateSelectDialog
/// FUN_140f2ffb0 and FUN_140f30110): the page opens with its first job's music over the field's; each tab clicked plays its
/// job's cue and line (a job without a line says nothing); tabs clicked frame after frame end on the last one's cue; muted
/// music is silent and no line starts; Esc and the back button give the field's own music back and leave the page once; the
/// line goes on after the page's scene left, until a map is loaded; Create goes on to the look page with its field's music.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class CreateJobSoundCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CreateJobSoundDriver());
        Callable.From(() => CharacterCreateScene.Enter(GetTree(), 30)).CallDeferred();
    }
}

/// <summary>The check's driver, at the tree root so it outlives the create scene's reloads.</summary>
public partial class CreateJobSoundDriver : Node
{
    readonly List<string> fails = new(), notes = new();
    readonly ulong startMs = Time.GetTicksMsec();
    int stage, wait, index, fieldCue, left, lines, lastVoice;
    FieldAudio lastAudio;   // a voice's number counts on within one audio, and each visit to the page has its own
    int[] codes = System.Array.Empty<int>();

    static int Cue => CharacterCreateScene.JobSoundScripted.Audio?.MusicState?.CurrentCueId ?? 0;

    public override void _Ready()
    {
        CharacterCreateScene.Cancelled += OnLeft;
        UiAudio.Ensure(this);   // as the flow does at its start: the session's voices outlive the scenes
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        FieldAudio.LogVoices = true;
        fieldCue = FieldAudio.FieldBgmById(packs, 2).BgmId;
    }

    public override void _ExitTree() => CharacterCreateScene.Cancelled -= OnLeft;

    void OnLeft() => left++;

    void Next(int to) { stage = to; wait = 0; }

    void Finish()
    {
        GD.Print($"create job sound check: {(fails.Count == 0 ? "PASS" : "FAIL")} ({string.Join("; ", notes)})");
        foreach (var f in fails) GD.Print("  " + f);
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The shown job's cue plays, and its line when it has one.</summary>
    void CheckJob(int code, string when, bool spoken = true)
    {
        var (audio, voice, job) = CharacterCreateScene.JobSoundScripted;
        if (job == null || audio == null) { fails.Add($"{when}: no page or no audio"); return; }
        if (job.JobCode != code) fails.Add($"{when}: job {job.JobCode} shown, not {code}");
        if (job.Bgm == 0 || job.Bgm == fieldCue) fails.Add($"{when}: job {code} has cue {job.Bgm}, the field {fieldCue}");
        if (Cue != job.Bgm) fails.Add($"{when}: cue {Cue}, not job {code}'s {job.Bgm}");
        if (!audio.MusicPlaying) fails.Add($"{when}: no music plays");
        if (!spoken) { if (voice != 0) fails.Add($"{when}: job {code}'s line started"); return; }
        if (job.Voice.Length > 0) { if (voice != 0 && (voice != lastVoice || audio != lastAudio)) lines++; else fails.Add($"{when}: job {code}'s line {job.Voice} did not start (voice {voice}, before {lastVoice}, failed {audio.EventSoundsFailed})"); }
        (lastVoice, lastAudio) = (voice, audio);
    }

    static void PressEscape()
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 150_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        ++wait;
        switch (stage)
        {
            case 0:     // the page opens on job 30, whose music follows the field's
                if (CharacterCreateScene.ShownJobScripted == 0 || CharacterCreateScene.JobSoundScripted.Audio == null) { wait = 0; return; }
                if (wait < 60) return;
                CheckJob(30, "open");
                codes = CharacterCreateScene.EnabledJobCodesScripted().Where(c => c != 30).ToArray();
                Next(1);
                return;
            case 1:     // each other tab
                if (wait == 1) { CharacterCreateScene.PickJobTabScripted(codes[index]); return; }
                if (wait < 40) return;
                CheckJob(codes[index], "tab");
                if (++index < codes.Length) { wait = 0; return; }
                notes.Add($"{codes.Length + 1} jobs, {lines} lines, field cue {fieldCue}");
                Next(2);
                return;
            case 2:     // four tabs in four frames
                if (wait <= 4) { CharacterCreateScene.PickJobTabScripted(codes[wait - 1]); return; }
                if (wait < 60) return;
                CheckJob(codes[3], "four tabs quickly");
                GameOptions.Current.SoundOption.MuteAll = true;
                SoundMix.Shared.SetAllMute(true);
                SoundBuses.Sync();
                CharacterCreateScene.PickJobTabScripted(110);
                Next(3);
                return;
            case 3:     // muted: no line starts, and the voices and the music have no gain; job 110 has a line on every data set
            {
                if (wait < 40) return;
                var (audio, _, _) = CharacterCreateScene.JobSoundScripted;
                CheckJob(110, "muted", spoken: false);
                if (SoundBuses.ChainGain(SoundBuses.Music) != 0) fails.Add("muted music has a gain");
                var clip = audio.Library.ResolveEventClips(CharacterCreateScene.JobSoundScripted.Job.Voice)?.FirstOrDefault(c => c != null);
                if (clip == null || SoundBuses.ChainGain(SoundBuses.Of(clip)) != 0) fails.Add("a muted voice has a gain");
                GameOptions.Current.SoundOption.MuteAll = false;
                SoundMix.Shared.SetAllMute(false);
                SoundBuses.Sync();
                if (SoundBuses.ChainGain(SoundBuses.Music) == 0) fails.Add("the music stays muted");
                PressEscape(); PressEscape();
                Next(4);
                return;
            }
            case 4:     // Esc, twice: the field's music, and the page left once
                if (wait < 150) return;
                if (Cue != fieldCue) fails.Add($"after Esc cue {Cue}, not the field's {fieldCue}");
                if (left != 1) fails.Add($"after Esc the page was left {left} times");
                left = 0;
                CharacterCreateScene.Enter(GetTree(), 10);
                Next(5);
                return;
            case 5:     // the back button
                if (CharacterCreateScene.ShownJobScripted == 0 || CharacterCreateScene.JobSoundScripted.Audio == null) { wait = 0; return; }
                if (wait < 60) return;
                if (wait == 60) { CheckJob(10, "second visit"); CharacterCreateScene.ClickPrevScripted(); return; }
                if (wait < 210) return;
                if (Cue != fieldCue || left != 1) fails.Add($"after the back button cue {Cue} (field {fieldCue}), left {left} times");
                left = 0;
                CharacterCreateScene.Enter(GetTree(), 110);
                Next(8);
                return;
            case 8:     // the back button while the line is said, and the page's scene leaves
            {
                var (audio, voice, _) = CharacterCreateScene.JobSoundScripted;
                if (left == 0)
                {
                    if (CharacterCreateScene.ShownJobScripted == 0 || audio == null || !audio.VoicePlaying(voice))
                    {
                        if (wait > 600) { fails.Add("job 110's line does not play on the line visit"); Finish(); }
                        return;
                    }
                    (lastVoice, lastAudio) = (voice, audio);
                    CharacterCreateScene.ClickPrevScripted();
                    return;
                }
                if (left != 1) fails.Add($"the page with the line left {left} times");
                GetTree().UnloadCurrentScene();
                Next(9);
                return;
            }
            case 9:
            {
                if (wait < 5) return;
                var pool = UiAudio.Instance.EventLimits;
                if (!FieldAudio.CarriedLinePlays || pool.SlotOf(lastVoice) < 0) fails.Add("the line was cut as the page left");
                FieldAudio.StopCarriedLine();
                if (FieldAudio.CarriedLinePlays || pool.SlotOf(lastVoice) >= 0) fails.Add("the line goes on after a map was loaded");
                CharacterCreateScene.Enter(GetTree(), 20);
                Next(6);
                return;
            }
            case 6:     // Create: the look page's field has its own music
                if (CharacterCreateScene.ShownJobScripted == 0 || CharacterCreateScene.JobSoundScripted.Audio == null) { wait = 0; return; }
                if (wait < 60) return;
                CheckJob(20, "third visit");
                CharacterCreateScene.PickJobScripted();
                Next(7);
                return;
            case 7:
                if (!CharacterCreateScene.OnCreatePage) { wait = 0; return; }
                if (wait < 60) return;
                if (Cue != fieldCue) fails.Add($"look page cue {Cue}, not its field's {fieldCue}");
                Finish();
                return;
        }
    }
}
