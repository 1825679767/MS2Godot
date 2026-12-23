using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// WeddingManager's answers to the reservation packets (weddingmanager.cpp): the partner's reservation (mode 0xD), cancel (0x10), no-refund
/// cancel (0x11) and change (0x14) ask a Yes/No message box whose answer goes back as mode 0xE, 0x12, 0x11 or 0x15 (Yes 7/9/0xB, No 8/10/0xC);
/// the hall's own reserved (0xF), cancelled (0x13) and changed (0x16) are a chat line. The texts come from the ticket and the hall table.
/// </summary>
public sealed class WeddingReservationRequests
{
    public WeddingManagerState Manager = new();
    public WeddingHallTable Halls = new();
    public Func<long> CharacterId = () => 0;
    /// <summary>The text to draw for a player's name (streamer mode); what is sent and looked up keeps the real one.</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>The common string of a key, and of an id (0x987 is the merat price text).</summary>
    public Func<string, string> Str = _ => "";
    public Func<int, string> StrById = _ => "";
    public Func<int, string> HallName = _ => "";

    /// <summary>GetPartnerName: the other partner of the own character.</summary>
    string PartnerName => WeddingManagerState.Self(Manager.Proxy, CharacterId()).Name ?? "";
    string ShownPartner => ShownName(PartnerName);
    /// <summary>m_proxy's couple (weddingmanager.cpp:850, 885), not the ticket's names: those come in the order the hall was booked.</summary>
    string Groom => Manager.Proxy?.Groom.Name ?? "";
    string Bride => Manager.Proxy?.Bride.Name ?? "";

    string Fmt(string key, params object[] a) => ClientFormat.Format(Str(key), a);

    string DateText(long time)
    {
        var t = MsTime.LocalTm(time);
        return Fmt("s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
    }

    string Hall(WeddingHallTicket t) => HallName(Halls.FieldId(t.PackageId, t.HallId, WeddingHallTable.IsNight(t.Time)));
    /// <summary>Only the change request's price is formatted (weddingmanager.cpp:883); the other three texts take the bare number, their own
    /// words name the currency.</summary>
    string MeratText(long v) => ClientFormat.Format(StrById(0x987), v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Shows what the packet brings: an outcome is a chat line only (FUN_1412751b0(text, 0x14), :313, :866, :902), a request a Yes / No
    /// box; the no-refund question first closes the box that waited for the partner (<paramref name="closeWaiting"/>; the client's
    /// FUN_14151f200, :632, closes whichever box is up).</summary>
    public void Show(WeddingPacket m, Action<string> chatLine, Action closeWaiting, Action<MessageBoxData> showBox, Action<IOutPacket> send)
    {
        if (Notice(m) is { } notice) { chatLine(notice); return; }
        if (Request(m) is not { } ask) return;
        if (m.Mode == WeddingAction.NoRefundAnswer) closeWaiting();
        showBox(MessageBoxQueue.CreateWithCallback(ask.Text, 1, (button, _) =>
        {
            send(WeddingAction.Answer7Or8(ask.AnswerMode, button == 0));
            return true;
        }));
    }

    /// <summary>The box the packet asks, with the mode its answer goes out in; null when the packet asks none (or names no hall).</summary>
    public (string Text, byte AnswerMode)? Request(WeddingPacket m)
    {
        switch (m.Mode)
        {
            case WeddingAction.Reservation:
            {
                var t = m.Ticket;
                if (t == null || Halls.Find(t.PackageId, t.HallId) is not { } h) return null;
                return (Fmt("s_wedding_reservation_request_messagebox", ShownName(Groom), ShownName(Bride), Hall(t), DateText(t.Time), h.Merat),   // the plain number (weddingmanager.cpp:850)
                        WeddingAction.ReservationAnswer);
            }
            case WeddingAction.ReservationCancel:
                return (Fmt("s_wedding_hall_reservation_cancel_request", ShownPartner), WeddingAction.ReservationCancelAnswer);
            case WeddingAction.NoRefundAnswer:   // the same mode 0x11 in both directions
            {
                string key = m.Reason switch
                {
                    10 => "s_wedding_hall_reservation_cancel_no_refund_decline",
                    0x22 => "s_wedding_hall_reservation_cancel_no_refund_not_find_partner",
                    _ => null,
                };
                return key == null ? null : (Fmt(key, ShownPartner), WeddingAction.NoRefundAnswer);
            }
            case WeddingAction.ReservationChange:
            {
                var t = m.Ticket;
                if (t == null || Halls.Find(t.PackageId, t.HallId) == null) return null;
                return (Fmt("s_wedding_reservation_change_request_messagebox", ShownName(Groom), ShownName(Bride), Hall(t), DateText(t.Time), MeratText(m.Cost)),
                        WeddingAction.ReservationChangeAnswer);
            }
        }
        return null;
    }

    /// <summary>The chat line (FUN_1412751b0(.., 0x14)) of the packets that tell the outcome (OnReservationOk 0xF, OnReservationCancelOk 0x13, OnReservationChangeOk 0x16).</summary>
    public string Notice(WeddingPacket m)
    {
        switch (m.Mode)
        {
            case 0xF when m.Ticket is { } t && Halls.Find(t.PackageId, t.HallId) is { } h:
                return Fmt("s_wedding_hall_reserve_ok", Hall(t), DateText(t.Time), h.Merat);   // the plain number (:866)
            case 0x13:
                return Str("s_wedding_hall_reserve_cancel_ok");
            case 0x16 when m.Ticket is { } t && Halls.Find(t.PackageId, t.HallId) != null:
                return Fmt("s_wedding_hall_reserve_change_ok", Hall(t), DateText(t.Time), m.Cost);   // the plain number (:902); only the change request (:884) goes through string 0x987
        }
        return null;
    }
}
