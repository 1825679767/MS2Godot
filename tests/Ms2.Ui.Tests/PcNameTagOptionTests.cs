using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Which status option shows a player's name (UINameTag::Entity::FUN_141a60920, uinametag.cpp:554-579), walked over every branch
/// of the local player's PC::vfunc_122 (pc.cpp:3111-3134, PCBase::vfunc_122 pcbase.cpp:2784) that picks DisplayEnemyName (m_3)
/// over DisplayFriendlyName (m_2), and whether the tag stays for its symbol (DisplayPlayerSymbol, m_1; :566, :578).
/// </summary>
public class PcNameTagOptionTests
{
    static HitCandidate Pc(int id, int team = 1, long party = 0, bool point = false, bool pvpOnOff = false) =>
        new() { Id = id, Kind = HitKind.Pc, Team = team, PartyId = party, PvPPoint = point, PvpOnOff = pvpOnOff };

    static readonly HitCandidate Own = Pc(1, team: 1, party: 7);
    static readonly HitCandidate OwnWithPoint = Pc(1, team: 1, party: 7, point: true);

    /// <summary>Every relation the local player can have to another player, with whether vfunc_122 finds it hostile.</summary>
    static readonly (string Where, HitCandidate Self, HitCandidate Other, bool Pk, bool Hostile)[] Relations =
    {
        ("pk field, stranger", Own, Pc(2, team: 1), true, true),
        ("pk field, same team stranger", Own, Pc(2, team: 1, party: 0), true, true),
        ("pk field, party member", Own, Pc(2, party: 7), true, false),
        ("pk field, other party", Own, Pc(2, party: 8), true, true),
        ("pk field, other has pvp on/off", Own, Pc(2, pvpOnOff: true), true, false),
        ("town, same team", Own, Pc(2, team: 1), false, false),
        ("other team, neither with a point", Own, Pc(2, team: 2, point: false), false, true),
        ("pvp map / duel / guild war, other team, both with points", OwnWithPoint, Pc(2, team: 2, point: true), false, true),
        ("pvp, other team, only the other has a point", Own, Pc(2, team: 2, point: true), false, false),
        ("pvp, other team, only the local player has a point", OwnWithPoint, Pc(2, team: 2, point: false), false, false),
        ("pvp, same team, both with points", OwnWithPoint, Pc(2, team: 1, point: true), false, false),
    };

    static void SetBits(GameOption.Status s, int bits)
    {
        s.DisplayMyName = (bits & 1) != 0; s.DisplayFriendlyName = (bits & 2) != 0; s.DisplayEnemyName = (bits & 4) != 0;
        s.DisplayPlayerSymbol = (bits & 8) != 0;
    }

    static string Flags(GameOption.Status s) =>
        $"my {s.DisplayMyName} friendly {s.DisplayFriendlyName} enemy {s.DisplayEnemyName} symbol {s.DisplayPlayerSymbol}";

    [Test]
    public void EveryRelationPicksItsOption()
    {
        var s = new GameOption.Status(regionKr: false);
        foreach (var (where, self, other, pk, want) in Relations)
        {
            bool hostile = SkillHit.PcHostile(self, other, pk);
            Assert.That(hostile, Is.EqualTo(want), $"{where}: vfunc_122");
            for (int bits = 0; bits < 16; bits++)
            {
                SetBits(s, bits);
                bool name = want ? s.DisplayEnemyName : s.DisplayFriendlyName;
                Assert.That(PcNameTagRules.NameShown(false, hostile, s), Is.EqualTo(name), $"{where}, {Flags(s)}: name");
                Assert.That(PcNameTagRules.TagShown(false, hostile, s), Is.EqualTo(name || s.DisplayPlayerSymbol), $"{where}, {Flags(s)}: tag");
            }
        }
    }

    [Test]
    public void NameOffKeepsTheTagForTheSymbol()
    {
        // the fail-before case: the tag went with the name, so a hostile player's team mark or insignia went too
        var s = new GameOption.Status(regionKr: false) { DisplayEnemyName = false, DisplayPlayerSymbol = true };
        Assert.That(PcNameTagRules.NameShown(false, hostile: true, s), Is.False, "hostile name");
        Assert.That(PcNameTagRules.TagShown(false, hostile: true, s), Is.True, "hostile tag with the symbol on");
        s.DisplayPlayerSymbol = false;
        Assert.That(PcNameTagRules.TagShown(false, hostile: true, s), Is.False, "hostile tag with the symbol off");
        s.DisplayMyName = false; s.DisplayPlayerSymbol = true;
        Assert.That(PcNameTagRules.TagShown(true, hostile: false, s), Is.True, "own tag with the symbol on");
    }

    [Test]
    public void TheRulesAllocateNothing()
    {
        var s = new GameOption.Status(regionKr: false);
        var other = Pc(2, team: 2);
        int sink = 0;
        long bytes = Ms2Godot.Tests.Alloc.Least(() => { for (int i = 0; i < 1000; i++) sink += Step(s, other, i); });
        Assert.That(bytes, Is.EqualTo(0), $"bytes over 1000 calls (sink {sink})");

        static int Step(GameOption.Status s, HitCandidate other, int i)
        {
            bool hostile = SkillHit.PcHostile(Own, other, (i & 1) != 0);
            return (PcNameTagRules.NameShown((i & 2) != 0, hostile, s) ? 1 : 0) + (PcNameTagRules.TagShown(false, hostile, s) ? 2 : 0);
        }
    }

    [Test]
    public void OwnTagFollowsOnlyDisplayMyName()
    {
        var s = new GameOption.Status(regionKr: false);
        for (int bits = 0; bits < 16; bits++)
        {
            SetBits(s, bits);
            Assert.That(PcNameTagRules.NameShown(true, false, s), Is.EqualTo(s.DisplayMyName), Flags(s));
            Assert.That(PcNameTagRules.TagShown(true, false, s), Is.EqualTo(s.DisplayMyName || s.DisplayPlayerSymbol), Flags(s));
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
