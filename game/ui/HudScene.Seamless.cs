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

    Label channelNotice;
    internal bool ChannelNoticeUp => channelNotice != null;

    /// <summary>Each frame: a channel change without a loading screen says so in the upper middle of the screen, from the request to
    /// the new channel's own body (<see cref="LiveSession.ChangesChannel"/>); a loading screen that comes after all speaks for itself.
    /// While the input is held it stands over a hidden HUD too, as the reconnect notice does. Ours, not the original client's.</summary>
    void TickChannelNotice()
    {
        bool on = LiveSession.Instance is { ChangesChannel: true } && !Ms2.Ui.FieldMoveCover.Up && !World.FieldContents.CoverUp
            && (InputBlock.ConnectionHeld() || MovieLayerHost.Layers.IsVisible(DungeonReviveCounterState.DepthLayer));
        if (!on)
        {
            if (channelNotice == null) return;
            if (IsInstanceValid(channelNotice)) channelNotice.GetParent().QueueFree();
            channelNotice = null;
            return;
        }
        if (channelNotice != null && IsInstanceValid(channelNotice)) return;
        float s = u > 0 ? u : 1;
        var layer = new CanvasLayer { Name = "ChannelNotice", Layer = UiCanvasOrder.Dialogs };
        channelNotice = new Label
        {
            Text = Ms2.Ui.ChannelNotice.Text(key => assets?.Str(key)),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            AnchorRight = 1, AnchorTop = 0.2f, AnchorBottom = 0.2f,
            LabelSettings = new LabelSettings
            {
                FontSize = Mathf.RoundToInt(20 * s), FontColor = ReviveTextNormal,
                OutlineSize = Mathf.RoundToInt(5 * s), OutlineColor = new Color(0, 0, 0, 0.85f),
            },
        };
        layer.AddChild(channelNotice);
        AddChild(layer);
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
        // as at the scene's leave: the new server sends its events again, and each start on an open list adds a second card
        if (DtEventOpen) dtEvent.CloseAtOnce();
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
        IndividualDpsOnEntry();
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
