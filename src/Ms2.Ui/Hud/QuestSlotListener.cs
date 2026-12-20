using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// What reaches the item slot windows (InvenSlot, PetSlot, StoreSlot) from the quest dispatcher: they are UIQuestEventListeners
/// that act on start (mode 2, vfunc_1), complete (mode 4, vfunc_2) and remove or expire (mode 6/7, vfunc_5). Start and complete
/// skip the quest types 3, 4, 5, 7 and 10; remove runs for every type; progress (mode 3), tracking and the abandon result
/// (mode 5) do not reach the slots (questmanager_2.cpp dispatch, invenslot.cpp:735-751, petslot.cpp:372-393, storeslot.cpp:556-571).
/// </summary>
public static class QuestSlotListener
{
    /// <summary>Whether a start or complete of a quest of the type is skipped (-1, a quest the tables do not know, is not).</summary>
    public static bool SkipsStartAndComplete(int questType) => questType is 3 or 4 or 5 or 7 or 10;

    /// <summary>
    /// Calls <paramref name="refresh"/> for the events of <paramref name="quests"/> the slots listen to; <paramref name="typeOf"/>
    /// gives a quest's type. Returns the detach.
    /// </summary>
    public static Action Attach(QuestBook quests, Func<int, int> typeOf, Action refresh)
    {
        Action<int> startOrReward = id => { if (!SkipsStartAndComplete(typeOf(id))) refresh(); };
        Action<int> removed = _ => refresh();
        quests.Started += startOrReward;
        quests.Rewarded += startOrReward;
        quests.Removed += removed;
        return () => { quests.Started -= startOrReward; quests.Rewarded -= startOrReward; quests.Removed -= removed; };
    }
}
