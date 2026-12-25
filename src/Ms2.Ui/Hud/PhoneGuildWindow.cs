using System.Globalization;
using Ms2.Quest;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The guild window laid out for fingers: the open page's list left, the chosen member (guild, buff, item) with large buttons beside it,
/// the window's tabs right, and the five buttons of every page in the title bar. What it shows and what a tap does is
/// <see cref="GuildWindowState"/>'s, as for the window with a mouse; a tap on a row only chooses it. PhoneGuildWindow.Pages.cs has the
/// pages, PhoneGuildWindow.Popups.cs the small windows.
/// </summary>
public sealed partial class PhoneGuildWindow : PhoneWindow
{
    const double DetailWidth = 904, TabWidth = 248, ListLeast = 1300;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)(DetailWidth + TabWidth + ListLeast) + 32;
    const uint Gold = PhoneKit.Gold, White = PhoneKit.White, Soft = 0xccd2da, Away = 0x9aa3ae, Dimmed = 0x808080;

    // ---- the client's pictures

    const string Movie = "uiguilddialog#", MemberSign = Movie + "guild_member_renderer/m_symbolIcon@", MoneySign = Movie + "guild_skill_renderer/m_moneyIcon@",
        CupSign = Movie + "guild_champion_ship_page/m_championMark@_", SeasonSign = Movie + "guild_list_prev_match_renderer/m_rankIcon@_rank",
        DonePicture = Movie + "guild_renderer_raid_history/m_icon", TitlePicture = "component_v1#export_common_mainmanu@50";
    const int CupGrades = 7;
    static readonly string[] SortSigns = { "contribution", "accumContribution", "trophy", "itemLevel", "raid" }, Monies = { "meso", "guildFund", "guildEventFund" };
    static readonly (string Text, string Sign, GuildSort Name)[] Totals =
        { ("m_totalTrophy", "trophy", GuildSort.Trophy), ("m_totalItemLevel", "itemLevel", GuildSort.ItemLevel), ("m_totalCharLevel", "charLevel", GuildSort.Level) };
    static string TotalSign((string Text, string Sign, GuildSort Name) t) => Movie + "guild_info_page/" + t.Text + "/m_totalIcon@" + t.Sign;
    static string SortSign(int sort) => MemberSign + SortSigns[sort - (int)GuildSort.Contribution] + "_online";
    static readonly string TrophySign = MemberSign + "trophy_online";

    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures =
    [
        TitlePicture, DonePicture, CrownSign, BonusSign, CupIcon, PageBack, PageOn, PhoneQuestWindow.BoxOff, PhoneQuestWindow.BoxOn,
        .. SortSigns.Select(static s => MemberSign + s + "_online"), .. Monies.Select(static s => MoneySign + s), .. Totals.Select(TotalSign),
        .. Enumerable.Range(1, CupGrades).SelectMany(static n => new[] { CupSign + n.ToString(CultureInfo.InvariantCulture), SeasonSign + n.ToString(CultureInfo.InvariantCulture) }),
    ];

    // ---- the words the client has none for

    string Own(string name) => T("$s_ms2godot_guild_" + name);
    string More => T("$s_ms2godot_community_more");
    string T(string key) => Guild.Translate(key);
    string Said(string key, params object[] args) => ClientFormat.Format(T(key), args);
    static string Number(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The state behind the layout.</summary>
    sealed class Box(PhoneGuildWindow w) : GuildWindowState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => w.StepBack();
        protected override void Mark(GuildDirty what) => w.Changes(what);
        protected override void PageOpened() => w.PageIsOther();
        protected override void PopupChanged() => w.ShowPopup();
    }

    public GuildWindowState Guild { get; }
    readonly PhoneArea list, detail, tabs;
    public PhoneArea List => list;
    public PhoneArea Detail => detail;
    public PhoneArea Tabs => tabs;

    /// <summary>What a part of the window explains itself with, null for nothing.</summary>
    public Func<object[], string> Explain = static _ => null;
    /// <summary>The championship's grades with the points they begin at.</summary>
    public Func<IReadOnlyList<(string Label, string Amount)>> CupGradeRows = static () => Array.Empty<(string, string)>();
    /// <summary>The tooltip of a storage slot.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> ItemTooltip = static _ => null;
    /// <summary>The width of a picture file as a part of its height, 0 while it is not known.</summary>
    public Func<string, double> PictureShape = static _ => 0;
    /// <summary>A place of the screen on the stage, where the players' menu opens.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);

    readonly int pitch;

    public PhoneGuildWindow(PhoneKit kit) : base(kit)
    {
        int right = M.S(TabWidth), side = M.S(DetailWidth), g = M.Gap;
        tabs = AddArea("tabs", Inside.Right - right, right, true);
        detail = AddArea("details", tabs.Box.X - g - side, side, true);
        list = AddArea("list", Inside.X, detail.Box.X - g - Inside.X, true);
        CloseEdges = tabs.Box;
        // the title keeps its room, the buttons take the rest
        int from = Inside.X + M.S(560);
        OwnEdges = new PhoneRect(from, 0, detail.Box.Right - from, M.Button);
        pitch = M.Foot + g;
        Guild = new Box(this);
    }

    /// <summary>The words that wait for the translator; <paramref name="most"/>: the game's word for all there is of something.</summary>
    public void Start(string most)
    {
        if (!string.IsNullOrEmpty(most)) MostLabel = most;
        SetTitle(T("$s_guild_header_name"), TitlePicture);
        MarkAll();
    }
    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    /// <summary>What the window for another screen had open goes on in this one, the letter too when it was being written
    /// (<paramref name="letter"/>; a window that is gone has no small window any more).</summary>
    public void TakeOver(PhoneGuildWindow was, bool letter)
    {
        Guild.TakeOver(was.Guild, letter);
        if (Guild.Page == was.Guild.Page && was.picked is { } row) Pick(row);
    }

    void Changes(GuildDirty what)
    {
        if ((what & GuildDirty.Frame) != 0) { Mark(tabs); Mark(Bar); }
        if ((what & (GuildDirty.Page | GuildDirty.List)) != 0) Mark(list);
        // the time a buff has left stands beside the list only
        if ((what & (GuildDirty.Page | GuildDirty.List | GuildDirty.Time)) != 0) Mark(detail);
        if ((what & GuildDirty.Popup) != 0) Mark(Popup);
    }

    /// <summary>Another page begins at its top, with nothing chosen.</summary>
    void PageIsOther()
    {
        picked = null;
        list.List.Scroll.Jump(0);
        detail.List.Scroll.Jump(0);
        if (PopupName == SortMenu) ClosePopup();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == tabs) BuildTabs();
        else if (area == list) BuildList();
        else if (area == detail) BuildDetail();
    }

    // ---- what waits, and what a rank may not do

    string Wait => Guild.Free ? null : T("$s_ms2godot_mail_wait");
    /// <summary>Why a button cannot be used, null when it can.</summary>
    string Why(bool allowed, bool asks = true) => !allowed ? Own("no_right") : asks ? Wait : null;

    // ---- the tabs, and the buttons every page has

    void BuildTabs()
    {
        int count = Guild.Tabs.Count;
        if (count == 0) return;
        var cells = new PhoneKit.Cell[count];
        for (int i = 0; i < count; i++)
        {
            var t = Guild.Tabs[i];
            cells[i] = new PhoneKit.Cell("tab " + t.Name, Asks(t) ? Said(GuildWindowState.AskingLabel, Guild.Asking) : T(t.Label), () => PickTab(t.Name), Key: t.Name);
        }
        var view = tabs.Box.Less(M.S(3));
        Kit.Column(tabs, "tabs", view, Math.Max(Math.Max(M.Button, M.Tap + M.RowGap), (view.H + M.RowGap) / count), cells, Guild.Category);
    }

    bool Asks(GuildTab t) => t.Page == GuildPage.Accept && Guild.Asking > 0;

    void PickTab(string name)
    {
        for (int i = 0; i < Guild.Tabs.Count; i++) if (Guild.Tabs[i].Name == name) { Guild.PickTab(i); return; }
    }

    protected override void BuildOwn(PhoneRect box)
    {
        if (!Guild.InGuild) return;
        Kit.ButtonRow(Bar.Parts, "title bar", box, new PhoneKit.Cell[]
        {
            new("house", T("$s_guild_main_join_house"), Guild.PickHouse, Wait), new("donate", T("$s_guild_main_donate"), Guild.PickDonate, Wait),
            new("invite", T("$s_guild_main_invite"), Guild.PickInvite, Why(Guild.CanInvite, false)), new("mail", T("$s_guild_main_guild_mail"), Guild.PickMail, Why(Guild.CanMail, false)),
            new("attend", T("$s_guild_main_attend"), Guild.PickAttend, Wait, Look: Guild.AttendOpen ? PhoneLook.Yellow : PhoneLook.Grey),
        }, M.Big);
    }

    // ---- what is chosen in the list

    string picked;
    /// <summary>The chosen row of a page without members, null for none.</summary>
    public string Picked => picked;

    /// <summary>Chooses a row; what is known of it stands beside the list.</summary>
    public void Pick(string key)
    {
        if (picked == key) return;
        picked = key;
        detail.List.Scroll.Jump(0);
        Mark(detail);
        Mark(list);
    }

    static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The place of the chosen row; the first one's where something is always chosen, else -1.</summary>
    int At<T>(IReadOnlyList<T> rows, Func<T, string> key, bool first)
    {
        if (picked != null) for (int i = 0; i < rows.Count; i++) if (key(rows[i]) == picked) return i;
        return first && rows.Count > 0 ? 0 : -1;
    }

    // ---- the parts of the list

    /// <summary>Lays the area's list out: its view under <paramref name="top"/>, and cards one over the other.</summary>
    void Cards(int count, int top, Action<int, PhoneRect> card, int bottom = 0)
    {
        var l = list.List;
        int high = (bottom > 0 ? bottom : FootTop - M.Gap) - top;
        if (count * pitch - M.Gap > high) high = Math.Max(1, (high + M.Gap) / pitch) * pitch - M.Gap;      // whole rows
        l.View = new PhoneRect(list.Box.X + M.Gap, top, list.Box.W - 2 * M.Gap, high);
        l.Row = pitch;
        l.Rim = M.Rim;
        for (int i = 0; i < count; i++) card(i, new PhoneRect(0, i * pitch, l.View.W, M.Foot));
        Ends(list, Math.Max(0, count * pitch - M.Gap));
        if (count == 0) Kit.Paragraph(list.List.Parts, "empty", [new PhoneRun(Own("none"), Soft)], M.S(46), M.Gap, M.Gap, l.View.W - 2 * M.Gap);
    }

    /// <summary>How long the list's content is, and its bar.</summary>
    void Ends(PhoneArea a, int content)
    {
        var l = a.List;
        l.Content = content;
        l.Sized();
        l.Bar = content > l.View.H ? new PhoneRect(a.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H) : default;
    }

    /// <summary>A row of the list: a picture, two lines, and an amount with its sign at the right end, or before a <paramref name="last"/> picture.</summary>
    PhonePart Card(string name, PhoneRect box, bool on, Action tap, string title, string under, string picture = null, double shape = 1, bool gray = false,
        string amount = null, string sign = null, string key = null, uint amountColor = White, bool crown = false, string last = null)
    {
        var p = new PhonePart { Name = name, Key = key ?? name, Kind = PhoneKind.Field, Clicks = true, Look = on ? PhoneLook.CardOn : PhoneLook.Card, Chosen = on, Box = box, Tap = tap };
        int side = M.S(12), face = box.H - 2 * side, x = box.X + 2 * M.Gap, end = box.Right - 2 * M.Gap, middle = box.Y + box.H / 2;
        if (picture != null)
        {
            int wide = (int)Math.Round(face * shape);
            if (picture.Length > 0) p.Icons.Add(new PhoneIcon(picture, new PhoneRect(box.X + side, box.Y + side, wide, face), gray ? Dimmed : 0xffffff));
            x = box.X + side + wide + 2 * M.Gap;
        }
        if (last != null)
        {
            if (last.Length > 0) p.Icons.Add(new PhoneIcon(last, new PhoneRect(box.Right - side - face, box.Y + side, face, face)));
            end = box.Right - side - face - 2 * M.Gap;
        }
        if (!string.IsNullOrEmpty(amount))
        {
            int size = M.S(42);
            end -= (int)Math.Ceiling(Kit.Put(p, amount, size, gray ? Away : amountColor, end, middle, (end - x) / 2.0, align: PhoneAlign.Right)) + M.Gap;
            end -= Sign(p, sign, end, middle, M.S(52)) + M.Gap;
        }
        else if (sign != null) end -= Sign(p, sign, end, middle, M.S(72)) + M.Gap;
        bool two = !string.IsNullOrEmpty(under);
        int first = x, line = two ? middle - M.S(34) : middle;
        if (crown && Kit.Font.Shape(CrownSign) is > 0 and var worn)
        {
            int high = M.S(44), wide = (int)Math.Round(high * worn);
            p.Icons.Add(new PhoneIcon(CrownSign, new PhoneRect(x, line - high / 2, wide, high)));
            first += wide + M.Gap;
        }
        Kit.Put(p, title, M.S(46), gray ? Away : White, first, line, end - first);
        if (two) Kit.Put(p, under, M.S(38), gray ? Away : Soft, x, middle + M.S(32), end - x);
        list.List.Parts.Add(p);
        return p;
    }

    /// <summary>A picture of the client before <paramref name="end"/>; the width it takes.</summary>
    int Sign(PhonePart p, string sign, int end, int middle, int high)
    {
        if (sign == null || Kit.Font.Shape(sign) is not (> 0 and var shape)) return 0;
        int wide = Math.Max(1, (int)Math.Round(high * shape));
        p.Icons.Add(new PhoneIcon(sign, new PhoneRect(end - wide, middle - high / 2, wide, high)));
        return wide;
    }

    /// <summary>A line of the page's foot.</summary>
    void FootText(string name, string text, int x, int width, uint color = White)
    {
        if (!string.IsNullOrEmpty(text)) list.Parts.Add(Kit.Text(name, text, M.S(44), color, x, FootTop + M.Foot / 2, width: width));
    }

    /// <summary>A number in the foot with its label, or without it where there is no room for both.</summary>
    void FootNumber(string name, string label, string number, int x, int width)
    {
        string both = label + "  " + number;
        FootText(name, Kit.Width(both, M.Small) <= width ? both : number, x, width);
    }

    /// <summary>A box to tick with its words.</summary>
    static PhoneKit.Cell Tick(string name, string label, bool on, Action tap, string why = null, PhoneLook look = PhoneLook.Grey) =>
        new(name, label, tap, why, on ? PhoneQuestWindow.BoxOn : PhoneQuestWindow.BoxOff, look, Lined: true);

    // ---- the parts beside the list

    /// <summary>The picture, the name and a line under it; returns where the rest begins.</summary>
    int Head(string name, string info, string picture, double shape = 1, string key = null, bool gray = false, uint color = Gold)
    {
        var c = ContentOf(detail);
        int face = M.S(232), x = c.X + M.Gap, middle = c.Y + face / 2;
        if (picture != null)
        {
            int wide = (int)Math.Round(face * shape), high = face;
            // a wide picture leaves room for the name
            if (wide > c.W / 2) (wide, high) = (c.W / 2, Math.Max(1, (int)Math.Round(c.W / 2 / shape)));
            var p = new PhonePart { Name = "face", Kind = PhoneKind.Picture, Key = key, Box = new PhoneRect(c.X, middle - high / 2, wide, high) };
            if (picture.Length > 0) p.Icons.Add(new PhoneIcon(picture, p.Box, gray ? Dimmed : 0xffffff));
            detail.Parts.Add(p);
            x = c.X + wide + 2 * M.Gap;
        }
        int room = c.Right - M.Gap - x, size = M.S(56);
        var (lines, fit) = Kit.Fit(name, size, room, M.S(130));
        int step = PhoneKit.LinePitch(fit), under = string.IsNullOrEmpty(info) ? 0 : M.S(66), y = middle - ((lines.Length - 1) * step + under) / 2;
        for (int i = 0; i < lines.Length; i++) detail.Parts.Add(Kit.Text("name " + i, lines[i], fit, color, x, y + i * step, width: room));
        if (under > 0) detail.Parts.Add(Kit.Text("info", info, M.S(42), White, x, y + (lines.Length - 1) * step + under, width: room));
        int top = c.Y + face + M.Gap;
        detail.Parts.Add(Kit.Divider(c.X, top, c.W));
        return top + M.S(3) + M.Gap;
    }

    /// <summary>The rows of buttons at the bottom, from the top one to the last; returns where they begin.</summary>
    int Buttons(string key, params PhoneKit.Cell[][] rows)
    {
        var c = ContentOf(detail);
        int bottom = FootTop + M.Foot;
        for (int i = rows.Length - 1; i >= 0; i--)
        {
            if (rows[i].Length == 0) continue;
            bottom -= M.Foot;
            // a finger on one of them means the row it was put on
            for (int k = 0; k < rows[i].Length; k++) rows[i][k] = rows[i][k] with { Key = rows[i][k].Key ?? key };
            Kit.ButtonRow(detail.Parts, "buttons " + i, new PhoneRect(c.X, bottom, c.W, M.Foot), rows[i], M.Big);
            bottom -= M.Gap;
        }
        return bottom;
    }

    int LastRow(string key, PhoneKit.Cell[] row) => Buttons(key, new[] { row });

    /// <summary>Nobody is chosen: says so in place of the buttons.</summary>
    void ChooseFirst(int count)
    {
        var c = ContentOf(detail);
        if (count > 0) Kit.Paragraph(detail.Parts, "choose", [new PhoneRun(Own("choose"), Soft)], M.S(46), c.X + M.Gap, c.Y + M.Gap, c.W - 2 * M.Gap);
    }

    /// <summary>What there is to read, in an area's list: lines of text, and labels with their values.</summary>
    ref struct Reading(PhoneGuildWindow w, PhoneArea area)
    {
        int y, n;
        readonly int size = w.M.Text(42), line = PhoneKit.LinePitch(w.M.Text(42)), wide = area.List.View.W;
        readonly PhoneKit kit = w.Kit;
        readonly List<PhonePart> into = area.List.Parts;
        public readonly int Y => y;

        public void Gap() { if (y > 0) y += w.M.Gap; }
        public void Rule() { if (y == 0) return; into.Add(kit.Divider(0, y, wide)); y += w.M.S(3) + w.M.Gap; }

        /// <summary>A text of the game with its colours and signs, or one that a player wrote (<paramref name="plain"/>), which has none.</summary>
        public void Say(string text, uint color = White, bool plain = false, int big = 0)
        {
            if (string.IsNullOrEmpty(text)) return;
            int s = big > 0 ? big : size, step = PhoneKit.LinePitch(s);
            if (plain)
                foreach (string part in text.ReplaceLineEndings("\n").Split('\n'))
                {
                    if (part.Trim().Length == 0) { y += step; continue; }
                    y = kit.Paragraph(into, "text " + n++, [new PhoneRun(part, color)], s, 0, y, wide);
                }
            else
                foreach (var part in PhoneMarkup.Paragraphs(text, color))
                {
                    if (part.Count == 0) { y += step; continue; }
                    // the text names a picture of the window's own movie as one of the shared ones
                    for (int i = 0; i < part.Count; i++) if (part[i].Icon == CupWord) part[i] = part[i] with { Icon = CupIcon };
                    y = kit.Paragraph(into, "text " + n++, part, s, 0, y, wide);
                }
            y += w.M.Gap;
        }

        /// <summary>A label at the left end and its value at the right one, with a sign before it; a value that has no room beside its
        /// label stands under it.</summary>
        public void Pair(string label, string value, string sign = null, uint color = White)
        {
            if (string.IsNullOrEmpty(value)) return;
            label = PhoneMarkup.Text(label);
            int high = w.M.S(48), shaped = sign != null && kit.Font.Shape(sign) is > 0 and var s ? (int)Math.Round(high * s) : 0;
            double need = kit.Width(value, size) + (shaped > 0 ? shaped + w.M.Gap : 0), named = label.Length > 0 ? kit.Width(label, size) + 2 * w.M.Gap : 0;
            bool under = named + need > wide && label.Length > 0;
            if (label.Length > 0) into.Add(kit.Text("label " + n, label, size, Soft, 0, y + line / 2, width: under ? wide : wide - need - 2 * w.M.Gap));
            if (under) y += line;
            var p = kit.Text("value " + n++, value, size, color, wide, y + line / 2, PhoneAlign.Right, wide - (shaped > 0 ? shaped + w.M.Gap : 0));
            into.Add(p);
            if (shaped > 0)
            {
                var box = new PhoneRect(p.Box.X - w.M.Gap - shaped, y + (line - high) / 2, shaped, high);
                var icon = new PhonePart { Name = "sign " + n, Kind = PhoneKind.Picture, Box = box };
                icon.Icons.Add(new PhoneIcon(sign, box));
                into.Add(icon);
            }
            y += Math.Max(line + w.M.Gap / 2, shaped > 0 ? high + w.M.Gap : 0);
        }

        /// <summary>A picture of the client by itself.</summary>
        public void Picture(string sign, int high)
        {
            if (kit.Font.Shape(sign) is not (> 0 and var shape)) return;
            var box = new PhoneRect(0, y, Math.Min(wide, (int)Math.Round(high * shape)), high);
            var p = new PhonePart { Name = "picture " + n++, Kind = PhoneKind.Picture, Box = box };
            p.Icons.Add(new PhoneIcon(sign, box));
            into.Add(p);
            y += high + w.M.Gap;
        }

        /// <summary>A round: who fought for the two guilds, one name under the other at both ends, and how it ended in the middle.</summary>
        public void Round(string left, string result, string right, uint color)
        {
            double middle = kit.Width(result, size) + 2 * w.M.Gap, side = (wide - middle) / 2;
            string[] a = left.Split(','), b = right.Split(',');
            for (int i = 0; i < a.Length; i++) if (a[i].Trim() is { Length: > 0 } name) into.Add(kit.Text($"left {n} {i}", name, size, White, 0, y + i * line + line / 2, width: side));
            into.Add(kit.Text("result " + n, result, size, color, wide / 2, y + line / 2, PhoneAlign.Middle));
            for (int i = 0; i < b.Length; i++) if (b[i].Trim() is { Length: > 0 } name) into.Add(kit.Text($"right {n} {i}", name, size, White, wide, y + i * line + line / 2, PhoneAlign.Right, side));
            n++;
            y += Math.Max(a.Length, b.Length) * line + w.M.Gap;
        }

        /// <summary>A bar that is full to a part, with its text on it.</summary>
        public void Gauge(double rate, string text)
        {
            int high = w.M.S(64);
            w.Gauge(into, new PhoneRect(0, y, wide, high), rate, text);
            y += high + w.M.Gap;
        }

        public readonly void End() => w.Ends(area, y);
    }

    /// <summary>Begins what is read in an area, between two heights.</summary>
    Reading Read(PhoneArea a, int top, int bottom)
    {
        a.List.View = new PhoneRect(a.Box.X + 2 * M.Gap, top, a.Box.W - 4 * M.Gap, Math.Max(1, bottom - top));
        a.List.Row = 0;
        a.List.Rim = M.Rim;
        return new Reading(this, a);
    }

    void Gauge(List<PhonePart> into, PhoneRect box, double rate, string text)
    {
        into.Add(new PhonePart { Name = "gauge", Kind = PhoneKind.Line, Look = PhoneLook.Field, Box = box });
        int full = (int)Math.Round(box.W * Math.Clamp(rate, 0, 1));
        if (full > M.S(28)) into.Add(new PhonePart { Name = "gauge full", Kind = PhoneKind.Line, Look = PhoneLook.CardOn, Box = box with { W = full } });
        if (!string.IsNullOrEmpty(text)) into.Add(Kit.Text("gauge text", PhoneMarkup.Text(text), M.S(40), White, box.X + box.W / 2, box.Y + box.H / 2, PhoneAlign.Middle, box.W - 2 * M.Gap));
    }

    /// <summary>The player's menu opens under the finger.</summary>
    Action Menu(Action<double, double> open) => () => { var (x, y) = OnStage(LastTap.X, LastTap.Y); open(x, y); };
}
