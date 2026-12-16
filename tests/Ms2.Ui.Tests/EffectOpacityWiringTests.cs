using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Wiring checks for party/other-player skill effect opacity in Ms2.Ui:
/// 1) AdditionalBuffList classifies recovery, ignoreOptimalHideStartEffect, and PC-targeted positive buffs as support
///    while excluding debuffs and NPC-targeted buffs.
/// 2) RemoteTagMagics preserve OwnerId and SkillId on magic scene and end effects so party/other opacity and support
///    classification apply to remote projectiles and beams.
/// </summary>
public class EffectOpacityWiringTests
{
    sealed class SupportRecordingBuffFx : IBuffMotionEffects
    {
        public readonly List<(string Op, string Effect, int OwnerId, int CasterId, bool Support)> Log = new();
        int next = 1;
        public int Keep(string effect, int ownerId, int casterId) => Keep(effect, ownerId, casterId, false, false);
        public void Insert(string effect, int ownerId, int casterId) => Insert(effect, ownerId, casterId, false, false);
        public int Keep(string effect, int ownerId, int casterId, bool ignoreOptimalHide, bool support)
        {
            Log.Add(("keep", effect, ownerId, casterId, support));
            return next++;
        }
        public void Insert(string effect, int ownerId, int casterId, bool ignoreOptimalHide, bool support)
        {
            Log.Add(("insert", effect, ownerId, casterId, support));
        }
        public void Stop(int id) { }
        public bool OwnerShown(int ownerId) => true;
    }

    static readonly AdditionalData BuffParent = new() { IsDebuff = false };
    static readonly AdditionalData DebuffParent = new() { IsDebuff = true };

    static readonly AdditionalLevelData RecoveryBuff = new()
    {
        Parent = BuffParent, Level = 1, RecoveryHpValue = 500,
        StartEffect = "heal_start.xml", KeepEffect = "heal_keep.xml",
    };
    static readonly AdditionalLevelData FriendlyPcBuff = new()
    {
        Parent = BuffParent, Level = 1,
        StartEffect = "buff_start.xml", KeepEffect = "buff_keep.xml",
    };
    static readonly AdditionalLevelData Debuff = new()
    {
        Parent = DebuffParent, Level = 1,
        StartEffect = "debuff_start.xml", KeepEffect = "debuff_keep.xml",
    };
    static readonly AdditionalLevelData IgnoreOptDebuff = new()
    {
        Parent = DebuffParent, Level = 1, IgnoreOptimalHideStartEffect = true,
        StartEffect = "important_start.xml", KeepEffect = "important_keep.xml",
    };

    static AdditionalLevelData Lookup(uint id, ushort level) => id switch
    {
        1 => RecoveryBuff,
        2 => FriendlyPcBuff,
        3 => Debuff,
        4 => IgnoreOptDebuff,
        _ => null,
    };

    static BuffPacket Add(int owner, int key, uint id, int caster = 77) =>
        new(BuffPacket.Add, owner, key, caster, 0, new BuffState(0, 1000, id, 1, 1, 1), 0);

