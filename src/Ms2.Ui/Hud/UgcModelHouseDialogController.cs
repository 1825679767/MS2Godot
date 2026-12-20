using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCModelHouseDialog (uiugcmodelhousedialog.cpp, UI 0x4f3f, movie uiugcmodelhousedialog): the house concept picker a character
/// with no home gets from the plot window's contract (SendRequestCubeMode2, which first sets the plot, SetPlot) and from the
/// learning quest's home goto. The ctor turns the tween on with plot 0; the close (vfunc_67) sets the plot back to 0.
/// OnLoadComplete is UIDialog's. The movie's one call (vfunc_28) is OnHomeConcept(concept).
/// </summary>
public sealed class UgcModelHouseDialogController : UiController
{
    public const int UiId = 0x4f3f;

    public override string Movie => "uiugcmodelhousedialog";
    protected override bool TweenEnabled => true;   // UIUGCModelHouseDialog ctor: SetTweenEnabled(1) (uiugcmodelhousedialog.cpp:41)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "UGCModelHouseDialog";

    /// <summary>m_nPlot: the plot (group) the contract came from, 0 for none.</summary>
    public int Plot { get; private set; }

    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>WorldService::GetLocalPlayer is not null.</summary>
    public Func<bool> HasPlayer = () => true;

    /// <summary>SetPlot (@0x140faf6b0).</summary>
    public void SetPlot(int plot) => Plot = plot;

    /// <summary>vfunc_67 (@0x140faf4a0): UIDialog's close, then the plot back to 0.</summary>
    public override void Close()
    {
        base.Close();
        Plot = 0;
    }

    /// <summary>
    /// vfunc_28 (@0x140faf4f0, uiugcmodelhousedialog.cpp:59-81), compared without case: OnHomeConcept with an argument and a
    /// local player sends RequestCube 2 (plot, concept) for a plot, else MyPC::SendRequestHome (RequestHome 3, concept), and
    /// closes the dialog (CloseDialog(0x4f3f)). Without a player it answers 0.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnHomeConcept", StringComparison.OrdinalIgnoreCase) || args.Length == 0) return false;
        if (!HasPlayer()) return false;
        Choose((int)Ms2.Avm2.Rt.ToNumber(args[0]));
        return true;
    }

    /// <summary>OnHomeConcept after the argument read: the send for the plot or the home, then the close.</summary>
    public void Choose(int concept)
    {
        if (Plot != 0) Send(new HomeContractRequest(Plot, concept));
        else Send(new HomeConceptRequest(concept));
        if (Host != null) Close();
        else Plot = 0;
    }
}
