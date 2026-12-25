using Ms2.Ui.Phone;

namespace Ms2.Ui.Launch;

/// <summary>
/// The server list (<see cref="ServerBrowser"/>) as a page for fingers, in the form of the phone windows: the servers as large rows,
/// the buttons that work on them below, and beside them what the chosen one is, with the one big button. A tap chooses, a second tap
/// on the chosen row connects. What is asked opens as the window's popup, near the top so that the screen's keyboard leaves it free.
/// </summary>
public sealed class ServerPhoneWindow : PhoneWindow
{
    /// <summary>The width it needs at the reference height.</summary>
    public const int Width = 2320;
    public const string TitlePicture = "component_v1#export_common_menu_worldmap";
    public static readonly string[] Pictures = { TitlePicture };
    const uint Lit = 0x7be04a, Unlit = 0x5a616b, Faint = 0x7f8894;

    public readonly ServerBrowser Servers;
    readonly PhoneArea list, side;

    public ServerPhoneWindow(ServerBrowser servers, PhoneKit kit) : base(kit)
    {
        Servers = servers;
        int beside = M.S(720);
        list = AddArea("servers", Inside.X, Inside.W - beside - M.Gap, list: true);
        side = AddArea("chosen", Inside.Right - beside, beside);
        int close = M.S(248);
        CloseEdges = new PhoneRect(Inside.Right - close, Inside.Y, close, Inside.H);
        servers.Changed = Followed;
        servers.Asked = Asked;
        SetTitle(servers.Text(LaunchText.Title), TitlePicture);
        if (servers.Question != ServerAsk.None) Asked();
    }

    void Followed()
    {
        Mark(list); Mark(side);
        if (!Popup.Hidden) Mark(Popup);
    }

    // ---- the page

    protected override void Build(PhoneArea area)
    {
        if (area == list) BuildList(); else BuildSide();
        ShowFocus(area);
    }

    string T(string key) => Servers.Text(key);

    void BuildList()
    {
        var view = ContentOf(list);
        list.List.Clear();
        list.List.Bar = default;
        list.List.View = view;
        list.List.Content = 0;
        if (Servers.Count == 0)
        {
            int size = M.Text(56), middle = view.Y + view.H / 2;
            list.Parts.Add(Kit.Text("empty", T(LaunchText.Empty), size, PhoneKit.White, view.X + view.W / 2, middle - M.S(50), PhoneAlign.Middle, view.W - 4 * M.Gap));
            list.Parts.Add(Kit.Text("empty hint", T(LaunchText.EmptyHint), M.Text(44), PhoneKit.Quiet, view.X + view.W / 2, middle + M.S(50), PhoneAlign.Middle, view.W - 4 * M.Gap));
        }
        else BuildRows(view);
        string none = Servers.Chosen < 0 ? T(LaunchText.Choose) : null;
        Kit.ButtonRow(list.Parts, "list", FootOf(list), new PhoneKit.Cell[]
        {
            new("add", T(LaunchText.Add), Servers.AskAdd), new("edit", T(LaunchText.Edit), Servers.AskEdit, none), new("remove", T(LaunchText.Remove), Servers.AskRemove, none),
            new("refresh", T(LaunchText.Refresh), Servers.Refresh, Servers.Count == 0 ? T(LaunchText.Empty) : null),
        }, M.Big);
    }

    int shownChosen = -1;

    void BuildRows(PhoneRect view)
    {
        var l = list.List;
        // as many whole rows as there is room for, a little higher than they must be when the list goes on
        int high = M.S(184), fit = Math.Max(1, (view.H + M.Gap) / (high + M.Gap));
        bool bar = Servers.Count > fit;
        if (bar) { high = (view.H + M.Gap) / fit - M.Gap; list.List.View = view = view with { H = fit * (high + M.Gap) - M.Gap }; }
        int pitch = high + M.Gap;
        int w = view.W - (bar ? M.S(6) + M.Gap : 0);
        for (int i = 0; i < Servers.Count; i++) l.Parts.Add(RowOf(i, new PhoneRect(0, i * pitch, w, high)));
        l.Row = pitch;
        l.Rim = M.Rim;
        l.Content = Servers.Count * pitch - M.Gap;
        if (bar) l.Bar = new PhoneRect(view.Right - M.S(6), view.Y, M.S(6), view.H);
        l.Sized();
        if (shownChosen == Servers.Chosen) return;
        shownChosen = Servers.Chosen;
        if (shownChosen >= 0) l.Show(l.Parts[shownChosen]);
    }

