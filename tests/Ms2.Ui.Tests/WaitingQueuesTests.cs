using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The queues that keep our idle frame cap off (<see cref="WaitingQueues"/>).</summary>
public class WaitingQueuesTests
{
    [Test]
    public void EveryQueueCountsUntilItEnds()
    {
        var pvp = new PvpManager(new PvpRankingList());
        var party = new PartyBook();
        bool Any() => WaitingQueues.Any(pvp, party);
        Assert.That(Any(), Is.False);
        Assert.That(WaitingQueues.Any(null, null), Is.False);
        pvp.Apply(new PvpArenaRegistered(3));
        Assert.That(Any(), Is.True, "arena");
        pvp.Apply(new PvpArenaCancelled());
        Assert.That(Any(), Is.False);
        pvp.Apply(new PvpRankDuelMatch(true));
        Assert.That(Any(), Is.True, "rank duel");
        pvp.Apply(new PvpRankDuelMatch(false));
        Assert.That(Any(), Is.False);
        party.Apply(new PartyDungeonMatchRegister(1, true, false, 2), 1, false);
        Assert.That(Any(), Is.True, "dungeon search");
        party.Apply(new PartyDungeonMatchRegister(1, false, false, 0), 1, false);
        Assert.That(Any(), Is.False);
        party.Apply(new PartySurvivalSquadRegister(true, false), 1, false);
        Assert.That(Any(), Is.True, "survival squad");
    }
}
