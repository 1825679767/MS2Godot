using Ms2.Ui.Items;
using Ms2.Net.Packets;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>What the phone bag's details show, and what its buttons do.</summary>
public sealed partial class PhoneBagWindow
{
    const string Compare = "export_common_tooltip_tooltipCompare";

    /// <summary>What the details show at the moment.</summary>
    public PhoneSheet Sheet { get; } = new();
    readonly List<BagChange> changes = new();
    ItemTooltip head;
    BagMain offered;

    /// <summary>The item the details are about: the chosen one, or on their second tab the worn one it would replace.</summary>
    (Item Item, int Slot, string Binding) Subject()
    {
        if (sheetTab == 1 && replaced != null) return (Worn.Item?.Invoke(replaced), -1, replaced);
        if (binding != null) return (Worn.Item?.Invoke(binding), -1, binding);
        return (slot >= 0 ? bag.SlotItem(slot) : null, slot, null);
    }

    void BuildDetails(PhoneArea a)
    {
        var s = Sheet;
        s.Clear();
        var (item, at, place) = Subject();
        if (item == null)
        {
            (s.Nothing, s.Empty) = (true, Own("choose"));
            offered = BagMain.None;
            BuildSheet(a, s);
            return;
        }
        (s.Slot, s.Binding) = (at, place);
        long id = item.Uid;
        Fill(s, item, at, place);
        if (replaced != null)
        {
            s.Tab = sheetTab;
            s.Tabs.Add(new PhoneKit.Cell("this one", Own("this_one"), () => ShowTab(0)));
            s.Tabs.Add(new PhoneKit.Cell("equipped", Word("s_word_equiped", "equipped"), () => ShowTab(1)));
        }
        if (place != null) s.Main = new PhoneKit.Cell("take off", Own("take_off"), () => { if (Worn.ItemAt?.Invoke(place) == id) Worn.TakeOff(place); }, Look: PhoneLook.Yellow, Key: "off " + id);
        else FillActions(s, item, at);
        s.Small.Add(new PhoneKit.Cell("more", Own("more"), () => ItemMenu(item, at), Key: "of " + id));
        BuildSheet(a, s);
    }

    void Fill(PhoneSheet s, Item item, int at, string place)
    {
        var data = (place != null ? Worn.Tooltip?.Invoke(place) : bag.GetSlotTooltip(InventoryController.SlotName(at))) as IReadOnlyDictionary<string, object>;
        // the bag's tooltip gives the mouse the shop's hand; the finger has none
        if (place == null) bag.SetCursor?.Invoke(InventoryController.HandCursor);
        if (data != null && ItemTooltipLayout.Text(data.TryGetValue("tooltip", out object name) ? name : null) == Compare)
            data = ItemTooltipLayout.Map(data, "rhsTooltip");
        else if (data != null && ItemTooltipLayout.Text(data.TryGetValue("tooltip", out name) ? name : null) == ItemTooltip.CompareSkill)
            data = ItemTooltipLayout.Map(data, "lhsTooltip");      // a skill book: the sheet is the item's
        head ??= new ItemTooltip(bag.Model, 0x200);
        if (data is { Count: > 0 }) ItemSheet.Fill(s, data, head.HeadLine(item), Own("only_equipped"));
        if (s.Name.Length == 0) s.Name = head.Name(item) ?? "";
    }

    void FillActions(PhoneSheet s, Item item, int at)
    {
        var offer = bag.MainOffer(item);
        offered = offer.Act;
        if (!offer.None)
            s.Main = new PhoneKit.Cell("main", offer.Label, () => Act(at, item.Uid, offer.Act), offer.Why, Look: PhoneLook.Yellow, Key: offer.Act + " " + item.Uid);
        changes.Clear();
        bag.Changes(item, changes);
        for (int i = 0; i < changes.Count && i < 3; i++) s.Row.Add(ChangeCell(changes[i], at, item.Uid));
        if (OffersQuick(item)) s.Small.Add(new PhoneKit.Cell("quick slot", Own("quick_slot"), () => QuickMenu(at, item.Uid), Key: "of " + item.Uid));
        if (bag.OffersLock(item)) s.Small.Add(new PhoneKit.Cell("lock", Tr("$s_inventory_item_lock"), () => ForItem(at, item.Uid, () => Press("m_itemLock")), Icon: "lock",
            Look: bag.IsLocked(item) ? PhoneLook.CellOn : PhoneLook.Grey, Key: "of " + item.Uid));
    }

