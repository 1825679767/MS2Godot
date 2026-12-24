namespace Ms2.Ui.Hud;

/// <summary>
/// The opening condition of the lapenshard window, UILapenshardSystemDialog::vfunc_73 (@0x140c62000,
/// uilapenshardsystemdialog.cpp:2060). Behind the base dialog's condition: content <see cref="ShutdownContent"/> shut down refuses
/// with the common notice <see cref="ShutdownNotice"/>; then the constant LapenShardOpenQuestID must hold exactly two quest ids
/// (the client names them nNewbie then nQuest; in the data the first is the epic quest 20002391), else a silent refusal; the
/// window opens when the input handler is in debug mode or either quest is rewarded. Otherwise it refuses with a system notice
/// naming a quest: s_lapenshard_open_newbie_quest_message with the second quest's name for job group 1,
/// s_lapenshard_open_quest_message with the first quest's name for any other job group.
/// <para>The GMS2 client (maplestory2.exe GMS2_64, the same check @0x140688ef0) reads the constant as one quest id: 0 opens; a
/// rewarded quest or debug mode opens; else s_lapenshard_open_quest_message with that quest's name for every job group (the GMS2
/// exe has no newbie string). Its shutdown check (the same content, its id 0x5d there; notice <see cref="Gms2ShutdownNotice"/>)
/// comes after the quest passes. The GMS2 data holds one id there, so a one-id constant takes this rule.</para>
/// </summary>
public static class LapenshardOpenGate
{
    /// <summary>The newbie notice's common-string key (job group 1).</summary>
    public const string NewbieNoticeKey = "s_lapenshard_open_newbie_quest_message";
    /// <summary>The notice's common-string key for every other job group.</summary>
    public const string NoticeKey = "s_lapenshard_open_quest_message";
    /// <summary>CContentShutdown content id the KMS check reads (0x5b) and its common notice (FUN_141275260(0x2f7, 1, 1)).</summary>
    public const int ShutdownContent = 0x5b, ShutdownNotice = 0x2f7;
    /// <summary>The GMS2 check's notice (0x30a, @0x140689039). Its content id 0x5d (@0x140689026) is our <see cref="ShutdownContent"/>
    /// (<see cref="ContentShutdownState.FromGms2"/>).</summary>
    public const int Gms2ShutdownNotice = 0x30a;

    /// <summary>The verdict: <see cref="Open"/>, or a refusal with its notice: a common-string key naming <see cref="QuestId"/>, or
    /// a common string id (<see cref="NoticeId"/>, the shutdown notice); neither: refused without a notice.</summary>
    public readonly record struct Verdict(bool Open, string NoticeKey, int QuestId, int NoticeId = 0);

    static readonly Verdict Opened = new(true, null, 0);

    /// <summary>The quests list is the constant's values; <paramref name="isRewarded"/> is CQuestManagerCommon::IsQuestRewarded;
    /// <paramref name="isShutdown"/> is CContentShutdown::Get of a content id (null: nothing is shut down).</summary>
    public static Verdict Check(IReadOnlyList<int> quests, Func<int, bool> isRewarded, int jobGroup, bool debugMode, Func<int, bool> isShutdown = null)
    {
        isShutdown ??= _ => false;
        if (quests is { Count: 1 })
        {
            int q = quests[0];
            if (q != 0 && !isRewarded(q) && !debugMode) return new Verdict(false, NoticeKey, q);
            return isShutdown(ShutdownContent) ? new Verdict(false, null, 0, Gms2ShutdownNotice) : Opened;
        }
        if (isShutdown(ShutdownContent)) return new Verdict(false, null, 0, ShutdownNotice);
        if (quests == null || quests.Count != 2) return new Verdict(false, null, 0);
        if (debugMode) return Opened;
        foreach (int id in quests)
            if (isRewarded(id)) return Opened;
        return jobGroup == 1 ? new Verdict(false, NewbieNoticeKey, quests[1]) : new Verdict(false, NoticeKey, quests[0]);
    }
}
