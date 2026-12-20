using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingAffinityDialog (client/ms2/uiweddingaffinitydialog.cpp, 0x140fc2090-0x140fc2510; "WeddingAffinityDialog", UI id 0x4f95, movie
/// uiweddingaffinitydialog): the affinity (married life exp) history the couple's window's info button opens. The ctor (@0x140fc2090) turns
/// the tween on. OnLoadComplete (@0x140fc21e0) builds the history text and invokes setHistory with it: the first line is
/// s_wedding_dialog_exp_1 (the days since the marriage time times the daily married life exp, the days), then one line per proxy log entry,
/// "\n[date hour] " + s_wedding_dialog_exp_{type} formatted with the amount. vfunc_28 (@0x140fc2510) answers nothing of its own: the
/// movie's close button is UIDialog's.
/// </summary>
public sealed class WeddingAffinityDialogController : UiController
{
    public const int UiId = 0x4f95;
    public override string Movie => "uiweddingaffinitydialog";
    protected override bool TweenEnabled => true;   // UIWeddingAffinityDialog ctor: SetTweenEnabled(1) (uiweddingaffinitydialog.cpp:44)
    protected override string EntityMethod => "setHistory";
    /// <summary>GetTypeName (@0x140fc2150).</summary>
    public override string TypeName => "WeddingAffinityDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddingaffinitydialog.cpp:43)

    /// <summary>WeddingManager's proxy (GetWeddingProxy).</summary>
    public Func<WeddingProxyState> ProxyOf = () => null;
    public WeddingTable Wedding { get => wedding ?? Model?.Tables?.Wedding; set => wedding = value; }
    WeddingTable wedding;
    /// <summary>The server time (GetServerTime), unix seconds.</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>The text setHistory got the last time.</summary>
    public string History { get; private set; } = "";

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        History = BuildHistory();
        Host.Invoke("setHistory", new object[] { History });
    }

    /// <summary>The history text of the proxy (the code of OnLoadComplete before the Invoke).</summary>
    public string BuildHistory()
    {
        var p = ProxyOf();
        long now = Now();
        int days = WeddingTable.DayNumberDifference(p?.N30 ?? 0, now);
        long exp = (Wedding?.RewardExp(WeddingTable.MarriedLife, 0, now) ?? 0) * days;
        var text = new System.Text.StringBuilder(Fmt("s_wedding_dialog_exp_1", exp, days));
        if (p != null)
            foreach (var log in p.Log)
                text.Append("\n[").Append(YearMonthDayHour(log.Time)).Append("] ").Append(Fmt($"s_wedding_dialog_exp_{log.Type}", log.Amount));
        return text.ToString();
    }

    string Fmt(string key, params object[] a) => ClientFormat.Format(Model.Tables?.Common(key) ?? "", a);

    /// <summary>FormatYearMonthDayHour (@0x140b8e850) of the local time.</summary>
    string YearMonthDayHour(long time)
    {
        var t = MsTime.LocalTm(time);
        return Fmt("s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
    }
}
