using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The party frames' native drawing (<see cref="Native.PartyCanvas"/>) in place of their whole movie, and when the movie is
/// shown instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt partyArt;
    Task<Native.NativeWindowArt> partyArtStarted;
    bool partyArtBroken;
    bool partySwitching;                // the window goes from one form to the other: its unload does not end the party's window

    /// <summary>The frames' pictures are flattened on a worker while the HUD is made when the player is in a party already: the first
    /// frame shows them. Else they come after that frame (<see cref="PreparePartyWindowArt"/>).</summary>
    void PreparePartyArt()
    {
        if (!Settings.OriginalInventory && !partyArtBroken && partyArt == null && assets != null && (partyFixture || Ms2Godot.Net.LiveSession.Instance?.Party?.IsInParty == true))
            partyArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.PartyCanvas.Movie, Native.PartyCanvas.Ask);
    }

    /// <summary>The frames' pictures, on a worker before the first party.</summary>
    void PreparePartyWindowArt()
    {
        if (!Settings.OriginalInventory && !partyArtBroken && partyArt == null && assets != null)
            partyArtStarted ??= Native.NativeWindowArt.Start(assets, Native.PartyCanvas.Movie, Native.PartyCanvas.Ask);
    }

    /// <summary>The frames' pictures, null when the movie is shown.</summary>
    Native.NativeWindowArt PartyArt()
    {
        if (Settings.OriginalInventory || partyArtBroken) return null;
        try { partyArt ??= Native.NativeWindowArt.Finish(partyArtStarted, assets, Native.PartyCanvas.Movie, Native.PartyCanvas.Ask); }
        catch (Exception e) { RefusePartyArt(e.Message); }
        partyArtStarted = null;
        if (partyArt?.Pictures.Broken is { } what) RefusePartyArt(what);
        return partyArt;
    }

    void RefusePartyArt(string what)
    {
        GD.PushWarning($"party frames: the original frames are shown, the UI packs lack a part of the new ones ({what})");
        partyArt?.EndReads();
        partyArt = null;
        partyArtBroken = true;
    }

    /// <summary>The dialog of the party's window: without a movie, or the movie.</summary>
    MovieDialog NewPartyWindow(PartyController c)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (PartyArt() == null) return new MovieDialog(assets, c, menuModel, window);
        var dialog = new MovieDialog(assets, c, menuModel, window, native: NativeParty.NewHost(c));
        var view = dialog.View;
        view.AddNative(c.Part.Root, () => new Native.PartyCanvas(c.Part, assets, partyArt, view.ResolveImage, what =>
        {
            RefusePartyArt(what);
            if (IsInsideTree()) ShowParty();
        }));
        return dialog;
    }

    /// <summary>Gives the open party window to the canvas or back to the movie, by the option.</summary>
    void ShowParty()
    {
        if (!PartyWindowOpen || !IsInstanceValid(partyMovie)) return;
        if (PartyArt() != null == (party.PartHost != null)) return;
        partySwitching = true;
        try { partyMovie = partyMovie.ReplacedBy(() => NewPartyWindow(party)); }
        finally { partySwitching = false; }
    }
}
