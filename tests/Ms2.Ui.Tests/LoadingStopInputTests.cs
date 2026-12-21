using System;
using System.IO;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field takes input when the loading screen stops, not after its fade: UILoadingProgress::StopProgress
/// (uiloadingprogress.cpp:115-122) turns the key handler's loading lock off (SetModifier1(0)) before it starts the movie's
/// 500 ms fade; StartProgress (:88) turned it on. The fading movie lets the mouse through to the field and the HUD.
/// </summary>
[NonParallelizable]   // FieldMoveCover is process-wide
public class LoadingStopInputTests
{
    [TearDown] public void Down() => FieldMoveCover.Lower();

    static LoadingProgressController Controller()
    {
        var c = new LoadingProgressController();
        _ = new UiHost(new Player(new Runtime(), new JsonObject { ["movie"] = "uiloadingprogress" }), c, new UiModel(null));
        return c;
    }

    [TestCase(1)]
    [TestCase(0)]
    public void InputComesBackAsTheFadeStarts(int useFadeOut)
    {
        var c = Controller();
        FieldMoveCover.Raise();   // the move started; the next field loads under the screen
        c.StartProgress(new LoadingProgressController.StartInfo());
        Assert.That(FieldMoveCover.TakesInput, Is.False, "no input while the loading screen is up");
        c.StopProgress(useFadeOut);
        Assert.That(FieldMoveCover.TakesInput, Is.True, "StopProgress: input comes back before the fade, not at OnFadeInComplete");
    }

    [Test]
    public void FadingMovieTakesNoMouseUntilTheNextStart()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        var movie = File.ReadAllText(Path.Combine(dir!.FullName, "game", "ui", "LoadingMovie.cs"));
        string fade = Block(movie, "async void StartFadeOutAfterFrame(");
        int off = fade.IndexOf("view.SetProcessUnhandledInput(false)", StringComparison.Ordinal);
        int stop = fade.IndexOf("Controller.StopProgress(1)", StringComparison.Ordinal);
        Assert.That(off, Is.GreaterThanOrEqualTo(0), "the fading movie stops taking the mouse");
        Assert.That(stop, Is.GreaterThan(off), "the mouse goes through before the fade starts");
        Assert.That(Block(movie, "public void Start("), Does.Contain("view.SetProcessUnhandledInput(true)"),
            "the next loading screen takes the mouse again");
    }

    static string Block(string text, string header)
    {
        int i = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"header not found: {header}");
        int open = text.IndexOf('{', i), depth = 0;
        for (int k = open; k < text.Length; k++)
        {
            if (text[k] == '{') depth++;
            else if (text[k] == '}' && --depth == 0) return text.Substring(open, k - open + 1);
        }
        return text[open..];
    }
}
