using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIEventWidgetDialog (ms2/client/ms2/uileveluppackagewidgetdialog.cpp), the C++ side of uieventwidgetdialog: an event's
/// progress widget, the movie's EventWidgetDialog filled by setData(title, binding, current, max, text). Each subclass is
/// one event; at field entry the client opens every widget whose event is on (<see cref="ShouldOpen"/>, FUN_140c59350,
/// uiservice.cpp:777).
/// </summary>
public abstract class EventWidgetController : UiController
{
    public override string Movie => "uieventwidgetdialog";     // vfunc_7 "EventWidgetDialog"

    /// <summary>UIEventWidgetDialog's ctor sets the flag 0 (uileveluppackagewidgetdialog.cpp:159): vfunc_56, an
    /// always-on one.</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (each widget UIEventWidgetDialog::FUN_140c59350 passes).</summary>
    public override bool ReopenedAtFieldEnter => true;
    protected override string EntityMethod => "setData";
    public override string TypeName => "EventWidgetDialog";   // GetTypeName (@0x140c58e60)

    /// <summary>No SetTweenEnabled in the ctors (@0x140c58d30, @0x140c593d0, @0x140c59f10): m_c4 stays 0, so the widget
    /// opens without startOpen and closes at once.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>m_178: the reward item's slot binder, null on the base widget.</summary>
    protected ItemSlotBinder Binder;

    /// <summary>onClickReward (vfunc_86) and onOpenUI (vfunc_87): what the subclass sends or opens.</summary>
    public event Action ClickReward, OpenUi;

    /// <summary>vfunc_84: the event is on, so the widget opens at field entry.</summary>
    public abstract bool ShouldOpen();

    /// <summary>vfunc_85 (@0x140c592f0): the binder cleared; a subclass then fills the data, false = no data.</summary>
    protected virtual bool BuildData(Dictionary<string, object> data)
    {
        Binder?.Clear();
        return true;
    }

    /// <summary>The data object vfunc_85 builds, null when it gives 0 (a test hook; the binder is refilled).</summary>
    public Dictionary<string, object> Data()
    {
        var d = new Dictionary<string, object>();
        return BuildData(d) ? d : null;
    }

    /// <summary>OnLoadComplete (@0x140c58f90): UIDialog's, then UpdateData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        UpdateData();
    }

    /// <summary>UpdateData (@0x140c59210): no data closes the widget, else setData(data).</summary>
    public void UpdateData()
    {
        if (Host?.Entity == null) return;
        var data = new Dictionary<string, object>();
        if (!BuildData(data)) { Close(); return; }
        Host.Invoke("setData", Host.ToAs(data));
    }

    /// <summary>vfunc_67 (@0x140c58f30): the binder cleared, then UIDialog's.</summary>
    public override void Close()
    {
        Binder?.Clear();
        base.Close();
    }

    /// <summary>vfunc_28 (@0x140c58fc0), after UIDialog's: onClickReward and onOpenUI.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onClickReward", StringComparison.OrdinalIgnoreCase)) { ClickReward?.Invoke(); return true; }
        if (name.Equals("onOpenUI", StringComparison.OrdinalIgnoreCase)) { OpenUi?.Invoke(); return true; }
        return false;
    }

    /// <summary>
    /// vfunc_43 (@0x140c59070): UIDialog's test (placed from its file, not re-aligned, a drag bar, top left on the stage)
    /// keeps the place; otherwise ASDisplayObject::vfunc_2(5, 0, 0x3c).
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (KeepsPlace(stageW, stageH)) return;
        Host.Align(Host.Entity, 5, 0, 0x3c);
    }
}

/// <summary>
/// UILevelUpPackageWidgetDialog (UI id 0x4f5e): the level-up package, the type 3 quests with guide type level (1), each
/// rewarded at the level of its first condition's target.
/// </summary>
public sealed class LevelUpPackageWidgetController : EventWidgetController
{
    public override string TypeName => "LevelUpPackageWidget";     // GetTypeName (@0x140c59590)

