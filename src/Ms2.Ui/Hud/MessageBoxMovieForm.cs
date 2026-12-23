using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The message boxes as the original movie draws them (uimessagebox).</summary>
public sealed class MessageBoxMovieForm : IMessageBoxForm
{
    readonly Func<UiHost> host;
    public MessageBoxMovieForm(Func<UiHost> host) => this.host = host;
    UiHost Host => host();

    public bool Takes(MessageBoxData box) => true;

    public void Open(MessageBoxData box, Dictionary<string, object> fields, bool keyHints)
    {
        Host.Invoke(Host.Entity, "open", fields);
        if (keyHints) FitKeyHints(box);
    }

    /// <summary>closeCurrent(id, 0) runs the box's close tween (closeTarget(box, true)); any other result, or a box that is not the
    /// movie's current one, closes it at once, and a box not drawn ends its close in the call (OnEndClose).</summary>
    public object Close(long id, int result) => Host.Invoke(Host.Entity, "closeCurrent", id, result) as AsObject;

    public void CloseAll(int result) => Host.Invoke(Host.Entity, "closeAll", result);
    /// <summary>MessageBoxFactory.m_closingMsgbox: endClosingAll pops each one and its modal backdrop off the stage.</summary>
    public void EndClosing() => Host.Invoke(Host.Entity, "endClosingAll");
    public void SetVisible(bool visible) => Host.SetVisible(Host.Entity, visible);
    public void SetMessage(string text) => Host.Invoke(Host.Entity, "onProcessFunction", "updateMsg", text);
    public void SetError(string text) => Host.Invoke(Host.Entity, "onProcessFunction", "updateErrorMsg", text);
    public void Key(string method) => Host.Invoke(Host.Entity, "onProcessKey", method);

    /// <summary>MessageBoxFactory.getCurMsgBox: the movie's last box (m_msgBoxArray's tail).</summary>
    public object Current
    {
        get
        {
            var boxes = Host.Get(Host.Entity, "m_msgBoxArray");
            int n = Rt.ToInt32(Host.Get(boxes, "length"));
            return n == 0 ? null : Host.Get(boxes, (n - 1).ToString(CultureInfo.InvariantCulture));
        }
    }

    public (double X, double Y) PlaceOf(object box) => (Rt.ToNumber(Host.Get(box, "x")), Rt.ToNumber(Host.Get(box, "y")));
    public double AlphaOf(object box) => Rt.ToNumber(Host.Get(box, "alpha"));

    object Member(object box, string name) => box == null || Rt.IsNullish(box) || Host.Get(box, name) is var m && Rt.IsNullish(m) ? null : m;

    public string InputText(object box) => Member(box, "m_textInput") is { } input ? Rt.ToString(Host.Get(input, "text")) ?? "" : null;
    public void SetInputText(object box, string text) => Host.Set(Member(box, "m_textInput"), "text", text);
    public bool? Checked(object box, int n) =>
        Member(box, n == 0 ? "m_checkbox0" : "m_checkbox1") is { } check ? Rt.ToBoolean(Host.Get(check, "selected")) : null;

    /// <summary>ASObj::GetDropdownMenu(member) then ASDropdownMenu::GetSelectedLabel (@0x1422dfe00, asdropdownmenu.cpp:191): the
    /// "label" of the dropdown's dataProvider row at selectedIndex, "" when the index is out of the rows or the label is not a
    /// string.</summary>
    public string Choice(object box, string list)
    {
        if (Member(box, list) is not { } menu) return null;
        int index = Rt.ToInt32(Host.Get(menu, "selectedIndex"));
        var rows = Host.Get(menu, "dataProvider");
        if (index < 0 || Rt.IsNullish(rows) || index >= Rt.ToInt32(Host.Get(rows, "length"))) return "";
        var row = Host.Get(rows, index.ToString(CultureInfo.InvariantCulture));
        return Rt.IsNullish(row) ? "" : Host.Get(row, "label") as string ?? "";
    }

    // ---- key hints on the buttons

    static string Hint(int button, MessageBoxData box) =>
        (button == box.EnterButton ? " [Enter]" : "") + (button == box.EscapeButton ? " [Esc]" : "");

    static readonly string[] ButtonNames = { "m_button0", "m_button1", "m_button2" };
    static readonly string[] BothHints = { " [Enter] [Esc]", " [Enter]" };

    bool Fits(object field, string text, double lines)
    {
        Host.Set(field, "text", text);
        return Rt.ToNumber(Host.Get(field, "numLines")) <= lines;
    }

    /// <summary>After the open: each button a key answers gets its hint after the label the open drew (the box's own, or the
    /// label the movie's symbol carries where setButton does nothing: itemlock_confirm and itemlock_notify). A hinted label
    /// that takes more lines of the button's text field than the label alone goes to the shorter hint, then to the label.
    /// A button with no label or not shown gets none.</summary>
    void FitKeyHints(MessageBoxData box)
    {
        if (Current is not { } clip) return;
        for (int i = 0; i < 3; i++)
        {
            string hint = Hint(i, box);
            if (hint.Length == 0 || Host.Child(ButtonNames[i], clip) is not { } button
                || !Rt.ToBoolean(Host.Get(button, "visible"))
                || Host.Get(button, "textField") is not AsObject field) continue;
            string own = Rt.ToString(Host.Get(field, "text")) ?? "";
            if (own.Length == 0) continue;
            double lines = Rt.ToNumber(Host.Get(field, "numLines"));
            string label = Fits(field, own + hint, lines) ? own + hint
                : hint == BothHints[0] && Fits(field, own + BothHints[1], lines) ? own + BothHints[1] : own;
            Host.Set(field, "text", label);
            if (label != own) Host.Set(button, "label", label);
        }
    }
}
