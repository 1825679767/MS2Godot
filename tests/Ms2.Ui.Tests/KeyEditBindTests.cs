using Ms2.Formats.Pack;
using Ms2.Ui;
using System.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The key table side of the options key edit (CKeyTable::FUN_14142b1c0 @0x14142b1c0, keytable.cpp:690-700): a key bound for an
/// action replaces the key that held it, an unbind (action 0) frees the slot, the table is dirty afterwards (sent on save), and a
/// pad shoulder key bound to a prefix-only action (0xc3501..3) takes the action's combo keys along (FUN_141430d30).
/// </summary>
[DataFixture]
public class KeyEditBindTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static KeyTable Table()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        Assert.That(keys.LoadDefaultKeys(KeyTable.DefaultKeyPath, false), Is.True);
        return keys;
    }

    [Test]
    [GameData]
    public void AnUnboundSlotRebindsToTheNewKeyAndDirtiesTheTable()
    {
        var keys = Table();
        var row = keys.GetSettingList(9)[0];
        int old = keys.FindKeyByActionAndPriority(row.Action, 0);
        Assert.That(old, Is.Not.Zero, "the default table binds the first movement row");
        Assert.That(keys.BindEdited(old, 0, 0, 0, -1), Is.True, "FUN_1412524d0: the slot is unbound first");
        Assert.That(keys.FindKeyByActionAndPriority(row.Action, 0), Is.Zero);
        int target = keys.SnapshotBindings().First(b => b.Code == 0 && KeyTable.IsKeyRebindable(b.Key) && b.Key != old).Key;   // a key of the table the defaults leave unbound
        Assert.That(keys.BindEdited(target, row.Type, row.Action, 0, old), Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(row.Action, 0), Is.EqualTo(target));
        Assert.That(keys.GetKeyAction(target), Is.EqualTo(row.Action));
        Assert.That(keys.IsDirty, Is.True);
    }

    [Test]
    [GameData]
    public void TheLookupsTheEditNeedsAnswerFromTheTable()
    {
        var keys = Table();
        Assert.That(keys.FindSettingParam(keys.GetSettingList(9)[0].Action), Is.Not.Null);
        Assert.That(keys.FindSettingParam(-1), Is.Null);
        Assert.That(KeyTable.IsShoulderKey(0x96) && KeyTable.IsShoulderKey(0x99), Is.True);
        Assert.That(KeyTable.IsShoulderKey(0x95) || KeyTable.IsShoulderKey(0x9a), Is.False);
        Assert.That(KeyTable.IsKeyRebindable(0x01), Is.False, "Escape stays the dialog's key");
    }

    // The shoulder combos (FUN_141430d30, keytable.cpp:2318-2448): a combo key is the shoulder key (first) with a d-pad or face
    // button (second), mode 0xf0; an action bound to it is one of the quick slots a prefix-only action (0xc3501, 0xc3502) stands for.
    const long Prefix1 = 0xc3501, Prefix2 = 0xc3502, Slot1 = 0x7a121, Slot2 = 0x7a122, Slot9 = 0x7a129;

    static int Combo(int shoulder, int second) => KeyTable.MakeCombineKey(shoulder, second, 0xf0);

    static void BindCombo(KeyTable keys, int combo, long action) =>
        Assert.That(keys.SetBinding(combo, 2, action, 0, 2), Is.True, $"combo {combo:x} takes action {action:x}");

    [Test]
    [GameData]
    public void RebindingAShoulderKeySwapsTheComboKeysOfTheTwoPrefixes()
    {
        var keys = Table();
        keys.ClearAllBindings();
        Assert.That(keys.SetBinding(0x96, 2, Prefix1, 0, 2), Is.True);
        Assert.That(keys.SetBinding(0x97, 2, Prefix2, 0, 2), Is.True);
        BindCombo(keys, Combo(0x96, 0x94), Slot1);
        BindCombo(keys, Combo(0x96, 0x92), Slot2);
        BindCombo(keys, Combo(0x97, 0x95), Slot9);

        Assert.That(keys.BindEdited(0x97, 2, Prefix1, 2, 0x96), Is.True);

        Assert.That(keys.GetKeyAction(0x97), Is.EqualTo(Prefix1), "the edited key takes the prefix action");
        Assert.That(keys.GetKeyAction(0x96), Is.EqualTo(Prefix2), "the key it leaves takes the one the edited key held");
        Assert.That(keys.FindKeyByActionAndPriority(Slot1, 2), Is.EqualTo(Combo(0x97, 0x94)), "the first prefix's combos follow it to the new key");
        Assert.That(keys.FindKeyByActionAndPriority(Slot2, 2), Is.EqualTo(Combo(0x97, 0x92)));
        Assert.That(keys.FindKeyByActionAndPriority(Slot9, 2), Is.EqualTo(Combo(0x96, 0x95)), "the second prefix's combos move the other way");
        Assert.That(keys.GetKeyAction(Combo(0x96, 0x94)), Is.Zero, "the old combo keys are cleared");
        Assert.That(keys.GetKeyAction(Combo(0x97, 0x95)), Is.Zero);
    }

    [Test]
    [GameData]
    public void RebindingToAShoulderKeyThatHeldNothingMovesTheCombosAndClearsTheOldOnes()
    {
        var keys = Table();
        keys.ClearAllBindings();
        Assert.That(keys.SetBinding(0x96, 2, Prefix1, 0, 2), Is.True);
        BindCombo(keys, Combo(0x96, 0x94), Slot1);
        BindCombo(keys, Combo(0x96, 0x93), Slot2);

        Assert.That(keys.BindEdited(0x98, 2, Prefix1, 2, 0x96), Is.True);

        Assert.That(keys.GetKeyAction(0x98), Is.EqualTo(Prefix1));
        Assert.That(keys.FindKeyByActionAndPriority(Slot1, 2), Is.EqualTo(Combo(0x98, 0x94)));
        Assert.That(keys.FindKeyByActionAndPriority(Slot2, 2), Is.EqualTo(Combo(0x98, 0x93)));
        Assert.That(keys.GetKeyAction(Combo(0x96, 0x94)), Is.Zero, "FUN_1414316e0: the combos of the key it leaves are cleared");
        Assert.That(keys.GetKeyAction(Combo(0x96, 0x93)), Is.Zero);
    }

    [Test]
    [GameData]
    public void AnActionThatIsNotAShoulderPrefixLeavesTheCombosAlone()
    {
        var keys = Table();
        keys.ClearAllBindings();
        Assert.That(keys.SetBinding(0x96, 2, Prefix1, 0, 2), Is.True);
        BindCombo(keys, Combo(0x96, 0x94), Slot1);

        Assert.That(keys.BindEdited(0x97, 2, Slot2, 2, 0x96), Is.True);

        Assert.That(keys.FindKeyByActionAndPriority(Slot1, 2), Is.EqualTo(Combo(0x96, 0x94)), "only a prefix-only action takes combos along");
        Assert.That(keys.GetKeyAction(0x96), Is.EqualTo(Prefix1));
    }
}
