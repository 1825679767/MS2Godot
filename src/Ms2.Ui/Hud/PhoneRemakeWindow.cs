using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Change Attributes window laid out for fingers: the item with its bonus attributes, each with its lock; the bag's items, and in
/// their place the two sets to choose from once the server has rolled; and what the change takes with the button under it. What it shows
/// and what its buttons do are the desktop window's (<see cref="RemakeWindowState"/>).
/// </summary>
public sealed class PhoneRemakeWindow : PhoneUpgradeWindow
{
    const int MaterialPlaces = 3;

    /// <summary>The rules of the window, whose changes mark the areas that show them.</summary>
    sealed class Table(PhoneRemakeWindow w) : RemakeWindowState, IRemakeWindow
    {
        public bool Going => Runs;
        public override bool CoversStage => true;
        public void Go(double dt) => Step(dt);
        protected override void Mark(RemakeDirty what) => w.Take(what);
        protected override void SlotFilled(string binding) => w.Filled(binding);
        public bool StepBack() => w.TakeBack();
    }
    readonly Table table;
    public RemakeWindowState State => table;
    internal IRemakeWindow Seam => table;

    RemakeDirty film;
    bool keptShown;

    public PhoneRemakeWindow(PhoneKit kit) : base(kit) => table = new Table(this);

    public void Start()
    {
        SetTitle(T("$s_inventory_item_remakeoption"), null);
        MarkAll();
    }

    // ---- changes

    public override bool ShowsFilm => table.Phase is RemakePhase.Film or RemakePhase.Choice or RemakePhase.Applied;

    /// <summary>What the film has to draw anew since this was last asked.</summary>
    public RemakeDirty TakeFilm()
    {
        var f = film;
        film = RemakeDirty.None;
        return f;
    }

    void Take(RemakeDirty what)
    {
        if (ShowsFilm) film |= what & (RemakeDirty.Motion | RemakeDirty.Info);
        // the kept attributes come when the item has reached its last place
        bool kept = table.Phase == RemakePhase.Applied && table.Frame >= RemakeWindowState.KeepRest;
        if (kept != keptShown) { keptShown = kept; Mark(item); }
        if ((what & (RemakeDirty.Info | RemakeDirty.Values | RemakeDirty.Locks)) != 0) Mark(item);
        if ((what & (RemakeDirty.Info | RemakeDirty.Items | RemakeDirty.Boxes)) != 0) Mark(items);
        if ((what & (RemakeDirty.Info | RemakeDirty.Values | RemakeDirty.Button)) != 0) Mark(materials);
        Wake();
    }

    void Filled(string binding)
    {
        Fill(binding);
        if (ShowsFilm && binding == table.Outcome?.Binding) film |= RemakeDirty.Info;
        Wake();
    }

    public override bool Dirty => base.Dirty || film != RemakeDirty.None;
    public override bool Counting => base.Counting || table.Going;
    public override void Advance(double dt)
    {
        base.Advance(dt);
        table.Go(dt);
    }

    // ---- layout

    protected override void BuildItem()
    {
        values.Clear();
        if (ShowsFilm)
        {
            NoList(item);
            if (keptShown && table.Kept is { } kept) BuildKept(kept.Text);
            return;
        }
        if (table.Phase == RemakePhase.Empty || table.Shown is not { } s)
        {
            (values.Nothing, values.Empty) = (true, T("$s_itemremake_item_select"));
            BuildSheet(item, values);
            return;
        }
        values.Under = PhoneMarkup.Text(s.Count ?? "");
        var room = Head(s.ItemName, s.EnchantItem);
        var lines = PhoneMarkup.Plain(s.Option ?? "", PhoneKit.White, PhoneLineKind.Main);
        var sale = PhoneMarkup.Plain(s.SaleDesc ?? "", PhoneKit.Gold, PhoneLineKind.Small);
        if (!table.HasLocks)
        {
            values.Lines.AddRange(lines);
            values.Lines.AddRange(sale);
            SheetLines(item, values, room);
            return;
        }
        BuildLocks(room, lines, Math.Max(0, lines.Count - (int)s.OptionCount), sale);
    }

