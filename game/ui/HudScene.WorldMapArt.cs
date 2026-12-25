using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// The world map's own art (Native.WorldMapCanvas), and which window opens over its controller.
public partial class HudScene
{
    Native.NativeWindowArt worldMapArt;     // kept from the first open for the next ones
    System.Threading.Tasks.Task<Native.NativeWindowArt> worldMapArtStarted;
    bool worldMapArtBroken;                 // the player's UI packs lack a part of the native window
    bool worldMapArtPhone;                  // it holds the map alone, for the page for fingers

    /// <summary>Starts to lay the pictures out on a worker, at the session's first open.</summary>
    void PrepareWorldMapArt()
    {
        if (worldMapArtPhone != WorldMapPhoneChosen)
        {
            worldMapArtPhone = !worldMapArtPhone;
            worldMapArt?.EndReads();
            (worldMapArt, worldMapArtStarted) = (null, null);
        }
        if (worldMapArt == null && worldMapArtStarted == null && !Settings.OriginalInventory && !worldMapArtBroken && assets != null)
            worldMapArtStarted = Native.NativeWindowArt.Start(assets, Native.WorldMapCanvas.Movie, WorldMapAsk);
    }

    /// <summary>The window's art; null when the movie's window is to open, because the player chose it or because their UI packs
    /// (own or damaged ones) lack something the native window draws.</summary>
    Native.NativeWindowArt WorldMapArt()
    {
        if (Settings.OriginalInventory || worldMapArtBroken) return null;
        try { worldMapArt ??= Native.NativeWindowArt.Finish(worldMapArtStarted, assets, Native.WorldMapCanvas.Movie, WorldMapAsk); }
        catch (Exception e) { RefuseWorldMapArt(e.Message); }
        worldMapArtStarted = null;
        if (worldMapArt?.Pictures.Broken is { } what) RefuseWorldMapArt(what);
        return worldMapArt;
    }

    Action<Native.NativePictures> WorldMapAsk => worldMapArtPhone ? Native.PhoneMapCanvas.Ask : Native.WorldMapCanvas.Ask;

    bool worldMapPhoneBroken;               // the page for fingers lacked a picture: the desktop's window opens instead

    bool WorldMapPhoneChosen => !worldMapPhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The page for fingers while it is open.</summary>
    Native.PhoneMapCanvas PhoneMapPage => WorldMapOpen ? worldMap.View?.Native as Native.PhoneMapCanvas : null;

    /// <summary>The map laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog OpenWorldMapPhone(WorldMapController c, UiModel model)
    {
        if (!WorldMapPhoneChosen) return null;
        string open = c.OpenValue;
        PrepareWorldMapArt();
        if (WorldMapArt() is not { } art || PhoneUi.For(assets, GetWindow(), PhoneMapWindow.LayoutWidth) is not { } set) return null;
        c.TilesQueued = null;
        var host = new PhoneMapHost(c, new PhoneMapWindow(set.Kit()));
        var m = new MovieDialog(assets, c, model, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneMapCanvas(host, assets, set, art, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"world map: the desktop's window opens, the phone's lacks a picture ({what})");
            worldMapPhoneBroken = true;
            if (worldMap == m && IsInsideTree()) OpenWorldMap(open);
        }));
        return m;
    }

    /// <summary>Lays the open page for fingers out for the screen as it is now, with the map where it was.</summary>
    void RelayoutPhoneMap()
    {
        if (PhoneMapPage?.Window is not { } was) return;
        var (shown, search, island, taxi, selected) = (was.Shown, was.Search, was.Map.ShownIsland, worldMapSide.TaxiMode, worldMapSide.SelectedField);
        OpenWorldMap(worldMapSide.MissionAttack ? "missionAttack" : null, worldMapSide.FieldMissionMode);
        if (taxi != 0) worldMapSide.SetTaxiMode(taxi);
        if (PhoneMapPage?.Window is not { } now) return;
        if (island >= 0 && island != now.Map.ShownIsland) now.Map.PickIsland(island);
        if (shown.Open && shown.Field != 0 && !now.Map.MissionMode) worldMapSide.ChooseAgain(shown.Field, true);
        else if (selected != 0) worldMapSide.ChooseAgain(selected, false);
        now.Shown = shown;
        now.Search = search;
    }

    void RefuseWorldMapArt(string what)
    {
        GD.PushWarning($"world map: the original window opens, the UI packs lack a part of the new one ({what})");
        worldMapArt?.EndReads();
        worldMapArt = null;
        worldMapArtBroken = true;
    }

    /// <summary>The window over the world map's controller: the one the player chose, read at each open. It opens anew when the native
    /// one turns out to lack a part.</summary>
    MovieDialog OpenWorldMapMovie(WorldMapController c, UiModel model)
    {
        if (OpenWorldMapPhone(c, model) is { } phone) return phone;
        PrepareWorldMapArt();
        string open = c.OpenValue;      // the load takes it
        var art = WorldMapArt();
        // a native window closed in this very frame is let go only with its nodes: the movie must not be laid out by it
        if (art == null) c.Native = null;
        var native = art == null ? null : new WorldMapWindowHost(c);
        // only the movie reads its fields' pictures ahead; the native map asks for them itself, the shown ones first
        c.TilesQueued = native == null ? ReadWorldMapTiles : null;
        var m = new MovieDialog(assets, c, model, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.WorldMapCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseWorldMapArt(what);
                if (worldMap == m && IsInsideTree()) OpenWorldMap(open);
            }));
        return m;
    }

    /// <summary>UIWorldMapDialog::vfunc_13's Enter (uiworldmapdialog.cpp:328): the key walk asks the top dialog before the chat's window, so with
    /// the map on top it goes to the map's search field; a chat field somebody writes in keeps it.</summary>
    bool WorldMapEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && !UiFocus.IsTyping && WorldMapOpen && !AnyChatInputActive()
        && ViewShown(worldMap) && DialogGates.IsTop(MovieDialog.Live, worldMapSide) && worldMapSide.EnterKey();

    /// <summary>The option was switched: an open map opens anew in the chosen form, in the mode it was in.</summary>
    void ShowWorldMap()
    {
        if (!WorldMapOpen || worldMapSide.Native != null == !Settings.OriginalInventory) return;
        int taxi = worldMapSide.TaxiMode;
        OpenWorldMap(worldMapSide.MissionAttack ? "missionAttack" : null, worldMapSide.FieldMissionMode);
        if (taxi != 0) worldMapSide.SetTaxiMode(taxi);
    }

    /// <summary>The tiles an open queued, read on a worker while the movie takes five a frame; the ones no frame took go at the close.</summary>
    void ReadWorldMapTiles(IReadOnlyList<string> images)
    {
        var entries = new List<string>(images.Count);
        foreach (var url in images) entries.Add(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(url));
        worldMapTileReads ??= new UiAssets.ImageReadAhead();
        assets.PrefetchImages(entries, worldMapTileReads);
    }
}
