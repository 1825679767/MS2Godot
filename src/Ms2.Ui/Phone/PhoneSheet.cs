namespace Ms2.Ui.Phone;

public enum PhoneLineKind { Head, Main, Small, Socket }

/// <summary>A line of a details panel. <see cref="Right"/>: what stands at its right end, green or red for better or worse.</summary>
public sealed record PhoneLine(PhoneLineKind Kind, IReadOnlyList<PhoneRun> Runs, string Right = null, uint RightColor = PhoneKit.White, string Icon = null)
{
    public PhoneLine(PhoneLineKind kind, string text, uint color, string right = null, uint rightColor = PhoneKit.White, string icon = null)
        : this(kind, new[] { new PhoneRun(text, color) }, right, rightColor, icon) { }

    /// <summary>The colour, or the two, the picture's place is filled with.</summary>
    public uint? Paint { get; init; }
    public uint? Paint2 { get; init; }
    /// <summary>A line is drawn above it, as above a heading.</summary>
    public bool Parted { get; init; }
}

/// <summary>What a details panel shows: the picture and names of a thing, its lines, and what can be done with it.</summary>
public sealed class PhoneSheet
{
    /// <summary>The slot the picture is drawn from (<see cref="PhonePart.Slot"/>, <see cref="PhonePart.Binding"/>).</summary>
    public int Slot = -1;
    public string Binding;
    public string Name = "", Under = "", Limit = "";
    public uint NameColor = PhoneKit.White, UnderColor = 0xccd2da, LimitColor = 0x9be04a;
    /// <summary>Tabs below the head, none when empty.</summary>
    public readonly List<PhoneKit.Cell> Tabs = new();
    public int Tab;
    public readonly List<PhoneLine> Lines = new();
    /// <summary>A row of buttons above the last one.</summary>
    public readonly List<PhoneKit.Cell> Row = new();
    /// <summary>The last row: its main button, and the small ones right of it.</summary>
    public readonly List<PhoneKit.Cell> Small = new();
    public PhoneKit.Cell? Main;
    /// <summary>Said in the middle when there is nothing to show.</summary>
    public string Empty = "";
    public bool Nothing;
    /// <summary>The head has no room for <see cref="Limit"/>.</summary>
    internal bool LimitBelow;

    public void Clear()
    {
        (Slot, Binding, Name, Under, Limit, Tab, Main, Nothing) = (-1, null, "", "", "", 0, null, false);
        LimitBelow = false;
        (NameColor, UnderColor, LimitColor) = (PhoneKit.White, 0xccd2da, 0x9be04a);
        Tabs.Clear(); Lines.Clear(); Row.Clear(); Small.Clear();
    }
}

public abstract partial class PhoneWindow
{
    /// <summary>Lays a sheet out in an area with a list: the head, the tabs, the lines that swipe, the two rows of buttons.</summary>
    protected void BuildSheet(PhoneArea a, PhoneSheet sheet)
    {
        int g = M.Gap;
        var content = ContentOf(a);
        a.List.Clear();
        a.List.Bar = default;
        if (sheet.Nothing)
        {
            a.List.View = default;
            a.List.Content = 0;
            a.List.Sized();
            int size = M.S(44);
            var lines = Kit.Wrap(new[] { new PhoneRun(sheet.Empty, PhoneKit.Quiet) }, size, content.W - 4 * g);
            int first = a.Box.Y + a.Box.H / 2 - (lines.Count - 1) * PhoneKit.LinePitch(size) / 2;
            for (int i = 0; i < lines.Count; i++)
                a.Parts.Add(Kit.Text("empty " + i, lines[i][0].Text, size, PhoneKit.Quiet, content.X + content.W / 2, first + i * PhoneKit.LinePitch(size), PhoneAlign.Middle));
            return;
        }
        int y = content.Y;
        SheetHead(a, sheet, new PhoneRect(content.X, y, content.W, M.Foot));
        y += M.Foot + g;
        if (sheet.Tabs.Count > 0)
        {
            Kit.TabRow(a.Parts, a.Name + " tabs", new PhoneRect(content.X, y, content.W, M.Button), sheet.Tabs, sheet.Tab, M.Big);
            y += M.Button + g;
        }
        int bottom = FootTop - g;
        SheetFoot(a, sheet, content);
        if (sheet.Row.Count > 0)
        {
            Kit.ButtonRow(a.Parts, a.Name + " row", new PhoneRect(content.X, bottom - M.Button, content.W, M.Button), sheet.Row, M.Small);
            bottom -= M.Button + g;
        }
        SheetLines(a, sheet, new PhoneRect(content.X, y, content.W, bottom - y));
    }

