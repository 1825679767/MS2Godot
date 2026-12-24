namespace Ms2.Ui.Hud;

/// <summary>
/// The window <see cref="WorldMapController"/> drives when the world map is not its movie: what the controller otherwise sets on the
/// movie's objects. The controller keeps the fields, the rules, the prices and the packets; the window only shows them and reports
/// input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface IWorldMapWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;
    /// <summary>The stage the window stands on, before it is placed: one that is larger than the stage is drawn smaller.</summary>
    void FitTo(double stageW, double stageH);
    /// <summary>How much smaller it is drawn, 1 for its own size.</summary>
    double Fit { get; }
    /// <summary>The place nearest to another at which the whole window is on the stage.</summary>
    (double X, double Y) Inside(double x, double y, double stageW, double stageH);

    /// <summary>The islands there are, and the one the world button goes back to; the window keeps the latter while it is open.</summary>
    void SetIslands(bool second, int island);
    int Island { get; }
    /// <summary>Whether a zoom step glides.</summary>
    bool ZoomGlide { get; set; }
    /// <summary>A gliding zoom ends at its step at once.</summary>
    void SettleZoom();
    /// <summary>The own place's name, which the button that brings it into view explains itself with.</summary>
    void SetPlace(string name);

    /// <summary>A world with its fields is about to come: the bounds of its fields on the grid, the radio button and the tickets.</summary>
    void Begin(int world, int mode, int tickets, int advancedTickets, int minX, int maxX, int minY);
    /// <summary>A field with all that stands on it, in any order.</summary>
    void AddField(IReadOnlyDictionary<string, object> field);
    /// <summary>The radio button's part of a field, which is told by its number in the world.</summary>
    void UpdateField(IReadOnlyDictionary<string, object> part);
    /// <summary>All fields of the world were given.</summary>
    void Complete();
    /// <summary>Brings a field into view and marks it as the shown one.</summary>
    void Focus(int gridX, int gridY, int gridZ, int size);

    /// <summary>What the list beside the map holds: a field's details, a search's finds or a field's goals.</summary>
    void SetDetails(IReadOnlyDictionary<string, object> details);
    string SearchText { get; set; }
    bool SearchFocused { get; }
    /// <summary>The search field takes or loses the keys.</summary>
    void FocusSearch(bool on);
    /// <summary>Escape inside the window: true when it left something of its own, a menu or the panel over the map, and stays open.</summary>
    bool LeaveSearch() => false;

    /// <summary>The exploration panel; a key that is missing stays as it is.</summary>
    void SetMissions(IReadOnlyDictionary<string, object> missions);
    void SetMissionMode(bool on);
    /// <summary>The map was opened to choose where the sky fortress attacks: how often it still can.</summary>
    void SetMissionAttack(int remaining);
    /// <summary>The view follows the sky fortress.</summary>
    void SetSkyFortress(bool followed);
    /// <summary>The two filters of the settings.</summary>
    void SetFilters(bool properQuests, bool properDungeons);
}
