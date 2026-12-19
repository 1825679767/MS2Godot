using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/guide_layer.tscn): the guide event movie (UIGuideEvent) draws over every dialog. The client
/// loads it into CommonDepth layer 0x23 = GuideEvent (uiguideeventarrow.cpp:102), over the dialog layers (25, 26, 29) and the
/// modal message box (34), under the system text (36), the tooltip (37) and the mouse cursor (39). Opens the HUD
/// (res://ui/hud.tscn) and checks that
/// <list type="bullet">
/// <item>the guide movie's canvas layer is above every other HUD canvas layer that holds a dialog (the HUD's, the dialogs'
/// popup and system menu layers, the message box, the massive event);</item>
/// <item>the system lines' layer (36), the tooltip and the cursor are above the guide;</item>
/// <item>hiding CommonDepth.GuideEvent hides the guide movie and showing it draws it again.</item>
/// <item>the client's other 0x23 movies (the chapter book page, the random coupon pick, the change job window) open in the
/// guide's layer after the guide movie, so the guide's tip and arrows draw under them.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class GuideLayerCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GuideLayerDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class GuideLayerDriver : Node
{
    int wait;
    readonly ulong startMs = Time.GetTicksMsec();

    static void Collect(Node n, List<CanvasLayer> into)
    {
        if (n is CanvasLayer c) into.Add(c);
        for (int i = 0, count = n.GetChildCount(); i < count; i++) Collect(n.GetChild(i), into);
    }

    static CanvasLayer LayerOf(Node n)
    {
        for (var p = n; p != null; p = p.GetParent()) if (p is CanvasLayer c) return c;
        return null;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Finish(new List<string> { "timed out" }); return; }
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
        if (++wait < 40) return;
        var failures = new List<string>();
        var guide = typeof(HudScene).GetField("guideEvent", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(hud) as Node;
        var gl = guide == null ? null : LayerOf(guide);
        if (gl == null) { Finish(new List<string> { "the guide movie is in no canvas layer" }); return; }
        var layers = new List<CanvasLayer>();
        Collect(GetTree().Root, layers);
        var tooltip = TooltipLayer.Instance;
        var cursor = MouseCursorLayer.Instance;
        foreach (var l in layers)
        {
            if (l == gl || l == tooltip || l == cursor || l.Layer >= 100) continue;     // 100: the loading shot and the cursor
            if (l.Name == "SystemTextLayer" || l.Name == "TopLayerNotifyLayer")   // SystemText 36 and TopLayerNotify 38, over the guide (35)
            {
                if (l.Layer <= gl.Layer) failures.Add($"the {l.Name} layer ({l.Layer}) is not over the guide's ({gl.Layer})");
                continue;
            }
            if (l.Layer >= gl.Layer && l.GetChildCount() > 0)
                failures.Add($"canvas layer {l.Name} ({l.Layer}) holds movies and is not under the guide's ({gl.Layer})");
        }
        if (tooltip == null || tooltip.Layer <= gl.Layer) failures.Add($"the tooltip layer ({tooltip?.Layer}) is not over the guide's ({gl.Layer})");
        if (cursor == null || cursor.Layer <= gl.Layer) failures.Add($"the cursor layer ({cursor?.Layer}) is not over the guide's ({gl.Layer})");
        MovieLayerHost.Layers.SetVisible(Ms2.Ui.CommonDepth.GuideEvent, false);
        if (gl.Visible) failures.Add("the guide layer draws with CommonDepth.GuideEvent hidden");
        MovieLayerHost.Layers.SetVisible(Ms2.Ui.CommonDepth.GuideEvent, true);
        if (!gl.Visible) failures.Add("the guide layer stays hidden with CommonDepth.GuideEvent shown");
        // the client's other CommonDepth 0x23 movies: UIChapterBook (m_2c = 0x23, uichapterbook.cpp:56), UIRandomCoupon
        // (uirandomcoupon.cpp:81) and UIChangeJobDialog (unit_140bd7e10_uichangejobdialog.cpp:64), loaded at its m_2c by
        // UIHeadUpDisplay::vfunc_2 (UIChapterBook and UIRandomCoupon, uiheadupdisplay.cpp:59) or UIDialog (UIChangeJobDialog,
        // uidialog.cpp:574/580) after the guide event (loaded at init): in the guide's layer, after it,
        // so the guide's tip and arrows draw under them
        OverGuide(hud, guide, "ShowChapterBook", new object[] { 1, true }, "chapterBookMovie", "the chapter book page", failures);
        OverGuide(hud, guide, "OpenRandomCoupon", new object[] { 1, 0, 1, "coupon", System.Type.Missing }, "randomCouponMovie", "the random coupon pick", failures);
        OverGuide(hud, guide, "ToggleChangeJob", System.Array.Empty<object>(), "changeJobMovie", "the change job window", failures);
        Finish(failures, gl.Layer);
    }

    /// <summary>Opens a movie through the HUD's <paramref name="open"/> and checks it is in the guide movie's canvas layer,
    /// after the guide.</summary>
    static void OverGuide(HudScene hud, Node guide, string open, object[] args, string field, string what, List<string> failures)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        // an overload the test does not call (ShowChapterBook also takes the page controller) is told apart by its argument count
        var method = System.Array.Find(typeof(HudScene).GetMethods(any), m => m.Name == open && m.GetParameters().Length == args.Length);
        if (method == null) { failures.Add($"no HudScene.{open}"); return; }
        // a data case, not a layer fault: the GMS2 pack has no uirandomcoupon. Only that one movie is skipped, before the open; a
        // movie missing anywhere else throws from the open and fails the check
        if (open == "OpenRandomCoupon" && typeof(HudScene).GetField("assets", any)?.GetValue(hud) is Ms2Godot.Ui.UiAssets ui && ui.FullMovie("uirandomcoupon") == null)
        {
            GD.Print($"guide layer: {what} skipped, movie uirandomcoupon is not in this data");
            return;
        }
        try { method.Invoke(hud, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { failures.Add($"{open} threw {e.InnerException.GetType().Name}: {e.InnerException.Message}"); return; }
        if (typeof(HudScene).GetField(field, any)?.GetValue(hud) is not Node movie) { failures.Add($"{open} opened no {what}"); return; }
        var layer = LayerOf(movie);
        if (layer != LayerOf(guide) || movie.GetParent() != guide.GetParent() || movie.GetIndex() <= guide.GetIndex())
            failures.Add($"{what} is in canvas layer {layer?.Name} ({layer?.Layer}), not after the guide movie in its layer");
    }

    void Finish(List<string> failures, int layer = -1)
    {
        SetProcess(false);
        GD.Print($"guide layer: {(failures.Count == 0 ? "ok" : "FAIL: " + string.Join("; ", failures))} (guide canvas layer {layer})");
        GetTree().Quit(failures.Count == 0 ? 0 : 1);
    }
}
