using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone mailbox on the stage of the dialogs. What it reports reaches <see cref="MailListController"/> as the movie's callbacks do, so
/// its rules and its packets are the same ones as with a mouse.
/// </summary>
public sealed class PhoneMailHost : PhoneWindowHost
{
    public readonly PhoneMailWindow Window;
    readonly MailListController controller;

    public PhoneMailHost(MailListController controller, PhoneMailWindow window)
        : base(controller.Movie, window, MailWindowHost.StageWidth, MailWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var mail = window.Mail;
        mail.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        mail.Report = (name, args) => Send(name, args);
        mail.LinkAsked = address => MailWindowHost.Follow(controller, address);
        mail.SlotMembers = controller.SlotMembers;
        mail.Translate = Localize;
        mail.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        window.ItemTooltip = slot => controller.GetSlotTooltip(slot) as IReadOnlyDictionary<string, object>;
        controller.Native = mail;
    }

    protected override void Placed(double x, double y, double scale) => Window.OnStage = (px, py) => ((px - x) / scale, (py - y) / scale);

    public override void Release()
    {
        if (controller.Native == Window.Mail) controller.Native = null;
        Window.Closed();
    }
}
