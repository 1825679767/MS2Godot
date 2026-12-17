using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the system cursor's shapes after the screen scale changes (res://tests/mouse_cursor_rescale.tscn; needs a
/// display, the shapes are drawn by the renderer). With the system cursor option on, the shapes are drawn again at the
/// cursor movie's new screen scale: the UI scale changed with no scene resizing the movies (the cursor layer restores its
/// own movie), then, with a scene resizing them as the HUD does (<see cref="MovieDialog.SceneResizer"/>), the UI scale
/// changed and the window resized, each followed by the HUD's restore of the root's layers
/// (<see cref="HudScene.AddRootLayers"/>). Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MouseCursorRescaleCheck : Node
{
    int step, wait, failures, checks, polls;
    int baseExtra;
    float before;
    Vector2I baseSize;
    ulong startMs;
    MouseCursorLayer layer;
    Node hud;

    public override void _Ready()
    {
        startMs = Time.GetTicksMsec();
        baseExtra = UiScale.ExtraScalePercent;
        baseSize = GetWindow().Size;
        Settings.SystemCursor = true;
        layer = MouseCursorLayer.Ensure(this);
    }

    void Expect(bool ok, string what)
    {
        checks++;
        GD.Print($"mouse cursor rescale: {what} -> {(ok ? "ok" : "FAIL")}");
        if (!ok) failures++;
    }

    /// <summary>The HUD's restore after its resize or UI scale change: the root's layers with its own movies.</summary>
    void HudRestore()
    {
        var movies = new List<MovieDialog>();
        HudScene.AddRootLayers(movies);
        Expect(movies.Contains(layer.Movie), $"the HUD restores the cursor movie with the root's layers ({movies.Count} movies)");
        MovieDialog.Restore(movies, ScreenMode.PixelSize(GetWindow()));
    }

    /// <summary>The shapes are drawn (not drawing any more) at a scale other than <see cref="before"/>; gives up after about
    /// two seconds of polls, which a redraw that never starts runs into.</summary>
    bool Redrawn() => !layer.Drawing && layer.Shapes != null && !Mathf.IsEqualApprox(layer.ShapesScale, before);

    bool Settled(out bool timedOut)
    {
        timedOut = ++polls > 30;
        if (!Redrawn() && !timedOut) return false;
        polls = 0;
        return true;
    }

    void ExpectRedrawn(string what) =>
        Expect(Redrawn() && Mathf.IsEqualApprox(layer.ShapesScale, layer.ShownScale),
            $"{what}: the shapes drawn again at the shown scale (drawn at {layer.ShapesScale}, before {before}, shown {layer.ShownScale})");

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 180_000) { failures++; GD.Print("mouse cursor rescale: FAIL timed out at step " + step); Finish(); return; }
        if (++wait < 4) return;
        wait = 0;
        switch (step)
        {
            case 0:
                if (MouseCursorLayer.Cursor == null) return;
                layer.ApplySystemCursor();
                step = 1; return;
            case 1:
                if (layer.Drawing || layer.Shapes == null) return;
                Expect(Mathf.IsEqualApprox(layer.ShapesScale, layer.ShownScale), $"drawn at the shown scale ({layer.ShapesScale}, shown {layer.ShownScale})");
                before = layer.ShapesScale;
                UiScale.SetExtraScale(baseExtra >= 150 ? baseExtra - 50 : baseExtra + 50);
                step = 2; return;
            case 2:
                if (!Settled(out _)) return;
                ExpectRedrawn("no scene resizing the movies, UI scale changed");
                hud = new Node { Name = "HudStandIn" };
                AddChild(hud);
                MovieDialog.SceneResizer = hud;
                before = layer.ShapesScale;
                UiScale.SetExtraScale(baseExtra);
                HudRestore();
                step = 3; return;
            case 3:
                if (!Settled(out _)) return;
                ExpectRedrawn("the HUD resizing the movies, UI scale changed");
                before = layer.ShapesScale;
                GetWindow().Size = new Vector2I(baseSize.X * 3 / 2, baseSize.Y * 3 / 2);
                step = 4; return;
            case 4:
                Expect(GetWindow().Size != baseSize, $"the window resized ({baseSize} -> {GetWindow().Size})");
                HudRestore();
                step = 5; return;
            case 5:
                if (!Settled(out _)) return;
                ExpectRedrawn("the HUD resizing the movies, window resized");
                GetWindow().Size = baseSize;
                MovieDialog.SceneResizer = null;
                hud.QueueFree();
                Finish(); return;
        }
    }

    void Finish()
    {
        UiScale.SetExtraScale(baseExtra);
        Settings.SystemCursor = false;
        GD.Print($"mouse cursor rescale: {checks} steps checked, {failures} failed");
        GetTree().Quit(failures == 0 && checks >= 7 ? 0 : 1);
    }
}
