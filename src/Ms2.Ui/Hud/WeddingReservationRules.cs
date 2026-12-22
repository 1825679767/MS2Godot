using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The hall reservation rules of WeddingProxy (weddingproxy.cpp CheckBase / CheckVisit / CheckReservation / CheckReservationCancel /
/// CheckReservationChange) and WeddingManager (CanVisit, IsPartnerOnline): each Check returns the result code ShowError names, 0 for allowed.
/// </summary>
public sealed class WeddingReservationRules
{
    /// <summary>WeddingHallModifyLimitHour (the client constant, default 3): a booking cannot be changed or cancelled within these hours of its time.</summary>
    public int ModifyLimitHour = 3;
    /// <summary>WeddingPromiseLimitDay (the client constant, default 7): the days after the promise (divorce base time) the booking stays open.</summary>
    public int PromiseLimitDay = 7;

    public WeddingManagerState Manager = new();
    public WeddingHallTable Halls = new();
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public Func<long> CharacterId = () => 0;
    /// <summary>The character's user is in the own field (WorldService::FUN_141bd1530 @0x141bd1530 over the field's actors, or
    /// FindProxyObjectByOwner).</summary>
    public Func<long, bool> InField = _ => false;

    /// <summary>CheckBase: not enabled 0x12, a proxy not in state 1 0x23, past the promise limit 0x29.</summary>
    public int CheckBase()
    {
        if (!Manager.IsEnabled()) return 0x12;
        if (Manager.ProxyState != 1) return 0x23;
        if (Manager.Proxy == null || Now() >= Manager.Proxy.N28 + PromiseLimitDay * 86400L) return 0x29;
        return 0;
    }

    /// <summary>CheckVisit (ticket, limit): the base, a booking still ahead 0x2b, a limit under three hours from now 0x36.</summary>
    public int CheckVisit(WeddingHallTicket ticket, long limit)
    {
        int n = CheckBase();
        if (n != 0) return n;
        if (ticket.Time != 0 && ticket.Time > Now()) return 0x2b;
        if (limit < Now() + ModifyLimitHour * 3600L) return 0x36;
        return 0;
    }

    /// <summary>CheckReservationCancel (also CheckReservation): the base, a booking another character made 0x3e, one within three hours 0x2a.</summary>
    public int CheckReservationCancel(WeddingHallTicket ticket, long characterId)
    {
        int n = CheckBase();
        if (n != 0) return n;
        if (ticket.BookingCharSn != characterId) return 0x3e;
        if (Now() >= ticket.Time - ModifyLimitHour * 3600L) return 0x2a;
        return 0;
    }

    /// <summary>CheckReservationChange: a lower hall class 0x24, the same booking 0x2c, else the cancel rule.</summary>
    public int CheckReservationChange(WeddingHallTicket current, int package, int hall, long time, bool isPublic, long characterId)
    {
        if (Halls.Grade(current.PackageId, current.HallId) > Halls.Grade(package, hall)) return 0x24;
        if (current.PackageId == package && current.HallId == hall && current.Time == time && current.Public == isPublic) return 0x2c;
        return CheckReservationCancel(current, characterId);
    }

    /// <summary>WeddingManager::IsPartnerOnline (@0x141b8a580, weddingmanager.cpp:1077): in spite of its name the other partner has to be
    /// in the own field; the proxy's online flag is not read (error 0x22 is s_wedding_result_err_same_field).</summary>
    public bool IsPartnerOnline() => Manager.Proxy != null && InField(WeddingManagerState.Self(Manager.Proxy, CharacterId()).CharacterId);

    /// <summary>IsEarlierDay (a, b): false when a is after b, else the calendar day of a is before the day of b.</summary>
    public static bool IsEarlierDay(long a, long b)
    {
        if (a > b) return false;
        return Ms2.Net.MsTime.LocalTm(a).Date < Ms2.Net.MsTime.LocalTm(b).Date;
    }
}
