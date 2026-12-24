using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// While a lost connection is taken up again (<see cref="InputBlock.ConnectionHeld"/>) no key, click or box answer may start a
/// request: it would be dropped. Everything works again the moment the hook reads false, with nothing to reset.
/// </summary>
[DataFixture]
[NonParallelizable]
public sealed class ConnectionHoldTests
{
    static readonly Dictionary<string, Func<bool>> Gates = new()
    {
        ["held input"] = () => InputBlock.Active,
        ["tool camera"] = () => InputBlock.ToolCameraBlocked,
        ["own keys"] = () => InputBlock.OwnKeysBlocked,
        ["guide keys"] = () => InputBlock.GuideKeysBlocked,
        ["mount keys"] = () => InputBlock.RideeKeysBlocked,
        ["clicked key"] = () => InputBlock.ClickedKeyBlocked,
        ["clicked move"] = () => InputBlock.ClickedMoveBlocked,
        ["interact key"] = () => !InputBlock.InteractKeyRuns(SubSceneId.Field, false, 0),
        ["action keys"] = () => !InputBlock.ActionKeys,
        ["scene"] = () => InputBlock.SceneHeld,
    };

    Func<bool> prevHeld, prevFocus, prevEnsemble, prevDead, prevStunned, prevRidee, prevGuide, prevRiding, prevCube, prevPhoto, prevCamera;
    Func<uint> prevFlags;
    bool prevCover, prevTyping, held;
    MessageBoxController prevLayer;

    [SetUp]
    public void SetUp()
    {
        (prevHeld, prevFocus, prevEnsemble, prevDead) = (InputBlock.ConnectionHeld, InputBlock.TextFieldFocused, InputBlock.InstrumentEnsemble, InputBlock.OwnDead);
        (prevStunned, prevRidee, prevGuide, prevRiding) = (InputBlock.OwnStunned, InputBlock.RideeStunned, InputBlock.GuideStunned, InputBlock.OwnRiding);
        (prevCube, prevPhoto, prevCamera, prevFlags) = (InputBlock.OwnCubeMode1, InputBlock.PhotoMode, InputBlock.OwnCameraAllowsMove, InputBlock.OwnStateFlags);
        (prevCover, prevTyping, prevLayer) = (FieldMoveCover.Up, InputBlock.TypingGame, MessageBoxQueue.Layer);
        FieldMoveCover.Lower();
        KeyInput.ReleaseAll();
        InputBlock.TypingGame = held = false;
        InputBlock.TextFieldFocused = InputBlock.InstrumentEnsemble = InputBlock.OwnDead = InputBlock.OwnStunned = () => false;
        InputBlock.RideeStunned = InputBlock.GuideStunned = InputBlock.OwnRiding = InputBlock.OwnCubeMode1 = InputBlock.PhotoMode = () => false;
        InputBlock.OwnCameraAllowsMove = () => true;
        InputBlock.OwnStateFlags = () => 0;
        InputBlock.ConnectionHeld = () => held;
    }

    [TearDown]
    public void TearDown()
    {
        if (prevCover) FieldMoveCover.Raise(); else FieldMoveCover.Lower();
        (InputBlock.ConnectionHeld, InputBlock.TextFieldFocused, InputBlock.InstrumentEnsemble, InputBlock.OwnDead) = (prevHeld, prevFocus, prevEnsemble, prevDead);
        (InputBlock.OwnStunned, InputBlock.RideeStunned, InputBlock.GuideStunned, InputBlock.OwnRiding) = (prevStunned, prevRidee, prevGuide, prevRiding);
        (InputBlock.OwnCubeMode1, InputBlock.PhotoMode, InputBlock.OwnCameraAllowsMove, InputBlock.OwnStateFlags) = (prevCube, prevPhoto, prevCamera, prevFlags);
        (InputBlock.TypingGame, MessageBoxQueue.Layer) = (prevTyping, prevLayer);
        KeyInput.ReleaseAll();
    }

    /// <summary>Ours: a scene that is about to be replaced (<see cref="InputBlock.SceneLeaving"/>, a scene change that waits for a
    /// language's tables) takes no input, as under a held connection.</summary>
    [Test]
    public void ASceneThatIsLeavingTakesNoInput()
    {
        var prev = InputBlock.SceneLeaving;
        try
        {
            foreach (var (name, shut) in Gates) Assert.That(shut(), Is.False, name + " before");
            InputBlock.SceneLeaving = () => true;
            foreach (var (name, shut) in Gates) Assert.That(shut(), Is.True, name + " leaving");
        }
        finally { InputBlock.SceneLeaving = prev; }
        foreach (var (name, shut) in Gates) Assert.That(shut(), Is.False, name + " after");
    }

    [Test]
    public void EveryInputGateShutsWhileTheConnectionIsHeldAndOpensAfter()
    {
        foreach (var (name, shut) in Gates) Assert.That(shut(), Is.False, name + " before");
        held = true;
        foreach (var (name, shut) in Gates) Assert.That(shut(), Is.True, name + " held");
        InputBlock.OwnRiding = () => true;
        Assert.That(InputBlock.ClickedMoveBlocked, Is.True, "clicked move of a mount, held");
        InputBlock.OwnRiding = () => false;
        held = false;
        foreach (var (name, shut) in Gates) Assert.That(shut(), Is.False, name + " after");
    }

    [Test]
    public void TheHoldDoesNotRaiseTheFieldMoveCover()
    {
        held = true;
        Assert.That(FieldMoveCover.Up, Is.False, "the cover closes the field's windows, a resume keeps them");
    }

    [Test]
    [GameData]
    public void ABoxTakesNoAnswerWhileHeldAndTheWindowCloseBoxStillDoes()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var c = new MessageBoxController { PlaySound = _ => { } };
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        (p.StageW, p.StageH) = (1280, 720);
        var host = new UiHost(p, c, new UiModel(GameTables.Shared(packs, packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en")));
        Assert.That(host.Load(), Is.True);
        held = true;
        Assert.That(c.HeldByConnection, Is.False, "no box");
        Assert.That(c.ShowMessage(new MessageBoxData(1) { Msg = "?" }), Is.EqualTo(1));
        Assert.That(c.HeldByConnection, Is.True, "held");
        held = false;
        Assert.That(c.HeldByConnection, Is.False, "connected again");
        held = true;
        Assert.That(c.ShowMessage(new MessageBoxData(1) { Msg = "?", Extra = MessageBoxController.GameExitTag }), Is.EqualTo(1));
        Assert.That(c.HeldByConnection, Is.False, "the window's close box replaces the question and answers during a hold");
    }
}
