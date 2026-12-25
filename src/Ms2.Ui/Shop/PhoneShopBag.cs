using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Shop;

/// <summary>A phone window with the bag inside it.</summary>
public interface IPhoneBagPage
{
    /// <summary>The bag's controller runs: its slots can be shown.</summary>
    void ShowBag(PhoneShopBag bag);
    /// <summary>The bag was closed.</summary>
    void BagGone(PhoneShopBag bag);
}

/// <summary>
/// The bag while the phone shop shows its slots: <see cref="InventoryController"/> runs as in its own window, and what it says is
/// kept here for the shop's page, which draws it. It has nothing of its own on the screen.
/// </summary>
public sealed class PhoneShopBag : IBagWindow
{
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    /// <summary>Whatever the bag's controller shows an item for: the shop asks it about the slots.</summary>
    public InventoryController Controller;
    /// <summary>The tabs, the tab or the number of slots changed.</summary>
    public Action Changed;
    /// <summary>The tab or the slots are others than before: the list starts at its top.</summary>
    public Action Turned;
    public Action<int> SlotChanged;

    BagTab[] tabs = [];
    bool[] news = [];
    readonly Dictionary<int, (float Remain, float Total)> cooldowns = new();

    public IReadOnlyList<BagTab> Tabs => tabs;
    public int Tab { get; private set; } = -1;
    public int Slots { get; private set; }
    public bool IsNew(int tab) => (uint)tab < (uint)news.Length && news[tab];
    public (float Remain, float Total) Cooldown(int slot) => cooldowns.GetValueOrDefault(slot);

    bool IBagWindow.CoversStage => true;
    bool IBagWindow.Inside => true;
    (double Width, double Height) IBagWindow.CentredSize => default;
    Ms2.Avm2.AsObject IBagWindow.Open(UiHost host) => Opening?.Invoke(host);
    void IBagWindow.SetCanDrag(bool on) { }

    void IBagWindow.SetTabs(IReadOnlyList<BagTab> list)
    {
        tabs = list.ToArray();
        news = new bool[tabs.Length];
        Changed?.Invoke();
    }
    void IBagWindow.Start(int tabButton, bool devMode) => Turn(tabButton);
    void IBagWindow.SelectTab(int tabButton) => Turn(tabButton);
    /// <summary>A tap on a category: the window's own tab bar turns first, then the controller hears of it (OnTabChanged).</summary>
    public void Pick(int tab)
    {
        Turn(tab);
        Controller?.SelectTabButton(tab);
    }
    void Turn(int tab)
    {
        if (Tab == tab) return;
        Tab = tab;
        Turned?.Invoke();
        Changed?.Invoke();
    }
    void IBagWindow.SetTabNew(int tabButton, bool on)
    {
        if ((uint)tabButton >= (uint)news.Length || news[tabButton] == on) return;
        news[tabButton] = on;
        Changed?.Invoke();
    }

    void IBagWindow.SetSlots(int count)
    {
        Slots = count;
        cooldowns.Clear();
        Changed?.Invoke();
    }
    void IBagWindow.SlotChanged(int slot) { cooldowns.Remove(slot); SlotChanged?.Invoke(slot); }
    void IBagWindow.CooldownStart(int slot, float remain, float total)
    {
        if (remain > 0 && total > 0) cooldowns[slot] = (remain, total); else cooldowns.Remove(slot);
        SlotChanged?.Invoke(slot);
    }
    void IBagWindow.CooldownEnd(int slot) { if (cooldowns.Remove(slot)) SlotChanged?.Invoke(slot); }

    // the shop's page has no buttons of the bag
    void IBagWindow.SetButtons(InventoryButtonState state) { }
    bool IBagWindow.BreakEnabled => false;
    void IBagWindow.SetBreakTooltip(string text) { }
    void IBagWindow.HideButton(string name) { }
    void IBagWindow.LayoutButtons() { }
    void IBagWindow.SetMesos(string text) { }
    void IBagWindow.SetExpandText(string text) { }
    void IBagWindow.PlayExpandEffect() { }
    void IBagWindow.ScrollToRow(int row) { }

    string IItemSearchField.SearchText => "";
    bool IItemSearchField.SearchFocused => false;
    void IItemSearchField.FocusSearch(bool on) { }
    void IItemSearchField.ClearSearch() { }
    void IItemSearchField.SetCandidates(IReadOnlyList<string> names) { }
    void IItemSearchField.FocusWindow(bool on) { }
}

/// <summary>The stage side of <see cref="PhoneShopBag"/>: a dialog without a picture, open as long as the shop shows the bag.</summary>
public sealed class PhoneShopBagHost : NativeWindowHost
{
    readonly InventoryController controller;
    public readonly PhoneShopBag Bag;

    public PhoneShopBagHost(InventoryController controller)
        : base(controller.Movie, new Phone.NoWindow(), BagWindowHost.StageWidth, BagWindowHost.StageHeight)
    {
        this.controller = controller;
        Bag = new PhoneShopBag { Opening = Build, Controller = controller };
        controller.Native = Bag;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => default;
    protected override WindowLook? Finds(double x, double y) => null;

    public override void Release() { if (controller.Native == Bag) controller.Native = null; }
}
