using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The long term attendance gift window, UILongTermAttendGiftDialog (client/ms2/uilongtermattendgiftdialog.cpp, 0x140c6b4a0-0x140c6d5c0;
/// UI id 0x4f98, movie uilongtermattendgiftdialog) over <see cref="LongTermAttendState"/> (the held event, the user values 0xa8c-0xa8e).
/// OnLoadComplete closes the window without an event, else RefreshAll: the info (setData), one attendance cell per day (setAttendance)
/// and the reward rows (m_reward). The movie answers onClickAttendance (OnClickAttendance @0x140c6cd00: the catch up asks for merat,
/// or tells why nothing can be attended; else mode 0x1a) and onClickReward(day) (mode 0x19, only for an attended, unclaimed day), and
/// asks for the tooltips of a reward item (getTooltipItem) and of the info icon (getTooltip m_infoIcon).
/// The server's modes 0x19-0x1b of the EventReward packet carry no payload (FUN_140c6bac0): <see cref="OnRecv"/>.
/// STILL-OPEN: the wallet check (the client platform's vfunc_40) is the merat balance of <see cref="CurrencyWallet.Merat"/>; the charge
/// page the lack-merat ask leads to (vfunc_45) belongs to the owner's <see cref="LackMeratAsk"/>.
/// </summary>
public sealed class LongTermAttendDialogController : UiController
{
    public const int UiId = 0x4f98;

    public override string Movie => "uilongtermattendgiftdialog";
    protected override bool TweenEnabled => true;   // UILongTermAttendGiftDialog ctor: SetTweenEnabled(1) (uilongtermattendgiftdialog.cpp:231)
    protected override string EntityMethod => "setAttendance";
    /// <summary>GetTypeName (@0x140c6b4a0).</summary>
    public override string TypeName => "LongTermAttendGiftDialog";

    readonly LongTermAttendState state;

    public LongTermAttendDialogController(LongTermAttendState state) { this.state = state; }

    public LongTermAttendState State => state;

    /// <summary>FUN_140710590: send an EventReward request.</summary>
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>Unk_LtaWallet::vfunc_40: whether the wallet holds the merat.</summary>
    public Func<int, bool> CanAfford;
    /// <summary>The lack-merat ask (s_err_lack_merat_ask, type 1); its yes is OnLackMeratResult (@0x140c6bd40): the charge page, or the system
    /// notice when feature 0xc2 is off (FUN_140d73cd0). The owner's <c>SmartPushNotices.ShowLackMeratAsk</c>.</summary>
    public Action LackMeratAsk = () => { };

    string Common(string key, params object[] args) =>
        args.Length == 0 ? Model.Tables.Common(key) ?? "" : Ms2.Quest.ClientFormat.Format(Model.Tables.Common(key) ?? "", args);

    /// <summary>OnLoadComplete (@0x140c6b560): without an event the window closes.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (state.Event == null) { Close(); return; }
        RefreshAll();
    }

    /// <summary>The date shown in the title, FUN_14083bab0(time, "."): the home save slot's date text.</summary>
    string DateText(long unix) => HomeSaveSlotDialogController.DateText(MsTime.LocalTm(unix), Language, ".");

    /// <summary>The client language index (the date order).</summary>
    public int Language;

    /// <summary>RefreshAll (@0x140c6c8e0).</summary>
    public void RefreshAll()
    {
        SetInfo();
        SetAttendance();
        FillRewardList();
    }

    /// <summary>FUN_140c6bdb0 (@0x140c6bdb0): the title, the points, the catch up days, whether attending is possible, the event frame.</summary>
    void SetInfo()
    {
        if (IsClosed || Host?.Entity == null || state.Event is not { } e) return;
        int points = state.AttendPoint, catchUp = state.GetMissedDayCount();
        Host.Invoke(Host.Entity, "setData", Host.Obj(
            ("title", Ms2.Quest.ClientFormat.Format(e.Title ?? "", DateText(e.Begin), DateText(e.End))),
            ("curAttendancePoint", Common("s_longtermattendgift_dialog_point", (uint)points)),
            ("possibleAttendanceDays", Common("s_longtermattendgift_dialog_point", (uint)catchUp)),
            ("enableAttendance", (uint)state.Attended < (uint)e.MaxAttendance),
            ("frame", state.Tag)));
    }

    /// <summary>SetAttendance (@0x140c6c250): a cell per day, 1 to the event's most attendances.</summary>
    void SetAttendance()
    {
        if (IsClosed || Host?.Entity == null || state.Event is not { } e) return;
        int cur = state.Attended, catchUp = state.GetMissedDayCount();
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        for (int i = 1; i <= e.MaxAttendance; i++)
            Host.Invoke(dp, "push", Host.Obj(("frame", state.Tag), ("state", state.GetDayStateFrame(i, cur, catchUp))));
        Host.Invoke(Host.Entity, "setAttendance", dp);
    }

    /// <summary>FillRewardList (@0x140c6c4a0): m_reward's list cleared, a row per reward added, the list validated.</summary>
    void FillRewardList()
    {
        if (IsClosed || Host?.Entity == null || state.Event is not { } e || Host.Child("m_reward") is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        foreach (var r in e.Rewards)
        {
            var row = Host.Obj(
                ("count", r.Count), ("frame", state.Tag), ("state", state.GetDayState(r.Count)),
                ("slotID01", (uint)r.Item1.ItemId), ("slotID02", (uint)r.Item2.ItemId),
                ("slotRank01", (int)r.Item1.Rank), ("slotRank02", (int)r.Item2.Rank),
                ("slotIcon01", state.ItemIconPath(r.Item1.ItemId)), ("slotIcon02", state.ItemIconPath(r.Item2.ItemId)),
                ("slotItemCount01", (uint)r.Item1.Count), ("slotItemCount02", (uint)r.Item2.Count));
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", row);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>UpdateAttendance (@0x140c6c920): the texts and the cell of the day just attended.</summary>
    void UpdateAttendance()
    {
        if (IsClosed || Host?.Entity == null) return;
        int points = state.AttendPoint, cur = state.Attended, catchUp = state.GetMissedDayCount();
        Host.Invoke(Host.Entity, "updateAttendance",
            Common("s_longtermattendgift_dialog_point", (uint)points), Common("s_longtermattendgift_dialog_point", (uint)catchUp), cur - 1,
            Host.Obj(("frame", state.Tag), ("state", state.GetDayStateFrame(cur, cur, catchUp))));
    }

    /// <summary>RefreshRewardList (@0x140c6b9d0): the rows again (a user value changed).</summary>
    public void RefreshRewardList()
    {
        if (!IsClosed && Host?.Entity != null && state.Event != null) FillRewardList();
    }

    /// <summary>FUN_140c6bac0 (@0x140c6bac0): the EventReward modes 0x19-0x1b. Closed (no movie): the owner opens the window (true);
    /// without an event the window closes; else 0x1a updates the day cell, the rows and the info, 0x1b the info, 0x19 the rows.</summary>
    public void OnRecv(int mode)
    {
        if (IsClosed || Host?.Entity == null || state.Event == null)
        {
            if (!IsClosed) Close();
            return;
        }
        switch (mode)
        {
            case 0x1a: UpdateAttendance(); FillRewardList(); SetInfo(); break;
            case 0x1b: SetInfo(); break;
            case 0x19: FillRewardList(); break;
        }
    }

    /// <summary>OnClickAttendance (@0x140c6cd00).</summary>
    public void OnClickAttendance()
    {
        if (state.Event is not { } e) return;
        int points = state.AttendPoint, catchUp = state.GetMissedDayCount();
        if (points == 0)
        {
            if (catchUp > 0)
                ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_longtermattendgift_dialog_use_merat", (uint)e.Merat), 1, UseMerat));
            else
                ShowBox(MessageBoxQueue.Create(0, Common("s_longtermattendgift_dialog_err_msg_empty_point"), null, ""));
            return;
        }
        if (catchUp == 0)
            ShowBox(MessageBoxQueue.Create(0, Common("s_longtermattendgift_dialog_err_msg_attendance_full"), null, ""));
        else
            Send(new LongTermAttendRequest(false));
    }

    /// <summary>SendEventRewardMode26 (@0x140c6bb80): yes pays with merat when the wallet holds it, else asks to charge.</summary>
    bool UseMerat(int result, MessageBoxData _)
    {
        if (result != 0) return true;
        if (state.Event is not { } e) return true;
        bool enough = CanAfford != null ? CanAfford(e.Merat) : Shop.CurrencyWallet.Merat(Model.Player) >= e.Merat;
        if (enough) Send(new LongTermAttendRequest(true));
        else LackMeratAsk();
        return true;
    }

    /// <summary>SendEventRewardMode25 (@0x140c6cc80): only a day that is attended and not claimed.</summary>
    public void ClaimReward(int day)
    {
        if (state.GetDayState(day) != 1) return;
        Send(new LongTermAttendRewardRequest(day));
    }

    /// <summary>vfunc_28 (@0x140c6b8b0).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onClickAttendance", StringComparison.OrdinalIgnoreCase)) { OnClickAttendance(); return true; }
        if (name.Equals("onClickReward", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 1 })
        {
            ClaimReward(Rt.ToInt32(args[0]));
            return true;
        }
        return base.OnCallback(name, args);
    }

    /// <summary>vfunc_45 (@0x140c6b5d0): getTooltipItem(item, rank) is the item's tooltip for the local player; getTooltip("m_infoIcon")
    /// the text of s_longtermattendgift_dialog_desc.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name.Equals("getTooltipItem", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 2 })
        {
            if (!Model.HasLocalPlayer) return null;
            int id = (int)Rt.ToUint32(args[0]);
            int rank = (int)Rt.ToUint32(args[1]);
            var item = Item.Create(Model.Tables.Items, id, rank);
            if (item == null) return null;
            var tip = new ItemTooltip(Model, 32);
            return tip.Fill(item) ? tip.Data : null;
        }
        if (name.Equals("getTooltip", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 1 }
            && Rt.ToString(args[0]) == "m_infoIcon")
        {
            var tip = AsTooltip.Text(Common("s_longtermattendgift_dialog_desc"));
            tip?.SetTooltipAlign(1);
            return tip;
        }
        return base.GetUserData(name, args);
    }
}
