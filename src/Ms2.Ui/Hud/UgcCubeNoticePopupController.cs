namespace Ms2.Ui.Hud;

/// <summary>
/// The movie side of one <see cref="CubeNoticePopup"/>: UIUGCCubeNoticePopup's uiugccubenoticepopup ("UI" + GetTypeName
/// "UGCCubeNoticePopup"), loaded on layer 7 (the constructor's LoadSwf(7)), hidden at load (m_58 = 0), its root the entity
/// (vfunc_41: CreateGameEntity of the root). OnLoadComplete is the base, then SetVisible(1); the text goes to the root's
/// setText(title, text) and setShow(bool); the root's visibility (hidden at load) follows the popup's; the place to the root's x / y (UpdateScreenPosition).
/// </summary>
public sealed class UgcCubeNoticePopupController : UiController
{
    public override string Movie => "uiugccubenoticepopup";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "setText";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.ChatBalloon;   // LoadSwf(7)
    public override bool VisibleOnLoad => false;
    public override string TypeName => "UGCCubeNoticePopup";

    public CubeNoticePopup Popup { get; }

    public UgcCubeNoticePopupController(CubeNoticePopup popup)
    {
        Popup = popup;
        popup.SetTextCall = (title, text) => { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setText", title, text); };
        popup.SetShowCall = on => { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setShow", on); };
        popup.SetVisibleCall = on => { if (Host?.Entity != null) Host.SetVisible(Host.Entity, on); };
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Popup.OnLoaded();
    }

    float placedX = float.NaN, placedY = float.NaN;

    /// <summary>The root's place (SetPositionFloat); an unchanged place is not set again.</summary>
    public void Place(float x, float y)
    {
        if (Host?.Entity == null) return;
        if (x == placedX && y == placedY) return;
        placedX = x; placedY = y;
        Host.Set(Host.Entity, "x", (double)x);
        Host.Set(Host.Entity, "y", (double)y);
    }

    /// <summary>GetWidthCeil / GetHeightCeil of the root.</summary>
    public (int Width, int Height) Size()
    {
        if (Host?.Entity == null) return (0, 0);
        return ((int)Math.Ceiling(Ms2.Avm2.Rt.ToNumber(Host.Get(Host.Entity, "width"))),
                (int)Math.Ceiling(Ms2.Avm2.Rt.ToNumber(Host.Get(Host.Entity, "height"))));
    }
}
