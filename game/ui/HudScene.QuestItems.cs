using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

public partial class HudScene
{
    /// <summary>The quest items' (QuestStart, QuestScroll) inputs on the session: the start and accept rules at the time of the use, the
    /// records and the quest names. Without a field or the own user the accept test stays null and the item takes the plain notice.</summary>
    void WireQuestItems(InventoryController c, Ms2Godot.Net.LiveSession live)
    {
        Ms2Godot.Net.LiveQuestState State() => live.CanAskQuestStart && live.FieldId is int field
            ? live.QuestStartState(assets.Packs, SessionQuestTable(), field) : null;
        c.QuestStateKnown = () => State() != null;
        c.CanAcceptQuest = id => State()?.CanAccept(id);
        c.HasQuestRecord = id => live.Quests.Get(id) != null;
        c.IsQuestActive = id => live.Quests.Get(id)?.State == 1;
        c.CanStartQuest = id => State()?.CanStart(id) == true;
        c.QuestName = id => SessionQuestTable().QuestName(id);
    }
}
