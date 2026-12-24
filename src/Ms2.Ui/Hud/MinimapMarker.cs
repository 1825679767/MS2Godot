using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The guide arrow of a mark that is beside the shown part of the map.</summary>
public enum MinimapGuide { None, Portal, Party, Quest, Player }

/// <summary>
/// A mark on the native minimap: what the movie makes a clip for (createEntity). <see cref="MinimapController"/> holds it where it
/// holds the movie's clip and sets the same few things on it; each one that really changes tells the map, once, what is to be drawn
/// again. Setting what it already has costs nothing.
/// </summary>
public sealed class MinimapMarker : AsObject
{
    /// <summary>What of a mark has to be drawn again.</summary>
    [Flags]
    public enum Changes { None = 0, Place = 1, Shown = 2, Picture = 4, Turn = 8, Text = 16 }

    /// <summary>The place given goes to the movie's own units, twentieths of a pixel.</summary>
    const double Unit = 20;

    readonly NativeMinimap map;
    double x, y, size;
    float turn;
    bool visible, alive;
    string icon, frame = "", rank;

    internal MinimapMarker(NativeMinimap map, AsClass type, string icon)
    {
        (this.map, this.icon) = (map, icon);
        Init(type);
    }

    /// <summary>The mark's picture in the movie's file is "minimap_entity_" and this.</summary>
    public string Icon { get => icon; internal set { if (icon != value) { icon = value; Tell(Changes.Picture); } } }

    /// <summary>The label of the picture's timeline it stands at; empty: its start.</summary>
    public string Frame { get => frame; internal set { value ??= ""; if (frame != value) { frame = value; Tell(Changes.Picture); } } }

    /// <summary>The number on a ranked player's mark.</summary>
    public string Rank { get => rank; internal set { if (rank != value) { rank = value; Tell(Changes.Picture); } } }

    /// <summary>The place on the field's picture, in its own pixels.</summary>
    public double X { get => x; internal set { value = Math.Truncate(value * Unit) / Unit; if (x != value) { x = value; Tell(Changes.Place); } } }
    public double Y { get => y; internal set { value = Math.Truncate(value * Unit) / Unit; if (y != value) { y = value; Tell(Changes.Place); } } }

    /// <summary>The width and height given to it, 0 for the picture's own.</summary>
    public double Size { get => size; internal set { if (size != value) { size = value; Tell(Changes.Place); } } }

    public bool Visible { get => visible; internal set { if (visible != value) { visible = value; Tell(Changes.Shown); } } }

    /// <summary>The own player's arrow: where it points, in degrees, and whether it shows.</summary>
    public float Turn { get => turn; internal set { if (turn != value) { turn = value; Tell(Changes.Turn); } } }
    public bool Alive { get => alive; internal set { if (alive != value) { alive = value; Tell(Changes.Turn); } } }

    /// <summary>The layer it is drawn in (<see cref="NativeMinimap.Layers"/>), -1 for a name the map has not: only its label shows then.</summary>
    public int Layer { get; internal set; } = -1;
    /// <summary>An npc of the field's own, drawn weaker.</summary>
    public bool Faded { get; internal set; }

    public string Text { get; internal set; } = "";
    public bool HasLabel { get; internal set; }
    public string GuideName { get; internal set; } = "";
    public bool ShowsGuide { get; internal set; }
    public MinimapGuide Guide { get; internal set; }
    /// <summary>The words at the guide arrow.</summary>
    public string GuideText => string.IsNullOrEmpty(GuideName) ? Text : GuideName;

    /// <summary>Asks for its tooltip and takes its click, null for a mark without either (UIMinimapEntity::BuildData's userFunction).</summary>
    public AsFunction UserFunction { get; internal set; }

    /// <summary>What is to be drawn again, and whether the mark is in the map's list of those.</summary>
    public Changes Changed { get; private set; }
    internal bool Listed;

    internal void Tell(Changes what)
    {
        Changed |= what;
        map.Tell(this, what);
    }

    /// <summary>What changed since the last call.</summary>
    public Changes TakeChanges()
    {
        var c = Changed;
        Changed = Changes.None;
        return c;
    }
}

/// <summary>The field's picture on the native minimap, held by the controller as the movie's clip of it.</summary>
public sealed class MinimapPicture : AsObject
{
    readonly NativeMinimap map;
    public string File { get; }
    public double Width { get; }
    public double Height { get; }

    internal MinimapPicture(NativeMinimap map, AsClass type, string file, double width, double height)
    {
        (this.map, File, Width, Height) = (map, file, width, height);
        Init(type);
    }

    /// <summary>Puts the picture's corner at a place of the window's map part.</summary>
    internal void Place(double x, double y) => map.PlaceField(x, y);
}
