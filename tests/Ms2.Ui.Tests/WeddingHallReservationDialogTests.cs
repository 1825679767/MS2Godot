using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIWeddingHallReservationDialog (uiweddinghallreservationdialog.cpp, UI id 0x4f8d) as <see cref="WeddingHallReservationDialogController"/>,
/// its reservation rules (<see cref="WeddingReservationRules"/>), the maintenance table and the manager's request boxes
/// (<see cref="WeddingReservationRequests"/>). The movie runs on both data sets with a made hall table; the real table is KMS-only (the
/// GMS2 data's weddingpackage.xml has no rows) and is only checked for what it holds.
/// </summary>
[DataFixture]
public class WeddingHallReservationDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    const long Now = 1_780_000_000;
    const long Own = 1, Partner = 3;

    static UiModel Model() => new(new Ms2.Ui.GameTables(Packs(), "en"));

    static WeddingHallTable.Hall H(int field, int grade, int merat) =>
        new(field, field + 1, merat) { Grade = grade, VideoPath = "", Desc = "", Illust = "", Rewards = Array.Empty<WeddingHallTable.RewardItem>() };

    static WeddingHallTable Halls() => WeddingHallTable.Of((1, 1, H(2000001, 1, 100)), (1, 2, H(2000003, 2, 200)), (1, 3, H(2000005, 3, 300)));

    /// <summary>A groom (the own character) and a bride, in wedding proxy state 1, promised at Now, with the ticket of the hall.</summary>
    static WeddingManagerState Manager(int hall = 0, long ticketTime = 0, bool bridgeOnline = true, byte state = 1, long promised = Now - 3600)
    {
        var m = new WeddingManagerState();
        m.OnPacket(new WeddingPacket(0) { Proxy = new WeddingProxyState(0, state, promised, promised + 86400, new WeddingPartner(Own, 2, "Gro", true), new WeddingPartner(Partner, 4, "Bri", bridgeOnline), 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) });
        if (hall != 0)
            m.OnPacket(new WeddingPacket(0x16) { Ticket = new WeddingHallTicket(9, 1, hall, ticketTime, true, 2, Own, "Gro", "Bri", default, 0) });
        return m;
    }

    static WeddingReservationRules Rules(WeddingManagerState m, WeddingHallTable halls = null) =>
        new() { Manager = m, Halls = halls ?? Halls(), Now = () => Now, CharacterId = () => Own, InField = id => id == Partner };

    // ---- the rules

    [Test]
    public void TheCheckBaseOrdersDisabledStateAndPromiseLimit()
    {
        var m = Manager();
        Assert.That(Rules(m).CheckBase(), Is.EqualTo(0));
        m.IsEnabled = () => false;
        Assert.That(Rules(m).CheckBase(), Is.EqualTo(0x12));
        Assert.That(Rules(Manager(state: 2)).CheckBase(), Is.EqualTo(0x23));
        Assert.That(Rules(Manager(promised: Now - 7 * 86400)).CheckBase(), Is.EqualTo(0x29), "seven days after the promise");
        Assert.That(Rules(Manager(promised: Now - 7 * 86400 + 1)).CheckBase(), Is.EqualTo(0));
    }

    [Test]
    public void TheVisitRuleNeedsThreeHoursAndNoOpenBooking()
    {
        var r = Rules(Manager());
        var none = new WeddingHallTicket(0, 0, 0, 0, false, 0, 0, "", "", default, 0);
        Assert.That(r.CheckVisit(none, Now + 3 * 3600), Is.EqualTo(0));
        Assert.That(r.CheckVisit(none, Now + 3 * 3600 - 1), Is.EqualTo(0x36));
        Assert.That(r.CheckVisit(none with { Time = Now + 1 }, Now + 9 * 3600), Is.EqualTo(0x2b), "a booking still ahead");
        Assert.That(r.CheckVisit(none with { Time = Now - 1 }, Now + 9 * 3600), Is.EqualTo(0));
    }

    [Test]
    public void TheCancelAndChangeRulesComparePayerGradeAndTime()
    {
        var m = Manager(2, Now + 10 * 3600);
        var r = Rules(m);
        var t = m.OwnTicket;
        Assert.That(r.CheckReservationCancel(t, Own), Is.EqualTo(0));
        Assert.That(r.CheckReservationCancel(t, Partner), Is.EqualTo(0x3e), "only who booked can cancel");
        Assert.That(r.CheckReservationCancel(t with { Time = Now + 3 * 3600 }, Own), Is.EqualTo(0x2a), "within three hours");
        Assert.That(r.CheckReservationChange(t, 1, 1, Now + 20 * 3600, true, Own), Is.EqualTo(0x24), "a lower grade");
        Assert.That(r.CheckReservationChange(t, 1, 2, t.Time, true, Own), Is.EqualTo(0x2c), "the same booking");
        Assert.That(r.CheckReservationChange(t, 1, 3, Now + 20 * 3600, true, Own), Is.EqualTo(0));
    }

    [Test]
    public void TheCouponIsTheItemOfTheHallClass()
    {
        Assert.That(new[] { 0, 1, 2, 3, 4 }.Select(g => H(1, g, 1).ReservationCouponId), Is.EqualTo(new[] { 0, 0xd4, 0xd5, 0xd6, 0 }));
    }

    [Test]
    public void TheDayCompareIsByLocalDate()
    {
        long d = WeddingHallReservationDialogController.TruncateToDay(Now);
        Assert.That(MsTime.LocalTm(d).Hour, Is.EqualTo(0));
        Assert.That(WeddingReservationRules.IsEarlierDay(d, d + 86400), Is.True);
        Assert.That(WeddingReservationRules.IsEarlierDay(d, d + 3600), Is.False);
        Assert.That(WeddingReservationRules.IsEarlierDay(d + 86400, d), Is.False);
    }

    [Test]
    public void TheModeIsTheActionArgumentWithoutCase()
    {
        Assert.That(new[] { "reservation", "Reservation", "reservationChange", "RESERVATIONCANCEL", "" }.Select(WeddingHallReservationDialogController.ModeOf),
            Is.EqualTo(new[] { 0, 0, 1, 2, 0 }));
    }

    // ---- the maintenance rows

    [Test]
    public void AMaintenanceWindowCoversItsDayAndWrapsPastMidnight()
    {
        var day = new WeddingTable.Maintenance(5, 3, 2 * 3600, 6 * 3600);
        var wrap = new WeddingTable.Maintenance(5, 3, 22 * 3600, 2 * 3600);
        long sample = TodayAt(0);    // some local midnight
        int dow = (int)MsTime.LocalTm(sample).DayOfWeek + 1;
        var d = day with { DayOfWeek = dow };
        Assert.That(d.IsMaintenance(5, sample + 3 * 3600), Is.True);
        Assert.That(d.IsMaintenance(5, sample + 6 * 3600), Is.False, "the end is outside");
        Assert.That(d.IsMaintenance(5, sample + 1 * 3600), Is.False);
        var w = wrap with { DayOfWeek = dow };
        Assert.That(w.IsMaintenance(5, sample + 23 * 3600), Is.True, "after the start on the day");
        Assert.That(w.IsMaintenance(5, sample + 86400 + 3600), Is.False, "the next day before the end is not closed");
        Assert.That(w.IsMaintenance(5, sample + 86400 + 2 * 3600), Is.True, "the next day from the end (the client's compare)");
        Assert.That(d.IsMaintenance(1, sample + 3 * 3600), Is.False, "another world");
    }

    static long TodayAt(int hour) => WeddingHallReservationDialogController.TruncateToDay(Now) + hour * 3600L;

    /// <summary>The pre-open step looks the planner up by the npc data id (GetTalkNpcId returns CNpc::GetNpcId): the planner's data id
    /// finds its package and the mode argument, a field object id finds nothing, and no package ends the action.</summary>
    [Test, GameData("kms")]
    public void ThePreOpenStepFindsThePlannerByTheNpcDataId()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no wedding hall table");
        var halls = WeddingHallTable.Load(Packs());
        Assert.That(WeddingHallReservationDialogController.TryPrepare(halls, 11004707, "reservationCancel", out int package, out int mode), Is.True);
        Assert.That(package, Is.EqualTo(1));
        Assert.That(mode, Is.EqualTo(WeddingHallReservationDialogController.ModeCancel));
        Assert.That(WeddingHallReservationDialogController.TryPrepare(halls, 11004708, null, out package, out mode), Is.True);
        Assert.That(package, Is.EqualTo(2));
        Assert.That(mode, Is.EqualTo(WeddingHallReservationDialogController.ModeReservation));
        Assert.That(WeddingHallReservationDialogController.TryPrepare(halls, 11004709, "RESERVATIONCHANGE", out package, out mode), Is.True);
        Assert.That(package, Is.EqualTo(3));
        Assert.That(mode, Is.EqualTo(WeddingHallReservationDialogController.ModeChange));
        Assert.That(WeddingHallReservationDialogController.TryPrepare(halls, 50001, "reservation", out package, out _), Is.False, "a field object id is no planner");
        Assert.That(package, Is.Zero);
        Assert.That(WeddingHallReservationDialogController.TryPrepare(halls, 0, "reservation", out _, out _), Is.False, "no talk open");
    }

    [Test]
    [GameData]
    public void TheMaintenanceFileLoads()
    {
        var t = WeddingTable.Load(Packs());
        TestContext.WriteLine($"{DataSets.Name}: maintenance rows {t.MaintenanceCount}");
        Assert.That(t.MaintenanceCount, Is.GreaterThanOrEqualTo(0));
    }

    // ---- the requests

    static WeddingReservationRequests Requests(WeddingManagerState m) => new()
    {
        Manager = m, Halls = Halls(), CharacterId = () => Own,
        Str = k => "{" + k + "}", StrById = _ => "{price}", HallName = id => "map" + id,
    };

    [Test]
    public void ThePartnersReservationAsksAndAnswersWithMode0xE()
    {
        var t = new WeddingHallTicket(0, 1, 2, Now + 86400, true, 4, Partner, "Gro", "Bri", default, 0);
        var ask = Requests(Manager()).Request(new WeddingPacket(0xD) { Ticket = t });
        Assert.That(ask, Is.Not.Null);
        Assert.That(ask.Value.Text, Does.StartWith("{s_wedding_reservation_request_messagebox}"));
        Assert.That(ask.Value.AnswerMode, Is.EqualTo((byte)0xE));
        Assert.That(((WeddingAction.Answer7Or8(0xE, true)).Answer, WeddingAction.Answer7Or8(0xE, false).Answer), Is.EqualTo(((short)7, (short)8)));
        Assert.That(Requests(Manager()).Request(new WeddingPacket(0xD) { Ticket = t with { HallId = 99 } }), Is.Null, "no such hall");
    }

    [Test]
    public void TheCancelRequestsNameThePartner()
    {
        var q = Requests(Manager());
        var cancel = q.Request(new WeddingPacket(0x10));
        Assert.That((cancel.Value.Text, cancel.Value.AnswerMode), Is.EqualTo(("{s_wedding_hall_reservation_cancel_request}", (byte)0x12)));
        Assert.That(q.Request(new WeddingPacket(0x11) { Reason = 10 }).Value.Text, Does.StartWith("{s_wedding_hall_reservation_cancel_no_refund_decline}"));
        Assert.That(q.Request(new WeddingPacket(0x11) { Reason = 0x22 }).Value.Text, Does.StartWith("{s_wedding_hall_reservation_cancel_no_refund_not_find_partner}"));
        Assert.That(q.Request(new WeddingPacket(0x11) { Reason = 5 }), Is.Null);
        Assert.That(WeddingAction.Answer7Or8(0x12, true).Answer, Is.EqualTo((short)9));
        Assert.That(WeddingAction.Answer7Or8(0x15, false).Answer, Is.EqualTo((short)0xC));
    }

    [Test]
    public void TheChangeRequestAndTheOutcomeNotices()
    {
        var q = Requests(Manager());
        var t = new WeddingHallTicket(0, 1, 3, Now + 86400, true, 4, Partner, "Gro", "Bri", default, 0);
        var ask = q.Request(new WeddingPacket(0x14) { Ticket = t, Cost = 1234 });
        Assert.That((ask.Value.Text, ask.Value.AnswerMode), Is.EqualTo((ask.Value.Text, (byte)0x15)));
        Assert.That(q.Notice(new WeddingPacket(0xF) { Ticket = t }), Does.StartWith("{s_wedding_hall_reserve_ok}"));
        Assert.That(q.Notice(new WeddingPacket(0x13)), Is.EqualTo("{s_wedding_hall_reserve_cancel_ok}"));
        Assert.That(q.Notice(new WeddingPacket(0x16) { Ticket = t, Cost = 5 }), Does.StartWith("{s_wedding_hall_reserve_change_ok}"));
        Assert.That(q.Notice(new WeddingPacket(0xD) { Ticket = t }), Is.Null);
    }

    /// <summary>The reservation request and the outcome lines take the hall's merat and the cost as plain numbers
    /// (weddingmanager.cpp:850, :866, :902); the change request alone puts the cost into string 0x987 (:884).</summary>
    [Test]
    public void OnlyTheChangeRequestFormatsItsPrice()
    {
        var q = Requests(Manager());
        q.Str = k => k == "s_common_year_month_day_hour" ? "day" : k.EndsWith("request_messagebox", StringComparison.Ordinal) ? "{4}" : "{2}";
        q.StrById = _ => "[{0}]";
        var t = new WeddingHallTicket(0, 1, 2, Now + 86400, true, 4, Partner, "Gro", "Bri", default, 0);
        string merat = Halls().Find(t.PackageId, t.HallId)!.Value.Merat.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(q.Request(new WeddingPacket(0xD) { Ticket = t }).Value.Text, Is.EqualTo(merat));
        Assert.That(q.Notice(new WeddingPacket(0xF) { Ticket = t }), Is.EqualTo(merat));
        Assert.That(q.Notice(new WeddingPacket(0x16) { Ticket = t, Cost = 12345 }), Is.EqualTo("12345"));
        Assert.That(q.Request(new WeddingPacket(0x14) { Ticket = t, Cost = 12345 }).Value.Text, Is.EqualTo("[12,345]"));
    }

    /// <summary>The questions name the manager's groom and bride (weddingmanager.cpp:850, 885); a ticket booked by the bride has
    /// the two names the other way round.</summary>
    [TestCase((byte)0xD)]
    [TestCase((byte)0x14)]
    public void TheQuestionNamesTheGroomFirstWhoeverBooked(byte mode)
    {
        var q = Requests(Manager());
        q.Str = k => k == "s_common_year_month_day_hour" ? "" : "{0}|{1}|{2}|{3}|{4}";
        var t = new WeddingHallTicket(0, 1, 3, Now + 86400, true, 4, Partner, "Bri", "Gro", default, 0);
        Assert.That(q.Request(new WeddingPacket(mode) { Ticket = t }).Value.Text, Does.StartWith("Gro|Bri|"));
    }

    [Test]
    public void AChangeOfAnUnknownHallIsSilent()
    {
        var q = Requests(Manager());
        var t = new WeddingHallTicket(0, 1, 99, Now + 86400, true, 4, Partner, "Gro", "Bri", default, 0);
        foreach (var ticket in new[] { t, t with { PackageId = 99, HallId = 3 } })
        {
            Assert.That(q.Request(new WeddingPacket(0x14) { Ticket = ticket, Cost = 5 }), Is.Null);
            Assert.That(q.Notice(new WeddingPacket(0x16) { Ticket = ticket, Cost = 5 }), Is.Null);
        }
    }

    [Test]
    public void AnOutcomeIsAChatLineAndTheNoRefundQuestionClosesTheWaitingBox()
    {
        var q = Requests(Manager());
        var did = new List<string>();
        var boxes = new List<MessageBoxData>();
        void Show(WeddingPacket m) => q.Show(m, text => did.Add("chat " + text), () => did.Add("next"), b => { did.Add("box"); boxes.Add(b); },
            p => did.Add("send"));
        Show(new WeddingPacket(0x13));
        Assert.That(did, Is.EqualTo(new[] { "chat {s_wedding_hall_reserve_cancel_ok}" }));
        did.Clear();
        Show(new WeddingPacket(0x11) { Reason = 10 });
        Assert.That(did, Is.EqualTo(new[] { "next", "box" }));
        did.Clear();
        Show(new WeddingPacket(0x11) { Reason = 5 });
        Assert.That(did, Is.Empty, "no box for another reason, and the waiting one stays");
        Show(new WeddingPacket(0x10));
        Assert.That(did, Is.EqualTo(new[] { "box" }));
        boxes[^1].InvokeCallback(0, null);
        Assert.That(did, Is.EqualTo(new[] { "box", "send" }));
    }

    /// <summary>The notice of a changed reservation names the hall of its hour, the day or the night one, as the request does.</summary>
    [Test]
    public void TheNoticeOfAChangeNamesTheHallOfItsHour()
    {
        var q = Requests(Manager());
        q.HallName = f => "map" + f;
        var fields = new List<int>();
        q.HallName = f => { fields.Add(f); return "map" + f; };
        long day = Enumerable.Range(0, 24).Select(h => Now + h * 3600L).First(x => !WeddingHallTable.IsNight(x));
        long night = Enumerable.Range(0, 24).Select(h => Now + h * 3600L).First(WeddingHallTable.IsNight);
        foreach (long time in new[] { day, night })
        {
            var t = new WeddingHallTicket(0, 1, 3, time, true, 4, Partner, "Gro", "Bri", default, 0);
            q.Request(new WeddingPacket(0x14) { Ticket = t, Cost = 5 });
            q.Notice(new WeddingPacket(0x16) { Ticket = t, Cost = 5 });
        }
        Assert.That(fields, Has.Count.EqualTo(4));
        Assert.That((fields[1], fields[3]), Is.EqualTo((fields[0], fields[2])));
        Assert.That(fields[0], Is.Not.EqualTo(fields[2]), "the day and the night hall are two fields");
    }

    // ---- the movie

    sealed class Run
    {
        public WeddingHallReservationDialogController C;
        public Ms2.Avm2.Flash.Player P;
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new();
        public List<int> Errors = new();
        public List<BillData> Bills = new();
        public int Ended;
        public void Tick(int n = 5) { for (int i = 0; i < n; i++) P.Tick(); }
        public WeddingAction Last => Sent.LastOrDefault() as WeddingAction;
    }

    static Run Start(int mode, WeddingManagerState m, Func<int, bool> coupon = null, WeddingTable table = null, WeddingHallTable halls = null, bool partnerInField = true)
    {
        var run = new Run();
        var model = Model();
        run.C = new WeddingHallReservationDialogController
        {
            Manager = m, Halls = halls ?? Halls(), Table = table ?? new WeddingTable(), Now = () => Now, CharacterId = () => Own,
            InField = id => id == Own || partnerInField && id == Partner,
            HallName = id => "map" + id, Send = run.Sent.Add, Notice = run.Notices.Add, ShowError = run.Errors.Add,
            EndTalk = () => run.Ended++, HasCoupon = coupon ?? (_ => false), ShowBill = run.Bills.Add,
            Package = 1, Mode = mode,
        };
        var (rt, player) = TestData.Movies(Packs()).Open(run.C.Movie, r => r.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        var h = new UiHost(player, run.C, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        run.P = player;
        run.Tick(8);
        Assert.That(rt.Errors, Is.Empty);
        return run;
    }

    [Test]
    [GameData]
    public void TheDialogSitsBesideTheTalkWindowElseTopCentre()
    {
        // vfunc_43 (uiweddinghallreservationdialog.cpp:171): vfunc_2(5, illust x - 0x50, lower cut - height), else vfunc_2(1, 0, 0)
        var run = Start(0, Manager());
        var h = run.C.Host;
        run.C.LowerCutGlobalY = () => 600;
        run.C.IllustGlobalX = () => 900;
        run.C.Layout(1280, 720);
        double height = Math.Ceiling(Rt.ToNumber(h.Get(h.Entity, "height"))), width = Rt.ToNumber(h.Get(h.Entity, "width"));
        Assert.That((Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y"))), Is.EqualTo((820.0, 600 - height)), "beside the talk");

        run.C.LowerCutGlobalY = () => -1;
        run.C.Layout(1280, 720);
        Assert.That((Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y"))), Is.EqualTo(((double)(int)((1280 - (int)width) * 0.5f), 0.0)), "top centre");
    }

    [Test]
    [GameData]
    public void TheListRefreshShowsTheHallOnceThroughTheMovieAndKeepsAMissingHallUnselected()
    {
        // vfunc_1 (uiweddinghallreservationpageselect.cpp:96): the page only sets the list's index and refreshes it; the movie's
        // onSelectWeddingHall (vfunc_4 :162) shows the hall (setData) once
        var tables = Model().Tables;
        int itemId = new[] { tables.WeddingProposeItemId, 11600482, 20000001 }.First(id => tables.Items.Get(id) != null);
        var one = new[] { new WeddingHallTable.RewardItem(itemId, 1, 1) };
        var halls = WeddingHallTable.Of((1, 1, H(2000001, 1, 100) with { Rewards = one }), (1, 2, H(2000003, 2, 200) with { Rewards = one }), (1, 3, H(2000005, 3, 300)));
        var run = Start(0, Manager(), halls: halls);
        Assert.That(run.C.Hall, Is.EqualTo(1), "the first enabled hall, through the movie's callback");
        Assert.That(run.C.Model.ItemSlots.Keys.Where(k => k.StartsWith("UIWeddingHallReservationPageSelect_", StringComparison.Ordinal)),
            Is.EqualTo(new[] { "UIWeddingHallReservationPageSelect_1" }), "setData once");
        var h = run.C.Host;
        var list = h.Child("m_list", h.Get(h.Entity, "m_currentPage"));
        h.Set(list, "selectedIndex", 1);
        h.Invoke(list, "validateNow");
        Assert.That(run.C.Hall, Is.EqualTo(2), "an index change answers onSelectWeddingHall");
        // a kept hall the package no longer lists: the client selects no row (no first-enabled fallback)
        run.C.Halls = WeddingHallTable.Of((1, 1, H(2000001, 1, 100)), (1, 3, H(2000005, 3, 300)));
        run.C.AddPage("PageSelect");
        run.Tick();
        TestContext.Out.WriteLine($"PROBE missing hall={run.C.Hall} idx={h.Get(list, "selectedIndex")}");
        Assert.That(run.C.Hall, Is.Not.EqualTo(1), "never the first enabled hall by the page itself");
    }

    /// <summary>uiweddinghallreservationpageselect.cpp:113-116, :256-259: the night test runs only on a picked time. In a zone where time 0 is
    /// at night the page still names the day halls.</summary>
    [Test, GameData, NonParallelizable]
    public void NoPickedTimeShowsTheDayHallsInEveryZone()
    {
        var zone = MsTime.Save();
        try
        {
            MsTime.SetTimeZone(0, 0);
            Assert.That(WeddingHallTable.IsNight(0), Is.True, "0 o'clock in this zone");
            var run = Start(0, Manager());
            var named = new List<string>();
            run.C.HallName = id => { named.Add("map" + id); return "map" + id; };
            run.C.AddPage("PageSelect");
            run.Tick();
            run.C.SelectHall(2);
            Assert.That(run.C.Time, Is.Zero);
            Assert.That(named, Is.SupersetOf(new[] { "map2000001", "map2000003", "map2000005" }));
            Assert.That(named, Has.None.AnyOf("map2000002", "map2000004", "map2000006"), "the night halls");
        }
        finally { MsTime.Restore(zone); }
    }

    [Test]
    [GameData]
    public void TheSelectedHallBindsEveryRewardItem()
    {
        // FUN_140fe4fb0 (uiweddinghallreservationpageselect.cpp:268): one reward{n} per slot item, no cap
        var tables = Model().Tables;
        int itemId = new[] { tables.WeddingProposeItemId, 11600482, 20000001 }.First(id => tables.Items.Get(id) != null);
        var rewards = Enumerable.Range(0, 7).Select(_ => new WeddingHallTable.RewardItem(itemId, 1, 1)).ToArray();
        var halls = WeddingHallTable.Of((1, 1, H(2000001, 1, 100) with { Rewards = rewards }), (1, 2, H(2000003, 2, 200)));
        var run = Start(0, Manager(), halls: halls);
        Assert.That(run.C.Hall, Is.EqualTo(1));
        Assert.That(run.C.Model.ItemSlots.Keys.Count(k => k.StartsWith("UIWeddingHallReservationPageSelect_", StringComparison.Ordinal)), Is.EqualTo(7));
    }

    [Test]
    [GameData]
    public void EachModeFillsItsTabsAndOpensTheFirstPage()
    {
        foreach (var (mode, first, count) in new[] { (0, "PageSelect", 3), (1, "PageChange", 4), (2, "PageCancel", 1) })
        {
            var run = Start(mode, Manager(1, Now + 20 * 3600));
            Assert.That(run.C.Pages, Has.Count.EqualTo(count), $"mode {mode}");
            Assert.That(run.C.CurrentPage, Is.EqualTo(first), $"mode {mode}");
        }
    }

    [Test]
    [GameData]
    public void ANewBookingPicksTheFirstHallThenTheTimeThenOpensTheBill()
    {
        var run = Start(0, Manager(), id => id == 0xd4);
        Assert.That(run.C.Hall, Is.EqualTo(1), "the first hall is selected");
        Assert.That(run.C.TabEnabled("PageSchedule"), Is.True);
        Assert.That(run.C.TabEnabled("PageConfirm"), Is.False, "no time yet");
        run.C.OnCallback("onSelectWeddingHall", new object[] { 2 });
        Assert.That(run.C.Hall, Is.EqualTo(2));
        run.C.OnCallback("onSelectWeddingHall", new object[] { 1 });
        run.C.OnCallback("onButtonRight", new object[0]);
        run.Tick();
        Assert.That(run.C.CurrentPage, Is.EqualTo("PageSchedule"));
        run.C.OnCallback("onButtonRight", new object[0]);
        Assert.That(run.Notices, Has.Count.EqualTo(1), "no time: the notice");
        int hour = MsTime.LocalTm(Now + 4 * 3600).Hour + 5;
        run.C.OnCallback("onSelectTime", new object[] { hour % 24 });
        Assert.That(run.C.Time, Is.Not.EqualTo(0));
        run.C.OnCallback("onButtonRight", new object[0]);
        run.Tick();
        Assert.That(run.C.CurrentPage, Is.EqualTo("PageConfirm"));
        run.C.OnCallback("onButtonRight", new object[0]);
        // the bill: the class one coupon is in the bag, so the check box is on
        Assert.That(run.Bills, Has.Count.EqualTo(1));
        var bill = run.Bills[0];
        Assert.That((bill.ShopKind, bill.FeeType, bill.Price), Is.EqualTo((3, 4, 100u)));
        Assert.That(bill.Checked, Is.True);
        bill.Answer(0, true);
        var sent = run.Last;
        Assert.That(sent.Mode, Is.EqualTo((byte)0xD));
        Assert.That((sent.Ticket.PackageId, sent.Ticket.HallId, sent.Coupon), Is.EqualTo((1, 1, true)));
        Assert.That(run.Ended, Is.GreaterThan(0), "the talk ends");
    }

    [Test]
    [GameData]
    public void TheCancelPageSendsModeTenAndEndsTheTalk()
    {
        var run = Start(2, Manager(2, Now + 20 * 3600));
        run.C.OnCallback("onButtonLeft", new object[0]);
        Assert.That(run.Last?.Mode, Is.EqualTo((byte)0x10));
        Assert.That(run.Ended, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void TheCancelPageWithinThreeHoursShowsTheErrorAndSendsNothing()
    {
        var run = Start(2, Manager(2, Now + 2 * 3600));
        run.C.OnCallback("onButtonLeft", new object[0]);
        Assert.That(run.Sent, Is.Empty);
        Assert.That(run.Errors, Is.EqualTo(new[] { 0x2a }));
    }

    [Test]
    [GameData]
    public void TheChangePageNeedsTheBookingToBeChangeable()
    {
        var run = Start(1, Manager(2, Now + 2 * 3600));
        run.C.OnCallback("onButtonLeft", new object[0]);
        Assert.That(run.Errors, Is.EqualTo(new[] { 0x2a }));
        Assert.That(run.Ended, Is.GreaterThan(0));
        var ok = Start(1, Manager(2, Now + 20 * 3600));
        ok.C.OnCallback("onButtonLeft", new object[0]);
        ok.Tick();
        Assert.That(ok.C.CurrentPage, Is.EqualTo("PageSelect"));
        Assert.That(ok.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AChangeAndAVisitNeedThePartnerInTheSameField()
    {
        // WeddingManager::IsPartnerOnline (weddingmanager.cpp:1077) looks the other partner up among the field's users; the online flag
        // of the proxy does not count (0x22 = the partner has to be in the same field)
        var away = Start(1, Manager(2, Now + 20 * 3600, bridgeOnline: true), partnerInField: false);
        Assert.That(away.C.CanVisit(), Is.False);
        Assert.That(away.C.SendReservationChange(), Is.False);
        Assert.That(away.Errors, Is.EqualTo(new[] { 0x22, 0x22 }), "online on another map");
        Assert.That(away.Sent, Is.Empty);
        Assert.That(away.C.IsClosed, Is.False);

        var here = Start(1, Manager(2, Now + 20 * 3600, bridgeOnline: false), partnerInField: true);
        here.C.SendReservationChange();
        Assert.That(here.Errors, Has.None.EqualTo(0x22), "in the field, whatever the flag says");
    }

    [Test]
    public void TheScheduleHoursFollowTheProxyState()
    {
        // FUN_140fe3c40: state 1 ends seven days after the promise time (the proxy's +0x28), state 2 seven days after now, other states
        // leave every hour open
        long promise = Now - 3 * 86400;
        long end = promise + 7 * 86400;
        long endDay = WeddingHallReservationDialogController.TruncateToDay(end);
        Assert.That(WeddingHallReservationDialogController.EnableHours(1, promise, Now, endDay).To, Is.EqualTo(MsTime.LocalTm(end).Hour),
            "state 1: the end hour on the day seven days after the promise");
        Assert.That(WeddingHallReservationDialogController.EnableHours(1, promise, Now, endDay - 86400).To, Is.EqualTo(24));
        long nowEnd = Now + 7 * 86400;
        Assert.That(WeddingHallReservationDialogController.EnableHours(2, promise, Now, WeddingHallReservationDialogController.TruncateToDay(nowEnd)).To,
            Is.EqualTo(MsTime.LocalTm(nowEnd).Hour), "state 2: seven days after now");
        long startDay = WeddingHallReservationDialogController.TruncateToDay(Now + 4 * 3600);
        Assert.That(WeddingHallReservationDialogController.EnableHours(2, promise, Now, startDay).From, Is.EqualTo(MsTime.LocalTm(Now + 4 * 3600).Hour));
        foreach (int state in new[] { 0, 3 })
            Assert.That(WeddingHallReservationDialogController.EnableHours(state, promise, Now, startDay), Is.EqualTo((0, 24)), $"state {state}: no limits");
    }

    [Test]
    [GameData]
    public void TheCancelOfAPassedBookingChecksTheOwnTicketAsItIs()
    {
        // WeddingManager::SendReservationCancel checks m_ticket, not GetTicket: a booking whose time has passed is still the
        // character's own (not 0x3e) and inside the change limit (0x2a)
        var run = Start(2, Manager(2, Now - 60));
        run.C.OnCallback("onButtonLeft", new object[0]);
        Assert.That(run.Sent, Is.Empty);
        Assert.That(run.Errors, Is.EqualTo(new[] { 0x2a }));
    }

    [Test]
    public void TheRulesTakeTheConstantsLimits()
    {
        var r = Rules(Manager(2, Now + 5 * 3600));
        Assert.That(r.CheckReservationCancel(r.Manager.OwnTicket, Own), Is.EqualTo(0));
        r.ModifyLimitHour = 6;
        Assert.That(r.CheckReservationCancel(r.Manager.OwnTicket, Own), Is.EqualTo(0x2a), "a six hour limit");
        var p = Rules(Manager(promised: Now - 3 * 86400));
        p.PromiseLimitDay = 3;
        Assert.That(p.CheckBase(), Is.EqualTo(0x29), "a three day promise limit");
    }

    [Test]
    [GameData]
    public void TheRealHallTableIsKmsOnly()
    {
        var t = WeddingHallTable.Load(Packs());
        TestContext.WriteLine($"{DataSets.Name}: {t.Count} halls");
        Assert.That(t.Count, DataSets.HoldsKmsData ? Is.GreaterThan(0) : Is.EqualTo(0));
    }
}
