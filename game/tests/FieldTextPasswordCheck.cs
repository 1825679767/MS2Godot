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
/// Headless check (res://tests/field_text_password.tscn, needs the game data for the text's fonts): what the drawn node of a
/// password field holds. The login dialog masks its password field, and its layout measured the mask while the node drew the
/// typed text. Every way a node gets its text: built with it, typed into, masked and unmasked later, html text, a kept node.
/// Quits with 0 when none shows the text, else 1.
/// </summary>
public partial class FieldTextPasswordCheck : Node
{
    const string Secret = "hunter2";

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"field text password: {e}"); GetTree().Quit(1); }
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
        var symbol = new JsonObject
        {
            ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = 300.0, ["h"] = 30.0 },
            ["text"] = new JsonObject { ["size"] = 18.0, ["initial"] = "" },
        };
        var pool = new FieldText.Pool();

        (FieldText View, AsTextField Tf) Field(string text, bool password)
        {
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.Symbol = symbol;
            tf.displayAsPassword = password;
            tf.text = text;
            var view = new FieldText(tf, scope, pool);
            AddChild(view);
            return (view, tf);
        }

        void Draws(FieldText f, string want, string what)
        {
            string got = f.Node?.Source;
            if (got != want) fails.Add($"{what}: the node holds {(got == null ? "nothing" : got.Contains(Secret) ? "the password" : $"'{got}'")}, not '{want}'");
            if (f.Node?.Label?.Text is { } shown && shown.Contains(Secret) != want.Contains(Secret)) fails.Add($"{what}: the label's text is not '{want}'");
        }

        var (view, tf) = Field(Secret, true);
        await Frames(3);
        Draws(view, "*******", "built with a text");
        if (tf.text != Secret) fails.Add("the script no longer reads the real text");
        tf.text = Secret + "3";
        view.Sync();
        Draws(view, "********", "a character typed");
        tf.displayAsPassword = false;
        view.Sync();
        Draws(view, Secret + "3", "unmasked");
        tf.displayAsPassword = true;
        view.Sync();
        Draws(view, "********", "masked again");
        tf.htmlText = $"<font color=\"#ff0000\">{Secret}</font>";
        view.Sync();
        Draws(view, "*******", "html text");

        // a kept node that showed the same characters in the clear
        var (plain, _) = Field(Secret, false);
        await Frames(3);
        Draws(plain, Secret, "a field without the mask");
        plain.Release();
        RemoveChild(plain);
        plain.QueueFree();
        var (kept, _) = Field(Secret, true);
        await Frames(3);
        Draws(kept, "*******", "a kept node");

        foreach (var f in fails) GD.PrintErr($"FAIL field text password: {f}");
        GD.Print($"field text password: {(fails.Count == 0 ? "ok" : $"{fails.Count} failed")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
