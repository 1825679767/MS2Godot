using System.Numerics;
using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The link magics (SkillDamage mode 8, CSceneStateGame::FUN_14171e9a0; <see cref="LinkMagics"/>) over the skills of MS2_DATA
/// and MS2_GMS2_DATA: every attack with a &lt;chain effect&gt; that a link takes (motion 0, attack 0) lays its beam from the
/// owner's fire node to the caster, both ends followed, as CMagic::FUN_141463960 does.
/// </summary>
[DataFixture]
public class LinkMagicTests
{
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static void Data()
    {
        if (tables != null) return;
        packs = TestData.Packs(DataSets.Dir());
        tables = GameTables.Shared(packs, "en");
    }

    const int OwnerId = 10, CasterId = 20;

    /// <summary>The world the link reads: the owner (there, dead, its node) and the caster (there, its object).</summary>
    sealed class World
    {
        public bool OwnerThere = true, OwnerDead, LocalOwner, CasterThere = true;
        public Vector3 Node = new(100f, 200f, 50f), CasterAt = new(400f, -300f, 0f);
        public HitCandidate Caster => new()
        {
            Id = CasterId, Position = CasterAt, Kind = HitKind.Pc, Body = SkillHit.PlayerBody(CasterAt, 0f),
        };
        public LinkMagics.Owner Owner(int id, string node) =>
            id == OwnerId && OwnerThere ? new(true, OwnerDead, Node, false, LocalOwner) : default;
        public bool CasterPoint(LinkMagics.Link l, Vector3 start, out Vector3 at)
        {
            at = CasterThere && l.Caster == CasterId ? LinkMagics.EndPoint(Caster, l, start) : default;
            return CasterThere && l.Caster == CasterId;
        }
    }

    static List<MagicRaySegment> Tick(LinkMagics links, World w, FieldSight sight = default)
    {
        var into = new List<MagicRaySegment>();
        links.Tick(w.Owner, w.CasterPoint, sight, into);
        return into;
    }

