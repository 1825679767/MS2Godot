using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Combat feel &amp; readability options stored under [combat] in user://settings.cfg and exposed in the Combat group
/// on the Experimental options page. All options default to today's original client look.
/// </summary>
public class CombatOptionsTests
{
    sealed class Store : IExperimentalStore
    {
        public Dictionary<string, bool> Bools = new();
        public Dictionary<string, int> Choices = new();
        public Dictionary<string, string> Locks = new();
        public List<string> SavedBools = new();
        public List<string> SavedChoices = new();
        public bool Get(string key) => Bools.GetValueOrDefault(key);
        public string Lock(string key) => Locks.GetValueOrDefault(key);
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) { Bools[k] = v; SavedBools.Add($"{k}={v}"); }
        }
        public int GetChoice(string key) => Choices.GetValueOrDefault(key);
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { Choices[k] = v; SavedChoices.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void LowHpUrgencyParsesRoundTripsAndExposesCombatGroupRow()
    {
        Assert.That(CombatOptions.ParseLowHpUrgency(null, out var k0), Is.EqualTo(CombatOptions.LowHpUrgencyMode.Off));
        Assert.That(k0, Is.True);
        Assert.That(CombatOptions.ParseLowHpUrgency("pulse", out var k1), Is.EqualTo(CombatOptions.LowHpUrgencyMode.Pulse));
        Assert.That(k1, Is.True);
        Assert.That(CombatOptions.ParseLowHpUrgency("pulse_audio", out var k2), Is.EqualTo(CombatOptions.LowHpUrgencyMode.PulseAudio));
        Assert.That(k2, Is.True);
        Assert.That(CombatOptions.ParseLowHpUrgency("bogus", out var k3), Is.EqualTo(CombatOptions.LowHpUrgencyMode.Off));
        Assert.That(k3, Is.False);

        for (int i = 0; i < CombatOptions.LowHpUrgencyLabels.Length; i++)
        {
            var mode = CombatOptions.LowHpUrgencyFromIndex(i);
            Assert.That((int)mode, Is.EqualTo(i));
            Assert.That(CombatOptions.ParseLowHpUrgency(CombatOptions.LowHpUrgencyName(mode), out var ok), Is.EqualTo(mode));
            Assert.That(ok, Is.True);
        }

        var store = new Store { Choices = { ["low_hp_urgency"] = 2 } };
        var host = new GameOptionDialogTests.FakeHost { OwnTabIndex = 13 };
        var dialog = new GameOptionDialog(host);
        var page = new ExperimentalOptionPage(store);
        dialog.AddOwnPage(page);
        dialog.OnLoadComplete();

        Assert.That(page.Rows.Count(r => r.Kind == OwnRowKind.Header && r.Text == "Combat"), Is.EqualTo(1));
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_lowHpUrgency"), Is.True);

        dialog.Call("OnOpenTab", 13);
        dialog.Call("OnTabInit", 13);
        Assert.That(host.T.Index["m_lowHpUrgency"], Is.EqualTo(2));
        host.T.Index["m_lowHpUrgency"] = 1;
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "low_hp_urgency=1" }));

        dialog.ResetPages(1);
        Assert.That(page.ChoiceValue("low_hp_urgency"), Is.EqualTo(0), "reset returns to Off (original look)");
    }

    [Test]
    public void BuffExpiringPulseAndBossDebuffFilterShareOneCombatGroupAndRoundTrip()
    {
        Assert.That(CombatOptions.ParseBossDebuffFilter(null, out var k0), Is.EqualTo(CombatOptions.BossDebuffFilterMode.Default));
        Assert.That(k0, Is.True);
        Assert.That(CombatOptions.ParseBossDebuffFilter("all", out var k1), Is.EqualTo(CombatOptions.BossDebuffFilterMode.All));
        Assert.That(k1, Is.True);
        Assert.That(CombatOptions.ParseBossDebuffFilter("mine", out var k2), Is.EqualTo(CombatOptions.BossDebuffFilterMode.MineOnly));
        Assert.That(k2, Is.True);
        Assert.That(CombatOptions.ParseBossDebuffFilter("raid", out var k3), Is.EqualTo(CombatOptions.BossDebuffFilterMode.MineAndRaid));
        Assert.That(k3, Is.True);
        Assert.That(CombatOptions.ParseBossDebuffFilter("bogus", out var k4), Is.EqualTo(CombatOptions.BossDebuffFilterMode.Default));
        Assert.That(k4, Is.False);

        for (int i = 0; i < CombatOptions.BossDebuffFilterLabels.Length; i++)
        {
            var mode = CombatOptions.BossDebuffFilterFromIndex(i);
            Assert.That((int)mode, Is.EqualTo(i));
            Assert.That(CombatOptions.ParseBossDebuffFilter(CombatOptions.BossDebuffFilterName(mode), out var ok), Is.EqualTo(mode));
            Assert.That(ok, Is.True);
        }

        var store = new Store { Bools = { ["buff_expiring_pulse"] = true }, Choices = { ["boss_debuff_filter"] = 3 } };
        var host = new GameOptionDialogTests.FakeHost { OwnTabIndex = 13 };
        var dialog = new GameOptionDialog(host);
        var page = new ExperimentalOptionPage(store);
        dialog.AddOwnPage(page);
        dialog.OnLoadComplete();

        // Check boxes and dropdowns in the Combat group merge under ONE "Combat" header
        Assert.That(page.Rows.Count(r => r.Kind == OwnRowKind.Header && r.Text == "Combat"), Is.EqualTo(1));
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Check && r.Name == "m_buffExpiringPulse"), Is.True);
        Assert.That(page.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_bossDebuffFilter"), Is.True);

        dialog.Call("OnOpenTab", 13);
        dialog.Call("OnTabInit", 13);
        Assert.That(host.T.Selected["m_buffExpiringPulse"], Is.True);
        Assert.That(host.T.Index["m_bossDebuffFilter"], Is.EqualTo(3));

        host.T.Selected["m_buffExpiringPulse"] = false;
        host.T.Index["m_bossDebuffFilter"] = 2;
        dialog.Call("OnSave");
        Assert.That(store.SavedBools, Is.EqualTo(new[] { "buff_expiring_pulse=False" }));
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "boss_debuff_filter=2" }));

        dialog.ResetPages(1);
        Assert.That(page.Value("buff_expiring_pulse"), Is.False);
        Assert.That(page.ChoiceValue("boss_debuff_filter"), Is.EqualTo(0));
    }
}
