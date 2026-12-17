namespace Ms2.Ui;

/// <summary>Action <see cref="ViewMouseGate.OnMotion"/> directs the view to take on a mouse move.</summary>
public enum MouseMotionAction : byte
{
    /// <summary>The view is hidden; ignore the move completely.</summary>
    Ignore = 0,
    /// <summary>The view is visible but the point is outside its clip rect or occluded by a higher view: pass covered=true and do not consume.</summary>
    MoveCovered = 1,
    /// <summary>The view is visible, inside its clip rect, and uncovered: hit-test and dispatch normally.</summary>
    MoveNormal = 2,
}

/// <summary>Action <see cref="ViewMouseGate.OnButton"/> directs the view to take on a mouse button press or release.</summary>
public enum MouseButtonAction : byte
{
    /// <summary>Do not dispatch to the Flash player and do not consume the event.</summary>
    Ignore = 0,
    /// <summary>Hidden, out-of-clip, or occluded release for a button pressed while visible: deliver covered=true Move + MouseButton(false) so held controls never stick pressed, without rolling over hidden widgets or creating tooltips.</summary>
    DeliverCoveredRelease = 1,
    /// <summary>Visible, in-clip, and uncovered press or release: dispatch normally.</summary>
    DeliverNormal = 2,
}

/// <summary>
/// Per-view mouse input and hover-rollout gate matching Scaleform's single-stage visibility rule
/// (<c>DisplayObjContainer::GetTopMostMouseEntity</c>, <c>sfr_gfx_06d.cpp:298-308</c>; <c>MovieImpl::ProcessInput</c>,
/// <c>sfr_gfx_01i.cpp:3126-3141</c>).
/// In the client, every UI movie sits inside <c>main.gfx</c> under a <c>CommonDepth</c> layer sprite; hiding a layer
/// (<c>CUIService::FUN_141adb4c0(0)</c>, <c>uiservice.cpp:1808</c>; <c>GFxManager::SetMoviesLayerVisible</c>,
/// <c>gfxmanager.cpp:402-415</c>) sets <c>visible = false</c> on that container so <c>GetTopMostMouseEntity</c> returns
/// <c>TopMost_FoundNothing</c> for every mouse move, button press, button release, wheel event, and frame mouse retest.
/// Because each movie here has its own Flash stage and Godot view, this zero-allocation value type tracks which mouse
/// buttons were pressed while the view was visible and uncovered, suppresses all input and hover on hidden/occluded
/// views (only releasing buttons that were pressed before hiding/clipping/occlusion, with <c>covered = true</c>), and
/// triggers an immediate covered rollout when a view becomes hidden or input-suppressed.
/// </summary>
public struct ViewMouseGate
{
    byte pressedButtons;
    bool coveredRetested;

    /// <summary>Whether the view last dispatched a covered/hidden hover rollout (replaces a separate retestCovered flag).</summary>
    public bool CoveredRetested
    {
        readonly get => coveredRetested;
        set => coveredRetested = value;
    }

    /// <summary>Bitmask of currently held mouse button indices pressed while this view was visible and uncovered.</summary>
    public readonly byte PressedButtons => pressedButtons;

    /// <summary>Decides how to route a mouse motion event.</summary>
    public MouseMotionAction OnMotion(bool shown, bool inClip, bool occluded)
    {
        if (!shown) return MouseMotionAction.Ignore;
        if (!inClip || occluded)
        {
            coveredRetested = true;
            return MouseMotionAction.MoveCovered;
        }
        coveredRetested = false;
        return MouseMotionAction.MoveNormal;
    }

    /// <summary>Decides how to route a mouse wheel event (true = visible, in clip, and not occluded).</summary>
    public readonly bool AllowsWheel(bool shown, bool inClip, bool occluded) => shown && inClip && !occluded;

    /// <summary>
    /// Decides how to route a mouse button press or release for <paramref name="buttonIdx"/> (0=Left, 1=Right, 2=Middle).
    /// Releases for a button that was never pressed while this view was active are ignored when hidden/out-of-clip/occluded,
    /// preventing hidden HUD views (e.g. quick slots, buffs, exp bar, minimap, menu bar during NPC talk or cutscenes) from
    /// receiving <c>MouseMove(covered: false)</c> and flashing hover tooltips.
    /// </summary>
    public MouseButtonAction OnButton(int buttonIdx, bool pressed, bool shown, bool inClip, bool occluded)
    {
        if ((uint)buttonIdx > 2u) return MouseButtonAction.Ignore;
        byte bit = (byte)(1 << buttonIdx);
        bool covered = !shown || !inClip || occluded;
        if (pressed)
        {
            if (covered) return MouseButtonAction.Ignore;
            pressedButtons |= bit;
            coveredRetested = false;
            return MouseButtonAction.DeliverNormal;
        }
        bool wasPressed = (pressedButtons & bit) != 0;
        pressedButtons &= (byte)~bit;
        if (covered)
        {
            if (!wasPressed) return MouseButtonAction.Ignore;
            coveredRetested = true;
            return MouseButtonAction.DeliverCoveredRelease;
        }
        coveredRetested = false;
        return MouseButtonAction.DeliverNormal;
    }

    /// <summary>Clears the held-button bit when a release was consumed outside _UnhandledInput (e.g. drag or text capture in _Input).</summary>
    public void ClearButton(int buttonIdx)
    {
        if ((uint)buttonIdx <= 2u) pressedButtons &= (byte)~(1 << buttonIdx);
    }

    /// <summary>Returns the currently held button bitmask and clears all held bits (optionally marking covered).</summary>
    public byte ClearHeldButtons(bool markCovered = false)
    {
        byte held = pressedButtons;
        pressedButtons = 0;
        if (markCovered) coveredRetested = true;
        return held;
    }

    /// <summary>Resets all gate state when leaving the scene tree.</summary>
    public void Reset()
    {
        pressedButtons = 0;
        coveredRetested = false;
    }

    /// <summary>Records that another view above this one sent a covered move here.</summary>
    public void MarkCovered() => coveredRetested = true;

    /// <summary>
    /// Checks whether a hidden, blocked, or scene-suppressed view must run an immediate covered hover rollout
    /// (<c>Player.MouseRetest(covered: true)</c>). Returns true once per hide/suppress transition when the player's
    /// mouse is activated and not dragging, so open tooltips close immediately without per-frame retests while hidden.
    /// </summary>
    public bool TryBeginSuppressedRollOut(bool mouseActivated, bool dragging, bool force = false)
    {
        if (!mouseActivated || dragging) return false;
        if (!force && coveredRetested) return false;
        coveredRetested = true;
        return true;
    }
}