    PhoneKit.Cell ChangeCell(BagChange change, int at, long id) =>
        new("change " + change, bag.ChangeLabel(change), () => ForItem(at, id, () => Report?.Invoke(InventoryController.ChangeCall(change), Array.Empty<object>())),
            Key: "of " + id);

    /// <summary>Presses a button of the bag for the item it was shown with: the dialog opens with the item in it.</summary>
    void ForItem(int at, long id, Action press) { if (Still(at, id)) bag.WithItem(id, press); }

    void ShowTab(int i)
    {
        if (i == sheetTab) return;
        sheetTab = i;
        Mark(Details);
        Details.List.Scroll.Jump(0);
    }

    /// <summary>The slot still has the item its button was made for.</summary>
    bool Still(int at, long id) => at >= 0 && ItemAt?.Invoke(at) == id;

    /// <summary>The main button. What it does is asked once more: a window that opened or closed since it was drawn, or a level gained,
    /// changes it, and then the button is only drawn anew.</summary>
    void Act(int at, long id, BagMain act)
    {
        if (!Still(at, id)) return;
        var now = bag.MainOffer(bag.SlotItem(at));
        if (now.Act != act || now.Why != null)
        {
            Mark(Details);
            if (now.Act == act) Say(now.Why);
            return;
        }
        Report?.Invoke("notifySlotUse", new object[] { InventoryController.SlotName(at), InventoryController.ClickOf(act) });
    }

    /// <summary>The main button follows the window that opened over the bag (a shop, the bank, a trade), which tells the bag nothing.</summary>
    void WatchOffer()
    {
        int mode = bag.HeadDialog();
        if (mode == headDialog) return;
        headDialog = mode;
        Mark(Details);
    }
    int headDialog;

    void ItemMenu(Item item, int at)
    {
        var cells = new List<PhoneKit.Cell>();
        if (at >= 0) for (int i = 3; i < changes.Count; i++) cells.Add(ChangeCell(changes[i], at, item.Uid));
        if (bag.PreviewItem != null && bag.OffersPreview(item)) cells.Add(new("preview", Own("preview"), () => bag.PreviewItem(item)));
        if (bag.LinkItem != null) cells.Add(new("link", Own("link"), () => bag.LinkItem(item)));
        if (at >= 0)
        {
            long id = item.Uid;
            cells.Add(new("move", Own("move"), () => { if (Still(at, id)) MoveFrom(at); }));
            cells.Add(new("drop", Own("drop"), () => Drop(at, id)));
        }
        if (cells.Count > 0) ShowMenu("item menu", Details, cells, M.S(560));
    }

    /// <summary>On the desktop an item is dragged out of the window; here two taps would be enough, so one that would go without a
    /// question is asked for.</summary>
    void Drop(int at, long id)
    {
        if (!Still(at, id)) return;
        string name = InventoryController.SlotName(at);
        bag.DragOut(name, item => AskQuestion(new PhoneQuestion(Own("drop"), new ItemTooltip(bag.Model, 0).Name(item) ?? "",
            Word("s_word_yes", "drop"), Word("s_word_no", "keep"), () => { if (Still(at, id)) bag.DragOut(name); }, Danger: true)));
    }

    // ---- moving an item

    /// <summary>The next tap on a slot of the bag puts the item there, or changes the two.</summary>
    void MoveFrom(int from)
    {
        long id = ItemAt?.Invoke(from) ?? 0;
        if (id == 0) return;
        ChooseSlot(from);
        StartPlacing(Own("place"), (a, p) => a == Grid && p.Slot >= 0 && p.Slot != from, (_, p) =>
        {
            if (Still(from, id)) bag.SlotDroppedOn(InventoryController.SlotName(p.Slot), InventoryController.SlotName(from), bag);
        });
    }

    // ---- a quick slot

    bool OffersQuick(Item item) => PutQuick != null && QuickSlots > 0 && bag.OffersQuickSlot(item);

