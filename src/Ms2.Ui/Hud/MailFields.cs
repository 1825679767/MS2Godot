using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The three text fields a letter is typed into, for every layout of the window: the runtime's own, with its editing,
/// clipboard and input method. Their size follows the text size option here, so that the caret stands where the letters do.</summary>
public sealed class MailFields
{
    public const double TextSize = 15;
    /// <summary>The space between the letter's lines, and a field's own rim around its text.</summary>
    const double Leading = 9, Gutter = 2;

    readonly MailSendState state;
    readonly MailSendDialogController controller;
    readonly AsTextField[] fields = new AsTextField[4];
    Player player;

    /// <summary>The letter has other lines, or shows others of them.</summary>
    public Action Changed = static () => { };

    public MailFields(MailSendState state, MailSendDialogController controller)
    {
        (this.state, this.controller) = (state, controller);
        state.Read = f => fields[(int)f]?.text ?? "";
        state.Write = (f, text) => { if (fields[(int)f] is { } field) { field.text = text; Told(f); } };
        // a reply's texts come as html, its quote in gray
        state.WriteHtml = (f, html) => { if (fields[(int)f] is { } field) { field.htmlText = html; Told(f); } };
        state.NewLine = () => { if (Content is { } field) player.TypeInto(field, "\r"); };
        state.Focus = (f, all) =>
        {
            if (fields[(int)f] is not { } field) return;
            player.SetFocus(field, null);
            int end = field.text.Length;
            field.setSelection(all ? 0 : end, end);
        };
    }

    public AsTextField Of(MailField f) => fields[(int)f];
    public AsTextField Receiver => fields[(int)MailField.Receiver];
    public AsTextField Title => fields[(int)MailField.Title];
    public AsTextField Content => fields[(int)MailField.Content];

    /// <summary>A line of the letter.</summary>
    public double LineHeight { get; private set; } = TextSize + Leading;
    /// <summary>Its letters alone, without the space to the next one.</summary>
    public double LetterLine => LineHeight - Leading;

    public void Make(Func<MailField, string, AsTextField> make, Player player, Action<AsObject, string, Action<AsMouseEvent>> listen)
    {
        this.player = player;
        for (var f = MailField.Receiver; f <= MailField.Content; f++)
        {
            var field = fields[(int)f] = make(f, f switch { MailField.Receiver => "m_receiver", MailField.Title => "m_title", _ => "m_content" });
            var which = f;
            field.maxChars = f switch { MailField.Receiver => 0, MailField.Title => MailSendState.TitleMax, _ => MailSendState.TypedMax };
            if (f == MailField.Content) (field.multiline, field.wordWrap) = (true, true);
            listen(field, "change", _ => Told(which));
            listen(field, "focusIn", _ => state.FocusChanged(which, true));
            listen(field, "focusOut", _ => state.FocusChanged(which, false));
            if (f == MailField.Content) listen(field, "scroll", _ => Changed());
        }
    }

    void Told(MailField f)
    {
        state.Typed(f);
        // the names go by the text itself, so they come for an input method and a phone's keyboard too
        if (f == MailField.Receiver) controller.UpdateCandidates();
        if (f == MailField.Content) Changed();
    }

    /// <summary>Puts a field into its box: one line halfway down, the letter from the top. It is <paramref name="percent"/> of its size.</summary>
    public void Place(MailField f, double x, double y, double width, double height, double percent)
    {
        var field = fields[(int)f];
        double size = TextSize * percent / 100, leading = f == MailField.Content ? Leading : 0, line = TextMeasure.LineHeight(Face, size, 0);
        Style(f, size, line + leading);
        if (f == MailField.Content) LineHeight = line + leading;
        else (y, height) = (y + (height - line) / 2, line);
        (field.x, field.y, field.width, field.height) = (x - Gutter, y - Gutter, width + 2 * Gutter, height + 2 * Gutter);
    }

    const string Face = "$Font_SD_Neo_1";

    /// <summary>The size of a field's letters and the height of its lines. Nothing else of them changes: a quote keeps its colour.</summary>
    public void Style(MailField f, double size, double line)
    {
        var format = (AsTextFormat)player.RT.GetClass("flash.text.TextFormat").Construct();
        (format.size, format.leading) = (size, line - TextMeasure.LineHeight(Face, size, 0));
        fields[(int)f].defaultTextFormat = format;
        fields[(int)f].setTextFormat(format);
    }

    /// <summary>The letter's lines as they were typed, for a window that draws them itself; <paramref name="color"/> where a letter has none
    /// of its own.</summary>
    public List<List<PhoneRun>> Lines(uint color)
    {
        var lines = new List<List<PhoneRun>>();
        if (Content is not { text: { Length: > 0 } text } field) return lines;
        var line = new List<PhoneRun>();
        for (int i = 0; i < text.Length;)
        {
            if (text[i] is '\r' or '\n') { lines.Add(line); line = new(); i++; continue; }
            uint of = field.ColorOf(i) ?? color;
            int from = i;
            while (i < text.Length && text[i] is not ('\r' or '\n') && (field.ColorOf(i) ?? color) == of) i++;
            line.Add(new PhoneRun(text[from..i], of));
        }
        lines.Add(line);
        return lines;
    }
}
