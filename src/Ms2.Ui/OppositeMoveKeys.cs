namespace Ms2.Ui;

/// <summary>
/// The press order of the opposite move keys, for the "opposite keys: last pressed wins" option (Experimental -> Movement,
/// <see cref="Ms2.Formats.Options.MovementOptions.OppositeKeysLastWinsKey"/>). The original has no order: with left and right
/// both held left wins, with up and down both held up wins (Unk_PCMove::GetMoveDirection @0x141683290,
/// unit_141682f80.cpp:319-335). Here a key going down makes it the newer of its axis; with both held the newer one moves, and
/// letting it go returns to the one still held. Both going down in the same read keeps the original's pick. Reading the same
/// key state again changes nothing, so several reads in one frame agree. A value type: no allocation.
/// </summary>
public struct OppositeMoveKeys
{
    bool left, right, up, down;
    sbyte newerX, newerY;   // -1 left / 1 right, 1 up / -1 down; 0 = no order yet (the original's pick)

    /// <summary>Takes the four move keys' state and gives the direction (X right, Y forward): <paramref name="lastWins"/>
    /// false is the original's left-over-right and up-over-down whatever the order; true lets the newer key of a held pair
    /// win. The order is kept with the option off too, so turning it on mid-hold is right at once.</summary>
    public (int X, int Y) Resolve(bool leftDown, bool rightDown, bool upDown, bool downDown, bool lastWins)
    {
        newerX = Newer(leftDown && !left, rightDown && !right, -1, 1, newerX);
        newerY = Newer(upDown && !up, downDown && !down, 1, -1, newerY);
        left = leftDown; right = rightDown; up = upDown; down = downDown;
        if (!leftDown && !rightDown) newerX = 0;
        if (!upDown && !downDown) newerY = 0;
        int x = Axis(leftDown, rightDown, -1, 1, lastWins ? newerX : (sbyte)0);
        int y = Axis(upDown, downDown, 1, -1, lastWins ? newerY : (sbyte)0);
        return (x, y);
    }

    /// <summary>Forgets the held keys and their order (keys read as up while the input is blocked or the app is inactive).</summary>
    public void Clear() => this = default;

    static sbyte Newer(bool firstWentDown, bool secondWentDown, sbyte first, sbyte second, sbyte was) =>
        firstWentDown && secondWentDown ? (sbyte)0 : firstWentDown ? first : secondWentDown ? second : was;

    /// <summary>One axis: <paramref name="first"/> is the key the original lets win (left, up).</summary>
    static int Axis(bool firstDown, bool secondDown, int first, int second, sbyte newer) =>
        firstDown && secondDown ? (newer != 0 ? newer : first) : firstDown ? first : secondDown ? second : 0;
}
