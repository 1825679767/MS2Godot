using System;

namespace Ms2.Ui.Hud;

/// <summary>Why Photo Mode exited (for diagnostics and tests).</summary>
public enum PhotoModeExitReason
{
    None,
    Hotkey,
    Escape,
    FieldChange,
    DamageTaken,
    Death,
    PvpOrSurvival,
    CutSceneOrTriggerCamera,
    SubSceneChanged,
    Disconnect,
    RestrictedState,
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
    /// <summary>True while Photo Mode owns the bounded free camera and hidden UI.</summary>
    public bool Active { get; private set; }

    /// <summary>The reason Photo Mode most recently exited (None before first exit).</summary>
    public PhotoModeExitReason LastExitReason { get; private set; }

    /// <summary>CFieldData::FUN_1403744a0 (fielddata.cpp:648, mapType 9), CFieldData::GetPkMode (fielddata.cpp:814),
    /// or active PvP mode on the local player.</summary>
    public static bool IsPvpField(int mapType, int pkMode, int ownPvpMode) =>
        mapType == 9 || pkMode != 0 || ownPvpMode != 0;

    /// <summary>Maple Survival / Mushking Royale (MapleSurvivalManager state != 0 or active survival HUD) or Legion Battle
    /// (mapType 17).</summary>
    public static bool IsSurvivalField(int mapType, int survivalState, bool survivalHudOpen) =>
        mapType == 17 || survivalState != 0 || survivalHudOpen;

    /// <summary>Returns the exit reason if a live condition forbids Photo Mode, or <see cref="PhotoModeExitReason.None"/>.</summary>
    public static PhotoModeExitReason DisallowedReason(in PhotoModeContext ctx)
    {
        if (!ctx.HasFieldAndPlayer) return PhotoModeExitReason.FieldChange;
        if (ctx.IsDead) return PhotoModeExitReason.Death;
        if (ctx.IsPvp || ctx.IsSurvival) return PhotoModeExitReason.PvpOrSurvival;
        if (ctx.InCutScene || ctx.TriggerCameraRunning) return PhotoModeExitReason.CutSceneOrTriggerCamera;
        if (ctx.InTalk || (ctx.SubScene != SubSceneId.Field && ctx.SubScene != SubSceneId.UiHidden))
            return PhotoModeExitReason.SubSceneChanged;
        if (ctx.InCubeMode || ctx.InObserver || ctx.InFishing || ctx.InRestrictedMoveState)
            return PhotoModeExitReason.RestrictedState;
        return PhotoModeExitReason.None;
    }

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

    /// <summary>Whether Photo Mode may be entered from the current state.</summary>
    public static bool CanEnter(in PhotoModeContext ctx) =>
        !ctx.InputBlocked
        && !ctx.InOtherFreeCamera
        && DisallowedReason(in ctx) == PhotoModeExitReason.None;

    /// <summary>Enters Photo Mode when <see cref="CanEnter"/> allows it; returns true when entered.</summary>
    public bool TryEnter(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera)
    {
        if (Active || !CanEnter(in ctx)) return false;
        Active = true;
        setCamera?.Invoke(true);
        layers?.EnterUiHidden();
        return true;
    }

    /// <summary>Leaves Photo Mode cleanly (idempotent when inactive); returns true when it was active.</summary>
    public bool Exit(PhotoModeExitReason reason, MovieLayers layers, Action<bool> setCamera)
    {
        if (!Active) return false;
        Active = false;
        LastExitReason = reason;
        setCamera?.Invoke(false);
        layers?.LeaveUiHidden();
        return true;
    }

    /// <summary>Toggles Photo Mode via its bindable hotkey.</summary>
    public bool Toggle(in PhotoModeContext ctx, MovieLayers layers, Action<bool> setCamera) =>
        Active
            ? Exit(PhotoModeExitReason.Hotkey, layers, setCamera)
            : TryEnter(in ctx, layers, setCamera);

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
