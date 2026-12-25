using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The trade window's own drawing (<see cref="Native.TradeCanvas"/>), and when the movie's window opens instead: with the
/// option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures tradeArt = new(Native.TradeCanvas.Movie, Native.TradeCanvas.Ask);

    void PrepareTradeArt() { if (!TradePhoneChosen) tradeArt.Prepare(assets); }

    bool tradePhoneBroken;      // the player's UI packs lack a picture that the phone's page draws
    bool TradePhoneChosen => !tradePhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The trade for fingers while it is open.</summary>
    PhonePlayerTradeWindow PhoneTrade => TradeOpen && tradeMovie?.View?.Native is Native.PhoneTradeCanvas c ? c.Window : null;

    bool SayInPhoneTrade(string text) => PhoneTrade is { } open && SayInPhone(tradeMovie, open, text);

    MovieDialog NewPhoneTradeView(TradeDialogController c)
    {
        if (!TradePhoneChosen || PhoneUi.For(assets, GetWindow(), PhonePlayerTradeWindow.LayoutWidth) is not { } set) return null;
        // the bag is inside the page: the one that covers the screen would only lie under it
        if (phoneBag != null && inventory is { IsClosed: false } under) under.CloseAtOnce();
        var win = new PhonePlayerTradeWindow(set.Kit(), c);
        win.OpenBag = () => ShowShopBag(CreateShopBag(), win);
        win.ShutBag = () => { if (win.Bag is { } bag && inventory == bag.Controller && !inventory.IsClosed) inventory.CloseAtOnce(); };
        var host = new PhoneTradeHost(c, win);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneTradeCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"trade: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
            tradePhoneBroken = true;
            if (tradeMovie == m && IsInsideTree()) ReplaceTrade();
        }));
        return m;
    }

    void RelayoutPhoneTrade(Ms2.Ui.Phone.PhoneScreen? now = null)
    {
        if (PhoneTrade is { } open && now?.Layout != open.M.Screen.Layout) ReplaceTrade();
    }

    /// <summary>The bag beside the trade, or inside the phone's page.</summary>
    void ShowTradeBag()
    {
        if (PhoneTrade is { } page) page.OpenBag();
        else trade?.PlaceBesideInventory();
    }

    MovieDialog NewTradeView(TradeDialogController c)
    {
        c.Native = null;
        if (NewPhoneTradeView(c) is { } phone) return phone;
        var art = tradeArt.Finish(assets);
        var native = art == null ? null : new TradeWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.TradeCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                tradeArt.Refuse(what);
                if (tradeMovie == m && IsInsideTree()) ReplaceTrade();
            }));
        return m;
    }

    /// <summary>The open trade in the form that is chosen now, with both offers and locks as they are.</summary>
    void ReplaceTrade()
    {
        var was = trade.TakeShown();
        tradeMovie = tradeMovie.ReplacedBy(() => NewTradeView(trade));
        trade.ShowAgain(was);
        if (PhoneTrade is { } page) page.OpenBag();
    }

    bool TradeEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && !UiFocus.IsTyping && TradeOpen
        && ViewShown(tradeMovie) && !AnyChatInputActive() && trade.EnterKey();

    void ShowTradeWindow()
    {
        if (TradeOpen && tradeMovie != null) ReplaceTrade();
    }
}
