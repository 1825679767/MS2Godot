using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Field PvP: the PvP info feed (CPvPInfo, PC::vfunc_116), the name tag colour (PC::vfunc_53), the kill log dialog
/// UIPvPKillLogDialog (0x4ea0, by its own movie) and the pk zone notice of UISceneGamePlay::vfunc_58.
/// </summary>
[DataFixture]
public class PvpFieldTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    [Test]
    public void DeathRevivesInPlaceByPointOrFieldWithTheRightEntry()
    {
        // StateDead::vfunc_4 (statedead.cpp:113-127): a PvP point -> in place, entry = the PvP team; else a HasAutoRevivalType1 field
        // -> in place, entry = the constant; else the tomb.
        int cases = 0;
        foreach (int point in new[] { -1, 0, 1, 5, 101 })
            for (int team = 0; team < 256; team += 51)
                foreach (bool field in new[] { false, true })
                    foreach (int constant in new[] { 1, 2, 3 })
                    {
                        var pvp = new PvpInfo(point, (byte)team, 1);
                        bool inPlace = pvp.DiesInPlace(field, constant, out int entry);
                        string at = $"point {point} team {team} field {field} constant {constant}";
                        Assert.That(inPlace, Is.EqualTo(point > 0 || field), at);
                        if (point > 0) Assert.That(entry, Is.EqualTo(team), at + ": the PvP team is the entry");
                        else if (field) Assert.That(entry, Is.EqualTo(constant), at + ": the field constant is the entry");
                        cases++;
                    }
        Assert.That(cases, Is.EqualTo(5 * 6 * 2 * 3));
    }

    [Test]
    public void PvpPointIsTheTeamWhenSet()
    {
        Assert.That((new PvpInfo(0, 3, 1).HasPoint, new PvpInfo(0, 3, 1).PcTeam), Is.EqualTo((false, 1)), "no point: team 1");
        Assert.That((new PvpInfo(101, 0, 2).HasPoint, new PvpInfo(101, 0, 2).PcTeam), Is.EqualTo((true, 101)));
        Assert.That(new PvpInfo(-5, 0, 0).HasPoint, Is.False, "HasPvPPoint is point > 0");
    }

    [Test]
    public void HideAndSeekSidesComeAfterThePvpPointAndBeforeTheWaterGunTeam()
    {
        // PC::vfunc_116 (pc.cpp:4493-4499): in a hide-and-seek game (m_18) team 1 is 0xc9 and team 2 is 0xca; another team falls through
        var none = new PvpInfo(0, 0, 0);
        Assert.That(none.TeamWith(false, false, 0, hideAndSeekInGame: true, hideAndSeekTeam: 1), Is.EqualTo(0xc9));
        Assert.That(none.TeamWith(false, false, 0, hideAndSeekInGame: true, hideAndSeekTeam: 2), Is.EqualTo(0xca));
        Assert.That(none.TeamWith(true, true, 5, hideAndSeekInGame: true, hideAndSeekTeam: 1), Is.EqualTo(0xc9), "before the water gun team");
        Assert.That(none.TeamWith(true, true, 5, hideAndSeekInGame: true, hideAndSeekTeam: 0), Is.EqualTo(5), "no side: the water gun team");
        Assert.That(none.TeamWith(false, false, 0, hideAndSeekInGame: false, hideAndSeekTeam: 2), Is.EqualTo(1), "out of the game: no side");
        Assert.That(new PvpInfo(101, 0, 1).TeamWith(false, false, 0, hideAndSeekInGame: true, hideAndSeekTeam: 2), Is.EqualTo(101), "PvP point first");

        var seeker = new HitCandidate { Id = 1, Kind = HitKind.Pc, Team = none.TeamWith(false, false, 0, true, 1), PvPPoint = false };
        var hider = new HitCandidate { Id = 2, Kind = HitKind.Pc, Team = none.TeamWith(false, false, 0, true, 2), PvPPoint = false };
        var seeker2 = new HitCandidate { Id = 3, Kind = HitKind.Pc, Team = none.TeamWith(false, false, 0, true, 1), PvPPoint = false };
        Assert.That(SkillHit.PcHostile(seeker, hider, false), Is.True, "the two sides are hostile");
        Assert.That(SkillHit.PcHostile(seeker, seeker2, false), Is.False, "one side is friendly");
    }

    [Test]
    public void WaterGunBattleTeamAppliesBehindFeatureAndAfterPvpPoint()
    {
        // PC::vfunc_116 (pc.cpp:4490-4507): HasPvPPoint > feature 0x10e + WaterGunBattleInfo flag > 1
        var none = new PvpInfo(0, 0, 0);
        Assert.That(none.TeamWith(waterGunFeature: true, waterGunFlag: true, waterGunValue: 5), Is.EqualTo(5));
        Assert.That(none.TeamWith(waterGunFeature: false, waterGunFlag: true, waterGunValue: 5), Is.EqualTo(1), "feature 0x10e off");
        Assert.That(none.TeamWith(waterGunFeature: true, waterGunFlag: false, waterGunValue: 5), Is.EqualTo(1), "water gun flag false");
        Assert.That(new PvpInfo(101, 0, 1).TeamWith(waterGunFeature: true, waterGunFlag: true, waterGunValue: 5), Is.EqualTo(101), "PvP point takes priority");

        var red = new HitCandidate { Id = 1, Kind = HitKind.Pc, Team = none.TeamWith(true, true, 5), PvPPoint = none.HasPoint };
        var blue = new HitCandidate { Id = 2, Kind = HitKind.Pc, Team = none.TeamWith(true, true, 6), PvPPoint = none.HasPoint };
        var red2 = new HitCandidate { Id = 3, Kind = HitKind.Pc, Team = none.TeamWith(true, true, 5), PvPPoint = none.HasPoint };
        Assert.That(SkillHit.PcHostile(red, blue, false), Is.True, "different water gun teams are hostile");
        Assert.That(SkillHit.PcHostile(red, red2, false), Is.False, "same water gun team is friendly");
    }

    // the own field's kind (1 solo, 2 squad), the two party ids -> hostile
    [TestCase(0, 0L, 0L, false)]
    [TestCase(1, 0L, 0L, true)]
    [TestCase(1, 7L, 7L, true)]
    [TestCase(2, 7L, 7L, false)]
    [TestCase(2, 7L, 8L, true)]
    [TestCase(2, 0L, 0L, true)]
    public void ASurvivalFieldMakesEveryoneButTheSquadHostile(int kind, long own, long others, bool hostile)
    {
        var self = new HitCandidate { Id = 1, Kind = HitKind.Pc, Team = 1, PartyId = own, Survival = kind, Hp = 10 };
        var other = new HitCandidate { Id = 2, Kind = HitKind.Pc, Team = 1, PartyId = others, Survival = kind, Hp = 10 };
        Assert.That(SkillHit.PcHostile(self, other, false), Is.EqualTo(hostile));
        Assert.That(SkillHit.FilterTarget(self, other, 1, 0), Is.EqualTo(hostile), "a skill at enemies");
        Assert.That(SkillHit.PcHostile(self, self, false), Is.False, "never the player itself");
    }

    [Test]
    public void PvpPointsDecideHostilityOffPkFields()
    {
        static HitCandidate Pc(int id, PvpInfo p) => new() { Id = id, Kind = HitKind.Pc, Team = p.PcTeam, PvPPoint = p.HasPoint };
        var none = new PvpInfo(0, 0, 0);
        Assert.That(SkillHit.PcHostile(Pc(1, none), Pc(2, none), false), Is.False, "two players without a point");
        Assert.That(SkillHit.PcHostile(Pc(1, new PvpInfo(101, 0, 1)), Pc(2, new PvpInfo(102, 0, 1)), false), Is.True, "arena points differ");
        Assert.That(SkillHit.PcHostile(Pc(1, new PvpInfo(101, 0, 1)), Pc(2, new PvpInfo(101, 0, 1)), false), Is.False, "same point, same team");
        Assert.That(SkillHit.PcHostile(Pc(1, new PvpInfo(101, 0, 1)), Pc(2, none), false), Is.False, "point against none");
    }

    [Test]
    public void NoOwnPointIsNeverHostileOffPkFields()
    {
        // the name tags' shortcut (RemoteLayer.PcHostileToOwn): without its own point the local PC is hostile to no one off a
        // pk field, whatever the other PC's point, team, party or pvp on/off
        var own = new HitCandidate { Id = 1, Kind = HitKind.Pc, Team = new PvpInfo(0, 5, 2).PcTeam, PvPPoint = false };
        foreach (int point in new[] { -1, 0, 1, 2, 101, 102 })
            foreach (byte team in new byte[] { 0, 1, 2 })
                foreach (bool onOff in new[] { false, true })
                {
                    var p = new PvpInfo(point, team, 1);
                    var other = new HitCandidate { Id = 2, Kind = HitKind.Pc, Team = p.PcTeam, PvPPoint = p.HasPoint, PartyId = 7,
                        PvpOnOff = onOff };
                    Assert.That(SkillHit.PcHostile(own, other, false), Is.False, $"point {point} team {team} onOff {onOff}");
                }
    }

    [Test]
    public void TagColourOrderIsSelfHostilePartyPc()
    {
        Assert.That(PcTagColors.Of(true, true, true), Is.EqualTo(PcTagColor.MyPc));
        Assert.That(PcTagColors.Of(false, true, true), Is.EqualTo(PcTagColor.Hostile));
        Assert.That(PcTagColors.Of(false, false, true), Is.EqualTo(PcTagColor.Party));
        Assert.That(PcTagColors.Of(false, false, false), Is.EqualTo(PcTagColor.Pc));
    }

    [Test]
    [GameData]
    public void HostileTagColourAndPvpTextsAreInTheData()
    {
        var c = FeatureElements.Constants(Packs());
        Assert.That(c.String("NameTagColorPCHostile"), Is.Not.Null.And.Not.Empty);
        Assert.That(c.Color("NameTagColorPCHostile", (-1f, -1f, -1f)), Is.Not.EqualTo((-1f, -1f, -1f)), "a colour value");
        var tables = GameTables.Shared(Packs(), "en");
        foreach (int id in new[] { 0x96d, 0x96e, 0x96f, 0x970, 0x972, 0x973 })
            Assert.That(tables.Common(id), Is.Not.Empty, $"common string 0x{id:x} ({CommonStringIds.Key(id)})");
    }

    [Test]
    public void PkZoneNoticeOnEnterAndLeaveOnly()
    {
        var n = new PkZoneNotice();
        Assert.That(n.OnFadeInComplete(true, 1, 0), Is.Null, "shadow safe field first: nothing");
        Assert.That(n.OnFadeInComplete(true, 1, 1), Is.EqualTo((0x96d, 0x96e)), "into a pk field");
        Assert.That(n.InPkZone, Is.True);
        Assert.That(n.OnFadeInComplete(true, 1, 2), Is.Null, "pk to pk: nothing");
        Assert.That(n.OnFadeInComplete(true, 1, 0), Is.EqualTo((0x96f, 0x970)), "back to a safe field");
        Assert.That(n.OnFadeInComplete(true, 1, 0), Is.Null);
        n.OnFadeInComplete(true, 1, 1);
        Assert.That(n.OnFadeInComplete(true, 0, 0), Is.Null, "off the shadow continent: no notice");
        Assert.That(n.InPkZone, Is.False, "and the flag clears");
        Assert.That(n.OnFadeInComplete(true, 0, 1), Is.Null, "a pk field off the shadow continent");
        n.OnFadeInComplete(true, 1, 1);
        Assert.That(n.OnFadeInComplete(false, 0, 0), Is.Null, "no field data");
        Assert.That(n.InPkZone, Is.False);
    }

    sealed class Sinks
    {
        public readonly List<string> Sounds = new();
        public readonly List<(string, int)> Lines = new();
    }

    static (UiHost Host, PvPKillLogController C, Sinks S) Load(string me, Action<PvPKillLogController> before = null)
    {
        var model = new UiModel(GameTables.Shared(Packs(), "en")) { HasLocalPlayer = true };
        var s = new Sinks();
        var c = new PvPKillLogController
        {
            MyName = () => me,
            Sound = s.Sounds.Add,
            ChatLine = (t, k) => s.Lines.Add((t, k)),
            Common = id => $"<{id:x}:{{0}}>",
        };
        before?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, s);
    }

    static object Member(UiHost h, int i) => h.Child("m_member" + i);
    static string Field(UiHost h, object member, string name) => Rt.ToString(h.Get(h.Get(member, name), "text"));

    [Test]
    [GameData]
    public void OwnKillShowsTheRowLogsTheTargetAndPlaysBothSounds()
    {
        Packs();
        var (h, c, s) = Load("Me");
        c.AddKill("Me", "Foe");
        var m1 = Member(h, 1);
        Assert.That((Field(h, m1, "m_attackerName"), Field(h, m1, "m_targetName")), Is.EqualTo(("Me", "Foe")));
        Assert.That(Rt.ToNumber(h.Get(h.Get(m1, "m_attackerName"), "textColor")), Is.EqualTo(16764699), "own name highlighted");
        Assert.That(Rt.ToBoolean(h.Get(Member(h, 2), "visible")), Is.False);
        Assert.That(s.Sounds, Is.EqualTo(new[] { "BattleField_Kill", "System_KillPlayer" }));
        Assert.That(s.Lines, Is.EqualTo(new[] { (ClientFormat.Format("<973:{0}>", "Foe"), 0x14) }));
    }

    [Test]
    [GameData]
    public void OwnDeathLogsTheAttackerAndOthersKillsAreSilent()
    {
        Packs();
        var (h, c, s) = Load("Me");
        c.AddKill("Foe", "Me");
        Assert.That(s.Sounds, Is.EqualTo(new[] { "System_KillPlayer" }));
        Assert.That(s.Lines, Is.EqualTo(new[] { (ClientFormat.Format("<972:{0}>", "Foe"), 0x14) }));
        s.Sounds.Clear(); s.Lines.Clear();
        c.AddKill("A", "B");
        Assert.That((s.Sounds.Count, s.Lines.Count), Is.EqualTo((0, 0)));
        Assert.That(Field(h, Member(h, 1), "m_attackerName"), Is.EqualTo("A"), "the newest kill is the top row");
        Assert.That(Field(h, Member(h, 2), "m_attackerName"), Is.EqualTo("Foe"));
    }

    [Test]
    [GameData]
    public void AKillBeforeTheMovieWaitsForLoadComplete()
    {
        Packs();
        var (h, c, s) = Load("Me", before: k => k.AddKill("Me", "Foe"));
        Assert.That(c.Pending, Is.EqualTo(("", "")), "cleared once shown");
        Assert.That(Field(h, Member(h, 1), "m_targetName"), Is.EqualTo("Foe"));
        Assert.That(s.Sounds, Is.EqualTo(new[] { "BattleField_Kill", "System_KillPlayer" }));
    }

    [Test]
    [GameData]
    public void NoLocalPlayerShowsNothing()
    {
        Packs();
        var (h, c, s) = Load(null);
        c.AddKill("Me", "Foe");
        Assert.That((s.Sounds.Count, s.Lines.Count), Is.EqualTo((0, 0)));
        Assert.That(Rt.ToBoolean(h.Get(Member(h, 1), "visible")), Is.False, "no addKill");
    }

    [Test]
    public void KillLogIsNotClosableAndHasNoTween()
    {
        var c = new PvPKillLogController();
        Assert.That((c.NotClosable, PvPKillLogController.UiId, c.TypeName), Is.EqualTo((true, 0x4ea0, "PvPKillLogDialog")));
    }
}
