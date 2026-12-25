using System;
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
