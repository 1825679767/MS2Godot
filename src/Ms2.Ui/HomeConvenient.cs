using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>What MyPC::FUN_1415283c0 (the home bank call) and FUN_1415286a0 (the home doctor call) read of the player.</summary>
public struct HomeConvenientFacts
{
    /// <summary>CUIService::IsDialogOpen(0x4e47): the store (bank) dialog is up.</summary>
    public bool StoreOpen;
    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the own account owns the house the player is in.</summary>
    public bool OwnsHome;
    /// <summary>IsDead; IsRiding.</summary>
    public bool Dead, Riding;
    /// <summary>GetCurStateId() and the sub state (FUN_14166cc80, -1 when not known) MyPC::FUN_141527160(0x36) reads.</summary>
    public int StateId, SubState;
    /// <summary>MyPC::FUN_141527160(0x36) (mypc.cpp:1873-1882, called at :2224 and :2261): the player can enter StateHomeConvenient
    /// only from idle 1, emotion 0xb, emotion idle 0xf, ride 0x21 and couple emotion 0x3a (<see cref="OwnPcState.CanEnterCall"/>).</summary>
    public readonly bool CanEnter => OwnPcState.CanEnterCall(HomeConvenient.StateId, StateId, SubState);
}

/// <summary>
/// The home bank and doctor calls the home info dialog's buttons start: MyPC::FUN_1415283c0(kind) (@0x1415283c0, mypc.cpp:2203-2236)
/// and MyPC::FUN_1415286a0 (@0x1415286a0, mypc.cpp:2240-2272). A refusal shows its common box text and sends nothing; a rider rides
/// off with RideOffActionHomeConvenient(kind) (its answer starts the state, mypc.cpp:3488-3493); anyone else turns and enters
/// StateHomeConvenient (0x36) with StateHomeConvenientData(kind).
/// </summary>
public static class HomeConvenient
{
    public const int StateId = 0x36;
    /// <summary>StateHomeConvenientData m_nKind: 1 the home's bank and 2 the bag's bank button (RequestHomeBank's byte), 3 the doctor.</summary>
    public const int KindBank = 1, KindBagBank = 2, KindDoctor = 3;
    public const int StoreUiId = 0x4e47;
    /// <summary>The bank call's boxes: the store is open, dead, cannot enter the state.</summary>
    public const int BankStoreOpenBox = 0x662, BankDeadBox = 0x660, BankCannotBox = 0x661;
    /// <summary>The doctor call's boxes: not the own home, dead, cannot enter the state.</summary>
    public const int DoctorNotOwnerBox = 0xb90, DoctorDeadBox = 0x664, DoctorCannotBox = 0x665;

    public enum Outcome { Refused, Call, RideOff }

    /// <summary>FUN_1415283c0(kind): the store open (0x662) or dead (0x660) refuses; a rider rides off; else a pc that cannot enter
    /// the state gets 0x661. <paramref name="box"/> is the refusal's common id, 0 otherwise.</summary>
    public static Outcome Bank(in HomeConvenientFacts f, out int box)
    {
        box = 0;
        if (f.StoreOpen) { box = BankStoreOpenBox; return Outcome.Refused; }
        if (f.Dead) { box = BankDeadBox; return Outcome.Refused; }
        if (f.Riding) return Outcome.RideOff;
        if (!f.CanEnter) { box = BankCannotBox; return Outcome.Refused; }
        return Outcome.Call;
    }

    /// <summary>FUN_1415286a0: not the own home (0xb90) or dead (0x664) refuses; a rider rides off; else a pc that cannot enter the
    /// state gets 0x665. The store is not tested.</summary>
    public static Outcome Doctor(in HomeConvenientFacts f, out int box)
    {
        box = 0;
        if (!f.OwnsHome) { box = DoctorNotOwnerBox; return Outcome.Refused; }
        if (f.Dead) { box = DoctorDeadBox; return Outcome.Refused; }
        if (f.Riding) return Outcome.RideOff;
        if (!f.CanEnter) { box = DoctorCannotBox; return Outcome.Refused; }
        return Outcome.Call;
    }
}

/// <summary>What StateHomeConvenient does to the world through its owner, the local player.</summary>
public interface IHomeConvenientHost
{
    /// <summary>FUN_140710590.</summary>
    void Send(IOutPacket packet);
    /// <summary>GetStringCommon(id).</summary>
    string Common(int id);
    /// <summary>The casting bar 0x4e72: StartCastingText(0, text, ms, false, true, "") and FUN_1418e1390 (stop).</summary>
    void StartCasting(string text, int durationMs);
    void CancelCasting();
    /// <summary>PlayAnimation(name, 1.0, false, false) and PlayAnimationById(0) (the idle).</summary>
    void PlayAnimation(string name);
    void PlayIdle();
    /// <summary>vfunc_4 for the own pc (statehomeconvenient.cpp:258-263): a held item goes with PC::SendRequestCube
    /// (<see cref="HeldItemState.HomeConvenient"/>).</summary>
    void ReleaseHeldItem();
    /// <summary>The doctor's talk (Finish's kind 3): PC::FUN_141661aa0 &gt; 0 picks the npc's job talk, else HomeDoctorScriptID1.</summary>
    void BeginDoctorTalk();
}

