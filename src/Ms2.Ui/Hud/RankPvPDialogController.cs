using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIRankPvPDialog (client/ms2/uirankpvpdialog.cpp, UI id 0x4f04, type name "RankPvPDialog", movie uirankpvpdialog): the rank duel
/// lobby. The register page holds the register / unregister buttons (by the rank duel state), the observe check box (the etc option
/// informRankDuelMatchingObserve), the weekly reward gauge and its "{0} / {1}" text, the rating, the season win count, the best
/// rating and the grade mark; the statistics page the total line and one row per job group (1, 10, ..., 110) with its win count and
/// win rate. The dialog is the listener of the rank duel boxes (the match, the observe offer and the register-while-observing
/// question, <see cref="OnMessageBox"/>).
/// </summary>
public sealed class RankPvPDialogController : UiController, IMessageBoxListener, IMessageBoxTimerListener
{
    public RankPvPDialogController(PvpManager pvp) => Pvp = pvp ?? new PvpManager(new PvpRankingList());

    public override string Movie => "uirankpvpdialog";
    protected override bool TweenEnabled => true;   // UIRankPvPDialog ctor: SetTweenEnabled(1) (uirankpvpdialog.cpp:93)
    /// <summary>Unused: the movie classes (RankPvPDialog, PvpRankDialog) add no public method, see FindEntity.</summary>
    protected override string EntityMethod => "";
    public override string TypeName => Name;                 // GetTypeName (@0x140f920b0)
    public const string Name = "RankPvPDialog";
    public const int UiId = 0x4f04;
    const string EntityClass = "PvpRankDialog";

    /// <summary>The box tags (the component's and the dialog's statics).</summary>
    public const string JoinTag = "rankArenaJoin", ObserveTag = "rankArenaObserve", RegisterTag = "rankArenaRegister";
    /// <summary>The register refusals (FUN_140f95750) and the unregister refusal (SendPVPMode15): common 0x428, 0x429, 0x42a.</summary>
    public const int RegisteredBox = 0x428, PenaltyBuffBox = 0x429, LevelBox = 0x42a;
    /// <summary>The history rows: the job group of m_history1..12 (OnLoadComplete).</summary>
    public static readonly int[] HistoryKeys = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
    /// <summary>The features hiding a history row when off: 90 (8), 100 (0x12), 110 (0x25).</summary>
    public static readonly (int Key, int Feature)[] RowFeatures = { (90, 8), (100, 0x12), (110, 0x25) };
    /// <summary>FUN_140f95550: the ranking dialog with feature 0x3f (category 4), else the page with feature 0x3b.</summary>
    public const int RankingDialogFeature = 0x3f, RankPageFeature = 0x3b, RankingCategory = 4;
    public const string RankPageUrl = "maview:/Rank/PVP";
    /// <summary>FUN_140f95220: ToggleShopTab(3).</summary>
    public const int ShopTab = 3;
    /// <summary>The text colours: over the weekly max and a low win rate 0xc00000, a high win rate 0xa2ed.</summary>
    public const int RedColor = 0xc00000, HighRateColor = 0xa2ed;

    /// <summary>CPVPManager (the rank duel component the dialog reads).</summary>
    public PvpManager Pvp { get; }
    PvpRankDuel Duel => Pvp.RankDuel;

    /// <summary>GetStringCommon(id) and GetStringCommonByKey(key).</summary>
    public Func<int, string> Common = _ => "";
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowMessageBox / FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>WorldService::GetLocalPlayer != null.</summary>
    public Func<bool> HasOwnPc;
    /// <summary>The own PC's buff list holds buff 100000007 (FUN_140970020(0x5f5e107, 0, 0, 1)).</summary>
    public Func<bool> HasPenaltyBuff = () => false;
    /// <summary>The own PC's level (vfunc_78, compared as u16).</summary>
    public Func<int> OwnLevel;
    /// <summary>RequestCancelMatch's input: the own PC's dead flag, null without a PC.</summary>
    public Func<bool?> OwnDead = () => null;
    /// <summary>CFeatureManager::IsFeatureEnabled and GetLocaleName.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    public Func<string> Locale = () => "KR";
    /// <summary>The etc option m_observer (informRankDuelMatchingObserve) and its write with SaveCharacterSettings.</summary>
    public Func<bool> ObserveFlag = () => false;
    public Action<bool> SetObserveFlag = _ => { };
    /// <summary>ToggleShopTab(tab).</summary>
    public Action<int> ToggleShopTab = _ => { };
    /// <summary>UIGameRankingDialog (0x4f24) SelectCategory(category, 0) and OpenDialog(0x4f24).</summary>
    public Action<int> OpenRanking = _ => { };
    /// <summary>The web browser 0x4e6a's Navigate(url, true).</summary>
    public Action<string> NavigateWeb = _ => { };

