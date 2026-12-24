namespace Ms2.Ui.Hud;

/// <summary>One line of a chat window's log as the view gets it: its markup without the tab's text size, and its
/// Unk_MessengerChatType (<see cref="TalkKind"/>). A line can hold more than one paragraph (a wedding's does).</summary>
public readonly record struct ChatViewLine(string Html, int Kind);

/// <summary>One row of the target list.</summary>
/// <param name="Type">The row's chat type (<see cref="MessengerController.Social"/> and the others).</param>
/// <param name="Frame">What stands before the label: "super", "world", "channel", "guildMegaphone", null for nothing.</param>
/// <param name="Icon">The super chat item's icon.</param>
/// <param name="Priced">World and channel: the row says its price.</param>
/// <param name="Price">What a line costs with the sale's rate, in the shop's red coin.</param>
/// <param name="FullPrice">What it costs without a sale.</param>
/// <param name="Color">The text colour as the string table has it.</param>
public readonly record struct ChatTargetRow(int Type, string Frame, string Icon, bool Priced, uint Price, uint FullPrice, string Label, object Color);

/// <summary>
/// What <see cref="MessengerController"/> shows a chat window on: the movie's objects (<see cref="MovieChatView"/>) or a window
/// drawn without it. The controller keeps the tabs, the filter of each, the chosen target, the history and every packet; the view
/// draws them, holds the typed line and reports input through <see cref="UiController.OnCallback"/> by the movie's own names.
/// A window drawn without the movie has everything; a movie may lack a part, which the client tests for before each use.
/// </summary>
public interface IChatView : ITalkView
{
    void SetMouseActive(bool active);
    /// <summary>ASWindow::SetTopMostEnable (aswindow.cpp:31): a press brings the window before the others.</summary>
    void EnableTopMost();

    // ---- the tab bar (asbuttonbar.cpp); rows are the bar's, in its order

    bool HasTabs { get; }
    int TabCount { get; }
    /// <summary>A row's label, "" when it has none.</summary>
    string TabLabel(int index);
    void AddTab(string label, bool close, bool detach);
    void RemoveTab(int index);
    void RenameTab(int index, string label);
    int SelectedTab { get; set; }
    void FocusTabs();
    /// <summary>The changed rows are shown now, not with the next frame.</summary>
    void TabsChanged();
    /// <summary>Whether the button that adds a tab is there.</summary>
    void SetAdditive(bool on);

    // ---- the log (astextarea.cpp)

    bool HasLog { get; }
    /// <summary>The log's background, percent.</summary>
    void SetBackgroundAlpha(uint alpha);
    /// <summary>Lines after those shown, or instead of them, in that text size; a log that stood at its end stays there.</summary>
    void ShowLines(IReadOnlyList<ChatViewLine> lines, uint size, bool clear);
    void ScrollToEnd();
    /// <summary>The text of the paragraph at a point of the stage, null beside any.</summary>
    string LineAt(double stageX, double stageY);
    /// <summary>A right click on the log's text, at that point of the stage, with the link there (without "event:") or null.</summary>
    Action<double, double, string> LogRightClicked { get; set; }

    // ---- the target list

    bool HasTargets { get; }
    /// <summary>All rows anew; <paramref name="selected"/> is asked after they are in.</summary>
    void SetTargets(IReadOnlyList<ChatTargetRow> rows, Func<int> selected);
    int SelectedTarget { get; set; }
    /// <summary>The rows the opened list shows without scrolling (menuRowCount), at most 8.</summary>
    uint TargetMenuRows { get; }
    void SetTargetTooltip(string text);
    /// <summary>The light round the typed line of a super chat.</summary>
    void SetSuperEffect(bool on);

    // ---- the rest

    /// <summary>A whisper came that the shown tab hides: the tabs of those names blink.</summary>
    void MarkWhisper(IReadOnlyList<string> tabs);
    bool EmoticonPreviewOpen { get; }
    /// <summary>The preview's emoticon is sent, as a click on it does.</summary>
    void PushEmoticon();
}
