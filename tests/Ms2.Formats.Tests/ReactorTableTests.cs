using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>CReactorDataTable (commonfiles/reactordata.cpp): LoadStates @0x14076b560, LoadReactors @0x14076b2e0.</summary>
[DataFixture]
public class ReactorTableTests
{
    static XDocument X(string s) => XDocument.Parse(s);

    const string States = """
        <ms2>
          <reactorState id="100" type="connect" expireTimeSec="60" kfmName="Eff_Fpot_01" startAni="s0" idleAni="i0" actionStringKey="k0">
            <condItem code="30001095" consume="1" />
            <condItem code="5" />
          </reactorState>
          <reactorState id="101" type="SLEEP" nextTimeSec="15" kfmName="Eff_Fpot_01" idleAni="i1"><condItem /></reactorState>
          <reactorState id="102" type="reward" kfmName="Eff_Fpot_01" />
          <reactorState id="103" type="other" />
        </ms2>
        """;

    [Test]
    public void StatesReadTheirFieldsAndOnlyTheFirstCondItem()
    {
        var t = new ReactorTable(X(States), X("<ms2/>"));
        var s = t.GetState(100);
        Assert.That((s.Type, s.ExpireTimeSec, s.KfmName, s.StartAni, s.IdleAni, s.ActionStringKey),
            Is.EqualTo((1, 60, "Eff_Fpot_01", "s0", "i0", "k0")));
        // the loader takes FirstChild("condItem") only; rank 1 and checkCount 0 by default
        Assert.That(s.Conditions, Is.EqualTo(new[] { new ReactorTable.Condition(30001095, 1, 1, 0) }));
        Assert.That(t.GetState(101).Type, Is.EqualTo(2));
        Assert.That(t.GetState(101).Conditions, Is.Empty);   // a condItem without a code gives no condition
        Assert.That(t.GetState(102).Type, Is.EqualTo(3));
        Assert.That(t.GetState(103).Type, Is.EqualTo(0));
    }

    [Test]
    public void AReactorResolvesItsStateListInOrderAndItsDefaults()
    {
        var t = new ReactorTable(X(States), X("""
            <ms2>
              <reactor id="7" reactDistance="155.5" reactorStateList="[102, 100,101]" connectedEffect="Item/Eff.xml" gameEventId="900051"
                rewardItemListXml='&lt;items&gt;&#x0A;&lt;v itemID=&quot;30001097&quot; count=&quot;2&quot; grade=&quot;3&quot; /&gt;&#x0A;&lt;/items&gt;'
                createAnimation="A,B" reactAnimation="C" />
            </ms2>
            """));
        var r = t.Get(7);
        Assert.That(r.States.Select(s => s.Id), Is.EqualTo(new[] { 102, 100, 101 }));
        Assert.That((r.ReactDistance, r.ReactTimeMSec, r.ConnectedEffect, r.GameEventId), Is.EqualTo((155.5f, 15000, "Item/Eff.xml", 900051u)));
        Assert.That(r.CreateAnimations, Is.EqualTo(new[] { "A", "B" }));
        Assert.That(r.ReactAnimations, Is.EqualTo(new[] { "C" }));
        Assert.That(r.Rewards, Is.EqualTo(new[] { new ReactorTable.Reward(30001097, 2, 3) }));
        // GetStateData is an index into the list: null below 0 and past the end
        Assert.That(r.StateAt(1).Id, Is.EqualTo(100));
        Assert.That(r.StateAt(-1), Is.Null);
        Assert.That(r.StateAt(3), Is.Null);
    }

    [Test]
    public void AMissingStateDropsTheReactorAndTheFilterSkipsRows()
    {
        var t = new ReactorTable(X(States), X("""
            <ms2>
              <reactor id="1" reactorStateList="[100, 999]" />
              <reactor id="2" reactorStateList="[100]" locale="CN" />
              <reactor id="3" reactorStateList="[100]" locale="KR" reactTimeMSec="1500" />
            </ms2>
            """), e => (string)e.Attribute("locale") != "CN");
        Assert.That(t.Get(1), Is.Null);
        Assert.That(t.Get(2), Is.Null);
        Assert.That(t.Get(3).ReactTimeMSec, Is.EqualTo(1500));
    }

