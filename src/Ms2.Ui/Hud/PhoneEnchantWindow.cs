using System.Globalization;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The enchant window laid out for fingers: the item with what it would gain, the items that can be enchanted, and what the attempt
/// takes with the button under it. What it shows and what its buttons do are the desktop window's (<see cref="EnchantWindowState"/>).
/// A tap on an item asks the server for its values, a tap on a catalyst puts it in or takes it out, and holding a slot shows its item.
/// </summary>
public sealed class PhoneEnchantWindow : PhoneWindow
{
    /// <summary>The width it needs at the reference height between the safe edges.</summary>
    public const int LayoutWidth = ItemWidth + ItemsLeast + MaterialsWidth + 2 * 16;
    const int ItemWidth = 904, ItemsLeast = 800, MaterialsWidth = 760;
    /// <summary>The places of the attempt's materials: up to three kinds and the equipment put in.</summary>
    public const int MaterialPlaces = 4;
    /// <summary>The numbers of the materials' slots, after every number a catalyst can have.</summary>
    const int MaterialSlot = 10000;
    const uint Gain = 0x7ED321;
    /// <summary>All pictures of the client the window shows, to be made before it opens.</summary>
    public static readonly string[] Pictures = Array.Empty<string>();

    readonly PhoneArea item, items, materials;
    public PhoneArea Item => item;
    public PhoneArea Items => items;
    public PhoneArea Materials => materials;

    /// <summary>The rules of the window, whose changes mark the areas that show them.</summary>
    sealed class Table(PhoneEnchantWindow w) : EnchantWindowState, IEnchantWindow
    {
        public bool Going => Runs;
        public void Go(double dt) => Step(dt);
        protected override void Mark(EnchantDirty what) => w.Take(what);
        protected override void SlotFilled(string binding) => w.Fill(binding);
        public bool StepBack() => w.TakeBack();
        public void Reward(string text, long merets) => w.Say(merets == 0 ? text
            : text + (text.Length == 0 ? "" : ", ") + w.T("$s_ms2godot_bag_merets") + " x " + merets.ToString("N0", CultureInfo.InvariantCulture));
    }
    readonly Table table;
    public EnchantWindowState State => table;
    internal IEnchantWindow Seam => table;

    public Func<string, string> Translate = static key => key;
    /// <summary>The tooltip of a slot's item; null without one.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> Tip = static _ => null;
    string T(string key) => Translate(key);

    readonly PhoneSheet values = new(), details = new(), about = new();
    EnchantDirty film;

    public PhoneEnchantWindow(PhoneKit kit) : base(kit)
    {
        table = new Table(this);
        int g = M.Gap, left = M.S(ItemWidth), right = M.S(MaterialsWidth);
        item = AddArea("item", Inside.X, left, true);
        items = AddArea("items", Inside.X + left + g, Inside.W - left - right - 2 * g, true);
        materials = AddArea("materials", Inside.Right - right, right, true);
        int close = M.S(248);
        CloseEdges = new PhoneRect(materials.Box.Right - close, materials.Box.Y, close, materials.Box.H);
    }

    public void Start()
    {
        SetTitle(T("$s_enchant_try"), null);
        MarkAll();
    }

    public void Closed() => Rest();

    // ---- changes

    /// <summary>The film of the result stands over the item's half, from the server's answer until another item is chosen.</summary>
    public bool ShowsFilm => table.Phase is EnchantPhase.Film or EnchantPhase.Done;

    /// <summary>What the film has to draw anew since this was last asked.</summary>
    public EnchantDirty TakeFilm()
    {
        var f = film;
        film = EnchantDirty.None;
        return f;
    }

    void Take(EnchantDirty what)
    {
        const EnchantDirty Values = EnchantDirty.Info | EnchantDirty.Values, Film = EnchantDirty.Motion | EnchantDirty.Info | EnchantDirty.Result;
        if (ShowsFilm) film |= what & Film;
        if ((what & (Values | EnchantDirty.Result)) != 0) Mark(item);
        if ((what & (EnchantDirty.Items | EnchantDirty.Info)) != 0) Mark(items);
        // the gauge's effect is a flash of its frame: only its two ends change anything here
        bool lit = table.ChargeFrame > 0;
        if (lit != gaugeLit) { gaugeLit = lit; Mark(materials); }
        if ((what & (Values | EnchantDirty.Button | EnchantDirty.Catalysts | EnchantDirty.Stack)) != 0) Mark(materials);
        Wake();
    }
    bool gaugeLit;

