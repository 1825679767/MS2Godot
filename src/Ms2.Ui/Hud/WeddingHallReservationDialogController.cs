using System.Globalization;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingHallReservationDialog (client/ms2/uiweddinghallreservationdialog.cpp, 0x140fdb090-0x140fe2150; "WeddingHallReservationDialog",
/// UI id 0x4f8d, movie uiweddinghallreservationdialog): the planner's booking wizard. The talk action (uitalkcinematic.cpp:1229) sets the
/// mode ("reservation" 0, "reservationChange" 1, "reservationCancel" 2) and the planner's package. OnLoadComplete fills the tab bar with the
/// pages of the mode (0: select, schedule, confirm; 1: change, select, schedule, confirm; 2: cancel), the pages' vfunc_9 their labels,
/// vfunc_10 the two button labels and vfunc_11 / vfunc_12 which buttons and tabs are enabled. onAddPage runs the page's vfunc_1
/// (set up), onButtonLeft / onButtonRight its vfunc_5 / vfunc_6 and every other callback its vfunc_4. The confirm page of a new booking opens
/// the bill dialog (0x4e7b, OpenReservationBill @0x140fdc180); its result sends the reservation, a change sends the change, the cancel page
/// the cancel; each closes the dialog and ends the NPC talk.
/// </summary>
public sealed class WeddingHallReservationDialogController : UiController
{
    /// <summary>The talk window's GetLowerCutGlobalY and GetIllustGlobalX (FindTalkCinematic(0x4e40)); -1 without it.</summary>
    public Func<int> LowerCutGlobalY = () => -1, IllustGlobalX = () => -1;

    /// <summary>vfunc_43 (uiweddinghallreservationdialog.cpp:171): beside the talk window when it is open, else top centre.</summary>
    public override void Layout(double stageW, double stageH) => TalkCinematicController.PlaceBesideTalk(Host, LowerCutGlobalY(), IllustGlobalX());

    public const int UiId = 0x4f8d;
    const string EntityClass = "scaleform.ms2.controls.dialog.Wedding.WeddingHallReservationDialog";

    public const string PageSelect = "PageSelect", PageSchedule = "PageSchedule", PageConfirm = "PageConfirm", PageChange = "PageChange", PageCancel = "PageCancel";

    /// <summary>SetMode: the talk action's argument, compared without case.</summary>
    public const int ModeReservation = 0, ModeChange = 1, ModeCancel = 2;

    /// <summary>The default portrait of a partner who is not in the field (FUN_140fdac50).</summary>
    public const string DefaultPortrait = "./Data/Resource/Image/Character/default.png";

    public override string Movie => "uiweddinghallreservationdialog";
    public override int LoadLayer => CommonDepth.CinematicDialog;   // m_2c = 0x1b (uiweddinghallreservationdialog.cpp:99): shown during the npc talk that opens it
    protected override bool TweenEnabled => true;   // UIWeddingHallReservationDialog ctor: SetTweenEnabled(1) (uiweddinghallreservationdialog.cpp:101)
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass(EntityClass);
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "WeddingHallReservationDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddinghallreservationdialog.cpp:100)

    public WeddingManagerState Manager = new();
    public WeddingHallTable Halls = new();
    public WeddingTable Table = new();
    public WeddingReservationRules Rules;
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public Func<long> CharacterId = () => 0;
    /// <summary>The own character's world (DAT_143ab2830), what the maintenance rows are keyed on.</summary>
    public Func<int> World = () => 0;
    /// <summary>CStringTable::FUN_141811980(3, field id): the hall's map name.</summary>
    public Func<int, string> HallName = _ => "";
    public Ms2.Net.Wire.IOutPacket Sent { get; private set; }
    public Action<Ms2.Net.Wire.IOutPacket> Send = _ => { };
    /// <summary>ShowSystemNotice of a common string text.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>WeddingManager::ShowError.</summary>
    public Action<int> ShowError = _ => { };
    public Action EndTalk = () => { };
    /// <summary>FindItemByTag != null: the reservation coupon is in the bag.</summary>
    public Func<int, bool> HasCoupon = _ => false;
    /// <summary>Opens the bill dialog (0x4e7b) with the data and this dialog as the owner.</summary>
    public Action<BillData> ShowBill = _ => { };
    /// <summary>The character's user is in the own field (<see cref="WeddingReservationRules.InField"/>).</summary>
    public Func<long, bool> InField = _ => false;
    /// <summary>GetPartnerProfileIconPath @0x140fdab30 (weddinghallreservationdata.cpp:41-48): the partner's profile picture while their
    /// user is in the own field, else the default portrait.</summary>
    public Func<WeddingPartner, string> Portrait = _ => DefaultPortrait;

    /// <summary>m_nPackage / m_nMode, set by the talk action before the dialog opens.</summary>
    public int Package { get; set; }
    public int Mode { get; set; }
    /// <summary>m_nTab, m_nHall, m_nTime, m_bNight.</summary>
    public int Tab { get; private set; }
    public int Hall { get; private set; }
    public long Time { get; private set; }
    public bool Night { get; private set; }

    /// <summary>The page clip that called onAddPage (m_currentPage); its name.</summary>
    public string CurrentPage { get; private set; }

    // the schedule page's state (m_date, m_bPrivate)
    long scheduleDate;
    bool schedulePrivate;

    /// <summary>The page names of the mode, in tab order.</summary>
    public IReadOnlyList<string> Pages => Mode switch
    {
        ModeCancel => new[] { PageCancel },
        ModeChange => new[] { PageChange, PageSelect, PageSchedule, PageConfirm },
        _ => new[] { PageSelect, PageSchedule, PageConfirm },
    };

    /// <summary>The talk action's pre-open step (uitalkcinematic.cpp:1229-1244): the package of the planner the talk is with, found by
    /// the npc data id (GetTalkNpcId @0x141b212f0 returns CNpc::GetNpcId, not the field object id), and the mode argument; no package
    /// (the npc is no planner, or no talk is open) ends the action.</summary>
    public static bool TryPrepare(WeddingHallTable halls, int talkNpcDataId, string argument, out int package, out int mode)
    {
        package = halls.PackageByPlanner(talkNpcDataId);
        mode = ModeOf(argument);
        return package != 0;
    }

    /// <summary>The talk action's mode argument (UITalkManager :1229): "reservation", "reservationChange", "reservationCancel".</summary>
    public static int ModeOf(string argument) => (argument ?? "").ToLowerInvariant() switch
    {
        "reservationchange" => ModeChange,
        "reservationcancel" => ModeCancel,
        _ => ModeReservation,
    };

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Hall = 0;
        Time = 0;
        // the schedule page's vfunc_7 (@0x140fe3a20): the shown day starts at the day four hours ahead, the public flag off
        scheduleDate = TruncateToDay(Now() + 4 * 3600);
        schedulePrivate = false;
        Rules ??= new WeddingReservationRules
        {
            Manager = Manager, Halls = Halls, Now = Now, CharacterId = CharacterId, InField = InField,
            ModifyLimitHour = Model?.Tables?.WeddingHallModifyLimitHour ?? 3, PromiseLimitDay = Model?.Tables?.WeddingPromiseLimitDay ?? 7,
        };
        FillTabs();
        UpdateTabEnable();
    }

    /// <summary>The tab bar (setupTabSize, one {page, label} row for each page, the first selected) of OnLoadComplete.</summary>
    void FillTabs()
    {
        if (Host?.Entity == null) return;
        var pages = Pages;
        Host.Invoke(Host.Entity, "setupTabSize", pages.Count);
        if (Host.Child("m_tab") is not { } bar) return;
        var dp = Host.Get(bar, "dataProvider");
        if (!Rt.IsNullish(dp))
        {
            Host.Invoke(dp, "cleanUp");
            foreach (string p in pages) Host.Invoke(dp, "push", Host.Obj(("page", p), ("label", PageLabel(p))));
        }
        Host.Set(bar, "selectedIndex", 0);
        Host.Invoke(bar, "invalidate");
        Host.Invoke(bar, "validateNow");
    }

    /// <summary>UpdateTabEnable: setTabEnable(i, the page's vfunc_12).</summary>
    public void UpdateTabEnable()
    {
        if (Host?.Entity == null) return;
        var pages = Pages;
        for (int i = 0; i < pages.Count; i++) Host.Invoke(Host.Entity, "setTabEnable", i, TabEnabled(pages[i]));
    }

    /// <summary>The pages' vfunc_12: the tab can be picked.</summary>
    public bool TabEnabled(string page) => page switch
    {
        PageSelect when Mode == ModeChange => Halls.HallsOf(Package).Any(h => h.Value.Grade >= TicketGrade()),
        PageSchedule => Hall != 0,
        PageConfirm => Hall != 0 && Time != 0,
        _ => true,
    };

    /// <summary>The pages' vfunc_9 (the tab label).</summary>
    public string PageLabel(string page) => Str(page switch
    {
        PageSelect => "s_wedding_reservation_select_page",
        PageSchedule => "s_wedding_reservation_schedule_page",
        PageConfirm => "s_wedding_reservation_confirm_page",
        PageChange => "s_wedding_reservation_change_page",
        _ => "s_wedding_reservation_cancel_page",
    });

    /// <summary>The pages' vfunc_10: the left (start) and right (end) button text.</summary>
    public string ButtonLabel(string page, bool left) => Str(page switch
    {
        PageSelect or PageSchedule => left ? "s_wedding_reservation_prev" : "s_wedding_reservation_next",
        PageConfirm => left ? "s_wedding_reservation_prev" : "s_wedding_reservation_reservation",
        PageChange => left ? "s_wedding_reservation_change_start" : "s_wedding_reservation_change_end",
        _ => left ? "s_wedding_reservation_cancel" : "s_wedding_reservation_cancel_end",
    });

    /// <summary>UpdateTabButtons: the labels and the enabled state of the two buttons (the pages' vfunc_11 is false for the first tab's left
    /// button of the select page).</summary>
    public void UpdateTabButtons()
    {
        if (Host?.Entity == null || CurrentPage == null) return;
        if (Host.Child("m_leftButton") is { } l)
        {
            Host.Set(l, "label", ButtonLabel(CurrentPage, true));
            Host.Set(l, "enabled", !(CurrentPage == PageSelect && Tab == 0));
        }
        if (Host.Child("m_rightButton") is { } r)
        {
            Host.Set(r, "label", ButtonLabel(CurrentPage, false));
            Host.Set(r, "enabled", true);
        }
    }

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onaddpage":
                if (args is { Length: > 0 }) AddPage(Arg(args, 0));
                return true;
            case "onremovepage":
                CurrentPage = null;
                return true;
            case "onchangetab":
                Tab = args is { Length: > 0 } ? (int)Num(args, 0) : 0;
                UpdateTabButtons();
                return true;
            case "onbuttonleft":
                ButtonLeft();
                return true;
            case "onbuttonright":
                ButtonRight();
                UpdateTabEnable();
                return true;
            case "onclosedialog":
                Close();
                return true;
        }
        return PageCallback(name, args);
    }

    static string Arg(object[] a, int i) => a.Length > i ? Convert.ToString(a[i], CultureInfo.InvariantCulture) ?? "" : "";
    static double Num(object[] a, int i) => a.Length > i ? Rt.ToNumber(a[i]) : 0;

    /// <summary>onAddPage: the page is the current one and runs its vfunc_1.</summary>
    public void AddPage(string name)
    {
        if (!Pages.Contains(name)) return;
        CurrentPage = name;
        switch (name)
        {
            case PageSelect: SetupSelect(); break;
            case PageSchedule: SetupSchedule(); break;
            default: SetupSummary(); break;
        }
        UpdateTabButtons();
    }

    object PageClip()
    {
        if (Host?.Entity == null) return null;
        var clip = Host.Get(Host.Entity, "m_currentPage");
        return Rt.IsNullish(clip) ? null : clip;
    }

    // ---- the buttons

    /// <summary>The pages' vfunc_5.</summary>
    void ButtonLeft()
    {
        switch (CurrentPage)
        {
            case PageChange: ChangeStart(); break;
            case PageCancel: SendReservationCancel(); Close(); break;
            default: SelectTab(Tab - 1); break;
        }
    }

    /// <summary>The pages' vfunc_6.</summary>
    void ButtonRight()
    {
        switch (CurrentPage)
        {
            case PageSelect:
                if (Hall == 0) Notice(Str("s_wedding_hall_reservation_select_hall")); else SelectTab(Tab + 1);
                break;
            case PageSchedule:
                if (Time == 0) Notice(Str("s_wedding_hall_reservation_select_time")); else SelectTab(Tab + 1);
                break;
            case PageConfirm: Confirm(); break;
            default: Close(); break;      // change, cancel: end the talk
        }
    }

    void SelectTab(int index)
    {
        if (index < 0 || index >= Pages.Count || Host?.Child("m_tab") is not { } bar) return;
        Host.Set(bar, "selectedIndex", index);
    }

    /// <summary>The change page's left button (vfunc_5): no hall of the package can take the booking gives s_wedding_hall_reservation_paclkage_err;
    /// a rule error is shown and ends the talk; else the next tab.</summary>
    void ChangeStart()
    {
        if (!Halls.HallsOf(Package).Any(h => h.Value.Grade >= TicketGrade()))
        {
            Notice(Str("s_wedding_hall_reservation_paclkage_err"));
            return;
        }
        int n = Rules.CheckReservationCancel(Manager.GetTicket(Now()), CharacterId());
        if (n != 0) { ShowError(n); Close(); return; }
        SelectTab(Tab + 1);
    }

    /// <summary>The confirm page's right button (vfunc_6).</summary>
    void Confirm()
    {
        if (Time == 0) { Notice(Str("s_wedding_hall_reservation_select_time")); return; }
        if (Hall == 0) { Notice(Str("s_wedding_hall_reservation_select_hall")); return; }
        if (Mode == ModeChange) SendReservationChange(); else OpenReservationBill();
    }

    int TicketGrade()
    {
        var t = Manager.GetTicket(Now());
        return Halls.Grade(t.PackageId, t.HallId);
    }

    // ---- the sends

    /// <summary>WeddingManager::SendReservationChange (weddingmanager.cpp:1010): not enabled 0x12, the partner not in the same field 0x22, a rule error
    /// against the own ticket as it is (m_ticket); else the change goes out.</summary>
    public bool SendReservationChange()
    {
        int n = !Manager.IsEnabled() ? 0x12 : !Rules.IsPartnerOnline() ? 0x22
            : Rules.CheckReservationChange(Manager.OwnTicket, Package, Hall, Time, Night, CharacterId());
        if (n != 0) { ShowError(n); return false; }
        Dispatch(WeddingAction.Change(Package, Hall, Time, Night));
        Close();
        return true;
    }

    /// <summary>WeddingManager::SendReservationCancel (weddingmanager.cpp:373-383): a rule error is shown, else the cancel goes out. The rule
    /// reads the manager's own ticket as it is (m_ticket), not GetTicket, which empties a ticket whose time has passed.</summary>
    public bool SendReservationCancel()
    {
        int n = Rules.CheckReservationCancel(Manager.OwnTicket, CharacterId());
        if (n != 0) { ShowError(n); return false; }
        Dispatch(WeddingAction.Cancel());
        return true;
    }

    void Dispatch(Ms2.Net.Wire.IOutPacket p) { Sent = p; Send(p); }

    /// <summary>WeddingManager::CanVisit: not enabled 0x12, the partner not in the same field 0x22, the visit rule against the booking time.</summary>
    public bool CanVisit()
    {
        int n = !Manager.IsEnabled() ? 0x12 : !Rules.IsPartnerOnline() ? 0x22 : Rules.CheckVisit(Manager.GetTicket(Now()), Time);
        if (n == 0) return true;
        ShowError(n);
        return false;
    }

    /// <summary>GetHallPrice (@0x140fdcb30, uiweddinghallreservationdialog.cpp:431-440): the selected hall's merat price, or 0 if not found.</summary>
    public uint HallPrice() => (uint)(Halls?.Find(Package, Hall)?.Merat ?? 0);

    /// <summary>OpenReservationBill (@0x140fdc180): the bill of the hall, with the class's coupon when the bag has one.</summary>
    public bool OpenReservationBill()
    {
        var h = Halls.Find(Package, Hall);
        if (h == null || !CanVisit()) return false;
        int coupon = h.Value.ReservationCouponId;
        bool hasCoupon = coupon != 0 && HasCoupon(coupon);
        var bill = new BillData
        {
            Answer = BillAnswered,
            Category = Str($"s_wedding_reservation_hall_bill_category_grade_{h.Value.Grade}"),
            Rows = new() { (HallName(HallFieldId()), MeratText(h.Value.Merat)) },
            ShopKind = 3,
            FeeType = 4,
            Price = (uint)h.Value.Merat,
        };
        if (hasCoupon)
        {
            bill.CheckText = Str("s_wedding_reservation_coupon_checkbox");
            bill.Warning = Str("s_wedding_reservation_coupon_warn");
            bill.Checked = true;
        }
        ShowBill(bill);
        return true;
    }

    /// <summary>The bill's answer (OnMessage 0x4e7b): result 0 with the coupon check sends the reservation, then the dialog closes.</summary>
    public void BillAnswered(int result, bool coupon)
    {
        if (result != 0) return;
        Dispatch(WeddingAction.Reserve(Package, Hall, Time, Night, coupon));
        Close();
    }

    /// <summary>vfunc_67: the dialog closes and the NPC talk ends (SendNpcTalkMode0).</summary>
    public override void Close()
    {
        base.Close();
        EndTalk();
    }

    // ---- shared text

    /// <summary>The bill's hall (uiweddinghallreservationdialog.cpp:349), asked only after a time is picked (CanVisit).</summary>
    int HallFieldId() => Halls.FieldId(Package, Hall, WeddingHallTable.IsNight(Time));
    string MeratText(long merat) => ClientFormat.Format(Model.Tables.Common(0x987) ?? "", Thousands(merat));
    string Str(string key) => Model.Tables?.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(Str(key), a);

    string YearMonthDayHour(long time)
    {
        var t = MsTime.LocalTm(time);
        return Fmt("s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
    }

    // ---- page callbacks (vfunc_4)

    bool PageCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onselectweddinghall":
                if (CurrentPage == PageSelect && args is { Length: > 0 }) SelectHall((int)Num(args, 0));
                return true;
            case "onprevday":
                if (CurrentPage == PageSchedule) { scheduleDate -= 86400; RefreshSchedule(); }
                return true;
            case "onnextday":
                if (CurrentPage == PageSchedule) { scheduleDate += 86400; RefreshSchedule(); }
                return true;
            case "onselecttime":
                if (CurrentPage == PageSchedule && args is { Length: > 0 }) SelectTime((int)Num(args, 0));
                return true;
            case "onselectpublic":
                if (CurrentPage == PageSchedule && args is { Length: > 0 }) { schedulePrivate = (int)Num(args, 0) == 0; Night = schedulePrivate; }
                return true;
        }
        return false;
    }

    // ---- PageSelect

    /// <summary>Whether the page names the night halls: only with a time picked (uiweddinghallreservationpageselect.cpp:113-116, :256-259).</summary>
    bool PageNight => Time != 0 && WeddingHallTable.IsNight(Time);

    /// <summary>The select page's vfunc_1: the package's halls as {id, label, enabled} rows (the change mode takes only a class at least the
    /// booking's), the kept hall or, with none kept, the first enabled one selected.</summary>
    void SetupSelect()
    {
        var clip = PageClip();
        if (clip == null || Host.Child("m_list", clip) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        bool night = PageNight;
        int floor = Mode == ModeChange ? TicketGrade() : 0;
        Host.Invoke(dp, "cleanUp");
        int selected = -1, index = 0;
        foreach (var (id, hall) in Halls.HallsOf(Package))
        {
            bool enabled = hall.Grade >= floor;
            Host.Invoke(dp, "push", Host.Obj(("id", id), ("label", HallName(night ? hall.NightFieldId : hall.FieldId)), ("enabled", enabled)));
            // a kept hall is selected by its id only (none when the package lacks it); with none kept, the first enabled one
            if (Hall != 0 ? id == Hall : enabled && selected < 0) selected = index;
            index++;
        }
        if (selected >= 0) Host.Set(list, "selectedIndex", selected);
        // the list's refresh (vfunc_24) makes the movie answer onSelectWeddingHall for the selected row, which shows the hall (setData) and
        // keeps it; the page does not select the hall itself
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>onSelectWeddingHall: the page shows the hall (setData) and the dialog keeps it (SetHall).</summary>
    public void SelectHall(int id)
    {
        if (Halls.Find(Package, id) is not { } h) return;
        Hall = id;
        var clip = PageClip();
        if (clip == null) return;
        bool night = PageNight;
        var item = new List<(string, object)> { ("price", MeratText(SlotPrice(h))) };
        binder?.Clear();
        binder ??= new ItemSlotBinder(Model, "UIWeddingHallReservationPageSelect");
        for (int i = 0; i < h.Rewards.Count; i++)   // one reward{n} per slot item (FUN_140fe4fb0, no cap)
            item.Add(($"reward{i}", binder.BindNewItem(h.Rewards[i].ItemId, h.Rewards[i].Rarity, h.Rewards[i].Count)));
        Host.Invoke(clip, "setData", Host.Obj(
            ("name", HallName(night ? h.NightFieldId : h.FieldId)),
            ("video", h.VideoPath ?? ""),
            ("desc", Str(h.Desc ?? "")),
            ("grade", h.Grade),
            ("item", Host.Obj(item.ToArray()))));
    }
    ItemSlotBinder binder;

    /// <summary>GetSlotPrice: a new booking costs the hall's merat; a change the new price less the booking's.</summary>
    long SlotPrice(WeddingHallTable.Hall h) =>
        Mode == ModeReservation ? h.Merat : h.Merat - Halls.Merat(Manager.GetTicket(Now()).PackageId, Manager.GetTicket(Now()).HallId);

    // ---- PageSchedule

    /// <summary>vfunc_7 (the reset) and vfunc_1: the date is the server time plus four hours cut to the day; the public radio and the hour
    /// of a time already picked are selected.</summary>
    void SetupSchedule()
    {
        // vfunc_1 (@0x140fe3440): a picked time shows its day, else the day stays the one shown last (set on open, moved by the arrows)
        if (Time != 0) scheduleDate = TruncateToDay(Time);
        schedulePrivate = Night;
        RefreshSchedule();
        var clip = PageClip();
        if (clip == null) return;
        if (Host.Get(clip, "m_publicGroup") is { } pg && !Rt.IsNullish(pg))
            Host.Invoke(pg, "setSelectedButtonByIndex", schedulePrivate ? 0 : 1, true);
        if (Time != 0 && Host.Get(clip, "m_timeGroup") is { } tg && !Rt.IsNullish(tg))
            Host.Invoke(tg, "setSelectedButtonByIndex", MsTime.LocalTm(Time).Hour, true);
    }

    /// <summary>TruncateToDay (@0x14086a6c0): the local midnight of the time.</summary>
    public static long TruncateToDay(long unix) =>
        (long)(MsTime.LocalTm(unix).Date - DateTime.UnixEpoch).TotalSeconds + MsTime.CalcZoneOffset;

    /// <summary>The hours FUN_140fe3c40 (@0x140fe3c40) gives setEnableTime for the shown day. Proxy state 1 (promised): from four hours
    /// ahead up to seven days after the promise time (the proxy's +0x28); state 2: up to seven days from now; any other state: every hour
    /// (0, 24). The start hour applies on the start's own day and later days open from 0; the end hour likewise on the end's day.</summary>
    public static (int From, int To) EnableHours(int proxyState, long promiseTime, long now, long date)
    {
        if (proxyState is not (1 or 2)) return (0, 24);
        long tStart = now + 4 * 3600, tEnd = (proxyState == 1 ? promiseTime : now) + 7 * 86400;
        int from = WeddingReservationRules.IsEarlierDay(tStart, date) ? 0 : MsTime.LocalTm(tStart).Hour;
        int to = WeddingReservationRules.IsEarlierDay(date, tEnd) ? 24 : MsTime.LocalTm(tEnd).Hour;
        return (from, to);
    }

    /// <summary>FUN_140fe3c40: the hours the date allows (setEnableTime(from, to)), the maintenance hours closed, the day buttons and the date text.</summary>
    public void RefreshSchedule()
    {
        var clip = PageClip();
        if (clip == null) return;
        var (from, to) = EnableHours(Manager.Proxy == null ? 0 : Manager.ProxyState, Manager.Proxy?.N28 ?? 0, Now(), scheduleDate);
        Host.Invoke(clip, "setEnableTime", from, to);
        for (int i = 0; i < 24; i++)
            if (Table.IsMaintenance(World(), scheduleDate + i * 3600L)) Host.Invoke(clip, "setDisabledTime", i);
        if (Host.Child("m_prev", clip) is { } prev) Host.Set(prev, "enabled", from == 0);
        if (Host.Child("m_next", clip) is { } next) Host.Set(next, "enabled", to == 24);
        if (Host.Child("m_date", clip) is { } date)
        {
            var d = MsTime.LocalTm(scheduleDate);
            Host.Set(date, "text", Fmt("s_common_month_day", d.Month, d.Day));
        }
    }

    /// <summary>onSelectTime(hour): -1 clears the time, else the time is the date's hour.</summary>
    public void SelectTime(int hour)
    {
        Time = hour < 0 ? 0 : scheduleDate + hour * 3600L;
    }

    // ---- PageConfirm / PageChange / PageCancel

    /// <summary>Streamer mode switched: the couple on the summary pages again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (CurrentPage is PageConfirm or PageChange or PageCancel) SetupSummary();
    }

    /// <summary>The confirm, change and cancel pages' vfunc_1: setData of the couple, the hall, the date, the public flag and the price.</summary>
    void SetupSummary()
    {
        var clip = PageClip();
        if (clip == null) return;
        var t = Manager.GetTicket(Now());
        bool fromTicket = CurrentPage is PageCancel or PageChange;
        int pkg = fromTicket ? t.PackageId : Package, hall = fromTicket ? t.HallId : Hall;
        long time = fromTicket ? t.Time : Time;
        bool night = fromTicket ? t.Public : Night;
        var proxy = Manager.Proxy;
        string groom = ShownName(proxy?.Groom.Name), bride = ShownName(proxy?.Bride.Name);
        long price = Halls.Merat(pkg, hall);
        if (CurrentPage == PageConfirm && Mode == ModeChange) price -= Halls.Merat(t.PackageId, t.HallId);
        Host.Invoke(clip, "setData", Host.Obj(
            ("groom", Host.Obj(("name", groom), ("iconPath", proxy == null ? DefaultPortrait : Portrait(proxy.Groom)))),
            ("bride", Host.Obj(("name", bride), ("iconPath", proxy == null ? DefaultPortrait : Portrait(proxy.Bride)))),
            ("hall", HallName(Halls.FieldId(pkg, hall, WeddingHallTable.IsNight(time)))),
            ("date", YearMonthDayHour(time)),
            ("isPublic", night),
            ("price", MeratText(price))));
    }
}
