using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The small windows of the guild window for fingers: a donation, a member's rank, the ranks and their rights, what the guild
/// is for, the letter to all, and a gift out of the storage. <see cref="GuildWindowState.Popup"/> says which one is open.</summary>
public sealed partial class PhoneGuildWindow
{
    /// <summary>The boxes of the typed texts are elsewhere.</summary>
    public Action Moved = static () => { };
    /// <summary>A typed text was tapped so far from its field's corner: the caret goes there.</summary>
    public Action<GuildField, double, double> FieldTapped = static (_, _, _) => { };

    /// <summary>The letter follows a finger: so many lines from where they were.</summary>
    public Action<int> LetterDragged = static _ => { };
    /// <summary>A finger goes over the letter from now on.</summary>
    public Action LetterTaken = static () => { };
    double dragY;

    protected override bool DragBegun(PhoneArea area, double x, double y)
    {
        if (area != Popup || !boxes[(int)GuildField.MailBody].Has(x, y)) return base.DragBegun(area, x, y);
        dragY = y;
        LetterTaken();
        return true;
    }
    protected override void Tapped(PhoneArea area, double x, double y)
    {
        if (area == Popup && boxes[(int)GuildField.MailBody].Has(x, y)) Caret(GuildField.MailBody);
    }
    void Caret(GuildField f)
    {
        var t = TextBoxOf(f);
        FieldTapped(f, LastTap.X - t.X, LastTap.Y - t.Y);
    }
    protected override void Dragged(double x, double y) => LetterDragged((int)Math.Round((dragY - y) / LinePitch));

    readonly PhoneRect[] boxes = new PhoneRect[(int)GuildField.Count + 1];
    PhoneRect panel;

    static string PopupOf(GuildPopup p) => "guild " + p;
    PhoneRect Whole => new(0, 0, M.Screen.Width, M.Screen.Height);

    void ShowPopup()
    {
        PlaceFields();
        if (Guild.Popup == GuildPopup.None)
        {
            if (PopupName != null && PopupName.StartsWith("guild ", StringComparison.Ordinal)) ClosePopup();
            return;
        }
        OpenPopup(PopupOf(Guild.Popup), Whole, Guild.Popup switch
        {
            GuildPopup.Grades => LayGrades,
            GuildPopup.MemberGrade => LayMemberGrade,
            GuildPopup.Donate => LayDonate,
            GuildPopup.Propensity => LayPropensity,
            GuildPopup.Mail => LayMail,
            _ => LayGift,
        });
    }

    protected override void PopupClosed()
    {
        Guild.ClosePopup();
        PlaceFields();
    }

    // ---- what the small windows share

    int HeadHeight => M.S(96);
    /// <summary>The rows of a small window are as high as a finger needs, and no higher than its number of them has room for.</summary>
    int RowHeight(int rows, int others) => Math.Min(M.Button, (Inside.Bottom - TitleBar.Y - 2 * M.Gap - others - rows * M.Gap) / rows);

    /// <summary>A panel in the middle, with its name; returns what lies below that.</summary>
    PhoneRect Titled(int width, int height, string title)
    {
        width = Math.Min(width, Inside.W);
        var inside = PopupPanel((M.Screen.Width - width) / 2, TitleBar.Y + (Inside.Bottom - TitleBar.Y - height) / 2, width, height);
        int head = HeadHeight;
        Popup.Parts.Add(Kit.Text("title", title, M.Big, Gold, inside.X + inside.W / 2, inside.Y + head / 2, PhoneAlign.Middle, inside.W - 2 * M.Gap));
        Popup.Parts.Add(Kit.Divider(inside.X, inside.Y + head, inside.W));
        int down = head + M.S(3) + M.Gap;
        return inside with { Y = inside.Y + down, H = inside.H - down };
    }
    int TitledHeight(int content) => 2 * M.Gap + HeadHeight + M.S(3) + M.Gap + content;

    void Answers(PhoneRect inside, Action yes, string why = null, string label = "$s_common_confirm") =>
        Kit.ButtonRow(Popup.Parts, "answers", new PhoneRect(inside.X, inside.Bottom - M.Foot, inside.W, M.Foot), new PhoneKit.Cell[]
        {
            new("no", T("$s_common_cancel"), ClosePopup), new("yes", T(label), yes, why, Look: PhoneLook.Yellow),
        }, M.Big);

