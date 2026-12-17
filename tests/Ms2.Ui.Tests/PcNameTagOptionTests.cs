using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Which status option shows a player's name (UINameTag::Entity::FUN_141a60920, uinametag.cpp:554-579), walked over every branch
/// of the local player's PC::vfunc_122 (pc.cpp:3111-3134, PCBase::vfunc_122 pcbase.cpp:2784) that picks DisplayEnemyName (m_3)
/// over DisplayFriendlyName (m_2).
/// </summary>
public class PcNameTagOptionTests
{
    static HitCandidate Pc(int id, int team = 1, long party = 0, bool point = false, bool pvpOnOff = false) =>
        new() { Id = id, Kind = HitKind.Pc, Team = team, PartyId = party, PvPPoint = point, PvpOnOff = pvpOnOff };

    static readonly HitCandidate Own = Pc(1, team: 1, party: 7);

    /// <summary>Every relation the local player can have to another player, with whether vfunc_122 finds it hostile.</summary>
    static readonly (string Where, HitCandidate Other, bool Pk, bool Hostile)[] Relations =
    {
        ("pk field, stranger", Pc(2, team: 1), true, true),
        ("pk field, same team stranger", Pc(2, team: 1, party: 0), true, true),
        ("pk field, party member", Pc(2, party: 7), true, false),
        ("pk field, other party", Pc(2, party: 8), true, true),
        ("pk field, other has pvp on/off", Pc(2, pvpOnOff: true), true, false),
        ("town, same team", Pc(2, team: 1), false, false),
        ("pvp map / duel / guild war, other team, both with points", Pc(2, team: 2, point: false), false, true),
        ("pvp, other team, only the other has a point", Pc(2, team: 2, point: true), false, false),
        ("pvp, same team", Pc(2, team: 1, point: false), false, false),
    };

    [Test]
    public void EveryRelationPicksItsOption()
    {
        var s = new GameOption.Status(regionKr: false);
        foreach (var (where, other, pk, want) in Relations)
        {
            bool hostile = SkillHit.PcHostile(Own, other, pk);
            Assert.That(hostile, Is.EqualTo(want), $"{where}: vfunc_122");
            for (int bits = 0; bits < 8; bits++)
            {
                s.DisplayMyName = (bits & 1) != 0; s.DisplayFriendlyName = (bits & 2) != 0; s.DisplayEnemyName = (bits & 4) != 0;
                Assert.That(PcNameTagRules.NameShown(false, hostile, s), Is.EqualTo(want ? s.DisplayEnemyName : s.DisplayFriendlyName),
                            $"{where}, my {s.DisplayMyName} friendly {s.DisplayFriendlyName} enemy {s.DisplayEnemyName}");
            }
        }
    }

    [Test]
    public void OwnTagFollowsOnlyDisplayMyName()
    {
        var s = new GameOption.Status(regionKr: false);
        for (int bits = 0; bits < 8; bits++)
        {
            s.DisplayMyName = (bits & 1) != 0; s.DisplayFriendlyName = (bits & 2) != 0; s.DisplayEnemyName = (bits & 4) != 0;
            Assert.That(PcNameTagRules.NameShown(true, false, s), Is.EqualTo(s.DisplayMyName), $"bits {bits}");
        }
    }

    [Test]
    public void EnemyNameOffHidesOnlyHostilePlayers()
    {
        // the fail-before case: the tags used DisplayFriendlyName for every other player
        var s = new GameOption.Status(regionKr: false) { DisplayEnemyName = false };
        Assert.That(PcNameTagRules.NameShown(false, hostile: true, s), Is.False, "hostile");
        Assert.That(PcNameTagRules.NameShown(false, hostile: false, s), Is.True, "friendly");
        Assert.That(PcNameTagRules.NameShown(true, hostile: false, s), Is.True, "own");
    }

    [Test]
    public void TheOptionSurvivesSaveAndLoad()
    {
        var o = new GameOption(0);
        o.StatusOption.DisplayEnemyName = false;
        var doc = new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2"));
        o.Save(doc);
        var back = new GameOption(0);
        back.Load(doc, _ => true);
        Assert.That(back.StatusOption.DisplayEnemyName, Is.False);
        Assert.That(PcNameTagRules.NameShown(false, hostile: true, back.StatusOption), Is.False);
    }
}
