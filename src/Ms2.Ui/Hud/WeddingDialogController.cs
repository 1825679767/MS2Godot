using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingDialog (UI id 0x4f8c, ms2/client/ms2/uiweddingdialog.cpp, movie uiweddingdialog): the married couple's window. The
/// top shows the couple name, the anniversary, the day counter, the profile picture, the affinity gauge and (for the partner who
/// did not ask) the divorce button; the tabs (m_tab) are the three pages of uiweddingpage.cpp in name order: the couple messages
/// (PageMessage), the wedding missions (PageMission, the type 10 quests with their wedding exp and choice rewards) and the
/// wedding skills (PageSkill, weddingskill.xml by the affinity grade). The movie makes the page clip (m_currentPage) on a tab
/// change and calls onAddPage / onRemovePage with its name; the page's own callbacks and tooltips go to the open page.
/// </summary>
public sealed class WeddingDialogController : UiController
{
    public override string TypeName => "WeddingDialog";      // GetTypeName (@0x140fc73a0)
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddingdialog.cpp:91)
    public override string Movie => "uiweddingdialog";
    protected override bool TweenEnabled => true;   // UIWeddingDialog ctor: SetTweenEnabled(1) (uiweddingdialog.cpp:92)
    protected override string EntityMethod => "setAffinity";

    /// <summary>vfunc_48: the dialog's UI id.</summary>
    public const int UiId = 0x4f8c;
    /// <summary>WeddingManager::ShowError's mode the open check gives when the character is not married.</summary>
    public const int NotMarriedError = 0x32;
    /// <summary>The pages' names (vfunc_6), in the order of the page map (std::map by name) and so of the tabs.</summary>
    public const string PageMessage = "PageMessage", PageMission = "PageMission", PageSkill = "PageSkill";
    static readonly string[] Pages = { PageMessage, PageMission, PageSkill };

    /// <summary>WeddingManager::GetWeddingProxy: the proxy of the last proxy packet (null before one).</summary>
    public Func<WeddingProxyState> ProxyOf = () => null;
    /// <summary>WeddingTable (the tables' one when not set).</summary>
    public WeddingTable Wedding { get => wedding ?? Model?.Tables?.Wedding; set => wedding = value; }
    WeddingTable wedding;
    public QuestTable Quests;
    /// <summary>CQuestManager's records (FUN_1416d1060 walks the type 10 ones, vfunc_o10_3 one by id).</summary>
    public IQuestState State;
    /// <summary>DAT_143ab2828: the own character id.</summary>
    public long CharacterId;
    /// <summary>GetServerTime: unix seconds.</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>g_143ab2a90.FUN_140a5e2e0(item id): the bag holds an item of the id.</summary>
    public Func<int, bool> HasItem = _ => false;
    /// <summary>FUN_1410291d0(character id, key) (ugcimagepath.cpp:457): the picture path of a profile key (the no-profile image for
    /// an empty key or a file not downloaded yet). Null gives "".</summary>
    public Func<long, string, string> ProfilePath;

    /// <summary>SendWedding (@0x140fc7fd0) with 0: Wedding mode 7, the divorce request.</summary>
    public event Action SendDivorce;
    /// <summary>UIWeddingPageMessage::SendWedding (@0x140fe7c60): Wedding mode 0x22 with the new couple message.</summary>
    public event Action<string> SendMessage;
    /// <summary>UIWeddingPageSkill onReceive: Wedding mode 0x25 with the item skill's id.</summary>
    public event Action<int> SendSkillItem;
    /// <summary>UIWeddingPageMission::SendQuest (@0x140fe8e50): Quest mode 0x27 with the complete wedding quest.</summary>
    public event Action<int> SendQuestReward;
    /// <summary>FUN_1412752d0(key, type) (@0x1412752d0): the string by key, and with a text ShowSystemNotice(text, type, 1): the type is
    /// the UISystemText message type (<see cref="SystemTextController.Warning"/> 1, <see cref="SystemTextController.Info"/> 3, ...), the
    /// line also goes to the chat log. The page raises it with the text and 1 (uiweddingpage.cpp:305).</summary>
    public event Action<string, int> NoticeText;
    /// <summary>onInfo: CUIService::ToggleDialog(0x4f95), the affinity info window.</summary>
    public event Action ToggleAffinityInfo;
    /// <summary>onChangeProfie: CUgcManager::OpenWeddingProfileUpload.</summary>
    public event Action ProfileUpload;
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    object pageClip;                     // the open page's m_pScript
    /// <summary>m_spPage: the open page's name, null for none.</summary>
    public string Page { get; private set; }
    /// <summary>m_nTab: the tab the next open selects (0 at construction, 1 from the daily reset, the tab changes keep it).</summary>
    public int Tab { get; set; }

    public WeddingDialogController() { }

    /// <summary>The binder needs the model; it is made on first use.</summary>
    ItemSlotBinder Binder => binderField ??= new ItemSlotBinder(Model, "UIWeddingPageMission");
    ItemSlotBinder binderField;      // UIWeddingPageMission::m_binder

    /// <summary>vfunc_65 (@0x140fc73f0) / FUN_140fc81a0: the states 2-4 (married, and the two divorce request states).</summary>
    public static bool IsMarried(WeddingProxyState p) => p?.State is 2 or 3 or 4;

    /// <summary>vfunc_67 (@0x140fc7460) is UIDialog's; the page is dropped with the movie (the movie's clear calls onRemovePage).</summary>
    public override void Close()
    {
        ClosePage();
        base.Close();
    }

    /// <summary>Streamer mode switched: the couple's names again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) ShowCouple();
    }

    /// <summary>
    /// OnLoadComplete (@0x140fc7480): UIDialog's, the tabs (FUN_140fc8470), then with a local player setData: coupleName
    /// (s_wedding_dialog_couple_name of the own and the partner's name), anniversary (the marriage time N30), counter (the local
    /// days since it), profile, divorce (the states 3-4 for the partner who did not ask) and affinity (FUN_140fc86c0).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        RebuildTabs();
        ShowCouple();
    }

    void ShowCouple()
    {
        if (!Model.HasLocalPlayer) return;
        var p = ProxyOf();
        if (p == null) return;
        var partner = WeddingManagerState.Self(p, CharacterId);
        bool divorce = p.State is 3 or 4 && !WeddingManagerState.IsPartner(p, CharacterId);
        long now = Now();
        Host.Invoke("setData", Host.Obj(
            ("coupleName", Fmt("s_wedding_dialog_couple_name", ShownName(Pc.Name, true), ShownName(partner.Name, false))),
            ("anniversary", Fmt("s_wedding_dialog_anniversary", YearMonthDayHour(p.N30))),
            ("counter", Fmt("s_wedding_dialog_counter", WeddingTable.DayNumberDifference(p.N30, now))),
            ("profile", ProfileOf(p)),
            ("divorce", divorce),
            ("affinity", Host.Obj(Affinity(p, now).ToArray()))));
    }

    /// <summary>
    /// FUN_140fc86c0 (@0x140fc86c0): the exp's grade, the exp the grade starts at and the next grade's (the grade's own at the last
    /// grade); minExp 0, maxExp the range, current the exp past the grade start, exp s_wedding_dialog_wedding_exp(current, range)
    /// and grade s_wedding_dialog_wedding_grade(grade).
    /// </summary>
    public List<(string, object)> Affinity(WeddingProxyState p, long now)
    {
        long exp = WeddingManagerState.Exp(p, Wedding, now);
        int grade = Wedding?.Grade(exp) ?? 0;
        long min = Wedding?.ExpValue(grade) ?? 0, max = Wedding?.ExpValue(grade + 1) ?? 0;
        if (max == 0) max = min;
        long current = exp - min, range = max - min;
        return new List<(string, object)>
        {
            ("minExp", 0), ("maxExp", (double)range), ("current", (double)current),
            ("exp", Fmt("s_wedding_dialog_wedding_exp", current, range)),
            ("grade", Fmt("s_wedding_dialog_wedding_grade", grade)),
        };
    }

    /// <summary>WeddingManager's grade (the skill page's "ApplyHallTicket", @0x1408fc7f0): GetGrade of the proxy's exp.</summary>
    public int Grade() => Wedding?.Grade(WeddingManagerState.Exp(ProxyOf(), Wedding, Now())) ?? 0;

    /// <summary>
    /// FUN_140fc8470 (@0x140fc8470): m_tab emptied (ClearDataProvider), a row {page, label} per page in name order, the selected
    /// index m_nTab (the movie's INDEX_CHANGE makes the page and calls onChangeTab / onAddPage), then vfunc_24(true).
    /// </summary>
    void RebuildTabs()
    {
        if (Host?.Entity == null || Host.Child("m_tab") is not { } bar) return;
        var dp = Host.Get(bar, "dataProvider");
        if (!Rt.IsNullish(dp))
        {
            Host.Invoke(dp, "cleanUp");
            foreach (string page in Pages)
                Host.Invoke(dp, "push", Host.Obj(("page", page), ("label", PageLabel(page))));
        }
        Host.Set(bar, "selectedIndex", Tab);
        Host.Invoke(bar, "invalidate");
        Host.Invoke(bar, "validateNow");
    }

    /// <summary>vfunc_7 of each page: s_wedding_dialog_page_message / _mission / _skill.</summary>
    string PageLabel(string page) => page switch
    {
        PageMessage => Str("s_wedding_dialog_page_message"),
        PageMission => Str("s_wedding_dialog_page_mission"),
        _ => Str("s_wedding_dialog_page_skill"),
    };

    /// <summary>
    /// vfunc_28 (@0x140fc78e0): onAddPage opens the named page, onRemovePage closes the open one, onChangeProfie asks for the
    /// upload, onDivorce asks to divorce, onInfo toggles the affinity info, onChangeTab keeps the tab; then the open page's own
    /// callbacks.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onAddPage", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 } && Array.IndexOf(Pages, Rt.ToString(args[0])) is int i and >= 0)
            {
                Page = Pages[i];
                OpenPage();
            }
        }
        else if (name.Equals("onRemovePage", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 } && Array.IndexOf(Pages, Rt.ToString(args[0])) >= 0) ClosePage();      // the open page, whichever is named
        }
        else if (name.Equals("onChangeProfie", StringComparison.OrdinalIgnoreCase)) { ProfileUpload?.Invoke(); return true; }
        else if (name.Equals("onDivorce", StringComparison.OrdinalIgnoreCase)) { OnDivorce(); return true; }
        else if (name.Equals("onInfo", StringComparison.OrdinalIgnoreCase)) { ToggleAffinityInfo?.Invoke(); return true; }
        else if (name.Equals("onChangeTab", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) Tab = Rt.ToInt32(args[0]);
        }
        return Page != null && PageCallback(name, args);
    }

    /// <summary>vfunc_49 (@0x140fc7e10): the open page's tooltip.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args) => Page switch
    {
        PageSkill => SkillTooltip(args),
        PageMission => MissionTooltip(args),
        _ => null,
    };

    /// <summary>SetProfile (@0x140fc7e80, uiweddingdialog.cpp:260): setProfile(path), used by CUgcViewerWeddingProfile::vfunc_3 to preview.</summary>
    public void SetProfile(string path)
    {
        if (Host?.Entity == null) return;
        Host.Invoke("setProfile", new object[] { path ?? "" });
    }

    /// <summary>SetOwnProfile (@0x140fc7f30), the profile packet's answer: setProfile with the own profile path.</summary>
    public void SetOwnProfile()
    {
        if (Host?.Entity == null) return;
        Host.Invoke("setProfile", new object[] { ProfileOf(ProxyOf()) });
    }

    /// <summary>GetProfilePath (@0x140fc88d0): the bride's key (MessageA1) for the bride, else the groom's (MessageA0), as a path.</summary>
    string ProfileOf(WeddingProxyState p)
    {
        if (p == null) return ProfilePath?.Invoke(CharacterId, "") ?? "";
        string key = WeddingManagerState.IsGroom(p, CharacterId) ? p.MessageA0 : p.MessageA1;
        return ProfilePath?.Invoke(CharacterId, key ?? "") ?? "";
    }

    /// <summary>
    /// OnDivorce (@0x140fc8240): nothing for the partner who asked; else the yes/no box s_wedding_divorce_confirm(partner). Its
    /// SendWedding (@0x140fc7fd0): button 0 sends Wedding mode 7, any other shows s_wedding_divorce_warn(the divorce time, partner).
    /// </summary>
    public void OnDivorce()
    {
        var p = ProxyOf();
        if (p == null || WeddingManagerState.IsPartner(p, CharacterId)) return;
        string partner = ShownName(WeddingManagerState.Self(p, CharacterId).Name);
        ShowBox(MessageBoxQueue.CreateWithCallback(Fmt("s_wedding_divorce_confirm", partner), 1, (button, _) =>
        {
            if (button != 0)
            {
                var now = ProxyOf();
                string date = YearMonthDayHour(WeddingManagerState.DivorceTime(now, Model.Tables?.WeddingCoolingOffDay ?? 7));
                ShowBox(MessageBoxQueue.CreateWithCallback(Fmt("s_wedding_divorce_warn", date, ShownName(WeddingManagerState.Self(now, CharacterId).Name)), 0, (_, _) => true));
            }
            else SendDivorce?.Invoke();
            return true;
        }));
    }

    /// <summary>The daily reset handler (FUN_140fc81a0, packet 0x10b) after its checks: the mission tab is the next one selected.</summary>
    public void SelectMissionTab() => Tab = 1;

    /// <summary>vfunc_o178_12 (@0x140fe8e20), the quest listener's wedding (type 10) quest event: the open mission page lists the
    /// quests again.</summary>
    public void OnQuestUpdated(int id)
    {
        if (Page == PageMission && pageClip != null && Quests?.Quest(id) is { Type: 10 }) UpdateQuestList();
    }

    // ---- the pages ----

    /// <summary>
    /// UIWeddingPage::vfunc_1 (@0x140fe7440): the dialog's m_currentPage clip is the page script (no clip, no page); then the page's
    /// own open: the messages, the skill list, or the quest listener and the mission list.
    /// </summary>
    void OpenPage()
    {
        pageClip = Host?.Entity == null ? null : Host.Get(Host.Entity, "m_currentPage");
        if (Rt.IsNullish(pageClip)) { pageClip = null; return; }
        switch (Page)
        {
            case PageMessage: OpenMessagePage(); break;
            case PageSkill: UpdateSkillList(); break;
            case PageMission: UpdateQuestList(); break;
        }
    }

    /// <summary>vfunc_2 of the open page and m_spPage = 0: the script dropped; the mission page clears its bound slots.</summary>
    void ClosePage()
    {
        if (Page == PageMission) binderField?.Clear();
        pageClip = null;
        Page = null;
    }

    bool PageCallback(string name, object[] args)
    {
        switch (Page)
        {
            case PageMessage when name.Equals("onChangeMessage", StringComparison.OrdinalIgnoreCase):
                if (args is { Length: > 0 }) AskMessage(Rt.ToString(args[0]));
                return true;
            case PageSkill when name.Equals("onReceive", StringComparison.OrdinalIgnoreCase):
                if (args is { Length: > 0 }) ReceiveSkillItem(Rt.ToInt32(args[0]));
                return true;
            case PageMission when name.Equals("onReceiveItem", StringComparison.OrdinalIgnoreCase):
                if (args is { Length: > 0 }) SendQuest((int)Rt.ToUint32(args[0]));
                return true;
        }
        return false;
    }

    /// <summary>UIWeddingPageMessage::vfunc_1 (@0x140fe76d0): m_myMessage the own message (MessageW0 the groom's), m_partnerMessage
    /// the other one.</summary>
    void OpenMessagePage()
    {
        var p = ProxyOf();
        bool groom = WeddingManagerState.IsGroom(p, CharacterId);
        if (Host.Child("m_myMessage", pageClip) is { } mine) Host.Set(mine, "text", Message(p, groom));
        if (Host.Child("m_partnerMessage", pageClip) is { } other) Host.Set(other, "text", Message(p, !groom));
    }

    /// <summary>WeddingProxy::GetMessageW(groom).</summary>
    public static string Message(WeddingProxyState p, bool groom) => p == null ? "" : (groom ? p.MessageW0 : p.MessageW1) ?? "";

    /// <summary>UIWeddingPageMessage vfunc_3 (@0x140fe79c0): a type 1 box s_wedding_dialog_couple_message_confirm holding the text;
    /// button 0 sends it (Wedding 0x22).</summary>
    void AskMessage(string text)
    {
        var box = MessageBoxQueue.CreateWithCallback(Str("s_wedding_dialog_couple_message_confirm"), 1, (button, d) =>
        {
            if (button == 0) SendMessage?.Invoke(d.Args.Count > 0 ? d.Args[0] : "");
            return true;
        });
        box.AddStringArg(text ?? "");
        ShowBox(box);
    }

    /// <summary>
    /// UIWeddingPageSkill::vfunc_1 (@0x140fe7d70): m_list emptied, a row per skill in id order {id, type, level =
    /// s_wedding_dialog_wedding_grade(the required grade), activate = the grade reaches it}; a passive skill gives its effect's name,
    /// its value and the level's icon (no row without the effect level), an item skill the item's name and icon with status 0.
    /// </summary>
    void UpdateSkillList()
    {
        if (Host.Child("m_list", pageClip) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        foreach (var row in SkillRows(Grade()))
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(row.ToArray()));
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>The skill page's rows at a grade (see <see cref="UpdateSkillList"/>).</summary>
    public IEnumerable<List<(string, object)>> SkillRows(int grade)
    {
        if (Wedding == null) yield break;
        var t = Model.Tables;
        foreach (var s in Wedding.Skills)
        {
            var row = new List<(string, object)>
            {
                ("id", s.Id), ("type", s.Type),
                ("level", Fmt("s_wedding_dialog_wedding_grade", s.RequireGrade)),
                ("activate", grade >= s.RequireGrade),
            };
            if (s.Type == 0)
            {
                ushort level = Math.Max(s.Level(grade), (ushort)1);
                if (t?.Additional.GetLevel((uint)s.EffectId, level) is not { } effect) continue;
                row.Add(("name", t.AdditionalDescription((uint)s.EffectId, level, "name") ?? ""));
                row.Add(("status", (double)s.Value(grade)));
                row.Add(("imgPath", effect.Icon ?? ""));
            }
            else if (s.Type == 1)
            {
                row.Add(("name", t?.ItemName(s.ItemId) ?? ""));
                row.Add(("status", 0));
                row.Add(("imgPath", t?.Items.Get(s.ItemId)?.IconPath ?? ""));
            }
            yield return row;
        }
    }

    /// <summary>UIWeddingPageSkill onReceive (@0x140fe84b0): an item skill only; an item already in the bag gives the notice
    /// s_wedding_dialog_page_skill_exist, else Wedding 0x25 with the id.</summary>
    void ReceiveSkillItem(int id)
    {
        if (Wedding?.FindSkill(id) is not { Type: 1 } s) return;
        if (HasItem(s.ItemId))
        {
            NoticeText?.Invoke(Str("s_wedding_dialog_page_skill_exist"), 1);
            return;
        }
        SendSkillItem?.Invoke(id);
    }

    /// <summary>UIWeddingPageSkill::vfunc_5 (@0x140fe8720): a passive skill's effect level as the buff tooltip (6, 0), an item
    /// skill's item tooltip (the item and its rank).</summary>
    IDictionary<string, object> SkillTooltip(object[] args)
    {
        if (args is not { Length: > 0 } || Wedding?.FindSkill(Rt.ToInt32(args[0])) is not { } s) return null;
        if (s.Type == 0)
        {
            ushort level = Math.Max(s.Level(Grade()), (ushort)1);
            return Model.Tables.Additional.GetLevel((uint)s.EffectId, level) is { } effect ? BuffTooltip.Build(Model.Tables, effect, 6, 0) : null;
        }
        return s.Type == 1 ? ItemTooltip.ById(Model, 0, s.ItemId, s.ItemRank) : null;
    }

    /// <summary>
    /// UIWeddingPageMission::UpdateQuestList (@0x140fe8fb0): m_list emptied and the slots cleared, then a row per type 10 quest
    /// record (in id order; the client walks a hash map): id, desc (the quest summary), satisfied, completed, exp (the wedding
    /// exp) and the first two choice rewards bound (binding, binding2).
    /// </summary>
    void UpdateQuestList()
    {
        if (Host.Child("m_list", pageClip) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        Binder.Clear();
        foreach (var (rec, q) in WeddingQuests(Quests, State))
        {
            var row = new List<(string, object)>
            {
                ("id", (uint)rec.Id),
                ("desc", Quests.QuestSummary(rec.Id, 0, State) ?? ""),
                ("satisfied", rec.Complete ? 1 : 0),
                ("completed", rec.IsRewarded ? 1 : 0),
                ("exp", (double)q.Complete.WeddingExp),
            };
            var rewards = q.Complete.ChoiceRewards;
            // BindNewItem(m_itemId, m_count, m_job): the decomp's names are off by one, the arguments are the rank and the count
            if (rewards.Count > 0) row.Add(("binding", Binder.BindNewItem(rewards[0].ItemId, rewards[0].Rank, rewards[0].Count)));
            if (rewards.Count > 1) row.Add(("binding2", Binder.BindNewItem(rewards[1].ItemId, rewards[1].Rank, rewards[1].Count)));
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(row.ToArray()));
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FUN_1416d1060: the records of the type 10 (wedding) quests with their data, in id order.</summary>
    public static IEnumerable<(Ms2.Quest.QuestRecord Record, QuestData Data)> WeddingQuests(QuestTable table, IQuestState state)
    {
        if (table == null || state == null) yield break;
        foreach (var rec in state.Records.OrderBy(r => r.Id))
            if (table.Quest(rec.Id) is { Type: 10 } q) yield return (rec, q);
    }

    /// <summary>SendQuest (@0x140fe8e50): a quest with a complete record and data sends Quest 0x27.</summary>
    void SendQuest(int id)
    {
        if (State?.Get(id) is not { Complete: true } || Quests?.Quest(id) == null) return;
        SendQuestReward?.Invoke(id);
    }

    /// <summary>UIWeddingPageMission::vfunc_5 (@0x140fe8c40): with a local player, the name and the quest; "exp" gives
    /// s_wedding_dialog_page_wedding_exp_tooltip(the grouped wedding exp) as the text tooltip with align 1.</summary>
    IDictionary<string, object> MissionTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: > 1 }) return null;
        string name = Rt.ToString(args[0]);
        int id = (int)Rt.ToUint32(args[1]);
        if (Quests?.Quest(id) is not { } q || name != "exp") return null;
        var tip = new AsTooltip();
        string exp = NumberText.Group(q.Complete.WeddingExp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!tip.ApplyTextTooltip(Fmt("s_wedding_dialog_page_wedding_exp_tooltip", exp))) return null;
        tip.SetTooltipAlign(1);
        return tip;
    }

    // ---- text ----

    string Str(string key) => Model.Tables?.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(Str(key), a);

    /// <summary>FormatYearMonthDayHour (@0x140b8e850): s_common_year_month_day_hour of the local time.</summary>
    string YearMonthDayHour(long time)
    {
        var t = MsTime.LocalTm(time);
        return Fmt("s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
    }
}
