using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What lies under a point of a group chat window.</summary>
public enum GroupPart
{
    None, Panel, Bar, Close, List, Minimize, Config, Invite, Log, ScrollThumb, ScrollTrack, MemberThumb, MemberTrack, Resize,
    Input, Emoticon, Member, Preview, PreviewImage, PreviewFavorite, PreviewPush, PreviewClose,
}

/// <summary>A part of the window and which one of its kind (the member's row).</summary>
public readonly record struct GroupHit(GroupPart Part, int Index = 0)
{
    // the record's own go through the enum's boxing comparer
    public bool Equals(GroupHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 397 ^ Index;
}

/// <summary>What of the window has to be drawn again.</summary>
[Flags]
public enum GroupDirty { None = 0, Frame = 1, Log = 2, Scroll = 4, Buttons = 8, Members = 16, Preview = 32, All = 63 }

/// <summary>
/// A group chat window's state and input, without the engine: what stands where at the window's size, which part is under the mouse
/// and what a press, a drag or the wheel does. The name, the messages and the members come from
/// <see cref="GroupMessengerController"/>; what the player does goes back to it by the names of its callbacks.
/// </summary>
public sealed class GroupChatWindow : IGroupChatView, IDrawnWindow
{
    public const double BaseWidth = 316, MembersWidth = 246, BaseHeight = 493, MinHeight = 300, MaxHeight = 1000;
    public const double RowStep = 47, ThumbLength = 30;

    GroupMemberRow[] members = [];
    ChatEmoticonPicture[] emoticons = [];
    GroupDirty dirty;
    double pressX, pressY, grabH;
    bool barTaken, resizing;
    string pressedLink;
    GroupHit rightPressed;
    int told;

    public GroupChatWindow()
    {
        Log.Changed = () => { Mark(GroupDirty.Log | GroupDirty.Scroll); TellScroll(); };
        Log.Scroll.MinThumb = Log.Scroll.MaxThumb = MemberScroll.MinThumb = MemberScroll.MaxThumb = ThumbLength;
        MemberScroll.Moved = () => Mark(GroupDirty.Members | GroupDirty.Scroll);
        Layout();
    }

    // ---- what the canvas and the host give

    public Action Changed { get; set; }
    public Func<UiHost, AsObject> Opening;
    /// <summary>A callback of the window, by the name the movie calls it with.</summary>
    public Action<string, object[]> Report;
    /// <summary>A click on a link of the log.</summary>
    public Action<string> LinkPressed;
    /// <summary>A right click on a link with Shift held shows the item; true when it did.</summary>
    public Func<string, bool> LinkShown;
    public Action<GroupHit, GroupHit> Hovered;
    public Action WindowDrag, WindowDrop, Front;
    /// <summary>The size, or whether the window is shown, changed: the hit area follows.</summary>
    public Action Resized;
    public Func<bool> Shift;
    /// <summary>A string table key's text.</summary>
    public Func<string, string> Translate;
    /// <summary>Point of the window to point of the stage.</summary>
    public Func<double, double, (double X, double Y)> ToStage;
    public NativeTextField Field { get; private set; }

    void PlaceField() => Field?.Place(FieldRect.X + 2, FieldRect.Y, FieldRect.W - 4, FieldRect.H);

    /// <summary>The window's typed line, once.</summary>
    public void TakeField(NativeTextField field)
    {
        Field = field;
        PlaceField();
        field.Changed += () => Send("eventTextInput");
        field.FocusChanged += on => { Mark(GroupDirty.Buttons); if (on) Send("eventFocusIn"); };
    }

    // ---- what is shown

    public GroupChatHeader Header { get; private set; } = new(100, false, false, "", "");
    public bool Shown => !Header.Minimized;
    public string InviteLabel => Translate?.Invoke("$s_invitegroup_title") ?? "";
    public double Width => BaseWidth + (Header.Members ? MembersWidth : 0);
    public double Height { get; private set; } = BaseHeight;
    public GroupTalkLog Log { get; } = new();
    public ListScroll MemberScroll { get; } = new();
    public IReadOnlyList<GroupMemberRow> Members => members;
    public GroupHit Hover { get; private set; }
    public GroupHit Pressed { get; private set; }
    /// <summary>The emoticon the preview shows.</summary>
    public ChatEmoticonPicture Emoticon => emoticons.Length > 0 ? emoticons[0] : default;
    public bool EmoticonPreviewOpen { get; private set; }
    /// <summary>The button that opens the emoticons, which the client shows with the feature ChatEmoticon on.</summary>
    public bool EmoticonOffered { get; set; } = true;

    // ---- what stands where

    public ChatRect Panel => new(0, 0, Width, Height);
    public ChatRect Paper => new(7, 46, 302, Height - 99);
    public ChatRect NameRect => new(11, 11, 150, 20);
    public ChatRect CountRect => new(164, 11, 60, 20);
    public ChatRect SplitLine => new(2, 40, Width - 4, 2);
    public ChatRect LogRect => new(15, 54, 277, Height - 113);
    public ChatRect ScrollGround => new(290, 47, 18, Height - 101);
    public ChatRect InputRect => new(8, Height - 48, 300, 30);
    public ChatRect FieldRect => new(13, Height - 43, EmoticonOffered ? 266 : 290, 20.8);
    public ChatRect EmoticonRect => new(281, Height - 46, 26, 27);
    public ChatRect ResizeRect => new(Width - 14, Height - 16, 10, 10);
    public ChatRect BarRect => new(0, 0, Width, 42);
    public ChatRect CloseRect => new(283, 8, 26, 27);
    public ChatRect ListButtonRect => new(255, 8, 26, 27);
    public ChatRect MinimizeRect => new(227, 8, 26, 27);
    public ChatRect MemberGround => Header.Members ? new(314, 4, 244, Height - 10) : default;
    public ChatRect ConfigRect => Header.Members ? new(320, 8, 26, 27) : default;
    public ChatRect InviteRect => Header.Members ? new(319, 45, 216, 42) : default;
    public ChatRect MembersRect => Header.Members ? new(318, 88, 222, MemberRowsShown * RowStep) : default;
    public ChatRect MemberScrollGround => Header.Members ? new(540, 42, 18, Height - 61) : default;
    public ChatRect MemberLine => Header.Members ? new(314, Height - 19, 244, 2) : default;
    public int MemberRowsShown => Math.Max(1, (int)((Height - 19 - 88) / RowStep));
    /// <summary>The place of a row in sight, counted from the first one shown.</summary>
    public ChatRect MemberRect(int row) => new(318, 88 + (row - MemberScroll.First) * RowStep, 218, RowStep);
    public int MemberEnd => Math.Min(members.Length, MemberScroll.First + MemberRowsShown);
    public ChatRect PreviewRect => new(166, Height - 138, 142, 91);
    public ChatRect PreviewImage => In(PreviewRect, 44, 18, 55, 55);
    public ChatRect PreviewFavorite => In(PreviewRect, 7, 7, 26, 25);
    public ChatRect PreviewPush => In(PreviewRect, 117, 66, 16, 16);
    public ChatRect PreviewClose => In(PreviewRect, 118, 11, 14, 14);
    static ChatRect In(ChatRect r, double x, double y, double w, double h) => new(r.X + x, r.Y + y, w, h);

    void Layout()
    {
        Log.Scroll.Place(290, 51, 18, 0, Height - 109);
        Log.Room = LogRect.H;
        MemberScroll.Place(540, 46, 18, 0, Height - 69);
        MemberScroll.SetRows(members.Length, MemberRowsShown);
        PlaceField();
    }

    // ---- drawing again

    public bool Dirty => dirty != 0;
    public GroupDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    public void MarkAll() => Mark(GroupDirty.All);

    void Mark(GroupDirty what)
    {
        if ((dirty & what) == what) return;
        bool first = dirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }

    // ---- IGroupChatView: the window

    public AsObject Open(UiHost host) => Opening(host);
    public bool Placed => true;
    public (int Width, int Height) Size => ((int)Width, (int)Height);
    /// <summary>The width comes with the member list; only the height is the player's.</summary>
    public void SetSize(int width, int height) => Resize(height);

    void Resize(double height)
    {
        height = Math.Clamp(height, MinHeight, MaxHeight);
        if (height == Height) return;
        Height = height;
        Layout();
        Mark(GroupDirty.All);
        Resized?.Invoke();
    }

    public void ToFront() => Front?.Invoke();

    public void ShowHeader(in GroupChatHeader header)
    {
        if (header != Header)
        {
            bool form = header.Members != Header.Members || header.Minimized != Header.Minimized;
            Header = header;
            Mark(GroupDirty.All);
            if (form)
            {
                if (header.Minimized) { CloseEmoticonPreview(); EndPress(); }
                Resized?.Invoke();
            }
        }
        // the controller sends the header when a member joins, leaves, comes online or goes offline: the rows follow
        if (header.Members && !header.Minimized) Send("OnBuildScrollingList");
    }

    public void SetProfile(string name, string icon)
    {
        Log.SetIcon(name, icon);
        for (int i = 0; i < members.Length; i++)
            if (members[i].Name == name && members[i].Icon != icon)
            {
                members[i] = members[i] with { Icon = icon };
                Mark(GroupDirty.Members);
            }
    }

    // ---- IGroupChatView: the messages and the members

    public bool HasLog => true;
    public int LineCount => Log.Entries.Count;
    public void AddLine(in GroupChatLine line) => Log.Add(line);
    public void ClearLines() => Log.Clear();
    public int ScrollPosition { set => Log.MoveTo(value); }
    public void ScrollTo(int line) => Log.ScrollToEntry(line - 1);

    void TellScroll()
    {
        if (Log.Lay == null || Log.Scroll.First == told) return;   // no heights yet: the saved position still waits
        told = Log.Scroll.First;
        Send("scrollPosition", told);
    }

    public bool HasMembers => true;

    public void ShowMembers(IReadOnlyList<GroupMemberRow> rows)
    {
        members = [.. rows];
        MemberScroll.SetRows(members.Length, MemberRowsShown);
        Mark(GroupDirty.Members | GroupDirty.Scroll);
    }

    /// <summary>The link of the log under a point of the window, null beside any.</summary>
    public string LinkAt(double x, double y) =>
        HitTest(x, y).Part == GroupPart.Log ? Log.LinkAt(x - LogRect.X, y - LogRect.Y) : null;

    // ---- the typed line

    public bool HasInput => Field != null;
    public bool InputFocused => Field?.Focused == true;
    public void FocusInput(bool on) => Field?.Focus(on);
    public string InputText => Field?.Text ?? "";
    public string InputHtml { get => Field?.Field.htmlText ?? ""; set { if (Field != null) Field.Field.htmlText = value; } }
    public int MaxInput { get => Field?.Field.maxChars ?? 0; set { if (Field != null) Field.Field.maxChars = value; } }
    public void InputChanged() { }
    public void SelectInput(int begin, int end) => Field?.Select(begin, end);

    // ---- the emoticon preview

    public void OpenEmoticonPreview(IReadOnlyList<ChatEmoticonPicture> pictures)
    {
        emoticons = [.. pictures];
        EmoticonPreviewOpen = emoticons.Length > 0;
        Mark(GroupDirty.Preview);
    }

    public void CloseEmoticonPreview()
    {
        if (!EmoticonPreviewOpen) return;
        EmoticonPreviewOpen = false;
        Mark(GroupDirty.Preview);
    }

    public void PushEmoticon()
    {
        if (!EmoticonPreviewOpen) return;
        CloseEmoticonPreview();
        Send("eventChatEmoticonPush", Emoticon.Id);
    }

    void Favorite()
    {
        var e = emoticons[0] = emoticons[0] with { Favorite = !emoticons[0].Favorite };
        Mark(GroupDirty.Preview);
        Send("eventChatEmoticonFavorite", e.Id, e.Favorite);
    }

    // ---- the mouse

    public GroupHit HitTest(double x, double y)
    {
        if (!Shown || !Panel.Has(x, y)) return default;
        if (EmoticonPreviewOpen && PreviewRect.Has(x, y))
            return new(PreviewClose.Has(x, y) ? GroupPart.PreviewClose : PreviewPush.Has(x, y) ? GroupPart.PreviewPush
                : PreviewFavorite.Has(x, y) ? GroupPart.PreviewFavorite : PreviewImage.Has(x, y) ? GroupPart.PreviewImage : GroupPart.Preview);
        if (CloseRect.Has(x, y)) return new(GroupPart.Close);
        if (ListButtonRect.Has(x, y)) return new(GroupPart.List);
        if (MinimizeRect.Has(x, y)) return new(GroupPart.Minimize);
        if (ConfigRect.Has(x, y)) return new(GroupPart.Config);
        if (BarRect.Has(x, y)) return new(GroupPart.Bar);
        if (ResizeRect.Has(x, y)) return new(GroupPart.Resize);
        if (InviteRect.Has(x, y)) return new(GroupPart.Invite);
        if (Log.Scroll.Last > 0 && Log.Scroll.PartAt(x, y) is var s and not ScrollPart.None)
            return new(s == ScrollPart.Thumb ? GroupPart.ScrollThumb : GroupPart.ScrollTrack);
        if (Header.Members)
        {
            if (MemberScroll.Last > 0 && MemberScroll.PartAt(x, y) is var m and not ScrollPart.None)
                return new(m == ScrollPart.Thumb ? GroupPart.MemberThumb : GroupPart.MemberTrack);
            for (int i = MemberScroll.First; i < MemberEnd; i++) if (MemberRect(i).Has(x, y)) return new(GroupPart.Member, i);
        }
        if (EmoticonOffered && EmoticonRect.Has(x, y)) return new(GroupPart.Emoticon);
        if (InputRect.Has(x, y)) return new(GroupPart.Input);
        return LogRect.Has(x, y) ? new(GroupPart.Log) : new(GroupPart.Panel);
    }

    public bool Pressing => Pressed.Part != GroupPart.None || barTaken || resizing || Field?.Dragging == true;
    public bool Counting => false;
    public void Advance(double dt) { }
    /// <summary>The host's clock runs again.</summary>
    public void Wake() => Changed?.Invoke();

    static GroupDirty LayerOf(GroupPart p) => p switch
    {
        GroupPart.Close or GroupPart.List or GroupPart.Minimize or GroupPart.Config or GroupPart.Invite or GroupPart.Input
            or GroupPart.Resize or GroupPart.Emoticon => GroupDirty.Buttons,
        GroupPart.ScrollThumb or GroupPart.MemberThumb => GroupDirty.Scroll,
        >= GroupPart.Preview and <= GroupPart.PreviewClose => GroupDirty.Preview,
        _ => 0,
    };

    void SetHover(GroupHit h)
    {
        if (h == Hover) return;
        var old = Hover;
        Hover = h;
        Mark(LayerOf(old.Part) | LayerOf(h.Part));
        Hovered?.Invoke(old, h);
    }

    void SetPressed(GroupHit h)
    {
        if (h == Pressed) return;
        Mark(LayerOf(Pressed.Part) | LayerOf(h.Part));
        Pressed = h;
    }

    /// <summary>A button's look: 0 up, 1 over, 2 down.</summary>
    public int StateOf(GroupPart part, int index = 0) =>
        Hover != new GroupHit(part, index) ? 0 : Pressed == Hover ? 2 : 1;

    public void MouseMove(double x, double y)
    {
        if (resizing) { Resize(grabH + y - pressY); return; }
        if (Field?.Dragging == true) { Field.Drag(x - FieldRect.X - 2); return; }
        if (Log.Scroll.Dragging) { Log.Scroll.Drag(y); return; }
        if (MemberScroll.Dragging) { MemberScroll.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    public void MouseGone()
    {
        SetHover(default);
        EndPress();
    }

    void EndPress()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        (resizing, pressedLink) = (false, null);
        Log.Scroll.Release();
        MemberScroll.Release();
        Field?.Release();
        SetPressed(default);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (GroupPart.None, "no part"), (GroupPart.Panel, "the window's picture"), (GroupPart.Bar, "the title bar"), (GroupPart.Log, "a text"),
        (GroupPart.ScrollThumb, "a slider"), (GroupPart.ScrollTrack, "a slider"), (GroupPart.MemberThumb, "a slider"), (GroupPart.MemberTrack, "a slider"),
        (GroupPart.Resize, "a handle"), (GroupPart.Input, "a text field"), (GroupPart.Member, "a text"), (GroupPart.Preview, "the window's picture"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => PartSounds[(int)HitTest(x, y).Part];

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(Hover);
        switch (Hover.Part)
        {
            case GroupPart.Bar: barTaken = true; WindowDrag?.Invoke(); break;
            case GroupPart.Resize: (resizing, grabH) = (true, Height); break;
            case GroupPart.ScrollThumb: Log.Scroll.Press(ScrollPart.Thumb, y); break;
            case GroupPart.ScrollTrack: Log.Scroll.Press(ScrollPart.Track, y); break;
            case GroupPart.MemberThumb: MemberScroll.Press(ScrollPart.Thumb, y); break;
            case GroupPart.MemberTrack: MemberScroll.Press(ScrollPart.Track, y); break;
            case GroupPart.Log: pressedLink = LinkAt(x, y); break;
            case GroupPart.Input:
                Field?.Focus(true);
                Field?.Press(x - FieldRect.X - 2, Shift?.Invoke() == true, (uint)Environment.TickCount);
                break;
        }
    }

    public void PressedOutside() => EndPress();

    public void MouseUp(double x, double y, bool shift = false)
    {
        var (from, link) = (Pressed, pressedLink);
        EndPress();
        MouseMove(x, y);
        if (from.Part == GroupPart.None || Hover != from) return;
        switch (from.Part)
        {
            case GroupPart.Close: Send("OnLeaveGroupMessenger"); break;
            case GroupPart.Minimize: Send("OnHideDialog"); break;
            case GroupPart.List:
                Send(Header.Members ? "OnHideUserList" : "OnShowUserList");
                break;
            case GroupPart.Config: Send("OnShowConfigDialog"); break;
            case GroupPart.Invite: Send("OnShowInviteDialog"); break;
            case GroupPart.Emoticon: Send("eventChatEmoticonOpen"); break;
            case GroupPart.PreviewClose: CloseEmoticonPreview(); break;
            case GroupPart.PreviewPush or GroupPart.PreviewImage: PushEmoticon(); break;
            case GroupPart.PreviewFavorite: Favorite(); break;
            case GroupPart.Member: Send("eventFocusIn"); break;
            case GroupPart.Log:
                Send("eventFocusIn");
                if (link != null && LinkAt(x, y) == link) LinkPressed?.Invoke(link);
                break;
        }
    }

    public void RightDown(double x, double y) { MouseMove(x, y); rightPressed = Hover; }

    public void RightUp(double x, double y)
    {
        var from = rightPressed;
        rightPressed = default;
        MouseMove(x, y);
        if (from.Part == GroupPart.None || Hover != from) return;
        if (from.Part == GroupPart.Member && from.Index < members.Length)
        {
            var (sx, sy) = ToStage(x, y);
            Send("OnPopupMenu", members[from.Index].Name, sx, sy);
        }
        else if (from.Part == GroupPart.Log && LinkAt(x, y) is { } link) LinkShown?.Invoke(link);
    }

    public bool Wheel(double x, double y, int notches)
    {
        if (!Shown || !Panel.Has(x, y)) return false;
        if (Header.Members && x >= MemberGround.X) MemberScroll.Wheel(notches);
        else if (LogRect.Has(x, y) || ScrollGround.Has(x, y)) Log.Scroll.Wheel(notches);
        else return false;
        return true;
    }

    void Send(string name, params object[] args) => Report?.Invoke(name, args);
}
