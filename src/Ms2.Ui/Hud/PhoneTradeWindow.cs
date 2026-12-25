using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// The trade laid out for fingers: the partner's offer above mine, the bag right of them. Both offers, the locks and what a button may
/// do now are <see cref="TradeState"/>'s, as for the window with a mouse; what goes in from the bag passes the bag's own checks
/// (<see cref="InventoryController.TryAddToTrade"/>). A tap on an item only shows it, its button moves it.
/// </summary>
public sealed class PhoneTradeWindow : PhoneWindow, IPhoneBagPage
{
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = 2826;
    const double OffersWidth = 1500, KindsWidth = 248, MesosWidth = 400;
    const uint Soft = 0xccd2da;
    const string LockSign = "lock", OwnKey = "$s_ms2godot_trade_", ItemPopup = "item", BagKey = "bag";
    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = Enumerable.Range(0, ItemBook.Tabs).Select(PhoneBagWindow.CategoryPicture).Where(static p => p != null)
        .Append(PhoneBagWindow.MesoPicture).Distinct().ToArray();

    sealed class State(PhoneTradeWindow w) : TradeState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => w.StepBack();
        protected override void Mark(TradeDirty what) => w.Changes(what);
        protected override void MarkSlot(int slot)
        {
            w.Mark(IsMine(slot) ? w.Mine : w.Theirs);
            if (w.PopupName == ItemPopup) w.Mark(w.Popup);      // whether its item can go in now
        }
        protected override void WaitBegan() => w.Changed?.Invoke();
        public override void MarkChanged(int slot)
        {
            base.MarkChanged(slot);
            w.Say(w.Own("they_changed"));
        }
        public bool Waits => Awaits;
        public void Pass(double dt) => PassTime(dt);
    }

    readonly State state;
    readonly TradeDialogController controller;
    public TradeState Trade => state;
    public PhoneArea Theirs { get; }
    public PhoneArea Mine { get; }
    public PhoneArea Goods { get; }
    public PhoneArea Kinds { get; }

    // ---- set by the host and the hud

    public Func<string, string> Translate;
    /// <summary>Opens the bag inside the window (<see cref="ShowBag"/>), and closes it.</summary>
    public Action OpenBag, ShutBag;

    string T(string key) => Translate?.Invoke(key) ?? key;
    string Own(string name) => T(OwnKey + name);
    string Wait => T("$s_ms2godot_shop_wait");
    string Common(int id) => controller.Model?.Tables.Common(id) ?? "";
    string Word(string key, string own) => controller.Model?.Tables.Common(key) is { Length: > 0 } s ? s : own;
    string No => Word("s_word_cancel", Common(0x476));
    static string Shown(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public PhoneTradeWindow(PhoneKit kit, TradeDialogController controller) : base(kit)
    {
        this.controller = controller;
        state = new State(this);
        int g = M.Gap, left = M.S(OffersWidth), kinds = Math.Max(M.S(KindsWidth), M.Button);
        Theirs = AddArea("their offer", Inside.X, left);
        Mine = AddArea("my offer", Inside.X, left);
        // mine has the row of buttons more; what is left over goes to both halves alike
        int foot = M.Foot + g, half = (Inside.H - g - foot) / 2;
        Theirs.Box = Theirs.Box with { H = half };
        Mine.Box = new PhoneRect(Inside.X, Inside.Y + half + g, left, Inside.H - half - g);
        Kinds = AddArea("categories", Inside.Right - kinds, kinds, true);
        Goods = AddArea("bag", Inside.X + left + g, Kinds.Box.X - g - (Inside.X + left + g), true);
        CloseEdges = Kinds.Box;
        MoneyEdges = Goods.Box;
        OwnEdges = new PhoneRect(Inside.X + M.S(460), 0, left - M.S(460), M.Button);
    }

    /// <summary>The words that wait for the translator.</summary>
    public void Start()
    {
        MostLabel = Word("s_common_max_size", MostLabel);
        SetTitle(PhoneMarkup.Text(T("$s_trade_title")), null);
        MarkAll();
    }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed()
    {
        Rest();
        ClosePopup();
        ShutBag?.Invoke();
        Bag = null;
    }

    public void SetOwned(long mesos) => SetMoney([new("money", PhoneBagWindow.MesoPicture, Shown(mesos))]);

    void Changes(TradeDirty what)
    {
        Mark(Theirs);
        Mark(Mine);
        if ((what & TradeDirty.Fees) != 0) Mark(Bar);
        if ((what & (TradeDirty.Buttons | TradeDirty.Latches)) != 0 && PopupName == ItemPopup) Mark(Popup);
    }

    public override bool Counting => base.Counting || state.Waits;
    public override void Advance(double dt) { base.Advance(dt); state.Pass(dt); }

    protected override void BeforeSettle()
    {
        // the item whose details are open left the offer or the bag
        if (PopupName == ItemPopup && Held(shown) != shownItem) ClosePopup();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == Kinds) BuildKinds();
        else if (area == Goods) BuildBag();
        else BuildOffer(area, area == Mine);
    }

    /// <summary>The fee's notice stands in the title bar.</summary>
    protected override void BuildOwn(PhoneRect box)
    {
        int size = M.S(36);
        var lines = Kit.Wrap([new PhoneRun(PhoneMarkup.Text(state.FeeNotice), Soft)], size, box.W);
        if (lines.Count > 2) lines = Kit.Wrap([new PhoneRun(PhoneMarkup.Text(state.FeeNotice), Soft)], size = M.Least, box.W);
        int pitch = PhoneKit.LinePitch(size), top = box.Y + (box.H - lines.Count * pitch) / 2;
        for (int i = 0; i < lines.Count; i++)
            Bar.Parts.Add(Kit.Text("fee notice " + i, string.Concat(lines[i].Select(static r => r.Text)), size, Soft, box.X, top + i * pitch + pitch / 2));
    }

    // ---- an offer

    void BuildOffer(PhoneArea area, bool mine)
    {
        int g = M.Gap;
        var c = new PhoneRect(area.Box.X + g, area.Box.Y + g, area.Box.W - 2 * g, area.Box.H - 2 * g);
        if (mine)
        {
            BuildButtons(new PhoneRect(c.X, c.Bottom - M.Foot, c.W, M.Foot));
            c = c with { H = c.H - M.Foot - g };
        }
        int head = Math.Min(M.S(112), c.H / 3);
        BuildHead(area, mine, new PhoneRect(c.X, c.Y, c.W, head));
        int y = c.Y + head + g, side = M.S(MesosWidth), size = M.S(34), pitch = PhoneKit.LinePitch(size), names = 2 * pitch + NamesBelow;
        int cell = Math.Min((c.W - side - TradeState.Slots * g) / TradeState.Slots, c.Bottom - y - names);
        for (int i = 0; i < TradeState.Slots; i++) BuildSlot(area, mine, i, new PhoneRect(c.X + i * (cell + g), y, cell, cell), size, pitch);
        int x = c.X + TradeState.Slots * (cell + g);
        BuildMesos(area, mine, new PhoneRect(x, y, c.Right - x, c.Bottom - y));
    }

    /// <summary>Who offers it, and whether that side is locked: a sign and words on a ground of their own.</summary>
    void BuildHead(PhoneArea area, bool mine, PhoneRect box)
    {
        int g = M.Gap, x = box.X, middle = box.Y + box.H / 2, wide = Math.Min(M.S(720), box.W / 2);
        if (state.ProfileOf(mine) is { Length: > 0 } face)
        {
            var p = new PhonePart { Name = "face", Kind = PhoneKind.Picture, Box = new PhoneRect(x, box.Y, box.H, box.H) };
            p.Icons.Add(new PhoneIcon(face, p.Box));
            area.Parts.Add(p);
            x += box.H;
        }
        var ground = new PhoneRect(box.Right - wide, box.Y, wide, box.H);
        area.Parts.Add(Kit.Text("name", state.NameOf(mine), M.Big, mine ? PhoneKit.White : PhoneKit.Gold, x + g, middle, width: ground.X - 2 * g - x));
        bool locked = state.Latched(mine), other = !mine && state.AnyChanged;
        string words = locked ? T(mine ? "$s_trade_lock" : "$s_trade_oppenet_lock") : other ? Own("changed") : mine ? Own("open") : T("$s_trade_oppenet_wait");
        var part = new PhonePart { Name = "state", Kind = PhoneKind.Field, Look = locked ? PhoneLook.CellOn : PhoneLook.Field, Box = ground, Chosen = locked };
        area.Parts.Add(Kit.Face(part, PhoneMarkup.Text(words), M.S(42), other ? PhoneKit.Yellow : locked ? PhoneKit.Ink : PhoneKit.InField,
            locked ? LockSign : null, M.S(56), iconColor: PhoneKit.Ink));
    }

    /// <summary>The names stand clear of the frame of a slot that has changed.</summary>
    int NamesBelow => M.Gap + M.Rim;

    void BuildSlot(PhoneArea area, bool mine, int i, PhoneRect box, int size, int pitch)
    {
        int g = M.Gap;
        int slot = TradeState.Numbered(mine, i);
        bool any = state.ItemIn(slot) != 0;
        var p = Kit.SlotAt("item " + i, i, box, any ? () => ShowItem(TradeState.BindingOf(slot), i) : null, "items");
        p.Binding = TradeState.BindingOf(slot);
        p.Marked = !mine && state.ChangedSlot(i);
        p.Key = state.ItemIn(slot).ToString(CultureInfo.InvariantCulture);
        area.Parts.Add(p);
        if (!any) return;
        state.ReadSlot(slot);
        var name = PhoneMarkup.Plain(state.ItemName(slot), PhoneKit.White);
        if (name.Count == 0) return;
        string text = PhoneMarkup.Text(state.ItemName(slot));
        uint color = name[0].Runs.Count > 0 ? name[0].Runs[0].Color : PhoneKit.White;
        int wide = box.W - 2 * g;
        var (lines, fitted) = Kit.Fit(text, size, wide, 2 * pitch, 2);
        for (int n = 0; n < lines.Length; n++)
            area.Parts.Add(Kit.Text($"name {i} {n}", lines[n], fitted, color, box.X + box.W / 2, box.Bottom + NamesBelow + n * pitch + pitch / 2, PhoneAlign.Middle, wide));
    }

    /// <summary>The mesos of a side, their words where the data has them, and the fee. Mine are a button that asks for the number.</summary>
    void BuildMesos(PhoneArea area, bool mine, PhoneRect box)
    {
        int size = M.S(34), pitch = PhoneKit.LinePitch(size), y = box.Y;
        string number = mine ? state.MesoText : state.PartnerMeso;
        var field = new PhoneRect(box.X, y, box.W, M.Button);
        if (mine)
        {
            var p = Kit.Button("mesos", field, number, AskMesos, PhoneLook.Grey, state.Editable ? null : WhyFixed(), M.S(46), PhoneBagWindow.MesoPicture, M.S(52));
            p.Key = number;
            area.Parts.Add(p);
        }
        else
        {
            var p = new PhonePart { Name = "mesos", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = field, Marked = state.ChangedMeso };
            area.Parts.Add(Kit.Face(p, number, M.S(46), state.ChangedMeso ? PhoneKit.Yellow : PhoneKit.White, PhoneBagWindow.MesoPicture, M.S(52)));
        }
        y += M.Button + M.Gap;
        foreach (string html in new[] { state.MesoLineOf(mine), state.FeeOf(mine) })
            foreach (var line in Kit.Wrap([new PhoneRun(PhoneMarkup.Text(html), Soft)], size, box.W - M.Gap))
            {
                string s = string.Concat(line.Select(static r => r.Text));
                if (s.Length == 0 || y + pitch > box.Bottom) continue;
                area.Parts.Add(Kit.Text("line " + area.Parts.Count, s, size, Soft, box.Right - M.Gap, y + pitch / 2, PhoneAlign.Right, box.W - M.Gap));
                y += pitch;
            }
    }

    void BuildButtons(PhoneRect box)
    {
        string wait = state.CanCancel ? null : Wait;
        bool locked = state.Latched(true);
        Kit.ButtonRow(Mine.Parts, "buttons", box,
        [
            new("cancel", T("$s_trade_cancel"), state.PickCancel, wait),
            new("lock", PhoneMarkup.Text(T(locked ? "$s_trade_lock" : "$s_trade_unlock")), state.PickLock, state.CanLock ? null : locked ? Own("mine_locked") : Wait,
                LockSign, state.BothLatched ? PhoneLook.Grey : PhoneLook.Yellow),
            new("confirm", T("$s_trade_confirm"), state.PickConfirm, state.CanConfirm ? null : wait ?? Own("both_first"), Look: PhoneLook.Yellow),
        ], M.Big, M.S(52));
    }

    string WhyFixed() => state.Latched(true) ? Own("mine_locked") : Wait;

    void AskMesos()
    {
        if (!state.Editable) { Say(WhyFixed()); return; }
        long now = NumberText.ParseInt64W(NumberText.NumericText(state.MesoText));
        AskNumber(new PhoneNumberAsk(Own("mesos"), 0, Math.Max(0, controller.MostMesos), now, Word("s_word_ok", T("$s_ms2godot_shop_take")), No, n =>
        {
            if (state.Editable) state.GiveMeso(n); else Say(WhyFixed());
        }));
    }

    // ---- an item's details

    readonly PhoneSheet sheet = new();
    ItemTooltip head;
    string shown;           // the slot whose details are open, by its binding; the bag's by BagKey
    int shownSlot;
    long shownItem;

    long Held(string binding) => binding == null ? 0 : binding == BagKey ? Bag?.Controller.FindItem(shownItem)?.Uid ?? 0 : controller.TradeSlotItem(binding)?.Uid ?? 0;

    void ShowItem(string binding, int slot)
    {
        if (controller.GetSlotTooltip(binding) is not IReadOnlyDictionary<string, object> { Count: > 0 } tip) return;
        (shown, shownSlot, shownItem) = (binding, slot, controller.TradeSlotItem(binding)?.Uid ?? 0);
        sheet.Clear();
        ItemSheet.Fill(sheet, tip, "", "");
        bool mine = binding.StartsWith(TradeDialogController.MyBag + ".", StringComparison.Ordinal);
        OpenDetails(mine ? () => new("take back", Own("take_back"), () => TakeBack(slot), state.Editable ? null : WhyFixed())
            : () => new("item ok", Word("s_word_ok", T("$s_ms2godot_shop_take")), ClosePopup));
    }

    void TakeBack(int slot)
    {
        ClosePopup();
        state.Remove(TradeState.MySlots + slot);
    }

    void ShowBagItem(int at)
    {
        if (Bag?.Controller is not { } bag || bag.ShownUidAt(at) is not (not 0 and var uid) || bag.FindItem(uid) is not { } item) return;
        IReadOnlyDictionary<string, object> tip = bag.GetSlotTooltip(InventoryController.SlotName(at)) as IReadOnlyDictionary<string, object>;
        string how = tip != null ? ItemTooltipLayout.Text(tip.TryGetValue("tooltip", out object name) ? name : null) : null;
        // compared with what is worn, or a book beside its skill: the sheet is the item's
        if (how == "export_common_tooltip_tooltipCompare") tip = ItemTooltipLayout.Map(tip, "rhsTooltip");
        else if (how == ItemTooltip.CompareSkill) tip = ItemTooltipLayout.Map(tip, "lhsTooltip");
        (shown, shownSlot, shownItem) = (BagKey, at, uid);
        sheet.Clear();
        head ??= new ItemTooltip(controller.Model, 0x200);
        if (tip is { Count: > 0 }) ItemSheet.Fill(sheet, tip, head.HeadLine(item), T(InventoryController.OfferKey + "only_equipped"));
        if (sheet.Name.Length == 0) sheet.Name = head.Name(item) ?? "";
        OpenDetails(() => new("put in", Own("put_in"), () => PutIn(uid), WhyNot(uid)));
    }

    void OpenDetails(Func<PhoneKit.Cell> main)
    {
        (sheet.Slot, sheet.Binding) = (shownSlot, shown);
        int x = Goods.Box.X, w = Kinds.Box.Right - x;
        OpenPopup(ItemPopup, new PhoneRect(x, Inside.Y, w, Inside.H), () =>
        {
            sheet.Main = main();
            PopupPanel(x, Inside.Y, w, Inside.H);
            BuildSheet(Popup, sheet);
        });
    }

    // ---- the bag

    public PhoneShopBag Bag { get; private set; }

    public void ShowBag(PhoneShopBag bag)
    {
        Bag = bag;
        bag.Controller.TradeCountAsked = AskCount;
        bag.Changed = () => { if (Bag == bag) { Mark(Kinds); Mark(Goods); } };
        bag.Turned = () => { if (Bag == bag) Goods.List.Scroll.Jump(0); };
        bag.SlotChanged = i => { if (Bag == bag) MarkSlot(Goods, i); };
        Mark(Kinds);
        Mark(Goods);
    }

    /// <summary>The bag was closed by something else: a button brings it back.</summary>
    public void BagGone(PhoneShopBag bag)
    {
        if (Bag != bag) return;
        Bag = null;
        MarkAll();
    }

    void BuildKinds()
    {
        Kinds.List.Clear();
        if (Bag == null) return;
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < Bag.Tabs.Count; i++)
        {
            int n = i;
            string icon = PhoneBagWindow.CategoryPicture(Bag.Tabs[i].Tab);
            cells.Add(new("category " + i, T(Bag.Tabs[i].Label), () => { if (Bag != null && n != Bag.Tab) Bag.Pick(n); }, Icon: icon != null && Kit.Font.Shape(icon) > 0 ? icon : null));
        }
        Kit.Column(Kinds, "categories", Kinds.Box.Less(M.CellGap), M.S(204), cells, Bag.Tab);
        for (int i = 0; i < Kinds.List.Parts.Count && i < cells.Count; i++) Kinds.List.Parts[i].Dot = Bag.IsNew(i);
    }

    void BuildBag()
    {
        var list = Goods.List;
        list.Clear();
        list.Bar = default;
        var c = ContentOf(Goods);
        var room = c with { H = FootTop + M.Foot - c.Y };
        if (Bag == null)
        {
            (list.View, list.Content) = (default, 0);
            list.Sized();
            int wide = Math.Min(M.S(500), room.W);
            Goods.Parts.Add(Kit.Button("open bag", new PhoneRect(room.X + (room.W - wide) / 2, room.Y + (room.H - M.Button) / 2, wide, M.Button), Own("open_bag"), () => OpenBag?.Invoke(), PhoneLook.Yellow, size: M.Big));
            return;
        }
        int g = M.Gap, least = Math.Max(M.S(168), M.Tap), columns = Math.Max(1, (room.W + g) / (least + g)), cell = (room.W + g) / columns - g;
        room = room with { X = room.X + (room.W - columns * (cell + g) + g) / 2, W = columns * (cell + g) - g };
        Kit.Slots(list, room, columns, cell, Bag.Slots, static i => "slot " + i, ShowBagItem);
        if (list.Content > list.View.H) list.Bar = new PhoneRect(Goods.Box.Right - M.S(11), list.View.Y, M.S(6), list.View.H);
    }

    /// <summary>Why an item of the bag cannot go in now, null when it can.</summary>
    string WhyNot(long uid)
    {
        if (!state.Editable || state.Adding) return state.Latched(true) ? Own("mine_locked") : Wait;
        if (Bag?.Controller is not { } bag || bag.FindItem(uid) is not { } item) return Wait;
        if (controller.Book.Items.Find(uid) != null) return Own("is_in");
        if (bag.TradeLimitNotice(item) is { } no) return PhoneMarkup.Text(no);
        return controller.Book.Items.FindFreeSlot() < 0 ? PhoneMarkup.Text(Common(0x82f)) : null;
    }

    bool counted;

    /// <summary>The bag checks and sends it as for a right click with the mouse, and asks for a part of a stack here.</summary>
    void PutIn(long uid)
    {
        if (WhyNot(uid) is { } why) { Mark(Popup); Say(why); return; }
        ClosePopup();
        counted = false;
        var bag = Bag.Controller;
        if (bag.TryAddToTrade(bag.FindItem(uid)) == 1 && !counted) state.AddBegan();
    }

    bool AskCount(long uid, int have)
    {
        counted = true;
        AskNumber(new PhoneNumberAsk(PhoneMarkup.Text(Common(0x842)), 1, have, have, Word("s_word_ok", T("$s_ms2godot_shop_take")), No, n =>
        {
            if (WhyNot(uid) is { } why) { Say(why); return; }
            var bag = Bag.Controller;
            if (n > bag.FindItem(uid).Count) { Say(Wait); return; }
            state.AddBegan();
            bag.TradeIn(uid, (int)n);
        }));
        return true;
    }

    /// <summary>Whether a slot's part shows an item of the bag, else of an offer.</summary>
    public bool OfBag(PhoneArea area, PhonePart part) => area == Goods || part.Binding == BagKey;
}
