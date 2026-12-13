using System;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>Snapshot of the local PC, field, and cube-map facts checked by <see cref="HomeVisitGate.CanVisit"/> (uicommon.cpp:384-422).</summary>
public readonly record struct HomeVisitState(
    bool HasLocalPlayer,
    long OwnCharId,
    bool IsDead,
    bool InHomeField,
    bool IsPlotMode1,
    bool FieldHomeReturnable,
    bool HoldsLift,
    int CurStateId,
    int CurSubState);

/// <summary>
/// Home visit precondition gate (<c>FUN_1418fd330</c>, uicommon.cpp:384-422) and ranking home visit confirm flow
/// (<c>FUN_1418fde20</c>, uicommon.cpp:619-630; <c>UIGameRankingDialog::FUN_140e359e0</c>, uigamerankingdialog.cpp:335-349,1384-1394;
/// <c>FUN_1418fd740</c> kind 0x11, uicommon.cpp:593-597).
/// </summary>
public static class HomeVisitGate
{
    /// <summary>Common string 0x879 (s_home_visit_confirm).</summary>
    public const int ConfirmTextId = 0x879;
    /// <summary>Common string 0x87a (s_home_visit_failed_dead).</summary>
    public const int DeadTextId = 0x87a;
    /// <summary>Common string 0x87b (s_home_visit_failed_common).</summary>
    public const int CommonFailTextId = 0x87b;
    /// <summary>Common string 0x87d (s_home_visit_failed_disablemap).</summary>
    public const int DisableMapTextId = 0x87d;
    /// <summary>FUN_1418fd740 kind 0x11: move by account id from rankings.</summary>
    public const int RankingVisitKind = 0x11;
    /// <summary>MyPC::FUN_141527160(0x27) state id checked before visiting a home.</summary>
    public const int MoveStateId = 0x27;

    /// <summary>
    /// Evaluates <c>FUN_1418fd330</c> (uicommon.cpp:384-422).
    /// Returns <c>0</c> when allowed, <c>-1</c> when silently refused (no local PC or visiting self),
    /// or the common string id (<see cref="DeadTextId"/>, <see cref="DisableMapTextId"/>, or <see cref="CommonFailTextId"/>)
    /// to show via <c>ShowSystemNotice(id, 1, 0)</c>.
    /// </summary>
    public static int CanVisit(in HomeVisitState s, long targetCharId)
    {
        if (!s.HasLocalPlayer || s.OwnCharId == targetCharId) return -1;
        if (s.IsDead) return DeadTextId;
        bool canLeave = (s.InHomeField && !s.IsPlotMode1) || s.FieldHomeReturnable;
        if (!canLeave) return DisableMapTextId;
        if (s.HoldsLift) return CommonFailTextId;
        if (!OwnPcState.CanEnterCall(MoveStateId, s.CurStateId, s.CurSubState)) return CommonFailTextId;
        return 0;
    }

    /// <summary>
    /// The home visit's request (FUN_1418fd330 then FUN_1418fde20, uicommon.cpp:619-630): <see cref="CanVisit"/> for
    /// <paramref name="targetCharId"/> posts any failure notice (<paramref name="showNotice"/>) and stops; else the type-1 box
    /// of <see cref="ConfirmTextId"/> formatted with <paramref name="targetName"/> keeps the param, the id and the kind, and
    /// its yes (button 0; OnHomeVisitConfirm uibuddyeventlistener.cpp:944, UIPopUpMenu FUN_141a7e020 uipartydialog.cpp:1934)
    /// runs <paramref name="move"/> (FUN_1418fd740) with them. The box, or null when refused.
    /// </summary>
    public static MessageBoxData TryRequestVisit(
        in HomeVisitState s,
        long param,
        long targetCharId,
        int kind,
        string targetName,
        Func<int, string> common,
        Action<string> showNotice,
        Func<long, long, int, bool> move,
        Action<MessageBoxData> showBox = null)
    {
        int gate = CanVisit(s, targetCharId);
        if (gate < 0) return null;
        if (gate > 0)
        {
            string msg = common?.Invoke(gate);
            if (!string.IsNullOrEmpty(msg)) showNotice?.Invoke(msg);
            return null;
        }
        string text = ClientFormat.Format(common?.Invoke(ConfirmTextId) ?? "", targetName ?? "");
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (btn, _) =>
        {
            if (btn == 0) move?.Invoke(param, targetCharId, kind);
            return true;
        });
        (showBox ?? MessageBoxQueue.Show)(box);
        return box;
    }

    /// <summary>
    /// Runs <c>UIGameRankingDialog</c>'s <c>onMoveHome</c> handler (uigamerankingdialog.cpp:343-347):
    /// <see cref="TryRequestVisit"/> of kind <see cref="RankingVisitKind"/>; Yes invokes <paramref name="sendMoveField"/> with
    /// <paramref name="accountId"/> (<c>FUN_1418fd740</c> kind 0x11, uicommon.cpp:593-597).
    /// </summary>
    public static MessageBoxData TryRequestRankingVisit(
        in HomeVisitState s,
        long accountId,
        long targetCharId,
        string targetName,
        Func<int, string> common,
        Action<string> showNotice,
        Action<long> sendMoveField,
        Action<MessageBoxData> showBox = null) =>
        TryRequestVisit(s, accountId, targetCharId, RankingVisitKind, targetName, common, showNotice,
            (account, _, _) => { sendMoveField?.Invoke(account); return true; }, showBox);
}

