using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The chat window drawn natively: the picture of <see cref="ChatWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// Every box is a picture of the movie stretched through its own grid, so a wider window keeps its corners. The log is drawn
/// from the lines in sight only, cut at the log's room.
/// </summary>
public sealed partial class ChatCanvas : NativeWindowCanvas
{
    public const string Movie = "uimessengerdialog";

    const string Dialog = "messenger_dialog", Tab = "messenger_rclickDropdown", Row = "messenger_listrenderer", List = "messenger_scrollingList";
    const string Panel = Dialog + "/m_panel", Input = Dialog + "/m_textInput", Output = Dialog + "/m_textOutput", Subject = Dialog + "/m_subject";
    const string Emotion = Dialog + "/m_emotion", Emoticon = Dialog + "/m_chatEmoticonOpen", Resize = Dialog + "/m_resize", Plus = Dialog + "/m_additive";
    const string ScrollUp = "btn_chat_scroll_up", ScrollDown = "btn_chat_scroll_down", ScrollThumb = "btn_chat_scrollbar";
    const string Preview = "chat_emoticon_preview", Favorite = "chat_emoticon_preview_favorite_button", Push = "btn_push_chat_emoticon";
    const string Effect = "SuperChatEff", Blink = "export_messenger_alime";
    static readonly string[] MenuRowSymbols = { "gamemenu_listrenderer_top", "gamemenu_listrenderer_bottom" };
    static readonly string[] States = { "up", "over", "down" };
    static readonly string[] MenuKeys = { "$messenger_tab_setting", "$messenger_tab_delete" };

    /// <summary>The frames of a state; a chosen tab's or row's start 40 later.</summary>
    const int StateStep = 10, SelectedFrames = 40, Disabled = 30, InputFocused = 10, FavoriteOn = 40, SubjectOver = 69;
    const double LateStep = 0.5;

    static readonly StringName NodeName = "ChatCanvas";
    static readonly Color StrikeColor = Colors.White;
    static readonly Func<string, string, bool> Unnamed = (name, _) => string.IsNullOrEmpty(name);
    // the line through a price is a plain filled shape, which is no picture: it is drawn as a rectangle
    static readonly Func<string, string, bool> NoStrike = (name, _) => name != "m_strike";

    readonly ChatWindow win;
    readonly Func<HtmlImage, TextNode.ImageBox> box;

    DrawLayer panel, log, scroll, tabs, blink, input, subject, effect, buttons, preview, previewImage, targets, menu, held;
    readonly Part[] menuRows = new Part[ChatWindow.MenuRows];
    Part grip;
    NativeFieldView field;
    PictureText logText, inputText;
    PaintStyle logStyle;
    float[] effectLight, blinkLight;
    int effectBright, blinkBright, effectFrame = -1, blinkFrame = -1;
    double effectTime, blinkTime, lateTime;
    bool effectOn, blinkOn, imageLate, inputLit;

    public ChatCanvas(ChatWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        Name = NodeName;
        win = host.Window;
        string home = pics.MovieOf(Dialog);
        box = im => TextNode.BoxOf(this.assets, home, Movie, im);
    }

