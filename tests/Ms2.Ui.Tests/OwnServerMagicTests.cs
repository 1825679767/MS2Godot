using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CSceneStateGame::FUN_14171c1d0 (scenestategame.cpp:5511) for the local player's own SkillDamage mode 0
/// (<see cref="OwnTagMagics.AddServer"/>): the server's own fire of a region or a bounce (bServer) makes the player's magics,
/// which send no hit (m_n530 1, FUN_141464410 0) but register their boxes (FUN_141462490), so a breakable object beside a
/// later target takes its Breakable request. Client space: z up.
/// </summary>
[DataFixture]
public class OwnServerMagicTests
{
    const int Self = 5, A = 7, B = 8, T = 1000;

    static readonly MagicOwner Owner = new(Vector3.Zero, 0, true, false, false, Pc: true);

    static HitCandidate Npc(int id, float x, float y) => new()
    {
        Id = id, Position = new(x, y, 0), Body = SkillHit.PlayerBody(new(x, y, 0), 0), Kind = HitKind.Npc, Hp = 1,
    };

    static HitCandidate Me() => new()
    {
        Id = Self, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1,
    };

    static HitCandidate[] Objects() => new[] { Npc(A, 0, -300), Npc(B, 600, -300), Me() };

    static (SkillData Skill, SkillAttackData Attack) Skill(string attack, string arrow, string range = "applyTarget=\"1\"")
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + $"<attack point=\"Hit_01\" targetCount=\"1\" magicPathID=\"600\" {attack}><range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" {range}/>"
            + $"<arrow {arrow}/></attack></motion></level></skill></ms2>");
        var s = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList()).GetSkillData(100);
        return (s, s.GetLevelData(1).Motions[0].Attacks[0]);
    }

    static MagicPathTable Paths(string move) => new(XDocument.Parse($"<ms2><type id=\"600\"><move {move}/></type></ms2>"));

    const string Flight = "vel=\"1000\" distance=\"2000\"";
    const string Bounce = "bounceType=\"1\" bounceCount=\"2\" collision=\"60,60,60\"";

    /// <summary>A root on <see cref="A"/> and its bounce to <see cref="B"/>, as a region's fire sends it: no cast id.</summary>
    static SkillDamage Packet(bool server = true) => new()
    {
        Mode = 0, OwnerId = Self, SkillId = 100, Level = 1, CastUid = 0, Motion = 0, AttackPoint = 0,
        Position = new Vector3S(0, 0, 0), MagicDirection = new Vector3(0, -1, 0), FromServer = server,
        Projectiles = new List<SkillDamageTarget> { new(1, A, 0, new[] { new SkillDamageLink(2, B, 1, 0) }) },
    };

    static BreakableObjects Box(string name, string at)
    {
        var flat = new FlatModel { Name = "MS2BreakableNIF" };
        flat.Mixins.Add("MS2Breakable");
        flat.Mixins.Add("Mesh");
        flat.Props["Enabled"] = "True";
        flat.Props["reactionArrow"] = "True";
        var raw = new XEntity { Id = name, ModelName = flat.Name, Name = name };
        raw.Props["Position"] = at;
        raw.Props["ShapeDimensions"] = "100, 100, 150";
        var b = new BreakableObjects { Pick = n => n - 1 };
        b.AttachField(new[] { new FieldEntity { Raw = raw, Flat = flat } });
        return b;
    }

    /// <summary>What a run of the magics put out.</summary>
    sealed class Out
    {
        public readonly List<SkillHitRequest> Sends = new();
        public readonly List<SkillSplashRequest> Splashes = new();
        public readonly List<MagicEndEffect> Effects = new();
        public readonly List<MagicHitSound> Sounds = new();
        public readonly List<BreakableRequest> Breaks = new();
        public int Registered;
    }

    static Out Run(OwnTagMagics magics, HitCandidate[] objects, BreakableObjects boxes = null, int until = 4000, int step = 20)
    {
        var o = new Out();
        var pass = new TombTagPass();
        var hits = new List<BreakableHit>();
        for (int now = T; now <= T + until && magics.Count > 0; now += step)
        {
            o.Registered += magics.Tick(now, 0, Owner, objects, null, pass, o.Sends, () => 0, null, false, null, o.Splashes, o.Effects, o.Sounds);
            pass.RunMarkers(boxes, hits);
            foreach (var h in hits) o.Breaks.Add(h.Request);
            pass.End();
        }
        return o;
    }

    [Test]
    public void ABoxBesideTheLaterTargetOfTheOwnBounceTakesItsBreakableRequest()
    {
        var (skill, attack) = Skill("attackMethodType=\"1\" brokenOffence=\"1\" cubeMagicPathID=\"9\"", Bounce);
        var m = new OwnTagMagics();
        Assert.That(m.AddServer(Packet(), skill, attack, T, Paths(Flight), null, Objects()), Is.EqualTo(2), "the root and its link");
        var o = Run(m, Objects(), Box("box1", "600, -300, 0"));
        Assert.That(o.Breaks, Is.EqualTo(new[] { new BreakableRequest("box1", 0, 100, 1, 0, 0) }), "once, with the packet's ids");
        Assert.That((o.Sends.Count, o.Splashes.Count, o.Sounds.Count), Is.EqualTo((0, 0, 0)),
            "FUN_141464410 is 0 for a magic from a packet: no hit, no end splash, no hit sound");
        Assert.That(m.Count, Is.EqualTo(0), "the chain ended");
    }

    [Test]
    public void TheEchoOfTheOwnAttackMakesNothing()
    {
        // FUN_1417ecce0 made them at the attack and set the record's m_nA0 (stateskill.cpp:1326): no spCast, no bServer
        var (skill, attack) = Skill("attackMethodType=\"1\" brokenOffence=\"1\"", Bounce);
        var m = new OwnTagMagics();
        Assert.That(m.AddServer(Packet(server: false), skill, attack, T, Paths(Flight), null, Objects()), Is.EqualTo(0));
        Assert.That(m.AddServer(Packet(), skill, null, T, Paths(Flight), null, Objects()), Is.EqualTo(0), "an attack the tables lack");
        var other = Packet();
        other.Mode = 1;
        Assert.That(m.AddServer(other, skill, attack, T, Paths(Flight), null, Objects()), Is.EqualTo(0));
        Assert.That(m.Count, Is.EqualTo(0));
    }

    [Test]
    public void ARecordThatIsNoArrowNeitherHitsNorRegisters()
    {
        // FUN_141464d00 returns before m_n1CC and m_spVal without FUN_141464410, so FUN_141462490 hands on no area
        var (skill, attack) = Skill("attackMethodType=\"0\" brokenOffence=\"1\" cubeMagicPathID=\"9\"", "nonTarget=\"1\" effectRemain=\"Eff/remain.xml\"");
        var paths = Paths("lifeTime=\"0.2\" destroyTime=\"0.1\"");
        var near = new[] { Npc(A, 0, -60), Me() };
        var m = new OwnTagMagics();
        Assert.That(m.AddServer(Packet(), skill, attack, T, paths, null, near), Is.EqualTo(2));
        var o = Run(m, near, Box("box1", "0, -60, 0"));
        Assert.That((o.Registered, o.Breaks.Count, o.Sends.Count, o.Splashes.Count, o.Sounds.Count), Is.EqualTo((0, 0, 0, 0, 0)));
        Assert.That(o.Effects.Select(e => e.File), Has.Some.EqualTo("Eff/remain.xml"), "it still ends as the player's");
        Assert.That(m.Count, Is.EqualTo(0));
        // the same record of the own cast hits, registers and splashes as before
        m.Add(skill, attack, new CastRecord { CastId = 9 }, Packet().Projectiles, T, paths, _ => Vector3.Zero, ownerId: Self, objects: near);
        o = Run(m, near, Box("box1", "0, -60, 0"));
        Assert.That((o.Breaks.Count, o.Sends.Count > 0, o.Splashes.Count > 0, o.Sounds.Count > 0), Is.EqualTo((1, true, true, true)));
    }

    [Test]
    public void ADirectHitDoesNotStopTheServersArrow()
    {
        // m_map1D8 stays empty without the send, so the count never ends the flight: it goes on to its target's point
        var (skill, attack) = Skill("attackMethodType=\"1\" brokenOffence=\"1\"", "nonTarget=\"1\" collision=\"60,60,60\"");
        var paths = Paths(Flight + " direction=\"0,1,0\"");
        var one = new SkillDamage
        {
            Mode = 0, OwnerId = Self, SkillId = 100, Level = 1, MagicDirection = new Vector3(0, -1, 0), FromServer = true,
            Projectiles = new List<SkillDamageTarget> { new(1, 0, 0, Array.Empty<SkillDamageLink>()) },
        };
        int Ticks(Action<OwnTagMagics> add)
        {
            var m = new OwnTagMagics();
            add(m);
            Assert.That(m.Count, Is.EqualTo(1));
            return Run(m, Objects()).Registered;
        }
        int cast = Ticks(m => m.Add(skill, attack, new CastRecord { CastId = 9 }, one.Projectiles, T, paths, _ => Vector3.Zero, ownerId: Self, objects: Objects()));
        int server = Ticks(m => m.AddServer(one, skill, attack, T, paths, null, Objects()));
        Assert.That(server, Is.GreaterThan(cast), $"registered {server} ticks, the own cast's {cast}");
    }

    [Test]
    public void APiercingIntervalSplashesAndSendsNoHit()
    {
        // FUN_141466da0 (magicdata.cpp:2378) has no FUN_141464410 test
        var (skill, attack) = Skill("attackMethodType=\"1\" cubeMagicPathID=\"9\"", "bounceType=\"3\" bounceCount=\"5\" nonTarget=\"1\" collision=\"60,60,60\"");
        var m = new OwnTagMagics();
        m.AddServer(Packet(), skill, attack, T, Paths(Flight + " piercingAttackInterval=\"100\""), null, Objects());
        var o = Run(m, Objects(), until: 250);
        Assert.That(o.Splashes.Count, Is.EqualTo(2), "two intervals in 250 ms");
        Assert.That((o.Splashes[0].CastId, o.Sends.Count, o.Sounds.Count), Is.EqualTo((0L, 0, 0)));
    }

    [Test]
    public void ABounceOffPlaysTheHitSoundWithItsEffect()
    {
        // magicdata.cpp:2008: without FUN_141464410 PlayHitEffects runs after the effect, for object kind 1, when the throttle let it go
        var (skill, attack) = Skill("attackMethodType=\"1\"", "collision=\"60,60,60\"");
        attack.EffectHit = "Eff/hit.xml";
        var enemy = Npc(A, 0, -300);
        enemy.Kind = HitKind.Pc; enemy.Hp = 100; enemy.Invincible = 2;
        var objects = new[] { enemy, Me() };
        var m = new OwnTagMagics();
        var d = Packet();
        d.Projectiles = new List<SkillDamageTarget> { new(1, A, 0, Array.Empty<SkillDamageLink>()) };
        m.AddServer(d, skill, attack, T, Paths(Flight), null, objects);
        var o = Run(m, objects, step: 100);
        Assert.That((o.Effects.Count(e => e.File == "Eff/hit.xml"), o.Sounds.Count, o.Sends.Count), Is.EqualTo((1, 1, 0)));
    }

    [Test]
    public void TheMagicsGoWithTheListTheFieldChangeEmpties()
    {
        // HudScene.SwapField empties the own magics: no box of the old field's in the new one, no link left to start
        var (skill, attack) = Skill("attackMethodType=\"1\" brokenOffence=\"1\"", Bounce);
        var m = new OwnTagMagics();
        m.AddServer(Packet(), skill, attack, T, Paths(Flight), null, Objects());
        Assert.That(m.AnyDue(T, 0), Is.True);
        m.Clear();
        Assert.That((m.Count, m.AnyDue(T + 100, 0), Run(m, Objects()).Registered), Is.EqualTo((0, false, 0)));
    }

    /// <summary>
    /// Whole list: every skill attack with a path row, as the server's own fire for the local player (a root and a bounce).
    /// Its magics are as many as another player's and as the own cast's, none sends a hit, only an arrow with brokenOffence
    /// registers a box, and only a piercing interval splashes; the echo without bServer makes none. The skills an attack or an
    /// effect starts as a region (actionSkill, a GMS2 conditionSkill splash 1, an additional effect's Skill) are counted apart:
    /// those whose arrows break boxes are what the player gains.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryServerFireMakesTheMagicsAndSendsNoHit(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var tables = GameTables.Shared(packs, "en");
        var paths = tables.MagicPaths;
        var regions = Regions(packs);
        var objects = Objects();
        int attacks = 0, made = 0, breaking = 0, piercing = 0;
        var gained = new SortedSet<uint>();
        var bad = new List<string>();
        foreach (var skill in tables.Skills.Skills.Values)
        foreach (var level in skill.Levels)
        for (int mo = 0; mo < level.Motions.Count; mo++)
        for (int at = 0; at < level.Motions[mo].Attacks.Count; at++)
        {
            var a = level.Motions[mo].Attacks[at];
            if (paths.Get(a.MagicPathId, 0) == null) continue;
            attacks++;
            string what = $"{skill.Id}/{level.Level}/{mo}/{at}";
            SkillDamage D(bool server)
            {
                var d = Packet(server);
                d.SkillId = (int)skill.Id; d.Level = (short)level.Level; d.Motion = (byte)mo; d.AttackPoint = (byte)at;
                return d;
            }
            var m = new OwnTagMagics();
            if (m.AddServer(D(false), skill, a, T, paths, null, objects) != 0) bad.Add($"{what}: the own echo made a magic");
            int n = m.AddServer(D(true), skill, a, T, paths, null, objects);
            int own = new OwnTagMagics().Add(skill, a, new CastRecord { CastId = 9 }, D(true).Projectiles, T, paths, _ => Vector3.Zero,
                ownerId: Self, objects: objects);
            if (n != own) bad.Add($"{what}: made {n}, an own cast {own}");
            if (n == 0) continue;
            made++;
            var o = Run(m, objects, step: 50);
            bool arrow = a.ArrowRecord && skill.MagicControlEnable != 2, pierce = arrow && a.Arrow.BounceType is 3 or 4;
            if (o.Sends.Count != 0) bad.Add($"{what}: {o.Sends.Count} hits sent");
            if (o.Sounds.Count != 0) bad.Add($"{what}: {o.Sounds.Count} hit sounds");
            if (o.Splashes.Count != 0 && !(pierce && a.CubeMagicPathId != 0)) bad.Add($"{what}: {o.Splashes.Count} splashes");
            if (o.Registered != 0 && !(arrow && a.BrokenOffence != 0)) bad.Add($"{what}: registered, method {a.AttackMethodType} brokenOffence {a.BrokenOffence}");
            if (o.Splashes.Count != 0) piercing++;
            if (o.Registered == 0) continue;
            breaking++;
            if (regions.Contains(skill.Id)) gained.Add(skill.Id);
        }
        TestContext.Out.WriteLine($"{env}: attacks with a path row {attacks}, made {made}, breaking boxes {breaking}, piercing splashes {piercing}, "
            + $"region skills {regions.Count}, region skills that break boxes {gained.Count}: {string.Join(" ", gained)}; wrong {bad.Count}");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(gained, Has.Some.EqualTo(10900226u), "Storm Whip's region");
    }

    /// <summary>The skills the data starts as a region: each attack's actionSkill (KMS) or conditionSkill splash 1 (GMS2) and
    /// each additional effect level's Skill rows.</summary>
    static HashSet<uint> Regions(PackSet packs)
    {
        var ids = new HashSet<uint>();
        var chain = new[] { "skilldata/", "skill/", "additional/", "additionaleffect/" };
        foreach (var file in packs.List("Xml").Where(f => chain.Any(c => f.StartsWith(c, StringComparison.OrdinalIgnoreCase))))
            foreach (var e in PackXml.Parse(packs.Read("Xml", file)).Descendants())
            {
                string name = e.Name.LocalName;
                if (name != "actionSkill" && name != "splashSkill" && name != "Skill" && !(name == "conditionSkill" && (string)e.Attribute("splash") == "1")) continue;
                foreach (var part in ((string)e.Attribute("skillID") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (uint.TryParse(part, out uint id) && id != 0) ids.Add(id);
            }
        return ids;
    }
}
