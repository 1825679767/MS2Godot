using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// CQuestManager::UpdateQuestProgress (@0x1416cef90, questmanager_2.cpp:1377-1429): the server counts no quest condition of the
/// types item_exist (3), item_inven (4), meso_donation (0x49) and equip_exist (0xad); the client counts them from its own
/// inventory, meso balance and worn items (<see cref="QuestBook.Recount"/>), and CQuest::DecodeProgress keeps those counts when the
/// server sends progress (<see cref="QuestBook"/> Apply).
/// <para>
/// The recount runs with silent 0 from UpdateQuests (:690-692) once m_itemsDirty is set (MarkItemsDirty: the item events 2, 3, 4,
/// 21 and 22 :628-666, OnMeso scenestategame.cpp:7021, a started quest :1016), and with silent 1 right after the quest list (mode
/// 0x16, :995), the pinned list (mode 0x17, :986) and the own pc's load (MyPC::vfunc_10, mypc.cpp:1006).
/// </para>
/// <para>
/// The inventory count skips the items the player cannot use (FUN_140a5f180's CanUseItem, inventory.cpp:798, as far as
/// <see cref="Ms2.Ui.Items.InventoryCount.CanUse"/> ports it) and the worn count the items whose CItem m_d4 is set
/// (FUN_140529620, questmanager_2.cpp:2320, <see cref="QuestBook.WornCount"/>). The sub scene 0x620001b early return (:1381) is
/// the character select scene, where no own pc is in a field: the own pc test covers it (UpdateQuests runs from the MyPC's
/// own update, mypc.cpp:2977, so a dirty flag waits for the pc).
/// A silent 0 rise raises <see cref="QuestBook.ProgressRecounted"/>: the HUD shows the progress line, plays the sound and adds the
/// guide trigger 0x1d (<see cref="Ms2.Ui.QuestRecountShow"/>, :1418-1425).
/// </para>
/// </summary>
public partial class LiveSession
{
    bool questItemsDirty;
    bool questRecountWired;

    /// <summary>CQuestManager::MarkItemsDirty (:623).</summary>
    void MarkQuestItemsDirty() => questItemsDirty = true;

    /// <summary>Gives the quest book the conditions it recounts and watches the item and quest start events (once).</summary>
    void WireQuestRecount()
    {
        if (questRecountWired) return;
        questRecountWired = true;
        Quests.ConditionsOf = ConditionsOfQuest;
        Items.Changed += _ => questItemsDirty = true;
        Quests.Started += _ => questItemsDirty = true;
    }

    /// <summary>Each quest's condition rows, built once from the static quest data (a recount reads every active quest's).</summary>
    static readonly System.Collections.Generic.Dictionary<int, QuestBook.ConditionRow[]> conditionRows = new();

    /// <summary>The quest's conditions as the recount reads them; null when the quest data is unavailable.</summary>
    static IReadOnlyList<QuestBook.ConditionRow> ConditionsOfQuest(int id)
    {
        if (conditionRows.TryGetValue(id, out var known)) return known;
        try
        {
            var d = Ms2Godot.World.NpcTalk.ClientQuests(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Quest(id);
            QuestBook.ConditionRow[] rows = null;
            if (d != null)
            {
                rows = new QuestBook.ConditionRow[d.Conditions.Count];
                for (int i = 0; i < rows.Length; i++)
                {
                    var c = d.Conditions[i];
                    rows[i] = new QuestBook.ConditionRow(c.Type, c.Goal, c.Code.FirstValue, c.Code.IdCount > 0 ? c.Code.Ids : System.Array.Empty<long>());
                }
            }
            conditionRows[id] = rows;
            return rows;
        }
        catch (System.Exception e) { GD.Print($"live: quest data unavailable ({e.Message})"); return null; }
    }

    /// <summary>The client's own count of a condition (:1391-1409): the usable inventory count of the first code (types 3, 4,
    /// FUN_140a5f180 with rarity 0), the meso balance (0x49), or how many of the ids are worn (0xad, FUN_1416d3af0).</summary>
    long QuestHave(QuestBook.ConditionRow c)
    {
        switch (c.Type)
        {
            case 3: case 4:
                if (ItemDataOf(0) == null && itemData == null) return 0;    // FUN_14053f870: no item data, no count
                return Ms2.Ui.Items.InventoryCount.ById(Items.All, itemData, (int)c.FirstCode, 0, CharacterId, ServerTime, OwnItemUsePc());
            case 0x49: return Me.Meso;
            case 0xad: return QuestBook.WornCount(c.Ids, Me.Equips, Me.Outfit2);
            default: return 0;
        }
    }

    /// <summary>CQuestManager::vfunc_o10_20 (a quest's equipment require): FUN_1416d3af0's worn count is not 0; 0 without the own pc in
    /// the field (GetLocalPlayer, questmanager_2.cpp:2311).</summary>
    public bool WearsAny(uint[] items) => selfObject >= 0 && QuestBook.WearsAny(items, Me.Equips, Me.Outfit2);

    /// <summary>UpdateQuestProgress(silent): nothing without the own pc in the field (GetLocalPlayer, :1379-1380).</summary>
    void RecountQuestProgress(bool silent)
    {
        if (selfObject < 0) return;
        Quests.Recount(QuestHave, silent);
    }

    /// <summary>The quest list and the pinned list recount silently right after they are read (:995, :986).</summary>
    void RecountAfterQuestMessage(QuestMessage q)
    {
        if (q is QuestMessage.Load or QuestMessage.Pinned) RecountQuestProgress(true);
    }

    /// <summary>UpdateQuests' m_itemsDirty part (:690-692). UpdateQuests runs in the MyPC's update (mypc.cpp:2977), so the flag
    /// stays set while no own pc is in the field.</summary>
    void TickQuestRecount()
    {
        if (!questItemsDirty || selfObject < 0) return;
        questItemsDirty = false;
        RecountQuestProgress(false);
    }
}
