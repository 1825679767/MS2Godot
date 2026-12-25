using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The window a letter is written in, drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). Its texts are
/// three fields of the runtime (<see cref="MailFields"/>); the list of names lies over them as a clip of its own.
/// </summary>
public sealed partial class MailSendWindowHost : NativeWindowHost
{
    public readonly MailSendWindow Window;
    readonly MailSendDialogController controller;
    readonly MailFields fields;

    /// <summary>The clip the names are drawn in, over the fields.</summary>
    public AsSprite NameList { get; private set; }

    public MailSendWindowHost(MailSendDialogController controller) : this(controller, new MailSendWindow()) { }

    MailSendWindowHost(MailSendDialogController controller, MailSendWindow window) : base(controller.Movie, window, MailWindowHost.StageWidth, MailWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        fields = new MailFields(window, controller) { Changed = Follow };
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.FrontAsked = () => Send("OnTopMostLayer");
        Window.TextMoved = first => { if (fields.Content is { } f) f.scrollV = first + 1; };
        Window.NamesShown = PlaceNames;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        fields.Make((_, name) => TextInput(e, name, MailFields.TextSize, 0), Player, Listen);
        SetTextSize(100);
        NameList = Box(e, "m_names", MailSendWindow.BoxWidth, MailSendWindow.ShownNames * MailSendWindow.NameHeight);
        (NameList.x, NameList.y, NameList.visible) = (MailSendWindow.BoxX, MailSendWindow.NamesY, false);
    }

    /// <summary>How high a line of the letter is.</summary>
    public double LetterLine => fields.LetterLine;

    int percent;
    /// <summary>The text size option, in percent.</summary>
    public void SetTextSize(int percent)
    {
        if (this.percent == percent) return;
        this.percent = percent;
        const double x = MailSendWindow.BoxX + MailSendWindow.TextRim, room = MailSendWindow.BoxWidth - 2 * MailSendWindow.TextRim;
        fields.Place(MailField.Receiver, x, MailSendWindow.ReceiverY, room, MailSendWindow.BoxHeight, percent);
        fields.Place(MailField.Title, x, MailSendWindow.TitleY, room, MailSendWindow.BoxHeight, percent);
        fields.Place(MailField.Content, x, MailSendWindow.ContentY + MailSendWindow.TextRim, MailSendWindow.ContentWidth, MailSendWindow.ContentHeight - 2 * MailSendWindow.TextRim, percent);
        Follow();
    }

    void Follow() { if (fields.Content is { } f) Window.TextLines(f.numLines, f.numLines - f.maxScrollV + 1, f.scrollV - 1); }

    void PlaceNames()
    {
        if (NameList == null) return;
        NameList.visible = Window.NamesOpen;
        if (Window.NamesOpen) NameList.height = Window.NamesDrawn * MailSendWindow.NameHeight;
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (MailSendWindow.Width, MailSendWindow.Height, MailSendWindow.Width, MailSendWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == MailSendSpot.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y, fields.LineHeight);
        return h.Part switch
        {
            MailSendSpot.None or MailSendSpot.Body or MailSendSpot.DragBar => new(FingerHit.None, FingerSpot.Plain, row),
            >= MailSendSpot.TextUp and <= MailSendSpot.TextTrack => new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle),
            _ => new(FingerHit.Target, FingerSpot.Plain, row),
        };
    }
}
