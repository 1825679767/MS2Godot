using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGuildHouseUpgradeDialog (client/ms2/uiguildhouseupgradedialog.cpp, UI id 0x4f2e, type name "GuildHouseUpgradeDialog", movie
/// uiguildhouseupgradedialog): the guild house's level and theme picker. The guild dialog's house page opens it
/// (openUpgradePopup, uiguilddialog.cpp:1182: CUIService::ToggleDialog(0x4f2e)). The level tabs (m_tab) list the levels of the
/// guild house table, the theme list (m_themeList) the themes of the picked level; the picked house's title, area, facilities and
/// preview show, and the upgrade button asks to change the theme (the current level) or to upgrade the house (a higher level).
/// </summary>
public sealed class GuildHouseUpgradeDialogController : UiController
{
    public GuildHouseUpgradeDialogController(GuildBook book) => Book = book;

    public override string Movie => "uiguildhouseupgradedialog";
    /// <summary>GuildHouseUpgradeDialog's own method (scaleform.ms2.controls.dialog.Guild.GuildHouseUpgradeDialog).</summary>
    protected override string EntityMethod => "setThemeTab";
    public override string TypeName => Name;                 // GetTypeName (@0x140e39d50)
    public const string Name = "GuildHouseUpgradeDialog";
    public const int UiId = 0x4f2e;

    public GuildBook Book { get; }

    /// <summary>FUN_14028dfa0 with a common string key: the key's text.</summary>
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>CStringTable::FUN_141811980(table, key).</summary>
    public Func<int, long, string> StringTableText = (_, _) => "";
    /// <summary>FUN_140763e10: the number grouped by thousands.</summary>
    public Func<long, string> GroupText = n => NumberText.Group(n.ToString());
    /// <summary>WorldService::GetMyPCName.</summary>
    public Func<string> PlayerName = () => null;
    /// <summary>FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    object tab, themeList, upgradeButton;                    // m_tab, m_themeList, m_upgradeButton
    readonly SortedDictionary<int, List<int>> themes = new(); // m_themes: level to its themes, in the table's order

    /// <summary>m_themes: the guild house table's levels with their themes.</summary>
    public IReadOnlyDictionary<int, List<int>> Themes => themes;
    /// <summary>The rows the last setThemeTab and setHouseFacility calls had (the movie keeps no readable copy).</summary>
    public IReadOnlyList<object> ThemeRows { get; private set; } = Array.Empty<object>();
    public IReadOnlyList<object> FacilityRows { get; private set; } = Array.Empty<object>();

    /// <summary>The window drawn by the engine; null: the movie's.</summary>
    public GuildHouseModel Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Opening(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.Size();
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    bool Shows => Host?.Entity != null && (Native != null || tab != null && themeList != null);

    /// <summary>The picked level (m_tab's index + 1) and theme (m_themeList's index + 1).</summary>
    public int Level => Native != null ? Native.Level + 1 : tab == null ? 0 : Index(tab) + 1;
    public int Theme => Native != null ? Native.Theme + 1 : themeList == null ? 0 : Index(themeList) + 1;

    /// <summary>OnLoadComplete @0x140e39960: m_tab's index change runs FUN_140e3a910, m_themeList's list index change FUN_140e39da0
    /// (FUN_140e3abc0), m_upgradeButton's click OnUpgradeButtonClicked; then the tabs (FUN_140e3a770) and the house shown.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        tab = themeList = upgradeButton = null;
        if (Native != null)
        {
            Native.LevelPicked = OnTabChange;
            Native.ThemePicked = ShowHouse;
            Native.BuyPicked = OnUpgradeButtonClicked;
        }
        else
        {
            tab = Host.Child("m_tab");
            if (tab != null) Host.Invoke(tab, "addEventListener", "clikIndexChange", Handler("guild house tab", OnTabChange), false, 0, false);
            themeList = Host.Child("m_themeList");
            if (themeList != null) Host.Invoke(themeList, "addEventListener", "listIndexChange", Handler("guild house theme", ShowHouse), false, 0, false);
            upgradeButton = Host.Child("m_upgradeButton");
            if (upgradeButton != null) Host.Invoke(upgradeButton, "addEventListener", "buttonClick", Handler("guild house upgrade", OnUpgradeButtonClicked), false, 0, false);
        }
        SetTabs();
        ShowHouse();
        Book.HouseUpgradeRefresh -= ShowHouse;
        Book.HouseUpgradeRefresh += ShowHouse;               // CGuildManager::FUN_1413c39e0 (guildmanager.cpp:2566)
        Book.WaitingRefresh -= UpdateWaiting;
        Book.WaitingRefresh += UpdateWaiting;
        UpdateWaiting();
    }

    /// <summary>The original's button waits for nothing; that of the window drawn by the engine rests while an answer is out.</summary>
    void UpdateWaiting() => Native?.SetWaiting(Book.Waiting);

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    /// <summary>vfunc_26 @0x140e398c0 clears m_themes; vfunc_67 @0x140e39900 drops the children.</summary>
    public override void Close()
    {
        Book.HouseUpgradeRefresh -= ShowHouse;
        Book.WaitingRefresh -= UpdateWaiting;
        themes.Clear();
        tab = themeList = upgradeButton = null;
        base.Close();
    }

    int Index(object list) => Host.Get(list, "selectedIndex") is var v && !Rt.IsNullish(v) ? Rt.ToInt32(v) : -1;

    /// <summary>FUN_140e3a770 @0x140e3a770: the table's (level, theme) keys grouped by level, setTab with the level count, the tab of
    /// the guild's house level and the list row of its theme picked.</summary>
    void SetTabs()
    {
        themes.Clear();
        if (Book.Houses is { } houses)
            foreach (var (level, theme) in houses.Keys())
            {
                if (!themes.TryGetValue(level, out var list)) themes[level] = list = new List<int>();
                list.Add(theme);
            }
        if (Native != null)
        {
            Native.SetLevels(themes.Count);
            Native.PickLevel(Book.HouseLevel - 1);
            Native.PickTheme(Book.HouseTheme - 1);
            return;
        }
        Host.Invoke(Host.Entity, "setTab", themes.Count);
        if (tab != null) Host.Set(tab, "selectedIndex", Book.HouseLevel - 1);
        if (themeList != null) Host.Set(themeList, "selectedIndex", Book.HouseTheme - 1);
    }

    /// <summary>FUN_140e3a910 @0x140e3a910: the picked level's themes as {imgpath} rows (the thumbnail) to setThemeTab, then the
    /// house shown. Nothing for a level the table lacks or a theme without its row.</summary>
    void OnTabChange()
    {
        if (!Shows) return;
        if (!themes.TryGetValue(Level, out var ids)) return;
        var houses = new List<GuildHouseTable.House>();
        foreach (int theme in ids)
        {
            if (Book.Houses?.Get(Level, theme) is not { } house) return;
            houses.Add(house);
        }
        if (Native != null) Native.SetThemes(houses.ConvertAll(h => new GuildHouseTheme(h.ThumbnailPath, StringTableText(0x36, h.StringKey))));
        else
        {
            var rows = houses.ConvertAll(h => (object)Host.Obj(("imgpath", h.ThumbnailPath)));
            ThemeRows = rows;
            Host.Invoke(Host.Entity, "setThemeTab", rows);
        }
        ShowHouse();
    }

    /// <summary>
    /// FUN_140e39da0 @0x140e39da0: the picked house's title (string table 0x36); the upgrade button shown only for a higher level or
    /// another theme of the current level, labelled with the theme change cost (s_guild_ui_house_change_theme) at the current level
    /// or the upgrade cost (s_guild_ui_house_upgrade_upgrade) above it, and disabled for anyone but the master; m_houseInfo's area
    /// (s_home_info_area) and the facilities (string table 0x37, two to a row) to setHouseFacility; the preview image.
    /// </summary>
    void ShowHouse()
    {
        if (!Shows) return;
        int level = Level, theme = Theme;
        if (Book.Houses?.Get(level, theme) is not { } house) return;
        string name = StringTableText(0x36, house.StringKey), areaSize = ClientFormat.Format(CommonByKey("s_home_info_area"), house.AreaSize);
        bool show = !(level < Book.HouseLevel) && !(level == Book.HouseLevel && theme == Book.HouseTheme), master = Book.IsMaster(PlayerName());
        string label = level == Book.HouseLevel ? ClientFormat.Format(CommonByKey("s_guild_ui_house_change_theme"), GroupText(house.RethemeCost))
            : level > Book.HouseLevel ? ClientFormat.Format(CommonByKey("s_guild_ui_house_upgrade_upgrade"), GroupText(house.UpgradeCost))
            : "";
        var pairs = new List<(string One, string Two)>();
        for (int i = 0; i < house.Facilities.Count; i += 2)
            pairs.Add((StringTableText(0x37, house.Facilities[i]), i + 1 < house.Facilities.Count ? StringTableText(0x37, house.Facilities[i + 1]) : null));
        if (Native != null) { Native.Show(new GuildHouseShown(name, areaSize, pairs, house.ImagePath, show ? label : null, master)); return; }
        if (Host.Child("m_themeTitle") is { } title) Host.Set(title, "text", name);
        if (upgradeButton != null)
        {
            Host.SetVisible(upgradeButton, show);                                // vfunc_4: SetVisible
            Host.Set(upgradeButton, "isHtml", true);                             // SetHtml(true)
            Host.Set(upgradeButton, "label", label);                             // FUN_1422cdfb0
            if (!master) Host.Set(upgradeButton, "enabled", false);              // SetEnabled(0)
        }
        if (Host.Child("m_houseInfo") is { } info)
        {
            if (Host.Child("m_areaText", info) is { } area) Host.Set(area, "text", areaSize);
            var rows = pairs.ConvertAll(p => (object)(p.Two == null ? Host.Obj(("facility1", p.One)) : Host.Obj(("facility1", p.One), ("facility2", p.Two))));
            FacilityRows = rows;
            Host.Invoke(Host.Entity, "setHouseFacility", rows);
        }
        Host.Invoke(Host.Entity, "setPreviewImage", house.ImagePath);
    }

    /// <summary>
    /// OnUpgradeButtonClicked @0x140e3abf0: a lower level does nothing; the current level asks the theme change
    /// (s_guild_ui_skill_use_change_theme: the cost, the theme's name) with the theme, whose yes runs the theme change
    /// (OnChangeThemeConfirmed @0x140e3a720: FUN_1413babf0); a higher level asks the upgrade (s_guild_ui_house_use_upgrade: the cost,
    /// the level, the name) with the level and theme, whose yes runs the upgrade (OnUpgradeConfirmed @0x140e3a6b0: FUN_1413ba820).
    /// </summary>
    public void OnUpgradeButtonClicked()
    {
        if (!Shows) return;
        int level = Level, theme = Theme, houseLevel = Book.HouseLevel;
        if (level < houseLevel) return;
        if (Book.Houses?.Get(level, theme) is not { } house) return;
        string name = StringTableText(0x36, house.StringKey);
        MessageBoxData box;
        if (level == houseLevel)
        {
            box = MessageBoxQueue.Create(1, ClientFormat.Format(CommonByKey("s_guild_ui_skill_use_change_theme"), GroupText(house.RethemeCost), name), null, "");
            box.Append(theme);
            // the theme's price is one of the house's level: a house raised since the question asks another one (the original pays that)
            box.Callback = (n, b) => { if (n == 0 && Book.HouseLevel == houseLevel) Book.ChangeHouseTheme(b.ArgInt(0, 0)); return true; };
        }
        else
        {
            box = MessageBoxQueue.Create(1, ClientFormat.Format(CommonByKey("s_guild_ui_house_use_upgrade"), GroupText(house.UpgradeCost), level, name), null, "");
            box.Append(level);
            box.Append(theme);
            box.Callback = (n, b) => { if (n == 0) Book.UpgradeHouse(b.ArgInt(0, 0), b.ArgInt(1, 0)); return true; };
        }
        ShowBox(box);
    }

    /// <summary>A pick of level tab <paramref name="level"/> and theme row <paramref name="theme"/>, as the clicks set them.</summary>
    public void Pick(int level, int theme)
    {
        if (Native != null) { Native.PickLevel(level - 1); Native.PickTheme(theme - 1); return; }
        if (tab != null) Host.Set(tab, "selectedIndex", level - 1);
        if (themeList != null) Host.Set(themeList, "selectedIndex", theme - 1);
        if (themeList != null && Host.Has(themeList, "validateNow")) Host.Invoke(themeList, "validateNow");
    }
}
