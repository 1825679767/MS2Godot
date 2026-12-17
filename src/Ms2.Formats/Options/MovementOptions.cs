namespace Ms2.Formats.Options;

/// <summary>
/// Movement input feel options beyond the original client (Experimental -> Movement), stored in user://settings.cfg under
/// [movement], never in GameOption.xml. None of them moves the player farther, faster or sooner than the original: they
/// only change which of the held inputs counts. The wire is unchanged (the move direction sent is one the original sends too).
/// </summary>
public static class MovementOptions
{
    /// <summary>Holding both keys of an axis (left and right, or up and down): off (default) is the original, where left
    /// beats right and up beats down whatever the order (Unk_PCMove::GetMoveDirection @0x141683290, unit_141682f80.cpp:319-335);
    /// on, the key pressed last wins and letting it go returns to the one still held.</summary>
    public const string OppositeKeysLastWinsKey = "opposite_keys_last_wins";
}
