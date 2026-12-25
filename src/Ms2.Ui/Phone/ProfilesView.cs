using System.Globalization;
using Ms2.Formats.Options;

namespace Ms2.Ui.Phone;

/// <summary>What the settings profiles window asks of the game.</summary>
public interface IProfilesHost
{
    List<SettingsProfile> List();
    /// <summary>Why this name cannot be saved now, null when it can.</summary>
    string Refusal(string name);
    /// <summary>Whether there are keys to save: they are the character's in the game.</summary>
    bool HasKeys { get; }
    void Save(string name, bool keys);
    /// <summary>Puts a profile in force. Returns what still waits, and whether the display changed.</summary>
    (string Waits, bool Display) Load(SettingsProfile profile);
    void Remove(string name);
    /// <summary>The changed display goes back, or stays.</summary>
    void EndDisplay(bool keep);
}

/// <summary>The window of the player's named sets of settings: choose one to load or remove it, or save the current settings under a
/// name. Writing over one and removing one ask first; a changed display asks whether to keep it, as the options do.</summary>
public sealed class ProfilesView : SmallWindow
{
    readonly IProfilesHost host;

    public ProfilesView(IProfilesHost host)
    {
        this.host = host;
        profiles = host.List();
        FieldText = FreeName();
    }

    public const string Heading = "Settings profiles", Empty = "No profiles yet. Enter a name and save.", NoChoice = "Choose a profile first.",
        NoKeys = "Keys can be saved in the game only.", PutBack = "The display was put back.";
    const int Columns = 2, Rows = SettingsProfiles.MaxProfiles / Columns, Gap = 16;
    const int GridHeight = Rows * Cell + (Rows + 1) * Gap;

    public override int ReferenceWidth => 1700;
    public override int ReferenceHeight => TitleBar + Gap + GridHeight + 3 * Gap + 2 * Cell + NoteHeight + Gap + Edge;
    const int NoteHeight = 140;
    protected override string Title => OptionText.Text(Heading);
    protected override int CellRows => Rows + 2;
    protected override int Spare => NoteHeight - 80;
    public override int FieldLength => SettingsProfiles.MaxNameLength;
    protected override string FirstFocus => profiles.Count > 0 ? "profile 0" : "name";

    List<SettingsProfile> profiles;
    string chosen;
    bool keys;
    (string Text, uint Color) note;
    (string Text, string Yes, string No, Action OnYes, Action OnNo)? question;
    double keepLeft;
    int keepShown;

    SettingsProfile Chosen => profiles.Find(p => p.Name.Equals(chosen, StringComparison.OrdinalIgnoreCase));
    /// <summary>A question stands where the name and the buttons were.</summary>
    public bool Asking => question != null;
    public string Note => note.Text ?? "";

    protected override void Build()
    {
        int cell = CellHeight, gap = M.Gap;
        var grid = Grid(Rows, cell);
        Parts.Add(new PhonePart { Name = "list", Kind = PhoneKind.Panel, Look = PhoneLook.Panel, Box = grid });
        if (profiles.Count == 0)
            Parts.Add(Kit.Text("empty", OptionText.Text(Empty), M.Text(NoteSize), PhoneKit.Quiet, grid.X + grid.W / 2, grid.Y + grid.H / 2, PhoneAlign.Middle, grid.W - 2 * M.TextMargin));
        int wide = (grid.W - (Columns + 1) * gap) / Columns;
        for (int i = 0; i < profiles.Count && i < SettingsProfiles.MaxProfiles; i++)
        {
            var p = profiles[i];
            int col = i % Columns, x = col == 0 ? grid.X + gap : grid.Right - gap - wide;
            Parts.Add(Profile("profile " + i, p, new PhoneRect(x, grid.Y + gap + i / Columns * (cell + gap), wide, cell)));
        }
        PhoneRect row = Below(grid, cell), buttons = Below(row, cell);
        if (question is { } q) BuildQuestion(q, row, buttons); else BuildActions(row, buttons);
        var foot = Rest(buttons);
        var (text, color) = Note.Length > 0 ? note : (OptionText.Text(Hint), PhoneKit.Quiet);
        if (text.Length == 0) return;
        var line = new PhonePart { Name = "note", Kind = PhoneKind.Text, Look = PhoneLook.None, Box = foot };
        Parts.Add(Kit.Face(line, text, M.Text(NoteSize), color));
    }