    void Fill(string binding)
    {
        foreach (var a in Areas)
        {
            foreach (var p in a.Parts) if (p.Binding == binding) MarkSlot(a, p.Slot);
            foreach (var p in a.List.Parts) if (p.Binding == binding) MarkSlot(a, p.Slot);
        }
        if (ShowsFilm && binding is ItemEnchantDialogController.ResultSlot or ItemEnchantDialogController.SelectedSlot) film |= EnchantDirty.Result;
        Wake();
    }

    public override bool Dirty => base.Dirty || film != EnchantDirty.None;
    public override bool Counting => base.Counting || table.Going;
    public override void Advance(double dt)
    {
        base.Advance(dt);
        table.Go(dt);
    }

    /// <summary>Back: what is open over the window first, then the window.</summary>
    bool TakeBack()
    {
        Back();
        return true;
    }

    // ---- layout

    protected override void Build(PhoneArea a)
    {
        if (a == item) BuildItem();
        else if (a == items) BuildItems();
        else if (a == materials) BuildMaterials();
    }

    void BuildItem()
    {
        var s = table.Shown;
        values.Clear();
        if (ShowsFilm)
        {
            item.List.Clear();
            item.List.View = default;
            item.List.Bar = default;
            item.List.Content = 0;
            item.List.Sized();
            return;
        }
        if (s == null || table.Phase == EnchantPhase.Empty)
        {
            (values.Nothing, values.Empty) = (true, T("$s_enchant_item_select"));
            BuildSheet(item, values);
            return;
        }
        var name = PhoneMarkup.Plain(s.ItemName ?? "", PhoneKit.White);
        values.Name = PhoneMarkup.Text(s.ItemName ?? "");
        values.NameColor = name.Count > 0 && name[0].Runs.Count > 0 ? name[0].Runs[0].Color : PhoneKit.White;
        (values.Slot, values.Binding) = (0, s.EnchantItem);
        values.Lines.AddRange(PhoneMarkup.Plain(s.Prop ?? "", PhoneKit.White, PhoneLineKind.Main));
        if (s.Options is { Count: > 0 } options)
        {
            bool first = true;
            foreach (var o in options)
            {
                values.Lines.Add(new PhoneLine(PhoneLineKind.Main, PhoneMarkup.Text(o.Name ?? "").TrimEnd(' ', '+'), PhoneKit.White,
                    (o.Before != null ? PhoneMarkup.Text(o.Before) + " " : "") + "> " + PhoneMarkup.Text(o.After ?? ""), Gain) { Parted = first });
                first = false;
            }
            values.Lines.AddRange(PhoneMarkup.Plain(T("$s_enchant_success_desc"), PhoneKit.Gold, PhoneLineKind.Small));
        }
        if (!string.IsNullOrEmpty(s.SaleDesc)) values.Lines.AddRange(PhoneMarkup.Plain(s.SaleDesc, PhoneKit.Gold, PhoneLineKind.Small));
        var room = Whole(item);
        item.List.Clear();
        item.List.Bar = default;
        SheetHead(item, values, room with { H = M.Foot });
        Holds(item.Parts[0], s.EnchantItem, tapped: true);
        SheetLines(item, values, new PhoneRect(room.X, room.Y + M.Foot + M.Gap, room.W, room.H - M.Foot - M.Gap));
    }

    /// <summary>An area's room down to where the big button of the others ends.</summary>
    PhoneRect Whole(PhoneArea a) => ContentOf(a) with { H = FootTop + M.Foot - ContentTop };

    void BuildItems()
    {
        var room = Whole(items);
        int g = M.Gap;
        if (table.Items.Count == 0)
        {
            items.List.Clear();
            (items.List.View, items.List.Bar, items.List.Content) = (default, default, 0);
            items.List.Sized();
            return;
        }
        int rows = Math.Max(1, (int)Math.Floor((room.H + g) / (double)(M.S(188) + g) + 0.02)), cell = (room.H - (rows - 1) * g) / rows;
        Grid(items, room, cell, table.Items, uid => table.ChooseItem(uid), uid => table.Marked == uid);
    }

