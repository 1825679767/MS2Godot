using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The dungeon room window, UIDungeonRoomDialog (0x4ebd, movie uidungeonroomdialog), over the session's record manager. The client
/// keeps one persistent UI object that its openers prime with the set-before-load calls (SetPortalId, SetGroupType, SetRoom,
/// OpenDungeonOrRoom) and open; here each open makes a fresh controller and applies the same calls (an open one is closed first, as the
/// portal action does, actionkeyobject.cpp:1076-1190). Openers: the hotkey (action 400037, keytable.cpp:828), the portal types 8, 0xc, 0xe
/// and 0x11 (<see cref="Ms2.Ui.PortalAction"/>), the level-up guide's dungeon rows and the party "dungeonRoom" chat link; the portal's
/// leave closes it. Its 0x53 and 0x1A handlers are fed from the party book and the session.
/// The other openers are wired too: the control center's bookmark button (OnBookmark, uidungeoncategory.cpp:654: <c>OpenBookmarkRoomDialog</c>
/// in HudScene.DungeonControlCenter.cs), the world map's OnDungeon and tile and search icons (uiworldmapdialog.cpp:586-603, <see cref="WireWorldMapDungeons"/>),
/// the minimap portal click (uiminimapentity.cpp:689, <see cref="WireMinimapDungeons"/>), the guild window's dungeon button (uiguilddialog.cpp:1230,
/// HudScene.Guild.cs) and the dungeon extra reward event (gameeventcli.cpp:741, <c>extraReward</c> in <see cref="WatchDungeonRoom"/>). The
/// <see cref="DungeonRoomHooks"/> are all fed (the VIP dialog by <c>ToggleVip</c>), with one left as it is for a written reason (the solo
/// enter's debug title bit, which no server sends); the gear score is the live one
/// (FUN_14152ea50: the own proxy's, MyCharacter.GearScore, which the 0x7E proxy packets set and update).
/// </summary>
public partial class HudScene
{
    DungeonRoomDialogController dungeonRoom;
    MovieDialog dungeonRoomMovie;
    Action unwatchDungeonRoom;

    bool DungeonRoomOpen => dungeonRoom != null && !dungeonRoom.IsClosed;
    const int DungeonRoomDialogId = 0x4ebd;   // UIDungeonRoomDialog's eUIClassID

