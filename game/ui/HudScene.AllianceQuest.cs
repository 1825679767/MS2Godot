using System;
using System.Linq;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

public partial class HudScene
{
    AllianceQuestDialogController allianceQuest;     // from open until the close
    MovieDialog allianceQuestMovie;                  // the movie, from open until the unload
    bool allianceQuestWatched;
    Action unwatchAllianceQuest;                     // WatchAllianceQuest's handlers, removed as the HUD leaves the tree

    bool AllianceQuestOpen => allianceQuest != null && !allianceQuest.IsClosed;

    /// <summary>An alliance officer npc's talk without a script opens UIAllinanceQuestDialog (CNpc::OpenTalkUi / CloseTalkUi of 0x4f50).</summary>
    void WatchAllianceQuest()
    {
        if (allianceQuestWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        allianceQuestWatched = true;
        Action<int> talkOpen = id => { if (id == AllianceQuestDialogController.UiId) OpenAllianceQuest(live); };
        Action<int> talkClose = id => { if (id == AllianceQuestDialogController.UiId && AllianceQuestOpen) allianceQuest.Close(); };
        // the dialog's UIQuestEventListener (vfunc_o178_2): a rewarded type 9 quest closes it
        Action<int> rewarded = id => { if (AllianceQuestOpen) allianceQuest.OnQuestRewarded(id); };
        live.TalkUiOpen += talkOpen;
        live.TalkUiClose += talkClose;
        live.Quests.Rewarded += rewarded;
        unwatchAllianceQuest = () =>
        {
            live.TalkUiOpen -= talkOpen;
            live.TalkUiClose -= talkClose;
            live.Quests.Rewarded -= rewarded;
            allianceQuestWatched = false;
        };
    }

    void OpenAllianceQuest(Ms2Godot.Net.LiveSession live)
    {
        if (AllianceQuestOpen || GuideRefusesOpen("AllianceQuestDialog")) return;
        if (allianceQuestMovie != null) { allianceQuestMovie.Host.Unload(); allianceQuestMovie.QueueFree(); allianceQuestMovie = null; }
        var npc = live.TalkNpcRow;
        var table = World.NpcTalk.ClientQuests(assets.Packs);
        var state = new Ms2Godot.Net.LiveQuestState(live.Quests, table, live.GameSession, live.CharacterId, PlayerLevel, live.FieldId, null)
        { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job, StampSource = live.HasStamp };
        var c = new AllianceQuestDialogController
        {
            Quests = table,
            State = state,
            Context = state,
            Rules = new Ms2.Quest.QuestRules(table, state),
            Fame = FameTextsNow(),
            NpcId = npc?.Id ?? 0,
            NpcKind = npc?.Kind ?? 0,     // CFameTable::GetAllianceByNpc compares CNpcData::GetKind (famegradedata.cpp:839), not GetNpcType
            NpcScripts = npc == null ? null : World.NpcTalk.Current?.ScriptTable?.Find(npc.Id),
            ScriptText = World.NpcTalk.Current?.ScriptTable is { } scripts
                ? s => scripts.Resolve(s, live.Me.User?.Name ?? hudModel.Player.Name, live.Me.User?.Gender ?? hudModel.Player.Gender)
                : null,
            NpcIllust = id => npc != null && id == npc.Id ? npc.Illust ?? "" : "",
            ItemCountByTag = tag => Ms2.Ui.Items.InventoryCount.ByTag(live.Items, hudModel.Tables.Items, tag, 0, live.CharacterId, live.ServerTime, live.OwnItemUsePc()),   // FUN_140a5f7b0 (uialliancequestdialog.cpp:664): the items the character can use
            Send = live.SendTalk,
            EndTalk = live.EndTalk,
        };
        c.ToggleShop += ToggleShopFromAlliance;
        c.PlayVoice += voice =>
        {
            if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me) World.NpcTalk.PlayVoiceAt(voice, me.GlobalPosition);
        };
        // CUIService::FUN_141add520 (@0x141add520, uiservice.cpp:1129) -> FUN_141add880 (:1437): confirm box, OK opens 0x4ec1 or searches by item name
        c.OpenMeretMarket += (text, item) =>
        {
            BindBoxAnswers();
            Ms2.Ui.Shop.MeratMarketDialogController.ShowAskOpenMeretMarket(
                text, item, MessageBoxQueue.Show,
                () => OpenMeratMarket(),
                search => OpenMeratMarketSearch(search));
        };
        c.Unloaded += () => { allianceQuestMovie?.Host.Unload(); allianceQuestMovie?.QueueFree(); allianceQuestMovie = null; };
        allianceQuest = c;
        allianceQuestMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"alliance quest: npc={c.NpcId} alliance={c.Alliance} load={allianceQuestMovie.Loaded}");
        uiRoot.AddChild(allianceQuestMovie);
    }

    /// <summary>onShop: the shop window (0x4e3b) closes when shown, else a loaded shop shows again (SetSearchDirty, FUN_141924680).</summary>
    void ToggleShopFromAlliance()
    {
        if (ShopOpen) shop.Close();
        else if (liveShop != null && liveShop.Info.ShopId != 0) OpenLiveShop();
    }

    // the live run's steps
    internal bool AllianceQuestIsOpen => AllianceQuestOpen;
    internal string AllianceQuestState => allianceQuest == null ? "none"
        : $"loaded={allianceQuestMovie?.Loaded} npc={allianceQuest.NpcId} alliance={allianceQuest.Alliance} rows=[{string.Join(",", allianceQuest.ListQuests().Select(d => d.Id))}]";
    internal void AllianceQuestCloseScripted() { if (AllianceQuestOpen) allianceQuest.Close(); }
}