    PhonePart RowOf(int row, PhoneRect box)
    {
        bool on = row == Servers.Chosen, off = Servers.StateOf(row) == ServerState.Down && !on;
        var p = new PhonePart
        {
            Name = "server " + row, Kind = PhoneKind.Field, Look = on ? PhoneLook.CardOn : PhoneLook.Card, Box = box, Key = Servers.NameOf(row), Row = null, Again = true,
            Tap = () => Tapped(row),
        };
        int left = box.X + 2 * M.Gap, right = box.Right - 2 * M.Gap;
        // the signal at the end, the words before it, the name with its address in front
        int bar = M.S(18), step = M.S(26), tall = M.S(76), bars = right - 3 * step - bar, middle = box.Y + box.H / 2;
        for (int i = 0; i < ServerBrowser.Bars; i++)
            p.Icons.Add(new PhoneIcon(PhoneIcon.Fill, new PhoneRect(bars + i * step, middle - tall / 2, bar, tall), i < Servers.BarsOf(row) ? Lit : Unlit));
        int upper = middle - M.S(34), lower = middle + M.S(38), words = M.S(420), sub = M.Text(38), size = M.Text(54);
        uint main = off ? PhoneKit.Quiet : PhoneKit.White, second = off ? Faint : PhoneKit.Quiet;
        int end = bars - 2 * M.Gap;
        string ms = Servers.MsText(row), kind = Servers.KindText(row);
        Put(p, Servers.StateText(row), M.Text(44), main, end, ms.Length > 0 ? upper : middle, words, PhoneAlign.Right);
        if (ms.Length > 0) Put(p, ms, sub, second, end, lower, words, PhoneAlign.Right);
        int room = end - words - 2 * M.Gap - left;
        Put(p, Servers.NameOf(row), size, main, left, upper, room);
        string under = Servers.AddressOf(row);
        double after = Put(p, under, sub, second, left, lower, room);
        foreach (string more in new[] { kind, Servers.FilesOf(row) })
            if (more.Length > 0 && room - after - 3 * M.Gap > M.S(120)) after += Put(p, more, sub, second, left + (int)after + 3 * M.Gap, lower, room - after - 3 * M.Gap) + 3 * M.Gap;
        if (Servers.IsLast(row) && room - after - 3 * M.Gap > M.S(120))
            Put(p, T(LaunchText.LastPlayed), sub, PhoneKit.Gold, left + (int)after + 3 * M.Gap, lower, room - after - 3 * M.Gap);
        p.Label = Servers.NameOf(row);
        return p;
    }

    /// <summary>The server of the last tap; another one can stand in its row since.</summary>
    int tapped = -1;
    /// <summary>The first tap on a row chooses it, also on the one that is chosen from the start; the second one connects.</summary>
    void Tapped(int row)
    {
        int server = Servers.IdOf(row);
        bool again = tapped == server && row == Servers.Chosen;
        tapped = server;
        if (again) Servers.Connect(); else Servers.Choose(row);
    }

    /// <summary>A text in a row, made smaller or cut to its room; how wide it is.</summary>
    double Put(PhonePart p, string s, int size, uint color, int x, int middle, double width, PhoneAlign align = PhoneAlign.Left)
    {
        if (s.Length == 0 || width <= 0) return 0;
        var (lines, z) = Kit.Fit(s, size, width, double.MaxValue, 1);
        p.Texts.Add(new PhoneText(lines[0], z, color, x, middle, align));
        return Kit.Width(lines[0], z);
    }

