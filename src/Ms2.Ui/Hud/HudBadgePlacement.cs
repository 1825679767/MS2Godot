using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// The saved place of a small native HUD badge (the dungeon revive counter), moved the way a dialog's drag bar moves a
/// window (<see cref="UiController"/> StartDrag / StopDrag, uidialog.cpp:787-794): the same <see cref="WindowDragPolicy"/>
/// clamp and edge snap while dragged, and the dialogs' own <see cref="DialogTransform"/> for the <c>&lt;TypeName&gt;.xml</c>
/// transform (x, y, rateX, rateY) written when the drag ends, read at the first show, and the rate kept on a window
/// resize. Positions and sizes are in stage units (pixels over the UI scale). The badge is our addition (the client has
/// no such badge), so there is no client file to follow.
/// </summary>
public static class HudBadgePlacement
{
    const string Transform = "transform";

    /// <summary>The badge kept wholly inside the stage: its whole height is the drag band, so
    /// <see cref="WindowDragPolicy.ClampBounds"/> keeps all of it on screen.</summary>
    public static (float X, float Y) Clamp(float x, float y, float w, float h, double stageW, double stageH) =>
        WindowDragPolicy.ClampPosition(x, y, stageW, stageH, w, h, h);

    /// <summary>A drag step: with window edge snap on (and Alt not held, as for dialogs) the stage edges and the bottom HUD
    /// margin snap it (<see cref="WindowDragPolicy.SnapAndClamp(float, float, float, float, float, double, double, float, ReadOnlySpan{DialogRect}, float)"/>,
    /// no sibling dialogs); else it is only clamped.</summary>
    public static (float X, float Y) Drag(UiModel model, bool altHeld, float x, float y, float w, float h, double stageW, double stageH)
    {
        if (model != null && !altHeld && model.IsWindowEdgeSnap)
            return WindowDragPolicy.SnapAndClamp(x, y, w, h, h, stageW, stageH, model.EffectiveBottomHudMargin(), ReadOnlySpan<DialogRect>.Empty);
        return Clamp(x, y, w, h, stageW, stageH);
    }

    /// <summary>A window resize: the position keeps its ratio to the stage, from the old stage size to the new one
    /// (<see cref="DialogTransform.Rescale"/>, as <see cref="UiController.Resize"/>), then is clamped. An unknown old size
    /// only clamps.</summary>
    public static (float X, float Y) Resize(float x, float y, float w, float h, double oldW, double oldH, double newW, double newH)
    {
        if (oldW > 0 && oldH > 0) (x, y) = DialogTransform.Rescale(x, y, oldW, oldH, newW, newH);
        return Clamp(x, y, w, h, newW, newH);
    }

    /// <summary>Writes <c>&lt;typeName&gt;.xml</c> from scratch with the transform (<see cref="DialogTransform.Write"/>, as
    /// <see cref="UiController.SaveTransform"/>): x and y, and with a known stage the rates rateX / rateY.</summary>
    public static void Save(ICharacterFolder folder, string typeName, float x, float y, double stageW, double stageH)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return;
        var s = new DialogSettings(typeName);
        DialogTransform.Write(s, x, y, stageW > 0 && stageH > 0, stageW, stageH);
        folder.Write(typeName + ".xml", s.ToString());
    }

    /// <summary>The saved place on a stage of <paramref name="stageW"/> x <paramref name="stageH"/>, clamped inside it, read
    /// as <see cref="UiController.LoadTransform"/> reads a dialog's (<see cref="DialogTransform.Read"/>: a saved rateX or
    /// rateY of 0 or more wins over x and y, so a place saved on another window size keeps its ratio). Null when nothing
    /// was saved, and when a rate is above 1: the client re-aligns such a dialog, the badge takes its default place.</summary>
    public static (float X, float Y)? Load(ICharacterFolder folder, string typeName, float w, float h, double stageW, double stageH)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return null;
        var s = DialogSettings.Parse(typeName, folder.Read(typeName + ".xml"));
        var t = s?.Root.Element(Transform);
        if (t?.Attribute("x") == null || t.Attribute("y") == null) return null;
        var (x, y, rateOver1) = DialogTransform.Read(s, stageW, stageH);
        if (rateOver1 || !float.IsFinite(x) || !float.IsFinite(y)) return null;
        return Clamp(x, y, w, h, stageW, stageH);
    }
}