    void Grid(PhoneArea a, PhoneRect room, int cell, IReadOnlyList<string> bindings, Action<long> tap, Func<long, bool> chosen)
    {
        int g = M.Gap, columns = Math.Max(1, (room.W + g) / (cell + g)), wide = columns * (cell + g) - g;
        string area = a.Name;
        Kit.Slots(a.List, room with { X = room.X + (room.W - wide) / 2, W = wide }, columns, cell, bindings.Count, i => area + " " + i,
            i => { if (i < bindings.Count) tap(EnchantWindowState.UidOf(bindings[i])); });
        for (int i = 0; i < a.List.Parts.Count; i++)
        {
            var p = a.List.Parts[i];
            Holds(p, bindings[i], tapped: false);
            p.Chosen = chosen(EnchantWindowState.UidOf(bindings[i]));
        }
        a.List.Bar = a.List.Content > a.List.View.H ? new PhoneRect(a.Box.Right - M.S(11), a.List.View.Y, M.S(6), a.List.View.H) : default;
    }

    /// <summary>The slot shows this item; holding it, or a tap where a tap does nothing else, opens what the item is.</summary>
    void Holds(PhonePart p, string binding, bool tapped)
    {
        p.Binding = binding;
        p.Hold = () => ShowDetails(binding);
        if (tapped) p.Tap = p.Hold;
    }

