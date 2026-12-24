using System;
using System.IO;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Structural guards for lobby / character select / create transitions (CSceneStateMulti, scenestatemulti.cpp):
/// <list type="bullet">
/// <item><c>SelectPosePlayer._Ready</c> evaluates <c>Bore</c> immediately via <c>anim.Seek(0, true)</c> (matching
/// <c>LobbyFieldScene.ShowPreview</c>) so the preview never renders frame 1 in bind/A-pose.</item>
/// <item><c>GameFlow.Go</c> captures the outgoing 3D scene into <c>CharacterListScene.EnterFrom</c> and
/// <c>CharacterCreateScene.EnterFrom</c> on <c>Game -&gt; Lobby</c>, <c>Create -&gt; Lobby</c>, and
/// <c>Lobby -&gt; Create</c> so transitions crossfade cleanly instead of hard-cutting with missing UI.</item>
/// </list>
/// </summary>
public class LobbyTransitionSiteTests
{
    static string GameDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return Path.Combine(dir!.FullName, "game");
    }

    static string Block(string text, string header)
    {
        int i = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"header not found: {header}");
        int open = text.IndexOf('{', i);
        Assert.That(open, Is.GreaterThanOrEqualTo(0));
        int depth = 0;
        for (int k = open; k < text.Length; k++)
        {
            if (text[k] == '{') depth++;
            else if (text[k] == '}' && --depth == 0) return text[i..(k + 1)];
        }
        Assert.Fail($"unclosed block: {header}");
        return "";
    }

    [Test]
    public void SelectPosePlayerEvaluatesPoseImmediatelyOnReady()
    {
        var src = File.ReadAllText(Path.Combine(GameDir(), "ui", "SelectPose.cs"));
        var ready = Block(src, "public override void _Ready()");
        int play = ready.IndexOf("anim.Play(Bore);", StringComparison.Ordinal);
        int seek = ready.IndexOf("anim.Seek(0, true);", StringComparison.Ordinal);
        Assert.That(play, Is.GreaterThan(0), "SelectPosePlayer._Ready must start Bore");
        Assert.That(seek, Is.GreaterThan(play), "SelectPosePlayer._Ready must call anim.Seek(0, true) after Play(Bore) to avoid a first-frame A-pose");
    }

    /// <summary>An effect of the pose waits its start delay; another character picked or the scene left meanwhile frees the player, and
    /// IsInsideTree() on a freed node throws out of the async void.</summary>
    [Test]
    public void SelectPoseEffectAsksWhetherItIsStillThereAfterItsDelay()
    {
        var spawn = Block(File.ReadAllText(Path.Combine(GameDir(), "ui", "SelectPose.cs")), "async void Spawn(");
        int wait = spawn.IndexOf("await ", StringComparison.Ordinal);
        int valid = spawn.IndexOf("IsInstanceValid(this)", StringComparison.Ordinal);
        int tree = spawn.IndexOf("IsInsideTree()", StringComparison.Ordinal);
        Assert.That(wait, Is.GreaterThan(0));
        Assert.That(valid, Is.GreaterThan(wait), "Spawn must test IsInstanceValid(this) after the start delay");
        Assert.That(tree, Is.GreaterThan(valid), "and before it asks the node anything");
    }

    [Test]
    public void LobbyAndCreateTransitionsCaptureCrossfadeFrames()
    {
        var flow = File.ReadAllText(Path.Combine(GameDir(), "flow", "GameFlow.cs"));
        var go = Block(flow, "public void Go(State next)");
        Assert.That(go, Does.Contain("int gen = ++transitionGen;"), "GameFlow.Go must bump transitionGen to guard async scene captures");
        Assert.That(go, Does.Contain("EnterLobbyFromScene("), "Game -> Lobby and Create -> Lobby must capture a crossfade frame");
        Assert.That(go, Does.Contain("EnterCreateFromScene("), "Lobby -> Create must capture a crossfade frame");

        var enterFromLogin = Block(flow, "async void EnterLobbyFrom(");
        Assert.That(enterFromLogin, Does.Contain("gen != transitionGen"), "EnterLobbyFrom must check transitionGen after await");
        var enterLobby = Block(flow, "async void EnterLobbyFromScene(");
        Assert.That(enterLobby, Does.Contain("Ui.CharacterListScene.EnterFrom = tex;").And.Contain("CaptureField(this)").And.Contain("gen != transitionGen"));
        var enterCreate = Block(flow, "async void EnterCreateFromScene(");
        Assert.That(enterCreate, Does.Contain("CharacterCreateScene.EnterFrom =").And.Contain("CaptureField(this)").And.Contain("gen != transitionGen"));

        var create = File.ReadAllText(Path.Combine(GameDir(), "ui", "create", "CharacterCreateScene.cs"));
        Assert.That(create, Does.Contain("public static ImageTexture EnterFrom;"));
        Assert.That(Block(create, "protected override void OnFieldBuilt("), Does.Contain("AddCrossfade(EnterFrom)"));
        Assert.That(Block(create, "async void SwitchTo("), Does.Contain("CaptureField(this)").And.Contain("EnterFrom ="));
    }
}
