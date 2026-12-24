using System;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone's chat (<see cref="PhoneChat"/>) between the game's controllers and the screen. It takes the place of the group
/// chats' button and list (movie "uigroupmessengerbrowser"), whose controller is there from the login on and is never
/// closed: a group chat is a tab here, and the plus button makes one.
/// </summary>
/// <remarks>
/// The clip stays at 0,0, so the chat's coordinates are the stage's. Two boxes take the mouse: the closed line or the open
/// window, and the bubble, which stays beside the open window. The lines that fade take none.
/// Each page's controller has a stage of its own (<see cref="PhoneChatPart"/>).
/// </remarks>
public sealed class PhoneChatHost : NativeWindowHost
{
    public const double StageWidth = 1920, StageHeight = 1200;
    /// <summary>The chat type of a whisper from another player (<see cref="MessengerBrowser.OnUserChat"/>).</summary>
    const int Whisper = 3;

    readonly GroupMessengerBrowserController browser;
    readonly Func<UiHost, AsObject> opening;
    AsSprite bubble;

    public readonly PhoneChat Chat;

    public PhoneChatHost(GroupMessengerBrowserController browser, PhoneChat chat) : base(browser.Movie, chat, StageWidth, StageHeight)
    {
        this.browser = browser;
        Chat = chat;
        opening = Build;
        browser.Opening = opening;
        chat.GroupReport = (name, args) => browser.OnCallback(name, args);
        chat.Translate = Localize;
        chat.Resized = Sized;
        chat.LinkPressed = Follow;
        browser.ChatOpened += OnChatOpened;
        browser.LineAdded += OnGroupLine;
        browser.Names.LineAdded += OnLine;
        browser.Names.LinesRewritten += ReadLatest;
        browser.Names.UserChatReceived += OnUserChat;
        ReadLatest();
    }

    /// <summary>It is made for fingers.</summary>
    protected override WindowLook? Finds(double x, double y) => null;

    // ---- the closed chat: its line, the lines that fade, the whispers

    /// <summary>What the player got (mesos, experience, items) fades beside the chat's line and does not take its place.</summary>
    static bool Fades(int kind) => kind is TalkKind.Meso or TalkKind.Item or ExpChatLines.ExpKind;

    void OnLine(string html, int kind)
    {
        if (html.Length == 0 || !browser.Names.IsShownInAnyWindow(kind)) return;
        if (Fades(kind)) Chat.AddFeed(html); else Chat.SetLatest(html);
    }

    // also when the streamer mode changes: the line on the screen may hold a name
    void ReadLatest()
    {
        string last = "";
        foreach (var log in browser.Names.Logs)
            if (log.Msg.Length > 0 && !Fades(log.Kind) && browser.Names.IsShownInAnyWindow(log.Kind)) last = log.Msg;
        Chat.SetLatest(last);
    }

    void OnGroupLine(int gid)
    {
        if (browser.FindWindowByGroupId(gid)?.Native is PhoneGroupPage { LastLine: { } line } page)
            Chat.SetLatest($"[{PlayerText.Escape(page.ShownLabel(0))}] {line}");
    }

    void OnUserChat(int type, string name, string text) { if (type == Whisper) Chat.WhisperCame(); }

    void OnChatOpened(GroupMessengerController window) { if (window.Native is PhoneGroupPage page) Chat.OpenOn(page); }

    /// <summary>The controller lets go of this host, unless another one or the movie has taken its place.</summary>
    public override void Release()
    {
        browser.ChatOpened -= OnChatOpened;
        browser.LineAdded -= OnGroupLine;
        browser.Names.LineAdded -= OnLine;
        browser.Names.LinesRewritten -= ReadLatest;
        browser.Names.UserChatReceived -= OnUserChat;
        if (browser.Opening == opening) browser.Opening = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes
    {
        get
        {
            var r = Chat.IsOpen ? Chat.WindowRect : Chat.LineRect;
            return (r.W, r.H, 1, 1);
        }
    }

    protected override (double X, double Y, double BarX, double BarY) Places
    {
        get
        {
            var r = Chat.IsOpen ? Chat.WindowRect : Chat.LineRect;
            return (r.X, r.Y, r.X, r.Y);
        }
    }

    protected override void Built(AsMovieClip entity)
    {
        Chat.EmoticonOffered = ChatWindowHost.OffersEmoticons(Host);
        bubble = Box(entity, "m_bubble", 1, 1);
        Sized();
    }

    void Sized()
    {
        if (bubble == null) return;
        Resize();
        var b = Chat.BubbleRect;
        (bubble.x, bubble.y, bubble.scaleX, bubble.scaleY) = (b.X, b.Y, b.W, b.H);
        bubble.visible = b.W > 0;
    }

    protected override void LetGoBeside(double x, double y) => Chat.MouseUp(-1, -1, false);

    void Follow(PhoneChatPage page, string link)
    {
        if (page.Side == null) return;
        var (x, y) = (Player.MouseX, Player.MouseY);
        if (ChatLinks.Follow(page.Side, link, x, y) is { } tip) PinTooltip(Host.ToAs(tip), x, y);
    }
}

/// <summary>
/// One page's controller on the phone: what its movie's stage was. The page is drawn and pressed in the chat's window
/// (<see cref="PhoneChatHost"/>); here is only its typed line, which the keyboard writes into.
/// </summary>
public sealed class PhoneChatPart : NativePartHost
{
    readonly PhoneChat chat;
    readonly Action release;

    public readonly PhoneChatPage Page;

    /// <summary>A chat window: its tabs join the bar.</summary>
    public PhoneChatPart(PhoneChat chat, MessengerController controller) : this(chat, controller, chat.AddTalk(Callbacks(controller)))
    {
        var page = (IChatView)Page;
        controller.Native = page;
        release = () => { if (controller.Native == page) controller.Native = null; };
    }

    /// <summary>A group chat: one tab.</summary>
    public PhoneChatPart(PhoneChat chat, GroupMessengerBrowserController browser, GroupMessengerController controller)
        : this(chat, controller, chat.AddGroup(Callbacks(controller), () => browser.GetReadLineCount(controller.GroupId)))
    {
        var page = (IGroupChatView)Page;
        controller.Native = page;
        release = () => { if (controller.Native == page) controller.Native = null; };
    }

    PhoneChatPart(PhoneChat chat, UiController controller, PhoneChatPage page)
        : base(controller, PhoneChatHost.StageWidth, PhoneChatHost.StageHeight)
    {
        this.chat = chat;
        Page = page;
        page.Side = controller;
        page.Opening = _ => Placed();
        page.TakeField(new NativeTextField(Player, Entity, "m_textInput", 0));
    }

    static Action<string, object[]> Callbacks(UiController controller) => (name, args) => controller.OnCallback(name, args);

    public override void Release()
    {
        chat.Remove(Page);
        release();
        base.Release();
    }
}
