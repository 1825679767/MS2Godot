using System.Globalization;

namespace Ms2.Ui.Phone;

/// <summary>What a number is asked for with.</summary>
public sealed record PhoneNumberAsk(string Title, long Least, long Most, long Start, string Yes, string No, Action<long> Done)
{
    /// <summary>The number counts tenths, and is shown as a number with one place behind the point.</summary>
    public bool Tenths { get; init; }
    public string Shown(long v) => Tenths ? (v / 10m).ToString("N1", System.Globalization.CultureInfo.InvariantCulture) : v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A question before something is done. <see cref="Danger"/>: its button never lies where the last tap was.</summary>
public sealed record PhoneQuestion(string Title, string Text, string Yes, string No, Action Done, bool Danger = false);

public abstract partial class PhoneWindow
{
    Action popup;
    PhoneRect popupBehind;
    /// <summary>Counts what opened and closed, so that a tap knows that it is still over the same.</summary>
    int popups;
    /// <summary>The kind of popup that is open, null for none.</summary>
    public string PopupName { get; private set; }

    /// <summary>Opens a popup of the window's own. <paramref name="build"/> runs each time it is laid out: it takes its panel with
    /// <see cref="PopupPanel"/> and adds to the parts and the list of <see cref="Popup"/>.</summary>
    /// <param name="behind">What is darkened under it.</param>
    protected void OpenPopup(string name, PhoneRect behind, Action build)
    {
        StopPlacing();
        Hush();
        (PopupName, popup, popupBehind) = (name, build, behind);
        popups++;
        Popup.Hidden = false;
        Popup.List.Scroll.Jump(0);
        Mark(Popup);
        if (!Dims) TouchedChanged?.Invoke();
    }

    public void ClosePopup()
    {
        if (Popup.Hidden) return;
        (PopupName, popup, number) = (null, null, null);
        popups++;
        Popup.Hidden = true;
        Popup.List.Clear();
        Popup.List.View = Popup.List.Bar = default;
        Mark(Popup);
        if (!Dims) TouchedChanged?.Invoke();
        PopupClosed();
    }

    /// <summary>The popup went away, by a button of its own, a tap beside it or Back.</summary>
    protected virtual void PopupClosed() { }

    void BuildPopup()
    {
        Popup.List.Clear();
        Popup.List.View = Popup.List.Bar = default;
        Popup.Box = default;
        Popup.Behind = default;
        if (Popup.Hidden || popup == null) return;
        Popup.Behind = popupBehind;
        popup();
        Popup.List.Sized();
    }

    /// <summary>The popup's panel, and what lies inside its margins.</summary>
    protected PhoneRect PopupPanel(int x, int y, int w, int h)
    {
        Popup.Box = new PhoneRect(x, y, w, h);
        return Popup.Box.Less(M.Gap);
    }

    /// <summary>Buttons one over the other, over an area: they end above its last row, at its right side.</summary>
    protected void ShowMenu(string name, PhoneArea over, IReadOnlyList<PhoneKit.Cell> cells, int width = 0, int right = 0)
    {
        OpenPopup(name, over.Box, () =>
        {
            int w = Math.Min(width > 0 ? width : M.S(500), over.Box.W), pitch = M.Button + M.Gap;
            int bottom = FootTop - M.Gap, room = bottom - Inside.Y - M.Gap;
            int whole = Math.Min(cells.Count, Math.Max(1, (room - M.Gap) / pitch)), h = whole * pitch + M.Gap;
            var inside = PopupPanel((right > 0 ? right : over.Box.Right - M.Gap) - w, bottom - h, w, h);
            var to = cells.Count > whole ? Popup.List.Parts : Popup.Parts;
            bool list = cells.Count > whole;
            var lined = new List<PhonePart>();
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var act = c.Tap;
                var box = list ? new PhoneRect(0, i * pitch, inside.W, M.Button) : new PhoneRect(inside.X, inside.Y + i * pitch, inside.W, M.Button);
                var p = Kit.Button(c.Name, box, c.Label, () => { ClosePopup(); act?.Invoke(); }, c.Look, c.Why, M.Big, c.Icon, M.S(44), row: null);
                (p.Key, p.Again, p.Hold) = (c.Key, c.Again, c.Hold);
                to.Add(p);
                if (c.Lined) lined.Add(p);
            }
            PhoneKit.LineUp(lined);
            if (!list) return;
            Popup.List.View = inside;
            Popup.List.Row = pitch;
            Popup.List.Content = cells.Count * pitch - M.Gap;
            Popup.List.Bar = new PhoneRect(Popup.Box.Right - M.S(11), inside.Y, M.S(6), inside.H);
        });
    }

