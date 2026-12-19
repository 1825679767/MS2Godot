using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>Axis-aligned dialog bounds in stage units, used for drag clamping and sibling edge snapping.</summary>
public readonly record struct DialogRect(float X, float Y, float Width, float Height);

/// <summary>
/// On-screen drag clamping and optional magnetic edge snapping for draggable UI windows (UIDialog / Window.onStartDrag).
/// Keeps the top title bar and close button within the visible stage across drag, load, and resize so left-edge drags
/// never reset to center on reopen and right/bottom drags never strand windows off-screen.
/// </summary>
public static class WindowDragPolicy
{
    /// <summary>Fallback title-bar height in stage units when a dialog does not expose a measurable drag bar.</summary>
    public const float DefaultTitleBarHeight = 48f;

    /// <summary>Minimum title-bar height in stage units kept on screen at the bottom edge.</summary>
    public const float MinTitleBarHeight = 40f;

    /// <summary>Maximum title-bar height cap in stage units so tall panels can still move low on small stages.</summary>
    public const float MaxTitleBarHeight = 96f;

    /// <summary>Default magnetic edge snap distance in stage units (bypassed while holding Alt).</summary>
    public const float DefaultSnapThreshold = 12f;

    /// <summary>
    /// Computes the safe top-left bounds <c>[MinX..MaxX] x [MinY..MaxY]</c> in stage units for a window of size
    /// <paramref name="windowW"/> x <paramref name="windowH"/> with title bar height <paramref name="titleBarH"/>.
    /// When the window fits horizontally (<c>windowW &lt;= stageW</c>), keeps both the left edge and the right edge
    /// (close button) inside <c>[0, stageW]</c>. When a window is wider than the stage, allows sliding left just far
    /// enough to reach the close button while keeping a draggable band on screen. Always keeps the top title bar
    /// inside <c>[0, stageH]</c>, and at the bottom the upper half of the window (retail's drag rectangle, Window.as m_dragRect).
    /// </summary>
    public static (float MinX, float MinY, float MaxX, float MaxY) ClampBounds(
        double stageW, double stageH, float windowW, float windowH, float titleBarH)
    {
        float sw = stageW > 0 ? (float)stageW : 0f;
        float sh = stageH > 0 ? (float)stageH : 0f;
        float keepW = windowW > 0f ? windowW : 0f;
        // retail's scaleform.ms2.controls.dialog.Window drag rectangle ends at stageHeight - getWindowHeight() * 0.5: at least the upper half of
        // the window stays on screen at the bottom (never less than the title bar, for a short window the bar is the larger part)
        float keepH = MathF.Max(EffectiveTitleBarHeight(windowH, titleBarH), windowH > 0f ? windowH * 0.5f : 0f);
        float minX, maxX;
        if (keepW <= sw)
        {
            minX = 0f;
            maxX = sw - keepW;
        }
        else
        {
            minX = sw - keepW;
            float minVisibleW = MathF.Min(sw * 0.5f, 200f);
            maxX = MathF.Max(0f, sw - minVisibleW);
        }
        float maxY = MathF.Max(0f, sh - keepH);
        return (minX, 0f, maxX, maxY);
    }

