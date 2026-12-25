using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Phone;

/// <summary>What the map pins window asks of the game.</summary>
public interface IPinsHost
{
    /// <summary>Why there are no pins here now, null when there are.</summary>
    string Refusal { get; }
    IReadOnlyList<MapPin> List();
    /// <summary>Sets a pin where the player stands. Returns why not, null when it stands.</summary>
    string AddHere(string name);
    string Rename(MapPin pin, string name);
    void Remove(MapPin pin);
    /// <summary>The player has a mouse to point at the minimap with.</summary>
    bool HasMouse { get; }
}

/// <summary>The window of the player's own marks on this map's minimap: set one where the player stands, name it, take it off.</summary>
public sealed class PinsView : SmallWindow
{
    readonly IPinsHost host;
    IReadOnlyList<MapPin> pins;
    MapPin chosen;
    (string Text, uint Color) note;

    /// <param name="chosen">the pin the player clicked on</param>
    /// <param name="refused">why a pin was not set, when that opened the window</param>
    public PinsView(IPinsHost host, MapPin chosen = null, string refused = null)
    {
        this.host = host;
        pins = host.List();
        if (chosen != null && pins.Contains(chosen)) this.chosen = chosen;
        FieldText = this.chosen?.Name ?? MapPins.FreeName(pins);
        if (refused != null) note = (refused, PhoneKit.Gold);
    }

    public const string Heading = "Map pins", Empty = "No pins on this map yet.", NoChoice = "Choose a pin first.",
        HintMouse = "Shift+click on the minimap sets a pin there.", HintTouch = "Choose a pin to rename or remove it.",
        HintPlace = "\"Pin my place\" sets a pin where you stand.",
        Added = "The pin is set.", Renamed = "Renamed.", Removed = "Removed.";
    const int Columns = 3, Rows = MapPins.MaxPerMap / Columns, Gap = 16, NoteHeight = 140;
    const int GridHeight = Rows * Cell + (Rows + 1) * Gap;

    public override int ReferenceWidth => 1700;
    public override int ReferenceHeight => TitleBar + Gap + GridHeight + 3 * Gap + 2 * Cell + NoteHeight + Gap + Edge;
    protected override string Title => OptionText.Text(Heading);
    protected override int CellRows => Rows + 2;
    protected override int Spare => NoteHeight - 80;
    public override int FieldLength => MapPins.MaxNameLength;
    protected override string FirstFocus => chosen != null ? "pin " + IndexOf(chosen) : "add";

    int IndexOf(MapPin pin) { for (int i = 0; i < pins.Count; i++) if (pins[i] == pin) return i; return -1; }

    /// <summary>A question stands where the name and the buttons were.</summary>
    public bool Asking { get; private set; }
    public string Note => note.Text ?? "";
    public MapPin Chosen => chosen;

    protected override void Build()
    {
        int cell = CellHeight, gap = M.Gap;
        var grid = Grid(Rows, cell);
        Parts.Add(new PhonePart { Name = "list", Kind = PhoneKind.Panel, Look = PhoneLook.Panel, Box = grid });
        if (pins.Count == 0)
            Parts.Add(Kit.Text("empty", OptionText.Text(host.Refusal ?? Empty), M.Text(NoteSize), PhoneKit.Quiet, grid.X + grid.W / 2, grid.Y + grid.H / 2, PhoneAlign.Middle, grid.W - 2 * M.TextMargin));
        int wide = (grid.W - (Columns + 1) * gap) / Columns;
        // one text size for all names: the longest name's
        int size = M.Text(LabelSize);
        foreach (var p in pins) size = Math.Min(size, NameOn(new PhoneRect(0, 0, wide, cell), p, size).LabelSize);
        for (int i = 0; i < pins.Count; i++)
        {
            int col = i % Columns;
            // what the division leaves over is shared by the two gaps in the middle
            int x = col == 0 ? grid.X + gap : col == Columns - 1 ? grid.Right - gap - wide : grid.X + (grid.W - wide) / 2;
            Parts.Add(Pin("pin " + i, pins[i], new PhoneRect(x, grid.Y + gap + i / Columns * (cell + gap), wide, cell), size));
        }
        PhoneRect row = Below(grid, cell), buttons = Below(row, cell);
        if (Asking) BuildQuestion(row, buttons); else BuildActions(row, buttons);
        var foot = Rest(buttons);
        var (text, color) = Note.Length > 0 ? note : (OptionText.Text(Asking || host.Refusal != null ? "" : host.HasMouse ? HintMouse : pins.Count > 0 && chosen == null ? HintTouch : HintPlace), PhoneKit.Quiet);
        if (text.Length == 0) return;
        Parts.Add(Kit.Face(new PhonePart { Name = "note", Kind = PhoneKind.Text, Look = PhoneLook.None, Box = foot }, text, M.Text(NoteSize), color));
    }

