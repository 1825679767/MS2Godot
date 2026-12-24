using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Tests;

/// <summary>The places of a clip's parts, read off the clip itself as the loaded movie makes it: each frame is shown once and the
/// part looked at. The engine's side reads the same places from the layout data.</summary>
sealed class MoviePlaces(UiHost h) : IPartPlaces
{
    readonly Dictionary<string, AsMovieClip> clips = new();

    AsMovieClip Clip(string symbol)
    {
        if (clips.TryGetValue(symbol, out var c)) return c;
        if (symbol.LastIndexOf('/') is > 0 and var cut)
            return clips[symbol] = Clip(symbol[..cut]) is { } outer ? h.Child(symbol[(cut + 1)..], outer) as AsMovieClip : null;
        try { c = h.RT.Construct(h.RT.GetClass(symbol), Array.Empty<object>()) as AsMovieClip; }
        catch (Exception) { c = null; }   // the movie has no such class
        return clips[symbol] = c;
    }

    public int Frames(string symbol) => Clip(symbol) is { } c ? Convert.ToInt32(h.Get(c, "totalFrames")) : 0;

    public PartPlace? At(string symbol, string part, int frame)
    {
        if (Clip(symbol) is not { } c) return null;
        h.Invoke(c, "gotoAndStop", frame + 1);
        return h.Child(part, c) is AsDisplayObject o
            ? new PartPlace(o.x, o.y, o.scaleX, o.scaleY, o.visible ? o.alpha : 0) : null;
    }
}
