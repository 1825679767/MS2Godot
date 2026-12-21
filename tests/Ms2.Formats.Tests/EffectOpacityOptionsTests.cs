using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Party and other-player skill effect opacity options (Experimental -> Combat): step parsing, group classification
/// (preserving own, NPC, boss, and system effects at full opacity), support-zone exemption for heals and party buffs,
/// Experimental page choice wiring, RegionSkillObject opacity-group forwarding, whole-list KMS/GMS2 support skill
/// classification, and zero-allocation lookup guards.
/// </summary>
[DataFixture]
public class EffectOpacityOptionsTests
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

    sealed class RecordingRegionFx : IRegionSkillEffects
    {
        public readonly List<(string Op, string Effect, int Kind, EffectOpacityGroup Group)> Log = new();
        public readonly List<(int Handle, EffectOpacityGroup Group)> GroupUpdates = new();
        public int OwnerKindValue = 3;
        public bool InParty = true;
        int next = 1;
        public bool Has(string effect) => !string.IsNullOrEmpty(effect);
        public int ObjectKind(int objectId) => OwnerKindValue;
        public EffectOpacityGroup OpacityGroup(int ownerId, bool support) =>
            EffectOpacityOptions.Classify(OwnerKindValue, InParty, support);
        public void SetOpacityGroup(int handle, EffectOpacityGroup opacityGroup) => GroupUpdates.Add((handle, opacityGroup));
        public int Spawn(string effect, Xform at, bool always, int randomIndex) => Spawn(effect, at, always, randomIndex, 0, false, EffectOpacityGroup.Full);
        public void Insert(string effect, Xform at, bool always, int randomIndex) => Insert(effect, at, always, randomIndex, 0, false, EffectOpacityGroup.Full);
        public int Spawn(string effect, Xform at, bool always, int randomIndex, int kind, bool danger, EffectOpacityGroup opacityGroup)
        {
            Log.Add(("spawn", effect, kind, opacityGroup));
            return next++;
        }
        public void Insert(string effect, Xform at, bool always, int randomIndex, int kind, bool danger, EffectOpacityGroup opacityGroup)
        {
            Log.Add(("insert", effect, kind, opacityGroup));
        }
        public void FadeOut(int handle, float seconds) { }
    }

    [Test]
    public void OpacityAndSupportZoneParsingAndDropdownRoundTrip()
    {
        Assert.That(EffectOpacityOptions.DefaultOpacity, Is.EqualTo(100));
        Assert.That(EffectOpacityOptions.OpacityFromIndex(0), Is.EqualTo(100));
        Assert.That(EffectOpacityOptions.KeepSupportZonesFromIndex(0), Is.True);

        Assert.That(EffectOpacityOptions.ParseOpacity(null, out var k0), Is.EqualTo(100)); Assert.That(k0, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("default", out var k1), Is.EqualTo(100)); Assert.That(k1, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("25%", out var k2), Is.EqualTo(25)); Assert.That(k2, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("0", out var k3), Is.EqualTo(0)); Assert.That(k3, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("off", out var k4), Is.EqualTo(0)); Assert.That(k4, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("17", out var k5), Is.EqualTo(17)); Assert.That(k5, Is.True);
        Assert.That(EffectOpacityOptions.OpacityToIndex(17), Is.EqualTo(4)); // snaps to nearest preset (10%)
        Assert.That(EffectOpacityOptions.ParseOpacity("60", out var k6), Is.EqualTo(60)); Assert.That(k6, Is.True);
        Assert.That(EffectOpacityOptions.OpacityToIndex(60), Is.EqualTo(2)); // snaps to nearest preset (50%)
        Assert.That(EffectOpacityOptions.ParseOpacity("150", out var k7), Is.EqualTo(100)); Assert.That(k7, Is.True);
        Assert.That(EffectOpacityOptions.ParseOpacity("bogus", out var k8), Is.EqualTo(100)); Assert.That(k8, Is.False);

        for (int i = 0; i < EffectOpacityOptions.OpacitySteps.Length; i++)
        {
            int pct = EffectOpacityOptions.OpacityFromIndex(i);
            Assert.That(EffectOpacityOptions.OpacityToIndex(pct), Is.EqualTo(i));
            Assert.That(EffectOpacityOptions.ParseOpacity(EffectOpacityOptions.OpacityName(pct), out var ok), Is.EqualTo(pct));
            Assert.That(ok, Is.True);
        }

        Assert.That(EffectOpacityOptions.ParseKeepSupportZones(null, out var s0), Is.True); Assert.That(s0, Is.True);
        Assert.That(EffectOpacityOptions.ParseKeepSupportZones("full", out var s1), Is.True); Assert.That(s1, Is.True);
        Assert.That(EffectOpacityOptions.ParseKeepSupportZones("1", out var s2), Is.True); Assert.That(s2, Is.True);
        Assert.That(EffectOpacityOptions.ParseKeepSupportZones("match", out var s3), Is.False); Assert.That(s3, Is.True);
        Assert.That(EffectOpacityOptions.ParseKeepSupportZones("0", out var s4), Is.False); Assert.That(s4, Is.True);
        Assert.That(EffectOpacityOptions.ParseKeepSupportZones("nope", out var s5), Is.True); Assert.That(s5, Is.False);
        Assert.That(EffectOpacityOptions.KeepSupportZonesToIndex(true), Is.EqualTo(0));
        Assert.That(EffectOpacityOptions.KeepSupportZonesToIndex(false), Is.EqualTo(1));
        Assert.That(EffectOpacityOptions.KeepSupportZonesFromIndex(0), Is.True);
        Assert.That(EffectOpacityOptions.KeepSupportZonesFromIndex(1), Is.False);
        Assert.That(EffectOpacityOptions.KeepSupportZonesName(true), Is.EqualTo("full"));
        Assert.That(EffectOpacityOptions.KeepSupportZonesName(false), Is.EqualTo("match"));
    }

    [Test]
    public void ClassifyAlwaysKeepsOwnNpcBossAndSystemFullAndSplitsPartyOtherSupport()
    {
        // Own (1), own pet (2), NPC (5), boss (6), system (0), world (7): never dimmed regardless of party/support flags
        foreach (int kind in new[] { 0, 1, 2, 5, 6, 7 })
            foreach (bool inParty in new[] { false, true })
                foreach (bool support in new[] { false, true })
                    Assert.That(EffectOpacityOptions.Classify(kind, inParty, support), Is.EqualTo(EffectOpacityGroup.Full),
                        $"kind={kind} inParty={inParty} support={support} must always stay Full");

        // Other PC (3) and other PC's pet (4): split by party membership and support flag
        foreach (int kind in new[] { 3, 4 })
        {
            Assert.That(EffectOpacityOptions.Classify(kind, isPartyMember: true, isSupport: false), Is.EqualTo(EffectOpacityGroup.Party));
            Assert.That(EffectOpacityOptions.Classify(kind, isPartyMember: true, isSupport: true), Is.EqualTo(EffectOpacityGroup.PartySupport));
            Assert.That(EffectOpacityOptions.Classify(kind, isPartyMember: false, isSupport: false), Is.EqualTo(EffectOpacityGroup.OtherPlayer));
            Assert.That(EffectOpacityOptions.Classify(kind, isPartyMember: false, isSupport: true), Is.EqualTo(EffectOpacityGroup.OtherSupport));
        }
    }

    [Test]
    public void EffectiveAlphaSkipAndShaderVectorKeepSupportZonesFullWhenEnabled()
    {
        // Default 100/100/true -> all channels 1.0, nothing skipped
        var defVec = EffectOpacityOptions.ShaderVector(100, 100, true);
        Assert.That(defVec, Is.EqualTo((1f, 1f, 1f, 1f)));
        foreach (EffectOpacityGroup g in Enum.GetValues<EffectOpacityGroup>())
        {
            Assert.That(EffectOpacityOptions.EffectiveAlpha(g, 100, 100, true), Is.EqualTo(1f));
            Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(g, 100, 100, true), Is.False);
        }

        // Party 25%, Other 0%, keep support zones ON: party DPS dimmed to 0.25, other DPS skipped (0), support zones 1.0
        var vKeep = EffectOpacityOptions.ShaderVector(25, 0, keepSupportZonesFull: true);
        Assert.That(vKeep.Party, Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(vKeep.Other, Is.EqualTo(0f).Within(1e-6f));
        Assert.That(vKeep.PartySupport, Is.EqualTo(1f).Within(1e-6f));
        Assert.That(vKeep.OtherSupport, Is.EqualTo(1f).Within(1e-6f));

        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.Full, 0, 0, true), Is.False);
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.Party, 0, 0, true), Is.True);
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.OtherPlayer, 25, 0, true), Is.True);
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.PartySupport, 0, 0, true), Is.False);
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.OtherSupport, 0, 0, true), Is.False);

        // Keep support zones OFF: support channels match party/other opacity and skip at 0%
        var vMatch = EffectOpacityOptions.ShaderVector(25, 10, keepSupportZonesFull: false);
        Assert.That(vMatch.Party, Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(vMatch.Other, Is.EqualTo(0.10f).Within(1e-6f));
        Assert.That(vMatch.PartySupport, Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(vMatch.OtherSupport, Is.EqualTo(0.10f).Within(1e-6f));
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.PartySupport, 0, 0, false), Is.True);
        Assert.That(EffectOpacityOptions.ShouldSkipVisualSpawn(EffectOpacityGroup.OtherSupport, 0, 0, false), Is.True);
    }

    [Test]
    public void ExperimentalPageCombatOpacityChoicesFillSaveCancelResetAndLock()
    {
        var store = new ChoiceStore
        {
            Choices =
            {
                ["party_effect_opacity"] = 3,   // 25%
                ["other_effect_opacity"] = 5,   // 0%
                ["party_support_zones"] = 1,    // Match party opacity
            }
        };
        var host = new GameOptionDialogTests.FakeHost { OwnTabIndex = 13 };
        var dialog = new GameOptionDialog(host);
        dialog.AddOwnPages(store);
        dialog.OnLoadComplete();
        var battle = dialog.ExtrasOf(OwnOptionTab.Combat);

        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Header && r.Text == "Skill Effects"), Is.True);
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_partyEffectOpacity"), Is.True);
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_otherEffectOpacity"), Is.True);
        Assert.That(battle.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_partySupportZones"), Is.True);

        var tab = host.T;
        GameOptionDialogTests.Show(dialog, OwnOptionTab.Combat);
        Assert.That(tab.Index["m_partyEffectOpacity"], Is.EqualTo(3));
        Assert.That(tab.Index["m_otherEffectOpacity"], Is.EqualTo(5));
        Assert.That(tab.Index["m_partySupportZones"], Is.EqualTo(1));
        Assert.That(battle.Rows.First(r => r.Name == "m_partyEffectOpacity").Tip,
            Is.EqualTo(OptionTooltips.Of("party_effect_opacity")).And.Not.Null, "the tooltip replaces the note");
        Assert.That(tab.Text.GetValueOrDefault("m_partyEffectOpacityNote"), Is.Null.Or.Empty);
        Assert.That(battle.HasChanges(), Is.EqualTo(0));

        // Change and cancel
        tab.Index["m_partyEffectOpacity"] = 2;   // 50%
        dialog.Call("OnCloseTab");
        Assert.That(battle.HasChanges(), Is.EqualTo(1));
        dialog.DropAllChanges();
        Assert.That(battle.ChoiceValue("party_effect_opacity"), Is.EqualTo(3));
        Assert.That(store.SavedChoices, Is.Empty);

        // Change and save
        GameOptionDialogTests.Reopen(dialog, OwnOptionTab.Combat);
        tab.Index["m_partyEffectOpacity"] = 4;   // 10%
        tab.Index["m_partySupportZones"] = 0;    // Full opacity
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Does.Contain("party_effect_opacity=4"));
        Assert.That(store.SavedChoices, Does.Contain("party_support_zones=0"));
        Assert.That(battle.HasChanges(), Is.EqualTo(0));

        // Flip support zones back to non-default (1), save, then Reset restores all three to defaults (0)
        tab.Index["m_partySupportZones"] = 1;
        dialog.Call("OnSave");
        store.SavedChoices.Clear();
        dialog.ResetPages(1);
        Assert.That(battle.ChoiceValue("party_effect_opacity"), Is.EqualTo(0));
        Assert.That(battle.ChoiceValue("other_effect_opacity"), Is.EqualTo(0));
        Assert.That(battle.ChoiceValue("party_support_zones"), Is.EqualTo(0));
        dialog.Call("OnSave");
        Assert.That(store.SavedChoices, Does.Contain("party_effect_opacity=0"));
        Assert.That(store.SavedChoices, Does.Contain("other_effect_opacity=0"));
        Assert.That(store.SavedChoices, Does.Contain("party_support_zones=0"));

        // Env lock disables the dropdown and prevents saving changes
        store.Locks["party_effect_opacity"] = "Set by the environment (MS2_PARTY_EFFECT_OPACITY).";
        store.Choices["party_effect_opacity"] = 3;
        dialog.OnLoadComplete();
        GameOptionDialogTests.Reopen(dialog, OwnOptionTab.Combat);
        Assert.That(tab.Enabled["m_partyEffectOpacity"], Is.False);
        Assert.That(tab.Text["m_partyEffectOpacityNote"], Is.EqualTo("Set by the environment (MS2_PARTY_EFFECT_OPACITY)."));
    }

    [Test]
    public void RegionSkillObjectThreadsOpacityGroupForPartyDpsSupportOtherAndBoss()
    {
        var pts = new[] { new Vec3(100, 200, 0) };
        var motion = new SkillMotion
        {
            MotionEffect = "motion.xml",
            SplashDurationCastEffect = "late.xml",
            SplashInvokeEffect = "invoke.xml",
        };

        // 1) Party DPS region -> Party
        var fxDps = new RecordingRegionFx { OwnerKindValue = 3, InParty = true };
        var dps = RegionSkillObject.Init(10, 500, pts, motion, 0, 0, 100, true, 50, fxDps, support: false);
        Assert.That(dps.OpacityGroup, Is.EqualTo(EffectOpacityGroup.Party));
        dps.UpdateEffects(120, fxDps);
        dps.PlayHitEffect(fxDps);
        Assert.That(fxDps.Log, Is.EqualTo(new[]
        {
            ("spawn", "motion.xml", 3, EffectOpacityGroup.Party),
            ("insert", "late.xml", 3, EffectOpacityGroup.Party),
            ("insert", "invoke.xml", 3, EffectOpacityGroup.Party),
        }));

        // 2) Party support zone (e.g. Sanctuary / Holy Symbol) -> PartySupport
        var fxSupport = new RecordingRegionFx { OwnerKindValue = 3, InParty = true };
        var sup = RegionSkillObject.Init(11, 501, pts, motion, 0, 0, 100, true, 50, fxSupport, support: true);
        Assert.That(sup.OpacityGroup, Is.EqualTo(EffectOpacityGroup.PartySupport));
        sup.UpdateEffects(120, fxSupport);
        sup.PlayHitEffect(fxSupport);
        Assert.That(fxSupport.Log.All(e => e.Group == EffectOpacityGroup.PartySupport), Is.True);

        // 3) Non-party player DPS region -> OtherPlayer
        var fxOther = new RecordingRegionFx { OwnerKindValue = 3, InParty = false };
        var oth = RegionSkillObject.Init(12, 502, pts, motion, 0, 0, 100, true, 50, fxOther, support: false);
        Assert.That(oth.OpacityGroup, Is.EqualTo(EffectOpacityGroup.OtherPlayer));
        Assert.That(fxOther.Log[0].Group, Is.EqualTo(EffectOpacityGroup.OtherPlayer));

        // 4) Boss region -> Full (never dimmed)
        var fxBoss = new RecordingRegionFx { OwnerKindValue = 6, InParty = false };
        var boss = RegionSkillObject.Init(13, 503, pts, motion, 0, 0, 100, true, 50, fxBoss, support: false);
        Assert.That(boss.OpacityGroup, Is.EqualTo(EffectOpacityGroup.Full));
        Assert.That(fxBoss.Log[0].Group, Is.EqualTo(EffectOpacityGroup.Full));
    }

    [Test, GameData]
    public void SupportClassificationMatchesKnownHealsBuffZonesAndExcludesDpsInBothDataSets()
    {
        var data = DataSets.Dir();
        using var packs = new PackSet(data);
        var skills = SkillTable.For(packs);

        // Known support zones & heals across jobs (Priest, Knight, Wizard, Archer, Heavy Gunner, Runeblade, Soul Binder)
        int[] expectedSupport =
        {
            10100082, // Knight Bulwark
            10100102, // Knight Defender of the Faith
            10300092, // Wizard Focus Seal
            10400052, // Priest Holy Symbol
            10400062, // Priest Sanctuary
            10400071, // Priest Healing Prayer
            10400091, // Priest Celestial Blessings
            10400161, // Priest Angelic Ray
            10400292, // Priest Holy Place
            10500062, // Archer Sharp Eyes
            10600092, // Heavy Gunner Med Kit
            10600222, // Heavy Gunner Little Armory
            10900162, // Runeblade Honing Runes
            11100172, // Soul Binder Field of Revive
            11100241, // Soul Binder Harmony of Soul
        };
        int checkedSupport = 0;
        foreach (int id in expectedSupport)
        {
            if (!skills.Has(id)) continue;
            checkedSupport++;
            Assert.That(skills.IsSupportSkill(id), Is.True, $"{DataSets.Var}: support skill {id} must be classified as support");
            Assert.That(skills.IsSupportRegion(id, 1), Is.True, $"{DataSets.Var}: support region {id} must be classified as support");
        }
        Assert.That(checkedSupport, Is.GreaterThanOrEqualTo(12), $"{DataSets.Var}: expected at least 12 known support skills in data");

        // Known DPS ground zones and offensive skills must NOT be exempted as support zones
        int[] expectedDps =
        {
            10200072, // Berserker Dark Impact / ground DPS
            10300012, // Wizard Fire Tornado
            10300031, // Wizard Chain Lightning
            10300142, // Wizard Ice Strike
            10300195, // Wizard self-trigger (friendly target, no additionals)
            10300212, // Wizard self-trigger (friendly target, no additionals)
        };
        int checkedDps = 0;
        foreach (int id in expectedDps)
        {
            if (!skills.Has(id)) continue;
            checkedDps++;
            Assert.That(skills.IsSupportSkill(id), Is.False, $"{DataSets.Var}: DPS skill {id} must not be classified as support");
            Assert.That(skills.IsSupportRegion(id, 1), Is.False, $"{DataSets.Var}: DPS region {id} must not be classified as support");
        }
        Assert.That(checkedDps, Is.GreaterThanOrEqualTo(4), $"{DataSets.Var}: expected at least 4 known DPS skills in data");

        // Allocation guard on real SkillTable lookups and opacity helpers (hot path in combat)
        int acc = 0;
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                acc += skills.IsSupportSkill(10400062) ? 1 : 0;
                acc += skills.IsSupportRegion(10400062, 1) ? 1 : 0;
                acc += skills.IsSupportSkill(10300012) ? 1 : 0;
                acc += skills.IsSupportRegion(10300012, 1) ? 1 : 0;
                var g = EffectOpacityOptions.Classify(3, true, true);
                acc += EffectOpacityOptions.ShouldSkipVisualSpawn(g, 0, 0, true) ? 1 : 0;
                acc += EffectOpacityOptions.ShaderVector(25, 0, true).PartySupport > 0.5f ? 1 : 0;
            }
        });
        Assert.That(acc, Is.GreaterThan(0));
        Assert.That(alloc, Is.EqualTo(0), "Support classification and opacity helpers must allocate 0 B/call");
        TestContext.Out.WriteLine($"{DataSets.Var}: {skills.Count} skills loaded, {checkedSupport} known support verified, {checkedDps} known DPS excluded, 0 B/call");
    }

    static string RepoRoot()
    {
        for (var d = new System.IO.DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "MS2Godot.sln"))) return d.FullName;
        throw new InvalidOperationException("could not locate repo root");
    }

    [Test]
    public void GlowScaleRespectsOpacityAndSuppressesHiddenEffectsAtZeroAlloc()
    {
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.Full, 0, 0, false), Is.EqualTo(1f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.Party, 100, 0, true), Is.EqualTo(1f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.Party, 25, 100, true), Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.Party, 0, 100, true), Is.EqualTo(0f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.OtherPlayer, 100, 10, true), Is.EqualTo(0.10f).Within(1e-6f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.OtherPlayer, 100, 0, true), Is.EqualTo(0f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.PartySupport, 0, 0, true), Is.EqualTo(1f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.PartySupport, 25, 0, false), Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(EffectOpacityOptions.GlowScale(EffectOpacityGroup.PartySupport, 0, 0, false), Is.EqualTo(0f));

        float sum = 0f;
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
                sum += EffectOpacityOptions.GlowScale(EffectOpacityGroup.Party, 25, 0, true);
        });
        Assert.That(sum, Is.GreaterThan(0f));
        Assert.That(alloc, Is.EqualTo(0));

        // Verify EffectInstance.Glow.cs wires GlowScale into EffectGlow.IGlowing.Sample
        string glowSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "game/net/EffectInstance.Glow.cs"));
        Assert.That(glowSrc, Does.Contain("EffectOpacityOptions.GlowScale(opacityGroup"));
        Assert.That(glowSrc, Does.Contain("R = er * oa, G = eg * oa, B = eb * oa"));
    }

    [Test]
    public void RegionSkillObjectsRefreshOpacityGroupsOnMidFightPartyJoinAndLeave()
    {
        var pts = new[] { new Vec3(100, 200, 0), new Vec3(250, 200, 0) };
        var motion = new SkillMotion { MotionEffect = "dps.xml" };
        var fx = new RecordingRegionFx { OwnerKindValue = 3, InParty = false };
        var table = new RegionSkillObjects();

        var dps = RegionSkillObject.Init(10, 500, pts, motion, 0, 0, 100, true, 50, fx, support: false);
        var sup = RegionSkillObject.Init(11, 501, pts, motion, 0, 0, 100, true, 50, fx, support: true);
        table.Add(dps);
        table.Add(sup);
        Assert.That(dps.OpacityGroup, Is.EqualTo(EffectOpacityGroup.OtherPlayer));
        Assert.That(sup.OpacityGroup, Is.EqualTo(EffectOpacityGroup.OtherSupport));
        Assert.That(fx.GroupUpdates, Is.Empty);

        // Owner joins party mid-fight: existing region effects switch OtherPlayer -> Party and OtherSupport -> PartySupport
        fx.InParty = true;
        int changed = table.RefreshOpacityGroups(fx);
        Assert.That(changed, Is.EqualTo(2));
        Assert.That(dps.OpacityGroup, Is.EqualTo(EffectOpacityGroup.Party));
        Assert.That(sup.OpacityGroup, Is.EqualTo(EffectOpacityGroup.PartySupport));
        Assert.That(fx.GroupUpdates, Is.EqualTo(new[]
        {
            (dps.Effects[0], EffectOpacityGroup.Party),
            (dps.Effects[1], EffectOpacityGroup.Party),
            (sup.Effects[0], EffectOpacityGroup.PartySupport),
            (sup.Effects[1], EffectOpacityGroup.PartySupport),
        }));

        // No-op when party unchanged (0 allocations)
        fx.GroupUpdates.Clear();
        int noop = 0;
        long alloc = Alloc.Least(() => { for (int i = 0; i < 500; i++) noop += table.RefreshOpacityGroups(fx); });
        Assert.That(noop, Is.EqualTo(0));
        Assert.That(alloc, Is.EqualTo(0));

        // Owner leaves party mid-fight: switches back Party -> OtherPlayer and PartySupport -> OtherSupport
        fx.InParty = false;
        Assert.That(table.RefreshOpacityGroups(fx), Is.EqualTo(2));
        Assert.That(dps.OpacityGroup, Is.EqualTo(EffectOpacityGroup.OtherPlayer));
        Assert.That(sup.OpacityGroup, Is.EqualTo(EffectOpacityGroup.OtherSupport));
    }

    [Test]
    public void OtherPlayerPetCastSitesForwardOpacityGroup()
    {
        string root = RepoRoot();
        string casts = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game/net/RemoteLayer.Casts.cs"));
        string magics = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game/net/RemoteLayer.Magics.cs"));
        Assert.That(magics, Does.Contain("combat.PlayEffectOn(xmlPath, node, casterKind, opacityGroup: opacityGroup)"));
        Assert.That(casts, Does.Contain("PlayEffectOnObject(petSkillEffect, pet, petKind, OpacityGroupOf(pet, petKind))"));
        Assert.That(casts, Does.Contain("SpawnKeptEffect(motion.MotionEffect, n.root, kind, danger: hostile, opacityGroup: og)"));
        Assert.That(casts, Does.Contain("SpawnKeptEffect(fx.Motion, root, kind, danger: danger, opacityGroup: opacityGroup)"));
        Assert.That(casts, Does.Contain("SpawnKeptEffect(fx, e.Root, e.Kind, danger: e.Danger, opacityGroup: e.OpacityGroup)"));
        Assert.That(casts, Does.Contain("SpawnKeptEffect(fx, insertNpcRoot, insertNpcKind, danger: insertNpcDanger, opacityGroup: insertNpcOpacityGroup)"));
    }

    [Test]
    public void OpaqueHoShaderBranchDimsAtIntermediateOpacity()
    {
        string fxSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "game/net/EffectInstance.cs"));
        Assert.That(fxSrc, Does.Contain("#elif defined(WRITE_ALPHA)\n    ALPHA = a * fx_oa;\n#else\n    if (fx_oa < 0.999) ALPHA = fx_oa;\n#endif"));
    }

    [Test]
    public void SkippedZeroPercentLoopingEffectsTrackLoopingHandle()
    {
        string regSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "game/scripts/world/RegionSkills.cs"));
        Assert.That(regSrc, Does.Contain("if (skipVisual) { if (keep && part.Loop) looping.Add(handle); continue; }"));
    }
}