    public QuestTable Table;
    /// <summary>CQuestManager's records (IsQuestRewarded).</summary>
    public IQuestState State;

    readonly UiModel model;
    int questId;       // m_198

    /// <summary>The ctor (@0x140c593d0): the binder "LevelUpPackageWidget". The widget reads the player from the model it
    /// opens with, also before it is loaded (vfunc_84).</summary>
    public LevelUpPackageWidgetController(UiModel model)
    {
        this.model = model;
        Binder = new ItemSlotBinder(model, "LevelUpPackageWidget");
        ClickReward += () => SendGuideReward?.Invoke(questId);
    }

    /// <summary>
    /// vfunc_86 (@0x140c59b30, uileveluppackagewidgetdialog.cpp:383): onClickReward sends Quest 0x18 with the package quest
    /// (m_198), the request the level-up guide window's claim sends (<see cref="LevelUpGuideController.SendGuideReward"/>).
    /// The widget checks nothing first: the server answers a quest that is not complete.
    /// </summary>
    public event Action<int> SendGuideReward;

    /// <summary>The package quest of the last <see cref="BuildData"/> (m_198); onClickReward sends Quest 0x18 with it.</summary>
    public int QuestId => questId;

    /// <summary>
    /// FUN_140c59bd0 (@0x140c59bd0): the quests by level (a later quest at the same level replaces the earlier); in level
    /// order, the first one reached and not rewarded, or the first one not reached. Its level is the range's high end and
    /// the level before it the low end (0 for the first). 0 without a local player or such a quest.
    /// </summary>
    public int FindQuest(out int low, out int high)
    {
        low = high = 0;
        if (!model.HasLocalPlayer || Table == null) return 0;
        int level = (ushort)model.Player.Level;
        var byLevel = new SortedDictionary<ushort, QuestData>();
        foreach (var q in Table.CollectType3QuestsByGuideType(1))
            if (q.Conditions.Count != 0)        // the client reads m_conditions[0] unchecked; a quest without one is skipped here
                byLevel[(ushort)q.Conditions[0].Target.FirstValue] = q;
        int prev = 0;
        foreach (var (key, q) in byLevel)
        {
            if (level < key || State?.Get((int)q.Id) is not { IsRewarded: true })
            {
                high = key;
                low = prev;
                return (int)q.Id;
            }
            prev = key;
        }
        return 0;
    }

    /// <summary>vfunc_84 (@0x140c597f0): a package quest is found.</summary>
    public override bool ShouldOpen() => FindQuest(out _, out _) != 0;

    /// <summary>
    /// vfunc_85 (@0x140c59830): the base's, then the package quest's last reward row with an item recommended for the
    /// player's job group (FUN_140748050), bound as a new item (rank as the rarity, count as the amount); the title
    /// string key, the progress from the range's low end and the level text. The client reads a null reward when no row
    /// suits the job (a package quest without a usable reward row crashed it); here that quest gives no data, so the
    /// widget stays closed as with no package quest (a bug fix over the original, nothing is sent).
    /// </summary>
    protected override bool BuildData(Dictionary<string, object> data)
    {
        base.BuildData(data);
        if (!model.HasLocalPlayer) return false;
        questId = FindQuest(out int low, out int high);
        if (questId == 0) return false;
        var q = Table.Quest(questId);
        if (q == null) return false;
        QuestRewardItem reward = null;
        foreach (var item in q.Complete.ChoiceRewards)
            if (item.ItemId != 0 && model.Tables.Items.Get(item.ItemId) is { } d && d.IsJobRecommended(model.Player.JobGroup))
                reward = item;
        if (reward == null) return false;
        int level = (ushort)model.Player.Level;
        data["title"] = "$s_levelup_package_widget";
        data["binding"] = Binder.BindNewItem(reward.ItemId, reward.Rank, reward.Count);
        data["max"] = (int)((uint)high - (uint)low);
        data["current"] = (int)((uint)level - (uint)low);
        data["text"] = $"{level}/{high}";
        return true;
    }

