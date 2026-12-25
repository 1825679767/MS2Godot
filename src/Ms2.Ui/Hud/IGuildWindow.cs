using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The pages of the guild window. The last four have no tab: they open by their name only.</summary>
public enum GuildPage { None, Join, Create, Info, Member, Skill, Event, Championship, History, Accept, Manage, MemberSkill, House, Storage, Raid }

/// <summary>What the guild window's controller (<see cref="GuildDialogController"/>) needs of a window drawn by the engine instead of
/// the movie. The controller tells it the same calls it makes on the movie's root and pages; what the player does in it comes back by
/// the movie's callback names.</summary>
public interface IGuildWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;
    /// <summary>Back or Escape closed something inside the window.</summary>
    bool StepBack() => false;

    /// <summary>The place of the open tab in the row of tabs, and the order of the members.</summary>
    int Category { get; }
    int Sort { get; }
    /// <summary>The letter to the guild as it is typed.</summary>
    (string Title, string Body) Mail { get; }

    /// <summary>The page of a linkage name of the movie: what the page's calls are told with.</summary>
    object MakePage(string linkage);
    void SetPageVisible(object page, bool visible);
    /// <summary>A call the movie's root (no page) or one of its pages would get.</summary>
    void Tell(object page, string method, object[] args);
    /// <summary>A text field of a page, by its name in the movie.</summary>
    void SetText(object page, string name, string text);

    /// <summary>Opens the tab at a place of the row and tells it.</summary>
    void PickCategory(int tab);
    void SetSort(int sort);
    /// <summary>The day's attendance is still to be taken.</summary>
    void SetAttend(bool open);
    /// <summary>How long a grade's name can be typed.</summary>
    void SetGradeNameMax(int chars);
    /// <summary>The guild battle: whether its buttons show, and which of the two.</summary>
    void SetVsGame(bool on, bool registered);
    /// <summary>One of those buttons was clicked: true to register.</summary>
    Action<bool> VsGamePicked { get; set; }
    /// <summary>The server was asked for something and has not answered yet.</summary>
    void SetWaiting(bool waiting);
    /// <summary>Whether others find the guild in the search, as the server has it.</summary>
    void SetListed(bool listed);
}
