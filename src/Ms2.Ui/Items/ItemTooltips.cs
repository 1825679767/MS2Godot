using System;
using System.Collections.Generic;

namespace Ms2.Ui.Items;

/// <summary>One item tooltip on the screen that the client's own canvas draws.</summary>
public sealed class ItemTip
{
    internal ItemTip(object id, IReadOnlyDictionary<string, object> data, (double X, double Y, double W, double H) owner)
    {
        (Id, Data, Owner) = (id, data, owner);
        HasClose = data.TryGetValue("closeButton", out object v) && v is not (null or false or 0);
    }

    public object Id { get; }
    public IReadOnlyDictionary<string, object> Data { get; }
    /// <summary>The rectangle it belongs to, in stage units.</summary>
    public (double X, double Y, double W, double H) Owner { get; }
    /// <summary>A pinned one (a linked item clicked in the chat): it stays until its button is pressed.</summary>
    public bool HasClose { get; }

    public ItemTooltipLayout Layout { get; internal set; }
    public double X { get; internal set; }
    public double Y { get; internal set; }
    /// <summary>False while the tooltip delay option holds it back; <see cref="Timer"/> then shows it.</summary>
    public bool Visible { get; internal set; } = true;
    internal int Timer { get; set; } = -1;

    /// <summary>The state of the close button: 0 up, 1 under the mouse, 2 pressed.</summary>
    public int Close { get; internal set; }
}

/// <summary>
/// The item tooltips <see cref="TooltipController"/> keeps off the tooltip movie: made from the same members the movie would have
/// got, laid out and placed here, drawn by whoever listens to <see cref="Changed"/>. The newest lies on top.
/// </summary>
public sealed class ItemTooltips
{
    public ItemTooltips(ITooltipParts parts) { this.parts = parts; }

    readonly ITooltipParts parts;
    readonly List<ItemTip> shown = new();

    public IReadOnlyList<ItemTip> Shown => shown;
    /// <summary>What is on the screen changed.</summary>
    public event Action Changed;
    /// <summary>False sends every new tooltip to the movie (the player chose the original one, or a picture is missing).</summary>
    public Func<bool> On { get; set; } = () => true;

    /// <summary>These are drawn here and not by the movie.</summary>
    public bool Takes(object data) => data is IReadOnlyDictionary<string, object> d && d.TryGetValue("tooltip", out object cls)
        && cls is string name && ItemTooltipLayout.Draws(name) && On();

    /// <summary>The strips at the stage's sides that stay clear (<see cref="TooltipController.Sides"/>).</summary>
    internal (double Left, double Right) Sides { get; set; }

    internal static bool Same(object a, object b) => Equals(a, b) || (Number(a) is { } x && Number(b) is { } y && x == y);
    static double? Number(object o) => o is int or uint or double or float or long ? Convert.ToDouble(o) : null;

    public ItemTip Find(object id)
    {
        foreach (var t in shown) if (Same(t.Id, id)) return t;
        return null;
    }

    internal ItemTip Add(object id, IReadOnlyDictionary<string, object> data, (double X, double Y, double W, double H) owner, double stageW, double stageH, bool visible)
    {
        var tip = new ItemTip(id, data, owner) { Visible = visible };
        Lay(tip, stageW, stageH);
        shown.Add(tip);
        if (visible) Changed?.Invoke();
        return tip;
    }

    void Lay(ItemTip tip, double stageW, double stageH)
    {
        tip.Layout = ItemTooltipLayout.Make(tip.Data, parts, stageH);
        int align = tip.Data.TryGetValue("tooltipAlign", out object a) && Number(a) is { } n ? (int)n : ItemTooltipSpot.NoAlign;
        // between the strips as on a stage without them: the tooltip still changes to its owner's other side when it does not fit
        var o = tip.Owner;
        (tip.X, tip.Y) = ItemTooltipSpot.Of(tip.Layout, (o.X - Sides.Left, o.Y, o.W, o.H), align, stageW - Sides.Left - Sides.Right, stageH);
        tip.X += Sides.Left;
    }

    internal bool Remove(ItemTip tip)
    {
        if (!shown.Remove(tip)) return false;
        if (pressed == tip) pressed = null;
        if (tip.Visible) Changed?.Invoke();
        return true;
    }

    internal void Clear()
    {
        if (shown.Count == 0) return;
        shown.Clear();
        pressed = null;
        Changed?.Invoke();
    }

    internal void Show(ItemTip tip)
    {
        tip.Timer = -1;
        if (tip.Visible || !shown.Contains(tip)) return;
        tip.Visible = true;
        Changed?.Invoke();
    }

    /// <summary>The font, the text size or the stage changed: every tooltip is laid out and placed again.</summary>
    public void Relay(double stageW, double stageH)
    {
        if (shown.Count == 0) return;
        foreach (var t in shown) Lay(t, stageW, stageH);
        Changed?.Invoke();
    }

    // ---- the close button of a pinned one ----

    /// <summary>The close button in the panel's units.</summary>
    public TipBox CloseBox
    {
        get
        {
            var (x, y) = parts.Place(ItemTooltipLayout.KindsItem, "m_close");
            return new TipBox(x, y, 30, 33);
        }
    }

    ItemTip At(double x, double y)
    {
        for (int i = shown.Count - 1; i >= 0; i--)
        {
            var t = shown[i];
            if (t.Visible && x >= t.X && x < t.X + t.Layout.Width && y >= t.Y && y < t.Y + t.Layout.DrawnHeight) return t;
        }
        return null;
    }

    ItemTip pressed;

    /// <summary>The mouse over the tooltips, in stage units: moves the close buttons' states and gives the tooltip whose button was
    /// pressed and let go on it.</summary>
    public ItemTip Mouse(double x, double y, bool down, bool up)
    {
        if (shown.Count == 0) { pressed = null; return null; }
        ItemTip over = null;
        if (At(x, y) is { HasClose: true } t)
        {
            var b = CloseBox.At(t.X, t.Y);
            if (x >= b.X && x < b.X + b.W && y >= b.Y && y < b.Y + b.H) over = t;
        }
        if (down) pressed = over;
        var done = up && over != null && pressed == over ? over : null;
        if (up) pressed = null;
        bool changed = false;
        foreach (var s in shown)
        {
            int state = s != over ? 0 : pressed == s ? 2 : 1;
            changed |= state != s.Close;
            s.Close = state;
        }
        if (changed) Changed?.Invoke();
        return done;
    }
}
