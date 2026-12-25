using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The phone form of the choice between the two enchants, under its controller.</summary>
public sealed class PhoneEnchantSelectHost : PhoneWindowHost
{
    public readonly PhoneEnchantSelectWindow Window;
    readonly EnchantSelectDialogController controller;

    public PhoneEnchantSelectHost(EnchantSelectDialogController controller, PhoneEnchantSelectWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Translate = Localize;
        window.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        window.Recommends = () => controller.Recommends;
        window.Picked = controller.OnTypeButtonClick;
        window.CloseAsked = controller.Close;
        controller.Native = window;
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
        Window.Closed();
    }
}
