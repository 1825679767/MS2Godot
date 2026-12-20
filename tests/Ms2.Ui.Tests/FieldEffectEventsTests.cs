using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field effect event's client side (GameEventFieldEffect OnStart @0x1403d37f0 and vfunc_6 @0x1403d3920, gameevent.cpp:6262-6280;
/// CGameEventValueFieldEffect's single slot; CEffectService::vfunc_1 @0x1411a8070 on field enter): <see cref="FieldEffectEvents"/>.
/// The Maple2 server's table has three FieldEffect rows (all with BG/weather/Eff_JustSnow.xml, all ended), so the events here are
/// injected. The events class is new, so these do not compile on the old code; the old session kept no field effect context and the
/// field always showed its own mapEffectId.
/// </summary>
[DataFixture]
public class FieldEffectEventsTests
{
    const string Snow = "BG/weather/Eff_JustSnow.xml", MapEffect = "BG/weather/Eff_map_rain.xml";

    static FieldEffectEvent Event(int id, params int[] fields) => new(id, fields, Snow + (id == 1 ? "" : "#" + id));

    static GameEventMessage Msg(byte kind, params FieldEffectEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void TheStartedEventDressesItsFieldsOnlyAndTheFieldEnterReadsTheSlot()
    {
        var events = new FieldEffectEvents();
        FieldEffectEvent started = null;
        events.Started += e => started = e;
        Assert.That(events.AreaEffect(2000001, MapEffect), Is.EqualTo(MapEffect), "no event: the map effect");
        events.Apply(Msg(0, Event(1, 2000001, 2020041)));
        Assert.That(started, Is.SameAs(events.Current));
        Assert.That(FieldEffectEvents.StartedAreaEffect(started, 2020041), Is.EqualTo(Snow), "OnStart in a dressed field swaps the area effect");
        Assert.That(FieldEffectEvents.StartedAreaEffect(started, 2000064), Is.Null, "OnStart elsewhere leaves it");
        Assert.That(events.AreaEffect(2000001, MapEffect), Is.EqualTo(Snow), "field enter of a dressed field");
        Assert.That(events.AreaEffect(2000064, MapEffect), Is.EqualTo(MapEffect), "field enter of another field");
        Assert.That(events.AreaEffect(2000064, null), Is.Null, "a field without a map effect keeps none");
    }

    [Test]
    public void TheSlotHoldsTheLastStartAndAnyEndEmptiesIt()
    {
        var events = new FieldEffectEvents();
        int ended = 0;
        events.Ended += () => ended++;
        events.Apply(Msg(0, Event(1, 2000001)));
        events.Apply(Msg(1, Event(2, 2000064)));
        Assert.That(events.Current.Id, Is.EqualTo(2), "CGameEventValueFieldEffect::Set: one slot, the last start");
        Assert.That(events.AreaEffect(2000001, MapEffect), Is.EqualTo(MapEffect), "the first event no longer answers the field enter");
        events.Apply(Removed(1));
        Assert.That((events.Current, ended), Is.EqualTo(((FieldEffectEvent)null, 1)), "vfunc_6 of either event empties the slot");
        Assert.That(events.Held.Count, Is.EqualTo(1));
        Assert.That(events.AreaEffect(2000064, MapEffect), Is.EqualTo(MapEffect));
        Assert.That(FieldEffectEvents.EndedAreaEffect(MapEffect), Is.EqualTo(MapEffect), "the end restores the field's own map effect (retail: \"\")");
    }

    [Test]
    public void AReplacementStartsTheNewContextAndClearEmptiesTheSlot()
    {
        var events = new FieldEffectEvents();
        int started = 0, ended = 0;
        events.Started += _ => started++;
        events.Ended += () => ended++;
        events.Apply(Msg(0, Event(1, 2000001)));
        events.Apply(Msg(3, new FieldEffectEvent(1, new[] { 2000064 }, Snow)));
        Assert.That((started, ended), Is.EqualTo((2, 1)));
        Assert.That(events.AreaEffect(2000064, MapEffect), Is.EqualTo(Snow));
        Assert.That(events.AreaEffect(2000001, MapEffect), Is.EqualTo(MapEffect));
        events.Clear();
        Assert.That((events.Current, events.Held.Count, ended), Is.EqualTo(((FieldEffectEvent)null, 0, 1)), "a new game scene: no vfunc_6");
    }

    /// <summary>The whole list: every FieldEffect row of the Maple2 server's table names BG/weather/Eff_JustSnow.xml; on both data sets
    /// it is an effect file with a weather part (what the swapped sky object plays).</summary>
    [Test, GameData]
    public void TheServersFieldEffectIsAWeatherEffect()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var parts = EffectTable.For(packs).Get(Snow);
        Assert.That(parts, Is.Not.Null.And.Not.Empty);
        Assert.That(parts.Count(p => p.Type == "weather"), Is.GreaterThan(0));
        TestContext.Out.WriteLine($"{DataSets.Dir()}: {Snow} parts {parts.Count}, weather {parts.Count(p => p.Type == "weather")}");
    }
}
