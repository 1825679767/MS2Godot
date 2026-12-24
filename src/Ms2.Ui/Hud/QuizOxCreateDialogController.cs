using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIQuizOXCreateDialog (client/ms2/uiquizoxcreatedialog.cpp, UI id 0x4f47, type name "QuizOXCreateDialog", movie
/// uiquizoxcreatedialog): the form the host creates a UGC OX quiz event with. The server's fee list (HomeAction 10 sub 0) fills the
/// entry fee dropdown and the host fee field.
/// </summary>
public sealed class QuizOxCreateDialogController : UiController
{
    public const int UiId = 0x4f47;
    public const string Name = "QuizOXCreateDialog";

    public override string Movie => "uiquizoxcreatedialog";
    public override string TypeName => Name;
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.QuizOXCreateDialog";

    /// <summary>The movie declares no method the host calls, so its entity is found by its class (QuizOXCreateDialog).</summary>
    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    /// <summary>The HomeAction send (SendOp 0x90).</summary>
    public Action<UgcOxRequest> Send = _ => { };

    readonly List<int> fees = new();
    /// <summary>m_fees.</summary>
    public IReadOnlyList<int> Fees => fees;

    /// <summary>The content shutdown 0x3d.</summary>
    public Func<bool> CreateShutdown = () => false;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice = _ => { };

    /// <summary>The first half of the fees' answer (FUN_140e00250 @0x140e00250, unit_140dfef30_ugcoxevent.cpp:449-455): with the
    /// content shut down only the notice "s_ugcox_create_fail_shutdown", the window does not open.</summary>
    public bool RefuseOpen(UiModel model)
    {
        if (!CreateShutdown()) return false;
        SystemNotice(model.Tables.Common("s_ugcox_create_fail_shutdown") ?? "");
        return true;
    }

    /// <summary>SetFees @0x140e7e3b0: the list copied, then the dialog shown (FUN_141924680).</summary>
    public void SetFees(IEnumerable<int> list)
    {
        fees.Clear();
        fees.AddRange(list);
        if (Host?.Entity != null) FillFees();
    }

    /// <summary>OnLoadComplete: UIDialog's, then the entry fee dropdown ("m_dropdownEntryFee": a row per fee, the first selected) and
    /// the host fee field ("m_textHostFee", the first fee). The client indexes the first fee unchecked; an empty list leaves the
    /// field empty.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        FillFees();
    }

    void FillFees()
    {
        if (Host == null) return;
        var drop = Host.Child("m_dropdownEntryFee");
        if (drop != null && Host.Get(drop, "dataProvider") is AsObject dp && !Rt.IsNullish(dp))
        {
            Host.Invoke(dp, "cleanUp");
            foreach (int fee in fees) Host.Invoke(dp, "push", Host.Obj(("label", fee.ToString()), ("data", fee)));
            Host.Invoke(drop, "invalidateData");
            Host.Set(drop, "selectedIndex", 0);
        }
        if (fees.Count > 0 && Host.Child("m_textHostFee") is { } text) Host.Set(text, "text", fees[0].ToString());
    }

    /// <summary>vfunc_43: UIDialog's, then the entity aligned (0, 0, 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 0, 0, 0);
    }

    /// <summary>vfunc_28: "OnCreate" (PopInt as int64, PopInt, PopInt: HomeAction 10, 0) and "OnCancel" (CloseDialog 0x4f47).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "OnCreate", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: >= 3 })
                Send(new UgcOxCreateRequest((long)Rt.ToNumber(args[0]), Rt.ToInt32(args[1]), Rt.ToInt32(args[2])));
            return false;
        }
        if (string.Equals(name, "OnCancel", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }
}
