using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The window a letter is written in, drawn natively (<see cref="MailSendWindowHost"/>). The typed texts are the runtime's own fields and
/// draw themselves over it; the list of names lies over them on a node of its own.
/// </summary>
public sealed partial class MailSendCanvas : NativeWindowCanvas
{
    public const string Movie = "uimailsenddialog";
    const string Dialog = "mailsend_dialog_body", Entry = "mailsend_textinput_autocomplete", Line = "export_input_text", Letter = "mailsend_teextArea_content";
    const string Send = "export_btn_type_b_186", Exit = "export_btn_exit", Bar = "export_scroll", Track = "track", TextField = "textField", CountField = "m_textLimit";
    const string TitleText = "$s_mail_send_title", ReceiverText = "$s_mail_send_receiver", SubjectText = "$s_mail_title", LetterText = "$s_mail_content", CountText = "$s_mail_send_text_count";
    const int PulseFrames = 80;
    static readonly StringName NodeName = "MailSendCanvas";
    static readonly Color NamesGround = Color.Color8(46, 46, 46), MarkedName = Color.Color8(252, 189, 19);

    readonly MailSendWindow win;
    readonly MailSendWindowHost host;
    DrawLayer back, count, track, names;
    Node2D over;
    Part receiver, title, letter, up, down, thumb, send, close;

    public MailSendCanvas(MailSendWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static readonly Transform2D Wide = new(new Vector2((float)(MailSendWindow.BoxWidth / 90), 0), Vector2.Down, Vector2.Zero);
    static readonly Vector2 TrackSize = At(MailSendWindow.BarWidth, MailSendWindow.Track);

    // ---- the pictures

    static NativePicture BackOf(NativePictures p) => p.Part(Dialog, "back", static (n, _) => n == null, 0, Transform2D.Identity);
    static NativePicture BoxOf(NativePictures p, string symbol, int frame) => symbol == Letter ? p.Get(symbol, frame) : p.Get(symbol, frame, Wide);
    /// <summary>The light around the box that has the keys comes and goes: the letter's is in its own frames, the others' in a clip inside.</summary>
    static NativePicture PulseOf(NativePictures p, string symbol, int f) =>
        symbol == Letter ? p.Get(symbol, p.Timeline(symbol).Labels["focused"] + f) : p.Get(symbol, p.State(symbol, "focused").End, Wide, f);

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        BackOf(p);
        foreach (string s in new[] { Entry, Line, Letter })
        {
            Rests(p, s, f => BoxOf(p, s, f));
            for (int f = 0; f < PulseFrames; f++) PulseOf(p, s, f);
        }
        foreach (string s in new[] { Send, Exit, Up, Down, Thumb }) Rests(p, s);
        p.Get(Entry);
        Only(p, Dialog, CountField);
        p.Fitted(Bar, Track, 0, TrackSize);
    }

