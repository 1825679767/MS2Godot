using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// The home bank and doctor calls: MyPC::FUN_1415283c0 / FUN_1415286a0 and StateHomeConvenient (0x36) of the own pc.
public partial class LiveSession
{
    HomeConvenientState homeCall;

    /// <summary>StateHomeConvenient::GetAnimation (@0x140ddd870) and GetDuration (@0x140ddd740) for another player's call.</summary>
    internal static string HomeCallAnimation(int kind)
    {
        var k = Constants();
        return HomeConvenientState.Animation(kind, (key, def) => k?.String(key, def) ?? def);
    }

    internal static int HomeCallDuration(int kind)
    {
        var k = Constants();
        return HomeConvenientState.Duration(kind, (key, def) => k?.Int(key, def) ?? def);
    }
    int homeCallStateAtBegin;

    /// <summary>GetCurStateId() is 0x36: a home bank or doctor call runs.</summary>
    public bool HomeCalling => homeCall is { Running: true };

    /// <summary>CUIService::IsDialogOpen(0x4e47), the store dialog (the HUD sets it).</summary>
    public Func<bool> StoreDialogOpen;

    /// <summary>The doctor's talk without an npc (NpcTalk sets it): npc id, a death penalty on, the script id; false when none opened.</summary>
    public Func<int, bool, int, bool> BeginHomeDoctorTalk;

    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the own account (DAT_143ab2820) owns the house the player is in (FUN_1410c3180).</summary>
    public bool OwnsHome => accountId != 0 && CubeMap?.Owner == accountId;

