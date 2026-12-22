using System;
using System.Collections.Generic;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of where the tooltip layer's movie (CommonTooltip) puts an item tooltip (res://tests/tooltip_placement.tscn,
/// needs the game data; a display for the shots). An owner near the top with the tooltip aligned above it (align 7): the
/// tooltip covers no part of the owner. Then the tallest of a set of item tooltips under an owner at the top: its bottom on
/// the stage (or its top at 0 when it is taller than the stage). The owner is drawn as a red box under the tooltip.
/// Args after "--": --out DIR saves above_owner.png and tall.png. Quits with 0 when both hold, else 1.
/// </summary>
public partial class TooltipPlacementCheck : Node
{
    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"tooltip placement: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run()
    {
        string outDir = null;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--out") outDir = args[i + 1];
        if (outDir != null) DirAccess.MakeDirRecursiveAbsolute(outDir);
        var fails = new List<string>();
        var layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("tooltip placement: no data"); GetTree().Quit(1); return; }
        var model = new UiModel(GameTables.Shared(PackSet.Shared(Settings.DataDir), "en")) { HasLocalPlayer = true };
        Dictionary<string, object> Item(int id, int align)
        {
            var t = new Ms2.Ui.Items.ItemTooltip(model, 0);
            return t.FillById(id, 4) ? new Dictionary<string, object>(t.Data) { ["tooltipAlign"] = align } : null;
        }
        static Dictionary<string, object> Rect(double x, double y, double w, double h) => new() { ["x"] = x, ["y"] = y, ["width"] = w, ["height"] = h };
        int nextId = 7000;
        for (int i = 0; i < 600; i++)
        {
            await Frames(1);
            int probe = ++nextId;
            UiHost.Tooltips?.Call("createTooltip", new object[] { probe, Item(11300451, 5), Rect(10, 300, 10, 10) });
            bool up = layer.Controller.Open.Count > 0;
            UiHost.Tooltips?.Call("destroyTooltip", new object[] { probe });
            if (up) break;
        }
        await Frames(4);
        var p = layer.Movie.Player;
        var view = layer.Movie.View;
        GD.Print($"tooltip placement: window {GetViewport().GetVisibleRect().Size}, stage {p.StageW}x{p.StageH}");

        var marks = new CanvasLayer { Layer = 13 };
        AddChild(marks);
        var mark = new ColorRect { Color = new Color(1, 0.1f, 0.1f, 0.85f) };
        marks.AddChild(mark);
        void Mark(double x, double y, double w, double h)
        {
            var xf = view.GetGlobalTransformWithCanvas();
            var a = xf * new Vector2((float)x, (float)y);
            var b = xf * new Vector2((float)(x + w), (float)(y + h));
            mark.Position = a; mark.Size = b - a;
        }
        (double X, double Y, double W, double H) Bounds(int id)
        {
            if (layer.Items.Tips.Find(id) is { } own) return (own.X, own.Y, own.Layout.Width, own.Layout.Height);
            var t = layer.Controller.TooltipById(id);
            var h = layer.Controller.Host;
            return (Rt.ToNumber(h.Get(t, "x")), Rt.ToNumber(h.Get(t, "y")), Rt.ToNumber(h.Invoke(t, "getRealW")), Rt.ToNumber(h.Invoke(t, "getRealH")));
        }
        void Shot(string name)
        {
            if (outDir == null) return;
            using var img = GetViewport().GetTexture().GetImage();
            img.SavePng(System.IO.Path.Combine(outDir, name));
        }

        // above its owner, the owner near the top: the movie pushed it down to 60, over the owner
        var owner = (X: 600.0, Y: 70.0, W: 40.0, H: 30.0);
        int a1 = ++nextId;
        UiHost.Tooltips.Call("createTooltip", new object[] { a1, Item(11300451, 7), Rect(owner.X, owner.Y, owner.W, owner.H) });
        Mark(owner.X, owner.Y, owner.W, owner.H);
        await Frames(6);
        var b1 = Bounds(a1);
        bool covers = b1.X < owner.X + owner.W && b1.X + b1.W > owner.X && b1.Y < owner.Y + owner.H && b1.Y + b1.H > owner.Y;
        GD.Print($"tooltip placement: above-owner tooltip at {b1}, owner {owner}, covers {covers}");
        if (covers) fails.Add("the tooltip aligned above its owner covers the owner");
        Shot("above_owner.png");
        UiHost.Tooltips.Call("destroyTooltip", new object[] { a1 });
        await Frames(2);

        // the tallest item tooltip under an owner at the top
        var top = (X: 600.0, Y: 10.0, W: 40.0, H: 20.0);
        int best = 0; double bestH = 0;
        foreach (int id in new[] { 11300451, 11400397, 11500317, 11600392, 11700419, 15100002, 15300005, 11400016, 11200006 })
        {
            var d = Item(id, 5);
            if (d == null) continue;
            int t = ++nextId;
            UiHost.Tooltips.Call("createTooltip", new object[] { t, d, Rect(top.X, top.Y, top.W, top.H) });
            double h = Bounds(t).H;
            UiHost.Tooltips.Call("destroyTooltip", new object[] { t });
            if (h > bestH) { bestH = h; best = id; }
        }
        await Frames(2);
        int a2 = ++nextId;
        UiHost.Tooltips.Call("createTooltip", new object[] { a2, Item(best, 5), Rect(top.X, top.Y, top.W, top.H) });
        Mark(top.X, top.Y, top.W, top.H);
        await Frames(6);
        var b2 = Bounds(a2);
        bool onStage = b2.H > p.StageH ? b2.Y == 0 : b2.Y >= 0 && b2.Y + b2.H <= p.StageH + 0.5;
        GD.Print($"tooltip placement: tallest item {best} tooltip at {b2}, bottom {b2.Y + b2.H} of stage {p.StageH}, on the stage {onStage}");
        if (!onStage) fails.Add($"the tall tooltip ends at {b2.Y + b2.H}, past the stage's {p.StageH}");
        Shot("tall.png");

        foreach (var f in fails) GD.Print("tooltip placement: FAIL " + f);
        GD.Print($"tooltip placement: {(fails.Count == 0 ? "ok" : fails.Count + " failed")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
