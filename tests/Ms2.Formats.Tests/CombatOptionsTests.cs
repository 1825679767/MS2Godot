using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Combat feel, readability &amp; quality-of-life options stored under [combat] in user://settings.cfg and exposed in the
/// Combat group on the Experimental options page. All options default to today's original client look.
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

    sealed class FakeStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Choices = new();
        public readonly List<string> Saved = new();

        public bool Get(string key) => Bools.GetValueOrDefault(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var (k, v) in values) { Bools[k] = v; Saved.Add($"{k}={v}"); }
        }
        public int GetChoice(string key) => Choices.GetValueOrDefault(key);
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { Choices[k] = v; Saved.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void ParseCooldownReadySecondsHandlesPresetsClampsAndRejectsUnknown()
    {
        Assert.That(CombatOptions.ParseCooldownReadySeconds(null, out bool k0), Is.EqualTo(0));
        Assert.That(k0, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("off", out bool k1), Is.EqualTo(0));
        Assert.That(k1, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("0", out bool k2), Is.EqualTo(0));
        Assert.That(k2, Is.True);

        Assert.That(CombatOptions.ParseCooldownReadySeconds("5s", out bool k3), Is.EqualTo(5));
        Assert.That(k3, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("8s+", out bool k4), Is.EqualTo(8));
        Assert.That(k4, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("15", out bool k5), Is.EqualTo(15));
        Assert.That(k5, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("30sec", out bool k6), Is.EqualTo(30));
        Assert.That(k6, Is.True);

        // Clamped to 5..30
        Assert.That(CombatOptions.ParseCooldownReadySeconds("2s", out bool kLow), Is.EqualTo(5));
        Assert.That(kLow, Is.True);
        Assert.That(CombatOptions.ParseCooldownReadySeconds("90s", out bool kHigh), Is.EqualTo(30));
        Assert.That(kHigh, Is.True);

        // Unknown text falls back to 0 with known == false
        Assert.That(CombatOptions.ParseCooldownReadySeconds("fast", out bool kBad), Is.EqualTo(0));
        Assert.That(kBad, Is.False);
    }

    [Test]
    public void CooldownReadyPresetIndicesAndNamesRoundTrip()
    {
        for (int i = 0; i < CombatOptions.CooldownReadySteps.Length; i++)
        {
            int sec = CombatOptions.CooldownReadyFromIndex(i);
            Assert.That(CombatOptions.CooldownReadyToIndex(sec), Is.EqualTo(i));
            string name = CombatOptions.CooldownReadyName(sec);
            Assert.That(CombatOptions.ParseCooldownReadySeconds(name, out bool ok), Is.EqualTo(sec));
            Assert.That(ok, Is.True);
        }
        Assert.That(CombatOptions.CooldownReadyName(0), Is.EqualTo("off"));
        Assert.That(CombatOptions.CooldownReadyFromIndex(-1), Is.EqualTo(0));
        Assert.That(CombatOptions.CooldownReadyFromIndex(99), Is.EqualTo(0));
        // Non-preset value snaps to nearest preset (10s -> 8s index 2)
        Assert.That(CombatOptions.CooldownReadyToIndex(10), Is.EqualTo(2));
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
        dialog.AddOwnPages(store);
        dialog.OnLoadComplete();
        var battle = dialog.ExtrasOf(OwnOptionTab.Combat);

        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Header && r.Text == "Combat"), Is.False, "no group label");
        Assert.That(GameOptionDialogTests.SectionRows(battle.Rows, OwnOptionTab.Combat, "Combat")
            .Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_lowHpUrgency"), Is.True);

        GameOptionDialogTests.Show(dialog, OwnOptionTab.Combat);
        Assert.That(host.T.Index["m_lowHpUrgency"], Is.EqualTo(2));
        host.T.Index["m_lowHpUrgency"] = 1;
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "low_hp_urgency=1" }));

        dialog.ResetPages(1);
        Assert.That(battle.ChoiceValue("low_hp_urgency"), Is.EqualTo(0), "reset returns to Off (original look)");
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
        dialog.AddOwnPages(store);
        dialog.OnLoadComplete();
        var battle = dialog.ExtrasOf(OwnOptionTab.Combat);

        // Check boxes and dropdowns of the Combat group share one section (no group label): the checks first
        var combat = GameOptionDialogTests.SectionRows(battle.Rows, OwnOptionTab.Combat, "Combat");
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Header && r.Text == "Combat"), Is.False);
        int check = combat.FindIndex(r => r.Kind == OwnRowKind.Check && r.Name == "m_buffExpiringPulse");
        int choice = combat.FindIndex(r => r.Kind == OwnRowKind.Choice && r.Name == "m_bossDebuffFilter");
        Assert.That(check, Is.GreaterThanOrEqualTo(0));
        Assert.That(choice, Is.GreaterThan(check), "check boxes before dropdowns");

        GameOptionDialogTests.Show(dialog, OwnOptionTab.Combat);
        Assert.That(host.T.Selected["m_buffExpiringPulse"], Is.True);
        Assert.That(host.T.Index["m_bossDebuffFilter"], Is.EqualTo(3));

        host.T.Selected["m_buffExpiringPulse"] = false;
        host.T.Index["m_bossDebuffFilter"] = 2;
        dialog.Call("OnSave");
        Assert.That(store.SavedBools, Is.EqualTo(new[] { "buff_expiring_pulse=False" }));
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "boss_debuff_filter=2" }));

        dialog.ResetPages(1);
        Assert.That(battle.Value("buff_expiring_pulse"), Is.False);
        Assert.That(battle.ChoiceValue("boss_debuff_filter"), Is.EqualTo(0));
    }

    [Test]
    public void CombatPageGroupsCombatOptionsInOneSectionDefaultOff()
    {
        var store = new FakeStore();
        var slice = new OwnOptionSlice(OwnOptionTab.Combat, store);

        // One Combat section (no group label) holding both check boxes and the cooldown-ready dropdown, with no line
        // inside its check run
        Assert.That(slice.Rows.Any(r => r.Kind == OwnRowKind.Header && r.Text == "Combat"), Is.False);
        var combatControls = GameOptionDialogTests.SectionRows(slice.Rows, OwnOptionTab.Combat, "Combat")
            .Where(r => r.Kind is OwnRowKind.Check or OwnRowKind.Choice)
            .Select(r => r.Name)
            .ToList();
        Assert.That(combatControls, Is.SupersetOf(new[]
        {
            "m_quickslotUnusableCues",
            "m_inactiveBarCooldowns",
            "m_cooldownReadyAlert",
        }));
        var rows = slice.Rows.ToList();
        int a = rows.FindIndex(r => r.Name == "m_quickslotUnusableCues"), b = rows.FindIndex(r => r.Name == "m_inactiveBarCooldowns");
        Assert.That(rows.Skip(Math.Min(a, b)).Take(Math.Abs(b - a)).Any(r => r.Kind == OwnRowKind.Line), Is.False,
            "one check run");

        // All default to off / index 0
        Assert.That(slice.Value(CombatOptions.QuickslotUnusableCuesKey), Is.False);
        Assert.That(slice.Value(CombatOptions.InactiveBarCooldownsKey), Is.False);
        Assert.That(slice.ChoiceValue(CombatOptions.CooldownReadyAlertKey), Is.EqualTo(0));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }

    [Test]
    public void QuickSlotFeedbackOverlayAttachesToPlayerInfoMovieAsNode2D()
    {
        string game = GameDir();
        string overlay = File.ReadAllText(Path.Combine(game, "ui", "QuickSlotFeedbackOverlay.cs"));
        string hud = File.ReadAllText(Path.Combine(game, "ui", "HudScene.cs"));

        Assert.That(overlay, Does.Contain("class QuickSlotFeedbackOverlay : Node2D"),
            "overlay must inherit Node2D so it can sit inside playerInfoMovie under CommonDepth.BuiltinDialog");
        Assert.That(hud, Does.Contain("playerInfoMovie.AddChild(quickSlotFeedbackOverlay)"),
            "overlay must be parented to playerInfoMovie so higher-layer dialogs draw above it");
        Assert.That(hud, Does.Not.Contain("ui.AddChild(quickSlotFeedbackOverlay)"));
    }

    [Test]
    public void QuickSlotFeedbackOverlayTracksBarMinimizeAndSlotVisibility()
    {
        string overlay = File.ReadAllText(Path.Combine(GameDir(), "ui", "QuickSlotFeedbackOverlay.cs"));
        Assert.That(overlay, Does.Contain("controller.SkillRowFolded"));
        Assert.That(overlay, Does.Contain("controller.CommonRowFolded"));
        Assert.That(overlay, Does.Contain("controller.VisibleSlotMask()"));
    }

    [Test]
    public void HudSceneRefreshSlotWorldTracksSlotWorldStampOwnDeadAndTeardown()
    {
        string game = GameDir();
        string hud = File.ReadAllText(Path.Combine(game, "ui", "HudScene.cs"));
        string teardown = File.ReadAllText(Path.Combine(game, "ui", "HudScene.Teardown.cs"));

        Assert.That(hud, Does.Contain("SlotWorldStamp slotRefreshStamp;"));
        Assert.That(hud, Does.Contain("slotRefreshStamp.Take("));
        Assert.That(hud, Does.Contain("SkillCast.OwnDead(slotRefreshWorld,"));
        Assert.That(hud, Does.Contain("SkillCast.OwnDead(world,"));
        Assert.That(teardown, Does.Contain("slotRefreshWorld = null;"));
        Assert.That(teardown, Does.Contain("slotRefreshStamp.Clear();"));
    }

    [Test]
    public void SettingsReadsCombatCooldownReadyAlertWithHasSectionKeyAndCombatSectionLog()
    {
        string settings = File.ReadAllText(Path.Combine(GameDir(), "scripts", "Settings.cs"));
        Assert.That(settings, Does.Contain("CfgSectionValue(\"combat\", Ms2.Formats.Options.CombatOptions.CooldownReadyAlertKey)"),
            "cooldown_ready_alert must stop at res://local.cfg via HasSectionKey and accept bare integers via ToString()");
        Assert.That(settings, Does.Contain("Unknown(\"combat\", Ms2.Formats.Options.CombatOptions.CooldownReadyAlertKey"),
            "unknown [combat] values must log [combat], not [render]");
    }

    [Test]
    public void ReadyAlertLayoutPreventsHorizontalCaptionOverlap()
    {
        string overlay = File.ReadAllText(Path.Combine(GameDir(), "ui", "QuickSlotFeedbackOverlay.cs"));
        var stepM = System.Text.RegularExpressions.Regex.Match(overlay, @"ReadyAlertStepX\s*=\s*([0-9.]+)f");
        var widthM = System.Text.RegularExpressions.Regex.Match(overlay, @"ReadyAlertLabelWidth\s*=\s*([0-9.]+)f");
        Assert.That(stepM.Success && widthM.Success, Is.True, "define ReadyAlertStepX and ReadyAlertLabelWidth constants");
        float stepX = float.Parse(stepM.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        float labelW = float.Parse(widthM.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(stepX, Is.GreaterThanOrEqualTo(labelW + 4f),
            "adjacent cooldown-ready alert captions must not overlap horizontally");
    }
}
