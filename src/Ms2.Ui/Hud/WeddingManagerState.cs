using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The part of WeddingManager the item requirements read: m_proxy.m_nState, the wedding progress state (WeddingProxy +0x20,
/// weddingproxy.cpp:230) the Wedding packet's proxy modes set. IsInProgress (@0x141b89990, weddingmanager.cpp:1174) is true for the
/// states 2, 3 and 4; MyPC::vfunc_146 (@0x141523b70, mypc.cpp:1409) and the item checks (inventory.cpp:1599, astooltip.cpp:4391) ask it.
/// The state is the manager's, not the field user's wedding state (FieldAddUser): the latter only tells the other players' clients.
/// The whole proxy is kept for the wedding dialog (<see cref="WeddingDialogController"/>): the partners, the marriage time, the affinity.
/// The wedding hall tickets (m_ticket, the invitation tickets map, the already invited pairs) and the packet modes that fill them are here too;
/// the dialogs and flow controllers (<see cref="WeddingFlowController"/>) consume <see cref="Applied"/> for all wedding modes
/// (0x01, 0x02, 0x03, 0x06, 0x08, 0x0D, 0x0F, 0x10, 0x11, 0x13, 0x14, 0x16, 0x17, 0x18, 0x19, 0x1B, 0x1D, 0x1E, 0x1F, 0x27).
/// </summary>
public sealed class WeddingManagerState
{
    /// <summary>The Wedding packet is read only with this feature enabled (WeddingManager::OnPacket, weddingmanager.cpp:198).</summary>
    public const int Feature = 0x104;

    /// <summary>m_proxy.m_nState; 0 from WeddingProxy's constructor (weddingproxy.cpp:186).</summary>
    public int ProxyState { get; private set; }

    /// <summary>m_proxy as the last proxy mode read it; null before one.</summary>
    public WeddingProxyState Proxy { get; private set; }

    /// <summary>MyPC::vfunc_125 (@0x141522d40, mypc.cpp:2889-2905): the own window record's wedding fields from the proxy: the state,
    /// the groom's and the bride's name, N28 and N30. Without a proxy (or a record) nothing changes. Returns the record.</summary>
    public static PcInfo FillRecord(PcInfo record, WeddingProxyState p)
    {
        if (record == null || p == null) return record;
        record.Wedding = p.State;
        record.WeddingName1 = p.Groom.Name ?? ""; record.WeddingName2 = p.Bride.Name ?? "";
        record.WeddingPromiseTime = p.N28; record.WeddingMarriageTime = p.N30;
        return record;
    }

    /// <summary>WeddingProxy::GetSelf (@0x1408ff3b0): despite the name the other partner of the character (the bride for the groom).</summary>
    public static WeddingPartner Self(WeddingProxyState p, long characterId) =>
        p == null ? default : p.Groom.CharacterId == characterId ? p.Bride : p.Groom;

    /// <summary>WeddingProxy::IsGroom (@0x1408ff4c0) / IsBride (@0x1408ff470, everyone not the groom).</summary>
    public static bool IsGroom(WeddingProxyState p, long characterId) => p != null && p.Groom.CharacterId == characterId;

    /// <summary>WeddingProxy::IsPartner (@0x140900bd0): the side that asked for the divorce (state 3 the groom, 4 the bride).</summary>
    public static bool IsPartner(WeddingProxyState p, long characterId) => p?.State switch
    {
        3 => IsGroom(p, characterId),
        4 => !IsGroom(p, characterId),
        _ => false,
    };

    /// <summary>WeddingProxy::GetDivorceTime (weddingproxy.cpp:658): in the states 3 and 4 the request time N28 plus the cooling off
    /// days (CMsTime AddDays); else 0.</summary>
    public static long DivorceTime(WeddingProxyState p, int coolingOffDays) =>
        p?.State is 3 or 4 ? p.N28 + coolingOffDays * 86400L : 0;

    /// <summary>WeddingProxy::GetExp (weddingproxy.cpp:705): in the states 2-4 the married life exp a day (GetRewardExp(1, 0)) times the
    /// local days since the marriage time N30, plus the stored exp (the proxy's meso slot), never below 0; else 0.</summary>
    public static long Exp(WeddingProxyState p, WeddingTable table, long now)
    {
        if (p?.State is not (2 or 3 or 4)) return 0;
        long exp = (table?.RewardExp(WeddingTable.MarriedLife, 0, now) ?? 0) * WeddingTable.DayNumberDifference(p.N30, now);
        long total = exp + p.Meso;
        return total < 0 ? 0 : total;
    }

    /// <summary>The wedding hall ticket of the own wedding (m_ticket): set by modes 1 (OnTicketList), 0xF and 0x16, reset by 0x13.</summary>
    public WeddingHallTicket OwnTicket { get; private set; } = Empty;

    /// <summary>The ticket the client holds before any packet (WeddingHallTicket's constructor: zeroes and empty names).</summary>
    public static readonly WeddingHallTicket Empty = new(0, 0, 0, 0, false, 0, 0, "", "", default, 0);

    /// <summary>GetTicket (weddingmanager.cpp:408 area): the ticket, or the empty one once its time has passed.</summary>
    public WeddingHallTicket GetTicket(long now) => OwnTicket.Time != 0 && OwnTicket.Time < now ? Empty : OwnTicket;

    /// <summary>The invited pairs (m_invited, account id and character id) of the own wedding's list (mode 1).</summary>
    readonly HashSet<(long, long)> invited = new();
    public int GetInvitedCount() => invited.Count;

    /// <summary>The invitation tickets by wedding sn (m_tickets): mode 0x18 adds, 0x19 removes, 0x17 clears.</summary>
    public SortedDictionary<ulong, WeddingHallTicket> Tickets { get; } = new();
    /// <summary>m_bTicketsDirty: set by mode 0x18, taken by <see cref="TakeTicketsDirty"/> (RefreshTicketsIfDirty).</summary>
    public bool TicketsDirty { get; private set; }
    public bool TakeTicketsDirty() { bool d = TicketsDirty; TicketsDirty = false; return d; }

    /// <summary>The field id (WorldService::GetFieldId) and FUN_14092f660 (the server announced no channel, DAT_1439f4a7c == 0) that mode 0x18 reads.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>IsWeddingEnabled (weddingproxy.cpp:474): feature 0x104.</summary>
    public Func<bool> IsEnabled = () => true;
    /// <summary>The local player's GM grade (CollectTickets lets 50 and above see every ticket).</summary>
    public Func<int> GmGrade = () => 0;

    /// <summary>WeddingManager::CollectTickets (@0x141b896f0): the tickets an ordinary player sees are those within half an hour of now, a GM sees all.</summary>
    public SortedDictionary<ulong, WeddingHallTicket> CollectTickets(long now)
    {
        var o = new SortedDictionary<ulong, WeddingHallTicket>();
        bool gm = GmGrade() >= 50;
        foreach (var (id, t) in Tickets)
        {
            if (!gm && Math.Abs((int)(now - t.Time)) > 1800) continue;
            o[id] = t;
        }
        return o;
    }

    public Func<bool> NoServerChannel = () => false;
    public const int WeddingTownField = 62000000;

    /// <summary>GetWeddingInvitationMaxCount (weddingproxy.cpp:724): WeddingInvitationMaxCount, 70 by default.</summary>
    public Func<int> InvitationMaxCount = () => 70;

    /// <summary>
    /// CanInvite (weddingmanager.cpp:430 area): <paramref name="count"/> more guests on top of the invited ones above the maximum is 0x33,
    /// the pair already invited 0x28, else 0.
    /// </summary>
    public int CanInvite(long first, long second, int count)
    {
        if (count + invited.Count > InvitationMaxCount()) return 0x33;
        return invited.Contains((first, second)) ? 0x28 : 0;
    }

    /// <summary>The common string "cannot do that now" of CanStartWedding: a held lift or a state that refuses the wedding state.</summary>
    public const int StartNoticeBusy = 0xbfc;
    /// <summary>CanStartWedding's notice for a dead pc.</summary>
    public const int StartNoticeDead = 0xbfd;
    /// <summary>CanStartWedding's notice when the id is the pc's own wedding (the proxy's first field).</summary>
    public const int StartNoticeOwnWedding = 0xc00;
    /// <summary>CanStartWedding's notice when the field does not allow a wedding hall move.</summary>
    public const int StartNoticeField = 0xc01;
    /// <summary>The state id MyPC::FUN_141527160 is asked for by CanStartWedding.</summary>
    public const int StartStateId = 0x27;

    /// <summary>
    /// WeddingManager::CanStartWedding (@0x141b867e0, weddingmanager.cpp:1196-1230; the legacy spellings Unk_MsgWedding and
    /// Unk_UcSlotMgr forward to it): no local player is false without a notice. The id of the own wedding (the proxy's first field,
    /// 0 before a proxy packet) gives the notice 0xc00, a dead pc 0xbfd. The field must allow it: a home field that is not in plot
    /// mode 1 (CubeMapInformationService FUN_1410d2f10 and not FUN_1410c35c0), else the field data's m_5c (homeReturnable); else
    /// 0xc01. A held lift (PC::FUN_141659690) and a state MyPC::FUN_141527160(0x27) refuses (<see cref="OwnPcState.CanEnterCall"/>:
    /// only idle, emotion, emotion idle, ride and couple emotion pass) both give 0xbfc. Each refusal shows its common string
    /// (FUN_141275260(id, 1, 0)) through <paramref name="notice"/>.
    /// </summary>
    public bool CanStartWedding(long partnerId, HomeVisitState s, Action<int> notice)
    {
        if (!s.HasLocalPlayer) return false;
        if ((Proxy?.N18 ?? 0) == partnerId) { notice?.Invoke(StartNoticeOwnWedding); return false; }
        if (s.IsDead) { notice?.Invoke(StartNoticeDead); return false; }
        bool allowed = (s.InHomeField && !s.IsPlotMode1) || s.FieldHomeReturnable;
        if (!allowed) { notice?.Invoke(StartNoticeField); return false; }
        if (s.HoldsLift) { notice?.Invoke(StartNoticeBusy); return false; }
        if (!OwnPcState.CanEnterCall(StartStateId, s.CurStateId, s.CurSubState)) { notice?.Invoke(StartNoticeBusy); return false; }
        return true;
    }

    /// <summary>m_strTarget: the name the last propose or a notice names.</summary>
    public string Target { get; set; } = "";

    /// <summary>m_nStep / m_nStepMax (weddingmanager.cpp:188,351,366,495): ceremony nickname retry step state.</summary>
    public int Step { get; set; }
    public const int StepMax = 3;
    /// <summary>m_strPartner (weddingmanager.cpp:352): partner name sent by mode 0x1E result 3.</summary>
    public string StepPartner { get; set; } = "";

    /// <summary>Resets all session wedding state (used on disconnect / return to login).</summary>
    public void Reset()
    {
        ProxyState = 0;
        Proxy = null;
        OwnTicket = Empty;
        invited.Clear();
        Tickets.Clear();
        TicketsDirty = false;
        Target = "";
        Step = 0;
        StepPartner = "";
    }

    /// <summary>IsGenderPairAllowed (@0x1409005d0, weddingproxy.cpp:488): same gender disallowed when feature 0x105 is enabled.</summary>
    public static bool IsGenderPairAllowed(byte genderA, byte genderB, bool blockSameGenderFeature) =>
        !(blockSameGenderFeature && genderA == genderB);

    /// <summary>WeddingProxy::CheckPropose (@0x140900610, weddingproxy.cpp:495-511) &amp; IsProposeCooldownOver (:696-703):
    /// state 1 -> 0x17, state 2 -> 0x18, states 3/4 -> 0x19, state 5 within cooldown days -> 0x1a, else 0.</summary>
    public static int CheckProposeProxy(WeddingProxyState p, int cooltimeDays, long now)
    {
        if (p == null) return 0;
        switch (p.State)
        {
            case 1: return 0x17;
            case 2: return 0x18;
            case 3:
            case 4: return 0x19;
            case 5:
                // WeddingProxy::IsProposeCooldownOver (@0x140900e00, weddingproxy.cpp:700) -> IsOlderThanDays (@0x14086bcf0, timeutil.cpp:543):
                // strict time + days * 86400 < now required for cooldown to be over
                if (p.N28 + cooltimeDays * 86400L >= now) return 0x1a;
                break;
        }
        return 0;
    }

    /// <summary>WeddingManager::GetPartnerName (@0x141b8a670, weddingmanager.cpp:504): the other partner's name, "" when none.</summary>
    public string PartnerName(long characterId) => Self(Proxy, characterId).Name ?? "";

    /// <summary>
    /// The packet modes this class applied, raised after the state is set. The scene and <see cref="WeddingFlowController"/>
    /// show the boxes, notices and emotions from it.
    /// </summary>
    public event Action<WeddingPacket> Applied;

    /// <summary>Raised after a packet set <see cref="Proxy"/> (modes 0 and 6; mode 0 raises no <see cref="Applied"/>).</summary>
    public event Action ProxyChanged;

    /// <summary>WeddingManager::IsInProgress (@0x141b89990).</summary>
    public bool IsInProgress => InProgress(ProxyState);

    public static bool InProgress(int proxyState) => proxyState is 2 or 3 or 4;

    /// <summary>Mode 0x23 (OnMode23 @0x141b85850, no body): the married couple's window shows the own profile picture again
    /// (UIWeddingDialog::SetOwnProfile).</summary>
    public event Action OwnProfileChanged;

    /// <summary>
    /// WeddingManager::OnPacket (weddingmanager.cpp:198-235): handles all 22 client modes (0x00, 0x01, 0x02, 0x03, 0x06,
    /// 0x08, 0x0D, 0x0F, 0x10, 0x11, 0x13, 0x14, 0x16, 0x17, 0x18, 0x19, 0x1B, 0x1D, 0x1E, 0x1F, 0x23, 0x27). Modes 0 and 6
    /// read m_proxy, 0x23 refreshes the own profile, 1/0xF/0x16/0x13 update the own ticket, 0x17-0x19 the invitation tickets,
    /// 3 the target, 0x1E/0x1F the ceremony step, and Applied delivers UI actions to WeddingFlowController and the HUD;
    /// any mode outside the client's switch returns false (ignored by the client).
    /// </summary>
    public bool OnPacket(WeddingPacket packet)
    {
        if (packet == null) return false;
        switch (packet.Mode)
        {
            case 0x23:
                OwnProfileChanged?.Invoke();
                return true;
            case 0:
                if (packet.Proxy == null) return false;
                ProxyState = packet.Proxy.State;
                Proxy = packet.Proxy;
                ProxyChanged?.Invoke();
                return true;
            case 6:         // OnProposeAccepted (@0x141b842b0, weddingmanager.cpp:249): updates proxy, then closes box, stops anim, notices
                if (packet.Proxy == null) return false;
                ProxyState = packet.Proxy.State;
                Proxy = packet.Proxy;
                ProxyChanged?.Invoke();
                break;
            case 1:         // OnTicketList (weddingmanager.cpp:236)
                OwnTicket = packet.Ticket;
                invited.Clear();
                foreach (var pair in packet.Invited) invited.Add((pair.Key, pair.Value));
                break;
            case 0x03:      // OnPropose (@0x141b83f90, weddingmanager.cpp:600)
                Target = packet.Name ?? "";
                break;
            case 0x17:      // OnInvitationClear
                Tickets.Clear();
                break;
            case 0x18:      // OnInvitationTicket: skipped outside the wedding town when the server announced no channel
                if (FieldId() != WeddingTownField && NoServerChannel()) return true;
                Tickets[(ulong)packet.Id] = packet.Ticket;
                TicketsDirty = true;
                break;
            case 0x19:      // OnInvitationRemove
                Tickets.Remove((ulong)packet.Id);
                break;
            case 0xF or 0x16:   // OnReserveOk, OnMode16: m_ticket = the ticket
                OwnTicket = packet.Ticket;
                break;
            case 0x13:      // OnReserveCancelOk: m_ticket.Reset()
                OwnTicket = Empty;
                break;
            case 0x1E:      // OnMode1e (@0x141b85920, weddingmanager.cpp:342)
                if (packet.Result == 3)
                {
                    Step = 0;
                    StepPartner = packet.Name ?? "";
                }
                break;
            case 0x1F:      // OnMode1f (@0x141b85a20, weddingmanager.cpp:359)
                if (packet.Result == 3) Step = StepMax + 1;
                break;
            case 0x02 or 0x08 or 0x27 or 0x1B or 0x1D or 0xD or 0x14 or 0x10 or 0x11:
                break;
            default:
                return false;
        }
        Applied?.Invoke(packet);
        return true;
    }

    /// <summary>
    /// WeddingManager::ShowError's string key (weddingmanager.cpp:513): the notice for a result code, and whether it names the target
    /// (m_strTarget) or the propose item. Null for an unlisted code (the caller shows s_wedding_result_err_system with the code).
    /// </summary>
    public static string ErrorKey(int code) => code switch
    {
        0x13 => "s_wedding_result_err_wedding_block_age_to",
        0x14 => "s_wedding_result_err_wedding_block_age_from",
        0x15 => "s_wedding_result_err_wedding_block_gender",
        0x16 => "s_wedding_result_err_not_buddy",
        0x17 => "s_wedding_result_err_propose_state_to",
        0x18 => "s_wedding_result_err_marriage_state_to",
        0x19 => "s_wedding_result_err_coolingoff_state_to",
        0x1a => "s_wedding_result_err_prpose_cooltime_state_to",
        0x1b => "s_wedding_result_err_propose_state_from",
        0x1c => "s_wedding_result_err_mareriage_state_from",
        0x1d => "s_wedding_result_err_coolingoff_state_from",
        0x1e => "s_wedding_result_err_propose_cooltime_state_from",
        0x1f => "s_wedding_result_err_not_find_propose_item",
        0x20 => "s_wedding_result_err_propose_distance",
        0x22 => "s_wedding_result_err_same_field",
        0x21 => "s_wedding_result_err_already_propose_request",
        0x23 => "s_wedding_result_err_only_promise_user",
        0x24 => "s_wedding_result_err_invalid_wedding_hall",
        0x25 => "s_wedding_result_err_lack_merat",
        0x26 => "s_wedding_result_err_maintenance_time",
        0x38 => "s_wedding_visit_failed_common",
        0x39 => "s_wedding_visit_failed_disablemap",
        0x3a => "s_wedding_visit_failed_dead",
        0x3b => "s_wedding_visit_failed_same_place",
        0x3c => "s_wedding_visit_failed_solo_instance",
        0x3d => "s_wedding_visit_failed_invalid_time",
        0x27 => "s_wedding_result_not_find_weddinghall",
        0x28 => "s_wedding_result_already_send_invitation",
        0x29 => "s_wedding_result_late_promise_time",
        0x2a => "s_wedding_result_late_wedding_reserve_modify",
        0x2b => "s_wedding_result_already_reservation",
        0x2c => "s_wedding_result_already_same_reservation",
        0x2d => "s_wedding_result_invaild_state_divorce",
        0x2e => "s_wedding_result_lack_marriage_date",
        0x2f => "s_wedding_result_lack_meso_divorce",
        0x30 => "s_wedding_result_late_divorce_agree",
        0x31 => "s_wedding_result_invalid_divorce_agree_user",
        0x32 => "s_wedding_result_only_marriage_user",
        0x33 => "s_wedding_result_wedding_invitation_count",
        0x34 => "s_wedding_result_lack_meso_invitation",
        0x35 => "s_wedding_result_early_remind_wedding",
        0x36 => "s_wedding_result_early_wedding_reserve",
        0x37 => "s_wedding_result_divorcecancel",
        0x3e => "s_wedding_result_only_booking_character",
        0x3f => "s_wedding_result_already_weddinghall_reserve",
        0x40 => "s_wedding_result_lack_coupon",
        _ => null,
    };
}