    PictureText Labelled(NativePicture p, string label)
    {
        foreach (var t in p.Texts) if (t.Initial == label || t.Name == label) return t;
        pics.Fail("no text " + label);
        return new PictureText(label, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        count = NewLayer();
        receiver = NewPart(Entry, (int)MailSendSpot.Receiver, DrawBox);
        title = NewPart(Line, (int)MailSendSpot.Title, DrawBox);
        letter = NewPart(Letter, (int)MailSendSpot.Content, DrawBox);
        track = NewLayer();
        up = NewPart(Up, 0, p => DrawPicture(p.Layer, pics.Get(Up, p.Frame), At(win.Text.X, win.Text.Y)));
        down = NewPart(Down, 0, p => DrawPicture(p.Layer, pics.Get(Down, p.Frame), At(win.Text.X, win.Text.Y + win.Text.Arrow + win.Text.Track)));
        thumb = NewPart(Thumb, 0, p => DrawPicture(p.Layer, pics.Get(Thumb, p.Frame, new Transform2D(Vector2.Right, new Vector2(0, (float)win.Text.ThumbHeight / pics.Get(Thumb).Bounds.Size.Y), Vector2.Zero)), At(win.Text.X, win.Text.ThumbY)));
        send = NewPart(Send, (int)MailSendSpot.Send, DrawButton);
        close = NewPart(Exit, (int)MailSendSpot.Close, DrawButton);
        names = NewLayer();
        PutOver();
    }

    /// <summary>The names' layer belongs to the node over the fields.</summary>
    void PutOver() { if (names != null && over != null && IsInstanceValid(over)) RenderingServer.CanvasItemSetParent(names.Id, over.GetCanvasItem()); }

    public override bool ForMouseOnly(AsDisplayObject o) => !ReferenceEquals(o, host.NameList) && base.ForMouseOnly(o);

    protected override Node2D OwnContentOf(AsDisplayObject o)
    {
        if (!ReferenceEquals(o, host.NameList)) return null;
        over = new Node2D();
        PutOver();
        return over;
    }

    protected override void Fill()
    {
        host.SetTextSize(Settings.TextSize);
        var d = win.TakeDirty();
        if ((d & MailSendDirty.Back) != 0) DrawBack();
        if ((d & MailSendDirty.Buttons) != 0)
        {
            Show(send, StateOf(MailSendSpot.Send));
            Show(close, StateOf(MailSendSpot.Close));
        }
        if ((d & MailSendDirty.Fields) != 0)
        {
            Show(receiver, BoxState(MailSendSpot.Receiver, MailField.Receiver));
            Show(title, BoxState(MailSendSpot.Title, MailField.Title));
            Show(letter, BoxState(MailSendSpot.Content, MailField.Content));
        }
        if ((d & MailSendDirty.Count) != 0) DrawCount();
        if ((d & MailSendDirty.Bar) != 0) DrawBar();
        if ((d & MailSendDirty.Names) != 0) DrawNames();
    }

    string StateOf(MailSendSpot spot)
    {
        var hit = new MailSendHit(spot);
        return !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    }

    string BoxState(MailSendSpot spot, MailField field) => win.Focused == field ? "focused" : win.Hover.Part == spot ? "over" : "default";

    // ---- what they show

    void DrawBack()
    {
        back.Clear();
        var pic = BackOf(pics);
        DrawPicture(back, pic, Vector2.Zero);
        DrawFitted(back, Labelled(pic, TitleText), assets.Str(TitleText), Vector2.Zero);
        // each label stands in one line with the text it names
        Label(ReceiverText, MailSendWindow.ReceiverY, MailSendWindow.BoxHeight);
        Label(SubjectText, MailSendWindow.TitleY, MailSendWindow.BoxHeight);
        Label(LetterText, MailSendWindow.ContentY + MailSendWindow.TextRim, host.LetterLine);

        void Label(string label, double y, double height)
        {
            var t = Beside(Labelled(pic, label), y, height);
            // the field ends as far under that line as it begins over it: a label made smaller stays halfway down as well
            float half = (float)(y + height / 2) - t.Rect.Position.Y;
            DrawFitted(back, t with { Rect = new Rect2(t.Rect.Position, new Vector2(t.Rect.Size.X, 2 * half)) }, assets.Str(label), Vector2.Zero);
        }
    }

    void DrawFitted(DrawLayer l, PictureText t, string s, Vector2 at)
    {
        float room = t.Rect.Size.X - 4;
        DrawTextWithin(l, t, s, at, room, middle: TextWidth(t, s) > room);
    }

    const float CountGap = 10;

    void DrawCount()
    {
        count.Clear();
        var number = Only(pics, Dialog, CountField).Texts[0];
        var label = Labelled(BackOf(pics), CountText);
        float end = number.Rect.End.X, width = TextWidth(number, win.CountText);
        // a long number moves its label on
        if (width > number.Rect.Size.X - 4) number = number with { Rect = new Rect2(end - width - 4, number.Rect.Position.Y, width + 4, number.Rect.Size.Y) };
        DrawText(count, number, win.CountText, Vector2.Zero);
        float labelEnd = Math.Min(label.Rect.End.X, end - 2 - width - CountGap + 2);
        DrawFitted(count, label with { Rect = new Rect2(label.Rect.Position.X, label.Rect.Position.Y, labelEnd - label.Rect.Position.X, label.Rect.Size.Y) }, assets.Str(CountText), Vector2.Zero);
    }

    void DrawBox(Part p)
    {
        var (x, y, _, _) = MailSendWindow.Box((MailSendSpot)p.Index);
        if (p.State != "focused") { DrawPicture(p.Layer, BoxOf(pics, p.Symbol, p.Frame), At(x, y)); return; }
        // the renderer plays the light's frames, nothing is drawn again for them
        for (int f = 0; f < PulseFrames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(p.Layer.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
            PulseOf(pics, p.Symbol, f).Draw(p.Layer.Id, At(x, y), Colors.White);
        }
    }

    void DrawButton(Part p)
    {
        var (x, y, _, _) = MailSendWindow.Box((MailSendSpot)p.Index);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, At(x, y));
        if (p.Index == (int)MailSendSpot.Send) DrawFitted(p.Layer, Labelled(pic, TextField), assets.Str("$s_mail_send_btn"), At(x, y));
    }

    void DrawBar()
    {
        track.Clear();
        var bar = win.Text;
        // a bar with nowhere to go has no ground
        if (bar.Last > 0) DrawPicture(track, pics.Fitted(Bar, Track, 0, TrackSize), At(bar.X, bar.Y + bar.Arrow));
        Show(up, StateOf(MailSendSpot.TextUp));
        Show(down, StateOf(MailSendSpot.TextDown));
        if (bar.Last == 0) Hide(thumb);
        else Show(thumb, win.Pressed.Part == MailSendSpot.TextThumb ? "down" : win.Hover.Part == MailSendSpot.TextThumb ? "over" : "up");
    }

    void DrawNames()
    {
        names.Clear();
        if (!win.NamesOpen) return;
        const float width = (float)MailSendWindow.BoxWidth, row = (float)MailSendWindow.NameHeight;
        float height = win.NamesDrawn * row;
        RenderingServer.CanvasItemAddRect(names.Id, new Rect2(0, 0, width, height), Colors.Black);
        RenderingServer.CanvasItemAddRect(names.Id, new Rect2(1, 1, width - 2, height - 2), NamesGround);
        var field = Labelled(pics.Get(Entry), TextField);
        for (int i = 0; i < win.NamesDrawn; i++)
        {
            int name = win.FirstName + i;
            var t = Beside(field with { Rect = new Rect2((float)MailSendWindow.TextRim - 2, 0, width - 2 * (float)MailSendWindow.TextRim + 4, row) }, i * row, row);
            DrawText(names, t, win.Names[name], Vector2.Zero, name == win.Marked ? MarkedName : null);
        }
    }
}
