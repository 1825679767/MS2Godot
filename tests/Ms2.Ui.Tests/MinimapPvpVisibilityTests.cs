using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIMinimapDialog::RefreshOtherPlayer (@0x141a41560, uiminimapentity.cpp:3127-3184) and CPVPInfo mode checks (pvpinfo.cpp:42-81).</summary>
public class MinimapPvpVisibilityTests
{
    static PvpInfo Mode(byte mode, int point = 0, byte team = 1) => new(point, team, mode);

    [Test]
    public void PvpInfoModeHelpersMatchClientPredicates()
    {
        Assert.That(Mode(1).IsMode1, Is.True);
        Assert.That(Mode(2).IsMode2, Is.True);
        Assert.That(Mode(3).IsMode3, Is.True);
        Assert.That(Mode(4).IsMode4, Is.True);
        Assert.That(Mode(5).IsOnePunchMode, Is.True);
        Assert.That(Mode(10).IsMode10, Is.True);
        Assert.That(Mode(0).IsMode1, Is.False);
        Assert.That(Mode(0).IsMode2, Is.False);
        Assert.That(Mode(0).IsMode3, Is.False);
        Assert.That(Mode(0).IsOnePunchMode, Is.False);
    }

    // kind (1 solo, 2 squad), squad mate, scan effect, dead -> shown, frame
    [TestCase(1, false, false, false, false, null)]
    [TestCase(1, true, false, false, false, null)]
    [TestCase(1, false, true, false, true, "redteam")]
    [TestCase(2, true, false, false, true, "blueteam")]
    [TestCase(2, true, true, false, true, "blueteam")]
    [TestCase(2, false, false, false, false, null)]
    [TestCase(2, false, true, false, true, "redteam")]
    [TestCase(2, true, true, true, false, null)]
    public void ASurvivalFieldShowsTheSquadAndTheScanned(int kind, bool mate, bool scan, bool dead, bool visible, string frame)
    {
        var none = new PvpInfo();
        foreach (int pk in new[] { 0, 1 })
        {
            var r = MinimapController.EvaluateOtherPlayerVisibility(true, pk, mate, none, 0, true, 1, none, false, 0, false, kind, scan, dead);
            Assert.That((r.Visible, r.Frame), Is.EqualTo((visible, frame)), "pk mode " + pk);
        }
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, true, none, 0, true, 0x3f, none, false, 0, false, kind, true).Visible, Is.False, "a watching player");
        var down = MinimapController.EvaluateOtherPlayerVisibility(true, 0, mate, none, 0, true, 0x42, none, false, 0, false, kind, scan, dead);
        Assert.That((down.Visible, down.Frame), Is.EqualTo((visible, frame)), "a knocked-down player keeps the living player's mark");
    }

    [Test]
    public void PkFieldShowsOnlyPartyMembers()
    {
        var none = new PvpInfo();
        var party = MinimapController.EvaluateOtherPlayerVisibility(
            hasLocalPlayer: true, fieldPkMode: 1, isPartyMember: true, ownPvp: none, ownHideAndSeekTeam: 0,
            hasOtherPc: true, otherStateId: 1, otherPvp: none, otherBuffHidden: false, otherRank: 0, otherHasRank: false);
        var stranger = MinimapController.EvaluateOtherPlayerVisibility(
            hasLocalPlayer: true, fieldPkMode: 1, isPartyMember: false, ownPvp: none, ownHideAndSeekTeam: 0,
            hasOtherPc: true, otherStateId: 1, otherPvp: none, otherBuffHidden: false, otherRank: 0, otherHasRank: false);

        Assert.That(party.Visible, Is.True);
        Assert.That(stranger.Visible, Is.False);
    }

    [Test]
    public void Mode2AndOnePunchShowOnlyTopThreeWithHasRank()
    {
        foreach (byte m in new byte[] { 2, 5 })
        {
            var own = Mode(m, point: 0xc9);
            var top1 = MinimapController.EvaluateOtherPlayerVisibility(
                true, 0, false, own, 0, true, 1, own, false, otherRank: 1, otherHasRank: true);
            var top3 = MinimapController.EvaluateOtherPlayerVisibility(
                true, 0, false, own, 0, true, 1, own, false, otherRank: 3, otherHasRank: true);
            var rank4 = MinimapController.EvaluateOtherPlayerVisibility(
                true, 0, false, own, 0, true, 1, own, false, otherRank: 4, otherHasRank: true);
            var noHasRank = MinimapController.EvaluateOtherPlayerVisibility(
                true, 0, false, own, 0, true, 1, own, false, otherRank: 1, otherHasRank: false);

            Assert.That((top1.Visible, top1.Frame, top1.RankText), Is.EqualTo((true, "rank", "1")));
            Assert.That((top3.Visible, top3.Frame, top3.RankText), Is.EqualTo((true, "rank", "3")));
            Assert.That(rank4.Visible, Is.False);
            Assert.That(noHasRank.Visible, Is.False);
        }
    }

    [Test]
    public void Mode3ShowsOnlySamePointWithRedOrBlueTeamFrame()
    {
        var redOwn = Mode(3, point: 0xc9);
        var redAlly = Mode(3, point: 0xc9);
        var blueOther = Mode(3, point: 0xca);

        var rAlly = MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, redOwn, 0, true, 1, redAlly, false, 0, false);
        var rEnemy = MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, redOwn, 0, true, 1, blueOther, false, 0, false);
        var bAlly = MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, blueOther, 0, true, 1, blueOther, false, 0, false);

        Assert.That((rAlly.Visible, rAlly.Frame), Is.EqualTo((true, "redteam")));
        Assert.That(rEnemy.Visible, Is.False);
        Assert.That((bAlly.Visible, bAlly.Frame), Is.EqualTo((true, "blueteam")));
    }

    [Test]
    public void Mode1Mode10AndHasPointRespectBuffHiddenAndTeam()
    {
        var m1 = Mode(1, point: 0xc9);
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, m1, 0, true, 1, m1, otherBuffHidden: false, 0, false).Visible, Is.True);
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, m1, 0, true, 1, m1, otherBuffHidden: true, 0, false).Visible, Is.False);

        var m10 = Mode(10, point: 0xc9);
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, m10, 0, true, 1, m10, otherBuffHidden: true, 0, false).Visible, Is.False);

        var teamA = Mode(4, point: 0xc9);
        var teamB = Mode(4, point: 0xca);
        // Same team stays visible even when buff-hidden; opposing team hidden only when buff-hidden
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, teamA, 0, true, 1, teamA, otherBuffHidden: true, 0, false).Visible, Is.True);
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, teamA, 0, true, 1, teamB, otherBuffHidden: true, 0, false).Visible, Is.False);
        Assert.That(MinimapController.EvaluateOtherPlayerVisibility(true, 0, false, teamA, 0, true, 1, teamB, otherBuffHidden: false, 0, false).Visible, Is.True);
    }

    [Test]
    public void HideAndSeekTeamShowsPartyOnlyAndObserverProxyIsAlwaysHidden()
    {
        var none = new PvpInfo();
        var hsParty = MinimapController.EvaluateOtherPlayerVisibility(true, 0, isPartyMember: true, none, ownHideAndSeekTeam: 1, true, 1, none, false, 0, false);
        var hsEnemy = MinimapController.EvaluateOtherPlayerVisibility(true, 0, isPartyMember: false, none, ownHideAndSeekTeam: 1, true, 1, none, false, 0, false);
        var observer = MinimapController.EvaluateOtherPlayerVisibility(true, 0, isPartyMember: true, none, ownHideAndSeekTeam: 0, true, FieldSightBand.StateObserver, none, false, 0, false);

        Assert.That(hsParty.Visible, Is.True);
        Assert.That(hsEnemy.Visible, Is.False);
        Assert.That(observer.Visible, Is.False);
    }
}
