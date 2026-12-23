using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/shrink_metrics.tscn, needs the game data for the text's fonts) of a shrunk script field's
/// vertical place when the label's text height is not the AS3 side's: html runs in their own font size (a single line with
/// a 22 px run is 31.9 tall as the label lays it out, 27.5 as AS3 textHeight measures it).
/// The client takes the text auto size's scale and the vertical alignment from one LineBuffer (DocView::Format,
/// sfr_render_03b.cpp:2481-2493, :2505-2551), so the text the label draws, its own height times the scale, sits centred in
/// the text rect (the field less its 2 px gutters). FieldText.ApplyTextScale hands the label's metrics
/// (TextNode.FlashMetrics) to AsTextField.FirstLineTop for that; the AS3 side's own height would put it off the centre.
/// Each case also states that the AS3 side's top is apart from the centred one, so the case still tells the two apart.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class ShrinkMetricsCheck : Node
{
    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"shrink metrics: {e}"); GetTree().Quit(1); }
    }

    /// <summary>
    /// An unwrapped field whose text holds a line break is as wide as its widest line (ParaWidth, sfr_render_03b.cpp:1741):
    /// two lines that each fit the field are not shrunk, though their widths together are wider than it. The field of the
    /// tooltip's stat row, which shows a maid's specialty and salary, is one (290 x 70, neither multiline nor wrapped).
    /// </summary>
    async System.Threading.Tasks.Task BrokenLines(Runtime rt, UiScope scope, List<string> fails)
    {
        foreach (var (name, html, shrinks) in new[]
        {
            ("two lines that fit", "A first line that fits\nA second line that fits as well", false),
            ("two lines, one too wide", "A first line\nA second line that is a good deal wider than the field it is in", true),
        })
        {
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.Symbol = new JsonObject
            {
                ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = 290.0, ["h"] = 70.0 },
                ["text"] = new JsonObject { ["size"] = 16.0, ["align"] = "left", ["leading"] = 7.0, ["initial"] = "", ["multiline"] = false,
                    ["wordWrap"] = false, ["html"] = true, ["readOnly"] = true },
            };
            tf.width = 290;
            tf.height = 70;
            tf.htmlText = html;
            tf.TextAutoSize = "shrink";
            tf.VerticalAlign = "top";
            var ft = new FieldText(tf, scope);
            AddChild(ft);
            await Frames(3);
            if (ft.Node is not { } node) { fails.Add($"{name}: no text node"); continue; }
            float scale = node.Scale.Y, width = node.TextWidth, first = TextWidths.Of(node.Label.LabelSettings.Font, html.Split('\n')[0], node.Label.LabelSettings.FontSize) * node.Label.Scale.X,
                second = TextWidths.Of(node.Label.LabelSettings.Font, html.Split('\n')[1], node.Label.LabelSettings.FontSize) * node.Label.Scale.X;
            GD.Print($"shrink metrics: {name}: scale={scale:0.###} lines={node.NumLines} width={width:0.##} of {first:0.##} and {second:0.##}");
            if (node.NumLines != 2) fails.Add($"{name}: {node.NumLines} lines, 2 expected");
            if (first + second <= 286) fails.Add($"{name}: the lines together are {first + second:0.#} wide and fit the field: the case tells nothing");
            if (Math.Abs(width - Math.Max(first, second)) > 0.1) fails.Add($"{name}: the text is {width:0.##} wide, its widest line {Math.Max(first, second):0.##}");
            if (shrinks != scale < 1) fails.Add($"{name}: scale {scale:0.###}");
            RemoveChild(ft);
            ft.QueueFree();
        }
    }

    async System.Threading.Tasks.Task Run()
    {
        var fails = new List<string>();
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var scope = new UiScope(layout, assets);
        new Ms2.Avm2.Flash.Player(rt, layout).Start();

        var cases = new (string Name, bool Multiline, double W, double H, string Html)[]
        {
            ("single line, a bigger run", false, 120, 40, "Some <font size=\"22\">bigger</font> text here"),
            ("single line, a smaller run", false, 90, 40, "<font size=\"9\">a smaller run, a long line</font> of text"),
            ("three lines, a bigger run", true, 120, 100,
                "First line<br><font size=\"20\">a longer second line</font><br>third"),
        };
        foreach (var c in cases)
        {
            var symbol = new JsonObject
            {
                ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = c.W, ["h"] = c.H },
                ["text"] = new JsonObject { ["size"] = 12.0, ["align"] = "center", ["initial"] = "", ["multiline"] = c.Multiline,
                    ["wordWrap"] = false, ["html"] = true, ["readOnly"] = true },
            };
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.Symbol = symbol;
            tf.multiline = c.Multiline;
            tf.width = c.W;
            tf.height = c.H;
            tf.htmlText = c.Html;
            tf.TextAutoSize = "shrink";
            if (c.Multiline) tf.VerticalAlign = "center";
            var ft = new FieldText(tf, scope);
            AddChild(ft);
            await Frames(3);
            if (ft.Node is not { } node) { fails.Add($"{c.Name}: no text node"); continue; }
            float scale = node.Scale.Y;
            var m = node.FlashMetrics();
            double origin = tf.Box.Y + 2, room = tf.Box.H - 4;
            // the first line's top in field units: the node scales about the text rect's origin (ApplyTextScale)
            double top = node.Position.Y + origin * scale, height = m.TextH * scale;
            double as3Top = tf.FirstLineTop(node.NumLines, scale);
            double want = origin + (room - height) / 2;
            GD.Print($"shrink metrics: {c.Name}: scale={scale:0.###} lines={node.NumLines} label textH={m.TextH:0.##} " +
                $"as3 textH={tf.textHeight:0.##} top={top:0.##} centred={want:0.##} as3 top={as3Top:0.##}");
            if (scale >= 1) fails.Add($"{c.Name}: the text did not shrink (scale {scale:0.###})");
            if (height >= room) fails.Add($"{c.Name}: the shrunk text is {height:0.#} tall, the rect {room:0.#}: not the centred case");
            if (Math.Abs(top - want) > 0.1) fails.Add($"{c.Name}: the text's top is {top:0.##}, centred it is {want:0.##}");
            if (Math.Abs(as3Top - want) < 0.5) fails.Add($"{c.Name}: the AS3 side's top {as3Top:0.##} is the centred one: the case no longer tells them apart");
            RemoveChild(ft);
            ft.QueueFree();
        }
        await BrokenLines(rt, scope, fails);
        GD.Print($"shrink metrics: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
