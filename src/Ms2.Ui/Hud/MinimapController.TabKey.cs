using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// The minimap's held key, the action "minimapExtendView" (<see cref="FieldShortcuts.MinimapExtendViewAction"/>, Tab in the
/// default table): hold it and the movie draws the large map, let go and it is small again. UIMinimapDialog::vfunc_13 polls
/// the action; <see cref="TabKeyPoll"/> is that body, the host calls it for each press, release and loss of the window's focus.
/// </summary>
public sealed partial class MinimapController
{
    /// <summary>The draw layer OnTabKeyDown moves the window to while the key is held (FUN_1422dc260(0x1a), uiminimapentity.cpp:2063).</summary>
    public const int TabDrawLayer = CommonDepth.PopupDialog;

    bool tabHeld;            // m_1fa: the large map is shown for the held key
    bool tabGuideHeld;       // m_1fb: a guide action keeps the large map on (FUN_141a3ad80), the key's poll stays off
    bool padTabHeld;         // the current tabHeld came from a pad press (so pad disconnect/disable lets it go)
    bool tabToggleMode;      // opt-in QoL: Tab toggles the large map instead of requiring hold (default false = retail hold)
    bool hasPreTabZoom;      // fine zoom saved before onTabKeyDown so onTabKeyUp does not snap back to 0.5/1.0/1.5
    double preTabZoom = 1.0;
    bool preTabFullMap;

    /// <summary>m_1fa.</summary>
    public bool TabHeld => tabHeld;

    /// <summary>Whether the pad is holding the large map open (cleared on release, OnTabKeyUp, or pad disconnect).</summary>
    public bool PadTabHeld => padTabHeld;

    /// <summary>Opt-in QoL: when true, pressing the minimap extend action toggles the large map open/closed (Escape and focus
    /// loss also close it) instead of requiring the key to be held. Default false matches retail UIMinimapDialog::vfunc_13.</summary>
    public bool TabToggleMode
    {
        get => tabToggleMode;
        set
        {
            if (tabToggleMode == value) return;
            tabToggleMode = value;
            // Leaving toggle mode while the large map is toggled open dismisses it so it cannot stay stuck open.
            if (!value && tabHeld && !tabGuideHeld) OnTabKeyUp();
        }
    }

    /// <summary>The window moved to another draw layer (FUN_1422dc260 = UISwfEntity::SwapDepthLayer, uiswfentity.cpp:268): the
    /// layer it is drawn in now. STILL-OPEN: OnTabKeyDown / OnTabKeyUp also move the entity between the manager's input lists
    /// (RemoveFromLayer / AddToLayer, m_e0 and 3, uiswfentitymanager.cpp:749-775); ours has no such lists.</summary>
    public event Action<int> DepthLayerSwapped;

    /// <summary>
    /// UIMinimapDialog::vfunc_13 @0x141a36f10 (uiminimapentity.cpp:1346-1366) past the base dialog's keys: no movie (m_30) or the
    /// guide's hold (m_1fb) does nothing; a held map with the window inactive (g_bAppActive 0) is let go; else a press of the
    /// action shows the large map unless a text field of the movie has the focus, and its release lets it go.
    /// When <see cref="TabToggleMode"/> is enabled, a press toggles the large map open/closed and release is ignored.
    /// </summary>
    public void TabKeyPoll(bool pressed, bool released, bool textFieldFocused, bool appActive)
    {
        if (Host?.Entity == null) return;
        if (tabGuideHeld) return;
        if (tabHeld && !appActive) { OnTabKeyUp(); return; }
        if (tabToggleMode)
        {
            if (pressed && !textFieldFocused)
            {
                if (tabHeld) OnTabKeyUp();
                else OnTabKeyDown();
            }
            return;
        }
        if (pressed) { if (!textFieldFocused) OnTabKeyDown(); }
        else if (released) OnTabKeyUp();
    }

    /// <summary>Dismisses a toggled large map on Escape; returns true when consumed. Does nothing in Hold mode or under a guide hold.</summary>
    public override bool EscapeKey()
    {
        if (!tabToggleMode || !tabHeld || tabGuideHeld || Host?.Entity == null) return false;
        OnTabKeyUp();
        return true;
    }

    /// <summary>Dismisses a toggled large map (e.g., when opening a dialog, leaving the field sub-scene, or raising the field move cover).
    /// Does nothing in Hold mode or under a guide hold.</summary>
    public void DismissToggledTab()
    {
        if (tabToggleMode && tabHeld && !tabGuideHeld && Host?.Entity != null) OnTabKeyUp();
    }

