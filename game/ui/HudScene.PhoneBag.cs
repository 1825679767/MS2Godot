using System;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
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
    (int Revision, Vector2I Screen, int Text) phoneAsked = (-1, default, 0);   // the touch options, screen and text size the pictures were asked for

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

    /// <summary>The bag's button and each field entry find the pictures ready; asked again when a touch option or the window changed.</summary>
    void PreparePhoneUi()
    {
        var window = GetWindow();
        var asked = (Settings.TouchRevision, ScreenMode.PixelSize(window), Settings.TextSize);
        if (phoneAsked == asked) return;
        phoneAsked = asked;
        PhoneUi.Prepare(assets, window);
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

    /// <summary>The window has another size: the phone bag is laid out for one screen, so it opens anew for the new one.</summary>
    void RelayoutPhoneBag()
    {
        phoneAsked = (-1, default, 0);
        if (phoneBag != null && inventory is { IsClosed: false }) ShowInventory();
    }
}
