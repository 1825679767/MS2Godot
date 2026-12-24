using Ms2.Avm2;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIRewardNotify (ms2/client/ms2/uirewardnotify.cpp, "RewardNotify", UI 0x4e5d, movie uirewardnotify): the toasts the
/// movie plays one after the other. Every toast is an object handed to the movie's appendReward (AppendReward
/// @0x141ac1fe0); it is kept back while the movie is not loaded, while the sub scene is 0x6200031 or while the toasts are
/// blocked (m_block), and handed over by vfunc_15's frame check once none of those holds. This port has the merat and red
/// merat notices (ShowMeratNotice @0x141ac0860, ShowMeratRedNotice @0x141ac0990) and the movie's two callbacks
/// (vfunc_28 @0x141abe8b0).
/// </summary>
public sealed class RewardNotifyController : UiController, IAchieveToasts
{
    public const int UiId = 0x4e5d;
    /// <summary>The sub scene id AppendReward and vfunc_15 hold the toasts back in.</summary>
    public const int HeldSubScene = 0x6200031;

    public override string Movie => "uirewardnotify";
    protected override string EntityMethod => "appendReward";
    protected override bool IsDialog => false;          // a UISwfEntity (flag 0x1f in the ctor), not a UIDialog
    public override int LoadLayer => CommonDepth.HeadUpDisplay;   // m_2c = 0x1f (uirewardnotify.cpp:155)
    public override string TypeName => "RewardNotify";   // GetTypeName @0x141abe240

    /// <summary>A toast not yet handed to the movie. CountMsg and the item fields (Key, Grade, TextColor, Piece, Name) are
    /// set only for the toasts that may add up (<see cref="ShowItem"/>); Count is how many arrived.</summary>
    sealed class Waiting
    {
        public object Reward;
        public string Type;
        public uint Key;
        public int Grade;
        public uint TextColor;
        public bool Piece;
        public string Name;
        public Func<int, string> CountMsg;
        public int Count = 1;
    }

    /// <summary>Two item toasts that read the same but for the count: the same item at the same grade (its frame and
    /// colour), piece or not, under the same name. The same item at another grade is its own toast.</summary>
    static bool SameCountable(Waiting a, Waiting b) =>
        a.CountMsg != null && b.CountMsg != null && a.Type == b.Type && a.Key == b.Key && a.Grade == b.Grade
        && a.TextColor == b.TextColor && a.Piece == b.Piece && a.Name == b.Name;

    readonly List<Waiting> queue = new();               // m_queue

    /// <summary>
    /// The client's toasts (the Original reward toasts option): every toast goes to the movie's own queue, a repeat of the
    /// shown or a queued item is dropped by the movie's checkDuplicate, and each toast plays its full length. Off (the
    /// default): this controller keeps the toasts and hands the movie one at a time; a repeat of the same item adds up as
    /// "xN" on the toast it joins (queued or shown) instead of being dropped, and while toasts wait the shown one is ended
    /// after <see cref="QuickShowMs"/> (<see cref="BusyShowMs"/> with 4 or more waiting) by the movie's rewardComplete.
    /// A box opening (its cash coupon follows on its own end) and a skill message (the lapenshard bar ends it) are never cut;
    /// a skill point notice is cut after <see cref="SkillLevelUpShowMs"/>.
    /// </summary>
    public bool OriginalToasts;

    /// <summary>Reduce UI motion (our option, the client has none), read as each toast starts: true starts the toast at
    /// <see cref="TitleSettledFrame"/>, so its scale-in and fade-in are skipped and it shows at its end state at once. The
    /// rest of its timeline (the glow behind it, the fade-out, the end frame's onRewardComplete) plays as before.</summary>
    public Func<bool> ReduceMotion;

    /// <summary>
    /// The 0-based frame a toast clip's content has come in by: the frame after the first run of timeline moves of its
    /// "title" placement (UIRewardNotify_icon and _exp: moves on frames 6-19, so 20; the merat, skill, stamp, fishing and
    /// achievement toasts: 1-14, so 15). -1 when the clip has no title placement, the title never moves, or the run ends
    /// past the first half of the clip: the box opening and the skill point notice have no title, their motion is the toast.
    /// Every frame script of the toasts is on a later frame (frame 99 and 120), so none is skipped.
    /// </summary>
    public static int TitleSettledFrame(IReadOnlyList<System.Text.Json.Nodes.JsonObject> placements, int frames)
    {
        if (placements == null) return -1;
        for (int i = 0; i < placements.Count; i++)
        {
            var pl = placements[i];
            if (!(pl["name"] is System.Text.Json.Nodes.JsonValue nv && nv.TryGetValue<string>(out var n) && n == "title") || pl["moves"] is not System.Text.Json.Nodes.JsonArray moves || moves.Count == 0)
                continue;
            int end = -1;
            for (int j = 0; j < moves.Count; j++)
            {
                int f = Ms2.Avm2.Flash.J.Iv(moves[j]?["frame"]);
                if (end >= 0 && f != end + 1) break;
                end = f;
            }
            return end >= 0 && end + 1 < frames / 2 ? end + 1 : -1;
        }
        return -1;
    }