    /// <summary>
    /// The pad's half of <see cref="TabKeyPoll"/>, once per pad frame: vfunc_13's IsActionKeyPressed / IsActionKeyReleased
    /// (keytable.cpp:1079-1105) walk every key bound to the action, the pad keys too (WasKeyPressedGated / WasKeyReleasedGated
    /// read the pad, ms2inputservice), and DefaultXboxKey.xml and DefaultPSKey.xml bind d-pad up to it. A press counts only
    /// when <paramref name="canShow"/> (the same gates as the key's: in the field, no loading cover, no dialog that took the
    /// key first); a release always lets go in Hold mode (ignored in Toggle mode). If the pad disconnects or is disabled while
    /// holding the large map, the hold is let go without disturbing a keyboard or guide hold. <paramref name="textFieldFocused"/>
    /// is read only on a press.
    /// </summary>
    public void PadPoll(PadInput pad, bool canShow, Func<bool> textFieldFocused, bool appActive = true)
    {
        if (pad == null || !pad.Present)
        {
            if (padTabHeld)
            {
                padTabHeld = false;
                if (!tabGuideHeld) OnTabKeyUp();
            }
            return;
        }
        if (tabHeld && !appActive && !tabGuideHeld)
        {
            OnTabKeyUp();
            return;
        }
        if (!canShow && tabToggleMode && padTabHeld && !tabGuideHeld)
        {
            OnTabKeyUp();
            return;
        }
        bool pressed = pad.IsActionKeyPressed(FieldShortcuts.MinimapExtendViewAction);
        bool released = pad.IsActionKeyReleased(FieldShortcuts.MinimapExtendViewAction);
        if (pressed || released)
        {
            bool was = tabHeld;
            TabKeyPoll(pressed && canShow, released, pressed && textFieldFocused(), appActive);
            if (pressed && !was && tabHeld) padTabHeld = true;
            if ((released && !tabToggleMode) || !tabHeld) padTabHeld = false;
        }
    }

    /// <summary>
    /// UIMinimapDialog::OnTabKeyDown @0x141a3aca0 (:2054): not while the field has no minimap (m_forceMinimize) or its image is not
    /// loaded (m_1fc); the movie's onTabKeyDown, m_1fa, then the window is drawn in layer 26.
    /// </summary>
    public void OnTabKeyDown()
    {
        if (Host?.Entity == null) return;
        if (ForceMinimize) return;
        if (!fieldLoaded) return;
        if (!tabHeld && wheelZoom)
        {
            preTabZoom = CurrentZoom;
            preTabFullMap = FullMap;
            hasPreTabZoom = true;
        }
        Host.Invoke("onTabKeyDown");
        tabHeld = true;
        DepthLayerSwapped?.Invoke(TabDrawLayer);
    }

    /// <summary>UIMinimapDialog::OnTabKeyUp @0x141a3abd0 (:2039): only while held; the movie's onTabKeyUp, m_1fa off, the window back
    /// in its own draw layer (m_2c).</summary>
    public void OnTabKeyUp()
    {
        if (Host?.Entity == null) return;
        if (!tabHeld) return;
        Host.Invoke("onTabKeyUp");
        tabHeld = false;
        padTabHeld = false;
        if (hasPreTabZoom)
        {
            hasPreTabZoom = false;
            ApplyFineZoom(preTabZoom, preTabFullMap, notifySave: false);
        }
        DepthLayerSwapped?.Invoke(LoadLayer);
    }

    /// <summary>CGuideActionMinimapMaximize::vfunc_3 @0x141382ef0 (guideaction.cpp:331-345): m_1fb (FUN_141a3ad80), then OnTabKeyDown
    /// or OnTabKeyUp.</summary>
    public void GuideMaximize(bool on)
    {
        tabGuideHeld = on;
        if (on) OnTabKeyDown(); else OnTabKeyUp();
    }

    /// <summary>
    /// UIMinimapDialog::vfunc_43 @0x141a36e90 (uiminimapentity.cpp:1336-1344), on load and each resize: m_1fa off, then ChangeStageSize
    /// (@0x141a44e60, :2226) = the movie's changeStageSize, which sizes the large map from the stage (0.8 of its height) that
    /// onTabKeyDown opens it at; without it the large map stays as small as the window. Then the placement as before.
    /// STILL-OPEN: the client does not call UIDialog's vfunc_43 here but ApplyAlignment (:2243, the client side m_alignment,
    /// FUN_141901c10) after it; the movie's "alignment" below stands for it. vfunc_18 (:1368, the resize) runs the same two calls
    /// when the movie is loaded; the resize reaches <see cref="Layout"/> through UiController.Resize.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        // ChangeStageSize (:2228) calls OnTabKeyUp first: a resize with the key held (vfunc_18, m_1fa still on) puts the depth layer
        // back too, not only the movie's size. On load the key is not held, so this does nothing, as vfunc_43's m_1fa reset.
        OnTabKeyUp();
        // the native minimap is made with its data (OnLoadComplete), after the first layout, and reads the stage's size itself then
        if (Host?.Entity != null && (PartHost == null || native != null)) Host.Invoke("changeStageSize");
        base.Layout(stageW, stageH);
    }

    // STILL-OPEN: vfunc_26 (the unload, :1140-1152) and vfunc_43 (a stage size change, :1337) put m_1fa / m_1fb back to off; the
    // host builds a new controller for each field, so the unload's reset is that; a resize with the key held goes through Layout.
}