    /// <summary>What the last line says while nothing has happened.</summary>
    string Hint => Asking ? "" : profiles.Count == 0 ? HintFirst : Chosen == null ? HintChoose : HintLoad;
    public const string HintFirst = "A profile holds all your options.", HintChoose = "Choose a profile to load or remove it.",
        HintLoad = "Loading replaces your current settings.";

    /// <summary>A name that is still free: a pad has no letters.</summary>
    string FreeName()
    {
        for (int i = 1; ; i++)
        {
            string name = (OptionText.Chinese ? "方案 " : "Profile ") + i.ToString(CultureInfo.InvariantCulture);
            if (!profiles.Exists(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return name;
        }
    }

    PhonePart Profile(string name, SettingsProfile p, PhoneRect box)
    {
        bool on = p == Chosen;
        var part = new PhonePart
        {
            Name = name, Kind = PhoneKind.Slot, Look = on ? PhoneLook.CellOn : PhoneLook.Cell, Box = box, Row = "profiles", Label = p.Name,
            Tap = () => { if (Asking) return; chosen = p.Name; FieldText = p.Name; Say(""); },
        };
        int middle = box.Y + box.H / 2, size = M.Text(LabelSize), left = box.X + 2 * M.TextMargin, right = box.Right - 2 * M.TextMargin;
        if (p.Keys)
        {
            var with = Kit.Text("", OptionText.Text("with keys"), M.Text(NoteSize), on ? PhoneKit.Ink : PhoneKit.Quiet, right, middle, PhoneAlign.Right, box.W * 0.4);
            part.Texts.AddRange(with.Texts);
            right = with.Box.X - M.Gap;
        }
        var text = Kit.Text("", p.Name, size, on ? PhoneKit.Ink : PhoneKit.OnCell, left, middle, width: right - left);
        part.Texts.AddRange(text.Texts);
        part.LabelSize = text.LabelSize;
        return part;
    }

    void BuildActions(PhoneRect row, PhoneRect buttons)
    {
        int size = M.Text(LabelSize), save = M.S(360), check = M.S(500);
        Field = new PhoneRect(row.X, row.Y, row.W - save - check - 2 * M.Gap, row.H);
        Parts.Add(new PhonePart { Name = "name", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = Field, Row = "name", Tap = () => WantsField?.Invoke() });
        Parts.Add(Tick(new PhoneRect(Field.Right + M.Gap, row.Y, check, row.H), size));
        Parts.Add(Kit.Button("save", new PhoneRect(row.Right - save, row.Y, save, row.H), OptionText.Text("Save"), Save, size: size, row: "name"));
        string why = Chosen == null ? OptionText.Text(NoChoice) : null;
        Kit.ButtonRow(Parts, "buttons", buttons, new PhoneKit.Cell[]
        {
            new("load", OptionText.Text("Load"), Load, why, Look: PhoneLook.Yellow), new("remove", OptionText.Text("Remove"), AskRemove, why),
        }, size);
    }

    PhonePart Tick(PhoneRect box, int size)
    {
        bool can = host.HasKeys;
        var p = new PhonePart
        {
            Name = "keys", Kind = PhoneKind.Button, Look = PhoneLook.None, Box = box, Row = "name", Tap = () => { keys = !keys; Say(""); }, Why = can ? null : OptionText.Text(NoKeys),
        };
        Kit.Face(p, OptionText.Text("With keys"), size, can ? PhoneKit.White : PhoneKit.OffInk, can && keys ? TickOn : TickOff, M.S(72));
        return p;
    }

    void BuildQuestion((string Text, string Yes, string No, Action OnYes, Action OnNo) q, PhoneRect row, PhoneRect buttons)
    {
        var p = new PhonePart { Name = "question", Kind = PhoneKind.Text, Look = PhoneLook.None, Box = row };
        Parts.Add(Kit.Face(p, q.Text, M.Text(LabelSize), PhoneKit.White));
        Kit.ButtonRow(Parts, "buttons", buttons, new PhoneKit.Cell[]
        {
            new("yes", q.Yes, () => Answer(true), Look: PhoneLook.Yellow), new("no", q.No, () => Answer(false)),
        }, M.Text(LabelSize));
    }

    // ---- what the buttons do

    void Say(string text, uint color = PhoneKit.Good) { note = (text.Replace('\n', ' '), color); Mark(); }
    protected override void Refused(string why) => Say(OptionText.Text(why), PhoneKit.Gold);

    void Ask(string text, string yes, string no, Action onYes, Action onNo = null) { question = (text, yes, no, onYes, onNo); Say(""); }

    void Answer(bool yes)
    {
        if (question is not { } q) return;
        question = null;
        keepLeft = 0;
        Mark();
        (yes ? q.OnYes : q.OnNo)?.Invoke();
    }

    public override void FieldEntered() => Save();

    void Save()
    {
        if (Asking) return;
        string name = SettingsProfiles.CleanName(FieldText);
        if (host.Refusal(name) is { } why) { Refused(why); return; }
        if (profiles.Find(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } old) Ask(OptionText.Chinese ? $"要替换“{old.Name}”吗？" : $"Replace \"{old.Name}\"?", OptionText.Text("Replace"), OptionText.Text("Cancel"), () => Store(name));
        else Store(name);
    }

    void Store(string name) => Try(OptionText.Chinese ? "保存失败：" : "Not saved: ", () =>
    {
        host.Save(name, keys && host.HasKeys);
        profiles = host.List();
        chosen = FieldText = name;
        Say(OptionText.Text("Saved."));
    });

    void AskRemove()
    {
        if (Chosen is not { } p) return;
        Ask(OptionText.Chinese ? $"要删除“{p.Name}”吗？" : $"Remove \"{p.Name}\"?", OptionText.Text("Remove"), OptionText.Text("Cancel"), () => Try(OptionText.Chinese ? "删除失败：" : "Not removed: ", () =>
        {
            host.Remove(p.Name);
            profiles = host.List();
            chosen = null;
            FieldText = FreeName();
            Say(OptionText.Text("Removed."));
        }));
    }

    void Load()
    {
        if (Chosen is not { } p) return;
        Try(OptionText.Chinese ? "加载失败：" : "Not loaded: ", () =>
        {
            var (waits, display) = host.Load(p);
            string loaded = OptionText.Text("Loaded.") + (string.IsNullOrEmpty(waits) ? "" : " " + waits);
            if (display)
            {
                (keepLeft, keepShown) = (GraphicOptionPage.KeepDisplaySeconds, GraphicOptionPage.KeepDisplaySeconds);
                Ask(KeepText, OptionText.Text("Keep"), OptionText.Text("Revert"), () => { host.EndDisplay(true); Say(loaded); }, () => { host.EndDisplay(false); Say(loaded + " " + OptionText.Text(PutBack)); });
            }
            else Say(loaded);
        });
    }

    void Try(string failed, Action what)
    {
        try { what(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            profiles = host.List();
            Say(failed + e.Message, PhoneKit.Bad);
        }
    }

    // ---- the display question's countdown

    string KeepText => OptionText.Chinese ? $"保留当前显示设置吗？{keepShown} 秒后将还原。" : GraphicOptionPage.KeepDisplayQuestion + " Back in " + keepShown.ToString(CultureInfo.InvariantCulture) + " s.";
    public override bool Ticks => keepLeft > 0;

    public override void Tick(double seconds)
    {
        if (keepLeft <= 0) return;
        keepLeft -= seconds;
        if (keepLeft <= 0) { Answer(false); return; }
        int s = (int)Math.Ceiling(keepLeft);
        if (s == keepShown) return;
        keepShown = s;
        if (question is { } q) question = q with { Text = KeepText };
        Mark();
    }

    public override void Back() { if (Asking) Answer(false); else Close(); }
    public override void Leaving() { if (Asking) Answer(false); }
}
