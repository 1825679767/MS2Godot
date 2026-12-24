using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// One controller's part of the phone chat (<see cref="PhoneChat"/>): a chat window's tabs or a group chat. All pages are drawn
/// in the one window, so a page has no place and no size of its own; its log and its text field stay while another page is shown.
/// </summary>
public abstract class PhoneChatPage : ITalkView
{
    protected readonly PhoneChat Chat;
    ChatEmoticonPicture[] emoticons = [];

    protected PhoneChatPage(PhoneChat chat)
    {
        Chat = chat;
        Log.Changed = () => { if (Shown) Chat.Mark(PhoneChatDirty.Log); };
    }

    /// <summary>A callback of the page's controller, by the name its movie calls it with.</summary>
    public Action<string, object[]> Report;
    public Func<UiHost, AsObject> Opening;
    /// <summary>The page's controller, which a link in its lines goes to.</summary>
    public UiController Side;
    public NativeTextField Field { get; private set; }
    public ChatLog Log { get; } = new() { ByPixel = true, FromBottom = true };
    /// <summary>The page the open window shows.</summary>
    public bool Shown => Chat.IsOpen && Chat.Shown == this;

    public void Send(string name, params object[] args) => Report?.Invoke(name, args);

    public void TakeField(NativeTextField field)
    {
        Field = field;
        PlaceField();
        field.Changed += () => Send("eventTextInput");
        field.FocusChanged += on => { Chat.Mark(PhoneChatDirty.Input); Send(on ? "eventFocusIn" : "eventFocusOut"); };
    }

    /// <summary>The typed line stands where the chat draws it: an input method's window opens beside it.</summary>
    internal void PlaceField()
    {
        var r = Chat.TextRect;
        Field?.Place(r.X, r.Y, r.W, r.H);
    }

    // ---- ITalkView

    public AsObject Open(UiHost host) => Opening(host);
    /// <summary>The window's place comes from the screen: none is read or written for a page.</summary>
    public bool Placed => false;
    public void SetSize(int width, int height) { }
    public void ToFront() => Chat.OpenOn(this);
    public bool HasInput => Field != null;
    public bool InputFocused => Field?.Focused == true;

    /// <summary>Typing starts: the window opens on this page. That is how a whisper from a name's menu and the Return key open it.</summary>
    public void FocusInput(bool on)
    {
        if (on) Chat.OpenOn(this);
        Field?.Focus(on);
    }

    public string InputText => Field?.Text ?? "";
    public string InputHtml { get => Field?.Field.htmlText ?? ""; set => Field?.SetHtml(value); }
    public int MaxInput { get => Field?.Field.maxChars ?? 0; set { if (Field != null) Field.Field.maxChars = value; } }
    public void InputChanged() { }
    public void SelectInput(int begin, int end) => Field?.Select(begin, end);

    // ---- the emoticon on trial

    public bool EmoticonPreviewOpen { get; private set; }
    public ChatEmoticonPicture Emoticon => emoticons.Length > 0 ? emoticons[0] : default;

    public void OpenEmoticonPreview(IReadOnlyList<ChatEmoticonPicture> pictures)
    {
        emoticons = [.. pictures];
        EmoticonPreviewOpen = emoticons.Length > 0;
        Chat.Mark(PhoneChatDirty.Preview);
    }

    public void CloseEmoticonPreview()
    {
        if (!EmoticonPreviewOpen) return;
        EmoticonPreviewOpen = false;
        Chat.Mark(PhoneChatDirty.Preview);
    }

    public void PushEmoticon()
    {
        if (!EmoticonPreviewOpen) return;
        CloseEmoticonPreview();
        Send("eventChatEmoticonPush", Emoticon.Id);
    }

    public void ToggleFavorite()
    {
        if (!EmoticonPreviewOpen) return;
        var e = emoticons[0] = emoticons[0] with { Favorite = !emoticons[0].Favorite };
        Chat.Mark(PhoneChatDirty.Preview);
        Send("eventChatEmoticonFavorite", e.Id, e.Favorite);
    }

    // ---- what the window asks of a page

    public abstract int TabCount { get; }
    /// <summary>A tab's name as it is drawn.</summary>
    public abstract string ShownLabel(int tab);
    /// <summary>Something new waits in the tab.</summary>
    public abstract bool Marked(int tab);
    internal abstract void MarkScripted(int tab, bool on);
    public abstract int ChosenTab { get; }
    public abstract void Choose(int tab);
}

