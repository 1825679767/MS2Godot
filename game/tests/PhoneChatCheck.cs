using System.Reflection;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2.Formats.Options;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The phone's chat in the running HUD (res://tests/phone_chat.tscn), used with taps through the window's own input: the closed
/// line, the bubble, the tabs, the lists, a group chat, the typed line and the keyboard's room, for both hands, then the change to
/// the chat windows and back. After "--": <c>--options-file F</c> and <c>--groupchat-fixture</c> (both needed), <c>--size WxH</c>, <c>--safe l,t,r,b</c>,
/// <c>--keyboard H</c> (its height in pixels), <c>--out DIR</c> for a picture per state, <c>--fault N</c> moves the drawn bubble by N pixels, which
/// the check must find. Quits with 1 on a failure.
/// </summary>
public partial class PhoneChatCheck : Node
{
    internal static float KeyboardHeight;

    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (PhoneChatDriver.Arg("--size")?.Split('x') is { Length: 2 } wh) size = new Vector2I(wh[0].ToInt(), wh[1].ToInt());
        if (PhoneChatDriver.Arg("--options-file") == null)
        {
            GD.Print("phone chat: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        if (!OS.GetCmdlineUserArgs().Contains("--groupchat-fixture"))
        {
            GD.Print("phone chat: FAIL no --groupchat-fixture after \"--\": offline there is no group chat without it");
            GetTree().Quit(2);
            return;
        }
        float dpi = size.Length() / (size.X == 3120 ? 6.7f : 6.5f);
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", dpi.ToString(System.Globalization.CultureInfo.InvariantCulture));
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", PhoneChatDriver.Arg("--safe") ?? "145,0,0,0");
        SystemKeyboard.Test(this, KeyboardHeight = PhoneChatDriver.Arg("--keyboard")?.ToFloat() ?? size.Y * 0.45f);
        GetTree().Root.Size = size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneChatDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneChatDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;
    string hand = "";

    internal static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    void Fail(string what) { failures++; GD.Print("phone chat: FAIL " + hand + what); }
    void Check(bool ok, string what) { if (!ok) Fail(what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    /// <summary>By the clock and in whole frames: a timer would count the long frame of a picture just saved.</summary>
    async Task Seconds(double s)
    {
        await Frames(2);
        for (ulong end = Time.GetTicksMsec() + (ulong)(s * 1000); Time.GetTicksMsec() < end;) await Frames(1);
    }

    /// <summary>The touch controls' table looks again at the parts' sizes for a while after a change.</summary>
    async Task Settled()
    {
        await Frames(2);
        while (Get<double>("touchSettle") > 0) await Frames(1);
        await Seconds(0.2);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"phone chat: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    PhoneChat Chat => Get<PhoneChat>("phoneChat");
    MovieDialog Dialog => Get<MovieDialog>("groupMessenger");
    List<(MovieDialog Movie, MessengerController Side)> Talks => Get<List<(MovieDialog Movie, MessengerController Side)>>("messengers");

    /// <summary>A place of the chat in window pixels.</summary>
    Rect2 OnScreen(ChatRect r)
    {
        var t = Dialog.View.GetGlobalTransformWithCanvas();
        var from = t * new Vector2((float)r.X, (float)r.Y);
        return new Rect2(from, t * new Vector2((float)r.Right, (float)r.Bottom) - from);
    }

    // ---- the finger

    void Button(Vector2 at, bool down)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down });
    }

    async Task Tap(ChatRect r, double held = 0)
    {
        Check(r.W > 0, "a tap on a part that is not there");
        var at = OnScreen(r).GetCenter();
        Button(at, true);
        await Frames(2);
        if (held > 0) await Seconds(held);
        Button(at, false);
        await Frames(3);
    }

    /// <summary>A tap on a tab. On a small screen the strip may have to be pulled along first, until the tab's middle is in sight.</summary>
    async Task TapTab(int index, double held = 0)
    {
        ChatRect tabs = Chat.TabsRect, tab = Chat.TabRect(index);
        double middle = tab.X + tab.W / 2, by = middle < tabs.X ? tabs.X - tab.X : middle > tabs.Right ? tabs.Right - tab.Right : 0;
        if (by != 0)
        {
            var strip = OnScreen(tabs);
            float way = OnScreen(new ChatRect(tabs.X, tabs.Y, Math.Abs(by), tabs.H)).Size.X * Math.Sign(by);
            var from = new Vector2(by > 0 ? strip.Position.X + 4 : strip.End.X - 4, strip.GetCenter().Y);
            Button(from, true);
            await Frames(2);
            for (int i = 1; i <= 8; i++)
            {
                var at = from + new Vector2(way * i / 8, 0);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, ButtonMask = MouseButtonMask.Left });
                await Frames(1);
            }
            Button(from + new Vector2(way, 0), false);
            await Frames(3);
            tab = Chat.TabRect(index);
            middle = tab.X + tab.W / 2;
            Check(middle >= tabs.X && middle <= tabs.Right, $"the strip pulled by {way:0} pixels does not show tab {index}");
        }
        await Tap(Chat.TabRect(index), held);
    }

