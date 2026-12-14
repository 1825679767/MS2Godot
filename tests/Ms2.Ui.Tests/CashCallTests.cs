using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The air taxi call: CCashCallManager::FUN_140b030b0 (cashcallmanager.cpp:65, the exe's tail at 0x140b033de), the ticket count
/// FUN_140a5f7b0 (inventory.cpp:835), StateCashCall (statecashcalldata.cpp) and the RideOffActionCashCall request
/// (rideonaction.cpp:399).
/// </summary>
public class CashCallTests
{
    /// <summary>A player who can call: alive, idle, on foot, the field visited, no item, no VIP, no event.</summary>
    static CashCallFacts Ok() => new()
    {
        HasPlayer = true, StateId = 1, CanEnterCashCall = true, Visited = true,
        MeratAirTaxiPrice = CashCall.DefaultMeratAirTaxiPrice,
    };

    static (CashCall.Outcome, int, long) Start(CashCallFacts f) => (CashCall.Start(f, out int k, out long u), k, u);

    [Test]
    public void NoPlayerADeadOneOrOneAlreadyCallingIsRefused()
    {
        var f = Ok(); f.HasPlayer = false;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused));
        f = Ok(); f.Dead = true;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused));
        f = Ok(); f.StateId = 0x25;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "StateTaxiCall");
        f = Ok(); f.StateId = 0x2a;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "StateCashCall");
        f = Ok(); f.CanEnterCashCall = false;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "FUN_141527160(0x2a) refuses after the kind is picked");
    }

    [Test]
    public void AVisitedFieldTakesTheFreeEventThenAnAirTaxiThenAnAdvancedTicketThenMesos()
    {
        var f = Ok();
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindMeso, 0L)), "no ticket: the meso air taxi");
        f.AdvancedUid = 22;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 22L)), "FindItemByTag(0xb) when no air_taxi");
        f.AirTaxiUid = 11;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 11L)), "FindItemByTag(10) first");
        f.FreeAirTaxi = true;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 0L)), "a free air taxi event uses no item");
        f = Ok(); f.Vip = true; f.AirTaxiUid = 11;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 11L)), "VIP without feature 0x57 is a plain player");
        f.VipAirTaxiFeature = true; f.Visited = false;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 0L)), "VIP with feature 0x57 goes anywhere free");
    }

    [Test]
    public void AFieldNotVisitedNeedsThreeAdvancedTicketsOrMerats()
    {
        var f = Ok(); f.Visited = false; f.AirTaxiUid = 11; f.AdvancedUid = 22; f.AdvancedTickets = 2;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "two tickets and no merat feature");
        f.RegionJP = true;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 22L)), "JP needs one");
        f.RegionJP = false; f.AdvancedTickets = 3;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 22L)), "three: the advanced ticket, never the air_taxi");
        f.AdvancedUid = 0;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "counted but FindItemByTag(0xb) found none");
        f = Ok(); f.Visited = false; f.MeratAirTaxiFeature = true; f.MeratBalance = 389;
        Assert.That(Start(f).Item1, Is.EqualTo(CashCall.Outcome.Refused), "fewer merats than MeratAirTaxiPrice");
        f.MeratBalance = 390;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.Call, CashCall.KindMerat, 0L)));
    }

    [Test]
    public void ARiderRidesOffWithTheKindAndItem()
    {
        var f = Ok(); f.Riding = true; f.AirTaxiUid = 11; f.CanEnterCashCall = false;
        Assert.That(Start(f), Is.EqualTo((CashCall.Outcome.RideOff, CashCall.KindTicket, 11L)), "the ride off comes before FUN_141527160");
        static string Hex(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length)); }
        Assert.That(Hex(new RideOffCashCallRequest(0x01020304, 2, 0x0a0b0c0d0e0f1011)), Is.EqualTo("010400" + "04030201" + "02" + "11100F0E0D0C0B0A"));
        Assert.That(new RideOffCashCallRequest(1, 1, 0).Op, Is.EqualTo(Outbound.RequestRide));
        // the answer's action reads back with the three fields the state starts from (mypc.cpp:3420-3425)
        var r = new Maple2.PacketLib.Tools.ByteWriter(); r.WriteByte(4); r.WriteByte(0); r.WriteInt(7); r.WriteByte(2); r.WriteLong(11);
        var action = RideOffAction.Read(new Maple2.PacketLib.Tools.ByteReader(r.Buffer.AsSpan(0, r.Length).ToArray()));
        Assert.That(action, Is.EqualTo(new RideOffCashCall(0, 7, 2, 11)));
    }

    [Test]
    public void TheTicketCountSumsTheUsableItemsAmounts()
    {
        var items = new (long, long, bool, int, int)[]
        {
            (1, 0, true, CashCall.AdvancedAirTaxiTag, 2), (2, 0, false, CashCall.AdvancedAirTaxiTag, 5),
            (3, 0, true, CashCall.AirTaxiTag, 4), (4, 0, true, CashCall.AdvancedAirTaxiTag, 1),
        };
        Assert.That(CashCall.CountByTag(items, CashCall.AdvancedAirTaxiTag), Is.EqualTo(3));
        Assert.That(CashCall.CountByTag(items, CashCall.AirTaxiTag), Is.EqualTo(4));
        Assert.That(CashCall.CountByTag(items, 0), Is.Zero);
    }

    // ---- StateCashCall ----

    sealed class Host : ICashCallHost
    {
        public readonly List<string> Log = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly Dictionary<long, string> Bag = new();
        public readonly Dictionary<string, string> Resource = new()
        {
            ["EFFECT_AIRTAXI_CASH"] = "ETC/Eff_AirTaxi_Cash.xml", ["EFFECT_AIRTAXI_MESO"] = "ETC/Eff_AirTaxi_meso.xml",
        };
        public bool Shown = true;
        public void Send(IOutPacket packet) => Sent.Add(packet);
        public bool UseItem(long uid, string argument) { if (!Bag.ContainsKey(uid)) return false; Log.Add($"use {uid} {argument}"); return true; }
        public string ItemName(long uid) => Bag.TryGetValue(uid, out var n) ? n : null;
        public void SystemNotice(string text) => Log.Add("notice " + text);
        public string Common(int id) => $"[{id:x}{{0}}]";
        public string CommonResource(string key) => Resource.TryGetValue(key, out var v) ? v : "";
        public void StartCasting(string text, int durationMs) => Log.Add($"cast {text} {durationMs}");
        public void CancelCasting() => Log.Add("bar off");
        public void PlayAnimation(string name) => Log.Add("anim " + name);
        public void PlayIdle() => Log.Add("idle");
        public void SetShown(bool shown) { Shown = shown; Log.Add(shown ? "show" : "hide"); }
        public void SpawnEffect(string path) => Log.Add("effect " + path);
        public void EnterIdle() => Log.Add("rest");
        public int MedicDelayMs;
        public int MedicLeaveDelayMs() => MedicDelayMs;
        /// <summary>The held item's release: how often, and how many log lines were there before it.</summary>
        public int Releases, ReleasedAfter = -1;
        public void ReleaseHeldItem() { Releases++; ReleasedAfter = Log.Count; }
    }

    [Test]
    public void TheCallLetsGoOfTheHeldItemAfterTheAnimationAndBeforeTheBar()
    {
        // StateCashCall::vfunc_4 (statecashcalldata.cpp:170-178): PlayAnimation, then the own pc's PC::SendRequestCube, then the bar
        var h = new Host();
        new CashCallState(h).Begin(CashCall.KindMeso, 0, 2000062, 3000);
        Assert.That((h.Releases, h.ReleasedAfter), Is.EqualTo((1, 1)));
        Assert.That(h.Log, Is.EqualTo(new[] { "anim AirTaxi_A", "cast [64c{0}] 3000" }));
    }

    static void Run(CashCallState s, int ms) { for (int i = 0; i < ms / 10; i++) s.Tick(0.01); }

    [Test]
    public void TheMesoAirTaxiCastsArrivesHidesSendsModeThreeAndReturnsToIdle()
    {
        var h = new Host();
        var s = new CashCallState(h);
        s.Begin(CashCall.KindMeso, 0, 2000062, 3000);
        Assert.That(h.Log, Is.EqualTo(new[] { "anim AirTaxi_A", "cast [64c{0}] 3000" }));
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Cast));
        Run(s, 3090);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Cast), "the cast ends 100 ms after the bar");
        Run(s, 10);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Arrive));
        Assert.That(h.Log.Skip(2), Is.EqualTo(new[] { "bar off", "effect ETC/Eff_AirTaxi_meso.xml", "idle" }));
        Run(s, 3190);
        Assert.That((s.Phase, h.Shown), Is.EqualTo((CashCallState.Arrive, true)), "the meso helicopter waits 0xc80 ms");
        Run(s, 10);
        Assert.That((s.Phase, h.Shown), Is.EqualTo((CashCallState.Leave, false)), "OnArrived hides the pc");
        Assert.That(h.Sent, Is.Empty);
        Run(s, 1000);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Away));
        Assert.That(h.Sent, Is.EqualTo(new IOutPacket[] { new RequestTaxiCash(1, 2000062) }), "RequestTaxi mode 3 with the field");
        Run(s, 2990);
        Assert.That(s.Finished, Is.False);
        Run(s, 10);
        Assert.That((s.Finished, h.Shown), Is.EqualTo((true, true)), "vfunc_7(1): shown again, idle");
        Assert.That(h.Log.TakeLast(4), Is.EqualTo(new[] { "show", "bar off", "show", "rest" }),
            "vfunc_7(1): shown, vfunc_5 (the bar, shown), then StateIdle::vfunc_4's rest face, which clears the phone (stateidle.cpp:190)");
        Assert.That(h.Log.Count(l => l.StartsWith("notice")), Is.Zero, "sent: no notice on leave");
    }

    [Test]
    public void ATicketCallUsesTheItemWithTheFieldAndTheCashHelicopterWaitsOneSecond()
    {
        var h = new Host();
        h.Bag[55] = "Ticket";
        var s = new CashCallState(h);
        s.Begin(CashCall.KindTicket, 55, 2000062, 500);
        Run(s, 600);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Arrive));
        Run(s, 1000);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Leave), "EFFECT_AIRTAXI_CASH waits 1 s");
        Run(s, 1000);
        Assert.That(h.Sent, Is.Empty, "an item call sends no RequestTaxi");
        Assert.That(h.Log, Does.Contain("use 55 2000062"));
        // the merat call (kind 3, no item) is RequestTaxi mode 4; a call with no vehicle effect goes on at once
        h = new Host(); h.Resource.Clear();
        s = new CashCallState(h);
        s.Begin(CashCall.KindMerat, 0, 7, 500);
        Run(s, 600);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Leave), "no effect: 0x6d after 100 ms");
        Run(s, 100);
        Assert.That(h.Sent, Is.EqualTo(new IOutPacket[] { new RequestTaxiCash(3, 7) }));
    }

    [Test]
    public void AnotherPcsCallRunsThePhasesWithNoBarRequestNoticeOrHeldItem()
    {
        // StateCashCall for another PC (a record's state 0x2a): vfunc_4 (statecashcalldata.cpp:172-186) adds no 100 ms and does not
        // release a held item or start the bar; OnCastEnd's bar stop (:292-297), SendRequest (:381), the medic notice (:353) and
        // vfunc_5's notice and bar (:201-215) are the local player's; OnArrived's hide, vfunc_7(1) and vfunc_5's show are any PC's
        foreach (int kind in new[] { CashCall.KindMeso, CashCallItems.KindMedic })
        {
            var h = new Host { MedicDelayMs = 1500 };
            h.Bag[77] = "Medic";
            h.Resource["EFFECT_CASH_CALL_MEDIC"] = "ETC/Eff_Medic.xml";
            var s = new CashCallState(h);
            s.Begin(kind, 0, 0, 2800, local: false);
            Assert.That(s.Local, Is.False);
            Assert.That(h.Releases, Is.Zero);
            Run(s, 2790);
            Assert.That(s.Phase, Is.EqualTo(CashCallState.Cast));
            Run(s, 10);
            Assert.That(s.Phase, Is.EqualTo(CashCallState.Arrive), "no 100 ms after the cast");
            Run(s, 0xc80);
            Assert.That((s.Phase, h.Shown), Is.EqualTo((CashCallState.Leave, kind != CashCall.KindMeso)), "the meso air taxi hides the pc");
            Run(s, kind == CashCall.KindMeso ? 1000 : 100);
            Assert.That(s.Phase, Is.EqualTo(CashCallState.Away));
            Run(s, kind == CashCall.KindMeso ? 3000 : 1500);
            Assert.That((s.Finished, h.Shown), Is.EqualTo((true, true)));
            string anim = kind == CashCall.KindMeso ? "AirTaxi_A" : "EmergencyHelicopter_A";
            string fx = kind == CashCall.KindMeso ? "ETC/Eff_AirTaxi_meso.xml" : "ETC/Eff_Medic.xml";
            var expect = new List<string> { "anim " + anim, "effect " + fx, "idle" };
            if (kind == CashCall.KindMeso) expect.Add("hide");
            expect.AddRange(new[] { "show", "show", "rest" });
            Assert.That(h.Log, Is.EqualTo(expect), "no bar, no request, no notice");
            Assert.That(h.Sent, Is.Empty);
        }
    }

    [Test]
    public void TheMedicCallCastsWaitsItsLeaveDelayAndShowsTheCureNotice()
    {
        // kind 5: EmergencyHelicopter_A, TaxiCallDuration bar, EFFECT_CASH_CALL_MEDIC 0xc80, OnArrived 100 ms (the pc stays shown),
        // OnLeave: the item's use with the price 0, the notice 0x98 and CashCallMedicLeaveDelay (statecashcalldata.cpp:341-357)
        var h = new Host { MedicDelayMs = 1500 };
        h.Bag[77] = "Medic";
        h.Resource["EFFECT_CASH_CALL_MEDIC"] = "ETC/Eff_Medic.xml";
        var s = new CashCallState(h);
        s.Begin(CashCallItems.KindMedic, 77, 0, 3000);
        Assert.That(h.Log, Is.EqualTo(new[] { "anim EmergencyHelicopter_A", "cast [64c{0}] 3000" }));
        Run(s, 3100);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Arrive));
        Assert.That(h.Log, Does.Contain("effect ETC/Eff_Medic.xml"));
        Run(s, 0xc80 + 50);
        Assert.That((s.Phase, h.Shown), Is.EqualTo((CashCallState.Leave, true)), "the medic helicopter does not hide the pc");
        Assert.That(h.Log.Any(l => l.StartsWith("use")), Is.False);
        Run(s, 100);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Away));
        Assert.That(h.Log.Skip(h.Log.IndexOf("use 77 0")), Is.EqualTo(new[] { "use 77 0", "notice [98{0}]" }));
        Run(s, 1400);
        Assert.That(s.Finished, Is.False);
        Run(s, 100);
        Assert.That(s.Finished, Is.True, "CashCallMedicLeaveDelay (1.5 s) after the request");
        Assert.That(h.Log.Count(l => l.StartsWith("notice")), Is.EqualTo(1), "sent: no 'not used' notice on leave");
    }

    [Test]
    public void TheBlackMarketCallWaitsThreeSecondsAfterTheRequestAndTheBankHasNoVehicle()
    {
        var h = new Host();
        h.Bag[78] = "Pass";
        h.Resource["EFFECT_CASH_CALL_BLACK_MARKET"] = "ETC/Eff_Market.xml";
        var s = new CashCallState(h);
        s.Begin(CashCallItems.KindMarket, 78, 0, 3000);
        Assert.That(h.Log[0], Is.EqualTo("anim BlackMarketHelicopter_A"));
        Run(s, 3100 + 0xc80 + 50);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Leave));
        Run(s, 100);
        Assert.That((s.Phase, h.Log.Contains("use 78 0")), Is.EqualTo((CashCallState.Away, true)));
        Run(s, 2900);
        Assert.That(s.Finished, Is.False);
        Run(s, 150);
        Assert.That(s.Finished, Is.True);
        Assert.That(h.Log.Count(l => l.StartsWith("notice")), Is.Zero, "the market call shows no notice");
        // kind 6: its own cast text 0x65a, Object_React_A, BankCallDuration, no vehicle: 0x6d 100 ms after the cast, 100 ms after the request
        h = new Host();
        h.Bag[79] = "Bank";
        s = new CashCallState(h);
        s.Begin(CashCallItems.KindBank, 79, 0, 1000);
        Assert.That(h.Log, Is.EqualTo(new[] { "anim Object_React_A", "cast [65a{0}] 1000" }));
        Run(s, 1150);
        Assert.That(s.Phase, Is.EqualTo(CashCallState.Leave), "no station effect for kind 6");
        Assert.That(h.Log.Any(l => l.StartsWith("effect")), Is.False);
        Run(s, 100);
        Assert.That((s.Phase, h.Log.Contains("use 79 0")), Is.EqualTo((CashCallState.Away, true)));
        Run(s, 100);
        Assert.That(s.Finished, Is.True, "100 ms after the request");
    }

    [Test]
    public void ADamageHitReturnsTheCallToIdleWithTheNoticeOnlyBeforeTheRequest()
    {
        // vfunc_6 (statecashcalldata.cpp:273-278): vfunc_7(1) unless the phase is 0x69; vfunc_5 shows 0xa0 while the use is not sent
        var h = new Host();
        h.Bag[80] = "Bank";
        var s = new CashCallState(h);
        s.Begin(CashCallItems.KindBank, 80, 0, 1000);
        Run(s, 500);
        s.OnHit();
        Assert.That(s.Finished, Is.True);
        Assert.That(h.Log.Skip(2), Is.EqualTo(new[] { "show", "notice [a0Bank]", "bar off", "show", "rest" }));
        Assert.That(h.Log.Any(l => l.StartsWith("use")), Is.False, "the item is not used");
        s.OnHit();
        Assert.That(h.Log.Count, Is.EqualTo(7), "a left state takes no hit");

        h = new Host();
        h.Bag[81] = "Pass";
        s = new CashCallState(h);
        s.Begin(CashCallItems.KindMarket, 81, 0, 1000);
        Run(s, 1100 + 0xc80 + 150);
        Assert.That((s.Phase, h.Log.Contains("use 81 0")), Is.EqualTo((CashCallState.Away, true)));
        s.OnHit();
        Assert.That(s.Finished, Is.True, "the away wait ends at the hit");
        Assert.That(h.Log.Count(l => l.StartsWith("notice")), Is.Zero, "sent: no notice");
        Assert.That(h.Log[^1], Is.EqualTo("rest"));
    }

    static TaxiCallState TaxiCall(List<string> log)
    {
        var t = new TaxiCallState
        {
            CancelCasting = () => log.Add("bar off"), EnterIdle = () => log.Add("rest"), SetShown = shown => log.Add(shown ? "show" : "hide"),
        };
        t.Begin(true, 5, 3000, true);
        return t;
    }

    [Test]
    public void ADamageHitKeepingTheStateEndsTheTaxiCallToIdleExceptInThePhaseOfTheRequest()
    {
        // StateTaxiCall::vfunc_6 (@0x1417fdae0, statetaxicalldata.cpp:320-326), reached through the cash call's path (pc.cpp:952)
        CashCallState cash = null;
        HomeConvenientState home = null;
        var log = new List<string>();
        TaxiCallState taxi = TaxiCall(log);
        OwnCallHits.Kept(ref cash, ref taxi, ref home);
        Assert.That(taxi, Is.Null, "the call is gone");
        Assert.That(log, Is.EqualTo(new[] { "bar off", "show", "rest" }));

        log.Clear();
        taxi = TaxiCall(log);
        while (taxi.Phase != TaxiCallState.Leave) taxi.Tick(0.05);
        OwnCallHits.Kept(ref cash, ref taxi, ref home);
        Assert.That(taxi, Is.Not.Null, "0x69 takes no hit: the request goes out");
        Assert.That(taxi.Finished, Is.False);
    }

    [Test]
    public void AHitThatChangesTheStateLeavesTheTaxiCallWithoutTheIdleAndTheCashCallWithItsNotice()
    {
        // vfunc_59(0xd / 1 / 0x2b) runs the left state's vfunc_5 (pc.cpp:943-951): the bar closes, no rest face, no request
        var log = new List<string>();
        CashCallState cash = null;
        HomeConvenientState home = null;
        var taxi = TaxiCall(log);
        OwnCallHits.LeaveByHit(ref cash, ref taxi, ref home);
        Assert.That(taxi, Is.Null);
        Assert.That(log, Is.EqualTo(new[] { "bar off", "show" }));

        var h = new Host();
        h.Bag[80] = "Bank";
        cash = new CashCallState(h);
        cash.Begin(CashCallItems.KindBank, 80, 0, 1000);
        taxi = null;
        OwnCallHits.LeaveByHit(ref cash, ref taxi, ref home);
        Assert.That(cash, Is.Null);
        Assert.That(h.Log, Does.Contain("notice [a0Bank]"));
    }

    [Test]
    public void ATaxiCallThatEndedTakesNoSecondHit()
    {
        // vfunc_6 runs on the current state only (pc.cpp:952): once the call is left (vfunc_5) a hit reaches no taxi call, so no second
        // idle and no second bar stop
        var log = new List<string>();
        var taxi = TaxiCall(log);
        taxi.LeaveState();
        taxi.Cancel();
        Assert.That(log.Count(e => e == "rest"), Is.Zero, "no idle from a left call");
        Assert.That(log.Count(e => e == "bar off"), Is.EqualTo(1));
    }

    [Test]
    public void TheTaxiBodyHidesAtTheBoardingStepAndShowsWhenAHitEndsTheCall()
    {
        // vfunc_3 0x67 hides the pc (vfunc_23(1), statetaxicalldata.cpp:268); vfunc_6's vfunc_59(1) runs vfunc_5, which shows it
        // (vfunc_23(0), @0x1417fd600)
        var log = new List<string>();
        CashCallState cash = null;
        HomeConvenientState home = null;
        var taxi = TaxiCall(log);
        while (taxi.Phase != TaxiCallState.Ride) taxi.Tick(0.05);
        Assert.That(log, Is.EqualTo(new[] { "hide" }), "hidden at the end of 0x67, nothing before");
        OwnCallHits.Kept(ref cash, ref taxi, ref home);
        Assert.That(taxi, Is.Null);
        Assert.That(log, Is.EqualTo(new[] { "hide", "bar off", "show", "rest" }));

        log.Clear();
        taxi = TaxiCall(log);
        while (taxi.Phase != TaxiCallState.Away) taxi.Tick(0.05);
        while (!taxi.Finished) taxi.Tick(0.05);
        Assert.That(log, Is.EqualTo(new[] { "hide", "bar off", "show", "rest" }), "the default case shows the body and goes idle");
    }

    [Test]
    public void ACallKeepsTheHitReactionOnWaterWhereIdleDoesNot()
    {
        // StateIdle::vfunc_14 is 0 on water (stateidle.cpp:493); the call states keep State's m_n14 = 1 (state.cpp:569)
        Assert.That(OwnCallHits.TakesHits(onWater: true, callRuns: false), Is.False, "plain idle on water");
        Assert.That(OwnCallHits.TakesHits(onWater: true, callRuns: true), Is.True, "a call on water");
        Assert.That(OwnCallHits.TakesHits(onWater: false, callRuns: false), Is.True, "idle on land");
    }

    [Test]
    public void AMoveInTheCastLeavesWithTheItemsNoticeAndLaterPhasesHoldTheBody()
    {
        var h = new Host();
        h.Bag[55] = "Ticket";
        var s = new CashCallState(h);
        s.Begin(CashCall.KindTicket, 55, 9, 500);
        Assert.That(s.HoldsMove(false), Is.True, "the cast holds the body while no move comes");
        Assert.That(s.HoldsMove(true), Is.False, "a move in 0x6b goes to the walk state");
        Assert.That(s.Finished, Is.True);
        Assert.That(h.Log, Does.Contain("notice [a0Ticket]"), "vfunc_5: not sent, the item's notice 0xa0");
        Assert.That(h.Sent, Is.Empty);
        Assert.That(h.Log, Does.Not.Contain("rest"), "a move goes to the walk state (vfunc_59(2)), not StateIdle: no rest face");
        h = new Host();
        s = new CashCallState(h);
        s.Begin(CashCall.KindMeso, 0, 9, 500);
        Run(s, 600);
        Assert.That(s.HoldsMove(true), Is.True, "after the cast vfunc_8 returns first: the move is held");
        Assert.That(s.Finished, Is.False);
        s.LeaveState();
        Assert.That(h.Log.Count(l => l.StartsWith("notice")), Is.Zero, "no item, no notice");
    }

    [Test]
    public void TheDurationIsTheCallKindsConstant()
    {
        var k = new Dictionary<string, int> { ["TaxiCallDuration"] = 3000, ["AirTaxiCashCallDuration"] = 500, ["AirTaxiMesoCallDuration"] = 2500, ["BankCallDuration"] = 400 };
        int C(string key, int def) => k.TryGetValue(key, out var v) ? v : def;
        Assert.That(CashCallState.Duration(1, C, true), Is.EqualTo(2500));
        Assert.That(CashCallState.Duration(2, C, true), Is.EqualTo(500));
        Assert.That(CashCallState.Duration(3, C, true), Is.EqualTo(500));
        Assert.That(CashCallState.Duration(4, C, true), Is.EqualTo(3000));
        Assert.That(CashCallState.Duration(6, C, true), Is.EqualTo(400));
        Assert.That(CashCallState.Duration(1, C, false), Is.EqualTo(2300), "200 less for another pc");
        Assert.That(CashCallState.Duration(2, (_, d) => d, true), Is.Zero, "AirTaxiCashCallDuration's default is 0");
        Assert.That(CashCallState.AnimationName(5), Is.EqualTo("EmergencyHelicopter_A"));
        Assert.That(CashCallState.AnimationName(2), Is.EqualTo("AirTaxi_A"));
    }

    // StateCashCall::SpawnEffect: -UNIT_Y * MakeZRotation(z) = (sin z, -cos z), the facing; the turn (180 - z) - 90.
    [TestCase(0f, 0f, -150f, 90f)]
    [TestCase(90f, 150f, 0f, 0f)]
    [TestCase(180f, 0f, 150f, -90f)]
    [TestCase(-90f, -150f, 0f, 180f)]
    public void TheVehicleEffectSpawnsInFrontOfThePlayerAndTurnsWithItsFacing(float rotZ, float dx, float dy, float turn)
    {
        var (x, y, z) = CashCall.SpawnPlace(rotZ);
        Assert.That(x, Is.EqualTo(dx).Within(0.001f));
        Assert.That(y, Is.EqualTo(dy).Within(0.001f));
        Assert.That(z, Is.EqualTo(turn).Within(0.001f).Or.EqualTo(turn + 360f).Within(0.001f).Or.EqualTo(turn - 360f).Within(0.001f));
    }

    /// <summary>The offset is along the facing Player.FacingRotZ reads (godot forward (sin z, 0, cos z) is MS2 (sin z, -cos z)).</summary>
    [TestCase(0f)]
    [TestCase(37f)]
    [TestCase(-120f)]
    public void TheVehicleEffectOffsetIsAlongThePlayersFacing(float rotZ)
    {
        var (x, y, _) = CashCall.SpawnPlace(rotZ);
        float r = rotZ * System.MathF.PI / 180f;
        Assert.That(x * System.MathF.Sin(r) + y * -System.MathF.Cos(r), Is.EqualTo(CashCall.SpawnDistance).Within(0.01f));
    }

    /// <summary>A Gamebryo Z turn a is the godot yaw -a (a yaw y is MakeZRotation(-y)), so the effect's yaw is z - 90.</summary>
    [TestCase(0f, -90f)]
    [TestCase(90f, 0f)]
    [TestCase(180f, 90f)]
    public void TheVehicleEffectYawIsTheNegatedClientTurn(float rotZ, float yaw)
    {
        Assert.That(CashCall.SpawnYaw(rotZ), Is.EqualTo(yaw).Within(0.001f));
    }
}
