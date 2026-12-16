using System;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Client-only Photo Mode (<see cref="PhotoModeState"/>): bindable hotkey (category 11 in key settings, saved locally in
/// user://settings.cfg), bounded <see cref="Ms2.Formats.World.ToolCameraMode"/> outside housing/photo studio, UI hidden
/// while active, player movement and movement packets held, and clean exits on Esc, field change, damage taken, death,
/// PvP/survival enter, and cutscene/trigger camera.
/// </summary>
public partial class HudScene
{
    readonly PhotoModeState photoMode = new();
    Action unwatchPhotoMode;
    Action<bool> applyPhotoModeCamera;
    long photoModeLastHp = -1;

    /// <summary>True while client-only Photo Mode is active.</summary>
    public bool PhotoModeActive => photoMode.Active;

    /// <summary>The most recent exit reason of Photo Mode (for diagnostics and tests).</summary>
    public PhotoModeExitReason LastPhotoModeExit => photoMode.LastExitReason;

    bool IsPhotoModeActive() => photoMode.Active;

    void WatchPhotoMode()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        void OnDamaged(long _) => ExitPhotoMode(PhotoModeExitReason.DamageTaken);
        void OnFieldMove(Ms2.Net.Packets.RequestFieldEnter _) => ExitPhotoMode(PhotoModeExitReason.FieldChange);
        void OnSurvivalStart() => ExitPhotoMode(PhotoModeExitReason.PvpOrSurvival);
        void OnDisconnected() => ExitPhotoMode(PhotoModeExitReason.Disconnect);
        live.SelfDamaged += OnDamaged;
        live.FieldMoveStarted += OnFieldMove;
        live.MapleSurvival.GameStarted += OnSurvivalStart;
        live.GameLinkLost += OnDisconnected;
        unwatchPhotoMode = () =>
        {
            live.SelfDamaged -= OnDamaged;
            live.FieldMoveStarted -= OnFieldMove;
            live.MapleSurvival.GameStarted -= OnSurvivalStart;
            live.GameLinkLost -= OnDisconnected;
        };
    }

    void UnwatchPhotoMode()
    {
        unwatchPhotoMode?.Invoke();
        unwatchPhotoMode = null;
    }

    Field ActivePhotoField()
    {
        var f = field ?? Field.Active;
        return f != null && IsInstanceValid(f) ? f : null;
    }

    void ApplyPhotoModeCamera(bool on)
    {
        if (on) ClearHeldActionKeysForPhotoMode();
        var f = ActivePhotoField();
        if (f != null) f.SetPhotoModeCamera(on, Settings.PhotoModeRadius);
    }

    void ClearHeldActionKeysForPhotoMode()
    {
        keyPickupHeld = keyAttackHeld = padPickupHeld = padAttackHeld = false;
        if (Net.LiveSession.Instance is { } live)
        {
            live.PickupKeyHeld = false;
            live.AttackKeyHeld = false;
        }
    }

    PhotoModeContext BuildPhotoModeContext()
    {
        var f = ActivePhotoField();
        var live = Net.LiveSession.Instance;
        var fd = f?.Data;
        int mapType = fd?.MapType ?? 0;
        int pkMode = fd?.PkMode ?? 0;
        int ownPvpMode = live?.Me.PvpMode ?? 0;
        bool pvp = PhotoModeState.IsPvpField(mapType, pkMode, ownPvpMode) || live?.FieldIsPvp == true;
        int survivalState = live?.MapleSurvival.State ?? 0;
        bool survivalHud = SurvivalKillLog != null;
        bool survival = PhotoModeState.IsSurvivalField(mapType, survivalState, survivalHud);
        bool minigame = PhotoModeState.IsMinigameOrEventField(mapType, fd?.MassiveEventField ?? 0, survivalState, survivalHud);
        bool hiddenMaze = PhotoModeState.IsHiddenPathOrMazeField(fd?.MinimapInvisible == true, mapType);
        bool triggerCam = f?.IsTriggerCameraRunning == true;
        bool cutScene = MovieLayerHost.Layers.InCutScene || live?.Movie?.IsPlaying == true;
        bool inTalk = MovieLayerHost.Layers.InTalk || World.NpcTalk.Current?.Open == true;
        bool validPlayer = player != null && IsInstanceValid(player);
        bool dead = live?.Me.Dead == true || (validPlayer && player.IsDead);
        bool inCombat = live?.InCombatCooldown == true || (validPlayer && player.State == Player.MoveState.Hit);
        bool standing = validPlayer && player.State == Player.MoveState.Idle && player.Grounded && player.Velocity.LengthSquared() < 1f;
        bool otherFreeCam = f != null && f.FreeCameraOn && !f.PhotoModeOn;
        bool inCubeMode = live?.CubeCraft.InCubeMode == true;
        bool inObserver = stateObserver.Active || (validPlayer && player.State == Player.MoveState.Observer);
        bool inFishing = live?.Fishing.Fishing == true || (validPlayer && player.State == Player.MoveState.Fishing);
        bool restrictedMove = validPlayer && player.State is Player.MoveState.Observer
            or Player.MoveState.WaitingSelect or Player.MoveState.Banner or Player.MoveState.Fishing;
        bool hasPlayer = f != null && validPlayer;
        return new PhotoModeContext
        {
            HasFieldAndPlayer = hasPlayer,
            InputBlocked = InputBlock.Active,
            IsPvp = pvp,
            IsSurvival = survival,
            IsMinigameOrEvent = minigame,
            IsHiddenPathOrMaze = hiddenMaze,
            InCombat = inCombat,
            StandingOnGround = standing,
            TriggerCameraRunning = triggerCam,
            InCutScene = cutScene,
            InTalk = inTalk,
            IsDead = dead,
            InOtherFreeCamera = otherFreeCam,
            InCubeMode = inCubeMode,
            InObserver = inObserver,
            InFishing = inFishing,
            InRestrictedMoveState = restrictedMove,
            SubScene = MovieLayerHost.Layers.CurrentSubScene,
        };
    }

    /// <summary>Toggles Photo Mode from its bindable hotkey. When the server already enabled FieldProperty 11
    /// (retail Photo Studio), toggles the retail free camera without imposing client anti-cheat limits; otherwise opens
    /// the same retail Photo Studio menu + Free Camera Help dialog under client-side anti-cheat gates.</summary>
    public bool TogglePhotoMode()
    {
        if (photoStudioOrigin == PhotoStudioOrigin.ServerProperty && PhotoStudioOpen)
        {
            photoStudioMenu.SetFreeCamera(!photoStudioMenu.FreeCamera);
            photoStudioMenu.RefreshFreeCameraButton();
            return true;
        }
        if (photoMode.Active) return ExitPhotoMode(PhotoModeExitReason.Hotkey);
        applyPhotoModeCamera ??= ApplyPhotoModeCamera;
        var ctx = BuildPhotoModeContext();
        if (!photoMode.TryEnter(in ctx, MovieLayerHost.Layers, applyPhotoModeCamera, out var refused))
        {
            string msg = PhotoModeState.RefusalMessage(refused);
            if (!string.IsNullOrEmpty(msg))
            {
                SystemNoticeText(msg);
                ChatLog?.AddSystemLine(msg, 0x14);
            }
            return false;
        }
        photoModeLastHp = OwnHpForPhotoMode();
        OpenPhotoStudioMenu(PhotoStudioOrigin.ClientHotkey);
        SetCameraModeHelp(true);
        return true;
    }

    /// <summary>Leaves client-side Photo Mode cleanly for the given reason (no-op when inactive).</summary>
    public bool ExitPhotoMode(PhotoModeExitReason reason)
    {
        applyPhotoModeCamera ??= ApplyPhotoModeCamera;
        photoModeLastHp = -1;
        bool exited = photoMode.Exit(reason, MovieLayerHost.Layers, applyPhotoModeCamera);
        if (exited)
        {
            SetCameraModeHelp(false);
            CloseClientPhotoStudioMenu();
        }
        return exited;
    }

    bool ExitPhotoModeOnEscape() => photoMode.Active && ExitPhotoMode(PhotoModeExitReason.Escape);

    long OwnHpForPhotoMode() => hudModel?.Player != null ? hudModel.Player.HpCur : -1;

    /// <summary>Per-frame guard while client-side Photo Mode is active: exits cleanly on damage, combat, death,
    /// PvP/minigame/survival enter, cutscene/trigger camera, sub-scene change, or field loss. Zero allocation.</summary>
    void TickPhotoMode()
    {
        if (!photoMode.Active) return;
        applyPhotoModeCamera ??= ApplyPhotoModeCamera;
        long hp = OwnHpForPhotoMode();
        if (photoModeLastHp > 0 && hp >= 0 && hp < photoModeLastHp)
        {
            ExitPhotoMode(PhotoModeExitReason.DamageTaken);
            return;
        }
        photoModeLastHp = hp;
        if (player != null && IsInstanceValid(player) && player.State == Player.MoveState.Hit)
        {
            ExitPhotoMode(PhotoModeExitReason.DamageTaken);
            return;
        }
        var ctx = BuildPhotoModeContext();
        if (photoMode.Tick(in ctx, MovieLayerHost.Layers, applyPhotoModeCamera) != PhotoModeExitReason.None)
        {
            SetCameraModeHelp(false);
            CloseClientPhotoStudioMenu();
        }
    }
}
