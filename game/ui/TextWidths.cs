using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// <see cref="Font.GetStringSize"/>'s width of one line, kept per thread for the strings a UI measures again: a tooltip
/// built on every hover lays out and auto-sizes the same item texts each time (the runtime's line breaking through
/// TextMeasure.Width, a field's textWidth and its auto-size scale), and each measure is an engine call that marshals the
/// string and looks up the font's shaped-line cache. A font's advances do not change once it is made, so a width is kept
/// until the table fills, then the table starts over.
/// </summary>
static class TextWidths
{
    const int Capacity = 8192;

    readonly struct Key(Font font, int size, string text) : IEquatable<Key>
    {
        readonly Font font = font;
        readonly int size = size;
        readonly string text = text;
        public bool Equals(Key o) => ReferenceEquals(font, o.font) && size == o.size && string.Equals(text, o.text);
        public override bool Equals(object o) => o is Key k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(font), size, text);
    }

    [ThreadStatic] static Dictionary<Key, float> widths;

    /// <summary>The width of <paramref name="text"/> (one line, left aligned, no width limit) at font size <paramref name="size"/>.</summary>
    public static float Of(Font font, string text, int size)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var map = widths ??= new Dictionary<Key, float>();
        var key = new Key(font, size, text);
        if (map.TryGetValue(key, out float w)) return w;
        w = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        if (map.Count >= Capacity) map.Clear();
        map[key] = w;
        return w;
    }
}