    /// <summary>Clamps a window position into <see cref="ClampBounds"/>.</summary>
    public static (float X, float Y) ClampPosition(
        float x, float y, double stageW, double stageH, float windowW, float windowH, float titleBarH)
    {
        if (stageW <= 0 || stageH <= 0) return (x, y);
        var (minX, minY, maxX, maxY) = ClampBounds(stageW, stageH, windowW, windowH, titleBarH);
        return (Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
    }

    /// <summary>True when <paramref name="x"/>, <paramref name="y"/> lies within <see cref="ClampBounds"/> (within <paramref name="epsilon"/>).</summary>
    public static bool IsWithinBounds(
        float x, float y, double stageW, double stageH, float windowW, float windowH, float titleBarH, float epsilon = 0.5f)
    {
        if (stageW <= 0 || stageH <= 0) return false;
        var (minX, minY, maxX, maxY) = ClampBounds(stageW, stageH, windowW, windowH, titleBarH);
        return x >= minX - epsilon && x <= maxX + epsilon && y >= minY - epsilon && y <= maxY + epsilon;
    }

    /// <summary>
    /// Magnetically snaps <paramref name="x"/>, <paramref name="y"/> within <paramref name="threshold"/> stage units
    /// to stage edges, an optional bottom HUD margin, and open sibling dialog edges, then clamps to
    /// <see cref="ClampBounds"/> so snapping never pushes the title bar or close button off-screen.
    /// </summary>
    public static (float X, float Y) SnapAndClamp(
        float x, float y, float windowW, float windowH, float titleBarH,
        double stageW, double stageH, float bottomHudMargin,
        ReadOnlySpan<DialogRect> siblings, float threshold = DefaultSnapThreshold)
    {
        if (stageW <= 0 || stageH <= 0) return (x, y);
        float sw = (float)stageW;
        float sh = (float)stageH;
        float w = MathF.Max(0f, windowW);
        float h = MathF.Max(0f, windowH);

        if (threshold > 0f)
        {
            float bestX = x, bestDx = threshold + 1e-4f;
            TrySnap(x, 0f, ref bestX, ref bestDx);
            if (w > 0f) TrySnap(x, sw - w, ref bestX, ref bestDx);

            float bestY = y, bestDy = threshold + 1e-4f;
            TrySnap(y, 0f, ref bestY, ref bestDy);
            if (h > 0f)
            {
                TrySnap(y, sh - h, ref bestY, ref bestDy);
                if (bottomHudMargin > 0f)
                    TrySnap(y, sh - bottomHudMargin - h, ref bestY, ref bestDy);
            }

            for (int i = 0; i < siblings.Length; i++)
            {
                var s = siblings[i];
                if (s.Width <= 0f || s.Height <= 0f) continue;

                // Vertically adjacent or overlapping: snap horizontal docking (left/right edges) and horizontal alignment.
                if (y <= s.Y + s.Height + threshold && y + h >= s.Y - threshold)
                {
                    if (w > 0f) TrySnap(x, s.X - w, ref bestX, ref bestDx);
                    TrySnap(x, s.X + s.Width, ref bestX, ref bestDx);
                }
                TrySnap(x, s.X, ref bestX, ref bestDx);
                if (w > 0f) TrySnap(x, s.X + s.Width - w, ref bestX, ref bestDx);

                // Horizontally adjacent or overlapping: snap vertical docking (top/bottom edges) and vertical alignment.
                if (x <= s.X + s.Width + threshold && x + w >= s.X - threshold)
                {
                    if (h > 0f) TrySnap(y, s.Y - h, ref bestY, ref bestDy);
                    TrySnap(y, s.Y + s.Height, ref bestY, ref bestDy);
                }
                TrySnap(y, s.Y, ref bestY, ref bestDy);
                if (h > 0f) TrySnap(y, s.Y + s.Height - h, ref bestY, ref bestDy);
            }

            x = bestX;
            y = bestY;
        }

        return ClampPosition(x, y, stageW, stageH, windowW, windowH, titleBarH);
    }

    /// <inheritdoc cref="SnapAndClamp(float, float, float, float, float, double, double, float, ReadOnlySpan{DialogRect}, float)"/>
    public static (float X, float Y) SnapAndClamp(
        float x, float y, float windowW, float windowH, float titleBarH,
        double stageW, double stageH, float bottomHudMargin,
        List<DialogRect> siblings, float threshold = DefaultSnapThreshold) =>
        SnapAndClamp(x, y, windowW, windowH, titleBarH, stageW, stageH, bottomHudMargin,
            siblings != null ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(siblings) : ReadOnlySpan<DialogRect>.Empty,
            threshold);

    static float EffectiveTitleBarHeight(float windowH, float titleBarH)
    {
        float h = titleBarH > 0f ? titleBarH : DefaultTitleBarHeight;
        h = Math.Clamp(h, MinTitleBarHeight, MaxTitleBarHeight);
        if (windowH > 0f && h > windowH) h = windowH;
        return h;
    }

    static void TrySnap(float current, float candidate, ref float best, ref float bestDist)
    {
        float d = MathF.Abs(current - candidate);
        if (d < bestDist)
        {
            bestDist = d;
            best = candidate;
        }
    }
}
