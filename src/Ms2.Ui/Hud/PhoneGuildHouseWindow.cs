using System.Globalization;
using Ms2.Formats.World;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The choice of the guild's house for fingers, in the frame of the guild's phone page (<see cref="PhoneGuildPages"/>): the houses of a
/// level left, the chosen one with its picture, what it has and the button that buys it beside them, the levels right. Its rules are
/// <see cref="GuildHouseModel"/>'s, as for the window with a mouse. A tap on the picture shows it large in the list's place.
/// </summary>
public sealed class PhoneGuildHouseWindow : PhoneGuildPages
{
    const string TitlePicture = "component_v1#export_common_mainmanu@50", FundSign = MoneySign + "guildFund";
    const double PictureShown = 2;       // a house's picture is twice as wide as high

    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = [TitlePicture, FundSign];

    public GuildHouseModel Model { get; } = new() { CoversStage = true };
    public Func<string, string> Translate = static key => key;
    protected override string T(string key) => Translate(key);

    /// <summary>The picture is shown large.</summary>
    public bool Large { get; private set; }

    public PhoneGuildHouseWindow(PhoneKit kit) : base(kit)
    {
        Model.Size = () => (M.Screen.Width, M.Screen.Height);
        Model.Changed = Changes;
    }

    /// <summary>The words that wait for the translator.</summary>
    public void Start()
    {
        SetTitle(T("$s_guild_house_upgrade_title"), TitlePicture);
        MarkAll();
    }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    int level = -1;

    void Changes(bool otherHouse)
    {
        if (Model.Level != level)
        {
            level = Model.Level;
            Large = false;
            ChooseNone();
        }
        else if (otherHouse) detail.List.Scroll.Jump(0);
        Mark(tabs);
        Mark(list);
        Mark(detail);
    }

    void ShowLarge(bool on)
    {
        if (Large == on) return;
        Large = on;
        Mark(list);
    }

    /// <summary>Back leaves the large picture first.</summary>
    protected override bool LeaveSearch()
    {
        if (!Large) return false;
        ShowLarge(false);
        return true;
    }

    protected override void Build(PhoneArea area)
    {
        if (area == tabs) BuildLevels();
        else if (area == list) BuildHouses();
        else if (area == detail) BuildHouse();
    }

    void BuildLevels()
    {
        var cells = new PhoneKit.Cell[Model.Levels];
        for (int i = 0; i < cells.Length; i++)
        {
            int at = i;
            cells[i] = new PhoneKit.Cell("level " + (i + 1).ToString(CultureInfo.InvariantCulture), Said("$s_common_step", i + 1), () => Model.PickLevel(at));
        }
        BuildTabs(cells, Model.Level);
    }

    void BuildHouses()
    {
        Emptied(list);
        if (Large)
        {
            BigPicture("large picture", Model.House?.Image, list.Box.Less(M.Gap), () => ShowLarge(false));
            return;
        }
        Cards(Model.Themes.Count, ContentTop, (i, box) =>
        {
            var t = Model.Themes[i];
            Card("house " + (i + 1).ToString(CultureInfo.InvariantCulture), box, i == Model.Theme, () => Model.PickTheme(i), t.Name, null, t.Image, key: t.Image);
        }, FootTop + M.Foot);
    }

    void BuildHouse()
    {
        Emptied(detail);
        if (Model.House is not { } house) return;
        var c = ContentOf(detail);
        string key = house.Image, why = !house.Allowed ? Own("no_right") : Model.Waiting ? T("$s_ms2godot_mail_wait") : null;
        int bottom = house.Offer == null ? FootTop + M.Foot
            : LastRow(key + house.Offer, [new("buy", PhoneMarkup.Text(house.Offer), Model.PickBuy, why, FundSign, PhoneLook.Yellow)]);
        var t = Read(detail, Wide(house.Image, PictureShown, c.Y, () => ShowLarge(!Large)), bottom);
        t.Say(house.Name, Gold, big: M.Text(52));
        t.Pair(T("$s_guild_house_info_area"), house.Area);
        t.Rule();
        t.Say(T("$s_guild_house_info_facility"), Soft);
        foreach (var (one, two) in house.Facilities) { t.Say(one); t.Say(two); }
        t.End();
    }
}
