using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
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

    /// <summary>
    /// The key walk asks the open talk before the build palette (GitHub issue #165): every key the talk's vfunc_13 reads stays
    /// with the talk, every other palette key goes on. The talk's keys are read as NpcTalk.TalkKeyOf does (Esc, the cancel
    /// action, the fixed arrows, the move up and down actions) plus the next key (action 0x493e2); the palette's keys are
    /// FUN_140eee630's (Space 0x39, E, R, C, A, F, W, S, PgUp, PgDn, the digits).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void AnOpenTalkKeepsItsKeysFromTheBuildPalette(bool mouse)
    {
        var keys = Preset(mouse);
        TalkCinematicController.TalkKey? TalkKey(int id) =>
            id == KeyEsc || Pressed(keys, KeyTable.CancelAction, id) ? TalkCinematicController.TalkKey.End
            : id == KeyUp || Pressed(keys, KeyTable.MoveUpAction, id) ? TalkCinematicController.TalkKey.Up
            : id == KeyDown || Pressed(keys, KeyTable.MoveDownAction, id) ? TalkCinematicController.TalkKey.Down : null;
        bool Taken(bool open, int id) =>
            TalkCinematicController.TakesKeyBeforePalette(open, Pressed(keys, KeyTable.InteractAction, id), TalkKey(id));

        int[] paletteKeys = { 0x39, 0x12, 0x13, 0x2e, 0x1e, 0x21, 0x11, 0x1f, 0x7a, 0x7f, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        var taken = paletteKeys.Where(id => Taken(true, id)).ToArray();
        // the keyboard table binds the next key to Space, the mouse table to F (Space jumps) and focus up/down to W and S
        Assert.That(taken, Is.EquivalentTo(mouse ? new[] { 0x21, 0x11, 0x1f } : new[] { 0x39 }),
            "the talk keeps its next and focus keys, the palette gets the rest");
        Assert.That(paletteKeys.Where(id => Taken(false, id)), Is.Empty, "no talk: every key goes to the palette");
        Assert.That(Taken(true, KeyEsc), Is.True, "Esc ends the talk before it leaves the build mode");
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

    [Test]
    public void ARebindCancelKeyIsReadThroughTheTable()
    {
        const int KeyQ = 0x10;
        var keys = new KeyTable(new Dictionary<string, string> { [KeyQ.ToString()] = "q", [KeyTable.CancelAction.ToString()] = "cancel" });
        Assert.That(keys.SetBinding(KeyQ, 1, KeyTable.CancelAction, 0, 0), Is.True);
        Assert.That(Pressed(keys, KeyTable.CancelAction, KeyQ), Is.True, "the rebound cancel key went down");
        Assert.That(Pressed(keys, KeyTable.CancelAction, KeyEsc), Is.False, "Esc is no row of this table (IsEscapePressed reads it as the fixed key)");
    }

    [Test]
    [GameData]
    public void ThePadTalkKeysAreTheDpadAndTheXboxSticksRows()
    {
        var keys = Preset(mouse: false);
        Assert.That(keys.LoadDefaultPadKeys(1), Is.True);   // the xbox table: left stick up 165 = 200001, down 166 = 200002
        Assert.That(TalkCinematicController.PadKeyOf(0x92, keys), Is.EqualTo(TalkCinematicController.TalkKey.Up), "d-pad up");
        Assert.That(TalkCinematicController.PadKeyOf(0x93, keys), Is.EqualTo(TalkCinematicController.TalkKey.Down), "d-pad down");
        Assert.That(TalkCinematicController.PadKeyOf(0xa5, keys), Is.EqualTo(TalkCinematicController.TalkKey.Up), "left stick up (the table's 200001)");
        Assert.That(TalkCinematicController.PadKeyOf(0xa6, keys), Is.EqualTo(TalkCinematicController.TalkKey.Down), "left stick down (the table's 200002)");
        Assert.That(TalkCinematicController.PadKeyOf(156, keys), Is.Null, "a pad key bound to another action");
        Assert.That(TalkCinematicController.PadKeyOf(157, keys), Is.Null, "the cancel key ends the talk through the Escape route, not here");
        Assert.That(TalkCinematicController.PadKeyOf(0x92, null), Is.EqualTo(TalkCinematicController.TalkKey.Up), "the d-pad is fixed, with no table");
        Assert.That(TalkCinematicController.PadKeyOf(0xa5, null), Is.Null);
    }

    /// <summary>The changeCameraAngle action (0x493f6, UISceneGame::vfunc_13 uiscenegame.cpp:1455-1458) is a row of the options input page 13
    /// (keySetting.xml) with no key in any default preset: a player can bind it, and nothing else does.</summary>
    [Test]
    [GameData]
    public void TheChangeCameraAngleActionIsABindableRowWithoutADefaultKey()
    {
        const long ChangeCameraAngle = 0x493f6;
        packs ??= TestData.Packs(DataSets.Dir());
        foreach (var path in new[] { KeyTable.DefaultKeyPath, KeyTable.DefaultMouseControlKeyPath, KeyTable.DefaultPsKeyPath, KeyTable.DefaultXboxKeyPath })
        {
            var keys = new KeyTable(packs, "en");
            Assert.That(keys.LoadDefaultKeys(path, false), Is.True, path);
            Assert.That(keys.KeysOfAction(ChangeCameraAngle), Is.Empty, path);
            Assert.That(keys.KeysOfAction(0x493ed), Is.Not.Empty, "the same preset binds the install action: the lookup works");
        }
        var table = new KeyTable(packs, "en");
        Assert.That(table.GetSettingList(13).Select(r => r.Action), Does.Contain(ChangeCameraAngle));
    }

    /// <summary>InitKeys (keytable.cpp:622) makes a key for every id the key name table names: the mouse ids 0xca..0xcf are keys
    /// a player can bind (the options key edit polls them, ms2inputservice.cpp:415-423), 0xc8 and 0xc9 are not.</summary>
    [Test]
    [GameData]
    public void TheMiddleSideAndExtraMouseButtonsAreNamedKeys()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        for (int id = 0xca; id <= 0xcf; id++) Assert.That(keys.GetKeyName(id), Is.Not.Empty, $"0x{id:x}");
        Assert.That(keys.GetKeyName(0xc8), Is.Empty);
        Assert.That(keys.GetKeyName(0xc9), Is.Empty);
    }
}
