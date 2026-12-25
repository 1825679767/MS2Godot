using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The writing of a letter laid out for fingers: receiver and title side by side, the letter under them, the button to send it in the
/// title bar, where the phone's keyboard does not reach. What the texts and the button do is <see cref="MailSendState"/>'s, as for the
/// window with a mouse. A text that is not being typed is drawn by the window, so that the letter swipes.
/// </summary>
public sealed class PhoneMailSendWindow : PhoneWindow
{
    public const int LayoutWidth = PhoneMailWindow.LayoutWidth;
    const double CountWidth = 300;
    const int NameColumns = 4;
    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = { PhoneMailWindow.TitlePicture };

    sealed class Writing(PhoneMailSendWindow w) : MailSendState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => base.StepBack() || w.StepBack();
        protected override void Mark(MailSendDirty what) => w.Changes(what);
        protected override void NamesChanged() { w.names.Hidden = !NamesOpen; w.names.List.Scroll.Jump(0); }
    }

    readonly PhoneArea page, names;
    public MailSendState Text { get; }
    public PhoneArea Page => page;
    public PhoneArea NameArea => names;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    /// <summary>The letter's lines with their colours, a line's own ones or the given one.</summary>
    public Func<uint, List<List<PhoneRun>>> Lines = static _ => new();
    /// <summary>The letter was tapped so far from its text's corner, with so many lines gone over the top: the caret goes there.</summary>
    public Action<double, double, int> LetterTapped = static (_, _, _) => { };
    /// <summary>The boxes of the texts are elsewhere.</summary>
    public Action Moved = static () => { };

    public PhoneMailSendWindow(PhoneKit kit) : base(kit)
    {
        page = AddArea("page", Inside.X, Inside.W, true);
        names = AddArea("names", Inside.X, Inside.W, true);
        (names.Look, names.Hidden) = (PhoneLook.None, true);
        Text = new Writing(this);
    }

    string T(string key) => Translate(key);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_mail_send_title"), PhoneMailWindow.TitlePicture); MarkAll(); Place(); }
    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    void Changes(MailSendDirty what)
    {
        if ((what & (MailSendDirty.Buttons | MailSendDirty.Count)) != 0) Mark(Bar);
        if ((what & (MailSendDirty.Fields | MailSendDirty.Bar | MailSendDirty.Back)) != 0) { Place(); Mark(page); }
        if ((what & MailSendDirty.Names) != 0) Mark(names);
    }

    protected override void BuildOwn(PhoneRect box)
    {
        int send = box.W - M.S(CountWidth);
        Bar.Parts.Add(Kit.Text("count", Text.CountText, M.S(42), Text.Full ? PhoneKit.Gold : PhoneKit.OnCell, box.Right - send - 2 * M.Gap, box.Y + box.H / 2, PhoneAlign.Right, M.S(CountWidth) - 2 * M.Gap));
        Bar.Parts.Add(Kit.Button("send", box with { X = box.Right - send, W = send }, T("$s_mail_send_btn"), Text.PickSend, PhoneLook.Yellow,
            Text.Waiting ? T("$s_ms2godot_mail_wait") : null, M.Big, row: "title bar"));
    }

    // ---- the places of the texts

    int keyboard;
    /// <summary>The pixels at the screen's bottom that the phone's keyboard covers. The letter ends above it, and while it is typed it has
    /// the whole height to the title bar.</summary>
    public int Keyboard
    {
        get => keyboard;
        set
        {
            if (keyboard == value) return;
            keyboard = value;
            Place();
            Mark(page);
            Mark(names);
        }
    }

    bool Alone => keyboard > 0 && Text.Focused == MailField.Content;
    readonly PhoneRect[] boxes = new PhoneRect[4];
    int firstLabel, secondLabel;

    /// <summary>The field a text stands in.</summary>
    public PhoneRect BoxOf(MailField f) => boxes[(int)f];
    /// <summary>Where the text itself stands in it.</summary>
    public PhoneRect TextBoxOf(MailField f)
    {
        int side = 2 * M.Gap;
        var b = boxes[(int)f];
        return f == MailField.Content ? new PhoneRect(b.X + side, b.Y + M.Gap, b.W - 2 * side, Math.Max(1, (b.H - 2 * M.Gap) / LinePitch) * LinePitch) : new PhoneRect(b.X + side, b.Y, b.W - 2 * side, b.H);
    }
    public int LineSize => M.S(46);
    public int LetterSize => M.Text(40);
    public int LinePitch => M.Text(58);

    void Place()
    {
        var c = ContentOf(page);
        int g = M.Gap, half = (c.W - 2 * g) / 2, most = half * 2 / 5, bottom = Inside.Bottom - g;
        firstLabel = Math.Min(most, (int)Math.Ceiling(Kit.Width(T("$s_mail_send_receiver"), M.S(42))));
        secondLabel = Math.Min(most, (int)Math.Ceiling(Kit.Width(T("$s_mail_title"), M.S(42))));
        int x = c.X + g + firstLabel + 2 * g, second = c.X + half + 2 * g;
        boxes[(int)MailField.Receiver] = new PhoneRect(x, c.Y, c.X + half - x, M.Button);
        x = second + g + secondLabel + 2 * g;
        boxes[(int)MailField.Title] = new PhoneRect(x, c.Y, c.Right - x, M.Button);
        // the button to send stands over the title's field, the count before it
        var own = new PhoneRect(x - M.S(CountWidth), 0, M.SafeRight - M.Button - g - x + M.S(CountWidth), M.Button);
        if (own != OwnEdges) { OwnEdges = own; Mark(Bar); }
        int top = Alone ? c.Y : c.Y + M.Button + g;
        if (keyboard > 0) bottom = Math.Max(top + M.Button, Math.Min(bottom, M.Screen.Height - keyboard - g));
        boxes[(int)MailField.Content] = new PhoneRect(c.X, top, c.W, bottom - top);
        Moved();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == page) BuildPage();
        else if (area == names) BuildNames();
    }

    void BuildPage()
    {
        var c = ContentOf(page);
        if (!Alone)
        {
            Line(MailField.Receiver, "receiver", "$s_mail_send_receiver", c.X + M.Gap, firstLabel, Text.Receiver);
            Line(MailField.Title, "title", "$s_mail_title", c.X + (c.W - 2 * M.Gap) / 2 + 3 * M.Gap, secondLabel, Text.Title);
        }
        var box = BoxOf(MailField.Content);
        var letter = Field("content", box, MailField.Content);
        letter.Tap = () =>
        {
            var v = TextBoxOf(MailField.Content);
            LetterTapped(LastTap.X - v.X, LastTap.Y - v.Y, page.List.Scroll.Offset / LinePitch);
        };
        page.Parts.Add(letter);
        var l = page.List;
        l.Clear();
        l.View = TextBoxOf(MailField.Content);
        l.Row = LinePitch;
        l.Bar = default;
        l.Content = 0;
        if (Text.Focused != MailField.Content)
        {
            int y = 0, n = 0;
            var lines = Lines(PhoneKit.White);
            if (lines.Count == 0) l.Parts.Add(Kit.Text("hint", T("$s_mail_content"), LetterSize, PhoneKit.InField, 0, LinePitch / 2, width: l.View.W));
            foreach (var line in lines)
            {
                if (line.Count == 0) { y += LinePitch; continue; }
                foreach (var runs in Kit.Wrap(line, LetterSize, l.View.W))
                {
                    l.Parts.Add(Kit.Line("line " + n++, runs, LetterSize, Kit.Written(runs[0].Text, LetterSize), y, LinePitch));
                    y += LinePitch;
                }
            }
            l.Content = y;
            if (y > l.View.H) l.Bar = new PhoneRect(box.Right - M.S(13), l.View.Y, M.S(6), l.View.H);
        }
        l.Sized();
    }

    void Line(MailField f, string name, string label, int x, int room, string text)
    {
        var box = BoxOf(f);
        page.Parts.Add(Kit.Text(name + " label", T(label), M.S(42), PhoneKit.Gold, x, box.Y + box.H / 2, width: room));
        var p = Field(name, box, f);
        // a text being written is drawn by its field
        if (Text.Focused != f && text.Length > 0)
        {
            var t = TextBoxOf(f);
            p.Label = Kit.Cut(text, LineSize, t.W);
            p.LabelSize = LineSize;
            p.Texts.Add(new PhoneText(p.Label, LineSize, PhoneKit.White, t.X + Kit.Written(p.Label, LineSize) - Kit.Written("H", LineSize), box.Y + box.H / 2));
        }
        page.Parts.Add(p);
    }

    PhonePart Field(string name, PhoneRect box, MailField f) =>
        new() { Name = name, Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box, Tap = () => Text.Focus(f, false), Chosen = Text.Focused == f };

    // ---- the names that complete the receiver

    void BuildNames()
    {
        var l = names.List;
        l.Clear();
        l.Bar = default;
        l.View = default;
        if (!Text.NamesOpen) { l.Content = 0; l.Sized(); names.Box = default; return; }
        var box = BoxOf(MailField.Receiver);
        var c = ContentOf(page);
        int g = M.Gap, pitch = M.Button + g, count = Text.Names.Count, rows = (count + NameColumns - 1) / NameColumns, top = box.Bottom + g;
        int bottom = Math.Min(Inside.Bottom, M.Screen.Height - keyboard) - 2 * g, whole = Math.Clamp((bottom - top - g) / pitch, 1, rows), wide = (c.W - 2 * g - (NameColumns - 1) * g) / NameColumns;
        names.Box = new PhoneRect(c.X, top, c.W, whole * pitch + g);
        names.Parts.Add(new PhonePart { Name = "names panel", Kind = PhoneKind.Panel, Look = PhoneLook.Clear, Box = names.Box });
        l.View = new PhoneRect(c.X + g, top + g, c.W - 2 * g, whole * pitch - g);
        l.Row = pitch;
        l.Content = rows * pitch - g;
        int left = (l.View.W - NameColumns * wide - (NameColumns - 1) * g) / 2;       // what the columns cannot share
        for (int i = 0; i < count; i++)
        {
            string name = Text.Names[i];
            var p = Kit.Button("name " + i.ToString(CultureInfo.InvariantCulture), new PhoneRect(left + i % NameColumns * (wide + g), i / NameColumns * pitch, wide, M.Button), name, null,
                Text.Marked == i ? PhoneLook.CellOn : PhoneLook.Cell, size: M.Big);
            // the names change while a finger lies on one
            p.Key = name;
            p.Tap = () => { for (int k = 0; k < Text.Names.Count; k++) if (Text.Names[k] == name) { Text.PickName(k); return; } };
            l.Parts.Add(p);
        }
        if (l.Content > l.View.H) l.Bar = new PhoneRect(names.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H);
        l.Sized();
    }
}
