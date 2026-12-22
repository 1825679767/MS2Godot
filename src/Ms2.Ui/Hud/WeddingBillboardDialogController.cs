using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingBillboardDialog (client/ms2/uiweddingbillboarddialog.cpp, 0x140fc2c50-0x140fc6fa0; "WeddingBillboardDialog", UI id 0x4f90,
/// movie uiweddingbillboarddialog): the list of the booked weddings, twelve to a page. The ctor (@0x140fc2c50) turns the tween on.
/// OnLoadComplete (@0x140fc2e70) registers the packet handler for recv 0x12a (<see cref="OnTickets"/>) and asks for the list
/// (send WeddingBillboard, <see cref="WeddingBillboardRequest"/>); vfunc_67 (@0x140fc2dc0) is UIDialog's and unregisters it again. The
/// movie's onPrev / onNext move the page inside 0 to count / 12 and show it, onRefresh asks again, onAttend sends an invitation
/// request for the row's wedding number (WeddingManager::SendInvitation).
/// vfunc_43 (@0x140fc3280) places the movie at the centre, 50 up.
/// </summary>
public sealed class WeddingBillboardDialogController : UiController
{
    public const int UiId = 0x4f90;
    /// <summary>The tickets of one page (FUN_140fc3680's 12).</summary>
    public const int PageSize = 12;

    public override string Movie => "uiweddingbillboarddialog";
    protected override bool TweenEnabled => true;   // UIWeddingBillboardDialog ctor: SetTweenEnabled(1) (uiweddingbillboarddialog.cpp:123)
    /// <summary>Unused: the movie class adds no public method (only the compiler's component setup), see <see cref="FindEntity"/>.</summary>
    protected override string EntityMethod => "";
    /// <summary>The movie class (dialog.Wedding.WeddingBillboardDialog) adds no public method, so the entity is found by its class.</summary>
    const string EntityClass = "scaleform.ms2.controls.dialog.Wedding.WeddingBillboardDialog";

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }
    /// <summary>GetTypeName (@0x140fc2d40).</summary>
    public override string TypeName => "WeddingBillboardDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddingbillboarddialog.cpp:122)

    /// <summary>SendOp::WeddingBillboard through FUN_140710590.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>The hall rows (WeddingTable).</summary>
    public WeddingHallTable Halls = new();
    /// <summary>The local player's name (PC::vfunc_77); null without a local player (WorldService::GetLocalPlayer), where the page shows nothing.</summary>
    public Func<string> LocalName = () => null;
    /// <summary>The hall's map name (CStringTable::FUN_141811980(3, field id)).</summary>
    public Func<int, string> HallName = _ => "";
    /// <summary>onAttend: WeddingManager::SendInvitation(the row's wedding number). </summary>
    public Action<ulong> Attend = _ => { };

    readonly List<(long Sn, WeddingHallTicket Ticket)> tickets = new();
    bool registered;

    public int Page { get; private set; }
    public int TicketCount => tickets.Count;
    /// <summary>The wedding numbers the list showed the last time (after the public / own name filter).</summary>
    public IReadOnlyList<long> Shown => shown;
    readonly List<long> shown = new();

    /// <summary>OnLoadComplete (@0x140fc2e70): UIDialog's, the handler of recv 0x12a registered, then the list asked for.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        registered = true;
        Send(new WeddingBillboardRequest());
    }

    /// <summary>vfunc_67 (@0x140fc2dc0): UIDialog's, then the handler is unregistered.</summary>
    public override void Close()
    {
        base.Close();
        registered = false;
    }

    /// <summary>vfunc_43 (@0x140fc3280): UIDialog's, then the movie at the centre, 50 up.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 0, 0, -50);
    }

    /// <summary>FUN_140fc3300 (@0x140fc3300): type 4 is the ticket list, replacing the old one; sorted, then the page shown. Other types are ignored.
    /// Dropped while the handler is not registered (before the load, after the close).</summary>
    public void OnTickets(WeddingBillboardMessage m)
    {
        if (!registered || m is not WeddingBillboardMessage.List l) return;
        tickets.Clear();
        foreach (var e in l.Entries) tickets.Add((e.WeddingSn, e.Ticket));
        // std::sort(m_tickets, FUN_140fc3500): earlier first, equal times the dearer hall first
        var sorted = tickets.OrderBy(t => t.Ticket.Time).ThenByDescending(t => Halls.Merat(t.Ticket.PackageId, t.Ticket.HallId)).ToList();
        tickets.Clear();
        tickets.AddRange(sorted);
        Page = Math.Min(Page, LastPage);      // a shorter list than the one before
        ShowPage();
    }

    /// <summary>vfunc_28 (@0x140fc2f70): onAttend, onPrev, onNext and onRefresh.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onAttend", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 } && ulong.TryParse(Convert.ToString(args[0], System.Globalization.CultureInfo.InvariantCulture), out ulong sn)) Attend(sn);
            return true;
        }
        if (name.Equals("onPrev", StringComparison.OrdinalIgnoreCase)) { MovePage(-1); return true; }
        if (name.Equals("onNext", StringComparison.OrdinalIgnoreCase)) { MovePage(1); return true; }
        if (name.Equals("onRefresh", StringComparison.OrdinalIgnoreCase)) { Send(new WeddingBillboardRequest()); return true; }
        return false;
    }

    /// <summary>The page of the last ticket. The client's bound is size / 12 (uiweddingbillboarddialog.cpp), an empty page after a
    /// full last one.</summary>
    int LastPage => Math.Max(0, tickets.Count - 1) / PageSize;

    void MovePage(int step)
    {
        Page += step;
        if (Page < 0) Page = 0;
        if (Page > LastPage) Page = LastPage;
        ShowPage();
    }

    /// <summary>Streamer mode switched: the page's couples again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) ShowPage();
    }

    /// <summary>
    /// FUN_140fc3680 (@0x140fc3680): m_nextPage and m_prevPage are enabled or not, m_page shows the page number.
    /// DELIBERATE DEPARTURE: the exe enables m_nextPage on the last page and m_prevPage on the first one
    /// (uiweddingbillboarddialog.cpp:258-262, the comparisons the wrong way round: the movie's buttons take no click while
    /// disabled, so the tickets after the twelfth could never be seen); here each is enabled while there is a page to go to, as on
    /// the black market's (uiblackmarketpagemeso.cpp:378). The pages count from 1 in the text, where the exe's start at 0. With a local player m_list is refilled with the page's
    /// tickets that are public or the player's own (weddingSN, date, groomName, brideName, weddingHall) and m_notice is shown while
    /// it is empty.
    /// </summary>
    public void ShowPage()
    {
        if (Host?.Entity == null) return;
        int first = Page * PageSize;
        int end = Math.Clamp(first + PageSize, 0, tickets.Count);
        if (Host.Child("m_nextPage") is { } next) Host.Set(next, "enabled", end < tickets.Count);
        if (Host.Child("m_prevPage") is { } prev) Host.Set(prev, "enabled", first > 0);
        if (Host.Child("m_page") is { } pageText) Host.Set(pageText, "text", (Page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        shown.Clear();
        if (LocalName() is not { } me) return;
        bool empty = true;
        if (Host.Child("m_list") is { } list)
        {
            var dp = Host.Get(list, "dataProvider");
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
            for (int i = first; i < end; i++)
            {
                var (sn, t) = tickets[i];
                if (!t.Public && t.Bride != me && t.Groom != me) continue;
                var time = MsTime.LocalTm(t.Time);
                string date = ClientFormat.Format(Model.Tables.Common("s_common_year_month_day_hour") ?? "", time.Year, time.Month, time.Day, time.Hour);
                string hall = HallName(Halls.FieldId(t.PackageId, t.HallId, WeddingHallTable.IsNight(t.Time)));
                var row = Host.Obj(("weddingSN", ((ulong)sn).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("date", date),
                    ("groomName", ShownName(t.Groom)), ("brideName", ShownName(t.Bride)), ("weddingHall", hall));
                if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", row);
                shown.Add(sn);
                empty = false;
            }
            Host.Invoke(list, "invalidate");      // ASUIComponent::vfunc_24(true)
            Host.Invoke(list, "validateNow");
        }
        if (Host.Child("m_notice") is { } notice) Host.SetVisible(notice, empty);
    }
}
