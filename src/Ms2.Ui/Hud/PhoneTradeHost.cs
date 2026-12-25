using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The phone's trade page on the stage of the dialogs. What it reports reaches <see cref="TradeDialogController"/> as the
/// movie's callbacks do, so its rules and packets are the same ones as with a mouse.</summary>
public sealed class PhoneTradeHost : PhoneWindowHost
{
    public readonly PhonePlayerTradeWindow Window;
    readonly TradeDialogController controller;

    public PhoneTradeHost(TradeDialogController controller, PhonePlayerTradeWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var trade = window.Trade;
        trade.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        trade.Report = (name, args) => Send(name, args);
        trade.SlotMembers = controller.BuildSlotMembers;
        trade.ItemAt = (mine, slot) => controller.TradeSlotItem(TradeDialogController.SlotName(mine, slot))?.Uid ?? 0;
        trade.MesoTyped = controller.MesoTyped;
        trade.MesoDone = controller.OnMesoInputFocusLost;
        trade.OwnedChanged = window.SetOwned;
        trade.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        window.Translate = Localize;
        controller.Native = trade;
    }

    public override void Release()
    {
        if (controller.Native == Window.Trade) controller.Native = null;
        Window.Closed();
    }
}
