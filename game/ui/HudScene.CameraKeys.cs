using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2Godot.Ui;

// The camera modes' zoom actions read as held keys (CTargetCameraMode::vfunc_9 targetcameramode.cpp:322-325 and
// CHomeCameraMode::vfunc_9 homecameramode.cpp:321-324: Unk_PCMove::IsActionKeyDown(300008 / 300009)).
public partial class HudScene
{
    /// <summary>
    /// Each frame: the keys the key table binds to the zoom in and zoom out actions, read like any own key (IsActionKeyDown gives
    /// nothing while a text field has the focus or under a field move's loading screen, <see cref="CompactActionDown"/>), handed to
    /// the field's camera, which takes them with the wheel as one axis. 0 B/frame.
    /// </summary>
    void TickCameraZoomKeys()
    {
        var f = field ?? Field.Active;
        if (hudModel == null || f == null || !IsInstanceValid(f)) return;
        if (hudModel.Keys is not { } keys) { f.HoldZoom(false, false); return; }
        // the keys split in two reads, the keyboard's (and mouse's) and the pad's, so the pad's camera options take only the
        // pad: its speed scales a zoom only pad keys hold, its invert swaps the right stick's up and down. Plain, the two
        // reads together are the one read of every bound key (KeyIdDown: an id past 0x91 that is no keyboard or mouse key is
        // the pad's)
        zoomKeyDown ??= id => !IsPadKeyId(id) && CastKeyDown(id);
        zoomPadDown ??= id => IsPadKeyId(id) && CastKeyDown(CameraSensitivity.PadKey(id, Settings.CameraPadInvertY));
        bool keyIn = keys.IsActionKeyDown(CameraZoomInput.ZoomInAction, zoomKeyDown), keyOut = keys.IsActionKeyDown(CameraZoomInput.ZoomOutAction, zoomKeyDown);
        bool padIn = keys.IsActionKeyDown(CameraZoomInput.ZoomInAction, zoomPadDown), padOut = keys.IsActionKeyDown(CameraZoomInput.ZoomOutAction, zoomPadDown);
        f.HoldZoom(keyIn || padIn, keyOut || padOut, padOnly: (padIn || padOut) && !keyIn && !keyOut);
    }
    System.Func<int, bool> zoomKeyDown, zoomPadDown;

    /// <summary>A client key id KeyIdDown reads from the pad: past 0x91 and no keyboard or mouse key.</summary>
    static bool IsPadKeyId(int id) => id > 0x91 && MouseButtonOfId(id) == null && GodotKeyOfId(id) == null;

    /// <summary>Whether a key the key table binds to the action is held, for the live run's scripted key press (the same read as any own key).</summary>
    public bool ActionHeld(long action) => CompactActionDown(action);

    /// <summary>The key ids the key table binds to the action with the Godot key each maps to, for the live run's log.</summary>
    public string ActionKeysText(long action) => hudModel?.Keys == null ? "no key table"
        : string.Join(", ", hudModel.Keys.KeysOfAction(action).Select(id => $"0x{id:x} -> {GodotKeyOfId(id)?.ToString() ?? "none"}"));

    /// <summary>The physical key the key table binds to the zoom in (or out) action, for the live run's scripted key press; null when none is bound.</summary>
    public Key? ZoomKey(bool zoomIn)
    {
        if (hudModel?.Keys == null) return null;
        foreach (int dik in hudModel.Keys.KeysOfAction(zoomIn ? CameraZoomInput.ZoomInAction : CameraZoomInput.ZoomOutAction))
            if (GodotKeyOfId(dik) is { } g) return g;
        return null;
    }
}
