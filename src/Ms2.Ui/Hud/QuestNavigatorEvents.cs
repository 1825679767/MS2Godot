using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// CQuestNavigator's UIQuestEventListener slots (questnavigator.cpp:143-196) fed from the live quest book, as
/// CQuestManager::OnQuest (questmanager_2.cpp:942-1185) fires UIQuestEventDispatcher (uiquesteventlistener.cpp:222-320):
/// <list type="bullet">
/// <item>mode 2, a start: vfunc_1 -> vfunc_o178_1 for the general types (<see cref="QuestNavigator.OnQuestStarted"/>);</item>
/// <item>mode 3 and the recount, progress: vfunc_3 -> vfunc_o178_3 for the general types;</item>
/// <item>mode 4, a reward: vfunc_2 -> vfunc_o178_2 for the general types, which drops the quest from the beam;</item>
/// <item>mode 5, a result (result 0 removes the quest): vfunc_7 -> vfunc_o178_7 for every type, which keeps the selection;</item>
/// <item>modes 6 and 7, a give-up or an expiry: vfunc_5 -> vfunc_o178_5 for every type, which drops the quest;</item>
/// <item>mode 9, tracking: vfunc_6 -> vfunc_o178_6, which drops the quest once it is no longer tracked.</item>
/// </list>
/// Modes 0x15, 0x16, 0x17, 0x1e - 0x20 and 0x26 (the whole book) call no listener, so the selection stays; a selected quest the
/// book no longer has traces to nothing. Ours rebuilds the target context on them so a dropped quest's targets go at once.
/// </summary>
public static class QuestNavigatorEvents
{
    /// <summary>Subscribes <paramref name="nav"/> to <paramref name="book"/>'s quest events; the result unsubscribes.
    /// <paramref name="record"/> is the navigator's view of a quest record, null when the book has none.</summary>
    public static Action Watch(QuestBook book, QuestNavigator nav, Func<int, Ms2.Quest.QuestRecord> record)
    {
        Action<int> onStarted = id => { if (record(id) is { } r) nav.OnQuestStarted(r); };
        Action<int> onProgress = nav.OnQuestProgressed;
        Action<int> onRewarded = nav.OnQuestRewarded;
        Action<int, int> onResult = (_, _) => nav.OnQuestProgress();
        Action<int> onRemoved = nav.OnQuestDropped;
        Action<int> onTracking = id => { if (record(id) is { } r) nav.OnQuestTracking(r); };
        Action<int> onChanged = id => { if (id == 0) nav.OnQuestProgress(); };
        book.Started += onStarted;
        book.ProgressUpdated += onProgress;
        book.Rewarded += onRewarded;
        book.ResultReceived += onResult;
        book.Removed += onRemoved;
        book.TrackingChanged += onTracking;
        book.Changed += onChanged;
        return () =>
        {
            book.Started -= onStarted;
            book.ProgressUpdated -= onProgress;
            book.Rewarded -= onRewarded;
            book.ResultReceived -= onResult;
            book.Removed -= onRemoved;
            book.TrackingChanged -= onTracking;
            book.Changed -= onChanged;
        };
    }

    /// <summary>
    /// The navigator from the field change to the moment the field's contents are up. The client's CQuestNavigator is registered
    /// once and hears every quest packet; ours that traces is made with the field's contents, and a quest the server starts in
    /// between (the auto start asked for at the field entry) was selected by none. This one has no map and no beam: it restores
    /// the tracked quest (OnCreateMyPC), again when the whole book comes, and selects and drops through
    /// <see cref="QuestNavigator.SaveTracked"/>, from which the field's own navigator restores it. The result unsubscribes.
    /// </summary>
    public static Action WatchUntilFieldIsUp(QuestBook book, QuestNavigator nav, Func<int, Ms2.Quest.QuestRecord> record)
    {
        nav.OnCreateMyPc();
        var unwatch = Watch(book, nav, record);
        Action reloaded = nav.OnCreateMyPc;
        book.Reloaded += reloaded;
        return () =>
        {
            unwatch();
            book.Reloaded -= reloaded;
        };
    }
}