    /// <summary>The quick slots the player may fill; a tap on one puts the item there.</summary>
    void QuickMenu(int at, long id)
    {
        var over = new PhoneRect(Middle.Box.X, Inside.Y, Grid.Box.Right - Middle.Box.X, Inside.H);
        OpenPopup("quick slots", over, () =>
        {
            int g = M.Gap, title = M.S(70), across = 6, count = 0;
            for (int i = 0; i < QuickSlots; i++) if (QuickFree?.Invoke(i) != false) count++;
            int rows = (count + across - 1) / across, w = across * (cell + g) + g, h = title + rows * (cell + g) + 2 * g;
            var inside = PopupPanel(over.X + (over.W - w) / 2, over.Y + (over.H - h) / 2, w, h);
            Popup.Parts.Add(Kit.Text("title", Own("place"), M.S(42), PhoneKit.Gold, inside.X + g, inside.Y + title / 2, width: inside.W - 2 * g));
            for (int i = 0, n = 0; i < QuickSlots; i++)
            {
                if (QuickFree?.Invoke(i) == false) continue;
                int quick = i;
                var box = new PhoneRect(inside.X + n % across * (cell + g), inside.Y + title + g + n / across * (cell + g), cell, cell);
                var p = Kit.SlotAt("quick " + i, -1, box, () =>
                {
                    ClosePopup();
                    if (Still(at, id)) PutQuick(quick, at);
                });
                if (QuickIcon?.Invoke(i) is { Length: > 0 } icon) p.Icons.Add(new PhoneIcon(icon, box.Less(Math.Max(1, cell / 9))));
                Popup.Parts.Add(p);
                n++;
            }
        });
    }

    // ---- the bag's own buttons

    string Why(string button) => buttons.TryGetValue(button, out var b) && !b.Enabled
        ? b.Tooltip.Length > 0 ? PhoneMarkup.Text(b.Tooltip) : Own("not_now") : null;

    void Press(string button, params object[] args) => Report?.Invoke(BagWindow.CallbackOf(button), args);

    void GridMenu()
    {
        var cells = new List<PhoneKit.Cell>();
        void Add(string button, string label)
        {
            if (!hidden.Contains(button)) cells.Add(new(button, label, () => Press(button), Why(button)));
        }
        if (breakInMenu) Add("m_itemBreak", Tr("$s_inventory_item_break"));
        Add("m_itemOption", Tr("$s_inventory_item_option"));
        Add("m_itemLock", Tr("$s_inventory_item_lock"));
        Add("m_openBank", Tr("$s_inventory_open_bank"));
        ShowMenu("bag menu", Grid, cells, M.S(640));
    }

    // ---- the character's page

    /// <summary>The window is opened for the character: its page stands where the chosen item does.</summary>
    public void ShowCharacter()
    {
        if (!page) ShowPage();
    }

    void ShowPage()
    {
        page = !page;
        Mark(Details);
        Mark(Middle);
        Details.List.Scroll.Jump(0);
        if (page) Worn.Tell("onDetailInfo");
    }

