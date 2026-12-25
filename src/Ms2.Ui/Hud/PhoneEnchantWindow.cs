using System.Globalization;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The enchant window laid out for fingers: the item with what it would gain, the items that can be enchanted, and what the attempt
/// takes with the button under it. What it shows and what its buttons do are the desktop window's (<see cref="EnchantWindowState"/>).
/// A tap on an item asks the server for its values, a tap on a catalyst puts it in or takes it out, and holding a slot shows its item.
/// </summary>
public sealed class PhoneEnchantWindow : PhoneUpgradeWindow
{
    /// <summary>The places of the attempt's materials: up to three kinds and the equipment put in.</summary>
    public const int MaterialPlaces = 4;
    const uint Gain = 0x7ED321;

    /// <summary>The rules of the window, whose changes mark the areas that show them.</summary>
    sealed class Table(PhoneEnchantWindow w) : EnchantWindowState, IEnchantWindow
    {
        public bool Going => Runs;
        public override bool CoversStage => true;
        public void Go(double dt) => Step(dt);
        protected override void Mark(EnchantDirty what) => w.Take(what);
        protected override void SlotFilled(string binding) => w.Filled(binding);
        public bool StepBack() => w.TakeBack();
        public void Reward(string text, long merets) => w.Say(merets == 0 ? text
            : text + (text.Length == 0 ? "" : ", ") + w.T("$s_ms2godot_bag_merets") + " x " + merets.ToString("N0", CultureInfo.InvariantCulture));
    }
    readonly Table table;
    public EnchantWindowState State => table;
    internal IEnchantWindow Seam => table;

    readonly PhoneSheet about = new();
    EnchantDirty film;

    public PhoneEnchantWindow(PhoneKit kit) : base(kit) => table = new Table(this);

    public void Start()
    {
        SetTitle(T("$s_enchant_try"), null);
        MarkAll();
    }

    // ---- changes

    /// <summary>The film of the result stands over the item's half, from the server's answer until another item is chosen.</summary>
    public override bool ShowsFilm => table.Phase is EnchantPhase.Film or EnchantPhase.Done;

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

    void Filled(string binding)
    {
        Fill(binding);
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

    // ---- layout

    protected override void BuildItem()
    {
        var s = table.Shown;
        values.Clear();
        if (ShowsFilm)
        {
            NoList(item);
            return;
        }
        if (s == null || table.Phase == EnchantPhase.Empty)
        {
            (values.Nothing, values.Empty) = (true, T("$s_enchant_item_select"));
            BuildSheet(item, values);
            return;
        }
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
        SheetLines(item, values, Head(s.ItemName, s.EnchantItem));
    }

    protected override void BuildItems() =>
        Bag(table.Items, uid => table.ChooseItem(uid), uid => table.Marked == uid);

    protected override void BuildMaterials()
    {
        var s = table.Shown;
        var room = ContentOf(materials);
        int g = M.Gap, bottom = room.Bottom;
        var parts = materials.Parts;
        bool chosen = s != null && table.Phase != EnchantPhase.Empty;

        // what the attempt takes, and how much of it the player has
        if (chosen)
        {
            var taken = s.Ingredients ?? new List<EnchantSlotLine>();
            var put = new List<(string, int, EnchantSlotLine)>();
            for (int i = 0; i < Math.Min(taken.Count, MaterialPlaces - 1); i++) put.Add(("material " + i, i, taken[i]));
            if (s.EquipIngredient is { } equip) put.Add(("material equip", MaterialPlaces - 1, equip));
            MaterialRow(MaterialPlaces, put);
        }
        int y = Fee(chosen ? s.Fee : null, MaterialPlaces);

        // from below: the button, the charges or the gauge
        parts.Add(Kit.Button("enchant", FootOf(materials), T(table.ButtonKey), () => table.Press(), PhoneLook.Yellow, table.ButtonOn ? null : "", M.Big));
        if (chosen && table.HasStack && s.FailStack is var (now, most))
        {
            var row = new PhoneRect(room.X, bottom - M.Button, room.W, M.Button);
            parts.Add(Kit.Button("charge less", row with { W = M.Button }, "-", () => table.StackDown(), why: table.StackDownOn ? null : "", size: M.Big));
            parts.Add(Kit.Button("charge more", new PhoneRect(row.Right - M.Button, row.Y, M.Button, M.Button), "+", () => table.StackUp(), why: table.StackUpOn ? null : "", size: M.Big));
            int width = row.W - 2 * (M.Button + g), middle = row.X + row.W / 2;
            int upper = row.Y + row.H / 4, lower = row.Y + row.H * 3 / 4;
            var label = Kit.Text("charges", PhoneMarkup.Text(T("$s_enchant_fail_stack_point")), M.Text(36), PhoneKit.White, middle, upper, PhoneAlign.Middle, width - 2 * g);
            var count = Kit.Text("charge count", string.Create(CultureInfo.InvariantCulture, $"({now}/{most})"), M.Text(44), PhoneKit.Gold, middle, lower, PhoneAlign.Middle, width - 2 * g);
            // the two lines stand together in the middle, by the capitals of the sizes they fit in with
            int up = (int)Math.Round((upper + lower - 2 * row.Y - row.H) / 2.0 + (Kit.Font.Cap(count.LabelSize) - Kit.Font.Cap(label.LabelSize)) / 4);
            // the original tells what charges are over a small sign beside them
            var info = Kit.Button("charge info", new PhoneRect(row.X + M.Button + g, row.Y, width, M.Button), null,
                () => Say(PhoneMarkup.Text(T("$s_enchant_fail_stack_info_tooltip"))), PhoneLook.Cell);
            parts.Add(info);
            info.Texts.AddRange(label.Texts.Concat(count.Texts).Select(t => t with { Y = t.Y - up }));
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
    }
}
