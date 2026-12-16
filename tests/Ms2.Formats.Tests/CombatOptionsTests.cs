using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// P8/P15 Combat options parsing, defaults, and ExperimentalOptionPage "Combat" section layout (single merged Combat
/// group header holding both boolean checkboxes and the cooldown-ready threshold choice, all defaulting to off/0).
/// </summary>
public class CombatOptionsTests
{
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
    public void ExperimentalPageGroupsCombatOptionsUnderOneCombatHeaderDefaultOff()
    {
        var store = new FakeStore();
        var page = new ExperimentalOptionPage(store);

        // Single "Combat" header containing both checkboxes and the cooldown-ready dropdown
        var headers = page.Rows.Where(r => r.Kind == OwnRowKind.Header).Select(r => r.Text).ToList();
        Assert.That(headers.Count(h => h == "Combat"), Is.EqualTo(1), "Combat checks and choices merge under one Combat header");

        int combatIdx = -1, nextHeaderIdx = page.Rows.Count;
        for (int i = 0; i < page.Rows.Count; i++)
        {
            if (page.Rows[i].Kind == OwnRowKind.Header && page.Rows[i].Text == "Combat") combatIdx = i;
            else if (combatIdx >= 0 && page.Rows[i].Kind == OwnRowKind.Header) { nextHeaderIdx = i; break; }
        }
        var combatControls = page.Rows.Skip(combatIdx + 1).Take(nextHeaderIdx - combatIdx - 1)
            .Where(r => r.Kind is OwnRowKind.Check or OwnRowKind.Choice)
            .Select(r => r.Name)
            .ToList();
        Assert.That(combatControls, Is.SupersetOf(new[]
        {
            "m_quickslotUnusableCues",
            "m_inactiveBarCooldowns",
            "m_cooldownReadyAlert",
        }));

        // All default to off / index 0
        Assert.That(page.Value(CombatOptions.QuickslotUnusableCuesKey), Is.False);
        Assert.That(page.Value(CombatOptions.InactiveBarCooldownsKey), Is.False);
        Assert.That(page.ChoiceValue(CombatOptions.CooldownReadyAlertKey), Is.EqualTo(0));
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
        Assert.That(overlay, Does.Contain("controller.SkillMinimize"));
        Assert.That(overlay, Does.Contain("controller.CommonMinimize"));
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
