using System;
using System.Collections.Generic;
using System.Reflection;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>Which parts of a native window hold a text that is cut at the end of its field.</summary>
static class CutTexts
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The names of the canvas's layers and parts with a cut text; those in a list with their number. A set of parts the canvas
    /// keeps in a class of its own is looked into, a part that is not shown is not.</summary>
    public static List<string> Of(object canvas)
    {
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        bool Has(DrawLayer l) => l != null && (int)used.GetValue(l)! > 0;
        var names = new List<string>();
        void Look(string name, object o)
        {
            if (o == null || o == canvas) return;
            if (o is DrawLayer || o.GetType().GetField("Layer") != null)
            {
                if (Has(o as DrawLayer ?? LayerOf(o)) && !(o.GetType().GetField("State") is { } state && state.GetValue(o) == null)) names.Add(name);
            }
            else if (o is System.Collections.IEnumerable list and not string)
            {
                int i = 0;
                foreach (var each in list) Look($"{name} {i++}", each);
            }
            else if (o.GetType() is { IsClass: true } type && type.DeclaringType == canvas.GetType() && !typeof(Delegate).IsAssignableFrom(type))
                foreach (var f in type.GetFields(Private | BindingFlags.Public)) if (!f.Name.StartsWith('<')) Look($"{name}.{f.Name}", f.GetValue(o));
        }
        foreach (var f in canvas.GetType().GetFields(Private)) Look(f.Name, f.GetValue(canvas));
        return names;
    }

    static DrawLayer LayerOf(object part) => part?.GetType().GetField("Layer")?.GetValue(part) as DrawLayer;
}