    /// <summary>The picture, the name and the lines under it, in <paramref name="box"/>; before <see cref="SheetLines"/>. For a window that places the head itself.</summary>
    protected void SheetHead(PhoneArea a, PhoneSheet sheet, PhoneRect box)
    {
        a.Parts.Add(new PhonePart { Name = a.Name + " picture", Kind = PhoneKind.Slot, Look = PhoneLook.Slot, Box = new PhoneRect(box.X, box.Y, box.H, box.H), Slot = sheet.Slot, Binding = sheet.Binding });
        int x = box.X + box.H + M.Gap, w = box.Right - M.Gap - x, under = M.S(36);
        var texts = new List<(string Text, int Size, uint Color)>();
        var (names, size) = Kit.Fit(sheet.Name, M.Big, w, box.H, 1);
        if (names[0].EndsWith('\u2026') || size < M.S(40)) (names, size) = Kit.Fit(sheet.Name, M.S(40), w, box.H - 2 * under, 2);
        foreach (var n in names) texts.Add((n, size, sheet.NameColor));
        if (sheet.Under.Length > 0) texts.Add((sheet.Under, under, sheet.UnderColor));
        // three lines have room: with a name of two and a line under it, the limit is the first of the lines
        sheet.LimitBelow = sheet.Limit.Length > 0 && texts.Count > 2;
        if (sheet.Limit.Length > 0 && !sheet.LimitBelow) texts.Add((sheet.Limit, under, sheet.LimitColor));
        // every line stands in the middle of an equal share of the picture's height
        for (int i = 0; i < texts.Count; i++)
        {
            int middle = box.Y + (int)Math.Round((i + 0.5) * box.H / texts.Count);
            a.Parts.Add(Kit.Text(a.Name + " head " + i, texts[i].Text, texts[i].Size, texts[i].Color, x, middle, width: w));
        }
    }

    void SheetFoot(PhoneArea a, PhoneSheet sheet, PhoneRect content)
    {
        int g = M.Gap, quarter = (content.W - 3 * g) / 4, small = sheet.Small.Count * (quarter + g), x = content.X;
        string row = a.Name + " foot";
        void Add(in PhoneKit.Cell c, PhonePart p)
        {
            (p.Key, p.Again) = (c.Key, c.Again);
            a.Parts.Add(p);
        }
        if (sheet.Main is { } m)
        {
            Add(m, Kit.Button(m.Name, new PhoneRect(x, FootTop, content.W - small, M.Foot), m.Label, m.Tap, PhoneLook.Yellow, m.Why, M.Big, m.Icon, M.S(56), row: row));
            x = content.Right - small + g;
        }
        else if (sheet.Small.Count > 0) quarter = (content.W - (sheet.Small.Count - 1) * g) / sheet.Small.Count;
        foreach (var c in sheet.Small)
        {
            Add(c, Kit.Button(c.Name, new PhoneRect(x, FootTop, quarter, M.Foot), c.Label, c.Tap, c.Look, c.Why, M.Small, c.Icon, M.S(44), row: row));
            x += quarter + g;
        }
    }

