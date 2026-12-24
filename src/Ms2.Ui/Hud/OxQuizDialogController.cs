using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIOxQuizDialog (client/ms2/uioxquizdialog.cpp, UI id 0x4f7d, type name "OxQuizDialog", movie uioxquizdialog): the buttons of the
/// UGC OX quiz event's field (promote the event, create a quiz) and the promote cooldown. The ctor sets SetFlag(0, 1) (always on).
/// The promote counters come from HomeAction 10 sub 1 and sub 4 (UpdatePromoteState @0x140e01480, unit_140dfef30_ugcoxevent.cpp:
/// 555): the button's tooltip, its enable and the cooldown. The client's s_bEnable (SetEnable, vfunc_65 refuses the open without
/// it) is the owner's check.
/// </summary>
public sealed class OxQuizDialogController : UiController
{
    public const int UiId = 0x4f7d;
    public const string Name = "OxQuizDialog";
    /// <summary>The promote button the tooltip and the enable apply to.</summary>
    public const string PromoteButton = "m_quiz_promote";
    /// <summary>The common string ids setQuizPromoteCooltime passes (GetStringCommon, :106).</summary>
    public static readonly int[] CooltimeTextIds = { 0x5ce, 0x5cc, 0x5ca, 0x5cb };

    public override string Movie => "uioxquizdialog";
    public override string TypeName => Name;
    protected override string EntityMethod => "setQuizPromoteCooltime";
    public override bool AlwaysOn => true;
    /// <summary>No SetTweenEnabled in the ctor (@0x140e6e400): m_c4 stays 0, so UIDialog::OnLoadComplete (uidialog.cpp:701) never
    /// invokes startOpen and the align widget's place (table/alignwidget.xml, top right) is not tweened back to the movie's y.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>The HomeAction send (SendOp 0x90).</summary>
    public Action<UgcOxRequest> Send = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>The content shutdown check (FUN_140dff2b0 and sub 0: the shutdown flag 0x3d).</summary>
    public Func<bool> CreateShutdown = () => false;
    /// <summary>FUN_1418fd280 and FUN_1418fd2f0 (uicommon.cpp:353, :373): the own player is in a house of their own and the
    /// field's map type is 3.</summary>
    public Func<bool> CoolTimeActive = () => false;
    /// <summary>GetTickCountMs2.</summary>
    public Func<long> TickMs = () => Environment.TickCount64;

    long start;          // m_178
    float total = 10f;   // m_17c

    /// <summary>The counters of the last UpdatePromoteState (s_nPromoteCount, total, and the full cooldown in ms).</summary>
    public UgcOxPromoteState State { get; private set; }
    public bool HasState { get; private set; }
    /// <summary>The (remain, total) seconds of the last setQuizPromoteCooltime.</summary>
    public (float Remain, float Total) LastCooltime { get; private set; }
    public long CooltimeStart => start;
    public float CooltimeTotal => total;

    /// <summary>OnLoadComplete @0x140e6e5e0: UIDialog's, then UpdateCoolTime; a state that came first fills the controls.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (HasState) Apply();
        UpdateCoolTime();
    }

    /// <summary>RefreshCoolTime @0x140e6e610 (the cube mode switch FUN_140ef4330 calls it, uiugccubepalettedialog.cpp:2496,
    /// :2507): UpdateCoolTime.</summary>
    public void RefreshCoolTime() => UpdateCoolTime();

    /// <summary>UpdateCoolTime @0x140e6e640: only in the own house (FUN_1418fd280) on a field of map type 3 (FUN_1418fd2f0); remain = total - (tick - start) / 1000.</summary>
    public void UpdateCoolTime()
    {
        if (!CoolTimeActive()) return;
        float remain = total - (float)(TickMs() - start) / 1000.0f;
        SetQuizPromoteCooltime(remain, total);
    }

    /// <summary>SetQuizPromoteCooltime @0x140e6e6c0: the movie's setQuizPromoteCooltime(remain, total, four common texts); the
    /// start tick moved back by the elapsed part, the total kept.</summary>
    public void SetQuizPromoteCooltime(float remain, float totalSeconds)
    {
        LastCooltime = (remain, totalSeconds);
        if (Host?.Entity != null)
        {
            var t = Host?.Model?.Tables;
            Host.Invoke(Host.Entity, "setQuizPromoteCooltime", remain, totalSeconds,
                t?.Common(CooltimeTextIds[0]) ?? "", t?.Common(CooltimeTextIds[1]) ?? "",
                t?.Common(CooltimeTextIds[2]) ?? "", t?.Common(CooltimeTextIds[3]) ?? "");
        }
        start = TickMs() - (uint)((totalSeconds - remain) * 1000.0f);
        total = totalSeconds;
    }

    /// <summary>UpdatePromoteState @0x140e01480: the counters stored; the promote button enabled while promoted &lt; total with its tooltip;
    /// with promotions left also SetQuizPromoteCooltime(cooltime / 1000, full cooltime / 1000) (:750), else the running one stays.</summary>
    public void UpdatePromoteState(UgcOxPromoteState s)
    {
        State = s;
        HasState = true;
        Apply();
        if (s.Promoted < s.Total) SetQuizPromoteCooltime(s.Cooltime / 1000.0f, s.FullCooltime / 1000.0f);
    }

    void Apply()
    {
        if (Host?.Child(PromoteButton) is { } b) Host.Set(b, "enabled", State.Promoted < State.Total);
    }

    /// <summary>The promote button's tooltip (common "s_ugcox_btn_quiz_promote_tooltip" with {totalPromoteCount}, {promoteCount} (what is
    /// left) and {promoteCooltime} in seconds; on delay 300, off delay 5000, align 5).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!HasState || Rt.ToString(args.ElementAtOrDefault(0)) != PromoteButton) return null;
        string text = Host?.Model?.Tables.Common("s_ugcox_btn_quiz_promote_tooltip") ?? "";
        text = text.Replace("{totalPromoteCount}", State.Total.ToString())
            .Replace("{promoteCount}", (State.Total - State.Promoted).ToString())
            .Replace("{promoteCooltime}", (State.FullCooltime / 1000).ToString());
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(text)) return null;
        tip["onDelay"] = 300;
        tip["offDelay"] = 5000;
        tip.SetTooltipAlign(5);
        return tip;
    }

    /// <summary>vfunc_28 @0x140e6e790: "OnQuizPromote" (shutdown notice or HomeAction 10, 1) and "OnQuizCreate" (RequestNewQuiz, 10, 2).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "OnQuizPromote", StringComparison.OrdinalIgnoreCase))
        {
            if (CreateShutdown()) SystemNotice(Host?.Model?.Tables.Common("s_ugcox_create_fail_shutdown") ?? "");
            else Send(new UgcOxRequest(UgcOxRequest.SubPromote));
            return true;
        }
        if (string.Equals(name, "OnQuizCreate", StringComparison.OrdinalIgnoreCase))
        {
            Send(new UgcOxRequest(UgcOxRequest.SubRequestCreate));
            return true;
        }
        return false;
    }
}
