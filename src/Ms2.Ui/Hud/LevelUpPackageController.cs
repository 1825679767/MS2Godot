using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UILevelUpPackageDialog (UI id 0x4f2f, ms2/client/ms2/uileveluppackagedialog.cpp): the game menu's level up package
/// (the "LevelUpPackage" game event). Its package quests (CGameRule::GetLevelUpPackageIds, <see cref="LevelUpPackageRule"/>)
/// are listed by level with a state and the quest's first reward item; the selected level's reward item opens a drop box
/// (the item's last function argument) whose rows fill the reward slots.
/// </summary>
public sealed class LevelUpPackageController : UiController
{
    public override string TypeName => "LevelUpPackageDialog";      // GetTypeName (@0x140ea4660)
    public override string Movie => "uileveluppackagedialog";
    protected override bool TweenEnabled => true;   // UILevelUpPackageDialog ctor: SetTweenEnabled(1) (uileveluppackagedialog.cpp:93)
    protected override string EntityMethod => "setPC";

    public QuestTable Table;
    /// <summary>CQuestManager's records (vfunc_o10_3).</summary>
    public IQuestState State;
    /// <summary>CGameRule's level up package (GetLevelUpPackageIds).</summary>
    public LevelUpPackageRule Rule;

    /// <summary>SendQuest (@0x140ea52d0): Quest mode 0x1b with the quest (<see cref="Ms2.Net.Packets.QuestPackageRewardRequest"/>).</summary>
    public event Action<int> SendQuest;
    /// <summary>The game menu (0x4e28) marked dirty (FindGameMenuDialog(0x4e28)->MarkDirty @0x140ea5f80).</summary>
    public event Action MarkMenuDirty;

    ItemSlotBinder binder;                                  // m_1a8 (ItemSlotBinder(GetTypeName()))
    readonly List<string> rowSlots = new();                 // m_188

    ItemSlotBinder Binder => binder ??= new ItemSlotBinder(Model, TypeName);

    /// <summary>
    /// vfunc_67 (@0x140ea4750): the bound slots destroyed (the row names stay listed so the next ones count on), then
    /// UIDialog's. The listeners vfunc_65 (@0x140ea46b0) adds are the HUD's watch of the quests and the level.
    /// </summary>
    public override void Close()
    {
        foreach (var s in rowSlots) Model.UnregisterItemSlot(s);
        Binder.Clear();
        base.Close();
    }

