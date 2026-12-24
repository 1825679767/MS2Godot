namespace Ms2.Ui.Hud;

/// <summary>What stands over a group chat (the movie's setData).</summary>
/// <param name="Alpha">The window's ground, percent.</param>
/// <param name="Members">The member list is shown.</param>
/// <param name="UserCount">"members/most".</param>
public readonly record struct GroupChatHeader(int Alpha, bool Minimized, bool Members, string Name, string UserCount);

/// <summary>One line of a group chat.</summary>
/// <param name="Frame">GetMessageFrameName: "notify" for a system line, "me" for the local player's, else "other".</param>
/// <param name="Icon">The sender's picture, "" for none.</param>
/// <param name="Ground">The line has a ground (<see cref="GroupMessengerController.ShowsLineBackground"/>).</param>
public readonly record struct GroupChatLine(string Frame, string Text, string Icon, string Name, bool Ground);

/// <summary>One row of the member list.</summary>
public readonly record struct GroupMemberRow(bool Joined, string Icon, string Name, string LevelAndJob);

/// <summary>
/// What <see cref="GroupMessengerController"/> shows a group chat on: the movie's objects (<see cref="MovieGroupChatView"/>) or a
/// view drawn without it. As with <see cref="IChatView"/>, the controller keeps the chat and its packets, and the view reports
/// input through <see cref="UiController.OnCallback"/> by the movie's own names.
/// </summary>
public interface IGroupChatView : ITalkView
{
    /// <summary>The window's whole size, for its file.</summary>
    (int Width, int Height) Size { get; }
    void ShowHeader(in GroupChatHeader header);
    /// <summary>updateProfile: the pictures of that sender, in the lines and in the list.</summary>
    void SetProfile(string name, string icon);

    bool HasLog { get; }
    int LineCount { get; }
    /// <summary>A line after those shown, which is then in sight.</summary>
    void AddLine(in GroupChatLine line);
    void ClearLines();
    /// <summary>ASScrollingList::SetScrollPosition.</summary>
    int ScrollPosition { set; }
    /// <summary>ASCoreList::ScrollToIndex.</summary>
    void ScrollTo(int line);

    bool HasMembers { get; }
    void ShowMembers(IReadOnlyList<GroupMemberRow> members);
}
