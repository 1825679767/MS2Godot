using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_text_wrap.tscn, needs the game data for the text's fonts): a wrapped script text field
/// draws the lines the client's formatter makes (ParagraphFormatter::Format, sfr_render_03b.cpp:1955), at every width from one
/// char to the whole text: a Korean word is not broken while it fits a line, no line breaks at a slash or a no-break space, a
/// space never starts a line. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldTextWrapCheck : Node
{
    static readonly string[] Texts =
    {
        "\uAC00\uB098\uB2E4 \uB77C\uB9C8 \uBC14\uC0AC\uC544\uC790 \uCC28\uCE74",      // Korean words
        "one/two three/four five",                                                    // slashes
        "ten\u00A0mesos for one\u00A0pie",                                              // no-break spaces
        "over  the   wide    gap",                                                    // hanging spaces
    };

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"field text wrap: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Run()
    {
        var fails = new List<string>();
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var scope = new UiScope(layout, assets);
        new Ms2.Avm2.Flash.Player(rt, layout).Start();
        int wrapped = 0;
        foreach (var text in Texts)
        {
            // the widest part no line may break in, by the client's rule: at that width or more no part is cut
            var parts = WordWrapRules.Unbreakable(text).ToArray();
            for (int width = 60; width <= 400; width += 7)
            {
                var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
                tf.Symbol = new JsonObject { ["text"] = new JsonObject { ["size"] = 24.0, ["initial"] = "", ["readOnly"] = true } };
                tf.multiline = tf.wordWrap = true;
                tf.width = width;
                tf.height = 400;
                tf.text = text;
                var field = new FieldText(tf, scope);
                AddChild(field);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (field.Node is not { } node) { fails.Add($"no text node at {width}"); continue; }
                var lines = node.Layout();
                if (lines.Count > 1) wrapped++;
                double room = node.Label.Size.X;
                foreach (var line in lines)
                {
                    if (line.Start > 0 && text[line.Start] == ' ') fails.Add($"a line starts with a space at {width}: {Codes(text)}");
                    // a break inside a part is right only when the part alone is wider than the field
                    int at = 0;
                    foreach (var part in parts)
                    {
                        int from = text.IndexOf(part, at, StringComparison.Ordinal);
                        at = from + part.Length;
                        if (line.Start <= from || line.Start >= at) continue;
                        double wide = 0;
                        foreach (var l in lines) if (l.Start < at && l.End > from) wide += l.RawWidth;
                        if (wide <= room) fails.Add($"a line breaks inside a part {wide:0.#} wide in {room:0.#}: {Codes(part)}");
                    }
                }
                RemoveChild(field);
                field.QueueFree();
            }
        }
        if (wrapped < 40) fails.Add($"only {wrapped} fields wrapped");
        GD.Print($"field text wrap: {wrapped} wrapped fields, {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}: " + string.Join("; ", fails.Take(6)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static string Codes(string s) => string.Join(" ", s.Select(c => c < 0x7F ? c.ToString() : $"{(int)c:X4}"));
}
