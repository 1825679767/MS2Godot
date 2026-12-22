using System;

namespace Ms2.Ui;

/// <summary>
/// Gamepad state machine for front-end scenes (Launcher, Login, Server List, Character Select, Character Create) and modal
/// boxes before entering a field.
/// <para>Original client: MS2InputService::OnTick (@0x140d8a880, ms2inputservice.cpp:153-210) runs only once
/// SetGamePadEnabled(true) is called after loading a character's CharacterOption.xml, so front-end scenes have no gamepad
/// navigation or cursor control without a mouse.</para>
/// <para>Intentional improvement over original: provides both native-style D-pad/left-stick navigation with Confirm (South /
/// Start), Cancel (East) and Tab (West) outside cursor mode, and virtual cursor mode (toggled by Select, with left-stick
/// motion, L1/R1 slow/fast speed, right-stick Y scroll wheel, and South or L3 left-click / R3 right-click). 0 B/frame.</para>
/// </summary>
public sealed class FrontEndPad
{
    /// <summary>Repeat cadence for held D-pad or left-stick navigation outside cursor mode (seconds).</summary>
    public const float NavInitialDelay = 0.30f, NavRepeatInterval = 0.12f;

    /// <summary>The most one frame counts as hold time (seconds). A step on the character list builds that character's scene, and a
    /// release made during such a long frame is only seen after it: counted in full, a short tap would step a second time.</summary>
    public const float NavMaxFrame = 0.05f;

    int navXDir, navYDir;
    float navXWait, navYWait;
    bool confirmLeftDown;

    /// <summary>Whether the front-end cursor currently holds a left click pressed via the South face button.</summary>
    public bool HasHeldClick => confirmLeftDown;

    /// <summary>One front-end pad frame: cursor step (in cursor mode), directional navigation, and confirm/cancel/tab edges.</summary>
    public struct Step
    {
        public PadInput.CursorStep Cursor;
        public int NavX, NavY;     // -1 left/up, +1 right/down, 0 none (outside cursor mode)
        public bool Confirm;       // South (A/Cross) or Start outside cursor mode
        public bool South;         // South alone (Confirm without Start) outside cursor mode
        public bool Cancel;        // East (B/Circle), both in and out of cursor mode
        public bool TabNext;       // West (X/Square) outside cursor mode
    }

    /// <summary>Clears repeat timers and returns whether a South-button cursor click was held (caller should emit mouse-up).</summary>
    public bool Reset()
    {
        navXDir = navYDir = 0;
        navXWait = navYWait = 0f;
        bool release = confirmLeftDown;
        confirmLeftDown = false;
        return release;
    }

    /// <summary>
    /// A front-end frame without a poll (the scene is reloaded, as after each step on the character list): the held click is let go
    /// as in <see cref="Reset"/>, but a held direction stays known, so it is not taken for a new press on the next poll; its repeat
    /// delay starts again.
    /// </summary>
    public bool Pause()
    {
        int x = navXDir, y = navYDir;
        bool release = Reset();
        navXDir = x; navYDir = y;
        navXWait = navYWait = NavInitialDelay;
        return release;
    }

    /// <summary>
    /// Whether the front-end pad host must tear down active front-end state (release held clicks, unlock pad cursor, clear
    /// cursor mode) for the current frame. Returns true when entering a non-front-end scene (such as LoadingScene or HudScene)
    /// or raising the field-move loading cover; returns false on HudScene -&gt; HudScene reloads (where
    /// <paramref name="activeInFrontEnd"/> is false) and during a 1-frame null reload inside a front-end scene.
    /// </summary>
    public static bool ShouldLeaveFrontEnd(bool activeInFrontEnd, bool isFrontEndScene, bool isNullScene, bool loadingCoverUp, bool loadingOrGameState)
    {
        if (!activeInFrontEnd) return false;
        if (loadingCoverUp || loadingOrGameState) return true;
        return !isFrontEndScene && !isNullScene;
    }

    /// <summary>
    /// Whether the front-end pad host should poll the pad on this frame. False outside front-end scenes, during
    /// scene-change null frames, or once field loading has begun (<paramref name="loadingCoverUp"/> or
    /// <paramref name="loadingOrGameState"/>), so teardown runs once on the first loading frame and polling stays off
    /// while the outgoing front-end scene remains current under the loading cover.
    /// </summary>
    public static bool ShouldPollFrontEnd(bool isFrontEndScene, bool loadingCoverUp, bool loadingOrGameState) =>
        isFrontEndScene && !loadingCoverUp && !loadingOrGameState;

