using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The modifier + wheel keys (<see cref="WheelKeys"/>): six ids in the unnamed gap between the pad keys and the mouse
/// buttons, inside the single key range a key table stores, bindable and sent like any other key.</summary>
[TestFixture]
public class WheelKeysTests
{
    [Test]
    public void TheIdsSitInTheUnnamedGapAKeyTableStores()
    {
        Assert.That(WheelKeys.Count, Is.EqualTo(6));
        for (int id = WheelKeys.FirstId; id < WheelKeys.EndId; id++)
        {
            Assert.That(id, Is.InRange(1, 0xcf), "a single key id the key table saves");
            Assert.That(KeyTable.IsGamepadKey(id), Is.False, $"0x{id:x} is no pad key");
            Assert.That(MouseKeys.IsMouseButtonKey(id), Is.False, $"0x{id:x} is no mouse button");
            Assert.That(KeyTable.IsKeyRebindable(id), Is.True);
            Assert.That(WheelKeys.IsModifierKey(id), Is.False);
        }
        Assert.That(Enumerable.Range(WheelKeys.FirstId, WheelKeys.Count).Select(WheelKeys.Name).Distinct().Count(), Is.EqualTo(6));
        Assert.That(WheelKeys.Name(WheelKeys.EndId), Is.Null);
    }

    [TestCase(true, true, false, false, 0xb3)]
    [TestCase(false, true, false, false, 0xb4)]
    [TestCase(true, false, true, false, 0xb5)]
    [TestCase(false, false, true, false, 0xb6)]
    [TestCase(true, false, false, true, 0xb7)]
    [TestCase(false, false, false, true, 0xb8)]
    [TestCase(true, false, false, false, 0)]
    [TestCase(false, true, true, false, 0)]
    [TestCase(true, true, true, true, 0)]
    public void ANotchIsAKeyUnderExactlyOneModifier(bool up, bool ctrl, bool shift, bool alt, int want) =>
        Assert.That(WheelKeys.IdOfNotch(up, ctrl, shift, alt), Is.EqualTo(want));

    [TestCase(0x1d, true)]
    [TestCase(0x6b, true)]
    [TestCase(0x2a, true)]
    [TestCase(0x36, true)]
    [TestCase(0x38, true)]
    [TestCase(0x76, true)]
    [TestCase(0x82, false)]
    [TestCase(0x20, false)]
    public void TheModifiersAreCtrlShiftAndAltOfEitherSide(int id, bool want) =>
        Assert.That(WheelKeys.IsModifierKey(id), Is.EqualTo(want));

    [Test]
    public void ATableNamesBindsAndSendsAWheelKey()
    {
        var keys = new KeyTable(new Dictionary<string, string> { ["500001"] = "Quickslot 1", ["29"] = "Ctrl" });
        Assert.That(keys.GetKeyName(0xb3), Is.EqualTo("Ctrl+Wheel Up"));
        Assert.That(keys.GetKeyName(0xb8), Is.EqualTo("Alt+Wheel Down"));
        var sent = new List<KeyBinding>();
        keys.KeyBindingChanged += b => sent.Add(b);
        Assert.That(keys.SetKeyBindingAndSync(0xb4, 1, KeyTable.FirstQuickSlotAction, 0, 0), Is.True, "the wheel key takes a binding");
        Assert.That(keys.GetKeyAction(0xb4), Is.EqualTo(KeyTable.FirstQuickSlotAction));
        Assert.That(keys.KeysOfAction(KeyTable.FirstQuickSlotAction), Does.Contain(0xb4));
        Assert.That(sent.Select(b => b.Key), Is.EqualTo(new[] { 0xb4 }), "sent alone: a wheel key has no pair key");
        Assert.That(keys.GetKeyAction(0x1d), Is.Zero, "the modifier itself stays unbound");
    }

    [Test]
    public void AQuickSlotLabelsAWheelKeyShort()
    {
        var keys = new KeyTable(new Dictionary<string, string> { ["500001"] = "Quickslot 1", ["17"] = "W", ["201"] = "Page Up" });
        var labels = Enumerable.Range(WheelKeys.FirstId, WheelKeys.Count).Select(keys.GetSlotKeyLabel).ToList();
        Assert.That(labels, Is.EqualTo(new[] { "C+WhUp", "C+WhDn", "S+WhUp", "S+WhDn", "A+WhUp", "A+WhDn" }));
        Assert.That(labels.Select(l => l.Length), Has.All.LessThanOrEqualTo("Page Up".Length), "fits the slot label like the longest key name");
        Assert.That(keys.GetSlotKeyLabel(17), Is.EqualTo(keys.GetKeyName(17)), "any other key keeps its name");
        Assert.That(keys.GetKeyName(0xb6), Is.EqualTo("Shift+Wheel Down"), "the key list keeps the full name");
        Assert.That(keys.GetSlotKeyLabel(0), Is.EqualTo(""));
    }
}
