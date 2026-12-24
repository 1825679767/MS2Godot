using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The window <see cref="QuestDialogController"/> drives when the quest journal is not its movie (<see cref="BagUiMode.Native"/>):
/// what the controller otherwise sets on the movie's objects. The controller keeps the quests, the checks and the packets; the
/// window only shows them and reports input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface IQuestWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;
    /// <summary>The guide button shows.</summary>
    void SetGuide(bool shown);

    /// <summary>The category (0 epic, 1 event, 2 world, 3 faction) and the state (0 available, 1 in progress, 2 completed) that
    /// show. Setting one is not reported.</summary>
    int Tab { get; }
    int SubTab { get; }
    void SetTab(int tab);
    void SetSubTab(int sub);

    /// <summary>The two filters; "progress only" counts only where its box shows.</summary>
    bool ProperLevel { get; }
    bool ProgressOnly { get; }
    bool ProgressOnlyShown { get; }
    void SetFilters(bool properLevel, bool progressOnly);

    /// <summary>The rows, as a tree; the window may change its nodes.</summary>
    void SetList(QuestLogNode root);
    /// <summary>The row of a quest, -1 when none shows it.</summary>
    int RowOf(int quest);
    /// <summary>The window's search field, which the movie does not have. It takes the keys while it has the focus.</summary>
    bool SearchFocused => false;
    /// <summary>Escape and Enter for the search; false when the key is not its own.</summary>
    bool LeaveSearch() => false;
    bool EndSearch() => false;
    /// <summary>All of the list shows again.</summary>
    void ClearSearch() { }
    /// <summary>Selects a row as a click does and scrolls to it; -1 selects none.</summary>
    void SelectRow(int row);
    /// <summary>The quest of the selected row; 0 when none is, or a chapter or a heading.</summary>
    int SelectedId { get; }

    /// <summary>What the detail pane shows (<see cref="QuestDetail"/>); id 0 empties it.</summary>
    void SetDetail(QuestInfoObject detail);
    /// <summary>The detail pane asks for a quest to be picked.</summary>
    void ShowHint();
    /// <summary>A quest's goals moved on while the window is open. The movie does nothing then, and so does a window without this.</summary>
    void Progressed(int quest) { }

    /// <summary>The three indicator options, as they are saved.</summary>
    void SetSettings(bool epic, bool world, bool repeat);
}