    /// <summary>
    /// Next appearance category index when stepping by <paramref name="delta"/>, starting from the controller's current
    /// category when known (&gt;= 0) so mouse-selected categories stay in sync with pad stepping.
    /// </summary>
    public static int StepCategoryIndex(int controllerCategory, int fallbackCategory, int delta, int count = 7)
    {
        if (count <= 0) return 0;
        int cur = controllerCategory >= 0 ? controllerCategory : fallbackCategory;
        int dir = delta > 0 ? 1 : delta < 0 ? -1 : 0;
        return ((cur + dir) % count + count) % count;
    }

    /// <summary>
    /// Advances one frame over <paramref name="pad"/> using the physical button layout for <paramref name="padKind"/>
    /// (Xbox A/B/X or PlayStation Cross/Circle/Square both map South=Confirm, East=Cancel, West=Tab).
    /// </summary>
    public Step Tick(PadInput pad, int padKind, float sensitivityH, float sensitivityV, float frames60)
    {
        var s = new Step();
        if (pad == null || !pad.Present)
        {
            if (Reset()) s.Cursor.LeftUp = true;
            return s;
        }

        int confirmKey = GamePadKeys.KeyOfButton(0, padKind);   // SDL South: Xbox A / PlayStation Cross
        int cancelKey = GamePadKeys.KeyOfButton(1, padKind);    // SDL East: Xbox B / PlayStation Circle
        int tabKey = GamePadKeys.KeyOfButton(2, padKind);       // SDL West: Xbox X / PlayStation Square

        bool wasCursor = pad.CursorMode;
        s.Cursor = pad.TickCursor(sensitivityH, sensitivityV, frames60,
            GamePadKeys.LeftStick, GamePadKeys.RightStick, GamePadKeys.Select);

        // In cursor mode, South (A / Cross) also clicks left mouse so front-end UI does not require L3 clicks.
        if (wasCursor)
        {
            if (confirmLeftDown)
            {
                if (!pad.CursorMode || pad.WasKeyReleased(confirmKey) || !pad.IsKeyDown(confirmKey))
                {
                    s.Cursor.LeftUp = true;
                    confirmLeftDown = false;
                }
            }
            else if (pad.CursorMode && pad.WasKeyPressed(confirmKey))
            {
                s.Cursor.LeftDown = true;
                confirmLeftDown = true;
            }
        }
        else if (confirmLeftDown)
        {
            s.Cursor.LeftUp = true;
            confirmLeftDown = false;
        }

        // Cancel (East: B / Circle) always acts as Escape/Back, matching HudScene.Pad.cs.
        s.Cancel = pad.WasKeyPressed(cancelKey);

        if (pad.CursorMode || wasCursor)
        {
            navXDir = navYDir = 0;
            navXWait = navYWait = 0f;
            return s;
        }

        float dt = Math.Min(frames60 / 60f, NavMaxFrame);
        int rawX = AxisDir(pad.IsKeyDown(GamePadKeys.DpadLeft) || pad.IsKeyDown(PadInput.LeftStickLeft),
                           pad.IsKeyDown(GamePadKeys.DpadRight) || pad.IsKeyDown(PadInput.LeftStickRight));
        int rawY = AxisDir(pad.IsKeyDown(GamePadKeys.DpadUp) || pad.IsKeyDown(PadInput.LeftStickUp),
                           pad.IsKeyDown(GamePadKeys.DpadDown) || pad.IsKeyDown(PadInput.LeftStickDown));
        s.NavX = Repeat(rawX, dt, ref navXDir, ref navXWait);
        s.NavY = Repeat(rawY, dt, ref navYDir, ref navYWait);
        s.South = pad.WasKeyPressed(confirmKey);
        s.Confirm = s.South || pad.WasKeyPressed(GamePadKeys.Start);
        s.TabNext = pad.WasKeyPressed(tabKey);
        return s;
    }

    static int AxisDir(bool neg, bool pos) => neg == pos ? 0 : neg ? -1 : 1;

    static int Repeat(int raw, float dt, ref int dir, ref float wait)
    {
        if (raw == 0) { dir = 0; wait = 0f; return 0; }
        if (raw != dir) { dir = raw; wait = NavInitialDelay; return raw; }
        if (dt <= 0f) return 0;
        wait -= dt;
        if (wait > 0f) return 0;
        wait += NavRepeatInterval;
        if (wait < 0f) wait = 0f;
        return raw;
    }
}
