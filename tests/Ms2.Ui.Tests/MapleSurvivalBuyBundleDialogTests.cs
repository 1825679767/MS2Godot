using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Mushking Royale pass bundle: the GameEventMapleSurvivalPassBundle holder (<see cref="MapleSurvivalPassBundle"/>, the
/// restored client's maplesurvival.cpp s_passBundle) and the buy bundle window UIMapleSurvivalBuyBundleDialog (0x4fc2, movie
/// uimaplesurvivalbuybundledialog, <see cref="MapleSurvivalBuyBundleDialogController"/>): opened only while the event runs, the
/// two prices on the buttons, the bonus item, the plain price on the bundle button, BuyPass per button, closed when the event ends.
/// No data set has a pass bundle row: the server sends the event.
/// </summary>
[DataFixture]
public class MapleSurvivalBuyBundleDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet Packs, MovieSource Src) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    static GameEventMessage Started(byte kind, params MapleSurvivalPassBundleEvent[] events) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = events };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    sealed class Rig
    {
        public UiHost Host;
        public Action PlayerTick;
        public MapleSurvivalBuyBundleDialogController C;
        public MapleSurvivalManager M;
        public MapleSurvivalPassBundle Bundle;
        public UiModel Model;
        public bool Unloaded;
        public readonly List<IOutPacket> Sent = new();
        public object Find(string n, object parent = null) => Host.Child(n, parent);
        public void Click(object button) => Host.Invoke(button, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        public byte[][] SentBytes => Sent.Select(Bytes).ToArray();
        public void Tick(int n) { for (int i = 0; i < n; i++) PlayerTick(); }
    }

    /// <summary>An item every data set has (the bonus slot fills from the item table).</summary>
    static int BonusItem(UiModel m) => new[] { 20000001, 20300001, 11300001, 11400001, 11200001 }.First(i => m.Tables.Items.Get(i) != null);

    static Rig Open(MapleSurvivalPassBundle bundle = null, Action<Rig> prepare = null)
    {
        var (packs, src) = Data();
        var r = new Rig();
        r.Model = new UiModel(GameTables.Shared(packs, "en"));
        r.Bundle = bundle ?? new MapleSurvivalPassBundle();
        long now = 1000;
        r.M = new MapleSurvivalManager { Send = r.Sent.Add, CommonByKey = k => r.Model.Tables.Common(k), NowMsec = () => now, Throttle = new PacketThrottle() };
        var c = r.C = new MapleSurvivalBuyBundleDialogController(r.M) { Bundle = r.Bundle };
        c.Unloaded += () => r.Unloaded = true;
        prepare?.Invoke(r);
        r.Bundle.Changed += c.Refresh;
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.PlayerTick = () => p.Tick();
        r.Host = new UiHost(p, c, r.Model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        r.Tick(30);
        Assert.That(rt.Errors, Is.Empty);
        return r;
    }

    [Test]
    public void TheHolderKeepsOneSlotThatAnyHeldEventsEndClears()
    {
        var b = new MapleSurvivalPassBundle();
        int changes = 0;
        b.Changed += () => changes++;
        Assert.That(b.Get(out _, out _, out _), Is.False, "nothing before the event");

        b.Apply(Started(0, new MapleSurvivalPassBundleEvent(5, 990, 1490, 20000001)));
        Assert.That(b.Get(out long a, out long bb, out int item), Is.True);
        Assert.That((a, bb, item), Is.EqualTo((990L, 1490L, 20000001)));
        Assert.That(changes, Is.EqualTo(1));

        // a held id is not started again (kind 1, the add list)
        b.Apply(Started(1, new MapleSurvivalPassBundleEvent(5, 1, 2, 3)));
        b.Get(out a, out _, out _);
        Assert.That(a, Is.EqualTo(990L));
        Assert.That(changes, Is.EqualTo(1));

        // kind 3 replaces the held event of the id: its end, then the new start
        b.Apply(Started(3, new MapleSurvivalPassBundleEvent(5, 500, 900, 20000002)));
        Assert.That(b.Get(out a, out bb, out item), Is.True);
        Assert.That((a, bb, item), Is.EqualTo((500L, 900L, 20000002)));
        Assert.That(changes, Is.EqualTo(3));

        // a removal of an id not held changes nothing; of the held one clears the slot
        b.Apply(Removed(6));
        Assert.That(b.On, Is.True);
        b.Apply(Removed(5));
        Assert.That(b.Get(out a, out bb, out item), Is.False);
        Assert.That((a, bb, item), Is.EqualTo((0L, 0L, 0)));
        Assert.That(changes, Is.EqualTo(4));

        // the manager's clear (a new session) ends what is held
        b.Apply(Started(0, new MapleSurvivalPassBundleEvent(7, 1, 2, 3)));
        b.Clear();
        Assert.That(b.On, Is.False);
        b.Clear();
        Assert.That(changes, Is.EqualTo(6), "a clear with nothing held raises nothing");
    }

    [Test]
    [GameData]
    public void TheWindowClosesAtLoadWithoutTheEvent()
    {
        var r = Open();
        Assert.That(r.C.DefaultPrice, Is.Zero);
        Assert.That(r.C.Label(false), Is.Null, "no button bound");
        r.Tick(60);
        Assert.That(r.Unloaded, Is.True, "closed at load");
    }

    [Test]
    [GameData]
    public void TheWindowShowsThePricesTheBonusItemAndThePlainPrice()
    {
        var (packs, _) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        int item = BonusItem(model);
        var bundle = new MapleSurvivalPassBundle();
        bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(5, 990, 1490, item)));
        var r = Open(bundle);
        Assert.That((r.C.DefaultPrice, r.C.BundlePrice, r.C.BonusItemId), Is.EqualTo((990L, 1490L, item)));
        Assert.That(r.C.Label(false), Is.EqualTo("990"));
        Assert.That(r.C.Label(true), Is.EqualTo("1490"));
        Assert.That(r.C.OriginPriceText, Is.EqualTo("990"), "the plain price on the bundle button while it is the lower one");
        var slot = r.Find("m_bonusItemSlot");
        Assert.That(slot, Is.Not.Null);
        Assert.That((uint)Rt.ToNumber(r.Host.Get(r.Host.Get(slot, "data"), "itemID")), Is.EqualTo((uint)item));

        // the event ends: the window closes
        bundle.Apply(Removed(5));
        r.Tick(60);
        Assert.That(r.Unloaded, Is.True);

        // a window opened on an event whose plain price is not below the bundle's leaves m_originPrice empty
        bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(6, 1500, 1490, item)));
        r = Open(bundle);
        Assert.That(r.C.Label(false), Is.EqualTo("1500"));
        Assert.That(r.C.OriginPriceText, Is.EqualTo(""));

        // an update of the event (kind 3) closes the open window too: GameEventManagerCli::Update ends the previous event first
        // (GameEvent::vfunc_7), whose BuyBundle_OnBundle finds the bundle off
        bundle.Apply(Started(3, new MapleSurvivalPassBundleEvent(6, 900, 1490, item)));
        r.Tick(60);
        Assert.That(r.Unloaded, Is.True);
        Assert.That(bundle.On, Is.True, "the new event holds the slot");
    }

    [Test]
    [GameData]
    public void EachButtonBuysAtItsPriceThenCloses()
    {
        foreach (bool bundled in new[] { false, true })
        {
            var (packs, _) = Data();
            int item = BonusItem(new UiModel(GameTables.Shared(packs, "en")));
            var bundle = new MapleSurvivalPassBundle();
            bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(5, 0x0102030405L, 0x0102030406L, item)));
            var r = Open(bundle);
            r.Click(r.Find(bundled ? "m_buyBundle" : "m_buyDefault"));
            var expect = new List<byte> { 0x22, (byte)(bundled ? 1 : 0) };
            expect.AddRange(BitConverter.GetBytes(bundled ? 0x0102030406L : 0x0102030405L));
            Assert.That(r.SentBytes, Is.EqualTo(new[] { expect.ToArray() }), bundled ? "bundle" : "default");
            r.Tick(60);
            Assert.That(r.Unloaded, Is.True, "closed after the buy");
        }
    }

    /// <summary>The global window: the plain price is the running period's, the event holds the bundle's price and the one before the
    /// discount; prices have thousands separators, the item its own rank.</summary>
    [Test]
    [GameData]
    public void TheGlobalWindowTakesThePlainPriceFromThePeriod()
    {
        var (packs, _) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        int item = BonusItem(model);
        var bundle = new MapleSurvivalPassBundle();
        bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(5, 1490, 2000, item)));
        var r = Open(bundle, r => { r.M.Gms2 = () => true; r.C.SeasonPrice = () => 1800; });
        Assert.That((r.C.Label(false), r.C.Label(true), r.C.OriginPriceText), Is.EqualTo(("1,800", "1,490", "2,000")));
        bundle.Apply(Removed(5));
        bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(6, 1490, 1490, item)));
        r = Open(bundle, r => { r.M.Gms2 = () => true; r.C.SeasonPrice = () => 800; });
        Assert.That(r.C.OriginPriceText, Is.EqualTo(""), "nothing off");
    }

    /// <summary>Each global buy: the merets first, the plain one only at the price still valid, and the window closes in every case.</summary>
    [Test]
    [GameData]
    public void TheGlobalButtonsCheckTheMeretsAndThePeriod()
    {
        var (packs, _) = Data();
        int item = BonusItem(new UiModel(GameTables.Shared(packs, "en")));
        (byte[][] Sent, int Notices) Buy(bool bundled, long merets, long priceNow)
        {
            var bundle = new MapleSurvivalPassBundle();
            bundle.Apply(Started(0, new MapleSurvivalPassBundleEvent(5, 1490, 2000, item)));
            long price = 800;
            var notices = new List<(string, int)>();
            var r = Open(bundle, r =>
            {
                r.M.Gms2 = () => true;
                r.C.SeasonPrice = () => price; r.C.HasMerets = p => merets >= p;
                r.C.CommonByKey = k => k; r.C.SystemNotice = (t, k) => notices.Add((t, k));
            });
            price = priceNow;
            r.Click(r.Find(bundled ? "m_buyBundle" : "m_buyDefault"));
            r.Tick(60);
            Assert.That(r.Unloaded, Is.True);
            Assert.That(notices, Is.All.EqualTo(("s_err_lack_merat", 1)));
            return (r.SentBytes, notices.Count);
        }
        byte[] Bytes(bool bundled, long price) => new byte[] { 0x22, (byte)(bundled ? 1 : 0) }.Concat(BitConverter.GetBytes(price)).ToArray();
        void Check((byte[][] Sent, int Notices) got, byte[] sent, int notices, string what)
        {
            Assert.That(got.Sent, Is.EqualTo(sent == null ? Array.Empty<byte[]>() : new[] { sent }), what);
            Assert.That(got.Notices, Is.EqualTo(notices), what);
        }
        Check(Buy(false, 800, 800), Bytes(false, 800), 0, "plain");
        Check(Buy(false, 799, 800), null, 1, "plain, too few merets");
        Check(Buy(false, 5000, 900), null, 0, "plain, the period's price changed");
        Check(Buy(true, 1490, 800), Bytes(true, 1490), 0, "bundle");
        Check(Buy(true, 1489, 800), null, 1, "bundle, too few merets");
        Check(Buy(true, 5000, 0), null, 0, "bundle, no period on sale");
    }

    [Test]
    [GameData]
    public void NoDataSetHasAPassBundleRow()
    {
        // GameEventMapleSurvivalPassBundle is a server game event (the server's own table); the client packs hold no bundle file
        var (packs, _) = Data();
        var names = packs.List("Xml").Where(e => e.Contains("bundle", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.That(names, Is.Empty);
    }
}