    /// <summary>A number with its steps, and all of what there is.</summary>
    void Steps(PhoneRect row, Func<int> now, int most, Action<int> set)
    {
        int g = M.Gap, step = Math.Max(M.S(190), M.Tap), max = Math.Max(M.S(230), M.Tap);
        PhonePart Step(string name, int by, int x)
        {
            var p = Kit.Button(name, new PhoneRect(x, row.Y, step, row.H), name, () => set(now() + by), size: M.Big, row: "steps");
            p.Again = true;
            p.Repeat = p.Tap;
            return p;
        }
        Popup.Parts.Add(Step("-1", -1, row.X));
        var value = new PhonePart { Name = "count", Kind = PhoneKind.Field, Look = PhoneLook.Field, Row = "steps", Box = new PhoneRect(row.X + step + g, row.Y, row.W - 2 * step - max - 3 * g, row.H) };
        Popup.Parts.Add(Kit.Face(value, Number(now()) + " / " + Number(most), M.S(56), White));
        Popup.Parts.Add(Step("+1", 1, value.Box.Right + g));
        Popup.Parts.Add(Kit.Button("most", new PhoneRect(row.Right - max, row.Y, max, row.H), MostLabel, () => set(most), size: M.Big, row: "steps"));
    }

    /// <summary>A field to type in; its text is the runtime's own.</summary>
    void TypeIn(string name, GuildField f)
    {
        var box = boxes[(int)f];
        if (box.Empty) return;
        Popup.Parts.Add(new PhonePart
        {
            Name = name, Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box, Chosen = focus == f,
            // the letter has no tap of its own: a finger that moves on over it moves its lines
            Tap = f == GuildField.MailBody ? null : () => Caret(f),
        });
    }

    GuildField focus;
    /// <summary>The field the caret is in.</summary>
    public GuildField Focus { get => focus; set { if (focus == value) return; focus = value; PlaceFields(); Mark(Popup); } }

    // ---- a donation

    void LayDonate()
    {
        int wide = Math.Min(M.S(1500), Inside.W), size = M.Text(44), b = M.Button, g = M.Gap;
        var text = new List<PhonePart>();
        int high = 0, n = 0;
        foreach (var part in PhoneMarkup.Paragraphs(Guild.DonateText, White))
            high = part.Count == 0 ? high + PhoneKit.LinePitch(size) : Kit.Paragraph(text, "text " + n++, part, size, 0, high, wide - 6 * g);
        int room = Math.Min(high, Inside.Bottom - TitleBar.Y - TitledHeight(b + M.Foot + 4 * g));
        var inside = Titled(wide, TitledHeight(room + b + M.Foot + 4 * g), T("$s_guild_main_donate"));
        Popup.List.Parts.AddRange(text);
        Popup.List.View = new PhoneRect(inside.X + 2 * g, inside.Y, inside.W - 4 * g, room);
        Popup.List.Row = 0;
        Popup.List.Content = high;
        if (high > room) Popup.List.Bar = new PhoneRect(Popup.Box.Right - M.S(11), inside.Y, M.S(6), room);
        Steps(new PhoneRect(inside.X, inside.Y + room + 2 * g, inside.W, b), () => Guild.DonateCount, Guild.DonateMax, Guild.PickDonateCount);
        Answers(inside, Guild.PickDonateOk, Wait);
    }

    // ---- the ranks

    void LayMemberGrade()
    {
        const int columns = 2;
        var rows = Guild.GradeRows.Where(static r => r.Index > 0).ToArray();
        int g = M.Gap, lines = (rows.Length + columns - 1) / columns, b = M.Button;
        var inside = Titled(M.S(1500), TitledHeight(lines * (b + g) + g + M.Foot), Guild.Chosen is { } m ? Joined(T("$s_guild_manage_change_grade"), m.Name) : T("$s_guild_manage_change_grade"));
        int wide = (inside.W - (columns - 1) * g) / columns;
        for (int i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            var p = Kit.Button("grade " + Id(r.Index), new PhoneRect(inside.X + i % columns * (wide + g), inside.Y + i / columns * (b + g), wide, b), r.Name, () => Guild.PickNewGrade(r.Index),
                r.Index == Guild.NewGrade ? PhoneLook.CellOn : PhoneLook.Cell, size: M.Big, row: "grades");
            p.Chosen = r.Index == Guild.NewGrade;
            Popup.Parts.Add(p);
        }
        Answers(inside, Guild.PickMemberGradeOk, Wait);
    }

