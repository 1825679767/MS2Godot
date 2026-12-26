using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every region and splash skill on the data, through the own PC's record and reaction (<see cref="OwnHitRecords"/>, PC::vfunc_35):
/// the skills the maps place (the MS2RegionSkill entities, which take in the trigger skills a trigger's set_skill turns on,
/// as mode 5 records, and the cube props' skills as mode 6), and every skill an attack names as its splash (KMS
/// &lt;actionSkill&gt;, the per-skill files' &lt;conditionSkill splash="1"&gt;), which the field places as a region of its
/// own (mode 5). Each level's motion 0 attacks give an up push (a push with pushUpDistance), a side push (a push without
/// one) or no push, and each lands on the own PC as that kind.
/// </summary>
[DataFixture]
public class RegionSplashPushSweepTests
{
    const int Self = 500, Region = 9, Owner = 77;

    sealed class Body : IHitBody
    {
        public int ClientStateId { get; set; } = HitReaction.StateIdle;
        public bool StateTakesHits => true;
        public bool HitHasDuration { get; set; }
        public int HitPushPriority { get; set; }
        public PushControl Push { get; } = new();
        public Vector3 FieldPosition { get; set; } = new(100, 0, 0);
        public bool Riding => false;
        public int HoldTargetId => 0;
    }

    sealed class Field(SkillDamageTable table, int skill, short level) : IOwnHitField
    {
        public string NearestGrabNode(int ownerId, Vector3 pos) => null;
        public bool HolderRidesWithEventBuff2(int holderId) => false;
        public SkillAttackDamage AttackDamage(int skillId, short lv, int motion, int attack) => table.Get(skillId, lv, motion, attack);
        public bool ArrowRecord(int skillId, short lv, int motion, int attack) => false;
        public (Vector3 Pos, Vector3 Forward)? Owner(int objectId) => objectId != 0 ? (new Vector3(0, -100, 0), Vector3.UnitY) : null;
        public (int Skill, short Level)? RegionSkill(int regionId) => regionId == Region ? (skill, level) : null;
    }