    /// <summary>The box opening's "onOpenComplete" listener, added after the movie's own: by then the movie's onOpenComplete
    /// has started the cash coupon (createNotify, play) without an "onReward" call, so its intro is skipped here. Built once.</summary>
    Func<object[], object> afterBoxOpen;

    /// <summary>The shown toast jumps to <see cref="TitleSettledFrame"/> when it is still before it.</summary>
    void SkipToastIntro()
    {
        if (Host?.Entity == null || Host.Get(Host.Entity, "m_notify") is not Ms2.Avm2.Flash.AsMovieClip clip || clip.TL == null) return;
        int f = TitleSettledFrame(clip.TL.Placements, clip.TL.Frames);
        if (f > clip.Frame) Host.Invoke(clip, "gotoAndPlay", (double)(f + 1));
    }

    /// <summary>How long a toast shows before a waiting one replaces it; the movie's own toasts run about 2 s.</summary>
    public const int QuickShowMs = 1000, BusyShowMs = 600, SkillLevelUpShowMs = 3000;

    /// <summary>The clock the quick toasts are timed by (ms); tests set their own.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;

    Waiting shown;          // the toast handed over last, while its clip is m_notify
    object shownClip;       // m_notify right after the hand-over
    string shownType;
    long shownSince;

    /// <summary>m_block: BlockToasts (@0x141abf1f0) sets it, UnblockToasts (@0x141abf210) clears it, vfunc_2 clears it on load.</summary>
    public bool Block;

    /// <summary>GFxSceneService::GetSubSceneId.</summary>
    public Func<int> SubSceneId;

    /// <summary>PlaySystemSound(key, "").</summary>
    public Action<string> Sound;

    /// <summary>CUIService::OpenDialog(id): the "onSkillLevelUp" callback opens 0x4f2d.</summary>
    public event Action<int> OpenDialog;

    /// <summary>UIRewardNotify::vfunc_3 (uirewardnotify.cpp:174-178): the host unloads the movie.</summary>
    public Action UnloadMovie;

    /// <summary>Toasts waiting in m_queue.</summary>
    public int Pending => queue.Count;

    /// <summary>The reward object of the i-th waiting toast (tests).</summary>
    internal object PendingReward(int i) => queue[i].Reward;

    /// <summary>vfunc_3 (@0x141abe2d0, uirewardnotify.cpp:174-178): unload the movie and drop queued toasts (CUIService::FUN_141adad20, uiservice.cpp:883).</summary>
    public void Hide()
    {
        queue.Clear();
        shown = null; shownClip = null; shownType = null;
        Block = false;
        UnloadMovie?.Invoke();
    }

    bool Held => Host?.Entity == null || (SubSceneId?.Invoke() ?? 0) == HeldSubScene || Block;

    /// <summary>AppendReward (@0x141ac1fe0): queue the object while held, else appendReward on the entity. Without
    /// <see cref="OriginalToasts"/> the toast waits here and goes over when the shown one ends (<see cref="Pump"/>).</summary>
    public void AppendReward(object reward) => Append(new Waiting { Reward = reward });

    void Append(Waiting w)
    {
        if (OriginalToasts)
        {
            if (Held) queue.Add(w);
            else Host.Invoke("appendReward", w.Reward);
            return;
        }
        if (w.CountMsg != null && AddUp(w)) return;
        queue.Add(w);
        Pump();
    }

