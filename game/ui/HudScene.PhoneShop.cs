using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

// The npc shop on a phone (PhoneShopWindow) and the bag inside it, which it sells from.
public partial class HudScene
{
    bool shopPhoneBroken;                // the player's UI packs lack a picture that it draws
    PhoneShopWindow shopPhoneBefore;     // the one that the window being made replaces

    /// <summary>What the phone shop is made of when it is the one to open now, else null.</summary>
    PhoneSet PhoneShopSet() => !shopPhoneBroken && assets != null && PhoneUi.Chosen(GetWindow())
        ? PhoneUi.For(assets, GetWindow(), PhoneShopWindow.LayoutWidth) : null;

    /// <summary>The shop for fingers while it is open.</summary>
    PhoneShopWindow PhoneShop => ShopOpen && shopMovie?.View?.Native is Native.PhoneShopCanvas c ? c.Window : null;

    /// <summary>The server's refusal of a purchase or sale is said beside the button that was pressed: the line for it is small and lies
    /// over the tabs. False when neither the shop nor the market is in front.</summary>
    bool SayInPhoneShop(string text) => PhoneShop is { } shop && SayInPhone(shopMovie, shop, text) || PhoneMarket is { } market && SayInPhone(blackMarketMovie, market, text);

    /// <summary>Says it in a phone window with the bag inside; false when another window lies over it.</summary>
    bool SayInPhone(MovieDialog movie, Ms2.Ui.Phone.PhoneWindow open, string text)
    {
        foreach (var d in MovieDialog.Open)
            if (d != movie && d != inventoryMovie && !d.Released && d.Host?.Controller is { IsDialogEntity: true, IsClosed: false } && d.IsGreaterThan(movie)) return false;
        open.Say(Ms2.Ui.Phone.PhoneMarkup.Text(text));
        return true;
    }

    MovieDialog NewPhoneShopView(ShopController c, PhoneSet set, Action again)
    {
        // the bag is inside the shop: the one that covers the screen would only lie under it
        if (phoneBag != null && inventory is { IsClosed: false } under) under.CloseAtOnce();
        var win = new PhoneShopWindow(set.Kit(), c);
        if (shopPhoneBefore != null) win.Follow(shopPhoneBefore);
        win.OpenBag = () => ShowShopBag(CreateShopBag(), win);
        win.ShutBag = () => ShutShopBag(win);
        var host = new PhoneShopHost(c, win);
        win.SearchMoved = host.PlaceSearch;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View.ShowNative(new Native.PhoneShopCanvas(host, m.Host.Id, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"shop: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
            shopPhoneBroken = true;
            if (shopMovie == m && IsInsideTree()) again();
        }));
        return m;
    }

    InventoryController CreateShopBag()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var view = live != null ? live.Inventory : OfflineInventory();
        return view == null ? null : CreateInventoryController(live, view);
    }

    void ShutShopBag(PhoneTradeWindow win) { if (win.Bag is { } bag && inventory == bag.Controller && !inventory.IsClosed) inventory.CloseAtOnce(); }

    /// <summary>The bag's controller for the page of the shop, the market or the trade: open as a dialog without a picture, so that it follows the bag as ever.</summary>
    void ShowShopBag(InventoryController c, IPhoneBagPage win)
    {
        if (c == null) return;
        DropPhoneBag();
        if (inventoryMovie != null) { inventoryMovie.Host.Unload(); inventoryMovie.QueueFree(); inventoryMovie = null; }
        BindBoxAnswers();
        var host = new PhoneShopBagHost(c);
        var bag = host.Bag;
        win.ShowBag(bag);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new NothingShown());
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (inventoryMovie == m) inventoryMovie = null;
            win.BagGone(bag);
        };
        inventory = c; inventoryMovie = m;
        uiRoot.AddChild(m);
    }

    /// <summary>Lays the open shop out for the screen as it is now, at the same goods.</summary>
    void RelayoutPhoneShop()
    {
        if (PhoneShop is not { } open) return;
        if (shop.CloseRuns) { shop.CloseAtOnce(); return; }
        shopPhoneBefore = open;
        try { ReplaceShopView(); }
        finally { shopPhoneBefore = null; }
    }
}
