using System;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The field's action keys over the key table (<see cref="FieldShortcuts"/>): the dialog toggles of CKeyTable::ExecuteActionKey and
/// the minimap's held key (UIMinimapDialog::vfunc_13).
/// </summary>
public partial class HudScene
{
    /// <summary>
    /// UISceneGame::vfunc_13's action key rows (uiscenegame.cpp:1385-1587) through CKeyTable::ExecuteActionKey: the key's binding in
    /// the key table names the dialog (a rebound key opens it, the old key does not), then FUN_141432010's ride gate, then
    /// CUIService::ToggleDialog. A key bound to an action that toggles no dialog is left alone. The caller has asked
    /// <see cref="InputBlock.ActionKeys"/> (FUN_141431fc0).
    /// </summary>
    bool FieldShortcutKey(InputEventKey k) => FieldShortcutKeyId(IdOfKey(k));

    /// <summary><see cref="FieldShortcutKey"/> for a key table id: a keyboard key's, or a pad button's (<see cref="GamePadKeys"/>).</summary>
    bool FieldShortcutKeyId(int key)
    {
        // the dialogs' key walk (uiswfentitymanager.cpp:294-332) comes before the scene: UIMainPlayerInfo::vfunc_13's page keys
        if (playerInfo != null && ViewShown(playerInfoMovie))
        {
            var craft = player != null && IsInstanceValid(player) ? player.Craft : default;
            if (playerInfo.PageKey(hudModel.Keys, key, craft.HoldsLift, craft.CubeMode1)) return true;
        }
        int id = FieldShortcuts.DialogOfKey(hudModel.Keys, key, hudModel.IsFeatureEnabled, out long action);
        if (action != 0 && SpecialShortcutKey(action)) return true;
        if (id == 0)
        {
            if (FieldShortcuts.ArenaClosedBox(action, hudModel.IsFeatureEnabled))
            {
                if (RideRefusesKey((int)action)) return true;
                ShowArenaClosedBox();   // keytable.cpp:813-818
                return true;
            }
            // UISceneGamePlay::vfunc_14 (uiscenegame.cpp:1110-1112) and HandleDebugHotkeys (:1491-1493): action 0x49404
            // ("toggleHeadupDIsplay", no default key in either data set) hides or shows every movie (CUIService::FUN_141adbbb0)
            if (FieldShortcuts.IsHudToggleKey(hudModel.Keys, key))
            {
                MovieLayerHost.Layers.ToggleHudHidden();
                if (Net.LiveSession.Instance is { } hideLive) hideLive.CubeCraft.OnUiHideKey(MovieLayerHost.Layers.HudHidden, hideLive.Me.Dead);
                return true;
            }
            // UISceneGame::vfunc_13 (uiscenegame.cpp:1471-1489): "My Home" (default T) and the three beauty shop keys click the
            // game menu's entries, without the ride gate
            if (FieldShortcuts.MenuEntryOfKey(hudModel.Keys, key) is var entry && entry != FieldShortcuts.MenuEntry.None)
            {
                switch (entry)
                {
                    case FieldShortcuts.MenuEntry.Home: HomeReturnMenu(); break;
                    case FieldShortcuts.MenuEntry.BeautyHair: BeautyGotoMenu(GameMenuGoto.BeautyHair); break;
                    case FieldShortcuts.MenuEntry.BeautyItem: BeautyGotoMenu(GameMenuGoto.BeautyItem); break;
                    case FieldShortcuts.MenuEntry.BeautySkin: BeautyGotoMenu(GameMenuGoto.BeautySkin); break;
                }
                return true;
            }
            // UISceneGame::vfunc_13 (uiscenegame.cpp:1455-1461): action 0x493f6 ("changeCameraAngle", no default key) flips the
            // camera angle toggle; the key is taken either way
            if (CameraAngleToggle.IsKey(hudModel.Keys, key))
            {
                var f = field ?? Field.Active;
                if (f != null && IsInstanceValid(f)) f.ChangeCameraAngle();
                return true;
            }
            // UISceneGame::vfunc_13 (uiscenegame.cpp:1442-1450): action 0x493ed ("install", default B) toggles build mode
            bool restricted = Ms2.Ui.Guide.GuideManager.Current?.IsRestricted(Ms2.Ui.Guide.GuideLimit.CubeKeyAll) == true;
            var live = Net.LiveSession.Instance;
            var install = FieldShortcuts.ResolveInstallKey(hudModel.Keys, key, restricted, hudModel.HasLocalPlayer && live != null, live?.CubeCraft.InCubeMode == true);
            if (install == FieldShortcuts.InstallKeyAction.None)
            {
                long closetTab = FieldShortcuts.ClosetTabOfKey(hudModel.Keys, key, hudModel.IsFeatureEnabled);
                if (closetTab == 0) return false;
                ClosetShortcut(closetTab);
                return true;
            }
            if (install == FieldShortcuts.InstallKeyAction.Enter) live.SendCraftModeEnter();
            else if (install == FieldShortcuts.InstallKeyAction.Exit) live.SendCraftModeOff();
            return true;
        }
        if (RideRefusesKey((int)action)) return true;
        if (id is FieldShortcuts.DungeonFinder or FieldShortcuts.DungeonSearch) { minimapSide?.DismissToggledTab(); ToggleDungeonSearch(); }
        else if (id == FieldShortcuts.DungeonRoom) { minimapSide?.DismissToggledTab(); ToggleDungeonRoom(); }
        else GameMenuToggle(id);
        return true;
    }

