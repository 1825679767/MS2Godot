using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/quest_sound.tscn; run with --audio-driver Dummy, which still mixes) that a pickup for a gather
/// quest plays the quest progress sound once (GitHub issue #247), by the level that leaves Master:
/// - one quest_progress alone is the reference;
/// - two in one frame are the control: they mix to twice the level (+6 dB), so the measure sees a double;
/// - a pickup as the HUD hears it (<see cref="QuestSounds.Watch"/> on a quest book): the bag's recount of an item_exist
///   condition with silent 0 and the server's own count of it, in either order, at the reference's level.
/// Prints a play log and the peak and RMS of each step. Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class QuestSoundCheck : Node
{
    const double StepSeconds = 1.6;     // the sound is 1.04 s
    readonly List<string> fails = new();
    readonly List<(string Name, int Plays, Action Do)> steps = new();
    readonly List<string> asked = new();
    readonly AudioEffectCapture capture = new() { BufferLength = 4f };
    double refPeak, refRms;
    int step = -1;
    double peak, sum;
    int frames, want;

    public override void _Ready()
    {
        try { Setup(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (fails.Count > 0) Finish();
    }

    void Setup()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var audio = new FieldAudio();
        AddChild(audio);
        if (!audio.Open(Settings.DataDir, packs)) { fails.Add("no sound bank"); return; }
        UiSound.Requested = (name, _) => { asked.Add(name); GD.Print($"quest sound: {Time.GetTicksMsec()} ms frame {Engine.GetProcessFrames()} {name}"); };
        AudioServer.AddBusEffect(0, capture);
        want = (int)(AudioServer.GetMixRate() * StepSeconds);

        var table = World.NpcTalk.ClientQuests(packs);
        // a gather quest: one item_exist condition for more than one item
        var quest = table.Quests.FirstOrDefault(q => !QuestSounds.Silent(q.Type) && q.Conditions.Count == 1
            && q.Conditions[0].Type == 3 && q.Conditions[0].Goal > 1);
        if (quest == null) { fails.Add("no gather quest in the data"); return; }
        GD.Print($"quest sound: quest {quest.Id}, item_exist, goal {quest.Conditions[0].Goal}");

        QuestBook Book()
        {
            var book = new QuestBook
            {
                ConditionsOf = id => table.Quest(id)?.Conditions.Select(c => new QuestBook.ConditionRow(c.Type, c.Goal, c.Code.FirstValue,
                    c.Code.IdCount > 0 ? c.Code.Ids : Array.Empty<long>())).ToList(),
            };
            book.Apply(new QuestMessage.Start(quest.Id, 1, false, new long[1]));
            var sounds = new QuestSounds { Data = table.Quest, Record = book.Get };
            sounds.Watch(book);
            book.ProgressRecounted += (id, _) => sounds.Recounted(id);
            return book;
        }

        steps.Add(("one sound", 1, () => UiSound.Play(QuestSounds.Progressed)));
        steps.Add(("control: two in one frame", 2, () => { UiSound.Play(QuestSounds.Progressed); UiSound.Play(QuestSounds.Progressed); }));
        var first = Book();
        steps.Add(("pickup, the server's count first", 1, () =>
        {
            first.Apply(new QuestMessage.Update(quest.Id, new long[] { 1 }));
            first.Recount(_ => 1, silent: false);
        }));
        var last = Book();
        steps.Add(("pickup, the server's count last", 1, () =>
        {
            last.Recount(_ => 1, silent: false);
            last.Apply(new QuestMessage.Update(quest.Id, new long[] { 1 }));
        }));
    }

    void Next()
    {
        if (++step >= steps.Count) { Finish(); return; }
        capture.ClearBuffer();
        peak = sum = 0; frames = 0;
        asked.Clear();
        steps[step].Do();
    }

    public override void _Process(double delta)
    {
        if (step < 0) { Next(); return; }
        int got = capture.GetFramesAvailable();
        if (got > 0)
            foreach (var f in capture.GetBuffer(got))
            {
                peak = Math.Max(peak, Math.Max(Math.Abs(f.X), Math.Abs(f.Y)));
                sum += (f.X * f.X + f.Y * f.Y) / 2;
                frames++;
            }
        if (frames < want) return;
        double rms = Math.Sqrt(sum / frames);
        if (step == 0) { refPeak = peak; refRms = rms; if (peak < 1e-4) fails.Add("one sound: nothing was mixed"); }
        double db = 20 * Math.Log10(rms / Math.Max(refRms, 1e-9));
        GD.Print($"quest sound: {steps[step].Name}: {asked.Count} plays, peak {peak:F4}, rms {rms:F5}, {db:+0.0;-0.0;0.0} dB against one sound");
        if (asked.Count != steps[step].Plays) fails.Add($"{steps[step].Name}: {asked.Count} plays, want {steps[step].Plays}");
        double wantDb = 20 * Math.Log10(steps[step].Plays);
        if (Math.Abs(db - wantDb) > 1) fails.Add($"{steps[step].Name}: {db:F1} dB, want {wantDb:F1}");
        Next();
    }

    void Finish()
    {
        SetProcess(false);
        UiSound.Requested = null;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "quest sound: PASS" : $"quest sound: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
