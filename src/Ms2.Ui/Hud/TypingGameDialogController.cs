namespace Ms2.Ui.Hud;

/// <summary>
/// UITypingGameDialog (client/ms2/uitypinggamedialog.cpp, UI id 0x4f89, type name "TypingGameDialog", movie uitypinggamedialog):
/// the number typing game a trigger starts (Trigger type 9 sub 0xc, CTriggerService::OnTypingGame @0x141863030,
/// triggerservice.cpp:769: SetCountAndLimit(count, limit ms), then open). The movie shows a row of random digits (setData);
/// once it has shown them ("OnShowNumberComplete") the countdown starts and each frame the next digit key is polled
/// (vfunc_72 @0x141ee5900 -> FUN_140ee5c10): a right key is answered with successKeyInput(index), a wrong one with
/// failKeyInput(index) and failGame, running out of time with failGameTimeout, and the whole row typed with successGame. The
/// movie's own "SuccessGameProgress" / "FailGameProgress" then send the result. The dialog holds the keyboard (SetModifier2).
/// The ctor (@0x140ee52f0) sets SetFlag(1, 1), count 4 and a limit of 10000 ms, and no tween.
/// </summary>
public sealed class TypingGameDialogController : UiController
{
    public const int UiId = 0x4f89;
    public const string Name = "TypingGameDialog";
    /// <summary>The system sounds (s_strFail, s_strKeyHit, s_strKeyPopUp, s_strSuccess, :24-27).</summary>
    public const string FailSound = "System_TypingGame_Fail_01", KeyHitSound = "System_TypingGame_Key_Hit_01",
        KeyPopUpSound = "System_TypingGame_Key_PopUp_01", SuccessSound = "System_TypingGame_Success_01";
    /// <summary>The countdown's y offset and align on the timer dialog (SetCountdown @0x140ee6190: SetOffsetY(-10), SetAlign(1)).</summary>
    public const int CountdownOffsetY = -10, CountdownAlign = 1;

    public override string Movie => "uitypinggamedialog";
    public override string TypeName => Name;
    protected override string EntityMethod => "setData";
    /// <summary>The ctor's SetFlag(1, 1): Esc and CloseAllDialogs pass it by.</summary>
    public override bool NotClosable => true;
    protected override bool TweenEnabled => false;

    /// <summary>GetRandomRange(10, 0): a digit 0-9.</summary>
    public Func<int> RandomDigit = () => Random.Shared.Next(10);
    /// <summary>IsDigitKeyPressed (@0x140ee5ff0): the digit's key (the number row key or the keypad's) went down this frame.</summary>
    public Func<int, bool> DigitPressed = _ => false;
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>SetCountdown (@0x140ee6190): the field timer set to the limit from the server tick and the timer dialog 0x4e95
    /// opened (limit above 0) or closed.</summary>
    public Action<int> SetCountdown = _ => { };
    /// <summary>CloseCountdown (@0x140ee6240): the timer dialog 0x4e95 closed when it is open.</summary>
    public Action CloseCountdown = () => { };
    /// <summary>SuccessGameProgress / FailGameProgress's packet (FUN_140710590): Trigger 9, 0xc and 1 or 0.</summary>
    public Action<bool> SendResult = _ => { };
    /// <summary>SetModifier2 (@0x140ee5fc0): the typing game holds the keyboard (<see cref="InputBlock"/> bit 8).</summary>
    public Action<bool> KeyModifier = _ => { };

    readonly List<int> answer = new();
    readonly Countdown timer = new();
    int count = 4;       // m_nCount
    int limitMs = 10000; // m_nLimitMs
    int index;           // m_nIndex

    /// <summary>The digits the movie was given.</summary>
    public IReadOnlyList<int> Answer => answer;
    public int Index => index;
    /// <summary>m_bPlaying: the countdown runs and the keys are polled.</summary>
    public bool Playing { get; private set; }
    public int Count => count;
    public int LimitMs => limitMs;