    /// <summary>What the window shows at its first size, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Fitted(Dialog, "m_panel", 0, PanelSize(ChatWindow.BaseWidth, ChatWindow.BaseHeight));
        foreach (string symbol in new[] { ScrollUp, ScrollDown, ScrollThumb, Emotion, Emoticon, Plus, Push, Subject, Tab })
            for (int state = 0; state < 3; state++) pics.Get(symbol, state * StateStep);
        foreach (string symbol in new[] { Resize, MenuRowSymbols[0], MenuRowSymbols[1] })
            foreach (string state in States)
            {
                var (first, end) = pics.State(symbol, state);
                for (int f = first; f <= end; f++) pics.Get(symbol, f);
            }
        for (int state = 0; state < 3; state++) RowPicture(pics, state * StateStep);
        for (int frame = SelectedFrames; frame < 80; frame += StateStep)
        {
            pics.Get(Subject, frame);
            pics.Get(Tab, frame);
            RowPicture(pics, frame);
        }
        pics.Get(Input);
        pics.Get(Input, InputFocused);
        pics.Get(Output);
        pics.Get(List);
        pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity);
        pics.Get(Favorite);
        pics.Get(Favorite, FavoriteOn);
        foreach (string symbol in new[] { Effect, Blink })
            for (int f = pics.Timeline(symbol).Frames - 1; f >= 0; f--) pics.Get(symbol, f);
    }

    static NativePicture RowPicture(NativePictures pics, int frame) => pics.Part(Row, "row", NoStrike, frame, Transform2D.Identity);

    static Vector2 PanelSize(double width, double height) => new((float)(width - 3.8), (float)(height - 58));

    // ---- layers, back to front

    protected override void Make()
    {
        logText = pics.Get(Output).Texts[0];
        inputText = pics.Get(Input).Texts[0];
        (effectLight, effectBright) = Lights(pics, Effect);
        (blinkLight, blinkBright) = Lights(pics, Blink);

        panel = NewLayer();
        log = NewLayer();
        scroll = NewLayer();
        grip = NewPart(Resize, 0, p => DrawPicture(p.Layer, pics.Get(Resize, p.Frame), At(win.ResizeRect)));
        tabs = NewLayer();
        blink = NewLayer();
        input = NewLayer();
        field = new NativeFieldView(this, NewLayer().Id, 0, text, win.Field);
        subject = NewLayer();
        effect = NewLayer();
        buttons = NewLayer();
        preview = NewLayer();
        previewImage = NewLayer();
        targets = NewLayer();
        menu = NewLayer();
        for (int i = 0; i < menuRows.Length; i++) menuRows[i] = NewPart(MenuRowSymbols[i], i, DrawMenuRow);
        held = NewLayer();

        win.Log.Lay = html => text.Rich(logStyle ??= StyleOf(logText), html, (float)win.LogRect.W, box);
    }

    /// <summary>How bright each frame of a pulsing light is, and its brightest one, whose picture stands for all of them.</summary>
    internal static (float[] Light, int Bright) Lights(NativePictures pics, string symbol)
    {
        var light = new float[Math.Max(1, pics.Timeline(symbol).Frames)];
        int bright = 0;
        for (int f = 0; f < light.Length; f++)
        {
            var quads = pics.Get(symbol, f).Quads;
            light[f] = quads.Count > 0 ? quads[0].Mul.A : 0;
            if (light[f] > light[bright]) bright = f;
        }
        float most = Math.Max(light[bright], 0.001f);
        for (int f = 0; f < light.Length; f++) light[f] /= most;
        return (light, bright);
    }

    protected override void Fill()
    {
        var dirty = win.TakeDirty();
        if (dirty == ChatDirty.All) Styles();
        if ((dirty & ChatDirty.Frame) != 0) { DrawPanel(); Show(grip, States[win.StateOf(ChatPart.Resize)]); }
        if ((dirty & ChatDirty.Alpha) != 0) RenderingServer.CanvasItemSetModulate(panel.Id, new Color(1, 1, 1, (float)win.Alpha));
        if ((dirty & ChatDirty.Tabs) != 0) DrawTabs();
        if ((dirty & ChatDirty.Log) != 0) DrawLog();
        if ((dirty & ChatDirty.Scroll) != 0) DrawScroll();
        if ((dirty & ChatDirty.Buttons) != 0) { DrawInput(); DrawButtons(); }
        if ((dirty & (ChatDirty.Targets | ChatDirty.Buttons)) != 0) DrawSubject();
        if ((dirty & ChatDirty.Targets) != 0) DrawTargets();
        if ((dirty & ChatDirty.Menu) != 0) DrawMenu();
        if ((dirty & ChatDirty.Preview) != 0) DrawPreview();
        if ((dirty & ChatDirty.Effect) != 0) DrawEffect();
    }

    /// <summary>Everything is drawn again: also what the text's size and font place.</summary>
    void Styles()
    {
        logStyle = StyleOf(logText);
        win.Log.Again();
        var r = win.FieldRect;
        var fieldStyle = StyleOf(inputText);
        field.Place(fieldStyle, R(r), assets.LineRatios(fieldStyle.FontClass).Height * fieldStyle.Size);
        field.Again();
        win.TakeDirty();        // the two above only ask for what is drawn now
    }

    static Rect2 R(in ChatRect r) => new((float)r.X, (float)r.Y, (float)r.W, (float)r.H);
    static Vector2 At(in ChatRect r) => new((float)r.X, (float)r.Y);

    int Frame(ChatPart part, int index = 0) => win.StateOf(part, index) * StateStep;

    // a symbol's ground without its text, as wide and high as a place
    void Ground(DrawLayer l, string symbol, in ChatRect r, int frame) =>
        DrawPicture(l, pics.Stretch(symbol, (float)r.W, (float)r.H, "box", Unnamed, frame), At(r));

    // ---- the window

    void DrawPanel()
    {
        panel.Clear();
        var ground = pics.Fitted(Dialog, "m_panel", 0, PanelSize(win.Width, win.Height));
        // the window's darkness replaces the one the picture is placed with
        float own = ground.Quads.Count > 0 && ground.Quads[0].Mul.A > 0 ? ground.Quads[0].Mul.A : 1;
        ground.Draw(panel.Id, At(win.Panel), new Color(1, 1, 1, 1 / own));
    }

    PictureText TabText(int frame)
    {
        var texts = pics.Get(Tab, frame).Texts;
        return texts.Count > 0 ? texts[0] : pics.Get(Tab).Texts[0];
    }

    void DrawTabs()
    {
        tabs.Clear();
        blink.Clear();
        held.Clear();
        if (win.Additive) DrawPicture(tabs, pics.Get(Plus, Frame(ChatPart.Additive)), At(win.AdditiveRect));
        bool any = false;
        for (int i = 0; i < win.TabCount; i++)
        {
            var r = win.TabRect(i);
            if (r.W <= 0) continue;
            int frame = Frame(ChatPart.Tab, i) + (i == win.SelectedTab ? SelectedFrames : 0);
            DrawTab(tabs, r, frame, win.ShownLabel(i));
            if (!win.Blinks(i)) continue;
            any = true;
            DrawPicture(blink, pics.Stretch(Blink, (float)r.W, (float)r.H, "", null, blinkBright), At(r));
        }
        if (any != blinkOn) (blinkOn, blinkTime, blinkFrame) = (any, 0, -1);
        if (win.TabOut) DrawTab(held, new ChatRect(0, 0, win.TabRect(win.SelectedTab).W, ChatWindow.TabHeight), SelectedFrames, win.ShownLabel(win.SelectedTab));
    }

    void DrawTab(DrawLayer l, in ChatRect r, int frame, string label)
    {
        Ground(l, Tab, r, frame);
        var t = TabText(frame);
        DrawTextWithin(l, Across(t, r), label, Vector2.Zero, (float)r.W - 4);
    }

    /// <summary>A centred text over the whole width of a place, at its own height in it.</summary>
    static PictureText Across(PictureText t, in ChatRect r) =>
        t with { Rect = new Rect2((float)r.X, (float)r.Y + t.Rect.Position.Y, (float)r.W, t.Rect.Size.Y) };

    // ---- the log

    void DrawLog()
    {
        log.Clear();
        var list = win.Log;
        if (list.Count == 0 || logStyle == null) return;
        var r = win.LogRect;
        var cut = log.Cut(R(r with { H = Math.Min(r.H, list.RowsEnd + 4) }));     // a row that is not whole in sight is not drawn
        double y = list.FirstOffset;
        for (int i = list.FirstEntry; i < list.Count && y < list.Room; i++)
        {
            if (list[i] is not RichText block) continue;
            text.Draw(cut, logStyle, block, new Rect2((float)r.X, (float)(r.Y + y), (float)r.W, block.Height + 4), Vector2.Zero, logStyle.Color, log.Pages, partOfMore: true);
            y += block.Advance;
        }
    }

    void DrawScroll()
    {
        scroll.Clear();
        var bar = win.Log.Scroll;
        var r = win.ScrollRect;
        float x = (float)r.X;
        // the original keeps its track unseen, and an arrow that leads nowhere is grey
        DrawPicture(scroll, pics.Get(ScrollUp, bar.First > 0 ? Frame(ChatPart.ScrollUp) : Disabled), new Vector2(x, (float)r.Y));
        DrawPicture(scroll, pics.Get(ScrollDown, bar.First < bar.Last ? Frame(ChatPart.ScrollDown) : Disabled), new Vector2(x, (float)(r.Bottom - ChatWindow.ScrollArrow)));
        if (bar.Last > 0) Ground(scroll, ScrollThumb, new ChatRect(r.X, bar.ThumbY, r.W, bar.ThumbHeight), Frame(ChatPart.ScrollThumb));
    }

    // ---- the input bar

    void DrawInput()
    {
        input.Clear();
        inputLit = win.InputFocused;
        Ground(input, Input, win.InputRect, inputLit ? InputFocused : 0);
    }

    void DrawButtons()
    {
        buttons.Clear();
        DrawPicture(buttons, pics.Get(Emotion, Frame(ChatPart.Emotion)), At(win.EmotionRect));
        if (win.EmoticonOffered) Ground(buttons, Emoticon, win.EmoticonRect, Frame(ChatPart.Emoticon));
    }

    void DrawSubject()
    {
        subject.Clear();
        int state = win.StateOf(ChatPart.Subject, 0);
        int frame = !win.TargetsOpen ? state * StateStep : state == 0 ? SelectedFrames : SubjectOver + state - 1;
        Ground(subject, Subject, win.SubjectRect, frame);
        if (win.Chosen is not { } row) return;
        var t = pics.Get(Subject).Texts[0] with { Rect = R(win.SubjectText) };
        DrawText(subject, t, row.Label, Vector2.Zero, ColorOf(row.Color, t.Style.Color));
    }

    static Color ColorOf(object rgb, Color otherwise) =>
        rgb is null ? otherwise : Color.Color8((byte)(ToRgb(rgb) >> 16), (byte)(ToRgb(rgb) >> 8), (byte)ToRgb(rgb));
    static uint ToRgb(object v) => v switch { uint u => u, int i => (uint)i, double d => (uint)d, _ => 0xffffff };

    void DrawEffect()
    {
        effect.Clear();
        if (win.SuperEffect != effectOn) (effectOn, effectTime, effectFrame) = (win.SuperEffect, 0, -1);
        if (effectOn) DrawPicture(effect, pics.Stretch(Effect, (float)win.EffectRect.W, (float)win.EffectRect.H, "", null, effectBright), At(win.EffectRect));
    }

    // ---- lists

    void DrawTargets()
    {
        targets.Clear();
        if (!win.TargetsOpen) return;
        Ground(targets, List, win.ListRect, 0);
        for (int i = 0; i < win.ShownTargets; i++)
        {
            ref readonly var row = ref win.Target(i);
            var r = win.TargetRect(i);
            int frame = Frame(ChatPart.TargetRow, i) + (i == win.SelectedTarget ? SelectedFrames : 0);
            Ground(targets, Row, r, frame);
            var texts = RowPicture(pics, frame).Texts;
            var t = Across(texts.Count > 0 ? texts[0] : RowPicture(pics, 0).Texts[0], r);
            var color = ColorOf(row.Color, t.Style.Color);
            if (row.Frame is null && row.Icon is null) { DrawText(targets, t, row.Label, Vector2.Zero, color); continue; }
            var style = StyleOf(t);
            var line = text.Rich(style, TargetHtml(row, color), t.Rect.Size.X, box);
            text.Draw(targets.Id, style, line, t.Rect, t.Start, style.Color, targets.Pages);
            if (line.SpanOf(FullPrice) is not { } price) continue;
            float left = t.Rect.Position.X + 2 + (t.Rect.Size.X - 4 - line.Width) / 2 + price.X;
            RenderingServer.CanvasItemAddRect(targets.Id, new Rect2(left - 3, (float)r.Y + 11, price.Y - price.X + 6, 2), StrikeColor);
        }
    }

    // a channel with a megaphone: the picture, the name in the channel's colour, then what a line costs. A lowered price has the
    // full one before it, small, grey and crossed out.
    static string TargetHtml(in ChatTargetRow row, Color color)
    {
        string icon = row.Icon ?? ChatHtml.MegaphoneOf(row.Frame);
        string html = $"<img src='{icon}' width='18' height='16' vspace='-7'> <font color='#{color.ToHtml(false)}'>{PlayerText.Escape(row.Label)}</font>";
        if (!row.Priced) return html;
        if (row.FullPrice > row.Price) html += $" <a href='{FullPrice}'><font size='12' color='#555555'>{row.FullPrice}</font></a>";
        return html + $"  {row.Price} <img src='export_common_icon_merat' width='16' height='14' vspace='-3'>";
    }

    const string FullPrice = "event:full";

    void DrawMenu()
    {
        menu.Clear();
        if (win.MenuTab < 0) { foreach (var row in menuRows) Hide(row); return; }
        Ground(menu, List, win.MenuRect, 0);
        for (int i = 0; i < menuRows.Length; i++) Show(menuRows[i], States[win.StateOf(ChatPart.MenuRow, i)]);
    }

    void DrawMenuRow(Part p)
    {
        var r = win.MenuRowRect(p.Index);
        Ground(p.Layer, p.Symbol, r, p.Frame);
        if (pics.Get(p.Symbol, p.Frame).Texts is { Count: > 0 } texts) DrawText(p.Layer, Across(texts[0], r), win.Translate(MenuKeys[p.Index]), Vector2.Zero);
    }

    // ---- the emoticon that is about to be sent

    void DrawPreview()
    {
        preview.Clear();
        imageLate = false;
        previewImage.Clear();
        if (!win.EmoticonPreviewOpen) return;
        DrawPicture(preview, pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity), At(win.PreviewRect));
        DrawPicture(preview, pics.Get(Favorite, win.Emoticon.Favorite ? FavoriteOn : 0), At(win.PreviewFavorite));
        // its shape lies 3 units inside the symbol
        DrawPicture(preview, pics.Get(Push, Frame(ChatPart.PreviewPush)), At(win.PreviewPush) - new Vector2(3, 3));
        DrawPreviewImage();
    }

    void DrawPreviewImage()
    {
        if (win.Emoticon.ImagePath is not { Length: > 0 } path) return;
        if (image(path) is not { } icon) { imageLate = true; lateTime = 0; return; }
        imageLate = false;
        RenderingServer.CanvasItemAddTextureRect(previewImage.Id, R(win.PreviewImage), icon.GetRid());
        previewImage.Pages.Add(icon);
    }

    // ---- every frame

    protected override bool Moves => true;      // the caret, and what the input method composes

    protected override void Move(double delta)
    {
        field.Frame(delta);
        if (inputLit != win.InputFocused) DrawInput();
        if (effectOn) Pulse(effect, effectLight, pics.Fps(Effect), ref effectTime, ref effectFrame, delta);
        if (blinkOn) Pulse(blink, blinkLight, pics.Fps(Blink), ref blinkTime, ref blinkFrame, delta);
        if (win.TabOut)
        {
            var (x, y) = win.TabOutAt;
            RenderingServer.CanvasItemSetTransform(held.Id, new Transform2D(0, new Vector2((float)x, (float)y - (float)ChatWindow.TabHeight / 2)));
        }
        if (imageLate && (lateTime += delta) >= LateStep) { lateTime = 0; DrawPreviewImage(); }
    }

    static void Pulse(DrawLayer l, float[] light, double fps, ref double time, ref int shown, double delta)
    {
        time += delta;
        int frame = (int)(time * fps) % light.Length;
        if (frame == shown) return;
        shown = frame;
        RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, light[frame]));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) { field?.Free(); field = null; }
        base._Notification(what);
    }

    /// <summary>The window's place for its field, for the checks.</summary>
    public NativeFieldView FieldView => this.field;
}