    /// <summary>The ranks at the left, the chosen one's name and rights beside them: six rows, the last one the answers.</summary>
    (PhoneRect Panel, int Row) GradesPlace()
    {
        int rows = GuildWindowState.Grades, b = RowHeight(rows, HeadHeight + M.S(3) + M.Gap), wide = Math.Min(M.S(2200), Inside.W), high = TitledHeight(rows * (b + M.Gap) - M.Gap);
        return (new PhoneRect((M.Screen.Width - wide) / 2, TitleBar.Y + (Inside.Bottom - TitleBar.Y - high) / 2, wide, high), b);
    }
    int GradesLeft => M.S(560);

    void LayGrades()
    {
        const int columns = 2;
        var (at, b) = GradesPlace();
        int g = M.Gap, pitch = b + g, left = GradesLeft;
        var inside = Titled(at.W, at.H, T("$s_guild_grade_popup_edit_title"));
        for (int i = 0; i < Guild.Edited.Count; i++)
        {
            int n = i;
            var p = Kit.Button("grade " + Id(i), new PhoneRect(inside.X, inside.Y + i * pitch, left, b), Guild.Edited[i].Name, () => Guild.PickEditGrade(n),
                i == Guild.EditGrade ? PhoneLook.CellOn : PhoneLook.Cell, size: M.Big, row: "grades");
            p.Chosen = i == Guild.EditGrade;
            Popup.Parts.Add(p);
        }
        int x = inside.X + left + 2 * g, room = inside.Right - x;
        var name = boxes[(int)GuildField.GradeName];
        Popup.Parts.Add(Kit.Text("name label", T("$s_guild_grade_popup_name"), M.S(42), Gold, x, inside.Y + b / 2, width: name.X - g - x));
        TypeIn("grade name", GuildField.GradeName);
        int wide = (room - (columns - 1) * g) / columns, shown = 0;
        var ticks = new List<PhonePart>();
        for (int i = 0; i < GuildWindowState.GradeRights.Length; i++)
        {
            if (!Guild.RightShown(i)) continue;
            int n = i;
            var box = new PhoneRect(x + shown % columns * (wide + g), inside.Y + (1 + shown / columns) * pitch, wide, b);
            ticks.Add(Toggle("right " + Id(i), box, "$s_guild_grade_popup_auth_0" + (char)('1' + i), Guild.RightOn(i), () => Guild.PickRight(n), Guild.RightEditable ? null : Own("no_right")));
            shown++;
        }
        PhoneKit.LineUp(ticks);
        Popup.Parts.AddRange(ticks);
        Answers(inside with { X = x, W = room }, Guild.PickGradesOk, Wait);
    }

    PhonePart Toggle(string name, PhoneRect box, string label, bool on, Action tap, string why) =>
        Kit.Button(name, box, T(label), tap, why: why, size: M.S(44), icon: on ? PhoneQuestWindow.BoxOn : PhoneQuestWindow.BoxOff, iconHeight: M.S(56), row: "ticks");

    // ---- what the guild is for

