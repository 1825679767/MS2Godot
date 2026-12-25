using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The party search's own windows (<see cref="Native.PartySearchCanvas"/>, <see cref="Native.PartyRegisterCanvas"/>), and when
/// the movies' open instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures partySearchArt = new(Native.PartySearchCanvas.Movie, Native.PartySearchCanvas.Ask),
        partyRegisterArt = new(Native.PartyRegisterCanvas.Movie, Native.PartyRegisterCanvas.Ask);

    void PreparePartySearchArt()
    {
        partySearchArt.Prepare(assets);
        partyRegisterArt.Prepare(assets);
    }

    MovieDialog NewPartySearchView(PartySearchDialogController c)
    {
        c.Native = null;
        var art = partySearchArt.Finish(assets);
        var native = art == null ? null : new PartySearchWindowHost(c);
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.PartySearchCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                partySearchArt.Refuse(what);
                if (partySearchMovie == m && IsInsideTree()) ReplacePartySearch();
            }));
        return m;
    }

    MovieDialog NewPartyRegisterView(PartySearchRegisterDialogController c)
    {
        c.Native = null;
        var art = partyRegisterArt.Finish(assets);
        var native = art == null ? null : new PartyRegisterWindowHost(c);
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.PartyRegisterCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                partyRegisterArt.Refuse(what);
                if (partySearchRegisterMovie == m && IsInsideTree()) ReplacePartyRegister();
            }));
        return m;
    }

    /// <summary>The open search in the form that is chosen now: the sort, the text and the listings go on in it.</summary>
    void ReplacePartySearch()
    {
        partySearch.ShowAgain();
        partySearchMovie = partySearchMovie.ReplacedBy(() => NewPartySearchView(partySearch));
    }

    void ReplacePartyRegister()
    {
        partySearchRegister.KeepTyped();
        partySearchRegisterMovie = partySearchRegisterMovie.ReplacedBy(() => NewPartyRegisterView(partySearchRegister));
    }

    void ShowPartySearchWindows()
    {
        if (PartySearchOpen && partySearchMovie != null) ReplacePartySearch();
        if (PartySearchRegisterOpen && partySearchRegisterMovie != null) ReplacePartyRegister();
    }
}