    /// <summary>Every attack with a &lt;chain effect&gt;, and the chain effects the skill files hold as text.</summary>
    static (List<(SkillData Skill, SkillLevelData Level, int Motion, int Attack, SkillAttackData Data)> Parsed, SortedSet<string> Raw) ChainAttacks()
    {
        var parsed = new List<(SkillData, SkillLevelData, int, int, SkillAttackData)>();
        foreach (var s in tables.Skills.Skills.Rows.OrderBy(s => s.Id))
            foreach (var lv in s.Levels.OrderBy(l => l.Level))
                for (int m = 0; m < lv.Motions.Count; m++)
                    for (int a = 0; a < lv.Motions[m].Attacks.Count; a++)
                        if (lv.Motions[m].Attacks[a].ChainEffect.Length != 0) parsed.Add((s, lv, m, a, lv.Motions[m].Attacks[a]));
        var raw = new SortedSet<string>(StringComparer.Ordinal);
        var chain = new Regex("<chain\\s[^>]*effect=\"([^\"]+)\"", RegexOptions.CultureInvariant);
        foreach (var f in GameTables.SkillFiles(packs))
            foreach (Match x in chain.Matches(Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", f))))
                raw.Add(x.Groups[1].Value);
        return (parsed, raw);
    }

    /// <summary>
    /// The whole list: each &lt;chain effect&gt; the files hold is parsed (<see cref="SkillAttackData.ChainEffect"/>), and each
    /// such attack at motion 0, attack 0 makes a link (its magic path's row 0, the default id 0 for none) whose beam goes
    /// from the owner's fire node (<see cref="OwnTagMagics.StartPoint"/>) to the caster's point and follows both; the
    /// tag's second create makes none; the destroy takes it out; the owner's death keeps the last points; the caster gone
    /// empties the list and back fills it.
    /// </summary>
    [Test, GameData]
    public void EveryChainEffectAttackLaysItsBeamFromTheOwnerToTheCaster()
    {
        Data();
        var (parsed, raw) = ChainAttacks();
        var linkable = parsed.Where(x => x.Motion == 0 && x.Attack == 0).ToList();
        TestContext.Progress.WriteLine($"link magics ({DataSets.Name}): {parsed.Count} chain effect attacks in " +
            $"{parsed.Select(x => x.Skill.Id).Distinct().Count()} skills, {linkable.Count} at motion 0 attack 0; " +
            $"{raw.Count} chain effects in the files: " + string.Join(", ", linkable.Select(x => $"{x.Skill.Id}/{x.Level.Level} {x.Data.ChainEffect}")));
        Assert.That(parsed.Select(x => x.Data.ChainEffect).Distinct().OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(raw),
            "every chain effect in the skill files is parsed");
        if (DataSets.Name == "kms")
            Assert.That(linkable.Select(x => x.Skill.Id).Distinct(), Is.EquivalentTo(new uint[] { 50003111, 50101700, 50101800 }));

        long tag = 1;
        foreach (var (skill, level, _, _, attack) in linkable)
        {
            string what = $"{skill.Id}/{level.Level}";
            var links = new LinkMagics();
            var w = new World();
            var link = links.Create(tag, skill, level.Level, OwnerId, CasterId, tables.MagicPaths, id => id == OwnerId);
            Assert.That(link, Is.Not.Null, what);
            Assert.That(link.Row, Is.EqualTo(tables.MagicPaths.Get(attack.MagicPathId, 0)), $"{what}: the magic path's row 0");
            Assert.That(links.Create(tag, skill, level.Level, OwnerId, CasterId, tables.MagicPaths, _ => true), Is.Null, $"{what}: FindModel keeps the tag's");
            Assert.That(links.Create(tag + 1, skill, level.Level, OwnerId + 1, CasterId, tables.MagicPaths, id => id == OwnerId), Is.Null,
                $"{what}: no owner, no magic (CMagic::Init)");

            var segs = Tick(links, w);
            bool shown = !attack.ArrowRecord;
            Assert.That(segs.Count, Is.EqualTo(shown ? 1 : 0), $"{what}: the beam (an arrow record lays none)");
            if (!shown) { tag++; continue; }
            var start = OwnTagMagics.StartPoint(link.Row, Vector3.Zero, w.Node);
            var end = w.CasterAt + OwnTagMagics.Extent(w.Caster);
            Assert.That((segs[0].File, segs[0].Slot, segs[0].From, segs[0].To, segs[0].At), Is.EqualTo((attack.ChainEffect, 0, start, end, start)), what);

            w.Node += new Vector3(30f, -20f, 5f);
            w.CasterAt += new Vector3(-50f, 70f, 10f);
            segs = Tick(links, w);
            start = OwnTagMagics.StartPoint(link.Row, Vector3.Zero, w.Node);
            end = w.CasterAt + OwnTagMagics.Extent(w.Caster);
            Assert.That((segs[0].From, segs[0].To), Is.EqualTo((start, end)), $"{what}: both ends followed");

            w.OwnerDead = true;
            w.Node += new Vector3(80f, 0, 0);
            segs = Tick(links, w);
            Assert.That((segs[0].From, segs[0].To), Is.EqualTo((start, end)), $"{what}: a dead owner keeps the points");
            w.OwnerDead = false;

            w.CasterThere = false;
            segs = Tick(links, w);
            Assert.That(segs.Count == 1 && segs[0].From == segs[0].To, Is.True, $"{what}: the caster gone empties the list");
            w.CasterThere = true;
            segs = Tick(links, w);
            Assert.That(segs[0].From, Is.Not.EqualTo(segs[0].To), $"{what}: the caster back fills it");

            Assert.That(links.Destroy(tag), Is.True);
            Assert.That(Tick(links, w), Is.Empty, $"{what}: DestroyModel");
            Assert.That(links.Destroy(tag), Is.False);
            tag++;
        }
    }

    /// <summary>
    /// The first frame (m_n280) alone may spawn the beam: with no caster then it never shows, nor with a start outside the
    /// sight range (but for the local player's own); the owner gone takes the model out (CMagicModel::Update's RemoveModel);
    /// an unknown level makes no record.
    /// </summary>
    [Test, GameData]
    public void TheBeamSpawnsOnItsFirstFrameAndGoesWithItsOwner()
    {
        Data();
        var first = ChainAttacks().Parsed.FirstOrDefault(x => x.Motion == 0 && x.Attack == 0 && !x.Data.ArrowRecord);
        if (first.Skill == null) Assert.Ignore($"no link magic attack in {DataSets.Name}");
        var (skill, level) = (first.Skill, first.Level.Level);
        LinkMagics Made(out LinkMagics.Link l)
        {
            var links = new LinkMagics();
            l = links.Create(7, skill, level, OwnerId, CasterId, tables.MagicPaths, _ => true);
            return links;
        }

        var w = new World { CasterThere = false };
        var a = Made(out var la);
        Assert.That(Tick(a, w), Is.Empty);
        w.CasterThere = true;
        Assert.That(Tick(a, w), Is.Empty, "no caster at the first frame: never spawned");
        Assert.That((la.Started, la.Spawned), Is.EqualTo((true, false)));

        var far = new FieldSight(500f, w.Node + new Vector3(2000f, 0, 0));
        Assert.That(Tick(Made(out _), w, far), Is.Empty, "the start outside the sight range");
        w.LocalOwner = true;
        Assert.That(Tick(Made(out _), w, far).Count, Is.EqualTo(1), "the local player's own is never culled");
        w.LocalOwner = false;

        var b = Made(out _);
        Assert.That(Tick(b, w).Count, Is.EqualTo(1));
        w.OwnerThere = false;
        Assert.That(Tick(b, w), Is.Empty, "the owner gone");
        Assert.That(b.Count, Is.EqualTo(0), "RemoveModel");

        Assert.That(new LinkMagics().Create(8, skill, 9999, OwnerId, CasterId, tables.MagicPaths, _ => true), Is.Null, "an unknown level");
    }
}
