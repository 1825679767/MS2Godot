using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMapleSurvivalDialog (the restored client's maplesurvivaldialog.cpp, ported from the GMS 2019 client 0x79c4f0-0x79e9e0; UI id
/// 0x4fc0, type name "MapleSurvivalDialog", movie uimaplesurvivaldialog): the Mushking Royale lobby. The register button queues
/// (Survival request 0, a rejoin answer while the manager's state is 2), the unregister button cancels (request 2); the level text,
/// the exp text and gauge, the season rating, the next level's three reward items and the season title and period follow the
/// manager (<see cref="MapleSurvivalManager"/>). The level reward button sends the refresh (request 0x12, throttled), the grade
/// button opens the game ranking at the survival board, the season reward info button the constants' web address.
/// </summary>
public sealed class MapleSurvivalDialogController : UiController
{
    public MapleSurvivalDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uimaplesurvivaldialog";
    protected override bool TweenEnabled => true;   // UIMapleSurvivalDialog ctor (GMS2): SetTweenEnabled(1) (call @0x14068fe20)
    /// <summary>Dialog's (scaleform.ms2.controls.dialog.MapleSurvival.MapleSurvivalDialog adds no method of its own).</summary>
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;                 // GetTypeName (GMS 0x79e9c0)
    public const string Name = "MapleSurvivalDialog";
    public const int UiId = 0x4fc0;                          // vfunc_48 (GMS 0x79e9e0)

    /// <summary>OpenMapleSurvivalRanking (maplesurvival.cpp:997-1007): the game ranking feature, the board type and the sub the
    /// lobby asks for (sub 0 selects board sub 1).</summary>
    public const int RankingFeature = 0x3f, RankingType = 13, RankingSub = 1;

    /// <summary>CMapleSurvivalManager (the singleton the lobby reads).</summary>
    public MapleSurvivalManager Survival { get; }

    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, 2, 1).</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>CMapleSurvivalTable::Get (null: no rows).</summary>
    public Func<MapleSurvivalTable> Table = () => null;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>UIGameRankingDialog::SelectCategory(type, sub) then OpenDialog(0x4f24).</summary>
    public Action<int, int> OpenRanking = (_, _) => { };
    /// <summary>The constant MapleSurvivalSeasonRewardUrl (<see cref="MapleSurvivalTable.SeasonRewardUrl"/>).</summary>
    public Func<string> SeasonRewardUrl = () => "";
    /// <summary>FUN_1418fe1c0: the address opened in the browser.</summary>
    public Action<string> OpenUrl;

    /// <summary>The running season of the season table (SeasonData_MapleSurvival); the global client's texts, rating and grade follow it.</summary>
    public Func<SeasonDataTable.Season> CurrentSeason = () => null;

    object mainPage, register, unregister, rewardInfo, levelReward, showGrade, levelText, levelExpText, ratingText, gauge, rewardMovie, rewardMaxMovie;
    readonly object[] slots = new object[3], effects = new object[3];
    readonly int[] itemIds = new int[3], ranks = new int[3];
    int gaugeWidth;

    /// <summary>The exp gauge's full width read at load (GetWidthCeil).</summary>
    public int GaugeWidth => gaugeWidth;

    /// <summary>
    /// OnLoadComplete (GMS 0x79dc50, maplesurvivaldialog.cpp:130-190): the close button; m_mainPage (without it the window closes);
    /// under it the buttons, texts, gauge and the reward clips; under m_rewardMovie the level reward button, m_slot1..3 and m_eff1..3.
    /// Then the clicks, the gauge width, RefreshSeason and RefreshState.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Child("m_closeButton") is { } close) Host.Invoke(close, "addEventListener", "buttonClick", Handler("survival close", Close), false, 0, false);
        mainPage = Host.Child("m_mainPage");
        if (mainPage == null) { Close(); return; }
        register = Host.Child("m_registerButton", mainPage);
        unregister = Host.Child("m_unregisterButton", mainPage);
        rewardInfo = Host.Child("m_seasonRewardInfoButton", mainPage);
        levelText = Host.Child("m_survivalLevelText", mainPage);
        levelExpText = Host.Child("m_survivalLevelExpText", mainPage);
        gauge = Host.Child("m_survivalLevelGauge", mainPage);
        rewardMovie = Host.Child("m_rewardMovie", mainPage);
        rewardMaxMovie = Host.Child("m_rewardMaxMovie", mainPage);
        showGrade = Host.Child("m_showGradeButton", mainPage);
        ratingText = Host.Child("m_ratingText", mainPage);
        if (rewardMovie != null)
        {
            levelReward = Host.Child("m_levelRewardButton", rewardMovie);
            for (int i = 0; i < 3; i++)
            {
                slots[i] = Host.Child("m_slot" + (i + 1), rewardMovie);
                effects[i] = Host.Child("m_eff" + (i + 1), rewardMovie);
                if (slots[i] != null) HookTooltip(i);
            }
        }
        if (register != null) Host.Invoke(register, "addEventListener", "buttonClick", Handler("survival register", OnRegister), false, 0, false);
        if (unregister != null) Host.Invoke(unregister, "addEventListener", "buttonClick", Handler("survival unregister", OnUnregister), false, 0, false);
        if (rewardInfo != null) Host.Invoke(rewardInfo, "addEventListener", "buttonClick", Handler("survival reward info", OnSeasonRewardInfo), false, 0, false);
        if (levelReward != null) Host.Invoke(levelReward, "addEventListener", "buttonClick", Handler("survival refresh", OnRefresh), false, 0, false);
        if (showGrade != null) Host.Invoke(showGrade, "addEventListener", "buttonClick", Handler("survival grade", OnShowGrade), false, 0, false);
        gaugeWidth = gauge == null ? 0 : (int)Math.Ceiling(Rt.ToNumber(Host.Get(gauge, "width")));
        RefreshSeason();
        RefreshState();
    }

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    /// <summary>vfunc_26 (GMS 0x79cb70): the children dropped.</summary>
    public override void Close()
    {
        mainPage = register = unregister = rewardInfo = levelReward = showGrade = levelText = levelExpText = ratingText = gauge = null;
        rewardMovie = rewardMaxMovie = null;
        Array.Clear(slots); Array.Clear(effects); Array.Clear(itemIds); Array.Clear(ranks);
        base.Close();
    }

    bool Loaded => Host?.Entity != null && mainPage != null;

    /// <summary>OnRegister (GMS 0x79c4f0): while queued the "cant now" notice, else the manager's match request.</summary>
    public void OnRegister()
    {
        // the global client's lobby: the manager's refusal is a message box
        if (Survival.Gms2())
        {
            if (!Survival.RequestMatch()) Survival.ShowBox(MessageBoxQueue.Create(0, CommonByKey("s_maple_survival_ui_cant_now"), null, ""));
            return;
        }
        if (Survival.State == 1) { SystemNotice(CommonByKey("s_maple_survival_ui_cant_now")); return; }
        Survival.RequestMatch();
    }

    /// <summary>OnUnregister (GMS 0x79c590).</summary>
    public void OnUnregister() => Survival.CancelMatch();

    /// <summary>OnRefresh (GMS 0x79c640): request 0x12, throttled.</summary>
    public void OnRefresh() => Survival.RequestRefresh();

    /// <summary>OnShowGrade (GMS 0x79d750) -> OpenMapleSurvivalRanking(0): only with the game ranking feature on.</summary>
    public void OnShowGrade()
    {
        if (!FeatureEnabled(RankingFeature)) return;
        OpenRanking(RankingType, RankingSub);
    }

    /// <summary>OnSeasonRewardInfo (GMS 0x79c5a0) -> OpenMapleSurvivalSeasonRewardUrl (maplesurvival.cpp:980-995): only an http://
    /// or https:// address opens.</summary>
    public void OnSeasonRewardInfo()
    {
        if (IsWebAddress(SeasonRewardUrl() ?? "")) (OpenUrl ?? Model?.OpenExternalWeb)?.Invoke(SeasonRewardUrl());
    }

    /// <summary>The address test of OpenMapleSurvivalSeasonRewardUrl (the first 8 characters lower-cased).</summary>
    public static bool IsWebAddress(string url)
    {
        var head = url.Length > 8 ? url[..8].ToLowerInvariant() : url.ToLowerInvariant();
        return head.StartsWith("http://", StringComparison.Ordinal) || head == "https://";
    }

    /// <summary>RefreshState (GMS 0x79dac0): queued (state 1) shows the unregister button and m_mainPage.m_progressIcon, else the
    /// register button.</summary>
    public void RefreshState()
    {
        if (!Loaded) return;
        bool queued = Survival.State == 1;
        if (register != null) Host.SetVisible(register, !queued);
        if (unregister != null) Host.SetVisible(unregister, queued);
        if (Host.Child("m_progressIcon", mainPage) is { } icon) Host.SetVisible(icon, queued);
    }

    /// <summary>RefreshSeason (GMS 0x79dc30): season, rating, level, reward.</summary>
    public void RefreshSeason()
    {
        if (!Loaded) return;
        UpdateSeason();
        UpdateRating();
        UpdateLevel();
        UpdateReward();
    }

    string Fmt(string key, object arg) => ClientFormat.Format(CommonByKey(key), arg);

    void SetText(object field, string text)
    {
        if (field != null) Host.Set(field, "text", text);
    }

    /// <summary>The next level's required exp and the gauge rate of UpdateLevel; 0 or long.MaxValue (or no row) is MAX, rate 1.</summary>
    public static (long Req, float Rate) LevelProgress(MapleSurvivalTable table, int level, long exp)
    {
        int next = Math.Max(level, 1) + 1;
        long req = table != null && table.Levels.TryGetValue(next, out var row) ? row.ReqExp : 0;
        if (req == 0 || req == long.MaxValue) return (req, 1f);
        return (req, Math.Clamp((float)exp / req, 0f, 1f));
    }

    /// <summary>UpdateLevel (GMS 0x79d120): "level {0}", "exp / required" or MAX, the gauge at the rate of its full width.</summary>
    void UpdateLevel()
    {
        SetText(levelText, Fmt("s_maple_survival_ui_survival_level", Survival.Level));
        var (req, rate) = LevelProgress(Table(), Survival.Level, Survival.Exp);
        SetText(levelExpText, req == 0 || req == long.MaxValue ? "MAX" : ClientFormat.Format("{0} / {1}", Survival.Exp, req));
        if (gauge != null) Host.Set(gauge, "width", (double)(int)(gaugeWidth * rate));
    }

    bool InSeason => Survival.SeasonId != 0 && Table() is { } t && t.Periods.ContainsKey(Survival.SeasonId);

    /// <summary>UpdateRating (GMS 0x79d320). The global client asks its season table, sets the rating to 0 when the record is of another
    /// season, and puts m_rankMarkMovie on the grade's frame.</summary>
    void UpdateRating()
    {
        if (!Survival.Gms2())
        {
            SetText(ratingText, InSeason ? Fmt("s_maple_survival_ui_rating", Survival.SeasonValue) : CommonByKey("s_maple_survival_ui_not_season_rating"));
            return;
        }
        var season = CurrentSeason();
        int value = season != null && season.Id == Survival.SeasonId ? Survival.SeasonValue : 0;
        SetText(ratingText, season != null ? Fmt("s_maple_survival_ui_rating", value) : CommonByKey("s_maple_survival_ui_not_season_rating"));
        if (Host.Child("m_rankMarkMovie", mainPage) is { } mark) Host.Invoke(mark, "gotoAndStop", "_" + RatingGrade(season, value));
    }

    /// <summary>The rating's grade 1..7 (CSeasonData::GetGrade + 1: the last grade whose rating is reached), 0 without a rating.</summary>
    public static int RatingGrade(SeasonDataTable.Season season, int value)
    {
        if (season == null || value <= 0) return 0;
        for (int i = 1; i < season.Grades.Length; i++)
            if (season.Grades[i] > value) return i;
        return season.Grades.Length;
    }

    /// <summary>The grade mark's tooltip (global vfunc_45 @0x1406911b0, "m_gradeTooltip"): the seven grades' names (string table 0x22)
    /// and ratings of the running season, as the PvP ranking's.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!Survival.Gms2() || args is not { Length: > 0 } || Rt.ToString(args[0]) != "m_gradeTooltip" || CurrentSeason() is not { } season) return null;
        var t = new AsTooltip { ["tooltip"] = "guild_champion_ship_tooltip" };
        t.SetTooltipAlign(7);
        for (int i = 1; i <= season.Grades.Length; i++)
        {
            t["rankName" + i] = Model?.Tables.StringTableText(0x22, i) ?? "";
            t["score" + i] = Fmt("s_guild_ui_championship_member_grade_score", season.Grades[i - 1]);
        }
        return t;
    }

    /// <summary>UpdateReward (GMS 0x79d4b0): the reward row of the next reward level; none shows the max clip. The caption under the
    /// reward clip (else the page); each slot set when its id is not 0 and shown by that; each effect shown once the level is reached.</summary>
    void UpdateReward()
    {
        int next = Survival.RewardLevel + 1;
        if (Table() is not { } t || !t.LevelRewards.TryGetValue(next, out var row))
        {
            if (rewardMovie != null) Host.SetVisible(rewardMovie, false);
            if (rewardMaxMovie != null) Host.SetVisible(rewardMaxMovie, true);
            return;
        }
        if (rewardMovie != null) Host.SetVisible(rewardMovie, true);
        var caption = (rewardMovie == null ? null : Host.Child("m_survivalLevelRewardText", rewardMovie)) ?? Host.Child("m_survivalLevelRewardText", mainPage);
        SetText(caption, Fmt("s_maple_survival_ui_reward_gain_level", next));
        if (rewardMaxMovie != null) Host.SetVisible(rewardMaxMovie, false);
        bool gained = next <= Survival.Level;
        if (levelReward != null && Survival.Gms2()) Host.Set(levelReward, "enabled", gained);
        for (int i = 0; i < 3; i++)
        {
            var (id, rank, count) = i < row.Items.Count ? row.Items[i] : (0, 0, 0);
            if (slots[i] != null)
            {
                if (id != 0) SetItem(i, id, rank, count);
                Host.SetVisible(slots[i], id != 0);
            }
            if (effects[i] != null) Host.SetVisible(effects[i], gained && id != 0);
        }
    }

    /// <summary>UpdateSeason (GMS 0x79d790): the free season texts without a known season, else the season's name and the
    /// s_maple_survival_ui_season_period format of its start and end (FormatMapleSurvivalSeasonPeriod).</summary>
    void UpdateSeason()
    {
        string title, period;
        if (Survival.Gms2()) (title, period) = GlobalSeasonTexts(CurrentSeason(), CommonByKey);
        else if (Survival.SeasonId == 0 || Table() is not { } t || !t.Periods.TryGetValue(Survival.SeasonId, out var p))
        {
            title = CommonByKey("s_maple_survival_ui_free_season_title");
            period = CommonByKey("s_maple_survival_ui_free_season_period");
        }
        else
        {
            title = Survival.Season?.Name ?? "";
            period = SeasonPeriod(CommonByKey("s_maple_survival_ui_season_period"), p.StartTime, p.EndTime);
        }
        SetText(Host.Child("m_seasonTitle", mainPage), title);
        SetText(Host.Child("m_seasonPeriod", mainPage), period);
    }

    /// <summary>FormatMapleSurvivalSeasonPeriod: the ten time parts in the {n:fmt} format.</summary>
    public static string SeasonPeriod(string format, string start, string end) =>
        ClientFormat.Format(format, MapleSurvivalTable.PeriodParts(start, end).Cast<object>().ToArray());

    /// <summary>The global client's season name and period: the running season of its season table, the free season texts without one.</summary>
    public static (string Title, string Period) GlobalSeasonTexts(SeasonDataTable.Season season, Func<string, string> common)
    {
        if (season == null) return (common("s_maple_survival_ui_free_season_title"), common("s_maple_survival_ui_free_season_period"));
        var s = DateTimeOffset.FromUnixTimeSeconds(season.LocalStart);
        var e = DateTimeOffset.FromUnixTimeSeconds(season.LocalEnd);
        return (SeasonDataTable.DisplayName(season, id => ClientFormat.Format(common("s_gameranking_tab_season"), id)),
            ClientFormat.Format(common("s_maple_survival_ui_season_period"),
                s.Year, s.Month, s.Day, s.Hour, s.Minute, e.Year, e.Month, e.Day, e.Hour, e.Minute));
    }

    /// <summary>ASItemSlot::SetItem(id, rank, count).</summary>
    void SetItem(int i, int itemId, int rank, int count)
    {
        itemIds[i] = itemId; ranks[i] = rank;
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, itemId, rank, (uint)count, Model, Model.ItemSlotSources))
        {
            if (itemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(slots[i], "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>The ASItemSlot ctor: SetTooltipFunction then the tooltip manager's registerMouseEvent.</summary>
    void HookTooltip(int i)
    {
        Host.Invoke(slots[i], "setTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("getTooltip", (_, _) => Host.ToAs(Tooltip(i)))));
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", slots[i]);
    }

    /// <summary>ASItemSlot::OnGetTooltip: nothing for item id 0; the slot's item in ASTooltip(0x20).</summary>
    AsTooltip Tooltip(int i)
    {
        if (itemIds[i] == 0 || Model?.Tables == null) return null;
        if (Item.Create(Model.Tables.Items, itemIds[i], ranks[i]) is not { } item) return null;
        var host = Host;
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => host?.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : null;
    }
}
