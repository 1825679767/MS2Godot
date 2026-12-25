using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// Unk_PCMove::UpdateMoveDirection (@0x141683a90, unit_141682f80.cpp:454-492) and the pick of its result in FUN_141683900
/// (:426-436): letting go of one key of a diagonal keeps the diagonal (m_dir) for 50 ms (Timer::Start(0x32)), so that both keys
/// let go together end the move facing the diagonal. Letting go of the second key while the timer runs stops it, and only that
/// frame still moves along the diagonal (m_moving); any move key pressed stops it, and the keys' own direction counts at once.
/// The client reads the keys' edges; here an edge is a change of the read direction between two frames. A stick's sweep across
/// an axis ((x, +y) to (x, -y)) lets go of nothing and never starts the hold.
/// </summary>
public struct DiagonalHold
{
    /// <summary>The timer's 0x32 ms, in seconds.</summary>
    public const float Seconds = 0.05f;

    /// <summary>The time the hold still runs; 0 or less: none.</summary>
    public float Left;
    /// <summary>m_dir: the diagonal held, in the form of the input.</summary>
    public Vector2 Dir;

    /// <summary>
    /// The frame's direction for the input <paramref name="input"/> after <paramref name="previous"/> (x right, y forward, 0 for
    /// an axis with no key), <paramref name="dt"/> seconds later. <paramref name="crisp"/> (the option, not in the client) never
    /// starts a hold; one that runs ends by itself. <paramref name="lastFrame"/>: the frame that lets go of the second key still
    /// gets the diagonal; a caller whose input also goes to zero when the pc may not move leaves it off.
    /// </summary>
    public Vector2 Step(Vector2 previous, Vector2 input, float dt, bool crisp, bool lastFrame)
    {
        // the timer is started with the frame's time: this frame's time counts before the test, not on the frame that starts it
        if (Left > 0f) Left -= dt;
        bool runs = Left > 0f;
        bool letGoX = previous.X != 0f && input.X == 0f, letGoY = previous.Y != 0f && input.Y == 0f;
        bool wasDiagonal = previous.X != 0f && previous.Y != 0f;
        if (!crisp && wasDiagonal && ((letGoX && input.Y == previous.Y) || (letGoY && input.X == previous.X)))
        {
            Left = Seconds;
            Dir = previous;
            return Dir;
        }
        if (letGoX || letGoY)
        {
            Left = 0f;
            return runs && lastFrame ? Dir : input;
        }
        if ((input.X != 0f && input.X != previous.X) || (input.Y != 0f && input.Y != previous.Y)) { Left = 0f; return input; }
        return runs ? Dir : input;
    }
}
