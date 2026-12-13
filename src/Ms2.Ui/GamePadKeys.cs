namespace Ms2.Ui;

/// <summary>
/// The key table ids of the game pad's buttons. MS2InputService::GetGamePadButtonIndex (@0x140d8b300, ms2inputservice.cpp:427-435)
/// reads key 0x92..0xa1 as NiInputGamePad::Button (key - 0x92), in the enum's order (NiInputGamePad.h: NIGP_LUP 0, LDOWN, LLEFT,
/// LRIGHT, L1, L2, R1, R2, RUP, RDOWN, RLEFT, RRIGHT, A (left stick press), B (right stick press), START, SELECT 15); the left
/// cluster is the d-pad and the right cluster the face buttons. Godot reports a pad's buttons in SDL's positional layout, so
/// each button maps to the slot at the same place: the south face button is RDOWN (0x9b), the north RUP (0x9a).
/// RemapPadButtonForDualShock (@0x140d8c150) swaps six slots for pad kind 2, where DirectInput reports a DualShock's raw
/// button order; SDL already reports those (the triggers, stick clicks, start and select) at their positions, so that swap has
/// no counterpart here. The face buttons are the other part: the client's slot names are the Xbox letters (y 0x9a, a 0x9b, x 0x9c,
/// b 0x9d) and the dual icons export_icon_key_dual_* draw them in DirectInput's order (component_v1.gfx: dual_a is the Square,
/// dual_b the Cross, dual_x the Circle, dual_y the Triangle), so with pad kind 2 a DualShock's Square is the slot a, its Cross
/// the slot b, its Circle the slot x and its Triangle the slot y, not the south / east / west / north positions
/// (DefaultPSKey.xml: jump 0x9d the Cross, interact 0x9b the Square, cancel 0x9c the Circle).
/// L2 and R2 (0x97, 0x99) are the triggers: NiInputXInputGamePad (NiInputXInputGamePad.cpp:147-150) hands bLeftTrigger and
/// bRightTrigger (0..255) to NiInputGamePad::UpdateAnalogButton (@0x141d07150, NiInputGamePad.cpp:421-470), which holds the
/// button down while the value is at least ms_iDefaultAnalogThreshold (32: the exe's .data int at 0x1439fae7c, read by its two
/// compares and never written) and releases it below. Godot reports them as JoyAxis.TriggerLeft/Right (4, 5) in 0..1
/// (<see cref="Triggers"/>).
/// </summary>
public static class GamePadKeys
{
    public const int DpadUp = 0x92, DpadDown = 0x93, DpadLeft = 0x94, DpadRight = 0x95;
    public const int L1 = 0x96, L2 = 0x97, R1 = 0x98, R2 = 0x99;
    public const int North = 0x9a, South = 0x9b, West = 0x9c, East = 0x9d;
    public const int LeftStick = 0x9e, RightStick = 0x9f, Start = 0xa0, Select = 0xa1;

    /// <summary>The key id of Godot's JoyButton <paramref name="button"/> (SDL order: A 0, B 1, X 2, Y 3, Back 4, Guide 5, Start 6,
    /// LeftStick 7, RightStick 8, LeftShoulder 9, RightShoulder 10, DpadUp 11 .. DpadRight 14); 0 for a button the client has
    /// no slot for (Guide, Misc1, the paddles, the touchpad). <paramref name="padKind"/> 2 (<see cref="PadKinds.Dual"/>) reads the face
    /// buttons in the dual icons' order (the class summary).</summary>
    public static int KeyOfButton(int button, int padKind = PadKinds.XInput) => button switch
    {
        0 => padKind == PadKinds.Dual ? East : South,
        1 => padKind == PadKinds.Dual ? West : East,
        2 => padKind == PadKinds.Dual ? South : West,
        3 => North,
        4 => Select,
        6 => Start,
        7 => LeftStick,
        8 => RightStick,
        9 => L1,
        10 => R1,
        11 => DpadUp,
        12 => DpadDown,
        13 => DpadLeft,
        14 => DpadRight,
        _ => 0,
    };

    /// <summary>Godot's JoyButton for key id <paramref name="key"/> (<see cref="KeyOfButton"/> the other way); -1 for none (the
    /// triggers L2 / R2 are axes).</summary>
    public static int ButtonOfKey(int key, int padKind = PadKinds.XInput) => key switch
    {
        South => padKind == PadKinds.Dual ? 2 : 0,
        East => padKind == PadKinds.Dual ? 0 : 1,
        West => padKind == PadKinds.Dual ? 1 : 2,
        North => 3,
        Select => 4,
        Start => 6,
        LeftStick => 7,
        RightStick => 8,
        L1 => 9,
        R1 => 10,
        DpadUp => 11,
        DpadDown => 12,
        DpadLeft => 13,
        DpadRight => 14,
        _ => -1,
    };

    /// <summary>NiInputGamePad::ms_iDefaultAnalogThreshold: a trigger at or above it is down.</summary>
    public const int AnalogThreshold = 32;

    /// <summary>The key id of Godot's trigger JoyAxis <paramref name="axis"/> (TriggerLeft 4, TriggerRight 5); 0 for the sticks.</summary>
    public static int KeyOfAxis(int axis) => axis switch { 4 => L2, 5 => R2, _ => 0 };

    /// <summary>UpdateAnalogButton's test on Godot's 0..1 trigger value, as the XInput byte (value * 255).</summary>
    public static bool AnalogDown(float value) => (int)(value * 255f + 0.5f) >= AnalogThreshold;

    /// <summary>The two triggers' down state: a motion that takes a trigger to <see cref="AnalogDown"/> is its key's press,
    /// one below the threshold its release (UpdateAnalogButton's new press / release).</summary>
    public sealed class Triggers
    {
        bool left, right;

        /// <summary>The key pressed by this motion of <paramref name="axis"/>, else 0 (still down, released, or not a trigger).</summary>
        public int Motion(int axis, float value)
        {
            int key = KeyOfAxis(axis);
            if (key == 0) return 0;
            bool down = AnalogDown(value);
            bool was = key == L2 ? left : right;
            if (key == L2) left = down; else right = down;
            return down && !was ? key : 0;
        }

        /// <summary>Both triggers up (the pad was turned off or left).</summary>
        public void Reset() => left = right = false;
    }
}
