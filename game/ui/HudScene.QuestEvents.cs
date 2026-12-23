using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The quest log's and the minimap's quest event slots (<see cref="QuestEventListeners"/>) on the live quest
/// book.</summary>
public partial class HudScene
{
    Action unwatchQuestEvents;

    readonly QuestEventListeners questListeners = new();
    readonly QuestSounds questSounds = new();

    void WatchQuestEvents()
    {
        if (unwatchQuestEvents != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var l = questListeners;
        l.Data = id =>
        {
            try { return World.NpcTalk.ClientQuests(assets.Packs).Quest(id); }
            catch (Exception) { return null; }
        };
        l.QuestLog = () => questLogSide;
        l.Minimap = () => minimapSide;
        l.WorldMap = () => worldMap != null ? worldMapSide : null;
        l.ClearOpenedTalks = World.NpcTalk.ClearOpenedQuests;
        Action<int> started = l.Started, progress = l.Progress, rewarded = l.Rewarded, removed = l.Removed, tracking = l.Tracking;
        // the sounds play inside DecodeStart / DecodeProgress / Complete, before the dispatcher's listeners
        var sounds = questSounds;
        sounds.Data = l.Data;
        sounds.Record = live.Quests.Get;
        Action<int, int> result = l.Result;
        // OnQuest mode 0x1a: the open world map's exploration panel (questmanager_2.cpp:1109-1111)
        // and the round's item toast (:1112-1123)
        Action exploration = () =>
        {
            if (WorldMapOpen) worldMapSide.OnExplorationReward(live.Quests.Group, live.Quests.CompletedFieldMissions());
            EnsureRewardNotify().ShowFieldMissionReward((fieldMissionTable ??= WindowTables.Missions(assets.Packs)).GetReward(live.Quests.Group));
        };
        live.Quests.ExplorationRewarded += exploration;
        // the quest object's own texts (CQuest::DecodeProgress / Complete / ShowExpired, ShowQuestErrorMessage)
        var notices = questNotices = QuestNoticesFor(live);
        Action<int> noticeRewarded = null, noticeExpired = null, noticeStarted = null;
        Action<int, long[]> noticeProgress = null;
        Action<int> noticeError = null;
        if (notices != null)
        {
            noticeRewarded = notices.Rewarded; noticeExpired = notices.Expired;
            noticeStarted = notices.Started;
            // ShowRewards runs inside DecodeStart / Complete (Started / Rewarded call it in the client's place), before the quest sound
            live.Quests.Started += noticeStarted; live.Quests.Rewarded += noticeRewarded;
            noticeProgress = notices.ProgressDecoded; noticeError = code => notices.Error(code);
            live.Quests.Expired += noticeExpired;
            live.Quests.ProgressDecoded += noticeProgress; live.Quests.ErrorReceived += noticeError;
        }
        // each sound follows the quest object's texts of the same packet (the banner, then PlayRewardSound)
        var unwatchSounds = sounds.Watch(live.Quests);
        live.Quests.Started += started;
        live.Quests.ProgressUpdated += progress;
        live.Quests.Rewarded += rewarded;
        live.Quests.Removed += removed;
        live.Quests.TrackingChanged += tracking;
        live.Quests.ResultReceived += result;
        Action<Ms2.Net.Packets.PartyMessage> party = m => l.Party(m.Mode);
        live.Party.Applied += party;
        Action reloaded = l.Reloaded;
        live.Quests.Reloaded += reloaded;
        // UpdateQuestProgress's rise (questmanager_2.cpp:1418-1425): the progress text, the sound, the guide trigger 0x1d
        var unwatchRecount = Ms2.Ui.QuestRecountShow.Watch(live.Quests, notices, sounds, () => live.Guide);
        unwatchQuestEvents = () =>
        {
            unwatchRecount();
            unwatchSounds();
            live.Quests.Started -= started;
            live.Quests.ProgressUpdated -= progress;
            live.Quests.Rewarded -= rewarded;
            live.Quests.Removed -= removed;
            live.Quests.TrackingChanged -= tracking;
            live.Quests.ResultReceived -= result;
            live.Party.Applied -= party;
            live.Quests.Reloaded -= reloaded;
            live.Quests.ExplorationRewarded -= exploration;
            if (notices != null)
            {
                live.Quests.Rewarded -= noticeRewarded; live.Quests.Expired -= noticeExpired;
                live.Quests.Started -= noticeStarted;
                live.Quests.ProgressDecoded -= noticeProgress; live.Quests.ErrorReceived -= noticeError;
            }
            questNotices = null;
        };
    }

    void UnwatchQuestEvents()
    {
        unwatchQuestEvents?.Invoke();
        unwatchQuestEvents = null;
    }
}