    /// <summary>
    /// The facts of <see cref="HomeConvenient"/>. FUN_141527160(0x36) reads the own state as <see cref="OwnCurStateId"/> gives it, and
    /// 0x36 itself while a home call runs (vfunc_59(0x36, ...), mypc.cpp:2232).
    /// </summary>
    HomeConvenientFacts HomeConvenientFactsNow()
    {
        bool has = selfObject >= 0 && player != null && IsInstanceValid(player);
        return new HomeConvenientFacts
        {
            StoreOpen = StoreDialogOpen?.Invoke() ?? false,
            OwnsHome = OwnsHome,                                           // FUN_1418fd280
            Dead = Me.Dead,
            Riding = has && player.Mount != null,
            StateId = !has ? -1 : HomeCalling ? HomeConvenient.StateId : OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false),
            SubState = OwnCurSubStateNow,
        };
    }

    /// <summary>MyPC::FUN_1415283c0(kind) (mypc.cpp:2203): the home bank call. False when refused.</summary>
    public bool CallHomeBank(int kind = HomeConvenient.KindBank)
    {
        var outcome = HomeConvenient.Bank(HomeConvenientFactsNow(), out int box);
        return StartHomeCall(outcome, box, kind);
    }

    /// <summary>MyPC::FUN_1415286a0 (mypc.cpp:2240): the home doctor call. False when refused.</summary>
    public bool CallHomeDoctor()
    {
        var outcome = HomeConvenient.Doctor(HomeConvenientFactsNow(), out int box);
        return StartHomeCall(outcome, box, HomeConvenient.KindDoctor);
    }

    bool StartHomeCall(HomeConvenient.Outcome outcome, int box, int kind)
    {
        if (LiveCheck) GD.Print($"live: home call kind {kind}: {outcome} box {box:x}");
        switch (outcome)
        {
            case HomeConvenient.Outcome.Call:
                // SetTargetYaw(vfunc_20().z) + vfunc_21 (mypc.cpp:2229-2231, :2266-2268): the own rotation becomes the
                // target yaw, so a turn in progress stops where it is; the ride off answer (:3488-3493) does not do it
                player.FaceRotZ(player.FacingRotZ);
                if (LiveCheck) GD.Print($"live: home call facing {player.FacingRotZ:0.#} target {player.TargetRotZ:0.#}");
                BeginHomeCall(kind);
                return true;
            case HomeConvenient.Outcome.RideOff:
                // SendRequestRideMode1(RideOffActionHomeConvenient(0) with m_n28 = kind): m_n20 is 0, so a battle or object mount
                // refuses with s_action_cant_ride; the answer's type 11 starts the state (mypc.cpp:3488-3493)
                var ride = player?.Mount?.Data;
                if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 11, false,
                        new RideOffSkillRequest(new RideOffHomeConvenient(0, (byte)kind)), Send) == RideOff.Outcome.CantRide)
                    SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
                return true;
            default:
                CommonBoxSink?.Invoke(box);                                 // FUN_140d73bc0(id, 0, 0, "")
                return false;
        }
    }

    /// <summary>vfunc_59(0x36, new StateHomeConvenientData(kind)) for the own pc; the direct call holds the facing first
    /// (<see cref="StartHomeCall"/>).</summary>
    void BeginHomeCall(int kind)
    {
        var k = Constants();
        int ms = HomeConvenientState.Duration(kind, (key, def) => k?.Int(key, def) ?? def);
        string anim = HomeConvenientState.Animation(kind, (key, def) => k?.String(key, def) ?? def);
        homeCall = new HomeConvenientState(new HomeCallHost(this));
        homeCallStateAtBegin = Me.State;
        homeCall.Begin(kind, ms, anim);
    }

    /// <summary>MyPC::vfunc_121's case 0xb (mypc.cpp:3488-3493): the answered ride off starts StateHomeConvenient with its kind.</summary>
    void HomeCallAfterRideOff(RideOffAction action)
    {
        if (action is RideOffHomeConvenient h) BeginHomeCall(h.Value28);
    }

    /// <summary>The call is no longer the own state, as <see cref="CashCallStateLeft"/> decides it.</summary>
    bool HomeCallStateLeft() =>
        selfObject < 0 || player == null || !IsInstanceValid(player) || Me.Dead || Me.State != homeCallStateAtBegin
        || player.Mount != null || player.DeathHoldsMove || player.SkillSequence != null;

    void TickHomeCall(double delta)
    {
        if (homeCall == null) return;
        if (HomeCallStateLeft()) { homeCall.LeaveState(); homeCall = null; return; }
        homeCall.Tick(delta);
        if (homeCall.Finished) homeCall = null;
    }

    bool HomeCallHoldsMove(bool moveInput)
    {
        if (homeCall == null) return false;
        bool held = homeCall.HoldsMove(moveInput);
        if (homeCall.Finished) homeCall = null;
        return held;
    }

    /// <summary>The own user add's seed of the last calls (scenestategame.cpp:11152-11153) with the constants' cooltimes
    /// HomeBankCallCooltime / HomeDoctorCallCooltime (unit_1402ab440_constantsblocks.cpp:1029, :1032, 30000 ms by default).</summary>
    void SeedHomeCooldowns(long lastBank, long lastDoctor)
    {
        ReadHomeCooltimes();
        HomeCooldowns.Seed(lastBank, lastDoctor);
    }

    /// <summary>The cooltimes alone, also when the server's own numbers come.</summary>
    void ReadHomeCooltimes()
    {
        var k = Constants();
        HomeCooldowns.BankCooltimeMs = k?.Int("HomeBankCallCooltime", HomeCooldowns.DefaultCooltimeMs) ?? HomeCooldowns.DefaultCooltimeMs;
        HomeCooldowns.DoctorCooltimeMs = k?.Int("HomeDoctorCallCooltime", HomeCooldowns.DefaultCooltimeMs) ?? HomeCooldowns.DefaultCooltimeMs;
    }

    /// <summary>The own pc goes (a field move): the state goes with it and nothing is sent.</summary>
    void DropHomeCall() => homeCall = null;

    sealed class HomeCallHost : IHomeConvenientHost
    {
        readonly LiveSession s;
        public HomeCallHost(LiveSession s) { this.s = s; }

        bool Own => s.player != null && IsInstanceValid(s.player);
        public void Send(IOutPacket packet) => s.Send(packet);
        public void ReleaseHeldItem() => s.HeldItem.EnterState(HeldItemState.HomeConvenient, s.Send);
        public string Common(int id) => MessageBoxData.Common(id);

        public void StartCasting(string text, int durationMs) =>
            s.CastingBar?.StartCastingText(null, text ?? "", durationMs, showTime: false, activeBar: true, endText: "");

        public void CancelCasting() => s.CastingBar?.Cancel();

        public void PlayAnimation(string name)
        {
            if (Own) s.player.StartInteractAnim(name, true);
        }

        public void PlayIdle()
        {
            if (Own) s.player.StopInteractAnim();
        }

        /// <summary>Finish's kind 3 (statehomeconvenient.cpp:206-229): HomeDoctorNpcID; a death penalty on (PC::FUN_141661aa0, the
        /// RevivalConfirm count) opens the npc's job talk with button set 0x12, else HomeDoctorScriptID1.</summary>
        public void BeginDoctorTalk()
        {
            var k = Constants();
            int npc = k?.Int("HomeDoctorNpcID", 0) ?? 0;
            int script = k?.Int("HomeDoctorScriptID1", 0) ?? 0;
            bool penalty = s.Me.RevivalConfirmCount > 0;
            bool opened = s.BeginHomeDoctorTalk?.Invoke(npc, penalty, script) ?? false;
            if (LiveCheck) GD.Print($"live: home doctor talk npc {npc} penalty {penalty} script {script}: {(opened ? "opened" : "none")}");
        }
    }
}