    /// <summary>Names with their amounts, below a part of the title bar.</summary>
    protected void ShowAmounts(string name, string title, PhoneRect below, IReadOnlyList<(string Label, string Amount)> rows, string icon = null)
    {
        OpenPopup(name, new PhoneRect(0, Inside.Y, M.Screen.Width, M.Screen.Height - Inside.Y), () =>
        {
            int head = M.S(70), pitch = M.S(88), h = head + rows.Count * pitch + 2 * M.Gap;
            var inside = PopupPanel(below.X, Inside.Y, below.W, h);
            int left = inside.X + M.Gap, right = inside.Right - M.Gap, y = inside.Y + head / 2;
            if (icon != null && Kit.Font.Shape(icon) is > 0 and var shape)
            {
                int ih = M.S(48), iw = (int)Math.Round(ih * shape);
                var p = new PhonePart { Name = "picture", Kind = PhoneKind.Picture, Box = new PhoneRect(left, y - ih / 2, iw, ih) };
                p.Icons.Add(new PhoneIcon(icon, p.Box));
                Popup.Parts.Add(p);
                left += iw + M.Gap;
            }
            Popup.Parts.Add(Kit.Text("title", title, M.S(42), PhoneKit.Gold, left, y, width: right - left));
            left = inside.X + M.Gap;
            for (int i = 0; i < rows.Count; i++)
            {
                y = inside.Y + head + i * pitch;
                Popup.Parts.Add(Kit.Divider(inside.X, y, inside.W));
                var amount = Kit.Text("amount " + i, rows[i].Amount, M.Big, PhoneKit.White, right, y + pitch / 2, PhoneAlign.Right, inside.W * 0.5);
                Popup.Parts.Add(amount);
                Popup.Parts.Add(Kit.Text("name " + i, rows[i].Label, M.S(44), PhoneKit.OnCell, left, y + pitch / 2, width: amount.Box.X - M.Gap - left));
            }
        });
    }

    /// <summary>The label of the button for the largest number.</summary>
    protected string MostLabel { get; set; } = "Max";

    sealed class Number { public PhoneNumberAsk Ask; public long Value; public bool Typed; }
    Number number;

