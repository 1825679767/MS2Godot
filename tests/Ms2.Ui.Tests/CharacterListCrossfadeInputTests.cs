using System;
using System.IO;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The character list takes input as the select scene's crossfade starts: the client turns the dialog's input on at the end
/// of the scene's fade-in (UISceneLobbySelect::vfunc_58 -> UICharacterListDialog::FUN_1418f1fd0); ours does not hold it for
/// the 0.45 s crossfade, which only shows the new map under the list.
/// </summary>
public class CharacterListCrossfadeInputTests
{
    [Test]
    public void InputComesOnBeforeTheCrossfadeTween()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        var scene = File.ReadAllText(Path.Combine(dir!.FullName, "game", "ui", "CharacterListScene.cs"));
        int at = scene.IndexOf("async void StartAfterFirstFrame(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        int end = scene.IndexOf("\n    }", at, StringComparison.Ordinal);
        string body = scene[at..end];
        int input = body.IndexOf("controller.FadeInComplete()", StringComparison.Ordinal);
        int tween = body.IndexOf("CreateTween()", StringComparison.Ordinal);
        Assert.That(input, Is.GreaterThanOrEqualTo(0), "the list's input comes on in StartAfterFirstFrame");
        Assert.That(tween, Is.GreaterThan(input), "the input comes on before the crossfade starts, not after it");
        Assert.That(body, Does.Not.Contain("TweenCallback(Callable.From(() => controller?.FadeInComplete()))"),
            "no input wait on the crossfade's end");
    }
}
