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
}
