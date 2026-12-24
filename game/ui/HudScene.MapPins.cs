using Ms2.Formats.Model;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The player's own pins on the minimap: kept per character and map (<see cref="MapPins"/>), set with shift+click or in
/// their window (<see cref="MapPinsWindow"/>).</summary>
public partial class HudScene
{
    MapPinsWindow mapPins;

    void WireMinimapPins(MinimapController c, int map)
    {
        EndMinimapPins();
        if (map <= 0) return;
        MapPinsWindow.Here = mapPins = new MapPinsWindow(CharacterFolder.ForChosen(), map, c, () => LocalMinimapPlayer().Item1);
    }

    /// <summary>The player leaves the map: its window can set nothing more.</summary>
    void EndMinimapPins()
    {
        if (mapPins == null) return;
        mapPins.Leave();
        if (ReferenceEquals(MapPinsWindow.Here, mapPins)) MapPinsWindow.Here = null;
        mapPins = null;
    }
}
