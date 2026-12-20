namespace Ms2.Ui.Hud;

/// <summary>
/// UIConstructHelpDialog (dialog 0x4e85, movie uiconstructhelpdialog, GetTypeName "ConstructHelpDialog", uiconstructhelpdialog.cpp:56-60):
/// the housing build HUD MyPC::vfunc_135 (@0x1415238d0, mypc.cpp:1364-1397) opens when the pc enters the cube mode (not for craft mode 2)
/// and closes when it leaves it. The ctor (@0x141905eb0) turns the tween on. OnLoadComplete (@0x141906000, :69-78) invokes
/// setMode(!CubeMapInformationService::FUN_1410c35c0()) on the movie entity once the service exists (the plot mode 1 of the
/// field's home gives false). The movie raises nothing of its own: vfunc_28 (@0x141906140, :93-100) answers FUN_1418fc760's
/// OnGameExit and OnGameOption (uichatballoon.cpp:463) after UIDialog's.
/// <para>vfunc_43 (@0x1419061b0, :114-131), the layout pass, places the movie entity by ASDisplayObject::vfunc_2(mode, dx, dy)
/// (<see cref="UiHost.Align"/>) at the top right: dy 0x21 when the field is a home (WorldService::FUN_141bcb1a0, map type 3), the pc
/// owns it (FUN_1418fd280) and its visitor set (f430, FUN_1410d5930) is empty, else dx -300; without the cube map service it is
/// not placed (<see cref="Placement"/>). OnMessage (@0x141906380) is UIDialog's, then a message box answer handed to
/// FUN_14151f200 (messageboxqueue.cpp:46: the shown box closes, the next queued one shows): the host's message box queue does
/// that for every box, so the dialog adds nothing. MyPC::vfunc_135 plays the enter and leave sounds
/// (<see cref="CubeCraftState.Set"/>).</para>
/// </summary>
public sealed class ConstructHelpDialogController : UiController
{
    public const int UiId = 0x4e85;

    public override string Movie => "uiconstructhelpdialog";
    protected override bool TweenEnabled => true;   // UIConstructHelpDialog ctor: SetTweenEnabled(1) (uiconstructhelpdialog.cpp:56)
    protected override string EntityMethod => "setMode";
    public override string TypeName => "ConstructHelpDialog";   // GetTypeName (:56-60)
    /// <summary>The ctor's SetFlag(0, 1) (uiconstructhelpdialog.cpp:57): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005).</summary>
    public override bool AlwaysOn => true;

    /// <summary>CubeMapInformationService::FUN_1410c35c0 (the field home's plot mode is 1); null when the service is not there
    /// (OnLoadComplete returns before the invoke, :72-73).</summary>
    public Func<bool?> PlotMode = () => null;

    /// <summary>vfunc_43's test (:121-127): the field is a home (FUN_141bcb1a0), the own pc owns it (FUN_1418fd280) and the visitor
    /// set is empty (f430, FUN_1410d5930 copies it into kVisitors).</summary>
    public Func<bool> OwnHomeWithoutVisitors = () => false;

    /// <summary>The cube map service is there (vfunc_43 returns before the placement without it, :117-119).</summary>
    public Func<bool> ServiceReady = () => false;

    /// <summary>OnGameExit (FUN_1418fc760, uichatballoon.cpp:463): the quit message box 0x288.</summary>
    public event Action GameExit;
    /// <summary>OnGameOption (FUN_1418fc760): the options dialog.</summary>
    public event Action GameOption;

    /// <summary>What setMode last got (for tests and the host); null before the invoke.</summary>
    public bool? Mode { get; private set; }

    /// <summary>The (dx, dy) vfunc_43 adds to the top right place (vfunc_2(6, dx, dy)): (0, 0x21) or (-300, 0).</summary>
    public (int Dx, int Dy) Placement => OwnHomeWithoutVisitors() ? (0, 0x21) : (-300, 0);

    /// <summary>vfunc_43 (@0x1419061b0): UIDialog's layout first, then with the service and the movie entity the entity goes top
    /// right by <see cref="Placement"/>.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (!ServiceReady() || Host?.Entity is not { } e) return;
        var (dx, dy) = Placement;
        Host.Align(e, 6, dx, dy);
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();                 // UIDialog::OnLoadComplete
        if (PlotMode() is not { } plot) return;
        Mode = !plot;
        Host.Invoke(Host.Entity, "setMode", Mode.Value);   // m_30->Invoke("setMode", !FUN_1410c35c0())
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, "OnGameExit")) { GameExit?.Invoke(); return true; }
        if (Is(name, "OnGameOption")) { GameOption?.Invoke(); return true; }
        return false;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