    [Test]
    public void AdditionalBuffListMarksRecoveryPcBuffsAndIgnoreOptAsSupportAndExcludesDebuffsAndNpcBuffs()
    {
        var pcFx = new SupportRecordingBuffFx();
        var pcList = new AdditionalBuffList(Lookup) { Effects = pcFx, OwnerIsNpc = false };
        pcList.Apply(Add(owner: 5, key: 1, id: 1)); // recovery on PC -> support = true
        pcList.Apply(Add(owner: 5, key: 2, id: 2)); // positive buff on PC -> support = true
        pcList.Apply(Add(owner: 5, key: 3, id: 3)); // debuff on PC -> support = false
        pcList.Apply(Add(owner: 5, key: 4, id: 4)); // ignoreOptimalHide -> support = true
        pcList.UpdateEffects();

        Assert.That(pcFx.Log, Does.Contain(("insert", "heal_start.xml", 5, 77, true)));
        Assert.That(pcFx.Log, Does.Contain(("keep", "heal_keep.xml", 5, 77, true)));
        Assert.That(pcFx.Log, Does.Contain(("insert", "buff_start.xml", 5, 77, true)));
        Assert.That(pcFx.Log, Does.Contain(("keep", "buff_keep.xml", 5, 77, true)));
        Assert.That(pcFx.Log, Does.Contain(("insert", "debuff_start.xml", 5, 77, false)));
        Assert.That(pcFx.Log, Does.Contain(("keep", "debuff_keep.xml", 5, 77, false)));
        Assert.That(pcFx.Log, Does.Contain(("insert", "important_start.xml", 5, 77, true)));
        Assert.That(pcFx.Log, Does.Contain(("keep", "important_keep.xml", 5, 77, true)));

        // Positive buff on an NPC is NOT a party support buff (unless recovery or ignoreOptimalHide)
        var npcFx = new SupportRecordingBuffFx();
        var npcList = new AdditionalBuffList(Lookup) { Effects = npcFx, OwnerIsNpc = true };
        npcList.Apply(Add(owner: 90, key: 1, id: 2));
        npcList.UpdateEffects();
        Assert.That(npcFx.Log, Does.Contain(("insert", "buff_start.xml", 90, 77, false)));
        Assert.That(npcFx.Log, Does.Contain(("keep", "buff_keep.xml", 90, 77, false)));
    }

    [Test]
    public void RemoteTagMagicsPopulateOwnerIdAndSkillIdOnSceneAndEndEffects()
    {
        var skillDoc = XDocument.Parse(
            "<ms2><skill id=\"10400161\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + "<attack point=\"Hit_01\" targetCount=\"1\" attackMethodType=\"1\" magicPathID=\"600\">"
            + "<range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" applyTarget=\"2\"/>"
            + "<arrow nonTarget=\"1\" collision=\"25,100,15\" collisionAdd=\"0,25,15\" effect=\"fx_projectile.xml\" effectRemain=\"fx_end.xml\"/></attack>"
            + "</motion></level></skill></ms2>");
        var table = new SkillDataTable(() => new[] { skillDoc }, (e, n, _) => e.Elements(n).ToList());
        var skill = table.GetSkillData(10400161);
        var attack = skill.GetLevelData(1).Motions[0].Attacks[0];

        var paths = new MagicPathTable(XDocument.Parse(
            "<ms2><type id=\"600\"><move vel=\"600\" distance=\"600\"/></type></ms2>"));

        const int ownerId = 777;
        var objects = new[]
        {
            new HitCandidate { Id = ownerId, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1 },
        };
        var owner = new MagicOwner(Vector3.Zero, 0, false, false, false, Pc: true);
        var pkt = new SkillDamage
        {
            Mode = 0, OwnerId = ownerId, CastUid = 42, Motion = 0, AttackPoint = 0,
            Position = new Vector3S(0, 0, 0), MagicDirection = new Vector3(0, -1, 0),
            FromServer = true,
            Projectiles = new List<SkillDamageTarget> { new(99, 0, 0, Array.Empty<SkillDamageLink>()) },
        };

        var magics = new RemoteTagMagics();
        int made = magics.OnDamage(pkt, skill, attack, paths, 1000, null, objects);
        Assert.That(made, Is.EqualTo(1));

        var scenes = new List<MagicSceneEffect>();
        var ends = new List<MagicEndEffect>();
        magics.Tick(ownerId, inSkill: true, nowMs: 1200, owner, objects, () => 0, null, ends);
        magics.SceneEffects(ownerId, scenes);
        Assert.That(scenes, Has.Count.EqualTo(1));
        Assert.That(scenes[0].OwnerId, Is.EqualTo(ownerId));
        Assert.That(scenes[0].SkillId, Is.EqualTo(10400161));
        Assert.That(scenes[0].File, Is.EqualTo("fx_projectile.xml"));

        // Advance past flight end (600 / 600 = 1.0 s)
        magics.Tick(ownerId, inSkill: true, nowMs: 2500, owner, objects, () => 0, null, ends);
        Assert.That(ends, Has.Count.EqualTo(1));
        Assert.That(ends[0].OwnerId, Is.EqualTo(ownerId));
        Assert.That(ends[0].SkillId, Is.EqualTo(10400161));
        Assert.That(ends[0].File, Is.EqualTo("fx_end.xml"));
    }
}
