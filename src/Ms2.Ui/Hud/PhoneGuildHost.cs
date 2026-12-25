using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The guild window for fingers on the stage of the dialogs. What it reports reaches <see cref="GuildDialogController"/> as the movie's
/// callbacks do, so its rules and its packets are the same ones as with a mouse. The typed texts are the runtime's fields
/// (<see cref="GuildFields"/>), which stand over the window's own drawing.
/// </summary>
public sealed class PhoneGuildHost : PhoneWindowHost
{
    public readonly PhoneGuildWindow Window;
    public readonly GuildFields Fields;
    readonly GuildDialogController controller;
    (double X, double Y, double Scale) stage = (0, 0, 1);

    public PhoneGuildHost(GuildDialogController controller, PhoneGuildWindow window)
        : base(controller.Movie, window, GuildWindowHost.StageWidth, GuildWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var guild = window.Guild;
        Fields = new GuildFields(guild)
        {
            BoxOf = f => window.BoxOf(f) is var b ? (b.X, b.Y, b.W, b.H) : default,
            PlaceOwn = PlaceText,
            Focused = f => window.Focus = f,
        };
        GuildWindowHost.Serve(guild, controller, (name, args) => Send(name, args), Localize);
        window.CloseAsked = () => guild.CloseAsked();
        window.Moved = Fields.Follow;
        window.FieldTapped = PutCaret;
        int from = 0;
        window.LetterTaken = () => from = Fields.Of(GuildField.MailBody)?.scrollV ?? 0;
        window.LetterDragged = lines => { if (Fields.Of(GuildField.MailBody) is { } letter) letter.scrollV = Math.Clamp(from + lines, 1, letter.maxScrollV); };
        window.OnStage = (x, y) => ((x - stage.X) / stage.Scale, (y - stage.Y) / stage.Scale);
        window.Explain = args => controller.GetTooltip(args) is { } tip && tip.TryGetValue("text", out var text) ? Rt.ToString(text) : null;
        window.ItemTooltip = slot => controller.GetSlotTooltip(slot) as IReadOnlyDictionary<string, object>;
        window.CupGradeRows = CupGrades;
        guild.Opening = host =>
        {
            var e = Build(host);
            window.Start(host.Model.Tables.Common("s_common_max_size"));
            return e;
        };
        controller.Native = guild;
    }

    protected override void Built(AsMovieClip e) => Fields.Make(name => TextInput(e, name, Window.LineSize, 0), Player, Listen);

    protected override void Placed(double x, double y, double scale)
    {
        stage = (x, y, scale);
        Fields?.Follow();
    }

    void PlaceText(GuildField f, AsTextField field)
    {
        var box = Window.TextBoxOf(f);
        if (f != GuildField.MailBody)
        {
            Fields.Style(f, Window.LineSize, TextMeasure.LineHeight(field.FontClass, Window.LineSize, 0));
            PlaceField(field, box, Window.LineSize);
            return;
        }
        Fields.Style(f, Window.LetterSize, Window.LinePitch);
        field.scaleX = field.scaleY = 1 / stage.Scale;
        var (left, top) = TextAt(field, box.X, box.Y, Window.LinePitch, Window.LetterSize);
        (field.x, field.y) = ((left - stage.X) / stage.Scale, (top - stage.Y) / stage.Scale);
        (field.width, field.height) = (box.W + 2 * FieldMargin, box.H + 2 * FieldMargin);
    }

    /// <summary>The caret goes where the text was tapped.</summary>
    void PutCaret(GuildField f, double x, double y)
    {
        if (Fields.Of(f) is not { visible: true } field) return;
        int first = field.scrollV, at = field.CursorPosAtPoint(x + FieldMargin, f == GuildField.MailBody ? y + FieldMargin : field.height / 2);
        Fields.Focus(f);
        field.setSelection(at, at);
        if (f == GuildField.MailBody) field.scrollV = first;
    }

    /// <summary>The championship's grades as their tooltip names them.</summary>
    IReadOnlyList<(string Label, string Amount)> CupGrades()
    {
        var rows = new List<(string, string)>();
        if (controller.GetTooltip(new object[] { "campionship_grade" }) is not { } tip) return rows;
        for (char n = '1'; tip.TryGetValue("rankName" + n, out var name) && tip.TryGetValue("score" + n, out var score); n++)
            rows.Add((PhoneMarkup.Text(Rt.ToString(name)), PhoneMarkup.Text(Rt.ToString(score))));
        return rows;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window.Guild) controller.Native = null;
        Window.Closed();
    }
}
