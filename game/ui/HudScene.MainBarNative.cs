using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The main bar drawn by the engine: the values and the mount's bar (<see cref="Native.MainInfoCanvas"/>), the slots
/// (<see cref="Native.SlotRow"/>), the buttons (<see cref="Native.MainBarCanvas"/>) and the gamepad's pictures
/// (<see cref="Native.PadCanvas"/>). Like the exp bars it has its movie or none, and the option of the original's windows changes it
/// while it is there. The own buffs stand in it, so without their pictures it stays the original's too.
/// </summary>
public partial class HudScene
{
    Native.NativeWindowArt mainBarArt;
    Task<Native.NativeWindowArt> mainBarArtStarted;
    bool mainBarArtBroken;

    static void AskMainBar(Native.NativePictures pics)
    {
        Native.MainInfoCanvas.Ask(pics);
        Native.SlotRow.Ask(pics);
        Native.MainBarCanvas.Ask(pics);
        Native.PadCanvas.Ask(pics);
    }

    /// <summary>Reads and lays out the bar's pictures beside the hud's load.</summary>
    void PrepareMainBarArt()
    {
        if (!Settings.OriginalInventory && !mainBarArtBroken && mainBarArt == null && assets != null)
            mainBarArtStarted ??= Native.NativeWindowArt.Start(assets, Native.MainInfoCanvas.Movie, AskMainBar);
    }

    /// <summary>The bar's pictures, null while the original's bar is asked for or a part is missing.</summary>
    Native.NativeWindowArt MainBarArt()
    {
        if (Settings.OriginalInventory || mainBarArtBroken || BuffArt() == null) return null;
        try { mainBarArt ??= Native.NativeWindowArt.Finish(mainBarArtStarted, assets, Native.MainInfoCanvas.Movie, AskMainBar); }
        catch (Exception e) { RefuseMainBarArt(e.Message); }
        mainBarArtStarted = null;
        if (mainBarArt?.Pictures.Broken is { } what)
            RefuseMainBarArt(string.Join(", ", mainBarArt.Pictures.Missing.DefaultIfEmpty(what)));
        return mainBarArt;
    }

    void RefuseMainBarArt(string what)
    {
        GD.PushWarning($"main bar: the original bar is shown, the UI packs lack a part of the new one ({what})");
        mainBarArt?.EndReads();
        mainBarArt = null;
        mainBarArtBroken = true;
    }

    /// <summary>The dialog of the main bar: without a movie, or the movie. What stands in it is given to it after
    /// (<see cref="ShowMainBar"/>): during the load the field still names the bar before.</summary>
    MovieDialog NewMainBar()
    {
        playerInfo.BuffStripChanged = null;
        playerInfo.NativeBuffs = BuffArt() != null;     // the load makes the buffs' icons in the form that is drawn
        var window = ScreenMode.PixelSize(GetWindow());
        var art = MainBarArt();
        var host = art == null ? null : NativeMainBarHost.Of(playerInfo, new Native.PicturePlaces(art.Pictures));
        if (art != null && host == null) RefuseMainBarArt("a place");
        if (host == null) return new MovieDialog(assets, playerInfo, hudModel, window);
        playerInfo.IconFont = Native.BuffStripCanvas.FontOf(buffArt.Pictures);
        var dialog = new MovieDialog(assets, playerInfo, hudModel, window, native: host);
        var bar = playerInfo.Native;
        void Missing(string what)
        {
            RefuseMainBarArt(what);
            if (IsInsideTree()) ShowMainBar();
        }
        var view = dialog.View;
        view.AddNative(bar.Info.Root, () => new Native.MainInfoCanvas(bar.Info, assets, art, view.ResolveImage, Missing));
        view.AddNative(host.PadUnder, () => new Native.PadCanvas(bar.Pad, over: false, assets, art, view.ResolveImage, Missing));
        view.AddNative(host.Row, () => new Native.SlotRow(bar.Slots.Row, assets, art, view.ResolveImage, Missing));
        view.AddNative(bar.Controls.Root, () => new Native.MainBarCanvas(bar.Controls, assets, art, view.ResolveImage, Missing));
        view.AddNative(host.PadOver, () => new Native.PadCanvas(bar.Pad, over: true, assets, art, view.ResolveImage, Missing));
        host.DragStarted = (sprite, slot) => view.AddNative(sprite, () => new Native.DragIcon(slot.Look, view.ResolveImage));
        host.DragEnded = view.RemoveNative;
        return dialog;
    }

    /// <summary>Changes the main bar when it is not the one the option asks for. Its buffs, mode, page and hide reasons stay.</summary>
    void ShowMainBar()
    {
        if (playerInfoMovie == null || !IsInstanceValid(playerInfoMovie) || playerInfo == null) return;
        if (MainBarArt() != null == (playerInfo.PartHost != null)) return;
        playerInfoMovie = playerInfoMovie.ReplacedBy(NewMainBar);
        RideeAvatarLookup(playerInfoMovie);
        ShowBuffs();
        if (quickSlotFeedbackOverlay != null) NewQuickSlotOverlay();        // the one before went with its bar
    }
}
