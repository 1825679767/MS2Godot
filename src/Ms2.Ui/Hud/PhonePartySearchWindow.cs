using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The party search laid out for fingers: the sorts over the listings, the search in the title bar, the pages and the player's own listing
/// under them. What it shows and what a tap does is <see cref="PartySearchState"/>'s, as for the window with a mouse.
/// </summary>
public sealed class PhonePartySearchWindow : PhoneWindow
{
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = 2200;
    const double JoinWidth = 420, WhisperWidth = 330, CountWidth = 170;
    /// <summary>The cross that closes the page, as wide as over the other phone windows' last column.</summary>
    internal const double CloseWidth = 248;
    const uint Soft = 0xccd2da;
    public const string TitlePicture = "commonresource#export_common_menu_partysearch";
    const string BackPicture = "component_v1#export_btn_page_prev:alpha", OnPicture = "component_v1#export_btn_page_next:alpha";
    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = [TitlePicture, BackPicture, OnPicture];

    sealed class Finder(PhonePartySearchWindow w) : PartySearchState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => w.StepBack();
        protected override void Mark(PartyDirty what) => w.Changes(what);
        protected override void RowsMoved() => w.list.List.Scroll.Jump(0);
        public override bool EnterKey()
        {
            if (!base.EnterKey()) return false;
            Line.Focus(false);      // the phone's keyboard lies over the listings
            return true;
        }
    }

    readonly PhoneArea list;
    public PartySearchState Party { get; }
    public PhoneArea List => list;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    /// <summary>A pixel of the screen on the dialog's stage, for the menu that opens there.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);

    public PhonePartySearchWindow(PhoneKit kit) : base(kit)
    {
        list = AddArea("list", Inside.X, Inside.W, true);
        CloseEdges = new PhoneRect(Inside.Right - M.S(CloseWidth), 0, M.S(CloseWidth), M.Button);
        // the search begins where the third of the four sorts does
        int search = Kit.TabLeft(ContentOf(list), PartySearchDialogController.SortCount, 2);
        SearchEdges = new PhoneRect(search, 0, CloseEdges.X - M.Gap - search, M.Button);
        Party = new Finder(this);
    }

    string T(string key) => Translate(key);
    string Wait => T("$s_ms2godot_shop_wait");
    static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_partysearch_title"), TitlePicture); SearchHint = T("$s_common_input_search_default"); MarkAll(); }
    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    void Changes(PartyDirty what)
    {
        if ((what & PartyDirty.Search) != 0) ShowSearch(Party.SearchText, Party.Line is { Focused: true });
        if ((what & ~PartyDirty.Search) != 0) Mark(list);
    }

    // ---- the search

    public int SearchTextSize => M.S(42);
    protected override void SearchTapped() => Party.Line?.Focus(true);
    protected override void SearchCleared()
    {
        Party.Line.SetText("");
        ShowSearch("", Party.Line.Focused);
        if (!Party.Line.Focused) Party.PickSearch();
    }
    /// <summary>The field was left: the listings are those of what is written in it.</summary>
    public void SearchLeft() { if (Party.SearchText != Party.Sought) Party.PickSearch(); }
    protected override bool LeaveSearch()
    {
        if (Party.Line is not { Focused: true } line) return false;
        line.Focus(false);
        return true;
    }

    // ---- the listings

    protected override void Build(PhoneArea area)
    {
        if (area != list) return;
        var content = ContentOf(list);
        var tabs = new PhoneKit.Cell[Party.Sorts.Count];
        for (int i = 0; i < tabs.Length; i++) { int sort = i; tabs[i] = new("sort " + Number(i), Party.Sorts[i], () => Party.PickSort(sort)); }
        if (tabs.Length > 0) Kit.TabRow(list.Parts, "sorts", new PhoneRect(content.X, content.Y, content.W, M.Foot), tabs, Party.Sort, M.Big);
        BuildFoot(FootOf(list));

        var l = list.List;
        l.Clear();
        l.Rim = M.Rim;
        int pitch = M.Foot + M.Gap, top = content.Y + pitch, high = FootTop - M.Gap - top, count = Party.Rows.Count;
        // only whole rows show, and they share the room that is left over
        int whole = Math.Max(1, (high + M.Gap) / pitch), step = Math.Max(pitch, (high + M.Gap) / whole);
        if (count > whole) high = whole * step - M.Gap;
        l.View = new PhoneRect(content.X, top, content.W, high);
        l.Row = step;
        l.Content = Math.Max(0, count * step - M.Gap);
        for (int i = 0; i < count; i++) BuildRow(i, i * step, content.W, step - M.Gap);
        l.Bar = l.Content > high ? new PhoneRect(list.Box.Right - M.S(11), top, M.S(6), high) : default;
        l.Sized();
        if (count == 0 && Party.Notice.Length > 0) BuildNotice(l.View);
    }

    void BuildNotice(PhoneRect room)
    {
        var (lines, size) = Kit.Fit(PhoneMarkup.Text(Party.Notice), M.Big, room.W - 4 * M.Gap, room.H, 3);
        int pitch = 2 * PhoneKit.LinePitch(size), y = room.Y + room.H / 2 - (lines.Length - 1) * pitch / 2;
        for (int i = 0; i < lines.Length; i++) list.Parts.Add(Kit.Text("notice " + Number(i), lines[i], size, PhoneKit.OnCell, room.X + room.W / 2, y + i * pitch, PhoneAlign.Middle, room.W - 4 * M.Gap));
    }

    /// <summary>The search anew, the pages and the player's own listing.</summary>
    void BuildFoot(PhoneRect foot)
    {
        int g = M.Gap, page = Math.Max(M.S(180), M.Tap), number = M.S(130), pages = 2 * (page + g) + number, side = (foot.W - pages - 2 * g) / 2;
        list.Parts.Add(Kit.Button("refresh", foot with { W = side }, T("$s_partysearch_btn_refresh"), Party.PickRefresh, why: Party.Searching ? Wait : null, size: M.Big, row: "foot"));
        int x = foot.X + side + g;
        void Turn(string name, int at, bool on, bool can, string icon)
        {
            string why = can ? null : Party.Searching ? Wait : T(on ? "$s_ms2godot_mail_last_page" : "$s_ms2godot_mail_first_page");
            var p = Kit.Button(name, new PhoneRect(at, foot.Y, page, foot.H), null, () => Party.PickPage(on), why: why, icon: icon, iconHeight: M.S(48), row: "foot");
            p.Key = Number(Party.Page);
            list.Parts.Add(p);
        }
        Turn("page back", x, false, Party.CanGoBack, BackPicture);
        var shown = new PhonePart { Name = "page", Kind = PhoneKind.Field, Look = PhoneLook.None, Box = new PhoneRect(x + page + g, foot.Y, number, foot.H), Row = "foot" };
        shown.Texts.Add(new PhoneText(Number(Party.Page + 1), M.Big, PhoneKit.White, shown.Box.X + number / 2, foot.Y + foot.H / 2, PhoneAlign.Middle));
        list.Parts.Add(shown);
        Turn("page on", x + page + 2 * g + number, true, Party.CanGoOn, OnPicture);
        list.Parts.Add(Kit.Button("register", new PhoneRect(foot.Right - side, foot.Y, side, foot.H), T(Party.Listed ? "$s_partysearch_btn_modify_memebersearch" : "$s_partysearch_btn_register_membersearch"),
            Party.PickRegister, PhoneLook.Yellow, size: M.Big, row: "foot"));
    }

    /// <summary>A listing: a card with its title over its leader, how many are in the party, and what can be asked of it. A tap on the card
    /// opens the leader's menu, as the right button on the name does with a mouse.</summary>
    void BuildRow(int row, int y, int width, int high)
    {
        var r = Party.Rows[row];
        var into = list.List.Parts;
        string id = r.Id.ToString(CultureInfo.InvariantCulture);
        int g = M.Gap, join = Math.Max(M.S(JoinWidth), M.Tap), whisper = Math.Max(M.S(WhisperWidth), M.Tap), side = 2 * g, middle = y + high / 2;
        var card = new PhonePart
        {
            Name = "listing " + id, Kind = PhoneKind.Field, Look = r.Mine ? PhoneLook.CardHead : PhoneLook.Card, Box = new PhoneRect(0, y, width - join - whisper - 2 * g, high), Clicks = true, Key = id,
            Tap = () => { var (sx, sy) = OnStage(LastTap.X, LastTap.Y); Party.PickLeader(At(r.Id), sx, sy); },
        };
        int end = card.Box.W - side;
        card.Texts.Add(new PhoneText(r.Members, M.S(46), PhoneKit.White, end, middle, PhoneAlign.Right));
        end -= M.S(CountWidth);
        Put(card, PhoneMarkup.Text(r.Title), M.S(46), r.Mine ? PhoneKit.Gold : PhoneKit.White, side, middle - M.S(34), end - side);
        Put(card, PhoneMarkup.Text(r.Leader), M.S(38), Soft, side, middle + M.S(32), end - side);
        into.Add(card);
        into.Add(Keyed(Kit.Button("whisper " + id, new PhoneRect(card.Box.Right + g, y, whisper, high), T("$s_partysearch_btn_whisper"), () => Party.PickWhisper(At(r.Id)), why: r.Mine ? OwnListing : null, size: M.S(42)), id));
        var box = new PhoneRect(width - join, y, join, high);
        if (r.AutoJoin) into.Add(Keyed(Kit.Button("join " + id, box, T("$s_partysearch_btn_join_party"), () => Party.PickJoin(At(r.Id)), PhoneLook.Yellow, r.Mine ? OwnListing : r.Asked ? Wait : null, M.S(42)), id));
        else if (T("$s_partysearch_text_ask_chief") is { Length: > 0 } ask) into.Add(Kit.Text("ask " + id, ask, M.S(42), PhoneKit.OnCell, box.X + box.W / 2, middle, PhoneAlign.Middle, box.W - 2 * g));
    }

    static PhonePart Keyed(PhonePart p, string id) { p.Key = id; return p; }

    /// <summary>The words for a button that is no use on the own listing.</summary>
    public string OwnListing = "";

    int At(long id)
    {
        for (int i = 0; i < Party.Rows.Count; i++) if (Party.Rows[i].Id == id) return i;
        return -1;
    }

    /// <summary>A line of a part, smaller or cut when it is longer than its room.</summary>
    void Put(PhonePart p, string s, int size, uint color, int x, int middle, double room)
    {
        if (s.Length == 0) return;
        int small = Math.Min(size, M.Small);
        while (size > small && Kit.Width(s, size) > room) size = Math.Max(small, size - Math.Max(1, size / 16));
        p.Texts.Add(new PhoneText(Kit.Cut(s, size, room), size, color, x, middle));
    }
}