    object registMenu, statisticsMenu, shopButton, registerPage, statisticsPage;
    object register, unregister, observeCheck, gauge, showGrade, rewardText, seasonWinCount, seasonBestRating, rating, rankMark;
    int gaugeWidth;                                            // m_gaugeWidth
    readonly SortedDictionary<int, object> history = new();    // m_history: job group to row

    /// <summary>The history rows found, by job group, for checks.</summary>
    public IReadOnlyDictionary<int, object> HistoryRows => history;
    /// <summary>The gauge width found at load (GetWidthCeil), for checks.</summary>
    public int GaugeWidth => gaugeWidth;

    public override AsObject FindEntity()
    {
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (o.Class?.Name == EntityClass) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };
    void Click(object button, string name, Action a)
    {
        if (button != null) Host.Invoke(button, "addEventListener", "buttonClick", Handler(name, a), false, 0, false);
    }

    /// <summary>
    /// OnLoadComplete @0x140f92120 (:116-204): the close button, the web guide button hidden, the tab buttons (user data 0 and 1) and
    /// the shop button; on the register page the buttons, the observe check box (selected by the etc flag), the gauge (its width
    /// kept) and the texts; on the statistics page m_history1..12 for the job groups 1, 10, ..., 110, row 1 hidden outside the KR
    /// locale and rows 90 / 100 / 110 without features 8 / 0x12 / 0x25, then the visible rows stacked from row 1's y by the step
    /// of row 10 to row 1. Then RefreshLeague, the buttons, the own record and the rows; the register page shown.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Click(Host.Child("m_closeButton"), "rank duel close", Close);
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        registMenu = Host.Child("m_registMenu");
        statisticsMenu = Host.Child("m_statisticsMenu");
        shopButton = Host.Child("m_shopButton");
        registerPage = Host.Child("m_registerPage");
        statisticsPage = Host.Child("m_statisticsPage");
        Click(registMenu, "rank duel tab", () => SelectTab(0));
        Click(statisticsMenu, "rank duel tab", () => SelectTab(1));
        Click(shopButton, "rank duel shop", OnShop);
        if (registerPage != null)
        {
            register = Host.Child("m_register", registerPage);
            unregister = Host.Child("m_unregister", registerPage);
            observeCheck = Host.Child("m_observeCheck", registerPage);
            gauge = Host.Child("m_gauge", registerPage);
            showGrade = Host.Child("m_showGrade", registerPage);
            rewardText = Host.Child("m_rewardText", registerPage);
            seasonWinCount = Host.Child("m_seasonWinCount", registerPage);
            seasonBestRating = Host.Child("m_seasonBestRating", registerPage);
            rating = Host.Child("m_rating", registerPage);
            rankMark = Host.Child("m_rankMark", registerPage);
            if (observeCheck != null) Host.Set(observeCheck, "selected", ObserveFlag());
            Click(register, "rank duel register", OnRegister);
            Click(unregister, "rank duel unregister", OnUnregister);
            Click(showGrade, "rank duel grades", OnShowGrade);
            Click(observeCheck, "rank duel observe", OnObserveCheck);
            gaugeWidth = gauge == null ? 0 : (int)Math.Ceiling(Rt.ToNumber(Host.Get(gauge, "width")));
        }
        history.Clear();
        if (statisticsPage != null)
        {
            for (int i = 0; i < HistoryKeys.Length; i++)
                if (Host.Child("m_history" + (i + 1), statisticsPage) is { } row) history[HistoryKeys[i]] = row;
            if (Locale() != "KR" && history.TryGetValue(1, out var first)) Host.SetVisible(first, false);
            foreach (var (key, feature) in RowFeatures)
                if (!FeatureEnabled(feature) && history.TryGetValue(key, out var row)) Host.SetVisible(row, false);
            if (history.TryGetValue(1, out var r1) && history.TryGetValue(10, out var r10))
            {
                int y = (int)Rt.ToNumber(Host.Get(r1, "y"));
                int step = (int)((float)Rt.ToNumber(Host.Get(r10, "y")) - (float)y);
                foreach (var row in history.Values)
                {
                    if (!Visible(row)) continue;
                    Host.Set(row, "y", (double)y);
                    y += step;
                }
            }
        }
        Duel.RefreshLeague();
        UpdateRegisterButtons();
        UpdateOwnRecord();
        UpdateHistoryRows();
        SelectTab(0);
    }

    bool Visible(object o) => Rt.ToBoolean(Host.Get(o, "visible"));

    /// <summary>vfunc_26 @0x140f93d50 (:208-227): every member dropped, the rows cleared.</summary>
    public override void Close()
    {
        registMenu = statisticsMenu = shopButton = registerPage = statisticsPage = null;
        register = unregister = observeCheck = gauge = showGrade = rewardText = seasonWinCount = seasonBestRating = rating = rankMark = null;
        history.Clear();
        base.Close();
    }

    /// <summary>FUN_140f95090 @0x140f95090: tab 0 the register page, tab 1 the statistics page, with their menu buttons selected.</summary>
    public void SelectTab(int tab)
    {
        if (Host?.Entity == null || tab is not (0 or 1)) return;
        if (registerPage != null) Host.SetVisible(registerPage, tab == 0);
        if (statisticsPage != null) Host.SetVisible(statisticsPage, tab == 1);
        if (registMenu != null) Host.Set(registMenu, "selected", tab == 0);
        if (statisticsMenu != null) Host.Set(statisticsMenu, "selected", tab == 1);
    }

    /// <summary>FUN_140f95220 @0x140f95220: ToggleShopTab(3).</summary>
    void OnShop()
    {
        if (Host?.Entity == null) return;
        ToggleShopTab(ShopTab);
    }

    /// <summary>UpdateRegisterButtons @0x140f94390 (:296-311): registered (state 1) shows unregister, any other state register.</summary>
    public void UpdateRegisterButtons()
    {
        if (Host?.Entity == null) return;
        bool registered = Duel.State == 1;
        if (register != null) Host.SetVisible(register, !registered);
        if (unregister != null) Host.SetVisible(unregister, registered);
    }

    /// <summary>
    /// UpdateOwnRecord @0x140f94490 (:315-346): RefreshLeague; the gauge width is the kept width times gauge / weekly max (float,
    /// truncated, capped at the kept width); the reward text "{gauge} / {max}", red when the gauge is over the max; the rating, the
    /// season win count and the best rating by s_rank_duel_ui_rating / s_rank_duel_ui_win_count; the grade mark at "_{grade}" of
    /// the rating's grade.
    /// </summary>
    public void UpdateOwnRecord()
    {
        if (Host?.Entity == null) return;
        Duel.RefreshLeague();
        int max = Duel.WeeklyRewardMax(), value = Duel.Gauge;
        int width = GaugeWidthOf(gaugeWidth, value, max);
        if (gauge != null) Host.Set(gauge, "width", (double)width);
        if (rewardText != null)
        {
            Host.Set(rewardText, "text", ClientFormat.Format("{0} / {1}", value, max));
            Host.Set(rewardText, "textColor", value > max ? RedColor : 0);
        }
        if (rating != null) Host.Set(rating, "text", Fmt("s_rank_duel_ui_rating", Duel.Rating));
        if (seasonWinCount != null) Host.Set(seasonWinCount, "text", Fmt("s_rank_duel_ui_win_count", Duel.Wins));
        if (seasonBestRating != null) Host.Set(seasonBestRating, "text", Fmt("s_rank_duel_ui_rating", Duel.BestRating));
        int grade = Duel.Grades()?.GetGradeOfRating(Duel.Rating)?.Id ?? 0;
        if (rankMark != null) Host.Invoke(rankMark, "gotoAndStop", "_" + grade.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The gauge width of UpdateOwnRecord: (int)(width * ((float)value / (float)max)), capped at the width. A zero max
    /// gives the x64 conversion of NaN or infinity (cvttss2si: int.MinValue), which the cap does not change.</summary>
    public static int GaugeWidthOf(int width, int value, int max)
    {
        float rate = (float)value / (float)max;
        float w = (float)width * rate;
        int n = float.IsNaN(w) || float.IsInfinity(w) || w >= 2147483648f || w < -2147483648f ? int.MinValue : (int)w;
        return n > width ? width : n;
    }

    /// <summary>
    /// UpdateHistoryRows @0x140f94840 (:350-401): the statistics page's m_totalHistory by s_rank_duel_ui_total_history (total, wins,
    /// losses); each visible row: jobIcon at "_{GetSubJob1(group)}", jobName string table 0x4d of the group, and with no record or
    /// 0 wins and 0 losses "-" for winCount and winRate (colour 0); else the win count and the rate wins * 100 / (wins + losses) by
    /// s_rank_duel_ui_win_rate, coloured 0xa2ed at 60 and over, 0xc00000 at 40 and under.
    /// </summary>
    public void UpdateHistoryRows()
    {
        if (Host?.Entity == null) return;
        int win = Duel.Wins, lose = Duel.Losses;
        if (statisticsPage is Ms2.Avm2.Flash.AsDisplayObject page)
            Host.SetChildText("m_totalHistory", Fmt("s_rank_duel_ui_total_history", win + lose, win, lose), page);
        var tables = Model?.Tables;
        foreach (var (group, row) in history)
        {
            if (row == null || !Visible(row)) continue;
            var rec = Duel.FindRecord(group) ?? new Ms2.Net.Packets.PvpDuelRecord(group, 0, 0);
            var clip = row as Ms2.Avm2.Flash.AsDisplayObject;
            int subJob = tables?.Skills.Jobs?.GetSubJob1(group) ?? 0;
            if (Host.Child("jobIcon", row) is { } icon) Host.Invoke(icon, "gotoAndStop", "_" + subJob.ToString(CultureInfo.InvariantCulture));
            Host.SetChildText("jobName", tables?.StringTableText(0x4d, group) ?? "", clip);
            var rate = Host.Child("winRate", row);
            if (rec.Wins == 0 && rec.Losses == 0)
            {
                Host.SetChildText("winCount", "-", clip);
                if (rate != null) { Host.Set(rate, "text", "-"); Host.Set(rate, "textColor", 0); }
            }
            else
            {
                Host.SetChildText("winCount", Fmt("s_rank_duel_ui_win_count", rec.Wins), clip);
                int r = rec.Wins * 100 / (rec.Wins + rec.Losses);
                if (rate != null)
                {
                    Host.Set(rate, "text", Fmt("s_rank_duel_ui_win_rate", r));
                    Host.Set(rate, "textColor", r >= 60 ? HighRateColor : r <= 40 ? RedColor : 0);
                }
            }
        }
    }

    /// <summary>FUN_14028dfa0(key, args): the common string of the key formatted with the arguments.</summary>
    string Fmt(string key, params object[] args) => ClientFormat.Format(CommonByKey(key), args);

    /// <summary>FUN_140f95260 @0x140f95260 (:437-458), the register click: with the observe flag on a question box (type 1,
    /// s_rank_duel_ui_regist_on_observe, tag rankArenaRegister, no input block, modaless, Enter not answering it); else
    /// FUN_140f95750.</summary>
    public void OnRegister()
    {
        if (Host?.Entity == null) return;
        if (ObserveFlag())
        {
            var box = MessageBoxQueue.Create(1, CommonByKey("s_rank_duel_ui_regist_on_observe"), this, RegisterTag);
            box.NoInputBlock = true;
            box.Modaless = true;
            box.EnterAllowed = false;
            ShowBox(box);
        }
        else Register();
    }

    /// <summary>FUN_140f95750 @0x140f95750 (:513-538): registered or matched: box 0x428, false; no own PC: false; the penalty buff:
    /// box 0x429, false; a level (u16) under the feature minimum (50): box 0x42a, false; else the throttled Pvp 0xe, true.</summary>
    public bool Register()
    {
        if (Duel.State != 0) { Box(RegisteredBox); return false; }
        if (!(HasOwnPc?.Invoke() ?? Model?.HasLocalPlayer ?? false)) return false;
        if (HasPenaltyBuff()) { Box(PenaltyBuffBox); return false; }
        int level = OwnLevel?.Invoke() ?? Model?.Player.Level ?? 0;
        if ((ushort)level < (ushort)IndividualPvPDialogController.MinLevel) { Box(LevelBox); return false; }
        Duel.SendRegister();
        return true;
    }

    /// <summary>SendPVPMode15 @0x140f95460 (:461-474), the unregister click: not registered: box 0x428; else the throttled Pvp 0xf.</summary>
    public void OnUnregister()
    {
        if (Duel.State != 1) Box(RegisteredBox);
        else Duel.SendUnregister();
    }

    /// <summary>FUN_140f95550 @0x140f95550 (:478-496): the ranking dialog on category 4 with feature 0x3f, else the PvP rank page
    /// with feature 0x3b.</summary>
    public void OnShowGrade()
    {
        if (FeatureEnabled(RankingDialogFeature)) OpenRanking(RankingCategory);
        else if (FeatureEnabled(RankPageFeature)) NavigateWeb(RankPageUrl);
    }

    /// <summary>FUN_140f95630 @0x140f95630 (:500-509): the check box's selected state into the etc flag (saved); turned on, the
    /// s_rank_duel_ui_observe_notify box.</summary>
    public void OnObserveCheck()
    {
        if (Host?.Entity == null || observeCheck == null) return;
        bool on = Rt.ToBoolean(Host.Get(observeCheck, "selected"));
        SetObserveFlag(on);
        if (on) ShowBox(MessageBoxQueue.Create(0, CommonByKey("s_rank_duel_ui_observe_notify"), null, ""));
    }

    /// <summary>
    /// OnMessage @0x140f93ec0 (:231-267), a button of a box the dialog listens to: button 0 of rankArenaJoin or rankArenaObserve asks
    /// RequestCancelMatch, and when it refuses shows ShowSystemNotice(s_rank_duel_ui_error_cant_move) and answers not handled (the
    /// match box stays); button 0 of rankArenaRegister registers (FUN_140f95750) and closes the shown box when that sent; any other
    /// answer is not handled.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button != 0) return false;
        if (tag == JoinTag || tag == ObserveTag)
        {
            if (!Duel.RequestCancelMatch(OwnDead(), id => Notice(Common(id))))
            {
                Notice(CommonByKey("s_rank_duel_ui_error_cant_move"));
                return false;
            }
            return true;
        }
        if (tag == RegisterTag)
        {
            if (Register()) MessageBoxQueue.Next();   // FUN_14151f200
            return true;
        }
        return false;
    }

    /// <summary>OnMessage's 0x7d2 (the box's timer ran out, the tag as the extra text): rankArenaJoin asks RequestCancelMatch; the shown box closes.</summary>
    public void OnTimerComplete(MessageBoxController sender, string extra)
    {
        if (extra == JoinTag) Duel.RequestCancelMatch(OwnDead(), id => Notice(Common(id)));
        MessageBoxQueue.Next();
    }

    /// <summary>vfunc_45's "getTooltip" (@0x140f94120, :270-293): "gradeTooltip" is {tooltip: guild_champion_ship_tooltip,
    /// tooltipAlign: 7, rankName1..7: string table 0x22 of grade i, score1..7: common 0x3f7 of the grade's rating}.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args.Length < 1 || Rt.ToString(args[0]) != "gradeTooltip") return null;
        var t = new AsTooltip { ["tooltip"] = "guild_champion_ship_tooltip" };
        t.SetTooltipAlign(7);
        var grades = Duel.Grades();
        for (int i = 1; i < 8; i++)
        {
            var g = grades?.GetGrade(i);
            int id = g?.Id ?? 0, score = g?.GradeRating ?? 0;
            t["rankName" + i] = Model?.Tables.StringTableText(0x22, id) ?? "";
            t["score" + i] = ClientFormat.Format(Common(0x3f7), score);
        }
        return t;
    }

    /// <summary>ShowMessageBox(GetStringCommon(id), 0, 0, L"").</summary>
    void Box(int id) => ShowBox(MessageBoxQueue.Create(0, Common(id), null, ""));
}
