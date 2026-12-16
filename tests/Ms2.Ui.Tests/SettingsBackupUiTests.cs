using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class SettingsBackupUiTests
{
    [Test]
    [GameData]
    public void KeyTableExportsAndRestoresBothKeyboardAndGamepadBindings()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        keys.LoadDefaultPadKeys(1);

        // Customize a keyboard key, a gamepad key, and a gamepad shoulder+button combine key.
        int kbKey = 0x21; // F
        int padKey = 0x9b;
        int padCombo = KeyTable.MakeCombineKey(0x96, 0x9b, 0xf0);
        Assert.That(keys.TryGetBinding(kbKey, out _), Is.True);
        Assert.That(keys.TryGetBinding(padKey, out _), Is.True);
        Assert.That(keys.TryGetBinding(padCombo, out _), Is.True);

        Assert.That(keys.ApplyImportedBindings(new[]
        {
            new KeyBindEntry(kbKey, 1, KeyTable.FirstQuickSlotAction + 3, 0, 1),
            new KeyBindEntry(padKey, 1, KeyTable.FirstQuickSlotAction + 4, 0, 2),
            new KeyBindEntry(padCombo, 1, KeyTable.FirstQuickSlotAction + 5, 0, 2),
        }, sendToServer: false), Is.EqualTo(3));

        var exported = keys.ExportBindings();
        string dir = Path.Combine(Path.GetTempPath(), "ms2-kb-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            string zip = Path.Combine(dir, "keys.zip");
            SettingsArchive.Export(zip, new SettingsExportOptions(null, null, null, Keybinds: exported));

            var restored = new KeyTable(packs, "en");
            restored.ClearAllBindings();
            Assert.That(restored.TryGetBinding(kbKey, out var clearedKb) && clearedKb.Code == 0, Is.True);
            Assert.That(restored.TryGetBinding(padCombo, out var clearedPad) && clearedPad.Code == 0, Is.True);

            var imp = SettingsArchive.Import(zip, new SettingsImportOptions(
                null, null, null, Path.Combine(dir, "backups")));
            int sentCalls = 0;
            restored.KeysSentToServer += _ => sentCalls++;
            int applied = restored.ApplyImportedBindings(imp.ImportedKeybinds, sendToServer: true);

            Assert.That(applied, Is.GreaterThan(100));
            Assert.That(sentCalls, Is.EqualTo(1));
            Assert.That(restored.TryGetBinding(kbKey, out var kbAfter), Is.True);
            Assert.That(kbAfter.Code, Is.EqualTo(KeyTable.FirstQuickSlotAction + 3));
            Assert.That(restored.TryGetBinding(padKey, out var padAfter), Is.True);
            Assert.That(padAfter.Code, Is.EqualTo(KeyTable.FirstQuickSlotAction + 4));
            Assert.That(restored.TryGetBinding(padCombo, out var comboAfter), Is.True);
            Assert.That(comboAfter.Code, Is.EqualTo(KeyTable.FirstQuickSlotAction + 5));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
