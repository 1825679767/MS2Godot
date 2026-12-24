using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A group chat as its movie (uigroupmessenger) draws it.</summary>
public sealed class MovieGroupChatView : MovieTalkView, IGroupChatView
{
    /// <summary>The rows the member list shows without scrolling, at most.</summary>
    const int MemberRows = 8;

    AsObject Output => Child("m_textOutput");
    AsObject Members => Child("m_userList");

    public (int Width, int Height) Size => (Up("width"), Up("height"));
    int Up(string side) => (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, side)));

    public void ShowHeader(in GroupChatHeader header) =>
        Host.Invoke("setData", Host.Obj(("alpha", header.Alpha), ("minimize", header.Minimized ? 1 : 0), ("userlist", header.Members ? 1 : 0),
            ("groupName", header.Name), ("userCount", header.UserCount)));

    public void SetProfile(string name, string icon) => Host.Invoke(Host.Entity, "updateProfile", name, icon);

    AsObject Rows(AsObject list) => list == null ? null : Host.Get(list, "dataProvider") as AsObject;
    /// <summary>ASCoreList::GetItemCount: the data provider's length, 0 without one.</summary>
    int Count(AsObject list) => Rows(list) is { } rows ? Number(rows, "length") : 0;
    /// <summary>ASCoreList::AddItem: pushed on the data provider.</summary>
    void Push(AsObject list, AsObject item)
    {
        if (Rows(list) is { } rows) Host.Invoke(rows, "push", item);
    }
    void Clear(AsObject list)
    {
        if (Rows(list) is { } rows) Host.Invoke(rows, "cleanUp");
    }

    public bool HasLog => Output != null;
    public int LineCount => Count(Output);

    public void AddLine(in GroupChatLine line)
    {
        if (Output is not { } output) return;
        Push(output, Host.Obj(("frame", line.Frame), ("text", line.Text), ("iconPath", line.Icon), ("characterName", line.Name),
            ("visibleBg", line.Ground)));
        Validate(output);
        Host.Invoke(output, "scrollToIndex", (uint)Count(output));      // ScrollToEnd
    }

    public void ClearLines() => Clear(Output);
    public int ScrollPosition { set { if (Output is { } output) Host.Set(output, "scrollPosition", value); } }
    public void ScrollTo(int line)
    {
        if (Output is not { } output) return;
        Host.Invoke(output, "scrollToIndex", (uint)line);
        Validate(output);
    }

    public bool HasMembers => Members != null;
    public void ShowMembers(IReadOnlyList<GroupMemberRow> members)
    {
        if (Members is not { } list) return;
        Clear(list);
        Validate(list);
        foreach (var m in members)
            Push(list, Host.Obj(("online", m.Joined ? 1 : 0), ("iconPath", m.Icon), ("characterName", m.Name), ("levelAndJobName", m.LevelAndJob)));
        Host.Set(list, "rowCount", (uint)Math.Min(Count(list), MemberRows));
        Validate(list);
    }
}
