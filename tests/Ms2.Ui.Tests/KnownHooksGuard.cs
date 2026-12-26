using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

/// <summary>
/// The shared hooks the tests set (<see cref="MessageBoxData.CommonByKey"/>, the sound request, the tooltip movies, the guide
/// manager and so on) are back at what they were before the first test once the last fixture of the assembly is done. A class
/// that sets one has to give it back in its own tear down: the next class that runs after it, in any order, starts clean.
/// The check runs when no fixture is left, so a fixture running next to another one cannot trip it.
/// A leak ends the test host with a non-zero exit code after naming the hooks on its standard error, so dotnet test fails
/// ("The active test run was aborted. Reason: Test host process crashed : KnownHooksGuard: ...", rc 1). An assertion would
/// not do: a failed one-time tear down of the assembly counts neither in the Failed total nor in the exit code (rc 0), and
/// the process exit code is not read once the run has reported its end. Console.Error is not used either: NUnit redirects it
/// while a tear down runs, and the redirected text is never sent when the host exits. The aborted run prints no summary line, and
/// results the host had not sent yet are lost: fix the leak and run again.
/// In the global namespace so it covers every fixture of the assembly.
/// </summary>
[SetUpFixture]
public sealed class KnownHooksGuard
{
    readonly Dictionary<string, (Func<object> Get, object Start)> hooks = new();

    [OneTimeSetUp]
    public void Remember()
    {
        void Watch(string name, Func<object> get) => hooks[name] = (get, get());
        Watch("MessageBoxData.CommonByKey", () => MessageBoxData.CommonByKey);
        Watch("MessageBoxTimer.Clock", () => MessageBoxTimer.Clock);
        Watch("MessageBoxQueue.Layer", () => MessageBoxQueue.Layer);
        Watch("UiSound.Requested", () => UiSound.Requested);
        Watch("UiSound.Player", () => UiSound.Player);
        Watch("UiHost.Tooltips", () => UiHost.Tooltips);
        Watch("UiHost.MouseCursor", () => UiHost.MouseCursor);
        Watch("GuideManager.Current", () => GuideManager.Current);
        Watch("ConfusionMove.Own", () => ConfusionMove.Own);
        Watch("ModalDialogController.ModalDialogId", () => ModalDialogController.ModalDialogId);
    }

    [OneTimeTearDown]
    public void TheHooksAreBack()
    {
        var left = new List<string>();
        foreach (var (name, (get, start)) in hooks)
            if (!Equals(get(), start)) left.Add(name);
        if (left.Count == 0) return;
        string why = "KnownHooksGuard: a test class left these shared hooks changed: " + string.Join(", ", left);
        using (var err = new StreamWriter(Console.OpenStandardError())) err.WriteLine(why);
        Environment.Exit(LeakExitCode);
    }

    /// <summary>The test host's exit code when a hook is left changed (any non-zero code fails the run).</summary>
    public const int LeakExitCode = 17;
}
