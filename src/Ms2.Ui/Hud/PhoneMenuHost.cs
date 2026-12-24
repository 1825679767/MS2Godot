using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The player menu for fingers on the stage of the dialogs. It takes what <see cref="PopupMenuController"/> gives the movie: "open" with
/// the lines and the name returns the list, whose "visible" goes off when a line is picked or the menu is tapped away, and "close".
/// A tap sends "MenuItemClick" as the movie does, so which lines there are and what each sends stays the controller's. A line that would
/// not be in the menu any more when it is tapped does nothing (<see cref="PopupMenuController.StillOffers"/>).
/// </summary>
public sealed class PhoneMenuHost : PhoneWindowHost
{
    public readonly PhoneMenuWindow Window;
    readonly PopupMenuController controller;
    AsSprite list;
    /// <summary>Where the last press was, in pixels of the screen. Without one the menu opens at the place the controller gives.</summary>
    public Func<(double X, double Y)?> Finger = () => null;
    (double X, double Y, double Scale) at = (0, 0, 1);

    public PhoneMenuHost(PopupMenuController controller, PhoneMenuWindow window, double stageWidth, double stageHeight)
        : base(controller.Movie, window, stageWidth, stageHeight)
    {
        (this.controller, Window) = (controller, window);
        controller.Opening = opening = Build;
        window.Picked = Pick;
        var resized = window.TouchedChanged;
        window.TouchedChanged = () =>
        {
            resized();
            // before a picked line acts: what it opens finds the menu gone
            if (list != null) list.visible = window.Open;
        };
    }

    readonly Func<UiHost, AsObject> opening;

    void Pick(int id)
    {
        if (!controller.StillOffers(id)) return;
        var before = MessageBoxQueue.Current();
        Send("MenuItemClick", id);
        // the line asks first: the second tap of a double tap is not the answer
        if (MessageBoxQueue.Current() is { } asks && asks != before) MessageBoxQueue.Layer.StartInputGrace();
    }

    /// <summary>The menu lies over every window already.</summary>
    protected override bool RaisedByPress => false;

    protected override void Built(AsMovieClip e)
    {
        list = Box(e, "m_menu", 1, 1);
        (list.visible, list.mouseEnabled) = (false, false);
        e.SetDynamic("open", Method("open", a => Open(a.Length > 0 ? a[0] : null)));
        Function(e, "setProfileImage", _ => { });
        list.SetDynamic("close", Method("close", _ => { Window.ClosePopup(); return Rt.Undef; }));
    }

    AsPlainFunction Method(string name, Func<object[], object> f) => new(Player.RT, new NativeMethod(name, (_, a) => f(a)));

    protected override void Placed(double x, double y, double scale) => at = (x, y, scale);

    object Open(object menu)
    {
        var lines = new List<PhoneMenuLine>();
        if (Host.Get(menu, "menu") is AsArray given)
            foreach (var l in given.Items)
            {
                int id = (int)Rt.ToNumber(Host.Get(l, "id"));
                string label = Rt.ToString(Host.Get(l, "label"));
                if (string.IsNullOrWhiteSpace(label)) continue;     // a line the client's data has no words for
                lines.Add(new PhoneMenuLine(id, label, PopupMenuController.IsDanger(id), Host.Get(l, "enabled") is false));
            }
        if (lines.Count == 0) return null;
        var (x, y) = Finger() ?? (at.X + Rt.ToNumber(Host.Get(menu, "posx")) * at.Scale, at.Y + Rt.ToNumber(Host.Get(menu, "posy")) * at.Scale);
        Window.Show(Rt.ToString(Host.Get(menu, "name")), lines, x, y);
        list.visible = true;
        return list;
    }

    public override void Release()
    {
        if (controller.Opening == opening) controller.Opening = null;
        Window.ClosePopup();
    }
}
