using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The housing sale events' box map and price rule (GameEventSaleHousing OnStart @0x1403c3800 / vfunc_6 @0x1403c3850,
/// CGameRule::SetSaleCubes @0x14047be80, RemoveSaleCubes @0x14047bfc0, FUN_14047bc50 @0x14047bc50, gamerule.cpp:1985-2003):
/// <see cref="SaleHousings"/>. The Maple2 server's 18 SaleHousing rows all ended years ago, so the events here are injected. The class
/// is new, so these do not compile on the old code; the old session dropped the event's body and every cube kept its full price.
/// </summary>
public class SaleHousingsTests
{
    static GameEventMessage Msg(byte kind, params SaleHousingEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    static SaleHousingEvent Event(int id, params SaleCube[] cubes) => new(id, cubes);

    static long Rule(long price, int rate) => (long)((float)price * (1.0f - (float)(uint)rate / 10000.0f) + 0.5f);

    [Test]
    public void AStartedEventPricesItsFilterAndTypeAndItsEndRestoresThePrice()
    {
        var s = new SaleHousings();
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(1000), "no event: the row's price");
        s.Apply(Msg(0, Event(10131, new SaleCube(100, 3, 3000), new SaleCube(200, 3, 3000), new SaleCube(93, 3, 3000))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(700));
        Assert.That(s.SalePrice(93, 3, 15), Is.EqualTo(Rule(15, 3000)).And.EqualTo(11), "10.5 + 0.5 in float, truncated");
        Assert.That(s.SalePrice(100, 1, 1000), Is.EqualTo(1000), "another price type keeps its price");
        Assert.That(s.SalePrice(94, 3, 1000), Is.EqualTo(1000), "another filter keeps its price");
        s.Apply(Removed(10131));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(1000), "RemoveSaleCubes drops the box");
        s.Apply(Msg(0, Event(10131, new SaleCube(100, 3, 3000))));
        s.Clear();
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(1000), "a new session holds no box");
    }

    [Test]
    public void TheLowestEventIdWinsThenTheFirstCubeOfTheTypeInWireOrder()
    {
        var s = new SaleHousings();
        s.Apply(Msg(0, Event(310001, new SaleCube(100, 3, 5000))));
        s.Apply(Msg(0, Event(160113, new SaleCube(100, 1, 9000), new SaleCube(100, 3, 9000), new SaleCube(100, 3, 1000))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(100), "box 160113 is walked before 310001, its first type-3 cube");
        Assert.That(s.SalePrice(100, 1, 1000), Is.EqualTo(100));
        s.Apply(Removed(160113));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(500), "then 310001 prices it");
        Assert.That(s.SalePrice(100, 1, 1000), Is.EqualTo(1000));
    }

    [Test]
    public void AReplacementOfOneIdReplacesItsBoxAndTheRateIsReadUnsigned()
    {
        var s = new SaleHousings();
        s.Apply(Msg(0, Event(5, new SaleCube(100, 3, 3000))));
        s.Apply(Msg(0, Event(5, new SaleCube(100, 3, 5000))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(700), "a second start of a held id is not started again");
        s.Apply(Msg(3, Event(5, new SaleCube(100, 3, 5000))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(500), "a replacement ends the old box and SetAt puts the new one");
        s.Apply(Msg(3, Event(5, new SaleCube(100, 3, -1))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(Rule(1000, -1)), "(float)(unsigned)rate: a huge negative price, not a raise");
        Assert.That(s.SalePrice(100, 3, 1000), Is.LessThan(0));
        s.Apply(Msg(3, Event(5, new SaleCube(100, 3, 10000))));
        Assert.That(s.SalePrice(100, 3, 1000), Is.EqualTo(0), "a full sale prices the cube 0");
    }
}