/// <summary>A field player's home, from its proxy's 0x7E add (scenestategame.cpp:11340-11355): m_b4 the home map, m_b8 the
/// plot, m_bc the apartment, m_c0 the home name, m_48 the account.</summary>
public readonly record struct FieldProxyHome(int MapId, int Plot, int Apartment, string HomeName, long AccountId);

/// <summary>
/// FUN_1418fd740 (uicommon.cpp:537-614), the home visit box's yes: SendRequestMoveFieldMode2(map, plot, apartment, account,
/// "") (<see cref="Send"/>) by the kind. No local player, nothing. 7 a friend (CBuddyManager::FindByAccount(id): its home map,
/// plot, apartment and account); 2 a party member (FindMemberByCharId: user.m_0, its account); 0xe a club member (the open
/// club dialog 0x4f25's club, FindMember: the member's account); 4 and 0x11 the param; 3 a guild member (FindMemberByCharacterId,
/// the record's +0x20); any other the field proxy whose character id is the id (its home fields and account). 1 when sent.
/// STILL-OPEN: kind 3 reads CGuildMember +0x20 through the Unk_UcGuildObj cast (uicommon.cpp:502), a field the guild
/// member record here does not name, so <see cref="GuildMemberAccount"/> has no feed and the guild menu's visit sends nothing.
/// </summary>
public sealed class HomeVisitMove
{
    /// <summary>WorldService::GetLocalPlayer is set.</summary>
    public Func<bool> HasLocalPlayer = () => false;
    /// <summary>CBuddyManager (kind 7).</summary>
    public BuddyBook Buddies = new();
    /// <summary>CPartyManager::FindMemberByCharId's user.m_0 (kind 2); null = no member.</summary>
    public Func<long, long?> PartyMemberAccount = _ => null;
    /// <summary>CGuildManager::FindMemberByCharacterId's +0x20 (kind 3); null = no member.</summary>
    public Func<long, long?> GuildMemberAccount = _ => null;
    /// <summary>The open club dialog's FindMember(GetClubId(), id) account (kind 0xe); null = no dialog or member.</summary>
    public Func<long, long?> ClubMemberAccount = _ => null;
    /// <summary>WorldService's proxy map by character id (the other kinds); null = not in the field.</summary>
    public Func<long, FieldProxyHome?> FieldProxy = _ => null;
    /// <summary>MyPC::SendRequestMoveFieldMode2(map, plot, apartment, account, "").</summary>
    public Action<int, int, int, long> Send = (_, _, _, _) => { };

    public bool Move(long param, long id, int kind)
    {
        if (!HasLocalPlayer()) return false;
        switch (kind)
        {
            case 7:
                if (Buddies?.FindByAccount(id) is not { } b) return false;
                Send(b.HomeMapId, b.HomePlot, b.HomeApartment, b.AccountId);
                return true;
            case 3:
                if (GuildMemberAccount(id) is not { } guild) return false;
                Send(0, 0, 0, guild);
                return true;
            case 2:
                if (PartyMemberAccount(id) is not { } party) return false;
                Send(0, 0, 0, party);
                return true;
            case 4:
            case HomeVisitGate.RankingVisitKind:
                Send(0, 0, 0, param);
                return true;
            case 0xe:
                if (ClubMemberAccount(id) is not { } club) return false;
                Send(0, 0, 0, club);
                return true;
            default:
                if (FieldProxy(id) is not { } p) return false;
                Send(p.MapId, p.Plot, p.Apartment, p.AccountId);
                return true;
        }
    }
}
