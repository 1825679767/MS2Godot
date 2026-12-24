using System.Globalization;
using System.Text;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A chat window as its movie (uimessengerdialog) draws it.</summary>
public sealed class MovieChatView : MovieTalkView, IChatView
{
    AsObject textOutput, buttonBar, subject, emoticonPreview;
    readonly StringBuilder html = new();

    public override AsObject Open(UiHost on)
    {
        base.Open(on);
        textOutput = Child("m_textOutput");
        buttonBar = Child("m_buttonBar");
        subject = Child("m_subject");
        emoticonPreview = Child("m_chatEmoticonPreview");
        WireRightClick();
        return null;
    }

    public void SetMouseActive(bool active)
    {
        Host.Set(Host.Entity, "mouseEnabled", active);
        Host.Set(Host.Entity, "mouseChildren", active);
    }
    public void EnableTopMost() => Host.Invoke("setTopMostEnable", 1);

    // ---- the tab bar

    AsObject Tabs => buttonBar == null ? null : Host.Get(buttonBar, "dataProvider") as AsObject;
    AsObject Tab(int index) => Tabs is { } dp ? Host.Get(dp, index.ToString(CultureInfo.InvariantCulture)) as AsObject : null;

    public bool HasTabs => buttonBar != null;
    public int TabCount => Tabs is { } dp ? Number(dp, "length") : 0;
    public string TabLabel(int index) => Tab(index) is { } row && Host.Get(row, "label") is string label ? label : "";
    /// <summary>ASButtonBar::AddItem (asbuttonbar.cpp:171).</summary>
    public void AddTab(string label, bool close, bool detach)
    {
        if (Tabs is { } dp) Host.Invoke(dp, "push", Host.Obj(("label", label), ("close", close ? 1 : 0), ("detach", detach ? 1 : 0)));
    }
    public void RemoveTab(int index) { if (Tabs is { } dp) Host.Invoke(dp, "splice", index, 1); }
    public void RenameTab(int index, string label) { if (Tab(index) is { } row) Host.Set(row, "label", label); }
    public int SelectedTab { get => Number(buttonBar, "selectedIndex"); set => Host.Set(buttonBar, "selectedIndex", value); }
    public void FocusTabs() => SetFocused(buttonBar, 1);
    public void TabsChanged() => Validate(buttonBar);
    public void SetAdditive(bool on)
    {
        Host.Set(Host.Entity, "m_additiveTab", on ? 1 : 0);
        Host.Invoke("updateAdditiveButton");
    }

    // ---- the log

    public bool HasLog => textOutput != null;
    public void SetBackgroundAlpha(uint alpha) => Host.Invoke("backgroundAlpha", alpha);

    int MaxScroll => Host.Get(textOutput, "textField") is AsObject tf ? Number(tf, "maxScrollV") : 0;
    int Position => Number(textOutput, "position");

    public void ShowLines(IReadOnlyList<ChatViewLine> lines, uint size, bool clear)
    {
        if (textOutput == null) return;
        html.Clear();
        for (int i = 0; i < lines.Count; i++) html.Append(lines[i].Html);
        bool atEnd = Position == MaxScroll;                  // ASTextArea::IsScrolledToEnd (astextarea.cpp:44)
        if (clear) Host.Set(textOutput, "htmlText", "");
        if (html.Length > 0) Host.Invoke(textOutput, "appendHtml", MessengerBrowser.ReplaceFontSize(size, html.ToString()));
        if (atEnd) Host.Set(textOutput, "position", MaxScroll);
    }

    public void ScrollToEnd()
    {
        if (textOutput != null && Position != MaxScroll) Host.Set(textOutput, "position", MaxScroll);
    }

    Ms2.Avm2.Flash.AsTextField LogField => textOutput == null ? null : Host.Get(textOutput, "textField") as Ms2.Avm2.Flash.AsTextField;

    public string LineAt(double stageX, double stageY)
    {
        if (LogField is not { } tf) return null;
        var (x, y) = tf.GlobalToLocal(stageX, stageY);
        return tf.ParagraphTextAt(x, y);
    }

    public Action<double, double, string> LogRightClicked { get; set; }

    void WireRightClick()
    {
        if (LogField is not { } tf) return;
        tf.addEventListener("rightClick", new AsPlainFunction(Host.RT, new NativeMethod("Messenger.CopyRightClick", (_, _) =>
        {
            double x = Host.Player.MouseX, y = Host.Player.MouseY;
            var (lx, ly) = tf.GlobalToLocal(x, y);
            LogRightClicked?.Invoke(x, y, tf.EventLinkAt(lx, ly));
            return Rt.Undef;
        })), false, 0, true);
    }

    // ---- the target list

    public bool HasTargets => subject != null;

    public void SetTargets(IReadOnlyList<ChatTargetRow> rows, Func<int> selected)
    {
        var dp = Host.Get(subject, "dataProvider") as AsObject;
        if (dp != null) Host.Invoke(dp, "cleanUp");          // ClearItems -> ASDataProvider::CleanUp (asdataprovider.cpp:61)
        Host.Set(subject, "enabled", 1);
        if (dp != null)
            foreach (var row in rows) Host.Invoke(dp, "push", Host.Obj(Fields(row)));
        int index = selected();
        Host.Set(subject, "menuRowCount", (uint)Math.Min(dp != null ? Number(dp, "length") : 0, 8));
        Host.Set(subject, "selectedIndex", index);
        Validate(subject);
    }

    /// <summary>A row as BuildSubjectList (uimessenger.cpp:1807) writes it.</summary>
    static (string, object)[] Fields(in ChatTargetRow row)
    {
        if (row.Priced) return [("frame", row.Frame), ("price", row.Price), ("originPrice", row.FullPrice), ("label", row.Label), ("color", row.Color)];
        if (row.Icon != null) return [("frame", row.Frame), ("iconPath", row.Icon), ("label", row.Label), ("color", row.Color)];
        if (row.Frame != null) return [("frame", row.Frame), ("label", row.Label), ("color", row.Color)];
        return [("label", row.Label), ("color", row.Color)];
    }

    public int SelectedTarget { get => Number(subject, "selectedIndex"); set => Host.Set(subject, "selectedIndex", value); }
    public uint TargetMenuRows => (uint)Rt.ToNumber(Host.Get(subject, "menuRowCount"));
    public void SetTargetTooltip(string text) => Host.SetTooltipText(subject, text);
    public void SetSuperEffect(bool on) => Host.Invoke("updateSuperWorldChatEffect", on);

    // ---- the rest

    public void MarkWhisper(IReadOnlyList<string> tabs) => Host.Invoke("whisperFrom", new List<object>(tabs));

    public bool EmoticonPreviewOpen => emoticonPreview != null && Rt.ToBoolean(Host.Get(emoticonPreview, "visible"));
    public void PushEmoticon() => Host.Invoke("pushChatEmoticon");
}
