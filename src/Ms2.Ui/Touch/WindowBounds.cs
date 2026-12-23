using System;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Touch;

/// <summary>Port extension, not in the client: the part of the stage a window shows. A movie's own size counts what its masks and
/// scroll rectangles hide, and its origin says nothing about where it draws: some are drawn round their middle, some reach over
/// their edge.</summary>
public static class WindowBounds
{
    /// <summary>The rectangle of the stage <paramref name="window"/> shows something in; empty when it shows nothing. With a stage's
    /// size, a single picture or plain colour as large as that stage does not count: it is the cover a modal window puts on the
    /// screen behind its content.</summary>
    public static RectD Shown(AsDisplayObject window, double stageW = double.MaxValue, double stageH = double.MaxValue) =>
        window == null ? RectD.None : Shown(window, window.Parent?.ToGlobalMatrix() ?? Mat.Identity, stageW * CoverPart, stageH * CoverPart);
    const double CoverPart = 0.95;

    static RectD Shown(AsDisplayObject o, Mat parent, double coverW, double coverH)
    {
        if (!o.IsVisible || o.ClipDepth != null || o.MaskOwner != null) return RectD.None;      // masks are not drawn
        var m = o.Matrix.Then(parent);
        RectD r;
        if (o is not AsContainer { Children.Count: > 0 } c) 
        {
            r = Sane(m.Apply(o.LocalBounds()));
            if (r.W >= coverW && r.H >= coverH) return RectD.None;
        }
        else
        {
            r = RectD.None;
            // a scroll rectangle shows the children moved by its corner, cut to its size
            var inner = o.ScrollRect is { } scroll ? new Mat(1, 0, 0, 1, -scroll.X, -scroll.Y).Then(m) : m;
            var kids = c.Children;
            for (int i = 0; i < kids.Count; i++)
            {
                var k = kids[i];
                if (k.ClipDepth is not { } clip || clip <= 0) { r = r.Union(Shown(k, inner, coverW, coverH)); continue; }
                // a timeline mask: the children above it, up to its clip depth, show inside it only
                var mask = Sane(inner.Apply(k.Matrix.Apply(k.LocalBounds())));
                var under = RectD.None;
                for (; i + 1 < kids.Count && kids[i + 1].Depth <= clip; i++) under = under.Union(Shown(kids[i + 1], inner, coverW, coverH));
                r = r.Union(Cut(under, mask));
            }
        }
        if (r.IsEmpty) return r;
        if (o.ScrollRect is { } s) r = Cut(r, Sane(m.Apply(new RectD(0, 0, s.W, s.H))));
        if (o.MaskObject is { } by && by.MaskOwner == o) r = Cut(r, Sane(by.ToGlobalMatrix().Apply(by.LocalBounds())));
        return r;
    }

    /// <summary>An object scaled or moved away to nowhere counts as not shown.</summary>
    static RectD Sane(RectD b) =>
        !b.IsEmpty && b.W > 0 && b.H > 0 && Math.Abs(b.X) < 1e5 && Math.Abs(b.Y) < 1e5 && b.W < 1e5 && b.H < 1e5 ? b : RectD.None;

    static RectD Cut(RectD a, RectD b)
    {
        if (a.IsEmpty || b.IsEmpty) return RectD.None;
        double x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y), r = Math.Min(a.X + a.W, b.X + b.W), e = Math.Min(a.Y + a.H, b.Y + b.H);
        return r <= x || e <= y ? RectD.None : new RectD(x, y, r - x, e - y);
    }
}
