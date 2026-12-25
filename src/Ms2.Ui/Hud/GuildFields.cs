using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>The texts typed in the guild window's small windows, for every layout of it: the runtime's own fields, with their editing,
/// clipboard and input method. A field is on the stage only while its small window shows it. Their size follows the text size option
/// here, so that the caret stands where the letters do.</summary>
public sealed class GuildFields
{
    /// <summary>What a letter can hold: the client sends no longer one.</summary>
    public const int TitleMax = 100, BodyMax = 1000;
    public const double TextSize = 15, Leading = 5;
    const double Gutter = 2;
    const string Face = "$Font_SD_Neo_1";

    readonly GuildWindowState state;
    readonly AsTextField[] fields = new AsTextField[(int)GuildField.Count + 1];
    Player player;
    // the fields are filled from the state: that is not typing
    bool filling;

    /// <summary>Where a field stands now, no height for one that is not shown.</summary>
    public Func<GuildField, (double X, double Y, double Width, double Height)> BoxOf = static _ => default;
    /// <summary>The letter has other lines, or shows others of them.</summary>
    public Action Scrolled = static () => { };
    /// <summary>The caret came to a field, or left all of them.</summary>
    public Action<GuildField> Focused = static _ => { };
    /// <summary>A layout that puts the fields shown where they belong itself, with their text's size (<see cref="Style"/>); null for the places on the stage.</summary>
    public Action<GuildField, AsTextField> PlaceOwn;
    /// <summary>The text size option, in percent.</summary>
    public int Percent { get; private set; } = 100;

    public GuildFields(GuildWindowState state)
    {
        this.state = state;
        state.FieldsDue = Follow;
    }

    public AsTextField Of(GuildField f) => fields[(int)f];
    AsTextField Body => Of(GuildField.MailBody);

    /// <summary>A line of the letter, with the space to the next one.</summary>
    public double LineHeight { get; private set; } = TextSize + Leading;

    public void Make(Func<string, AsTextField> make, Player player, Action<AsObject, string, Action<AsMouseEvent>> listen)
    {
        this.player = player;
        for (var f = GuildField.GradeName; f <= GuildField.Count; f++)
        {
            var which = f;
            var field = fields[(int)f] = make(f switch { GuildField.GradeName => "m_gradeName", GuildField.MailTitle => "m_title", GuildField.MailBody => "m_content", _ => "m_count" });
            field.visible = false;
            if (f == GuildField.MailTitle) field.maxChars = TitleMax;
            if (f == GuildField.MailBody) (field.multiline, field.wordWrap, field.maxChars) = (true, true, BodyMax);
            if (f == GuildField.Count) field.restrict = "0-9";
            listen(field, "change", _ => Typed(which));
            listen(field, "focusIn", _ => Focused(which));
            listen(field, "focusOut", _ => { Left(which); Focused(GuildField.None); });
            if (f == GuildField.MailBody) listen(field, "scroll", _ => Scrolled());
        }
        Follow();
    }

    void Typed(GuildField f)
    {
        if (filling) return;
        string text = Of(f).text ?? "";
        switch (f)
        {
            case GuildField.GradeName: state.TypeGradeName(text); break;
            case GuildField.Count: TypeCount(text); break;
            default: state.TypeMail(Of(GuildField.MailTitle).text ?? "", Body.text ?? ""); break;
        }
        if (f == GuildField.MailBody) Scrolled();
    }

    /// <summary>More than there are is all of them; an emptied field counts as one until something is typed.</summary>
    void TypeCount(string text)
    {
        state.TypeGiftCount(int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : text.Length > 0 ? int.MaxValue : 1);
        if (text.Length > 0) Fill(GuildField.Count, CountText);
    }
    string CountText => state.GiftCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    void Left(GuildField f) { if (f == GuildField.Count) Fill(f, CountText); }

    void Fill(GuildField f, string text)
    {
        if (Of(f) is not { } field || field.text == text) return;
        filling = true;
        field.text = text;
        int end = text.Length;
        field.setSelection(end, end);
        filling = false;
        if (f == GuildField.MailBody) Scrolled();
    }

    /// <summary>The small window on show changed, or what its fields hold.</summary>
    public void Follow()
    {
        if (player == null) return;
        if (state.GradeNameMax > 0) Of(GuildField.GradeName).maxChars = state.GradeNameMax;
        Fill(GuildField.GradeName, state.EditGrade < state.Edited.Count ? state.Edited[state.EditGrade].Name : "");
        Fill(GuildField.MailTitle, state.Mail.Title);
        Fill(GuildField.MailBody, state.Mail.Body);
        if (int.TryParse(Of(GuildField.Count).text, out int typed) ? typed != state.GiftCount : Of(GuildField.Count) != player.Stage.focus) Fill(GuildField.Count, CountText);
        for (var f = GuildField.GradeName; f <= GuildField.Count; f++) Place(f);
    }

    public void SetPercent(int percent)
    {
        if (Percent == percent) return;
        Percent = percent;
        Follow();
    }

    readonly (double X, double Y, double Width, double Height, int Percent)[] placed = new (double, double, double, double, int)[(int)GuildField.Count + 1];

    void Place(GuildField f)
    {
        var field = Of(f);
        var (x, y, width, height) = BoxOf(f);
        bool shown = height > 0;
        if (field.visible != shown)
        {
            field.visible = shown;
            if (!shown && player.Stage.focus == field) player.SetFocus(null, null);
        }
        if (shown && PlaceOwn != null) { PlaceOwn(f, field); return; }
        if (!shown || placed[(int)f] == (x, y, width, height, Percent)) return;
        placed[(int)f] = (x, y, width, height, Percent);
        double size = TextSize * Percent / 100, line = TextMeasure.LineHeight(Face, size, 0), leading = f == GuildField.MailBody ? Leading : 0;
        Style(field, size, leading, f == GuildField.Count);
        if (f == GuildField.MailBody) LineHeight = line + leading;
        else (y, height) = (y + (height - line) / 2, line);
        (field.x, field.y, field.width, field.height) = (x - Gutter, y - Gutter, width + 2 * Gutter, height + 2 * Gutter);
        if (f == GuildField.MailBody) Scrolled();
    }

    void Style(AsTextField field, double size, double leading, bool right)
    {
        var format = (AsTextFormat)player.RT.GetClass("flash.text.TextFormat").Construct();
        (format.size, format.leading) = (size, leading);
        if (right) format.align = "right";
        field.defaultTextFormat = format;
        field.setTextFormat(format);
    }

    /// <summary>A field's text gets a size, and its lines a distance.</summary>
    public void Style(GuildField f, double size, double line) => Style(Of(f), size, line - TextMeasure.LineHeight(Face, size, 0), false);

    /// <summary>The caret goes into a field, or out of them all.</summary>
    public void Focus(GuildField f)
    {
        if (f == GuildField.None) { if (player.Stage.focus is AsTextField now && Array.IndexOf(fields, now) > 0) player.SetFocus(null, null); return; }
        if (Of(f) is not { visible: true } field || player.Stage.focus == field) return;
        player.SetFocus(field, null);
        int end = (field.text ?? "").Length;
        field.setSelection(f == GuildField.Count ? 0 : end, end);
    }
}
