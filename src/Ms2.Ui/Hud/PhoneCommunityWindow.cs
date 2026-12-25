using System.Linq;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The friends window laid out for fingers: the chosen player with large buttons left, the list in the middle, its tabs right. What it
/// shows and what a tap does is <see cref="CommunityModel"/>'s, as for the window with a mouse; a tap on a row only chooses it.
/// </summary>
public sealed class PhoneCommunityWindow : PhoneWindow
{
    const double DetailWidth = 904, TabWidth = 248, ListLeast = 1300;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)(DetailWidth + TabWidth + ListLeast) + 32;
    const uint Gold = PhoneKit.Gold, White = PhoneKit.White, Soft = 0xccd2da, Away = 0x9aa3ae, Dimmed = 0x808080;

    // ---- the client's pictures

    const string Movie = "uicommunitydialog#", TabIcon = Movie + "community_tab_icon_";
    const string PartySign = Movie + "icon_party", FriendSign = Movie + "icon_buddy";
    static readonly string[] TabIcons = { TabIcon + "player", TabIcon + "buddy", TabIcon + "recv", TabIcon + "ban", TabIcon + "homeblock" };
    /// <summary>All pictures the window shows, to be made before it opens.</summary>
    public static readonly string[] Pictures = TabIcons.Append(PartySign).Append(FriendSign).ToArray();
    /// <summary>The picture that only data sets with the tab for blocked houses have.</summary>
    public static readonly string HomePicture = TabIcons[^1];

    static readonly string[] TabKeys = { "$s_buddy_tab_player", "$s_buddy_tab_list", "$s_buddy_tab_recvlist", "$s_buddy_tab_banlist", "$s_buddy_tab_homeblocklist" };
    static readonly string[] EmptyKeys = { null, "$s_buddy_empty_buddy", "$s_buddy_empty_recv", "$s_buddy_empty_ban", "$s_buddy_empty_homeblock" };
    static readonly string[] TrophyKeys = { "$s_tooltip_trophy_combat", "$s_tooltip_trophy_adventure", "$s_tooltip_trophy_life" };
    const string OwnKey = "$s_ms2godot_community_";
    /// <summary>The client's text for a key.</summary>
    public Func<string, string> Translate = static key => key;
    string T(string key) => Translate(key);
    string Own(string name) => T(OwnKey + name);
    /// <summary>The player menu's text for one of its items (<see cref="PopupMenuController"/>), which the buttons here share.</summary>
    public Func<int, string> MenuText = static id => "#" + id.ToString("x", System.Globalization.CultureInfo.InvariantCulture);

    public CommunityModel Model { get; }
    readonly PhoneArea detail, list, tabs;
    public PhoneArea Detail => detail;
    public PhoneArea List => list;
    public PhoneArea Tabs => tabs;

    /// <summary>The menu of the chosen player was asked for at a place on the screen.</summary>
    public Action<int, double, double> MenuAsked;

    string chosen;
    /// <summary>The chosen player's row, -1 for none. The row is found by its player, wherever the list puts it.</summary>
    public int Chosen => chosen == null ? -1 : Model.IndexOf(chosen);

    readonly int pitch;
    int firstRow, lastRow = -1;

    public PhoneCommunityWindow(PhoneKit kit, bool homeTab) : base(kit)
    {
        int right = M.S(TabWidth), left = M.S(DetailWidth), g = M.Gap;
        detail = AddArea("player", Inside.X, left, true);
        list = AddArea("list", Inside.X + left + g, Inside.W - left - right - 2 * g, true);
        tabs = AddArea("tabs", Inside.Right - right, right, true);
        CloseEdges = tabs.Box;
        OwnEdges = list.Box;
        pitch = M.Foot + g;
        Model = new CommunityModel(homeTab)
        {
            CoversStage = true,
            Size = () => (M.Screen.Width, M.Screen.Height),
            Changed = Changes,
            Restarted = () => { Choose(null); list.List.Scroll.Jump(0); },
            Reveal = ToRow,
        };
    }

    public void Start()
    {
        SetTitle(T("$s_buddy_title"), TabIcons[1]);
        MarkAll();
    }

    public void Closed() => Rest();

    /// <summary>What a window made for another screen takes over from the one before it.</summary>
    public void Choose(string id)
    {
        if (chosen == id) return;
        chosen = id;
        detail.List.Scroll.Jump(0);
        Mark(detail);
        Mark(list);
    }

    void Changes(CommunityChange what)
    {
        if ((what & CommunityChange.Tabs) != 0) Mark(tabs);
        if ((what & (CommunityChange.Count | CommunityChange.Rows | CommunityChange.Tabs)) != 0) { Resize(); Mark(list); }
        if ((what & (CommunityChange.Rows | CommunityChange.Tabs)) == 0) return;
        if (chosen != null && Model.IndexOf(chosen) < 0) chosen = null;     // gone: the buttons do not pass to another player
        Mark(detail);
    }

    public override bool Counting => base.Counting || Model.Counting;

    public override void Advance(double dt)
    {
        base.Advance(dt);
        Model.Advance(dt);
        KeepNear();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == detail) BuildDetail();
        else if (area == list) BuildList();
        else if (area == tabs) BuildTabs();
    }

    // ---- the tabs

    void BuildTabs()
    {
        var cells = new PhoneKit.Cell[Model.TabCount];
        for (int i = 0; i < cells.Length; i++)
        {
            int tab = i;
            cells[i] = new PhoneKit.Cell("tab " + i, T(TabKeys[i]), () => Model.PickTab(tab), Icon: TabIcons[i]);
        }
        var view = tabs.Box.Less(M.S(3));
        Kit.Column(tabs, "tabs", view, (view.H + M.RowGap) / cells.Length, cells, Model.Tab);
        foreach (var p in tabs.List.Parts)
            for (int i = 0; i < cells.Length; i++)
                if (p.Name == cells[i].Name) p.Dot = Model.IsNew(i);
    }

    // ---- the list

    PhoneRect ListView
    {
        get
        {
            int top = ContentTop, high = FootTop - M.Gap - top;
            if (Model.RowCount * pitch - M.Gap > high) high = Math.Max(1, (high + M.Gap) / pitch) * pitch - M.Gap;
            return new(list.Box.X + M.Gap, top, list.Box.W - 2 * M.Gap, high);
        }
    }

    void Resize()
    {
        list.List.View = ListView;
        list.List.Row = pitch;
        list.List.Content = Math.Max(0, Model.RowCount * pitch - M.Gap);
        list.List.Sized();
    }

    void ToRow(int row)
    {
        Resize();
        int y = row * pitch, at = list.List.Scroll.Offset;
        if (y < at || y + M.Foot > at + list.List.View.H) list.List.Scroll.Jump(y);
        else if (list.List.Scroll.Running) list.List.Scroll.Jump(at);
        Mark(list);
    }

    (int First, int Last) Near()
    {
        int at = list.List.Scroll.Offset, view = list.List.View.H;
        return (Math.Max(0, (at - view) / pitch), Math.Min(Model.RowCount - 1, (at + 2 * view) / pitch));
    }

    /// <summary>Only the rows near the shown ones are made; before the list comes to the end of them it is made anew.</summary>
    void KeepNear()
    {
        if (list.Stale || Model.RowCount == 0) return;
        int at = list.List.Scroll.Offset, half = list.List.View.H / 2;
        bool above = firstRow > 0 && at - half < firstRow * pitch;
        bool below = lastRow < Model.RowCount - 1 && at + list.List.View.H + half > (lastRow + 1) * pitch;
        if (!above && !below) return;
        Mark(list);
        Settle();
    }

    void BuildList()
    {
        var l = list.List;
        Resize();
        l.Clear();
        l.Rim = M.Rim;
        (firstRow, lastRow) = Near();
        for (int i = firstRow; i <= lastRow; i++) l.Parts.Add(RowPart(Model.Rows[i], i, l.View.W));
        if (Model.RowCount == 0 && EmptyKeys[Model.Tab] is { } none)
        {
            int size = M.S(46), line = PhoneKit.LinePitch(size), y = M.Gap;
            foreach (var runs in Kit.Wrap([new PhoneRun(PhoneMarkup.Text(T(none)), Soft)], size, l.View.W - 4 * M.Gap))
            {
                string text = string.Concat(runs.Select(r => r.Text));
                l.Parts.Add(Kit.Text("empty " + l.Parts.Count, text, size, Soft, l.View.W / 2, y + line / 2, PhoneAlign.Middle, l.View.W - 2 * M.Gap));
                y += line;
            }
        }
        l.Bar = l.Content > l.View.H ? new PhoneRect(list.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H) : default;

        // the foot: how many there are, and the button that asks for a name
        var foot = FootOf(list);
        int room = foot.W - 2 * M.Gap;
        if (Model.CanAdd)
        {
            int wide = Math.Min(M.S(620), foot.W / 2), left = foot.X + (foot.W - wide) / 2;
            list.Parts.Add(Kit.Button("add", new PhoneRect(left, foot.Y, wide, foot.H),
                T(Model.AddsBlocked ? "$s_buddy_addban" : "$s_buddy_addbuddy"), Model.AskPerson, size: M.Big));
            room = left - foot.X - 2 * M.Gap;
        }
        if (PhoneMarkup.Text(Model.Count) is { Length: > 0 } count)
            list.Parts.Add(Kit.Text("count", count, M.S(44), White, foot.X + M.Gap, foot.Y + foot.H / 2, PhoneAlign.Left, room));
    }

    PhonePart RowPart(CommunityRow row, int index, int width)
    {
        string id = row.Id;
        bool on = !row.Vip && id == chosen;
        var p = new PhonePart
        {
            Name = row.Vip ? "vip" : "row " + id, Key = id, Kind = PhoneKind.Field, Clicks = true, Chosen = on, Dot = row.New,
            Look = on ? PhoneLook.CardOn : PhoneLook.Card, Box = new PhoneRect(0, index * pitch, width, M.Foot),
            Tap = row.Vip ? Model.OpenVip : () => Choose(id),
        };
        int side = M.S(12), face = M.Foot - 2 * side, x = side + face + 2 * M.Gap, middle = p.Box.Y + M.Foot / 2, end = width - 2 * M.Gap;
        Face(p, row, new PhoneRect(side, p.Box.Y + side, face, face));
        if (row.New) end -= M.S(24);
        if (row.Vip)
        {
            Put(p, T("$s_buddy_vip_name"), M.S(46), Gold, x, middle - M.S(34), end - x);
            Put(p, PhoneMarkup.Text(T("$s_buddy_vip_desc")), M.S(38), Soft, x, middle + M.S(32), end - x, cut: true);
            return p;
        }
        // signs at the right end, in the same columns in every row
        int sign = M.S(60);
        if (Model.Tab == CommunityModel.Nearby)
        {
            end -= sign;
            if (row.Friend) Sign(p, FriendSign, end, middle, sign);
            end -= sign + M.Gap;
            if (row.Party) Sign(p, PartySign, end, middle, sign);
            end -= M.Gap;
        }
        uint name = row.Offline || row.Waiting ? Away : White, note = row.Offline || row.Waiting ? Away : Soft;
        double used = Put(p, row.Name, M.S(46), name, x, middle - M.S(34), end - x);
        int after = x + (int)Math.Ceiling(used) + 2 * M.Gap;
        if (end - after > M.S(120)) Put(p, PhoneMarkup.Text(row.Info), M.S(38), note, after, middle - M.S(34), end - after, cut: true);
        Put(p, Under(row), M.S(38), note, x, middle + M.S(32), end - x, cut: true);
        return p;
    }

    /// <summary>The second line of a row: what the tab is about.</summary>
    string Under(CommunityRow row) => PhoneMarkup.Text(Model.Tab switch
    {
        CommunityModel.Requests when row.Message.Length > 0 => row.Message,
        CommunityModel.Blocked or CommunityModel.HomeBlocked when row.Memo.Length > 0 => row.Memo,
        _ => row.State,
    });

    void Face(PhonePart p, CommunityRow row, PhoneRect box)
    {
        if (row.Picture.Length > 0)
            p.Icons.Add(new PhoneIcon(row.Picture, box, row.Offline || row.Waiting || Model.Tab == CommunityModel.Requests ? Dimmed : 0xffffff));
    }

    void Sign(PhonePart p, string picture, int x, int middle, int column)
    {
        double shape = Kit.Font.Shape(picture);
        if (shape <= 0) return;
        int h = M.S(52), w = Math.Max(1, (int)Math.Round(h * shape));
        if (w > column) (h, w) = (Math.Max(1, h * column / w), column);
        p.Icons.Add(new PhoneIcon(picture, new PhoneRect(x + (column - w) / 2, middle - h / 2, w, h)));
    }

    double Put(PhonePart p, string s, int size, uint color, int x, int middle, double room, bool cut = false)
    {
        if (string.IsNullOrEmpty(s) || room <= 0) return 0;
        int small = Math.Min(size, M.Small);
        if (!cut) while (size > small && Kit.Width(s, size) > room) size = Math.Max(small, size - Math.Max(1, size / 16));
        if (Kit.Width(s, size) > room) s = Kit.Cut(s, size, room);
        p.Texts.Add(new PhoneText(s, size, color, x, middle, PhoneAlign.Left));
        return Kit.Width(s, size);
    }

    // ---- the chosen player

    void BuildDetail()
    {
        var l = detail.List;
        l.Clear();
        l.View = l.Bar = default;
        var content = ContentOf(detail);
        int at = Chosen;
        if (at < 0)
        {
            if (Model.RowCount > 0) Lines(detail.Parts, "choose", Own("choose"), M.S(46), Soft, content.X + M.Gap, content.Y + M.Gap, content.W - 2 * M.Gap);
            return;
        }
        var row = Model.Rows[at];
        int face = M.S(232), x = content.X + face + 2 * M.Gap, room = content.Right - M.Gap - x, middle = content.Y + face / 2;
        var head = new PhonePart { Name = "face", Kind = PhoneKind.Picture, Key = row.Id, Box = new PhoneRect(content.X, content.Y, face, face) };
        Face(head, row, head.Box);
        detail.Parts.Add(head);
        detail.Parts.Add(Kit.Text("name", row.Name, M.S(58), Gold, x, middle - M.S(48), PhoneAlign.Left, room));
        detail.Parts.Add(Kit.Text("info", PhoneMarkup.Text(row.Info), M.S(44), White, x, middle + M.S(36), PhoneAlign.Left, room));
        int top = content.Y + face + M.Gap;
        detail.Parts.Add(Kit.Divider(content.X, top, content.W));
        top += M.S(3) + M.Gap;

        var lines = Buttons(row);
        int foot = FootOf(detail).H, bottom = FootTop + foot;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            bottom -= foot;
            Kit.ButtonRow(detail.Parts, "buttons " + i, new PhoneRect(content.X, bottom, content.W, foot), lines[i], M.Big);
            bottom -= M.Gap;
        }

        // what there is to read about the player, between the head and the buttons
        l.View = new PhoneRect(content.X + M.Gap, top, content.W - 2 * M.Gap, Math.Max(1, bottom - top));
        l.Rim = M.Rim;
        int y = 0, wide = l.View.W;
        void Say(string name, string text, uint color)
        {
            if (string.IsNullOrEmpty(text = PhoneMarkup.Text(text))) return;
            y = Lines(l.Parts, name, text, M.S(42), color, 0, y, wide) + M.Gap;
        }
        Say("state", row.State, row.Offline || row.Waiting ? Away : White);
        Say("address", row.Address, Soft);
        Say("message", row.Message, Soft);
        Say("today", row.TodayMemo, Soft);
        if (Model.HasMemos) Say("memo", row.Memo, White);
        if (!row.Waiting && Model.TrophiesOf?.Invoke(row.Id) is { } t)
        {
            var amounts = new[] { t.Combat, t.Adventure, t.Life };
            for (int i = 0; i < amounts.Length; i++)
            {
                int line = PhoneKit.LinePitch(M.S(42));
                string amount = amounts[i].ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
                double need = Kit.Width(amount, M.S(42));
                l.Parts.Add(Kit.Text("trophy " + i, PhoneMarkup.Text(T(TrophyKeys[i])), M.S(42), Soft, 0, y + line / 2, PhoneAlign.Left, wide - need - 2 * M.Gap));
                l.Parts.Add(Kit.Text("amount " + i, amount, M.S(42), White, wide, y + line / 2, PhoneAlign.Right));
                y += line;
            }
        }
        l.Content = Math.Max(0, y);
        l.Sized();
        l.Bar = l.Content > l.View.H ? new PhoneRect(detail.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H) : default;
    }

    /// <summary>Writes a text over as many lines as it needs; returns where the next one begins.</summary>
    int Lines(List<PhonePart> into, string name, string text, int size, uint color, int x, int y, int width)
    {
        int line = PhoneKit.LinePitch(size), n = 0;
        foreach (var runs in Kit.Wrap([new PhoneRun(text, color)], size, width))
        {
            into.Add(Kit.Line(name + " " + n++, runs, size, x, y, line));
            y += line;
        }
        return y;
    }

    /// <summary>The buttons of a player, from top to bottom: the same places for everyone in a tab.</summary>
    List<PhoneKit.Cell[]> Buttons(CommunityRow row)
    {
        string id = row.Id;
        int At() => Model.IndexOf(id);
        string wait = Model.CanAnswer(At()) ? null : "";
        var more = new PhoneKit.Cell("more", Own("more"), () => MenuAsked?.Invoke(At(), LastTap.X, LastTap.Y), Key: id);
        return Model.Tab switch
        {
            CommunityModel.Requests =>
            [
                [
                    new("decline", T("$s_buddy_deny"), () => Model.Decline(At()), wait, Key: id),
                    new("accept", T("$s_buddy_admit"), () => Model.Accept(At()), wait, Look: PhoneLook.Yellow, Key: id),
                ],
            ],
            CommunityModel.Blocked or CommunityModel.HomeBlocked =>
            [
                [new("note", MenuText(Model.Tab == CommunityModel.HomeBlocked ? PopupMenuController.HomeBlockMemo : PopupMenuController.EditBlockReason), () => Model.EditMemo(id, false), Key: id)],
                [more],
            ],
            _ when row.Waiting =>
            [
                [new("cancel", T("$s_buddy_cancelbuddy"), () => Model.Cancel(At()), wait, Key: id)],
                [more],
            ],
            _ =>
            [
                [new("whisper", MenuText(PopupMenuController.Whisper), () => Model.Whisper(At()), Model.CanWhisper(At()) ? null : PhoneMarkup.Text(row.State), Look: PhoneLook.Yellow, Key: id)],
                [
                    new("visit", T("$s_buddy_homevisit"), () => Model.Visit(At()), Model.CanVisit(At()) ? null : "", Key: id),
                    more,
                ],
            ],
        };
    }
}