    /// <summary>The attributes as rows to tap: the one with the golden lock stays as it is in the change.</summary>
    void BuildLocks(PhoneRect room, List<PhoneLine> lines, int first, List<PhoneLine> sale)
    {
        int g = M.Gap, sign = M.S(52), signWide = (int)Math.Round(sign * Kit.Font.Shape("lock")), text = room.W - 5 * g - signWide;
        int size = M.Text(40), least = Math.Min(size, M.S(36));
        var rows = new List<List<PhoneRun[]>>();
        int Pitch() => PhoneKit.LinePitch(size);
        int High(int row) => Math.Max(M.Button, rows[row].Count * Pitch() + 2 * g);
        int whole;
        while (true)
        {
            rows.Clear();
            whole = 0;
            for (int i = 0; i < lines.Count + sale.Count; i++)
            {
                bool own = i >= first && i < lines.Count;
                rows.Add(Wrap((i < lines.Count ? lines[i] : sale[i - lines.Count]).Runs, size, own ? text : room.W - 2 * g));
                whole += own ? High(i) + g : rows[i].Count * Pitch();
            }
            if (whole <= room.H || size <= least) break;
            size = Math.Max(least, size - 2);
        }
        var list = item.List;
        list.View = room;
        list.Row = M.Button + g;
        int y = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            if (i < first || i >= lines.Count)
            {
                foreach (var runs in rows[i]) { list.Parts.Add(Kit.Line("item line " + list.Parts.Count, runs, size, g, y, Pitch())); y += Pitch(); }
                continue;
            }
            int n = i - first, high = High(i);
            bool on = table.Locked == n;
            var p = new PhonePart
            {
                Name = "lock " + n, Kind = PhoneKind.Slot, Look = on ? PhoneLook.CardOn : PhoneLook.Card, Box = new PhoneRect(0, y, room.W, high),
                Tap = () => table.ToggleLock(n),
            };
            Lines(p, rows[i], size, 2 * g, y + (high - rows[i].Count * Pitch()) / 2);
            p.Icons.Add(new PhoneIcon("lock", new PhoneRect(room.W - 2 * g - signWide, y + (high - sign) / 2, signWide, sign), on ? PhoneKit.Gold : PhoneKit.Quiet));
            list.Parts.Add(p);
            y += high + g;
        }
        list.Content = Math.Max(0, y - (sale.Count == 0 ? g : 0));
        list.Sized();
        if (list.Content > room.H) list.Bar = new PhoneRect(item.Box.Right - M.S(13), room.Y, M.S(6), room.H);
    }

    /// <summary>Lines of a text as a part's own.</summary>
    void Lines(PhonePart p, List<PhoneRun[]> lines, int size, int x, int y)
    {
        int pitch = PhoneKit.LinePitch(size);
        foreach (var runs in lines) { p.Texts.AddRange(Kit.Line(p.Name, runs, size, x, y, pitch).Texts); y += pitch; }
    }

    /// <summary>The lines of a text; what stands in brackets, the range of an attribute, is not divided where it has room in one line.</summary>
    List<PhoneRun[]> Wrap(IReadOnlyList<PhoneRun> runs, int size, int width)
    {
        const char kept = '\u00a0';
        var whole = new PhoneRun[runs.Count];
        for (int i = 0; i < whole.Length; i++)
        {
            whole[i] = runs[i];
            if (runs[i].Text is not { } text || text.IndexOf('(') is not (>= 0 and var from) || text.IndexOf(')', from) is not (> 0 and var to)) continue;
            string range = text[from..(to + 1)];
            if (Kit.Width(range, size) < width - size) whole[i] = runs[i] with { Text = text[..from] + range.Replace(' ', kept) + text[(to + 1)..] };
        }
        var lines = Kit.Wrap(whole, size, width);
        foreach (var line in lines)
            for (int i = 0; i < line.Length; i++)
                if (line[i].Text != null) line[i] = line[i] with { Text = line[i].Text.Replace(kept, ' ') };
        return lines;
    }

    /// <summary>A text in the largest letters that let all of it stand in its room.</summary>
    (List<PhoneRun[]> Lines, int Size) Largest(string html, int width, int height)
    {
        var text = PhoneMarkup.Plain(html ?? "", PhoneKit.White, PhoneLineKind.Main);
        var lines = new List<PhoneRun[]>();
        for (int size = M.Text(42); ; size -= 2)
        {
            lines.Clear();
            foreach (var line in text) lines.AddRange(Wrap(line.Runs, size, width));
            if (lines.Count * PhoneKit.LinePitch(size) <= height || size <= M.S(30)) return (lines, size);
        }
    }

    /// <summary>The attributes the item has now, on the film's lower part.</summary>
    void BuildKept(string html)
    {
        int g = M.Gap;
        var (box, _, top, scale) = FilmPlace;
        int y = (int)Math.Round(top + scale * (RemakeWindow.KeptY - RemakeWindow.PanelY - 20));
        var room = new PhoneRect(box.X + g, y, box.W - 2 * g, box.Bottom - g - y);
        var p = new PhonePart { Name = "kept", Kind = PhoneKind.Slot, Look = PhoneLook.Card, Box = room };
        var (lines, size) = Largest(html, room.W - 4 * g, room.H - 2 * g);
        Lines(p, lines, size, room.X + 2 * g, room.Y + (room.H - lines.Count * PhoneKit.LinePitch(size)) / 2);
        item.Parts.Add(p);
    }

    protected override void BuildItems()
    {
        if (table.Phase != RemakePhase.Choice || table.Outcome is not { } o)
        {
            Bag(table.Items, uid => table.ChooseItem(uid), uid => table.Marked == uid);
            return;
        }
        // the bag does nothing until a set is kept: the two sets stand in its place
        NoList(items);
        int g = M.Gap;
        var room = Whole(items);
        int high = (room.H - g) / 2;
        for (int i = 0; i < 2; i++)
        {
            int n = i;
            bool on = table.Selected == n;
            var box = new PhoneRect(room.X, i == 0 ? room.Y : room.Bottom - high, room.W, high);
            var p = new PhonePart { Name = "set " + n, Kind = PhoneKind.Slot, Look = on ? PhoneLook.CardOn : PhoneLook.Card, Box = box, Row = "sets", Chosen = on, Tap = () => table.Select(n) };
            var (lines, size) = Largest(n == 0 ? o.Before : o.After, box.W - 4 * g, box.H - 2 * g);
            Lines(p, lines, size, box.X + 2 * g, box.Y + (box.H - lines.Count * PhoneKit.LinePitch(size)) / 2);
            items.Parts.Add(p);
        }
    }

    protected override void BuildMaterials()
    {
        NoList(materials);
        materials.Parts.Add(Kit.Button("change", FootOf(materials), T(table.ButtonKey), () => table.Press(), PhoneLook.Yellow, table.ButtonOn ? null : "", M.Big));
        if (table.Phase == RemakePhase.Choice)
        {
            // what the button does now costs nothing: in the place of the price stands what is to be done
            choice.Clear();
            choice.Lines.AddRange(PhoneMarkup.Plain(T("$s_itemremake_desc_top_select"), PhoneKit.White, PhoneLineKind.Main));
            choice.Lines.AddRange(PhoneMarkup.Plain(T("$s_itemremake_desc_bottom_warning"), PhoneKit.White, PhoneLineKind.Small));
            SheetLines(materials, choice, ContentOf(materials));
            return;
        }
        if (table.Phase != RemakePhase.Chosen || table.Shown is not { } s) return;
        var put = new List<(string, int, EnchantSlotLine)>();
        for (int i = 0; i < Math.Min(s.Ingredients?.Count ?? 0, MaterialPlaces); i++) put.Add(("material " + i, i, s.Ingredients[i]));
        MaterialRow(MaterialPlaces, put);
        Fee(s.Fee, MaterialPlaces);
    }
    readonly PhoneSheet choice = new();
}
