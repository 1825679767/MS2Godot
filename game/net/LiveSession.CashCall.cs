using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// The air taxi: CCashCallManager::FUN_140b030b0 and StateCashCall (0x2a) of the own pc.
public partial class LiveSession
{
    CashCallState cashCall;

    /// <summary>GetCurStateId() is 0x2a: an air taxi call runs.</summary>
    public bool CashCalling => cashCall is { Running: true };

    /// <summary>
    /// The facts of <see cref="CashCall.Start"/> as far as the port knows them.
    /// FUN_141527160(0x2a) is <see cref="OwnPcState.CanEnterCall"/> on the own state. CGameRule::IsFreeAirTaxiActive
    /// (gamerule.cpp:975) is <see cref="GameEventStates.FreeAirTaxiActive"/>. STILL-OPEN: the JP region (not this
    /// data's). GetMeratBalance (cashcallmanager.cpp:124) is <see cref="CashCallMerats"/> while a HUD scene is up, else the session character's wallet.
    /// </summary>
    CashCallFacts CashCallFactsNow(int field)
    {
        long now = ServerTime;
        var items = BagItemsByTag(now);
        bool has = TaxiPlayerReady;
        int state = OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false);
        return new CashCallFacts
        {
            HasPlayer = has,
            Dead = Me.Dead,
            Riding = has && player.Mount != null,
            StateId = state,
            CanEnterCashCall = OwnPcState.CanEnterCall(CashCall.StateId, state, OwnCurSubStateNow),   // MyPC::FUN_141527160(0x2a), mypc.cpp:1873-1882
            Visited = Ms2Godot.Ui.StubHudData.Instance.VisitedFields.Contains(field),
            FreeAirTaxi = EventStates.FreeAirTaxiActive,  // CGameRule::IsFreeAirTaxiActive (cashcallmanager.cpp:91)
            Vip = Me.PremiumTime > now,                  // PC::IsVip (pc.cpp:2209); m_n1198 is the fitting doll's
            VipAirTaxiFeature = CashCallFeature?.Invoke(CashCall.VipAirTaxiFeature) ?? false,
            MeratAirTaxiFeature = CashCallFeature?.Invoke(CashCall.MeratAirTaxiFeature) ?? false,
            AirTaxiUid = RecallChecks.FirstByTag(TagRows(items), CashCall.AirTaxiTag),
            AdvancedUid = RecallChecks.FirstByTag(TagRows(items), CashCall.AdvancedAirTaxiTag),
            AdvancedTickets = CashCall.CountByTag(items, CashCall.AdvancedAirTaxiTag),
            MeratBalance = CashCallMerats?.Invoke() ?? Me.MeratBalance,
            MeratAirTaxiPrice = Constants()?.Int("MeratAirTaxiPrice", (int)CashCall.DefaultMeratAirTaxiPrice) ?? CashCall.DefaultMeratAirTaxiPrice,
        };
    }

    /// <summary>CUIService::IsDialogOpen(0x4e97), the black market dialog (the HUD sets it).</summary>
    public Func<bool> BlackMarketDialogOpen;

    /// <summary>
    /// The cash call items (CallMedic @0x140d24da0, CallBlackMarket @0x140d24d30, OpenBank @0x140d24cc0) run CCashCallManager's list
    /// (<see cref="CashCallItems"/>, cashcallmanager.cpp:155-292) with the own pc's and the field's facts: a refusal shows its common
    /// string; a rider rides off with RideOffActionCashCall(kind, item, field 0), whose answer starts the state; anyone else enters
    /// StateCashCall (0x2a) with StateCashCallData(kind, item, 0). The item function returns 1 either way, also with no local player
    /// (GetLocalPlayer() 0: nothing happens). Returns false only for a function that is not a call item.
    /// FUN_141527160(0x2a) is <see cref="OwnPcState.CanEnterCall"/> on the own state (idle, emotion, ride or couple emotion only).
    /// Before the state, SetRotationAndTargetYaw(vfunc_20()) (cashcallmanager.cpp:195-196, :243-244, :286-287; pcbase.cpp:1447-1452):
    /// the own rotation becomes the target yaw, so a turn in progress stops where it is.
    /// </summary>
    public bool CashCallItemUse(string function, long uid)
    {
        if (!CashCallItems.IsCallItem(function)) return false;
        if (!TaxiPlayerReady) return true;
        var field = CurrentFieldData();
        int state = OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false);
        var f = new CashCallItemFacts
        {
            HasPlayer = true,
            Dead = Me.Dead,
            Riding = player.Mount != null,
            StateId = state,
            PenaltyCount = Me.RevivalConfirmCount,
            MedicAllowed = field == null || !field.CashCallMedicProhibit,
            MarketAllowed = field == null || !field.CashCallMarketProhibit,
            DialogOpen = function == "CallBlackMarket" ? BlackMarketDialogOpen?.Invoke() ?? false : StoreDialogOpen?.Invoke() ?? false,
            CanEnterCashCall = OwnPcState.CanEnterCall(CashCall.StateId, state, OwnCurSubStateNow),   // MyPC::FUN_141527160(0x2a), mypc.cpp:1873-1882
        };
        if (!CashCallItems.Check(function, f, out var outcome, out int notice)) return false;
        int kind = function switch { "CallBlackMarket" => CashCallItems.KindMarket, "CallMedic" => CashCallItems.KindMedic, _ => CashCallItems.KindBank };
        if (LiveCheck) GD.Print($"live: cash call item {function}: {outcome} kind {kind} item {uid} notice 0x{notice:x}");
        switch (outcome)
        {
            case CashCallItems.Outcome.Call:
                player.FaceRotZ(player.FacingRotZ);
                BeginCashCall(kind, uid, 0);
                break;
            case CashCallItems.Outcome.RideOff: RequestCashCallRideOff(0, kind, uid); break;
            default: if (notice != 0) CommonBoxSink?.Invoke(notice); break;
        }
        return true;
    }

    /// <summary>CFeatureManager::IsFeatureEnabled for the cash call (the HUD sets it).</summary>
    public Func<int, bool> CashCallFeature;

    /// <summary>GetMeratBalance for the merat call's price check (cashcallmanager.cpp:124; the HUD sets it). Before, the facts had no
    /// balance, so the merat air taxi to a field not visited was always refused after the box's yes.</summary>
    public Func<long> CashCallMerats;

    /// <summary>g_143ab2a90.FUN_140a5f7b0(tag, 0) over the bag (<see cref="CashCall.CountByTag"/>).</summary>
    public int TicketCount(int tag) => CashCall.CountByTag(BagItemsByTag(ServerTime), tag);

    /// <summary>The bag's items as FindItemByTag and FUN_140a5f7b0 read them: uid, expiry, PC::CanUseItem as far as the port decides it,
    /// the data's string tag and the amount.</summary>
    List<(long, long, bool, int, int)> BagItemsByTag(long now)
    {
        var list = new List<(long, long, bool, int, int)>();
        if (ItemDataOf(0) == null && itemData == null) return list;
        foreach (var e in Items.All)
        {
            var data = itemData.Get(e.Id);
            if (data == null) continue;
            list.Add((e.Uid, e.ExpiryTime, Ms2.Ui.Items.InventoryCount.CanUse(e, itemData, CharacterId, now, OwnItemUsePc()),
                Ms2.Ui.Items.ItemTags.ByName(data.StringTag), e.Amount));
        }
        return list;
    }

    static IEnumerable<(long, long, bool, int)> TagRows(List<(long Uid, long Expiry, bool Usable, int Tag, int Amount)> items)
    {
        foreach (var i in items) yield return (i.Uid, i.Expiry, i.Usable, i.Tag);
    }

    /// <summary>CCashCallManager::FUN_140b030b0(field) (the world map's TakeCashTaxi): the call, the ride off before it, or nothing.</summary>
    public bool StartCashCall(int field)
    {
        var f = CashCallFactsNow(field);
        var outcome = CashCall.Start(f, out int kind, out long uid);
        if (LiveCheck) GD.Print($"live: cash call to {field}: {outcome} kind {kind} item {uid}");
        switch (outcome)
        {
            case CashCall.Outcome.Call:
                BeginCashCall(kind, uid, field);
                return true;
            case CashCall.Outcome.RideOff:
                RequestCashCallRideOff(field, kind, uid);
                return true;
            default:
                return false;
        }
    }

    /// <summary>SendRequestRideMode1(RideOffActionCashCall(0) with m_n28 = field, m_n2c = kind, m_n30 = item); the answer starts the
    /// state.</summary>
    void RequestCashCallRideOff(int field, int kind, long uid)
    {
        var ride = player?.Mount?.Data;
        if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0, false,
                new RideOffCashCallRequest(field, (byte)kind, uid), Send) == RideOff.Outcome.CantRide)
            SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
    }

    /// <summary>vfunc_59(0x2a, new StateCashCallData(kind, item, field)) for the own pc.</summary>
    void BeginCashCall(int kind, long uid, int field)
    {
        var k = Constants();
        int ms = CashCallState.Duration(kind, (key, def) => k?.Int(key, def) ?? def, true);
        cashCall = new CashCallState(new CashCallHost(this));
        cashCallStateAtBegin = Me.State;
        cashCall.Begin(kind, uid, field, ms);
        CashCallsBegun++;
    }
    int cashCallStateAtBegin;

    /// <summary>The cash calls begun this session, for the live check (a call item's use is answered by the call state).</summary>
    public int CashCallsBegun { get; private set; }

    /// <summary>MyPC::vfunc_121's case 4 (mypc.cpp:3420-3425): a ride off answered with a RideOffActionCashCall starts StateCashCall
    /// with its kind, item and field.</summary>
    void CashCallAfterRideOff(RideOffAction action)
    {
        if (action is RideOffCashCall c) BeginCashCall(c.Value2C, c.Value30, c.Value28);
    }

    /// <summary>The call is no longer the own state: a server state other than the one it began in, death, a ride or a skill's cast
    /// (CStateManager::ChangeState runs its vfunc_5).</summary>
    bool CashCallStateLeft() =>
        selfObject < 0 || player == null || !IsInstanceValid(player) || Me.Dead || Me.State != cashCallStateAtBegin
        || player.Mount != null || player.DeathHoldsMove || player.SkillSequence != null;

    void TickCashCall(double delta)
    {
        if (cashCall == null) return;
        if (CashCallStateLeft()) { cashCall.LeaveState(); cashCall = null; return; }
        cashCall.Tick(delta);
        if (cashCall.Finished) cashCall = null;
    }

    bool CashCallHoldsMove(bool moveInput)
    {
        if (cashCall == null) return false;
        bool held = cashCall.HoldsMove(moveInput);
        if (cashCall.Finished) cashCall = null;
        return held;
    }

    /// <summary>A hit's vfunc_59(0xd), vfunc_59(1) or the grab's vfunc_59(0x2b) (pc.cpp:943-951) changes the state: the air taxi's
    /// and the taxi call's vfunc_5 run (<see cref="OwnCallHits.LeaveByHit"/>).</summary>
    void LeaveCallsByHit()
    {
        HitTreeWatering();         // the state change's StateTreeWatering::vfunc_5
        bool taxi = taxiCall != null, cash = cashCall != null, home = homeCall != null;
        OwnCallHits.LeaveByHit(ref cashCall, ref taxiCall, ref homeCall);
        if (LiveCheck && (taxi || cash || home)) GD.Print($"live: call hit: state change left the {(taxi ? "taxi" : cash ? "cash" : "home")} call, taxi call {(TaxiCalling ? "runs" : "ended")}, cash call {(CashCalling ? "runs" : "ended")}, home call {(HomeCalling ? "runs" : "ended")}, state {OwnCurStateIdNow}");
    }

    /// <summary>A damage hit that keeps the state runs its vfunc_6 (pc.cpp:952): <see cref="OwnCallHits.Kept"/>.</summary>
    void HitCalls()
    {
        HitTreeWatering();         // StateTreeWatering::vfunc_6: the idle
        bool taxi = taxiCall is { Finished: false }, cash = cashCall is { Finished: false }, home = homeCall is { Finished: false };
        OwnCallHits.Kept(ref cashCall, ref taxiCall, ref homeCall);
        if (LiveCheck && (taxi || cash || home)) GD.Print($"live: call hit: kept-state damage hit, taxi call {(taxi ? (TaxiCalling ? "runs on" : "ended") : "none")}, cash call {(cash ? (CashCalling ? "runs on" : "ended") : "none")}, home call {(home ? (HomeCalling ? "runs on" : "ended") : "none")}, state {OwnCurStateIdNow}");
    }

    /// <summary>The body's idle takes hits on water while a call runs (<see cref="OwnCallHits.TakesHits"/>).</summary>
    bool CallRuns() => cashCall is { Finished: false } || taxiCall is { Finished: false } || homeCall is { Finished: false };

    /// <summary>The own pc goes (a field move): the state goes with it, nothing is sent and no notice shows.</summary>
    void DropCashCall() => cashCall = null;

    /// <summary>StateCashCall on another player (statecashcalldata.cpp:148-420; FUN_1417b8370 is the state's owner, so the body hides
    /// and shows on that player): the own call's phases (<see cref="CashCallState"/> with Local false, so no bar, held item,
    /// request or notice, and GetDuration 200 ms less), the station effect in front of that player as object kind 3
    /// (SpawnEffect @0x1410238d0, :419). The phases end with Idle.</summary>
    internal CashCallState RemoteCashCall(Ms2.Net.Replay.RemotePcStates st, RemotePc owner, int kind)
    {
        var k = Constants();
        var call = new CashCallState(new RemoteCashCallHost(this, st, owner));
        call.Begin(kind, 0, 0, CashCallState.Duration(kind, (key, def) => k?.Int(key, def) ?? def, false), false);
        return call;
    }

    /// <summary>The parts of <see cref="ICashCallHost"/> another player's call reaches; the bar, item, request and notices are MyPC's.</summary>
    sealed class RemoteCashCallHost : ICashCallHost
    {
        readonly LiveSession s;
        readonly Ms2.Net.Replay.RemotePcStates st;
        readonly RemotePc owner;
        public RemoteCashCallHost(LiveSession s, Ms2.Net.Replay.RemotePcStates st, RemotePc owner) { this.s = s; this.st = st; this.owner = owner; }

        bool Alive => owner != null && IsInstanceValid(owner.Body);
        public void Send(IOutPacket packet) { }
        public bool UseItem(long uid, string argument) => false;
        public string ItemName(long uid) => null;
        public void SystemNotice(string text) { }
        public string Common(int id) => MessageBoxData.Common(id);
        public int MedicLeaveDelayMs() => (int)((LiveSession.Constants()?.Float("CashCallMedicLeaveDelay", 0f) ?? 0f) * 1000.0f);
        public void ReleaseHeldItem() { }

        public string CommonResource(string key)
        {
            try { return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key); }
            catch { return ""; }
        }

        public void StartCasting(string text, int durationMs) { }
        public void CancelCasting() { }
        public void PlayAnimation(string name) { if (Alive) owner.PlayNamed(name, 1f); }
        // PlayAnimationById(0): IDLE at the body's rate, no restart
        public void PlayIdle() { if (Alive) owner.PlayAction(Ms2.Net.Replay.RemotePcStates.ActIdle, owner.AnimSpeed, false); }
        public void EnterIdle() => st.ChangeState(Ms2.Net.Replay.RemotePcStates.StateIdle);
        public void SetShown(bool shown) { if (Alive) owner.SetBodyShown(shown); }

        public void SpawnEffect(string path)
        {
            if (!Alive || string.IsNullOrEmpty(path) || !owner.Body.IsInsideTree()) return;
            float z = owner.RotationZ;     // the godot yaw in degrees, as Player.FacingRotZ
            var (dx, dy, _) = Ms2.Ui.CashCall.SpawnPlace(z);
            if (LiveCheck) GD.Print($"live: remote cash call effect {path}");
            s.remote?.PlayEffect(path, owner.Body.GlobalPosition + new Vector3(dx, 0, -dy), Mathf.DegToRad(Ms2.Ui.CashCall.SpawnYaw(z)),
                                 Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        }
    }

    static readonly string[] SmallIntTexts = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };

    /// <summary>FUN_1405a7e80(n): the int as text, the small kinds from a table (no per-frame string).</summary>
    static string IntText(int n) => (uint)n < 10 ? SmallIntTexts[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The own state the move model keeps on the idle body, for the own records (MyPC::FUN_141524a80, mypc.cpp:2308: a new record
    /// when the state id changes). Its data is the state data's vfunc_1: StateCashCallData (@0x141022aa0) and
    /// StateHomeConvenientData (@0x140ddcf90) write the kind as text, StateTaxiCallData (statetaxicalldata.cpp:136-140) the taxi
    /// id, StateInteractData (@0x1417d0cb0) the object id and the reaction's animation (<see cref="LiveInteractObjects.OwnSub"/>);
    /// the other states are <see cref="Ms2.Ui.OwnIdleRecord"/>'s.
    /// </summary>
    void SetIdleStateRecord()
    {
        if (player == null || !IsInstanceValid(player)) return;
        var io = InteractObjects;
        if (io != null && io.OwnSub != 0 && player.State != Player.MoveState.Idle) io.CancelCast();
        Player.IdleStateRecord r = default;
        if (cashCall is { Finished: false } c) r = new Player.IdleStateRecord { Id = CashCall.StateId, Sub = (byte)c.Phase, Text = IntText(c.Kind) };
        else if (homeCall is { Finished: false } h) r = new Player.IdleStateRecord { Id = HomeConvenient.StateId, Sub = (byte)h.Phase, Text = IntText(h.Kind) };
        else if (taxiCall is { Finished: false } t) r = new Player.IdleStateRecord { Id = CashCall.StateTaxiCall, Sub = (byte)t.Phase, Text = t.TaxiIdText };
        else if (io != null && io.OwnSub != 0) r = new Player.IdleStateRecord { Id = 0x19, Sub = (byte)io.OwnSub, Data = io.OwnRow, Text = io.OwnAnim };
        else r = Player.IdleStateRecord.Of(Ms2.Ui.OwnIdleRecord.Of(recallCast, autoInteraction, treeWatering, summonCast, reactState, InteractNpcs, Me.State,
            ownStateExit.TalkPhase, ownStateExit.Stun.Sub));
        player.IdleState = r;
    }

    sealed class CashCallHost : ICashCallHost
    {
        readonly LiveSession s;
        public CashCallHost(LiveSession s) { this.s = s; }

        bool Own => s.player != null && IsInstanceValid(s.player);
        public void Send(IOutPacket packet) => s.Send(packet);
        public void ReleaseHeldItem() => s.HeldItem.EnterState(HeldItemState.CashCall, s.Send);

        /// <summary>FindItemByUid then FUN_140a63880(item, argument), as <see cref="RecallHost.UseItem"/> does with "".</summary>
        public bool UseItem(long uid, string argument)
        {
            var item = s.Items.Get(uid);
            if (item == null || s.Me.Dead) return false;
            var data = ItemDataOf(item.Id);
            if (item.ExpiryTime > 0 && item.ExpiryTime <= s.ServerTime && data?.HasMaidId != true) return false;
            s.Send(new Ms2.Net.ItemUseRequest(uid, argument ?? ""));
            return true;
        }

        public string ItemName(long uid)
        {
            var item = s.Items.Get(uid);
            if (item == null) return null;
            return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ItemName(item.Id) ?? "";
        }

        public void SystemNotice(string text) => s.SystemNoticeSink?.Invoke(text);

        /// <summary>CashCallMedicLeaveDelay (seconds, default 0) as FUN_14028d260 makes milliseconds.</summary>
        public int MedicLeaveDelayMs() => (int)((LiveSession.Constants()?.Float("CashCallMedicLeaveDelay", 0f) ?? 0f) * 1000.0f);
        public string Common(int id) => MessageBoxData.Common(id);

        public string CommonResource(string key)
        {
            try { return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key); }
            catch { return ""; }
        }

        public void StartCasting(string text, int durationMs) =>
            s.CastingBar?.StartCastingText(null, text ?? "", durationMs, showTime: false, activeBar: true, endText: "");

        public void CancelCasting() => s.CastingBar?.Cancel();

        /// <summary>The state's sequence with its kf's own cycle (Player.PlayStateAnimation): every call kind's loops, held
        /// until PlayIdle (statecashcalldata.cpp:167, :312).</summary>
        public void PlayAnimation(string name)
        {
            if (!Own) return;
            var played = s.player.PlayStateAnimation(name);
            if (LiveCheck) GD.Print($"live: cash call animation {name} -> {played?.Key ?? "none"}{(played is { Holds: true } ? " (held to the idle)" : "")}, prefix '{s.player.WeaponPrefix}'");
        }

        public void PlayIdle()
        {
            if (Own) s.player.StopInteractAnim();
        }

        /// <summary>StateIdle::vfunc_4 (stateidle.cpp:167-191): the idle sub state ends a held call loop, then the rest face (:190); the
        /// body never left its idle move state.</summary>
        public void EnterIdle()
        {
            if (!Own) return;
            s.player.StopInteractAnim();
            s.player.RestFace();
        }

        public void SetShown(bool shown)
        {
            if (Own) s.player.Visible = shown;
        }

        public void SpawnEffect(string path)
        {
            if (!Own) return;
            float z = s.player.FacingRotZ;
            var (dx, dy, _) = Ms2.Ui.CashCall.SpawnPlace(z);
            s.PlayOwnEffectAt(path, new Vector3(dx, 0, -dy), Mathf.DegToRad(Ms2.Ui.CashCall.SpawnYaw(z)));
        }
    }
}
