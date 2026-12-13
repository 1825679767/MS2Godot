using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The quest items' use handlers (RegisterItemUseFuncs, unit_140d1ae30_itemfunctiondispatch.cpp): QuestStart and QuestScroll.</summary>
public sealed partial class InventoryController
{
    public const string QuestStartErrLevelKey = "s_quest_start_err_level", QuestStartErrInvalidKey = "s_quest_start_err_invalid",
        QuestStartErrCompletedKey = "s_quest_start_err_completed", QuestStartTitleKey = "s_quest_start_title",
        QuestStartMsgKey = "s_quest_start_msg";
    /// <summary>Common strings 0x5f3 / 0x5f4: a quest of the scroll is in progress / cannot be accepted now.</summary>
    public const int QuestScrollActiveBoxId = 0x5f3, QuestScrollCannotBoxId = 0x5f4;

    /// <summary>CQuestManagerCommon::CanAcceptQuest(id, 0) of the character (null: the session's inputs are not known; the item then
    /// takes the plain notice).</summary>
    public Func<int, bool?> CanAcceptQuest;
    /// <summary>The session's quest state is known right now (a field and the own user). False: both quest items take the plain
    /// notice rather than answer from an unknown state; null: no such host (the tests' fake), taken as known.</summary>
    public Func<bool> QuestStateKnown;
    /// <summary>Unk_IuQuestMgr::vfunc_3 (m_list): the character has a record of the quest.</summary>
    public Func<int, bool> HasQuestRecord = _ => false;
    /// <summary>CQuestManagerCommon::IsQuestActive: the quest is in progress.</summary>
    public Func<int, bool> IsQuestActive = _ => false;
    /// <summary>CQuestManager::vfunc_1(id, 0): the quest can be accepted now.</summary>
    public Func<int, bool> CanStartQuest = _ => false;
    /// <summary>GetQuestName.</summary>
    public Func<int, string> QuestName = id => "";

    /// <summary>
    /// QuestStart @0x140d25eb0: arg 0 the quest, arg 1 the level (0: 10). Under the level: box s_quest_start_err_level; the quest
    /// not acceptable (CanAcceptQuest): s_quest_start_err_invalid; a record of it that cannot start again:
    /// s_quest_start_err_completed (all type 0 boxes, 0). Else a type 2 box (title s_quest_start_title, text s_quest_start_msg of
    /// the quest's name) tagged "use_function_item" with the item's uid, Enter not answering it; its yes uses the item.
    /// </summary>
    bool? QuestStart(Item item)
    {
        if (CanAcceptQuest == null || !item.Data.HasFunction || QuestStateKnown?.Invoke() == false) return null;
        int questId = item.Data.FunctionArgInt(0, 0);
        int level = (ushort)item.Data.FunctionArgInt(1, 0);
        if (level == 0) level = 10;
        if ((Wearer?.Invoke()?.Level ?? 0) < level) { ShowQuestStartBox(QuestStartErrLevelKey); return false; }
        if (CanAcceptQuest(questId) == false) { ShowQuestStartBox(QuestStartErrInvalidKey); return false; }
        if (HasQuestRecord(questId) && !CanStartQuest(questId)) { ShowQuestStartBox(QuestStartErrCompletedKey); return false; }
        var box = MessageBoxQueue.Create(2, ClientFormat.Format(Model.Tables.Common(QuestStartMsgKey) ?? "", QuestName(questId) ?? ""), null,
                                         UseFunctionItemTag);
        box.Title = Model.Tables.Common(QuestStartTitleKey) ?? "";
        box.ItemUid = item.Uid;
        box.EnterAllowed = false;
        box.SetButtonLabelIds(0x477, 0x478, 0);
        ShowBox(box);
        return true;
    }

    void ShowQuestStartBox(string key) => ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(key) ?? "", null, ""));

    /// <summary>
    /// QuestScroll @0x140d21520: with a function xml warnMsg a type 1 box of that common string, carrying the item's uid, whose
    /// yes runs OnQuestScrollConfirm (1 returned); else the quest loop at once.
    /// </summary>
    bool? QuestScroll(Item item)
    {
        if (CanAcceptQuest == null || !item.Data.HasFunction || QuestStateKnown?.Invoke() == false) return null;
        string warn = item.Data.FunctionXmlString("warnMsg");
        if (warn.Length != 0)
        {
            var box = MessageBoxQueue.CreateWithCallback(Model.Tables.Common(warn) ?? "", 1, OnQuestScrollConfirm);
            box.Append(item.Uid);
            ShowBox(box);
            return true;
        }
        return QuestScrollUse(item);
    }

    /// <summary>OnQuestScrollConfirm @0x140d1c8e0: button 0 only; the scroll of the box's uid (still in the bag) runs the quest loop.</summary>
    bool OnQuestScrollConfirm(int button, MessageBoxData box)
    {
        if (button != 0 || Model == null) return true;
        if (FindItem(View, Model.Tables.Items, box.ArgLong(0, 0)) is { } item) QuestScrollUse(item);
        return true;
    }

    /// <summary>The questID list (xml GetIntArray): one in progress shows common 0x5f3, one not acceptable 0x5f4 (both 0); else the plain use.</summary>
    bool QuestScrollUse(Item item)
    {
        foreach (int id in item.Data.FunctionXmlInts("questID"))
        {
            if (IsQuestActive(id)) { ShowCommonBox(QuestScrollActiveBoxId); return false; }
            if (!CanStartQuest(id)) { ShowCommonBox(QuestScrollCannotBoxId); return false; }
        }
        return FunctionUse(item, "");
    }
}