    /// <summary>
    /// ExecuteActionKey's rows that toggle no dialog (<see cref="FieldShortcuts.SpecialOfAction"/>): false for a plain dialog
    /// toggle. A key the GM gate takes (uiscenegame.cpp:1421-1428) skips ExecuteActionKey and so its ride gate; the others pass
    /// FUN_141432010 first (keytable.cpp:731-732).
    /// </summary>
    bool SpecialShortcutKey(long action)
    {
        var live = Net.LiveSession.Instance;
        var special = FieldShortcuts.SpecialOfAction(action, hudModel.IsFeatureEnabled, c => live?.ContentShutdown.IsShutdown(c) == true,
            ChatLog?.GmLevel() ?? 0, live != null && hudModel.HasLocalPlayer && !live.Me.Dead, learningQuest is { IsClosed: false });
        if (special == FieldShortcuts.SpecialKey.None) return false;
        if (special == FieldShortcuts.SpecialKey.Taken || RideRefusesKey((int)action)) return true;
        switch (special)
        {
            case FieldShortcuts.SpecialKey.NextTrigger: live?.SendTrigger(new Ms2.Net.Packets.NextTriggerRequest()); break;
            case FieldShortcuts.SpecialKey.BeautyScene: EnterBeautySceneAlone(""); break;
            case FieldShortcuts.SpecialKey.UgcDesign: ToggleUgcDesign(); break;
            case FieldShortcuts.SpecialKey.CloseLearningQuest: learningQuest.Close(); break;
            case FieldShortcuts.SpecialKey.OpenLearningQuest: OpenLearningQuest(); break;
            case FieldShortcuts.SpecialKey.ShutdownNotice: SystemNoticeId(FieldShortcuts.LapenshardShutdownNotice); break;
        }
        return true;
    }

    /// <summary>
    /// UIMinimapDialog::vfunc_13's poll of the held action (uiminimapentity.cpp:1346-1366) for one key event: a press or release
    /// of a key bound to <see cref="FieldShortcuts.MinimapExtendViewAction"/>. It does not take the key (vfunc_13 returns 0), so
    /// the chat window and the dialogs still see Tab. A press under a field move's loading screen or with a text field focused
    /// does not show the large map; a release always lets it go.
    /// </summary>
    void MinimapKey(InputEvent e)
    {
        if (minimapSide == null || e is not InputEventKey { Echo: false } k) return;
        if (!hudModel.Keys.IsKeyBoundToAction(IdOfKey(k), FieldShortcuts.MinimapExtendViewAction)) return;
        bool typing = UiFocus.IsTyping || InputBlock.TextFieldFocused();
        bool inField = MovieLayerHost.Layers.InFieldScene;
        minimapSide.TabKeyPoll(k.Pressed && !InputBlock.SceneHeld && inField && ViewShown(minimap), !k.Pressed, typing, Ms2Godot.Movement.MoveInput.IsAppActive);
    }

