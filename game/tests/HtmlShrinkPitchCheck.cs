using System;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/html_shrink_pitch.tscn) of a shrunk html field's lines: it opens the item lock confirm box
/// (type 0x21, uimessagebox's MessageBoxItemLockConfirm, whose configUI sets TEXTAUTOSZ_SHRINK and VALIGN_CENTER on
/// m_lockConfirm) with the movie's own text, and reads the lines m_lockConfirm draws. Every line of the text must be drawn,
/// the last drawn line's bottom (its client line box: baseline less ascent, plus height) must be at most the field's bottom, and each centred line's centre must be within 2 units of
/// the field's centre (DocView::Format re-centres the lines in the view after the shrink, NeedRecenterLines). Measured in
/// the field's own units. Args after --: --size WxH, --shot FILE (a shot of the open box). Quits with 0 when all of that
/// holds, else 1.
/// </summary>
public partial class HtmlShrinkPitchCheck : Node
{
    Vector2I? size;
    string shot;
    int frames;
    MessageBoxData box;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--size" && args[i + 1].Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
            if (args[i] == "--shot") shot = args[i + 1];
        }
        Engine.MaxFps = 60;
        if (size is { } s) ScreenMode.ApplyRequest(new WindowRequest(false, true, s.X, s.Y));
        if (MessageBoxLayer.Ensure(this) == null) { Finish(false, "no client data (MS2_DATA)"); return; }
    }

    public override void _Process(double delta)
    {
        frames++;
        if (frames == 5)
        {
            box = MessageBoxQueue.Create(0x21, "", null, "itemlock_confirm");
            MessageBoxQueue.Show(box);
        }
        if (frames < 40) return;
        SetProcess(false);
        Measure();
    }

    static FieldText Find(Node n, string name)
    {
        if (n is FieldText ft && ft.Field?.name == name && ft.IsVisibleInTree()) return ft;
        foreach (var c in n.GetChildren())
            if (Find(c, name) is { } f) return f;
        return null;
    }

    void Measure()
    {
        var ft = Find(GetTree().Root, "m_lockConfirm");
        if (ft?.Node is not { } node || node.Label is not { } label) { Finish(false, "no m_lockConfirm field drawn"); return; }
        var tf = ft.Field;
        var all = node.Layout();
        var shown = node.ShownLines();
        var toField = ft.GetGlobalTransform().AffineInverse() * label.GetGlobalTransform();
        double bottom = tf.Box.Y + tf.Box.H, centre = tf.Box.X + tf.Box.W / 2;
        double lastBottom = double.NaN, worstDx = 0;
        string lines = "";
        foreach (var l in shown)
        {
            var (t, b) = node.ClientLineBox(l);
            var top = toField * new Vector2(l.LabelX + l.Dx, t);
            var low = toField * new Vector2(l.LabelX + l.Dx + l.Width.Width, b);
            lastBottom = low.Y;
            double mid = (top.X + low.X) / 2;
            if (label.HorizontalAlignment == HorizontalAlignment.Center && !string.IsNullOrWhiteSpace(l.Text))
                worstDx = Math.Max(worstDx, Math.Abs(mid - centre));
            lines += $"\n  '{l.Text?.Trim()}' top={top.Y:0.0} bottom={low.Y:0.0} x={top.X:0.0}..{low.X:0.0} mid={mid:0.0}";
        }
        GD.Print($"html shrink pitch: {ft.DebugScaleInfo()} nodeScale={node.Scale.X:0.###} box=({tf.Box.X:0.#},{tf.Box.Y:0.#} {tf.Box.W:0.#}x{tf.Box.H:0.#}) " +
            $"lines {shown.Count}/{all.Count} max={label.MaxLinesVisible} lastBottom={lastBottom:0.0} fieldBottom={bottom:0.0} centre={centre:0.0} worstDx={worstDx:0.0}{lines}");
        if (shot != null)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(shot));
            GetViewport().GetTexture().GetImage().SavePng(shot);
        }
        if (all.Count < 3) Finish(false, $"the text has {all.Count} lines, the lock confirm text has 3");
        else if (shown.Count < all.Count) Finish(false, $"only {shown.Count} of {all.Count} lines drawn");
        else if (!(lastBottom <= bottom)) Finish(false, $"the last line ends at {lastBottom:0.0}, below the field's bottom {bottom:0.0}");
        else if (worstDx > 2) Finish(false, $"a centred line is {worstDx:0.0} off the field's centre");
        else Finish(true, $"{shown.Count} lines, last bottom {lastBottom:0.0} <= {bottom:0.0}, centres within {worstDx:0.0}");
    }

    void Finish(bool ok, string what)
    {
        GD.Print("html shrink pitch: " + (ok ? "OK " : "FAIL ") + what);
        GetTree().Quit(ok ? 0 : 1);
    }
}
