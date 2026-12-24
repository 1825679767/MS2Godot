using System;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

// The boxes the engine draws (MessageBoxWindow, MessageBoxCanvas), beside the movie: MessageBoxController asks for each box which of
// the two draws it. The kinds the window does not know, and all of them when the player chose the original windows, stay with the movie.
public partial class MessageBoxLayer
{
    MessageBoxWindow window;
    MovieDialog native;      // made once the art is there, or at the first box when that comes earlier
    As3View nativeView;
    NativeWindowArt art;
    System.Threading.Tasks.Task<NativeWindowArt> artStarted;

    /// <summary>The drawn boxes' own stage, null until one opened: resized with <see cref="LayerMovie"/>.</summary>
    public static MovieDialog NativeLayer => instance != null && IsInstanceValid(instance) ? instance.native : null;

    /// <summary>What the drawn box shows and where its parts stand (checks).</summary>
    public static MessageBoxWindow NativeWindow => NativeLayer != null ? instance.window : null;

    void AddNative()
    {
        window = new MessageBoxWindow
        {
            CanDraw = NativeReady,
            Sizes = PhoneSizes,
            Refused = type => GD.Print($"message box: type 0x{type:x} opens in the original window, the new one does not draw it"),
        };
        controller.Native = window;
    }

    /// <summary>The boxes' pictures, on a worker once a field is drawn, and when they are there the window for them. A box before that
    /// makes both as it opens. Called each frame of the field.</summary>
    public void PrepareArt()
    {
        if (native != null || window == null || Settings.OriginalInventory) return;
        if (art == null && artStarted == null) artStarted = NativeWindowArt.Start(layerAssets, MessageBoxCanvas.Movie, MessageBoxCanvas.Ask);
        else if (ArtThere) NativeReady();
    }

    /// <summary>The window can be made without waiting for its pictures.</summary>
    bool ArtThere => native != null || art != null || artStarted is { IsCompleted: true };

    /// <summary>The player changed what draws the boxes: the one that is up changes over at once, to the original always, to the new window
    /// when that is ready. The boxes after it ask themselves.</summary>
    public static void DrawingChanged()
    {
        if (instance == null || !IsInstanceValid(instance) || instance.controller == null) return;
        if (instance.controller.DrawnNative || instance.ArtThere) instance.controller.ChooseForm();
    }

    MessageBoxWindow.PhoneSize PhoneSizes()
    {
        if (layerRoot == null || !PhoneUi.Chosen(layerRoot)) return null;
        var screen = PhoneUi.ScreenOf(layerRoot);
        return MessageBoxWindow.PhoneSize.For(screen, UiScale.For(new Vector2(screen.Width, screen.Height)));
    }

    /// <summary>Read for each box and when one of the options changes (<see cref="DrawingChanged"/>). The screen reader reads the fields and buttons of a
    /// movie, so with it on the boxes stay the movie's.</summary>
    bool NativeReady()
    {
        if (Settings.OriginalInventory || Settings.ScreenReader || layerRoot == null) return false;
        if (native != null) return true;
        try { art ??= NativeWindowArt.Finish(artStarted, layerAssets, MessageBoxCanvas.Movie, MessageBoxCanvas.Ask); }
        catch (Exception e) { RefuseNative(e.Message); return false; }
        artStarted = null;
        if (art.Pictures.Broken is { } what) { RefuseNative(what); return false; }

        var host = new MessageBoxWindowHost(controller, window);
        native = new MovieDialog(layerAssets, host.Controller, layerModel, ScreenMode.PixelSize(layerRoot), native: host) { DepthLayer = movie.DepthLayer };
        nativeView = native.View;
        nativeView.TakesKeys = () => Drawn && controller.DrawnNative;
        nativeView.LiveWhileHeld = () => !controller.HeldByConnection;
        nativeView.ShowNative(new MessageBoxCanvas(host, layerAssets, art, nativeView.ResolveImage, RefuseNative));
        AddChild(native);
        MoveChild(native, movie.GetIndex() + 1);     // under the banner of the exit box
        return true;
    }

    /// <summary>The player's UI packs lack a part of the drawn boxes: the movie has them from now on, also the one that is up.</summary>
    void RefuseNative(string what)
    {
        GD.PushWarning($"message box: the original boxes open, the UI packs lack a part of the new ones ({what})");
        controller.DropNative();
        art?.EndReads();
        art = null;
        artStarted = null;
        nativeView = null;
        native?.QueueFree();
        native = null;
        window = null;
    }

    /// <summary>The middle of the drawn box's button on the stage.</summary>
    Vector2? NativeButton(int n)
    {
        if (window.Laid?.Find(BoxItem.Button, n) is not { } b) return null;
        var (x, y) = window.PlaceOf(window.Current);
        return new Vector2((float)(x + (b.X + b.Width / 2) * window.Scale), (float)(y + (b.Y + b.Height / 2) * window.Scale));
    }
}
