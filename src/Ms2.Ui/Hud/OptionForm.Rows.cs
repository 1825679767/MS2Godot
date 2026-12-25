using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

public sealed partial class OptionForm
{
    // Where our rows stand. Under a line a tick begins 11 lower, a slider's label 7 (the slider 23 under it), a drop list 12 with its
    // label 6 lower; the next row and the next line follow at the steps of the client's Sound and Graphics pages. A page of the client's
    // whose own sliders stand wider keeps its own steps.
    const double FirstLine = 3, LineToCheck = 11, CheckPitch = 32, CheckToLine = 34, LineToLabel = 7, LabelToSlider = 23, SliderToLine = 23,
        LineToDrop = 12, DropToLabel = 6, DropPitch = 35, DropToLine = 42, DropGap = 12, HeadingToRow = 29, RowToNote = 27, DropToNote = 32,
        NoteToRow = 29, NoteToLine = 31, NoteX = 46, LabelX = 16, CheckX = 20.35, CheckWidth = 451.9, LineX = 1.3, SliderX = 23, SliderWidth = 276, LabelHeight = 24;
    public const double DropWidth = 210, ButtonWidth = 190, FieldWidth = 60, TabWidth = 487;

    static string HeadingName(int row) => "m_ownHeader" + row;

    /// <summary>A page's rows are made when it is first shown or searched, and again when the dialog gives it other ones.</summary>
    void Build(OptionSheet sheet)
    {
        var own = sheet.Own != null ? sheet.Own.Rows : dialog.GetPageByIndex(sheet.Index)?.Extras?.Rows;
        if (sheet.rows != null && ReferenceEquals(own, sheet.ownRows)) return;
        var before = sheet.rows == null ? null : new Dictionary<string, OptionControl>(sheet.byName);
        sheet.rows = new List<OptionControl>();
        sheet.byName.Clear();
        sheet.ownRows = own;
        AddClientParts(sheet, before);
        if (own is { Count: > 0 }) AddOwnParts(sheet, own);
        foreach (var c in sheet.rows) if (c.Name.Length > 0) sheet.byName.TryAdd(c.Name, c);
        if (sheet.Key == 6) Hiding(sheet);
        Place(sheet);
        clientStale = dimStale = true;
    }

    void AddClientParts(OptionSheet sheet, Dictionary<string, OptionControl> before)
    {
        if (sheet.Key == 0) return;
        string symbol = OptionRows.SymbolOf(sheet.Key);
        foreach (var d in OptionRows.Of(sheet.Key))
        {
            if (d.Feature != 0 && !dialog.Host.IsFeatureEnabled(d.Feature)) continue;
            string needs = d.Needs ?? d.Clip ?? d.Name;
            if (needs != null && !hasControl(symbol, needs)) continue;
            if (d.Name != null && before?.GetValueOrDefault(d.Name) is { Own: false } kept) { sheet.rows.Add(kept); continue; }
            sheet.rows.Add(new OptionControl
            {
                Kind = d.Kind, Name = d.Name ?? "", Label = d.Text ?? "", Def = d, X = d.X, Width = d.Width, Height = d.Height,
                Min = d.Min, Max = d.Max, Step = d.Step, Value = d.Min, Group = d.Group, Tip = d.Tip, PictureTip = d.PictureTip,
                MaxChars = d.Kind == OptionKind.Input ? 4 : 0, Shown = d.Clip == null, Enabled = d.Name != "m_shimmer",
                Items = Choices(d.Name), Index = Choices(d.Name).Count > 0 ? 0 : -1,      // a list the dialog fills has nothing chosen before
            });
        }
    }

    /// <summary>The entries of the lists that never change; the others come from the dialog.</summary>
    static IReadOnlyList<string> Choices(string name) => name != null && OptionRows.Lists.TryGetValue(name, out var items) ? items : Array.Empty<string>();

