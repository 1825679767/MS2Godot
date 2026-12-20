using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// The saved place of a small native HUD badge (the dungeon revive counter), moved the way a dialog's drag bar moves a
/// window (<see cref="UiController"/> StartDrag / StopDrag, uidialog.cpp:787-794): the same <see cref="WindowDragPolicy"/>
/// clamp and edge snap while dragged, the same <c>&lt;TypeName&gt;.xml</c> transform (x, y, rateX, rateY, as
/// <see cref="UiController.SaveTransform"/> writes it, uidialog.cpp:261) when the drag ends, and the same rate kept on a
/// window resize (<see cref="UiController.Resize"/>, uidialog.cpp:734). Positions and sizes are in stage units (pixels over
/// the UI scale). The badge is our addition (the client has no such badge), so there is no client file to follow.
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

    /// <summary>A window resize: the position keeps its ratio to the stage, from the old stage size to the new one, then is
    /// clamped (<see cref="UiController.Resize"/>). An unknown old size only clamps.</summary>
    public static (float X, float Y) Resize(float x, float y, float w, float h, double oldW, double oldH, double newW, double newH)
    {
        if (oldW > 0 && oldH > 0)
        {
            x = (float)newW * (x / (float)oldW);
            y = (float)newH * (y / (float)oldH);
        }
        return Clamp(x, y, w, h, newW, newH);
    }

    /// <summary>Writes <c>&lt;typeName&gt;.xml</c> from scratch with the transform: x and y, and with a known stage the
    /// rates rateX / rateY (position over the stage size).</summary>
    public static void Save(ICharacterFolder folder, string typeName, float x, float y, double stageW, double stageH)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return;
        var s = new DialogSettings(typeName);
        s.Set(Transform, "x", x);
        s.Set(Transform, "y", y);
        if (stageW > 0 && stageH > 0)
        {
            s.Set(Transform, "rateX", x / (float)stageW);
            s.Set(Transform, "rateY", y / (float)stageH);
        }
        folder.Write(typeName + ".xml", s.ToString());
    }

    /// <summary>The saved place on a stage of <paramref name="stageW"/> x <paramref name="stageH"/>, clamped inside it; null
    /// when nothing was saved. Saved rates (both 0..1) win over the saved x and y, so a place saved on another window size
    /// keeps its ratio, as <see cref="UiController.LoadTransform"/> reads them.</summary>
    public static (float X, float Y)? Load(ICharacterFolder folder, string typeName, float w, float h, double stageW, double stageH)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return null;
        var s = DialogSettings.Parse(typeName, folder.Read(typeName + ".xml"));
        var t = s?.Root.Element(Transform);
        if (t?.Attribute("x") == null || t.Attribute("y") == null) return null;
        float x = 0f, y = 0f, rateX = -1f, rateY = -1f;
        s.Get(Transform, "x", ref x);
        s.Get(Transform, "y", ref y);
        s.Get(Transform, "rateX", ref rateX);
        s.Get(Transform, "rateY", ref rateY);
        if (stageW > 0 && stageH > 0 && rateX is >= 0f and <= 1f && rateY is >= 0f and <= 1f)
        {
            x = rateX * (float)stageW;
            y = rateY * (float)stageH;
        }
        if (!float.IsFinite(x) || !float.IsFinite(y)) return null;
        return Clamp(x, y, w, h, stageW, stageH);
    }
}