    /// <summary>SetCountAndLimit @0x140ee57b0.</summary>
    public void SetCountAndLimit(int digits, int limit)
    {
        count = digits;
        limitMs = limit;
    }

    /// <summary>vfunc_84 @0x140ee5850, after the dialog opened: the keyboard held.</summary>
    public void Opened() => HoldKeyboard(true);

    /// <summary>This game holds the keyboard. The client has one dialog object, ours one per game: a game that ends after the next one
    /// opened gives back only its own hold.</summary>
    bool holdsKeyboard;

    void HoldKeyboard(bool on)
    {
        if (holdsKeyboard == on) return;
        holdsKeyboard = on;
        KeyModifier(on);
    }

    /// <summary>A game whose movie goes without its close (replaced, or never loaded) lets the keyboard go too: nothing else would.</summary>
    protected internal override void GiveKeys() => HoldKeyboard(false);

    /// <summary>vfunc_67 @0x140ee5880: UIDialog's close, then the keyboard released.</summary>
    public override void Close()
    {
        base.Close();
        HoldKeyboard(false);
    }

    /// <summary>OnLoadComplete @0x140ee58b0: UIDialog's, then the digits.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        GenerateSequence();
    }

    /// <summary>GenerateSequence @0x140ee5a20: count random digits to the movie (setData) and kept as the answer; the pop up sound.</summary>
    void GenerateSequence()
    {
        var digits = new List<object>();
        for (int i = 0; i < count; i++)
        {
            int d = RandomDigit();
            digits.Add((uint)d);
            answer.Add(d);
        }
        Host.Invoke(Host.Entity, "setData", digits);
        Sound(KeyPopUpSound);
    }

    /// <summary>vfunc_28 @0x140ee5960: UIDialog's, then the movie's three calls.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "OnShowNumberComplete", StringComparison.OrdinalIgnoreCase)) { OnShowNumberComplete(); return true; }
        if (string.Equals(name, "SuccessGameProgress", StringComparison.OrdinalIgnoreCase)) { Finish(true); return true; }
        if (string.Equals(name, "FailGameProgress", StringComparison.OrdinalIgnoreCase)) { Finish(false); return true; }
        return false;
    }

    /// <summary>OnShowNumberComplete @0x140ee5ba0: the limit counted from now, the countdown shown, the keys polled.</summary>
    void OnShowNumberComplete()
    {
        if (Host?.Entity == null) return;
        timer.Start(limitMs);
        SetCountdown(limitMs);
        Playing = true;
    }

    /// <summary>SuccessGameProgress @0x140ee6090 / FailGameProgress @0x140ee6110: Trigger 9, 0xc and 1 or 0, then the dialog closes.</summary>
    void Finish(bool success)
    {
        SendResult(success);
        Close();
    }

    /// <summary>vfunc_72 @0x140ee5900 each frame while open: with the countdown running FUN_140ee5c10 (@0x140ee5c10) polls the keys.</summary>
    public void Update()
    {
        if (Host?.Entity == null || IsClosed || !Playing) return;
        if (answer.Count <= index)
        {
            CloseCountdown();
            Sound(SuccessSound);
            Host.Invoke(Host.Entity, "successGame");
            Playing = false;
            return;
        }
        if (timer.IsExpired)
        {
            CloseCountdown();
            Sound(FailSound);
            Host.Invoke(Host.Entity, "failGameTimeout");
            Playing = false;
            return;
        }
        int wanted = answer[index];
        bool pressed = false, hit = false;
        for (int i = 0; i < 10; i++)
        {
            if (!DigitPressed(i)) continue;
            pressed = true;
            if (wanted == i) hit = true;
            else { hit = false; break; }
        }
        if (!pressed) return;
        Sound(KeyHitSound);
        if (hit)
        {
            Host.Invoke(Host.Entity, "successKeyInput", index);
            index++;
            return;
        }
        Sound(FailSound);
        CloseCountdown();
        Host.Invoke(Host.Entity, "failKeyInput", index);
        Host.Invoke(Host.Entity, "failGame");
        Playing = false;
    }
}
