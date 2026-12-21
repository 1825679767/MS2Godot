using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Unit tests for <see cref="CombatNumberOptions"/> and its Experimental Combat option wiring:
/// boss HP formatting across 3/7/10/13-digit magnitudes, 0% / 0.1% / 99.9% / 100% percentage boundary clamping,
/// compact unit promotion, locale separators, and config parse/save round-tripping.
/// </summary>
public class CombatNumberOptionsTests
{
    [Test]
    public void UpperHpCompactFormatCoversAllMagnitudesAndPromotions()
    {
        // 3-digit & 4-6 digit: exact with thousands separators
        Assert.That(CombatNumberOptions.FormatUpperHp(800, 1000, BossHpFormat.CompactPercent), Is.EqualTo("800 (80.0%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(4500, 9000, BossHpFormat.CompactPercent), Is.EqualTo("4,500 (50.0%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(999_999, 1_000_000, BossHpFormat.CompactPercent), Is.EqualTo("999,999 (99.9%)"));

        // 7-9 digit (M): 2 decimals under 10M, 1 decimal at 10M+
        Assert.That(CombatNumberOptions.FormatUpperHp(1_250_000, 2_000_000, BossHpFormat.CompactPercent), Is.EqualTo("1.25M (62.5%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(142_800_000, 236_400_000, BossHpFormat.CompactPercent), Is.EqualTo("142.8M (60.4%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(9_996_000, 10_000_000, BossHpFormat.CompactPercent), Is.EqualTo("10.0M (99.9%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(999_960_000, 1_000_000_000, BossHpFormat.CompactPercent), Is.EqualTo("1.00B (99.9%)"));

        // 10-12 digit (B): Black Bean 12-digit HP
        Assert.That(CombatNumberOptions.FormatUpperHp(5_160_000_000, 10_000_000_000, BossHpFormat.CompactPercent), Is.EqualTo("5.16B (51.6%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(510_053_875_647, 510_564_440_087, BossHpFormat.CompactPercent), Is.EqualTo("510.1B (99.9%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(999_960_000_000, 1_000_000_000_000, BossHpFormat.CompactPercent), Is.EqualTo("1.00T (99.9%)"));

        // 13-digit (T): Blue Rook 13-digit HP
        Assert.That(CombatNumberOptions.FormatUpperHp(5_161_260_047_113, 5_161_260_047_113, BossHpFormat.CompactPercent), Is.EqualTo("5.16T (100%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(12_340_000_000_000, 20_000_000_000_000, BossHpFormat.CompactPercent), Is.EqualTo("12.3T (61.7%)"));
    }

    [Test]
    public void UpperHpCommasAndRawFormatsMatchSpec()
    {
        Assert.That(CombatNumberOptions.FormatUpperHp(510_053_875_647, 510_564_440_087, BossHpFormat.CommasPercent),
            Is.EqualTo("510,053,875,647 (99.9%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(5_161_260_047_113, 5_161_260_047_113, BossHpFormat.CommasPercent),
            Is.EqualTo("5,161,260,047,113 (100%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(510_053_875_647, 510_564_440_087, BossHpFormat.Raw),
            Is.EqualTo("510053875647"));
        Assert.That(CombatNumberOptions.FormatUpperHp(5_161_260_047_113, 5_161_260_047_113, BossHpFormat.Raw),
            Is.EqualTo("5161260047113"));
    }

    [Test]
    public void PercentageRoundingClampsLivingAndDamagedBoundaries()
    {
        // Dead / zero -> 0%
        Assert.That(CombatNumberOptions.FormatHpPercent(0, 1000), Is.EqualTo("0%"));
        Assert.That(CombatNumberOptions.FormatHpPercent(-5, 1000), Is.EqualTo("0%"));
        // Living boss with 1 HP left out of 510B must never round down to 0%
        Assert.That(CombatNumberOptions.FormatHpPercent(1, 510_053_875_647), Is.EqualTo("0.1%"));
        Assert.That(CombatNumberOptions.FormatHpPercent(1, 10_000), Is.EqualTo("0.1%"));
        // Damaged boss missing 1 HP out of 510B must never round up to 100%
        Assert.That(CombatNumberOptions.FormatHpPercent(510_053_875_646, 510_053_875_647), Is.EqualTo("99.9%"));
        Assert.That(CombatNumberOptions.FormatHpPercent(9_999, 10_000), Is.EqualTo("99.9%"));
        // Full / overfull -> 100%
        Assert.That(CombatNumberOptions.FormatHpPercent(510_053_875_647, 510_053_875_647), Is.EqualTo("100%"));
        Assert.That(CombatNumberOptions.FormatHpPercent(1200, 1000), Is.EqualTo("100%"));
        // Zero max or showPercent false omits percentage cleanly
        Assert.That(CombatNumberOptions.FormatUpperHp(142_800_000, 0, BossHpFormat.CompactPercent), Is.EqualTo("142.8M"));
        Assert.That(CombatNumberOptions.FormatUpperHp(142_800_000, 500_000_000, BossHpFormat.CompactPercent, showPercent: false), Is.EqualTo("142.8M"));
    }

    [Test]
    public void LocaleSeparatorsAreAppliedWhenProvided()
    {
        // German/Portuguese style: '.' thousands, ',' decimal
        Assert.That(CombatNumberOptions.FormatUpperHp(510_053_875_647, 510_564_440_087, BossHpFormat.CompactPercent, true, ".", ","),
            Is.EqualTo("510,1B (99,9%)"));
        Assert.That(CombatNumberOptions.FormatUpperHp(510_053_875_647, 510_564_440_087, BossHpFormat.CommasPercent, true, ".", ","),
            Is.EqualTo("510.053.875.647 (99,9%)"));
    }

    [Test]
    public void ParseAndIndexRoundTripsAllBossHpFormats()
    {
        foreach (BossHpFormat fmt in new[] { BossHpFormat.CompactPercent, BossHpFormat.CommasPercent, BossHpFormat.Raw })
        {
            string name = CombatNumberOptions.BossHpFormatName(fmt);
            Assert.That(CombatNumberOptions.ParseBossHpFormat(name, out bool known), Is.EqualTo(fmt));
            Assert.That(known, Is.True);
            Assert.That(CombatNumberOptions.BossHpFormatFromIndex((int)fmt), Is.EqualTo(fmt));
        }
        Assert.That(CombatNumberOptions.ParseBossHpFormat("", out bool emptyKnown), Is.EqualTo(BossHpFormat.CompactPercent));
        Assert.That(emptyKnown, Is.True);
        Assert.That(CombatNumberOptions.ParseBossHpFormat("bogus", out bool badKnown), Is.EqualTo(BossHpFormat.CompactPercent));
        Assert.That(badKnown, Is.False);
        Assert.That(CombatNumberOptions.BossHpFormatFromIndex(-1), Is.EqualTo(BossHpFormat.CompactPercent));
        Assert.That(CombatNumberOptions.BossHpFormatFromIndex(99), Is.EqualTo(BossHpFormat.CompactPercent));
    }

    sealed class FakeStore : IExperimentalStore
    {
        public readonly Dictionary<string, int> Choices = new();
        public readonly List<string> Saved = new();
        public bool Get(string key) => false;
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public int GetChoice(string key) => Choices.GetValueOrDefault(key);
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { Choices[k] = v; Saved.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void BattleAndCombatPagesSplitDamageTextAndBossHpFormat()
    {
        var store = new FakeStore();
        var slice = new OwnOptionSlice(OwnOptionTab.Battle, store);
        var combat = new OwnOptionSlice(OwnOptionTab.Combat, store);
        Assert.That(ExperimentalOptionPage.Options.Any(o => o.Key == "damage_number_spread"), Is.True);
        Assert.That(ExperimentalOptionPage.Choices.Any(c => c.Key == "boss_hp_format"), Is.True);
        Assert.That(ExperimentalOptionPage.Choices.Any(c => c.Key == "damage_number_format"), Is.True);
        Assert.That(GameOptionDialogTests.SectionRows(slice.Rows, OwnOptionTab.Battle, "Damage text")
            .Any(r => r.Name == "m_damageNumberSpread"), Is.True, "the Damage text section is on Battle");
        Assert.That(GameOptionDialogTests.SectionRows(combat.Rows, OwnOptionTab.Combat, "Combat")
            .Any(r => r.Name == "m_bossHpFormat"), Is.True, "the boss HP format is in the Combat section of the Combat page");
        Assert.That(slice.Rows.Concat(combat.Rows).Any(r => r.Kind == OwnRowKind.Header && r.Text is "Damage text" or "Combat"),
            Is.False, "neither section draws a group label");
        Assert.That(slice.Value("damage_number_spread"), Is.False, "spread defaults off");
        Assert.That(combat.ChoiceValue("boss_hp_format"), Is.EqualTo(0), "index 0 = Compact + % default-on");

        Assert.That(slice.ChoiceValue("damage_number_format"), Is.EqualTo(0), "index 0 = Original default");
    }

    [Test]
    public void DamageNumberFormatCharsCoversOriginalGroupedAndCompact()
    {
        static string Fmt(long v, DamageNumberFormat f)
        {
            System.Span<char> buf = stackalloc char[32];
            int n = CombatNumberOptions.FormatDamageChars(v, f, buf);
            return new string(buf[..n]);
        }

        Assert.That(Fmt(1_482_935, DamageNumberFormat.Original), Is.EqualTo("1482935"));
        Assert.That(Fmt(86, DamageNumberFormat.Grouped), Is.EqualTo("86"));
        Assert.That(Fmt(1_234, DamageNumberFormat.Grouped), Is.EqualTo("1,234"));
        Assert.That(Fmt(1_482_935, DamageNumberFormat.Grouped), Is.EqualTo("1,482,935"));
        Assert.That(Fmt(510_053_875_647, DamageNumberFormat.Grouped), Is.EqualTo("510,053,875,647"));

        Assert.That(Fmt(86, DamageNumberFormat.Compact), Is.EqualTo("86"));
        Assert.That(Fmt(9_999, DamageNumberFormat.Compact), Is.EqualTo("9999"));
        Assert.That(Fmt(14_820, DamageNumberFormat.Compact), Is.EqualTo("14.8K"));
        Assert.That(Fmt(450_000, DamageNumberFormat.Compact), Is.EqualTo("450K"));
        Assert.That(Fmt(999_600, DamageNumberFormat.Compact), Is.EqualTo("1.00M"));
        Assert.That(Fmt(1_482_935, DamageNumberFormat.Compact), Is.EqualTo("1.48M"));
        Assert.That(Fmt(14_829_350, DamageNumberFormat.Compact), Is.EqualTo("14.8M"));
        Assert.That(Fmt(450_000_000, DamageNumberFormat.Compact), Is.EqualTo("450M"));
        Assert.That(Fmt(999_600_000, DamageNumberFormat.Compact), Is.EqualTo("1.00B"));
        Assert.That(Fmt(510_053_875_647, DamageNumberFormat.Compact), Is.EqualTo("510B"));
        Assert.That(Fmt(5_161_260_047_113, DamageNumberFormat.Compact), Is.EqualTo("5.16T"));

        foreach (DamageNumberFormat f in new[] { DamageNumberFormat.Original, DamageNumberFormat.Grouped, DamageNumberFormat.Compact })
        {
            string name = CombatNumberOptions.DamageNumberFormatName(f);
            Assert.That(CombatNumberOptions.ParseDamageNumberFormat(name, out bool ok), Is.EqualTo(f));
            Assert.That(ok, Is.True);
            Assert.That(CombatNumberOptions.DamageNumberFormatFromIndex((int)f), Is.EqualTo(f));
        }
        Assert.That(CombatNumberOptions.ParseDamageNumberFormat("bad", out bool badOk), Is.EqualTo(DamageNumberFormat.Original));
        Assert.That(badOk, Is.False);
    }

    [Test]
    public void CompactHpMidpointRoundingIsExactWithoutFloatDrift()
    {
        // Binary float division under-rounds exact half-way values (e.g. 9_995_000 -> 9.9949999... -> "9.99M");
        // exact integer rounding must match WriteCompactDamageUnsigned across all unit boundaries.
        Assert.That(CombatNumberOptions.FormatCompactHp(9_994_999), Is.EqualTo("9.99M"));
        Assert.That(CombatNumberOptions.FormatCompactHp(9_995_000), Is.EqualTo("10.0M"));
        Assert.That(CombatNumberOptions.FormatCompactHp(9_995_000_000), Is.EqualTo("10.0B"));
        Assert.That(CombatNumberOptions.FormatCompactHp(1_255_000), Is.EqualTo("1.26M"));
        Assert.That(CombatNumberOptions.FormatCompactHp(999_950_000), Is.EqualTo("1.00B"));
        Assert.That(CombatNumberOptions.FormatCompactHp(999_950_000_000), Is.EqualTo("1.00T"));
        Assert.That(CombatNumberOptions.FormatCompactHp(long.MinValue), Is.EqualTo("-9223372.0T"));
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "could not find MS2Godot.sln above test output");
        return dir!.FullName;
    }

    static string ExtractMethodBlock(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), $"missing method signature: {signature}");
        int open = source.IndexOf('{', start);
        Assert.That(open, Is.GreaterThan(start), $"missing body brace for: {signature}");
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0) return source.Substring(start, i - start + 1);
            }
        }
        Assert.Fail($"unterminated block for: {signature}");
        return "";
    }

    [Test]
    public void HudSceneSubscribesCombatOptionsWithoutUnsubscribingInChat()
    {
        string hud = File.ReadAllText(Path.Combine(RepoRoot(), "game", "ui", "HudScene.cs"));
        string targetHpBar = ExtractMethodBlock(hud, "void TargetHpBar(Control ui)");
        string chat = ExtractMethodBlock(hud, "void Chat(Control ui)");
        string exitTree = ExtractMethodBlock(hud, "public override void _ExitTree()");

        Assert.That(targetHpBar, Does.Contain("Settings.CombatOptionsChanged += ApplyCombatOptions;"),
            "TargetHpBar must subscribe to live combat option updates");
        Assert.That(chat, Does.Not.Contain("CombatOptionsChanged"),
            "Chat() runs after TargetHpBar() in BuildHud() and must not unsubscribe CombatOptionsChanged");
        Assert.That(exitTree, Does.Contain("Settings.CombatOptionsChanged -= ApplyCombatOptions;"),
            "_ExitTree must unsubscribe CombatOptionsChanged");
    }

    [Test]
    public void SettingsCombatOptionsReuseExistingCfgTextHelper()
    {
        string settings = File.ReadAllText(Path.Combine(RepoRoot(), "game", "scripts", "Settings.cs"));
        Assert.That(settings, Does.Not.Contain("CfgSectionText"), "reuse existing CfgText instead of duplicating it");
        Assert.That(settings, Does.Contain("CfgText(\"combat\", \"boss_hp_format\")"));
        Assert.That(settings, Does.Contain("CfgText(\"combat\", \"damage_number_format\")"));
    }

    [Test]
    public void DamageTextRulesCitesInsertDamageInfoLine1023()
    {
        string rules = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ms2.Ui", "Hud", "DamageTextRules.cs"));
        Assert.That(rules, Does.Contain("uidamagetext.cpp:1023"));
        Assert.That(rules, Does.Not.Contain("uidamagetext.cpp:1049"));
    }
}