    /// <summary>The open list's row with this caption.</summary>
    async Task TapRow(string key)
    {
        string label = ChatPlainText.FirstLine(Chat.Localized(key));     // some names are the first line of a tooltip
        for (int i = 0; i < Chat.RowCount; i++)
            if (Chat.Row(i).Label == label) { await Tap(Chat.RowRect(i)); return; }
        Fail($"no row {key} in the list {Chat.List}");
    }

    // ---- the pictures

    async Task<Image> Shot(string name)
    {
        await Seconds(0.3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var all = GetViewport().GetTexture().GetImage();
        if (name != null && Arg("--out") is { } dir) all.SavePng($"{dir}/{hand.Trim(' ', ':')}-{name}.png");
        return all;
    }

    async Task Look(string name) => (await Shot(name)).Dispose();

    /// <summary>How bright the open window's ground is beside its lines, where no text stands: the field shows through it.</summary>
    float Ground(Image all)
    {
        Rect2 panel = OnScreen(Chat.PanelRect), lines = OnScreen(Chat.LogRect);
        float edge = (lines.Position.X - panel.Position.X) / 2;
        double sum = 0;
        int n = 0;
        for (int y = (int)lines.Position.Y; y < (int)lines.End.Y; y++)
            for (int x = (int)(panel.Position.X + edge); x < (int)lines.Position.X - 1; x++, n++) { var c = all.GetPixel(x, y); sum += (c.R + c.G + c.B) / 3; }
        all.Dispose();
        Check(n > 0, "the window has no ground beside its lines");
        GD.Print($"phone chat: ground {sum / Math.Max(n, 1):0.000} of {n} pixels");
        return (float)(sum / Math.Max(n, 1));
    }

    /// <summary>The box of what differs between two pictures inside a part of the screen.</summary>
    static Rect2I Differs(Image a, Image b, Rect2 within)
    {
        var part = new Rect2I((Vector2I)within.Position.Floor(), (Vector2I)within.Size.Ceil()).Intersection(new Rect2I(Vector2I.Zero, a.GetSize()));
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = part.Position.Y; y < part.End.Y; y++)
            for (int x = part.Position.X; x < part.End.X; x++)
            {
                Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) < 0.12f) continue;
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
        return x1 < 0 ? default : new Rect2I(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>The closed line's button and strip are drawn where the model has them: measured on the picture, with and without
    /// the chat's drawing.</summary>
    async Task Measured()
    {
        // a plain ground right behind the HUD: the field moves
        var ground = new ColorRect { Color = new Color(0.2f, 0.25f, 0.3f), Position = new(-4000, -4000), Size = new(12000, 12000), MouseFilter = Control.MouseFilterEnum.Ignore };
        await Look("closed-field");
        Dialog.GetParent().AddChild(ground);
        Dialog.GetParent().MoveChild(ground, 0);
        using var with = await Shot("closed");
        Dialog.View.Modulate = Colors.Transparent;
        using var without = await Shot("closed-without");
        Dialog.View.Modulate = Colors.White;
        ground.QueueFree();
        float fault = (Arg("--fault") ?? "0").ToFloat();
        var bubble = OnScreen(Chat.BubbleDrawn);
        bubble.Position += new Vector2(fault, 0);
        var strip = OnScreen(Chat.StripRect);
        float gap = Math.Max(strip.Position.X - bubble.End.X, bubble.Position.X + fault - strip.End.X);     // the strip is not to be seen in the button's box
        var seen = Differs(with, without, bubble.Grow(gap - 1.5f + Math.Abs(fault)));
        GD.Print($"phone chat: {hand}button drawn at {seen}, placed at {bubble}");
        Check(Math.Abs(seen.GetCenter().X - bubble.GetCenter().X) <= 1.5f && Math.Abs(seen.GetCenter().Y - bubble.GetCenter().Y) <= 1.5f,
            $"the button is drawn at {seen}, its place is {bubble}");
        Check(Math.Abs(strip.GetCenter().Y - bubble.GetCenter().Y) <= 1f, $"the strip {strip} and the button {bubble} are not on one line");
    }

    /// <summary>The closed line and the fading lines stand where the touch controls' table has them.</summary>
    void Placed(bool lean)
    {
        var places = Get<Ms2.Ui.Touch.TouchHudPlaces>("touchPlaces");
        foreach (var (part, r) in new[] { (Ms2.Ui.Touch.TouchHudPart.ChatLine, Chat.Places.Line), (Ms2.Ui.Touch.TouchHudPart.ChatText, Chat.Places.Feed) })
        {
            var want = new Rect2(places.X(part), places.Y(part), places.Width(part), places.Height(part));
            var at = OnScreen(r);
            GD.Print($"phone chat: {hand}{(lean ? "compact" : "full")} controls, {part} at {at.Position.X:0}..{at.End.X:0} / {at.Position.Y:0}..{at.End.Y:0}");
            Check(want.Size.X > 0 && (at.Position - want.Position).Abs().Length() < 1.5f && (at.Size - want.Size).Abs().Length() < 1.5f, $"{part} is at {at}, its place is {want}");
        }
    }

    void Finger(string what, ChatRect r)
    {
        float least = 7f / 25.4f * System.Environment.GetEnvironmentVariable("MS2_TOUCH_DPI").ToFloat() - 1f;
        var s = OnScreen(r).Size;
        Check(s.X >= least && s.Y >= least, $"{what} is {s.X:0}x{s.Y:0} pixels, a finger needs {least:0}");
    }

    /// <summary>Which dialogs a tap on a part would reach, the topmost last.</summary>
    void Order(ChatRect r)
    {
        var at = OnScreen(r).GetCenter();
        MovieDialog top = null;
        foreach (var n in Dialog.GetParent().GetChildren())
            if (n is MovieDialog { Released: false } m && MovieDialog.IsViewShown(m) && m.View.HitsShapesAt(at))
            {
                top = m;
                GD.Print($"phone chat: {hand}at {at}: {m.Host?.Controller?.Movie} layer {m.Player?.HostLayer}, place {m.GetIndex()}");
            }
        Check(top == Dialog, "another dialog lies over the open chat");
    }

    void Lines()
    {
        var log = Talks[0].Side.Browser;
        void Say(string from, string text, int type) =>
            log.OnUserChat(new Ms2.Net.Packets.ChatMessage(0, 0, from, false, 0, text, type, false, 0, "", 0, 11000001, 0));
        Say("Hero", "Anyone for the tower tonight?", 0);
        Say("Mina", "I am in, give me five minutes to repair and sell what is in my bag.", 7);
        Say("Hero", "Meet at the gate.", 7);
        Say("Lux", "Selling two epic rings, whisper me with an offer.", 0xb);
        Say("Mina", "On my way!", 7);
        log.AddSystemLine("You got 1,204 mesos.", TalkKind.Meso);
        log.AddSystemLine("You got a Wooden Sword.", TalkKind.Item);
    }

    /// <summary>The announcement with a guide and an entry button (the field war's) waits while the chat is open and shows once it
    /// closes; opening the chat puts it away.</summary>
    async Task Talked()
    {
        var side = Get<SidePopupTalkController>("sidePopup");
        side.ShowPopup(new SidePopupTalkParam(0, "", SidePopupTalkController.FieldWarIcon, 30000, "", "", "A guide's word."));
        await Seconds(0.5);
        var movie = Get<MovieDialog>("sidePopupMovie");
        Check(movie is { Loaded: true }, "the side popup did not load");
        if (movie == null) return;
        side.ShowPopup(new SidePopupTalkParam(SidePopupTalkController.FieldWarKind, "", SidePopupTalkController.FieldWarIcon, 30000, "", "", "Help is needed at once.")
            { MapName = "Purkau", Expire = "9999999999" });
        await Seconds(1);
        Check(!MovieDialog.IsViewShown(movie), "the side popup stands over the open chat");
        Check(side.LastPopup["type"] is 0, "the announcement with an entry button plays unseen");
        await Look("popup-open");
        await Tap(Chat.BubbleRect);
        await Seconds(1);
        Check(!Chat.IsOpen && MovieDialog.IsViewShown(movie) && side.LastPopup["type"] is SidePopupTalkController.FieldWarKind,
            "the announcement is not there with the chat closed");
        await Look("popup-closed");
        await Tap(Chat.BubbleRect);
        await Frames(3);
        Check(Chat.IsOpen && !MovieDialog.IsViewShown(movie), "the announcement stays over the chat that opens");
        side.Unload();
        await Frames(3);
    }

    /// <summary>A field event's entrance waits while the chat is open, whether it came before or with it, and is there once it closes.</summary>
    async Task Announced()
    {
        var portal = (GlobalPortalController)typeof(HudScene).GetMethod("GlobalPortal", Private)!.Invoke(hud, null);
        portal.RetryDelay = () => 0;
        portal.OnPacket(new Ms2.Net.Packets.GlobalPortalPacket.Notice(++events, 1, "s_massive_event_message", "", "s_massive_event_portal_name", "", ""));
        await Seconds(0.5);
        var movie = Get<MovieDialog>("globalPortalMovie");
        Check(movie != null, "the event's entrance did not load");
        if (movie == null) return;
        Check(!MovieDialog.IsViewShown(movie), "the event's entrance stands over the open chat");
        await Look("event-open");
        await Tap(Chat.BubbleRect);
        await Frames(3);
        Check(!Chat.IsOpen && MovieDialog.IsViewShown(movie), "the event's entrance is not there with the chat closed");
        await Look("event-closed");
        await Tap(Chat.BubbleRect);
        await Frames(3);
        Check(Chat.IsOpen && !MovieDialog.IsViewShown(movie), "the event's entrance comes over the chat that opens");
        portal.OnPacket(new Ms2.Net.Packets.GlobalPortalPacket.End());
        await Seconds(0.5);      // it fades
        Check(Get<MovieDialog>("globalPortalMovie") == null, "the event's end leaves its entrance");
    }

    /// <summary>"Link in chat" of the phone's bag: the bag, which fills the screen behind the see-through chat, closes, and the chat is open.</summary>
    async Task Linked()
    {
        Chat.Shown.InputHtml = "";
        var windows = Settings.TouchWindows;
        Settings.TouchWindows = TouchOptions.Mode.On;
        typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
        await Seconds(1);
        var bag = Get<InventoryController>("inventory");
        Check(Get<PhoneBagWindow>("phoneBag") != null, "the phone's bag did not open");
        var item = Enumerable.Range(0, 48).Select(bag.SlotItem).FirstOrDefault(i => i != null);
        Check(item != null, "the bag is empty");
        bag.LinkItem(item);
        // its closing motion goes by the frames, of which a busy machine draws few
        for (int i = 0; i < 60 && Get<PhoneBagWindow>("phoneBag") != null; i++) await Frames(1);
        Check(Chat.IsOpen && Chat.Shown.Field.Text.Length > 0, $"a linked item is not in the open chat's line: \"{Chat.Shown.Field.Text}\"");
        Check(bag.IsClosed && Get<PhoneBagWindow>("phoneBag") == null, "the bag stays behind the chat that an item is linked into");
        await Look("linked");
        if (!bag.IsClosed) bag.Close();
        Settings.TouchWindows = windows;
    }

    /// <summary>A tab that is not looked at gets a new line: over a white floor and over a black one its corner shows the badge, at
    /// least as different from the tab without it as text is from its ground.</summary>
    async Task Marked()
    {
        var chat = Chat;
        int other = -1;
        for (int i = 0; i < chat.TabCount; i++) if (i != chat.SelectedTab && !chat.TabMarked(i) && chat.TabRect(i).Right <= chat.TabsRect.Right) other = i;
        Check(other >= 0, "no tab to mark");
        if (other < 0) return;
        // under the chat and over the field
        var floor = new CanvasLayer { Layer = -1 };
        var sheet = new ColorRect { Size = GetViewport().GetVisibleRect().Size };
        floor.AddChild(sheet);
        AddChild(floor);
        var r = OnScreen(chat.TabRect(other));
        var corner = new Rect2(r.Position + r.Size * new Vector2(0.84f, 0.04f), r.Size * new Vector2(0.15f, 0.4f));
        foreach (var color in new[] { Colors.White, Colors.Black })
        {
            sheet.Color = color;
            chat.MarkTabScripted(other, false);
            await Settled();
            using var plain = await Shot(null);
            chat.MarkTabScripted(other, true);
            await Settled();
            using var lit = await Shot($"marked-{(color == Colors.White ? "light" : "dark")}-floor");
            int strong = 0, all = 0;
            for (int y = (int)corner.Position.Y; y < corner.End.Y; y++)
                for (int x = (int)corner.Position.X; x < corner.End.X; x++, all++)
                {
                    Color a = plain.GetPixel(x, y), b = lit.GetPixel(x, y);
                    if (Mathf.Max(Mathf.Abs(a.R - b.R), Mathf.Max(Mathf.Abs(a.G - b.G), Mathf.Abs(a.B - b.B))) > 0.35f) strong++;
                }
            GD.Print($"phone chat: {hand}tab {other} marked over {color}: {100 * strong / Math.Max(1, all)}% of its corner differs strongly");
            Check(strong * 5 > all, $"the mark of tab {other} is weak over {color}: {strong} of {all} pixels");
        }
        chat.MarkTabScripted(other, false);
        floor.QueueFree();
    }

    int events;

    bool TipAway(string[] path, string dialog = "GameMenuDialog") => (bool)typeof(HudScene).GetMethod("TouchGuideTargetAway", Private)!.Invoke(hud,
        new object[] { new Ms2.Ui.Guide.GuideDialogArrow(0, default, 0, 0, 0, 0, dialog, 0, path, System.Array.Empty<string>(), "", 0) });

    void BarAway(string when) => Check(Get<MainPlayerInfoController>("playerInfo").SkillBar is Ms2.Avm2.Flash.AsDisplayObject { EffectivelyVisible: false }
        || !Get<TouchLayout>("touchLayout").IsCompact, $"{when}: the bar of slots stands under the round buttons' place");

    async Task Touch(Vector2 at)
    {
        at = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = true });
        await Frames(3);
        Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = false });
        await Frames(3);
    }

    /// <summary>With fingers, not the mouse: the invite dialog takes the focus for its name, the controls pause, and its close
    /// button still takes a finger; then the controls are up again.</summary>
    async Task Invited(int group)
    {
        await TapTab(group, 0.7);
        await TapRow("$s_invitegroup_title");
        await Seconds(0.8);
        var side = Get<InviteGroupDialogController>("groupInvite");
        var movie = Get<MovieDialog>("groupInviteMovie");
        Check(movie != null && !side.IsClosed, "the row did not open the invite dialog");
        if (movie == null || side.IsClosed) return;
        GD.Print($"phone chat: {hand}invite dialog, {side.CollectEntries().Count} to invite, typing {UiFocus.IsTyping}, controls up {Get<bool>("touchUp")}, the mouse from touch {Input.EmulateMouseFromTouch}");
        BarAway("the invite dialog is open");
        await Look("invite");
        var close = (Ms2.Avm2.Flash.AsDisplayObject)side.Host.Child("m_close");
        var (x, y) = close.LocalToGlobal(close.width / 2, close.height / 2);
        await Touch(movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y));
        await Seconds(0.8);
        Check(side.IsClosed, "a finger on the invite dialog's close button does not close it");
        Check(Get<bool>("touchUp"), "the controls are not up again after the invite dialog");
        BarAway("the invite dialog is closed");
        Check(Chat.IsOpen, "the chat closed with the invite dialog");
    }

    async Task Hand(bool left)
    {
        hand = left ? "left: " : "right: ";
        Settings.TouchLeftHanded = left;
        await Seconds(0.8);
        var chat = Chat;
        if (chat == null) { Fail("the chat has no phone form"); return; }
        Check(!chat.IsOpen, "open at the start");
        foreach (var mode in new[] { TouchOptions.Mode.Off, TouchOptions.Mode.On })
        {
            Settings.TouchCompactControls = mode;       // switched while playing
            await Seconds(0.5);
            Placed(mode == TouchOptions.Mode.On);
        }
        Lines();
        await Frames(4);
        await Settled();
        await Measured();
        Finger("the button", chat.BubbleRect);

        await Tap(chat.BubbleRect);
        Check(chat.IsOpen, "a tap on the button did not open the chat");
        if (!chat.IsOpen) return;
        float ground = Ground(await Shot("open"));
        var window = OnScreen(chat.WindowRect);
        var screen = new Rect2(Vector2.Zero, GetWindow().Size);
        Check(screen.Encloses(window), $"the window {window} leaves the screen {screen.Size}");
        await Marked();
        await Talked();
        await Announced();
        Finger("the plus", chat.PlusRect);
        Finger("the target button", chat.TargetRect);
        Finger("the emoticon button", chat.EmoticonRect);
        for (int i = 0; i < chat.TabCount; i++) if (chat.TabRect(i).X >= chat.TabsRect.X && chat.TabRect(i).Right <= chat.TabsRect.Right) Finger("tab " + i, chat.TabTouch(i));
        Order(chat.PlusRect);

        await Tap(chat.PlusRect);
        Check(chat.List == PhoneChatList.Plus, $"the plus opened {chat.List}");
        await Look("plus");
        chat.CloseList();
        await Tap(chat.TargetRect);
        Check(chat.List == PhoneChatList.Targets, $"the target button opened {chat.List}");
        await Look("targets");
        chat.CloseList();
        chat.Shown.InputHtml = "";
        Check(!TipAway(new[] { "m_menu" }), "a guide's tip at the menu is away with the controls up");
        await Tap(chat.FieldRect);
        foreach (char c in "hello all")
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.None, Unicode = c, Pressed = true });
            await Frames(1);
        }
        await Frames(3);
        Check(chat.Shown.Field.Text == "hello all", $"the typed line is \"{chat.Shown.Field.Text}\"");
        BarAway("a line is typed");
        Check(TipAway(new[] { "m_menu" }) && TipAway(new[] { "m_keyboardGuideButton" }, "UpperHudDialog"), "a guide's tip points at a part that went with the controls while a line is typed");
        await Look("typed");
        float keys = PhoneChatCheck.KeyboardHeight;
        var above = OnScreen(chat.WindowRect);
        Check(above.End.Y <= screen.End.Y - keys, $"the window ends at {above.End.Y}, the keyboard begins at {screen.End.Y - keys}");
        Check(above.End.Y < window.End.Y, "the keyboard does not make the window lower");
        int talk = chat.SelectedTab, group = -1;
        for (int i = 0; i < chat.TabCount; i++) if (chat.IsGroupTab(i)) group = i;
        Check(group >= 0, "the group chat has no tab");
        if (group >= 0)
        {
            await TapTab(group);
            Check(chat.SelectedTab == group, "a tap on the group's tab did not show it");
            float behind = Ground(await Shot("group"));
            Check(Math.Abs(behind - ground) < 0.03f, $"the ground behind the group's lines is {behind:0.000} bright, behind the chat's {ground:0.000}");
            await TapTab(group, 0.7);
            Check(chat.List == PhoneChatList.GroupMenu, $"holding the group's tab opened {chat.List} ({chat.PressState})");
            var menu = OnScreen(chat.ListRect);
            Check(screen.Encloses(menu) && menu.Size.Y >= OnScreen(chat.RowRect(0)).Size.Y * chat.RowCount - 1, $"the group's menu {menu} does not show its {chat.RowCount} rows");
            await Look("group-menu");
            await TapRow("$s_groupmessenger_show_userlist");
            Check(chat.List == PhoneChatList.Members, $"the members' row opened {chat.List}");
            await Look("members");
            chat.CloseList();
            await Invited(group);
            await TapTab(talk);
            Check(chat.SelectedTab == talk, "a tap on the chat's tab did not show it again");
        }
        string before = $"tab {chat.SelectedTab} of {chat.TabCount}, list {chat.List}";
        await Tap(chat.BubbleRect);
        Check(!chat.IsOpen, $"a tap on the button at {OnScreen(chat.BubbleRect)} did not close the chat ({before}; now tab {chat.SelectedTab}, list {chat.List}, under it {chat.HitTest(chat.BubbleRect.X + 5, chat.BubbleRect.Y + 5)})");
        await Linked();
        chat.Shown.InputHtml = "";
        await Tap(chat.BubbleRect);
        Check(!chat.IsOpen, "the chat with a linked item did not close");
    }

    async Task Run()
    {
        Settings.TouchCompactChat = TouchOptions.Mode.On;
        Settings.TouchMode = TouchOptions.Mode.On;
        await Hand(false);
        await Hand(true);
        hand = "switch: ";
        var names = Talks.SelectMany(x => x.Side.Tabs.Select(t => t.Name)).ToArray();
        Settings.TouchCompactChat = TouchOptions.Mode.Off;
        await Seconds(0.3);
        Check(Chat == null, "Off keeps the phone's chat");
        Check(Talks.All(x => x.Side.Native is ChatWindow), "Off does not give the chat windows");
        await Look("windows");
        Settings.TouchCompactChat = TouchOptions.Mode.On;
        await Seconds(0.3);
        Check(Chat != null, "On does not give the phone's chat back");
        Check(Talks.SelectMany(x => x.Side.Tabs.Select(t => t.Name)).SequenceEqual(names), "the tabs changed with the form");
    }
}
