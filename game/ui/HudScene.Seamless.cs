using System.Linq;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.Ui;

/// <summary>
/// The HUD's side of a channel change that keeps the field (LiveSession.Seamless, docs/server-extensions.md): the steps of the
/// field unload (<see cref="WorldUnLoadComplete"/>, <see cref="OnSceneLeft"/>) and of the field entry
/// (<see cref="WorldLoadComplete"/>) that belong to the old channel's objects and state. The map's own movies (minimap, screen
/// mask, system text) and the open windows stay; a window that may not stay keeps the change the client's
/// (<see cref="DialogGates.LeavesForChannel"/>).
/// </summary>
public partial class HudScene
{
    MinimapIcons minimapIcons;   // the loaded minimap's, for the new channel's portals
    Action unwatchSeamlessChannel;

    void WatchSeamlessChannel()
    {
        UnwatchSeamlessChannel();
        if (LiveSession.Instance is not { } live) return;
        Func<string> keeps = ChannelKeepRefusal;
        Action left = SeamlessChannelLeft, entered = SeamlessChannelEntered;
        (live.HudKeepsField, live.HudChannelLeft, live.HudChannelEntered) = (keeps, left, entered);
        unwatchSeamlessChannel = () =>
        {
            if (live.HudKeepsField != keeps) return;   // another HUD has taken over
            live.HudKeepsField = null;
            live.HudChannelLeft = live.HudChannelEntered = null;
        };
    }

    void UnwatchSeamlessChannel()
    {
        unwatchSeamlessChannel?.Invoke();
        unwatchSeamlessChannel = null;
    }

    /// <summary>What of the HUD keeps the field from staying, null when nothing does: the plain field scene, no minigame, photo mode,
    /// spectating or popup, no message box, and only windows that may stay.</summary>
    internal string ChannelKeepRefusal()
    {
        if (!StoryTalkSubScene()) return "another scene";
        if (microgame?.State is not (null or MicrogameManager.StateIdle)) return "a minigame";
        if (photoMode.Active || stateObserver.Active) return "photo mode or spectating";
        if (popupMenu is { IsClosed: false } || MessageBoxLayer.Instance?.Shown == true) return "a menu or message box";
        return DialogGates.LeavesForChannel(MovieDialog.Live, CurrentFieldEnterReopenContext())?.GetType().Name;
    }

    void SeamlessChannelLeft()
    {
        ExitPhotoMode(PhotoModeExitReason.FieldChange);
        ExitStateObserverCleanly();
        RestoreHideAndSeekHud();
        RestorePlayArcadeHud();
        ResetPvpObserverForFieldExit();
        TargetBar?.RemoveAllBuffDisplays();
        damageText?.ClearAll();
        cinematicLive?.Cinematic?.ClearTalks();
        RoomTimerMapChange();
        MovieLayerHost.Layers.SetHudHidden(false);
        massiveEvent?.ClearStage();
        gameMenu?.OnFieldUnloaded();
        UnloadFieldHudOverlays();
        massiveEvent?.FieldReloaded();
        microgame?.ToIdle();
        ResetQuestNavigation();
        CloseDungeonLobby();
        CloseBossBar();
        CloseArcadeOnSceneLeft();
        closingPhotoWindow?.OnSceneLeft();   // one that was never opened is not made for this
        dungeonRewardWindow?.OnSceneLeft();
        CloseGuildTeamDialogs();
        CloseMarketAndClearAds();
        ownTagMagics.Clear();   // as without an own PC (TickOwnTagMagics): their hits would name the old channel's objects to the new server
        if (minimap?.Host.Controller is MinimapController c) c.ChannelLeft();
        minimapInteracts.Clear();   // the list itself is read from the session at each refresh
    }

    void SeamlessChannelEntered()
    {
        slotRefreshWorld = null;
        slotRefreshStamp.Clear();
        if (questGuideSide != null) { WaitQuestNavigation(); questGuideSide.FieldEntered(); }
        houseMarkEntry.FieldMoved();
        FieldMoves++;
        fieldHudUnloadGate.Rearm();
        gameMenu?.RefreshMenu();
        ApplyTab2HudVisibility();
        PartyOnFieldEntry();
        OpenEventWidgets();
        AdPushOnFieldEntry();
        ChaosDpsOnEntry();
        PartyDpsOnEntry();
        UpdateDiscordPresence();
        var live = LiveSession.Instance;
        SwapMinimapPortals(live);
        // the new server's entry emptied the list of loaded fields; this one counts as loaded there (SwapField)
        StubHudData.Instance.LoadedFields.Add(xblockFieldId);
        if (worldMapSide != null) worldMapSide.VisitedFields = VisitedFieldIds();
        if (itemBillboardWatched && live?.InteractObjects is { } objects)
            objects.OpenBillboardOwner = () => ItemBillboardOpen ? itemBillboard.ActiveBillboardOwner : 0;
    }

    /// <summary>The portal marks are the old registry's; the new channel's portals make their own.</summary>
    void SwapMinimapPortals(LiveSession live)
    {
        unwatchMinimapPortals?.Invoke();
        unwatchMinimapPortals = null;
        if (minimap?.Host.Controller is not MinimapController c || minimapIcons == null || live?.Portals is not { } portals) return;
        foreach (int id in c.Marks.Where(m => m.HasPortal).Select(m => m.PortalId).ToArray()) c.RemovePortal(id);   // perf-ok: once per channel change
        unwatchMinimapPortals = c.WatchPortals(portals, minimapIcons, portals.FieldId);
    }
}