/// <summary>A chat window's tabs in the phone chat (<see cref="MessengerController"/>).</summary>
public sealed class PhoneTalkPage(PhoneChat chat) : PhoneChatPage(chat), IChatView
{
    string[] tabs = [];
    bool[] closes = [];
    bool[] blinks = [];
    ChatTargetRow[] targets = [];
    int selectedTab, selectedTarget;

    public void SetMouseActive(bool active) { }
    public void EnableTopMost() { }

    // ---- the tabs

    public bool HasTabs => true;
    public override int TabCount => tabs.Length;
    public string TabLabel(int index) => index >= 0 && index < tabs.Length ? tabs[index] : "";
    public override string ShownLabel(int tab) => TabLabel(tab) is var label && label.StartsWith('$') ? Chat.Localized(label) : label;
    public override bool Marked(int tab) => tab >= 0 && tab < blinks.Length && blinks[tab];
    internal override void MarkScripted(int tab, bool on) => blinks[tab] = on;
    public override int ChosenTab => selectedTab;
    /// <summary>The player may delete the tab.</summary>
    public bool Closes(int tab) => tab >= 0 && tab < closes.Length && closes[tab];

    public void AddTab(string label, bool close, bool detach)
    {
        (tabs, blinks, closes) = ([.. tabs, label], [.. blinks, false], [.. closes, close]);
        Chat.TabsMoved();
    }

    public void RemoveTab(int index)
    {
        if (index < 0 || index >= tabs.Length) return;
        (tabs, blinks, closes) = (Without(tabs, index), Without(blinks, index), Without(closes, index));
        bool chosen = index == selectedTab;
        if (tabs.Length > 0 && (index < selectedTab || selectedTab == tabs.Length)) selectedTab = Math.Max(0, selectedTab - 1);
        if (chosen && tabs.Length > 0) blinks[selectedTab] = false;     // the tab in its place is the one in sight now
        Chat.CloseList();
        Chat.TabsMoved();
    }

    static T[] Without<T>(T[] all, int index) => [.. all[..index], .. all[(index + 1)..]];

    public void RenameTab(int index, string label)
    {
        if (index < 0 || index >= tabs.Length) return;
        tabs[index] = label;
        Chat.TabsMoved();
    }

    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (value == selectedTab || value < 0 || value >= tabs.Length) return;
            selectedTab = value;
            blinks[value] = false;
            Chat.TabsMoved();
            Send("eventChangeTab", tabs[value]);
        }
    }

    public override void Choose(int tab)
    {
        if (tab >= 0 && tab < blinks.Length && blinks[tab]) { blinks[tab] = false; Chat.Mark(PhoneChatDirty.Tabs); }
        SelectedTab = tab;
    }

    public void FocusTabs() => Field?.Focus(false);
    public void TabsChanged() { }
    /// <summary>One more tab may be made.</summary>
    public bool Additive { get; private set; }
    public void SetAdditive(bool on) => Additive = on;

    public void MarkWhisper(IReadOnlyList<string> names)
    {
        for (int i = 0; i < tabs.Length; i++)
            foreach (string name in names)
                if (tabs[i] == name && !(i == selectedTab && Shown) && !blinks[i]) { blinks[i] = true; Chat.Mark(PhoneChatDirty.Tabs); }
    }

    // ---- the log

    public bool HasLog => true;
    /// <summary>The ground's strength as the player set it for the chosen tab, 0 to 1.</summary>
    public double Alpha { get; private set; } = 0.5;
    public void SetBackgroundAlpha(uint alpha) { Alpha = Math.Min(alpha, 100) / 100.0; Chat.Mark(PhoneChatDirty.Frame); }
    /// <summary>The lines come at the text size of a phone, not at the one of the options, which is meant for a monitor.</summary>
    public void ShowLines(IReadOnlyList<ChatViewLine> lines, uint size, bool clear) => Log.Set(lines, Chat.TextSize, clear);
    public void ScrollToEnd() => Log.ScrollToEnd();
    public string LineAt(double stageX, double stageY) =>
        Shown && Chat.LogRect.Has(stageX, stageY) ? Log.ParagraphAt(stageY - Chat.LogRect.Y) : null;
    public Action<double, double, string> LogRightClicked { get; set; }

    // ---- the targets

    public bool HasTargets => true;
    public int TargetCount => targets.Length;
    public ref readonly ChatTargetRow Target(int index) => ref targets[index];
    public ChatTargetRow Chosen => selectedTarget >= 0 && selectedTarget < targets.Length ? targets[selectedTarget] : default;

    public void SetTargets(IReadOnlyList<ChatTargetRow> rows, Func<int> selected)
    {
        targets = [.. rows];
        selectedTarget = selected();
        Chat.Mark(PhoneChatDirty.Input | PhoneChatDirty.List);
    }

    public int SelectedTarget
    {
        get => selectedTarget;
        set { if (value != selectedTarget) { selectedTarget = value; Chat.Mark(PhoneChatDirty.Input | PhoneChatDirty.List); } }
    }

    public void ChooseTarget(int index)
    {
        if (index < 0 || index >= targets.Length || index == selectedTarget) return;
        SelectedTarget = index;
        Send("eventChangeTalkTarget");
    }

    public uint TargetMenuRows => (uint)targets.Length;
    public void SetTargetTooltip(string text) { }       // a finger does not hover
    public bool SuperEffect { get; private set; }
    public void SetSuperEffect(bool on) { if (SuperEffect != on) { SuperEffect = on; Chat.Mark(PhoneChatDirty.Input); } }
}