    /// <summary>The portal and record hooks of the session, the 0x53 and 0x1A feeds; once per scene, after <see cref="WatchParty"/>.</summary>
    void WatchDungeonRoom()
    {
        if (unwatchDungeonRoom != null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        Action<PartyMessage> applied = msg =>
        {
            if (!DungeonRoomOpen) return;
            dungeonRoom.OnPartyApplied(msg);                    // UIDungeonRoomDialog::OnPartyPacket
            dungeonRoom.OnRoomPacket53(msg.Mode);               // OnRoomPacket53 (the same 0x53 packet)
        };
        Action<int, int> roomPacket = (cmd, type) => { if (DungeonRoomOpen) dungeonRoom.OnRoomPacket(cmd, type); };
        // GameEventDungeonExtraRewardCli::OnStart and vfunc_6 (gameeventcli.cpp:737-752): the open window's RefreshReward
        Action extraReward = () => { if (DungeonRoomOpen) dungeonRoom.RefreshReward(); };
        // NotifyDungeonEnterState, registered at uidungeonroomdialog.cpp:1904: the open window's OnNotifyEnterState (:2212)
        Action enterState = () => { if (DungeonRoomOpen) dungeonRoom.OnNotifyEnterState(); };
        var book = partyBook;
        if (book != null) book.Applied += applied;
        if (live != null)
        {
            live.DungeonEnterTable.Changed += enterState;
            live.DungeonExtraRewards.Changed += extraReward;
            live.DungeonRoomPacket += roomPacket;
            // PortalAction::OpenDungeonRoomDialog (@0x140956290): OpenDungeonOrRoom(portalId); no room, no dialog (s_msg_preparing)
            live.OpenDungeonRoomDialog = portalId => OpenDungeonRoom(c => { c.SetPortalId(portalId); return c.OpenDungeonOrRoom((uint)portalId); });
            // PortalAction::OpenDungeonRoomDialogWithMode (@0x1409569a0): SetGroupType(mode), SetPortalId(portalId)
            live.OpenDungeonRoomDialogWithMode = (portalId, mode) => OpenDungeonRoom(c => { c.SetGroupType(mode); c.SetPortalId(portalId); return true; });
            // PortalAction::FUN_140956a20 (@0x140956a20): OpenRoom(portalId), SetPortalId(portalId); opens whatever OpenRoom found
            live.OpenDungeonRoomDialogRoom = portalId => OpenDungeonRoom(c => { c.OpenRoom((uint)portalId); c.SetPortalId(portalId); return true; });
            // PortalAction::vfunc_3 (@0x140955990): CloseDialog(0x4ebd) when open
            live.CloseDungeonRoomDialog = () => { if (DungeonRoomOpen) dungeonRoom.Close(); };
        }
        unwatchDungeonRoom = () =>
        {
            if (book != null) book.Applied -= applied;
            if (live != null)
            {
                live.DungeonRoomPacket -= roomPacket;
                live.DungeonEnterTable.Changed -= enterState;
                live.DungeonExtraRewards.Changed -= extraReward;
                live.OpenDungeonRoomDialog = null; live.OpenDungeonRoomDialogWithMode = null;
                live.OpenDungeonRoomDialogRoom = null; live.CloseDungeonRoomDialog = null;
            }
            if (DungeonRoomOpen) dungeonRoom.Close();
        };
    }

    /// <summary>The minimap entity click's opener (uiminimapentity.cpp:689-694): RequestCloseDialog(0x4ebd), OpenDungeonOrRoom(portal id), OpenDialog.</summary>
    void WireMinimapDungeons(Ms2.Ui.Hud.MinimapController c)
    {
        c.OpenDungeonOrRoomDialog = id => { bool ok = false; OpenDungeonRoom(d => ok = d.OpenDungeonOrRoom(id)); return ok; };
        c.OpenBossRewardPreview = OpenBossRewardPreview;
    }

    /// <summary>
    /// The world map's openers (uiworldmapdialog.cpp:586-603, :659-664, :694-700): RequestCloseDialog(0x4ebd), then OpenDungeonOrRoom or
    /// OpenRoom, then OpenDialog. They set no portal id and leave the group (m_180) alone, unlike the portal openers.
    /// </summary>
    void WireWorldMapDungeons(Ms2.Ui.Hud.WorldMapController c)
    {
        c.OpenDungeonOrRoomDialog = id => { bool ok = false; OpenDungeonRoom(d => ok = d.OpenDungeonOrRoom(id)); return ok; };
        c.OpenRoomDialog = id => OpenDungeonRoom(d => { d.OpenRoom(id); return true; });
        c.OpenBossRewardPreview = OpenBossRewardPreview;
        c.WorldChampionReward = WorldChampionMode8;
        // MapTile::FUN_141b94b90 (wireframemanager.cpp:117): the room's days against GetServerDayOfWeek
        c.DungeonOpenToday = id => hudModel.Tables.DungeonRooms.GetRoom(id)?.OpenOn(Ms2.Net.MsTime.LocalTm(
            Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).DayOfWeek) ?? true;
    }

    /// <summary>ToggleDialog(0x4ebd): an open window closes (vfunc_67), a closed one opens as it is (no room: the first group that has rooms).</summary>
    void ToggleDungeonRoom()
    {
        if (DungeonRoomOpen) { dungeonRoom.Close(); return; }
        OpenDungeonRoom(null);
    }

    /// <summary>The party link "dungeonRoom,&lt;room&gt;" (uimessenger.cpp:2350) and the level-up guide's rows (uilevelupguidedialog.cpp:346): OpenRoom,
    /// then the open whatever it found, so a room that is not available shows its box over the window on its first group.</summary>
    void OpenDungeonRoomOf(int room) =>
        OpenDungeonRoom(c => { c.ResetGroup(); c.OpenRoom((uint)room); return true; });

    /// <summary>
    /// OpenDialog(0x4ebd) after the opener's calls. <paramref name="prime"/> runs on the new controller before the movie loads and
    /// answers false when the opener refused (OpenDungeonOrRoom found no room, so nothing opens).
    /// </summary>
    void OpenDungeonRoom(Func<DungeonRoomDialogController, bool> prime)
    {
        if (GuideRefusesOpen("DungeonRoomDialog")) return;
        if (DungeonRoomOpen) dungeonRoom.Close();               // the openers close the open dialog first (:1085, :1176, :1190)
        if (dungeonRoomMovie != null) { dungeonRoomMovie.Host.Unload(); dungeonRoomMovie.QueueFree(); dungeonRoomMovie = null; }
        dungeonRoom = null;                                     // its movie is gone, so its close tween never ends: a refused open must not leave it open
        WatchDungeonRoom();
        dungeonModel ??= NewModel(hudModel);
        var tables = dungeonModel.Tables;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new DungeonRoomDialogController(partyBook)
        {
            PreloadTables = tables,
            Records = live?.DungeonRecords ?? new DungeonRecordBook { PlayerLevel = () => hudModel.Player.Level },
            Send = p =>
            {
                if (live != null) live.SendParty(p);
                else GD.Print($"dungeon room: offline, not sent: {p}");
            },
            NoticeText = SystemNoticeText,
            Notice = key => SystemNoticeText(tables.Common(key) ?? ""),
            KeyBox = key => MessageBoxQueue.ShowMessageBox(tables.Common(key) ?? "", 0, null, ""),
            LocalPlayer = () => hudModel.HasLocalPlayer ? ((ushort, uint)?)((ushort)hudModel.Player.Level, live?.Me.GearScore ?? 0u) : null,
            LocalJobGroup = () => hudModel.Player.JobGroup,
        };
        c.Hooks.LocalName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "";
        c.Hooks.SelfCharacterId = () => live?.CharacterId ?? PartyFixture.SelfCharacterId;
        c.Hooks.IsVip = () => live == null ? null : live.Me.PremiumTime > live.ServerTime;              // PC::IsVip
        c.Hooks.ClearState = id => live?.DungeonEnterStateOf((int)id);                                  // CMyCharacter::GetDungeonEnterState
        c.Hooks.Mission = tables.DungeonMissionInfo;                                                     // DungeonMissionDataTable.GetMission
        c.Hooks.MemberClearState = (member, id) => live?.Party.Find(member)?.Counter((int)id);          // CPartyMember::counters.Get
        if (live != null)
        {
            c.Hooks.AchieveName = id => AchieveTextsFor(live.Achieves).Name(id);
            c.Hooks.Achieves = () => AchieveTextsFor(live.Achieves);                                     // ShowAchieveTooltip :2293
        }
        if (LobbyFeatures.RegionOf(assets.Packs) == 2)   // the global data
        {
            c.Hooks.CurrentSeason = () => tables.DungeonRooms.GetCurrentSeason(GuildServerTime(), Ms2.Net.MsTime.CalcZoneOffset);
            c.Hooks.FindCoupon = tag => live?.GameProfile?.IsGms2 == true ? BagItemByTag(tag) : null;   // only a global session's request carries the item
        }
        c.Hooks.Language = () => GameOptions.Language;                                                  // GetLanguage
        c.Hooks.AdditionalEffectActive = id => ownBuffs?.Has(id, 0, 0, 1);                              // AdditionalCliList::FUN_140970020(id, 0, 0, 1), :747
        c.Hooks.EnterBlocked = () => live?.InDungeonField == true;                                       // FUN_140930b40
        // FUN_140d9f5d0(3): the IgDun bit of the DebugState titles (notifydebugstate.cpp:112, :220-240); no server sends 0xd9
        c.Hooks.SoloAllowed = () => false;
        c.Hooks.OpenAchievement = id =>                                                                  // OnRequireCondition :1452-1455: FUN_1418aa9b0(id)
        {
            if (achieve == null) OpenAchieve();
            achieve?.ShowTrophy(id);
        };
        c.Hooks.OpenVip = ToggleVip;   // :1460
        if (live != null)
        {
            c.Hooks.AchieveCompleted = id => live.Achieves.Find(id)?.IsCompleted ?? false;               // CAchieveManager::IsCompleted, :779
            c.Hooks.TimeLimitRanges = live.DungeonRoomEvents.TimeLimitRanges;                            // CGameRule::GetEventTimeLimitDungeonRanges, :727
            c.Hooks.OpenPeriod = live.DungeonRoomEvents.OpenPeriod;                                      // CGameEventValueDungeonOpenPeriod::GetPeriod, :761
            c.Hooks.IsGms2 = () => live.GameProfile?.IsGms2 == true;
            c.Hooks.EventBoxIds = live.DungeonRoomEvents.EventBoxIds;                                    // CGameRule::FUN_14047b300, RefreshRewardPreview :976
            c.Hooks.KeyDown = KeyIdDown;                                                                 // CInputKeyHandler::IsKeyDown, RefreshRewardPreview :985
            c.Hooks.HelperBonus = () => live.DungeonRoomEvents.HelperBonus;                              // CGameEventValueDungeonHelperBonus::GetBonus, :841
            var use = new Ms2.Ui.Hud.PcItemUse.Pc { ServerTime = () => live.ServerTime };
            c.Hooks.RecommendWeaponEquipped = () =>                                                      // MyPC::FUN_1415272b0 (mypc.cpp:1887), :717
            {
                if (live.Me.Equips == null || !hudModel.HasLocalPlayer) return null;
                use.PcBangGrade = live.Me.User?.PcBangGrade ?? 0; use.PremiumTime = live.Me.PremiumTime;
                use.Manager = live.Wedding; use.CharacterId = live.CharacterId;
                return Ms2.Ui.Hud.PcItemUse.WearsRecommendedWeapon(
                    live.Me.Equips.Where(it => (Ms2Godot.Net.LiveSession.WornLayer(it.Id) ?? 0) == 0),
                    hudModel.Tables.Items.Get, hudModel.Tables.ItemModels, hudModel.Player.JobGroup, use);
            };
        }
        if (prime != null && !prime(c)) return;
        var m = new MovieDialog(assets, c, dungeonModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (dungeonRoomMovie == m) dungeonRoomMovie = null;
        };
        dungeonRoom = c; dungeonRoomMovie = m;
        GD.Print($"dungeon room: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    // ---- scripted live runs (MS2_LIVE_PARTY "dungeonroom") ----

    /// <summary>Scripted runs: the open key (action 400037).</summary>
    public void DungeonRoomKey() => ToggleDungeonRoom();

    /// <summary>Scripted runs: the world map's dungeon icon (the movie's onClickSearchInfoIcon with the kind "dungeon", uiworldmapdialog.cpp:686-704)
    /// on <paramref name="room"/>. False when the map did not open.</summary>
    public bool WorldMapDungeonIcon(uint room)
    {
        if (!WorldMapOpen) OpenWorldMap();
        if (worldMapSide == null || worldMap == null) return false;
        worldMapSide.OnCallback("onClickSearchInfoIcon", new object[] { "dungeon", (double)room });
        return true;
    }

    /// <summary>Scripted runs: closes the world map.</summary>
    public void CloseWorldMapLive() { if (WorldMapOpen) worldMapSide.Close(); }

    /// <summary>Scripted runs: a click on the first minimap mark with a type 8 portal (MinimapController.ClickMark). The text names the
    /// portal marks the field has; null when the minimap or such a mark is missing.</summary>
    public string MinimapType8Click()
    {
        if (minimapSide == null) return null;
        var marks = minimapSide.Marks;
        string all = string.Join(",", marks.Where(m => m.HasPortal).Select(m => $"{m.PortalId}:t{m.PortalType}"));
        var mark = marks.FirstOrDefault(m => m.HasPortal && m.PortalType == 8);
        if (mark == null) return $"no type 8 mark; portal marks [{all}]";
        minimapSide.ClickMark(mark);
        return $"clicked portal {mark.PortalId} (feature 0x1a {minimapSide.Model.IsFeatureEnabled(MinimapController.DungeonRoomFeature)}); portal marks [{all}]";
    }

    /// <summary>Scripted runs: the guild window opened and its dungeon button pressed (the movie's onOpenDungeonDialog). False when the
    /// window did not open.</summary>
    public bool GuildDungeonButton()
    {
        OpenGuild();
        if (guild == null || !GuildOpen) return false;
        guild.OnCallback("onOpenDungeonDialog", System.Array.Empty<object>());
        return true;
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string DungeonRoomText() => !DungeonRoomOpen
        ? "closed"
        : $"open load={dungeonRoomMovie?.Loaded} room={dungeonRoom.Room?.Id} group={dungeonRoom.CurrentGroup} rooms={dungeonRoom.Rooms.Count} " +
          $"groups={dungeonRoom.GroupIds.Count} portal={dungeonRoom.PortalId} panel={(dungeonRoom.Panel != null)}";

    /// <summary>Scripted runs: which of the room panel's helper widgets show, a letter each: h find a helper, m find a member, c the
    /// helper reward's coin, x change the expert.</summary>
    public string DungeonRoomHelperWidgets()
    {
        if (!DungeonRoomOpen || dungeonRoomMovie?.Host is not { } h || h.Child("m_dungeonInfo") is not { } info) return "closed";
        string shown = "";
        foreach (var (letter, name) in new[] { ("h", "m_findHelperButton"), ("m", "m_findMemberButton"), ("c", "m_helpCoinInfo"), ("x", "m_changeExpertButton") })
            if (h.Child(name, info) is { } w && Ms2.Avm2.Rt.ToBoolean(h.Get(w, "visible"))) shown += letter;
        return shown;
    }

    /// <summary>Scripted runs: the open window's list row of <paramref name="room"/> selected (m_dungeonList's selectedIndex, whose
    /// listIndexChange is a row click's), as a player picks rooms of one group in the same window; false when the room is not listed.</summary>
    public bool DungeonRoomPick(uint room)
    {
        if (!DungeonRoomOpen || dungeonRoomMovie?.Host is not { } h || h.Child("m_dungeonList") is not { } list) return false;
        int i = -1;
        for (int k = 0; k < dungeonRoom.Rooms.Count; k++) if (dungeonRoom.Rooms[k].Id == room) { i = k; break; }
        if (i < 0) return false;
        h.Set(list, "selectedIndex", i);
        return true;
    }

    /// <summary>UIDungeonRoomDialog's per-frame look at its list.</summary>
    void TickDungeonRoom()
    {
        if (DungeonRoomOpen) dungeonRoom.Tick();
    }
}