    void BuildMaterials()
    {
        var s = table.Shown;
        var room = ContentOf(materials);
        int g = M.Gap, y = room.Y, bottom = room.Bottom, small = M.Text(34), pitch = PhoneKit.LinePitch(small);
        var parts = materials.Parts;
        bool chosen = s != null && table.Phase != EnchantPhase.Empty;

        // what the attempt takes, and how much of it the player has
        int cell = Math.Min(M.S(176), (room.W - (MaterialPlaces - 1) * g) / MaterialPlaces);
        if (chosen)
        {
            var taken = s.Ingredients ?? new List<EnchantSlotLine>();
            for (int i = 0; i < Math.Min(taken.Count, MaterialPlaces - 1); i++) Material("material " + i, i, taken[i]);
            if (s.EquipIngredient is { } equip) Material("material equip", MaterialPlaces - 1, equip);
        }
        y += cell + pitch;
        parts.Add(Kit.Text("fee", chosen ? PhoneMarkup.Text(s.Fee ?? "") : "", M.Text(38), PhoneKit.White, room.X + room.W / 2, y + M.Text(56) / 2, PhoneAlign.Middle, room.W - 2 * g));
        y += M.Text(56);

        // from below: the button, the charges or the gauge
        parts.Add(Kit.Button("enchant", FootOf(materials), T(table.ButtonKey), () => table.Press(), PhoneLook.Yellow, table.ButtonOn ? null : "", M.Big));
        if (chosen && table.HasStack && s.FailStack is var (now, most))
        {
            var row = new PhoneRect(room.X, bottom - M.Button, room.W, M.Button);
            parts.Add(Kit.Button("charge less", row with { W = M.Button }, "-", () => table.StackDown(), why: table.StackDownOn ? null : "", size: M.Big));
            parts.Add(Kit.Button("charge more", new PhoneRect(row.Right - M.Button, row.Y, M.Button, M.Button), "+", () => table.StackUp(), why: table.StackUpOn ? null : "", size: M.Big));
            int width = row.W - 2 * (M.Button + g), middle = row.X + row.W / 2;
            // the two lines stand together in the middle: the lower one has the larger letters, and brackets that reach below them
            int up = (int)Math.Round((Kit.Font.Cap(M.Text(44)) * 1.12 - Kit.Font.Cap(M.Text(36))) / 4);
            // the original tells what charges are over a small sign beside them
            var info = Kit.Button("charge info", new PhoneRect(row.X + M.Button + g, row.Y, width, M.Button), null,
                () => Say(PhoneMarkup.Text(T("$s_enchant_fail_stack_info_tooltip"))), PhoneLook.Cell);
            parts.Add(info);
            info.Texts.AddRange(Kit.Text("charges", PhoneMarkup.Text(T("$s_enchant_fail_stack_point")), M.Text(36), PhoneKit.White, middle, row.Y + row.H / 4 - up, PhoneAlign.Middle, width - 2 * g).Texts);
            info.Texts.AddRange(Kit.Text("charge count", string.Create(CultureInfo.InvariantCulture, $"({now}/{most})"), M.Text(44), PhoneKit.Gold, middle, row.Y + row.H * 3 / 4 - up, PhoneAlign.Middle, width - 2 * g).Texts);
            bottom -= M.Button + g;
        }
        else if (chosen && table.HasGauge)
        {
            var bar = new PhoneRect(room.X, bottom - M.S(72), room.W, M.S(72));
            var gauge = new PhonePart { Name = "gauge", Kind = PhoneKind.Picture, Look = PhoneLook.Field, Box = bar, Lit = gaugeLit };
            var inside = bar.Less(M.S(6));
            int full = (int)Math.Round(inside.W * Math.Clamp(s.ExpPercent ?? 0, 0, 100) / 100.0);
            if (full > 0) gauge.Icons.Add(new PhoneIcon(PhoneIcon.Fill, inside with { W = full }, gaugeLit ? 0xF7C948 : 0xC98A1Bu));
            parts.Add(gauge);
            parts.Add(Kit.Text("gauge text", s.ExpText ?? "", M.S(40), PhoneKit.White, bar.X + bar.W / 2, bar.Y + bar.H / 2, PhoneAlign.Middle, inside.W));
            bottom -= bar.H + g;
        }

        // the equipment that can be put in
        int head = Math.Max(M.S(60), M.Text(60));
        parts.Add(Kit.Divider(room.X, y, room.W));
        parts.Add(Kit.Text("catalysts", PhoneMarkup.Text(T("$s_enchant_equip_ingredient_title")), M.Text(38), PhoneKit.Gold, room.X + g, y + head / 2, width: room.W - 2 * g));
        y += head + g;
        if (table.Catalysts.Count == 0)
        {
            // nothing to put in: what would go here
            about.Clear();
            var words = PhoneMarkup.Plain(T("$s_enchant_equip_ingredient_tooltip"), PhoneKit.White, PhoneLineKind.Small);
            string title = PhoneMarkup.Text(T("$s_enchant_equip_ingredient_title")).Trim();
            // the tooltip begins with the same title, which stands above the list already
            if (words.Count > 1 && string.Concat(words[0].Runs.Select(r => r.Text)).Trim() == title) words.RemoveAt(0);
            about.Lines.AddRange(words);
            materials.List.Clear();
            materials.List.Bar = default;
            SheetLines(materials, about, new PhoneRect(room.X, y, room.W, bottom - y));
            return;
        }
        int size = Math.Min((room.W - 3 * g) / 4, bottom - y);
        Grid(materials, new PhoneRect(room.X, y, room.W, bottom - y), size, table.Catalysts, uid => table.TogglePut(uid), table.IsPut);

        void Material(string name, int place, EnchantSlotLine line)
        {
            if (line.Binding == null) return;
            var box = new PhoneRect(room.X + place * (room.W - cell) / (MaterialPlaces - 1), room.Y, cell, cell);
            var p = Kit.SlotAt(name, MaterialSlot + place, box, null);
            Holds(p, line.Binding, tapped: true);
            parts.Add(p);
            var count = PhoneMarkup.Plain(line.Count ?? "", PhoneKit.White);
            if (count.Count == 0 || count[0].Runs.Count == 0) return;
            // the count keeps its colours, which tell what is missing
            var runs = count[0].Runs.ToArray();
            int letters = small;
            double wide = runs.Sum(r => Kit.Width(r.Text, letters));
            if (wide > cell + g) { letters = Math.Max(M.Least / 2, (int)(letters * (cell + g) / wide)); wide = runs.Sum(r => Kit.Width(r.Text, letters)); }
            parts.Add(Kit.Line(name + " count", runs, letters, box.X + (int)Math.Round((cell - wide) / 2), box.Bottom, pitch));
        }
    }

    // ---- what an item is

    void ShowDetails(string binding)
    {
        if (binding == null || Tip(binding) is not { } tip) return;
        details.Clear();
        ItemSheet.Fill(details, tip, "", "");
        (details.Slot, details.Binding) = (0, binding);
        details.Main = new PhoneKit.Cell("item ok", T("$s_worldmap_setting_ok"), ClosePopup, Look: PhoneLook.Yellow);
        OpenPopup("item", items.Box, () =>
        {
            PopupPanel(items.Box.X, items.Box.Y, items.Box.W, items.Box.H);
            BuildSheet(Popup, details);
        });
    }
}
