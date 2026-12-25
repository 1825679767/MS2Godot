using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The phone form of the choice of the guild's house, over <see cref="GuildHouseUpgradeDialogController"/>.</summary>
public sealed class PhoneGuildHouseHost : PhoneWindowHost
{
    public readonly PhoneGuildHouseWindow Window;
    readonly GuildHouseUpgradeDialogController controller;

    public PhoneGuildHouseHost(GuildHouseUpgradeDialogController controller, PhoneGuildHouseWindow window)
        : base(controller.Movie, window, GuildWindowHost.StageWidth, GuildWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Translate = Localize;
        window.CloseAsked = () => Send("onCloseDialog");
        window.Model.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        controller.Native = window.Model;
    }

    /// <summary>Without the window the controller is as after its movie's unload.</summary>
    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
        Window.Closed();
    }
}
