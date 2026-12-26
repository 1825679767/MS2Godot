using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// The black market on a phone (PhoneMarketWindow); it sells from the bag inside it, as the phone's shop does.
public partial class HudScene
{
    bool marketPhoneBroken;              // the player's UI packs lack a picture that it draws

    /// <summary>What the phone's market is made of when it is the one to open now, else null.</summary>
    PhoneSet PhoneMarketSet() => !marketPhoneBroken && assets != null && PhoneUi.Chosen(GetWindow())
        ? PhoneUi.For(assets, GetWindow(), PhoneMarketWindow.LayoutWidth) : null;

    /// <summary>The market for fingers while it is open.</summary>
    PhoneMarketWindow PhoneMarket => BlackMarketOpen && blackMarketMovie?.View?.Native is Native.PhoneMarketCanvas c ? c.Window : null;

    MovieDialog NewPhoneMarketView(BlackMarketDialogController c, PhoneSet set)
    {
        // the bag is inside the market: the one that covers the screen would only lie under it
        if (phoneBag != null && inventory is { IsClosed: false } under) under.CloseAtOnce();
        var win = new PhoneMarketWindow(set.Kit(), c);
        win.OpenBag = () => ShowShopBag(CreateShopBag(), win);
        win.ShutBag = () => ShutShopBag(win);
        var host = new PhoneMarketHost(c, win);
        win.SearchMoved = host.PlaceSearch;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View.ShowNative(new Native.PhoneMarketCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"black market: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
            marketPhoneBroken = true;
            if (blackMarketMovie == m && IsInsideTree()) ReplaceMarket();
        }));
        return m;
    }

    /// <summary>Lays the open market out for the screen as it is now, with what was filled in.</summary>
    void RelayoutPhoneMarket()
    {
        if (PhoneMarket == null) return;
        if (blackMarket.CloseRuns) { blackMarket.CloseAtOnce(); return; }
        ReplaceMarket();
    }
}