    PhonePart NameOn(PhoneRect box, MapPin p, int size) =>
        Kit.Text("", p.Name, size, p == chosen ? PhoneKit.Ink : PhoneKit.OnCell, box.X + 2 * M.TextMargin, box.Y + box.H / 2, width: box.W - 4 * M.TextMargin);

    PhonePart Pin(string name, MapPin p, PhoneRect box, int size)
    {
        bool on = p == chosen;
        var part = new PhonePart
        {
            Name = name, Kind = PhoneKind.Slot, Look = on ? PhoneLook.CellOn : PhoneLook.Cell, Box = box, Row = "pins", Label = p.Name,
            Tap = () => { if (Asking) return; chosen = p; FieldText = p.Name; Say(""); },
        };
        var text = NameOn(box, p, size);
        part.Texts.AddRange(text.Texts);
        part.LabelSize = text.LabelSize;
        return part;
    }

    void BuildActions(PhoneRect row, PhoneRect buttons)
    {
        int size = M.Text(LabelSize), rename = M.S(400);
        string none = OptionText.Text(host.Refusal ?? (chosen == null ? NoChoice : null));
        Field = new PhoneRect(row.X, row.Y, row.W - rename - M.Gap, row.H);
        Parts.Add(new PhonePart { Name = "name", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = Field, Row = "name", Tap = () => WantsField?.Invoke() });
        Kit.ButtonRow(Parts, "name", new PhoneRect(row.Right - rename, row.Y, rename, row.H), new PhoneKit.Cell[] { new("rename", OptionText.Text("Rename"), Rename, none) }, size);
        Kit.ButtonRow(Parts, "buttons", buttons, new PhoneKit.Cell[]
        {
            new("add", OptionText.Text("Pin my place"), Add, OptionText.Text(host.Refusal), Look: PhoneLook.Yellow), new("remove", OptionText.Text("Remove"), () => { Asking = true; Say(""); }, none),
        }, size);
    }

    void BuildQuestion(PhoneRect row, PhoneRect buttons)
    {
        var p = new PhonePart { Name = "question", Kind = PhoneKind.Text, Look = PhoneLook.None, Box = row };
        Parts.Add(Kit.Face(p, OptionText.Chinese ? $"要删除“{chosen.Name}”吗？" : $"Remove \"{chosen.Name}\"?", M.Text(LabelSize), PhoneKit.White));
        Kit.ButtonRow(Parts, "buttons", buttons, new PhoneKit.Cell[]
        {
            new("yes", OptionText.Text("Remove"), () => Answer(true), Look: PhoneLook.Yellow), new("no", OptionText.Text("Cancel"), () => Answer(false)),
        }, M.Text(LabelSize));
    }

    // ---- what the buttons do

    void Say(string text, uint color = PhoneKit.Good) { note = (OptionText.Text(text), color); Mark(); }
    protected override void Refused(string why) => Say(why, PhoneKit.Gold);

    void Answer(bool yes)
    {
        if (!Asking) return;
        Asking = false;
        Say("");
        if (!yes) return;
        host.Remove(chosen);
        pins = host.List();
        bool gone = !pins.Contains(chosen);
        if (gone) { chosen = null; FieldText = MapPins.FreeName(pins); Say(Removed); }
        else Refused(MapPins.NotSaved);
    }

    /// <summary>Enter in the name: the chosen pin gets it, else a new one.</summary>
    public override void FieldEntered() { if (Asking) return; if (chosen != null) Rename(); else Add(); }

    void Rename()
    {
        if (host.Refusal is { } none) { Refused(none); return; }
        if (chosen == null) { Refused(NoChoice); return; }
        int at = IndexOf(chosen);
        string why = host.Rename(chosen, FieldText);
        pins = host.List();
        chosen = why == null && at >= 0 && at < pins.Count ? pins[at] : pins.Contains(chosen) ? chosen : null;
        if (why != null) { Refused(why); return; }
        FieldText = chosen?.Name ?? MapPins.FreeName(pins);
        Say(Renamed);
    }

    void Add()
    {
        if (host.Refusal is { } none) { Refused(none); return; }
        // the name of the chosen pin is no name for another one
        string name = chosen != null && MapPins.CleanName(FieldText) == chosen.Name ? MapPins.FreeName(pins) : FieldText;
        if (host.AddHere(name) is { } why) { Refused(why); return; }
        pins = host.List();
        chosen = pins.Count > 0 ? pins[^1] : null;
        FieldText = chosen?.Name ?? "";
        Say(Added);
    }

    public override void Back() { if (Asking) Answer(false); else Close(); }
    public override void Leaving() => Asking = false;
}
