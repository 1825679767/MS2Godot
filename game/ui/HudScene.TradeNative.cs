using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The trade window's own drawing (<see cref="Native.TradeCanvas"/>), and when the movie's window opens instead: with the
/// option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures tradeArt = new(Native.TradeCanvas.Movie, Native.TradeCanvas.Ask);

    void PrepareTradeArt() => tradeArt.Prepare(assets);

    MovieDialog NewTradeView(TradeDialogController c)
    {
        c.Native = null;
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
    }

    bool TradeEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && !UiFocus.IsTyping && TradeOpen
        && ViewShown(tradeMovie) && !AnyChatInputActive() && trade.EnterKey();

    void ShowTradeWindow()
    {
        if (TradeOpen && tradeMovie != null) ReplaceTrade();
    }
}
