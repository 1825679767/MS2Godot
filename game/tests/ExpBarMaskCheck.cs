using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/exp_bar_mask.tscn, needs a display and game data): the exp bar of a level 1 character that holds
/// far more exp than its level needs (a level set back by hand keeps the exp counter: 252,508,058 against level 1's 100).
/// UIExpBar::UpdateExp (uiexpbar.cpp:115) sends exp x 100 / next as the percent unclamped, and the movie's StatusBar.setValue
/// sets m_mask.width = m_fullwidth x percent / 100 (at least 1, no upper bound), billions of pixels at 1280 wide. Scaleform draws
/// a mask into the stencil with float vertices; Godot keeps a clip group's rectangle as Rect2i, and a width past 2^31 printed
/// "Rect2i size is negative" every frame (the login load into the field). Quits with 0 when the movie's mask is as wide as the
/// client makes it and no Rect2i error was logged over 60 frames, else 1.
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
    readonly ulong startMs = Time.GetTicksMsec();

    static int Rect2iErrors()
    {
        int n = 0;
        foreach (var l in DebugLogTail.Lines()) if (l.Contains("Rect2i size is negative")) n++;
        return n;
    }

    void Finish(bool ok, string what)
    {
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