    /// <summary>OnLoadComplete (@0x140ea4830): UIDialog's; with a local player the rows, then the reward of the best level.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!Model.HasLocalPlayer) return;
        FillRows();
        SetRewardSlot(BestLevel());
    }

    /// <summary>vfunc_28 (@0x140ea4890), after UIDialog's: onReceiveItem (PopUInt, SendQuest) and onLevelSelect (PopInt cut to a ushort).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        object Arg(int i) => args != null && i < args.Length ? args[i] : null;
        if (name.Equals("onReceiveItem", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) Send((int)Rt.ToUint32(Arg(0)));
        }
        else if (name.Equals("onLevelSelect", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) SetRewardSlot((ushort)Rt.ToInt32(Arg(0)));
        }
        else return false;
        return true;
    }

    /// <summary>The bound slots' ITooltip::vfunc_0: an item's tooltip with the slot's flags; another name goes to the shared binding table (the base).</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!rowSlots.Contains(name) && !name.StartsWith(TypeName + "_", StringComparison.Ordinal)) return base.GetSlotTooltip(name);
        return Model.ItemSlots.TryGetValue(name, out var slot) ? slot.Tooltip(Model) : null;
    }

    /// <summary>vfunc_oa0_9 (@0x140ea49e0): while loaded, a level change sets the bar's level, then lists the rows again.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e != StatusEvent.Level || Host?.Entity == null || !Model.HasLocalPlayer) return;
        Host.Invoke("setPC", (uint)(ushort)Pc.Level);
        FillRows();
    }

    /// <summary>
    /// vfunc_o178_10 (@0x140ea4a60): while loaded, an updated quest of event mission type 1 lists the rows again; with no
    /// open package quest left the dialog closes and the game menu is marked dirty. Slot 10 is reached only by a quest of type
    /// 5 (UIQuestEventDispatcher vfunc_1 / _2 / _3, @0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70), the dialog's only quest slot.
    /// </summary>
    public void OnQuestUpdated(int id)
    {
        if (IsClosed || Host?.Entity == null) return;
        if (Table?.Quest(id) is not { Type: 5, EventMission: 1 }) return;
        FillRows();
        if (!HasOpenPackageQuest())
        {
            Close();
            MarkMenuDirty?.Invoke();
        }
    }

    /// <summary>HasOpenPackageQuest (@0x140ea4b70) for this dialog's rule and quests.</summary>
    public bool HasOpenPackageQuest() => HasOpenPackageQuest(Rule, State);

    /// <summary>
    /// HasOpenPackageQuest (@0x140ea4b70): a package with quests, every one of them known to the character (else 0), and at
    /// least one still in progress. The game menu's entry (<c>EnabledBy</c>) asks it without the dialog.
    /// </summary>
    public static bool HasOpenPackageQuest(LevelUpPackageRule rule, IQuestState state)
    {
        if (rule == null || rule.Ids.Count == 0) return false;
        bool allIdle = true;
        foreach (uint id in rule.Ids)
        {
            if (state?.Get((int)id) is not { } rec) return false;
            if (rec.IsActive) allIdle = false;
        }
        return !allIdle;
    }

    /// <summary>The game menu's number for the entry (uigamemenudialog.cpp:1342-1349): the package quests that are complete.</summary>
    public static int CompleteCount(LevelUpPackageRule rule, IQuestState state)
    {
        int n = 0;
        if (rule == null) return 0;
        foreach (uint id in rule.Ids)
            if (state?.Get((int)id) is { Complete: true }) n++;
        return n;
    }

    /// <summary>SendQuest (@0x140ea52d0): the quest must be known and complete, with data and a local player.</summary>
    void Send(int quest)
    {
        if (State?.Get(quest) is not { Complete: true }) return;
        if (Table?.Quest(quest) == null) return;
        if (!Model.HasLocalPlayer) return;
        SendQuest?.Invoke(quest);
    }

    /// <summary>LgQuestLevel: the first target value of the quest's first condition (0 without a condition).</summary>
    static ushort QuestLevel(QuestData q) => q.Conditions.Count == 0 ? (ushort)0 : (ushort)q.Conditions[0].Target.FirstValue;

    /// <summary>
    /// FUN_140ea4d00 (@0x140ea4d00): each package quest with data and a condition added to the list (addLevelGuide updates an
    /// entry of the same id), then with a local player the bar's player level.
    /// </summary>
    void FillRows()
    {
        if (Host?.Entity == null || Rule == null) return;
        foreach (uint id in Rule.Ids)
        {
            if (Table?.Quest((int)id) is not { } q) continue;
            if (q.Conditions.Count == 0) continue;
            var obj = new List<(string, object)>();
            if (Row(obj, q)) Host.Invoke("addLevelGuide", Host.Obj(obj.ToArray()));
        }
        if (!Model.HasLocalPlayer) return;
        Host.Invoke("setPC", (uint)(ushort)Pc.Level);
    }

    /// <summary>
    /// FUN_140ea5460 (@0x140ea5460): id, state ("active" for a complete quest, "inactive" for a rewarded one, else "lock"), level,
    /// levelStr (s_recommend_contents_level), then the reward's binding. False without a condition.
    /// </summary>
    bool Row(List<(string, object)> obj, QuestData q)
    {
        if (q.Conditions.Count == 0) return false;
        var rec = State?.Get(q.Id);
        string state = rec is { Complete: true } ? "active" : rec is { IsRewarded: true } ? "inactive" : "lock";
        ushort level = QuestLevel(q);
        obj.Add(("id", (uint)q.Id));
        obj.Add(("state", state));
        obj.Add(("level", (int)(short)level));
        obj.Add(("levelStr", ClientFormat.Format(Model.Tables.Common("s_recommend_contents_level") ?? "", level)));
        BindReward(obj, q);
        return true;
    }

    /// <summary>
    /// FUN_140ea57d0 (@0x140ea57d0): the quest's first choice reward with an item, made as a new item (rank as the rarity) with
    /// its count, bound as "LevelUpPackageDialog.&lt;n&gt;" (CreateItemInfoSlot, icon type 0x415, flags 0x800; n counts every
    /// name bound before).
    /// </summary>
    void BindReward(List<(string, object)> obj, QuestData q)
    {
        if (!Model.HasLocalPlayer) return;
        QuestRewardItem reward = null;
        foreach (var item in q.Complete.ChoiceRewards)
            if (item.ItemId != 0) { reward = item; break; }
        if (reward == null) return;
        var made = Item.Create(Model.Tables.Items, reward.ItemId, reward.Rank);
        if (made == null) return;
        made.SetCountClamped(reward.Count);
        string bind = string.Create(CultureInfo.InvariantCulture, $"{TypeName}.{rowSlots.Count + 1}");
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, made, 0, 0x415, 0x800);
        obj.Add(("binding", bind));
        rowSlots.Add(bind);
    }

    /// <summary>GetRewardItemId (@0x140ea5b50): the first choice reward item of the package quest whose level is <paramref name="level"/>.</summary>
    int RewardItemId(ushort level)
    {
        if (!Model.HasLocalPlayer || Rule == null) return 0;
        foreach (uint id in Rule.Ids)
        {
            if (Table?.Quest((int)id) is not { } q) continue;
            if (QuestLevel(q) != level) continue;
            foreach (var r in q.Complete.ChoiceRewards)
                if (r.ItemId != 0) return r.ItemId;
        }
        return 0;
    }

    /// <summary>FUN_140ea5d10 (@0x140ea5d10): the highest package quest level at or below the player's level (0 without one).</summary>
    ushort BestLevel()
    {
        if (!Model.HasLocalPlayer || Rule == null) return 0;
        ushort own = (ushort)Pc.Level, best = 0;
        foreach (uint id in Rule.Ids)
        {
            if (Table?.Quest((int)id) is not { } q) continue;
            ushort l = QuestLevel(q);
            if (own < l) continue;
            if (l > best) best = l;
        }
        return best;
    }

    /// <summary>
    /// FUN_140ea4f10 (@0x140ea4f10): the slots cleared; the level's reward item (GetRewardItemId) with data opens its drop box (the
    /// item's last function argument, GetBoxItems), the title s_quest_scroll_package_title and one bound slot per drop go to
    /// setRewardSlot (slot0, slot1, ...); without the item the count is 0 and the text empty. An item with no function argument
    /// returns before any call.
    /// </summary>
    void SetRewardSlot(ushort level)
    {
        if (Host?.Entity == null) return;
        Binder.Clear();
        int itemId = RewardItemId(level);
        var data = itemId == 0 ? null : Model.Tables.Items.Get(itemId);
        if (data == null)
        {
            Host.Invoke("setRewardSlot", Host.Obj(("count", 0), ("text", "")));
            return;
        }
        int args = data.FunctionArgs.Count;
        if (args < 1) return;
        int boxId = data.FunctionArgInt(args - 1, 0);
        var drops = new List<(ItemDropEntry Entry, bool Show)>();
        Model.Tables.IndividualDrops.GetBoxItems(boxId, drops);
        var obj = new List<(string, object)>
        {
            ("count", drops.Count),
            ("text", ClientFormat.Format(Model.Tables.Common("s_quest_scroll_package_title") ?? "", level)),
        };
        for (int i = 0; i < drops.Count; i++)
            obj.Add(($"slot{i}", Binder.BindNewItem(drops[i].Entry.ItemId, drops[i].Entry.Rank, drops[i].Entry.Count)));
        Host.Invoke("setRewardSlot", Host.Obj(obj.ToArray()));
    }
}
