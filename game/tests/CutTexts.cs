using System;
using System.Collections.Generic;
using System.Reflection;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>Which parts of a native window hold a text that is cut at the end of its field.</summary>
static class CutTexts
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The names of the canvas's layers and parts with a cut text; those in a list with their number.</summary>
    public static List<string> Of(object canvas)
    {
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        bool Has(DrawLayer l) => l != null && (int)used.GetValue(l)! > 0;
        var names = new List<string>();
        foreach (var f in canvas.GetType().GetFields(Private))
            switch (f.GetValue(canvas))
            {
                case DrawLayer l when Has(l): names.Add(f.Name); break;
                case System.Collections.IEnumerable list and not string:
                    int i = 0;
                    foreach (var o in list) { if (Has(o as DrawLayer ?? LayerOf(o))) names.Add($"{f.Name} {i}"); i++; }
                    break;
                case { } o when Has(LayerOf(o)): names.Add(f.Name); break;
            }
        return names;
    }

    static DrawLayer LayerOf(object part) => part?.GetType().GetField("Layer")?.GetValue(part) as DrawLayer;
}