/// <summary>
/// StateHomeConvenient (actor state 0x36, client/ms2/statehomeconvenient.cpp) for the local player. vfunc_4 (@0x140ddd120, :242-273)
/// plays the call's animation and runs the casting bar (0x65f for the bank, 0x663 for the doctor) for the call's duration, ending
/// 100 ms after it; vfunc_3 (@0x140ddd4c0, :305-322) runs Finish at the end in sub 0x88 and returns to idle (vfunc_7(1)) the tick
/// after, Finish's SetSub(0x89, 0) adding no time. Finish (@0x140ddd950, :187-232): the bank sends RequestHomeBank(kind), the doctor
/// opens its talk. A move input in 0x88 sends the owner to the walk state (vfunc_8, :325-339), which leaves the state with nothing
/// sent; leaving cancels the bar (vfunc_5, :287-301). A hit's reaction returns to idle (vfunc_6, :342).
/// </summary>
public sealed class HomeConvenientState
{
    public const int Cast = 0x88, Done = 0x89;
    public const int BankLabelId = 0x65f, DoctorLabelId = 0x663;
    /// <summary>GetAnimation's fallback (statehomeconvenient.cpp:181) for kind 2.</summary>
    public const string ReactAnimation = "Object_React_A";

    readonly IHomeConvenientHost host;
    long elapsed, end;      // m_n44, m_n48 as offsets from the start (ms)

    public HomeConvenientState(IHomeConvenientHost host) { this.host = host; }

    /// <summary>m_n10, 0 before <see cref="Begin"/>.</summary>
    public int Phase { get; private set; }
    public bool Finished { get; private set; } = true;
    /// <summary>m_n40: Finish sent the bank request or opened the doctor's talk.</summary>
    public bool Sent { get; private set; }
    public int Kind { get; private set; }
    public bool Running => !Finished;

    /// <summary>GetDuration (@0x140ddd740): HomeBankCallDuration for kinds 1 / 2 (and any other), HomeDoctorCallDuration for 3; both
    /// default to 1000 ms (unit_1402ab440_constantsblocks.cpp:1028, :1031).</summary>
    public static int Duration(int kind, Func<string, int, int> constant) =>
        kind == HomeConvenient.KindDoctor ? constant("HomeDoctorCallDuration", 1000) : constant("HomeBankCallDuration", 1000);

    /// <summary>GetLabel (@0x140ddd7c0): common 0x65f for kinds 1 / 2, 0x663 for 3, else common 0.</summary>
    public static int LabelId(int kind) => kind switch { 1 or 2 => BankLabelId, 3 => DoctorLabelId, _ => 0 };

    /// <summary>GetAnimation (@0x140ddd870): HomeBankCallSequence ("Object_React_A") for 1, HomeDoctorCallSequence
    /// ("EmergencyHelicopter_A") for 3, else "Object_React_A" (the defaults: constantsblocks.cpp:1030, :1033).</summary>
    public static string Animation(int kind, Func<string, string, string> constant) => kind switch
    {
        1 => constant("HomeBankCallSequence", ReactAnimation),
        3 => constant("HomeDoctorCallSequence", "EmergencyHelicopter_A"),
        _ => ReactAnimation,
    };

    /// <summary>vfunc_4 for the local player with StateHomeConvenientData(kind).</summary>
    public void Begin(int kind, int durationMs, string animation)
    {
        Kind = kind;
        Sent = false;
        Finished = false;
        Phase = Cast;
        host.PlayAnimation(animation);
        elapsed = 0;
        end = durationMs + 100;
        host.ReleaseHeldItem();     // :261-262, after the animation and before the bar
        host.StartCasting(host.Common(LabelId(kind)) ?? "", durationMs);
    }

    /// <summary>vfunc_3: <paramref name="seconds"/> of game time (FUN_14028d260, (int)(f * 1000.0f)).</summary>
    public void Tick(double seconds)
    {
        if (Finished) return;
        elapsed += (int)((float)seconds * 1000.0f);
        if (elapsed < end) return;
        if (Phase == Cast) Finish();
        else ToIdle();
    }

    /// <summary>vfunc_8 with the move input: in 0x88 a move input leaves the state (<see cref="LeaveState"/>); after it vfunc_8
    /// returns first and the state holds the body. True: the move input is held this frame.</summary>
    public bool HoldsMove(bool moveInput)
    {
        if (Finished) return false;
        if (moveInput && Phase == Cast) { LeaveState(); return false; }
        return true;
    }

    /// <summary>vfunc_6: a hit's reaction returns to idle.</summary>
    public void Hit() { if (!Finished) ToIdle(); }

    /// <summary>vfunc_5: the casting bar stops, m_n40 clears.</summary>
    public void LeaveState()
    {
        if (Finished) return;
        host.CancelCasting();
        Finished = true;
    }

    /// <summary>Finish (@0x140ddd950): the idle; kinds 1 / 2 stop the bar and send RequestHomeBank(kind), kind 3 stops the bar and
    /// opens the doctor's talk; then sub 0x89 with no time added.</summary>
    void Finish()
    {
        host.PlayIdle();
        switch (Kind)
        {
            case 1: case 2:
                host.CancelCasting();
                host.Send(new HomeBankRequest((byte)Kind));
                Sent = true;
                break;
            case 3:
                host.CancelCasting();
                host.BeginDoctorTalk();
                Sent = true;
                break;
        }
        Phase = Done;
    }

    /// <summary>vfunc_7(1): the idle state, which leaves this one.</summary>
    void ToIdle()
    {
        host.PlayIdle();
        LeaveState();
    }
}
