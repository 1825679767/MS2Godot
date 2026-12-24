using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The minimap's native drawing (<see cref="Native.MinimapCanvas"/>) in place of its whole movie, and when the movie is
/// shown instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    // the size of the minimap's movie
    const double MinimapStageW = 1920, MinimapStageH = 1080;

    Native.NativeWindowArt minimapArt;
    Task<Native.NativeWindowArt> minimapArtStarted;
    bool minimapArtBroken;
    UiModel minimapModel;

    /// <summary>The minimap's pictures are flattened on a worker while the rest of the display is made.</summary>
    void PrepareMinimapArt()
    {
        if (!Settings.OriginalInventory && !minimapArtBroken && minimapArt == null && assets != null)
            minimapArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.MinimapCanvas.Movie, Native.MinimapCanvas.Ask);
    }

    /// <summary>The minimap's pictures, null when the movie is shown.</summary>
    Native.NativeWindowArt MinimapArt()
    {
        if (Settings.OriginalInventory || minimapArtBroken) return null;
        try { minimapArt ??= Native.NativeWindowArt.Finish(minimapArtStarted, assets, Native.MinimapCanvas.Movie, Native.MinimapCanvas.Ask); }
        catch (Exception e) { RefuseMinimapArt(e.Message); }
        minimapArtStarted = null;
        if (minimapArt?.Pictures.Broken is { } what) RefuseMinimapArt(string.Join(", ", minimapArt.Pictures.Missing.DefaultIfEmpty(what)));
        return minimapArt;
    }

    void RefuseMinimapArt(string what)
    {
        GD.PushWarning($"minimap: the original minimap is shown, the UI packs lack a part of the new one ({what})");
        minimapArt?.EndReads();
        minimapArt = null;
        minimapArtBroken = true;
    }

    /// <summary>The dialog of the minimap: without a movie, or the movie.</summary>
    MovieDialog NewMinimap()
    {
        var c = minimapSide;
        c.NativeMade = null;
        var window = ScreenMode.PixelSize(GetWindow());
        if (MinimapArt() is not { } art) return new MovieDialog(assets, c, minimapModel, window);
        c.NativeHasMark = icon => Native.MinimapCanvas.HasMark(art.Pictures, icon);
        var dialog = new MovieDialog(assets, c, minimapModel, window, native: new NativePartHost(c, MinimapStageW, MinimapStageH));
        // the load has already made the map; a load on the way makes it later
        c.NativeMade = map => DrawMinimap(dialog.View, map);
        if (c.Native != null) DrawMinimap(dialog.View, c.Native);
        return dialog;
    }

    void DrawMinimap(As3View view, NativeMinimap map)
    {
        var c = minimapSide;
        view.AddNative(map.Root, () =>
        {
            var canvas = new Native.MinimapCanvas(map, assets, minimapArt, view.ResolveImage, minimapModel.Tables.Locale == "NA", what =>
            {
                RefuseMinimapArt(what);
                if (IsInsideTree()) ShowMinimap();
            });
            c.NativeMarkBox = canvas.BoxOf;
            return canvas;
        });
    }

    /// <summary>Gives the minimap to the canvas or back to the movie, by the option; its size, zoom and marks stay.</summary>
    void ShowMinimap()
    {
        if (minimap == null || !IsInstanceValid(minimap) || minimapSide == null) return;
        if (MinimapArt() != null == (minimapSide.PartHost != null)) return;
        minimap = minimap.ReplacedBy(NewMinimap);
    }
}
