using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// G04 — NPC core fields (D3, C9-C13): GMS2 keeps shadow/speed in &lt;environment&gt;&lt;shadow&gt;/&lt;speed&gt; (read), the talk and
/// shop flags on &lt;basic&gt;, sight/corpse in their own children and &lt;lookattarget&gt; (all read).
/// Fixtures: gms/npc/22/00/22000052.xml (env EliteRenewal: shadow 380, speed 250/500, sight 400/300/0,
/// talkAni 1, hitImmune 99, npcAttackGroup 1, regenEffect BG/Common/Eff_Test_Regen.xml, corpse hitAble 0,
/// lookAtMyPCWhenTalking 0, useTalkMotion 1) and kms/npcdata/220.xml (the same values on &lt;model&gt;).
/// </summary>
[DataFixture]
public class RcG04NpcCoreFieldsTests
{
    [Test]
    [GameData("kms")]
    public void TheKmsNpcKeepsItsModelShadowAndSpeeds()
    {
        using var packs = new PackSet(DataSets.Dir());
        var r = new NpcTable(packs).Find(22000052);
        Assert.That(r, Is.Not.Null, "kms/npcdata/220.xml npc 22000052");
        Assert.That((r.ShadowScale, r.WalkSpeed, r.RunSpeed, r.RotationSpeed), Is.EqualTo((380f, 250f, 500f, 720f)));
    }