    /// <summary>vfunc_oa0_9 (@0x140c59710): a level change updates the data.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e == StatusEvent.Level) UpdateData();
    }

    /// <summary>vfunc_o178_8 (@0x140c59740): a quest update of a level guide quest updates the data. Slot 8 is reached only by a
    /// quest of type 3 (UIQuestEventDispatcher vfunc_1 / _2 / _3, @0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70), the widget's
    /// only quest slot.</summary>
    public void OnQuestUpdated(int id)
    {
        if (Table?.Quest(id) is { Type: 3, GuideType: 1 }) UpdateData();
    }
}

/// <summary>
/// UIBurningEventWidgetDialog (UI id 0x4f6a, uileveluppackagewidgetdialog.cpp:441-590): the burning level-up event's reward widget, from
/// the running events' contexts (CGameEventValueBurningLevelup::GetAll, <see cref="BurningLevelupEvents"/>) and the player's event values
/// (DAT_143ab2fc0, list 0).
/// </summary>
public sealed class BurningEventWidgetController : EventWidgetController
{
    readonly UiModel model;

    public override string TypeName => "BurningEventWidget";      // GetTypeName (@0x140c5a0b0)

    /// <summary>The running burning events (the game rule's CGameEventValueBurningLevelup).</summary>
    public BurningLevelupEvents Events;
    /// <summary>The player's event values (DAT_143ab2fc0).</summary>
    public Func<GameEventUserValues> Values = () => null;
    /// <summary>The local character's id (PC::FUN_141656a80).</summary>
    public Func<long> CharacterId = () => 0;
    /// <summary>FUN_140710590 of EventReward u8 0x0f, i32 the event id.</summary>
    public Action<int> SendClaim;

    /// <summary>m_190: the event id of the context vfunc_85 last showed.</summary>
    public int EventId { get; private set; }

    /// <summary>The ctor (@0x140c59f10): the binder "BurningEventWidget".</summary>
    public BurningEventWidgetController(UiModel model)
    {
        this.model = model;
        Binder = new ItemSlotBinder(model, "BurningEventWidget");
        ClickReward += OnClickReward;
    }

    /// <summary>vfunc_84 (@0x140c5a220): a local player and a context with rewards, picked for the character and not taken.</summary>
    public override bool ShouldOpen() => model.HasLocalPlayer && Events?.WidgetContext(Values(), CharacterId()) != null;

    /// <summary>vfunc_85 (@0x140c5a420): the base's; with a local player, the first context with rewards picked for the character and not taken
    /// (m_190 = its event id): the title (GetStringCommonByKey of its reward title key), the first reward item bound as a new item (its rarity
    /// and count), the end level as the max, the level as the current value and "{level}/{endLevel}".</summary>
    protected override bool BuildData(Dictionary<string, object> data)
    {
        base.BuildData(data);
        if (!model.HasLocalPlayer) return false;
        var e = Events?.WidgetContext(Values(), CharacterId());
        if (e == null) return false;
        EventId = e.EventId;
        var reward = e.RewardItems[0];
        int level = (ushort)model.Player.Level;
        data["title"] = model.Tables?.Common(e.RewardUiTitleKey) ?? "";
        data["binding"] = Binder.BindNewItem(reward.ItemId, reward.Rank, reward.Count);
        data["max"] = e.EndLevel;
        data["current"] = level;
        data["text"] = $"{level}/{e.EndLevel}";
        return true;
    }

    /// <summary>vfunc_86 (@0x140c5a930), onClickReward: with a local player, EventReward 0x0f with m_190 when <see cref="BurningLevelupEvents.CanClaim"/>.</summary>
    void OnClickReward()
    {
        if (!model.HasLocalPlayer || Events == null) return;
        if (!Events.CanClaim(EventId, Values(), CharacterId())) return;
        SendClaim?.Invoke(EventId);
    }

    /// <summary>vfunc_oa0_9 (@0x140c5a1f0): a level change updates the data.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e == StatusEvent.Level) UpdateData();
    }
}
