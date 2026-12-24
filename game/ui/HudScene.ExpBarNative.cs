using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The exp bar and the prestige bar drawn by the engine (<see cref="Native.ExpBarCanvas"/>): like the minimap each has its movie or
/// none, and the option of the original's windows changes it while it is there. A bar whose movie file lacks a part stays the
/// original's; the other does not depend on it.
/// </summary>
public partial class HudScene
{
    /// <summary>The pictures of one of the two bars.</summary>
    sealed class ExpBarArt
    {
        public Native.NativeWindowArt Art;
        public Task<Native.NativeWindowArt> Started;
        public bool Broken;
    }

    readonly ExpBarArt expArt = new(), prestigeArt = new();
    ExpBarController expBarSide;
    UiModel expBarModel;

    ExpBarArt ExpArtOf(bool prestige) => prestige ? prestigeArt : expArt;

    static void AskExp(Native.NativePictures pics) => Native.ExpBarCanvas.Ask(pics, false);
    static void AskPrestige(Native.NativePictures pics) => Native.ExpBarCanvas.Ask(pics, true);

    /// <summary>Reads and lays out the bars' pictures beside the hud's load.</summary>
    void PrepareExpBarArt()
    {
        if (Settings.OriginalInventory || assets == null) return;
        foreach (bool prestige in new[] { false, true })
            if (ExpArtOf(prestige) is { Broken: false, Art: null } a)
                a.Started ??= Native.NativeWindowArt.Start(assets, Native.ExpBarCanvas.MovieOf(prestige), prestige ? AskPrestige : AskExp);
    }

    /// <summary>The bar's pictures, null while the original's bar is asked for or a part is missing.</summary>
    Native.NativeWindowArt ExpArt(bool prestige)
    {
        var a = ExpArtOf(prestige);
        if (Settings.OriginalInventory || a.Broken) return null;
        try { a.Art ??= Native.NativeWindowArt.Finish(a.Started, assets, Native.ExpBarCanvas.MovieOf(prestige), prestige ? AskPrestige : AskExp); }
        catch (Exception e) { RefuseExpArt(prestige, e.Message); }
        a.Started = null;
        if (a.Art?.Pictures.Broken is { } what) RefuseExpArt(prestige, string.Join(", ", a.Art.Pictures.Missing.DefaultIfEmpty(what)));
        return a.Art;
    }

    void RefuseExpArt(bool prestige, string what)
    {
        GD.PushWarning($"{(prestige ? "prestige bar" : "exp bar")}: the original bar is shown, the UI packs lack a part of the new one ({what})");
        var a = ExpArtOf(prestige);
        a.Art?.EndReads();
        a.Art = null;
        a.Broken = true;
    }

    /// <summary>The dialog of a bar: without a movie, or the movie.</summary>
    MovieDialog NewExpBar(bool prestige)
    {
        UiController c = prestige ? adventureBar : expBarSide;
        void Tell(Action<NativeExpBar> made)
        {
            if (prestige) adventureBar.NativeMade = made;
            else expBarSide.NativeMade = made;
        }
        Tell(null);
        var window = ScreenMode.PixelSize(GetWindow());
        if (ExpArt(prestige) is not { } art) return new MovieDialog(assets, c, expBarModel, window);
        var dialog = new MovieDialog(assets, c, expBarModel, window, native: NativeExpBar.NewHost(c));
        void Draw(NativeExpBar bar) => dialog.View.AddNative(bar.Root, () => new Native.ExpBarCanvas(bar, assets, art, dialog.View.ResolveImage, what =>
        {
            RefuseExpArt(prestige, what);
            if (IsInsideTree()) ShowExpBars();
        }));
        // the load has already made the bar; a load on the way makes it later
        Tell(Draw);
        if ((prestige ? adventureBar.Native : expBarSide.Native) is { } there) Draw(there);
        return dialog;
    }

    /// <summary>Changes the bars that are not the ones the option asks for.</summary>
    void ShowExpBars()
    {
        if (Changes(expBarMovie, expBarSide, false)) expBarMovie = expBarMovie.ReplacedBy(() => NewExpBar(false));
        if (Changes(adventureBarMovie, adventureBar, true)) adventureBarMovie = adventureBarMovie.ReplacedBy(() => NewExpBar(true));

        bool Changes(MovieDialog shown, UiController side, bool prestige) =>
            shown != null && IsInstanceValid(shown) && side != null && ExpArt(prestige) != null != (side.PartHost != null);
    }
}
