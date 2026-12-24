using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Draws the chat of a phone (<see cref="PhoneChat"/>): closed, its newest line on a low strip with the group chat's speech bubble
/// beside it and the fading lines of what the player got; open, the original's window made for a finger. Pictures, fonts and colours
/// are those of the chat's own movies; only their places and sizes are the phone's (<see cref="PhoneChatSizes"/>).
/// <para>A picture is drawn in the movie's units on a layer that is scaled as a whole, so its edges and corners keep their
/// proportions. Texts are never scaled: they are drawn at their size on layers of their own.</para>
/// </summary>
public sealed partial class PhoneChatCanvas : NativeWindowCanvas
{
    /// <summary>The movie the bubble button comes from; the rest is the chat window's.</summary>
    public const string ButtonMovie = "uigroupmessengerbrowser";

    const string Dialog = "messenger_dialog", Tab = "messenger_rclickDropdown", RowSymbol = "messenger_listrenderer", ListSymbol = "messenger_scrollingList";
    const string Panel = Dialog + "/m_panel", Input = Dialog + "/m_textInput", Output = Dialog + "/m_textOutput", Subject = Dialog + "/m_subject";
    const string Emotion = Dialog + "/m_emotion", Emoticon = Dialog + "/m_chatEmoticonOpen", Plus = Dialog + "/m_additive";
    const string ThumbSymbol = "btn_chat_scrollbar", Blink = "export_messenger_alime";
    const string Preview = "chat_emoticon_preview", Favorite = "chat_emoticon_preview_favorite_button", Push = "btn_push_chat_emoticon";
    const string Button = "btn_group_chat_b", Number = "UIGroupMessengerBrowser_fla.group_chat_no_8";

    const int PressedFrame = 20, SelectedFrames = 40, Disabled = 30, InputFocused = 10, FavoriteOn = 40;
    const int ButtonSolid = 10, ButtonPressed = 20;     // the button's ground: solid under the mouse in the original, always here
    const float ButtonSquash = 66f / 120;               // the symbol stretches its 66 wide ground to 120 for a caption
    const float ThumbK = 2.4f, ClosedK = 1.5f, BubbleK = 2f, InputHeight = 33;
    const float StripAlpha = 0.62f, NewAlpha = 0.75f, PanelLeast = 0.6f, PanelMore = 0.4f;
    const float ArrowX = 20, ArrowSize = 22, IconSize = 18, RightIcon = 24, NumberText = 26, NewInset = 4;
    const float RowPad = 28, PictureText = 14;
    const double LateStep = 0.5;

    static readonly StringName NodeName = "PhoneChatCanvas";
    static readonly Color LabelOff = Color.Color8(0xb4, 0xb4, 0xb4), HintColor = Color.Color8(0xaa, 0xaa, 0xaa), ChosenColor = Color.Color8(0xff, 0xbf, 0x13);
    static readonly Func<string, string, bool> NoStrike = (name, _) => name != "m_strike";     // a line without a picture of its own
    static readonly Func<string, string, bool> Unnamed = (name, _) => string.IsNullOrEmpty(name);

    /// <summary>One page's input line: its layer is seen while the page is.</summary>
    sealed class PageField
    {
        public PhoneChatPage Page;
        public DrawLayer Holder;
        public NativeFieldView View;
        public bool Shown;
        public void Free() { View.Free(); Holder.Free(); }
    }

    readonly PhoneChat chat;
    readonly NativeWindowArt groupArt;
    readonly NativePictures group;
    readonly Action<string> refused;
    readonly Func<HtmlImage, TextNode.ImageBox> box, logBox, rowBox;
    readonly Dictionary<string, float> capitals = [];
    readonly DrawLayer[] feed = new DrawLayer[PhoneChat.FeedLines];

    DrawLayer strip, line, panel, log, thumb, tabs, news, plus, labels, marks, counts, input, arrow, fields, target, buttons;
    DrawLayer preview, previewImage, listGround, rows, button, bubble, badge, number;
    PageField[] pageFields = [];
    PaintStyle lineStyle, feedStyle, logStyle, tabStyle, fieldStyle, rowStyle, numberStyle;
    PictureText tabText, logText, inputText, rowText;
    float styled;               // Places.Scale the styles were made for
    uint styledText;
    float s = 1, k = 3.6f;      // stage units per pixel of the plan, and per unit of the movie in the open window
    int blinkBright;
    bool groupClosed, groupDrawn, inputLit, late;
    double lateTime;
    string hint;