    void LayPropensity()
    {
        const int columns = 4;
        int g = M.Gap, title = M.S(66), b = RowHeight(4, HeadHeight + 2 * M.S(3) + 4 * g + 3 * title + M.Foot);
        bool search = Guild.PropensityKind == GuildWindowState.SearchKind;
        var inside = Titled(M.S(2300), TitledHeight(3 * title + 4 * (b + g) + g + M.Foot), T(search ? "$s_guild_search_propensity_check_type" : "$s_guild_info_button_change_propensity"));
        int wide = (inside.W - (columns - 1) * g) / columns, y = inside.Y, group = -1, column = 0;
        var ticks = new List<PhonePart>();
        for (int i = 0; i < GuildWindowState.PropensityTypes; i++, column++)
        {
            if (GuildWindowState.PropensityGroup(i) is var now && now != group)
            {
                if (group >= 0) y += b + g;
                (group, column) = (now, 0);
                Popup.Parts.Add(Kit.Text("group " + Id(group), T("$s_guild_search_propensity_sub_title" + Id(group + 1)), M.S(44), Gold, inside.X + g, y + title / 2, width: inside.W - 2 * g));
                y += title;
            }
            else if (column == columns) { column = 0; y += b + g; }
            int n = i;
            ticks.Add(Toggle("type " + Id(i), new PhoneRect(inside.X + column * (wide + g), y, wide, b), "$s_guild_search_propensity_type" + Id(i + 1), Guild.PropensityOn(i), () => Guild.PickType(n),
                Guild.PropensityEditable ? null : Own("no_right")));
        }
        PhoneKit.LineUp(ticks);
        for (int i = 0; i < ticks.Count; i++) ticks[i].Row = "ticks " + Id(GuildWindowState.PropensityGroup(i));      // a title stands between two groups
        Popup.Parts.AddRange(ticks);
        Answers(inside, Guild.PickPropensityOk, !Guild.PropensityEditable ? Own("no_right") : search ? null : Wait);
    }

    // ---- the letter to all, and the places of what is typed

    int keyboard;
    /// <summary>The pixels at the screen's bottom that the phone's keyboard covers: the letter ends above it, and has the whole height to
    /// the title bar while it is typed.</summary>
    public int Keyboard
    {
        get => keyboard;
        set
        {
            if (keyboard == value) return;
            keyboard = value;
            PlaceFields();
            Mark(Popup);
        }
    }
    bool Alone => keyboard > 0 && focus == GuildField.MailBody;

    public int LineSize => M.S(46);
    public int LetterSize => M.Text(40);
    public int LinePitch => M.Text(58);

    /// <summary>The field a typed text stands in, none for one that is not shown.</summary>
    public PhoneRect BoxOf(GuildField f) => boxes[(int)f];
    /// <summary>Where the text itself stands in it.</summary>
    public PhoneRect TextBoxOf(GuildField f)
    {
        var b = boxes[(int)f];
        int side = 2 * M.Gap;
        return b.Empty ? default : f == GuildField.MailBody ? new PhoneRect(b.X + side, b.Y + M.Gap, b.W - 2 * side, Math.Max(1, (b.H - 2 * M.Gap) / LinePitch) * LinePitch) : new PhoneRect(b.X + side, b.Y, b.W - 2 * side, b.H);
    }

    int LabelRoom(string key, int most) => Math.Min(most, (int)Math.Ceiling(Kit.Width(T(key), M.S(42))));

    void PlaceFields()
    {
        Array.Clear(boxes);
        int g = M.Gap;
        if (Guild.Popup == GuildPopup.Grades)
        {
            var (at, b) = GradesPlace();
            var inside = at.Less(g);
            int x = inside.X + GradesLeft + 2 * g, from = x + LabelRoom("$s_guild_grade_popup_name", M.S(360)) + 2 * g;
            boxes[(int)GuildField.GradeName] = new PhoneRect(from, inside.Y + HeadHeight + M.S(3) + g, inside.Right - from, b);
        }
        else if (Guild.Popup == GuildPopup.Mail)
        {
            int bottom = keyboard > 0 ? Math.Min(Inside.Bottom, M.Screen.Height - keyboard) : Inside.Bottom;
            panel = new PhoneRect(Inside.X, TitleBar.Y, Inside.W, Math.Max(bottom - TitleBar.Y, 3 * M.Button));
            var inside = panel.Less(g);
            int top = inside.Y + M.Button + g, from = inside.X + g + LabelRoom("$s_guild_mail_title", M.S(400)) + 2 * g;
            if (!Alone)
            {
                boxes[(int)GuildField.MailTitle] = new PhoneRect(from, top, inside.Right - from, M.Button);
                top += M.Button + g;
            }
            boxes[(int)GuildField.MailBody] = new PhoneRect(inside.X, top, inside.W, Math.Max(M.S(80), inside.Bottom - top));
        }
        Moved();
    }

