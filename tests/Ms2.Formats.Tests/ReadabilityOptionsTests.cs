using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Combat readability options beyond the original client: extended DamageTextScaleStep (50..200, default 100),
/// InterfaceOptionPage slider range 50..200, ExperimentalOptionPage's Combat readability choice rows (fill, save,
/// cancel, reset, lock), and config parsing.
/// </summary>
public class ReadabilityOptionsTests
{
    sealed class ChoiceStore : IExperimentalStore
    {
        public Dictionary<string, bool> Bools = new();
        public Dictionary<string, int> Choices = new();
        public Dictionary<string, string> Locks = new();
        public List<string> SavedChoices = new();
        public bool Get(string key) => Bools.GetValueOrDefault(key);
        public string Lock(string key) => Locks.GetValueOrDefault(key);
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) Bools[k] = v;
        }
        public int GetChoice(string key) => Choices.GetValueOrDefault(key);
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { Choices[k] = v; SavedChoices.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void InterfaceOptionClampsDamageTextScaleUpTo200AndDefaultsTo100()
    {
        var def = new GameOption.Interface();
        Assert.That(def.DamageTextScaleStep, Is.EqualTo(100));

        var doc200 = new XDocument(new XElement("ms2", new XElement("interface", new XAttribute("DamageTextScaleStep", "200"))));
        var o200 = new GameOption.Interface();
        o200.Load(doc200, true);
        Assert.That(o200.DamageTextScaleStep, Is.EqualTo(200), "200% must not be clamped down to 150");

        var docOver = new XDocument(new XElement("ms2", new XElement("interface", new XAttribute("DamageTextScaleStep", "350"))));
        var oOver = new GameOption.Interface();
        oOver.Load(docOver, true);
        Assert.That(oOver.DamageTextScaleStep, Is.EqualTo(200));

        var docUnder = new XDocument(new XElement("ms2", new XElement("interface", new XAttribute("DamageTextScaleStep", "10"))));
        var oUnder = new GameOption.Interface();
        oUnder.Load(docUnder, true);
        Assert.That(oUnder.DamageTextScaleStep, Is.EqualTo(50));
    }

    [Test]
    public void InterfaceOptionPageExtendsDamageTextSliderRangeTo200()
    {
        var host = new GameOptionDialogTests.FakeHost();
        host.Options.InterfaceOption.DamageTextScaleStep = 200;
        var dialog = new GameOptionDialog(host);
        dialog.OnLoadComplete();
        dialog.Call("OnOpenTab", 2);   // Interface tab
        dialog.Call("OnTabInit", 2);
        Assert.That(host.T.Ranges["m_damageTextScaleStep"], Is.EqualTo((50f, 200f)));
        Assert.That(host.T.Values["m_damageTextScaleStep"], Is.EqualTo(200f));
    }

    [Test]
    public void DamageTextScaleParsingAndDropdownMappingRoundTrip()
    {
        Assert.That(ReadabilityOptions.ParseDamageTextScale(null, out var k0), Is.EqualTo(0));
        Assert.That(k0, Is.True);
        Assert.That(ReadabilityOptions.ParseDamageTextScale("default", out var k1), Is.EqualTo(0));
        Assert.That(k1, Is.True);
        Assert.That(ReadabilityOptions.ParseDamageTextScale("200%", out var k2), Is.EqualTo(200));
        Assert.That(k2, Is.True);
        Assert.That(ReadabilityOptions.ParseDamageTextScale("175", out var k3), Is.EqualTo(175));
        Assert.That(k3, Is.True);
        Assert.That(ReadabilityOptions.ParseDamageTextScale("250", out var k4), Is.EqualTo(200));
        Assert.That(k4, Is.True);
        Assert.That(ReadabilityOptions.ParseDamageTextScale("bogus", out var k5), Is.EqualTo(0));
        Assert.That(k5, Is.False);

        for (int i = 0; i < ReadabilityOptions.DamageTextScaleSteps.Length; i++)
        {
            int step = ReadabilityOptions.DamageTextScaleFromIndex(i);
            Assert.That(ReadabilityOptions.DamageTextScaleToIndex(step), Is.EqualTo(i));
        }
        Assert.That(ReadabilityOptions.DamageTextScaleName(0), Is.EqualTo("default"));
        Assert.That(ReadabilityOptions.DamageTextScaleName(200), Is.EqualTo("200"));
    }

    [Test]
    public void ExperimentalPageCombatReadabilityChoiceFillsSavesCancelsResetsAndLocks()
    {
        var store = new ChoiceStore { Choices = { ["damage_text_scale"] = 4 } };   // 200%
        var host = new GameOptionDialogTests.FakeHost { OwnTabIndex = 13 };
        var dialog = new GameOptionDialog(host);
        var page = new ExperimentalOptionPage(store);
        dialog.AddOwnPage(page);
        dialog.OnLoadComplete();

        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Header && r.Text == "Combat readability"), Is.True);
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_damageTextScale"), Is.True);

        var tab = host.T;
        dialog.Call("OnOpenTab", 13);
        dialog.Call("OnTabInit", 13);
        Assert.That(tab.Index["m_damageTextScale"], Is.EqualTo(4));
        Assert.That(tab.Enabled["m_damageTextScale"], Is.True);
        Assert.That(tab.Text["m_damageTextScaleNote"], Does.EndWith("Applies at once."));
        Assert.That(page.HasChanges(), Is.EqualTo(0));

        // Change and cancel
        tab.Index["m_damageTextScale"] = 2;
        dialog.Call("OnCloseTab");
        Assert.That(page.HasChanges(), Is.EqualTo(1));
        dialog.DropAllChanges();
        Assert.That(page.ChoiceValue("damage_text_scale"), Is.EqualTo(4));
        Assert.That(store.SavedChoices, Is.Empty);

        // Change and save
        dialog.Call("OnOpenTab", 13);
        tab.Index["m_damageTextScale"] = 3;
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "damage_text_scale=3" }));
        Assert.That(page.HasChanges(), Is.EqualTo(0));

        // Reset restores default (0)
        store.SavedChoices.Clear();
        dialog.ResetPages(1);
        Assert.That(page.ChoiceValue("damage_text_scale"), Is.EqualTo(0));
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "damage_text_scale=0" }));

        // Locked choice is greyed and never changed
        store.Locks["damage_text_scale"] = "Set by the environment (MS2_DAMAGE_TEXT_SCALE).";
        store.Choices["damage_text_scale"] = 4;
        dialog.OnLoadComplete();
        dialog.Call("OnOpenTab", 13);
        Assert.That(tab.Enabled["m_damageTextScale"], Is.False);
        Assert.That(tab.Text["m_damageTextScaleNote"], Is.EqualTo("Set by the environment (MS2_DAMAGE_TEXT_SCALE)."));
        tab.Index["m_damageTextScale"] = 1;
        dialog.Call("OnSave");
        Assert.That(page.ChoiceValue("damage_text_scale"), Is.EqualTo(4));
    }
}