    /// <summary>A repeat of the shown or a waiting toast (<see cref="SameCountable"/>): count it there and rewrite its text.
    /// The shown one counts it only while it is still in full view (<see cref="ShownTakesACount"/>).</summary>
    bool AddUp(Waiting w)
    {
        if (shown is { } s && SameCountable(s, w) && ShownTakesACount())
        {
            s.Count++;
            // NotifyMovie.prepareNotify writes the message to title.textField.htmlText.
            if (Host.Get(Host.Get(shownClip, "title"), "textField") is { } tf) Host.Set(tf, "htmlText", s.CountMsg(s.Count));
            return true;
        }
        foreach (var q in queue)
        {
            if (!SameCountable(q, w)) continue;
            q.Count++;
            Host.Set(q.Reward, "msg", q.CountMsg(q.Count));
            return true;
        }
        return false;
    }

    bool ShownIsUp() => shownClip != null && Host?.Entity != null && ReferenceEquals(Host.Get(Host.Entity, "m_notify"), shownClip);

    /// <summary>The last frame of an item toast's clip (UIRewardNotify_icon, 120 frames at 60 fps) that still counts a
    /// repeat; a repeat after it starts a toast of its own. The clip's title and icon children start to fade near frame
    /// 103 (0 by frame 115, the root clip stays at alpha 1), so a count written by frame 85 is seen in full for about
    /// 0.3 s.</summary>
    public const int ShownCountLastFrame = 85;

    /// <summary>The shown toast is up and not about to go: not fading out (<see cref="ShownCountLastFrame"/>), and with
    /// others waiting not past <see cref="BusyShowMs"/>, the soonest <see cref="Pump"/> may end it. A count added later would
    /// be seen for only a moment.</summary>
    bool ShownTakesACount()
    {
        if (!ShownIsUp()) return false;
        if (Rt.ToNumber(Host.Get(shownClip, "currentFrame")) > ShownCountLastFrame) return false;
        return queue.Count == 0 || NowMs() - shownSince < BusyShowMs;
    }

    /// <summary>Hand the next waiting toast to the movie when it shows none, or end the shown one once it has had its time.</summary>
    void Pump()
    {
        if (queue.Count == 0 || Held) return;
        var clip = Host.Get(Host.Entity, "m_notify");
        if (clip != null)
        {
            if (!ReferenceEquals(clip, shownClip))
            {
                // A clip this queue did not hand over: the cash coupon onOpenComplete starts after a box opening.
                shown = null; shownClip = clip; shownSince = NowMs();
                shownType = Rt.ToString(Host.Invoke(clip, "getType"));
            }
            if (!HadItsTime(shownType, NowMs() - shownSince)) return;
            Host.Invoke("rewardComplete");
            if (Host.Get(Host.Entity, "m_notify") != null) return;
        }
        var next = queue[0];
        queue.RemoveAt(0);
        Host.Invoke("appendReward", next.Reward);
        shown = next;
        shownClip = Host.Get(Host.Entity, "m_notify");
        shownType = shownClip == null ? null : Rt.ToString(Host.Invoke(shownClip, "getType"));
        shownSince = NowMs();
    }

    bool HadItsTime(string type, long ms) => type switch
    {
        "boxOpen" or "skill_msg" => false,
        "skillLevelUp" => ms >= SkillLevelUpShowMs,
        _ => ms >= (queue.Count >= 4 ? BusyShowMs : QuickShowMs),
    };

    /// <summary>vfunc_15 (@0x141abe740), each frame: hand over what was kept back once nothing holds it. Without
    /// <see cref="OriginalToasts"/>: <see cref="Pump"/>. Nothing waiting: nothing is looked at.</summary>
    public void Update()
    {
        if (queue.Count == 0) return;
        if (!OriginalToasts) { Pump(); return; }
        if (Held) return;
        var q = queue.ToArray();
        queue.Clear();
        foreach (var w in q) Append(w);
    }

    /// <summary>The bottom bar heights and margin FUN_1418dd0d0 sums (uibuiltindialog.cpp:53), as PopupNpcTalk keeps them.</summary>
    public int BottomBarHeight = 21, AdventureBarHeight = 21, ScreenMargin = 193;

    /// <summary>FUN_1418dd0d0: (DAT_1439f8ccc - 2) + the adventure bar's height - 2 with feature 0xbd (FUN_1418dd110) + DAT_1439f8cc8.</summary>
    public int BottomInset
        => BottomBarHeight - 2 + (Model.IsFeatureEnabled(MainPlayerInfoController.AdventureLevelFeature) ? AdventureBarHeight - 2 : 0) + ScreenMargin;

