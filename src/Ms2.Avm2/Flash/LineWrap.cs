using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// Where a paragraph breaks into lines, as the client's formatter does it (ParagraphFormatter::Format and CheckWordWrap,
/// sfr_render_03b.cpp:1918 @0x14260e120, :1955): a char that is no space and crosses the text rect takes the line back to its
/// last break opportunity, or ends the line before itself when there is none. The engine's line breaker has other
/// opportunities (after a slash, between two Hangul syllables) and a whole-pixel width (Godot-free so it can be tested;
/// the native text and the movie text's layout feed it the shaped paragraph's advances).
/// </summary>
public static class LineWrap
{
    /// <summary>The client adds whole twips, a line may fill the rect to the last one. Here they are parts of a pixel, whose sum is off by less than this (a fifth of a twip).</summary>
    const double Rounding = 0.01;

    /// <param name="chars">The paragraph's chars, 0 for an IMG char.</param>
    /// <param name="advance">How far each moves the pen.</param>
    /// <param name="width">How wide each is at the line's end: an IMG char is narrower than its advance.</param>
    /// <param name="room">The text rect's width, in the same units.</param>
    /// <param name="to">Gets the start and end of each line. A line that breaks ends before its last spaces, which hang past the rect.</param>
    public static void Lines(ReadOnlySpan<int> chars, ReadOnlySpan<float> advance, ReadOnlySpan<float> width, double room, List<(int Start, int End)> to)
    {
        int start = 0, wrap = 0;
        double pen = 0, atWrap = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            if (i > start && BreaksBetween(chars[i - 1], chars[i])) (wrap, atWrap) = (i, pen);
            if (i > start && !IsSpace(chars[i]) && pen + width[i] > room + Rounding)
            {
                int next = wrap > start ? wrap : i, end = next;
                while (end > start && IsSpace(chars[end - 1])) end--;
                to.Add((start, end));
                pen = wrap > start ? pen - atWrap : 0;
                start = wrap = next;
            }
            pen += advance[i];
        }
        to.Add((start, chars.Length));
    }

    /// <summary>WordWrapHelper::IsWhiteSpaceChar (text_wwhelper.h).</summary>
    public static bool IsSpace(int c) => c is '\t' or '\r' or ' ' or 0x3000;

    /// <summary>WordWrapHelper::IsLineBreakOpportunityAt with WWT_All: after a space or a hyphen and around an Asian char
    /// (Hangul is none, Korean breaks between words), not before a char that may not start a line, nor after one that may not end one.</summary>
    public static bool BreaksBetween(int before, int c)
        => before != 0 && (IsSpace(before) || before == '-' || IsAsian(c) || IsAsian(before)) && !NonStart.Contains((char)c) && !NonEnd.Contains((char)before);

    static bool IsAsian(int c) => (c is >= 0x3000 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFDC)
        && !(c is >= 0x3130 and <= 0x318F or >= 0xAC00 and <= 0xD7A3);

    // WordWrapHelper::CharBreakInfoArray (sfr_kernel_02n.cpp:14)
    static readonly HashSet<char> NonStart = new("\u058A\u2010\u2012\u2013\u2014\u2019\u201D\u2024\u2025\u2026\u2027\u2032\u2033\u2103\u2109\u2122\u2574"
        + "\u3001\u3002\u3005\u3009\u300B\u300D\u300F\u3011\u3015\u301C\u301E\u301F\u3041\u3043\u3045\u3047\u3049\u3063\u3083\u3085\u3087\u308E\u309B\u309C\u309D\u309E"
        + "\u30A1\u30A3\u30A5\u30A7\u30A9\u30C3\u30E3\u30E5\u30E7\u30EE\u30F5\u30F6\u30FB\u30FC\u30FD\u30FE\uFDFC\uFE50\uFE51\uFE52\uFE54\uFE55\uFE56\uFE57\uFE5A\uFE5C\uFE5E\uFE6A"
        + "\uFF01\uFF05\uFF09\uFF0C\uFF0E\uFF1A\uFF1B\uFF1F\uFF3D\uFF5D\uFF61\uFF64\uFFE0");
    static readonly HashSet<char> NonEnd = new("\u2018\u201C\u2035\u20A7\u2116\u2212\u2213\u266F\u3008\u300A\u300C\u300E\u3010\u3012\u3014\u301D\uFE59\uFE5B\uFE5D"
        + "\uFF04\uFF08\uFF20\uFF3B\uFF5B\uFFE0\uFFE1\uFFE5\uFFE6");
}
