using System;
using System.IO;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Ours: a language chosen in the session waits for its tables. The player can leave the screen meanwhile, so every way into another
/// scene puts the waiting language to use first, and the screens that build themselves again do so only when nothing is lost by it.
/// </summary>
public class LanguageWaitSiteTests
{
    static string Source(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return File.ReadAllText(Path.Combine(dir!.FullName, "game", Path.Combine(path)));
    }

    static string Block(string text, string header)
    {
        int i = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"header not found: {header}");
        int depth = 0;
        for (int k = text.IndexOf('{', i); k < text.Length; k++)
        {
            if (text[k] == '{') depth++;
            else if (text[k] == '}' && --depth == 0) return text[i..(k + 1)];
        }
        Assert.Fail($"unclosed block: {header}");
        return "";
    }

    static void InOrder(string where, string text, params string[] parts)
    {
        int at = -1;
        foreach (var part in parts)
        {
            int next = text.IndexOf(part, at + 1, StringComparison.Ordinal);
            Assert.That(next, Is.GreaterThan(at), $"{where}: '{part}' is missing or comes too early");
            at = next;
        }
    }

    [Test]
    public void EveryWayIntoAnotherScenePutsTheWaitingLanguageToUseFirst()
    {
        var flow = Source("flow", "GameFlow.cs");
        InOrder("Change", Block(flow, "async void Change(string path)"), "await LanguageReady(", "ChangeSceneToFile(");
        InOrder("EnterCreate", Block(flow, "async void EnterCreate(int"), "await LanguageReady(", "CharacterCreateScene.Enter(");
        InOrder("EnterCreateFromScene", Block(flow, "async void EnterCreateFromScene("), "await LanguageReady(", "CharacterCreateScene.Enter(");
        // the HUD is built once per session: the loading screen stays until the language is in use
        InOrder("the field's load", Block(flow, "public override void _Process("), "PendingLanguageTables()", "LanguageTablesLine.ShowWhile(", "return;",
            "ApplyPendingLanguage()", "ChangeSceneToFile(GameScene)");
        Assert.That(Block(flow, "case State.Create:"), Does.Not.Contain("CharacterCreateScene.Enter("), "Go enters creation through the methods that wait");
    }

    [Test]
    public void TheWaitShowsTheLineAndEndsWhenAnotherSceneIsAskedFor()
    {
        var wait = Block(Source("flow", "GameFlow.cs"), "async Task<bool> LanguageReady(");
        InOrder("LanguageReady", wait, "PendingLanguageTables()", "ApplyPendingLanguage()", "LanguageTablesLine.ShowWhile(", "leavingGen = gen;", "await tables;", "gen != transitionGen");
    }

    [Test]
    public void AScreenIsBuiltAgainOnlyWhenNothingIsLostByIt()
    {
        InOrder("SwitchWhenBuilt", Block(Source("ui", "GameOptionHost.cs"), "async void SwitchWhenBuilt("),
            "PendingLanguageTables()", "LanguageTablesLine.ShowWhile(", "await tables;", "continue;", "LanguageReloadHeld: false", "ApplyPendingLanguage()", "ReloadForLanguage");
        var held = Source("ui", "ILanguageScene.cs");
        Assert.That(held, Does.Contain("Busy").And.Contain("IsNoPageChanged()").And.Contain("MessageBoxQueue.Current()"));
        var login = Source("ui", "LoginScene.cs");
        Assert.That(login, Does.Contain("LanguageReloadHeld => Controller.Connecting || ServerListOpen || ILanguageScene.Held(options)"));
        Assert.That(Source("ui", "CharacterListScene.cs"), Does.Contain("LanguageReloadHeld => controller?.Occupied == true || ILanguageScene.Held(options)"));
        InOrder("the login screen's rebuild", Block(login, "public void ReloadForLanguage()"), "Controller.Typed()", "SceneChanged += DropCarried", "ReloadCurrentScene()");
        InOrder("the login dialog", Block(login, "void OpenLoginDialog()"), "Controller.Kept = kept;", "kept = null;");
    }

    /// <summary>What was typed at login, the password with it, lives until the rebuilt dialog has it: the scene takes it off the static
    /// first, any other scene drops it, and the scene's own copy goes with the scene.</summary>
    [Test]
    public void TheTypedLoginGoesWithItsScreen()
    {
        var login = Source("ui", "LoginScene.cs");
        InOrder("_Ready", Block(login, "public override void _Ready()"), "(kept, typed) = (typed, null);");
        Assert.That(Block(login, "static void DropCarried()"), Does.Contain("(typed, ticketTried) = (null, false);"));
        Assert.That(Block(login, "public override void _ExitTree()"), Does.Contain("kept = Controller.Kept = null;"));
    }

    /// <summary>The old screen takes no input while the change waits: a second start, a deletion or a character picked there would go to
    /// a screen that is about to be replaced.</summary>
    [Test]
    public void AScreenThatIsLeftTakesNoInput()
    {
        Assert.That(Source("flow", "GameFlow.cs"), Does.Contain("InputBlock.SceneLeaving = "));
        Assert.That(Block(Source("ui", "As3View.cs"), "bool SceneInputSuppressed()"), Does.Contain("InputBlock.SceneLeaving()"));
        foreach (var file in new[] { Source("scripts", "movement", "MouseMove.cs"), Source("scripts", "world", "FieldContents.cs"), Source("net", "LiveSession.CubeLift.cs"), Source("ui", "HudScene.Pad.cs") })
            Assert.That(file, Does.Contain("InputBlock.RequestsHeld").And.Not.Contain("InputBlock.ConnectionHeld()"), "a click, key or button of the field asks both");
        InOrder("the list's rebuild", Block(Source("ui", "CharacterListScene.cs"), "void CrossfadeReload(bool hold)"), "GameFlow.Transition", "GameFlow.Transition", "Reload()");
    }

    /// <summary>The line is read at every text size: it grows with the player's, takes more lines in a narrow window and stays under
    /// the banners at the top. The pictures and the boxes themselves: the option check's --eo-lang-goes-on.</summary>
    [Test]
    public void TheLineFollowsTheTextSizeAndTheBanners()
    {
        var line = Source("ui", "LanguageTablesLine.cs");
        InOrder("Fit", Block(line, "void Fit("), "Settings.TextSize", "AutowrapMode.WordSmart", "Place();");
        Assert.That(Block(line, "void Place()"), Does.Contain("FirstRunScaleBanner.Bottom").And.Contain("UpdateNoticeBanner.Bottom"));
        Assert.That(Block(line, "public override void _Process("), Does.Contain("FitsNow()"));
    }

    /// <summary>A game scene started without the setup step, or after a setup whose tables failed: the tables are built once per
    /// data folder, under the loading screen or before the scene's first reader, so no window parses one on the main thread later.</summary>
    [Test]
    public void AStartWithoutTheSetupStepBuildsTheTablesBeforeTheirFirstReader()
    {
        InOrder("the field's load", Source("scripts", "Field.cs"), "DataCache.BuildTablesOnce(packs);", "FieldData.FindById(", "GameTables.Shared(");
        InOrder("the game scene", Source("ui", "HudScene.cs"), "DataCache.BuildTablesOnce(assets.Packs);", "xblockFieldId = XblockFieldId();");
        InOrder("the start through the login", Block(Source("flow", "GameFlow.cs"), "public override void _Process(double delta)"),
            "GameOptions.ApplyPendingLanguage();", "DataCache.TablesOnce(PackSet.Shared(data)) is { IsCompleted: false }) return;", "ChangeSceneToFile(GameScene)");
        var cache = Source("scripts", "DataCache.cs");
        InOrder("BuildTablesOnce", Block(cache, "static void BuildTablesOnce(PackSet packs, QuestConfig quests)"), "tablesTried == packs.DataDir", "BuildTables(", "tablesTried = packs.DataDir;");
        InOrder("the setup's build", Block(cache, "static List<string> Build(PackSet packs, QuestConfig quests, System.Action<string, double> progress, bool again)"),
            "BuildTables(", "tablesTried = packs.DataDir;");
    }
}
