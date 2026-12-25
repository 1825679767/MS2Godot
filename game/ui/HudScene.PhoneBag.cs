using System;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

// The phone bag: one window over the inventory's and the character window's controllers. They open and close together, so either
// key, button or guide step leads to it.
public partial class HudScene
{
    PhoneBagWindow phoneBag;             // while it is open
    bool phoneBagBroken;                 // the player's UI packs lack a picture that it draws
    PhoneWorn phoneWorn;                 // for the character controller being opened as the bag's other half
    Func<Texture2D> phoneFigure;         // the figure of that controller, as large as the bag shows it
    bool phoneBagAside;                  // the desktop's bag stands in for it until the windows that take items are closed

    /// <summary>The character's half has nothing of its own on the screen.</summary>
    sealed class NothingShown : INativeContent
    {
        public Node2D ContentOf(AsDisplayObject o) => null;
        public bool ForMouseOnly(AsDisplayObject o) => true;
        public void TextChanged() { }
    }

    /// <summary>What the phone bag is made of when it is the one to open now, else null.</summary>
    PhoneSet PhoneBagSet() => !phoneBagBroken && assets != null && PhoneUi.Chosen(GetWindow()) && !BagTakerOpen()
        ? PhoneUi.For(assets, GetWindow(), PhoneBagWindow.LayoutWidth) : null;

    /// <summary>A window that takes items from the bag is open (<see cref="BagPartners"/>): the two are used side by side.</summary>
    static bool BagTakerOpen()
    {
        foreach (var d in MovieDialog.Open)
            if (!d.Released && d.Host?.Controller is { IsDialogEntity: true, IsClosed: false } c && BagPartners.Has(c.GetType())) return true;
        return false;
    }

    /// <summary>The bag that covers the screen gives way to the desktop's beside a window that takes its items, and comes back
    /// after it, at the same tab.</summary>
    void WatchPhoneBag()
    {
        if (phoneBag == null && !phoneBagAside) return;
        if (inventory is not { IsClosed: false }) { phoneBagAside = false; return; }
        bool taker = BagTakerOpen();
        if (phoneBag != null)
        {
            if (!taker) { phoneBag.Watch(inventory.Pc); return; }
            phoneBagAside = true;
        }
        else if (taker) return;
        else phoneBagAside = false;
        int tab = inventory.View?.Tab ?? 0;
        ShowInventory();
        if (inventory is { IsClosed: false } c) c.ShowTab(tab);
    }

