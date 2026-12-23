using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The mastery dialog: UIMasteryDialog (0x4f1e, movie uimasterydialog) over CMasteryTable's recipes and the session's mastery
/// state. Live, the reward and craft requests go out (Mastery modes 1 and 2); offline, nothing is learned and the sends are
/// logged. The C++ side lives with the HUD: the dialog's item and Mastery listeners work before the first open.
/// </summary>
public partial class HudScene
{
    MasteryController mastery;              // its C++ side, from the HUD's build
    MovieDialog masteryMovie;               // the movie, from open until the close
    static readonly MasteryData offlineMastery = new();
    Action unwatchMastery;

    bool MasteryOpen => masteryMovie != null && mastery?.IsClosed == false;

    /// <summary>
    /// The quest tables' CReservedWordTable for the recipes' habitat links (CMasteryReceipe::m_strHabitat, its Load calls
    /// GetWorldMapLink(id, "#909090")): the map names and the world map's searchable fields.
    /// </summary>
    /// <summary>The server clock (GetServerTime), the item expiry test's now.</summary>
    long MasteryNow() => Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    Ms2.Quest.QuestTable MasteryQuestTable() => SessionQuestTable();

    /// <summary>
    /// The dialog's C++ side and its listeners: the item changes (a tab-1 ingredient redoes the list), the Mastery packets
    /// (OnMastery, scenestategame.cpp:3920), the player's damage (a hit cancels a craft, OnDamagedMyPC @0x140eb5320) and
    /// the craft result notices (FUN_140b6d710).
    /// </summary>
    void Mastery()
    {
        unwatchMastery?.Invoke();
        var live = Ms2Godot.Net.LiveSession.Instance;
        var table = hudModel.Tables.MasteryRecipes;
        var data = live?.Mastery ?? offlineMastery;
        if (live != null) live.MasteryTable = table;
        if (mastery == null)
        {
            var c = mastery = new MasteryController
            {
                Table = table,
                Data = data,
                World = () => hudModel,
                CastingBar = CastingBar,
                ItemCount = id => live == null ? 0 : Ms2.Ui.Items.InventoryCount.ById(live.Items.All, hudModel.Tables.Items, id, 0,
                    live.CharacterId, MasteryNow(), live.OwnItemUsePc()),
                ItemCountRank = (id, rank) => live == null ? 0 : Ms2.Ui.Items.InventoryCount.ById(live.Items.All, hudModel.Tables.Items, id, rank,
                    live.CharacterId, MasteryNow(), live.OwnItemUsePc()),
                ItemCountByTag = tag => live == null ? 0 : Ms2.Ui.Items.InventoryCount.ByTag(live.Items, hudModel.Tables.Items, tag, 0,
                    live.CharacterId, MasteryNow(), live.OwnItemUsePc()),   // FUN_140a5f7b0 (uimasterydialog.cpp:862): the items the character can use
                IsQuestActive = id => live?.Quests.Get((int)id)?.State == 1,
                WorldMapLink = (id, color) => MasteryQuestTable().Words.GetWorldMapLink(id, color),
                AbilityRate = type => live?.OwnAbilityRate(type) ?? 0f,
                HomeField = MasteryHomeField,
                MyHome = () => Ms2Godot.Net.LiveSession.Instance is { CubeMap: { } map } s && MasteryHomeField()
                    && Ms2.Ui.HomeOptionRows.CanChange(true, map.PlotMode == 1, map.Owner, s.OwnAccountId),
                // the rate's owner test (server myHome), shared with the marks; MyHome above is only the home word
                RateMyHome = () => Ms2Godot.Net.LiveSession.Instance?.GatheringMyHome ?? true,
                Notice = text =>
                {
                    if (SystemText == null) return;      // ShowSystemNotice needs the system text, then shows even ""
                    SystemText.ShowMessage(text ?? "", Ms2.Ui.Hud.SystemTextController.Warning, 0);
                    ChatLog.AddSystemLine(text ?? "", Ms2.Ui.Hud.TalkKind.SystemNotice);
                },
            };
            c.SendReward += id =>
            {
                if (live != null) live.SendTalk(new MasteryRewardRequest(id));
                else GD.Print($"mastery: reward {id} not sent (offline)");
            };
            c.SendHousingReward += grade =>
            {
                if (live != null) live.SendTalk(new HousingGradeRewardRequest(grade));
                else GD.Print($"mastery: housing grade {grade} reward not sent (offline)");
            };
            c.HousingClaimable = () => live == null || !hudModel.HasLocalPlayer ? 0
                : live.Housing.ClaimableGrades(MasteryInterior(), hudModel.Tables.Items.Get, hudModel.Player.JobGroup);
            c.MasteryInterior = MasteryInterior;
            c.Housing = () => live?.Housing;
            c.HousingItems = () => hudModel.Tables.Housing;
            // uimasterydialog.cpp:1036: DAT_143ab2e20.FindItemById, the furnishing storage OnFurnishingStorage fills
            // (scenestategame.cpp:2737-2765), not the bag
            c.HasOwnedFurniture = id => live != null && live.StoredFurnishing.ContainsValue(id);
            c.OwnedFurnitureIds = () => live == null ? System.Array.Empty<int>() : live.StoredFurnishing.Values;
            c.IsAchieveGradeCleared = (id, lv) => live?.Achieves.IsGradeCleared(id, lv) == true;
            c.SendCraft += id =>
            {
                if (live != null) live.SendTalk(new MasteryCraftRequest(id));
                else GD.Print($"mastery: craft {id} not sent (offline)");
            };
            c.SendScrollCraft += id =>
            {
                if (live != null) live.SendTalk(new EnchantScrollCraftRequest(id));
                else GD.Print($"mastery: scroll craft {id} not sent (offline)");
            };
            c.SendChatCommand += text => GD.Print($"mastery: chat command {text}");
            // UIMasteryObjectMark's lack-mastery test (CMasteryManager::FUN_140b6d470, @0x140e5b720) asks this dialog's precheck
            sinks.Own(v => Ms2Godot.Net.LiveMasteryMarks.Insufficient = v, () => Ms2Godot.Net.LiveMasteryMarks.Insufficient,
                id => c.CraftBlocked(id) != MasteryController.CraftBlock.None, static _ => false);
            c.Unloaded += () =>
            {
                masteryMovie?.Host.Unload();
                masteryMovie?.QueueFree();
                masteryMovie = null;
                gameMenu?.OnDialogClosed(0x4f1e);
            };
        }
        Action<long> onBag = _ => { if (masteryMovie != null) mastery.OnItemChanged(-1); };
        // CSceneStateGame::OnMastery (scenestategame.cpp:3920) over MasteryEvents' decisions. The client's early return
        // without a local player is the live session's (it raises these only with the own user block). Types 5 and 6
        // refresh homemade cube loop sounds via CFunctionCubeService::FUN_141232260 (:3987-3988); the item lists go to
        // the reward notice 0x4e5d.
        Action<MasteryMessage, uint, int, bool> onMastery = (m, gain, oldGrade, up) =>
        {
            switch (m)
            {
                case MasteryMessage.ExpChanged e:
                {
                    if (e.Type == 1) hudModel.Player.FishingMastery = (uint)e.Exp;   // PC::GetMastery(1), the fishing mastery
                    var mt = live?.MasteryTable ?? Ms2.Ui.Items.MasteryRecipeTable.Empty;
                    if (MasteryEvents.OnExpNotice(e.Type, gain, oldGrade, up, mt.Grade(e.Type, (uint)e.Exp), mt.MaxGrade(1),
                            g => hudModel.Tables.Common(Ms2.Ui.FishingSpots.LevelKey(g)), e.SubType, live?.GameRuleSales) is { } note)
                        ChatLog.AddSystemLine(Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(note.Key) ?? "", note.Arg), note.Kind);   // scenestategame.cpp:3938-3982
                    var u = MasteryEvents.OnExpChanged(e.Type, up);
                    if (u.InstrumentBar && InstrumentOpen) instrumentDialog.UpdateMasteryBar();   // scenestategame.cpp:3950-3954
                    if (u.FisherBook && FishingBookOpen) fishingBook.SetFisher();                 // scenestategame.cpp:3945-3948
                    if (u.Dialog) mastery.OnMasteryChanged(e.Type, u.Tabs);        // FUN_140eb4c10(nType, bGradeUp)
                    if (u.GameMenu) gameMenu?.UpdateNotifyCount(0x4f1e);           // FUN_141938190 on a grade up
                    if (u.HomemadeCubeSounds) live?.RefreshHomemadeCubeSounds();   // scenestategame.cpp:3987-3988: CFunctionCubeService::FUN_141232260
                    if (u.FieldObjects != 0) live?.InteractObjects?.RefreshStateEffects(u.FieldObjects);   // FUN_141bc5e20(6)
                    break;
                }
                case MasteryMessage.RewardReceived r:
                {
                    EnsureRewardNotify()?.ShowMasteryItems(r.Items);                // scenestategame.cpp:4033-4040: FUN_141abf6e0 per item
                    var u = MasteryEvents.OnRewardReceived((uint)r.RewardId);
                    if (u.LevelGuide) mastery.AddLevelGuide(u.Type, u.Grade);
                    if (u.Dialog) mastery.UpdateSubTabsAndRewards();               // FUN_140eb4be0, no pending sub
                    if (u.GameMenu) gameMenu?.UpdateNotifyCount(0x4f1e);
                    break;
                }
                case MasteryMessage.Crafted c:                                         // mode 2
                    EnsureRewardNotify()?.ShowMasteryItems(c.Items);                   // scenestategame.cpp:4056-4063
                    mastery.SetPendingSub(c.Type);
                    break;
                case MasteryMessage.Result x: mastery.ShowCraftResult(x.Code); break;  // mode 3, FUN_140b6d710
            }
        };
        // MyPC::vfunc_113 posts the damage record of a hit on the own player (mypc.cpp:1265); the dialog cancels the
        // craft when its total damage is negative (OnDamagedMyPC).
        Action<long> onDamage = total => { if (MasteryEvents.CancelsCraft(total)) mastery.OnDamaged(total); };
        // ResponseCube mode 0x27 (scenestategame.cpp:10578-10588): refreshes housing tab, sub-tabs/rewards, and game menu badges (0x4f1e + 0x16)
        Action onHousingGrade = () =>
        {
            mastery.UpdateHousing();
            mastery.UpdateSubTabsAndRewards();
            gameMenu?.UpdateNotifyCount(0x4f1e);
            gameMenu?.UpdateHomeNotifyCount();
        };
        Action<int> onHomemadePending = type => mastery?.SetPendingSub(type);
        Action onMasteryEnv = () =>
        {
            mastery?.RefreshProductionSub();
            mastery?.UpdateSubTabsAndRewards();
        };
        if (live != null)
        {
            live.Items.Changed += onBag;
            live.MasteryReceived += onMastery;
            live.MasteryEnvChanged += onMasteryEnv;
            live.SelfDamaged += onDamage;
            live.HousingGradeChanged += onHousingGrade;
            live.HomemadeMasteryPending += onHomemadePending;
        }
        gameMenu?.UpdateNotifyCount(0x4f1e);   // if GameMenu opened synchronously before Mastery(), refresh 0x4f1e now
        unwatchMastery = () =>
        {
            if (live == null) return;
            live.Items.Changed -= onBag;
            live.MasteryReceived -= onMastery;
            live.MasteryEnvChanged -= onMasteryEnv;
            live.SelfDamaged -= onDamage;
            live.HousingGradeChanged -= onHousingGrade;
            live.HomemadeMasteryPending -= onHomemadePending;
        };
    }

    /// <summary>CUIService::ToggleDialog(0x4f1e): open when closed, else vfunc_67.</summary>
    void ToggleMastery()
    {
        if (MasteryOpen) mastery.Close();
        else OpenMastery();
    }

    void OpenMastery()
    {
        if (mastery == null) Mastery();
        if (masteryMovie != null) { masteryMovie.Host.Unload(); masteryMovie.QueueFree(); masteryMovie = null; }
        mastery.CastingBar = CastingBar;
        masteryMovie = new MovieDialog(assets, mastery, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(masteryMovie);
        gameMenu?.OnDialogOpened(0x4f1e);
    }

    int masteryHomeFieldId = int.MinValue;
    bool masteryHomeFieldIs;
    /// <summary>FUN_1410d2f10 for the recipe rows: the field's map type read once per field id, not once per row
    /// (FieldData.FindById parses the row on each call).</summary>
    bool MasteryHomeField()
    {
        if (Ms2Godot.Net.LiveSession.Instance?.FieldId is not int id) return false;
        if (id != masteryHomeFieldId) (masteryHomeFieldId, masteryHomeFieldIs) = (id, HomeOptionHost.FieldIsHome(assets.Packs, id));
        return masteryHomeFieldIs;
    }
}
