using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The party search's own windows (<see cref="Native.PartySearchCanvas"/>, <see cref="Native.PartyRegisterCanvas"/>), and when
/// the movies' open instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures partySearchArt = new(Native.PartySearchCanvas.Movie, Native.PartySearchCanvas.Ask),
        partyRegisterArt = new(Native.PartyRegisterCanvas.Movie, Native.PartyRegisterCanvas.Ask);

    bool partyPhoneBroken;      // the player's UI packs lack a picture that the phone's pages draw
    bool PartyPhoneChosen => !partyPhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The search for fingers while it is open, and the page a listing is made in.</summary>
    PhonePartySearchWindow PhonePartySearch => PartySearchOpen && partySearchMovie?.View?.Native is Native.PhonePartySearchCanvas c ? c.Window : null;
    PhonePartyRegisterWindow PhonePartyRegister => PartySearchRegisterOpen && partySearchRegisterMovie?.View?.Native is Native.PhonePartyRegisterCanvas c ? c.Window : null;

    bool SayInPhonePartySearch(string text) =>
        PhonePartyRegister is { } page && SayInPhone(partySearchRegisterMovie, page, text) || PhonePartySearch is { } open && SayInPhone(partySearchMovie, open, text);

    void PreparePartySearchArt()
    {
        if (PartyPhoneChosen) return;
        partySearchArt.Prepare(assets);
        partyRegisterArt.Prepare(assets);
    }

    void PartyPhoneFails(string what)
    {
        GD.PushWarning($"party search: the desktop's windows open, the UI packs lack a part of the phone's ({what})");
        partyPhoneBroken = true;
        ShowPartySearchWindows();
    }

    MovieDialog NewPhonePartySearchView(PartySearchDialogController c)
    {
        if (!PartyPhoneChosen || PhoneUi.For(assets, GetWindow(), PhonePartySearchWindow.LayoutWidth) is not { } set) return null;
        if (ChatLog != null) ChatLog.WhisperBegins = _ => { if (PhonePartySearch != null) partySearch.Close(); };      // the page covers the chat
        var host = new PhonePartySearchHost(c, new PhonePartySearchWindow(set.Kit()));
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhonePartySearchCanvas(host, assets, set, m.View.ResolveImage, what => { if (partySearchMovie == m && IsInsideTree()) PartyPhoneFails(what); }));
        return m;
    }

    MovieDialog NewPhonePartyRegisterView(PartySearchRegisterDialogController c)
    {
        if (!PartyPhoneChosen || PhoneUi.For(assets, GetWindow(), PhonePartyRegisterWindow.LayoutWidth) is not { } set) return null;
        var host = new PhonePartyRegisterHost(c, new PhonePartyRegisterWindow(set.Kit()));
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhonePartyRegisterCanvas(host, assets, set, m.View.ResolveImage, what => { if (partySearchRegisterMovie == m && IsInsideTree()) PartyPhoneFails(what); }));
        return m;
    }

    void RelayoutPhonePartySearch(Ms2.Ui.Phone.PhoneScreen? now = null)
    {
        if (PhonePartySearch is { } open && now?.Layout != open.M.Screen.Layout) ReplacePartySearch();
        if (PhonePartyRegister is { } page && now?.Layout != page.M.Screen.Layout) ReplacePartyRegister();
    }

    MovieDialog NewPartySearchView(PartySearchDialogController c)
    {
        c.Native = null;
        if (NewPhonePartySearchView(c) is { } phone) return phone;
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
        if (NewPhonePartyRegisterView(c) is { } phone) return phone;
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
