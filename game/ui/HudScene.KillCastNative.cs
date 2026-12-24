using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The native drawing of the kill counter (<see cref="Native.KillCountCanvas"/>) and of the cast bar
/// (<see cref="Native.CastBarCanvas"/>) in place of their whole movies, and when the movies are shown instead: with the option
/// "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt killCountArt, castBarArt;
    Task<Native.NativeWindowArt> killCountArtStarted, castBarArtStarted;
    bool killCountArtBroken, castBarArtBroken;

    /// <summary>The pictures of both are flattened on a worker while the rest of the display is made.</summary>
    void PrepareKillCastArt()
    {
        if (Settings.OriginalInventory || assets == null) return;
        if (!killCountArtBroken && killCountArt == null) killCountArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.KillCountCanvas.Movie, Native.KillCountCanvas.Ask);
        if (!castBarArtBroken && castBarArt == null) castBarArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.CastBarCanvas.Movie, Native.CastBarCanvas.Ask);
    }

    /// <summary>A part's pictures, null when the movie is shown.</summary>
    Native.NativeWindowArt PartArt(ref Native.NativeWindowArt art, ref Task<Native.NativeWindowArt> started, ref bool broken, string movie, Action<Native.NativePictures> ask, string part)
    {
        if (Settings.OriginalInventory || broken) return null;
        try { art ??= Native.NativeWindowArt.Finish(started, assets, movie, ask); }
        catch (Exception e) { RefusePart(ref art, ref broken, part, e.Message); }
        started = null;
        if (art?.Pictures.Broken is { } what) RefusePart(ref art, ref broken, part, what);
        return art;
    }

    static void RefusePart(ref Native.NativeWindowArt art, ref bool broken, string part, string what)
    {
        GD.PushWarning($"{part}: the original one is shown, the UI packs lack a part of the new one ({what})");
        art?.EndReads();
        art = null;
        broken = true;
    }

    Native.NativeWindowArt KillCountArt() =>
        PartArt(ref killCountArt, ref killCountArtStarted, ref killCountArtBroken, Native.KillCountCanvas.Movie, Native.KillCountCanvas.Ask, "kill counter");

    Native.NativeWindowArt CastBarArt() =>
        PartArt(ref castBarArt, ref castBarArtStarted, ref castBarArtBroken, Native.CastBarCanvas.Movie, Native.CastBarCanvas.Ask, "cast bar");

    /// <summary>The dialog of the kill counter: without a movie, or the movie.</summary>
    MovieDialog NewKillCount()
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (KillCountArt() == null) return new MovieDialog(assets, KillCount, NewModel(), window);
        var dialog = new MovieDialog(assets, KillCount, NewModel(), window, native: NativeKillCount.NewHost(KillCount));
        var part = KillCount.Counter;
        dialog.View.AddNative(part.Root, () => new Native.KillCountCanvas(part, assets, killCountArt, dialog.View.ResolveImage, what =>
        {
            RefusePart(ref killCountArt, ref killCountArtBroken, "kill counter", what);
            if (IsInsideTree()) ShowKillCount();
        }));
        return dialog;
    }

    /// <summary>The dialog of the cast bar: without a movie, or the movie.</summary>
    MovieDialog NewCastBar()
    {
        var window = ScreenMode.PixelSize(GetWindow());
        CastingBar.Western = hudModel.Tables.Locale == "NA";        // the files the movie would be from, whichever server is played on
        if (CastBarArt() == null) return new MovieDialog(assets, CastingBar, NewModel(), window);
        var dialog = new MovieDialog(assets, CastingBar, NewModel(), window, native: NativeCastBar.NewHost(CastingBar));
        var part = CastingBar.Bar;
        dialog.View.AddNative(part.Root, () => new Native.CastBarCanvas(part, assets, castBarArt, dialog.View.ResolveImage, what =>
        {
            RefusePart(ref castBarArt, ref castBarArtBroken, "cast bar", what);
            if (IsInsideTree()) ShowCastBar();
        }));
        return dialog;
    }

    /// <summary>Gives the counter to the canvas or back to the movie, by the option; a combo that is shown stays.</summary>
    void ShowKillCount()
    {
        if (killCount == null || !IsInstanceValid(killCount)) return;
        if (KillCountArt() != null == (KillCount.PartHost != null)) return;
        killCount = killCount.ReplacedBy(NewKillCount);
    }

    /// <summary>Gives the cast bar to the canvas or back to the movie, by the option; a cast that runs goes on.</summary>
    void ShowCastBar()
    {
        if (castingBar == null || !IsInstanceValid(castingBar)) return;
        if (CastBarArt() != null == (CastingBar.PartHost != null)) return;
        castingBar = castingBar.ReplacedBy(NewCastBar);
    }
}
