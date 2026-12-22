using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild game events (commonfiles/gameevent.cpp:3205-3362): OnStart sets the CGameEventValue rate to the event's m_d0, vfunc_6 sets 0;
/// the guild exp event also calls CGuildManager::SetGuildExpEvent(rate &gt; 0).</summary>
public class GuildGameEventsTests
{
    static GameEventMessage Start(byte kind, params object[] contexts) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = contexts };

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void EachEventSetsItsRateAndItsEndZeroesIt()
    {
        var g = new GuildGameEvents();
        Assert.That((g.SkillSaleRate, g.PersonalSkillSaleRate, g.ExpRate, g.ExpEventRunning), Is.EqualTo((0, 0, 0, false)));
        g.Apply(Start(0, new GuildSkillSaleEvent(1, 2500), new GuildPersonalSkillSaleEvent(2, 1000), new GuildExpEvent(3, 5000)));
        Assert.That((g.SkillSaleRate, g.PersonalSkillSaleRate, g.ExpRate, g.ExpEventRunning), Is.EqualTo((2500, 1000, 5000, true)));
        g.Apply(Start(0, new GuildFundEvent(4, 3000)));
        Assert.That(g.FundRate, Is.EqualTo(3000));
        g.Apply(Removed(2));
        Assert.That((g.SkillSaleRate, g.PersonalSkillSaleRate, g.ExpRate), Is.EqualTo((2500, 0, 5000)));
        g.Apply(Removed(1, 3));
        Assert.That((g.SkillSaleRate, g.ExpRate, g.ExpEventRunning), Is.EqualTo((0, 0, false)));
        Assert.That(g.FundRate, Is.EqualTo(3000), "still held");
        g.Apply(Removed(4));
        Assert.That(g.FundRate, Is.Zero);
    }

    [Test]
    public void AnIdAlreadyHeldIsNotStartedAgainAndAnUpdateRestartsIt()
    {
        var g = new GuildGameEvents();
        g.Apply(Start(0, new GuildSkillSaleEvent(1, 2500)));
        g.Apply(Start(1, new GuildSkillSaleEvent(1, 4000)));
        Assert.That(g.SkillSaleRate, Is.EqualTo(2500), "kind 1 with a held id adds nothing");
        g.Apply(Start(3, new GuildSkillSaleEvent(1, 4000)));
        Assert.That(g.SkillSaleRate, Is.EqualTo(4000), "kind 3: the held event ends, the new one starts");
    }

    [Test]
    public void TheGuildDialogIsToldWhenTheExpEventStartsAndEnds()
    {
        var g = new GuildGameEvents();
        var told = new List<bool>();
        g.ExpEventChanged += told.Add;
        g.Apply(Start(0, new GuildExpEvent(3, 5000)));
        g.Apply(Start(3, new GuildExpEvent(3, 7000)));
        g.Apply(Removed(3));
        Assert.That(told, Is.EqualTo(new[] { true, false, true, false }), "OnStart true, the update's vfunc_6 false then OnStart true, the end false");
        Assert.That(g.ExpEventRunning, Is.False);
    }

    [Test]
    public void ARateOfZeroIsNotRunningAndANegativeOneIs()
    {
        var g = new GuildGameEvents();
        g.Apply(Start(0, new GuildExpEvent(3, 0)));
        Assert.That(g.ExpEventRunning, Is.False);
        g.Apply(Start(3, new GuildExpEvent(3, -1)));
        Assert.That(g.ExpEventRunning, Is.True, "(unsigned)rate > 0, uiguilddialog.cpp:3173");
    }

    [Test]
    public void AGameSceneClearEndsTheHeldEventsAndTellsTheDialog()
    {
        var g = new GuildGameEvents();
        g.Apply(Start(0, new GuildSkillSaleEvent(1, 2500), new GuildPersonalSkillSaleEvent(2, 1000), new GuildExpEvent(3, 5000), new GuildFundEvent(4, 3000)));
        var told = new List<bool>();
        g.ExpEventChanged += told.Add;
        g.GameEventManagerClear();
        Assert.That((g.SkillSaleRate, g.PersonalSkillSaleRate, g.ExpRate, g.FundRate), Is.EqualTo((0, 0, 0, 0)));
        Assert.That(told, Is.EqualTo(new[] { false }));
        g.GameEventManagerClear();
        Assert.That(told.Count, Is.EqualTo(1), "nothing held: nothing told");
        g.Apply(Start(0, new GuildSkillSaleEvent(1, 3000)));
        Assert.That(g.SkillSaleRate, Is.EqualTo(3000), "the same id starts again after a clear");
    }
}
