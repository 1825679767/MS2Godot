using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The black market's own drawing (<see cref="Native.BlackMarketCanvas"/>), and when the movie's window opens instead: with the
/// option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt marketArt;                 // kept from the first open for the next ones
    Task<Native.NativeWindowArt> marketArtStarted;
    bool marketArtBroken;
    BlackMarketWindowState.Filled marketFilled;       // what was filled in while the original window stands in its place

    /// <summary>Lays the pictures out on a worker, so the first open only draws.</summary>
    void PrepareMarketArt()
    {
        if (marketArt == null && marketArtStarted == null && !marketArtBroken && !Settings.OriginalInventory && assets != null)
            marketArtStarted = Native.NativeWindowArt.Start(assets, Native.BlackMarketCanvas.Movie, Native.BlackMarketCanvas.Ask);
    }

    /// <summary>Null when the movie's window is to open.</summary>
    Native.NativeWindowArt MarketArt()
    {
        if (Settings.OriginalInventory || marketArtBroken) return null;
        try { marketArt ??= Native.NativeWindowArt.Finish(marketArtStarted, assets, Native.BlackMarketCanvas.Movie, Native.BlackMarketCanvas.Ask); }
        catch (Exception e) { RefuseMarketArt(e.Message); }
        marketArtStarted = null;
        if (marketArt?.Pictures.Broken is { } what) RefuseMarketArt(what);
        return marketArt;
    }

    void RefuseMarketArt(string what)
    {
        GD.PushWarning($"black market: the original window opens, the UI packs lack a part of the new one ({what})");
        marketArt?.EndReads();
        marketArt = null;
        marketArtBroken = true;
    }

    MovieDialog NewMarketView(BlackMarketDialogController c)
    {
        c.Native = null;
        if (PhoneMarketSet() is { } set) return NewPhoneMarketView(c, set);
        var art = MarketArt();
        var native = art == null ? null : new BlackMarketWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.BlackMarketCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseMarketArt(what);
                if (blackMarketMovie == m && IsInsideTree()) ReplaceMarket();
            }));
        return m;
    }

    void ShowMarketView()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        blackMarketMovie = NewMarketView(blackMarket);
        GD.Print($"black market: load={blackMarketMovie.Loaded} in {sw.ElapsedMilliseconds} ms");
        uiRoot.AddChild(blackMarketMovie);
        if (blackMarketMovie.Loaded) blackMarket.Opened();
    }

    /// <summary>The open window in the form that is chosen now, on the same page.</summary>
    void ShowMarketWindow() { if (BlackMarketOpen && blackMarketMovie != null) ReplaceMarket(); }

    void ReplaceMarket()
    {
        // the movie does not tell what is filled in: what the drawn window had last stands there again
        var filled = (blackMarket.Native as BlackMarketWindowState)?.Fill ?? marketFilled;
        var phone = PhoneMarket;
        blackMarket.BeforeReplaced();
        DropMarketView();
        ShowMarketView();
        PhoneMarket?.ReadyBag();       // what lay on the counter is looked for in it
        if (blackMarket.Native is BlackMarketWindowState next) next.Fill = filled;
        if (phone != null) PhoneMarket?.Follow(phone);
        marketFilled = filled;
    }

    void DropMarketView()
    {
        if (blackMarketMovie is not { } m) return;
        blackMarketMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }
}