    public PhoneChatCanvas(PhoneChatHost host, UiAssets assets, NativeWindowArt art, NativeWindowArt groupArt, Func<string, Texture2D> image, Action<string> missing)
        : base(ChatCanvas.Movie, host, host.Chat, assets, art, image, missing)
    {
        Name = NodeName;
        chat = host.Chat;
        this.groupArt = groupArt;
        group = groupArt.Pictures;
        refused = missing;
        groupArt.Opened();
        string home = pics.MovieOf(Dialog);
        box = im => TextNode.BoxOf(this.assets, home, ChatCanvas.Movie, im);
        logBox = im => Grown(box(im), chat.TextSize / 17f);
        rowBox = im => Grown(box(im), (float)PhoneChatSizes.TabText * s / PictureText);
    }

    static TextNode.ImageBox Grown(in TextNode.ImageBox b, float f) => b with { W = b.W * f, H = b.H * f, Ascent = b.Ascent * f };

    /// <summary>Asks for the chat window's pictures, on a worker.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Get(Output);
        pics.Get(Input);
        pics.Get(Subject);
        foreach (int off in (int[])[0, SelectedFrames])
        {
            Ground(pics, Tab, 60, 27, off);
            Ground(pics, Tab, 60, 27, off + PressedFrame);
            Ground(pics, RowSymbol, 136, 26, off);
            Ground(pics, RowSymbol, 136, 26, off + PressedFrame);
            Ground(pics, Subject, 90, 22, off);
        }
        Ground(pics, Subject, 90, 22, PressedFrame);
        Ground(pics, RowSymbol, 136, 26, Disabled);
        Ground(pics, ListSymbol, 146, 160, 0);
        Ground(pics, Input, 350, InputHeight, 0);
        Ground(pics, Input, 350, InputHeight, InputFocused);
        Ground(pics, ThumbSymbol, 22, 60, 0);
        RowText(pics);
        pics.Get(Panel);
        foreach (int frame in (int[])[0, PressedFrame])
        {
            PlusSign(pics, frame);
            pics.Get(Emotion, frame);
            pics.Get(Emoticon, frame);
            pics.Get(Push, frame);
        }
        pics.Get(Favorite);
        pics.Get(Favorite, FavoriteOn);
        pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity);
        Lights(pics);
    }

    /// <summary>Asks for the bubble button's pictures, on a worker.</summary>
    public static void AskButton(NativePictures pics)
    {
        foreach (int frame in (int[])[ButtonSolid, ButtonPressed]) { ButtonGround(pics, frame); ButtonBubble(pics, frame); }
        NumberGround(pics);
    }

    static NativePicture Ground(NativePictures pics, string symbol, float w, float h, int frame) => pics.Stretch(symbol, w, h, "box", Unnamed, frame);
    static NativePicture ButtonGround(NativePictures pics, int frame) =>
        pics.Part(Button, "ground", Unnamed, frame, new Transform2D(0, new Vector2(ButtonSquash, 1), 0, Vector2.Zero), null, 1, 1);
    static NativePicture ButtonBubble(NativePictures pics, int frame) => pics.Part(Button, "bubble", Unnamed, frame, Transform2D.Identity, null, 3, 3);
    static NativePicture NumberGround(NativePictures pics) => pics.Part(Number, "badge", Unnamed, 0, Transform2D.Identity);
    static NativePicture RowText(NativePictures pics) => pics.Part(RowSymbol, "row", NoStrike, 0, Transform2D.Identity);
    static NativePicture PlusSign(NativePictures pics, int frame) => pics.Get(Plus, frame);

    /// <summary>The frame in which the new line's light is brightest.</summary>
    static int Lights(NativePictures pics) => ChatCanvas.Lights(pics, Blink).Bright;

    protected override void Make()
    {
        tabText = pics.Get(Tab).Texts[0];
        logText = pics.Get(Output).Texts[0];
        inputText = pics.Get(Input).Texts[0];
        rowText = RowText(pics).Texts[0];
        blinkBright = Lights(pics);

        strip = NewLayer();
        line = NewLayer();
        for (int i = 0; i < feed.Length; i++) feed[i] = NewLayer();
        panel = NewLayer();
        log = NewLayer();
        thumb = NewLayer();
        tabs = NewLayer();
        news = NewLayer();
        plus = NewLayer();
        labels = NewLayer();
        marks = NewLayer();
        counts = NewLayer();
        input = NewLayer();
        arrow = NewLayer();
        fields = NewLayer();
        target = NewLayer();
        buttons = NewLayer();
        preview = NewLayer();
        previewImage = NewLayer();
        listGround = NewLayer();
        rows = NewLayer();
        button = NewLayer();
        bubble = NewLayer();
        badge = NewLayer();
        number = NewLayer();
        RenderingServer.CanvasItemSetModulate(strip.Id, new Color(1, 1, 1, StripAlpha));
        RenderingServer.CanvasItemSetModulate(news.Id, new Color(1, 1, 1, NewAlpha));

        hint = chat.Localized("$s_keyboard_guide_enter");
        chat.Measure = label => { Styles(); return text.Width(tabStyle, label); };
        chat.Lay = html => { Styles(); return text.Rich(logStyle, html, (float)chat.LogRect.W, logBox); };
    }

    // ---- sizes

    /// <summary>The texts at the size the screen asks for. Made again only when that or the player's text size changes.</summary>
    void Styles()
    {
        float scale = (float)chat.Places.Scale;
        if (scale <= 0) scale = 1;
        if (lineStyle != null && styled == scale && styledText == chat.TextSize) return;
        (styled, styledText, s, k) = (scale, chat.TextSize, scale, (float)PhoneChatSizes.PreviewK * scale);
        lineStyle = Sized(logText, PhoneChatSizes.LineText);
        feedStyle = Sized(logText, PhoneChatSizes.FeedText).Outlined(Colors.Black, 2 * s);
        numberStyle = Sized(logText, NumberText);
        tabStyle = Sized(tabText, PhoneChatSizes.TabText);
        rowStyle = Sized(rowText, PhoneChatSizes.TabText);
        fieldStyle = Sized(inputText, PhoneChatSizes.LogText);
        var own = StyleOf(logText);
        logStyle = own.Scaled(chat.TextSize / 16f);

        foreach (var l in (DrawLayer[])[panel, tabs, news, plus, arrow, buttons, preview, listGround]) ScaleLayer(l, k);
        ScaleLayer(input, (float)PhoneChatSizes.Input / InputHeight * s);
        ScaleLayer(thumb, ThumbK * s);
        foreach (var l in (DrawLayer[])[strip, button]) ScaleLayer(l, ClosedK * s);
        foreach (var l in (DrawLayer[])[bubble, badge, marks]) ScaleLayer(l, BubbleK * s);
    }

    // a movie's text at a size of the plan, larger when the player asks for larger texts
    PaintStyle Sized(PictureText t, double pixels)
    {
        var own = StyleOf(t);
        return own.Scaled((float)pixels * s / t.Style.Size);
    }

    static void ScaleLayer(DrawLayer l, float to) => RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, new Vector2(to, to), 0, Vector2.Zero));

    static Rect2 R(in ChatRect r) => new((float)r.X, (float)r.Y, (float)r.W, (float)r.H);
    static Vector2 Middle(in ChatRect r) => new((float)(r.X + r.W / 2), (float)(r.Y + r.H / 2));
    static Rect2 Over(Rect2 r, float by) => new(r.Position / by, r.Size / by);

    // a symbol's ground as large as a place, on a layer scaled by "by"
    void Ground(DrawLayer l, float by, string symbol, in ChatRect r, int frame) =>
        DrawPicture(l, Ground(pics, symbol, (float)r.W / by, (float)r.H / by, frame), new Vector2((float)r.X, (float)r.Y) / by);

    static void Centred(DrawLayer l, float by, NativePicture p, Vector2 middle) => DrawPicture(l, p, middle / by - p.Bounds.GetCenter());

    // ---- texts

    /// <summary>One line whose capitals stand in the middle of <paramref name="middle"/>, from <paramref name="x"/>.</summary>
    void Line(Rid ci, DrawLayer l, PaintStyle style, string what, float x, float middle, Color color)
    {
        if (string.IsNullOrEmpty(what)) return;
        float top = middle + Capitals(style.FontClass) * style.Size / 2 - assets.AscentRatio(style.FontClass) * style.Size - 2;
        var field = new Rect2(x - 2, top, text.Width(style, what) + 4, assets.LineRatios(style.FontClass).Height * style.Size + 4);
        text.Draw(ci, style, what, field, Vector2.Zero, Vector2.One, color, l.Pages);
    }

    void Line(DrawLayer l, PaintStyle style, string what, float x, float middle, Color color) => Line(l.Id, l, style, what, x, middle, color);

    void CentredLine(Rid ci, DrawLayer l, PaintStyle style, string what, Vector2 middle, float room, Color color)
    {
        what = Within(style, what, room);
        Line(ci, l, style, what, middle.X - text.Width(style, what) / 2, middle.Y, color);
    }

    /// <summary>The height of a capital over the font's size, measured once for a font.</summary>
    float Capitals(string font)
    {
        if (capitals.TryGetValue(font, out float ratio)) return ratio;
        ratio = 0.7f;
        var ts = TextServerManager.GetPrimaryInterface();
        if (assets.FontFor(font) is { } f && f.GetRids() is { Count: > 0 } rids)
        {
            const int At = 64;
            var size = new Vector2I(At, 0);
            long glyph = ts.FontGetGlyphIndex(rids[0], At, 'H', 0);
            ts.FontRenderGlyph(rids[0], size, glyph);
            float up = -ts.FontGetGlyphOffset(rids[0], size, glyph).Y / At;
            if (up is > 0.4f and < 1) ratio = up;
        }
        return capitals[font] = ratio;
    }

    /// <summary>The text, or as much of it as has room with "..." after it.</summary>
    string Within(PaintStyle style, string what, float room)
    {
        const string More = "...";
        if (string.IsNullOrEmpty(what) || text.Width(style, what) <= room) return what;
        var pens = text.Pens(style, what);
        float left = room - text.Width(style, More);
        int n = what.Length;
        while (n > 0 && pens[n] > left) n--;
        if (n > 0 && n < what.Length && char.IsLowSurrogate(what[n])) n--;
        return what[..n].TrimEnd() + More;
    }

    static Color Rgb(uint c) => Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    static Color ColorOf(object rgb, Color otherwise) => rgb switch { uint u => Rgb(u), int i => Rgb((uint)i), double d => Rgb((uint)d), _ => otherwise };

    // ---- what is drawn again

    protected override void Fill()
    {
        var dirty = chat.TakeDirty();
        if (dirty == PhoneChatDirty.All) lineStyle = null;      // the text size option may have changed
        Styles();
        if (dirty == PhoneChatDirty.All)
        {
            capitals.Clear();
            chat.MeasureTabs();
            for (int i = 0; i < chat.PageCount; i++) chat.Page(i).Log.Again();
            chat.TakeDirty();       // the two above only ask for what is drawn now
        }
        if ((dirty & PhoneChatDirty.Closed) != 0) { DrawStrip(); DrawButton(); }
        if ((dirty & PhoneChatDirty.Feed) != 0) DrawFeed();
        if ((dirty & (PhoneChatDirty.Feed | PhoneChatDirty.FeedAlpha)) != 0) FadeFeed();
        if ((dirty & PhoneChatDirty.Frame) != 0) DrawPanel();
        if ((dirty & PhoneChatDirty.Tabs) != 0) DrawTabs();
        if ((dirty & PhoneChatDirty.Log) != 0) DrawLog();
        if ((dirty & PhoneChatDirty.Input) != 0) { DrawInput(); DrawTarget(); DrawButtons(); }
        if ((dirty & PhoneChatDirty.Preview) != 0) DrawPreview();
        if ((dirty & PhoneChatDirty.List) != 0) DrawList();
        SyncFields(dirty == PhoneChatDirty.All);
        if (!groupDrawn) { groupDrawn = true; groupArt.Drawn(); }
        if (group.Broken is { } what && !groupClosed) Callable.From(() => refused?.Invoke(what)).CallDeferred();
    }

    // ---- closed

    void DrawStrip()
    {
        strip.Clear();
        line.Clear();
        if (chat.IsOpen || chat.StripRect.W <= 0) return;
        var r = chat.StripRect;
        float by = ClosedK * s, pad = (float)PhoneChatSizes.StripPad * s;
        DrawPicture(strip, pics.Stretch(Panel, (float)r.W / by, (float)r.H / by), new Vector2((float)r.X, (float)r.Y) / by);
        Line(line, lineStyle, Within(lineStyle, chat.Latest, (float)r.W - 2 * pad), (float)r.X + pad, Middle(r).Y, Rgb(chat.LatestColor));
    }

    void DrawButton()
    {
        button.Clear();
        bubble.Clear();
        badge.Clear();
        number.Clear();
        var r = chat.BubbleDrawn;
        if (r.W <= 0) return;
        int frame = chat.Down(PhoneChatPiece.Bubble) ? ButtonPressed : ButtonSolid;
        Centred(button, ClosedK * s, ButtonGround(group, frame), Middle(r));
        Centred(bubble, BubbleK * s, ButtonBubble(group, frame), Middle(r));
        if (chat.Unread <= 0) return;
        // over the button's upper outer corner, a little beyond it
        var ground = NumberGround(group);
        float size = IconSize * BubbleK * s;
        var middle = new Vector2((float)r.X - 0.35f * size + size / 2, (float)r.Y - 0.2f * size + size / 2);
        Centred(badge, BubbleK * s, ground, middle);
        CentredLine(number.Id, number, numberStyle, Count(chat.Unread), middle, size, Colors.White);
    }

    static string Count(int unread) => unread > 99 ? "99" : unread.ToString();

    void DrawFeed()
    {
        var r = chat.Places.Feed;
        for (int i = 0; i < feed.Length; i++)
        {
            feed[i].Clear();
            if (!chat.FeedShown || r.W <= 0 || chat.FeedText(i) is not { Length: > 0 } what) continue;
            float edge = 2 * s, step = (float)PhoneChatSizes.FeedStep * s;
            what = Within(feedStyle, what, (float)r.W - 2 * edge);
            float x = chat.Places.RightHanded ? (float)r.X + edge : (float)r.Right - edge - text.Width(feedStyle, what);
            Line(feed[i], feedStyle, what, x, (float)r.Bottom - step * (feed.Length - i - 0.5f), Rgb(chat.FeedColor(i)));
        }
    }

    void FadeFeed()
    {
        for (int i = 0; i < feed.Length; i++) RenderingServer.CanvasItemSetModulate(feed[i].Id, new Color(1, 1, 1, (float)chat.FeedAlpha(i)));
    }

    // ---- open: the window

    void DrawPanel()
    {
        panel.Clear();
        if (!chat.IsOpen || chat.Shown == null) return;
        var r = chat.PanelRect;
        DrawPicture(panel, pics.Stretch(Panel, (float)r.W / k, (float)r.H / k), new Vector2((float)r.X, (float)r.Y) / k);
        RenderingServer.CanvasItemSetModulate(panel.Id, new Color(1, 1, 1, PanelLeast + PanelMore * (float)chat.GroundAlpha));
    }

    void DrawTabs()
    {
        tabs.Clear();
        news.Clear();
        plus.Clear();
        labels.Clear();
        marks.Clear();
        counts.Clear();
        if (!chat.IsOpen) return;
        var row = chat.TabsRect;
        float height = (float)PhoneChatSizes.Tab * s, inset = NewInset * s;
        int down = chat.Down(PhoneChatPiece.Plus) ? PressedFrame : 0;
        var add = new ChatRect(chat.PlusRect.X + PhoneChatSizes.PlusX * s, chat.PlusRect.Bottom - height, (PhoneChatSizes.TabStart - PhoneChatSizes.PlusX - PhoneChatSizes.TabGap) * s, height);
        Ground(plus, k, Tab, add, down);
        Centred(plus, k, PlusSign(pics, down), Middle(add));

        var cut = Over(R(row), k);
        Rid grounds = default, lights = default, badges = default, numbers = default, names = labels.Cut(R(row));
        grounds = tabs.Cut(cut);
        for (int i = 0; i < chat.TabCount; i++)
        {
            var r = chat.TabRect(i);
            if (r.Right <= row.X || r.X >= row.Right) continue;
            bool chosen = i == chat.SelectedTab, marked = chat.TabMarked(i);
            int frame = (chat.Down(PhoneChatPiece.Tab, i) ? PressedFrame : 0) + (chosen ? SelectedFrames : 0);
            DrawIn(grounds, Ground(pics, Tab, (float)r.W / k, (float)r.H / k, frame), new Vector2((float)r.X, (float)r.Y) / k);
            if (marked)
            {
                if (!lights.IsValid) lights = news.Cut(cut);
                DrawIn(lights, pics.Stretch(Blink, ((float)r.W - 2 * inset) / k, ((float)r.H - 2 * inset) / k, "", null, blinkBright),
                    new Vector2((float)r.X + inset, (float)r.Y + inset) / k);
                // the light alone is lost over a light floor: the closed button's badge in the tab's corner, with a group's count
                float by = BubbleK * s, size = IconSize * by;
                var ground = NumberGround(group);
                var middle = new Vector2((float)r.Right - inset - size / 2, (float)r.Y + inset + size / 2);
                if (!badges.IsValid) (badges, numbers) = (marks.Cut(Over(R(row), by)), counts.Cut(R(row)));
                DrawIn(badges, ground, middle / by - ground.Bounds.GetCenter());
                if (chat.TabUnread(i) is > 0 and var unread) CentredLine(numbers, counts, numberStyle, Count(unread), middle, size, Colors.White);
            }
            CentredLine(names, labels, tabStyle, chat.TabLabel(i), Middle(r), (float)r.W - 2 * inset, chosen || marked ? Colors.White : LabelOff);
        }
    }

    static void DrawIn(Rid cut, NativePicture p, Vector2 at) => p.Draw(cut, at, Colors.White);

    void DrawLog()
    {
        log.Clear();
        thumb.Clear();
        if (!chat.LogShown || chat.Shown is not { } page) return;
        var list = page.Log;
        var r = chat.LogRect;
        if (list.Count > 0)
        {
            var cut = log.Cut(R(r));
            double y = list.FirstOffset;
            for (int i = list.FirstEntry; i < list.Count && y < list.Room; i++)
            {
                if (list[i] is not RichText block) continue;
                text.Draw(cut, logStyle, block, new Rect2((float)r.X, (float)(r.Y + y), (float)r.W, block.Height + 4), Vector2.Zero, logStyle.Color, log.Pages);
                y += block.Advance;
            }
        }
        if (chat.ThumbRect.H > 0) Ground(thumb, ThumbK * s, ThumbSymbol, chat.ThumbRect, 0);
    }

    // ---- open: the input row

    void DrawInput()
    {
        input.Clear();
        arrow.Clear();
        inputLit = chat.IsOpen && chat.Shown is { InputFocused: true };
        if (!chat.IsOpen) return;
        Ground(input, (float)PhoneChatSizes.Input / InputHeight * s, Input, chat.InputRect, inputLit ? InputFocused : 0);
        // the picture's left end is the arrow, the rest its caption's ground
        bool listed = chat.List is PhoneChatList.Targets or PhoneChatList.GroupMenu;
        int frame = (chat.Down(PhoneChatPiece.Target) ? PressedFrame : 0) + (listed ? SelectedFrames : 0);
        var at = new Vector2((float)chat.InputRect.X + ArrowX * s, Middle(chat.InputRect).Y - ArrowSize * k / 2) / k;
        DrawIn(arrow.Cut(new Rect2(at, ArrowSize, ArrowSize)), Ground(pics, Subject, 90, ArrowSize, listed && frame == SelectedFrames + PressedFrame ? SelectedFrames : frame), at);
    }

    void DrawTarget()
    {
        target.Clear();
        if (!chat.IsOpen || chat.Shown is not { } page) return;
        string label = null;
        var color = Colors.White;
        if (page is PhoneTalkPage talk) { if (talk.Chosen is { } row) (label, color) = (row.Label, ColorOf(row.Color, Colors.White)); }
        else label = page.ShownLabel(0);
        float left = (float)chat.InputRect.X + ArrowX * s + ArrowSize * k, right = (float)chat.InputRect.X + (float)PhoneChatSizes.Split * s;
        CentredLine(target.Id, target, tabStyle, label, new Vector2((left + right) / 2, Middle(chat.InputRect).Y), right - left - 16 * s, color);
    }

    void DrawButtons()
    {
        buttons.Clear();
        if (!chat.IsOpen) return;
        float y = Middle(chat.InputRect).Y;
        IconAt(Emotion, PhoneChatPiece.Emotion, chat.EmotionRect, y);
        if (chat.EmoticonOffered) IconAt(Emoticon, PhoneChatPiece.Emoticon, chat.EmoticonRect, y);
    }

    void IconAt(string symbol, PhoneChatPiece part, in ChatRect r, float y)
    {
        var p = pics.Get(symbol, chat.Down(part) ? PressedFrame : 0);
        var size = p.Bounds.Size;
        float by = k * RightIcon / Math.Max(1, Math.Max(size.X, size.Y));
        // the two pictures are not equally large in the art; they stand equally large in the row
        if (Math.Abs(by - k) < 0.01f) { Centred(buttons, k, p, new Vector2(Middle(r).X, y)); return; }
        Centred(buttons, k, pics.Get(symbol, chat.Down(part) ? PressedFrame : 0, new Transform2D(0, new Vector2(by / k, by / k), 0, Vector2.Zero)), new Vector2(Middle(r).X, y));
    }

    // ---- lists

    void DrawList()
    {
        listGround.Clear();
        rows.Clear();
        if (!chat.IsOpen || chat.List == PhoneChatList.None || chat.RowCount == 0) return;
        Ground(listGround, k, ListSymbol, chat.ListRect, 0);
        // a list with more rows than room shows a part of them
        Rid grounds = listGround.Cut(Over(R(chat.ListRect), k)), lines = rows.Cut(R(chat.ListRect));
        float pad = RowPad * s;
        for (int i = 0; i < chat.RowCount; i++)
        {
            var row = chat.Row(i);
            var r = chat.RowRect(i);
            if (r.Bottom <= chat.ListRect.Y || r.Y >= chat.ListRect.Bottom) continue;
            bool chosen = chat.RowChosen(i);
            int frame = !row.On ? Disabled : (chat.Down(PhoneChatPiece.Row, i) ? PressedFrame : 0) + (chosen ? SelectedFrames : 0);
            DrawIn(grounds, Ground(pics, RowSymbol, (float)r.W / k, (float)r.H / k, frame), new Vector2((float)r.X, (float)r.Y) / k);
            var color = !row.On ? LabelOff : ColorOf(row.Color, chosen ? ChosenColor : Colors.White);
            float x = (float)r.X + pad, y = Middle(r).Y, end = (float)r.Right - pad;
            if (chat.List == PhoneChatList.Targets)
            {
                if (row.Icon is { Length: > 0 } sign) DrawSign(lines, $"<img src='{sign}' width='20' height='18'>", x, r);
                x += 26 * rowStyle.Size / PictureText;      // every name starts at one place, with a megaphone or without
                if (row.Detail is { Length: > 0 } price)
                {
                    float gem = 22 * rowStyle.Size / PictureText;
                    DrawSign(lines, "<img src='export_common_icon_merat'>", end - gem, r);
                    end -= gem + 8 * s + text.Width(rowStyle, price);
                    Line(lines, rows, rowStyle, price, end, y, Colors.White);
                    end -= pad;
                }
            }
            else
            {
                if (row.Icon is { Length: > 0 } picture)
                {
                    float size = (float)r.H - 2 * pad;
                    if (image(picture) is { } face)
                    {
                        RenderingServer.CanvasItemAddTextureRect(lines, new Rect2(x, y - size / 2, size, size), face.GetRid());
                        rows.Pages.Add(face);
                    }
                    else { late = true; lateTime = 0; }
                    x += size + pad;
                }
                if (row.Detail is { Length: > 0 } detail)
                {
                    end -= text.Width(rowStyle, detail);
                    Line(lines, rows, rowStyle, detail, end, y, color);
                    end -= pad;
                }
            }
            Line(lines, rows, rowStyle, Within(rowStyle, row.Label, end - x), x, y, color);
        }
    }

    // one of the client's inline pictures, in the middle of its row
    void DrawSign(Rid ci, string html, float x, in ChatRect row)
    {
        var sign = text.Rich(rowStyle, html, 0, rowBox);
        text.Draw(ci, rowStyle, sign, new Rect2(x - 2, Middle(row).Y - sign.Height / 2 - 2, sign.Width + 4, sign.Height + 4), Vector2.Zero, Colors.White, rows.Pages, HorizontalAlignment.Left);
    }

    // ---- the emoticon that is about to be sent

    void DrawPreview()
    {
        preview.Clear();
        previewImage.Clear();
        if (!chat.IsOpen || chat.Shown is not { EmoticonPreviewOpen: true } page) return;
        var at = new Vector2((float)chat.PreviewRect.X, (float)chat.PreviewRect.Y) / k;
        DrawPicture(preview, pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity), at);
        DrawPicture(preview, pics.Get(Favorite, page.Emoticon.Favorite ? FavoriteOn : 0), at + new Vector2(7, 7));
        // its shape lies 3 units inside the symbol
        DrawPicture(preview, pics.Get(Push, chat.Down(PhoneChatPiece.PreviewPush) ? PressedFrame : 0), at + new Vector2(117 - 3, 66 - 3));
        DrawPreviewImage(page, at);
    }

    void DrawPreviewImage(PhoneChatPage page, Vector2 at)
    {
        if (page.Emoticon.ImagePath is not { Length: > 0 } path) return;
        if (image(path) is not { } icon) { late = true; lateTime = 0; return; }
        RenderingServer.CanvasItemAddTextureRect(previewImage.Id, new Rect2((at + new Vector2(44, 18)) * k, new Vector2(55, 55) * k), icon.GetRid());
        previewImage.Pages.Add(icon);
    }

    // ---- the input lines

    /// <summary>One view for each page's field, made when the page is first shown; those of pages that left go.</summary>
    void SyncFields(bool again)
    {
        for (int i = pageFields.Length - 1; i >= 0; i--)
        {
            if (Has(pageFields[i].Page) && pageFields[i].View.Field == pageFields[i].Page.Field) continue;
            pageFields[i].Free();
            pageFields = [.. pageFields[..i], .. pageFields[(i + 1)..]];
        }
        var shown = chat.IsOpen ? chat.Shown : null;
        if (shown?.Field != null && FieldOf(shown) == null)
        {
            var holder = new DrawLayer(fields.Id, pageFields.Length);
            pageFields = [.. pageFields, new PageField { Page = shown, Holder = holder, View = new NativeFieldView(this, holder.Id, 0, text, shown.Field), Shown = true }];
        }
        foreach (var f in pageFields)
        {
            bool now = f.Page == shown;
            if (now != f.Shown) RenderingServer.CanvasItemSetVisible(f.Holder.Id, f.Shown = now);
            if (!now) continue;
            var r = chat.TextRect;
            float height = assets.LineRatios(fieldStyle.FontClass).Height * fieldStyle.Size;
            // the capitals of the typed line stand in the middle of the row, as its label's do
            float top = Middle(chat.InputRect).Y + Capitals(fieldStyle.FontClass) * fieldStyle.Size / 2 - assets.AscentRatio(fieldStyle.FontClass) * fieldStyle.Size - 2;
            f.View.Place(fieldStyle, new Rect2((float)r.X - 2, top, (float)r.W + 4, height + 4), height);
            f.View.Hint(hint, HintColor);
            if (again) f.View.Again();
        }
    }

    bool Has(PhoneChatPage page)
    {
        for (int i = 0; i < chat.PageCount; i++) if (chat.Page(i) == page) return true;
        return false;
    }

    PageField FieldOf(PhoneChatPage page)
    {
        foreach (var f in pageFields) if (f.Page == page) return f;
        return null;
    }

    // ---- every frame

    protected override bool Moves => chat.IsOpen;       // the caret, and what the input method composes

    protected override void Move(double delta)
    {
        if (chat.Shown is not { } page) return;
        FieldOf(page)?.View.Frame(delta);
        if (inputLit != page.InputFocused) DrawInput();
        if (late && (lateTime += delta) >= LateStep) { (late, lateTime) = (false, 0); DrawPreview(); DrawList(); }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && !groupClosed)
        {
            groupClosed = true;
            foreach (var f in pageFields) f.Free();
            pageFields = [];
            chat.Lay = null;
            chat.Measure = null;
            groupArt.Closed();
        }
        base._Notification(what);
    }
}
