using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Tests;

/// <summary>--part sounds: a click on every kind of part asks for the same sounds in both windows.</summary>
public partial class CommunityWindowDriver
{
    /// <summary>A click on a part: the tab it stands in, or below 0 the question it stands in; the window opens again for one that <paramref name="Fresh"/> wants.</summary>
    sealed record Press(string Name, int In, Func<Vector2> At, bool Fresh = false, Func<Task> Before = null);

    List<Press> Presses()
    {
        var bar = plan.ScrollRect;
        // who has not answered stands at the end of the list
        int last = CommunityWindow.ShownRows - 1;
        async Task End() { await Move(InRow(3, new(200, 40, 10, 10))); await Wheel(60); }
        return new()
        {
            new("bar", 1, () => At(120, 25)), new("panel", 1, () => At(300, 143)), new("own tab", 1, () => At(plan.TabRect(1))), new("other tab", 1, () => At(plan.TabRect(2))),
            new("row", 1, () => InRow(0, new(150, 60, 10, 10))), new("trophy", 1, () => InRow(0, Cup())), new("friend mark", 0, () => InRow(2, NearMark())),
            new("party mark", 1, () => InRow(1, PartyMark())),
            new("up arrow at the top", 1, () => At(bar.X + 12, bar.Y + 10)), new("down arrow", 1, () => At(bar.X + 12, bar.Y + bar.H - 10)),
            new("up arrow", 1, () => At(bar.X + 12, bar.Y + 10), true, End), new("down arrow at the end", 1, () => At(bar.X + 12, bar.Y + bar.H - 10), true, End),
            new("thumb", 1, () => At(bar.X + 12, bar.Y + 60), true), new("track", 1, () => At(bar.X + 12, bar.Y + bar.H - 60)),
            new("waiting row", 1, () => InRow(last, new(150, 60, 10, 10)), true, End), new("cancel", 1, () => InRow(last, plan.CancelRect), true, End),
            new("cancel again", 1, () => InRow(last, plan.CancelRect), true, async () => { await End(); await Click(InRow(last, plan.CancelRect)); }),
            new("visit", 1, () => InRow(1, plan.VisitRect(false)), true), new("add", 1, () => At(plan.Add), true),
            new("accept", 2, () => InRow(0, plan.AcceptRect), true), new("decline", 2, () => InRow(0, plan.DeclineRect), true),
            new("accept again", 2, () => InRow(0, plan.AcceptRect), true, () => Click(InRow(0, plan.AcceptRect))),
            new("note", 3, () => InRow(0, plan.MemoRect), true), new("open note", 3, () => InRow(0, plan.MemoRect), true, () => Click(InRow(0, plan.MemoRect))),
            new("close", 1, () => At(plan.Close), true),
            new("question bar", -1, () => Ask(new ChatRect(60, 12, 10, 10))), new("question name", -1, () => Ask(new ChatRect(170, 80, 10, 10))),
            new("question ok", -1, () => Ask(QuestionOk)), new("question ok again", -1, () => Ask(QuestionOk), false, () => Click(Ask(QuestionOk))),
            new("question cancel", -1, () => Ask(QuestionCancel)), new("question note", -4, () => Ask(new ChatRect(170, 120, 10, 10))),
        };
    }

    /// <summary>The sounds of a click, once each: a button of the original stands in its row, which is a button too, and both ask. The one a button
    /// asks for when it is let go names no sound (<see cref="UiSound.ButtonClick"/>).</summary>
    static string Heard(IEnumerable<string> asked) => string.Join(", ", asked.Where(s => s != "button_over").Distinct());

    async Task CheckSounds()
    {
        var heard = new Dictionary<(string, bool), string>();
        var before = UiSound.Requested;
        List<string> asked = null;
        UiSound.Requested = (name, arg) => { before?.Invoke(name, arg); asked?.Add(arg.Length == 0 ? name : name + " " + arg); };
        try
        {
            foreach (bool original in new[] { false, true })
            {
                Settings.OriginalInventory = original;
                foreach (var press in Presses())
                {
                    if (only != null && !press.Name.Contains(only)) continue;
                    if (press.Fresh || press.In < 0) Fill(hud, gms2);
                    if (press.In < 0) { await Ask(-press.In); if (press.Before != null) await press.Before(); }
                    else
                    {
                        if (press.Fresh || List is not { IsClosed: false })
                        {
                            if (List is { IsClosed: false }) { Call("ToggleCommunity"); await Seconds(0.5); }
                            await Prepare();
                            List.SetTab(0);
                            Call("ToggleCommunity");
                            await Seconds(0.6);
                        }
                        await Tab(press.In);
                        if (press.Before != null) await press.Before();
                    }
                    await Move(press.At());
                    asked = new();
                    await Click(press.At());
                    await Seconds(0.2);
                    string all = Heard(asked);
                    asked = null;
                    heard[(press.Name, original)] = all;
                    GD.Print($"community window sound: {press.Name} {(original ? "original" : "native")}: {all}");
                    await CloseQuestion();
                }
                if (List is { IsClosed: false }) { Call("ToggleCommunity"); await Seconds(0.5); }
            }
        }
        finally { UiSound.Requested = before; }
        foreach (var name in heard.Keys.Select(k => k.Item1).Distinct())
            Check(heard[(name, false)] == heard[(name, true)], $"a click on {name} sounds as the original's: '{heard[(name, false)]}', the original '{heard[(name, true)]}'");
    }
}
