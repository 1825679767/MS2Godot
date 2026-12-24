using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone's page to write a letter on the stage of the dialogs. Its three texts are typed into the runtime's fields
/// (<see cref="MailFields"/>), each seen while it has the focus; the window draws the others.
/// </summary>
public sealed class PhoneMailSendHost : PhoneWindowHost
{
    public readonly PhoneMailSendWindow Window;
    readonly MailSendDialogController controller;
    readonly MailFields fields;
    double scale = 1, x, y;

    public PhoneMailSendHost(MailSendDialogController controller, PhoneMailSendWindow window)
        : base(controller.Movie, window, MailWindowHost.StageWidth, MailWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var text = window.Text;
        fields = new MailFields(text, controller);
        var focus = text.Focus;
        text.Focus = (f, all) =>
        {
            if (fields.Of(f) is not { } field) return;
            field.visible = true;
            focus(f, all);
        };
        text.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        text.Report = (name, args) => Send(name, args);
        text.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        text.FrontAsked = () => Send("OnTopMostLayer");
        window.Translate = Localize;
        window.Lines = fields.Lines;
        window.Moved = PlaceAgain;
        window.LetterTapped = (x, y, above) =>
        {
            if (fields.Content is not { } letter) return;
            letter.scrollV = above + 1;
            var (left, top) = TextAt(letter, 0, 0, window.LinePitch, window.LetterSize);
            int at = letter.CursorPosAtPoint(x - left, y - top);
            text.Focus(MailField.Content, false);
            letter.setSelection(at, at);
            letter.scrollV = above + 1;
        };
        controller.Native = text;
    }

    protected override void Built(AsMovieClip e)
    {
        fields.Make((f, name) => TextInput(e, name, f == MailField.Content ? Window.LetterSize : Window.LineSize, 0), Player, Listen);
        fields.Style(MailField.Content, Window.LetterSize, Window.LinePitch);
        for (var f = MailField.Receiver; f <= MailField.Content; f++)
        {
            var field = fields.Of(f);
            field.visible = false;
            Listen(field, "focusOut", _ => field.visible = false);
        }
    }

    protected override void Placed(double x, double y, double scale)
    {
        (this.x, this.y, this.scale) = (x, y, scale);
        if (fields?.Content is not { } letter) return;
        PlaceField(fields.Receiver, Window.TextBoxOf(MailField.Receiver), Window.LineSize);
        PlaceField(fields.Title, Window.TextBoxOf(MailField.Title), Window.LineSize);
        var box = Window.TextBoxOf(MailField.Content);
        letter.scaleX = letter.scaleY = 1 / scale;
        var at = TextAt(letter, box.X, box.Y, Window.LinePitch, Window.LetterSize);
        (letter.x, letter.y) = ((at.X - x) / scale, (at.Y - y) / scale);
        (letter.width, letter.height) = (box.W + 2 * FieldMargin, box.H + 2 * FieldMargin);
    }

    public override void Release()
    {
        if (controller.Native == Window.Text) controller.Native = null;
        Window.Closed();
    }
}
