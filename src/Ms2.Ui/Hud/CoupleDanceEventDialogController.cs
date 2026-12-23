using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICoupleDanceEventDialog (client/ms2/uicoupledanceeventdialog.cpp, UI id 0x4f71, type name "CoupleDanceEventDialog", movie
/// uicoupledanceeventdialog): the couple dance event's window, the daily reward steps and the banner button. The movie's
/// onOpenBanner, onCloseBanner and onReward go to the checks below; the step states come from the event's user values (type 0x835,
/// comma separated, 1 / 2 = completed, 3 / 4 = received) and are shown by setData; refreshBannerButton follows the party flag.
/// OnLoadComplete clears m_178 (the banner is closed) and fills the rewards.
/// The close request (vfunc_71 @0x140bfd300, uicoupledanceeventdialog.cpp:296) asks the s_microgame_couple_dance_event_ask_close box
/// while the party flag is set; its "askClose" answer 0 closes (OnMessage @0x140bfd4d0 into vfunc_67). RecountCompletedSteps ends in
/// the game menu's FUN_141938ae0(0x4f71, 0), the owner's <see cref="CountChanged"/>.
/// The banner-open state checks FUN_140b7f400 and FUN_140b884e0 (the micro game character states), the action key check and the
/// party component's flag FUN_140f48d40 are the owner's delegates.
/// </summary>
public sealed class CoupleDanceEventDialogController : UiController
{
    public const int UiId = 0x4f71;
    public const string Name = "CoupleDanceEventDialog";
    /// <summary>The user value types of the event's counters and of the step states (GameEventCoupleDanceCli::OnStart registers
    /// FUN_140bfe1a0 for both).</summary>
    public const int CountersValueType = 0x834, StepsValueType = 0x835;
    /// <summary>The tag of the close-banner box (s_strBannerClose).</summary>
    public const string BannerCloseTag = "bannerClose";

    public override string Movie => "uicoupledanceeventdialog";
    protected override bool TweenEnabled => true;   // UICoupleDanceEventDialog ctor: SetTweenEnabled(1) (uicoupledanceeventdialog.cpp:187)
    public override string TypeName => Name;
    protected override string EntityMethod => "setData";

    /// <summary>The micro game send (SendOp 0xA8).</summary>
    public Action<MicrogameSend> Send = _ => { };
    /// <summary>The running event (CoupleDanceContext); null without one.</summary>
    public Func<CoupleDanceEvent> Event = () => null;
    /// <summary>The step states ("0,1,3": GetString(0, 0x835, event id)); null when missing.</summary>
    public Func<string> StepStates = () => null;
    /// <summary>ShowSystemNotice for a common string key.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The own player's three checks of onOpenBanner (true = passes): FUN_140b7f400 (the state,
    /// <see cref="BannerState.CanJoinMicroGame"/>), the action key's current action is none (GetCur() == 0x1e), FUN_140b884e0 (the ground
    /// at the feet, <see cref="Skills.CoupleEmotionCast.Placeable"/>).</summary>
    public Func<bool> StateOk = () => true, NoAction = () => true, PositionOk = () => true;

    /// <summary>onOpenBanner's checks in the client's order (@0x140bfcd30, uicoupledanceeventdialog.cpp:242-257): the notice key of the
    /// first that fails, null when all pass.</summary>
    public string OpenBannerCheck() =>
        !StateOk() ? "s_microgame_couple_dance_open_banner_failed_wrong_state"
        : !NoAction() ? "s_microgame_couple_dance_open_banner_failed_action_key"
        : !PositionOk() ? "s_microgame_couple_dance_request_failed_wrong_position" : null;
    /// <summary>The own player's party flag (FUN_140f48d40), null without the party component. true = the banner is open.</summary>
    public Func<bool?> BannerOpenFlag = () => null;
    /// <summary>OnCloseBanner's confirmation box ("s_microgame_couple_dance_close", tag bannerClose); the owner answers it with
    /// <see cref="Close"/>-side effects (the micro game's ToIdle).</summary>
    public Action CloseBannerBox = () => { };
    /// <summary>Close with the own player in the banner state (0x3b): back to idle (vfunc_59(1, 0, 0, 0)).</summary>
    public Action CloseInBannerState = () => { };
    /// <summary>The message box show (the ask-close box).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The game menu's count refresh, FUN_141938ae0(0x4f71, 0) at the end of RecountCompletedSteps.</summary>
    public Action CountChanged = () => { };

    ItemSlotBinder binder;
    bool bannerOpen;   // m_178
    /// <summary>The last setData object's rewards: (received, completed, isBonus) per step.</summary>
    public IReadOnlyList<(bool Received, bool Completed, bool Bonus)> Steps { get; private set; } = Array.Empty<(bool, bool, bool)>();
    /// <summary>The completed steps (RecountCompletedSteps).</summary>
    public int CompletedSteps { get; private set; }
    public bool BannerOpen => bannerOpen;

    /// <summary>OnLoadComplete: UIDialog's, the banner closed (m_178 = false), then RefreshRewardData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        bannerOpen = false;
        RefreshRewardData();
    }

    public override void Close()
    {
        CloseInBannerState();
        base.Close();
    }

    /// <summary>The states list: a missing entry or an unknown value is "not reached".</summary>
    static int[] ParseStates(string s)
    {
        if (string.IsNullOrEmpty(s)) return Array.Empty<int>();
        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var r = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) r[i] = int.TryParse(parts[i], out int v) ? v : 0;
        return r;
    }

    /// <summary>The state to (received, completed, isBonus): 1 and 2 completed (2 the bonus), 3 and 4 received (4 the bonus).</summary>
    public static (bool Received, bool Completed, bool Bonus) Map(int state) => state switch
    {
        1 => (false, true, false),
        2 => (false, true, true),
        3 => (true, true, false),
        4 => (true, true, true),
        _ => (false, false, false),
    };

    /// <summary>RefreshRewardData (@0x140bfd5e0, uicoupledanceeventdialog.cpp:331): no event returns, then RecountCompletedSteps, then
    /// root {isOpenBanner, rewardInfos[{binding, received, completed, isBonus}]} to setData.</summary>
    public void RefreshRewardData()
    {
        var ev = Event();
        if (ev == null) return;
        RecountCompletedSteps();
        var states = ParseStates(StepStates());
        var steps = new List<(bool, bool, bool)>();
        var infos = new List<object>();
        if (Model != null) { binder ??= new ItemSlotBinder(Model, Name); binder.Clear(); }
        for (int i = 0; i < ev.DailyItems.Count; i++)
        {
            var (itemId, rarity, count) = ev.DailyItems[i];
            var m = i < states.Length ? Map(states[i]) : Map(0);
            steps.Add(m);
            string binding = binder?.BindNewItem(itemId, rarity, count) ?? "";
            infos.Add(Host?.Obj(("binding", binding), ("received", m.Received), ("completed", m.Completed), ("isBonus", m.Bonus)));
        }
        Steps = steps;
        if (Host?.Entity != null)
            Host.Invoke(Host.Entity, "setData", Host.Obj(("isOpenBanner", bannerOpen), ("rewardInfos", infos)));
    }

    /// <summary>RecountCompletedSteps (@0x140bfdc00, uicoupledanceeventdialog.cpp:390): no event returns with the count kept; else the
    /// steps in state 1 or 2 over the daily items, then the game menu's count (FUN_141938ae0(0x4f71, 0)).</summary>
    public int RecountCompletedSteps()
    {
        var ev = Event();
        if (ev == null) return CompletedSteps;
        var states = ParseStates(StepStates());
        int n = 0;
        for (int i = 0; i < ev.DailyItems.Count && i < states.Length; i++)
            if (states[i] is 1 or 2) n++;
        CompletedSteps = n;
        CountChanged();
        return n;
    }

    /// <summary>vfunc_71 (@0x140bfd300): with the party flag set (FUN_140f48d40() == 1) the ask-close box (tag askClose) and true;
    /// its answer 0 closes (OnMessage @0x140bfd4d0, vfunc_67). No player or no party component: false, the window just closes.</summary>
    public bool RequestClose()
    {
        if (Host?.Model is not { HasLocalPlayer: true } model || BannerOpenFlag() != true) return false;
        var box = MessageBoxQueue.CreateWithCallback(model.Tables?.Common("s_microgame_couple_dance_event_ask_close") ?? "", 1, (result, _) =>
        {
            if (result == 0) Close();
            return true;
        });
        box.Extra = "askClose";
        ShowBox(box);
        return true;
    }

    /// <summary>The Esc close and the window's close button (UIDialog vfunc_69 / vfunc_70, uidialog.cpp:637 / :645): vfunc_71
    /// first, vfunc_67 when it returns 0.</summary>
    public override void EscapeClose() { if (!RequestClose()) Close(); }

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", System.StringComparison.OrdinalIgnoreCase)) return false;
        if (!RequestClose()) Close();
        return true;
    }

    /// <summary>FUN_140bfe1a0 (the user value listener): the open dialog refreshes its rewards, a closed one recounts.</summary>
    public void OnUserValueChanged()
    {
        if (Host?.Entity != null) RefreshRewardData();
        else RecountCompletedSteps();
    }

    /// <summary>RefreshBannerButton (vfunc_72): the party flag against m_178; a change goes to the movie's refreshBannerButton.</summary>
    public void RefreshBannerButton()
    {
        if (Host?.Entity == null) return;
        if (BannerOpenFlag() is not { } open || open == bannerOpen) return;
        bannerOpen = open;
        Host.Invoke(Host.Entity, "refreshBannerButton", open);
    }

    /// <summary>OnReward @0x140bfdf60: a step inside the daily items and the states, in state 1 or 2, sends 0x19.</summary>
    public bool RequestReward(int step)
    {
        var ev = Event();
        if (ev == null) return false;
        var states = ParseStates(StepStates());
        if (step < 0 || step >= ev.DailyItems.Count || step >= states.Length) return false;
        if (states[step] is not (1 or 2)) return false;
        Send(new DanceClaimReward(ev.EventId, step));
        return true;
    }

    /// <summary>vfunc_28: onOpenBanner, onCloseBanner, onReward.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "onOpenBanner", StringComparison.OrdinalIgnoreCase))
        {
            if (Event() is not { } ev) return true;
            if (OpenBannerCheck() is { } why) { Notice(why); return true; }
            Send(new DanceOpenBanner(ev.EventId));
            return true;
        }
        if (string.Equals(name, "onCloseBanner", StringComparison.OrdinalIgnoreCase))
        {
            if (BannerOpenFlag() == true) CloseBannerBox();
            return true;
        }
        if (string.Equals(name, "onReward", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) RequestReward(Rt.ToInt32(args[0]));
            return true;
        }
        return false;
    }
}