    /// <summary>vfunc_43 (@0x141abe680, uirewardnotify.cpp:198): the entity aligned bottom centre (mode 2) with dx 8 and dy
    /// -(FUN_1418dd0d0 + 0x2c), on the stage's width and height whatever the window. Not UIDialog's (this is a UISwfEntity): the
    /// movie's own "alignment" is not called.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 2, 8, -(BottomInset + 0x2c));
    }

    /// <summary>ShowMeratNotice (@0x141ac0860): msg = FormatStringId(0x685, value), type "merat".</summary>
    public void ShowMeratNotice(long value) => Show(value, "merat");

    /// <summary>ShowMeratRedNotice (@0x141ac0990): the same message, type "merat_red".</summary>
    public void ShowMeratRedNotice(long value) => Show(value, "merat_red");

    /// <summary>FormatStringId(0x685, nValue) with the raw __int64: fmt prints it as plain decimal digits, no separators.</summary>
    public string MeratMessage(long value) => ClientFormat.Format(Model.Tables.Common(0x685), value);

    void Show(long value, string type) =>
        AppendReward(Host.Obj(("msg", MeratMessage(value)), ("type", type)));

    string Fmt(int id, params object[] args) => ClientFormat.Format(Model.Tables.Common(id), args);
    string Res(string key) => Model.Tables.CommonResource(key);

    /// <summary>FUN_141abf230 (@0x141abf230): msg 0x681 (exp), or 0x682 with the bonus; type "exp".</summary>
    public void ShowExp(long exp, long bonus) =>
        AppendReward(Host.Obj(("msg", bonus > 0 ? Fmt(0x682, AchieveTexts.Group(exp), bonus) : Fmt(0x681, AchieveTexts.Group(exp))), ("type", "exp")));

    /// <summary>FUN_141abf450 (@0x141abf450): msg 0x683, or 0x684 with the bonus; type "icon", the meso icon.</summary>
    public void ShowMoney(long money, long bonus) =>
        AppendReward(Host.Obj(("msg", bonus > 0 ? Fmt(0x684, AchieveTexts.Group(money), bonus) : Fmt(0x683, AchieveTexts.Group(money))),
            ("type", "icon"), ("icon", Res("meso_icon_path"))));

    /// <summary>FUN_141abf6e0 / FUN_141abfa10: an item toast (msg 0x687 with the grade's text colour and the item name).</summary>
    /// <remarks>Without <see cref="OriginalToasts"/> repeats add up: the name reads "name xN" from the second one.</remarks>
    public void ShowItem(int itemId, int grade, uint textColor, string name, string icon, bool piece) =>
        Append(new Waiting
        {
            Reward = Host.Obj(("type", "icon"), ("msg", Fmt(0x687, textColor, name)), ("icon", icon), ("grade", grade),
                ("itemPiece", piece), ("key", (uint)itemId)),
            Type = "icon", Key = (uint)itemId, Grade = grade, TextColor = textColor, Piece = piece, Name = name,
            CountMsg = n => Fmt(0x687, textColor, CountedName(name, n)),
        });

    /// <summary>The item name with its count from the second one: "name x2".</summary>
    public static string CountedName(string name, int count) => count > 1 ? name + " x" + count : name;

    /// <summary>The item data of an id (CItemDataTable::GetItemData); null uses the model's table.</summary>
    public Func<int, Ms2.Ui.Items.ItemData> ItemOf;

    /// <summary>The player is on a global session's survival field: its items (CItemData::GetCategory 14, property survival) get no
    /// toast there (uirewardnotify.cpp:345, :383). Unset on a Korean session.</summary>
    public Func<bool> SurvivalField;

    bool Unseen(Ms2.Ui.Items.ItemData d) => d.Survival != 0 && SurvivalField?.Invoke() == true;

    /// <summary>FUN_141abf6e0 (uirewardnotify.cpp), the reactor reward (OnReactor mode 4): nothing without the item's data;
    /// else msg 0x687 with GetTextColor(grade) and the item name, the item's GetIconPath, the grade, IsPieceItem and the id.</summary>
    public void ShowItemReward(int itemId, int grade)
    {
        if ((ItemOf ?? Model.Tables.Items.Get)(itemId) is not { } d || Unseen(d)) return;
        ShowItem(itemId, grade, Model.Tables.Items.TextColor(grade), Model.Tables.ItemName(itemId), d.IconPath, d.IsPieceItem);
    }

    /// <summary>OnMastery modes 1 and 2 (scenestategame.cpp:4033-4040, 4056-4063): for each (item id, u16 amount) of the message,
    /// FUN_141abf6e0(id, amount). The client passes the amount where the call takes the grade (the toast's colour and grade
    /// follow it), so this does too; an item the data does not know shows nothing.</summary>
    public void ShowMasteryItems(IEnumerable<(int ItemId, int Amount)> items)
    {
        foreach (var (id, amount) in items) ShowItemReward(id, amount);
    }

    /// <summary>OnQuest mode 0x1a (questmanager_2.cpp:1112-1123): CFieldMissionTable::GetReward(m_group); an item round (m_nType
    /// 1) is FUN_141abf6e0 with the reward item's id and rank (ItemEntity::vfunc_o18_1); stat and skill point rounds and a
    /// missing round show nothing.</summary>
    public void ShowFieldMissionReward(Ms2.Ui.WorldMap.FieldMissionTable.Reward reward)
    {
        if (reward is { Type: 1 }) ShowItemReward(reward.ItemId, reward.ItemRank);
    }

    /// <summary>FUN_141ac1d10 (uirewardnotify.cpp:612), OnItemScript mode 4: nothing without the item's data; else type "boxOpen",
    /// nextType "cashCoupon", the item's GetIconPath and its name (CStringTable::FUN_141811980(1, id)).</summary>
    public void ShowCashCoupon(int itemId)
    {
        if ((ItemOf ?? Model.Tables.Items.Get)(itemId) is not { } d) return;
        AppendReward(Host.Obj(("type", "boxOpen"), ("nextType", "cashCoupon"), ("icon", d.IconPath), ("msg", Model.Tables.ItemName(itemId))));
    }

    /// <summary>The name and icon a picked-up drop's toast shows (UIRewardNotify::FUN_141abfa10 reads them off the dropped item's
    /// CItem): CItem::FUN_140527b10 (<see cref="Ms2.Ui.Items.ItemTooltip.FormatName"/>: a UGC look's name, a music title, a pet's
    /// name) and CItem::GetIconPath (item.cpp:2319, <see cref="Ms2.Ui.Items.Item.GetIconPath(GameTables)"/>: a UGC look's design
    /// icon, a pet gem's pet icon, else the data icon). Null without the record or its item data.</summary>
    public static (string Name, string Icon)? PickedItemLook(Ms2.Net.Packets.EquipItem record, GameTables tables)
    {
        if (record == null || tables == null) return null;
        var made = InventoryController.ToItem(record, tables.Items);
        return made == null ? null : (Ms2.Ui.Items.ItemTooltip.FormatName(tables, made), made.GetIconPath(tables));
    }

    /// <summary>FUN_141abfa10 (uirewardnotify.cpp:358), a picked-up drop's toast: nothing for the special ids (FUN_14053f900, the EP
    /// and SP balls), else as <see cref="ShowItemReward"/> with the item's own name and icon (<see cref="PickedItemLook"/>;
    /// <paramref name="name"/> null is the table name, <paramref name="icon"/> null the data icon).</summary>
    public void ShowPickedItem(int itemId, int grade, string name = null, string icon = null)
    {
        if (Ms2.Formats.World.DropPickup.IsSpecialId(itemId)) return;
        if (name == null && icon == null) { ShowItemReward(itemId, grade); return; }
        if ((ItemOf ?? Model.Tables.Items.Get)(itemId) is not { } d || Unseen(d)) return;
        ShowItem(itemId, grade, Model.Tables.Items.TextColor(grade), name ?? Model.Tables.ItemName(itemId), icon ?? d.IconPath, d.IsPieceItem);
    }

    /// <summary>FUN_141abfdc0 (@0x141abfdc0): the achievement toast; emblem when the achievement's type is 9.</summary>
    public void ShowAchieve(string name, string icon, int achieveType) =>
        AppendReward(Host.Obj(("type", "achieve"), ("msg", name), ("icon", icon), ("emblem", achieveType == 9)));

    /// <summary>FUN_141abffa0 (@0x141abffa0): OnNotifyLearnEmotion; msg 0x85b, icon grade 1.</summary>
    public void ShowLearnEmotion(string emotionName, string icon) =>
        AppendReward(Host.Obj(("type", "icon"), ("msg", Fmt(0x85b, emotionName)), ("icon", icon), ("grade", 1)));

    /// <summary>The skill data of an id (SkillDataTableCli::GetSkillData); null uses the model's table.</summary>
    public Func<uint, Ms2.Ui.Skills.SkillData> Skill;

    /// <summary>OnNotifyLearnEmotion (@0x141abea10) to FUN_141abffa0: the skill data of the id; nothing unless it is an emotion;
    /// the toast carries the skill's name and icon.</summary>
    public void OnLearnEmotion(int emotionId)
    {
        if ((Skill ?? Model.Tables.Skills.GetSkillData)((uint)emotionId) is not { IsEmotion: true } d) return;
        ShowLearnEmotion(Model.Tables.SkillName((uint)emotionId), d.Icon);
    }

    /// <summary>
    /// FUN_141ac0210 (@0x141ac0210, uirewardnotify.cpp:417): the player's job system's learnt skills without the sub skills
    /// (GetSkills(list, 1, true)); a skill with no skill data is passed over; each changed one gets a learn_skill toast;
    /// PC_SkillGet plays once when any did. OnLevelUp (scenestategame.cpp:9551) and OnJob (:7466-7528) call it.
    /// </summary>
    /// <returns>The number of toasts.</returns>
    public int ShowLearnSkills(Ms2.Ui.Skills.JobSystem jobs)
    {
        if (jobs == null) return 0;
        int n = 0;
        foreach (var s in jobs.GetSkills(true, true))
        {
            if ((Skill ?? Model.Tables.Skills.GetSkillData)(s.Id) is not { } d) continue;
            if (!s.Changed) continue;
            n++;
            ShowLearnSkill(Model.Tables.SkillName(s.Id), d.IsPassive, d.Icon);
        }
        if (n > 0) Sound?.Invoke("PC_SkillGet");
        return n;
    }

    /// <summary>DAT_1439fa004: the skillType a skill message of type 1 sends (the .data value; no writer of it is ported).</summary>
    public const int SkillMessageType1 = 1000;

    /// <summary>FUN_141ac05d0 (@0x141ac05d0, uirewardnotify.cpp:443): nothing without the skill's data; else RewardComplete and a
    /// "skill_msg" reward with the message, skillType (type 0: the skill is passive; else DAT_1439fa004) and the skill's
    /// icon.</summary>
    /// <remarks>The skill_msg clip never ends itself: only the next <see cref="RewardComplete"/> (the lapenshard shield bar's)
    /// ends it. Without <see cref="OriginalToasts"/> it goes ahead of the waiting toasts so it shows now, while its shield
    /// is up, and the RewardComplete that ends the shield ends this toast, not one shown in its place.</remarks>
    public void ShowSkillMessage(uint skillId, string msg, int skillType)
    {
        if ((Skill ?? Model.Tables.Skills.GetSkillData)(skillId) is not { } d) return;
        var reward = Host.Obj(("type", "skill_msg"), ("msg", msg), ("skillType", skillType == 0 ? (d.IsPassive ? 1 : 0) : SkillMessageType1),
            ("skillIconPath", d.Icon));
        if (OriginalToasts) { RewardComplete(); AppendReward(reward); return; }
        EndShown();
        DropWaitingSkillMessages();
        queue.Insert(0, new Waiting { Reward = reward, Type = "skill_msg" });
        Pump();
    }

    /// <summary>FUN_141ac0210 (@0x141ac0210), one learned skill: msg 0x804, skillType, skillIconPath; the caller plays PC_SkillGet once.</summary>
    public void ShowLearnSkill(string skillName, bool skillType, string icon) =>
        AppendReward(Host.Obj(("type", "learn_skill"), ("msg", Fmt(0x804, skillName)), ("skillType", skillType ? 1 : 0), ("skillIconPath", icon)));

    /// <summary>FUN_141ac0ac0 (@0x141ac0ac0): the title toast; plays PC_TitleGet, msg 0x689, the title icon.</summary>
    public void ShowTitle(string titleName)
    {
        Sound?.Invoke("PC_TitleGet");
        AppendReward(Host.Obj(("msg", Fmt(0x689, titleName)), ("type", "icon"), ("icon", Res("title_icon_path"))));
    }

    /// <summary>
    /// CChatEmoticonCli::FUN_140a39360's tail (chatemoticoncli.cpp:221-239), ChatStamp mode 2 for this window
    /// (FindRewardNotify(0x4e5d)): nothing without the item's data (the assert, :222-226); else the common string
    /// s_msg_chat_emoticon_add_notify_message formatted with the item's name (FUN_14028dfa0, CStringTable 1), its value
    /// words replaced (CReservedWordTable::ReplaceValueWords), shown as an icon notice with the item's icon and effect 1
    /// (<see cref="ShowIconNotice(string, string, int)"/>, FUN_141ac1580). Returns that text, which the caller passes to
    /// ShowSystemNotice(text, 0, 1); null when nothing was shown.
    /// </summary>
    public string OnChatEmoticonAdded(int itemId)
    {
        if ((ItemOf ?? Model.Tables.Items.Get)(itemId) is not { } d) return null;
        string msg = ClientFormat.Format(Model.Tables.Common("s_msg_chat_emoticon_add_notify_message"), Model.Tables.ItemName(itemId));
        msg = Model.Tables.ReservedWords.ReplaceValueWords(msg, Model.ShownSelfName);
        ShowIconNotice(d.IconPath, msg, 1);
        return msg;
    }

    /// <summary>ShowIconNotice (@0x141ac0cd0).</summary>
    public void ShowIconNotice(string msg, string icon) =>
        AppendReward(Host.Obj(("msg", msg), ("type", "icon"), ("icon", icon)));

    /// <summary>FUN_141ac1580 (@0x141ac1580): an icon notice with an effect id.</summary>
    public void ShowIconNotice(string icon, string msg, int effect) =>
        AppendReward(Host.Obj(("msg", msg), ("type", "icon"), ("icon", icon), ("effect", effect)));

    /// <summary>FUN_141ac0e50 (@0x141ac0e50): a caught fish, msg 0xbd8; bigFish when the size class is 3.</summary>
    public void ShowFishingSuccess(int fishId, string name, string icon, uint length, int sizeClass, int medal) =>
        AppendReward(Host.Obj(("msg", Fmt(0xbd8, name)), ("type", "fishing_success"), ("icon", icon), ("size", length + "cm"),
            ("success", 1), ("bigFish", sizeClass == 3), ("medal", medal), ("key", (uint)fishId)));

    /// <summary>FUN_141ac11b0 (@0x141ac11b0): a fish that got away, msg 0xbd9.</summary>
    public void ShowFishingFail(int fishId, string name, string icon, uint length, int medal) =>
        AppendReward(Host.Obj(("msg", Fmt(0xbd9, name)), ("type", "fishing_fail"), ("icon", icon), ("size", length + "cm"),
            ("success", 0), ("medal", medal), ("key", (uint)fishId)));

    /// <summary>ShowSkillLevelUpNotice (@0x141ac14b0).</summary>
    public void ShowSkillLevelUp() => AppendReward(Host.Obj(("type", "skillLevelUp")));

    /// <summary>ShowStampNotice (@0x141ac1730).</summary>
    public void ShowStamp(string msg, int special, string tag) =>
        AppendReward(Host.Obj(("msg", msg), ("type", "stamp"), ("isSpecial", special), ("eventTag", tag)));

    /// <summary>NotifySkillBookDialog (@0x141ac18e0): OnSkillBookDialog(open) on the entity when it is loaded.</summary>
    /// <remarks>The client's notify exists from the start, so a book opened before this movie's load still reaches it;
    /// here the movie loads on its first use, so the last state is kept and handed over by <see cref="OnLoadComplete"/>.</remarks>
    public void NotifySkillBookDialog(bool open)
    {
        skillBookOpen = open;
        if (Host?.Entity != null) Host.Invoke("OnSkillBookDialog", open);
    }

    bool skillBookOpen;

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        shown = null; shownClip = null; shownType = null;       // a clip of a movie loaded before is not this one's
        if (skillBookOpen && Host?.Entity != null) Host.Invoke("OnSkillBookDialog", true);
    }

    /// <summary>FUN_141ac1950 (@0x141ac1950): skill points; kind 2 uses the sub-1 text and the second icon.</summary>
    public void ShowSkillPoint(int points, int kind) =>
        AppendReward(Host.Obj(("type", "icon"),
            ("msg", ClientFormat.Format(Model.Tables.Common(kind == 2 ? "s_reward_notify_skill_point_sub_1" : "s_reward_notify_skill_point"), points)),
            ("icon", Res(kind == 2 ? "skill_point2_icon_path" : "skill_point_icon_path"))));

    /// <summary>FUN_141ac1b50 (@0x141ac1b50): stat points.</summary>
    public void ShowStatPoint(int points) =>
        AppendReward(Host.Obj(("type", "icon"), ("msg", ClientFormat.Format(Model.Tables.Common("s_reward_notify_stat_point"), points)),
            ("icon", Res("stat_point_icon_path"))));

    /// <summary>FUN_141ac1d10 (@0x141ac1d10): a box opening that continues as a cash coupon toast.</summary>
    public void ShowBoxOpen(string itemName, string icon) =>
        AppendReward(Host.Obj(("type", "boxOpen"), ("nextType", "cashCoupon"), ("icon", icon), ("msg", itemName)));

    /// <summary>OnNotifyChangedTokenMoney (@uirewardnotify.cpp:253): nothing unless count &gt; 0. Kinds 3-6 use strings 0x68c-0x68f
    /// with their token icons, kinds 9-13 the s_system_achieve_reward_* keys.</summary>
    public void NotifyChangedTokenMoney(int kind, long count)
    {
        if (count <= 0) return;
        string msg, icon;
        switch (kind)
        {
            case 3: msg = Fmt(0x68c, count); icon = Res("honor_token_icon_path"); break;
            case 4: msg = Fmt(0x68d, count); icon = Res("karma_token_icon_path"); break;
            case 5: msg = Fmt(0x68e, count); icon = Res("lu_token_icon_path"); break;
            case 6: msg = Fmt(0x68f, count); icon = Res("habi_token_icon_path"); break;
            case 9: msg = Key("s_system_achieve_reward_reverse_coin", count); icon = Res("reverse_coin_icon_path"); break;
            case 10: msg = Key("s_system_achieve_reward_mentor_token", count); icon = Res("mentor_token_icon_path"); break;
            case 11: msg = Key("s_system_achieve_reward_mentee_token", count); icon = Res("mentee_token_icon_path"); break;
            case 12: msg = Key("s_system_achieve_reward_star_point", count); icon = Res("star_point_icon_path"); break;
            case 13: msg = Key("s_system_achieve_reward_meso_market_token", count); icon = Res("meso_market_token_icon_path"); break;
            default: return;
        }
        ShowIconNotice(msg, icon);
    }

    string Key(string key, long count) => ClientFormat.Format(Model.Tables.Common(key), count);

    /// <summary>vfunc_28: "onReward" with type "achieve" plays system_Trophy_Hero; "onSkillLevelUp" opens 0x4f2d. With
    /// <see cref="ReduceMotion"/> the toast "onReward" names is started at its end state first; a box opening also gets a
    /// listener for its "onOpenComplete", so the cash coupon the movie starts there (no "onReward") skips its intro too.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onReward", StringComparison.OrdinalIgnoreCase))
        {
            if (ReduceMotion?.Invoke() == true) SkipToastIntro();   // the movie calls this right after m_notify.play()
            if (args is { Length: > 0 } && args[0] as string == "achieve") Sound?.Invoke("system_Trophy_Hero");
            // A box opening's prepareNotify turns its data's type into nextType, so "onReward" names the coupon: ask the clip.
            if (ReduceMotion != null && Host?.Entity != null && Host.Get(Host.Entity, "m_notify") is Ms2.Avm2.Flash.AsMovieClip box
                && Rt.ToString(Host.Invoke(box, "getType")) == "boxOpen")
            {
                afterBoxOpen ??= _ => { if (ReduceMotion?.Invoke() == true) SkipToastIntro(); return null; };
                Host.Invoke(box, "addEventListener", "onOpenComplete", afterBoxOpen, false, 0, false);   // read as it fires
            }
            return true;
        }
        if (string.Equals(name, "onSkillLevelUp", StringComparison.OrdinalIgnoreCase)) OpenDialog?.Invoke(0x4f2d);
        return false;
    }

    /// <summary>The movie's rewardComplete (RewardComplete @0x141ac1f40).</summary>
    /// <remarks>Without <see cref="OriginalToasts"/>: a skill message still waiting (its shield came and went while the
    /// toasts were held) is dropped, as it would never be ended, and the next waiting toast follows at once.</remarks>
    public void RewardComplete()
    {
        if (OriginalToasts) { if (Host?.Entity != null) Host.Invoke("rewardComplete"); return; }
        DropWaitingSkillMessages();
        EndShown();
        Pump();
    }

    /// <summary>rewardComplete on the movie; the shown toast is forgotten once the movie shows none.</summary>
    void EndShown()
    {
        if (Host?.Entity != null)
        {
            Host.Invoke("rewardComplete");
            if (Host.Get(Host.Entity, "m_notify") != null) return;
        }
        shown = null; shownClip = null; shownType = null;
    }

    void DropWaitingSkillMessages()
    {
        for (int i = queue.Count - 1; i >= 0; i--)
            if (queue[i].Type == "skill_msg") queue.RemoveAt(i);
    }
}
