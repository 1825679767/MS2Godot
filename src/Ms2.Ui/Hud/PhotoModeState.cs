using System;

namespace Ms2.Ui.Hud;

/// <summary>Who opened the Photo Studio menu (UIPhotoStudioMenuDialog 0x4f8f).</summary>
public enum PhotoStudioOrigin
{
    None,
    /// <summary>Opened by the server via FieldProperty 11 (retail path: no extra client anti-cheat limits).</summary>
    ServerProperty,
    /// <summary>Opened client-side via our bindable Photo Mode hotkey (anti-cheat limits enforced).</summary>
    ClientHotkey,
}

/// <summary>Why Photo Mode exited or entry was refused (for diagnostics, system messages, and tests).</summary>
public enum PhotoModeExitReason
{
    None,
    Hotkey,
    Escape,
    FieldChange,
    DamageTaken,
    Death,
    PvpOrSurvival,
    MinigameOrEvent,
    HiddenPathOrMaze,
    InCombat,
    NotStandingStill,
    CutSceneOrTriggerCamera,
    SubSceneChanged,
    Disconnect,
    RestrictedState,
    InputBlocked,
    OtherFreeCamera,
    ServerTookOver,
    SceneLeft,
}

/// <summary>Decision of the single Photo Mode keyboard choke point.</summary>
public enum PhotoModeKeyAction
{
    /// <summary>Photo Mode is inactive; continue normal HUD/world input dispatch.</summary>
    PassThrough,
    /// <summary>Consume the event so hidden dialogs, chat, minimap, casts, and world inputs never see it.</summary>
    Consume,
    /// <summary>Handled by <see cref="SceneGameHotkeys"/> (Photo Mode toggle, Ctrl+T, Ctrl+U, Ctrl+Alt+U, screenshot).</summary>
    SceneHotkey,
    /// <summary>Exit Photo Mode immediately on Escape, ahead of any hidden open dialog.</summary>
    ExitOnEscape,
}

/// <summary>
/// Per-frame / entry snapshot of the field and HUD conditions that gate Photo Mode.
/// Pure value type so checking every frame allocates 0 B.
/// </summary>
public readonly struct PhotoModeContext
{
    public bool HasFieldAndPlayer { get; init; }
    public bool InputBlocked { get; init; }
    public bool IsPvp { get; init; }
    public bool IsSurvival { get; init; }
    public bool IsMinigameOrEvent { get; init; }
    public bool IsHiddenPathOrMaze { get; init; }
    public bool InCombat { get; init; }
    public bool StandingOnGround { get; init; }
    public bool TriggerCameraRunning { get; init; }
    public bool InCutScene { get; init; }
    public bool InTalk { get; init; }
    public bool IsDead { get; init; }
    public bool InOtherFreeCamera { get; init; }
    public bool InCubeMode { get; init; }
    public bool InObserver { get; init; }
    public bool InFishing { get; init; }
    public bool InRestrictedMoveState { get; init; }
    public int SubScene { get; init; }
}

/// <summary>
/// Client-only Photo Mode state machine: unlocks bounded <see cref="Ms2.Formats.World.ToolCameraMode"/> outside housing
/// and hides the UI (<see cref="MovieLayers.EnterUiHidden"/>) while active.
/// <para>Intentional improvement over the original client, where CToolCameraMode (mode 6,
/// src/ms2/client/ms2/toolcameramode.cpp) was only entered from UIHomeMenuDialog::SetFreeCamera
/// (uihomemenudialog.cpp:668-684) or UIPhotoStudioMenuDialog::SetFreeCamera (uiphotostudiomenudialog.cpp:99-112),
/// and CFreeCameraMode (freecameramode.cpp:74-214) was dev-only. Wire/protocol stays unchanged.</para>
/// </summary>
public sealed class PhotoModeState
{
    /// <summary>Seconds after taking damage, dealing damage, or holding boss aggro during which client-side Photo Mode
    /// entry is refused.</summary>
    public const double CombatCooldownSeconds = 5.0;

    /// <summary>True while client-side Photo Mode owns the bounded, wall-colliding free camera and retail Photo Studio UI.</summary>
    public bool Active { get; private set; }

    /// <summary>The reason Photo Mode most recently exited (None before first exit).</summary>
    public PhotoModeExitReason LastExitReason { get; private set; }

    /// <summary>CFieldData::FUN_1403744a0 (fielddata.cpp:648, mapType 9 PvP/Arena), CFieldData::GetPkMode
    /// (fielddata.cpp:814, open-world PK), or active PvP mode on the local player.</summary>
    public static bool IsPvpField(int mapType, int pkMode, int ownPvpMode) =>
        mapType == 9 || pkMode != 0 || ownPvpMode != 0;

