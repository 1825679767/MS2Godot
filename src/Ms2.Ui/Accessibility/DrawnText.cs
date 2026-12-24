using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Accessibility;

/// <summary>
/// The width a field's text is drawn with at the player's UI text size. A script's textWidth stays the 100 % one, so what a window
/// places beside a text (an icon, an arrow) has to ask here. At 100 % it is textWidth itself.
/// </summary>
public static class DrawnText
{
    /// <summary>The UI text size in percent (the host's setting).</summary>
    public static Func<int> Percent = () => TextSizePolicy.DefaultPercent;

    public static double Width(UiHost host, object field)
    {
        if (field == null) return 0;
        double width = Rt.ToNumber(host.Get(field, "textWidth"));
        int percent = Percent();
        if (percent == TextSizePolicy.DefaultPercent || (field as AsTextField ?? host.Get(field, "textField") as AsTextField) is not { } t) return width;
        bool autoSize = t.autoSizeMode != "none", input = t.type == "input";
        int lines = t.numLines;
        float ratio = TextMeasure.HeightRatio?.Invoke(t.FontClass) is { } h and > 0 ? (float)h : 1f;
        float scale = TextSizePolicy.ComputeScale(percent, (float)t.FontSize, (float)t.Box.W, (float)t.Box.H, ratio,
            t.multiline, t.wordWrap, autoSize, input, t.name, t.Scope?.Key, lines);
        double drawn = width * scale;
        // a one-line box shrinks a text that no longer fits, never below its 100 % size
        return TextSizePolicy.ShouldAutoShrink(scale, t.multiline, t.wordWrap, autoSize, input, lines)
            ? Math.Min(drawn, Math.Max(t.Box.W - 4, width)) : drawn;
    }
}
