using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIFishingFloatDialog (client/ms2/uifishingfloatdialog.cpp, "FishingFloatDialog", UI id 0x4ee7, movie uifishingfloatdialog): the float game
/// that opens when a fish bites hard (CFishingManager's Update at the bite's end). Not closable (the ctor's SetFlag(1, 1)). The load tells
/// the movie the key's name (setKeyText of action 0x493e2, key type 2 with the gamepad), the fish size class (setFishSize) and the rank
/// (setFishRank), starts the loop sound 0 and plays System_Fishing_ActionPopup. The key's press runs the movie's onFishUp, its release
/// onFishUpRelease (vfunc_13 @0x140f44180). The movie answers onFloatTouchDown (the float game was lost: FishingRequest mode 10, close,
/// System_Fishing_ActionFail), onFloatOut (the red loop 1 instead of the blue 2) and onFloatIn (the blue instead of the red). The result of the
/// game (<see cref="GetResult"/>) is the movie's getResult.
/// </summary>
public sealed class FishingFloatDialogController : UiController
{
    public const int UiId = 0x4ee7;
    /// <summary>The action key of the game (IsActionKeyPressed(0x493e2)).</summary>
    public const int ActionKey = 0x493e2;
    public const string ActionPopupSound = "System_Fishing_ActionPopup", ActionFailSound = "System_Fishing_ActionFail";
    /// <summary>The loop sounds (StartSound @0x140f44520): 0 the action, 1 the red, 2 the blue.</summary>
    public static readonly string[] LoopSounds =
    {
        "ETC/Fishing/Sound_Fish_Action.xml", "ETC/Fishing/Sound_Fish_Action_Red.xml", "ETC/Fishing/Sound_Fish_Action_Blue.xml",
    };

    public override string Movie => "uifishingfloatdialog";
    public override int LoadLayer => CommonDepth.PopupDialog;   // m_2c = 0x1a (uifishingfloatdialog.cpp:95)
    protected override bool TweenEnabled => true;   // UIFishingFloatDialog ctor: SetTweenEnabled(1) (uifishingfloatdialog.cpp:97)
    protected override string EntityMethod => "setKeyText";
    /// <summary>GetTypeName (@0x140f43ea0).</summary>
    public override string TypeName => "FishingFloatDialog";
    public override bool NotClosable => true;

    /// <summary>CKeyTable::GetActionKeyName(0x493e2, kind): the bound key's name; kind 2 is the gamepad's.</summary>
    public Func<int, int, string> ActionKeyName = (_, _) => "";
    /// <summary>The gamepad state's m_bUse.</summary>
    public Func<bool> GamepadInUse = () => false;
    /// <summary>CFishingManager::SendFishingMode10.</summary>
    public Action FailMinigame = () => { };
    /// <summary>PlaySystemSound(key, "").</summary>
    public event Action<string> PlaySystemSound;
    /// <summary>StartSound/StopSound of the loops: (index, started).</summary>
    public event Action<int, bool> LoopSound;
    /// <summary>MS2InputService::StartRumbleFor (uifishingfloatdialog.cpp:136, DBL_MAX on load).</summary>
    public Action<double> StartRumble;
    /// <summary>MS2InputService::StopRumble (uifishingfloatdialog.cpp:147, on close).</summary>
    public Action StopRumble;

    int sizeClass;   // m_178
    int rank;        // m_17c
    readonly bool[] loops = new bool[3];   // m_180

    public int SizeClass => sizeClass;
    public int Rank => rank;
    public bool LoopPlaying(int i) => loops[i];

    /// <summary>SetFishInfo (@0x140f44440): without fish data nothing is kept; else the rank (cube d) and the size class of cube b.</summary>
    public void SetFishInfo(FishTable fish, FishingMessage.Cube cube)
    {
        if (fish?.Get((uint)cube.FishId) is not { } data) return;
        rank = cube.Rank;
        sizeClass = data.GetSizeClass((uint)cube.Size);
    }

    /// <summary>OnLoadComplete (@0x140f43f20).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity != null)
        {
            Host.Invoke(Host.Entity, "setKeyText", ActionKeyName(ActionKey, GamepadInUse() ? 2 : 0));
            Host.Invoke(Host.Entity, "setFishSize", sizeClass);
            Host.Invoke(Host.Entity, "setFishRank", rank);
        }
        StartSound(0);
        PlaySystemSound?.Invoke(ActionPopupSound);
        StartRumble?.Invoke(double.MaxValue);   // UIFishingFloatDialog::OnLoadComplete (uifishingfloatdialog.cpp:133-137)
    }

    /// <summary>StartSound (@0x140f44520): a running loop of the index stops first.</summary>
    void StartSound(int i)
    {
        if (loops[i]) StopSound(i);
        loops[i] = true;
        LoopSound?.Invoke(i, true);
    }

    void StopSound(int i)
    {
        if (!loops[i]) return;
        loops[i] = false;
        LoopSound?.Invoke(i, false);
    }

    /// <summary>vfunc_67 (@0x140f44120): UIDialog's close, then the three loops stop.</summary>
    public override void Close()
    {
        base.Close();
        StopSound(0);
        StopSound(1);
        StopSound(2);
        StopRumble?.Invoke();   // UIFishingFloatDialog::vfunc_67 (uifishingfloatdialog.cpp:147)
    }

    /// <summary>vfunc_13 (@0x140f44180): the action key's press runs onFishUp, its release onFishUpRelease; true when it took the key.</summary>
    public bool ActionKeyEvent(bool pressed)
    {
        if (Host?.Entity == null) return false;
        Host.Invoke(Host.Entity, pressed ? "onFishUp" : "onFishUpRelease");
        return true;
    }

    /// <summary>GetResult (@0x140f44490): the movie's getResult, false without the movie.</summary>
    public bool GetResult()
    {
        if (Host?.Entity == null) return false;
        return Host.Invoke(Host.Entity, "getResult") is true or 1 or 1.0;
    }

    /// <summary>vfunc_28 (@0x140f44280).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onfloattouchdown":
                FailMinigame();
                Close();
                PlaySystemSound?.Invoke(ActionFailSound);
                return true;
            case "onfloatout":
                if (!IsClosed) { StopSound(2); StartSound(1); }
                return false;
            case "onfloatin":
                if (!IsClosed) { StopSound(1); StartSound(2); }
                return false;
        }
        return false;
    }
}
