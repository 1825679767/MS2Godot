using System.Globalization;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The pages of the guild window for fingers: what each one lists, and what stands beside its list.</summary>
public sealed partial class PhoneGuildWindow
{
    /// <summary>The sign of the days with more experience; only the Korean data has it.</summary>
    public const string BonusSign = Movie + "guild_info_page/m_guildExpEventImage";
    const string SortMenu = "sort", CrownSign = Movie + "guild_member_renderer/m_masterIcon", CupWord = "icon_championship", CupIcon = Movie + CupWord, VsKey = "vs game";
    const uint Short = 0xff7a6b;
    const double EventShape = 148 / 110.0, HeadlineShape = 524 / 116.0;

    static string Plain(string text) => PhoneMarkup.Text(text);
    static string Joined(params string[] parts) => string.Join("  \u00b7  ", parts.Where(static p => !string.IsNullOrWhiteSpace(p)));
    GuildGradeRow GradeOf(GuildMemberRow m) => Guild.GradeOf(m.Grade);

    // ---- the list

    void BuildList()
    {
        list.List.Clear();
        list.List.Content = 0;
        list.List.View = list.List.Bar = default;
        var c = ContentOf(list);
        var inner = GuildWindowState.InnerTabs(Guild.Page);
        int top = ContentTop;
        if (inner.Count > 0)
        {
            var cells = new PhoneKit.Cell[inner.Count];
            for (int i = 0; i < cells.Length; i++) { int n = i; cells[i] = new PhoneKit.Cell("inner " + i, T(inner[i]), () => PickInner(n)); }
            Kit.TabRow(list.Parts, "inner", new PhoneRect(c.X, top, c.W, M.Button), cells, Guild.Inner, M.Big);
            top += M.Button + M.Gap;
        }
        int whole = FootTop + M.Foot;
        switch (Guild.Page)
        {
            case GuildPage.Join: ListGuilds(top); break;
            case GuildPage.Create: ListPoints(top, whole); break;
            case GuildPage.Info: ListNotice(top); break;
            case GuildPage.Member: ListMembers(top); break;
            case GuildPage.Manage: ListManaged(top); break;
            case GuildPage.Accept: ListRequests(top); break;
            case GuildPage.Skill or GuildPage.MemberSkill: ListSkills(top); break;
            case GuildPage.Event: ListEvents(top, whole); break;
            case GuildPage.House when Guild.Inner == 0: ListHouse(new PhoneRect(c.X, top, c.W, whole - top)); break;
            case GuildPage.House: ListNpcs(top, whole); break;
            case GuildPage.Storage when Guild.Inner == 0: ListStorage(new PhoneRect(c.X, top, c.W, whole - top)); break;
            case GuildPage.Storage: { var r = Read(list, top, whole); r.Say(Guild.TextOf("m_history")); r.End(); break; }
            case GuildPage.Raid when Guild.Inner == 0: ListRaid(top, whole); break;
            case GuildPage.Raid: ListRaids(top, whole); break;
            case GuildPage.Championship: ListCup(top, whole); break;
            case GuildPage.History when Guild.Inner == 0: ListMatches(top); break;
            case GuildPage.History: ListSeasons(top); break;
        }
    }

    void PickInner(int tab)
    {
        if (tab == Guild.Inner) return;
        PageIsOther();
        Guild.PickInner(tab);
    }

    void BuildDetail()
    {
        detail.List.Clear();
        detail.List.Content = 0;
        detail.List.View = detail.List.Bar = default;
        switch (Guild.Page)
        {
            case GuildPage.Join: ShowGuild(); break;
            case GuildPage.Create: ShowCreate(); break;
            case GuildPage.Info: ShowOwnGuild(); break;
            case GuildPage.Member: ShowMember(); break;
            case GuildPage.Manage: ShowManaged(); break;
            case GuildPage.Accept: ShowRequest(); break;
            case GuildPage.Skill or GuildPage.MemberSkill: ShowSkill(); break;
            case GuildPage.Event: ShowEvent(); break;
            case GuildPage.House when Guild.Inner == 0: ShowHouse(); break;
            case GuildPage.House: ShowNpc(); break;
            case GuildPage.Storage: ShowItem(); break;
            case GuildPage.Raid: ShowRaid(); break;
            case GuildPage.Championship: ShowCup(); break;
            case GuildPage.History when Guild.Inner == 0: ShowMatch(); break;
            case GuildPage.History: ShowSeason(); break;
        }
    }

    /// <summary>What is read beside the list, between the head and the buttons.</summary>
    Reading Beside(int top, int bottom) => Read(detail, top, bottom);

    // ---- outside a guild

    static string KeyOf(GuildSearchRow r) => r.GuildId;

