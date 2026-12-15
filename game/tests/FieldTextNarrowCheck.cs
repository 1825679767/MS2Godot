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
/// Headless check (res://tests/field_text_narrow.tscn, needs the game data for the text's fonts): a centred unwrapped script
/// text field that is made narrower while its label still holds a longer text. A guide balloon sizes its field to its text
/// (GuideTextArrow.setData: width = textWidth + 5) and centres the line in it. Godot keeps a label at least its text's width,
/// so a label sized while it held the longer text stayed that wide and centred the new line in the old width: the line sat
/// right of its box, under the balloon's arrow. Three ways in:
/// <list type="bullet">
/// <item>a field takes the text node another field of the same look let go (FieldText.Pool) that held a longer text;</item>
/// <item>the script sets the shorter text and the narrower width before one sync;</item>
/// <item>the script sets the narrower width a sync before the shorter text.</item>
/// <item>the field's accumulated scale halves (the world map's zoom out scales its map layers by 0.5): the label takes the
/// lower ramp's font size, and Godot's minimum size it was kept to still held the text's width at the higher one.</item>
/// </list>
/// Each time the label spans the field's box and its centre is the box's. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldTextNarrowCheck : Node
{
    const string Long = "Mouse over and open the menu to see more", Short = "Short";
    const double Wide = 600, Narrow = 120;   // each text fits its box, as a guide balloon sizes it (textWidth + 5)

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"field text narrow: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run()
    {
        var fails = new List<string>();
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var scope = new UiScope(layout, assets);
        new Ms2.Avm2.Flash.Player(rt, layout).Start();
        // one text definition for every field, so a node one field lets go is of the look the next one is built with
        var symbol = new JsonObject
        {
            ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = Wide, ["h"] = 30.0 },
            ["text"] = new JsonObject { ["size"] = 24.0, ["align"] = "center", ["initial"] = "", ["multiline"] = true, ["readOnly"] = true },
        };

        AsTextField Field(string text, double width)
        {
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.Symbol = symbol;
            tf.text = text;
            tf.width = width;
            return tf;
        }

        // the label spans the box and is centred on it, in field units (TextNode.Place: a centred unwrapped label keeps the
        // whole field; its size is in label units, its scale takes them back to field units)
        void Spans(FieldText f, AsTextField tf, string what)
        {
            if (f.Node?.Label is not { } label) { fails.Add($"{what}: no text node"); return; }
            float w = label.Size.X * label.Scale.X, left = label.Position.X, box = (float)tf.Box.W, x0 = (float)tf.Box.X;
            if (Math.Abs(w - box) > 0.5f || Math.Abs(left + w / 2 - (x0 + box / 2)) > 0.5f)
                fails.Add($"{what}: the label spans {left:0.#}..{left + w:0.#}, the field's box {x0:0.#}..{x0 + box:0.#}");
        }

        // a kept node that held a longer text
        var pool = new FieldText.Pool();
        var wideTf = Field(Long, Wide);
        var wide = new FieldText(wideTf, scope, pool);
        AddChild(wide);
        await Frames(3);
        Spans(wide, wideTf, "the wide field");
        wide.Release();
        RemoveChild(wide);
        wide.QueueFree();
        int claimed = FieldText.Pool.Claimed;
        var narrowTf = Field(Short, Narrow);
        var narrow = new FieldText(narrowTf, scope, pool);
        AddChild(narrow);
        await Frames(3);
        if (FieldText.Pool.Claimed != claimed + 1) fails.Add("the narrow field did not take the kept node");
        Spans(narrow, narrowTf, "a kept node that held a longer text");

        // the shorter text and the narrower width in one sync
        var oneTf = Field(Long, Wide);
        var one = new FieldText(oneTf, scope);
        AddChild(one);
        await Frames(3);
        oneTf.text = Short;
        oneTf.width = Narrow;
        one.Sync();
        Spans(one, oneTf, "the shorter text and the narrower width in one sync");

        // the narrower width a sync before the shorter text
        var twoTf = Field(Long, Wide);
        var two = new FieldText(twoTf, scope);
        AddChild(two);
        await Frames(3);
        twoTf.width = Narrow;
        two.Sync();
        twoTf.text = Short;
        two.Sync();
        Spans(two, twoTf, "the narrower width a sync before the shorter text");

        // the accumulated scale halves: the node takes the new scale's raster in place (TextNode.Rescale)
        var layer = new Node2D();
        AddChild(layer);
        var halfTf = Field(Long, Wide);
        halfTf.antiAliasType = "normal";   // an advanced field draws with the readability font and is built again at a new scale
        var half = new FieldText(halfTf, scope);
        layer.AddChild(half);
        await Frames(3);
        int rescaled = FieldText.Rescaled;
        layer.Scale = new Vector2(0.5f, 0.5f);
        half.Sync();
        if (FieldText.Rescaled != rescaled + 1) fails.Add("the halved field did not take the new scale in place");
        Spans(half, halfTf, "the accumulated scale halved");

        pool.Clear();
        GD.Print($"field text narrow: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
