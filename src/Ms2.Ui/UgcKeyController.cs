namespace Ms2.Ui;

/// <summary>The cube palette's key modes (uiugccubepalettedialog.h:29-65): what the field's mouse does in cube mode.</summary>
public enum UgcKeyMode
{
    /// <summary>UGCKeyMode (F1): every mouse slot is empty (vfunc_2..7 at 0x140ef4df0-0x140ef4e90); its per-frame vfunc_1
    /// (@0x140ef1c00, uiugccubepalettedialog.cpp:1955-1958) only sets the UI service's flag.</summary>
    Plain,
    /// <summary>UGCKeyMode1 (F2, the controller's first mode): the click move with the skips (vfunc_1 @0x140ef1c70,
    /// :1967-2028), place or remove (vfunc_5 @0x140ef21c0, :2031-2046) and the wheel (vfunc_7 @0x140ef22d0, :2049-2058).</summary>
    Pick,
    /// <summary>UGCKeyMode2 (F3): the click move without the skips (vfunc_1 @0x140ef2370, :2068-2116) and place or remove
    /// (vfunc_5 @0x140ef2810, :2119-2134); no wheel (vfunc_7 is the base's empty one).</summary>
    PickAll,
}

/// <summary>
/// UGCKeyController (uiugccubepalettedialog.cpp:2136-2216), the cube palette dialog's input forwarder. The ctor
/// (@0x140ef2920) gives it UGCKeyMode1; the per-frame vfunc_0 (@0x140ef29c0) swaps the mode on the release of F1 (DIK 0x3b),
/// F2 (0x3c) or F3 (0x3d), first one wins, only while FUN_140ef4970 holds (the own pc is in cube mode). The palette dialog
/// is made once, so the mode stays through palette closes and field changes for the session.
/// The UI service flag each mode's vfunc_1 sets (FUN_141adbdc0 → FUN_141adbd60, uiservice.cpp:1184; 0 in mode 1, 1 in the
/// others) is kept as <see cref="WheelHeld"/>: GetMouseDelta reads it, and with it set gives the wheel as 0, so the camera's
/// zoom keys never see a turn.
/// </summary>
public sealed class UgcKeyController
{
    /// <summary>The DIK codes of F1, F2 and F3.</summary>
    public const int KeyPlain = 0x3b, KeyPick = 0x3c, KeyPickAll = 0x3d;

    public UgcKeyMode Mode { get; private set; } = UgcKeyMode.Pick;

    /// <summary>A key's release; true when it is one of F1-F3 and the own pc is in cube mode (the mode is then set again,
    /// a new mode object in the client even for the same mode).</summary>
    public bool KeyReleased(int dik, bool inCubeMode)
    {
        if (!inCubeMode) return false;
        switch (dik)
        {
            case KeyPlain: Mode = UgcKeyMode.Plain; return true;
            case KeyPick: Mode = UgcKeyMode.Pick; return true;
            case KeyPickAll: Mode = UgcKeyMode.PickAll; return true;
            default: return false;
        }
    }

    /// <summary>The left button's release picks under the cursor and moves the guide (vfunc_1 of modes 1 and 2).</summary>
    public bool Picks => Mode != UgcKeyMode.Plain;

    /// <summary>The pick skips world objects and material kinds 1-3 (mode 1 only).</summary>
    public bool PickSkips => Mode == UgcKeyMode.Pick;

    /// <summary>The mouse place or remove at the craft's cell (vfunc_5 of modes 1 and 2).</summary>
    public bool PlaceRemove => Mode != UgcKeyMode.Plain;

    /// <summary>The wheel steps the craft (vfunc_7, mode 1 only).</summary>
    public bool Wheel => Mode == UgcKeyMode.Pick;

    /// <summary>CUIService m_n124 (FUN_141adbd60), the wheel held from the game. CUIService::FUN_141adbd10 (uiservice.cpp:1163-1166)
    /// is 1 while it is set, and CInputKeyHandler::GetMouseDelta (@0x14116dbf0, inputkeyhandler.cpp:246-261) and
    /// MS2InputService::GetMouseDelta (ms2inputservice.cpp:372-385) then give the wheel as 0. Unk_PCMove::IsActionKeyDown
    /// (unit_141682f80.cpp:234-245) reads the zoom keys 300008/300009 from that wheel, so the camera does not zoom. Mode 1 sets
    /// it each frame while the palette is open, so there the wheel moves only the craft, never the camera; F1 and F3 let
    /// the camera have it again.</summary>
    public bool WheelHeld { get; private set; }

    /// <summary>The palette's per-frame update (UIUGCCubePaletteDialog::vfunc_15 @0x140eea7c0, uiugccubepalettedialog.cpp:845-849,
    /// while the palette is open) to vfunc_0 (only in cube mode) and the mode's vfunc_1: UGCKeyMode (@0x140ef1c00, :1955-1958)
    /// lets the wheel go; UGCKeyMode1 (@0x140ef1c70, :1977) holds it and UGCKeyMode2 (@0x140ef2370, :2078) lets it go, both only
    /// with the pc's construction guide (GetConstructionGuide), else the flag stays as it was.</summary>
    public void Frame(bool inCubeMode, bool hasGuide)
    {
        if (!inCubeMode) return;
        if (Mode == UgcKeyMode.Plain) WheelHeld = false;
        else if (hasGuide) WheelHeld = Mode == UgcKeyMode.Pick;
    }

    /// <summary>The palette's close (UIUGCCubePaletteDialog::vfunc_67 @0x140eea550, uiugccubepalettedialog.cpp:809,
    /// FUN_141adbdc0(1)) lets the wheel go.</summary>
    public void PaletteClosed() => WheelHeld = false;
}