    void LayMail()
    {
        var inside = PopupPanel(panel.X, panel.Y, panel.W, panel.H);
        int g = M.Gap, wide = M.S(420), middle = inside.Y + M.Button / 2, count = M.S(620), end = inside.Right - 2 * (wide + g);
        Popup.Parts.Add(Kit.Text("title", T("$s_guild_mail_header"), M.Big, Gold, inside.X + g, middle, width: end - count - 3 * g - inside.X));
        Popup.Parts.Add(Kit.Text("letters", Said("$s_guild_mail_content_desc", Guild.Mail.Body.Length, GuildFields.BodyMax), M.S(42), Guild.Mail.Body.Length >= GuildFields.BodyMax ? Gold : PhoneKit.OnCell,
            end - g, middle, PhoneAlign.Right, count));
        Popup.Parts.Add(Kit.Button("no", new PhoneRect(end + g, inside.Y, wide, M.Button), T("$s_common_cancel"), ClosePopup, size: M.Big, row: "answers"));
        Popup.Parts.Add(Kit.Button("yes", new PhoneRect(inside.Right - wide, inside.Y, wide, M.Button), T("$s_guild_mail_send"), Guild.PickSend, PhoneLook.Yellow, Wait, M.Big, row: "answers"));
        var title = boxes[(int)GuildField.MailTitle];
        if (!title.Empty) Popup.Parts.Add(Kit.Text("title label", T("$s_guild_mail_title"), M.S(42), Gold, inside.X + g, title.Y + title.H / 2, width: title.X - inside.X - 2 * g));
        TypeIn("letter title", GuildField.MailTitle);
        TypeIn("letter", GuildField.MailBody);
        if (Guild.Mail.Body.Length > 0 || focus == GuildField.MailBody) return;
        var text = TextBoxOf(GuildField.MailBody);
        Popup.Parts.Add(Kit.Text("hint", T("$s_guild_mail_content"), LetterSize, PhoneKit.InField, text.X, text.Y + LinePitch / 2, width: text.W));
    }

    // ---- a gift

    void LayGift()
    {
        const int columns = 3;
        int g = M.Gap, b = M.Button, pitch = b + g, count = Guild.Receivers.Count, rows = (count + columns - 1) / columns;
        int least = pitch + M.Foot, whole = Math.Clamp((Inside.Bottom - TitleBar.Y - TitledHeight(least)) / pitch, 1, Math.Max(1, rows));
        var item = Guild.Slot is { } slot ? Guild.StorageItem(slot) : null;
        var inside = Titled(M.S(2100), TitledHeight(least + whole * pitch), Joined(T("$s_guild_stroage_gift"), item?.Name));
        Popup.Parts.Add(Kit.Text("receiver", Guild.GiftTo?.Name ?? T("$s_guild_stroage_gift_popup_select_member"), M.Big, Guild.GiftTo == null ? Soft : White, inside.X + g, inside.Y + b / 2, width: inside.W / 2 - 2 * g));
        int most = Math.Max(1, item?.Count ?? 1);
        var half = new PhoneRect(inside.X + inside.W / 2, inside.Y, inside.W - inside.W / 2, b);
        Steps(half, () => Guild.GiftCount, most, Guild.TypeGiftCount);
        var l = Popup.List;
        l.View = new PhoneRect(inside.X, inside.Y + pitch, inside.W, whole * pitch - g);
        l.Row = pitch;
        l.Rim = M.Rim;
        l.Content = Math.Max(0, rows * pitch - g);
        int wide = (inside.W - (columns - 1) * g) / columns;
        for (int i = 0; i < count; i++)
        {
            string name = Guild.Receivers[i].Name;
            bool on = Guild.GiftTo?.Name == name;
            var p = Kit.Button("receiver " + Id(i), new PhoneRect(i % columns * (wide + g), i / columns * pitch, wide, b), name, () => Guild.PickReceiver(name), on ? PhoneLook.CellOn : PhoneLook.Cell, size: M.Big);
            (p.Key, p.Chosen) = (name, on);
            l.Parts.Add(p);
        }
        if (l.Content > l.View.H) l.Bar = new PhoneRect(Popup.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H);
        Answers(inside, Guild.PickGiftOk, Guild.GiftTo == null ? T("$s_guild_stroage_gift_popup_select_member") : Wait);
    }
}
