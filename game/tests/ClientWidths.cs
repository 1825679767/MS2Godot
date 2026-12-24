using System;
using System.Collections.Generic;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The client's text widths, for a check that compares line breaks: the runtime measures a movie's text in whole pixels at
/// eight times its size, a line can come out a part of a pixel short of the client's. Here each advance is rounded to a twip.</summary>
sealed class ClientWidths
{
    readonly UiAssets fonts;
    readonly Dictionary<(string, char), float> advances = new();
    public ClientWidths(UiAssets fonts) => this.fonts = fonts;

    public double Of(string font, double size, string s)
    {
        double twips = 0;
        foreach (char c in s ?? "")
        {
            if (!advances.TryGetValue((font, c), out float a))
                advances[(font, c)] = a = fonts.FontFor(font).GetStringSize(c.ToString(), HorizontalAlignment.Left, -1, 2048).X;
            twips += Math.Floor(a * size * 20 / 2048 + 0.5);
        }
        // a line that fills its place to the last twip fits, whatever the last digits of the sums
        return Math.Max(0, twips - 0.01) / 20;
    }
}
