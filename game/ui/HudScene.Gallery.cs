using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The gallery event board, UIGalleryEventDialog (0x4f59, movie uigalleryeventdialog) as <see cref="GalleryEventDialogController"/> over a
/// <see cref="GalleryBoard"/>. The game menu's gallery entry opens it (FUN_14193cf60 @0x14193cf60: the s_galleryevent_invalid_event notice without
/// an event, else ToggleDialog(0x4f59)). The EventReward packet's modes 7 to 9 are read by the dialog while it is up (CSceneStateGame::OnEventReward
/// @0x141735dd0 hands them to FUN_140c17200); mode 9 shows the reward notices first. A type 5 quest's event (<see cref="QuestEventListeners.Type5"/>)
/// of event mission kind 4 updates its card. The menu's count is GetCompletedCardCount (@0x140c17560).
/// </summary>
public partial class HudScene
{
    GalleryEventDialogController gallery;
    MovieDialog galleryMovie;
    Action unwatchGallery;
    GalleryBoard galleryBoard;
    Ms2Godot.Net.LiveQuestState galleryQuestState;
    Ms2.Quest.QuestTable galleryQuestTable;

    bool GalleryOpen => gallery != null && !gallery.IsClosed && galleryMovie != null;
    /// <summary>Scripted runs: whether the gallery board is up.</summary>
    public bool GalleryOpenScripted => GalleryOpen;

    GalleryBoard GalleryBoardOf(Ms2Godot.Net.LiveSession live)
    {
        if (galleryBoard != null) return galleryBoard;
        galleryQuestTable = World.NpcTalk.ClientQuests(assets.Packs);
        galleryQuestState = new Ms2Godot.Net.LiveQuestState(live.Quests, galleryQuestTable, live.GameSession, live.CharacterId, PlayerLevel, live.FieldId, null)
        { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job, StampSource = live.HasStamp };
        return galleryBoard = new GalleryBoard
        {
            Event = () => live.Galleries.Current,
            Values = live.UserValues,
            Quest = id => galleryQuestState.Get(id),
            Send = live.SendEventBox,
        };
    }

    /// <summary>Once per scene: the grant packet's modes 7 to 9 and the type 5 quest hook.</summary>
    void WatchGallery()
    {
        if (unwatchGallery != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        GalleryBoardOf(live);
        Action<EventRewardGrant> granted = g =>
        {
            if (g.Mode is < 7 or > 9 || !GalleryOpen) return;                    // FUN_140c17200 runs only while the dialog is open
            if (g.Mode == 9)
                foreach (var (itemId, value) in g.Items) EnsureRewardNotify().ShowItemReward(itemId, value);   // FUN_141abf6e0 (FindRewardNotify 20061)
            gallery.OnGrant(g.Mode, g.Index);
            gameMenu?.UpdateNotifyCount(GalleryEventDialogController.UiId);
        };
        live.EventRewardGranted += granted;
        Action<int> type5 = id => { if (GalleryOpen) gallery.OnQuestEvent(id); };
        questListeners.Type5 += type5;
        unwatchGallery = () =>
        {
            live.EventRewardGranted -= granted;
            questListeners.Type5 -= type5;
            if (gallery != null && galleryMovie != null) gallery.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
            if (galleryMovie != null) { galleryMovie.Host.Unload(); galleryMovie.QueueFree(); galleryMovie = null; }
            gallery = null;
            unwatchGallery = null;
        };
    }

    /// <summary>The menu's gallery count: GetCompletedCardCount (@0x140c17560).</summary>
    int GalleryNotifyCount() => Ms2Godot.Net.LiveSession.Instance is { } live ? GalleryBoardOf(live).CompletedCardCount() : 0;

    /// <summary>FUN_14193cf60 (@0x14193cf60): the notice without an event, else ToggleDialog(0x4f59).</summary>
    void GalleryMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.Galleries.Current == null) { SystemNotice("s_galleryevent_invalid_event"); return; }
        if (GalleryOpen) { gallery.Close(); return; }
        OpenGallery();
    }

    void OpenGallery()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || GalleryOpen) return;
        if (GuideRefusesOpen("GalleryEventDialog")) return;
        WatchGallery();
        if (galleryMovie != null) { galleryMovie.Host.Unload(); galleryMovie.QueueFree(); galleryMovie = null; }
        var table = galleryQuestTable;
        var state = galleryQuestState;
        var c = new GalleryEventDialogController(GalleryBoardOf(live))
        {
            QuestName = table.QuestName,
            ConditionLines = id => table.ConditionLines(id, state),
            CardReward = id => table.Quest(id)?.Complete.ChoiceRewards is { Count: > 0 } r ? (r[0].ItemId, r[0].Rank, r[0].Count) : null,
            EventMission = id => table.Quest(id)?.EventMission,
            Notice = SystemNotice,
            ActionKeyDown = CompactActionDown,
            IsPreviewHudOn = () => itemPreviewHudOn,            // ItemPreviewMgr::IsHudOn (uigalleryeventdialog.cpp:505)
            PreviewItem = item => OpenItemPreview(item, 0),     // ItemPreviewMgr::OpenPreview(item, 0) (uigalleryeventdialog.cpp:505)
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (galleryMovie == m) { galleryMovie = null; gallery = null; }
            gameMenu?.OnDialogClosed(0x4f59);
        };
        gallery = c; galleryMovie = m;
        GD.Print($"gallery event: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f59);
    }

    /// <summary>Scripted runs: the state of the board, for the log.</summary>
    public string GalleryText() =>
        $"gallery open={GalleryOpen} event={Ms2Godot.Net.LiveSession.Instance?.Galleries.Current?.Id}";
}
