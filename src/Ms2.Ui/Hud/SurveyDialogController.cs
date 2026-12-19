using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// The survey window, UISurveyDialog (client/ms2/uisurveydialog.cpp, UI id 0x4f1a, movie uisurveydialog, type name "SurveyDialog") over
/// <see cref="SurveyState"/>: m_textSurvey shows "[kind] question", "addItem" adds each answer, "initDatas" finishes (OnLoadComplete
/// @0x140ed9cd0). "OnVote" sends the chosen answer index and closes (-1 does nothing); "OnClose" asks (common 0xc9b) and closes on the
/// first button. Opened only by the survey packet (sub type 4); no menu entry opens it.
/// </summary>
public sealed class SurveyDialogController : UiController
{
    public override string Movie => "uisurveydialog";
    protected override string EntityMethod => "addItem";
    /// <summary>GetTypeName (@0x140ed9c80).</summary>
    public override string TypeName => "SurveyDialog";

    readonly SurveyState state;
    public SurveyDialogController(SurveyState state) => this.state = state;

    /// <summary>FUN_140d73bc0(0xc9b, 1, this, "Close"): the box shown for OnClose.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        if (Host.Child("m_textSurvey") is { } text) Host.Set(text, "htmlText", state.Title);      // SetChildHtmlText
        foreach (var a in state.Answers) Host.Invoke(Host.Entity, "addItem", a);
        Host.Invoke(Host.Entity, "initDatas");
    }

    /// <summary>vfunc_28 (@0x140eda000): "OnVote" and "OnClose".</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (name.Equals("OnVote", StringComparison.OrdinalIgnoreCase))
        {
            if (args != null && args.Length > 0)
            {
                int answer = Atoi(Convert.ToString(args[0], CultureInfo.InvariantCulture));
                if (answer != -1) state.Vote(answer);
            }
            return true;
        }
        if (name.Equals("OnClose", StringComparison.OrdinalIgnoreCase))
            ShowBox(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0xc9b) ?? "", 1, (button, _) =>
            {
                if (button == 0) Close();                         // OnMessage (@0x140edb160): tag "Close", result 0
                return true;
            }));
        return false;
    }

    /// <summary>The C atoi: leading blanks, a sign and digits; 0 when there are none.</summary>
    internal static int Atoi(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        long v = 0;
        for (; i < s.Length && s[i] is >= '0' and <= '9'; i++) v = Math.Min(v * 10 + (s[i] - '0'), int.MaxValue);
        return (int)(neg ? -v : v);
    }
}
