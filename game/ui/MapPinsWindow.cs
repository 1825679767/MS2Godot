using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>The pins of the map the player is on, for its minimap and for the window that sets, names and removes them.</summary>
sealed class MapPinsWindow : IPinsHost
{
    public const string NodeName = "MapPinsLayer";
    public const string NoMinimap = "This map has no minimap.", OldMinimap = "The original minimap has no pins.", LeftMap = "You left this map.",
        NotHere = "Your place is not on the minimap.";

    /// <summary>The pins of the map the player is on, null without a minimap.</summary>
    public static MapPinsWindow Here;

    readonly MapPins pins;
    readonly int map;
    readonly MinimapController minimap;
    readonly Func<Vec3> place;
    bool left;

    public MapPinsWindow(ICharacterFolder folder, int map, MinimapController minimap, Func<Vec3> place)
    {
        (this.map, this.minimap, this.place) = (map, minimap, place);
        if (folder == null || minimap == null) return;
        pins = new MapPins(folder);
        var here = pins.Of(map);        // the file is read once for the map, then again after a change
        pins.Changed += _ => { here = pins.Of(map); minimap.PinsChanged(); };
        minimap.Pins = () => here;
        minimap.PinOpened = pin => Open(this, pin);
        minimap.PinAsked = at => { if (Pin(MapPins.FreeName(here), at) is { } why) Open(this, null, why); };
    }

    /// <summary>The window, from the options.</summary>
    public static OwnWindow Open() => Open(Here ?? new MapPinsWindow(null, 0, null, null));

    static OwnWindow Open(MapPinsWindow host, MapPin chosen = null, string refused = null) => OwnWindow.Open(NodeName, new PinsView(host, chosen, refused));

    public void Leave() => left = true;

    public string Refusal => left ? LeftMap : minimap == null ? NoMinimap : minimap.Native == null ? OldMinimap : pins == null ? MapPins.NoPlace : null;
    public bool HasMouse => !TouchOptions.Wanted(Settings.TouchMode, TouchDisplay.Device);

    public IReadOnlyList<MapPin> List() => pins?.Of(map) ?? Array.Empty<MapPin>();
    public string AddHere(string name) => Pin(name, place());
    public string Rename(MapPin pin, string name) => pins.Rename(map, pin, name);
    public void Remove(MapPin pin) => pins.Remove(map, pin);

    string Pin(string name, Vec3 at) => Refusal ?? (minimap.CanPin(at) ? pins.Add(map, name, at) : NotHere);
}
