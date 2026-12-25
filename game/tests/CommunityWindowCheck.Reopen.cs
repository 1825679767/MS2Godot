using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>--part reopen: a window opened again in the frame its last one went, or changed to the original's and back in one frame. The
/// old window's nodes are freed only after that, and must not take the new window from its controller.</summary>
public partial class CommunityWindowDriver
{
    Action lastInFrame;

    // after every other node: a window that ended its closing in this frame is gone, its nodes are not freed yet
    public override void _Process(double delta) => lastInFrame?.Invoke();

    async Task CheckReopen()
    {
        ProcessPriority = 100000;
        await Prepare();
        for (int round = 0; round < 3; round++)
        {
            await OpenNew();
            var first = Movie;
            await InTheSameFrame(() => Movie == null, () => Call("ToggleCommunity"), () => List.Close());
            await Settled();
            Check(Movie != null && Movie != first && List.Native != null, $"round {round}: the list opened in the frame the last one went is the native one");
            await Works($"round {round}: opened again");

            Call("OriginalWindowsScripted", true);
            Call("OriginalWindowsScripted", false);
            await Settled();
            Check(List.Native != null, $"round {round}: the list changed twice in one frame is the native one");
            await Works($"round {round}: changed twice");

            Call("OriginalWindowsScripted", true);
            await Settled();
            Check(Movie != null && List.Native == null, $"round {round}: the open list became the original's");
            Call("OriginalWindowsScripted", false);
            await Settled();
            Check(List.Native != null, $"round {round}: and the native one again");
            await Works($"round {round}: changed back");

            await Ask(1);
            var question = QuestionMovie;
            await InTheSameFrame(() => QuestionMovie == null, () => Question.OnQuery(0, 1), () => Question.Close());
            await Settled();
            Check(QuestionMovie != null && QuestionMovie != question && Question.Native != null, $"round {round}: the question asked in the frame the last one went is the native one");
            Call("OriginalWindowsScripted", true);
            Call("OriginalWindowsScripted", false);
            await Settled();
            Check(Question.Native != null, $"round {round}: the question changed twice in one frame is the native one");
            if (QuestionMovie == null) continue;
            await Click(Ask(QuestionCancel));
            for (int i = 0; i < 120 && QuestionMovie != null; i++) await Frames(1);
            Check(QuestionMovie == null, $"round {round}: its button still closes it");
        }
        await OpenNew();
        await CheckTyping();
        await CheckCrowd();
    }

    async Task Letter(Key key, char text = '\0')
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? text : 0, Pressed = down });
        await Frames(3);
    }
    static int OpenWindows => MovieDialog.Open.Count(d => d.Host?.Controller is { IsClosed: false });

    /// <summary>The question's letters: they go into the name at once, open no other window, and pass to the other kind of window.</summary>
    async Task CheckTyping()
    {
        await Ask(1);
        int windows = OpenWindows;
        const string Name = "kimiq";
        foreach (char c in Name) await Letter((Key)char.ToUpperInvariant(c), c);
        Check(Question.Native?.Name == Name, $"the letters go into the name at once: '{Question.Native?.Name}'");
        await Click(Ask(new ChatRect(20, 14, 60, 10)));
        QuestionMovie.Host.Player.SetFocus(null, null);
        foreach (char c in Name) await Letter((Key)char.ToUpperInvariant(c), c);
        Check(OpenWindows == windows, $"without the keys in a box the letters open {OpenWindows - windows} other windows");
        Check(Question.Native?.Name == Name, "and are not typed");
        foreach (bool original in new[] { true, false })
        {
            Call("OriginalWindowsScripted", original);
            await Settled();
            Check(Question.Native == null == original && Question.Typed?.Name == Name, $"original windows {original}: the typed name is kept: '{Question.Typed?.Name}'");
        }
        await CloseQuestion();
    }

    /// <summary>A crowded town: what a change of one player in every frame costs over a list of fifty at rest.</summary>
    async Task CheckCrowd()
    {
        var before = List.NearbyPlayers;
        var crowd = Enumerable.Range(0, 50).Select(i => new NearbyPlayer(8000 + i, $"Crowd{i:00}", "", 50, 10, "", "", (i, i, i))).ToList();
        List.NearbyPlayers = () => crowd;
        List.SetTab(0);
        List.BuildBuddyList(0);
        await Seconds(0.6);
        Check(List.Native is CommunityModel { RowCount: 50 }, "fifty players are listed");
        // a frame at rest and one with a change in turn: what else the computer does counts for both
        const int Turns = 240, Shown = 1 << 4;
        var (ms, bytes) = (new[] { new List<double>(), new List<double>() }, new[] { new List<double>(), new List<double>() });
        int drawn = 0;
        ((CommunityModel)List.Native).Changed += _ => drawn++;
        for (int i = 0; i < Turns; i++)
        {
            int kind = i & 1;
            long before2 = GC.GetAllocatedBytesForCurrentThread(), t = System.Diagnostics.Stopwatch.GetTimestamp();
            if (kind == 1) List.OnPlayerUpdated(crowd[i % 50] with { Level = 51 + i }, Shown);
            double call = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            await Frames(1);
            if (i < 20) continue;
            ms[kind].Add(call + Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
            bytes[kind].Add(GC.GetAllocatedBytesForCurrentThread() - before2);
        }
        static double Middle(List<double> all) { all.Sort(); return all[all.Count / 2]; }
        double rest = Middle(ms[0]), busy = Middle(ms[1]);
        GD.Print($"community window: 50 players near, a frame at rest {rest:0.00} ms {Middle(bytes[0])} bytes, with a change {busy:0.00} ms {Middle(bytes[1])} bytes");
        Check(drawn >= Turns / 2, $"the changes of the players reach the list: {drawn}");
        Check(busy - rest < 2, $"one change in a crowd costs {busy - rest:0.00} ms");
        List.NearbyPlayers = before;
        List.BuildBuddyList(0);
        await Seconds(0.2);
    }

    /// <summary>Closes, and opens again at the end of the very frame in which the closing ended.</summary>
    async Task InTheSameFrame(Func<bool> gone, Action open, Action close)
    {
        bool opened = false;
        lastInFrame = () =>
        {
            if (opened || !gone()) return;
            opened = true;
            open();
        };
        close();
        for (int i = 0; i < 300 && !opened; i++) await Frames(1);
        lastInFrame = null;
        Check(opened, "the closed window went");
    }

    /// <summary>The old window's nodes are freed, and what nobody holds any more is collected.</summary>
    async Task Settled()
    {
        await Frames(3);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await Seconds(0.5);
    }

    async Task Works(string at)
    {
        if (Movie == null || Win == null) { Check(false, at + ": no window is drawn"); return; }
        foreach (int tab in new[] { CommunityModel.Blocked, CommunityModel.Friends })
        {
            await Click(At(Win.TabRect(tab)));
            await Frames(3);
            Check(List.Tab == tab && Win.Model.Tab == tab, $"{at}: a click opens tab {tab}, not {List.Tab} and {Win.Model.Tab}");
        }
    }
}
