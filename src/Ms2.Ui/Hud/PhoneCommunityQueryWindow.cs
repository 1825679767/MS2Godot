using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The small friend window laid out for fingers: a panel in the upper half of the darkened screen, which the keyboard leaves free.
/// What is asked and what an answer sends is <see cref="CommunityQueryModel"/>'s. A tap beside the panel and Back are its "no".
/// </summary>
public sealed class PhoneCommunityQueryWindow : PhoneWindow
{
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = PhoneMenuWindow.LayoutWidth;
    public static readonly string[] Pictures = [];
    const string Form = "question";
    const uint Hint = 0xaaaaaa, Warning = 0xff8a70;

    public CommunityQueryModel Model { get; }
    /// <summary>A tap into one of the boxes: the keyboard is wanted.</summary>
    public Action<bool> FieldAsked;

    /// <summary>Where the text fields stand while they are typed in, and the size of their texts.</summary>
    public PhoneRect NameBox { get; private set; }
    public PhoneRect MemoBox { get; private set; }
    public int TextSize => M.S(46);
    /// <summary>The box that is typed in shows the runtime's own field, which has the cursor.</summary>
    public bool NameFocused, MemoFocused;

    /// <summary>The client's text for a key.</summary>
    public Func<string, string> Translate = static key => key;
    string T(string key) => Translate(key);

    protected override bool Framed => false;
    protected override void Build(PhoneArea area) { }

    public PhoneCommunityQueryWindow(PhoneKit kit, bool homeBlocks) : base(kit) =>
        Model = new CommunityQueryModel(homeBlocks)
        {
            CoversStage = true,
            Size = () => (M.Screen.Width, M.Screen.Height),
            Changed = Refresh,
            Touched = static () => true,
        };

    public void Start() => OpenPopup(Form, new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height), Lay);
    public void Closed() { left = true; Rest(); }
    public void Refresh() { if (PopupName == Form) Mark(Popup); }

    public override bool Counting => base.Counting || Model.Counting;

    public override void Advance(double dt)
    {
        base.Advance(dt);
        Model.Advance(dt);
    }

    bool left;
    /// <summary>Back and a tap beside the panel close it, which says no.</summary>
    protected override void PopupClosed() { if (!left) Model.Cancel(); }

    void Lay()
    {
        int g = M.Gap, wide = Math.Min(M.S(1500), M.SafeRight - M.SafeLeft - 2 * g), inner = wide - 2 * g - 2 * g;
        int title = M.Foot, box = Math.Max(M.Foot, M.Hit(9)), answer = box, small = M.S(40), line = PhoneKit.LinePitch(small);
        List<PhoneRun[]> warning = Model.WarningKey is { } key ? Kit.Wrap([new PhoneRun(PhoneMarkup.Text(T(key)), Warning)], small, inner) : [];
        int high = 2 * g + title + g + box + g + box + g + (warning.Count > 0 ? warning.Count * line + g : 0) + answer;
        int free = M.SafeBottom - M.SafeTop, x = M.SafeLeft + (M.SafeRight - M.SafeLeft - wide) / 2, y = M.SafeTop + Math.Min(g, Math.Max(0, free - high));
        var inside = PopupPanel(x, y, wide, high);
        int left = inside.X + g, at = inside.Y;
        Popup.Parts.Add(Kit.Text("title", T(Model.TitleKey), M.Big, PhoneKit.Gold, inside.X + inside.W / 2, at + title / 2, PhoneAlign.Middle, inner));
        at += title;
        Popup.Parts.Add(Kit.Divider(inside.X, at, inside.W));
        at += g;
        NameBox = Field("name", new PhoneRect(left, at, inner, box), Model.Name, T(Model.NameHintKey), Model.NameTyped, NameFocused, true);
        at += box + g;
        MemoBox = Field("memo", new PhoneRect(left, at, inner, box), Model.Memo, T("$s_buddy_input_memo_title"), true, MemoFocused, false);
        at += box + g;
        for (int i = 0; i < warning.Count; i++, at += line) Popup.Parts.Add(Kit.Line("warning " + i, warning[i], small, left, at, line));
        if (warning.Count > 0) at += g;
        Kit.ButtonRow(Popup.Parts, "answers", new PhoneRect(left, at, inner, answer),
        [
            new PhoneKit.Cell("cancel", T("$s_buddy_btn_cancel"), ClosePopup),
            new PhoneKit.Cell("ok", T("$s_buddy_btn_ok"), Model.Ok, Model.Waiting ? "" : null, Look: PhoneLook.Yellow),
        ], M.Big);
        FieldsPlaced?.Invoke();
    }

    /// <summary>The panel was laid out: the text fields follow their boxes.</summary>
    public Action FieldsPlaced;

    PhoneRect Field(string name, PhoneRect box, string text, string hint, bool typed, bool focused, bool isName)
    {
        var p = new PhonePart { Name = name, Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box, Tap = typed ? () => FieldAsked?.Invoke(isName) : null };
        var inner = new PhoneRect(box.X + 2 * M.Gap, box.Y, box.W - 4 * M.Gap, box.H);
        if (!focused)
        {
            bool empty = string.IsNullOrEmpty(text);
            string shown = empty ? PhoneMarkup.Text(hint) : text;
            int size = TextSize;
            if (Kit.Width(shown, size) > inner.W) shown = Kit.Cut(shown, size, inner.W);
            p.Texts.Add(new PhoneText(shown, size, empty || !typed ? Hint : PhoneKit.White, inner.X, box.Y + box.H / 2, PhoneAlign.Left));
        }
        Popup.Parts.Add(p);
        return inner;
    }
}
