using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMapleSurvivalPassDialog (the restored client's maplesurvivalpassdialog.cpp, ported from the GMS 2019 client 0x79f730-0x7a3a5d;
/// UI id 0x4fc1, type name "MapleSurvivalPassDialog", movie uimaplesurvivalpassdialog): the Mushking Royale lobby of the pass mode
/// (feature 160, which swaps the game menu entry 50 from the lobby 0x4fc0 to this window). It holds the queue controls of the lobby
/// (register, unregister, season text, ranking, season reward page) plus the solo / squad mode selector, the season's level
/// rewards in pages of eight rows (a free cell and two paid cells each), the claim button, the pass buy button and the three
/// equipped skin slots. Solo mode queues through the manager's match request, squad mode through the squad register of the party
/// (<see cref="MapleSurvivalManager.RequestSquadMatch"/>).
/// </summary>
public sealed class MapleSurvivalPassDialogController : UiController, IDragSlotOwner
{
    public MapleSurvivalPassDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uimaplesurvivalpassdialog";
    protected override bool TweenEnabled => true;   // UIMapleSurvivalPassDialog ctor (GMS2): SetTweenEnabled(1) (call @0x14069294e)
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;                 // GetTypeName (GMS 0x79f730)
    public const string Name = "MapleSurvivalPassDialog";
    public const int UiId = 0x4fc1;

    /// <summary>The reward rows of a page (GMS 0x7a2ea0).</summary>
    public const int Rows = 8;

    /// <summary>The slot's tooltip align of an additional-effect reward (the buff tooltips of the dialogs use 6).</summary>
    const int EffectTooltipAlign = 6;

    /// <summary>The ranking boards of OnRank (GMS 0x7a13c0): the squad board (sub 4) or the solo board (sub 1), under the survival type.</summary>
    public const int RankingType = MapleSurvivalDialogController.RankingType, SoloRankingSub = 1, SquadRankingSub = 4;

    public MapleSurvivalManager Survival { get; }

    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, kind, 1): kind 1 for the mode and claim lines, 2 for the queue line.</summary>
    public Action<string, int> SystemNotice = (_, _) => { };
    public Func<MapleSurvivalTable> Table = () => null;
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>OpenMapleSurvivalRanking: UIGameRankingDialog::SelectCategory(type, sub) then OpenDialog(0x4f24).</summary>
    public Action<int, int> OpenRanking = (_, _) => { };
    public Func<string> SeasonRewardUrl = () => "";
    public Action<string> OpenUrl;
    /// <summary>The skin window (UIMapleSurvivalSkinDialog, <see cref="MapleSurvivalSkinDialogController"/>) on the clicked slot
    /// (0 tail, 1 riding, 2 gliding).</summary>
    public Action<int> OpenSkinWindow;
    /// <summary>GetMapleSurvivalPassBundle (<see cref="MapleSurvivalPassBundle.On"/>): true while the pass bundle event runs, which
    /// opens the buy bundle window (<see cref="OpenBuyBundle"/>, <see cref="MapleSurvivalBuyBundleDialogController"/>) instead of the box.</summary>
    public Func<bool> PassBundleActive = () => false;
    public Action OpenBuyBundle;
    /// <summary>The running season of the season table (the global client's season texts).</summary>
    public Func<SeasonDataTable.Season> CurrentSeason = () => null;
    /// <summary>The server's time, for the period whose pass the global client sells.</summary>
    public Func<DateTime> Now = () => DateTime.UnixEpoch;
    /// <summary>The global client's wallet check before a buy (vfunc_40 of its platform).</summary>
    public Func<long, bool> HasMerets = _ => true;

    /// <summary>Unk_Inventory::FindItemByUid, for the item slot.</summary>
    public Func<long, Item> BagItem = _ => null;

    object mainInfo, skinInfo, itemInfo, levelInfo, rewardInfo, modeSelector;
    object register, unregister, seasonRewardButton, rankButton, settingButton, soloButton, squadButton, selectorClose;
    object activePassButton, prevPage, nextPage, receiveButton;
    readonly object[] plus = new object[3], skinSlots = new object[3];
    readonly object[] rows = new object[Rows];
    readonly object[,] cells = new object[Rows, 3];
    /// <summary>What each cell shows: 0 nothing, 1 an item, 2 an additional effect; with the id and the rank or effect level.</summary>
    readonly int[,] cellKind = new int[Rows, 3], cellId = new int[Rows, 3], cellArg = new int[Rows, 3];
    int gaugeWidth, page = 1;
    bool squad;

    public int GaugeWidth => gaugeWidth;
    /// <summary>m_nPage: the level of the first row.</summary>
    public int Page => page;
    /// <summary>m_bSquad.</summary>
    public bool Squad => squad;

    /// <summary>
    /// OnLoadComplete (GMS 0x7a33a0): the close button; the six panels (without m_30 the window closes); the buttons (five of them in
    /// m_mainInfo, the receive button on the root); the eight reward rows with their free, paid1 and paid2 cells; the clicks; the info
    /// icons moved clear of their labels; the selector hidden; then the mode, season, record, skins and state.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Child("m_closeButton") is { } close) Host.Invoke(close, "addEventListener", "buttonClick", Handler("pass close", Close), false, 0, false);
        mainInfo = Host.Child("m_mainInfo");
        skinInfo = Host.Child("m_skinInfo");
        itemInfo = Host.Child("m_itemInfo");
        levelInfo = Host.Child("m_levelInfo");
        rewardInfo = Host.Child("m_rewardInfo");
        modeSelector = Host.Child("m_modeSelector");
        if (Host.Entity == null || mainInfo == null) { Close(); return; }
        register = Child("m_registerButton", mainInfo);
        unregister = Child("m_unregisterButton", mainInfo);
        seasonRewardButton = Child("m_seasonRewardInfoButton", mainInfo);
        rankButton = Child("m_rankButton", mainInfo);
        settingButton = Child("m_settingButton", mainInfo);
        soloButton = Child("m_soloSelectButton", modeSelector);
        squadButton = Child("m_squadSelectButton", modeSelector);
        selectorClose = Child("m_closeButton", modeSelector);
        string[] skin = { "m_tailSkin", "m_ridingSkin", "m_glidingSkin" };
        for (int i = 0; i < 3; i++)
        {
            var s = Child(skin[i], skinInfo);
            skinSlots[i] = Child("m_slot", s);
            plus[i] = Child("m_plus", s);
        }
        activePassButton = Child("m_activePaidPassButton", Child("m_paidPassInfo", rewardInfo));
        prevPage = Child("m_prevPage", rewardInfo);
        nextPage = Child("m_nextPage", rewardInfo);
        receiveButton = Host.Child("m_receiveButton");
        string[] cell = { "m_free", "m_paid1", "m_paid2" };
        for (int i = 0; i < Rows; i++)
        {
            rows[i] = Child("m_reward" + (i + 1), rewardInfo);
            for (int j = 0; j < 3; j++)
            {
                cells[i, j] = Child(cell[j], rows[i]);
                if (Child("m_slot", cells[i, j]) is { } slot) HookTooltip(slot, i, j);
            }
        }

        Click(register, "pass register", OnRegister);
        Click(unregister, "pass unregister", OnUnregister);
        Click(settingButton, "pass setting", OnSetting);
        Click(selectorClose, "pass selector close", () => OnSelectMode(0));
        Click(soloButton, "pass solo", () => OnSelectMode(1));
        Click(squadButton, "pass squad", () => OnSelectMode(2));
        for (int i = 0; i < 3; i++) { int slot = i; Click(plus[i], "pass skin plus", () => OnSkinPlus(slot)); }
        Click(activePassButton, "pass buy", OnBuyPaidPass);
        Click(prevPage, "pass prev page", OnPrevPage);
        Click(nextPage, "pass next page", OnNextPage);
        Click(receiveButton, "pass receive", OnReceive);
        Click(seasonRewardButton, "pass reward info", OnSeasonRewardInfo);
        // 0x7a0510: the info icons clear of their labels, before the season and mode refresh.
        PlaceIconAfterCenteredText(rewardInfo, "m_championPassText", "m_championPassInfo");
        PlaceIconAfterCenteredText(Child("m_paidRewardComplete", rewardInfo), "m_rewardCompleteText", "m_passRewardInfo");
        PlaceIconAfterText(skinInfo, "m_skinInfoTitle", "m_skinInfoButton");
        PlaceIconAfterText(itemInfo, "m_itemInfoTitle", "m_itemInfoButton");
        Click(rankButton, "pass rank", OnRank);
        if (Survival.Gms2() && Child("m_slot", Child("m_killUseItem", itemInfo)) is { } itemSlot) Host.Set(itemSlot, "binding", ItemSlotName);

        if (modeSelector != null) Host.SetVisible(modeSelector, false);
        var bar = Child("m_survivalLevelGauge", Child("m_expGauge", levelInfo));
        if (bar != null) gaugeWidth = (int)Math.Ceiling(Rt.ToNumber(Host.Get(bar, "width")));
        RefreshMode();
        RefreshSeason();
        RefreshRecord();
        RefreshSkins();
        RefreshState();
    }

    object Child(string name, object parent) => parent == null ? null : Host.Child(name, parent);

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    void Click(object button, string name, Action a)
    {
        if (button != null) Host.Invoke(button, "addEventListener", "buttonClick", Handler(name, a), false, 0, false);
    }

    /// <summary>vfunc_26 (GMS 0x7a2070): every child dropped.</summary>
    public override void Close()
    {
        mainInfo = skinInfo = itemInfo = levelInfo = rewardInfo = modeSelector = null;
        register = unregister = seasonRewardButton = rankButton = settingButton = soloButton = squadButton = selectorClose = null;
        activePassButton = prevPage = nextPage = receiveButton = null;
        Array.Clear(plus); Array.Clear(skinSlots); Array.Clear(rows); Array.Clear(cells);
        Array.Clear(cellKind); Array.Clear(cellId); Array.Clear(cellArg);
        base.Close();
    }

    bool Loaded => Host?.Entity != null && mainInfo != null;

    string Fmt(string key, object arg) => ClientFormat.Format(CommonByKey(key), arg);

    void SetText(object field, string text)
    {
        if (field != null) Host.Set(field, "text", text);
    }

    void GotoFrame(object clip, string label)
    {
        if (clip != null) Host.Invoke(clip, "gotoAndStop", label);
    }

    double Num(object target, string member) => target == null ? 0 : Rt.ToNumber(Host.Get(target, member));

    // ---- the info icons (GMS 0x7a0510) ----

    /// <summary>The icon right of a text centered in its field: x = textWidth / 2 + width / 2 + 5, with the text's width as drawn (the
    /// UI text size makes it wider).</summary>
    void PlaceIconAfterCenteredText(object panel, string text, string icon)
    {
        var t = Child(text, panel);
        var i = Child(icon, panel);
        if (t == null || i == null) return;
        Host.Set(i, "x", (double)((int)DrawnText.Width(Host, t) / 2 + (int)Num(t, "width") / 2 + 5));
    }

    /// <summary>The icon right of a left-aligned title: x = title.x + textWidth + 5.</summary>
    void PlaceIconAfterText(object panel, string text, string icon)
    {
        var i = Child(icon, panel);
        var t = Child(text, panel);
        if (t == null || i == null) return;
        Host.Set(i, "x", (double)(int)((int)Num(t, "x") + DrawnText.Width(Host, t) + 5.0));
    }

    // ---- mode and queue (GMS 0x79f8e0 - 0x7a0070) ----

    /// <summary>RefreshState (GMS 0x79f8e0): solo follows the manager's state, squad the party's squad registration.</summary>
    public void RefreshState()
    {
        if (!Loaded) return;
        var party = Survival.Party();
        bool queued = squad ? party.Registered : Survival.State == 1;
        if (register != null) Host.SetVisible(register, !queued);
        if (unregister != null) Host.SetVisible(unregister, queued);
        // global OnState (@0x1406962c0): only the chief queues a party
        if (Survival.Gms2())
        {
            bool may = !squad || !party.InParty || party.IsLeader;
            foreach (var b in new[] { register, unregister })
                if (b != null) Host.Set(b, "enabled", may);
        }
        if (Child("m_progressIcon", mainInfo) is { } icon) Host.SetVisible(icon, queued);
    }

    /// <summary>OnRegister (GMS 0x79fa60): squad mode goes straight to the squad register (its own refusal lines); solo shows the
    /// "cant now" notice while queued, else requests the match.</summary>
    public void OnRegister()
    {
        if (squad) { Survival.RequestSquadMatch(); return; }
        // global OnRegister (@0x140697ee0): the manager's refusal is a message box
        if (Survival.Gms2())
        {
            if (!Survival.RequestMatch()) Survival.ShowBox(MessageBoxQueue.Create(0, CommonByKey("s_maple_survival_ui_cant_now"), null, ""));
            return;
        }
        if (Survival.State == 1) { SystemNotice(CommonByKey("s_maple_survival_ui_cant_now"), 2); return; }
        Survival.RequestMatch();
    }

    /// <summary>OnUnregister (GMS 0x79fb20; x64 @0x140697fa0: the squad's own cancel in squad mode).</summary>
    public void OnUnregister()
    {
        if (squad) Survival.CancelSquadMatch();
        else Survival.CancelMatch();
    }

    /// <summary>OnSeasonRewardInfo (GMS 0x79fb40): as the lobby's.</summary>
    public void OnSeasonRewardInfo()
    {
        if (MapleSurvivalDialogController.IsWebAddress(SeasonRewardUrl() ?? "")) (OpenUrl ?? Model?.OpenExternalWeb)?.Invoke(SeasonRewardUrl());
    }

    /// <summary>OnRank (GMS 0x7a13c0): the survival ranking, the squad board in squad mode.</summary>
    public void OnRank()
    {
        if (!FeatureEnabled(MapleSurvivalDialogController.RankingFeature)) return;
        OpenRanking(RankingType, squad ? SquadRankingSub : SoloRankingSub);
    }

    /// <summary>CanChangeMode (GMS 0x79fbe0): no change in a party, nor while queued or squad registered; the refusal line's key, else null.</summary>
    public string ModeRefusal()
    {
        var party = Survival.Party();
        if (party.InParty) return "s_maple_survival_ui_info_mode_cant_in_party";
        if (Survival.State == 1 || party.Registered) return "s_maple_survival_ui_info_mode_cant_registed";
        return null;
    }

    /// <summary>OnSetting (GMS 0x79fd80): opens the selector, or says why not.</summary>
    public void OnSetting()
    {
        if (modeSelector == null) return;
        if (ModeRefusal() is { } error) { SystemNotice(CommonByKey(error) ?? "", 1); return; }
        Host.SetVisible(modeSelector, true);
    }

    /// <summary>OnSelectMode (GMS 0x7a0070): 0 closes the selector, 1 solo, 2 squad; a mode change the party or the queue forbids
    /// says why and keeps the mode.</summary>
    public void OnSelectMode(int mode)
    {
        if (modeSelector == null) return;
        if (mode != 0)
        {
            if (ModeRefusal() is { } error) SystemNotice(CommonByKey(error) ?? "", 1);
            else if (mode == 1 || mode == 2)
            {
                squad = mode == 2;
                RefreshMode();
                RefreshState();
            }
        }
        Host.SetVisible(modeSelector, false);
    }

    /// <summary>The squad size the mode text passes as its second arg: GMS x64 RefreshMode passes the constant 4 (0x1406961f8). A one-arg string (KMS) ignores it.</summary>
    public const int SquadSize = 4;

    /// <summary>RefreshMode (GMS 0x79fe90): the background frame ("solo" / "squad") and the mode text (squad: {0} = party size, at least 1; {1} = SquadSize where the string has it).</summary>
    public void RefreshMode()
    {
        if (mainInfo == null) return;
        if (Survival.Gms2() && Survival.Party().InParty) squad = true;      // global OnMode (@0x1406960a0): a party always plays as a squad
        GotoFrame(Child("m_mainInfoBG", mainInfo), squad ? "squad" : "solo");
        string text = squad
            ? ClientFormat.Format(CommonByKey("s_maple_survival_ui_info_mode_squad"), Math.Max(Survival.Party().Members, 1), SquadSize)
            : CommonByKey("s_maple_survival_ui_info_mode_solo");
        SetText(Child("m_modeText", mainInfo), text);
    }

    // ---- season and record ----

    /// <summary>RefreshSeason (GMS 0x7a0990): the season's name and period, the free-season lines without one.</summary>
    public void RefreshSeason()
    {
        if (!Loaded) return;
        string title, period;
        if (Survival.Gms2()) (title, period) = MapleSurvivalDialogController.GlobalSeasonTexts(CurrentSeason(), CommonByKey);
        else if (Survival.SeasonId == 0 || Table() is not { } t || !t.Periods.TryGetValue(Survival.SeasonId, out var p))
        {
            title = CommonByKey("s_maple_survival_ui_free_season_title");
            period = CommonByKey("s_maple_survival_ui_free_season_period");
        }
        else
        {
            title = Survival.Season?.Name ?? "";
            period = MapleSurvivalDialogController.SeasonPeriod(CommonByKey("s_maple_survival_ui_season_period"), p.StartTime, p.EndTime);
        }
        SetText(Child("m_seasonNameText", mainInfo), title);
        SetText(Child("m_periodText", mainInfo), period);
        PlaceIconAfterText(mainInfo, "m_seasonNameText", "m_seasonNameInfoButton");
    }

    /// <summary>RefreshRecord (GMS 0x7a0da0 + 0x7a1120 + 0x7a3310(true)): the level text, the exp text and gauge, the grade icon
    /// frame, the pass ticket frame and the reward page at the first unclaimed level.</summary>
    public void RefreshRecord()
    {
        if (!Loaded) return;
        if (levelInfo != null)
        {
            SetText(Child("m_levelText", levelInfo), Fmt("s_maple_survival_ui_survival_level", Survival.Level));
            var table = Table();
            int grade = table != null && table.Levels.TryGetValue(Survival.Level, out var row) ? row.Grade : 0;
            var (req, rate) = MapleSurvivalDialogController.LevelProgress(table, Survival.Level, Survival.Exp);
            var gauge = Child("m_expGauge", levelInfo);
            SetText(Child("m_survivalLevelExpText", gauge), req == 0 || req == long.MaxValue ? "MAX" : ClientFormat.Format("{0} / {1}", Survival.Exp, req));
            if (Child("m_survivalLevelGauge", gauge) is { } bar) Host.Set(bar, "width", (double)(int)(gaugeWidth * rate));
            GotoFrame(Child("m_levelIcon", levelInfo), grade.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        RefreshPaidInfo();
        ResetPage(true);
    }

    /// <summary>RefreshPaidInfo (GMS 0x7a1120): the pass ticket's frame.</summary>
    public void RefreshPaidInfo() => GotoFrame(Child("m_paidPassInfo", rewardInfo), Survival.GoldPass ? "ticket_on" : "ticket_off");

    // ---- the reward pages ----

    IReadOnlyDictionary<int, MapleSurvivalTable.PassReward> RewardSet(bool paid) =>
        Table()?.PassRewards(paid, Survival.SeasonId) ?? new Dictionary<int, MapleSurvivalTable.PassReward>();

    /// <summary>The highest level either track gives (MaxRewardLevel).</summary>
    public int MaxRewardLevel()
    {
        int max = 0;
        foreach (var k in RewardSet(false).Keys) max = Math.Max(max, k);
        foreach (var k in RewardSet(true).Keys) max = Math.Max(max, k);
        return max;
    }

    /// <summary>RefreshComplete (GMS 0x7a1240): the "all received" marks of the free and the paid track.</summary>
    public void RefreshComplete()
    {
        int max = MaxRewardLevel();
        if (Child("m_freeRewardComplete", rewardInfo) is { } free) Host.SetVisible(free, max <= Survival.SilverClaimed);
        if (Child("m_paidRewardComplete", rewardInfo) is { } paid) Host.SetVisible(paid, max <= Survival.GoldClaimed);
    }

    /// <summary>The page ResetPage(true) starts on: the first unclaimed free level, with the pass the lower of the two tracks'.</summary>
    public static int FirstPage(int silverClaimed, int goldClaimed, bool goldPass) =>
        goldPass && goldClaimed < silverClaimed ? goldClaimed : silverClaimed;

    /// <summary>ResetPage (GMS 0x7a3310): reset puts the page at the first unclaimed level; then the page is held between level 1
    /// and the last page's first level, and the marks and rows follow.</summary>
    public void ResetPage(bool reset)
    {
        if (reset) page = FirstPage(Survival.SilverClaimed, Survival.GoldClaimed, Survival.GoldPass);
        int last = MaxRewardLevel() - Rows + 1;
        if (page > last) page = last;
        if (page < 1) page = 1;
        RefreshComplete();
        RefreshRewardPage();
    }

    public void OnPrevPage() { page -= Rows; ResetPage(false); }

    public void OnNextPage() { page += Rows; ResetPage(false); }

    /// <summary>RefreshRewardPage (GMS 0x7a2ea0): one row per level from the page; a level with no free and no paid reward hides its row.</summary>
    public void RefreshRewardPage()
    {
        if (rewardInfo == null) return;
        var free = RewardSet(false);
        var paid = RewardSet(true);
        for (int i = 0; i < Rows; i++)
        {
            if (rows[i] == null) continue;
            int level = page + i;
            free.TryGetValue(level, out var f);
            paid.TryGetValue(level, out var p);
            if (f == null && p == null) { Host.SetVisible(rows[i], false); continue; }
            Host.SetVisible(rows[i], true);
            SetText(Child("m_levelText", rows[i]), level.ToString(System.Globalization.CultureInfo.InvariantCulture));
            RefreshCell(i, 0, f?.Entries.ElementAtOrDefault(0), level, false, f?.Special == true);
            RefreshCell(i, 1, p?.Entries.ElementAtOrDefault(0), level, true, p?.Special == true);
            RefreshCell(i, 2, p?.Entries.ElementAtOrDefault(1), level, true, p?.Special == true);
        }
    }

    /// <summary>The cell state of a claim: received, needs the pass, needs the level, or ready (the overlay's frame).</summary>
    public static string CellFrame(int level, bool paidCell, int claimed, bool goldPass, int survivalLevel) =>
        level <= claimed ? "received" : paidCell && !goldPass ? "needPaidPass" : survivalLevel < level ? "needLevel" : "normal";

    /// <summary>RefreshCell (GMS 0x7a28d0): one reward cell (an item, a gender item or an additional effect) and its claim overlay.</summary>
    void RefreshCell(int row, int col, MapleSurvivalTable.PassEntry entry, int level, bool paidCell, bool special)
    {
        var cell = cells[row, col];
        if (cell == null) return;
        if (entry != null && string.IsNullOrEmpty(entry.Type)) entry = null;
        var slot = Child("m_slot", cell);
        if (entry == null)
        {
            GotoFrame(cell, "hide");
            if (slot != null) Host.SetVisible(slot, false);
            cellKind[row, col] = 0;
            return;
        }
        GotoFrame(cell, "show");
        if (slot != null) Host.SetVisible(slot, true);
        if (entry.Type == "additionalEffect")
        {
            int id = ParseInt(entry.Id), lv = ParseInt(entry.Value);
            cellKind[row, col] = 2; cellId[row, col] = id; cellArg[row, col] = lv;
            var data = Model?.Tables?.Additional.GetLevel((uint)id, (ushort)lv);
            if (slot != null) Host.Invoke(slot, "setSlotData", Host.Obj(("iconPath", data?.Icon ?? "")));
        }
        else
        {
            // "item" lists id / rank / count; "genderItem" lists "male,female" ids and takes the player's gender.
            string ids = entry.Id ?? "";
            int comma = ids.IndexOf(',');
            if (comma >= 0) ids = entry.Type == "genderItem" && Model?.Player?.Gender == 1 ? ids[(comma + 1)..] : ids[..comma];
            int id = ParseInt(ids), rank = ParseInt(entry.Value), count = Math.Max(ParseInt(entry.Count), 1);
            cellKind[row, col] = 1; cellId[row, col] = id; cellArg[row, col] = rank;
            if (slot != null) SetItem(slot, id, rank, count);
        }
        int claimed = paidCell ? Survival.GoldClaimed : Survival.SilverClaimed;
        string frame = CellFrame(level, paidCell, claimed, Survival.GoldPass, Survival.Level);
        var over = Child("m_slotOverLap", cell);
        GotoFrame(over, frame);
        if (frame == "normal" && Child("m_effect", over) is { } effect) Host.Invoke(effect, "play");
        if (Child("m_isSpecialItem", cell) is { } mark) Host.SetVisible(mark, special);
    }

    static int ParseInt(string s) => int.TryParse(s?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 0;

    void SetItem(object slot, int itemId, int rank, int count)
    {
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, itemId, rank, (uint)count, Model, Model.ItemSlotSources))
        {
            if (itemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(slot, "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>The slot's tooltip: set once for the cell, answering by what the cell shows when asked.</summary>
    void HookTooltip(object slot, int row, int col)
    {
        Host.Invoke(slot, "setTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("getTooltip", (_, _) => Host.ToAs(Tooltip(row, col)))));
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", slot);
    }

    AsTooltip Tooltip(int row, int col)
    {
        if (Model?.Tables == null) return null;
        int kind = cellKind[row, col], id = cellId[row, col], arg = cellArg[row, col];
        if (kind == 2) return BuffTooltip.Build(Model.Tables, Model.Tables.Additional.GetLevel((uint)id, (ushort)arg), EffectTooltipAlign, 0);
        if (kind != 1 || id == 0) return null;
        if (Item.Create(Model.Tables.Items, id, arg) is not { } item) return null;
        var host = Host;
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => host?.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : null;
    }

    /// <summary>Global vfunc_45 (@0x140695070), the movie's "m_passRewardInfo": the names of the effects the claimed levels give, one
    /// per line, in s_maple_survival_ui_reward_complete_tooltip; nothing without one.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: > 0 } || Rt.ToString(args[0]) != "m_passRewardInfo" || Table() is not { } t) return null;
        var names = t.PassEffects(Survival.SeasonId, Survival.SilverClaimed, Survival.GoldClaimed)
            .Select(e => Model?.Tables?.AdditionalDescription((uint)e.Id, (ushort)e.Level, "name") ?? "").ToList();
        string joined = string.Join("\r\n", names.Where(n => n.Length != 0));
        if (joined.Length == 0) return null;
        var tip = AsTooltip.Text(Fmt("s_maple_survival_ui_reward_complete_tooltip", joined));
        tip?.SetTooltipAlign(5);
        return tip;
    }

    // ---- the item slot of the global client: a firework that is used after a kill ----

    /// <summary>The binding of m_itemInfo.m_killUseItem.m_slot.</summary>
    public const string ItemSlotName = "UIMapleSurvivalPassDialog_Firework";
    /// <summary>The slot's ASSlot flags and its tooltip's align.</summary>
    const int ItemSlotFlags = 0x415, ItemTooltipAlign = 2;

    /// <summary>The slot shows the bag's item of the kept uid; an item that is gone empties it.</summary>
    public override object GetBinding(string name)
    {
        if (!IsDragSlot(name)) return base.GetBinding(name);
        if (Model is not { HasLocalPlayer: true } || Survival.PassItemUid == 0) return null;
        if (BagItem(Survival.PassItemUid) is not { } item) { Survival.PassItemUid = 0; return null; }
        var slot = new List<(string, object)>();
        if (!ItemSlot.Build(slot, item, true, ItemSlotFlags, Model, Model.ItemSlotSources)) return null;
        slot.Add(("useRightClick", true));
        return Host.Obj(slot.ToArray());
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!IsDragSlot(name)) return base.GetSlotTooltip(name);
        if (Model is not { HasLocalPlayer: true } || BagItem(Survival.PassItemUid) is not { } item) return new AsTooltip();
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (!tip.Fill(item)) return new AsTooltip();
        tip.Data.SetTooltipAlign(ItemTooltipAlign);
        return tip.Data;
    }

    /// <summary>NotifyDragSlot::SlotUse: button 0 pushes the slot again, button 1 empties it. Own choice: the emptied slot forgets its
    /// item at once, the original goes on using it until the bag changes.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!name.Equals("notifySlotUse", StringComparison.OrdinalIgnoreCase) || args.Length == 0 || !IsDragSlot(args[0] as string)) return false;
        if (args.Length > 1 && InventoryController.ArgInt(args[1]) == 1) Survival.PassItemUid = 0;
        RefreshPassItem();
        return true;
    }

    /// <summary>The bag changed: the slot is pushed again while the window is loaded.</summary>
    public void RefreshPassItem() { if (Loaded && Survival.Gms2()) Host.Push(ItemSlotName); }

    public bool IsDragSlot(string name) => name == ItemSlotName && Survival.Gms2();
    public void RefreshSlot(string name) { if (IsDragSlot(name)) RefreshPassItem(); }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>A bag slot dropped on the slot: a firework goes in, anything else is refused with a notice. The source is pushed again.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsDragSlot(name) && sourceOwner is IInvenSlotOwner bag && bag.InvenSlotUid(source) is long uid and not 0 && bag.FindItem(uid) is { } item)
        {
            if (SurvivalItemRule.IsFirework(item.Data)) { Survival.PassItemUid = uid; RefreshPassItem(); }
            else SystemNotice(CommonByKey("s_item_err_not_match_slot_item"), 1);
        }
        sourceOwner?.RefreshSlot(source);
    }

    protected override void LoadSettings(DialogSettings s) { if (Survival.Gms2()) s.Get("Items", "firework", ref Survival.PassItemUid); }
    protected override void SaveSettings(DialogSettings s) { if (Survival.Gms2()) s.Set("Items", "firework", Survival.PassItemUid); }

    // ---- claim and buy ----

    /// <summary>The levels one claim asks for (OnReceive, GMS 0x7a0150): up to a page of each track below the level reached; with the
    /// pass both tracks stop at the same level.</summary>
    public static (int Free, int Paid) ClaimCounts(int level, int silverClaimed, int goldClaimed, bool goldPass)
    {
        int free = Math.Clamp(level - silverClaimed, 0, Rows);
        int paid = Math.Clamp(level - goldClaimed, 0, Rows);
        if (!goldPass) return (free, 0);
        int to = Math.Min(silverClaimed + free, goldClaimed + paid);
        return (Math.Max(to - silverClaimed, 0), Math.Max(to - goldClaimed, 0));
    }

    /// <summary>OnReceive (GMS 0x7a0150): nothing to claim says so, else the claim goes (mode 0x23).</summary>
    public void OnReceive()
    {
        var (free, paid) = ClaimCounts(Survival.Level, Survival.SilverClaimed, Survival.GoldClaimed, Survival.GoldPass);
        if (free == 0 && paid == 0) { SystemNotice(CommonByKey("s_maple_survival_pass_gain_nothing"), 1); return; }
        Survival.ClaimRewards(free, paid);
    }

    /// <summary>OnBuyPaidPass (GMS 0x7a1460): nothing with the pass or without a season row; the bundle window while the bundle event
    /// runs; else the buy box naming the season's price.</summary>
    public void OnBuyPaidPass()
    {
        if (Survival.GoldPass) return;
        if (BuyPeriod() is not { } period) return;
        if (PassBundleActive()) { OpenBuyBundle?.Invoke(); return; }
        string text = Fmt("s_maple_survival_ui_buy_paid_pass", period.PassPrice);
        MessageBoxQueue.CreateWithCallback(text, 1, OnBuyBox);
    }

    bool OnBuyBox(int result, MessageBoxData box)
    {
        if (result == 0 && box.Timer.Button == 0) ConfirmBuy();
        return true;
    }

    MapleSurvivalTable.Period BuyPeriod() => Survival.Gms2()
        ? Table()?.OnSale(Now(), Survival.SeasonId) : Table()?.Periods.GetValueOrDefault(Survival.SeasonId);

    /// <summary>OnBuyBox (GMS 0x7a03d0): OK buys at the season's price, looked up again (the season may have changed). The global
    /// client checks the merets first and says when they do not reach.</summary>
    public void ConfirmBuy()
    {
        if (Survival.GoldPass || BuyPeriod() is not { } period) return;
        if (Survival.Gms2() && !HasMerets(period.PassPrice)) { SystemNotice(CommonByKey("s_err_lack_merat"), 1); return; }
        Survival.BuySeasonPass(period.PassPrice);
    }

    // ---- party ----

    /// <summary>The queue buttons and the mode text follow the party (a squad register answer, a member joining or leaving, a chief
    /// change): the refresh runs after each party message the book applied, on the window while it is open. The book is a parameter
    /// because the host only knows it once the party is watched; the result unhooks.</summary>
    public static Action FollowParty(PartyBook book, Func<MapleSurvivalPassDialogController> pass)
    {
        Action<PartyMessage> onParty = _ => { var p = pass(); p?.RefreshMode(); p?.RefreshState(); };
        book.Applied += onParty;
        return () => book.Applied -= onParty;
    }

    // ---- skins ----

    /// <summary>OnSkinPlus (GMS 0x7a1420): the skin window on the clicked slot.</summary>
    public void OnSkinPlus(int slot)
    {
        if (slot < 0 || slot > 2) return;
        OpenSkinWindow?.Invoke(slot);
    }

    /// <summary>RefreshSkins (GMS 0x7a27e0): each slot shows the equipped skin's icon while it has not expired (none when expired or
    /// unknown) and the slot's frame (tail, riding, gliding).</summary>
    public void RefreshSkins()
    {
        if (!Loaded || skinInfo == null) return;
        string[] frame = { "tail", "riding", "gliding" };
        string[] clip = { "m_tailSkin", "m_ridingSkin", "m_glidingSkin" };
        long now = new DateTimeOffset(Model.Now).ToUnixTimeSeconds();
        for (int i = 0; i < 3; i++)
        {
            var holder = Child(clip[i], skinInfo);
            if (holder == null) continue;
            string icon = SkinIcon(Survival.SkinSlots[i], now);
            if (skinSlots[i] != null) Host.Invoke(skinSlots[i], "setSlotData", Host.Obj(("iconPath", icon)));
            GotoFrame(holder, frame[i]);
        }
    }

    /// <summary>The equipped skin's icon of a slot: empty without an equipped, an expired or an unknown skin.</summary>
    string SkinIcon(MapleSurvivalManager.SkinSlot slot, long now)
    {
        if (slot.Equipped == 0) return "";
        foreach (var s in slot.Skins)
        {
            if (s.Id != slot.Equipped) continue;
            return s.Expiry >= now && Table() is { } t && t.Skins.TryGetValue(slot.Equipped, out var info) ? info.ImagePath ?? "" : "";
        }
        return "";
    }
}
