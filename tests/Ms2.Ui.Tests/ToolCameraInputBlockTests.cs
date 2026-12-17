using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CameraMgr::FUN_140aea7f0 (@0x140aea7f0, camera.cpp:1912) checks CInputKeyHandler::FUN_14116d7a0(0xb) (inputkeyhandler.cpp:130):
/// bits 1 (loading screen), 2 (text field focus) and 8 (typing game, UITypingGameDialog::SetKeyModifier @0x140ee5fc0),
/// omitting bit 4 (instrument ensemble).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ToolCameraInputBlockTests
{
    bool prevCover, prevTyping;
    Func<bool> prevFocus, prevEnsemble;

    [SetUp]
    public void SetUp()
    {
        prevCover = FieldMoveCover.Up;
        prevTyping = InputBlock.TypingGame;
        prevFocus = InputBlock.TextFieldFocused;
        prevEnsemble = InputBlock.InstrumentEnsemble;
        FieldMoveCover.Lower();
        InputBlock.TypingGame = false;
        InputBlock.TextFieldFocused = () => false;
        InputBlock.InstrumentEnsemble = () => false;
    }

    [TearDown]
    public void TearDown()
    {
        if (prevCover) FieldMoveCover.Raise(); else FieldMoveCover.Lower();
        InputBlock.TypingGame = prevTyping;
        InputBlock.TextFieldFocused = prevFocus;
        InputBlock.InstrumentEnsemble = prevEnsemble;
    }

    [Test]
    public void TypingGameBlocksToolCameraInput()
    {
        Assert.That(InputBlock.ToolCameraBlocked, Is.False);
        InputBlock.TypingGame = true;
        Assert.That(InputBlock.ToolCameraBlocked, Is.True);
    }

    [Test]
    public void Mask0xBMatchesLoadingFocusTypingAndExcludesEnsemble()
    {
        FieldMoveCover.Raise();
        Assert.That(InputBlock.ToolCameraBlocked, Is.True);
        FieldMoveCover.Lower();

        InputBlock.TextFieldFocused = () => true;
        Assert.That(InputBlock.ToolCameraBlocked, Is.True);
        InputBlock.TextFieldFocused = () => false;

        InputBlock.InstrumentEnsemble = () => true;
        Assert.That(InputBlock.Active, Is.True);
        Assert.That(InputBlock.ToolCameraBlocked, Is.False);
    }

    [Test]
    public void FieldToolCameraUsesToolCameraBlocked()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string fieldCs = File.ReadAllText(Path.Combine(root, "game", "scripts", "Field.cs"));
        Assert.That(fieldCs, Does.Contain("InputBlock.ToolCameraBlocked"));
        Assert.That(fieldCs, Does.Not.Contain("the typing game is not ported"));
    }
}