    /// <summary>Maple Survival / Mushking Royale (mapType 15/16, MapleSurvivalManager state != 0, or active survival HUD)
    /// or Legion Battle (mapType 17).</summary>
    public static bool IsSurvivalField(int mapType, int survivalState, bool survivalHudOpen) =>
        mapType is 15 or 16 or 17 || survivalState != 0 || survivalHudOpen;

    /// <summary>Minigame, massive event, arcade, and bonus event fields derived from CFieldData tables:
    /// mapType 8 (OX, Crazy Runners, Trap Master, Sole Survivor, Hide-and-Seek, Dance Dance Stop, guild/wedding events),
    /// mapType 13 (arcade minigames), mapType 14 (bonus/item minigames), mapType 15/16/17 (survival/battle royale),
    /// or massiveEventField != 0.</summary>
    public static bool IsMinigameOrEventField(int mapType, int massiveEventField, int survivalState, bool survivalHudOpen) =>
        mapType is 8 or 13 or 14 or 15 or 16 or 17 || massiveEventField != 0 || survivalState != 0 || survivalHudOpen;

    /// <summary>Maze, hidden-path, and no-minimap dungeons derived from CFieldData <c>minimapInvisible</c>
    /// (excluding housing <c>mapType == 3</c> which already has its own retail home free camera).</summary>
    public static bool IsHiddenPathOrMazeField(bool minimapInvisible, int mapType) =>
        minimapInvisible && mapType != 3;

    /// <summary>True when the player took damage, dealt damage, or held boss aggro within the last
    /// <paramref name="cooldownSeconds"/> seconds.</summary>
    public static bool IsInCombatCooldown(double nowSeconds, double lastCombatSeconds, double cooldownSeconds = CombatCooldownSeconds) =>
        lastCombatSeconds >= 0 && nowSeconds >= lastCombatSeconds && (nowSeconds - lastCombatSeconds) < cooldownSeconds;

    /// <summary>Returns the exit reason if a live condition forbids client-side Photo Mode, or
    /// <see cref="PhotoModeExitReason.None"/>.</summary>
    public static PhotoModeExitReason DisallowedReason(in PhotoModeContext ctx)
    {
        if (!ctx.HasFieldAndPlayer) return PhotoModeExitReason.FieldChange;
        if (ctx.IsDead) return PhotoModeExitReason.Death;
        if (ctx.IsPvp || ctx.IsSurvival) return PhotoModeExitReason.PvpOrSurvival;
        if (ctx.IsMinigameOrEvent) return PhotoModeExitReason.MinigameOrEvent;
        if (ctx.IsHiddenPathOrMaze) return PhotoModeExitReason.HiddenPathOrMaze;
        if (ctx.InCombat) return PhotoModeExitReason.InCombat;
        if (ctx.InCutScene || ctx.TriggerCameraRunning) return PhotoModeExitReason.CutSceneOrTriggerCamera;
        if (ctx.InTalk || (ctx.SubScene != SubSceneId.Field && ctx.SubScene != SubSceneId.UiHidden))
            return PhotoModeExitReason.SubSceneChanged;
        if (ctx.InCubeMode || ctx.InObserver || ctx.InFishing || ctx.InRestrictedMoveState)
            return PhotoModeExitReason.RestrictedState;
        return PhotoModeExitReason.None;
    }

    /// <summary>Returns the specific reason client-side Photo Mode entry is refused, or <see cref="PhotoModeExitReason.None"/>
    /// when entry is allowed (includes the standing-still-on-ground entry requirement).</summary>
    public static PhotoModeExitReason EntryRefusalReason(in PhotoModeContext ctx)
    {
        if (ctx.InputBlocked) return PhotoModeExitReason.InputBlocked;
        if (ctx.InOtherFreeCamera) return PhotoModeExitReason.OtherFreeCamera;
        var disallowed = DisallowedReason(in ctx);
        if (disallowed != PhotoModeExitReason.None) return disallowed;
        if (!ctx.StandingOnGround) return PhotoModeExitReason.NotStandingStill;
        return PhotoModeExitReason.None;
    }

    /// <summary>Short player-facing system message explaining why client-side Photo Mode entry was refused
    /// (empty string when allowed or silently suppressed while typing).</summary>
    public static string RefusalMessage(PhotoModeExitReason reason) => reason switch
    {
        PhotoModeExitReason.PvpOrSurvival => "Photo Mode is disabled in PvP, arena, and survival areas.",
        PhotoModeExitReason.MinigameOrEvent => "Photo Mode is disabled in minigame and event fields.",
        PhotoModeExitReason.HiddenPathOrMaze => "Photo Mode is disabled in maze and hidden-path areas.",
        PhotoModeExitReason.InCombat => "Photo Mode cannot be used while in combat.",
        PhotoModeExitReason.NotStandingStill => "Stand still on the ground to use Photo Mode.",
        PhotoModeExitReason.CutSceneOrTriggerCamera => "Photo Mode cannot be used during cutscenes or scripted cameras.",
        PhotoModeExitReason.Death => "Photo Mode cannot be used while incapacitated.",
        PhotoModeExitReason.SubSceneChanged or PhotoModeExitReason.RestrictedState or PhotoModeExitReason.OtherFreeCamera
            => "Photo Mode is not available right now.",
        _ => "",
    };

