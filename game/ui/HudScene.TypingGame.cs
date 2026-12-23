using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The typing game dialog 0x4f89 (UITypingGameDialog), opened by Trigger Ui sub 0xc (CTriggerService::OnTypingGame @0x141863030,
/// triggerservice.cpp:769): an open one closes, SetCountAndLimit, then the dialog opens and holds the keyboard. The countdown is
/// the trigger timer dialog 0x4e95 (UITypingGameDialog::SetCountdown @0x140ee6190) over the session's field timer.
/// </summary>
public partial class HudScene
{
    TypingGameDialogController typingGame;
    MovieDialog typingGameMovie;
    Action unwatchTypingGame;
    readonly bool[] typingHeld = new bool[20];     // the number row 0-9 then the keypad 0-9, down last frame
    readonly bool[] typingPressed = new bool[10];  // a digit's key went down this frame (IsDigitKeyPressed)

    /// <summary>The typing game while it is open, for checks.</summary>
    public TypingGameDialogController TypingGameDialog => typingGame is { IsClosed: false } && typingGameMovie != null ? typingGame : null;

    void WatchTypingGame()
    {
        TypingGameUnwatch();
        if (Net.LiveSession.Instance is not { } live) return;
        Action<int, int> on = (digits, limit) => OnTypingGame(live, digits, limit);
        live.TypingGameReceived += on;
        unwatchTypingGame = () => live.TypingGameReceived -= on;
    }

    void TypingGameUnwatch()
    {
        unwatchTypingGame?.Invoke();
        unwatchTypingGame = null;
        Ms2.Ui.InputBlock.TypingGame = false;
        if (typingGameMovie != null) { typingGameMovie.Host.Unload(); typingGameMovie.QueueFree(); }
        typingGameMovie = null;
        typingGame = null;
    }

    /// <summary>OnTypingGame: an open dialog closes (vfunc_67), the count and limit are set, the dialog opens (vfunc_84 holds the keys).</summary>
    void OnTypingGame(Net.LiveSession live, int digits, int limit)
    {
        if (TypingGameDialog is { } open) open.Close();
        var c = new TypingGameDialogController
        {
            DigitPressed = d => (uint)d < 10u && typingPressed[d],
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            SetCountdown = ms => TypingGameCountdown(live, ms),
            CloseCountdown = CloseTriggerTimer,
            SendResult = live.SendTypingGameResult,
            KeyModifier = on => Ms2.Ui.InputBlock.TypingGame = on,
        };
        c.SetCountAndLimit(digits, limit);
        c.Unloaded += () => { if (typingGame == c) { typingGameMovie?.Host.Unload(); typingGameMovie?.QueueFree(); typingGameMovie = null; } };
        if (GuideRefusesOpen(c.TypeName)) return;
        if (typingGameMovie != null) { typingGameMovie.Host.Unload(); typingGameMovie.QueueFree(); typingGameMovie = null; }
        typingGame = c;
        typingGameMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        // a game whose movie does not load is never up: nobody could play it to its end, so it holds nothing (vfunc_84 runs for an open dialog)
        if (!typingGameMovie.Loaded)
        {
            GD.PushWarning("typing game: the movie did not load, the game is not shown");
            typingGameMovie.Host.Unload();
            typingGameMovie.Free();
            typingGameMovie = null;
            typingGame = null;
            return;
        }
        uiRoot.AddChild(typingGameMovie);
        c.Opened();
        if (Net.LiveSession.LiveCheck) GD.Print($"live: typing game open digits {digits} limit {limit}");
    }

    /// <summary>SetCountdown @0x140ee6190: the field timer set (start the server tick, the limit, flag 1); a limit above 0 opens the timer
    /// dialog 0x4e95 at offset -10, align 1; 0 closes it.</summary>
    void TypingGameCountdown(Net.LiveSession live, int limit)
    {
        live.FieldTimer.Set(live.ServerTick, limit, 1);
        if (limit > 0)
        {
            OpenTriggerTimer(live);
            triggerTimer.SetOffsetY(TypingGameDialogController.CountdownOffsetY);
            triggerTimer.SetAlign(TypingGameDialogController.CountdownAlign);
        }
        else CloseTriggerTimer();
    }

    /// <summary>UITypingGameDialog::vfunc_72: the keys of this frame, then the dialog's check.</summary>
    void TypingGameTick()
    {
        if (typingGameMovie == null || typingGame is not { IsClosed: false } c) return;
        for (int i = 0; i < 10; i++)
        {
            bool row = Input.IsPhysicalKeyPressed(Key.Key0 + i), pad = Input.IsPhysicalKeyPressed(Key.Kp0 + i);
            typingPressed[i] = (row && !typingHeld[i]) || (pad && !typingHeld[10 + i]);
            typingHeld[i] = row;
            typingHeld[10 + i] = pad;
        }
        c.Update();
    }
}
