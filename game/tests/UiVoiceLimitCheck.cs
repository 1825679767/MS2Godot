using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ui_voice_limit.tscn) of the character voice lines of the system sounds (GitHub issue #215): the
/// reward claims (PC_TitleGet, PC_SkillGet) are events of one instance that just fails (FEV "Max playbacks" 1, behavior "just
/// fail"), so eight claims in one frame play one voice line and the other seven are dropped (the result of each is false, as the
/// client's PlaySystemSound returns 0), and the next claim after the line has ended plays again. A sound of another event (a
/// click, the other reward's line) still plays beside the line. The event's instance belongs to the line's player: it is free
/// the moment the player's Ended fires (the line plays from its frames), whatever the clip's length says. A looping handle sound (the gacha rolling) gives
/// its instance back when the field audio that played it leaves. Every assert of the first step runs in the frame of the
/// claims (a hitch after the open cannot end the line before it is looked at). Needs MS2_DATA. Quits with 0 when it holds,
/// else 1.
/// </summary>
public partial class UiVoiceLimitCheck : Node
{
    readonly List<string> fails = new();
    Node field;
    FieldAudio audio;
    Ms2.Audio.FevEvent lineEvent;
    const string LongRow = "System_Quiz_Start_01";      // a 10 s jingle
    MusicVoice linePlayer, rowPlayer;
    bool rowEnded;
    int stage;
    double waited;
    bool lineEnded;

    public override void _Ready()
    {
        UiAudio.Ensure(this);
        field = new Node { Name = "Field" };
        AddChild(field);
        audio = new FieldAudio();
        field.AddChild(audio);
        if (!audio.Open(Settings.DataDir, PackSet.Shared(Settings.DataDir))) { fails.Add("no sound bank"); Finish(); return; }
    }

    int Playing()
    {
        int n = 0;
        for (int i = 0; i < FieldAudio.UiPlayerCount; i++) if (audio.UiPlayer(i) is { Playing: true }) n++;
        return n;
    }

    static double Now() => UiAudio.Instance.AudioClock;   // the pool's clock

    public override void _Process(double delta)
    {
        if (audio == null) return;
        waited += delta;
        var limits = UiAudio.Instance.EventLimits;
        switch (stage)
        {
            case 0:
            {
                lineEvent = UiAudio.Instance.EventOf("PC_TitleGet");
                if (lineEvent == null) { fails.Add("PC_TitleGet resolves to no event"); Finish(); return; }
                int failedBefore = limits.Failed, before = Playing(), played = 0;
                for (int i = 0; i < 8; i++) if (audio.PlayUi("PC_TitleGet")) played++;
                // all of it in this frame: the claims have just been made
                UiAudio.Instance.LandPlays();
                int playing = Playing(), sounding = limits.SoundingOf(lineEvent, Now());
                GD.Print($"ui voice: eight PC_TitleGet claims: {played} played, {playing - before} players playing, {sounding} of the event sounding, " +
                         $"{limits.Failed - failedBefore} dropped");
                if (played != 1) fails.Add($"{played} of eight claims report a played sound, not 1");
                if (playing - before != 1) fails.Add($"{playing - before} voice lines sound after eight claims, not 1");
                if (sounding != 1) fails.Add($"{sounding} instances of the voice event sound, not 1");
                if (limits.Failed - failedBefore != 7) fails.Add($"{limits.Failed - failedBefore} claims dropped, not 7");
                for (int i = 0; i < FieldAudio.UiPlayerCount; i++) if (audio.UiPlayer(i) is { Playing: true } p) linePlayer = p;
                if (linePlayer?.Streamed == (UiAudio.Instance.KeptStream("PC_TitleGet") != null))
                    fails.Add($"the voice line plays {(linePlayer.Streamed ? "from its frames though its wave is" : "a whole wave that is not")} kept");
                bool click = audio.PlayUi("button_click");
                UiAudio.Instance.LandPlays();
                if (!click || Playing() != playing + 1) fails.Add("a click did not play beside the voice line");
                if (linePlayer == null) { fails.Add("no player plays the voice line"); Finish(); return; }
                // the line's own end frees its instance: connected after the accountant's handler, so it runs after it
                linePlayer.Ended += () =>
                {
                    lineEnded = true;
                    int left = limits.SoundingOf(lineEvent, Now());
                    GD.Print($"ui voice: the line ended, {left} of the event sounding");
                    if (left != 0) fails.Add($"{left} instances of the voice event sound after its line ended");
                };
                stage = 1; waited = 0;
                break;
            }
            case 1:
            {
                // the line ends (a line is a few seconds; 20 s is a stall)
                if (!lineEnded) { if (waited > 20) { fails.Add("the voice line never ended"); Finish(); } break; }
                int before = Playing();
                bool again = audio.PlayUi("PC_TitleGet");
                UiAudio.Instance.LandPlays();
                if (!again || Playing() != before + 1) fails.Add("a claim after the line ended did not play");
                bool other = audio.PlayUi("PC_SkillGet");   // another event of its own plays beside it
                UiAudio.Instance.LandPlays();
                int playing = Playing();
                GD.Print($"ui voice: a claim after the line ended played {again}, PC_SkillGet beside it played {other}: {playing - before} new players");
                if (!other || playing != before + 2) fails.Add($"PC_SkillGet did not play beside the line ({playing - before} new players, not 2)");
                // a long row plays from its frames, and its end gives the instance back too
                bool row = audio.PlayUi(LongRow);
                UiAudio.Instance.LandPlays();
                for (int i = 0; i < FieldAudio.UiPlayerCount; i++) if (audio.UiPlayer(i) is { Playing: true, Streamed: true } p) rowPlayer = p;
                int rows = limits.SoundingOf(UiAudio.Instance.EventOf(LongRow), Now());
                if (!row || rowPlayer == null || rows != 1) { fails.Add($"{LongRow}: played {row}, from its frames {rowPlayer != null}, {rows} instances"); Finish(); return; }
                rowPlayer.Ended += () => rowEnded = true;
                stage = 2; waited = 0;
                break;
            }
            case 2:
            {
                if (!rowEnded) { if (waited > 30) { fails.Add($"{LongRow} never ended"); Finish(); } break; }
                int rows = limits.SoundingOf(UiAudio.Instance.EventOf(LongRow), Now());
                GD.Print($"ui voice: the long row ended after {waited:F1} s, {rows} of its event sounding, player playing {rowPlayer.Playing}");
                if (rows != 0 || rowPlayer.Playing) fails.Add($"{LongRow} ended: {rows} instances sound, its player playing {rowPlayer.Playing}");
                stage = 3;
                break;
            }
            case 3:
            {
                // a looping handle sound (the gacha rolling) holds an instance of its event; the field's audio leaving gives it back
                var roll = UiAudio.Instance.EventOf("System_Gotcha_Rolling_01");
                long handle = audio.PlayUiHandle("System_Gotcha_Rolling_01");
                if (roll == null || handle == 0) { fails.Add("the rolling sound did not play"); Finish(); return; }
                // and the same looping event as a 3D sound of the field: it takes an instance and a looping voice of the one pool
                int voice = audio.PlayEventVoice(UiAudio.Instance.SoundPath("System_Gotcha_Rolling_01", ""), Vector3.Zero, 0, 1, null);
                int holds = limits.SoundingOf(roll, Now()), looping = limits.Looping;
                RemoveChild(field);
                field.QueueFree();
                int left = limits.SoundingOf(roll, Now()), loopingLeft = limits.Looping;
                GD.Print($"ui voice: rolling handle {handle}, 3d voice {voice}: {holds} of its event sounding and {looping} looping, " +
                         $"{left} sounding and {loopingLeft} looping after the field audio left");
                if (voice == 0) fails.Add("the rolling sound did not play as a 3D sound");
                if (holds != 2) fails.Add($"the rolling sound holds {holds} instances, not 2 (a handle and a 3D sound)");
                if (looping != 2) fails.Add($"{looping} looping voices while the handle and the 3D rolling sound play, not 2");
                if (left != 0) fails.Add($"{left} instances of the rolling sound stay after the field audio left");
                if (loopingLeft != 0) fails.Add($"{loopingLeft} looping voices stay after the field audio left");
                Finish();
                break;
            }
        }
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "ui voice: PASS" : $"ui voice: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
