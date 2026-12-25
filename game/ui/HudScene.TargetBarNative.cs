using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The target bar's native drawing (<see cref="Native.TargetBarCanvas"/>) in place of its whole movie, and when the movie is
/// shown instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt targetBarArt;
    Task<Native.NativeWindowArt> targetBarArtStarted;
    bool targetBarArtBroken;

    /// <summary>The bar's pictures are flattened on a worker while the rest of the display is made.</summary>
    void PrepareTargetBarArt()
    {
        if (!Settings.OriginalInventory && !targetBarArtBroken && targetBarArt == null && assets != null)
            targetBarArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.TargetBarCanvas.Movie, Native.TargetBarCanvas.Ask);
    }

    /// <summary>The bar's pictures, null when the movie is shown. The effects over the bar are drawn with the own buffs' pictures,
    /// so without those the bar is the movie's too.</summary>
    Native.NativeWindowArt TargetBarArt()
    {
        if (Settings.OriginalInventory || targetBarArtBroken || BuffArt() == null) return null;
        try { targetBarArt ??= Native.NativeWindowArt.Finish(targetBarArtStarted, assets, Native.TargetBarCanvas.Movie, Native.TargetBarCanvas.Ask); }
        catch (Exception e) { RefuseTargetBarArt(e.Message); }
        targetBarArtStarted = null;
        if (targetBarArt?.Pictures.Broken is { } what) RefuseTargetBarArt(what);
        return targetBarArt;
    }

    void RefuseTargetBarArt(string what)
    {
        GD.PushWarning($"target bar: the original bar is shown, the UI packs lack a part of the new one ({what})");
        targetBarArt?.EndReads();
        targetBarArt = null;
        targetBarArtBroken = true;
    }

    /// <summary>The dialog of the target bar: without a movie, or the movie.</summary>
    MovieDialog NewTargetBar()
    {
        TargetBar.BarMade = null;
        var window = ScreenMode.PixelSize(GetWindow());
        if (TargetBarArt() == null) return new MovieDialog(assets, TargetBar, NewModel(), window);
        TargetBar.IconFont = Native.BuffStripCanvas.FontOf(buffArt.Pictures);
        var dialog = new MovieDialog(assets, TargetBar, NewModel(), window, native: NativeTargetBar.NewHost(TargetBar));
        // the load has already brought back the bar of a target that was shown
        TargetBar.BarMade = bar => DrawTargetBar(dialog.View, bar);
        foreach (var bar in TargetBar.Bars) DrawTargetBar(dialog.View, bar);
        return dialog;
    }

    void DrawTargetBar(As3View view, NativeTargetBar bar)
    {
        view.AddNative(bar.Root, () => new Native.TargetBarCanvas(bar, assets, targetBarArt, view.ResolveImage, what =>
        {
            RefuseTargetBarArt(what);
            if (IsInsideTree()) ShowTargetBar();
        }));
        view.AddNative(bar.Strip.Root, () => new Native.BuffStripCanvas(bar.Strip, assets, buffArt, view.ResolveImage, what =>
        {
            RefuseBuffArt(what);
            if (IsInsideTree()) ShowNativeParts();
        }));
    }

    /// <summary>Gives the target bar to the canvas or back to the movie, by the option; its target and effects stay.</summary>
    void ShowTargetBar()
    {
        if (targetBar == null || !IsInstanceValid(targetBar)) return;
        if (TargetBarArt() != null == (TargetBar.PartHost != null)) return;
        targetBar = targetBar.ReplacedBy(NewTargetBar);
    }

    /// <summary>The option was switched, or a part's pictures are missing: every part that has both forms.</summary>
    void ShowNativeParts()
    {
        ShowMainBar();      // first: the own buffs' icons are in it
        ShowBuffs();
        ShowTargetBar();
        ShowKillCount();
        ShowCastBar();
        ShowChat();
        ShowMinimap();
        ShowExpBars();
        ShowParty();
        ShowQuestGuide();
        ShowCommunityAsChosen();
        ShowMailWindows();
        ShowGuildWindow();
        ShowGuildHouseWindow();
        ShowTradeWindow();
        ShowPartySearchWindows();
        ShowWorldMap();
        optionView?.DrawingChanged();
        ShowEnchantWindow();
        ShowMarketWindow();
    }
}
