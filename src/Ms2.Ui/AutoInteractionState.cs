using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>What <see cref="AutoInteractionState"/> reads from and drives in the game (stateinteractdata.cpp:675-810, smartpush.cpp:1176-1200).</summary>
public interface IAutoInteractionHost
{
    bool HasPlayer { get; }
    /// <summary>MyPC::IsRiding() (smartpush.cpp:1185).</summary>
    bool IsRiding { get; }
    /// <summary>PC::GetHeldItem() != 0 (stateinteractdata.cpp:695).</summary>
    bool HasHeldItem { get; }
    /// <summary>Game clock in ms (fallback timer when no casting bar movie is mounted).</summary>
    long NowMs { get; }
    /// <summary>PC::SendRequestCube() (stateinteractdata.cpp:697): drops the held cube item on state entry.</summary>
    void DropHeldItem();
    /// <summary>CSmartPushTable::GetData(pushId)->m_nActionValue (stateinteractdata.cpp:778-781).</summary>
    int ActionValueOf(int pushId);
    /// <summary>GetStringCommonByKey (stateinteractdata.cpp:786-805).</summary>
    string CommonText(string key);
    /// <summary>UICastingBar (0x4e72) StartCasting (stateinteractdata.cpp:704-710); returns false when no bar is mounted.</summary>
    bool StartCasting(ICastingEventListener listener, string text, int durationMs);
    /// <summary>UICastingBar (0x4e72) FUN_1418e1390 (stateinteractdata.cpp:721, 736).</summary>
    void CancelCasting();
    /// <summary>PCBase::PlayAnimation("Object_React_C", 1.0f, bNotLoop: false, false) (stateinteractdata.cpp:689): loop is true.</summary>
    void PlayAnimation(string animName, bool loop);
    void StopAnimation();
    /// <summary>Sends outbound packets (SendOp::SmartPush on completion).</summary>
    void Send(IOutPacket packet);
    /// <summary>MyPC::SendRequestRideMode1(RideOffActionAutoInteraction) (smartpush.cpp:1187-1193).</summary>
    void RideOffForAutoInteraction(int pushId, ushort count, int recipeId);
}

/// <summary>
/// StateAutoInteraction (state 0x39, client/ms2/stateinteractdata.cpp:675-810) and CSmartPushAutoInteraction::FUN_140dd3a70
/// (smartpush.cpp:1176-1200): confirming a SmartPush auto-gather/mining/farming/breeding box rides off with
/// RideOffActionAutoInteraction (type 17) when mounted or enters state 0x39 directly, plays "Object_React_C",
/// drops any held cube item, runs the 2000 ms casting bar with the action-specific progress text, sends
/// SendOp::SmartPush(pushId, count, recipeId, true) on completion, and cancels on movement, damage, or state change.
/// </summary>
public sealed class AutoInteractionState : ICastingEventListener
{
    /// <summary>StateAutoInteraction state id (smartpush.cpp:1197, mypc.cpp:3518).</summary>
    public const int StateId = 0x39;
    /// <summary>StateAutoInteraction::FUN_1417d36b0 (@0x1417d36b0, stateinteractdata.cpp:768).</summary>
    public const string CastingAnimation = "Object_React_C";
    /// <summary>StateAutoInteraction::FUN_1417d3700 (@0x1417d3700, stateinteractdata.cpp:808).</summary>
    public const int CastingDurationMs = 2000;

    readonly IAutoInteractionHost host;
    int pushId, count, recipeId;
    bool finished;
    long castEndMs;

    public AutoInteractionState(IAutoInteractionHost host) { this.host = host; }

    /// <summary>True while the local player is in StateAutoInteraction (0x39).</summary>
    public bool IsCasting { get; private set; }
    public int PushId => IsCasting ? pushId : 0;
    public int Count => IsCasting ? count : 0;
    public int RecipeId => IsCasting ? recipeId : 0;

    /// <summary>StateAutoInteraction::FUN_1417d3700 (@0x1417d3700, stateinteractdata.cpp:781-806): common string key for m_nActionValue.</summary>
    public static string ProgressTextKey(int actionValue) => actionValue switch
    {
        6 => "s_mastery_autofarming_progress",
        5 => "s_mastery_autobreeding_progress",
        4 => "s_mastery_autogathering_progress",
        3 => "s_mastery_automining_progress",
        _ => "",
    };

    /// <summary>CSmartPushAutoInteraction::FUN_140dd3a70 (@0x140dd3a70, smartpush.cpp:1176-1200): dismounts with
    /// RideOffActionAutoInteraction when riding, else enters StateAutoInteraction (0x39).</summary>
    public void Start(int pushId, int count, int recipeId)
    {
        if (!host.HasPlayer || count <= 0 || recipeId <= 0) return;
        if (host.IsRiding)
        {
            host.RideOffForAutoInteraction(pushId, (ushort)Math.Clamp(count, 1, ushort.MaxValue), recipeId);
            return;
        }
        Enter(pushId, count, recipeId);
    }

    /// <summary>StateAutoInteraction::vfunc_4 (@0x1417d3220, stateinteractdata.cpp:684-712): enters state 0x39.</summary>
    public void Enter(int pushId, int count, int recipeId)
    {
        if (!host.HasPlayer || count <= 0 || recipeId <= 0) return;
        if (IsCasting) Cancel();
        IsCasting = true;
        finished = false;
        this.pushId = pushId;
        this.count = count;
        this.recipeId = recipeId;
        host.PlayAnimation(CastingAnimation, true);
        if (host.HasHeldItem) host.DropHeldItem();
        string key = ProgressTextKey(host.ActionValueOf(pushId));
        string text = key.Length > 0 ? host.CommonText(key) ?? "" : "";
        castEndMs = host.StartCasting(this, text, CastingDurationMs) ? 0 : host.NowMs + CastingDurationMs;
    }

    /// <summary>StateAutoInteraction::OnCastingFinished (@0x1417d3690, stateinteractdata.cpp:765): m_n48 = 1.</summary>
    public void OnCastingFinished() { if (IsCasting) finished = true; }

    /// <summary>ICastingEventListener slot 1: another cast replaced this bar; end local state without cancelling the new bar.</summary>
    public void OnCastingCancelled()
    {
        if (!IsCasting) return;
        IsCasting = false;
        finished = false;
        castEndMs = 0;
        host.StopAnimation();
    }

    /// <summary>StateAutoInteraction::vfunc_3 (@0x1417d3440, :727-749) and vfunc_8 (@0x1417d35b0, :752-761). Zero allocations.</summary>
    public void Tick(bool moveInput)
    {
        if (!IsCasting) return;
        if (finished || (castEndMs != 0 && host.NowMs >= castEndMs))
        {
            int id = pushId, n = count, rec = recipeId;
            IsCasting = false;
            finished = false;
            castEndMs = 0;
            host.CancelCasting();
            host.Send(new SmartPushAutoInteractionRequest(id, n, rec));
            host.StopAnimation();
            return;
        }
        if (moveInput) Cancel();
    }

    /// <summary>StateAutoInteraction::vfunc_5 (@0x1417d33e0, stateinteractdata.cpp:715-724): cancels the bar without sending.</summary>
    public void Cancel()
    {
        if (!IsCasting) return;
        IsCasting = false;
        finished = false;
        castEndMs = 0;
        host.CancelCasting();
        host.StopAnimation();
    }
}