    /// <summary>The list of the lines, in <paramref name="room"/>. For a window that places the lines itself.</summary>
    /// <param name="limit">The limit the head had no room for; the list begins with it.</param>
    protected void SheetLines(PhoneArea a, PhoneSheet sheet, PhoneRect room)
    {
        int g = M.Gap, pitch = Math.Max(M.S(60), M.Text(60)), head = M.Text(42), main = M.Text(40), small = M.Text(36), socket = M.S(52);
        int whole = Math.Max(1, room.H / pitch);
        var list = a.List;
        list.View = new PhoneRect(room.X, room.Y + (room.H - whole * pitch) / 2, room.W, whole * pitch);
        list.Row = pitch;
        int y = 0, n = 0;
        IEnumerable<PhoneLine> lines = sheet.Lines;
        if (sheet.LimitBelow) lines = lines.Prepend(new PhoneLine(PhoneLineKind.Small, sheet.Limit, sheet.LimitColor));
        foreach (var line in lines)
        {
            int size = line.Kind switch { PhoneLineKind.Head => head, PhoneLineKind.Small => small, _ => main };
            int x = g, right = room.W - g;
            if ((line.Kind == PhoneLineKind.Head || line.Parted) && y > 0) list.Parts.Add(Kit.Divider(0, y, room.W));
            if (line.Icon != null)
            {
                var box = new PhoneRect(x, y + (pitch - socket) / 2, socket, socket);
                var p = new PhonePart { Name = a.Name + " picture " + n, Kind = PhoneKind.Picture, Look = PhoneLook.Slot, Box = box };
                if (line.Paint is { } paint)
                {
                    var fill = box.Less(M.S(8));
                    p.Icons.Add(new PhoneIcon(PhoneIcon.Fill, fill, paint));
                    if (line.Paint2 is { } second) p.Icons.Add(new PhoneIcon(PhoneIcon.Fill, new PhoneRect(fill.X + fill.W / 2, fill.Y, fill.W - fill.W / 2, fill.H), second));
                }
                else if (line.Icon.Length > 0) p.Icons.Add(new PhoneIcon(line.Icon, box.Less(Math.Max(1, M.S(4)))));
                list.Parts.Add(p);
                x += socket + g;
            }
            if (!string.IsNullOrEmpty(line.Right))
            {
                var p = Kit.Text(a.Name + " value " + n, line.Right, M.Text(42), line.RightColor, right, y + pitch / 2, PhoneAlign.Right, room.W * 0.4);
                list.Parts.Add(p);
                right = p.Box.X - g;
            }
            foreach (var runs in Kit.Wrap(line.Runs, size, right - x))
            {
                var p = new PhonePart { Name = a.Name + " line " + n++, Kind = PhoneKind.Text, Look = PhoneLook.None, LabelSize = size };
                double at = x, first = 0;       // where the pen is, and how far the line's first letter is from it
                foreach (var run in runs)
                {
                    if (run.Icon != null)
                    {
                        int high = PhoneKit.SignHeight(size), wide = Kit.SignWidth(run.Icon, size);
                        p.Icons.Add(new PhoneIcon(run.Icon, new PhoneRect((int)Math.Round(at), y + (pitch - high) / 2, wide, high)));
                        at += wide + PhoneKit.SignGap(size);
                        continue;
                    }
                    if (run.Text.Length == 0) continue;
                    double ink = Kit.Font.Ink(run.Text, size).Left;
                    if (p.Label == null && p.Icons.Count == 0) first = ink;
                    p.Texts.Add(new PhoneText(run.Text, size, run.Color, (int)Math.Round(at + ink - first), y + pitch / 2));
                    p.Label += run.Text;
                    at += Kit.Advance(run.Text, size);
                }
                int cap = (int)Math.Ceiling(Kit.Font.Cap(size));
                p.Box = new PhoneRect(x, y + (pitch - cap) / 2, Math.Max(1, (int)Math.Ceiling(at) - x), cap);
                list.Parts.Add(p);
                y += pitch;
            }
        }
        list.Content = y;
        list.Sized();
        if (y > list.View.H) list.Bar = new PhoneRect(a.Box.Right - M.S(13), list.View.Y, M.S(6), list.View.H);
    }
}
