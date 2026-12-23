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

    // a class key, not a struct: a map keyed by a struct is a generic instance no precompiled image holds (the JIT compiled
    // its 17 methods at the first measure, during the field load), while a map keyed by a class runs the shared code. A
    // lookup fills the thread's probe key, so a measure kept allocates nothing.
    sealed class Key : IEquatable<Key>
    {
        Font font;
        int size, hash;
        string text;
        public Key Set(Font f, int s, string t)
        {
            font = f; size = s; text = t;
            hash = (RuntimeHelpers.GetHashCode(f) * 31 + s) * 31 + t.GetHashCode();
            return this;
        }
        public void Clear() { font = null; text = null; }
        public bool Equals(Key o) => o != null && ReferenceEquals(font, o.font) && size == o.size && string.Equals(text, o.text);
        public override bool Equals(object o) => Equals(o as Key);
        public override int GetHashCode() => hash;
    }

    [ThreadStatic] static Dictionary<Key, float> widths;
    [ThreadStatic] static Key probe;

    /// <summary>
    /// The width of <paramref name="text"/> (left aligned, no width limit) at font size <paramref name="size"/>. A text with line
    /// breaks is as wide as its widest line (ParaWidth, sfr_render_03b.cpp:1741); the engine's GetStringSize adds the lines up.
    /// </summary>
    public static float Of(Font font, string text, int size)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var map = widths ??= new Dictionary<Key, float>();
        var key = (probe ??= new Key()).Set(font, size, text);
        bool kept = map.TryGetValue(key, out float w);
        key.Clear();
        if (kept) return w;
        w = 0;
        for (int at = 0; at <= text.Length;)
        {
            int end = text.AsSpan(at).IndexOfAny('\n', '\r');
            end = end < 0 ? text.Length : at + end;
            if (end > at) w = Math.Max(w, font.GetStringSize(at == 0 && end == text.Length ? text : text[at..end], HorizontalAlignment.Left, -1, size).X);
            at = end + 1;
        }
        if (map.Count >= Capacity) map.Clear();
        map[new Key().Set(font, size, text)] = w;
        return w;
    }
}
