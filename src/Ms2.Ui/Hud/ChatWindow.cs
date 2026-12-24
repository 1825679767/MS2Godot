using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What lies under a point of a chat window.</summary>
public enum ChatPart
{
    None, Panel, Additive, Tab, Bar, Log, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack, Resize,
    Subject, Input, Emotion, Emoticon, Preview, PreviewImage, PreviewFavorite, PreviewPush, PreviewClose, TargetRow, MenuRow,
}

/// <summary>A part of the window and which one of its kind (the tab, the row).</summary>
public readonly record struct ChatHit(ChatPart Part, int Index = 0)
{
    // the record's own go through the enum's boxing comparer
    public bool Equals(ChatHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 397 ^ Index;
}

/// <summary>What of the window has to be drawn again.</summary>
[Flags]
public enum ChatDirty { None = 0, Frame = 1, Tabs = 2, Log = 4, Scroll = 8, Buttons = 16, Targets = 32, Menu = 64, Preview = 128, Alpha = 256, Effect = 512, All = 1023 }

/// <summary>A rectangle of the window, in its own units.</summary>
public readonly record struct ChatRect(double X, double Y, double W, double H)
{
    public bool Has(double x, double y) => x >= X && x < X + W && y >= Y && y < Y + H;
    public double Right => X + W;
    public double Bottom => Y + H;
}

/// <summary>
/// A chat window's state and input, without the engine: what stands where at the window's size, which part is under the mouse and
/// what a press, a drag or the wheel does. The tabs, the filters, the target and every line come from
/// <see cref="MessengerController"/>; what the player does goes back to it by the names of its callbacks
/// (<see cref="MessengerController.OnCallback"/>).
/// </summary>
public sealed class ChatWindow : IChatView, IDrawnWindow
{
    public const double BaseWidth = 350, BaseHeight = 270;
    public const double MinWidth = 350, MinHeight = 120;
    public const double TabHeight = 24, TabWidth = 62, TabGap = 1, SubjectWidth = 134.6, SubjectHeight = 22;
    public const double RowHeight = 26, MenuRowHeight = 30, MenuWidth = 117;
    public const double ScrollArrow = 22;
    /// <summary>The thumb keeps one length however long the log is.</summary>
    public const double ThumbLength = 20;
    public const int MaxRows = 8, MenuRows = 2;
    const double DragStart = 4;

    string[] tabs = [];
    bool[] blinks = [];
    ChatTargetRow[] targets = [];
    ChatEmoticonPicture[] emoticons = [];
    int selectedTab, selectedTarget;
    ChatDirty dirty;
    double mouseX, mouseY, pressX, pressY, grabW;
    bool barTaken, tabTaken, resizing;
    string pressedLink;
    ChatHit rightPressed;

    public ChatWindow()
    {
        Log.Changed = () => Mark(ChatDirty.Log | ChatDirty.Scroll);
        Log.BarChanged = () => Mark(ChatDirty.Scroll);
        Log.Scroll.MinThumb = Log.Scroll.MaxThumb = ThumbLength;
        Layout();
    }

    // ---- what the canvas and the host give

    public Action Changed { get; set; }
    public Func<UiHost, AsObject> Opening;
    /// <summary>A callback of the window, by the name the movie calls it with.</summary>
    public Action<string, object[]> Report;
    /// <summary>A click on a link of the log: the link and whether Shift is held.</summary>
    public Action<string, bool> LinkPressed;
    /// <summary>A right click on a link with Shift held shows the item; true when it did.</summary>
    public Func<string, bool> LinkShown;
    public Action<ChatHit, ChatHit> Hovered;
    public Action WindowDrag, WindowDrop, Front;
    /// <summary>The size or the part that hangs outside the window (<see cref="Popup"/>) changed: the hit areas follow.</summary>
    public Action Resized;
    /// <summary>The handle made the window this much higher (lower when negative): its lower edge stays where it is.</summary>
    public Action<double> Raised;
    public Action<bool> MouseActive;
    /// <summary>The text behind a string key; a tab is saved under its key, so its name follows the language.</summary>
    public Func<string, string> Translate;
    /// <summary>A tab let go beside the bar at this point of the window: true when another chat window took it.</summary>
    public Func<string, double, double, bool> TabDropped;
    /// <summary>Whether Shift is held (a press in the input field then selects up to the pressed place).</summary>
    public Func<bool> Shift;
    /// <summary>Point of the stage to point of the window.</summary>
    public Func<double, double, (double X, double Y)> FromStage;
    /// <summary>Point of the window to point of the stage.</summary>
    public Func<double, double, (double X, double Y)> ToStage;
    /// <summary>The line the player types; made with the window.</summary>
    public NativeTextField Field { get; private set; }

    void PlaceField() => Field?.Place(FieldRect.X + 2, FieldRect.Y, FieldRect.W - 4, FieldRect.H);

    /// <summary>The window's typed line, once.</summary>
    public void TakeField(NativeTextField field)
    {
        Field = field;
        PlaceField();
        field.Changed += () => Send("eventTextInput");
        field.FocusChanged += on => { Mark(ChatDirty.Buttons); Send(on ? "eventFocusIn" : "eventFocusOut"); };
    }

    // ---- what is shown

    public double Width { get; private set; } = BaseWidth;
    public double Height { get; private set; } = BaseHeight;
    public ChatLog Log { get; } = new();
    /// <summary>The background behind the lines, 0 to 1.</summary>
    public double Alpha { get; private set; } = .5;
    public ChatHit Hover { get; private set; }
    public ChatHit Pressed { get; private set; }
    public bool Additive { get; private set; }
    public bool TargetsOpen { get; private set; }
    /// <summary>The tab whose menu is open, -1 for none.</summary>
    public int MenuTab { get; private set; } = -1;
    public bool SuperEffect { get; private set; }
    public string TargetTooltip { get; private set; }
    /// <summary>A tab follows the mouse out of the bar: the outline of the window it becomes is shown there.</summary>
    public bool TabOut { get; private set; }
    public (double X, double Y) TabOutAt => (mouseX, mouseY);
    /// <summary>The emoticon the preview shows.</summary>
    public ChatEmoticonPicture Emoticon => emoticons.Length > 0 ? emoticons[0] : default;
    public bool EmoticonPreviewOpen { get; private set; }
    /// <summary>The button that opens the emoticons, which the client shows with the feature ChatEmoticon on.</summary>
    public bool EmoticonOffered { get; set; } = true;
    public bool Blinks(int tab) => blinks[tab];
    public int TargetCount => targets.Length;
    public ref readonly ChatTargetRow Target(int i) => ref targets[i];
    /// <summary>The row that is chosen, null without one.</summary>
    public ChatTargetRow? Chosen => selectedTarget >= 0 && selectedTarget < targets.Length ? targets[selectedTarget] : null;

    // ---- what stands where

    // the window's drawn edge lies one unit inside its own corner

    public ChatRect Panel => new(3, 25, Width - 3.8, Height - 58);
    /// <summary>The lines' field, with the gutter of 2 round its text.</summary>
    public ChatRect LogRect => new(33.8, 29, Width - 47.2, Height - 65);
    public ChatRect ScrollRect => new(6, 28, ScrollArrow, Height - 64);
    public ChatRect ResizeRect => new(Width - 17, 26, 15, 15);
    public ChatRect InputRect => new(1, Height - 32, Width, 33);
    public ChatRect FieldRect => new(149, Height - 26, Width - 205, 20);
    public ChatRect SubjectRect => new(6, Height - 28, SubjectWidth, SubjectHeight);
    public ChatRect SubjectText => new(29.8, Height - 26.8, 110.9, 20);
    public ChatRect EffectRect => new(40, Height - 28, 109, 22);
    public ChatRect EmotionRect => new(Width - 27, Height - 29, 24, 24);
    public ChatRect EmoticonRect => new(Width - 51.6, Height - 28.7, 24, 24);
    public ChatRect AdditiveRect => new(6, 1, 22, TabHeight);
    /// <summary>The bar the tabs stand on; beside them it moves the window.</summary>
    public ChatRect BarRect => new(29, 1, Width - 34, TabHeight);
    /// <summary>A tab's place; no width while the bar has no room for it. All tabs are equally wide.</summary>
    public ChatRect TabRect(int i) => new(BarRect.X + (i - FirstTab) * (TabWidth + TabGap), BarRect.Y, i >= FirstTab && i < FirstTab + TabsShown ? TabWidth : 0, TabHeight);
    public ChatRect PreviewRect => new(Width - 142.3, Height - 119, 142, 91);
    public ChatRect PreviewImage => In(PreviewRect, 44, 18, 55, 55);
    public ChatRect PreviewFavorite => In(PreviewRect, 7, 7, 26, 25);
    public ChatRect PreviewPush => In(PreviewRect, 117, 66, 16, 16);
    public ChatRect PreviewClose => In(PreviewRect, 118, 11, 14, 14);
    static ChatRect In(ChatRect r, double x, double y, double w, double h) => new(r.X + x, r.Y + y, w, h);

    public int ShownTargets => Math.Min(targets.Length, MaxRows);
    /// <summary>The target list, which opens upward from its button.</summary>
    public ChatRect ListRect => new(0, SubjectRect.Y - ShownTargets * RowHeight - ListFrame, TargetWidth + ListEdge * 2, ShownTargets * RowHeight + ListFrame);
    const double ListEdge = 5, ListFrame = 12, TargetWidth = 136;
    public ChatRect TargetRect(int i) => new(ListRect.X + ListEdge, ListRect.Y + ListEdge + i * RowHeight, TargetWidth, RowHeight);
    public ChatRect MenuRect => MenuTab < 0 ? default : new(menuX, menuY - MenuRows * MenuRowHeight - 7, MenuWidth, MenuRows * MenuRowHeight + MenuEdge * 2 + 2);
    public ChatRect MenuRowRect(int i) => new(MenuRect.X + MenuEdge, MenuRect.Y + MenuEdge + i * MenuRowHeight, MenuWidth - MenuEdge * 2, MenuRowHeight);
    const double MenuEdge = 4;
    double menuX, menuY;

    /// <summary>What of an open list can lie beside the window, empty while none is open.</summary>
    public ChatRect Popup => TargetsOpen ? ListRect : MenuRect;

    void Layout()
    {
        Log.Room = LogRect.H - 4;
        Log.Scroll.Place(ScrollRect.X, ScrollRect.Y, ScrollRect.W, ScrollArrow + 1, Math.Max(0, ScrollRect.H - 2 * (ScrollArrow + 1)));    // the slider stops a unit before the arrows
        PlaceField();
    }

    /// <summary>How many tabs the bar has room for.</summary>
    public int TabsShown => Math.Max(1, (int)((BarRect.W + TabGap) / (TabWidth + TabGap)));

    /// <summary>The first tab the bar shows: with more tabs than it has room for it moves on so far that the selected one is seen.</summary>
    public int FirstTab => Math.Clamp(selectedTab - TabsShown + 1, 0, Math.Max(0, tabs.Length - TabsShown));

    // ---- drawing again

    public bool Dirty => dirty != 0;
    public ChatDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    public void MarkAll() => Mark(ChatDirty.All);

    void Mark(ChatDirty what)
    {
        if ((dirty & what) == what) return;
        bool first = dirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }

    // ---- IChatView: the window

    public AsObject Open(UiHost host) => Opening(host);
    public bool Placed => true;

    public void SetSize(int width, int height) => Resize(width, height);

    void Resize(double width, double height)
    {
        (width, height) = (Math.Max(MinWidth, width), Math.Max(MinHeight, height));
        if (width == Width && height == Height) return;
        bool wider = width != Width;
        (Width, Height) = (width, height);
        Layout();
        if (wider) Log.Again();
        Mark(ChatDirty.All);
        Resized?.Invoke();
    }

    public void SetMouseActive(bool active) => MouseActive?.Invoke(active);
    public void EnableTopMost() { }     // the host brings a pressed window before the others by itself
    public void ToFront() => Front?.Invoke();

    // ---- IChatView: the tabs

    public bool HasTabs => true;
    public int TabCount => tabs.Length;
    /// <summary>A tab's name as it is drawn.</summary>
    public string ShownLabel(int index) => TabLabel(index) is var label && label.StartsWith('$') ? Translate?.Invoke(label) ?? label : label;
    public string TabLabel(int index) => index >= 0 && index < tabs.Length ? tabs[index] : "";

    public void AddTab(string label, bool close, bool detach)
    {
        (tabs, blinks) = ([.. tabs, label], [.. blinks, false]);
        Mark(ChatDirty.Tabs);
    }

    public void RemoveTab(int index)
    {
        if (index < 0 || index >= tabs.Length) return;
        (tabs, blinks) = ([.. tabs[..index], .. tabs[(index + 1)..]], [.. blinks[..index], .. blinks[(index + 1)..]]);
        CloseMenu();
        Mark(ChatDirty.Tabs);
        if (tabs.Length == 0) return;
        bool chosen = index == selectedTab;
        if (index < selectedTab || selectedTab == tabs.Length) selectedTab = Math.Max(0, selectedTab - 1);
        if (chosen) blinks[selectedTab] = false;     // the tab in its place is the one in sight now
    }

    public void RenameTab(int index, string label)
    {
        if (index < 0 || index >= tabs.Length) return;
        tabs[index] = label;
        Mark(ChatDirty.Tabs);
    }

    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (value == selectedTab || value < 0 || value >= tabs.Length) return;
            selectedTab = value;
            blinks[value] = false;
            Mark(ChatDirty.Tabs);
            Send("eventChangeTab", tabs[value]);
        }
    }

    public void FocusTabs() => Field?.Focus(false);
    public void TabsChanged() { }
    public void SetAdditive(bool on) { if (Additive != on) { Additive = on; Mark(ChatDirty.Tabs); } }

    // ---- IChatView: the log

    public bool HasLog => true;
    public void SetBackgroundAlpha(uint alpha) { Alpha = Math.Min(100, alpha) / 100.0; Mark(ChatDirty.Alpha); }
    public void ShowLines(IReadOnlyList<ChatViewLine> lines, uint size, bool clear) => Log.Set(lines, size, clear);
    public void ScrollToEnd() => Log.ScrollToEnd();

    public string LineAt(double stageX, double stageY)
    {
        var (x, y) = FromStage(stageX, stageY);
        return LogRect.Has(x, y) ? Log.ParagraphAt(y - LogRect.Y - 2) : null;
    }

    public Action<double, double, string> LogRightClicked { get; set; }

    /// <summary>The link of the log under a point of the window, null beside any.</summary>
    public string LinkAt(double x, double y)
    {
        if (HitTest(x, y).Part != ChatPart.Log) return null;
        string link = Log.LinkAt(x - LogRect.X - 2, y - LogRect.Y - 2);
        return link != null && link.StartsWith("event:", StringComparison.Ordinal) ? link["event:".Length..] : link;
    }

    // ---- IChatView: the typed line

    public bool HasInput => Field != null;
    public bool InputFocused => Field?.Focused == true;
    public void FocusInput(bool on) => Field?.Focus(on);
    public string InputText => Field?.Text ?? "";
    public string InputHtml { get => Field?.Field.htmlText ?? ""; set => Field?.SetHtml(value); }
    public int MaxInput { get => Field?.Field.maxChars ?? 0; set { if (Field != null) Field.Field.maxChars = value; } }
    public void InputChanged() { }
    public void SelectInput(int begin, int end) => Field?.Select(begin, end);

    // ---- IChatView: the target list

    public bool HasTargets => true;

    public void SetTargets(IReadOnlyList<ChatTargetRow> rows, Func<int> selected)
    {
        targets = [.. rows];
        selectedTarget = selected();
        Mark(ChatDirty.Targets);
        if (TargetsOpen) Resized?.Invoke();
    }

    public int SelectedTarget
    {
        get => selectedTarget;
        set { if (value != selectedTarget) { selectedTarget = value; Mark(ChatDirty.Targets); } }
    }
    public uint TargetMenuRows => (uint)ShownTargets;
    public void SetTargetTooltip(string text) => TargetTooltip = text;
    public void SetSuperEffect(bool on) { if (SuperEffect != on) { SuperEffect = on; Mark(ChatDirty.Effect); } }

    // ---- IChatView: the rest

    public void MarkWhisper(IReadOnlyList<string> names)
    {
        for (int i = 0; i < tabs.Length; i++)
            foreach (string name in names)
                if (tabs[i] == name && i != selectedTab && !blinks[i]) { blinks[i] = true; Mark(ChatDirty.Tabs); }
    }

    public void OpenEmoticonPreview(IReadOnlyList<ChatEmoticonPicture> pictures)
    {
        emoticons = [.. pictures];
        EmoticonPreviewOpen = emoticons.Length > 0;
        Mark(ChatDirty.Preview);
    }

    public void CloseEmoticonPreview()
    {
        if (!EmoticonPreviewOpen) return;
        EmoticonPreviewOpen = false;
        Mark(ChatDirty.Preview);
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
        Mark(ChatDirty.Preview);
        Send("eventChatEmoticonFavorite", e.Id, e.Favorite);
    }

    // ---- the mouse

    public ChatHit HitTest(double x, double y)
    {
        if (TargetsOpen)
            for (int i = 0; i < ShownTargets; i++) if (TargetRect(i).Has(x, y)) return new(ChatPart.TargetRow, i);
        if (MenuTab >= 0)
            for (int i = 0; i < MenuRows; i++) if (MenuRowRect(i).Has(x, y)) return new(ChatPart.MenuRow, i);
        if (EmoticonPreviewOpen && PreviewRect.Has(x, y))
            return new(PreviewClose.Has(x, y) ? ChatPart.PreviewClose : PreviewPush.Has(x, y) ? ChatPart.PreviewPush
                : PreviewFavorite.Has(x, y) ? ChatPart.PreviewFavorite : PreviewImage.Has(x, y) ? ChatPart.PreviewImage : ChatPart.Preview);
        if (Additive && AdditiveRect.Has(x, y)) return new(ChatPart.Additive);
        for (int i = 0; i < tabs.Length; i++) if (TabRect(i).Has(x, y)) return new(ChatPart.Tab, i);
        if (BarRect.Has(x, y)) return new(ChatPart.Bar);
        if (ResizeRect.Has(x, y)) return new(ChatPart.Resize);
        var scroll = Log.Scroll.PartAt(x, y);
        if (scroll != ScrollPart.None && Log.Scroll.Last > 0)
            return new(scroll switch { ScrollPart.Up => ChatPart.ScrollUp, ScrollPart.Down => ChatPart.ScrollDown, ScrollPart.Thumb => ChatPart.ScrollThumb, _ => ChatPart.ScrollTrack });
        if (SubjectRect.Has(x, y)) return new(ChatPart.Subject);
        if (EmotionRect.Has(x, y)) return new(ChatPart.Emotion);
        if (EmoticonOffered && EmoticonRect.Has(x, y)) return new(ChatPart.Emoticon);
        if (InputRect.Has(x, y)) return new(ChatPart.Input);
        if (LogRect.Has(x, y)) return new(ChatPart.Log);
        return Panel.Has(x, y) ? new(ChatPart.Panel) : default;
    }

    public bool Pressing => Pressed.Part != ChatPart.None || barTaken || resizing || Field?.Dragging == true;
    public bool Counting => Log.Pending || Log.Scroll.Repeating;

    public void Advance(double dt)
    {
        Log.Advance();
        if (Log.Scroll.Repeating) Log.Scroll.Advance(dt, Hover == Pressed);
    }

    /// <summary>The host's clock runs again.</summary>
    public void Wake() => Changed?.Invoke();

    static ChatDirty LayerOf(ChatPart p) => p switch
    {
        ChatPart.Tab or ChatPart.Additive => ChatDirty.Tabs,
        ChatPart.ScrollUp or ChatPart.ScrollDown or ChatPart.ScrollThumb => ChatDirty.Scroll,
        ChatPart.Resize => ChatDirty.Frame,
        ChatPart.Subject or ChatPart.TargetRow => ChatDirty.Targets,
        ChatPart.MenuRow => ChatDirty.Menu,
        ChatPart.Emotion or ChatPart.Emoticon or ChatPart.Input => ChatDirty.Buttons,
        >= ChatPart.Preview and <= ChatPart.PreviewClose => ChatDirty.Preview,
        _ => 0,
    };

    void SetHover(ChatHit h)
    {
        if (h == Hover) return;
        var old = Hover;
        Hover = h;
        Mark(LayerOf(old.Part) | LayerOf(h.Part));
        Hovered?.Invoke(old, h);
    }

    void SetPressed(ChatHit h)
    {
        if (h == Pressed) return;
        Mark(LayerOf(Pressed.Part) | LayerOf(h.Part));
        Pressed = h;
    }

    /// <summary>A button's look: 0 up, 1 over, 2 down.</summary>
    public int StateOf(ChatPart part, int index = 0) =>
        Hover != new ChatHit(part, index) ? 0 : Pressed == Hover ? 2 : 1;

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (resizing) { DragHandle(x, y); return; }
        if (Field?.Dragging == true) { Field.Drag(x - FieldRect.X - 2); return; }
        if (Log.Scroll.Dragging) { Log.Scroll.Drag(y); return; }
        SetHover(HitTest(x, y));
        if (Pressed.Part != ChatPart.Tab || barTaken) return;
        if (!tabTaken && Math.Abs(x - pressX) < DragStart && Math.Abs(y - pressY) < DragStart) return;
        if (tabs.Length < 2)
        {
            // the only tab takes its window along
            TakeWindow(x, y);
            return;
        }
        tabTaken = true;
        TabOut = !BarRect.Has(x, y);
        Mark(ChatDirty.Tabs);
    }

    // the handle is at the upper right corner and the lower left one stays: the window goes up by what it became higher, so the
    // handle is under the mouse again and what is left of the way is what the size's limit kept back
    void DragHandle(double x, double y)
    {
        double was = Height;
        Resize(grabW + x - pressX, Height + pressY - y);
        if (Height != was) Raised?.Invoke(Height - was);
    }

    public void MouseGone()
    {
        SetHover(default);
        EndPress();
    }

    /// <summary>The button came up beside the window: a tab dragged there goes.</summary>
    public void LetGoBeside(double x, double y)
    {
        SetHover(default);
        if (tabTaken) DropTab(x, y);
        EndPress();
    }

    void EndPress()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        if (resizing) { resizing = false; Send("updateAlignTypeAndOffset"); }
        if (TabOut) Mark(ChatDirty.Tabs);
        (tabTaken, TabOut, pressedLink) = (false, false, null);
        Log.Scroll.Release();
        Field?.Release();
        SetPressed(default);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (ChatPart.None, "no part"), (ChatPart.Panel, "the window's picture"), (ChatPart.Bar, "the title bar"), (ChatPart.Log, "a text"),
        (ChatPart.ScrollThumb, "a slider"), (ChatPart.ScrollTrack, "a slider"), (ChatPart.Resize, "a handle"), (ChatPart.Input, "a text field"),
        (ChatPart.Preview, "the window's picture"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => PartSounds[(int)HitTest(x, y).Part];

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        var h = Hover;
        if (h.Part is not (ChatPart.TargetRow or ChatPart.Subject)) CloseTargets();
        if (h.Part != ChatPart.MenuRow) CloseMenu();
        SetPressed(h);
        switch (h.Part)
        {
            case ChatPart.Bar or ChatPart.Panel: TakeWindow(x, y); break;
            case ChatPart.Resize: (resizing, grabW) = (true, Width); break;
            case ChatPart.ScrollUp: Log.Scroll.Press(ScrollPart.Up, y); Changed?.Invoke(); break;
            case ChatPart.ScrollDown: Log.Scroll.Press(ScrollPart.Down, y); Changed?.Invoke(); break;
            case ChatPart.ScrollThumb: Log.Scroll.Press(ScrollPart.Thumb, y); break;
            case ChatPart.ScrollTrack: Log.Scroll.Press(ScrollPart.Track, y); break;
            case ChatPart.Log: pressedLink = LinkAt(x, y); TakeWindow(x, y); break;
            case ChatPart.Input:
                Field?.Focus(true);
                Field?.Press(x - FieldRect.X - 2, Shift?.Invoke() == true, (uint)Environment.TickCount);
                break;
        }
    }

    // the bar, the ground and the text all move the window
    void TakeWindow(double x, double y)
    {
        (barTaken, takenAt) = (true, Stage(x, y));
        WindowDrag?.Invoke();
    }

    (double X, double Y) Stage(double x, double y) => ToStage?.Invoke(x, y) ?? (x, y);
    static bool Away((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) >= DragStart || Math.Abs(a.Y - b.Y) >= DragStart;
    (double X, double Y) takenAt;

    public void PressedOutside()
    {
        CloseTargets();
        CloseMenu();
        EndPress();
    }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var (from, link, dragged) = (Pressed, pressedLink, tabTaken);
        // the window goes with the mouse, so only its place on the stage tells whether it moved
        bool moved = barTaken && Away(takenAt, Stage(x, y));
        if (tabTaken) DropTab(x, y);
        EndPress();
        MouseMove(x, y);
        if (dragged || moved || from.Part == ChatPart.None || Hover != from) return;
        switch (from.Part)
        {
            case ChatPart.Additive: Send("eventAdditiveTab"); break;
            case ChatPart.Tab: SelectedTab = from.Index; break;
            case ChatPart.Subject: PressSubject(); break;
            case ChatPart.TargetRow: PickTarget(from.Index); break;
            case ChatPart.MenuRow: CloseMenu(); Send("eventTabMenu", from.Index); break;
            case ChatPart.Emotion: Send("eventEmotion"); break;
            case ChatPart.Emoticon: Send("eventChatEmoticonOpen"); break;
            case ChatPart.PreviewClose: CloseEmoticonPreview(); break;
            case ChatPart.PreviewPush or ChatPart.PreviewImage: PushEmoticon(); break;
            case ChatPart.PreviewFavorite: Favorite(); break;
            case ChatPart.Log: if (link != null && LinkAt(x, y) == link) LinkPressed?.Invoke(link, shift); break;
        }
    }

    // a tab let go beside the bar: another chat window's bar takes it, else it becomes a window there
    void DropTab(double x, double y)
    {
        int i = Pressed.Index;
        if (Pressed.Part != ChatPart.Tab || i >= tabs.Length || BarRect.Has(x, y)) return;
        string name = tabs[i];
        tabTaken = false;
        if (TabDropped?.Invoke(name, x, y) == true) return;
        var (sx, sy) = ToStage(x, y);
        Send("eventDetachTab", name, (int)sx, (int)sy, (int)Width, (int)Height, selectedTarget);
    }

    /// <summary>The target button: opens and closes its list.</summary>
    public void PressSubject()
    {
        Send("eventPressSubjectTab");
        if (TargetsOpen) { CloseTargets(); return; }
        if (targets.Length == 0) return;
        TargetsOpen = true;
        Mark(ChatDirty.Targets);
        Resized?.Invoke();
    }

    public void PickTarget(int i)
    {
        CloseTargets();
        if (i < 0 || i >= targets.Length) return;
        SelectedTarget = i;
        Send("eventChangeTalkTarget");
    }

    void CloseTargets()
    {
        if (!TargetsOpen) return;
        TargetsOpen = false;
        Mark(ChatDirty.Targets);
        Resized?.Invoke();
    }

    void CloseMenu()
    {
        if (MenuTab < 0) return;
        MenuTab = -1;
        Mark(ChatDirty.Menu);
        Resized?.Invoke();
    }

    public void RightDown(double x, double y) { MouseMove(x, y); rightPressed = Hover; }

    public void RightUp(double x, double y)
    {
        var from = rightPressed;
        rightPressed = default;
        MouseMove(x, y);
        if (from.Part == ChatPart.None || Hover != from) return;
        if (from.Part == ChatPart.Tab)
        {
            SelectedTab = from.Index;
            (MenuTab, menuX, menuY) = (from.Index, TabRect(from.Index).X, 0);
            Mark(ChatDirty.Menu);
            Resized?.Invoke();
        }
        else if (from.Part == ChatPart.Log)
        {
            string link = LinkAt(x, y);
            if (link != null && LinkShown?.Invoke(link) == true) return;
            var (sx, sy) = ToStage(x, y);
            LogRightClicked?.Invoke(sx, sy, link);
        }
    }

    public bool Wheel(double x, double y, int notches)
    {
        if (!LogRect.Has(x, y) && !ScrollRect.Has(x, y) && !Panel.Has(x, y)) return false;
        Log.Scroll.Wheel(notches);
        return true;
    }

    void Send(string name, params object[] args) => Report?.Invoke(name, args);
}