    void BuildSide()
    {
        var content = ContentOf(side);
        int b = M.Button, g = M.Gap;
        var foot = FootOf(side);
        bool any = Servers.Chosen >= 0;
        side.Parts.Add(Kit.Button("connect", foot, T(LaunchText.Connect), Servers.Connect, PhoneLook.Yellow, any ? null : T(LaunchText.Choose), M.S(56)));
        var single = new PhoneRect(foot.X, foot.Y - g - b, foot.W, b);
        side.Parts.Add(Kit.Button("single", single, T(LaunchText.Single), Servers.PlaySingle, size: M.Big));
        var options = new PhoneRect(foot.X, single.Y - g - b, foot.W, b);
        side.Parts.Add(Kit.Button("options", options, T(LaunchText.Options), Servers.OpenOptions, size: M.Big));
        int y = content.Y + g, x = content.X + g, w = content.W - 2 * g, bottom = options.Y - g;
        void Line(string name, string s, int size, uint color)
        {
            int pitch = PhoneKit.LinePitch(size) + M.S(8);
            if (s.Length == 0) return;
            foreach (var l in Kit.Wrap(new[] { new PhoneRun(s, color) }, size, w))
            {
                if (y + pitch > bottom) return;
                side.Parts.Add(Kit.Line(name, l, size, x, y, pitch));
                y += pitch;
            }
        }
        if (!any) return;
        int row = Servers.Chosen;
        Line("chosen name", Servers.NameOf(row), M.Text(60), PhoneKit.White);
        y += g;
        Line("game", Servers.KindText(row), M.Text(44), PhoneKit.OnCell);
        Line("chosen address", Servers.AddressOf(row), M.Text(44), PhoneKit.Quiet);
        Line("files", Servers.FilesOf(row), M.Text(44), PhoneKit.Quiet);
        var state = Servers.StateOf(row);
        string ms = Servers.MsText(row), said = Servers.StateText(row);
        Line("state", ms.Length > 0 ? said + "  " + ms : said, M.Text(44), state == ServerState.Up ? PhoneKit.Good : state == ServerState.Down ? PhoneKit.Bad : PhoneKit.Quiet);
        if (Servers.Note.Length > 0) { y += g; Line("note", Servers.Note, M.Text(40), Servers.NoteInforms ? PhoneKit.Quiet : PhoneKit.Bad); }
    }

    // ---- what is asked

    const string Ask = "ask";
    /// <summary>Where the two texts are written, for the text fields; empty while none are asked for.</summary>
    public PhoneRect NameField { get; private set; }
    public PhoneRect AddressField { get; private set; }
    /// <summary>The fields come, go or stand elsewhere.</summary>
    public Action FieldsChanged;
    /// <summary>The keys go into the field of the name (0) or the address (1).</summary>
    public Action<int> FieldWanted;
    static readonly string[] FieldNames = { "name", "address" };

