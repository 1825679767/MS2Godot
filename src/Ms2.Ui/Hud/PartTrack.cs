namespace Ms2.Ui.Hud;

/// <summary>How a frame of a movie file places a named part: its place, its size and how much of it shows (0 to 1).</summary>
public readonly record struct PartPlace(double X, double Y, double ScaleX = 1, double ScaleY = 1, double Alpha = 1)
{
    /// <summary>The place of a part that stands in this one.</summary>
    public PartPlace Then(in PartPlace inner) =>
        new(X + inner.X * ScaleX, Y + inner.Y * ScaleY, ScaleX * inner.ScaleX, ScaleY * inner.ScaleY, Alpha * inner.Alpha);
}

/// <summary>Reads the places of a movie file's named parts, for a state that has to know where they stand (the mouse, the guide
/// arrows). Symbols go by their export name, with "/" into a named child.</summary>
public interface IPartPlaces
{
    /// <summary>Null when that frame of <paramref name="symbol"/> has no part of that name.</summary>
    PartPlace? At(string symbol, string part, int frame);
    /// <summary>The number of frames of <paramref name="symbol"/>, 0 when the file has no such symbol.</summary>
    int Frames(string symbol);
}

/// <summary>A part's place in every frame of the clip it stands in, read once.</summary>
public sealed class PartTrack
{
    readonly PartPlace[] at;

    PartTrack(PartPlace[] at) => this.at = at;

    public int Frames => at.Length;
    public PartPlace this[int frame] => at[Math.Clamp(frame, 0, at.Length - 1)];

    /// <summary>The same places seen from what <paramref name="clip"/> stands in.</summary>
    public PartTrack In(PartPlace clip) => new(Array.ConvertAll(at, p => clip.Then(p)));

    /// <summary>The places of <paramref name="inner"/>, which stands in this part.</summary>
    public PartTrack With(PartPlace inner) => new(Array.ConvertAll(at, p => p.Then(inner)));

    /// <summary>Null when the clip or the part is not in the file. A frame without the part shows nothing of it, where it stood last.</summary>
    public static PartTrack Of(IPartPlaces places, string symbol, string part)
    {
        int frames = places.Frames(symbol);
        if (frames == 0) return null;
        var at = new PartPlace[frames];
        PartPlace last = default;
        bool any = false;
        for (int i = 0; i < frames; i++)
        {
            if (places.At(symbol, part, i) is { } p) { last = p; any = true; }
            else last = last with { Alpha = 0 };
            at[i] = last;
        }
        return any ? new PartTrack(at) : null;
    }
}