    [Test]
    [GameData]
    public void TheDataHasTheFlowerPotReactor()
    {
        var data = DataSets.Dir();
        using var packs = new PackSet(data);
        // the flower pot's rows are KR's and CN's in the 2021 GMS2 data, NA's and CN's in the later build: take the data's own locale too
        string own = LobbyFeatures.LocaleOf(packs);
        var t = new ReactorTable(packs, e => (string)e.Attribute("locale") is null or "KR" || (string)e.Attribute("locale") == own);
        var r = t.Get(10000000);
        Assert.That(r, Is.Not.Null);
        Assert.That(r.States.Select(s => s.Id), Is.EqualTo(new[] { 100, 101, 102, 103 }));
        Assert.That((r.ReactDistance, r.ReactTimeMSec, r.ConnectedEffect), Is.EqualTo((155f, 1500, "Item/Eff_Flower_MyPin.xml")));
        Assert.That(r.States[0].Conditions[0].Code, Is.EqualTo(30001095));
    }

    /// <summary>
    /// CReactorDataTable::LoadReactors (@0x14076b2e0, commonfiles/reactordata.cpp:275): each &lt;reactor&gt; row of
    /// table/reactor.xml is gated by IsElementAvailable (@0x14028f710, commonutil.cpp:1047) so another locale's row
    /// cannot overwrite the active locale's reactor or leak foreign reactor ids.
    /// </summary>
    [Test]
    [GameData]
    public void DefaultPackLoadAppliesLocaleAndFeatureFilter()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new ReactorTable(packs);
        string locale = LobbyFeatures.LocaleOf(packs);

        if (locale == "KR")
        {
            Assert.That(table.Count, Is.EqualTo(3), "only KR rows 10000000..10000002");
            Assert.That(table.Get(10000000)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000001)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000002)?.GameEventId, Is.EqualTo(900080u), "KR event 900080 must not be overwritten by NA's 900070");
            Assert.That(table.Get(10000003), Is.Null, "CN row excluded on KR");
            Assert.That(table.Get(10000004), Is.Null, "CN row excluded on KR");
            Assert.That(table.Get(10000005), Is.Null, "CN/NA row excluded on KR");
        }
        else if (locale == "NA" && DataSets.IsLaterGms2Build(packs))
        {
            // the later GMS2 build gives the flower pot rows (10000000, 10000001) the NA locale too
            Assert.That(table.Count, Is.EqualTo(4), "only NA rows 10000000, 10000001, 10000002 and 10000005");
            Assert.That(table.Get(10000000)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000001)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000002)?.GameEventId, Is.EqualTo(900070u));
            Assert.That(table.Get(10000005)?.GameEventId, Is.EqualTo(900071u));
            Assert.That(table.Get(10000003), Is.Null, "CN row excluded on NA");
            Assert.That(table.Get(10000004), Is.Null, "CN row excluded on NA");
        }
        else if (locale == "NA")
        {
            Assert.That(table.Count, Is.EqualTo(2), "only NA rows 10000002 and 10000005");
            Assert.That(table.Get(10000002)?.GameEventId, Is.EqualTo(900070u));
            Assert.That(table.Get(10000005)?.GameEventId, Is.EqualTo(900071u));
            Assert.That(table.Get(10000000), Is.Null, "KR/CN row excluded on NA");
            Assert.That(table.Get(10000001), Is.Null, "KR/CN row excluded on NA");
            Assert.That(table.Get(10000003), Is.Null, "CN row excluded on NA");
            Assert.That(table.Get(10000004), Is.Null, "CN row excluded on NA");
        }
        else if (locale == "CN")
        {
            Assert.That(table.Count, Is.EqualTo(5), "the CN rows 10000000, 10000001, 10000003, 10000004 and 10000005");
            Assert.That(table.Get(10000000)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000001)?.GameEventId, Is.EqualTo(900051u));
            Assert.That(table.Get(10000003)?.GameEventId, Is.EqualTo(900070u));
            Assert.That(table.Get(10000004)?.GameEventId, Is.EqualTo(900070u));
            Assert.That(table.Get(10000005)?.GameEventId, Is.EqualTo(900071u));
            Assert.That(table.Get(10000002), Is.Null, "KR/NA row excluded on CN");
        }
        else
        {
            Assert.Fail($"Unexpected locale: {locale}");
        }
    }
}