    static IEnumerable<int> Ints(string list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out int v) ? v : 0);

    /// <summary>Every skill's splash children (skill, level) from the skill files, by parent skill id.</summary>
    static Dictionary<int, List<(int Skill, short Level)>> SplashChildren(PackSet packs)
    {
        var children = new Dictionary<int, List<(int, short)>>();
        var names = packs.List("Xml").Where(n => n.StartsWith("skilldata/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        bool perSkill = names.Count == 0;
        if (perSkill) names = packs.List("Xml").Where(n => PerSkillFile.Id(n) != null).ToList();
        foreach (var n in names)
        {
            string text = Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", n));
            if (perSkill) text = PerSkillFile.Wrap(n, text);
            XDocument doc;
            try { doc = XDocument.Parse(text.TrimStart('﻿')); } catch (System.Xml.XmlException) { continue; }
            foreach (var skill in doc.Root?.Elements("skill") ?? Enumerable.Empty<XElement>())
            {
                if (!int.TryParse((string)skill.Attribute("id"), out int id)) continue;
                foreach (var attack in skill.Descendants("attack"))
                foreach (var c in attack.Elements())
                {
                    bool splash = c.Name.LocalName == "actionSkill"
                        || c.Name.LocalName == "conditionSkill" && (string)c.Attribute("splash") is "1" or "true";
                    if (!splash) continue;
                    var ids = Ints((string)c.Attribute("skillID")).ToList();
                    var levels = Ints((string)c.Attribute("level")).ToList();
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (ids[i] == 0) continue;
                        short lv = (short)(i < levels.Count ? levels[i] : levels.Count > 0 ? levels[^1] : 1);
                        if (!children.TryGetValue(id, out var list)) children[id] = list = new();
                        if (!list.Contains((ids[i], lv))) list.Add((ids[i], lv));
                    }
                }
            }
        }
        return children;
    }

    sealed class Counts
    {
        public int Records, Up, Side, None, Unknown;
        public readonly List<string> Wrong = new(), Missing = new();
        public override string ToString() => $"{Records} attacks: {Up} up push, {Side} side push, {None} no push; {Unknown} skills without the level";
    }

    /// <summary>Each motion 0 attack of <paramref name="skill"/> at <paramref name="level"/> as a mode 5 or 6 record on the
    /// own PC, checked against its kind.</summary>
    static void Sweep(SkillDamageTable table, int mode, int skill, short level, string where, Counts c)
    {
        if (!table.HasLevel(skill, level)) { c.Unknown++; c.Missing.Add($"{skill} level {level}"); return; }
        for (int a = 0; a < 256; a++)
        {
            // OnSplashDamage builds its record with attack 0 only (scenestategame.cpp:5743): a mode 6 record never has another
            if (mode == 6 && a > 0) break;
            var attack = table.Get(skill, level, 0, a);
            if (attack == null) break;
            c.Records++;
            var target = new HitTarget(Self, new[] { new Hit(0, -10) }, new Vector3S(0, 0, 0), new Vector3(0, 1, 0));
            var d = mode == 5
                ? new SkillDamage { Mode = 5, OwnerId = Owner, RegionId = Region, AttackPoint = (byte)a, Targets = { target } }
                : new SkillDamage { Mode = 6, SkillId = skill, Level = level, Targets = { target } };
            var field = new Field(table, skill, level);
            var body = new Body();
            var data = new StateHitData();
            string id = $"{where} skill {skill} level {level} attack {a} (mode {mode})";
            if (!OwnHitRecords.TryRecord(d, target, field, out var record)) { c.Wrong.Add($"{id}: no record"); continue; }
            var change = OwnHitRecords.React(record, OwnHitRecords.Total(target), body, field, 0, false, false, 0, data, out _);
            int push = attack.GetPush(false);
            bool up = push != 0 && !HitReaction.NearlyZero(attack.PushUpDistance);
            if (push == 0) c.None++;
            else if (up) c.Up++;
            else c.Side++;
            // kind 6 runs along -forward of a zero rotation; kinds 1, 2, 4 and 5 have the record's position, direction or owner. Any other
            // kind the client has no case for (the Chinese data's skill 10500294 has 7): no push
            bool known = push is 1 or 2 or 4 or 5 or 6;
            bool expectRun = known && attack.PushDistance > 0f && attack.PushDuration > 0f;
            if (!known && body.Push.Running) c.Wrong.Add($"{id}: push {push} in the data, but a push runs");
            else if (expectRun && !(body.Push.Running && body.Push.Lift == up && change == HitReaction.Change.Hit))
                c.Wrong.Add($"{id}: push {push} up {attack.PushUpDistance}: running {body.Push.Running} lift {body.Push.Lift} {change}");
        }
    }

    [Test]
    [GameData]
    public void EveryRegionAndSplashSkillLandsAsItsPushKind()
    {
        var packs = new PackSet(DataSets.Dir());
        var table = GameTables.Shared(packs, "en").SkillDamage;
        var children = SplashChildren(packs);
        var flats = new FlatLibrary(packs);
        // the maps' placements
        var regions = new HashSet<(int, short)>();
        var cubes = new HashSet<(int, short)>();
        int maps = 0, unreadable = 0, regionEntities = 0, triggerEntities = 0, cubeEntities = 0, mapsWith = 0;
        bool spring = false;
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { unreadable++; continue; }
            maps++;
            bool any = false;
            foreach (var e in map.Entities)
            {
                bool region = e.HasMixin("MS2RegionSkill"), cube = e.HasMixin("MS2CubeProp");
                if (!region && !cube) continue;
                int skill = int.TryParse(e.Get("skillID"), out int s) ? s : 0;
                int level = int.TryParse(e.Get("skillLevel"), out int l) ? l : 0;
                if (skill <= 0 || (cube && level <= 0)) continue;
                any = true;
                if (region)
                {
                    regionEntities++;
                    if (e.HasMixin("MS2TriggerSkill")) triggerEntities++;
                    regions.Add((skill, (short)level));
                    if (name.StartsWith("61000007") && skill == 70000022) spring = true;
                }
                else { cubeEntities++; cubes.Add((skill, (short)level)); }
            }
            if (any) mapsWith++;
        }
        // the splashes the placed skills and every other skill's attacks name, followed to their own splashes
        var splashes = new HashSet<(int, short)>();
        var queue = new Queue<int>(regions.Select(r => r.Item1).Concat(cubes.Select(r => r.Item1)).Concat(children.Keys));
        var seen = new HashSet<int>();
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            if (!seen.Add(id) || !children.TryGetValue(id, out var list)) continue;
            foreach (var ch in list) { splashes.Add(ch); queue.Enqueue(ch.Skill); }
        }
        var placed = new Counts();
        var cubeCounts = new Counts();
        var splash = new Counts();
        foreach (var (s, l) in regions.OrderBy(r => r)) Sweep(table, 5, s, l, "region", placed);
        foreach (var (s, l) in cubes.OrderBy(r => r)) Sweep(table, 6, s, l, "cube", cubeCounts);
        foreach (var (s, l) in splashes.OrderBy(r => r)) Sweep(table, 5, s, l, "splash", splash);
        TestContext.Progress.WriteLine($"{maps} maps ({unreadable} unreadable), {mapsWith} with a region or cube skill; " +
            $"{regionEntities} region skill entities ({triggerEntities} trigger skills), {cubeEntities} cube skills");
        TestContext.Progress.WriteLine($"placed region skills: {regions.Count} skill levels, {placed}");
        TestContext.Progress.WriteLine($"cube skills: {cubes.Count} skill levels, {cubeCounts}");
        TestContext.Progress.WriteLine($"splash skills: {splashes.Count} skill levels, {splash}");
        TestContext.Progress.WriteLine("without the level: " + string.Join(", ", placed.Missing.Concat(cubeCounts.Missing).Concat(splash.Missing)));
        foreach (var w in placed.Wrong.Concat(cubeCounts.Wrong).Concat(splash.Wrong).Take(40)) TestContext.Progress.WriteLine("  " + w);
        Assert.That(spring, Is.True, "Spring Beach places the spring");
        Assert.That(splashes, Does.Contain((70000023, (short)1)), "the spring's splash");
        Assert.That(placed.Records + splash.Records, Is.GreaterThan(0));
        Assert.That(splash.Up, Is.GreaterThan(0));
        Assert.That(placed.Wrong.Concat(cubeCounts.Wrong).Concat(splash.Wrong), Is.Empty);
    }
}