    /// <summary>Asks for a number: steps, a slider and the digits.</summary>
    protected void AskNumber(PhoneNumberAsk ask)
    {
        OpenPopup("number", new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height), BuildNumber);
        number = new Number { Ask = ask, Value = Math.Clamp(ask.Start, ask.Least, ask.Most) };
    }

    void SetNumber(long v, bool typed = false)
    {
        if (number == null) return;
        number.Typed = typed;
        v = Math.Clamp(v, typed ? 0 : number.Ask.Least, number.Ask.Most);
        if (v == number.Value) return;
        number.Value = v;
        Mark(Popup);
    }

    void Digit(int d)
    {
        if (number == null) return;
        long v = number.Typed ? number.Value : 0;
        SetNumber(v > number.Ask.Most / 10 ? number.Ask.Most : v * 10 + d, true);
    }

    static string Shown(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    void BuildNumber()
    {
        var n = number;
        if (n == null) return;
        int g = M.Gap, head = M.S(80), high = Inside.Bottom - TitleBar.Y;
        // its seven rows are more than a low screen has room for with the buttons of a finger's size
        int b = Math.Min(M.Button, (high - 9 * g - head - M.Foot) / 6), pitch = b + g;
        int w = M.S(1240), h = 2 * g + head + g + 6 * pitch + M.Foot;
        var inside = PopupPanel((M.Screen.Width - w) / 2, TitleBar.Y + (high - h) / 2, w, h);
        Popup.Parts.Add(Kit.Text("title", n.Ask.Title, M.Big, PhoneKit.White, inside.X + inside.W / 2, inside.Y + head / 2, PhoneAlign.Middle, inside.W - 2 * g));
        int y = inside.Y + head + g, step = M.Hit(176);
        PhonePart Step(string name, long by, int x)
        {
            var p = Kit.Button(name, new PhoneRect(x, y, step, b), name, () => SetNumber(n.Value + by), size: M.Big, row: "steps");
            p.Again = true;
            p.Repeat = p.Tap;
            return p;
        }
        Popup.Parts.Add(Step("-10", -10, inside.X));
        Popup.Parts.Add(Step("-1", -1, inside.X + step + g));
        var value = new PhonePart { Name = "value", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(inside.X + 2 * (step + g), y, inside.W - 4 * (step + g), b), Row = "steps" };
        Popup.Parts.Add(Kit.Face(value, n.Ask.Shown(n.Value), M.S(64), PhoneKit.White));
        Popup.Parts.Add(Step("+1", 1, inside.Right - 2 * step - g));
        Popup.Parts.Add(Step("+10", 10, inside.Right - step));
        y += pitch;
        // the slider: its knob stands inside the track at both ends
        int knob = M.S(80), thick = M.S(40);
        var track = new PhoneRect(inside.X, y + (b - thick) / 2, inside.W, thick);
        double at = n.Ask.Most > n.Ask.Least ? (double)(Math.Max(n.Value, n.Ask.Least) - n.Ask.Least) / (n.Ask.Most - n.Ask.Least) : 1;
        Popup.Parts.Add(new PhonePart { Name = "track", Kind = PhoneKind.Line, Look = PhoneLook.Field, Box = track });
        Popup.Parts.Add(new PhonePart { Name = "knob", Kind = PhoneKind.Line, Look = PhoneLook.Yellow, Box = new PhoneRect(track.X + (int)Math.Round((track.W - knob) * at), y + M.S(20), knob, b - 2 * M.S(20)) });
        double edge = knob / 2.0 / track.W;
        Popup.Parts.Add(new PhonePart
        {
            Name = "slider", Kind = PhoneKind.Field, Look = PhoneLook.None, Box = new PhoneRect(inside.X, y, inside.W, b),
            Slide = v => SetNumber(n.Ask.Least + (long)Math.Round(Math.Clamp((v - edge) / (1 - 2 * edge), 0, 1) * (n.Ask.Most - n.Ask.Least))),
        });
        y += pitch;
        for (int r = 0; r < 3; r++, y += pitch)
        {
            var row = new PhoneKit.Cell[3];
            for (int c = 0; c < 3; c++) { int d = r * 3 + c + 1; row[c] = new(d.ToString(), d.ToString(), () => Digit(d), Again: true); }
            Kit.ButtonRow(Popup.Parts, "digits " + r, new PhoneRect(inside.X, y, inside.W, b), row, M.Big);
        }
        Kit.ButtonRow(Popup.Parts, "digits 3", new PhoneRect(inside.X, y, inside.W, b), new PhoneKit.Cell[]
        {
            new("back", null, () => SetNumber(n.Value / 10, true), Icon: "back", Again: true), new("0", "0", () => Digit(0), Again: true), new("max", MostLabel, () => SetNumber(n.Ask.Most)),
        }, M.Big, M.S(56));
        y += pitch;
        bool can = n.Value >= n.Ask.Least;
        Kit.ButtonRow(Popup.Parts, "answers", new PhoneRect(inside.X, y, inside.W, M.Foot), new PhoneKit.Cell[]
        {
            new("no", n.Ask.No, ClosePopup),
            new("yes", n.Ask.Yes, () => { long v = n.Value; ClosePopup(); n.Ask.Done?.Invoke(v); }, can ? null : n.Ask.Shown(n.Ask.Least) + " - " + n.Ask.Shown(n.Ask.Most), Look: PhoneLook.Yellow),
        }, M.Big);
    }

    /// <summary>Asks before something is done. The two buttons stand far apart.</summary>
    protected void AskQuestion(PhoneQuestion ask)
    {
        var tapped = LastTap;
        OpenPopup("question", new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height), () =>
        {
            int g = M.Gap, w = Math.Min(M.S(1500), Inside.W), head = M.S(100), size = M.Text(44), pitch = PhoneKit.LinePitch(size);
            int high = Math.Max(M.Foot, (int)Math.Ceiling(9 * M.Screen.Dpi / 25.4));
            int room = Inside.H - head - high - 6 * g;
            var lines = new List<string>();
            foreach (var given in (ask.Text ?? "").Split('\n'))
                foreach (var l in Kit.Wrap(new[] { new PhoneRun(given, PhoneKit.White) }, size, w - 6 * g)) lines.Add(l[0].Text);
            int text = Math.Min(Math.Max(1, lines.Count) * pitch, room);
            int h = 2 * g + head + g + text + 3 * g + high;
            var inside = PopupPanel((M.Screen.Width - w) / 2, TitleBar.Y + (Inside.Bottom - TitleBar.Y - h) / 2, w, h);
            int middle = inside.X + inside.W / 2;
            Popup.Parts.Add(Kit.Text("title", ask.Title, M.Big, PhoneKit.Gold, middle, inside.Y + head / 2, PhoneAlign.Middle, inside.W - 2 * g));
            Popup.Parts.Add(Kit.Divider(inside.X, inside.Y + head, inside.W));
            var view = new PhoneRect(inside.X, inside.Y + head + g + g / 2, inside.W, text);
            Popup.List.View = view;
            Popup.List.Row = 0;
            Popup.List.Content = lines.Count * pitch;
            for (int i = 0; i < lines.Count; i++)
                Popup.List.Parts.Add(Kit.Text("line " + i, lines[i], size, PhoneKit.White, inside.W / 2, i * pitch + pitch / 2, PhoneAlign.Middle));
            if (Popup.List.Content > text) Popup.List.Bar = new PhoneRect(Popup.Box.Right - M.S(11), view.Y, M.S(6), view.H);
            int bw = (inside.W - 2 * g) / 5 * 2, y = inside.Bottom - high;
            var left = new PhoneRect(inside.X, y, bw, high);
            var right = new PhoneRect(inside.Right - bw, y, bw, high);
            // yes stands right, but a dangerous one never under the finger that just tapped
            bool swap = ask.Danger && right.Has(tapped.X, tapped.Y);
            Popup.Parts.Add(Kit.Button("no", swap ? right : left, ask.No, ClosePopup, size: M.Big, row: "answers"));
            Popup.Parts.Add(Kit.Button("yes", swap ? left : right, ask.Yes, () => { ClosePopup(); ask.Done?.Invoke(); }, PhoneLook.Yellow, size: M.Big, row: "answers"));
        });
    }
}
