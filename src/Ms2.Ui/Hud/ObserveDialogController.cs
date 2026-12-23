namespace Ms2.Ui.Hud;

/// <summary>
/// UIObserveDialog's own fields, which outlive its movie: the client registers the dialog once (CUIService RegisterDialog,
/// uiservice.cpp:2475) and opening it only loads the movie, so m_strName and m_bCenterCamera are kept while it is closed.
/// PC::~PC reads the name (FUN_141667f70, pc.cpp:769-776).
/// </summary>
public sealed class ObserveDialogState
{
    /// <summary>m_strName: the watched player's name, "" when none.</summary>
    public string Name { get; private set; } = "";

    /// <summary>m_bCenterCamera (false in the ctor).</summary>
    public bool CenterCamera { get; private set; }

    /// <summary>The loaded movie's controller (the dialog's m_30 is set), or null.</summary>
    internal ObserveDialogController Loaded;

    /// <summary>SetPlayerName (@0x141a735d0, uiobservedialog.cpp:102): the name kept, the center camera off, and the movie's
    /// ChangePlayerName when the movie is loaded.</summary>
    public void SetPlayerName(string name)
    {
        Name = name ?? "";
        CenterCamera = false;
        Loaded?.Host.Invoke("ChangePlayerName", new object[] { Loaded.Drawn(Name) });
    }

    /// <summary>SetCenterCamera (@0x141a736c0, uiobservedialog.cpp:111): the name cleared, the flag kept, and the movie's
    /// SetCenterCamera when the movie is loaded. Only the PvP team camera calls it (MyPC FUN_14152a640, mypc.cpp:3860-3876).</summary>
    public void SetCenterCamera(bool center)
    {
        Name = "";
        CenterCamera = center;
        Loaded?.Host.Invoke("SetCenterCamera", center);
    }
}

/// <summary>
/// UIObserveDialog (dialog 0x4e8a, movie uiobservedialog, GetTypeName "ObserveDialog", uiobservedialog.cpp): the line "watching
/// NAME" with the ESC guide that a dead party member's spectate opens (MyPC::StartObserving, mypc.cpp:3678-3702) and closes
/// (StopObserving, :3705-3729). Its ctor sets FUN_1422dc3b0(1) (<see cref="KeysWhileTextFocused"/>).
/// </summary>
public class ObserveDialogController : UiController
{
    public const int UiId = 0x4e8a;

    /// <summary>The registered dialog's fields (one per HUD, kept between opens).</summary>
    public ObserveDialogState State { get; init; } = new();

    /// <summary>The local player's StopObserving, which Esc runs (vfunc_13); null without a local player.</summary>
    public Action StopObserving;

    public ObserveDialogController()
    {
        Unloaded += () => { if (State.Loaded == this) State.Loaded = null; };
    }

    /// <summary>The own pc's move and skill keys (vfunc_47): the load takes them, the close gives them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public override string Movie => "uiobservedialog";
    /// <summary>The watched player's name as drawn.</summary>
    internal string Drawn(string name) => ShownName(name);
    /// <summary>A method only ObserveDialog has.</summary>
    protected override string EntityMethod => "ChangePlayerName";
    public override string TypeName => "ObserveDialog";
    public override bool KeysWhileTextFocused => true;

    /// <summary>Streamer mode switched: the watched player's name again (a centre camera names none).</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (!State.CenterCamera) Host.Invoke("ChangePlayerName", new object[] { ShownName(State.Name) });
    }

    /// <summary>OnLoadComplete (@0x141a733e0, uiobservedialog.cpp:57-62): UIDialog's, the movie's initData(name, center), then
    /// vfunc_47(0) (UIObject's: the move and skill keys held, <see cref="KeyLayerHold.MoveAndSkill"/>).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        State.Loaded = this;
        Host.Invoke("initData", new object[] { ShownName(State.Name), State.CenterCamera });
        keys.Take();
    }

    /// <summary>vfunc_13 (@0x141a734d0, uiobservedialog.cpp:67-79): Esc runs the local player's StopObserving and takes the key,
    /// before UIDialog's own Esc close.</summary>
    public override bool EscapeKey()
    {
        StopObserving?.Invoke();
        return true;
    }

    /// <summary>vfunc_67 (@0x141a73580, uiobservedialog.cpp:90-94): UIDialog's close, then vfunc_47(1), the keys given back.</summary>
    public override void Close()
    {
        base.Close();
        keys.Give();
    }
}
