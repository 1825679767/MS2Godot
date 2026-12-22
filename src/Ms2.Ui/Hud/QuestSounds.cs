using Ms2.Net.Packets;
using Ms2.Quest;
using QuestRecord = Ms2.Net.Packets.QuestRecord;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest packet's system sounds (CQuestManager::OnQuest, questmanager_2.cpp:1004-1047), through
/// <see cref="UiSound.Play"/> (PlaySystemSound):
/// <list type="bullet">
/// <item>a start (mode 2): CQuest::DecodeStart ends with PlayAcceptSound (questmanager_1.cpp:389-400, :295-300), the row's
/// notify acceptSoundKey, else "quest_accept";</item>
/// <item>progress (mode 3): CQuest::DecodeProgress ends with PlayProgressSound (:403-417, :303-306), "quest_complete"
/// when the quest is complete (IsComplete, :106-113) and "quest_progress" while it is not. Every count packet plays it,
/// so an interact object, a kill or a talk that counts toward a quest sounds once the server sends its count;</item>
/// <item>a reward (mode 4): CQuest::Complete ends with PlayRewardSound (:419-425, :309-314), the row's notify
/// completeSoundKey, else "quest_reward".</item>
/// </list>
/// CQuestManager::CreateQuestByType (questmanager_2.cpp:803-827) makes a CDailyMission for quest type 3 and a CEventMission
/// for type 5, whose three sounds are empty (questmissionclasses.cpp:116-120, :209-213). A quest without data is never
/// made (CQuest::Init, :1010), so it plays nothing.
/// CQuestManager::UpdateQuestProgress's own recount (questmanager_2.cpp:1418-1425) plays its sound itself:
/// <see cref="Recounted"/>, once per raised condition; the listeners it calls (<see cref="QuestBook.ProgressUpdated"/>) play none.
/// </summary>
public sealed class QuestSounds
{
    public const string Accept = "quest_accept", Progressed = "quest_progress", Completed = "quest_complete", Reward = "quest_reward";

    /// <summary>The quest's data, null when the quest data lacks it.</summary>
    public Func<int, QuestData> Data = _ => null;
    /// <summary>The quest book's record after the packet applied (QuestBook.Get).</summary>
    public Func<int, QuestRecord> Record = _ => null;

    /// <summary>The quest types whose class plays no sound: CDailyMission (3) and CEventMission (5).</summary>
    public static bool Silent(int type) => type is 3 or 5;

    /// <summary>Plays the sounds of the book's quest packets; returns the call that stops it. The progress sound belongs to the
    /// count packet (DecodeProgress, <see cref="QuestBook.ProgressDecoded"/>), not to every changed count: a recount also raises
    /// <see cref="QuestBook.ProgressUpdated"/>, and its sound is <see cref="QuestRecountShow"/>'s.</summary>
    public Action Watch(QuestBook book)
    {
        Action<int> started = Started, rewarded = Rewarded;
        Action<int, long[]> decoded = Decoded;
        book.Started += started; book.ProgressDecoded += decoded; book.Rewarded += rewarded;
        return () => { book.Started -= started; book.ProgressDecoded -= decoded; book.Rewarded -= rewarded; };
    }

    /// <summary>
    /// The count packet's sound. <paramref name="before"/> is the quest's counts before the packet.
    /// Differs from the client on purpose (GitHub issue #247): DecodeProgress always ends with PlayProgressSound, but a packet
    /// that changed no count of a quest with a condition the client counts itself (<see cref="QuestBook.IsConditionTypeCounted"/>)
    /// plays nothing here. The Maple2 servers send such a packet for an item_exist condition on every pickup; its count is
    /// ignored and the client's own recount of the same pickup plays the sound, so the two were heard as one sound twice as loud.
    /// </summary>
    public void Decoded(int id, long[] before)
    {
        if (Data(id) is { } d && Record(id)?.Progress is { } now && d.Conditions.Any(c => !QuestBook.IsConditionTypeCounted(c.Type))
            && now.AsSpan().SequenceEqual(before)) return;
        Progress(id);
    }

    QuestData Sounding(int id) => Data(id) is { } d && !Silent(d.Type) ? d : null;

    public void Started(int id)
    {
        if (Sounding(id) is { } d) UiSound.Play(d.AcceptSound.Length > 0 ? d.AcceptSound : Accept);
    }

    public void Progress(int id)
    {
        if (Sounding(id) is not { } d) return;
        var r = Record(id);
        UiSound.Play(r != null && QuestRules.IsComplete(d, r.State, r.Progress) ? Completed : Progressed);
    }

    /// <summary>
    /// UpdateQuestProgress's rise (questmanager_2.cpp:1420-1423): PlaySystemSound(quest->IsComplete() ? s_completeSound
    /// "quest_complete" : s_progressSound "quest_progress") straight from the manager, not the quest class's
    /// PlayProgressSound, so the daily and event missions (types 3, 5) sound here too.
    /// </summary>
    public void Recounted(int id)
    {
        if (Data(id) is not { } d) return;
        var r = Record(id);
        UiSound.Play(r != null && QuestRules.IsComplete(d, r.State, r.Progress) ? Completed : Progressed);
    }

    public void Rewarded(int id)
    {
        if (Sounding(id) is { } d) UiSound.Play(d.CompleteSound.Length > 0 ? d.CompleteSound : Reward);
    }
}