    /// <summary>Single keyboard choke point while Photo Mode is active: only <see cref="SceneGameHotkeys"/> and Escape
    /// exit run; all other keys (including hidden dialogs, chat, minimap, fishing, pickup, casts, and key releases) are
    /// consumed without acting in the world or sending packets.</summary>
    public static PhotoModeKeyAction DecideKeyInput(bool photoModeActive, bool pressed, bool echo, bool isEscape, bool isSceneHotkey)
    {
        if (!photoModeActive) return PhotoModeKeyAction.PassThrough;
        if (!pressed || echo) return PhotoModeKeyAction.Consume;
        if (isSceneHotkey) return PhotoModeKeyAction.SceneHotkey;
        if (isEscape) return PhotoModeKeyAction.ExitOnEscape;
        return PhotoModeKeyAction.Consume;
    }

    /// <summary>Single gamepad button choke point while Photo Mode is active: only the cancel action may run (to exit
    /// Photo Mode); every other pad shortcut, menu, craft toggle, or cast is dropped.</summary>
    public static bool AllowPadButton(bool photoModeActive, long actionId, long cancelActionId) =>
        !photoModeActive || (cancelActionId != 0 && actionId == cancelActionId);

    /// <summary>Whether a visible hovered UI movie blocks camera/world mouse input (<c>As3View.AnyMouseOverUi</c>):
    /// while client-side Photo Mode is active, non-<c>AllowInPhotoMode</c> HUD movies take no input and must not block
    /// right-click camera orbit or wheel zoom, while Photo Mode's own overlays (UIPhotoStudioMenuDialog and
    /// UICameraModeHelpDialog) still block. Zero allocation.</summary>
    public static bool CountsAsMouseOverUi(bool photoModeActive, bool allowInPhotoMode) =>
        !photoModeActive || allowInPhotoMode;

    /// <summary>Whether client-side Photo Mode may be entered from the current state.</summary>
    public static bool CanEnter(in PhotoModeContext ctx) => EntryRefusalReason(in ctx) == PhotoModeExitReason.None;

    /// <summary>Enters client-side Photo Mode when <see cref="CanEnter"/> allows it; leaves UI visible so the retail
    /// Photo Studio menu (0x4f8f) and Free Camera Help (0x4f3e) are shown (Ctrl+T can still hide UI). Returns true when entered.</summary>
    public bool TryEnter(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera) =>
        TryEnter(in ctx, layers, setCamera, out _);

    /// <summary>Enters client-side Photo Mode when <see cref="CanEnter"/> allows it, reporting the specific refusal reason
    /// in <paramref name="refused"/> when rejected.</summary>
    public bool TryEnter(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera, out PhotoModeExitReason refused)
    {
        if (Active) { refused = PhotoModeExitReason.None; return false; }
        refused = EntryRefusalReason(in ctx);
        if (refused != PhotoModeExitReason.None) return false;
        Active = true;
        setCamera?.Invoke(true);
        return true;
    }

    /// <summary>Leaves client-side Photo Mode cleanly (idempotent when inactive) and restores UI if Ctrl+T hid it;
    /// returns true when it was active.</summary>
    public bool Exit(PhotoModeExitReason reason, MovieLayers layers, Action<bool> setCamera)
    {
        if (!Active) return false;
        Active = false;
        LastExitReason = reason;
        setCamera?.Invoke(false);
        layers?.LeaveUiHidden();
        return true;
    }

    /// <summary>Toggles client-side Photo Mode via its bindable hotkey.</summary>
    public bool Toggle(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera) =>
        Toggle(in ctx, layers, setCamera, out _);

    /// <summary>Toggles client-side Photo Mode via its bindable hotkey, reporting the refusal reason if entry is blocked.</summary>
    public bool Toggle(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera, out PhotoModeExitReason refused)
    {
        if (Active)
        {
            refused = PhotoModeExitReason.None;
            return Exit(PhotoModeExitReason.Hotkey, layers, setCamera);
        }
        return TryEnter(in ctx, layers, setCamera, out refused);
    }

    /// <summary>Per-frame check while active: exits cleanly if death, PvP/survival, cutscene/trigger camera, or field loss
    /// occurs. Zero allocation.</summary>
    public PhotoModeExitReason Tick(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera)
    {
        if (!Active) return PhotoModeExitReason.None;
        var reason = DisallowedReason(in ctx);
        if (reason == PhotoModeExitReason.None) return PhotoModeExitReason.None;
        Exit(reason, layers, setCamera);
        return reason;
    }
}