    void ListGuilds(int top)
    {
        var rows = Guild.JoinRows;
        int at = At(rows, KeyOf, false);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("guild " + i, box, i == at, () => Pick(key), r.Guild, Joined(Said("$s_common_level", r.Level), r.Master, Plain(r.Capacity)), amount: Number(r.Trophy), sign: TrophySign, key: key);
        });
        var foot = FootOf(list);
        if (Guild.Inner == 0)
        {
            Kit.ButtonRow(list.Parts, "foot", foot with { W = foot.W - TurnWidth - M.Gap }, new PhoneKit.Cell[]
            {
                new("search", T("$s_guild_search_search"), Guild.PickSearch), new("by name", T("$s_guild_search_serach_by_name"), Guild.PickSearchByName),
            }, M.Big);
            Turns(foot, Guild.SearchPageNumber);
        }
        else FootText("most", T("$s_guild_search_request_max_desc"), foot.X + M.Gap, foot.W - 2 * M.Gap, Soft);
    }

    void Turns(PhoneRect foot, int number) =>
        BuildTurn(list, foot, number, Guild.CanTurn(false), Guild.CanTurn(true), Guild.PickTurn, T("$s_ms2godot_mail_first_page"), T("$s_ms2godot_mail_last_page"));

    /// <summary>A row by its key: the list may have changed while a finger was down.</summary>
    static int RowOf<R>(IReadOnlyList<R> rows, Func<R, string> key, string wanted)
    {
        for (int i = 0; i < rows.Count; i++) if (key(rows[i]) == wanted) return i;
        return -1;
    }

    void ShowGuild()
    {
        var rows = Guild.JoinRows;
        int at = At(rows, KeyOf, false);
        if (at < 0) { ChooseFirst(rows.Count); return; }
        var r = rows[at];
        string key = KeyOf(r);
        int top = Head(r.Guild, Said("$s_common_level", r.Level), null, key: key);
        int bottom = Buttons(key,
            [new("master menu", More, Menu((x, y) => Guild.PickMasterMenu(RowOf(Guild.JoinRows, KeyOf, key), x, y)))],
            [new("join", T(r.Asked ? "$s_guild_search_request_cancel_join" : "$s_guild_search_request_join_guild"), () => Guild.PickJoin(RowOf(Guild.JoinRows, KeyOf, key)), Wait,
                Look: r.Asked ? PhoneLook.Grey : PhoneLook.Yellow, Key: key + r.State)]);
        var t = Beside(top, bottom);
        t.Pair(T("$s_guild_info_guild_master"), r.Master);
        t.Pair(T("$s_guild_info_guild_member_count"), Plain(r.Capacity));
        t.Pair(T("$s_guild_member_sort_trophy"), Number(r.Trophy), TrophySign);
        t.End();
    }

    void ListPoints(int top, int bottom)
    {
        var t = Read(list, top, bottom);
        for (char n = '1'; n <= '4'; n++) t.Say(T("$s_guild_join_create_detail_0" + n), big: M.Text(48));
        t.End();
    }

    void ShowCreate()
    {
        int bottom = LastRow(null, [new("create", T("$s_guild_join_button_create_nrew_guild"), Guild.PickCreate, Wait, Look: PhoneLook.Yellow)]);
        var t = Beside(ContentTop + M.Gap, bottom);
        t.Say(T("$s_guild_join_doyowant_create"), Gold, big: M.Text(52));
        t.End();
    }

    // ---- the guild

    void ListNotice(int top)
    {
        var c = ContentOf(list);
        int head = M.S(80);
        list.Parts.Add(Kit.Text("notice title", T("$s_guild_info_guild_notify"), M.Big, Gold, c.X + M.Gap, top + head / 2, width: c.W - 2 * M.Gap));
        list.Parts.Add(Kit.Divider(c.X, top + head, c.W));
        var cells = new List<PhoneKit.Cell>
        {
            new("notice", T("$s_guild_info_button_change_master"), Guild.PickNotice, Why(Guild.CanChangeNotice)),
            new("mark", T("$s_guild_info_button_change_mark"), Guild.PickMark, Why(Guild.CanChangeMark, false)),
            new("focus", T("$s_guild_info_button_change_propensity"), Guild.PickPropensity),
        };
        if (Guild.SellsRoom) cells.Add(new("capacity", T("$s_guild_info_button_extend_capacity"), Guild.PickCapacity, Why(Guild.IsMaster)));
        // four long labels stand in two rows
        var foot = FootOf(list);
        bool one = Kit.RowHolds(cells, foot.W);
        int above = one ? foot.Y : foot.Y - M.Foot - M.Gap;
        var t = Read(list, top + head + M.S(3) + M.Gap, above - M.Gap);
        // a player wrote it: what looks like a tag in it is text
        t.Say(Guild.TextOf("m_guildNotifyText"), plain: true, big: M.Text(46));
        t.End();
        if (!one) Kit.ButtonRow(list.Parts, "foot above", foot with { Y = above }, cells.GetRange(0, cells.Count / 2), M.Big);
        Kit.ButtonRow(list.Parts, "foot", foot, one ? cells : cells.GetRange(cells.Count / 2, cells.Count - cells.Count / 2), M.Big);
    }

    void ShowOwnGuild()
    {
        string level = Guild.Level > 0 ? Said(Guild.MaxLevel ? "$s_guild_info_max_level" : "$s_common_level", Guild.Level) : "";
        int top = Head(Guild.TextOf("m_guildNameText"), Plain(level), Guild.TextOf("m_guildMarkImage"));
        int bottom = LastRow(null,
            [new("rank", T("$s_guild_info_button_guild_rank"), Guild.PickRank),
             new("leave", T(Guild.IsMaster ? "$s_guild_info_button_break_guild" : "$s_guild_info_button_leave_guild"), Guild.PickLeave, Wait)]);
        var t = Beside(top, bottom);
        t.Gauge(Guild.LevelRate, null);
        if (Guild.ExpEvent) t.Picture(BonusSign, M.S(64));
        t.Pair(T("$s_guild_info_guild_master"), Guild.MasterName);
        t.Pair("", Plain(Guild.MasterInfo), color: Soft);
        t.Pair(T("$s_guild_info_guild_member_count"), Plain(Guild.TextOf("m_guildMemberCountText")));
        t.Pair(T("$s_guild_info_fund_name"), Guild.TextOf("m_guildCommonPurseText"), MoneySign + "guildFund");
        t.Pair(T("$s_guild_info_guild_create_time"), Guild.TextOf("m_createdDayText"));
        t.Rule();
        t.Say(T("$s_guild_info_guild_trophy_count"), Gold);
        foreach (var total in Totals) t.Pair(T(GuildWindowState.SortLabels[(int)total.Name]), Guild.TextOf(total.Text), TotalSign(total));
        t.Rule();
        t.Say(Explain(["m_guildLevelGauge"]));
        t.Say(Explain(["m_expInfo"]));
        t.Say(Explain(["m_goldInfo"]));
        t.End();
    }

    // ---- the members

    static string NameOf(GuildMemberRow m) => m.Name;

    void ListMembers(int top)
    {
        var rows = Guild.Members;
        int at = At(rows, NameOf, false), sort = Guild.Sort;
        Cards(rows.Count, top, (i, box) =>
        {
            var m = rows[i];
            string amount = sort >= (int)GuildSort.Contribution && GuildWindowState.SortNumber(m, (GuildSort)sort) is { } n ? Number(n) : null;
            Card("member " + i, box, i == at, () => Pick(m.Name), m.Name, Joined(Plain(m.Info), Plain(m.Location)), m.Photo, gray: m.Offline, amount: amount,
                sign: amount == null ? null : SortSign(sort), key: m.Name, crown: m.Master);
        });
        var foot = FootOf(list);
        int half = foot.W / 2;
        list.Parts.Add(Kit.Button("sort", foot with { X = foot.Right - half, W = half }, T(GuildWindowState.SortLabels[sort]), ShowSorts, size: M.Big, icon: PhoneKit.Next, iconHeight: M.S(40), row: "foot"));
        FootText("count", Plain(Said("$s_guild_member_guild_count", Guild.Online, Guild.MemberTotal)), foot.X + M.Gap, foot.W - half - 3 * M.Gap);
    }

    void ShowSorts()
    {
        var cells = new PhoneKit.Cell[Guild.SortCount];
        for (int i = 0; i < cells.Length; i++)
        {
            int n = i;
            cells[i] = new("sort " + i, T(GuildWindowState.SortLabels[i]), () => { Guild.SetSort(n); list.List.Scroll.Jump(0); }, Look: i == Guild.Sort ? PhoneLook.Yellow : PhoneLook.Grey);
        }
        var foot = FootOf(list);
        ShowMenu(SortMenu, list, cells, foot.W / 2);
    }

    void ShowMember()
    {
        var rows = Guild.Members;
        int at = At(rows, NameOf, false);
        if (at < 0) { ChooseFirst(rows.Count); return; }
        var m = rows[at];
        string name = m.Name;
        int top = Head(name, Plain(m.Info), m.Photo, key: name, gray: m.Offline);
        var menu = new PhoneKit.Cell("menu", More, Menu((x, y) => Guild.PickMemberMenu(name, x, y)), Look: PhoneLook.Yellow);
        int bottom = LastRow(name, m.Me ? [new("memo", Own("memo"), Guild.PickMemo), menu] : [menu]);
        var t = Beside(top, bottom);
        Facts(ref t, m);
        if (m.Location.Length > 0) t.Say(Plain(m.Location), Soft);
        if (m.Memo.Length > 0 && Explain(["member_memo", name]) is { Length: > 0 } memo) { t.Rule(); t.Say(memo, plain: true); }
        t.End();
    }

    void Facts(ref Reading t, GuildMemberRow m)
    {
        t.Pair(T("$s_guild_member_sort_grade"), GradeOf(m)?.Name, m.Master ? CrownSign : null);
        for (var s = GuildSort.Contribution; (int)s < Guild.SortCount; s++)
            if (GuildWindowState.SortNumber(m, s) is { } n) t.Pair(T(GuildWindowState.SortLabels[(int)s]), Number(n), SortSign((int)s));
    }

    void ListManaged(int top)
    {
        var rows = Guild.Managed;
        var chosen = Guild.Chosen;
        Cards(rows.Count, top, (i, box) =>
        {
            var m = rows[i];
            Card("member " + i, box, m == chosen, () => { detail.List.Scroll.Jump(0); Guild.PickMember(m.Name); }, m.Name, Joined(GradeOf(m)?.Name, Plain(m.Info)), m.Photo, gray: m.Offline,
                amount: Number(m.Contribution), sign: SortSign((int)GuildSort.Contribution), key: m.Name, crown: m.Master);
        });
        var foot = FootOf(list);
        int half = foot.W / 2;
        list.Parts.Add(Kit.Button("grades", foot with { X = foot.Right - half, W = half }, T("$s_guild_manage_button_grade_auth"), Guild.PickGrades, size: M.Big, row: "foot"));
        FootNumber("count", T("$s_guild_manage_member"), Said("$s_guild_manage_guild_count", Guild.MemberTotal), foot.X + M.Gap, foot.W - half - 3 * M.Gap);
    }

    void ShowManaged()
    {
        if (Guild.Chosen is not { } m) return;
        // the answers of these go to the member that is chosen: a finger on one of them means the member it was put on
        string name = m.Name;
        int top = Head(name, Plain(m.Info), m.Photo, key: name, gray: m.Offline);
        int bottom = Buttons(name,
            [new("grade", T("$s_guild_manage_change_grade"), Guild.PickMemberGrade, Wait)],
            [new("master", T("$s_guild_manage_button"), Guild.PickChangeMaster, Wait), new("expel", T("$s_guild_manage_expel_member"), Guild.PickExpel, Wait)]);
        var t = Beside(top, bottom);
        Facts(ref t, m);
        t.End();
    }

    static string KeyOf(GuildAcceptRow r) => r.RequestId;

    void ListRequests(int top)
    {
        var rows = Guild.Requests;
        int at = At(rows, KeyOf, false);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("request " + i, box, i == at, () => Pick(key), r.Name, Plain(r.Info), r.Photo, amount: Number(r.Trophy), sign: TrophySign, key: key);
        });
        var foot = FootOf(list);
        int tick = M.S(520);
        Kit.ButtonRow(list.Parts, "listed", foot with { W = tick }, [Tick("listed", T("$s_guild_search_register_search_check"), Guild.Listed, Guild.PickListed, Wait)], M.Big, M.S(56));
        FootNumber("count", T("$s_guild_search_accept_member_count"), Plain(Guild.TextOf("m_memberCountText")), foot.X + tick + 2 * M.Gap, foot.W - tick - TurnWidth - 4 * M.Gap);
        Turns(foot, Guild.AcceptPageNumber);
    }

    void ShowRequest()
    {
        var rows = Guild.Requests;
        int at = At(rows, KeyOf, false);
        if (at < 0) { ChooseFirst(rows.Count); return; }
        var r = rows[at];
        string key = KeyOf(r);
        int Row() => RowOf(Guild.Requests, KeyOf, key);
        int top = Head(r.Name, Plain(r.Info), r.Photo, key: key);
        int bottom = Buttons(key,
            [new("menu", More, Menu((x, y) => Guild.PickRequestMenu(Row(), x, y)))],
            [new("reject", T("$s_guild_search_reject_request_join"), () => Guild.PickAnswer(Row(), false), Wait),
             new("accept", T("$s_guild_search_accept_request_join"), () => Guild.PickAnswer(Row(), true), Wait, Look: PhoneLook.Yellow)]);
        var t = Beside(top, bottom);
        t.Pair(T("$s_guild_member_sort_trophy"), Number(r.Trophy), TrophySign);
        t.End();
    }

    // ---- the skills

    static string KeyOf(GuildSkillRow r) => Id(r.Id);
    string MoneyOf(GuildSkillRow r) => MoneySign + (Guild.Page == GuildPage.MemberSkill ? "meso" : r.Type == 2 ? "guildEventFund" : "guildFund");
    static string Sale(GuildSkillRow r) => r.Sale > 0 ? "-" + Id(r.Sale) + "%" : "";

    void ListSkills(int top)
    {
        var skills = Guild.Skills(Guild.Page);
        var rows = skills.Rows;
        int at = At(rows, KeyOf, true);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("skill " + i, box, i == at, () => Pick(key), r.Name, Joined(Sale(r), Plain(r.Info), r.State == 3 ? r.StateText : ""), r.Icon, gray: r.State == 1, amount: r.Price, sign: MoneyOf(r), key: key,
                amountColor: r.Enough ? White : Short);
        });
        // what there is to pay with at the right end, the pictures of what runs at the left one
        var foot = FootOf(list);
        bool member = Guild.Page == GuildPage.MemberSkill;
        int end = foot.Right - M.Gap, middle = foot.Y + foot.H / 2, size = M.S(48);
        var fund = new PhonePart { Name = "funds", Kind = PhoneKind.Field, Look = PhoneLook.None, Box = foot };
        foreach (var (child, money) in member ? new[] { ("m_guildFund", "meso") } : [("m_guildFund", "guildFund"), ("m_guildEventFund", "guildEventFund")])
        {
            string amount = Guild.TextOf(child);
            if (amount.Length == 0) continue;
            end -= (int)Math.Ceiling(Kit.Put(fund, amount, size, White, end, middle, foot.W / 3.0, align: PhoneAlign.Right)) + M.Gap;
            end -= Sign(fund, MoneySign + money, end, middle, M.S(56)) + 3 * M.Gap;
        }
        int face = foot.H - M.S(24), x = foot.X;
        foreach (string path in skills.Active)
        {
            if (x + face > end) break;
            fund.Icons.Add(new PhoneIcon(path, new PhoneRect(x, middle - face / 2, face, face)));
            x += face + M.Gap;
        }
        list.Parts.Add(fund);
    }

    void ShowSkill()
    {
        var skills = Guild.Skills(Guild.Page);
        int at = At(skills.Rows, KeyOf, true);
        if (at < 0) return;
        var r = skills.Rows[at];
        string key = KeyOf(r);
        int id = r.Id;
        int top = Head(r.Name, Plain(r.Info), r.Icon, key: key, gray: r.State == 1);
        var use = new PhoneKit.Cell("use", T("$s_guild_skill_use_button"), () => Guild.PickSkill(id, false), r.State == 0 ? Wait : Plain(r.StateText), Look: PhoneLook.Yellow);
        int bottom = LastRow(key, r.CanUpgrade ? [new("upgrade", T("$s_guild_house_npc_upgrade"), () => Guild.PickSkill(id, true), Wait), use] : [use]);
        var t = Beside(top, bottom);
        if (!skills.CanUse) { t.Say(T("$s_guild_skill_not_enough_join_date"), Short); t.Rule(); }
        t.Pair(Sale(r), r.Price, MoneyOf(r), r.Enough ? White : Short);
        if (r.State != 0) t.Pair("", Plain(r.StateText), color: Gold);
        if (r.State == 3 && r.Left > 0) t.Gauge(1 - r.Rate, Guild.LeftText(r.Left));
        t.Rule();
        t.Say(r.Desc);
        t.End();
    }

    // ---- the events

    static string KeyOf(GuildEventRow r) => Id(r.Id);

    void ListEvents(int top, int bottom)
    {
        var rows = Guild.Events;
        bool vs = VsNow(out int at);
        Cards(rows.Count + 1, top, (i, box) =>
        {
            if (i == 0)
            {
                // its wide picture stands beside the list too: a long name has the room here
                string name = Plain(Guild.TextOf("m_eventName")), most = Plain(Guild.TextOf("m_maxUserCount")), open = Guild.VsGameOn ? T("$s_guild_event_open_flag") : null;
                double room = box.W - box.H * HeadlineShape - 6 * M.Gap - (open == null ? 0 : Kit.Width(open, M.S(42)));
                bool holds = Math.Max(Kit.Width(name, M.Small), Kit.Width(most, Math.Min(M.S(38), M.Small))) <= room;
                Card("event vs", box, vs, () => Pick(VsKey), name, most, holds ? Guild.TextOf("m_guildEventImageArea") : null, HeadlineShape, key: VsKey,
                    amount: open, amountColor: Gold);
                return;
            }
            var r = rows[i - 1];
            string key = KeyOf(r);
            Card("event " + key, box, !vs && i - 1 == at, () => Pick(key), Plain(r.Name), Plain(r.MaxUser), r.Picture, EventShape, key: key, amount: r.Open ? T("$s_guild_event_open_flag") : null, amountColor: Gold);
        }, bottom);
    }

    /// <summary>The game against another guild is the first row, and chosen until another is.</summary>
    bool VsNow(out int at) => (at = picked is null or VsKey ? -1 : At(Guild.Events, KeyOf, false)) < 0;

    void ShowEvent()
    {
        if (VsNow(out int at))
        {
            int below = Head(Plain(Guild.TextOf("m_eventName")), Plain(Guild.TextOf("m_maxUserCount")), null, key: VsKey);
            int end = Guild.VsGameOn
                ? LastRow(VsKey, [new("vs", T(Guild.VsGameRegistered ? "$s_guild_event_vsGame_unregister" : "$s_guild_event_vsGame_register"), Guild.PickVsGame, Wait,
                    Look: Guild.VsGameRegistered ? PhoneLook.Grey : PhoneLook.Yellow, Key: Guild.VsGameRegistered ? "out" : "in")])
                : FootTop + M.Foot;
            var v = Beside(Wide(Guild.TextOf("m_guildEventImageArea"), HeadlineShape, below), end);
            v.Say(Guild.TextOf("m_eventDesc"));
            v.End();
            return;
        }
        var r = Guild.Events[at];
        string key = KeyOf(r);
        int id = r.Id, top = Head(Plain(r.Name), Plain(r.MaxUser), r.Picture, EventShape, key);
        int bottom = r.State is 0 or 1
            ? LastRow(key + r.State, [new("event", T(r.State == 0 ? "$s_guild_event_start" : "$s_guild_event_join"), () => Guild.PickEvent(id), Wait, Look: PhoneLook.Yellow)])
            : FootTop + M.Foot;
        var t = Beside(top, bottom);
        t.Say(r.Desc);
        t.End();
    }

    /// <summary>A picture as wide as the details; returns where the rest begins.</summary>
    int Wide(string picture, double shape, int top)
    {
        if (string.IsNullOrEmpty(picture)) return top;
        var c = ContentOf(detail);
        var p = new PhonePart { Name = "wide picture", Kind = PhoneKind.Picture, Box = new PhoneRect(c.X, top, c.W, (int)Math.Round(c.W / shape)) };
        p.Icons.Add(new PhoneIcon(picture, p.Box));
        detail.Parts.Add(p);
        return p.Box.Bottom + M.Gap;
    }

    // ---- the house, the storage, the raids

    void ListHouse(PhoneRect box)
    {
        int line = M.S(76), y = box.Bottom - line / 2;
        list.Parts.Add(Kit.Text("area label", T("$s_guild_house_info_area"), M.S(44), Soft, box.X + M.Gap, y, width: box.W / 2 - 2 * M.Gap));
        list.Parts.Add(Kit.Text("area", Plain(Guild.TextOf("m_areaText")), M.S(44), White, box.Right - M.Gap, y, PhoneAlign.Right, box.W / 2));
        list.Parts.Add(Kit.Text("theme", Plain(Guild.TextOf("m_themeTitle")), M.Big, Gold, box.X + box.W / 2, box.Y + line / 2, PhoneAlign.Middle, box.W - 2 * M.Gap));
        var room = new PhoneRect(box.X, box.Y + line, box.W, box.H - 2 * line);
        string picture = Guild.TextOf("m_housePreviewImage");
        if (picture.Length == 0 || PictureShape(picture) is not (> 0 and var shape)) return;
        int wide = Math.Min(room.W, (int)Math.Round(room.H * shape)), high = Math.Min(room.H, (int)Math.Round(wide / shape));
        var p = new PhonePart { Name = "house", Kind = PhoneKind.Picture, Box = new PhoneRect(room.X + (room.W - wide) / 2, room.Y + (room.H - high) / 2, wide, high) };
        p.Icons.Add(new PhoneIcon(picture, p.Box));
        list.Parts.Add(p);
    }

    void ShowHouse()
    {
        int bottom = LastRow(null, [new("upgrade house", T("$s_guild_house_upgrade_view"), Guild.PickUpgradeHouse, Look: PhoneLook.Yellow)]);
        var t = Beside(ContentTop + M.Gap, bottom);
        t.Say(T("$s_guild_house_info_facility"), Gold, big: M.Text(48));
        t.Rule();
        foreach (var (one, two) in Guild.Facilities) { t.Say(one); t.Say(two); }
        t.End();
    }

    static string KeyOf(GuildNpcRow r) => Id(r.Type);

    void ListNpcs(int top, int bottom)
    {
        var rows = Guild.Npcs;
        int at = At(rows, KeyOf, true);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("npc " + key, box, i == at, () => Pick(key), Plain(r.Name), Plain(r.Condition), key: key);
        }, bottom);
    }

    void ShowNpc()
    {
        int at = At(Guild.Npcs, KeyOf, true);
        if (at < 0) return;
        var r = Guild.Npcs[at];
        int type = r.Type;
        string key = KeyOf(r);
        int top = Head(Plain(r.Name), null, null, key: key);
        int bottom = LastRow(key, [new("upgrade npc", Plain(r.Cost), () => Guild.PickNpc(type), r.CanUpgrade ? Wait : Plain(r.Condition) is { Length: > 0 } why ? why : Own("no_right"), Look: PhoneLook.Yellow)]);
        var t = Beside(top, bottom);
        t.Say(T("$s_guild_house_npc_level"), Gold);
        t.Say(r.Condition);
        t.End();
    }

    void ListStorage(PhoneRect view)
    {
        var slots = Guild.StorageSlots();
        int target = M.Hit(176), columns = Math.Max(1, (view.W + M.Gap) / (target + M.Gap)), cell = (view.W + M.Gap) / columns - M.Gap;
        Kit.Slots(list.List, view, columns, cell, slots.Count, static i => "slot " + Id(i), i =>
        {
            var now = Guild.StorageSlots();
            if (i < now.Count) { detail.List.Scroll.Jump(0); Guild.PickSlot(now[i]); }
        });
        for (int i = 0; i < slots.Count; i++)
        {
            var p = list.List.Parts[i];
            (p.Binding, p.Chosen) = (slots[i], slots[i] == Guild.Slot);
        }
        Ends(list, list.List.Content);
    }

    readonly PhoneSheet sheet = new();

    void ShowItem()
    {
        sheet.Clear();
        string slot = Guild.Inner == 0 ? Guild.Slot : null;
        if (slot == null || ItemTooltip(slot) is not { Count: > 0 } tip) (sheet.Nothing, sheet.Empty) = (true, Plain(T("$s_guild_storage_desc")));
        else
        {
            ItemSheet.Fill(sheet, tip, "", "");
            (sheet.Slot, sheet.Binding) = (0, slot);
            sheet.Main = new PhoneKit.Cell("gift", T("$s_guild_stroage_gift"), Guild.PickGift, Wait, Look: PhoneLook.Yellow, Key: slot);
        }
        BuildSheet(detail, sheet);
    }

    void ListRaid(int top, int bottom)
    {
        var t = Read(list, top, bottom);
        t.Say(T("$s_guild_raid_info_title"), Gold, big: M.Text(52));
        t.Say(T("$s_guild_raid_info_desc1"));
        t.Rule();
        t.Say(T("$s_guild_raid_info_desc2"));
        t.End();
    }

    void ListRaids(int top, int bottom)
    {
        var rows = Guild.Raids;
        Cards(rows.Count, top, (i, box) => Card("raid " + Id(i), box, false, null, Plain(rows[i].Text), null, sign: rows[i].Complete ? DonePicture : null), bottom);
    }

    void ShowRaid()
    {
        int bottom = LastRow(null, [new("dungeon", T("$s_guild_raid_info_open_dungeon_dialog_button"), Guild.PickDungeon, Look: PhoneLook.Yellow)]);
        var t = Beside(ContentTop + M.Gap, bottom);
        t.Say(Guild.TextOf("m_scoreText"), big: M.Text(48));
        t.End();
    }

    // ---- the championship

    static int CupGrade(int grade) => Math.Clamp(grade, 1, CupGrades);
    string GradeLabel => CupGradeRows() is var rows && CupGrade(Guild.RatingGrade) - 1 is var at && at < rows.Count ? rows[at].Label : "";

    void ListCup(int top, int bottom)
    {
        var t = Read(list, top, bottom);
        t.Say(T("$s_guild_championship_title"), Gold, big: M.Text(52));
        foreach (string name in new[] { "m_titleText", "m_periodText", "m_belongGuildText" }) t.Say(Guild.TextOf(name));
        t.Rule();
        t.Gauge(Guild.RatingRate, Guild.TextOf("rating"));
        t.Say(Guild.TextOf("m_seasonResult"));
        t.Say(Guild.TextOf("m_participate"));
        t.Say(Explain(["m_participate"]), Soft);
        t.End();
    }

    void ShowCup()
    {
        string sign = CupSign + Id(CupGrade(Guild.RatingGrade));
        int top = Head(Plain(GradeLabel), Plain(Guild.TextOf("rating")), sign, Kit.Font.Shape(sign) is > 0 and var shape ? shape : 1);
        var inform = Tick("inform", T("$s_guild_championship_notify_matching"), Guild.InformArena, Guild.PickInform);
        var grades = new PhoneKit.Cell("cup grades", T("$s_guild_championship_grade_tooltip"), ShowGrades);
        var rank = new PhoneKit.Cell("cup rank", T("$s_guild_championship_view_rank"), Guild.PickPvpRank);
        // long words stand in the wider buttons
        var rows = new List<PhoneKit.Cell[]>(Kit.RowHolds([inform, grades], ContentOf(detail).W) ? [[inform, grades], [rank]] : [[inform], [grades], [rank]]);
        if (Guild.PvpState is >= 0 and <= 2 and var state)
            rows.Add([new("pvp", T(state switch { 0 => "$s_guild_championship_regist_pvp_button", 1 => "$s_guild_championship_unregist_pvp_button", _ => "$s_guild_championship_join_pvp_button" }),
                Guild.PickPvp, Wait, Look: state == 1 ? PhoneLook.Grey : PhoneLook.Yellow, Key: "pvp " + Id(state))]);
        int bottom = Buttons(null, rows.ToArray());
        var t = Beside(top, bottom);
        t.Say(T("$s_guild_championship_matching_check_tooltip"), Soft);
        t.End();
    }

    void ShowGrades()
    {
        if (CupGradeRows() is { Count: > 0 } rows) ShowAmounts("cup grades", T("$s_guild_championship_tooltip_grade_info"), detail.Box, rows);
    }

    static string KeyOf(GuildMatchRow r) => r.LeftId + "/" + r.RightId + "/" + r.Time;

    void ListMatches(int top)
    {
        var rows = Guild.Matches;
        int at = At(rows, KeyOf, true);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("match " + Id(i), box, i == at, () => Pick(key), r.LeftGuild + "  :  " + r.RightGuild, Plain(r.Time), Guild.MarkOf(r.LeftId), key: key, amount: Plain(r.Score), last: Guild.MarkOf(r.RightId));
        });
        CupFoot("m_totalHistory");
    }

    void CupFoot(string total)
    {
        var foot = FootOf(list);
        int wide = foot.W * 2 / 5;
        list.Parts.Add(Kit.Button("cup rank", foot with { X = foot.Right - wide, W = wide }, T("$s_guild_championship_view_rank"), Guild.PickPvpRank, size: M.Big, row: "foot"));
        FootText("total", Plain(Guild.TextOf(total)), foot.X + M.Gap, foot.W - wide - 3 * M.Gap);
    }

    void ShowMatch()
    {
        int at = At(Guild.Matches, KeyOf, true);
        if (at < 0) return;
        var r = Guild.Matches[at];
        var c = ContentOf(detail);
        // the two guilds' marks with their names below, the score between them
        int face = M.S(190), half = c.W / 2, middle = c.X + half, named = c.Y + face + M.Gap + M.S(34);
        void Side(string name, string guild, string mark, int x)
        {
            var p = new PhonePart { Name = name, Kind = PhoneKind.Picture, Box = new PhoneRect(x - face / 2, c.Y, face, face) };
            if (mark.Length > 0) p.Icons.Add(new PhoneIcon(mark, p.Box));
            detail.Parts.Add(p);
            detail.Parts.Add(Kit.Text(name + " name", guild, M.S(46), Gold, x, named, PhoneAlign.Middle, half - 2 * M.Gap));
        }
        Side("left", r.LeftGuild, Guild.MarkOf(r.LeftId), c.X + half / 2);
        Side("right", r.RightGuild, Guild.MarkOf(r.RightId), middle + half / 2);
        detail.Parts.Add(Kit.Text("score", Plain(r.Score), M.S(64), White, middle, c.Y + face / 2, PhoneAlign.Middle, half - face - M.Gap));
        int top = named + M.S(34) + M.Gap;
        detail.Parts.Add(Kit.Divider(c.X, top, c.W));
        var t = Beside(top + M.S(3) + M.Gap, FootTop + M.Foot);
        t.Pair("", Plain(r.Time), color: Soft);
        if (!r.NoFight)
            for (int i = 0; i < r.Won.Count; i++)
                if (r.Left[i].Length + r.Right[i].Length > 0)       // a round nobody came to
                    t.Round(Plain(r.Left[i]), T(r.Won[i] ? "$s_guild_championship_history_detail_winText" : "$s_guild_championship_history_detail_loseText"), Plain(r.Right[i]), r.Won[i] ? Gold : Away);
        t.End();
    }

    static string KeyOf(GuildSeasonRow r) => r.Season;
    static string GradeSignOf(GuildSeasonRow r) => r.Grade is >= 1 and <= CupGrades ? SeasonSign + Id(r.Grade) : null;

    void ListSeasons(int top)
    {
        var rows = Guild.Seasons;
        int at = At(rows, KeyOf, true);
        Cards(rows.Count, top, (i, box) =>
        {
            var r = rows[i];
            string key = KeyOf(r);
            Card("season " + Id(i), box, i == at, () => Pick(key), Plain(r.Season), Plain(r.Result), amount: Plain(r.Rank), sign: GradeSignOf(r), key: key);
        });
        CupFoot("m_prevTotal");
    }

    void ShowSeason()
    {
        int at = At(Guild.Seasons, KeyOf, true);
        if (at < 0) return;
        var r = Guild.Seasons[at];
        string sign = GradeSignOf(r);
        int top = Head(Plain(r.Season), Plain(r.Rank), sign, sign != null && Kit.Font.Shape(sign) is > 0 and var shape ? shape : 1, KeyOf(r));
        var t = Beside(top, FootTop + M.Foot);
        t.Say(r.Result);
        t.End();
    }
}