    void AddOwnParts(OptionSheet sheet, IReadOnlyList<OwnRow> rows)
    {
        if (sheet.Key != 0) sheet.rows.Add(new OptionControl { Kind = OptionKind.Line, Own = true, Row = -2, X = LineX, Width = TabWidth, Height = 2 });
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            OptionControl Label(OptionControl owner)
            {
                var label = new OptionControl
                {
                    Kind = OptionKind.Heading, Own = true, Row = r, Name = ExperimentalOptionPage.LabelName(row.Name), Label = row.Text ?? "",
                    Height = LabelHeight, Owner = owner, Tip = owner.Tip,
                };
                sheet.rows.Add(label);
                return label;
            }
            string tip = string.IsNullOrEmpty(row.Tip) ? null : OptionTooltips.Localize(row.Tip);
            switch (row.Kind)
            {
                case OwnRowKind.Line:
                    sheet.rows.Add(new OptionControl { Kind = OptionKind.Line, Own = true, Row = r, X = LineX, Width = TabWidth, Height = 2 });
                    break;
                case OwnRowKind.Header:
                    sheet.rows.Add(new OptionControl { Kind = OptionKind.Heading, Own = true, Row = r, Name = HeadingName(r), Label = row.Text ?? "", Height = LabelHeight });
                    break;
                case OwnRowKind.Note:
                    sheet.rows.Add(new OptionControl { Kind = OptionKind.Note, Own = true, Row = r, Name = row.Name, Label = row.Text ?? "", Height = LabelHeight });
                    break;
                case OwnRowKind.Check:
                    sheet.rows.Add(new OptionControl
                    { Kind = OptionKind.Check, Own = true, Row = r, Name = row.Name, Label = row.Text ?? "", Height = OptionRows.RowHeight, Tip = tip });
                    break;
                case OwnRowKind.Button:
                    sheet.rows.Add(new OptionControl
                    { Kind = OptionKind.Button, Own = true, Row = r, Name = row.Name, Label = row.Text ?? "", Width = ButtonWidth, Height = 29, Tip = tip });
                    break;
                case OwnRowKind.Slider:
                    var slider = new OptionControl
                    {
                        Kind = OptionKind.Slider, Own = true, Row = r, Name = row.Name, X = SliderX, Width = SliderWidth, Height = OptionRows.RowHeight,
                        Min = row.Min, Max = row.Max, Step = row.Step, Value = row.Min, Tip = tip,
                    };
                    Label(slider);
                    sheet.rows.Add(slider);
                    break;
                case OwnRowKind.Choice:
                    var drop = new OptionControl
                    {
                        Kind = OptionKind.Drop, Own = true, Row = r, Name = row.Name, Width = DropWidth, Height = 30, Tip = tip,
                        Items = row.Items ?? Array.Empty<string>(), Index = 0, MenuRows = Math.Clamp(row.Items?.Length ?? 1, 1, 8),
                    };
                    Label(drop);
                    sheet.rows.Add(drop);
                    if (!string.IsNullOrEmpty(row.SecondaryName))
                        sheet.rows.Add(new OptionControl
                        { Kind = OptionKind.Input, Own = true, Row = r, Name = row.SecondaryName, Width = FieldWidth, Height = 30, MaxChars = 4 });
                    break;
            }
        }
    }

    /// <summary>The player's text size changed: the rows stand anew, nothing of their state changes.</summary>
    public void Relayout()
    {
        foreach (var g in groups) foreach (var s in g.Sheets) if (s.rows != null) Place(s);
        Touch();
    }

    void Place(OptionSheet sheet)
    {
        double moved = 0;
        foreach (var c in sheet.rows)
        {
            if (c.Def is not { } d) continue;
            c.Y = d.Y + moved;
            if (c.Shown) moved += d.Adds;
        }
        double lineY = FirstLine, toLabel = LineToLabel, toLine = SliderToLine, lineX = LineX, checkX = CheckX;
        if (sheet.Key != 0)
        {
            Steps(sheet, ref toLabel, ref toLine);
            lineY = ClientEnd(sheet, toLine, out bool endsWithLine);
            if (sheet.rows.Find(c => c.Def != null && c.Kind == OptionKind.Check) is { } tick) checkX = tick.X;
            lineX = CommonLineX(sheet);
            if (sheet.rows.Find(c => c.Own && c.Row == -2) is { } split) (split.X, split.Y, split.Shown) = (lineX, lineY, !endsWithLine);
        }
        sheet.Height = sheet.ownRows is { Count: > 0 } ? PlaceOwn(sheet, lineY, toLabel, toLine, checkX, lineX) : lineY;
        // the movie counts the Status page up to where its last row begins, shown or not
        if (sheet.Key == 3) sheet.Height = sheet.rows.Find(c => c.Name == "m_displayHideHighlightMenu")?.Y ?? sheet.rows.Max(c => c.Y) + CheckPitch;
    }

    /// <summary>The page's own steps from a line to a slider's label and from the slider to the next line.</summary>
    static void Steps(OptionSheet sheet, ref double toLabel, ref double toLine)
    {
        const double near = 45;   // less than one row past the widest step
        foreach (var s in sheet.rows)
        {
            if (s.Def == null || !s.Shown || s.Kind != OptionKind.Slider) continue;
            double above = double.PositiveInfinity, below = double.PositiveInfinity;
            foreach (var l in sheet.rows)
            {
                if (l.Def == null || !l.Shown || l.Kind != OptionKind.Line) continue;
                double d = l.Y - s.Y;
                if (d < 0) above = Math.Min(above, -d); else if (d > 0) below = Math.Min(below, d);
            }
            if (above >= near || below >= near || above <= LabelToSlider) continue;
            (toLabel, toLine) = (above - LabelToSlider, below);
            return;
        }
    }

    /// <summary>Where our rows begin on a page of the client's: at its last line when it ends with one, else one step under its last
    /// row.</summary>
    static double ClientEnd(OptionSheet sheet, double sliderToLine, out bool endsWithLine)
    {
        double line = -1, top = -1, end = 0;
        foreach (var c in sheet.rows)
        {
            if (c.Def == null || !c.Shown) continue;
            if (c.Kind == OptionKind.Line) { line = Math.Max(line, c.Y); continue; }
            top = Math.Max(top, c.Y);
            end = Math.Max(end, c.Kind == OptionKind.Slider ? c.Y + sliderToLine : c.Y + c.Height + CheckToLine - OptionRows.RowHeight);
        }
        endsWithLine = line >= 0 && line >= top;
        return endsWithLine ? line : end;
    }

    static double CommonLineX(OptionSheet sheet)
    {
        double best = LineX;
        int most = 0;
        foreach (var l in sheet.rows)
        {
            if (l.Def == null || l.Kind != OptionKind.Line || !l.Shown) continue;
            int n = 0;
            foreach (var o in sheet.rows) if (o.Def != null && o.Kind == OptionKind.Line && o.Shown && o.X == l.X) n++;
            if (n > most) (best, most) = (l.X, n);
        }
        return best;
    }

    double PlaceOwn(OptionSheet sheet, double lineY, double toLabel, double toLine, double checkX, double lineX)
    {
        double pageEnd = lineX + TabWidth;
        double next = double.NaN, end = lineY, lastY = lineY;
        var last = OptionKind.Line;
        double Row(double underLine) => double.IsNaN(next) ? lineY + underLine : next;
        // the drop lists of a run stand right of the run's longest label
        var run = new List<(OptionControl Label, OptionControl Drop, OptionControl Field)>();
        void EndRun()
        {
            if (run.Count == 0) return;
            double widest = 0, w = DropWidth;
            foreach (var (label, _, field) in run)
            {
                widest = Math.Max(widest, textWidth(Read(label.Label)));
                if (field != null) w = Math.Max(w, DropWidth + DropGap + field.Width);
            }
            double x = LabelX + Math.Ceiling(widest) + DropGap;
            if (x + w > pageEnd) x = Math.Max(LabelX, pageEnd - w);
            foreach (var (label, drop, field) in run)
            {
                drop.X = x;
                if (field != null) field.X = x + DropWidth + DropGap;
                (label.X, label.Width) = (LabelX, x - DropGap / 2 - LabelX);
            }
            run.Clear();
        }
        for (int i = 0; i < sheet.rows.Count; i++)
        {
            var c = sheet.rows[i];
            if (!c.Own || c.Row < 0) continue;
            if (c.Kind is OptionKind.Line or OptionKind.Heading && c.Owner == null) EndRun();
            switch (c.Kind)
            {
                case OptionKind.Line:
                    (c.X, c.Y) = (lineX, end);
                    lineY = end;
                    next = double.NaN;
                    break;
                case OptionKind.Heading when c.Owner == null:
                    (c.X, c.Y, c.Width) = (LabelX, Row(toLabel), pageEnd - LabelX - 8);
                    next = c.Y + HeadingToRow;
                    end = next + CheckToLine;
                    break;
                case OptionKind.Check or OptionKind.Button:
                    (c.X, c.Y) = (checkX, Row(LineToCheck));
                    c.Width = c.Kind == OptionKind.Check ? CheckWidth : ButtonWidth;
                    (next, end, lastY) = (c.Y + CheckPitch, c.Y + CheckToLine, c.Y);
                    break;
                case OptionKind.Heading when c.Owner.Kind == OptionKind.Slider:
                    (c.X, c.Y, c.Width) = (LabelX, Row(toLabel), pageEnd - LabelX - 8);
                    c.Owner.Y = c.Y + LabelToSlider;
                    (next, end, lastY) = (c.Owner.Y + CheckPitch, c.Owner.Y + toLine, c.Owner.Y);
                    break;
                case OptionKind.Heading:
                    double y = Row(LineToDrop);
                    c.Y = y + DropToLabel;
                    c.Owner.Y = y;
                    var field = i + 2 < sheet.rows.Count && sheet.rows[i + 2] is { Own: true, Kind: OptionKind.Input } f && f.Row == c.Row ? f : null;
                    if (field != null) field.Y = y;
                    run.Add((c, c.Owner, field));
                    (next, end, lastY) = (y + DropPitch, y + DropToLine, y);
                    break;
                case OptionKind.Note:
                    (c.X, c.Y) = (last == OptionKind.Check ? NoteX : LabelX, lastY + (last == OptionKind.Drop ? DropToNote : RowToNote));
                    c.Width = pageEnd - c.X - 8;
                    (next, end) = (c.Y + NoteToRow, c.Y + NoteToLine);
                    break;
            }
            if (c.Kind is not (OptionKind.Note or OptionKind.Input)) last = c.Kind;     // a field belongs to the list before it
        }
        EndRun();
        return end;
    }
}