/// <summary>A group chat as a tab of the phone chat (<see cref="GroupMessengerController"/>).</summary>
public sealed class PhoneGroupPage(PhoneChat chat) : PhoneChatPage(chat), IGroupChatView
{
    /// <summary>The colour of a line that tells of a member who came or left, the one of the chat's system lines.</summary>
    public const string NotifyColor = "#fff799";
    /// <summary>The link of a member's name in the log: "member," and the name.</summary>
    public const string NameLink = "member,";

    GroupMemberRow[] members = [];
    readonly ChatViewLine[] one = new ChatViewLine[1];
    int scrolledTo = -1;

    /// <summary>Lines that came while the page was not shown.</summary>
    public Func<int> CountUnread;
    public int Unread { get; private set; }
    public GroupChatHeader Header { get; private set; }
    public bool HasHeader { get; private set; }
    public int MemberCount => members.Length;
    public ref readonly GroupMemberRow Member(int index) => ref members[index];

    public override int TabCount => 1;
    public override string ShownLabel(int tab) => Header.Name ?? "";
    public override bool Marked(int tab) => Unread > 0;
    internal override void MarkScripted(int tab, bool on) => Unread = on ? 3 : 0;
    public override int ChosenTab => 0;
    public override void Choose(int tab) { }

    /// <summary>0 by 0: no size is saved for the page.</summary>
    public (int Width, int Height) Size => (0, 0);

    public void ShowHeader(in GroupChatHeader header)
    {
        (Header, HasHeader) = (header, true);
        Chat.TabsMoved();
        Chat.Mark(PhoneChatDirty.Input | PhoneChatDirty.Frame);
        Chat.HeaderCame(this);
    }

    public void SetProfile(string name, string icon) { }

    public bool HasLog => true;
    public int LineCount => Log.Count;

    public void AddLine(in GroupChatLine line)
    {
        LastLine = LineHtml(line);
        one[0] = new ChatViewLine(LastLine, 0);
        Log.Set(one, Chat.TextSize, clear: false);
        Chat.SettleLater();
    }

    /// <summary>The newest line, null before the first.</summary>
    public string LastLine { get; private set; }

    /// <summary>A line of the group as the chat writes one: the name in brackets, then the text.</summary>
    public static string LineHtml(in GroupChatLine line)
    {
        if (line.Frame == "notify") return $"<font color='{NotifyColor}'>{line.Text}</font>";
        string name = PlayerText.Escape(line.Name);
        if (name.Length == 0) return line.Text;
        return line.Frame == "me" ? $"[{name}]: {line.Text}" : $"<a href='event:{NameLink}{PlayerText.Attribute(line.Name)}'>[{name}]</a>: {line.Text}";
    }

    public void ClearLines() => Log.Set([], Chat.TextSize, clear: true);
    /// <summary>The saved place in the log means the rows of the window on a monitor; the page starts at its unread lines.</summary>
    public int ScrollPosition { set { } }
    public void ScrollTo(int line) => Log.ScrollToEntry(line - 1);

    public bool HasMembers => true;
    public void ShowMembers(IReadOnlyList<GroupMemberRow> rows) { members = [.. rows]; Chat.Mark(PhoneChatDirty.List); }

    /// <summary>Reads the count of lines that wait. Called when a line has come and when the page was shown.</summary>
    internal bool ReadUnread()
    {
        int now = CountUnread?.Invoke() ?? 0;
        if (now == Unread) return false;
        Unread = now;
        return true;
    }

    /// <summary>Tells the controller which line is on top, when that changed.</summary>
    internal void TellScroll()
    {
        if (!Shown || Log.FirstEntry == scrolledTo) return;
        scrolledTo = Log.FirstEntry;
        Send("scrollPosition", scrolledTo);
    }
}
