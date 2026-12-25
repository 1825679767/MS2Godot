using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/exp_bar_mask.tscn, needs a display and game data): the exp bar of a level 1 character that holds
/// far more exp than its level needs (a level set back by hand keeps the exp counter: 252,508,058 against level 1's 100).
/// UIExpBar::UpdateExp (uiexpbar.cpp:115) sends exp x 100 / next as the percent unclamped, and the movie's StatusBar.setValue
/// sets m_mask.width = m_fullwidth x percent / 100 (at least 1, no upper bound), billions of pixels at 1280 wide. Scaleform draws
/// a mask into the stencil with float vertices; Godot keeps a clip group's rectangle as Rect2i, and a width past 2^31 printed
/// "Rect2i size is negative" every frame (the login load into the field). Quits with 0 when the movie's mask is as wide as the
/// client makes it and no Rect2i error was logged over 60 frames, and the box route takes float noise but no real rotation
/// (<see cref="ExpBarMaskDriver"/>'s AxisRect cases), else 1.
/// </summary>
public partial class ExpBarMaskCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ExpBarMaskDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class ExpBarMaskDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Exp = 252_508_058;
    int stage, wait, before;
    bool asked, original;
    readonly ulong startMs = Time.GetTicksMsec();

    static int Rect2iErrors()
    {
        int n = 0;
        foreach (var l in DebugLogTail.Lines()) if (l.Contains("Rect2i size is negative")) n++;
        return n;
    }

    /// <summary>The box route's slack (MaskShape.AxisRect, 1/64 px) takes float noise only: a mask with a real rotation stays
    /// a polygon (the clip group), a rectangle off by noise is a box. Null when every case holds, else the first that fails.</summary>
    static string AxisRectCases()
    {
        static Vector2[] Turned(float w, float h, float rad)
        {
            var (s, c) = Mathf.SinCos(rad);
            Vector2 R(float x, float y) => new(x * c - y * s, x * s + y * c);
            return new[] { R(0, 0), R(w, 0), R(w, h), R(0, h) };
        }
        const float Slack = 1f / 64;
        if (MaskShape.AxisRect(new Vector2[] { new(0, 0), new(4.6e9f, 5.7e-7f), new(4.6e9f, 10), new(0, 10) }, Slack) is not { } wide
            || wide.Size.Y != 10) return "a rectangle 5.7e-7 px off is not a box";
        if (MaskShape.AxisRect(Turned(100, 20, 1e-5f), Slack) == null) return "a rectangle turned 1e-5 rad (0.001 px) is not a box";
        if (MaskShape.AxisRect(Turned(10, 10, Mathf.DegToRad(1)), Slack) != null) return "a 10 px square turned 1 degree is a box";
        if (MaskShape.AxisRect(Turned(100, 20, Mathf.DegToRad(0.1f)), Slack) != null) return "a 100 px rectangle turned 0.1 degree is a box";
        if (MaskShape.AxisRect(Turned(100, 20, Mathf.Pi / 4), Slack) != null) return "a rectangle turned 45 degrees is a box";
        if (MaskShape.AxisRect(new Vector2[] { new(0, 0), new(10, 0), new(10, 0.01f), new(10, 10) }, Slack) != null) return "a spur is a box";
        // the movies' vector fills take the same route: a fill 5.7e-7 px off its rectangle is one rectangle draw, not a polygon
        if (ShapeDraw.FillRect(new Vector2[] { new(0, 0), new(100, 5.7e-7f), new(100, 20), new(0, 20) }) is not { } fill
            || fill.Size != new Vector2(100, 20)) return "a fill 5.7e-7 px off its rectangle is not drawn as a rectangle";
        if (ShapeDraw.FillRect(Turned(100, 20, 1e-5f)) == null) return "a fill turned 1e-5 rad (0.001 px) is not drawn as a rectangle";
        if (ShapeDraw.FillRect(Turned(100, 20, Mathf.DegToRad(0.1f))) != null) return "a fill turned 0.1 degree is drawn as a rectangle";
        return null;
    }

    void Finish(bool ok, string what)
    {
        if (AxisRectCases() is { } bad) { ok = false; what += "; " + bad; }
        if (asked) Settings.OriginalInventory = original;
        GD.Print($"exp bar mask: {(ok ? "ok" : "FAIL")} {what}");
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Finish(false, $"timed out at stage {stage}"); return; }
        switch (stage)
        {
            case 0:
            {
                if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
                if (!asked)
                {
                    // the mask is the original bar's: the drawn one has none
                    (asked, original) = (true, Settings.OriginalInventory);
                    Settings.OriginalInventory = true;
                    typeof(HudScene).GetMethod("ShowNativeParts", Private)!.Invoke(hud, null);
                }
                var bar = (MovieDialog)typeof(HudScene).GetField("expBarMovie", Private)!.GetValue(hud);
                if (bar?.Host?.Controller is not Ms2.Ui.Hud.ExpBarController c || !bar.Loaded) return;
                if (++wait < 30) return;
                before = Rect2iErrors();
                c.Host.Model.Player.Level = 1;
                c.Host.Model.Player.Exp = Exp;
                c.UpdateExp(3);
                wait = 0; stage = 1;
                return;
            }
            case 1:
            {
                if (++wait < 60) return;
                var hud = (HudScene)GetTree().CurrentScene;
                var bar = (MovieDialog)typeof(HudScene).GetField("expBarMovie", Private)!.GetValue(hud);
                var h = bar.Host;
                var status = h.Get(h.Entity, "m_bar");
                double full = Rt.ToNumber(h.Get(status, "m_fullwidth")), mw = Rt.ToNumber(h.Get(h.Get(status, "m_mask"), "width"));
                int errors = Rect2iErrors() - before;
                string what = $"m_fullwidth {full:0}, m_mask width {mw:0}, Rect2i errors {errors}";
                Finish(mw > full * 1e6 && errors == 0, what);
                return;
            }
        }
    }
}