    void Asked()
    {
        focus = null;
        if (Servers.Question == ServerAsk.None) ClosePopup(); else OpenPopup(Ask, new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height), BuildAsk);
        if (!Servers.HasFields) (NameField, AddressField) = (default, default);
        FieldsChanged?.Invoke();
    }

    /// <summary>A tap beside the popup, or the back gesture, closed it: the question got its no.</summary>
    protected override void BeforeSettle()
    {
        if (Popup.Hidden && Servers.Question != ServerAsk.None) Servers.No();
    }

    protected override void AskClose() => Servers.AskQuit();

    void BuildAsk()
    {
        int g = M.Gap, b = M.Button, w = Math.Min(M.S(1560), Inside.W), size = M.Text(44), pitch = PhoneKit.LinePitch(size);
        bool fields = Servers.HasFields;
        int head = fields ? M.S(96) : 0, inner = w - 2 * g;
        bool hint = fields && Servers.Error.Length == 0;
        string text = !fields ? Servers.QuestionText : hint ? Servers.Hint : Servers.Error;
        var lines = new List<PhoneRun[]>();
        if (text.Length > 0) foreach (string part in text.Split('\n')) lines.AddRange(Kit.Wrap(new[] { new PhoneRun(part, !fields ? PhoneKit.White : hint ? PhoneKit.Quiet : PhoneKit.Bad) }, size, inner - 4 * g));
        // the room for the errors is there from the start: nothing jumps when one comes
        int said = Math.Max(fields ? 2 : 3, lines.Count) * pitch + 2 * g;
        int h = 2 * g + head + (fields ? 3 * (b + g) : 0) + said + M.Foot;
        var inside = PopupPanel((M.Screen.Width - w) / 2, fields ? TitleBar.Y : TitleBar.Y + (Inside.Bottom - TitleBar.Y - h) / 2, w, h);
        int y = inside.Y;
        if (fields)
        {
            Popup.Parts.Add(Kit.Text("title", Servers.QuestionTitle, M.S(56), PhoneKit.Gold, inside.X + inside.W / 2, y + head / 2, PhoneAlign.Middle, inside.W - 2 * g));
            y += head;
            int label = M.S(360);
            PhoneRect Field(string name, string key)
            {
                Popup.Parts.Add(Kit.Text(name + " label", T(key), M.Big, PhoneKit.OnCell, inside.X + g, y + b / 2, width: label - 2 * g));
                var box = new PhoneRect(inside.X + label, y, inside.W - label, b);
                int n = name == FieldNames[0] ? 0 : 1;
                Popup.Parts.Add(new PhonePart { Name = name, Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box, Tap = () => FieldWanted?.Invoke(n) });
                y += b + g;
                return box;
            }
            var was = (NameField, AddressField);
            (NameField, AddressField) = (Field(FieldNames[0], LaunchText.Name), Field(FieldNames[1], LaunchText.Address));
            if (was != (NameField, AddressField)) FieldsChanged?.Invoke();
            // the folder of the game files, and the button that chooses one or takes it back
            Popup.Parts.Add(Kit.Text("files label", T(LaunchText.Files), M.Big, PhoneKit.OnCell, inside.X + g, y + b / 2, width: label - 2 * g));
            int set = M.S(300);
            var files = new PhonePart { Name = "files", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(inside.X + label, y, inside.W - label - set - g, b), Tap = Servers.ChooseFiles };
            Put(files, Servers.FilesText, M.Text(48), PhoneKit.White, files.Box.X + 2 * M.TextMargin, y + b / 2, files.Box.W - 4 * M.TextMargin);
            Popup.Parts.Add(files);
            Popup.Parts.Add(Kit.Button("files set", new PhoneRect(inside.Right - set, y, set, b), Servers.FilesButton, Servers.PressFiles, size: M.Big));
            y += b + g;
        }
        int top = y + (said - lines.Count * pitch) / 2;
        for (int i = 0; i < lines.Count; i++)
            Popup.Parts.Add(Kit.Text((fields ? "error " : "line ") + i, lines[i][0].Text, size, lines[i][0].Color, inside.X + inside.W / 2, top + i * pitch + pitch / 2, PhoneAlign.Middle));
        bool also = Servers.AlsoText.Length > 0;
        int bw = also ? (inside.W - 2 * g) / 3 : (inside.W - 2 * g) / 5 * 2;
        y = inside.Bottom - M.Foot;
        if (also) Popup.Parts.Add(Kit.Button("also", new PhoneRect(inside.X + bw + g, y, inside.W - 2 * (bw + g), M.Foot), Servers.AlsoText, Servers.Also, size: M.Big, row: "answers"));
        Popup.Parts.Add(Kit.Button("no", new PhoneRect(inside.X, y, bw, M.Foot), Servers.NoText, Servers.No, size: M.Big, row: "answers"));
        Popup.Parts.Add(Kit.Button("yes", new PhoneRect(inside.Right - bw, y, bw, M.Foot), Servers.YesText, Servers.Yes, PhoneLook.Yellow, size: M.Big, row: "answers"));
        ShowFocus(Popup);
    }

    // ---- the keys and the pad

    /// <summary>The part the keys stand on, by its name; null until one is used.</summary>
    string focus;
    public string Focus => focus;

    void ShowFocus(PhoneArea a)
    {
        foreach (var p in a.Parts) p.Chosen = p.Name == focus;
        if (a.List != null) foreach (var p in a.List.Parts) p.Chosen = p.Name == focus;
    }

    void Go(string name)
    {
        focus = name;
        foreach (var a in Areas) { ShowFocus(a); Reframe(a); }
    }

    public void Unfocus() { if (focus != null) Go(null); }

    /// <summary>The parts the keys reach, with their places on the screen.</summary>
    IEnumerable<(PhonePart Part, PhoneRect Box)> Reached()
    {
        foreach (var a in Popup.Hidden ? new[] { Bar, list, side } : new[] { Popup })
        {
            foreach (var p in a.Parts) if (p.Tap != null && !p.Off) yield return (p, p.Box);
            if (a.List == null) continue;
            foreach (var p in a.List.Parts) if (p.Tap != null) yield return (p, p.Box.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset));
        }
    }

    public void Arrow(int dx, int dy)
    {
        Settle();
        // in the list the keys choose, and leave it at its end
        bool onRow = Popup.Hidden && (focus == null ? Servers.Count > 0 : focus.StartsWith("server ", StringComparison.Ordinal));
        if (onRow && dy != 0)
        {
            if (focus == null) { Go("server " + Servers.Chosen); return; }
            if (Servers.Step(dy)) { Settle(); Go("server " + Servers.Chosen); return; }
        }
        if (focus == null) { Go(!Popup.Hidden ? "no" : Servers.Count > 0 ? "server " + Servers.Chosen : "single"); return; }
        PhoneRect from = default;
        foreach (var (p, box) in Reached()) if (p.Name == focus) from = box;
        string best = null;
        double least = double.MaxValue;
        foreach (var (p, box) in Reached())
        {
            bool server = p.Name.StartsWith("server ", StringComparison.Ordinal);
            if (p.Name == focus || server && (onRow || p.Name != "server " + Servers.Chosen)) continue;
            double along = dx > 0 ? box.X - from.Right : dx < 0 ? from.X - box.Right : dy > 0 ? box.Y - from.Bottom : from.Y - box.Bottom;
            if (along < 0) continue;
            double beside = dx != 0 ? Apart(from.Y, from.Bottom, box.Y, box.Bottom) : Apart(from.X, from.Right, box.X, box.Right);
            double off = dx != 0 ? Math.Abs(box.Y + box.H / 2.0 - from.Y - from.H / 2.0) : Math.Abs(box.X + box.W / 2.0 - from.X - from.W / 2.0);
            // what stands in the way itself goes before what is only near it
            double far = along + (beside > 0 ? M.Screen.Width + 4 * beside : 0) + off / 1000;
            if (far < least) (least, best) = (far, p.Name);
        }
        if (best == null) return;
        int field = Popup.Hidden ? -1 : Array.IndexOf(FieldNames, best);
        Go(field < 0 ? best : null);
        if (field >= 0) FieldWanted?.Invoke(field);
    }

    static double Apart(int a0, int a1, int b0, int b1) => Math.Max(0, Math.Max(b0 - a1, a0 - b1));

    public void Enter()
    {
        Settle();
        if (focus == null) { if (!Popup.Hidden) return; if (Servers.Count > 0) Servers.Connect(); else Servers.PlaySingle(); return; }
        foreach (var (p, _) in Reached())
        {
            if (p.Name != focus) continue;
            Click?.Invoke();
            // the keys chose the row when they came to it: no second press
            if (!focus.StartsWith("server ", StringComparison.Ordinal)) { p.Tap(); return; }
            Servers.Choose(int.Parse(focus.AsSpan("server ".Length), System.Globalization.CultureInfo.InvariantCulture));
            Servers.Connect();
            return;
        }
    }
}
