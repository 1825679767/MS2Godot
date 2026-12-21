namespace Ms2.Ui.Hud;

/// <summary>
/// UIBuildBtnGuide (UIHeadUpDisplay, UI id 0x4e7f by vfunc_48 @0x1418dcf60, movie uibuildbtnguideani, GetTypeName "BuildBtnGuideAni";
/// uibuildbtnguide.cpp), the key hint over the cube build button. The ctor sets m_70 0 and m_58 0 (hidden at load), OnLoadComplete
/// (@0x1418dcc90) sets m_70 0 again, vfunc_43 (@0x1418dccc0) is the entity's alignment, and ShowGuide (@0x1418dcde0) sends the movie
/// setKey(the name of action 0x493ed, the install key; uiscenegame.cpp:1442) and showGuide(n), once per changed n.
/// STILL-OPEN: no recovered unit creates this object or calls ShowGuide (a whole-source search of src/ms2 names the class only in its own
/// two files), so the host has no trigger for it; the controller is the whole client surface, ready for the caller.
/// </summary>
public sealed class BuildBtnGuideController : UiController
{
    public const int UiId = 0x4e7f;

    public override string Movie => "uibuildbtnguideani";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "BuildBtnGuideAni";

    /// <summary>
    /// A UIHeadUpDisplay (uibuildbtnguide.h:7), not a UIDialog: no Dialog layer, no tween, not closed by close-all or Esc, no drag
    /// bar placement; its own vfunc_43 only re-aligns (uibuildbtnguide.cpp:53-59).
    /// </summary>
    protected override bool IsDialog => false;

    /// <summary>m_2c = 8 from the UIHeadUpDisplay ctor (uiheadupdisplay.cpp:33); the UIBuildBtnGuide ctor leaves it.</summary>
    public override int LoadLayer => CommonDepth.Damage;

    /// <summary>The ctor's m_58 = 0 (uibuildbtnguide.cpp:25-30).</summary>
    public override bool VisibleOnLoad => false;

    /// <summary>CKeyTable::GetActionKeyName(0x493ed, 0): the install key's caption.</summary>
    public Func<string> InstallKeyName = () => "";

    /// <summary>m_70: the guide last shown.</summary>
    public int Guide { get; private set; }

    public override void OnLoadComplete()
    {
        Guide = 0;
        base.OnLoadComplete();
    }

    /// <summary>ShowGuide (@0x1418dcde0): nothing without the movie or when the guide is the one already shown; else setKey, showGuide.</summary>
    public void ShowGuide(int guide)
    {
        if (Host?.Entity == null || Guide == guide) return;
        Host.Invoke(Host.Entity, "setKey", InstallKeyName() ?? "");
        Host.Invoke(Host.Entity, "showGuide", guide);
        Guide = guide;
    }
}