    /// <summary>
    /// The same poll over the pad's keys (d-pad up in the default pad tables), once per pad frame. The pad menu bar opens after
    /// the minimap in the same entity layer, so the key walk (uiswfentitymanager.cpp:296-330, tail first) asks it first and
    /// its d-pad MoveCursor (uigamepadmenudialog.cpp:241-255) takes the press while it is open.
    /// </summary>
    void MinimapPad(PadInput pad)
    {
        if (minimapSide == null) return;
        bool canShow = !InputBlock.SceneHeld && MovieLayerHost.Layers.InFieldScene && ViewShown(minimap) && !GamePadMenuShown && !PadKeyCaptured;
        minimapSide.PadPoll(pad, canShow, padTyping ??= () => UiFocus.IsTyping || InputBlock.TextFieldFocused(), Ms2Godot.Movement.MoveInput.IsAppActive);
    }

    Func<bool> padTyping;

    bool appFocused = true;

    /// <summary>Clears held pickup/attack key levels and their live-session flags (focus loss, Photo Mode, scene exit).</summary>
    void ClearHeldActionKeys()
    {
        keyPickupHeld = keyAttackHeld = padPickupHeld = padAttackHeld = false;
        if (Net.LiveSession.Instance is { } live)
        {
            live.PickupKeyHeld = false;
            live.AttackKeyHeld = false;
        }
    }

    /// <summary>The window lost or gained focus (WM_ACTIVATE, windowservice.cpp:793-843, g_bAppActive): on loss, held keys
    /// (large map, modifier sides, compact skill prefix, pickup/attack, fishing float) are released because the OS delivers
    /// their key-ups to the newly focused window, and MS2InputService reads return false while inactive.</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn || what == NotificationWMWindowFocusIn)
        {
            bool minimized = DisplayServer.GetName() != "headless"
                && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized;
            bool active = !minimized;
            appFocused = active;
            Ms2Godot.Movement.MoveInput.WindowFocused = active;
            TabOutAlertHost.SetFocused(active);
            RendererSettings.SetWindowActivity(true, minimized);
            SoundBuses.AppFocus(active);
        }
        else if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
        {
            bool minimized = DisplayServer.GetName() != "headless"
                && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized;
            appFocused = false;
            Ms2Godot.Movement.MoveInput.WindowFocused = false;
            TabOutAlertHost.SetFocused(false);
            RendererSettings.SetWindowActivity(false, minimized);
            SoundBuses.AppFocus(false);
            keySides.Clear();
            ReleaseWheelKey();              // a wheel key down goes up now (HudScene.MouseKeys)
            skillCompact?.ClearHeldPrefix();
            ClearHeldActionKeys();
            ReleaseFishingKey();
            itemDragInput.Release();        // the button's release goes to the other window
            Ms2Godot.Movement.PadPoll.StopRumble();
            TriggerEditorDialog?.UnfoldDialog();
            minimapSide?.TabKeyPoll(false, false, false, false);
        }
    }

    /// <summary>
    /// OnTabKeyDown / OnTabKeyUp's SwapDepthLayer (uiminimapentity.cpp:2063, FUN_1422dc260): while the large map is held its
    /// window is drawn in layer 26, over the other HUD movies; let go it is back in its own layer. The client moves the movie
    /// into the other layer sprite (addChild, the top of that layer); here the slot takes the layer and goes to the end of
    /// that layer's run among the HUD movies (the draw order of the siblings is the layer order).
    /// </summary>
    void MinimapDepthLayer(int layer)
    {
        // the layer whose visible the window follows: the held map's, or its own (m_2c, the layer the controller passes back)
        if (minimap != null) minimap.DepthLayer = layer;
        if (minimapSlot?.GetParent() is not { } hud) return;
        int to = layer > 0 ? layer : Ms2.Ui.CommonDepth.Dialog;
        if (minimapSlot.Layer == to) return;
        minimapSlot.Layer = to;
        hud.MoveChild(minimapSlot, hud.GetChildCount() - 1);
        DialogLayerOrder.Added(hud, minimapSlot, MovieDialog.LayerOf);
    }

    /// <summary>The guide action MinimapMaximize (CGuideActionMinimapMaximize::vfunc_3).</summary>
    public void SetMinimapMaximized(bool on) => minimapSide?.GuideMaximize(on);
}
