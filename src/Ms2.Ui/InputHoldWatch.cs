namespace Ms2.Ui;

/// <summary>What keeps the own pc's keys and clicks away (<see cref="InputBlock"/>), one bit per holder.</summary>
[Flags]
public enum InputHold
{
    None = 0,
    /// <summary>A field move's loading screen (<see cref="FieldMoveCover"/>).</summary>
    LoadingScreen = 1,
    /// <summary>The game connection is being taken up again, or changes the channel with the field kept.</summary>
    Connection = 2,
    TypingGame = 4,
    /// <summary>A window's layer on the move or the action keys (<see cref="KeyInputLayers"/>).</summary>
    KeyLayers = 8,
    /// <summary>A state flag on the own pc other than the key layers' (a duel, the taxi camera, a field that locks the pc).</summary>
    StateFlags = 16,
    /// <summary>A camera mode that does not let the pc move.</summary>
    Camera = 32,
}

/// <summary>
/// Watches the holds on the player's input and says which one lasts: one log line when a hold passes its limit, one when it ends.
/// A window left open or a server that never answers also holds for long, so the line is information, not an error in itself; it names
/// the holder and the time, which a report of "the keys were dead" otherwise lacks. Ours, the client has none.
/// The one hold it ends itself is the loading screen's when nothing is left to end it (no move, no load, no screen up): the player
/// would else stand in a drawn field without input until the next map.
/// </summary>
public sealed class InputHoldWatch
{
    /// <summary>A hold is reported after this time.</summary>
    public const ulong LimitMs = 20_000;
    /// <summary>A loading lock nobody is due to give back is given back after this time.</summary>
    public const ulong OrphanMs = 3_000;

    const int Holders = 6;
    readonly ulong[] since = new ulong[Holders];
    int held, reported;
    ulong orphanSince;
    bool orphan;

    /// <summary>The log line's sink.</summary>
    public Action<string> Log = _ => { };

    /// <summary>A hold is being timed.</summary>
    public bool Any => held != 0;

    /// <summary>The holds in force now.</summary>
    public static InputHold Held()
    {
        var h = InputHold.None;
        if (FieldMoveCover.Up) h |= InputHold.LoadingScreen;
        if (InputBlock.ConnectionHeld()) h |= InputHold.Connection;
        if (InputBlock.TypingGame) h |= InputHold.TypingGame;
        if (KeyInput.Shared.MoveHeld || KeyInput.Shared.AttackHeld) h |= InputHold.KeyLayers;
        if ((InputBlock.OwnStateFlags() & ~KeyInputLayers.MoveStateFlag) != 0) h |= InputHold.StateFlags;
        if (!InputBlock.PhotoModeActive && !InputBlock.OwnCameraAllowsMove()) h |= InputHold.Camera;
        return h;
    }

    /// <summary>One frame at <paramref name="nowMs"/>. <paramref name="coverDue"/>: a move, a load or a loading screen is still to give the
    /// loading lock back.</summary>
    public void Tick(ulong nowMs, bool coverDue) => Tick(nowMs, coverDue, Held());

    /// <summary><see cref="Tick(ulong, bool)"/> with the holds given.</summary>
    public void Tick(ulong nowMs, bool coverDue, InputHold holds)
    {
        int now = (int)holds;
        for (int i = 0; i < Holders; i++)
        {
            int bit = 1 << i;
            if ((now & bit) != 0)
            {
                if ((held & bit) == 0) since[i] = nowMs;
                else if ((reported & bit) == 0 && nowMs - since[i] >= LimitMs)
                {
                    reported |= bit;
                    Log($"input held for {(nowMs - since[i]) / 1000} s by {Name((InputHold)bit, coverDue)}");
                }
            }
            else if ((reported & bit) != 0)
            {
                reported &= ~bit;
                Log($"input hold ended after {(nowMs - since[i]) / 1000} s: {(InputHold)bit}");
            }
        }
        held = now;

        if ((holds & InputHold.LoadingScreen) == 0 || coverDue) { orphan = false; return; }
        if (!orphan) { orphan = true; orphanSince = nowMs; return; }
        if (nowMs - orphanSince < OrphanMs) return;
        orphan = false;
        Log($"input was held by a loading screen that is gone, {(nowMs - since[0]) / 1000} s after it came up: given back");
        FieldMoveCover.Lower();
    }

    static string Name(InputHold hold, bool coverDue) => hold switch
    {
        InputHold.LoadingScreen => coverDue ? "the loading screen: the map or the server's field entry is still on its way" : "a loading screen that is gone",
        InputHold.Connection => "the game connection: lost, or a channel change that keeps the field",
        InputHold.TypingGame => "the typing game",
        InputHold.KeyLayers => $"a window ({KeyInput.Shared.Describe()})",
        InputHold.StateFlags => $"the own character's state flags 0x{InputBlock.OwnStateFlags():x}",
        InputHold.Camera => "a camera that does not let the character move",
        _ => hold.ToString(),
    };
}