    void ShowPhoneBag(InventoryController c, PhoneSet set)
    {
        // the character's half first: the bag is then the front one of the open dialogs
        var worn = phoneWorn = new PhoneWorn();
        ShowMyInfo();
        phoneWorn = null;
        var mine = phoneFigure == null ? null : myInfo;     // null before the own character is known: the bag opens without it
        var win = new PhoneBagWindow(set.Kit(), c, worn);
        if (playerInfo is { } keys)
        {
            win.QuickSlots = MainPlayerInfoController.SlotCount;
            win.QuickIcon = keys.SlotIconName;
            win.QuickFree = i => !keys.IsFixedOrBound(i);
            win.PutQuick = (quick, slot) =>
                keys.SlotDroppedOn(FormattableString.Invariant($"{MainPlayerInfoController.SlotBag}.{quick}"), InventoryController.SlotName(slot), c);
        }
        var host = new PhoneBagHost(c, win);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        var figure = phoneFigure;
        m.View.ShowNative(new PhoneBagCanvas(host, assets, set, m.View.ResolveImage, figure, what =>
        {
            GD.PushWarning($"inventory: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
            phoneBagBroken = true;
            if (inventoryMovie == m && IsInsideTree()) ShowInventory();
        }));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (inventoryMovie == m) inventoryMovie = null;
            if (phoneBag == win) phoneBag = null;
            if (mine is { IsClosed: false }) mine.Close();
            gameMenu?.OnDialogClosed(0x4e2d);
        };
        if (mine != null) mine.Unloaded += () => { if (inventory == c && !c.IsClosed) c.Close(); };
        inventory = c; inventoryMovie = m; phoneBag = win;
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4e2d);
        // it fills the screen: the shop, trade or bank that its items go to stays in front and usable
        if (c.ItemsGoTo is > 0 and var goal) RaiseWindow(MovieDialog.Live.Find(w => w.ListedType == goal && !w.IsClosed));
    }

    /// <summary>Brings a dialog to the front of its layer, as a press on it does.</summary>
    static void RaiseWindow(UiController c)
    {
        if (c?.Host is { Player.External: { } call } host) call(host.Id, new object[] { "OnTopMostLayer" });
    }

    // ---- a change started for an item (enchanting, change attributes ...)

    long itemToChange;                   // for the window that the talk about to be opened leads to

    /// <summary>The item that the phone bag's button is pressed for; 0 for every other way to these windows.</summary>
    long ChangeItem => inventory?.ChangeItem ?? 0;

    long TakeItemToChange()
    {
        long uid = itemToChange;
        itemToChange = 0;
        return uid;
    }

    /// <summary>The window is open already: it comes to the front and takes the item. False = it is to be opened (or closed) as ever.</summary>
    bool GivesItem(UiController open, Action<long> pick)
    {
        long uid = ChangeItem;
        if (uid == 0 || open is not { IsClosed: false }) return false;
        RaiseWindow(open);
        pick(uid);
        return true;
    }

    /// <summary>The bag's button went through its talk: the window opens, with the item if the press was for one.</summary>
    void OpenChange(string dialog, string argument, long uid)
    {
        itemToChange = uid;
        OnTalkDialogOpen(dialog, argument);
    }

    double phoneScreenWait;
    const double PhoneScreenSeconds = 0.5;

    /// <summary>The open phone windows are laid out again when the screen they were made for is another one.</summary>
    void WatchPhoneScreen(double delta)
    {
        // the edges can change while the size stays: a device turned from one side to the other, a bar that comes or goes
        if ((phoneScreenWait -= delta) > 0) return;
        phoneScreenWait = PhoneScreenSeconds;
        WatchPhoneMenu();
        optionView?.Watch(PhoneScreenSeconds);
        var quests = PhoneQuests;
        var skills = PhoneSkills;
        PhoneWindow enchant = PhoneEnchant ?? PhoneRemake ?? (PhoneWindow)PhoneEnchantSelect;
        var goods = PhoneShop;
        var market = PhoneMarket;
        var map = PhoneMapPage?.Window;
        if (phoneBag == null && quests == null && skills == null && goods == null && market == null && map == null && enchant == null && PhoneMail == null && PhoneMailSend == null
            && PhoneCommunity == null && PhoneCommunityQuery == null && PhoneGuild == null && PhoneGuildHouse == null && PhoneTrade == null && PhonePartySearch == null) return;
        var screen = PhoneUi.ScreenOf(GetWindow());
        var layout = screen.Layout;
        if (phoneBag != null && layout != phoneBag.M.Screen.Layout) RelayoutPhoneBag();
        if (quests != null && layout != quests.M.Screen.Layout) RelayoutPhoneQuests();
        if (skills != null && layout != skills.M.Screen.Layout) RelayoutPhoneSkills();
        if (goods != null && layout != goods.M.Screen.Layout) RelayoutPhoneShop();
        if (market != null && layout != market.M.Screen.Layout) RelayoutPhoneMarket();
        if (PhoneCommunity is { } community && layout != community.M.Screen.Layout) RelayoutPhoneCommunity();
        if (PhoneGuild is { } guild && layout != guild.M.Screen.Layout) RelayoutPhoneGuild();
        if (PhoneGuildHouse is { } house && layout != house.M.Screen.Layout) RelayoutPhoneGuildHouse();
        if (PhoneCommunityQuery is { } question && layout != question.M.Screen.Layout) RelayoutPhoneCommunityQuery();
        if (map != null && layout != map.M.Screen.Layout) RelayoutPhoneMap();
        if (enchant != null && layout != enchant.M.Screen.Layout) RelayoutPhoneEnchant();
        RelayoutPhoneMail(screen);
        RelayoutPhoneTrade(screen);
        RelayoutPhonePartySearch(screen);
    }

    /// <summary>The bag is about to be opened anew: the character's half of the one that is open goes with it.</summary>
    void DropPhoneBag()
    {
        if (phoneBag == null) return;
        phoneBag = null;
        DropMyInfo();
        myInfo = null;
    }

    /// <summary>The stage side of the character's half (<see cref="OpenCharacterMovie"/>).</summary>
    MovieDialog OpenPhoneWorn(MyInfoController c, Func<MovieDialog, string, Texture2D> picture)
    {
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: new PhoneWornHost(c, phoneWorn));
        if (m.View == null) return m;
        m.View.ImageLookup = url => picture(m, url);
        m.View.ShowNative(new NothingShown());
        string address = null;
        phoneFigure = () =>
        {
            if (address == null)
            {
                if (phoneBag is not { } bag) return null;
                address = FormattableString.Invariant($"img://{m.Host.Id}:avatar/{bag.Figure.W}/{bag.FigurePicture}");
            }
            return picture(m, address);
        };
        return m;
    }

    /// <summary>The window has another size: the phone bag is laid out for one screen, so it opens anew for the new one, at the same
    /// place and with the same search.</summary>
    void RelayoutPhoneBag()
    {
        if (phoneBag == null || inventory is not { IsClosed: false }) return;
        var state = phoneBag.State;
        ShowInventory();
        if (phoneBag != null) phoneBag.State = state;
        else if (inventory is { IsClosed: false } c) c.ShowTab(state.Tab);      // the desktop's stands in for it now
    }
}
