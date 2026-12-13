using Ms2.Formats.Pack;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CKeyTable::IsActionKeyPressed @0x14142c4b0 (keytable.cpp:1079-1090): a key bound to the action went down this frame
/// (WasKeyPressedGated), the edge twin of IsActionKeyDown. The talk window's up and down focus (actions 0x30d41, 0x30d42) and its
/// cancel (0x49409) read it (UITalkCinematic::vfunc_13 @0x141b1a3b0, uitalkcinematic.cpp:243-270, IsEscapePressed @0x14116d840).
/// </summary>
[DataFixture]
public class ActionKeyPressedTests
{
    const int KeyUp = 0x79, KeyDown = 0x7e, KeyW = 0x11, KeyS = 0x1f, KeyEsc = 0x01;

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static KeyTable Preset(bool mouse)
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        Assert.That(keys.LoadDefaultKeys(mouse ? KeyTable.DefaultMouseControlKeyPath : KeyTable.DefaultKeyPath, false), Is.True);
        return keys;
    }

    static bool Pressed(KeyTable keys, long action, int id) => keys.IsActionKeyPressed(action, k => k == id);

    [Test]
    [GameData]
    public void TheMousePresetBindsFocusUpAndDownToWAndS()
    {
        var keys = Preset(mouse: true);
        Assert.That(Pressed(keys, KeyTable.MoveUpAction, KeyW), Is.True, "W went down: focus up");
        Assert.That(Pressed(keys, KeyTable.MoveDownAction, KeyS), Is.True, "S went down: focus down");
        Assert.That(Pressed(keys, KeyTable.MoveUpAction, KeyUp), Is.False, "the arrows are unbound in the mouse table (the talk window reads them as fixed keys)");
        Assert.That(Pressed(keys, KeyTable.MoveDownAction, KeyDown), Is.False);
    }

    [Test]
    [GameData]
    public void TheKeyboardPresetBindsFocusUpAndDownToTheArrows()
    {
        var keys = Preset(mouse: false);
        Assert.That(Pressed(keys, KeyTable.MoveUpAction, KeyUp), Is.True);
        Assert.That(Pressed(keys, KeyTable.MoveDownAction, KeyDown), Is.True);
        Assert.That(Pressed(keys, KeyTable.MoveUpAction, KeyW), Is.False, "W is a skill key in the keyboard table");
        Assert.That(Pressed(keys, KeyTable.MoveDownAction, KeyS), Is.False);
    }

    [Test]
    [GameData]
    public void TheMouseTablesCancelActionIsEsc()
    {
        var keys = Preset(mouse: true);   // action 300041: Esc (key code 1) in the mouse table (the keyboard table is read by the scene check)
        Assert.That(Pressed(keys, KeyTable.CancelAction, KeyEsc), Is.True);
        Assert.That(Pressed(keys, KeyTable.CancelAction, KeyW), Is.False);
    }

    [Test]
    public void AHeldKeyIsNotAPressAndNoActionGivesNothing()
    {
        var keys = new KeyTable(new Dictionary<string, string> { [KeyW.ToString()] = "w", [KeyTable.MoveUpAction.ToString()] = "up" });
        Assert.That(keys.SetBinding(KeyW, 1, KeyTable.MoveUpAction, 0, 0), Is.True);
        Assert.That(keys.IsActionKeyDown(KeyTable.MoveUpAction, k => k == KeyW), Is.True);
        Assert.That(keys.IsActionKeyPressed(KeyTable.MoveUpAction, _ => false), Is.False, "held but not pressed this frame");
        Assert.That(keys.IsActionKeyPressed(KeyTable.MoveUpAction, k => k == KeyW), Is.True);
        Assert.That(keys.IsActionKeyPressed(0, _ => true), Is.False, "action 0 is no binding");
        Assert.That(keys.IsActionKeyPressed(KeyTable.MoveDownAction, _ => true), Is.False, "no key bound to the action");
    }
}
