using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// What the minimap panel's 80 ms timer (MinimapDialogMax.onUpdate, onUpdateGuide) reads that a timeline can change: where each
/// guide's target is, and whether the target's hit rectangle meets the map window's. The portals' marks are looping clips, so
/// their rectangles change every frame, but the script only asks whether they meet the window. With these the same and nothing
/// else touched (<see cref="AsTimer.Inputs"/>), a run places every arrow, name and guide where it already is.
/// </summary>
internal sealed class MinimapGuideInputs : ITimerInputs
{
    static readonly Name GuideName = Name.Public("m_guide"), MaskName = Name.Public("m_mask"), TargetName = Name.Public("target"),
                         HitAreaName = Name.Public("hitArea");

    readonly AsDisplayObject panel;
    AsDisplayObject mask;
    (AsDisplayObject Target, AsDisplayObject Hit, double X, double Y, bool Meets)[] guides = new (AsDisplayObject, AsDisplayObject, double, double, bool)[8];
    int count;

    public MinimapGuideInputs(AsDisplayObject panel) { this.panel = panel; }

    public bool Take()
    {
        count = 0;
        var rt = panel.Class.Runtime;
        if (Runs(panel)) return false;
        if (rt.GetProperty(panel, GuideName) is not AsContainer guide || rt.GetProperty(panel, MaskName) is not AsDisplayObject m) return false;
        if (Plays(guide) || Plays(m)) return false;
        mask = m;
        var window = Rect(m);
        for (int i = 0; i < guide.Children.Count; i++)
        {
            if (rt.GetProperty(guide.Children[i], TargetName) is not { } t || !Rt.ToBoolean(t)) continue;
            if (t is not AsDisplayObject target) return false;
            var hit = rt.GetProperty(target, HitAreaName) as AsDisplayObject ?? target;
            if (count == guides.Length) System.Array.Resize(ref guides, count * 2);
            guides[count++] = (target, hit, target.Matrix.Tx, target.Matrix.Ty, Meet(window, Rect(hit)));
        }
        return true;
    }

    public bool Same()
    {
        bool same = true;
        var window = Rect(mask);
        for (int i = 0; i < count; i++)
        {
            ref var g = ref guides[i];
            double x = g.Target.Matrix.Tx, y = g.Target.Matrix.Ty;
            bool meets = Meet(window, Rect(g.Hit));
            if (x == g.X && y == g.Y && meets == g.Meets) continue;
            g.X = x; g.Y = y; g.Meets = meets;
            same = false;
        }
        return same;
    }

    /// <summary>getRect(panel), which gives an object without bounds a zero rectangle at its origin.</summary>
    RectD Rect(AsDisplayObject o)
    {
        var r = o.GetBounds(panel);
        if (!r.IsEmpty) return r;
        var (x, y) = o.ToGlobalMatrix().Then(panel.ToGlobalMatrix().Inverse()).Apply(0, 0);
        return new RectD(x, y, 0, 0);
    }

    /// <summary>Rectangle.intersects (<see cref="AsRectangle.intersects"/>).</summary>
    static bool Meet(RectD a, RectD b) => b.X < a.X + a.W && b.X + b.W > a.X && b.Y < a.Y + a.H && b.Y + b.H > a.Y;

    static bool Runs(AsDisplayObject o) => o is AsMovieClip { Playing: true, TL.Frames: > 1 };

    /// <summary>A clip under <paramref name="o"/> is playing: its timeline could resize a name or an arrow.</summary>
    static bool Plays(AsDisplayObject o)
    {
        if (Runs(o)) return true;
        if (o is AsContainer c)
            for (int i = 0; i < c.Children.Count; i++)
                if (Plays(c.Children[i])) return true;
        return false;
    }
}
