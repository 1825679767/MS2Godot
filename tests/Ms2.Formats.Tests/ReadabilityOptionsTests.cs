using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Combat readability options beyond the original client: retail-compatible GameOption.xml clamp (50..150) paired with
/// the Experimental >150% override (up to 200%, disabling the Interface slider when active), colour-blind preset parsing,
/// hostility-based enemy danger classification (excluding Friendly &gt; 0 NPCs that share OwnerKind 5), and User vs Monster
/// damage grade classification.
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
    public void InterfaceOptionClampsDamageTextScaleToRetail150OnLoadAndSave()
    {
        var def = new GameOption.Interface();
        Assert.That(def.DamageTextScaleStep, Is.EqualTo(100));

        // GameOption.xml stays strictly retail-valid (50..150); >150% lives solely in user://settings.cfg
        var doc200 = new XDocument(new XElement("ms2", new XElement("interface", new XAttribute("DamageTextScaleStep", "200"))));
        var o200 = new GameOption.Interface();
        o200.Load(doc200, true);
        Assert.That(o200.DamageTextScaleStep, Is.EqualTo(150), "GameOption.xml Load must keep retail 150% ceiling");

        o200.DamageTextScaleStep = 200;
        var saved = new XDocument(new XElement("ms2"));
        o200.Save(saved);
        Assert.That((string)saved.Root!.Element("interface")!.Attribute("DamageTextScaleStep"), Is.EqualTo("150"),
            "GameOption.xml Save must never write retail-incompatible >150 values");

        var docUnder = new XDocument(new XElement("ms2", new XElement("interface", new XAttribute("DamageTextScaleStep", "10"))));
        var oUnder = new GameOption.Interface();
        oUnder.Load(docUnder, true);
        Assert.That(oUnder.DamageTextScaleStep, Is.EqualTo(50));
    }

    [Test]
    public void InterfaceOptionPageDisablesDamageTextSliderWhenExperimentalOverrideActive()
    {
        var host = new GameOptionDialogTests.FakeHost();
        host.Options.InterfaceOption.DamageTextScaleStep = 120;
        var dialog = new GameOptionDialog(host);
        dialog.OnLoadComplete();

        // Default (no Experimental override): Interface slider stays enabled and retail-ranged (no SetRange override)
        dialog.Call("OnOpenTab", 2);   // Interface tab
        dialog.Call("OnTabInit", 2);
        Assert.That(host.T.Ranges.ContainsKey("m_damageTextScaleStep"), Is.False, "retail SWF slider range 50..150 is untouched");
        Assert.That(host.T.Enabled["m_damageTextScaleStep"], Is.True);
        Assert.That(host.T.Values["m_damageTextScaleStep"], Is.EqualTo(120f));

        // With Experimental override active: Interface slider is disabled so there is one active source of truth
        host.DamageTextScaleOverridden = true;
        dialog.Call("OnOpenTab", 2);
        dialog.Call("OnTabInit", 2);
        Assert.That(host.T.Enabled["m_damageTextScaleStep"], Is.False);
        host.T.Values["m_damageTextScaleStep"] = 80f;
        dialog.Call("OnSave");
        Assert.That(host.Options.InterfaceOption.DamageTextScaleStep, Is.EqualTo(120), "disabled slider must not overwrite stored retail scale");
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
        dialog.AddOwnPages(store);
        dialog.OnLoadComplete();
        var battle = dialog.ExtrasOf(OwnOptionTab.Battle);

        Assert.That(GameOptionDialogTests.SectionRows(battle.Rows, OwnOptionTab.Battle, "Damage text")
            .Any(r => r.Name == "m_damageTextScale"), Is.True, "in the Damage text section");
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_damageTextScale"), Is.True);

        var tab = host.T;
        dialog.Call("OnOpenTab", 4);
        dialog.Call("OnTabInit", 4);
        Assert.That(tab.Index["m_damageTextScale"], Is.EqualTo(4));
        Assert.That(tab.Enabled["m_damageTextScale"], Is.True);
        Assert.That(tab.Text.GetValueOrDefault("m_damageTextScaleNote"), Is.Null.Or.Empty, "a free row has no note");
        Assert.That(battle.Rows.First(r => r.Name == "m_damageTextScale").Tip, Is.EqualTo(OptionTooltips.Of("damage_text_scale")).And.Not.Null);
        Assert.That(battle.HasChanges(), Is.EqualTo(0));

        // Change and cancel
        tab.Index["m_damageTextScale"] = 2;
        dialog.Call("OnCloseTab");
        Assert.That(battle.HasChanges(), Is.EqualTo(1));
        dialog.DropAllChanges();
        Assert.That(battle.ChoiceValue("damage_text_scale"), Is.EqualTo(4));
        Assert.That(store.SavedChoices, Is.Empty);

        // Change and save
        dialog.Call("OnOpenTab", 4);
        tab.Index["m_damageTextScale"] = 3;
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "damage_text_scale=3" }));
        Assert.That(battle.HasChanges(), Is.EqualTo(0));

        // Reset restores default (0)
        store.SavedChoices.Clear();
        dialog.ResetPages(1);
        Assert.That(battle.ChoiceValue("damage_text_scale"), Is.EqualTo(0));
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "damage_text_scale=0" }));

        // Locked choice is greyed and never changed
        store.Locks["damage_text_scale"] = "Set by the environment (MS2_DAMAGE_TEXT_SCALE).";
        store.Choices["damage_text_scale"] = 4;
        dialog.OnLoadComplete();
        dialog.Call("OnOpenTab", 4);
        Assert.That(tab.Enabled["m_damageTextScale"], Is.False);
        Assert.That(tab.Text["m_damageTextScaleNote"], Is.EqualTo("Set by the environment (MS2_DAMAGE_TEXT_SCALE)."));
        tab.Index["m_damageTextScale"] = 1;
        dialog.Call("OnSave");
        Assert.That(battle.ChoiceValue("damage_text_scale"), Is.EqualTo(4));
    }

    [Test]
    public void ColourBlindPresetsParseRoundTripAndExposeExperimentalChoice()
    {
        Assert.That(ReadabilityOptions.ParseColourBlind(null, out var k0), Is.EqualTo(ReadabilityOptions.ColourBlindMode.Off));
        Assert.That(k0, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("protanopia", out var k1), Is.EqualTo(ReadabilityOptions.ColourBlindMode.Protanopia));
        Assert.That(k1, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("deuteranopia", out var k2), Is.EqualTo(ReadabilityOptions.ColourBlindMode.Deuteranopia));
        Assert.That(k2, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("tritanopia", out var k3), Is.EqualTo(ReadabilityOptions.ColourBlindMode.Tritanopia));
        Assert.That(k3, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("high_contrast", out var k4), Is.EqualTo(ReadabilityOptions.ColourBlindMode.HighContrast));
        Assert.That(k4, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("High Contrast", out var k5), Is.EqualTo(ReadabilityOptions.ColourBlindMode.HighContrast));
        Assert.That(k5, Is.True);
        Assert.That(ReadabilityOptions.ParseColourBlind("unknown", out var k6), Is.EqualTo(ReadabilityOptions.ColourBlindMode.Off));
        Assert.That(k6, Is.False);

        for (int i = 0; i < ReadabilityOptions.ColourBlindLabels.Length; i++)
        {
            var mode = ReadabilityOptions.ColourBlindFromIndex(i);
            Assert.That((int)mode, Is.EqualTo(i));
            Assert.That(ReadabilityOptions.ParseColourBlind(ReadabilityOptions.ColourBlindName(mode), out var ok), Is.EqualTo(mode));
            Assert.That(ok, Is.True);
        }

        // the Accessibility page has colour_blind under Vision (it left Battle) and saves/resets it
        var store = new ChoiceStore { Choices = { ["colour_blind"] = 1 } };
        var host = new GameOptionDialogTests.FakeHost { OwnTabIndex = 13 };
        var dialog = new GameOptionDialog(host);
        dialog.AddOwnPages(store);
        dialog.OnLoadComplete();
        var battle = dialog.ExtrasOf(OwnOptionTab.Accessibility);
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_colourBlind"), Is.True);
        Assert.That(dialog.ExtrasOf(OwnOptionTab.Battle).Rows.Any(r => r.Name == "m_colourBlind"), Is.False);
        Assert.That(ExperimentalOptionPage.ChoiceSections.Single(c => c.Options.Any(o => o.Key == "colour_blind")).Header, Is.EqualTo("Vision and Motion"));
        GameOptionDialogTests.Show(dialog, OwnOptionTab.Accessibility);
        Assert.That(host.T.Index["m_colourBlind"], Is.EqualTo(1));
        host.T.Index["m_colourBlind"] = 4;
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Is.EqualTo(new[] { "colour_blind=4" }));
        dialog.ResetPages(1);
        Assert.That(battle.ChoiceValue("colour_blind"), Is.EqualTo(0));
    }

    sealed class FakeRegionFx : Ms2.Formats.World.IRegionSkillEffects
    {
        public Dictionary<int, (int Kind, bool Hostile)> Owners = new();
        public List<(string Effect, int Kind, bool Danger)> Spawns = new();
        public bool Has(string effect) => !string.IsNullOrEmpty(effect);
        public int ObjectKind(int objectId) => Owners.TryGetValue(objectId, out var o) ? o.Kind : 0;
        public bool IsHostileOwner(int objectId) => Owners.TryGetValue(objectId, out var o) && o.Hostile;
        public int Spawn(string effect, Ms2.Formats.Model.Xform at, bool always, int randomIndex) => Spawn(effect, at, always, randomIndex, 0, false);
        public int Spawn(string effect, Ms2.Formats.Model.Xform at, bool always, int randomIndex, int casterKind) => Spawn(effect, at, always, randomIndex, casterKind, false);
        public int Spawn(string effect, Ms2.Formats.Model.Xform at, bool always, int randomIndex, int casterKind, bool danger)
        {
            Spawns.Add((effect, casterKind, danger));
            return Spawns.Count;
        }
        public void Insert(string effect, Ms2.Formats.Model.Xform at, bool always, int randomIndex) { }
        public void FadeOut(int handle, float seconds) { }
    }

    [Test]
    public void EnemyDangerTargetsOnlyHostileNpcsAndBossesNotFriendlyNpcs()
    {
        // Hostility check (CNpc::vfunc_116 / NpcRow.Friendly == 0, never pets)
        Assert.That(ReadabilityOptions.IsHostileNpc(friendly: 0, isPet: false), Is.True);
        Assert.That(ReadabilityOptions.IsHostileNpc(friendly: 1, isPet: false), Is.False, "friendly town/ally NPC must not be hostile");
        Assert.That(ReadabilityOptions.IsHostileNpc(friendly: 2, isPet: false), Is.False);
        Assert.That(ReadabilityOptions.IsHostileNpc(friendly: 0, isPet: true), Is.False, "pets are never hostile");

        // OwnerKind 6 (Boss: Friendly == 0 && Class >= 3) is always danger; OwnerKind 5 (NPC) ONLY when hostileNpc == true
        Assert.That(ReadabilityOptions.IsEnemyDanger(6, hostileNpc: false), Is.True);
        Assert.That(ReadabilityOptions.IsEnemyDanger(5, hostileNpc: true), Is.True);
        Assert.That(ReadabilityOptions.IsEnemyDanger(5, hostileNpc: false), Is.False, "friendly NPC sharing OwnerKind 5 must stay untouched");
        foreach (int k in new[] { 0, 1, 2, 3, 4, 7, 8, 9 })
            Assert.That(ReadabilityOptions.IsEnemyDanger(k, hostileNpc: true), Is.False, $"kind {k} must stay untouched");

        // RegionSkillObject propagates hostility cleanly: friendly NPC (kind 5, hostile false) -> danger false;
        // hostile monster (kind 5, hostile true) and boss (kind 6) -> danger true.
        var fx = new FakeRegionFx
        {
            Owners =
            {
                [10] = (5, false),   // Friendly NPC sharing OwnerKind 5
                [20] = (5, true),    // Hostile monster
                [30] = (6, true),    // Boss
            },
        };
        var motion = new Ms2.Formats.World.SkillMotion { MotionEffect = "npc/skill/test.xml" };
        var pt = new[] { new Ms2.Formats.Model.Vec3(0, 0, 0) };
        var rFriendly = Ms2.Formats.World.RegionSkillObject.Init(1, 10, pt, motion, 0, 0, 0, true, 0, fx);
        var rHostile = Ms2.Formats.World.RegionSkillObject.Init(2, 20, pt, motion, 0, 0, 0, true, 0, fx);
        var rBoss = Ms2.Formats.World.RegionSkillObject.Init(3, 30, pt, motion, 0, 0, 0, true, 0, fx);
        Assert.That(rFriendly!.IsEnemyDanger, Is.False);
        Assert.That(rHostile!.IsEnemyDanger, Is.True);
        Assert.That(rBoss!.IsEnemyDanger, Is.True);
        Assert.That(fx.Spawns.Select(s => s.Danger), Is.EqualTo(new[] { false, true, true }));
    }

    [Test]
    public void DamageGradesClassifyAndSeparateClearlyUnderEveryPreset()
    {
        // Dealt damage on hostile targets (Monster or hostile PvP PC: userTarget == false)
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 0, userTarget: false), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.OwnHit));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 1, userTarget: false), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Crit));
        // Incoming damage on self OR party member (target == DamageTextNames.User: userTarget == true)
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 0, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Incoming));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 1, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Incoming),
            "party member or self taking boss crit must classify as Incoming, not Crit");
        // Heals, misses/evades/blocks, and non-combat gains
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 5, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Heal));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 2, userTarget: false), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Miss));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 3, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Miss));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(0, 4, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.Miss));
        Assert.That(ReadabilityOptions.ClassifyDamageGrade(1, 1, userTarget: true), Is.EqualTo(ReadabilityOptions.DamageGradeBucket.None), "exp/meso/item gains stay untouched");

        var buckets = new[]
        {
            ReadabilityOptions.DamageGradeBucket.OwnHit,
            ReadabilityOptions.DamageGradeBucket.Crit,
            ReadabilityOptions.DamageGradeBucket.Incoming,
            ReadabilityOptions.DamageGradeBucket.Heal,
            ReadabilityOptions.DamageGradeBucket.Miss,
        };
        foreach (var mode in new[]
        {
            ReadabilityOptions.ColourBlindMode.Protanopia,
            ReadabilityOptions.ColourBlindMode.Deuteranopia,
            ReadabilityOptions.ColourBlindMode.Tritanopia,
            ReadabilityOptions.ColourBlindMode.HighContrast,
        })
        {
            var ramps = buckets.Select(b => ReadabilityOptions.DamageGradeRamp(mode, b)).ToArray();
            for (int i = 0; i < ramps.Length; i++)
                for (int j = i + 1; j < ramps.Length; j++)
                {
                    float d = System.MathF.Abs(ramps[i].LightR - ramps[j].LightR)
                            + System.MathF.Abs(ramps[i].LightG - ramps[j].LightG)
                            + System.MathF.Abs(ramps[i].LightB - ramps[j].LightB)
                            + System.MathF.Abs(ramps[i].DarkR - ramps[j].DarkR)
                            + System.MathF.Abs(ramps[i].DarkG - ramps[j].DarkG)
                            + System.MathF.Abs(ramps[i].DarkB - ramps[j].DarkB);
                    Assert.That(d, Is.GreaterThan(0.35f), $"{mode}: {buckets[i]} vs {buckets[j]} must be clearly distinct");
                }
        }
    }

    [Test]
    public void DangerMarkerRemapIsIdentityForOffPreservesBlackAndSeparatesPrimaryTelegraphs()
    {
        // Off is bit-exact identity
        Assert.That(ReadabilityOptions.RemapDangerRgb(ReadabilityOptions.ColourBlindMode.Off, 0.9f, 0.2f, 0.4f), Is.EqualTo((0.9f, 0.2f, 0.4f)));

        foreach (var mode in new[]
        {
            ReadabilityOptions.ColourBlindMode.Protanopia,
            ReadabilityOptions.ColourBlindMode.Deuteranopia,
            ReadabilityOptions.ColourBlindMode.Tritanopia,
            ReadabilityOptions.ColourBlindMode.HighContrast,
        })
        {
            // Pure black stays pure black (additive effect edges must not turn into grey boxes)
            Assert.That(ReadabilityOptions.RemapDangerRgb(mode, 0f, 0f, 0f), Is.EqualTo((0f, 0f, 0f)), $"{mode} black");

            var red = ReadabilityOptions.RemapDangerRgb(mode, 1f, 0f, 0f);
            var green = ReadabilityOptions.RemapDangerRgb(mode, 0f, 1f, 0f);
            var blue = ReadabilityOptions.RemapDangerRgb(mode, 0f, 0f, 1f);
            // Red, green, and blue cube telegraphs (e.g. Black Bean) stay clearly separated
            static float Dist((float R, float G, float B) a, (float R, float G, float B) b) =>
                System.MathF.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));
            Assert.That(Dist(red, green), Is.GreaterThan(0.8f), $"{mode}: red vs green");
            Assert.That(Dist(red, blue), Is.GreaterThan(0.7f), $"{mode}: red vs blue");
            Assert.That(Dist(green, blue), Is.GreaterThan(0.5f), $"{mode}: green vs blue");
        }

        // Protanopia lifts red into bright gold-yellow (high G channel so L-cone loss does not darken red into mud)
        var protRed = ReadabilityOptions.RemapDangerRgb(ReadabilityOptions.ColourBlindMode.Protanopia, 1f, 0f, 0f);
        Assert.That(protRed.G, Is.GreaterThan(0.7f));
        // Tritanopia shifts blue into high-red rose so S-cone loss does not collapse blue into green
        var tritBlue = ReadabilityOptions.RemapDangerRgb(ReadabilityOptions.ColourBlindMode.Tritanopia, 0f, 0f, 1f);
        Assert.That(tritBlue.R, Is.GreaterThan(0.8f));
    }
}
