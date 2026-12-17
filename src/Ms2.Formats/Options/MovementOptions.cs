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

    /// <summary>Letting go of one key of a held diagonal: off (default) is the original, which keeps moving and facing the
    /// diagonal for 50 ms more (Unk_PCMove::UpdateMoveDirection's Timer::Start(0x32), unit_141682f80.cpp:454-490) so two keys let
    /// go a few frames apart still end facing the diagonal; on, the remaining key's direction takes over in the same frame.</summary>
    public const string CrispDiagonalReleaseKey = "crisp_diagonal_release";

    /// <summary>The left stick's dead zone for moving: off (default) is a round one, which is ours (the original reads the
    /// stick through its own pad layer, not ported): the stick reads centred only within <c>PadInput.DeadZone</c> of the centre,
    /// so the direction turns smoothly past the axes and the move is not dropped for a frame there (StickKeptSign, FUN_140d8c550,
    /// still drops a turn back of more than a right angle). On is the per-axis dead zone the port had before, where each axis
    /// under the dead zone reads 0 (directions near an axis snap onto it) and an axis changing sign drops the move for one frame.
    /// The walk threshold stays at the same stick deflection in both.</summary>
    public const string OriginalStickDeadzoneKey = "original_stick_deadzone";
}
