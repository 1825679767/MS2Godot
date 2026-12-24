using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The text fields of the sweep's windows: in a run with MS2_DIALOG_TOUCH each field that takes text gets the focus once and has to be
/// the one an on-screen keyboard opens for. MS2_DIALOG_FIELDS_OUT gets one row per field: the window, the field's place in the movie,
/// whether it shows at the open, the keyboard's kind, the length limit, the allowed characters, and "focused" for the one that has the focus
/// after the open.
/// </summary>
public partial class DialogCloseAllDriver
{
    readonly string fieldsOut = System.Environment.GetEnvironmentVariable("MS2_DIALOG_FIELDS_OUT");

    void FieldRows(UiController c, MovieDialog m)
    {
        if (m.Host?.Entity is not AsDisplayObject root || m.Player is not { } player) return;
        var rows = new List<string>();
        var before = player.Focus;
        foreach (var (tf, shows) in FieldsOf(root, true).ToList())
        {
            string path = PathOf(tf, root);
            player.Focus = tf;
            var target = PadVirtualKeyboard.ForTextField(tf);
            bool found = ReferenceEquals(As3View.FocusedInputField(out _), tf);
            if (shows && !found) Fail($"{c.GetType().Name}: no keyboard opens for the field {path}");
            string opened = ReferenceEquals(before, tf) ? "focused" : "";
            string kind = target.Password ? "password" : target.Numeric || target.Amount ? "number" : target.Multiline ? "lines" : "text";
            rows.Add($"{c.GetType().Name}\t{path}\t{(shows ? "shown" : "hidden")}\t{(found ? "keyboard" : "none")}\t{kind}\t{target.MaxLength}\t{tf.restrict}\t{opened}\n");
        }
        player.Focus = before;
        if (fieldsOut != null && rows.Count > 0) System.IO.File.AppendAllText(fieldsOut, string.Concat(rows));
    }

    static IEnumerable<(AsTextField Field, bool Shows)> FieldsOf(AsDisplayObject o, bool shows)
    {
        shows &= o.IsVisible;
        if (o is AsTextField { type: "input" } tf) yield return (tf, shows);
        if (o is AsContainer box) foreach (var child in box.Children.ToList()) foreach (var f in FieldsOf(child, shows)) yield return f;
    }
}
