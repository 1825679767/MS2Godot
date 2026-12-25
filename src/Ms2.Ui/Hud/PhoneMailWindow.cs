using System.Globalization;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The mailbox laid out for fingers: the open letter left with its large button, the letters right under the two tabs. What it shows
/// and what a tap does is <see cref="MailWindowState"/>'s, as for the window with a mouse.
/// </summary>
public sealed class PhoneMailWindow : PhoneWindow
{
    const double LetterWidth = 1000, ListLeast = 1436;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)(LetterWidth + ListLeast) + 16;
    const uint Gold = PhoneKit.Gold, Soft = 0xccd2da, Money = 0xffe08a;

    // ---- the client's pictures

    const string Movie = "uimaillistdialog#", Shared = "component_v1#";
    public const string TitlePicture = Shared + "export_common_mainmanu@70";
    const string BoxOff = Movie + "export_checkbox@up:all", BoxOn = Movie + "export_checkbox@selected_up:all";
    const string GiftPicture = Movie + "maillist_renderer_mail/m_content/m_attachment", WritePicture = Movie + "maillist_icon_send:alpha";
    const string BackPicture = Movie + "export_btn_page_prev:alpha", OnPicture = Movie + "export_btn_page_next:alpha";
    const string MesoPicture = Shared + "export_icon_meso", MeratPicture = Shared + "export_icon_merat", MeratRedPicture = Movie + "export_icon_redmerat";
    static string AmountPicture(MailMoney kind) => kind switch
    {
        MailMoney.Meso => MesoPicture, MailMoney.Merat => MeratPicture, MailMoney.MeratRed => MeratRedPicture, _ => null,
    };
    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures =
    [
        TitlePicture, BoxOff, BoxOn, GiftPicture, WritePicture, BackPicture, OnPicture, MesoPicture, MeratPicture, MeratRedPicture,
        .. TokenCurrency.Signs,
    ];

    // ---- the words the client has none for

    const string OwnKey = "$s_ms2godot_mail_";
    string Own(string name) => T(OwnKey + name);

    sealed class Box(PhoneMailWindow w) : MailWindowState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => w.StepBack();
        protected override void Mark(MailDirty what) => w.Changes(what);
        protected override void Opened() => w.LetterOpened();
        protected override void RowsChanged() => w.RowsAreOthers();
    }

    readonly PhoneArea letter, list;
    public MailWindowState Mail { get; }
    public PhoneArea LetterArea => letter;
    public PhoneArea List => list;

    /// <summary>The tooltip of an item in the open letter, by its slot.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> ItemTooltip = static _ => null;
    /// <summary>A pixel of the screen on the dialog's stage, for the menu that opens there.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);

    readonly int pitch;
    int listTab = -1, listPage;

    public PhoneMailWindow(PhoneKit kit) : base(kit)
    {
        int left = M.S(LetterWidth), g = M.Gap;
        letter = AddArea("letter", Inside.X, left, true);
        list = AddArea("list", Inside.X + left + g, Inside.W - left - g, true);
        // over the tab of the players' letters
        int write = Kit.TabLeft(ContentOf(list), MailWindowState.Tabs, MailWindowState.PlayerTab);
        OwnEdges = new PhoneRect(write, 0, M.SafeRight - M.Button - g - write, M.Button);
        Mail = new Box(this);
        pitch = M.Foot + g;
    }

    string T(string key) => Mail.Translate(key);
    static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_mail_dialog_title"), TitlePicture); MarkAll(); }
    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    protected override void BuildOwn(PhoneRect box) =>
        Bar.Parts.Add(Kit.Button("write", box, T("$s_mail_new"), Mail.PickWrite, PhoneLook.Yellow, size: M.Big, icon: WritePicture, iconHeight: M.S(56), row: "title bar"));

    void Changes(MailDirty what)
    {
        if ((what & (MailDirty.List | MailDirty.Tabs | MailDirty.Page | MailDirty.Buttons)) != 0) Mark(list);
        if ((what & (MailDirty.Letter | MailDirty.LetterPlace | MailDirty.Actions | MailDirty.List)) != 0) Mark(letter);
    }

    /// <summary>Another letter begins at its top, and the details of an item go with the letter they are from.</summary>
    void LetterOpened()
    {
        letter.List.Scroll.Jump(0);
        if (PopupName == ItemPopup) ClosePopup();
    }

    /// <summary>Another tab or page begins at its top; a list that only lost a letter stays where it is.</summary>
    void RowsAreOthers()
    {
        if ((listTab, listPage) == (Mail.Tab, Mail.PageNumber)) return;
        (listTab, listPage) = (Mail.Tab, Mail.PageNumber);
        list.List.Scroll.Jump(0);
    }

    protected override void BeforeSettle()
    {
        // something was taken while an item's details are open: the others moved up, and the slot holds another one or none
        if (PopupName == ItemPopup && (Mail.Letter?.Slots ?? 0) != itemsThen) ClosePopup();
        RowsAreOthers();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == letter) BuildLetter();
        else if (area == list) BuildList();
    }

    // ---- the letters

    void BuildList()
    {
        var content = ContentOf(list);
        var tabs = new PhoneKit.Cell[MailWindowState.Tabs];
        for (int i = 0; i < tabs.Length; i++)
        {
            int tab = i, unread = Mail.Unread(i);
            tabs[i] = new("tab " + i, T(MailWindowState.TabLabel(i)) + (unread > 0 ? " (" + unread.ToString(CultureInfo.InvariantCulture) + ")" : ""), () => Mail.PickTab(tab));
        }
        Kit.TabRow(list.Parts, "tabs", new PhoneRect(content.X, content.Y, content.W, M.Foot), tabs, Mail.Tab, M.Big);
        BuildFoot(FootOf(list));

        var l = list.List;
        l.Clear();
        l.Rim = M.Rim;
        int top = content.Y + pitch, high = FootTop - M.Gap - top, count = Mail.Rows.Count;
        // only whole rows show, and they share the room that is left over
        int whole = Math.Max(1, (high + M.Gap) / pitch), step = Math.Max(pitch, (high + M.Gap) / whole);
        if (count > whole) high = whole * step - M.Gap;
        l.View = new PhoneRect(content.X, top, content.W, high);
        l.Row = step;
        l.Content = Math.Max(0, count * step - M.Gap);
        for (int i = 0; i < count; i++) BuildRow(i, i * step, content.W, step - M.Gap);
        l.Bar = l.Content > high ? new PhoneRect(list.Box.Right - M.S(11), top, M.S(6), high) : default;
        l.Sized();
    }

    /// <summary>What is done with the ticked letters, and the pages.</summary>
    void BuildFoot(PhoneRect foot)
    {
        int g = M.Gap, page = Math.Max(M.S(150), M.Tap), number = M.S(110), pages = 2 * page + number, box = M.Foot;
        list.Parts.Add(Kit.Button("tick all", new PhoneRect(foot.X, foot.Y, box, foot.H), null, Mail.PickAll, why: Mail.CanMarkAny ? null : Own("no_ticks"),
            icon: Mail.AllMarked ? BoxOn : BoxOff, iconHeight: M.S(56), row: "foot"));
        string why = Mail.Waiting ? Own("wait") : Mail.AnyMarked ? null : Own("tick_first");
        Kit.ButtonRow(list.Parts, "foot", new PhoneRect(foot.X + box + g, foot.Y, foot.W - box - pages - 2 * g, foot.H), new PhoneKit.Cell[]
        {
            new("read ticked", T("$s_mail_read"), Mail.PickReadMarked, why), new("take ticked", T("$s_mail_receive"), Mail.PickTakeMarked, why),
            new("delete ticked", T("$s_mail_delete"), Mail.PickDeleteMarked, why),
        }, M.Big);
        int x = foot.Right - pages;
        void Turn(string name, int at, bool on, bool can, string icon)
        {
            var p = Kit.Button(name, new PhoneRect(at, foot.Y, page, foot.H), null, () => Mail.PickPage(on), why: can ? null : Own(on ? "last_page" : "first_page"), icon: icon, iconHeight: M.S(48), row: "foot");
            p.Key = Mail.PageNumber.ToString(CultureInfo.InvariantCulture);
            list.Parts.Add(p);
        }
        Turn("page back", x, false, Mail.CanGoBack, BackPicture);
        var shown = new PhonePart { Name = "page", Kind = PhoneKind.Field, Look = PhoneLook.None, Box = new PhoneRect(x + page + g, foot.Y, foot.Right - x - 2 * (page + g), foot.H), Row = "foot" };
        shown.Texts.Add(new PhoneText(Mail.PageNumber.ToString(CultureInfo.InvariantCulture), M.Big, PhoneKit.White, shown.Box.X + shown.Box.W / 2, foot.Y + foot.H / 2, PhoneAlign.Middle));
        list.Parts.Add(shown);
        Turn("page on", foot.Right - page, true, Mail.CanGoOn, OnPicture);
    }

    /// <summary>A letter: its box to tick, and a card with the title over the sender and the time that is left.</summary>
    void BuildRow(int row, int y, int width, int high)
    {
        var r = Mail.Rows[row];
        var into = list.List.Parts;
        string id = Id(r.Id);
        int x = 0, side = 2 * M.Gap;
        if (Mail.CanMark(row))
        {
            var tick = Kit.Button("tick " + id, new PhoneRect(0, y, M.Foot, high), null, () => Mail.PickMark(Mail.IndexOf(r.Id)), PhoneLook.Cell, icon: r.Checked ? BoxOn : BoxOff, iconHeight: M.S(56));
            into.Add(tick);
            x = M.Foot + M.Gap;
        }
        bool open = r.Id == Mail.OpenId;
        var p = new PhonePart
        {
            Name = "letter " + id, Kind = PhoneKind.Field, Look = open ? PhoneLook.CardOn : r.Ad ? PhoneLook.CardHead : PhoneLook.Card,
            Box = new PhoneRect(x, y, width - x, high), Tap = () => Mail.PickRow(Mail.IndexOf(r.Id)), Clicks = true, Chosen = open, Dot = !r.Read,
        };
        p.Hold = Mail.Tab == MailWindowState.PlayerTab ? () => SenderMenu(r.Id) : () => Say(r.LeftTooltip);
        int middle = y + high / 2, at = side, end = p.Box.W - side;
        int gift = M.S(80);
        if (r.Holds && Kit.Font.Shape(GiftPicture) is > 0 and var shape)
        {
            int w = (int)Math.Round(gift * shape);
            p.Icons.Add(new PhoneIcon(GiftPicture, new PhoneRect(x + at, middle - gift / 2, w, gift)));
            at += w + side;
        }
        string left = PhoneMarkup.Text(r.Left);
        int leftSize = M.S(38);
        if (left.Length > 0)
        {
            p.Texts.Add(new PhoneText(left, leftSize, Soft, x + end, middle, PhoneAlign.Right));
            end -= (int)Math.Ceiling(Kit.Width(left, leftSize)) + side;
        }
        Put(p, PhoneMarkup.Text(r.Title), M.S(46), r.Read ? PhoneKit.Quiet : r.Ad ? Gold : PhoneKit.White, x + at, middle - M.S(34), end - at);
        Put(p, PhoneMarkup.Text(r.Sender), M.S(38), r.Read ? PhoneKit.Quiet : Soft, x + at, middle + M.S(32), end - at);
        into.Add(p);
    }

    /// <summary>A line of a part, smaller or cut when it is longer than its room.</summary>
    void Put(PhonePart p, string s, int size, uint color, int x, int middle, double room)
    {
        if (s.Length == 0) return;
        int small = Math.Min(size, M.Small);
        while (size > small && Kit.Width(s, size) > room) size = Math.Max(small, size - Math.Max(1, size / 16));
        p.Texts.Add(new PhoneText(Kit.Cut(s, size, room), size, color, x, middle));
    }

    /// <summary>What can be done with a player who wrote: the menu opens under the finger.</summary>
    void SenderMenu(long id)
    {
        var (x, y) = OnStage(LastTap.X, LastTap.Y);
        Mail.PickSender(Mail.IndexOf(id), x, y);
    }

    // ---- the open letter

    readonly PhoneSheet empty = new() { Nothing = true };

    void BuildLetter()
    {
        var l = letter.List;
        l.Clear();
        l.Bar = default;
        if (Mail.Letter is not { } open)
        {
            empty.Empty = PhoneMarkup.Text(T("$s_mail_dialog_bg_msg"));
            BuildSheet(letter, empty);
            return;
        }
        var content = ContentOf(letter);
        bool cut = BuildHead(open, new PhoneRect(content.X, content.Y, content.W, M.Foot));
        int top = content.Y + M.Foot + M.Gap;
        letter.Parts.Add(Kit.Divider(content.X, top, content.W));
        top += M.S(3) + M.Gap;
        int bottom = BuildThings(open, new PhoneRect(content.X, top, content.W, FootTop - M.Gap - top));
        l.View = new PhoneRect(content.X, top, content.W, bottom - top);
        BuildText(open, l, cut);
        BuildActs(open, FootOf(letter));
        // a finger held on one of them means the letter it was put on
        string key = Id(open.Id) + Mail.Act;
        foreach (var p in letter.Parts) p.Key = key;
        foreach (var p in l.Parts) p.Key = key;
    }

    /// <summary>Title, sender and date. True when the title did not fit: a finger has no tip that shows the rest, so the text begins with it.</summary>
    bool BuildHead(MailLetter open, PhoneRect box)
    {
        int x = box.X + M.Gap, end = box.Right - M.Gap;
        if (open.SenderMenu)
        {
            // the menu of who wrote it: with a mouse it is the right button on the name
            var menu = Kit.Button("sender", new PhoneRect(box.Right - box.H, box.Y, box.H, box.H), null, () => SenderMenu(open.Id), PhoneLook.Cell, icon: PhoneKit.Next, iconHeight: M.S(44));
            letter.Parts.Add(menu);
            end = menu.Box.X - M.Gap;
        }
        int row = Mail.IndexOf(open.Id);
        string left = row >= 0 ? PhoneMarkup.Text(Mail.Rows[row].Left) : "";
        string date = left.Length > 0 ? open.Date + " \u00b7 " + left : open.Date;
        (string Text, int Size, uint Color)[] lines = { (PhoneMarkup.Text(open.Title), M.Big, PhoneKit.White), (PhoneMarkup.Text(open.Sender), M.S(38), Gold), (date, M.S(36), Soft) };
        for (int i = 0; i < lines.Length; i++)
            letter.Parts.Add(Kit.Text("head " + i, lines[i].Text, lines[i].Size, lines[i].Color, x, box.Y + (int)Math.Round((i + 0.5) * box.H / lines.Length), width: end - x));
        return letter.Parts[^lines.Length].Label != lines[0].Text;
    }

    /// <summary>The large button and the one that deletes.</summary>
    void BuildActs(MailLetter open, PhoneRect foot)
    {
        int small = (foot.W - 3 * M.Gap) / 4;
        var large = new PhoneRect(foot.X, foot.Y, foot.W - small - M.Gap, foot.H);
        string label = T(MailWindowState.ActLabel(Mail.Act)), icon = null;
        string why = Mail.ActEnabled ? null : Mail.Waiting && open.Holds ? Own("wait") : Mail.Act == MailAct.Reply ? Own("no_answer") : Own("nothing_inside");
        if (open.Ad)
        {
            (label, icon) = Mail.OfferLabel is { } over ? (T(over), null) : (open.SalePrice, MeratPicture);
            if (!Mail.ActEnabled) why = Mail.Act == MailAct.Buy ? Own("wait") : T(Mail.OfferLabel);
        }
        letter.Parts.Add(Kit.Button("act", large, PhoneMarkup.Text(label), Mail.PickAct, PhoneLook.Yellow, why, M.Big, icon, M.S(56), row: "letter foot"));
        letter.Parts.Add(Kit.Button("remove", new PhoneRect(large.Right + M.Gap, foot.Y, small, foot.H), T(MailWindowState.RemoveLabel), Mail.PickRemove,
            why: Mail.RemoveEnabled ? null : Own(Mail.Waiting ? "wait" : "offer_runs"), size: M.Big, row: "letter foot"));
    }

    /// <summary>What the letter holds stands over its buttons: the items in a row, the amounts above them. The bottom of the room that
    /// is left for the text.</summary>
    int BuildThings(MailLetter open, PhoneRect room)
    {
        int g = M.Gap, y = room.Bottom, slots = Math.Min(MailWindowState.SlotCount, open.Slots);
        if (slots > 0)
        {
            int cell = Math.Min(M.Foot, (room.W - (MailWindowState.SlotCount - 1) * g) / MailWindowState.SlotCount);
            y -= cell;
            for (int i = 0; i < slots; i++)
            {
                string binding = Mail.Binding(i);
                var p = Kit.SlotAt("item " + i, i, new PhoneRect(room.X + i * (cell + g), y, cell, cell), () => ShowItem(binding), "items");
                p.Binding = binding;
                letter.Parts.Add(p);
            }
            y -= g;
        }
        if (Mail.Amounts.Count > 0 && open.Wedding == null)
        {
            // two or three side by side; as many lines as they need
            int columns = Mail.Amounts.Count > 4 ? 3 : 2, lines = (Mail.Amounts.Count + columns - 1) / columns, line = M.S(64), wide = (room.W - (columns - 1) * g) / columns;
            y -= lines * line;
            for (int i = 0; i < Mail.Amounts.Count; i++) Amount(i, Mail.Amounts[i], room.X + g + i % columns * (wide + g), y + i / columns * line + line / 2, wide - g);
            y -= g;
        }
        if (y == room.Bottom) return y;
        letter.Parts.Add(Kit.Divider(room.X, y - M.S(3), room.W));
        return y - M.S(3) - g;
    }

    void Amount(int i, MailAmount a, int x, int middle, int room)
    {
        int size = M.S(42), high = M.S(48);
        string icon = AmountPicture(a.Kind), text = a.Text;
        if (a.Kind == MailMoney.Token)
        {
            var lines = PhoneMarkup.Plain(a.Text, PhoneKit.White);
            if (lines.Count > 0) icon = lines[0].Icon ?? lines[0].Runs.FirstOrDefault(static r => r.Icon != null).Icon;
            text = PhoneMarkup.Text(a.Text);
        }
        if (Kit.Font.Shape(icon ?? "") is > 0 and var shape)
        {
            int wide = (int)Math.Round(high * shape);
            var p = new PhonePart { Name = "amount picture " + i, Kind = PhoneKind.Picture, Box = new PhoneRect(x, middle - high / 2, wide, high) };
            p.Icons.Add(new PhoneIcon(icon, p.Box));
            letter.Parts.Add(p);
            x += wide + M.Gap;
            room -= wide + M.Gap;
        }
        letter.Parts.Add(Kit.Text("amount " + i, text, size, a.Kind == MailMoney.Meso ? Money : PhoneKit.White, x, middle, width: room));
    }

    /// <summary>The offer or the wedding card, the text with its links as buttons; all of it swipes when it is more than fits.</summary>
    void BuildText(MailLetter open, PhoneList l, bool titleCut)
    {
        int g = M.Gap, line = M.Text(58), size = M.Text(40), width = l.View.W, y = 0, n = 0;
        l.Row = 0;
        void Lines(string html, uint color, int big = 0)
        {
            int s = big > 0 ? big : size;
            foreach (var part in PhoneMarkup.Paragraphs(html, color))
            {
                if (part.Count == 0) { y += line; continue; }
                foreach (var runs in Kit.Wrap(part, s, width - 2 * g))
                {
                    l.Parts.Add(Kit.Line("line " + n++, runs, s, g, y, line));
                    y += line;
                }
            }
        }
        void Pair(string label, string value)
        {
            l.Parts.Add(Kit.Text("label " + n, T(label), size, Soft, g, y + line / 2, width: width * 0.4));
            l.Parts.Add(Kit.Text("value " + n++, value, size, PhoneKit.White, width - g, y + line / 2, PhoneAlign.Right, width * 0.55));
            y += line;
        }
        void Rule() { y += g; l.Parts.Add(Kit.Divider(0, y, width)); y += M.S(3) + g; }
        if (titleCut)
        {
            Lines(open.Title, PhoneKit.White);
            Rule();
        }
        if (open.Ad && open.Product.Length > 0 && !open.AdSold)
        {
            Lines(open.Product, Gold);
            if (open.Price.Length > 0 && open.Price != open.SalePrice)
            {
                var old = Kit.Text("old price", open.Price, size, PhoneKit.Quiet, g, y + line / 2, width: width / 2);
                l.Parts.Add(old);
                l.Parts.Add(new PhonePart { Name = "struck", Kind = PhoneKind.Line, Look = PhoneLook.Divider, Box = new PhoneRect(old.Box.X, y + line / 2 - M.S(2), old.Box.W, M.S(4)) });
                l.Parts.Add(Kit.Text("price", open.SalePrice, size, PhoneKit.White, old.Box.Right + 2 * g, y + line / 2, width: width / 3));
                y += line;
            }
            Rule();
        }
        if (open.Wedding is { } card)
        {
            Lines(card.Groom + " & " + card.Bride, Gold, M.Text(46));
            Rule();
            Pair("$s_wedding_invitation_hall", card.Hall);
            Pair("$s_wedding_invitation_date", card.Date);
            if (open.Content.Length > 0) Rule();
        }
        Lines(open.Content, Soft);
        foreach (var (address, name) in PhoneQuestWindow.Links(open.Content))
        {
            y += g;
            string to = address;
            l.Parts.Add(Kit.Button("link " + n++, new PhoneRect(0, y, width, M.Button), name, () => Mail.LinkAsked?.Invoke(to)));
            y += M.Button;
        }
        l.Content = y;
        l.Sized();
        if (y > l.View.H) l.Bar = new PhoneRect(letter.Box.Right - M.S(13), l.View.Y, M.S(6), l.View.H);
    }

    // ---- an item's details

    readonly PhoneSheet item = new();
    int itemsThen;      // how many the letter held when the details opened
    const string OkLabel = "$s_worldmap_setting_ok", ItemPopup = "item";

    void ShowItem(string binding)
    {
        if (ItemTooltip(binding) is not { Count: > 0 } tip) return;
        itemsThen = Mail.Letter?.Slots ?? 0;
        item.Clear();
        ItemSheet.Fill(item, tip, "", "");
        (item.Slot, item.Binding) = (0, binding);
        item.Main = new PhoneKit.Cell("item ok", T(OkLabel), ClosePopup, Look: PhoneLook.Yellow);
        OpenPopup(ItemPopup, list.Box, () => { PopupPanel(list.Box.X, list.Box.Y, list.Box.W, list.Box.H); BuildSheet(Popup, item); });
    }
}
