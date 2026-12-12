using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMicroGameCoupleDanceMessage (client/ms2/uimicrogamecoupledancemessage.cpp, UI id 0x4f72, type name
/// "MicroGameCoupleDanceMessage", movie uimicrogamecoupledancemessage): the stage and result texts of the couple dance micro game.
/// A HUD part (the ctor's flag 0x1e, LoadSwf(0x1e, 0, 0)). vfunc_43 aligns the root (5, 0, 0) and calls the movie's resizeStage;
/// ShowMessage(text, time) calls showMessage, ShowStageMessage(type, text, time) showStageMessage.
/// </summary>
public sealed class MicroGameCoupleDanceMessageController : UiController
{
    public const int UiId = 0x4f72;
    public const string Name = "MicroGameCoupleDanceMessage";

    public override string Movie => "uimicrogamecoupledancemessage";
    public override string TypeName => Name;
    protected override string EntityMethod => "showMessage";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.MassiveEvent;  // m_2c = 0x1e (uimicrogamecoupledancemessage.cpp:31)

    /// <summary>The last ShowMessage / ShowStageMessage (text, time) for the owner's checks.</summary>
    public (int Type, string Text, float Time)? Last { get; private set; }

    /// <summary>vfunc_43: UIDialog's, then the root aligned (5, 0, 0) and resizeStage.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 5, 0, 0);
        Host.Invoke(Host.Entity, "resizeStage");
    }

    /// <summary>ShowMessage.</summary>
    public void ShowMessage(string text, float time)
    {
        Last = (-1, text, time);
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "showMessage", text, time);
    }

    /// <summary>ShowStageMessage.</summary>
    public void ShowStageMessage(int type, string text, float time)
    {
        Last = (type, text, time);
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "showStageMessage", type, text, time);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 (@0x140e65a80, uimicrogamecoupledancemessage.cpp:55-61): the host unloads the movie.</summary>
    public Action UnloadMovie;

    /// <summary>vfunc_3 (@0x140e65a80, uimicrogamecoupledancemessage.cpp:55-61): unload on field leave (uiservice.cpp:895).</summary>
    public void Unload()
    {
        Last = null;
        UnloadMovie?.Invoke();
    }

    /// <summary>vfunc_28: only the base (the movie's window callbacks).</summary>
    public override bool OnCallback(string name, object[] args) => base.OnCallback(name, args);
}