    void BuildPage(PhoneArea a)
    {
        int g = M.Gap, line = Math.Max(M.S(60), M.Text(60)), size = M.Text(40), y = 0, n = 0;
        var box = ContentOf(a);
        var list = a.List;
        list.Clear();
        list.Bar = default;
        list.Row = 0;
        // who it is
        string level = bag.Model.Tables.Common("s_word_level") is { Length: > 0 } f ? Ms2.Quest.ClientFormat.Format(f, Worn.Level) : Worn.Level.ToString();
        string under = Worn.Job.Length > 0 ? level + " \u00b7 " + Worn.Job : level;
        string title = Worn.TitlesOn && (uint)Worn.Title < (uint)Worn.Titles.Count ? Worn.Titles[Worn.Title].Name : "";
        string third = string.Join(" \u00b7 ", new[] { title, Worn.Guild, Worn.Home }.Where(s => s.Length > 0));
        int share = M.Foot / (third.Length > 0 ? 3 : 2), middle = box.X + box.W / 2;
        a.Parts.Add(Kit.Text("name", Worn.Name, M.Big, PhoneKit.White, middle, box.Y + share / 2, PhoneAlign.Middle, box.W - 2 * g));
        a.Parts.Add(Kit.Text("level", under, M.S(36), 0xccd2da, middle, box.Y + share + share / 2, PhoneAlign.Middle, box.W - 2 * g));
        if (third.Length > 0) a.Parts.Add(Kit.Text("title and guild", third, M.S(36), PhoneKit.Gold, middle, box.Y + 2 * share + share / 2, PhoneAlign.Middle, box.W - 2 * g));
        int top = box.Y + M.Foot + g;
        list.View = new PhoneRect(box.X, top, box.W, FootTop - g - top);

        void Row(string label, string value, uint color, int right)
        {
            var v = Kit.Text("value " + n, value ?? "", size, PhoneKit.White, right, y + line / 2, PhoneAlign.Right, box.W * 0.45);
            list.Parts.Add(v);
            list.Parts.Add(Kit.Text("label " + n++, label ?? "", size, color, g, y + line / 2, width: v.Box.X - 2 * g));
            y += line;
        }
        void Head(string text, string value = null)
        {
            if (y > 0) list.Parts.Add(Kit.Divider(0, y, box.W));
            Row(text, value, PhoneKit.Gold, box.W - g);
        }

        if (Worn.Attack.Value.Length > 0) Row(PhoneMarkup.Text(Tr(Worn.Attack.Label ?? "")), Worn.Attack.Value, PhoneKit.OnCell, box.W - g);
        if (Worn.Defense.Value.Length > 0) Row(PhoneMarkup.Text(Tr(Worn.Defense.Label ?? "")), Worn.Defense.Value, PhoneKit.OnCell, box.W - g);
        if (Worn.Points.Count > 0)
        {
            Head(Own("points"), Worn.Left is { } left ? left.ToString() : null);
            for (int i = 0; i < Worn.Points.Count; i++)
            {
                int row = i;
                var p = Worn.Points[i];
                var plus = new PhoneRect(box.W - M.Button, y, M.Button, M.Button);
                list.Parts.Add(Kit.Button("add " + i, plus, null, () => Worn.AddPoint(row), why: p.CanAdd ? null : Own("no_points"), icon: Plus, iconHeight: M.S(44)));
                PhonePart add = list.Parts[^1];
                add.Again = true;
                add.Repeat = () => Worn.HoldPoint(row);
                add.RepeatEnd = () => Worn.EndPoints(row);
                var v = Kit.Text("point " + i, p.Value, size, p.Spent ? PhoneKit.Good : PhoneKit.White, plus.X - g, y + M.Button / 2, PhoneAlign.Right, box.W * 0.35);
                list.Parts.Add(v);
                list.Parts.Add(Kit.Text("point name " + i, p.Name, size, PhoneKit.OnCell, g, y + M.Button / 2, width: v.Box.X - 2 * g));
                y += M.Button + g;
            }
        }
        for (int i = 0; i < Worn.Stats.Count; i++)
        {
            var s = Worn.Stats[i];
            if (i == 0 || s.Group != Worn.Stats[i - 1].Group) if (y > 0) list.Parts.Add(Kit.Divider(0, y, box.W));
            Row(s.Name, s.Value, PhoneKit.OnCell, box.W - g);
        }
        list.Content = y;
        list.Sized();
        if (y > list.View.H) list.Bar = new PhoneRect(a.Box.Right - M.S(13), list.View.Y, M.S(6), list.View.H);

        var cells = new List<PhoneKit.Cell>
        {
            new("reset points", Word("s_gameoption_input_reset_title", "reset"), Worn.ResetPoints, Worn.CanReset ? null : Own("no_reset")),
        };
        if (Worn.Has(CharacterPart.Screenshot)) cells.Add(new("take picture", Own("picture"), () => Worn.Tell("onScreenshot")));
        cells.Add(new("character more", Own("more"), PageMenu));
        Kit.ButtonRow(a.Parts, "character foot", FootOf(a), cells, M.Small);
    }

    void PageMenu()
    {
        var cells = new List<PhoneKit.Cell>();
        if (Worn.TitlesOn && Worn.Titles.Count > 0) cells.Add(new("titles", Word("s_maid_label_title", "title"), TitleMenu));
        if (Worn.OwnMotto) cells.Add(new("motto", Own("motto"), () => Worn.Tell("onChangeTodayMemo")));
        if (Worn.OwnPicture) cells.Add(new("portrait", Own("portrait"), () => Worn.Tell("onChangeProfile")));
        if (Worn.Has(CharacterPart.Symbol)) cells.Add(new("insignia", Own("insignia"), () => Worn.Tell("onSymbolClick")));
        if (Worn.Has(CharacterPart.News)) cells.Add(new("news", Own("news"), () => Worn.Tell("OnClickMyNews")));
        if (Worn.Has(CharacterPart.Wedding)) cells.Add(new("wedding", Own("wedding"), () => Worn.Tell("onWedding")));
        if (Worn.Has(CharacterPart.WebGuide)) cells.Add(new("guide", Own("guide"), () => Worn.GuideAsked?.Invoke()));
        if (cells.Count > 0) ShowMenu("character menu", Details, cells, M.S(640));
        else Say(Own("not_now"));
    }

    void TitleMenu()
    {
        var cells = new List<PhoneKit.Cell>(Worn.Titles.Count);
        for (int i = 0; i < Worn.Titles.Count; i++)
        {
            uint id = Worn.Titles[i].Id;
            cells.Add(new("title " + i, Worn.Titles[i].Name, () => Worn.ChooseTitle(Worn.TitleRow(id)), Look: i == Worn.Title ? PhoneLook.CellOn : PhoneLook.Grey));
        }
        ShowMenu("titles", Details, cells, M.S(780));
    }
}