    // the turn cap: 0 makes NpcLayer.Turn leave the npc at its spawn yaw whatever the sync blocks say
    [Test]
    [GameData("gms2")]
    public void TheGms2NpcReadsShadowAndSpeeds()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new NpcTable(packs);
        var r = t.Find(22000052);
        Assert.That(r, Is.Not.Null, "gms/npc/22/00/22000052.xml npc 22000052");
        Assert.That((r.ShadowScale, r.WalkSpeed, r.RunSpeed, r.RotationSpeed), Is.EqualTo((380f, 250f, 500f, 720f)),
            "<shadow scale=\"380\"> <speed rotation=\"720\" walk=\"250\" run=\"500\">");
        // gms/npc/11/00/11000169.xml, the Tria guard the town's spawn points place: <speed rotation="500" walk="120" run="0">
        Assert.That(t.Find(11000169)?.RotationSpeed, Is.EqualTo(500f));
        Assert.That(t.Rows.Count(n => n.RotationSpeed > 0), Is.GreaterThan(DataSets.IsLaterGms2Build(packs) ? 7000 : 9000), "the npcs that turn (9,764 in the 2021 data, 7,391 in the later build, whose features gate more npcs off)");
    }

    // the talk look: GMS2's <lookattarget> and the KMS row's environment attributes give the same values
    // The two flags are the picked environment's (CNpcData::Load, npcdata.cpp:776, FUN_14028f8d0; CNpcData::LoadXml,
    // npcdata.cpp:1496-1497, XmlGetAttr's bool, true when absent). An npc whose environments are all of another locale or a
    // disabled feature (the feature="Develop" npcs) has no row at all, so the number of rows with a flag off follows the
    // pick, not a fixed count. GMS2's files keep the flags on <lookattarget>; the environment's own attribute wins.
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_KMS2_DEV_DATA")]
    [GameData]
    public void TheNpcReadsItsTalkLook(string data)
    {
        using var packs = new PackSet(DataSets.DirOf(data));
        var t = new NpcTable(packs);
        var r = t.Find(22000052);
        Assert.That(r, Is.Not.Null, "npc 22000052");
        Assert.That((r.LookAtMyPcWhenTalking, r.UseTalkMotion), Is.EqualTo((false, true)), "lookAtMyPCWhenTalking 0, useTalkMotion 1");
        // the oracle: the raw npc xmls, the last file holding an available environment wins the id
        var wanted = new Dictionary<int, (bool Look, bool Motion)>();
        foreach (var (id, n) in NpcRowEnvironmentSweepTests.Npcs(packs))
        {
            if (Ms2.Ui.FeatureElements.SelectEnvironment(packs, n) is not { } env) continue;
            var look = env.Element("lookattarget");
            wanted[id] = (Flag(env, look, "lookAtMyPCWhenTalking"), Flag(env, look, "useTalkMotion"));
        }
        var failed = new List<string>();
        foreach (var (id, w) in wanted)
        {
            var row = t.Find(id);
            if (row == null) failed.Add($"{id}: no row");
            else if ((row.LookAtMyPcWhenTalking, row.UseTalkMotion) != w) failed.Add($"{id}: ({row.LookAtMyPcWhenTalking}, {row.UseTalkMotion}) want {w}");
        }
        TestContext.Out.WriteLine($"{data}: {wanted.Count} npcs with an environment, {t.Rows.Count()} rows, {wanted.Count(p => !p.Value.Look)} look off, " +
            $"{wanted.Count(p => !p.Value.Motion)} talk motion off, {failed.Count} fail");
        Assert.That(t.Rows.Count(), Is.EqualTo(wanted.Count), "a row for every npc that has an available environment, and no other");
        Assert.That(failed, Is.Empty, string.Join("\n", failed.Take(20)));
        // not a vacuous oracle: the data turns each flag off somewhere (npc 22000052 above turns the look off)
        Assert.That(wanted.Count(p => !p.Value.Motion), Is.GreaterThan(0), "some npc turns the talk motion off");
    }

    /// <summary>The picked environment's attribute, the GMS2 &lt;basic&gt; child's when it has none (NpcTable.ParseRow merges it).</summary>
    static string EnvAttr(XElement env, string name) => (string)env.Attribute(name) ?? (string)env.Element("basic")?.Attribute(name);

    /// <summary>XmlGetAttr's bool (TiXmlElement::QueryBoolAttribute): true / yes / 1 and false / no / 0 in any case, anything else
    /// leaves the value; null when the attribute is absent or unreadable.</summary>
    static bool? QueryBool(string v) =>
        v == null ? null
        : v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v == "1" ? true
        : v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase) || v == "0" ? false
        : null;

    /// <summary>A talk flag: the environment's own, else GMS2's &lt;lookattarget&gt;, else true (the CNpcData default).</summary>
    static bool Flag(XElement env, XElement look, string name) =>
        QueryBool(EnvAttr(env, name)) ?? QueryBool((string)look?.Attribute(name)) ?? true;

    // the spawn effect: environment regenEffect, which StateSpawn plays when the spawn state shows the npc (statespawn.cpp:114-127).
    // NpcDataCli reads it off the picked environment (npcdatacli.cpp:175; CNpcData::Load, npcdata.cpp:776, FUN_14028f8d0), so an npc
    // whose environments are all of another locale or a disabled feature has no row and no effect: the number of rows with one
    // follows the pick, not a fixed count. Every row is checked against its npc xml (GMS2: the environment's own attribute, else its <basic>).
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_KMS2_DEV_DATA")]
    [GameData]
    public void TheNpcReadsItsRegenEffect(string data)
    {
        using var packs = new PackSet(DataSets.DirOf(data));
        var t = new NpcTable(packs);
        Assert.That(t.Find(22000052)?.RegenEffect, Is.EqualTo("BG/Common/Eff_Test_Regen.xml"));
        // the oracle: the raw npc xmls, the last file holding an available environment wins the id
        var wanted = new Dictionary<int, string>();
        foreach (var (id, n) in NpcRowEnvironmentSweepTests.Npcs(packs))
            if (Ms2.Ui.FeatureElements.SelectEnvironment(packs, n) is { } env) wanted[id] = EnvAttr(env, "regenEffect");
        var failed = new List<string>();
        foreach (var (id, w) in wanted)
        {
            var row = t.Find(id);
            if (row == null) failed.Add($"{id}: no row");
            else if (row.RegenEffect != w) failed.Add($"{id}: {row.RegenEffect ?? "none"} want {w ?? "none"}");
        }
        var with = t.Rows.Where(n => !string.IsNullOrEmpty(n.RegenEffect)).ToList();
        var paths = with.GroupBy(n => n.RegenEffect, System.StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToList();
        var effects = new EffectTable(packs);
        var missing = paths.Where(g => effects.Get(g.Key) == null).Select(g => $"{g.Key} ({g.Count()})").ToList();
        TestContext.Out.WriteLine($"{data}: {wanted.Count} npcs with an environment, {t.Rows.Count()} rows, {with.Count} with a regenEffect, {paths.Count} paths, " +
            $"{failed.Count} fail, {missing.Count} without an effect xml: " +
            string.Join(", ", paths.Take(12).Select(g => $"{g.Key} {g.Count()}")) + (missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : ""));
        Assert.That(t.Rows.Count(), Is.EqualTo(wanted.Count), "a row for every npc that has an available environment, and no other");
        Assert.That(failed, Is.Empty, string.Join("\n", failed.Take(20)));
        Assert.That(missing, Is.Empty, "every regenEffect names an effect xml");
    }

    // CNpcData::LoadXml (@0x1406cae60, npcdata.cpp:1448-1563): the groups, hitImmune, rotationDisabled and talkAni off the
    // environment (GMS2: its <basic>), the distances off <distance> as floats, hitAble off <corpse>
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    [GameData]
    public void TheNpcReadsItsSightCorpseGroupsAndTalk(string data)
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new NpcTable(packs);
        var r = t.Find(22000052);
        Assert.That(r, Is.Not.Null, "npc 22000052");
        Assert.That((r.ShadowScale, r.WalkSpeed, r.RunSpeed), Is.EqualTo((380f, 250f, 500f)));
        Assert.That((r.Avoid, r.Sight, r.SightHeightUp, r.SightHeightDown), Is.EqualTo((140f, 400f, 300f, 0f)),
            "<distance avoid=\"140\" sight=\"400\" sightHeightUP=\"300\">");
        Assert.That(r.TalkAni, Is.True, "talkAni=\"1\"");
        Assert.That((r.HitImmune, r.NpcAttackGroup, r.NpcDefenseGroup), Is.EqualTo((99, 1, 2)));
        Assert.That(r.RegenEffect, Is.EqualTo("BG/Common/Eff_Test_Regen.xml"));
        Assert.That(r.CorpseHitAble, Is.False, "<corpse hitAble=\"0\">");
        Assert.That(r.RotationDisabled, Is.False);
        // over every row: the sight is set on most npcs, and the groups, hitImmune and rotationDisabled on some
        int sight = t.Rows.Count(n => n.Sight > 0), attack = t.Rows.Count(n => n.NpcAttackGroup != 0), defense = t.Rows.Count(n => n.NpcDefenseGroup != 0),
            immune = t.Rows.Count(n => n.HitImmune != 0), fixedYaw = t.Rows.Count(n => n.RotationDisabled), lastSight = t.Rows.Count(n => n.CustomLastSightRadius > 0);
        TestContext.Out.WriteLine($"{data}: {t.Rows.Count()} rows; sight {sight}, attack group {attack}, defense group {defense}, hitImmune {immune}, rotationDisabled {fixedYaw}, customLastSightRadius {lastSight}");
        Assert.That(sight, Is.GreaterThan(1000));
        Assert.That(attack, Is.GreaterThan(0));
        Assert.That(defense, Is.GreaterThan(0));
        Assert.That(immune, Is.GreaterThan(0));
    }
}
