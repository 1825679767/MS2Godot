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
public sealed partial class PhoneGuildWindow : PhoneGuildPages
{
    // ---- the client's pictures

    const string Movie = GuildMovie, MemberSign = Movie + "guild_member_renderer/m_symbolIcon@",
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

    // ---- words

    protected override string T(string key) => Guild.Translate(key);
    /// <summary>The cup's text names its picture, one of the window's own movie, as one of the shared ones.</summary>
    protected override string SignOf(string icon) => icon == CupWord ? CupIcon : icon;
    string More => T("$s_ms2godot_community_more");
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
    /// <summary>What a part of the window explains itself with, null for nothing.</summary>
    public Func<object[], string> Explain = static _ => null;
    /// <summary>The championship's grades with the points they begin at.</summary>
    public Func<IReadOnlyList<(string Label, string Amount)>> CupGradeRows = static () => Array.Empty<(string, string)>();
    /// <summary>The tooltip of a storage slot.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> ItemTooltip = static _ => null;
    /// <summary>A place of the screen on the stage, where the players' menu opens.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);

    public PhoneGuildWindow(PhoneKit kit) : base(kit)
    {
        // the title keeps its room, the buttons take the rest
        int from = Inside.X + M.S(560);
        OwnEdges = new PhoneRect(from, 0, detail.Box.Right - from, M.Button);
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
        if (Guild.Page == was.Guild.Page && was.Picked is { } row) Pick(row);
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
        ChooseNone();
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
        var cells = new PhoneKit.Cell[Guild.Tabs.Count];
        for (int i = 0; i < cells.Length; i++)
        {
            var t = Guild.Tabs[i];
            cells[i] = new PhoneKit.Cell("tab " + t.Name, Asks(t) ? Said(GuildWindowState.AskingLabel, Guild.Asking) : T(t.Label), () => PickTab(t.Name), Key: t.Name);
        }
        BuildTabs(cells, Guild.Category);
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

    /// <summary>The player's menu opens under the finger.</summary>
    Action Menu(Action<double, double> open) => () => { var (x, y) = OnStage(LastTap.X, LastTap.Y); open(x, y); };
}
