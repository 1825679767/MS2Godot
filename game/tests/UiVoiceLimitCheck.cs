using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ui_voice_limit.tscn) of the character voice lines of the system sounds (GitHub issue #215): the
/// reward claims (PC_TitleGet, PC_SkillGet) are events of one instance that just fails (FEV "Max playbacks" 1, behavior "just
/// fail"), so eight claims in one frame play one voice line and the other seven are dropped, and the next claim after the line
/// has ended plays again. A sound of another event (a click) still plays beside the line. Needs MS2_DATA. Quits with 0 when it
/// holds, else 1.
/// </summary>
public partial class UiVoiceLimitCheck : Node
{
    readonly List<string> fails = new();
    FieldAudio audio;
    int stage;
    double waited;

    public override void _Ready()
    {
        UiAudio.Ensure(this);
        var field = new Node { Name = "Field" };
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

    public override void _Process(double delta)
    {
        if (audio == null) return;
        waited += delta;
        switch (stage)
        {
            case 0:
                for (int i = 0; i < 8; i++) audio.PlayUi("PC_TitleGet");
                stage = 1; waited = 0;
                break;
            case 1:
                if (waited < 0.2) break;
                int playing = Playing();
                GD.Print($"ui voice: eight PC_TitleGet claims, {playing} players playing");
                if (playing != 1) fails.Add($"{playing} voice lines sound after eight claims, not 1");
                audio.PlayUi("button_click");
                if (Playing() != playing + 1) fails.Add("a click did not play beside the voice line");
                stage = 2; waited = 0;
                break;
            case 2:
                // the line ends: the next claim plays
                if (Playing() > 0 && waited < 12) break;
                audio.PlayUi("PC_TitleGet");
                if (Playing() != 1) fails.Add("a claim after the line ended did not play");
                audio.PlayUi("PC_SkillGet");   // another event of its own plays beside it
                GD.Print($"ui voice: after the line ended: {Playing()} players playing");
                Finish();
                break;
        }
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "ui voice: PASS" : $"ui voice: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
