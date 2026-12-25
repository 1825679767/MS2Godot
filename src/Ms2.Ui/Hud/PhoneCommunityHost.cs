using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone friends window on the stage of the dialogs. What it reports reaches <see cref="CommunityController"/> as the movie's
/// callbacks do, so its rules and its packets are the same ones as with a mouse.
/// </summary>
public sealed class PhoneCommunityHost : PhoneWindowHost
{
    public readonly PhoneCommunityWindow Window;
    readonly CommunityController controller;
    (double X, double Y, double Scale) stage = (0, 0, 1);

    public PhoneCommunityHost(CommunityController controller, PhoneCommunityWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var model = window.Model;
        CommunityWindowHost.Connect(model, controller, (name, args) => Send(name, args));
        window.Translate = Localize;
        window.CloseAsked = () => Send("onCloseDialog");
        window.MenuAsked = (row, x, y) => model.Menu(row, (x - stage.X) / stage.Scale, (y - stage.Y) / stage.Scale);
        model.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        controller.Native = model;
    }

    protected override void Placed(double x, double y, double scale) => stage = (x, y, scale);

    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
        Window.Closed();
    }
}
