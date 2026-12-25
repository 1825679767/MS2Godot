namespace Ms2.Ui.Pad;

/// <summary>A link in a drawn text: which text of the window it is in, its address and the box its letters take.</summary>
public readonly record struct PadLink(int Text, string Address, double Left, double Top, double Right, double Bottom);

/// <summary>The links of a window's texts as places for the pad. Where a link stands only the drawn text knows, so it is asked point by
/// point, once for each content.</summary>
public sealed class PadLinks
{
    const double StepX = 6, StepY = 6;
    readonly List<PadLink> links = new();

    public int Count => links.Count;
    public PadLink this[int i] => links[i];
    public string AddressOf(int link) => (uint)link < (uint)links.Count ? links[link].Address : null;

    /// <summary>The links are those of the content that shows. False: they are to be asked for again.</summary>
    public bool Known;

    public void Clear() => links.Clear();

    /// <summary>Finds the links of one text.</summary>
    /// <param name="at">The address of the link at a point of a text, null for none.</param>
    /// <param name="left">Where the text begins; the boxes are told from there.</param>
    public void Find(Func<int, double, double, string> at, int text, double left, double top, double width, double height)
    {
        int first = links.Count;
        for (double y = StepY / 2; y < height; y += StepY)
            for (double x = StepX / 2; x < width; x += StepX)
            {
                if (at(text, x, y) is not { Length: > 0 } address) continue;
                double l = left + x - StepX / 2, t = top + y - StepY / 2, r = l + StepX, b = t + StepY;
                int known = first;
                while (known < links.Count && links[known].Address != address) known++;
                if (known == links.Count) { links.Add(new(text, address, l, t, r, b)); continue; }
                var p = links[known];
                links[known] = new(text, address, Math.Min(p.Left, l), Math.Min(p.Top, t), Math.Max(p.Right, r), Math.Max(p.Bottom, b));
            }
    }
}
